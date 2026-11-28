
namespace AL.Data;

/// <summary>
/// ПАЧЕЧНОЕ ЧТЕНИЕ ОБХОДОВ (решение пользователя, 20.10.2026; замер на засеянной копии в 5 000 записей – после памяти области почти все
/// оставшиеся запросы были первыми чтениями узлов, по 3 мс каждый). Узлы, которые обход вот-вот посетит (ожидающие в предварительном
/// проходе, соседи узла, кандидаты в потомки), читаются РАЗОМ несколькими запросами с IN (…) и кладутся в память области чтения под теми
/// же ключами, что поштучные чтения (ScopeRead/ScopeRow): строка объекта, Пв/Ов, величины, «Наследует», операции прихода и расхода,
/// объекты фаз этих операций, действие блока, свойства и субъект названия; при обходе вверх – и кандидаты в потомки. Алгоритмы не
/// меняются: они читают как прежде и лишь находят прочитанное в памяти. Чего в пачке нет – читается поштучно. Сбой пачки – молча:
/// поштучные чтения сделают своё.
/// </summary>
public sealed partial class AccessReferenceRepository
{
    private const int PrefetchChunk = 300;

    /// <summary>Прочитать пачкой то, что понадобится узлам <paramref name="ids"/> (только в области чтения, вне транзакции).</summary>
    private void PrefetchNodes(OleDbConnection conn, IEnumerable<int> ids, bool upward)
    {
        if (!ScopeReady)
        {
            return;
        }

        var fresh = ids.Where(id => id > 0 && !ScopeHas("phaseop", $"{id}:{false}")).Distinct().ToList();
        if (fresh.Count == 0)
        {
            return;
        }

        try
        {
            // 1) Операции прихода (первая фаза) и расхода (последняя) узлов – как FindPhaseOperation.
            var phases = new Dictionary<int, (int Ph, int Op, int Num, int Cr)?[]>();   // [0] – приход, [1] – расход
            foreach (var chunk in fresh.Chunk(PrefetchChunk))
            {
                using var cmd = new OleDbCommand(
                    "SELECT gr.[Объект] AS Obj, ph.[ID] AS Ph, ph.[Операция] AS Op, ph.[Расход] AS Ex, op.[Номер операции] AS Num, " +
                    "op.[Создание] AS Cr FROM ([Фаза] AS ph INNER JOIN [Группы] AS gr ON gr.[Фаза] = ph.[ID]) " +
                    $"LEFT JOIN [Операции] AS op ON ph.[Операция] = op.[ID] WHERE gr.[Объект] IN ({string.Join(",", chunk)})", conn);
                using var r = cmd.ExecuteReader();
                while (r.Read())
                {
                    if (r["Obj"] is null or DBNull || r["Ex"] is null or DBNull || r["Ph"] is null or DBNull)
                    {
                        continue;
                    }

                    var obj = Convert.ToInt32(r["Obj"]);
                    var side = Convert.ToBoolean(r["Ex"]) ? 1 : 0;
                    var ph = Convert.ToInt32(r["Ph"]);
                    (int Ph, int Op, int Num, int Cr)?[] slot = phases.TryGetValue(obj, out var s) ? s : phases[obj] = new (int, int, int, int)?[2];
                    // Приход – наименьшая фаза, расход – наибольшая (TOP 1 по ID у FindPhaseOperation).
                    if (slot[side] is { } known && (side == 0 ? known.Ph <= ph : known.Ph >= ph))
                    {
                        continue;
                    }

                    slot[side] = (ph,
                        r["Op"] is null or DBNull ? 0 : Convert.ToInt32(r["Op"]),
                        r["Num"] is null or DBNull ? 0 : Convert.ToInt32(r["Num"]),
                        r["Cr"] is null or DBNull ? 0 : Convert.ToInt32(r["Cr"]));
                }
            }

            var operations = new HashSet<int>();
            foreach (var id in fresh)
            {
                (int Ph, int Op, int Num, int Cr)?[] slot = phases.TryGetValue(id, out var s) ? s : new (int, int, int, int)?[2];
                for (var side = 0; side < 2; side++)
                {
                    (int, int, int) value = slot[side] is { Op: > 0 } p ? (p.Op, p.Num, p.Cr) : (0, 0, 0);
                    ScopePut("phaseop", $"{id}:{side == 1}", value);
                    if (value.Item1 > 0)
                    {
                        operations.Add(value.Item1);
                    }
                }
            }

            // 2) Объекты фаз этих операций (как PhaseObjects: по порядку строк «Группы», без дублей) и действие блока.
            var lists = new Dictionary<(int Op, bool Ex), List<int>>();
            var newOps = operations.Where(op => !ScopeHas("phase", $"{op}:{false}")).ToList();
            foreach (var chunk in newOps.Chunk(PrefetchChunk))
            {
                var list = string.Join(",", chunk);
                using (var cmd = new OleDbCommand(
                           "SELECT ph.[Операция] AS Op, ph.[Расход] AS Ex, gr.[Объект] AS Obj FROM [Фаза] AS ph " +
                           $"INNER JOIN [Группы] AS gr ON gr.[Фаза] = ph.[ID] WHERE ph.[Операция] IN ({list}) ORDER BY gr.[ID]", conn))
                using (var r = cmd.ExecuteReader())
                {
                    while (r.Read())
                    {
                        if (r["Obj"] is null or DBNull || r["Ex"] is null or DBNull)
                        {
                            continue;
                        }

                        var key = (Convert.ToInt32(r["Op"]), Convert.ToBoolean(r["Ex"]));
                        var target = lists.TryGetValue(key, out var l) ? l : lists[key] = new List<int>();
                        var obj = Convert.ToInt32(r["Obj"]);
                        if (!target.Contains(obj))
                        {
                            target.Add(obj);
                        }
                    }
                }

                var actions = new Dictionary<int, string>();
                using (var cmd = new OleDbCommand(
                           "SELECT o.[ID] AS Id, b.[Действие] AS A FROM [Операции] AS o INNER JOIN [Операционные блоки] AS b " +
                           $"ON o.[Блок] = b.[ID] WHERE o.[ID] IN ({list})", conn))
                using (var r = cmd.ExecuteReader())
                {
                    while (r.Read())
                    {
                        actions[Convert.ToInt32(r["Id"])] = r["A"] is null or DBNull ? string.Empty : OperationAction.NameOf(Convert.ToInt32(r["A"]));
                    }
                }

                foreach (var op in chunk)
                {
                    ScopePut("action", op.ToString(), actions.TryGetValue(op, out var a) ? a : string.Empty);
                    foreach (var ex in new[] { false, true })
                    {
                        ScopePut("phase", $"{op}:{ex}", lists.TryGetValue((op, ex), out var l) ? l : new List<int>());
                    }
                }
            }

            // 3) Строки объектов: сами узлы и участники их операций (соседи – следующие узлы обхода, «Было» построчных операций).
            var rows = fresh.Concat(lists.Values.SelectMany(l => l)).Where(id => !ScopeHas("hist", id.ToString())).Distinct().ToList();
            var refs = new HashSet<int>();
            foreach (var chunk in rows.Chunk(PrefetchChunk))
            {
                using var cmd = new OleDbCommand(
                    HistorySelectSql($"o.[ID] AS HId, {Labor.ColumnsSql("o")}, ") + $"WHERE o.[ID] IN ({string.Join(",", chunk)})", conn);
                using var r = cmd.ExecuteReader();
                var found = new HashSet<int>();
                while (r.Read())
                {
                    var id = Convert.ToInt32(r["HId"]);
                    var row = HistoryOf(r);
                    found.Add(id);
                    ScopePut("hist", id.ToString(), row);
                    ScopePut("labor", id.ToString(), Labor.Read(r));
                    ScopePut("amounts", id.ToString(), row.Values);
                    ScopePut("inherits", id.ToString(), row.Inherits);
                    if (row.ObjRef > 0)
                    {
                        refs.Add(row.ObjRef);
                    }
                }

                foreach (var id in chunk.Where(id => !found.Contains(id)))
                {
                    ScopePut("hist", id.ToString(), null);
                }
            }

            // 4) Свойства и субъект названий (ReadTraits, SubjectOfName).
            var newRefs = refs.Where(rf => !ScopeHas("namesubject", rf.ToString())).ToList();
            foreach (var chunk in newRefs.Chunk(PrefetchChunk))
            {
                using var cmd = new OleDbCommand(
                    $"SELECT [ID] AS Id, {Q(ObjectTraits.Format)} AS F, {Q(ObjectTraits.Structure)} AS S, {Q(ObjectTraits.Matter)} AS M, " +
                    $"[{ObjectTraits.SubjectLink}] AS Subj FROM {Q(ObjectTraits.Table)} WHERE [ID] IN ({string.Join(",", chunk)})", conn);
                using var r = cmd.ExecuteReader();
                while (r.Read())
                {
                    var rf = Convert.ToInt32(r["Id"]);
                    if (!TryScopeTraits(rf, out _))
                    {
                        RememberScopeTraits(rf, new ObjectTraitValues(TraitValue(r["F"]), TraitValue(r["S"]), TraitValue(r["M"])));
                    }

                    ScopePut("namesubject", rf.ToString(), r["Subj"] is null or DBNull ? (int?)null : Convert.ToInt32(r["Subj"]));
                }
            }

            // 5) Вверх – кандидаты в потомки (как ChildCandidates): приход операции-расходователя, «наследующие», с партиями от узла.
            if (upward)
            {
                PrefetchChildCandidates(conn, fresh);
            }
        }
        catch (Exception ex)
        {
            // Пачка не прочиталась (старая база, нет столбца) – поштучные чтения сделают своё.
            AL.Services.DebugLog.Write("пачечное чтение обхода: " + ex.Message);
        }
    }

