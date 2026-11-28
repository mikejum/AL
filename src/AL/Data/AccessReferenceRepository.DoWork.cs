using System.Data.OleDb;
using System.Text.Json;
using AL.Services;

namespace AL.Data;

/// <summary>Орудие «Выполнить работу»: сколько труда оно отдаёт и до какого срока резервировать (null – не нужно). Периода нет
/// (решение пользователя, 15.10.2026).</summary>
public sealed record WorkToolInput(int ToolId, double Work, DateTime? ReserveUntil = null);

/// <summary>Выплата работнику: деньги (живой объект) и сумма.</summary>
public sealed record WorkPayment(int WorkerId, int MoneyId, decimal Amount);

/// <summary>Всё, что пишет «Выполнить работу» (см. AccessReferenceRepository.DoWork).</summary>
public sealed record WorkDoneInput(
    int SubjectId,
    IReadOnlyList<WorkToolInput> Tools,
    IReadOnlyList<int> Targets,
    IReadOnlyList<WorkPayment> Payments,
    ExchangeSideInput Side,
    DateTime WorkMoment);

/// <summary>
/// «15. ВЫПОЛНИТЬ РАБОТУ» (задание пользователя, 08.10.2026; этап 3) – вместо «Отработать самому», «Выплатить зарплату» и
/// «Начислить амортизацию». ОДИН БЛОК С ДЕЙСТВИЕМ 21:
/// а) резервирование орудий, ещё не зарезервированных необязательством (только при включённом резервировании): служебное
///    «Удалить» будущим сроком (14, плановая) – необязательство на всё орудие, и пара резерва (PairReserveByIds);
/// б) выплаты работникам – КАЖДАЯ ОТДЕЛЬНОЙ ПЕРЕДАЧЕЙ (11; решение пользователя: одновременной передачи многим нет), текущим
///    моментом – деньги уходят, будущим – отрицательное обязательство;
/// в) труд – ОДНОЙ пользовательской операцией «Начислить труд» (34) со свойствами операции: орудиям Ов += доля, предметам Пв +=
///    доля (решение пользователя, 15.10.2026; прежде – операции на каждый объект и периоды у вещей);
/// г) Труд выплаченных денег – работнику.
/// РАСПРЕДЕЛЕНИЕ (решения пользователя, 10.10.2026): работа – ОДНО ЧИСЛО Труд; окно делит его ПОРОВНУ ПО НАЗВАНИЯМ и между
/// орудиями (люди и вещи равны), и между предметами (внутри названия – по величине); «много ко многим» разрешено. Предметы –
/// и плановые объекты, в том числе обязательства и необязательства; орудия – только фактические.
/// </summary>
public sealed partial class AccessReferenceRepository
{
    /// <summary>Код действия блока «Выполнить работу» (см. OperationAction).</summary>
    public const int DoWorkAction = 21;

    /// <summary>Случай служебного «Удалить» резервирования орудия (см. DefaultsViewModel).</summary>
    public const string ToolReserveCase = "Резервирование орудия";

    /// <inheritdoc />
    public IReadOnlyDictionary<int, int> SubjectsOfObjects(IReadOnlyList<int> objectIds)
    {
        var result = new Dictionary<int, int>();
        if (objectIds.Count == 0)
        {
            return result;
        }

        using var conn = OpenConnection();
        using var cmd = new OleDbCommand(
            $"SELECT o.[ID], so.[{ObjectTraits.SubjectLink}] FROM [Объекты] AS o INNER JOIN [{ObjectTraits.Table}] AS so "
            + $"ON o.[Объект] = so.[ID] WHERE o.[ID] IN ({string.Join(",", objectIds)}) AND so.[{ObjectTraits.SubjectLink}] IS NOT NULL", conn);
        using var r = cmd.ExecuteReader();
        while (r.Read())
        {
            if (r[1] is not (null or DBNull) && Convert.ToInt32(r[1]) > 0)
            {
                result[Convert.ToInt32(r[0])] = Convert.ToInt32(r[1]);
            }
        }

        return result;
    }

