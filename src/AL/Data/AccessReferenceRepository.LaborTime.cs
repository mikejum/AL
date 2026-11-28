using System.Data.OleDb;

namespace AL.Data;

/// <summary>
/// ТРУДОВОЕ ВРЕМЯ (Труд; решения пользователя, 10.10.2026, см. WorkTimeRule.Column) – одно поле со знаком вместо прежних
/// «Рабочего времени» (Рв) и «Отработанного времени» (Ов). Трудовое воздействие – две равные по модулю стороны: орудие
/// получает минус, предмет – плюс; противоположные величины у объекта зачитываются. Здесь – столбец и ОБМЕН.
///
/// ОБМЕН – ТРУД ОТДАННОГО НА ПОЛУЧЕННОЕ (решение пользователя, 08.10.2026): купили помидоры за деньги, на которых 5 ч, –
/// помидоры получают эти 5 ч. Правило общее для сделок блока (операция 11): субъект и отдал, и получил – Труд
/// отданного им делится поровну между полученным им (отрицательное – обязательство отдать – не в счёт; соединённое с
/// тёзкой – на итоговую кучу). Только отдал или только получил – переносить нечего.
/// </summary>
public sealed partial class AccessReferenceRepository
{
    /// <inheritdoc />
    public IReadOnlyDictionary<int, Labor> GetLabors(IReadOnlyCollection<int> objectIds)
    {
        var result = new Dictionary<int, Labor>();
        var ids = objectIds.Where(i => i > 0).Distinct().ToList();
        if (ids.Count == 0)
        {
            return result;
        }

        using var conn = OpenConnection();
        foreach (var chunk in ids.Chunk(200))
        {
            using var cmd = new OleDbCommand(
                $"SELECT [ID], [{Labor.ConsumedColumn}], [{Labor.SpentColumn}] FROM [Объекты] WHERE [ID] IN ({string.Join(", ", chunk)})", conn);
            using var r = cmd.ExecuteReader();
            while (r.Read())
            {
                result[Convert.ToInt32(r[0])] = new Labor(r[1] is null or DBNull ? 0d : Convert.ToDouble(r[1]),
                    r[2] is null or DBNull ? 0d : Convert.ToDouble(r[2]));
            }
        }

        return result;
    }

