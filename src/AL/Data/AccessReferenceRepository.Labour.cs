using System.Data.OleDb;

namespace AL.Data;

/// <summary>
/// «РАБОТА ВЫПОЛНЕНА» – ТРУД ТЕКУЩЕГО СУБЪЕКТА (задание пользователя, 08.10.2026, п. 4; Труд – 10.10.2026): время, которое
/// пользователь вписал в действии (строка «Работа выполнена», записи «Добавить»), – трудовое воздействие текущего субъекта:
/// орудие – объект-субъект (название, связанное с субъектом полем «Субъект» эталона), предметы – итоги действия.
///
/// С 15.10.2026 (решение пользователя) ДЕЙСТВИЕ НИЧЕГО НЕ НАЧИСЛЯЕТ: места записи только ОТМЕЧАЮТ воздействие
/// (<see cref="CreditLabour"/>), а общий шаг конца блока (<see cref="WriteLabourOfBlock"/> в AutoReserveOfBlock) пишет ОДНУ
/// операцию «Начислить труд» (34) на субъекта: объект-субъект – Ов += всё время, предметы – Пв += своё (к этому шагу они уже
/// авто-соединены). Отметки расходуются – конец блока зовут и ядра сделок, раньше окончания действия.
/// Субъекта-объекта нет (чужой, или не заведён) – начисляются только предметы.
/// </summary>
public sealed partial class AccessReferenceRepository
{
    /// <summary>Отметить: субъект <paramref name="subjectId"/> вложил <paramref name="work"/> Рв в объект <paramref name="targetId"/>.</summary>
    private static void CreditLabour(OleDbTransaction tx, int subjectId, int targetId, double work)
    {
        if (subjectId <= 0 || targetId <= 0 || WorkTimeRule.Units(work) <= 0L)
        {
            return;
        }

        MemoryOf(tx).Labour.Add((subjectId, targetId, work));
    }

    /// <summary>Записать отмеченные воздействия: на субъекта – одна операция «Начислить труд» (34). Возвращает преемников предметов и орудий.</summary>
    private Dictionary<int, int> WriteLabourOfBlock(OleDbConnection conn, OleDbTransaction tx, int blockId)
    {
        var memory = MemoryOf(tx);
        var successors = new Dictionary<int, int>();
        if (blockId <= 0 || memory.Labour.Count == 0)
        {
            return successors;
        }

        var credits = memory.Labour.ToList();
        memory.Labour.Clear();

        var registered = Sec(BlockRegistrationOf(conn, tx, blockId));
        foreach (var bySubject in credits.GroupBy(c => c.Subject))
        {
            // ПРЕДМЕТЫ – итоги авто-соединения, живые к концу блока; время по каждому. Предмет, выбывший к концу блока, начисления не
            // получает – его новой версии быть не может (передача с «Работой выполнена» начисляет до передачи сама, AddWorkToGivenTx).
            var targets = bySubject.GroupBy(c => FinalOfMerge(conn, tx, blockId, c.Target))
                .Select(g => (Id: g.Key, Hours: WorkTimeRule.Round(g.Sum(c => c.Work)) ?? 0d))
                .Where(t => WorkTimeRule.Units(t.Hours) > 0L && ReadLaborRow(conn, tx, t.Id) is { Departed: false })
                .ToList();
            if (targets.Count == 0)
            {
                continue;
            }

            // МОМЕНТ – ПОЯВЛЕНИЕ ИТОГОВ ДЕЙСТВИЯ (их «Дата создания» – момент операции; у действия «задним числом» регистрация
            // позже), у плановых – регистрация.
            var moment = targets.Select(t => FactCreatedTx(conn, tx, t.Id)).Where(d => d is not null).Select(d => d!.Value)
                .DefaultIfEmpty(registered).Max();

            // ОРУДИЕ – ВЫБРАННОЕ В ПОЛЕ «ОРУДИЕ:» (задание пользователя, 27.10.2026; LabourTool), если оно в наличии; иначе –
            // ОБЪЕКТ-СУБЪЕКТ. Его нет (чужой, не заведён) – начисляются только предметы.
            var hours = WorkTimeRule.Round(targets.Sum(t => t.Hours)) ?? 0d;
            var chosen = LabourTool.EffectiveObjectId;
            var toolRow = chosen is int id ? ReadLaborRow(conn, tx, id) : null;
            if (chosen is int original && toolRow is { Departed: true })
            {
                chosen = LiveSuccessorInBlock(conn, tx, blockId, original);
                if (chosen != original)
                    toolRow = ReadLaborRow(conn, tx, chosen.Value);
            }
            var tools = chosen is int live && toolRow is { Departed: false }
                ? new[] { (live, hours) }
                : SubjectObjectRefOf(conn, tx, bySubject.Key) is int objRef && LiveSubjectObjectOf(conn, tx, objRef) is int toolId
                ? new[] { (toolId, hours) }
                : Array.Empty<(int, double)>();
            var (opId, made) = AccrueLaborTx(conn, tx, blockId, moment, creation: 1, bySubject.Key,
                AL.Services.OperationDefaults.ForService(OperationLabor.Operation, AccrualCase, "[Авто. Начислен труд]"),
                null, tools, targets);
            memory.LabourOps.Add(opId);
            foreach (var (from, to) in made)
            {
                successors[from] = to;
            }
        }

        return successors;
    }