    /// <inheritdoc />
    public void PerformWork(WorkDoneInput input, IReadOnlyList<double> targetShares, int? replacesOperationId = null)
    {
        if (input.Tools.Count == 0 || input.Targets.Count == 0)
        {
            throw new InvalidOperationException("Не выбраны орудия или предметы труда.");
        }

        if (replacesOperationId.HasValue && !ReserveEnabled && input.Tools.Any(tool => tool.ReserveUntil.HasValue))
        {
            throw new InvalidOperationException("Для замены операции с резервом орудий необходимо включить резервирование.");
        }


        var side = input.Side;
        var regDate = Sec(side.RegistrationDate);
        var opTime = Sec(side.OperationTime);
        var workTime = Sec(input.WorkMoment);
        var planned = opTime > regDate;

        var step = "старт";
        using var conn = OpenConnection();
        using var tx = BeginTx(conn);
        try
        {
            if (replacesOperationId is int original)
            {
                step = "отмена исправляемой операции";
                UndoLatestOperationTx(conn, tx, original, DoWorkAction, input.SubjectId);
            }

            step = "блок";
            var blockId = InsertTx(conn, tx, "Операционные блоки",
                ("Дата регистрации", OleDbType.DBTimeStamp, regDate),
                ("Действие", OleDbType.Integer, DoWorkAction));

            // а) РЕЗЕРВИРОВАНИЕ ОРУДИЙ (только при включённом резервировании – решение пользователя, 08.10.2026).
            // ПЛАНОВЫЕ ОБЪЕКТЫ ОРУДИЯМИ НЕ БЫВАЮТ (решение пользователя, 10.10.2026): окно их не показывает, здесь – страховка.
            step = "проверка орудий";
            using (var chk = new OleDbCommand(
                       $"SELECT COUNT(*) FROM [Объекты] WHERE [ID] IN ({string.Join(",", input.Tools.Select(t => t.ToolId))}) AND [Плановый] = True",
                       conn, tx))
            {
                if (Convert.ToInt32(chk.ExecuteScalar()) > 0)
                {
                    throw new InvalidOperationException("Плановый объект не может быть орудием труда.");
                }
            }

            step = "резервирование орудий";
            var tools = input.Tools.ToDictionary(t => t.ToolId, t => t.ToolId);
            if (ReserveEnabled)
            {
                foreach (var t in input.Tools.Where(t => t.ReserveUntil is not null))
                {
                    ReserveTool(conn, tx, blockId, t.ToolId, Sec(t.ReserveUntil!.Value), regDate);
                    tools[t.ToolId] = LiveSuccessorInBlock(conn, tx, blockId, t.ToolId);
                }
            }

            // б) ВЫПЛАТЫ – каждая отдельной передачей (11) в этот блок.
            step = "выплаты";
            var none = Array.Empty<MergePartInput>();
            // Выплате – свойства РАСХОДА окна (деньги уходят); свойства прихода – акту «Начислить труд», приход выплаты – работника.
            var paySide = side with { IncomePhaseValues = Array.Empty<PhaseValueData>() };
            // Выплаченные деньги по работникам – их Труд переходит к работникам (решения пользователя, 09–10.10.2026).
            var paidMoney = new Dictionary<int, List<int>>();
            foreach (var p in input.Payments.Where(p => p.Amount > 0m))
            {
                var moneyId = LiveSuccessorInBlock(conn, tx, blockId, p.MoneyId);
                var (_, whole) = ReadObjectRefAmounts(conn, tx, moneyId);
                var all = whole.Value(Measures.Sum);
                if (p.Amount > all && !planned)
                {
                    throw new AutoMergeStructureException("Нельзя выплатить больше, чем имеется.");
                }

                var part = new MergePartInput(moneyId, p.Amount >= all, null, null, p.Amount >= all ? null : p.Amount);
                if (planned)
                {
                    ExchangePlannedCore(conn, tx, input.SubjectId, p.WorkerId, new[] { part }, none,
                        paySide, paySide, OperationVerbs.Transfer, UserSettings.Current.MainCurrency, blockId);
                }
                else
                {
                    var payOp = ExchangeObjectsCore(conn, tx, input.SubjectId, p.WorkerId, new[] { part }, none,
                        paySide, paySide, OperationVerbs.Transfer, UserSettings.Current.MainCurrency, blockId);
                    if (!paidMoney.TryGetValue(p.WorkerId, out var list))
                    {
                        paidMoney[p.WorkerId] = list = new List<int>();
                    }

                    list.AddRange(PhaseObjectsTx(conn, tx, payOp, expense: true));
                }
            }

            // в) ЗАРПЛАТА – Труд ВЫПЛАЧЕННЫХ ДЕНЕГ РАБОТНИКУ (решения пользователя, 09–10.10.2026), АКТОМ «НАЧИСЛИТЬ ТРУД» (16.10.2026; прежде –
            // служебным «Изменить»): деньги – орудие (акт встаёт перед их выбытием в выплате; только положительный Труд), объект-субъект
            // работника – предмет. ДО АКТА ТРУДА (решение пользователя, 16.10.2026: доли орудия – «на момент акта»): вложение в работника
            // должно войти в раскладку его работы. Работник в акте труда – его новая версия.
            step = "отработанное время работников по зарплате";
            var moved = new Dictionary<int, int>();   // версии, сменённые актами зарплаты (работник-орудие, работник-предмет)
            foreach (var (worker, money) in paidMoney)
            {
                var made = ConsumeLaborTx(conn, tx, blockId, worker, money, workTime, SalaryCase, "[Авто. Труд выплаченных денег передан работнику]");
                foreach (var key in tools.Keys.ToList())
                {
                    if (made.TryGetValue(tools[key], out var next))
                    {
                        tools[key] = next;
                    }
                }

                foreach (var (from, to) in made)
                {
                    moved[from] = to;
                }
            }

            // г) НАЧИСЛЕНИЕ ТРУДА – ОДНОЙ ПОЛЬЗОВАТЕЛЬСКОЙ ОПЕРАЦИЕЙ «НАЧИСЛИТЬ ТРУД» (34) со свойствами операции (решение пользователя,
            // 15.10.2026; прежде – «Изменить» на каждый предмет и служебное «Изменить» на каждое орудие, у вещи – на каждый промежуток
            // периода): орудиям Ов += их доля, предметам Пв += их доля. Периода нет – работа по фактически отработанному времени.
            step = "начисление труда";
            var (workOperation, _) = AccrueLaborTx(conn, tx, blockId, workTime, creation: 0, input.SubjectId,
                string.IsNullOrWhiteSpace(side.Comment) ? null : side.Comment.Trim(), side.OperationValues,
                input.Tools.Select(t => (tools[t.ToolId], WorkTimeRule.Round(t.Work) ?? 0d)).ToList(),
                input.Targets.Select((id, i) => (moved.GetValueOrDefault(id, id), WorkTimeRule.Round(targetShares[i]) ?? 0d)).ToList(),
                side.ExpensePhaseValues, side.IncomePhaseValues);

            var selected = new WorkCorrectionInputs(input.Tools, input.Targets,
                input.Payments.Where(p => p.Amount > 0m).ToArray(), opTime);
            if (workOperation == 0)
            {
                using var firstPayment = new OleDbCommand(
                    "SELECT MIN([ID]) FROM [Операции] WHERE [Блок] = ? AND [Создание] = 0", conn, tx);
                firstPayment.Parameters.Add("?", OleDbType.Integer).Value = blockId;
                workOperation = ToIntOrNull(firstPayment.ExecuteScalar()) ?? 0;
            }

            using (var save = new OleDbCommand("UPDATE [Операции] SET [Выбранные объекты] = ? WHERE [ID] = ?", conn, tx))
            {
                save.Parameters.Add("?", OleDbType.LongVarWChar).Value = JsonSerializer.Serialize(selected);
                save.Parameters.Add("?", OleDbType.Integer).Value = workOperation;
                save.ExecuteNonQuery();
            }

            AutoReserveOfBlock(conn, tx, blockId);
            CommitTx(conn, tx);
        }
        catch (Exception ex)
        {
            try { tx.Rollback(); } catch { /* уже откачена */ }
            throw ex is AutoMergeStructureException
                ? new AutoMergeStructureException(ex.Message)
                : StepError(step, ex);
        }
    }