    /// <summary>Сделки блока: Рв и Ов отданного субъектом – поровну на полученное им (см. описание класса).</summary>
    private void CarryGivenWorkOfBlock(OleDbConnection conn, OleDbTransaction tx, int blockId)
    {
        if (blockId <= 0)
        {
            return;
        }

        // ПОМЕЧАЕТСЯ ОТДАННОЕ, А НЕ БЛОК: конец блока зовут и ядра сделок, раньше, чем в блоке появится полученное
        // (обмен с чужим: передача, затем получение) – перенос делается, когда есть и то и другое, и ровно один раз.
        var carried = MemoryOf(tx).WorkCarried;

        const string Deals = "11";
        string PhaseSql(bool expense)
            => $"SELECT DISTINCT o.[ID], o.[Субъект], o.[Дата выбытия], {Labor.ColumnsSql("o")}, "
               + $"{Measures.ColumnsSql("o")} "
               + "FROM (([Объекты] AS o INNER JOIN [Группы] AS g ON g.[Объект] = o.[ID]) "
               + "INNER JOIN [Фаза] AS f ON g.[Фаза] = f.[ID]) INNER JOIN [Операции] AS op ON f.[Операция] = op.[ID] "
               + $"WHERE op.[Блок] = ? AND f.[Расход] = {(expense ? "True" : "False")} AND op.[Номер операции] IN ({Deals})";

        var given = new Dictionary<int, Labor>();
        var givenIds = new Dictionary<int, List<int>>();
        using (var cmd = new OleDbCommand(PhaseSql(expense: true), conn, tx))
        {
            cmd.Parameters.Add("?", OleDbType.Integer).Value = blockId;
            using var r = cmd.ExecuteReader();
            while (r.Read())
            {
                var id = Convert.ToInt32(r["ID"]);
                if (Amounts.Read(r).AnyNegative || carried.Contains(id))
                {
                    continue;
                }

                var subj = r["Субъект"] is null or DBNull ? 0 : Convert.ToInt32(r["Субъект"]);
                if (!givenIds.TryGetValue(subj, out var ids))
                {
                    givenIds[subj] = ids = new List<int>();
                }

                ids.Add(id);
                given.TryGetValue(subj, out var acc);
                // ТОЛЬКО ПОЛОЖИТЕЛЬНЫЙ ТРУД КАЖДОЙ ОТДАННОЙ ВЕЩИ (решение пользователя, 16.10.2026; прежде – Пв и Ов со знаком): отрицательный
                // Труд – уже полученная орудием выгода, а не долг; он уходит с вещью, и плюс другой вещи не съедает. Полученному – в Пв.
                given[subj] = acc + Labor.Of(Math.Max(0d, Labor.Read(r).Work));
            }
        }

        // ОТДАННЫЙ ПЛАН (решение пользователя, 18.10.2026): плановый объект, пущенный в сделку, не переезжает, а удаляется служебным
        // «Удалить» блока (ExchangePlannedCore) – в расходе сделки его нет. Его положительный Труд – полученному, как у факта.
        foreach (var (planId, subj) in MemoryOf(tx).GivenPlanned)
        {
            if (carried.Contains(planId) || DepartedInBlockTx(conn, tx, blockId, planId) is null)
            {
                continue;
            }

            if (!givenIds.TryGetValue(subj, out var ids))
            {
                givenIds[subj] = ids = new List<int>();
            }

            ids.Add(planId);
            given.TryGetValue(subj, out var acc);
            given[subj] = acc + Labor.Of(Math.Max(0d, ReadLabor(conn, tx, planId).Work));
        }

        if (given.Values.All(IsZeroLabor))
        {
            return;
        }

        var received = new List<(int Id, int Subj, bool Departed)>();
        using (var cmd = new OleDbCommand(PhaseSql(expense: false), conn, tx))
        {
            cmd.Parameters.Add("?", OleDbType.Integer).Value = blockId;
            using var r = cmd.ExecuteReader();
            while (r.Read())
            {
                if (Amounts.Read(r).AnyNegative)
                {
                    continue;   // обязательство отдать – не полученное
                }

                received.Add((Convert.ToInt32(r["ID"]), r["Субъект"] is null or DBNull ? 0 : Convert.ToInt32(r["Субъект"]),
                    r["Дата выбытия"] is not (null or DBNull)));
            }
        }

        foreach (var bySubject in received.GroupBy(x => x.Subj))
        {
            if (!given.TryGetValue(bySubject.Key, out var g) || IsZeroLabor(g))
            {
                continue;
            }

            carried.UnionWith(givenIds[bySubject.Key]);
            // Адресаты – итоговые кучи; доли – ПОРОВНУ ПО НАЗВАНИЯМ, внутри названия – по величине (решение пользователя, 10.10.2026).
            // АКТОМ «НАЧИСЛИТЬ ТРУД» (решение пользователя, 16.10.2026; прежде – прибавкой на месте): отданное – орудия (акт встаёт перед
            // их выбытием в сделке), полученное – предметы.
            var finals = bySubject.Select(x => x.Departed ? FinalOfMerge(conn, tx, blockId, x.Id) : x.Id).Distinct().ToList();
            var made = TransferLaborTx(conn, tx, blockId, givenIds[bySubject.Key], finals, MomentOfTargets(conn, tx, blockId, finals),
                ExchangeCase, "[Авто. Труд отданного передан полученному]");
            carried.UnionWith(made.Values);
        }
    }