    /// <summary>«Дата создания» фактического объекта (у планового – null: его дата – срок).</summary>
    private static DateTime? FactCreatedTx(OleDbConnection conn, OleDbTransaction tx, int objectId)
    {
        using var cmd = new OleDbCommand("SELECT [Дата создания], [Плановый] FROM [Объекты] WHERE [ID] = ?", conn, tx);
        cmd.Parameters.Add("?", OleDbType.Integer).Value = objectId;
        using var r = cmd.ExecuteReader();
        return r.Read() && r[0] is DateTime d && !(r[1] is not (null or DBNull) && Convert.ToBoolean(r[1])) ? d : null;
    }

    /// <summary>Случай служебного «Начислить труд» (34): «Работа выполнена» действия (решение пользователя, 15.10.2026).</summary>
    public const string AccrualCase = "Начисление труда";

    /// <summary>
    /// «НАЧИСЛИТЬ ТРУД» (34) – ОДНА ОПЕРАЦИЯ НА АКТ (решения пользователя, 15.10.2026; см. OperationLabor): орудия и предметы выбывают
    /// (расход) и возвращаются такими же (приход) построчно – орудиям Ов += часы, предметам Пв += часы; резерв – на преемника.
    /// <paramref name="creation"/>: 1 – служебная («Работа выполнена» действий), 0 – пользовательская («Выполнить работу», со
    /// свойствами операции). Возвращает операцию и преемников: прежний объект → новый.
    /// ОРУДИЕ, УЖЕ ВЫБЫВШЕЕ В ЭТОМ БЛОКЕ (сделка, выплата – решение пользователя, 16.10.2026: перенос труда в них – актом): акт встаёт
    /// перед выбытием – орудие выбывает в акте моментом своего выбытия, а строка выбывшей операции переводится на его преемника (тот и
    /// выбывает в ней). Транзакция открыта – прежняя запись не переписывается, а дописывается в правильном порядке. Предмет – только живой.
    /// </summary>
    private (int OperationId, Dictionary<int, int> Successors) AccrueLaborTx(OleDbConnection conn, OleDbTransaction tx, int blockId,
        DateTime moment, int creation, int initiator, string? comment, IReadOnlyList<PhaseValueData>? operationValues,
        IReadOnlyList<(int Id, double Hours)> tools, IReadOnlyList<(int Id, double Hours)> targets,
        IReadOnlyList<PhaseValueData>? expenseValues = null, IReadOnlyList<PhaseValueData>? incomeValues = null)
    {
        // ОДИН ОБЪЕКТ – ОДНА СТРОКА (ошибка пользователя, 19.10.2026: «Я сам» переместил себя с «Работой выполнена» – объект-субъект был и
        // орудием, и предметом, вошёл в акт дважды и вышел двумя объектами). Орудие и предмет сразу: Ов и Пв растут на одном объекте.
        var rows = tools.Select(t => (t.Id, Delta: -t.Hours))
            .Concat(targets.Select(t => (t.Id, Delta: t.Hours)))
            .Where(r => r.Id > 0 && WorkTimeRule.Units(r.Delta) != 0L)
            .GroupBy(r => r.Id)
            .Select(g => (Id: g.Key, Deltas: g.Select(r => r.Delta).ToList()))
            .ToList();
        var successors = new Dictionary<int, int>();
        if (rows.Count == 0)
        {
            return (0, successors);
        }

        var gone = rows.Where(r => r.Deltas.Any(d => d < 0d)).Select(r => (r.Id, Gone: DepartedInBlockTx(conn, tx, blockId, r.Id)))
            .Where(x => x.Gone is not null).ToDictionary(x => x.Id, x => x.Gone!.Value);
        var sources = rows.Select(r => (r.Id, r.Deltas, S: gone.TryGetValue(r.Id, out var g)
            ? ReadForSuccessor(conn, tx, r.Id, g.At) : ReadForSuccessor(conn, tx, r.Id, moment, mustLive: true))).ToList();
        var opId = InsertTx(conn, tx, "Операции",
            ("Блок", OleDbType.Integer, blockId),
            ("Номер операции", OleDbType.Integer, OperationLabor.Operation),
            ("Создание", OleDbType.Integer, creation),
            ("Инициатор", OleDbType.Integer, initiator > 0 ? initiator : sources[0].S.Subj),
            ("Плановая", OleDbType.Boolean, false),
            ("Комментарий", OleDbType.LongVarWChar, string.IsNullOrEmpty(comment) ? DBNull.Value : comment));
        if (operationValues is { Count: > 0 })
        {
            WriteOperationValues(conn, tx, "Значения операции", opId, operationValues);
        }

        // ПОСТРОЧНО: строки расхода и прихода – одним порядком (по нему пары «было – стало» читают все обходы).
        var expense = InsertTx(conn, tx, "Фаза", ("Операция", OleDbType.Integer, opId), ("Расход", OleDbType.Boolean, true));
        // Свойства фаз – у пользовательского акта («Выполнить работу», ошибка пользователя, 20.10.2026: их не было).
        if (expenseValues is { Count: > 0 })
        {
            WritePhaseValues(conn, tx, "Значения фазы", expense, expenseValues);
        }

        foreach (var (id, _, s) in sources)
        {
            InsertRowTx(conn, tx, "Группы", ("Фаза", OleDbType.Integer, expense), ("Объект", OleDbType.Integer, id));
            SetDeparted(conn, tx, "Объекты", id, s.At);
        }

        var income = InsertTx(conn, tx, "Фаза", ("Операция", OleDbType.Integer, opId), ("Расход", OleDbType.Boolean, false));
        if (incomeValues is { Count: > 0 })
        {
            WritePhaseValues(conn, tx, "Значения фазы", income, incomeValues);
        }

        foreach (var (id, deltas, s) in sources)
        {
            var newId = InsertSuccessor(conn, tx, s, deltas.Aggregate(s.Work, (w, d) => w + d));
            InsertRowTx(conn, tx, "Группы", ("Фаза", OleDbType.Integer, income), ("Объект", OleDbType.Integer, newId));
            if (gone.TryGetValue(id, out var g))
            {
                // Выбывшее в блоке: выбывает преемник – строка той операции переводится на него.
                using var repoint = new OleDbCommand("UPDATE [Группы] SET [Объект] = ? WHERE [ID] = ?", conn, tx);
                repoint.Parameters.Add("?", OleDbType.Integer).Value = newId;
                repoint.Parameters.Add("?", OleDbType.Integer).Value = g.GroupRow;
                repoint.ExecuteNonQuery();
                SetDeparted(conn, tx, "Объекты", newId, g.At);
            }
            else
            {
                RepointReserve(conn, tx, id, newId);
            }

            successors[id] = newId;
        }

        return (opId, successors);
    }