    /// <summary>
    /// Зарезервировать орудие под необязательство до срока: служебное «Удалить» будущим сроком (14, плановая) – отрицательный
    /// плановый объект без контрагента на всё орудие – и пара резерва с самим орудием.
    /// </summary>
    private void ReserveTool(OleDbConnection conn, OleDbTransaction tx, int blockId, int toolId, DateTime until, DateTime regDate)
    {
        if (until <= regDate)
        {
            throw new AutoMergeStructureException("Срок выбытия орудия – в будущем.");
        }

        int subj, objRef;
        bool composite, complex;
        Amounts amounts;
        using (var cmd = new OleDbCommand(
                   $"SELECT [Субъект], [Объект], {ObjectTraits.CompositeOfObjectSql()}, {ObjectTraits.ComplexOfObjectSql()}, "
                   + $"{Measures.ColumnsSql()} FROM [Объекты] WHERE [ID] = ?", conn, tx))
        {
            cmd.Parameters.Add("?", OleDbType.Integer).Value = toolId;
            using var r = cmd.ExecuteReader();
            r.Read();
            subj = Convert.ToInt32(r["Субъект"]);
            objRef = Convert.ToInt32(r["Объект"]);
            composite = r["Составной"] is not (null or DBNull) && Convert.ToBoolean(r["Составной"]);
            complex = r["Сложный"] is not (null or DBNull) && Convert.ToBoolean(r["Сложный"]);
            amounts = Amounts.Read(r);
        }

        var neg = Amounts.Empty;
        foreach (var m in Measures.All.Where(m => !m.IsPiece))
        {
            neg = neg.With(m, amounts.Value(m) > 0m ? -amounts.Value(m) : null);
        }

        if (IsPieceFormatTx(conn, tx, objRef, amounts))
        {
            neg = neg.With(Measures.Qty, -Math.Max(1m, amounts.Value(Measures.Qty)));
        }

        var opId = InsertTx(conn, tx, "Операции",
            ("Блок", OleDbType.Integer, blockId),
            ("Номер операции", OleDbType.Integer, 14),
            ("Создание", OleDbType.Integer, 1),
            ("Плановая", OleDbType.Boolean, true),
            ("Комментарий", OleDbType.LongVarWChar,
                OperationDefaults.ForService(14, ToolReserveCase, "[Авто. Орудие труда зарезервировано до срока выбытия]")));
        var income = InsertTx(conn, tx, "Фаза", ("Операция", OleDbType.Integer, opId), ("Расход", OleDbType.Boolean, false));
        var negId = InsertTx(conn, tx, "Объекты", ObjectFields(neg,
            ("Субъект", OleDbType.Integer, subj),
            ("Объект", OleDbType.Integer, objRef),
            ("Дата создания", OleDbType.DBTimeStamp, until),
            ("Составной", OleDbType.Boolean, composite),
            ("Сложный", OleDbType.Boolean, complex),
            ("Плановый", OleDbType.Boolean, true)));
        InsertRowTx(conn, tx, "Группы", ("Фаза", OleDbType.Integer, income), ("Объект", OleDbType.Integer, negId));
        PairReserveByIds(conn, tx, blockId, negId, toolId);
    }