    /// <summary>Переносить нечего: ни Пв, ни Ов (Труд ноль при равных Пв и Ов – переносится, правило 1).</summary>
    private static bool IsZeroLabor(Labor l)
        => WorkTimeRule.Units(l.Consumed) == 0L && WorkTimeRule.Units(l.Spent) == 0L;

    /// <summary>Итог авто-соединений (20) того же блока, в которые вошёл объект (цепочкой); нет – сам объект.</summary>
    private static int FinalOfMerge(OleDbConnection conn, OleDbTransaction tx, int blockId, int id)
    {
        for (var guard = 0; guard < 100; guard++)
        {
            using var cmd = new OleDbCommand(
                "SELECT TOP 1 o.[ID] FROM (([Объекты] AS o INNER JOIN [Группы] AS g ON g.[Объект] = o.[ID]) "
                + "INNER JOIN [Фаза] AS f ON g.[Фаза] = f.[ID]) INNER JOIN [Операции] AS op ON f.[Операция] = op.[ID] "
                + $"WHERE op.[Блок] = {blockId} AND op.[Номер операции] = 20 AND f.[Расход] = False "
                + "AND op.[ID] IN (SELECT f2.[Операция] FROM [Фаза] AS f2 INNER JOIN [Группы] AS g2 ON g2.[Фаза] = f2.[ID] "
                // КЛЮЧИ – ЧИСЛАМИ В ТЕКСТЕ (14.10.2026): параметр во вложенном запросе Access связывал не по порядку, и итог
                // соединения не находился (тот же случай, что LiveSuccessorInBlock).
                + $"WHERE f2.[Расход] = True AND g2.[Объект] = {id})", conn, tx);
            if (cmd.ExecuteScalar() is { } v && v is not DBNull)
            {
                id = Convert.ToInt32(v);
                continue;
            }

            // АКТ «НАЧИСЛИТЬ ТРУД» ТОГО ЖЕ БЛОКА (16.10.2026: им переносится и труд сделок – полученное получает новую версию): построчный
            // преемник – строка прихода с тем же номером, что у объекта в расходе.
            if (ActSuccessorInBlock(conn, tx, blockId, id) is not int next)
            {
                return id;
            }

            id = next;
        }

        return id;
    }

    /// <summary>Преемник объекта в акте 34 этого блока (построчно; null – объект не был в акте).</summary>
    private static int? ActSuccessorInBlock(OleDbConnection conn, OleDbTransaction tx, int blockId, int id)
    {
        int opId;
        using (var find = new OleDbCommand(
                   "SELECT TOP 1 op.[ID] FROM ([Группы] AS g INNER JOIN [Фаза] AS f ON g.[Фаза] = f.[ID]) INNER JOIN [Операции] AS op "
                   + $"ON f.[Операция] = op.[ID] WHERE op.[Блок] = {blockId} AND op.[Номер операции] = {OperationLabor.Operation} "
                   + $"AND f.[Расход] = True AND g.[Объект] = {id}", conn, tx))
        {
            if (find.ExecuteScalar() is not { } o || o is DBNull)
            {
                return null;
            }

            opId = Convert.ToInt32(o);
        }

        var expense = PhaseObjectsTx(conn, tx, opId, expense: true);
        var income = PhaseObjectsTx(conn, tx, opId, expense: false);
        var at = expense.IndexOf(id);
        return at >= 0 && at < income.Count ? income[at] : null;
    }

    /// <summary>Операция сделок (11): передача, обмен, одалживание – одна операция.</summary>
    private const string DealOps = "11";