    /// <summary>Объект выбыл операцией этого блока: момент выбытия и строка «Группы» той операции (null – жив либо выбыл не здесь).</summary>
    private static (DateTime At, int GroupRow)? DepartedInBlockTx(OleDbConnection conn, OleDbTransaction tx, int blockId, int objectId)
    {
        using var cmd = new OleDbCommand(
            "SELECT TOP 1 o.[Дата выбытия], g.[ID] FROM (([Объекты] AS o INNER JOIN [Группы] AS g ON g.[Объект] = o.[ID]) "
            + "INNER JOIN [Фаза] AS f ON g.[Фаза] = f.[ID]) INNER JOIN [Операции] AS op ON f.[Операция] = op.[ID] "
            + $"WHERE o.[ID] = {objectId} AND f.[Расход] = True AND op.[Блок] = {blockId} AND o.[Дата выбытия] IS NOT NULL", conn, tx);
        using var r = cmd.ExecuteReader();
        return r.Read() && r[0] is DateTime at ? (at, Convert.ToInt32(r[1])) : null;
    }

    /// <summary>Объект, выбывающий служебной операцией и возвращающийся таким же: что переписать в преемника и момент выбытия.</summary>
    private readonly record struct SuccessorSource(int Subj, int ObjRef, bool Composite, bool Complex, bool Planned, Amounts A,
        int? Contra, DateTime Created, int? Inherits, Labor Work, DateTime At);

