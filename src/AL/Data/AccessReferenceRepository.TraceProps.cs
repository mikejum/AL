
namespace AL.Data;

/// <summary>
/// ЗНАЧЕНИЯ СВОЙСТВ УЗЛОВ «ТРАССИРОВКИ» (решение пользователя, 13.10.2026: общий кусок с «Остатками и оборотами» –
/// CharacteristicFiller; отчёты живут бок о бок). Обстановка узла: фаза прихода и операция – создавшие его, фаза расхода –
/// израсходовавшая его (решение пользователя: «фазы – приход одного объекта и расход другого, операция – связь между ними»).
/// </summary>
public sealed partial class AccessReferenceRepository
{
    /// <summary>
    /// Узлы, которых может достичь обход «Трассировки»: те же связи, правила и предел глубины, но без условий (находка лишь
    /// раньше закрывает ветвь – узлов только меньше).
    /// </summary>
    private HashSet<int> ReachableIds(OleDbConnection conn, int rootId, TraceRequest q, HashSet<int>? relationSeeds, Action? limitReached = null)
    {
        // ПРОГРЕВ ПАЧКАМИ (20.10.2026): сам проход ниже – прежний, вглубь (при пределе узлов набор зависит от порядка, а итог
        // меняться не должен); прогрев по ступеням лишь заранее кладёт в память то, что проходу понадобится.
        if (relationSeeds is null)
            WarmReachable(conn, rootId, q);
        var rootRef = ReadHistoryObject(conn, rootId)?.ObjRef ?? 0;   // версии выбранного объекта проходятся и по Ов (25.10.2026)

        var seen = new HashSet<int>();
        var depths = new Dictionary<int, int>();
        var inWindow = TraceWindowOf(conn, q);   // «по всем направлениям» – временные границы (22.10.2026)
        var stack = new Stack<(int Id, int Depth)>();
        if (relationSeeds is not null)
        {
            seen.Add(rootId);
            depths[rootId] = 0;
            foreach (var seed in relationSeeds.OrderDescending())
                stack.Push((seed, 1));
        }
        else
        {
            stack.Push((rootId, 0));
        }
        while (stack.Count > 0 && seen.Count < TraceNodeBudget)
        {
            if (q.Cancelled?.Invoke() == true)
            {
                throw new OperationCanceledException(EscapeCancel.Reason);
            }

            var (id, depth) = stack.Pop();
            if (depths.TryGetValue(id, out var previousDepth) && (q.MaxDepth <= 0 || previousDepth <= depth))
            {
                continue;
            }
            depths[id] = depth;
            seen.Add(id);

            // Не прогрето (за пределом прогрева) – пачкой вместе с ожидающими.
            if (!ScopeHas("phaseop", $"{id}:{false}"))
            {
                PrefetchNodes(conn, stack.Select(s => s.Id).Where(s => !seen.Contains(s)).Append(id), q.Upward || q.AllDirections);
            }

            var links = TraceLinksOf(conn, id);
            if (q.MaxDepth > 0 && depth >= q.MaxDepth)
            {
                continue;
            }

            // СВЯЗИ «ОРУДИЕ – ПРЕДМЕТ» (16–17.10.2026): и пары актов «Начислить труд» – их свойства нужны условиям.
            if (q.Labor)
            {
                foreach (var up in TraceDirections(q))
                foreach (var (other, _) in LaborPartners(conn, id, links, up, q.LaborToTools).Where(p => inWindow(p.Other)))
                {
                    stack.Push((other, depth + 1));
                }
            }

            // Правило у узла (17.10.2026) решается при обходе – здесь все рёбра (узлов только больше).
            foreach (var up in TraceDirections(q))
            foreach (var link in TraceEdgesOf(conn, id, links, up).Where(l => inWindow(l.OtherId)))   // вниз либо вверх (14.10.2026); во все стороны – в границах (22.10.2026)
            {
                // Трудовые режимы – только материальные связи с переносом Ов или Пв (18.10.2026, вторые), как в обходе.
                if (q.Labor && !CarriesLabor(conn, id, up ? id : link.OtherId, link.Weight, rootRef, q.LaborToTools))
                {
                    continue;
                }

                var way = q.Rules.TryGetValue(link.RuleKey, out var w) ? w : TraceWay.Node;
                stack.Push((link.OtherId, way == TraceWay.Through ? depth : depth + 1));
            }
        }

        if (stack.Any(s => !depths.TryGetValue(s.Id, out var previousDepth) || q.MaxDepth > 0 && previousDepth > s.Depth))
            limitReached?.Invoke();
        return seen;
    }