    private static void PrefetchChildCandidates(OleDbConnection conn, IReadOnlyList<int> ids)
    {
        var need = ids.Where(id => !ScopeHas("children", id.ToString())).ToList();
        if (need.Count == 0)
        {
            return;
        }

        var inherits = new Dictionary<int, List<int>>();
        var lots = new Dictionary<int, List<int>>();
        void Read(string sql, Dictionary<int, List<int>> into)
        {
            foreach (var chunk in need.Chunk(PrefetchChunk))
            {
                using var cmd = new OleDbCommand(string.Format(sql, string.Join(",", chunk)), conn);
                using var r = cmd.ExecuteReader();
                while (r.Read())
                {
                    if (r[0] is null or DBNull || r[1] is null or DBNull)
                    {
                        continue;
                    }

                    var parent = Convert.ToInt32(r[1]);
                    (into.TryGetValue(parent, out var l) ? l : into[parent] = new List<int>()).Add(Convert.ToInt32(r[0]));
                }
            }
        }

        Read("SELECT [ID], [Наследует] FROM [Объекты] WHERE [Наследует] IN ({0}) ORDER BY [ID]", inherits);
        Read("SELECT DISTINCT [Объект], [Исток] FROM [Фифо] WHERE [Исток] IN ({0}) ORDER BY [Объект]", lots);

        foreach (var id in need)
        {
            var list = new List<int>();
            var used = FindPhaseOperation(conn, id, expense: true);
            if (used.OperationId > 0)
            {
                list.AddRange(PhaseObjects(conn, used.OperationId, expense: false));
            }

            if (inherits.TryGetValue(id, out var inh))
            {
                list.AddRange(inh);
            }

            if (lots.TryGetValue(id, out var lot))
            {
                list.AddRange(lot);
            }

            ScopePut("children", id.ToString(), list.Where(c => c != id).Distinct().ToList());
        }
    }
}