    private static SuccessorSource ReadForSuccessor(OleDbConnection conn, OleDbTransaction tx, int sourceId, DateTime moment,
        bool mustLive = false)
    {
        using var cmd = new OleDbCommand(
            $"SELECT [Субъект], [Объект], {ObjectTraits.CompositeOfObjectSql()}, {ObjectTraits.ComplexOfObjectSql()}, "
            + $"[Плановый], {Measures.ColumnsSql()}, [Контрагент], [Дата создания], [Наследует], [Дата выбытия], {Labor.ColumnsSql()} "
            + "FROM [Объекты] WHERE [ID] = ?", conn, tx);
        cmd.Parameters.Add("?", OleDbType.Integer).Value = sourceId;
        using var r = cmd.ExecuteReader();
        if (!r.Read())
        {
            throw new InvalidOperationException("Объект, на который относится трудовое время, не обнаружен.");
        }

        if (mustLive && r["Дата выбытия"] is not (null or DBNull))
        {
            throw new InvalidOperationException("Один из объектов, на которые относится трудовое время, уже выбыл. Операция невозможна.");
        }

        var planned = r["Плановый"] is not (null or DBNull) && Convert.ToBoolean(r["Плановый"]);
        var created = r["Дата создания"] is DateTime c ? c : moment;
        // Момент – не раньше появления объекта; у ПЛАНОВОГО «Дата создания» – срок: он и остаётся.
        return new SuccessorSource(Convert.ToInt32(r["Субъект"]), Convert.ToInt32(r["Объект"]),
            r["Составной"] is not (null or DBNull) && Convert.ToBoolean(r["Составной"]),
            r["Сложный"] is not (null or DBNull) && Convert.ToBoolean(r["Сложный"]),
            planned, Amounts.Read(r), ToIntOrNull(r["Контрагент"]), created, ToIntOrNull(r["Наследует"]), Labor.Read(r),
            planned || moment >= created ? moment : created);
    }

    private int InsertSuccessor(OleDbConnection conn, OleDbTransaction tx, SuccessorSource s, Labor labor)
        => InsertTx(conn, tx, "Объекты", ObjectFields(s.A,
            ("Субъект", OleDbType.Integer, s.Subj),
            ("Объект", OleDbType.Integer, s.ObjRef),
            ("Дата создания", OleDbType.DBTimeStamp, s.Planned ? s.Created : s.At),
            (WorkTimeRule.Column, OleDbType.Double, labor),
            ("Составной", OleDbType.Boolean, s.Composite),
            ("Сложный", OleDbType.Boolean, s.Complex),
            ("Плановый", OleDbType.Boolean, s.Planned),
            ("Наследует", OleDbType.Integer, s.Inherits),
            ("Контрагент", OleDbType.Integer, s.Contra)));