    /// <summary>
    /// ПРОГРЕВ ПО СТУПЕНЯМ (пачечное чтение, 20.10.2026): те же связи, что у прохода, но в ширину – узлы одной ступени читаются одной
    /// пачкой, при обходе вверх – и все их кандидаты в потомки. Только кладёт прочитанное в память области; набора узлов не задаёт.
    /// </summary>
    private void WarmReachable(OleDbConnection conn, int rootId, TraceRequest q)
    {
        if (!ScopeReady)
        {
            return;
        }

        const int limit = TraceNodeBudget;
        var rootRef = ReadHistoryObject(conn, rootId)?.ObjRef ?? 0;
        var seen = new HashSet<int>();
        var inWindow = TraceWindowOf(conn, q);   // «по всем направлениям» – временные границы (22.10.2026)
        var level = new List<(int Id, int Depth)> { (rootId, 0) };
        while (level.Count > 0 && seen.Count < limit)
        {
            if (q.Cancelled?.Invoke() == true)
            {
                throw new OperationCanceledException(EscapeCancel.Reason);
            }

            PrefetchNodes(conn, level.Select(l => l.Id).Where(id => !seen.Contains(id)), q.Upward || q.AllDirections);
            if (q.Upward || q.AllDirections)
            {
                PrefetchNodes(conn, level.Where(l => !seen.Contains(l.Id)).SelectMany(l => ChildCandidates(conn, l.Id)), upward: true);
            }

            var next = new List<(int Id, int Depth)>();
            for (var i = 0; i < level.Count && seen.Count < limit; i++)
            {
                var (id, depth) = level[i];
                if (!seen.Add(id))
                {
                    continue;
                }

                var links = TraceLinksOf(conn, id);
                if (q.MaxDepth > 0 && depth >= q.MaxDepth)
                {
                    continue;
                }

                // СВЯЗИ «ОРУДИЕ – ПРЕДМЕТ» (16–17.10.2026): и пары актов «Начислить труд» – их свойства нужны условиям.
                if (q.Labor)
                {
                    foreach (var up in TraceDirections(q))
                    foreach (var (other, _) in LaborPartners(conn, id, links, up, q.LaborToTools).Where(p => inWindow(p.Other)))
                    {
                        next.Add((other, depth + 1));
                    }
                }

                // Правило у узла (17.10.2026) решается при обходе – здесь все рёбра (узлов только больше).
                foreach (var up in TraceDirections(q))
                foreach (var link in TraceEdgesOf(conn, id, links, up).Where(l => inWindow(l.OtherId)))   // вниз либо вверх (14.10.2026); во все стороны – в границах (22.10.2026)
                {
                    // Трудовые режимы – только материальные связи с переносом Ов или Пв (18.10.2026, вторые), как в обходе.
                    if (q.Labor && !CarriesLabor(conn, id, up ? id : link.OtherId, link.Weight, rootRef, q.LaborToTools))
                    {
                        continue;
                    }

                    var way = q.Rules.TryGetValue(link.RuleKey, out var w) ? w : TraceWay.Node;
                    if (way == TraceWay.Through)
                    {
                        level.Add((link.OtherId, depth));   // «насквозь» – та же глубина, та же ступень
                    }
                    else
                    {
                        next.Add((link.OtherId, depth + 1));
                    }
                }
            }

            level = next;
        }
    }