    /// <summary>
    /// Труд ОТДАВАЕМОЙ ВЕЩИ – НА ПОЛОЖИТЕЛЬНОЕ ОБЯЗАТЕЛЬСТВО (решения пользователя, 10.10.2026). Вещь обещана сделкой: связь с
    /// ней знает только РЕЗЕРВ (вещь – резерв, основание – наше отрицательное обязательство отдать). Тогда:
    /// а) в блоке самой сделки Труд вещи переходит на полученное в этой сделке (положительное обязательство либо полученный
    ///    фактический объект);
    /// б) Труд, отнесённое на вещь позже (её новая версия появилась в этом блоке с ненулевым Труд), – на ещё не исполненное
    ///    положительное обязательство той же сделки (живого преемника); исполнено – Труд остаётся на вещи.
    /// Связь не определить (резервирование выключено, сделка по названиям без тёзки, обязательство без пары) – Труд остаётся на
    /// передаваемом. Перенос – служебными «Изменить» (9) этого блока: у вещи минус, у адресата плюс (рождённый в этом блоке
    /// адресат получает прибавку прямо); адресатов несколько – поровну по названиям, внутри названия – по величине.
    /// </summary>
    private void RedirectReservedLaborOfBlock(OleDbConnection conn, OleDbTransaction tx, int blockId)
    {
        if (blockId <= 0 || !AnyReserveTx(conn, tx))
        {
            return;
        }

        var incoming = IncomingOfBlock(conn, tx, blockId);
        var moment = Sec(BlockRegistrationOf(conn, tx, blockId));
        foreach (var thingId in incoming.OrderBy(x => x).ToList())
        {
            var thing = ReadLaborRow(conn, tx, thingId);
            if (thing is null || thing.Value.Planned || thing.Value.Departed || WorkTimeRule.Units(thing.Value.Work.Work) <= 0L
                || thing.Value.Amounts.AnyNegative)
            {
                continue;
            }

            var groundId = ReadReserve(conn, tx, thingId);
            var ground = groundId == ObjectReserve.Free ? null : ReadLaborRow(conn, tx, groundId);
            if (ground is null || !ground.Value.Planned || !ground.Value.Amounts.AnyNegative || ground.Value.Contra is not > 0)
            {
                continue;   // не обязательство отдать (необязательство «Удалить» сюда не относится)
            }

            var targets = new List<int>();
            foreach (var deal in DealBlocksOf(conn, tx, groundId))
            {
                foreach (var t in DealReceivedOf(conn, tx, deal, thing.Value.Subj))
                {
                    if (deal == blockId)
                    {
                        // Блок сделки: полученное сейчас – тоже адресат (соединённое с тёзкой – итоговая куча).
                        var final = FinalOfMerge(conn, tx, blockId, t);
                        if (final != thingId && !targets.Contains(final) && ReadLaborRow(conn, tx, final) is { Departed: false })
                        {
                            targets.Add(final);
                        }

                        continue;
                    }

                    foreach (var live in LivePlannedSuccessors(conn, tx, t))
                    {
                        if (!targets.Contains(live))
                        {
                            targets.Add(live);
                        }
                    }
                }
            }

            if (targets.Count == 0)
            {
                continue;
            }

            // Только положительный Труд вещи (решение пользователя, 16.10.2026; прежде – Пв и Ов со знаком) – АКТОМ «НАЧИСЛИТЬ ТРУД»: вещь –
            // орудие (Ов += её Труд), адресаты – предметы (Пв += доля; поровну по названиям). Прежде – служебными «Изменить».
            TransferLaborTx(conn, tx, blockId, new[] { thingId }, targets, moment,
                ObligationCase, "[Авто. Трудовое время перенесено на обязательство к получению]");
        }
    }