    /// <summary>Случай служебного «Начислить труд» (34): Труд потреблённого – потребителю (решение пользователя, 16.10.2026).</summary>
    public const string ConsumptionCase = "Потребление";

    /// <summary>Случаи служебного «Начислить труд» (34) – переносы труда в сделках и зарплате (решение пользователя, 16.10.2026).</summary>
    public const string ExchangeCase = "Обмен";

    public const string SalaryCase = "Зарплата";

    public const string ObligationCase = "Обязательство";

    /// <summary>Момент акта переноса: появление фактических адресатов, иначе регистрация блока (как у «Работы выполнена»).</summary>
    private static DateTime MomentOfTargets(OleDbConnection conn, OleDbTransaction tx, int blockId, IEnumerable<int> targets)
        => targets.Select(t => FactCreatedTx(conn, tx, t)).Where(d => d is not null).Select(d => d!.Value)
            .DefaultIfEmpty(Sec(BlockRegistrationOf(conn, tx, blockId))).Max();

    /// <summary>
    /// ПОТРЕБЛЁННОЕ ВОЗДЕЙСТВУЕТ НА ПОТРЕБИТЕЛЯ ПЕРЕД ВЫБЫТИЕМ (решения пользователя, 15–16.10.2026): одним актом «Начислить труд»
    /// (34) в том же блоке – вещи орудиями (Ов += их Труд, Труд = 0), объект-субъект потребителя предметом (Пв += сумма); так связь
    /// «Ов – Пв» видна обходам. ТОЛЬКО ПОЛОЖИТЕЛЬНЫЙ ТРУД (16.10.2026): Пв > Ов – вещь отдаёт разницу, отрицательный Труд уходит с
    /// вещью, как при «Удалить» (там ничего не пишется). Тем же шагом – безвозмездное получение работником. Объекта-субъекта нет –
    /// вещи всё равно отдают Труд. Возвращает преемников вещей (они и выбывают).
    /// </summary>
    private Dictionary<int, int> ConsumeLaborTx(OleDbConnection conn, OleDbTransaction tx, int blockId, int consumerId,
        IReadOnlyList<int> things, DateTime moment, string caseName = ConsumptionCase,
        string fallback = "[Авто. Труд потреблённого передан потребителю]")
        => TransferLaborTx(conn, tx, blockId, things,
            SubjectObjectRefOf(conn, tx, consumerId) is int objRef && LiveSubjectObjectOf(conn, tx, objRef) is int eater
                ? new[] { eater } : Array.Empty<int>(),
            moment, caseName, fallback);

    /// <summary>
    /// ПЕРЕНОС ТРУДА – АКТОМ «НАЧИСЛИТЬ ТРУД» (34; решение пользователя, 16.10.2026: всякое движение труда без вещественной связи –
    /// акт, чтобы цепочка «Ов – Пв» не рвалась; «Модель AL», Ф18.10, Т9). Вещи – орудия: каждая отдаёт свой ПОЛОЖИТЕЛЬНЫЙ Труд
    /// (Ов += Труд); адресаты – предметы: сумма поровну по названиям, внутри названия – по величине (Пв += доля). Вещь, уже выбывшая
    /// в этом блоке (сделка, выплата), – акт встаёт перед её выбытием (см. AccrueLaborTx). Адресатов нет – вещи всё равно отдают
    /// Труд (потребитель без объекта-субъекта). Возвращает преемников вещей.
    /// </summary>
    private Dictionary<int, int> TransferLaborTx(OleDbConnection conn, OleDbTransaction tx, int blockId, IReadOnlyList<int> things,
        IReadOnlyList<int> targets, DateTime moment, string caseName, string fallback)
    {
        var tools = things.Distinct().Select(id => (Id: id, Hours: ReadLabor(conn, tx, id).Work))
            .Where(t => WorkTimeRule.Units(t.Hours) > 0L).ToList();
        if (blockId <= 0 || tools.Count == 0)
        {
            return new Dictionary<int, int>();
        }

        var total = WorkTimeRule.Round(tools.Sum(t => t.Hours)) ?? 0d;
        var to = targets.Distinct().ToList();
        var shares = to.Count == 0 ? Array.Empty<Labor>() : SharesByNames(conn, tx, to, Labor.Of(total));
        var (opId, made) = AccrueLaborTx(conn, tx, blockId, moment, creation: 1, initiator: 0,   // инициатор – хозяин вещей
            AL.Services.OperationDefaults.ForService(OperationLabor.Operation, caseName, fallback),
            null, tools, to.Select((id, i) => (id, shares[i].Consumed)).ToList());
        MemoryOf(tx).LabourOps.Add(opId);   // сверка субъектного формата эту операцию не считает
        MemoryOf(tx).TransferLaborOps.Add(opId);   // перенос труда статей не ставит (решение пользователя, 22.10.2026)
        return made;
    }