    /// <summary>Значения свойств <paramref name="keys"/> у объектов <paramref name="ids"/>: объект → (ColumnKey → значение).</summary>
    private Dictionary<int, Dictionary<string, string>> TraceProperties(OleDbConnection conn, IReadOnlyCollection<int> ids,
        IReadOnlyList<CharacteristicKey> keys)
    {
        var result = new Dictionary<int, Dictionary<string, string>>();
        if (ids.Count == 0 || keys.Count == 0)
        {
            return result;
        }

        var infos = new Dictionary<int, PrihodInfo>();
        var expensePhases = new Dictionary<int, (int Phase, int Op)>();
        var reserveKeys = new Dictionary<int, int>();
        var places = new Dictionary<int, string>();
        foreach (var chunk in ids.Chunk(300))
        {
            var list = string.Join(",", chunk);
            using (var cmd = new OleDbCommand(
                       "SELECT o.[ID] AS Id, o.[Количество] AS Q, o.[Масса] AS M, o.[Сумма] AS S, " +
                       $"o.[{WorkTimeRule.Column}] AS Wk, o.[Контрагент] AS Cnt, " +
                       string.Concat(ReportOwnOnly.Select(m => $"o.[{m.Column}] AS Own{m.Code}, ")) +
                       "o.[Объект] AS ORef, o.[Субъект] AS SRef, o.[Плановый] AS Pl, " +
                       $"o.{Q(ObjectReserve.Column)} AS Rsv, o.{Q(StorageColumn)} AS Loc " +
                       $"FROM [Объекты] AS o WHERE o.[ID] IN ({list})", conn))
            using (var r = cmd.ExecuteReader())
            {
                while (r.Read())
                {
                    var id = Convert.ToInt32(r["Id"]);
                    double D(string c) => r[c] is null or DBNull ? 0d : Convert.ToDouble(r[c]);
                    var own = new double[Measures.Count];
                    foreach (var m in ReportOwnOnly)
                    {
                        own[m.Code] = D($"Own{m.Code}");
                    }

                    var qty = D("Q");
                    var mass = D("M");
                    var sum = r["S"] is null or DBNull ? 0m : Convert.ToDecimal(r["S"]);
                    var raw = new double[Measures.Count];
                    raw[Measures.Qty.Code] = qty;
                    raw[Measures.Mass.Code] = mass;
                    raw[Measures.Sum.Code] = (double)sum;
                    foreach (var m in ReportOwnOnly)
                    {
                        raw[m.Code] = own[m.Code];
                    }

                    infos[id] = new PrihodInfo(default, null, qty, mass, sum, 0m,
                        r["Cnt"] is null or DBNull ? 0 : Convert.ToInt32(r["Cnt"]),
                        r["ORef"] is null or DBNull ? 0 : Convert.ToInt32(r["ORef"]),
                        r["SRef"] is null or DBNull ? 0 : Convert.ToInt32(r["SRef"]),
                        0, 0, false,
                        Work: D("Wk"),
                        Planned: r["Pl"] is not (null or DBNull) && Convert.ToBoolean(r["Pl"]),
                        Reserved: ObjectReserve.IsReserved(r["Rsv"]),
                        OwnValues: own,
                        OwnAmount: Measures.All.Select(m => raw[m.Code]).FirstOrDefault(v => v != 0d));
                    places[id] = ObjectStorage.Norm(r["Loc"] is DBNull ? null : r["Loc"]?.ToString());
                    if (ObjectReserve.IsReserved(r["Rsv"]))
                    {
                        reserveKeys[id] = ObjectReserve.KeyOf(r["Rsv"]);
                    }
                }
            }

            // Фазы объекта: приходная – создавшей операции, расходная – израсходовавшей (последняя по номеру операции).
            using (var cmd = new OleDbCommand(
                       "SELECT g.[Объект] AS Id, f.[ID] AS Ph, f.[Операция] AS Op, f.[Расход] AS Ex " +
                       $"FROM [Группы] AS g INNER JOIN [Фаза] AS f ON g.[Фаза] = f.[ID] WHERE g.[Объект] IN ({list}) " +
                       "ORDER BY f.[Операция]", conn))
            using (var r = cmd.ExecuteReader())
            {
                while (r.Read())
                {
                    var id = Convert.ToInt32(r["Id"]);
                    var ph = r["Ph"] is null or DBNull ? 0 : Convert.ToInt32(r["Ph"]);
                    var op = r["Op"] is null or DBNull ? 0 : Convert.ToInt32(r["Op"]);
                    var expense = r["Ex"] is not (null or DBNull) && Convert.ToBoolean(r["Ex"]);
                    if (expense)
                    {
                        expensePhases[id] = (ph, op);
                    }
                    else if (infos.TryGetValue(id, out var p) && p.Phase == 0)
                    {
                        infos[id] = p with { Phase = ph, Op = op };
                    }
                }
            }
        }

        var movementPhases = infos.Values.Select(p => p.Phase).Concat(expensePhases.Values.Select(e => e.Phase))
            .Where(x => x > 0).ToHashSet();
        var movementOps = infos.Values.Select(p => p.Op).Concat(expensePhases.Values.Select(e => e.Op))
            .Where(x => x > 0).ToHashSet();
        var fill = CharacteristicFiller(conn, keys, infos.Keys.ToList(), movementPhases, movementOps, reserveKeys, places);
        foreach (var (id, p) in infos)
        {
            var values = new Dictionary<string, string>(StringComparer.Ordinal);
            fill(new CharacteristicSink((k, v) => values[k] = v?.ToString() ?? string.Empty), p, p.Phase,
                expensePhases.TryGetValue(id, out var e) ? e.Phase : 0, p.Op, id, false);
            result[id] = values;
        }

        return result;
    }
}