    /// <summary>Строка объекта для переноса Труд (null – нет).</summary>
    private static (int Subj, int ObjRef, bool Planned, bool Departed, Amounts Amounts, int? Contra, Labor Work)? ReadLaborRow(
        OleDbConnection conn, OleDbTransaction tx, int id)
    {
        using var cmd = new OleDbCommand(
            $"SELECT [Субъект], [Объект], [Плановый], [Дата выбытия], [Контрагент], {Labor.ColumnsSql()}, {Measures.ColumnsSql()} "
            + "FROM [Объекты] WHERE [ID] = ?", conn, tx);
        cmd.Parameters.Add("?", OleDbType.Integer).Value = id;
        using var r = cmd.ExecuteReader();
        if (!r.Read())
        {
            return null;
        }

        return (r["Субъект"] is null or DBNull ? 0 : Convert.ToInt32(r["Субъект"]),
            r["Объект"] is null or DBNull ? 0 : Convert.ToInt32(r["Объект"]),
            r["Плановый"] is not (null or DBNull) && Convert.ToBoolean(r["Плановый"]),
            r["Дата выбытия"] is not (null or DBNull),
            Amounts.Read(r),
            ToIntOrNull(r["Контрагент"]),
            Labor.Read(r));
    }

    /// <summary>Операция-создатель объекта, её номер и блок (null – нет).</summary>
    private static (int Op, int Number, int Block)? CreatorOf(OleDbConnection conn, OleDbTransaction tx, int id)
    {
        using var cmd = new OleDbCommand(
            "SELECT TOP 1 op.[ID], op.[Номер операции], op.[Блок] FROM ([Группы] AS g INNER JOIN [Фаза] AS f ON g.[Фаза] = f.[ID]) "
            + $"INNER JOIN [Операции] AS op ON f.[Операция] = op.[ID] WHERE g.[Объект] = {id} AND f.[Расход] = False", conn, tx);
        using var r = cmd.ExecuteReader();
        return r.Read()
            ? (Convert.ToInt32(r[0]), r[1] is null or DBNull ? 0 : Convert.ToInt32(r[1]), r[2] is null or DBNull ? 0 : Convert.ToInt32(r[2]))
            : null;
    }

    /// <summary>
    /// Блоки сделок, в которых родилось обязательство (по цепочке: основание, разрезанное или соединённое позже, – через
    /// предшественников того же названия).
    /// </summary>
    private static HashSet<int> DealBlocksOf(OleDbConnection conn, OleDbTransaction tx, int groundId)
    {
        var result = new HashSet<int>();
        var seen = new HashSet<int>();
        var queue = new Queue<int>();
        queue.Enqueue(groundId);
        while (queue.Count > 0 && seen.Count < 200)
        {
            var id = queue.Dequeue();
            if (!seen.Add(id) || CreatorOf(conn, tx, id) is not { } c)
            {
                continue;
            }

            if (c.Number == 11)
            {
                result.Add(c.Block);
                continue;
            }

            using var cmd = new OleDbCommand(
                "SELECT g.[Объект] FROM ([Группы] AS g INNER JOIN [Фаза] AS f ON g.[Фаза] = f.[ID]) "
                + "INNER JOIN [Объекты] AS o ON g.[Объект] = o.[ID] "
                + $"WHERE f.[Операция] = {c.Op} AND f.[Расход] = True AND o.[Плановый] = True", conn, tx);
            using var r = cmd.ExecuteReader();
            while (r.Read())
            {
                queue.Enqueue(Convert.ToInt32(r[0]));
            }
        }

        return result;
    }

    /// <summary>Полученное субъектом в сделках блока: неотрицательные объекты прихода операций сделок.</summary>
    private static List<int> DealReceivedOf(OleDbConnection conn, OleDbTransaction tx, int blockId, int subj)
    {
        var ids = new List<int>();
        using var cmd = new OleDbCommand(
            $"SELECT DISTINCT o.[ID], {Measures.ColumnsSql("o")} FROM (([Объекты] AS o INNER JOIN [Группы] AS g ON g.[Объект] = o.[ID]) "
            + "INNER JOIN [Фаза] AS f ON g.[Фаза] = f.[ID]) INNER JOIN [Операции] AS op ON f.[Операция] = op.[ID] "
            + $"WHERE op.[Блок] = {blockId} AND f.[Расход] = False AND op.[Номер операции] IN ({DealOps}) AND o.[Субъект] = {subj}",
            conn, tx);
        using var r = cmd.ExecuteReader();
        while (r.Read())
        {
            if (!Amounts.Read(r).AnyNegative)
            {
                ids.Add(Convert.ToInt32(r["ID"]));
            }
        }

        return ids.OrderBy(x => x).ToList();
    }