    /// <summary>
    /// ДЕЙСТВИЕ БЛОКА, ГДЕ РОДИЛСЯ ПЛАН (16.10.2026; прежде – только «из зарплаты»): сквозь остатки изъятия части и актуализации
    /// (3, 4, 10) и авто-соединения (20) – к блоку происхождения. 0 – не найдено.
    /// </summary>
    private static int PlanOriginAction(OleDbConnection conn, OleDbTransaction tx, int planId)
    {
        int? first = null;
        var seen = new HashSet<int>();
        var queue = new Queue<int>();
        queue.Enqueue(planId);
        while (queue.Count > 0 && seen.Count < 200)
        {
            var id = queue.Dequeue();
            if (!seen.Add(id))
            {
                continue;
            }

            int opId, number, action;
            using (var cmd = new OleDbCommand(
                       "SELECT TOP 1 op.[ID], op.[Номер операции], b.[Действие] FROM (([Группы] AS g INNER JOIN [Фаза] AS f "
                       + "ON g.[Фаза] = f.[ID]) INNER JOIN [Операции] AS op ON f.[Операция] = op.[ID]) "
                       + "INNER JOIN [Операционные блоки] AS b ON op.[Блок] = b.[ID] "
                       + $"WHERE g.[Объект] = {id} AND f.[Расход] = False", conn, tx))
            using (var r = cmd.ExecuteReader())
            {
                if (!r.Read())
                {
                    continue;
                }

                opId = Convert.ToInt32(r[0]);
                number = r[1] is null or DBNull ? 0 : Convert.ToInt32(r[1]);
                action = r[2] is null or DBNull ? 0 : Convert.ToInt32(r[2]);
            }

            if (action is DoWorkAction or OperationAction.PaySalary)
            {
                return action;   // хоть один источник – из зарплаты: план из зарплаты (как прежде)
            }

            if (number is not (3 or 4 or 10 or 20))
            {
                first ??= action;
                continue;
            }

            using var prev = new OleDbCommand(
                "SELECT g.[Объект] FROM ([Группы] AS g INNER JOIN [Фаза] AS f ON g.[Фаза] = f.[ID]) "
                + "INNER JOIN [Объекты] AS o ON g.[Объект] = o.[ID] "
                + $"WHERE f.[Операция] = {opId} AND f.[Расход] = True AND o.[Плановый] = True", conn, tx);
            using var pr = prev.ExecuteReader();
            while (pr.Read())
            {
                queue.Enqueue(Convert.ToInt32(pr[0]));
            }
        }

        return first ?? 0;
    }

    /// <summary>Живой фактический объект названия субъекта (null – нет).</summary>
    private static int? LiveSubjectObjectOf(OleDbConnection conn, OleDbTransaction tx, int objRef)
    {
        using var cmd = new OleDbCommand(
            "SELECT TOP 1 [ID] FROM [Объекты] WHERE [Объект] = ? AND [Дата выбытия] IS NULL "
            + "AND ([Плановый] = False OR [Плановый] IS NULL) ORDER BY [ID] DESC", conn, tx);
        cmd.Parameters.Add("?", OleDbType.Integer).Value = objRef;
        return cmd.ExecuteScalar() is { } v and not DBNull ? Convert.ToInt32(v) : null;
    }
}