    /// <summary>
    /// Живой преемник объекта в блоке: выбыл служебной операцией блока (9 – копия с резервом, 3/4 – отделение части,
    /// 20 – соединение) – тот приход операции, что того же названия и жив; иначе – сам объект.
    /// </summary>
    private static int LiveSuccessorInBlock(OleDbConnection conn, OleDbTransaction tx, int blockId, int id)
    {
        for (var guard = 0; guard < 50; guard++)
        {
            int objRef;
            using (var src = new OleDbCommand("SELECT [Объект], [Дата выбытия] FROM [Объекты] WHERE [ID] = ?", conn, tx))
            {
                src.Parameters.Add("?", OleDbType.Integer).Value = id;
                using var r = src.ExecuteReader();
                if (!r.Read() || r[1] is null or DBNull)
                {
                    return id;   // жив – он и есть
                }

                objRef = Convert.ToInt32(r[0]);
            }

            // ⚠️ КЛЮЧИ – ЧИСЛАМИ В ТЕКСТЕ (целые, подстановка безопасна): три параметра, один во вложенном запросе, Access
            // связывал не по порядку, и запрос молча не находил ничего (тест 182 «г»).
            using var cmd = new OleDbCommand(
                "SELECT TOP 1 o.[ID] FROM (([Объекты] AS o INNER JOIN [Группы] AS g ON g.[Объект] = o.[ID]) "
                + "INNER JOIN [Фаза] AS f ON g.[Фаза] = f.[ID]) INNER JOIN [Операции] AS op ON f.[Операция] = op.[ID] "
                + $"WHERE op.[Блок] = {blockId} AND f.[Расход] = False AND o.[Объект] = {objRef} AND o.[Дата выбытия] IS NULL "
                + "AND (o.[Плановый] = False OR o.[Плановый] IS NULL) "
                + "AND op.[ID] IN (SELECT f2.[Операция] FROM [Фаза] AS f2 INNER JOIN [Группы] AS g2 ON g2.[Фаза] = f2.[ID] "
                + $"WHERE f2.[Расход] = True AND g2.[Объект] = {id}) ORDER BY o.[ID] DESC", conn, tx);
            if (cmd.ExecuteScalar() is not { } v || v is DBNull)
            {
                return id;
            }

            id = Convert.ToInt32(v);
        }

        return id;
    }
}