    /// <summary>
    /// Живые плановые неотрицательные преемники обязательства: само (живое) либо его продолжения – авто-соединение (20),
    /// остаток частичной актуализации (10), разрезание (3, 4), изменение (9). Исполненное (фактическое) – не адресат.
    /// </summary>
    private static List<int> LivePlannedSuccessors(OleDbConnection conn, OleDbTransaction tx, int id)
    {
        var result = new List<int>();
        var seen = new HashSet<int>();
        var queue = new Queue<int>();
        queue.Enqueue(id);
        while (queue.Count > 0 && seen.Count < 200)
        {
            var cur = queue.Dequeue();
            if (!seen.Add(cur) || ReadLaborRow(conn, tx, cur) is not { } row || !row.Planned || row.Amounts.AnyNegative)
            {
                continue;
            }

            if (!row.Departed)
            {
                result.Add(cur);
                continue;
            }

            using var cmd = new OleDbCommand(
                "SELECT g2.[Объект], op.[Номер операции], o2.[Объект] FROM (((([Группы] AS g INNER JOIN [Фаза] AS f ON g.[Фаза] = f.[ID]) "
                + "INNER JOIN [Операции] AS op ON f.[Операция] = op.[ID]) "
                + "INNER JOIN [Фаза] AS f2 ON f2.[Операция] = op.[ID]) INNER JOIN [Группы] AS g2 ON g2.[Фаза] = f2.[ID]) "
                + "INNER JOIN [Объекты] AS o2 ON g2.[Объект] = o2.[ID] "
                + $"WHERE g.[Объект] = {cur} AND f.[Расход] = True AND f2.[Расход] = False "
                + $"AND op.[Номер операции] IN (3, 4, 9, 10, 20, {OperationLabor.Operation})", conn, tx);
            using var r = cmd.ExecuteReader();
            while (r.Read())
            {
                // Акт «Начислить труд» (34; с 16.10.2026 им переносится и труд сделок) – построчный: преемник того же названия.
                if (Convert.ToInt32(r[1]) == OperationLabor.Operation && Convert.ToInt32(r[2]) != row.ObjRef)
                {
                    continue;
                }

                queue.Enqueue(Convert.ToInt32(r[0]));
            }
        }

        return result;
    }

    /// <summary>
    /// Доли Труд между адресатами: ПОРОВНУ ПО НАЗВАНИЯМ (решение пользователя, 10.10.2026), внутри названия – по величине.
    /// Сумма долей – в точности целое (последней – остаток, см. WorkTimeRule.Split).
    /// </summary>
    private static Labor[] SharesByNames(OleDbConnection conn, OleDbTransaction tx, IReadOnlyList<int> targets, Labor work)
    {
        var rows = targets.Select(t => ReadLaborRow(conn, tx, t)).ToList();
        var names = rows.Select(r => r?.ObjRef ?? 0).Distinct().ToList();
        var byName = Labor.Split(work, Enumerable.Repeat(1d, names.Count).ToList());
        var result = new Labor[targets.Count];
        for (var n = 0; n < names.Count; n++)
        {
            var idx = Enumerable.Range(0, targets.Count).Where(i => (rows[i]?.ObjRef ?? 0) == names[n]).ToList();
            var within = Labor.Split(byName[n], idx.Select(i => rows[i]?.Amounts.WorkWeight ?? 0d).ToList());
            for (var k = 0; k < idx.Count; k++)
            {
                result[idx[k]] = within[k];
            }
        }

        return result;
    }
}
