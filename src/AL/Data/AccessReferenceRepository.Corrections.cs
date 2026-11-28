using System.Data;
using System.Data.OleDb;
using AL.Services;

namespace AL.Data;

/// <summary>
/// ИСПРАВЛЕНИЕ И ОТМЕНА ОПЕРАЦИЙ.
///
/// Часть общего класса доступа к базе: файл AccessReferenceRepository.cs разросся до
/// пятнадцати тысяч строк, и разбирать в нём что-либо стало нельзя. Деление ПО СМЫСЛУ,
/// а не по размеру: в одной части — одно дело.
/// </summary>
public sealed partial class AccessReferenceRepository
{
    /// <summary>
    /// «Исправить» (Номер операции 16). Исправляются только текстовые характеристики:
    /// комментарий, пользовательские поля операции и фаз. Ни объекты, ни числа не меняются.
    ///
    /// Порядок записи:
    /// 1) создаются новые фазы (по одной на каждую фазу исправляемой операции) с новыми
    ///    значениями, старым фазам в «Актуальность» проставляются ID новых;
    /// 2) создаётся исправленная копия строки операции с новым комментарием и новыми
    ///    значениями полей, старой строке в «Актуальность» проставляется её ID;
    /// 3) заводится сама операция исправления (Номер 16, Создание 0), к которой
    ///    привязываются новые фазы — чтобы исправление было видно в текущих операциях.
    ///
    /// Соответствие «старое → новое» однозначно и хранится в «Актуальности»; исправлять
    /// можно многократно, цепочкой.
    /// </summary>
    public void CorrectOperation(int operationId, string? comment,
        IReadOnlyList<PhaseValueData> operationValues,
        IReadOnlyList<PhaseCorrection> phases,
        string? correctionComment,
        IReadOnlyList<PhaseValueData> correctionOperationValues,
        DateTime? operationTime = null,
        int? initiatorSubjectId = null)
    {
        using var conn = OpenConnection();
        using var tx = BeginTx(conn);
        CorrectOperationTx(conn, tx, operationId, comment, operationValues, phases, correctionComment,
            correctionOperationValues, operationTime, initiatorSubjectId);
        CommitTx(conn, tx);
    }

    public void CorrectOperations(IReadOnlyList<OperationTextCorrection> operations, int initiatorSubjectId)
    {
        using var conn = OpenConnection();
        using var tx = BeginTx(conn);
        int? correctionBlock = null;
        foreach (var operation in operations)
        {
            correctionBlock = CorrectOperationTx(conn, tx, operation.Id, operation.Comment, operation.Values,
                operation.Phases, null, Array.Empty<PhaseValueData>(), null, initiatorSubjectId, correctionBlock);
        }

        CommitTx(conn, tx);
    }

    private int CorrectOperationTx(OleDbConnection conn, OleDbTransaction tx, int operationId, string? comment,
        IReadOnlyList<PhaseValueData> operationValues, IReadOnlyList<PhaseCorrection> phases,
        string? correctionComment, IReadOnlyList<PhaseValueData> correctionOperationValues,
        DateTime? operationTime, int? initiatorSubjectId, int? correctionBlock = null)
    {
        const string TblOperations = "Операции";
        const string TblPhase = "Фаза";
        const string TblPhaseValues = "Значения фазы";
        const string TblOperationValues = "Значения операции";
        const string TblBlocks = "Операционные блоки";

        var step = "старт";

        try
        {
            // Исправляем всегда действующую версию: если запись уже правили, идём по цепочке.
            step = "поиск действующей записи";
            var actualOpId = ResolveActual(conn, tx, TblOperations, operationId);

            step = "чтение операции";
            int blockId;
            int opNumber;
            int opCreation;
            bool planned;
            using (var cmd = new OleDbCommand(
                $"SELECT [Блок], [Номер операции], [Создание], [Плановая] FROM {Q(TblOperations)} WHERE [ID] = ?", conn, tx))
            {
                cmd.Parameters.Add("@id", OleDbType.Integer).Value = actualOpId;
                using var r = cmd.ExecuteReader();
                if (!r.Read())
                {
                    throw new InvalidOperationException("Операция не найдена.");
                }

                blockId = r["Блок"] is null or DBNull ? 0 : Convert.ToInt32(r["Блок"]);
                opNumber = r["Номер операции"] is null or DBNull ? 0 : Convert.ToInt32(r["Номер операции"]);
                // «СОЗДАНИЕ» ПЕРЕНОСИТСЯ. Прежде исправленная копия получала 0 — и служебная
                // операция (все они пишут 1) молча становилась пользовательской: менялись значки,
                // а разделение «взятие части» начинало считаться самостоятельным разрезанием
                // (в классификаторе связей это «доля»). Исправление правит значения, а не природу операции.
                opCreation = r["Создание"] is null or DBNull ? 0 : Convert.ToInt32(r["Создание"]);
                planned = r["Плановая"] is not (null or DBNull) && Convert.ToBoolean(r["Плановая"]);
            }

            if (ReadUndoneOperationBlocks(conn, tx).Contains(blockId))
            {
                throw new InvalidOperationException(UndoneOperationMessage);
            }

            // Правка и отмена блокируют одну и ту же строку блока до фиксации.
            using (var cmd = new OleDbCommand(
                $"UPDATE {Q(TblBlocks)} SET [Блок отмены] = NULL WHERE [ID] = ? AND [Блок отмены] IS NULL", conn, tx))
            {
                cmd.Parameters.Add("@block", OleDbType.Integer).Value = blockId;
                if (cmd.ExecuteNonQuery() != 1)
                {
                    throw new InvalidOperationException(UndoneOperationMessage);
                }
            }

            // (1) Новые фазы с новыми значениями; старые помечаются устаревшими.
            step = "фазы";
            var newPhaseIds = new List<int>();
            foreach (var ph in phases)
            {
                var actualPhaseId = ResolveActual(conn, tx, TblPhase, ph.PhaseId);

                bool isExpense;
                using (var cmd = new OleDbCommand(
                    $"SELECT [Расход] FROM {Q(TblPhase)} WHERE [ID] = ?", conn, tx))
                {
                    cmd.Parameters.Add("@id", OleDbType.Integer).Value = actualPhaseId;
                    var v = cmd.ExecuteScalar();
                    isExpense = v is not (null or DBNull) && Convert.ToBoolean(v);
                }

                // «Операция» проставим ниже, когда появится операция исправления.
                var newPhaseId = InsertTx(conn, tx, TblPhase,
                    ("Расход", OleDbType.Boolean, isExpense));

                foreach (var pv in ph.Values)
                {
                    var val = TextNorm.Normalize(pv.Value);
                    if (val.Length == 0)
                    {
                        continue;
                    }

                    InsertRowTx(conn, tx, TblPhaseValues,
                        ("Фаза", OleDbType.Integer, newPhaseId),
                        ("Поле", OleDbType.Integer, pv.FieldId),
                        ("Значение", OleDbType.LongVarWChar, val));
                }

                using (var upd = new OleDbCommand(
                    $"UPDATE {Q(TblPhase)} SET [Актуальность] = ? WHERE [ID] = ?", conn, tx))
                {
                    upd.Parameters.Add("@new", OleDbType.Integer).Value = newPhaseId;
                    upd.Parameters.Add("@id", OleDbType.Integer).Value = actualPhaseId;
                    upd.ExecuteNonQuery();
                }

                newPhaseIds.Add(newPhaseId);
            }

            // (2) Исправленная копия строки операции; старая помечается устаревшей.
            step = "копия операции";
            var correctedComment = comment?.Trim() ?? string.Empty;
            // ИНИЦИАТОРА КОПИЯ НЕ ПОЛУЧАЕТ — И ЭТО НАМЕРЕННО. Копия служебная: объектов у неё нет
            // (они остались за фазами исходной операции), в списке показывается ИСХОДНАЯ строка,
            // а из копии берутся только комментарий и значения полей. Пропиши мы ей инициатора —
            // список операций подобрал бы её отдельной строкой (он собирает и «свои по
            // инициатору»), и одна и та же операция показывалась бы дважды.
            var newOpId = InsertTx(conn, tx, TblOperations,
                ("Блок", OleDbType.Integer, blockId),
                ("Номер операции", OleDbType.Integer, opNumber),
                ("Создание", OleDbType.Integer, opCreation),
                ("Плановая", OleDbType.Boolean, planned),
                ("Комментарий", OleDbType.LongVarWChar, correctedComment));

            foreach (var ov in operationValues)
            {
                var val = TextNorm.Normalize(ov.Value);
                if (val.Length == 0)
                {
                    continue;
                }

                InsertRowTx(conn, tx, TblOperationValues,
                    ("Операция", OleDbType.Integer, newOpId),
                    ("Поле", OleDbType.Integer, ov.FieldId),
                    ("Значение", OleDbType.LongVarWChar, val));
            }

            using (var upd = new OleDbCommand(
                $"UPDATE {Q(TblOperations)} SET [Актуальность] = ? WHERE [ID] = ?", conn, tx))
            {
                upd.Parameters.Add("@new", OleDbType.Integer).Value = newOpId;
                upd.Parameters.Add("@id", OleDbType.Integer).Value = actualOpId;
                upd.ExecuteNonQuery();
            }

            // (3) Сама операция исправления — отдельным блоком, как прочие операции.
            step = "операция исправления";
            // Время операции исправления задаёт пользователь (по умолчанию — сейчас). Секунды
            // обнуляем: отбор в «Текущих операциях» идёт с точностью до минуты, и операция с
            // секундами оказалась бы «позже» момента отбора.
            var now = operationTime ?? AppClock.Now;
            now = now.AddTicks(-(now.Ticks % TimeSpan.TicksPerMinute));

            var fixBlockId = correctionBlock ?? InsertTx(conn, tx, TblBlocks,
                ("Дата регистрации", OleDbType.DBTimeStamp, now),
                ("Действие", OleDbType.Integer, 16)); // «Исправить» (было 15, ещё раньше 11)

            // Комментарий и характеристики операции исправления задаёт пользователь
            // (ярлык «Исправление»). Если комментарий пуст — прежнее значение по умолчанию.
            // Исправить — ПОЛЬЗОВАТЕЛЬСКАЯ операция (Создание=0): умолчание комментария берём из
            // ПОЛЬЗОВАТЕЛЬСКИХ умолчаний (15 · Комментарий), а не из служебных. Запасной текст — если
            // умолчание не задано.
            var fixComment = string.IsNullOrWhiteSpace(correctionComment)
                ? OperationDefaults.ForComment(16)
                : correctionComment.Trim();

            // ИНИЦИАТОР — КТО ИСПРАВЛЯЕТ. По нему список операций различает «свою» и «на
            // стороне»: без него контрагент видел чужое исправление со значком «выполнено
            // пользователем», то есть как своё собственное.
            var fixOpId = initiatorSubjectId is { } fixInitiator && fixInitiator > 0
                ? InsertTx(conn, tx, TblOperations,
                    ("Блок", OleDbType.Integer, fixBlockId),
                    ("Номер операции", OleDbType.Integer, 16), // «Исправить» (было 15, ещё раньше 11)
                    ("Создание", OleDbType.Integer, 0), // проведена пользователем
                    ("Инициатор", OleDbType.Integer, fixInitiator),
                    ("Плановая", OleDbType.Boolean, false),
                    ("Комментарий", OleDbType.LongVarWChar, fixComment))
                : InsertTx(conn, tx, TblOperations,
                    ("Блок", OleDbType.Integer, fixBlockId),
                    ("Номер операции", OleDbType.Integer, 16),
                    ("Создание", OleDbType.Integer, 0),
                    ("Плановая", OleDbType.Boolean, false),
                    ("Комментарий", OleDbType.LongVarWChar, fixComment));

            // Пользовательские поля операции исправления (не фаз).
            foreach (var ov in correctionOperationValues)
            {
                var val = TextNorm.Normalize(ov.Value);
                if (val.Length == 0)
                {
                    continue;
                }

                InsertRowTx(conn, tx, TblOperationValues,
                    ("Операция", OleDbType.Integer, fixOpId),
                    ("Поле", OleDbType.Integer, ov.FieldId),
                    ("Значение", OleDbType.LongVarWChar, val));
            }

            // Новые фазы принадлежат операции исправления.
            step = "привязка фаз";
            foreach (var id in newPhaseIds)
            {
                using var upd = new OleDbCommand(
                    $"UPDATE {Q(TblPhase)} SET [Операция] = ? WHERE [ID] = ?", conn, tx);
                upd.Parameters.Add("@op", OleDbType.Integer).Value = fixOpId;
                upd.Parameters.Add("@id", OleDbType.Integer).Value = id;
                upd.ExecuteNonQuery();
            }

            return fixBlockId;
        }
        catch (Exception ex)
        {
            throw ex is AutoMergeStructureException
                ? new AutoMergeStructureException(ex.Message)
                : StepError(step, ex);
        }
    }

    /// <summary>
    /// Определить операцию для отмены. Авто-операции (Создание≠0) отменять напрямую нельзя —
    /// возвращается пользовательская операция того же блока (Создание=0), и <paramref name="wasAuto"/>
    /// = true (вызывающий показывает пояснение). Обычная операция возвращается как есть.
    /// </summary>
    public int ResolveUndoOperation(int operationId, out bool wasAuto)
    {
        const string TblOperations = "Операции";
        wasAuto = false;

        using var conn = OpenConnection();
        var actualOpId = ResolveActual(conn, null, TblOperations, operationId);

        int creation;
        int blockId;
        using (var cmd = new OleDbCommand(
            $"SELECT [Создание], [Блок] FROM {Q(TblOperations)} WHERE [ID] = ?", conn))
        {
            cmd.Parameters.Add("@id", OleDbType.Integer).Value = actualOpId;
            using var r = cmd.ExecuteReader();
            if (!r.Read())
            {
                return operationId;
            }

            creation = r["Создание"] is null or DBNull ? 0 : Convert.ToInt32(r["Создание"]);
            blockId = r["Блок"] is null or DBNull ? 0 : Convert.ToInt32(r["Блок"]);
        }

        if (creation == 0)
        {
            return operationId;
        }

        wasAuto = true;
        using (var cmd = new OleDbCommand(
            $"SELECT [ID] FROM {Q(TblOperations)} WHERE [Блок] = ? AND [Создание] = 0 ORDER BY [ID]", conn))
        {
            cmd.Parameters.Add("@b", OleDbType.Integer).Value = blockId;
            var v = cmd.ExecuteScalar();
            return v is null or DBNull ? operationId : Convert.ToInt32(v);
        }
    }

    /// <summary>
    /// Можно ли отменить операцию (её блок): итоговые созданные объекты (приход, не
    /// израсходованный в том же блоке) должны быть в наличии. Иначе они уже выбыли позже,
    /// и откат нарушил бы цепочку. Возвращает false и текст причины.
    /// </summary>
    public bool CanUndoOperation(int operationId, out string? reason)
    {
        const string TblOperations = "Операции";
        const string TblPhase = "Фаза";
        const string TblGroups = "Группы";
        const string TblObjects = "Объекты";

        reason = null;
        using var conn = OpenConnection();
        var actualOpId = ResolveActual(conn, null, TblOperations, operationId);
        if (SubjectCreationName(conn, null, actualOpId) is { } person)
        {
            reason = $"Заведение объекта «{person}» не отменяется: субъект и его объект удаляются в «Свойствах субъектов».";
            return false;
        }

        int blockId;
        using (var cmd = new OleDbCommand($"SELECT [Блок] FROM {Q(TblOperations)} WHERE [ID] = ?", conn))
        {
            cmd.Parameters.Add("@id", OleDbType.Integer).Value = actualOpId;
            var v = cmd.ExecuteScalar();
            blockId = v is null or DBNull ? 0 : Convert.ToInt32(v);
        }

        if (ReadUndoneOperationBlocks(conn, null).Contains(blockId))
        {
            reason = UndoneOperationMessage;
            return false;
        }

        // Приход-объекты блока, НЕ израсходованные в том же блоке (итоговые созданные),
        // которые при этом отсутствуют — значит выбыли позже, отмена невозможна.
        var sql =
            $"SELECT COUNT(*) FROM {Q(TblObjects)} o WHERE o.[Дата выбытия] IS NOT NULL " +
            "AND o.[ID] IN (SELECT g.[Объект] FROM " +
            $"(({Q(TblGroups)} g INNER JOIN {Q(TblPhase)} f ON g.[Фаза]=f.[ID]) " +
            $"INNER JOIN {Q(TblOperations)} op ON f.[Операция]=op.[ID]) WHERE op.[Блок] = ? AND f.[Расход] = False) " +
            "AND o.[ID] NOT IN (SELECT g2.[Объект] FROM " +
            $"(({Q(TblGroups)} g2 INNER JOIN {Q(TblPhase)} f2 ON g2.[Фаза]=f2.[ID]) " +
            $"INNER JOIN {Q(TblOperations)} op2 ON f2.[Операция]=op2.[ID]) WHERE op2.[Блок] = ? AND f2.[Расход] = True)";
        using (var cmd = new OleDbCommand(sql, conn))
        {
            cmd.Parameters.Add("@b1", OleDbType.Integer).Value = blockId;
            cmd.Parameters.Add("@b2", OleDbType.Integer).Value = blockId;
            var missing = Convert.ToInt32(cmd.ExecuteScalar());
            if (missing > 0)
            {
                reason = "Операцию нельзя отменить: созданные ею объекты уже выбыли. " +
                         "Сначала отмените последующие операции.";
                return false;
            }
        }

        return true;
    }

    /// <summary>
    /// Можно ли отменить операцию КАСКАДОМ (вместе с потомками), НИЧЕГО не записывая — только
    /// проверка границ применимости «чистой цепочки». Обход идёт вперёд, по блокам: чистые
    /// выходы блока (созданы блоком и не израсходованы им же) — родословная; блок, чей объект
    /// израсходован кем-то в другом блоке, — потомок; его чистые выходы добавляются в родословную.
    ///
    /// Запрет каскада, если среди блоков-потомков есть:
    ///   (а) ПОСТОРОННИЙ контакт — блок израсходовал объект, которого нет ни в родословной, ни
    ///       среди произведённых им самим (пример: авто-соединение с чужим одноимённым объектом);
    ///   (б) передача/обмен с контрагентом (Номер операции 11/12);
    ///   (в) актуализация (Номер операции 10 — часто связана с контрагентом).
    /// В спорных случаях каскад запрещается: пользователь отменяет операции по одной.
    /// </summary>
    public bool CanCascadeUndo(int operationId, out string? reason, out IReadOnlyList<int> chainBlocks)
    {
        const string TblOperations = "Операции";
        reason = null;
        var blocks = new List<int>();
        chainBlocks = blocks;

        using var conn = OpenConnection();
        var actualOpId = ResolveActual(conn, null, TblOperations, operationId);
        if (SubjectCreationName(conn, null, actualOpId) is { } person)
        {
            reason = $"Заведение объекта «{person}» не отменяется: субъект и его объект удаляются в «Свойствах субъектов».";
            return false;
        }
        var baseBlock = CascadeBlockOf(conn, actualOpId);
        var undone = ReadUndoneOperationBlocks(conn, null);
        if (undone.Contains(baseBlock))
        {
            reason = UndoneOperationMessage;
            return false;
        }

        // Родословная — чистые выходы отменяемого блока.
        var lineage = CascadeNetOutputs(conn, baseBlock);
        var descendantBlocks = new HashSet<int>();
        var visited = new HashSet<int> { baseBlock };
        var queue = new Queue<int>(lineage);

        while (queue.Count > 0)
        {
            var obj = queue.Dequeue();
            foreach (var op in CascadeConsumerOperations(conn, obj))
            {
                var bk = CascadeBlockOf(conn, op);
                if (undone.Contains(bk) || CascadeOperationNumber(conn, op) == 17 || !visited.Add(bk))
                {
                    continue;
                }

                descendantBlocks.Add(bk);
                foreach (var no in CascadeNetOutputs(conn, bk))
                {
                    if (lineage.Add(no))
                    {
                        queue.Enqueue(no);
                    }
                }
            }
        }

        foreach (var bk in descendantBlocks)
        {
            foreach (var op in CascadeBlockOperations(conn, bk))
            {
                var num = CascadeOperationNumber(conn, op);
                if (num == 10)
                {
                    reason = "В цепочке есть актуализация (часто – актуализация объекта у контрагента). " +
                             "Каскадная отмена запрещена; отмените операции по одной.";
                    return false;
                }

                if (AL.Services.OperationVerbs.IsTransfer(num))
                {
                    reason = "В цепочке есть сделка с контрагентом (передача, обмен, долг). " +
                             "Каскадная отмена запрещена; отмените операции по одной.";
                    return false;
                }
            }

            var producedInBk = CascadePhaseObjectsOfBlock(conn, bk, expense: false);
            foreach (var consumed in CascadePhaseObjectsOfBlock(conn, bk, expense: true))
            {
                if (!lineage.Contains(consumed) && !producedInBk.Contains(consumed))
                {
                    reason = "В цепочке есть операция, соединяющая объекты цепочки с посторонними " +
                             "(например авто-соединение с чужим одноимённым объектом). Каскадная отмена запрещена.";
                    return false;
                }
            }
        }

        blocks.Add(baseBlock);
        blocks.AddRange(descendantBlocks);
        return true;
    }

    private int CascadeBlockOf(OleDbConnection conn, int opId, OleDbTransaction? tx = null)
    {
        using var cmd = new OleDbCommand($"SELECT [Блок] FROM {Q("Операции")} WHERE [ID] = ?", conn, tx);
        cmd.Parameters.Add("@id", OleDbType.Integer).Value = opId;
        var v = cmd.ExecuteScalar();
        return v is null or DBNull ? 0 : Convert.ToInt32(v);
    }

    private int CascadeOperationNumber(OleDbConnection conn, int opId)
    {
        using var cmd = new OleDbCommand($"SELECT [Номер операции] FROM {Q("Операции")} WHERE [ID] = ?", conn);
        cmd.Parameters.Add("@id", OleDbType.Integer).Value = opId;
        var v = cmd.ExecuteScalar();
        return v is null or DBNull ? 0 : Convert.ToInt32(v);
    }

    private List<int> CascadeBlockOperations(OleDbConnection conn, int blockId)
    {
        var list = new List<int>();
        using var cmd = new OleDbCommand($"SELECT [ID] FROM {Q("Операции")} WHERE [Блок] = ?", conn);
        cmd.Parameters.Add("@b", OleDbType.Integer).Value = blockId;
        using var r = cmd.ExecuteReader();
        while (r.Read())
        {
            list.Add(Convert.ToInt32(r["ID"]));
        }

        return list;
    }

    /// <summary>Объекты прихода (expense=false) либо расхода (expense=true) всего блока.</summary>
    private HashSet<int> CascadePhaseObjectsOfBlock(OleDbConnection conn, int blockId, bool expense)
    {
        var set = new HashSet<int>();
        using var cmd = new OleDbCommand(
            $"SELECT g.[Объект] FROM (({Q("Группы")} g INNER JOIN {Q("Фаза")} f ON g.[Фаза]=f.[ID]) " +
            $"INNER JOIN {Q("Операции")} op ON f.[Операция]=op.[ID]) " +
            $"WHERE op.[Блок] = ? AND f.[Расход] = {(expense ? "True" : "False")}", conn);
        cmd.Parameters.Add("@b", OleDbType.Integer).Value = blockId;
        using var r = cmd.ExecuteReader();
        while (r.Read())
        {
            if (r[0] is not (null or DBNull))
            {
                set.Add(Convert.ToInt32(r[0]));
            }
        }

        return set;
    }

    /// <summary>Чистые выходы блока: произведённые им и не израсходованные им же.</summary>
    private HashSet<int> CascadeNetOutputs(OleDbConnection conn, int blockId)
    {
        var produced = CascadePhaseObjectsOfBlock(conn, blockId, expense: false);
        produced.ExceptWith(CascadePhaseObjectsOfBlock(conn, blockId, expense: true));
        return produced;
    }

    private List<int> CascadeConsumerOperations(OleDbConnection conn, int objId)
    {
        var list = new List<int>();
        using var cmd = new OleDbCommand(
            $"SELECT DISTINCT f.[Операция] FROM ({Q("Группы")} g INNER JOIN {Q("Фаза")} f ON g.[Фаза]=f.[ID]) " +
            "WHERE g.[Объект] = ? AND f.[Расход] = True", conn);
        cmd.Parameters.Add("@o", OleDbType.Integer).Value = objId;
        using var r = cmd.ExecuteReader();
        while (r.Read())
        {
            if (r[0] is not (null or DBNull))
            {
                list.Add(Convert.ToInt32(r[0]));
            }
        }

        return list;
    }

    /// <summary>
    /// Отменить (откатить) операцию. Записывается сама операция отмены (Номер 17) с
    /// пользовательским комментарием, полями и обратными фазами (приход↔расход отменяемого),
    /// которые компенсируют отменяемое движение в отчётах. Состояние объектов возвращается к
    /// состоянию до операции: созданные (приход) помечаются выбывшими, израсходованные
    /// (расход) восстанавливаются (дата выбытия снимается). Отменяемая операция сохраняет свой
    /// комментарий (её не помечаем неактуальной). Прочие операции блока отмены — авто (Создание=1).
    /// </summary>
    public int UndoOperation(int operationId, string? undoComment,
        IReadOnlyList<PhaseValueData> undoOperationValues,
        DateTime? operationTime = null,
        IReadOnlyList<int>? cascadeBlocks = null,
        int? initiatorSubjectId = null)
    {
        using var conn = OpenConnection();
        using var tx = BeginTx(conn);
        var undoId = UndoOperationTx(conn, tx, operationId, undoComment, undoOperationValues,
            operationTime, cascadeBlocks, initiatorSubjectId);
        try
        {
            CommitTx(conn, tx);
        }
        catch (Exception ex)
        {
            throw StepError("фиксация отмены", ex);
        }

        return undoId;
    }

    public bool IsLatestAddition(int operationId) => GetLatestOperationAction(operationId) == 1;

    public int? GetLatestOperationAction(int operationId)
    {
        using var conn = OpenConnection();
        return GetLatestOperationAction(conn, null, operationId);
    }

    // Историческое имя метода сохранено. Важна независимость объектов, а не место блока.
    private int? GetLatestOperationAction(OleDbConnection conn, OleDbTransaction? tx, int operationId)
    {
        var actual = ResolveActual(conn, tx, "Операции", operationId);
        int block, action;
        using (var cmd = new OleDbCommand(
            "SELECT b.[ID], b.[Действие] FROM [Операции] op INNER JOIN [Операционные блоки] b ON op.[Блок] = b.[ID] " +
            "WHERE op.[ID] = ? AND (op.[Создание] = 0 OR op.[Создание] IS NULL) " +
            "AND op.[Номер операции] NOT IN (16, 17) AND b.[Блок отмены] IS NULL", conn, tx))
        {
            cmd.Parameters.Add("?", OleDbType.Integer).Value = actual;
            using var reader = cmd.ExecuteReader();
            if (!reader.Read()) return null;
            block = Convert.ToInt32(reader[0]);
            action = Convert.ToInt32(reader[1]);
        }
        var undone = ReadUndoneOperationBlocks(conn, tx);
        if (undone.Contains(block)) return null;

        // Весь блок: пользовательская операция, служебные части, остатки и авто-соединения.
        // Старые фазы текстового исправления сохраняют движение; их тоже учитываем.
        var objects = new HashSet<int>();
        using (var cmd = new OleDbCommand(
            "SELECT DISTINCT g.[Объект] FROM ([Группы] g INNER JOIN [Фаза] f ON g.[Фаза] = f.[ID]) " +
            "INNER JOIN [Операции] op ON f.[Операция] = op.[ID] WHERE op.[Блок] = ?", conn, tx))
        {
            cmd.Parameters.Add("?", OleDbType.Integer).Value = block;
            using var reader = cmd.ExecuteReader();
            while (reader.Read())
                if (reader[0] is not DBNull) objects.Add(Convert.ToInt32(reader[0]));
        }

        // Резерв может меняться на месте у партнёра, не включённого в фазы блока.
        static Dictionary<int, int> Reserves(object? value)
            => value is string json && !string.IsNullOrWhiteSpace(json)
                ? System.Text.Json.JsonSerializer.Deserialize<Dictionary<int, int>>(json) ?? new()
                : new();
        using (var cmd = new OleDbCommand(
            "SELECT [Резерв до операции] FROM [Операционные блоки] WHERE [ID] = ?", conn, tx))
        {
            cmd.Parameters.Add("?", OleDbType.Integer).Value = block;
            objects.UnionWith(Reserves(cmd.ExecuteScalar()).Keys);
        }
        foreach (var chunk in objects.Chunk(500))
        {
            using var cmd = new OleDbCommand(
                "SELECT DISTINCT op.[Блок] FROM ([Группы] g INNER JOIN [Фаза] f ON g.[Фаза] = f.[ID]) " +
                "INNER JOIN [Операции] op ON f.[Операция] = op.[ID] " +
                $"WHERE op.[Блок] > ? AND op.[Номер операции] NOT IN (16, 17) AND g.[Объект] IN ({string.Join(",", chunk)})", conn, tx);
            cmd.Parameters.Add("?", OleDbType.Integer).Value = block;
            using var reader = cmd.ExecuteReader();
            while (reader.Read())
                if (!undone.Contains(Convert.ToInt32(reader[0]))) return null;
        }
        using (var cmd = new OleDbCommand(
            "SELECT [ID], [Резерв до операции] FROM [Операционные блоки] " +
            "WHERE [ID] > ? AND [Действие] NOT IN (16, 17) AND [Резерв до операции] IS NOT NULL", conn, tx))
        {
            cmd.Parameters.Add("?", OleDbType.Integer).Value = block;
            using var reader = cmd.ExecuteReader();
            while (reader.Read())
                if (!undone.Contains(Convert.ToInt32(reader[0])) && objects.Overlaps(Reserves(reader[1]).Keys)) return null;
        }
        return action;
    }

    private void UndoLatestOperationTx(OleDbConnection conn, OleDbTransaction tx, int operationId,
        int action, int? initiator)
    {
        if (GetLatestOperationAction(conn, tx, operationId) != action)
        {
            throw new InvalidOperationException("Объекты операции уже участвовали в последующих действиях либо операция недоступна. Доступно только исправление текста.");
        }

        var undoId = UndoOperationTx(conn, tx, operationId, null, Array.Empty<PhaseValueData>(), null, null, initiator, replacing: true);
        var block = CascadeBlockOf(conn, undoId, tx);
        // Отмена здесь — подготовка источников для новой записи. История новой операции
        // должна начинаться с восстановленного состояния, а не с результата прежней:
        // иначе повторное исправление или отмена исправления снова стирает резерв.
        MemoryOf(tx).ReserveBefore.Remove(block);
        // Пользовательская операция блока — новая запись; отмена является частью исправления.
        using var mark = new OleDbCommand("UPDATE [Операции] SET [Создание] = 1 WHERE [Блок] = ?", conn, tx);
        mark.Parameters.Add("?", OleDbType.Integer).Value = block;
        mark.ExecuteNonQuery();
        ReplacementBlocks.Add(tx, new ReplacementBlock(block));
    }

    private int UndoOperationTx(OleDbConnection conn, OleDbTransaction tx, int operationId,
        string? undoComment, IReadOnlyList<PhaseValueData> undoOperationValues,
        DateTime? operationTime, IReadOnlyList<int>? cascadeBlocks, int? initiatorSubjectId, bool replacing = false)
    {
        // ЗАПИСАННАЯ ОТМЕНА возвращается наружу (ID операции отмены).
        var writtenUndoOpId = 0;
        const string TblOperations = "Операции";
        const string TblPhase = "Фаза";
        const string TblGroups = "Группы";
        const string TblObjects = "Объекты";
        const string TblOperationValues = "Значения операции";
        const string TblBlocks = "Операционные блоки";

        var step = "старт";

        try
        {
            step = "поиск действующей записи";
            var actualOpId = ResolveActual(conn, tx, TblOperations, operationId);

            var blockId = CascadeBlockOf(conn, actualOpId, tx);
            var targetBlocks = cascadeBlocks is { Count: > 0 } ? cascadeBlocks : new[] { blockId };
            var blockList = string.Join(",", targetBlocks);
            if (targetBlocks.Any(ReadUndoneOperationBlocks(conn, tx).Contains))
            {
                throw new InvalidOperationException(UndoneOperationMessage);
            }

            // ЗАВЕДЕНИЕ ОБЪЕКТА-ЧЕЛОВЕКА НЕ ОТМЕНЯЕТСЯ (субъектный формат, решение пользователя, 05.10.2026): он уходит
            // только вместе с субъектом из «Свойств субъектов».
            if (SubjectCreationName(conn, tx, actualOpId) is { } person)
            {
                throw new AutoMergeStructureException(
                    $"Заведение объекта «{person}» не отменяется: субъект и его объект удаляются в «Свойствах субъектов».");
            }

            // (1) Сама операция отмены — отдельным блоком, как прочие операции.
            step = "операция отмены";
            // Время операции задаёт пользователь (по умолчанию — сейчас); секунды обнуляем.
            var now = operationTime ?? AppClock.Now;
            now = now.AddTicks(-(now.Ticks % TimeSpan.TicksPerMinute));

            var undoBlockId = InsertTx(conn, tx, TblBlocks,
                ("Дата регистрации", OleDbType.DBTimeStamp, now),
                ("Действие", OleDbType.Integer, 17)); // «Отменить» (было 16, ещё раньше 12)

            using (var cmd = new OleDbCommand(
                $"UPDATE {Q(TblBlocks)} SET [Блок отмены] = ? WHERE [ID] IN ({blockList}) AND [Блок отмены] IS NULL",
                conn, tx))
            {
                cmd.Parameters.Add("@undo", OleDbType.Integer).Value = undoBlockId;
                if (cmd.ExecuteNonQuery() != targetBlocks.Distinct().Count())
                {
                    throw new InvalidOperationException(UndoneOperationMessage);
                }
            }

            var undoText = string.IsNullOrWhiteSpace(undoComment)
                ? OperationDefaults.ForComment(17)
                : undoComment.Trim();

            // ОТМЕНА — ПО ОПЕРАЦИИ НА КАЖДУЮ ОПЕРАЦИЮ БЛОКА (ошибка, найденная пользователем
            // 14.09.2026). Прежде писалась одна отмена на весь блок, и в её «Было»/«Стало»
            // сваливались объекты всех операций сразу: у «Добавить» с авто-соединением — и
            // отменённый объект, и тот, с которым он соединился. Теперь каждая операция блока
            // отменяется своей операцией (Номер 17) в обратном порядке: сперва служебные, что шли
            // после, последней — пользовательская. Пользовательская отмена одна — отмена самой
            // операции пользователя: у неё комментарий, поля и инициатор; прочие — служебные.
            var undoOpId = 0;
            int WriteUndoOp(bool main)
            {
                // ИНИЦИАТОР — КТО ОТМЕНЯЕТ (см. то же у исправления): без него контрагент видел
                // чужую отмену как выполненную им самим.
                var id = main && initiatorSubjectId is { } undoInitiator && undoInitiator > 0
                    ? InsertTx(conn, tx, TblOperations,
                        ("Блок", OleDbType.Integer, undoBlockId),
                        ("Номер операции", OleDbType.Integer, 17), // «Отменить» (было 16, ещё раньше 12)
                        ("Создание", OleDbType.Integer, 0), // проведена пользователем
                        ("Инициатор", OleDbType.Integer, undoInitiator),
                        ("Плановая", OleDbType.Boolean, false),
                        ("Комментарий", OleDbType.LongVarWChar, undoText))
                    : InsertTx(conn, tx, TblOperations,
                        ("Блок", OleDbType.Integer, undoBlockId),
                        ("Номер операции", OleDbType.Integer, 17),
                        ("Создание", OleDbType.Integer, main ? 0 : 1),
                        ("Плановая", OleDbType.Boolean, false),
                        ("Комментарий", OleDbType.LongVarWChar, main
                            ? undoText
                            : OperationDefaults.ForService(17, "Отмена служебной операции",
                                "[Авто. Отменена служебная операция]")));

                if (!main)
                {
                    return id;
                }

                // Пользовательские поля операции отмены (не фаз) — только у главной.
                foreach (var ov in undoOperationValues)
                {
                    var val = TextNorm.Normalize(ov.Value);
                    if (val.Length == 0)
                    {
                        continue;
                    }

                    InsertRowTx(conn, tx, TblOperationValues,
                        ("Операция", OleDbType.Integer, id),
                        ("Поле", OleDbType.Integer, ov.FieldId),
                        ("Значение", OleDbType.LongVarWChar, val));
                }

                return id;
            }

            // Фазы одной отмены: приход отмены = восстановленные (бывший расход), расход отмены =
            // снятые (бывший приход) — так отмена попадает в список «Операций» (фильтр по объектам
            // субъекта) и компенсирует отменяемое движение в отчётах.
            void WriteUndoPhase(int op, bool expense, IReadOnlyCollection<int> objects)
            {
                if (objects.Count == 0)
                {
                    return;
                }

                step = expense ? "фаза-расход отмены" : "фаза-приход отмены";
                var phase = InsertTx(conn, tx, TblPhase,
                    ("Операция", OleDbType.Integer, op),
                    ("Расход", OleDbType.Boolean, expense));
                foreach (var objId in objects)
                {
                    InsertRowTx(conn, tx, TblGroups,
                        ("Фаза", OleDbType.Integer, phase),
                        ("Объект", OleDbType.Integer, objId));
                }
            }

            // Каскад: откатываем не один блок, а всю цепочку (потомки + цель). Порядок ID DESC
            // (позднее — раньше) обходит потребителей ПЕРЕД производителями, поэтому промежуточные
            // объекты в итоге корректно выбывают (произведены и израсходованы внутри цепочки).
            // Границы цепочки уже проверены детектором CanCascadeUndo (чистая цепочка).
            step = "операции блока";
            var blockOps = new List<int>();
            using (var cmd = new OleDbCommand(
                $"SELECT [ID] FROM {Q(TblOperations)} WHERE [Блок] IN ({blockList}) AND [Номер операции] <> 17 ORDER BY [ID] DESC", conn, tx))
            {
                using var r = cmd.ExecuteReader();
                while (r.Read())
                {
                    blockOps.Add(Convert.ToInt32(r["ID"]));
                }
            }

            // (3) Откат каждой операции блока: приход снять, расход восстановить; пометить неактуальными.
            var expenseObjs = new HashSet<int>();
            var incomeObjs = new HashSet<int>();
            foreach (var opId in blockOps)
            {
                // Созданные (приход) объекты этой операции.
                var opIncome = new List<int>();
                step = "сбор созданных объектов";
                using (var cmd = new OleDbCommand(
                    $"SELECT g.[Объект] FROM ({Q(TblGroups)} g INNER JOIN {Q(TblPhase)} f ON g.[Фаза]=f.[ID]) " +
                    "WHERE f.[Операция] = ? AND f.[Расход] = False", conn, tx))
                {
                    cmd.Parameters.Add("@op", OleDbType.Integer).Value = opId;
                    using var r = cmd.ExecuteReader();
                    while (r.Read())
                    {
                        if (r[0] is not (null or DBNull))
                        {
                            var id = Convert.ToInt32(r[0]);
                            opIncome.Add(id);
                            incomeObjs.Add(id);
                        }
                    }
                }

                // Снять созданные объекты — обновляем по СПИСКУ ID (без подзапроса в UPDATE).
                // Иначе Access при параметризованном UPDATE с подзапросом иногда путает привязку
                // параметров: дата-время (@when) уходит в сравнение с числовым «Операция», и
                // падает «Data type mismatch in criteria expression» (проявлялось на многократно
                // исправлявшихся операциях). По списку ID параметр только один — @when.
                step = "снятие созданных объектов";
                if (opIncome.Count > 0)
                {
                    using var upd = new OleDbCommand(
                        $"UPDATE {Q(TblObjects)} SET [Дата выбытия] = ? WHERE [ID] IN ({string.Join(",", opIncome)})",
                        conn, tx);
                    upd.Parameters.Add("@when", OleDbType.DBTimeStamp).Value = now;
                    upd.ExecuteNonQuery();

                    // ПАРТИИ СНЯТЫХ ОБЪЕКТОВ УБИРАЮТСЯ (просьба 10.09.2026): их записала
                    // отменяемая операция — авто-соединение либо изъятие части, — и без этого
                    // «Фифо» помнила бы кучи, которых больше нет (см. Lots.DropLots).
                    foreach (var id in opIncome)
                    {
                        DropLots(conn, tx, id);
                    }
                }

                // Израсходованные (расход) объекты этой операции.
                var opExpense = new List<int>();
                step = "сбор израсходованных объектов";
                using (var cmd = new OleDbCommand(
                    $"SELECT g.[Объект] FROM ({Q(TblGroups)} g INNER JOIN {Q(TblPhase)} f ON g.[Фаза]=f.[ID]) " +
                    "WHERE f.[Операция] = ? AND f.[Расход] = True", conn, tx))
                {
                    cmd.Parameters.Add("@op", OleDbType.Integer).Value = opId;
                    using var r = cmd.ExecuteReader();
                    while (r.Read())
                    {
                        if (r[0] is not (null or DBNull))
                        {
                            var id = Convert.ToInt32(r[0]);
                            opExpense.Add(id);
                            expenseObjs.Add(id);
                        }
                    }
                }

                // Восстановить израсходованные — тоже по списку ID (без подзапроса, без параметров).
                step = "восстановление израсходованных объектов";
                if (opExpense.Count > 0)
                {
                    using var upd = new OleDbCommand(
                        $"UPDATE {Q(TblObjects)} SET [Дата выбытия] = NULL WHERE [ID] IN ({string.Join(",", opExpense)})",
                        conn, tx);
                    upd.ExecuteNonQuery();

                    // ВМЕСТЕ С ОБЪЕКТОМ ОЖИВАЮТ И ЕГО ПАРТИИ (просьба 10.09.2026): их вывела
                    // отменяемая операция, и без возврата куча осталась бы без своего состава
                    // (см. Lots.ReviveLots).
                    foreach (var id in opExpense)
                    {
                        ReviveLots(conn, tx, id);
                    }
                }

                // Своя операция отмены — у операции, которой было что менять, и всегда у отмены
                // самой операции пользователя.
                var main = opId == actualOpId;
                if (main || opIncome.Count > 0 || opExpense.Count > 0)
                {
                    step = "операция отмены";
                    var written = WriteUndoOp(main);
                    if (main)
                    {
                        undoOpId = written;
                    }

                    WriteUndoPhase(written, expense: false, opExpense);
                    WriteUndoPhase(written, expense: true, opIncome);
                }
            }

            // Операции пользователя в блоке не нашлось (испорченные данные) — отмена всё равно
            // должна быть записана пользовательской.
            if (undoOpId == 0)
            {
                undoOpId = WriteUndoOp(main: true);
            }

            writtenUndoOpId = undoOpId;

            // РЕЗЕРВ ПРИ ОТМЕНЕ (решение пользователя, 12.09.2026, п. 10 ТЗ). Снятый объект мог
            // быть половиной резерва: тогда вторая половина остаётся ни с чем, и её резерв
            // стирается авто-изменением В БЛОКЕ ОТМЕНЫ — тем же порядком, каким ставился. Если
            // обе половины сняты этой же отменой, писать нечего: ссылка гаснет вместе с ними.
            //
            // ОЖИВШИЙ объект возвращается с тем резервом, какой был у него в день выбытия, — а
            // половина за это время могла исчезнуть; такую ссылку убираем.
            step = "резерв снятых и оживших объектов";
            RestoreReserveHistory(conn, tx, targetBlocks);
            foreach (var id in incomeObjs)
            {
                ReleasePartnerReserve(conn, tx, undoBlockId, id, now, deleteNonObligation: false);
            }

            foreach (var id in expenseObjs)
            {
                DropDeadReserveLink(conn, tx, id);
            }

            // Отменяемые операции НЕ помечаем неактуальными: иначе список подставит в их
            // строки комментарий действующей версии (самой отмены), «исправив» их комментарий.
            // Отмена самодостаточна: её обратные фазы (ниже) компенсируют отменяемое движение
            // в отчётах, а наличие объектов уже возвращено выше.

            // (4) Авто-соединение восстановленных объектов, которые сейчас в наличии
            // (одноимённые с активными объединяются, как при обычном добавлении).
            // Как и в других операциях, авто-соединение принадлежит блоку своей
            // пользовательской операции (здесь — блоку отмены); собственный стандартный
            // комментарий авто-операции проставляет сам MergeIdentical.
            step = "авто-соединение";
            // При исправлении восстановленные источники сразу использует новая операция.
            foreach (var objId in expenseObjs.Where(_ => !replacing))
            {
                int subj, objRef;
                // Величины по всем измерителям (этап 3, 27.09.2026): тёзка ищется по любому из них.
                Amounts amounts;
                bool present, planned;
                using (var cmd = new OleDbCommand(
                    $"SELECT [Субъект], [Объект], [Дата выбытия], {Measures.ColumnsSql()}, [Плановый] " +
                    $"FROM {Q(TblObjects)} WHERE [ID] = ?", conn, tx))
                {
                    cmd.Parameters.Add("@id", OleDbType.Integer).Value = objId;
                    using var r = cmd.ExecuteReader();
                    if (!r.Read())
                    {
                        continue;
                    }

                    present = r["Дата выбытия"] is null or DBNull;
                    if (!present)
                    {
                        continue;
                    }

                    subj = r["Субъект"] is null or DBNull ? 0 : Convert.ToInt32(r["Субъект"]);
                    objRef = r["Объект"] is null or DBNull ? 0 : Convert.ToInt32(r["Объект"]);
                    amounts = Amounts.Read(r);
                    planned = r["Плановый"] is not (null or DBNull) && Convert.ToBoolean(r["Плановый"]);
                }

                MergeIdentical(conn, tx, subj, undoBlockId, now, objId, objRef, now, amounts,
                    isFuture: planned);
            }

            // (4а) ЦЕНА, ПРИПИСАННАЯ ОТМЕНЁННОЙ ОПЕРАЦИЕЙ, УХОДИТ ВМЕСТЕ С НЕЙ. Операция,
            // породившая новое название, назначает ему цену — и в справочнике объектов, и в
            // «Архиве цен». После отмены назначать её больше не из чего, а она оставалась
            // действующей и молча шла в отчёты по стоимости. Строки архива ищутся по ССЫЛКЕ
            // на отменяемые блоки (решение пользователя, 13.09.2026), см. CleanupUndonePrices.
            step = "цены отменённых блоков";
            CleanupUndonePrices(conn, tx, blockList);
            CleanupUndonePairFactors(conn, tx, blockList);   // пары названий – тем же порядком (13.10.2026)

            // (5) Правило блока: пользовательская операция — только главная (сама отмена).
            // Всем прочим операциям блока отмены (авто-соединение и любые служебные) — Создание=1.
            step = "пометка авто-операций блока";
            using (var upd = new OleDbCommand(
                $"UPDATE {Q(TblOperations)} SET [Создание] = 1 WHERE [Блок] = ? AND [ID] <> ?", conn, tx))
            {
                upd.Parameters.Add("@b", OleDbType.Integer).Value = undoBlockId;
                upd.Parameters.Add("@id", OleDbType.Integer).Value = undoOpId;
                upd.ExecuteNonQuery();
            }

        }
        catch (Exception ex)
        {
            throw ex is AutoMergeStructureException
                ? new AutoMergeStructureException(ex.Message)
                : StepError(step, ex);
        }

        return writtenUndoOpId;
    }

    /// <summary>
    /// Действующая версия записи: идём по «Актуальности», пока поле не окажется пустым.
    /// Счётчик шагов страхует от зацикливания на испорченных данных.
    /// </summary>
    private int ResolveActual(OleDbConnection conn, OleDbTransaction? tx, string table, int id)
    {
        var current = id;
        for (var guard = 0; guard < 100; guard++)
        {
            using var cmd = new OleDbCommand(
                $"SELECT [Актуальность] FROM {Q(table)} WHERE [ID] = ?", conn, tx);
            cmd.Parameters.Add("@id", OleDbType.Integer).Value = current;

            var v = cmd.ExecuteScalar();
            if (v is null or DBNull)
            {
                return current;
            }

            var next = Convert.ToInt32(v);
            if (next == current || next == 0)
            {
                return current;
            }

            current = next;
        }

        return current;
    }

    /// <summary>У текстовой копии нет собственных объектов: движение осталось у первой версии.</summary>
    private static int OriginalOperationId(OleDbConnection conn, int operationId)
    {
        var current = operationId;
        for (var guard = 0; guard < 100; guard++)
        {
            using var cmd = new OleDbCommand("SELECT TOP 1 [ID] FROM [Операции] WHERE [Актуальность] = ? AND [ID] < ? ORDER BY [ID]", conn);
            cmd.Parameters.Add("?", OleDbType.Integer).Value = current;
            cmd.Parameters.Add("?", OleDbType.Integer).Value = current;
            if (cmd.ExecuteScalar() is not int previous) break;
            current = previous;
        }
        return current;
    }

    /// <summary>
    /// Действующие значения операции для окна «Исправить»: комментарий, значения полей
    /// операции и список её фаз со значениями. Всё берётся из действующих версий записей
    /// (по цепочке «Актуальность»), поэтому повторное исправление правит уже исправленное.
    /// Фазы ищутся по исходной операции: старые фазы остаются привязанными к ней.
    /// </summary>
    public OperationCorrectionData GetOperationCorrection(int operationId)
    {
        const string TblOperations = "Операции";
        const string TblPhase = "Фаза";

        using var conn = OpenConnection();

        var actualOpId = ResolveActual(conn, null, TblOperations, operationId);

        var comment = string.Empty;
        using (var cmd = new OleDbCommand(
            $"SELECT [Комментарий] FROM {Q(TblOperations)} WHERE [ID] = ?", conn))
        {
            cmd.Parameters.Add("@id", OleDbType.Integer).Value = actualOpId;
            var v = cmd.ExecuteScalar();
            comment = v is null or DBNull ? string.Empty : v.ToString() ?? string.Empty;
        }

        var opValues = ReadValues(conn, "Значения операции", "Операция", actualOpId);

        // Две даты операции: регистрация (из блока) и время операции (минимальная
        // «Дата создания» её приходных объектов). Показываются в окне «Отменить».
        var registrationDate = DateTime.MinValue;
        using (var cmd = new OleDbCommand(
            $"SELECT b.[Дата регистрации] AS RegDate " +
            $"FROM {Q(TblOperations)} AS o LEFT JOIN [Операционные блоки] AS b ON o.[Блок] = b.[ID] " +
            $"WHERE o.[ID] = ?", conn))
        {
            cmd.Parameters.Add("@id", OleDbType.Integer).Value = actualOpId;
            var v = cmd.ExecuteScalar();
            if (v is not (null or DBNull))
            {
                registrationDate = Convert.ToDateTime(v);
            }
        }

        var operationTime = registrationDate;
        using (var cmd = new OleDbCommand(
            "SELECT MIN(o.[Дата создания]) " +
            "FROM ([Группы] g INNER JOIN [Фаза] f ON g.[Фаза]=f.[ID]) INNER JOIN [Объекты] o ON g.[Объект]=o.[ID] " +
            "WHERE f.[Расход]=False AND f.[Операция] = ?", conn))
        {
            cmd.Parameters.Add("@op", OleDbType.Integer).Value = operationId;
            var v = cmd.ExecuteScalar();
            if (v is not (null or DBNull))
            {
                operationTime = Convert.ToDateTime(v);
            }
        }

        var phases = new List<PhaseCorrectionInfo>();
        using (var cmd = new OleDbCommand(
            $"SELECT [ID], [Расход] FROM {Q(TblPhase)} WHERE [Операция] = ? ORDER BY [Расход], [ID]", conn))
        {
            cmd.Parameters.Add("@op", OleDbType.Integer).Value = operationId;

            var raw = new List<(int Id, bool IsExpense)>();
            using (var r = cmd.ExecuteReader())
            {
                while (r.Read())
                {
                    raw.Add((Convert.ToInt32(r["ID"]),
                        r["Расход"] is not (null or DBNull) && Convert.ToBoolean(r["Расход"])));
                }
            }

            foreach (var (id, isExpense) in raw)
            {
                var actualPhaseId = ResolveActual(conn, null, TblPhase, id);
                phases.Add(new PhaseCorrectionInfo(id, isExpense,
                    ReadValues(conn, "Значения фазы", "Фаза", actualPhaseId)));
            }
        }

        return new OperationCorrectionData(operationId, comment, opValues, phases, registrationDate, operationTime);
    }

    /// <summary>Значения полей («Значения операции»/«Значения фазы») по владельцу.</summary>
    private Dictionary<int, string> ReadValues(OleDbConnection conn, string table, string ownerColumn, int ownerId)
    {
        var result = new Dictionary<int, string>();

        using var cmd = new OleDbCommand(
            $"SELECT [Поле], [Значение] FROM {Q(table)} WHERE {Q(ownerColumn)} = ?", conn);
        cmd.Parameters.Add("@owner", OleDbType.Integer).Value = ownerId;

        using var r = cmd.ExecuteReader();
        while (r.Read())
        {
            if (r["Поле"] is null or DBNull)
            {
                continue;
            }

            result[Convert.ToInt32(r["Поле"])] =
                r["Значение"] is null or DBNull ? string.Empty : r["Значение"].ToString() ?? string.Empty;
        }

        return result;
    }

    /// <summary>
    /// ДЕЙСТВУЮЩИЕ ФАЗЫ ОПЕРАЦИЙ одного направления: у каждой фазы перечисленных операций
    /// берётся её действующая версия (по цепочке «Актуальность»). Исправление заводит НОВУЮ
    /// фазу с новыми значениями, а старая остаётся при своей операции: читая её напрямую,
    /// детализация показывала бы значения до исправления.
    /// </summary>
    public IReadOnlyList<int> GetActualPhaseIds(IReadOnlyList<int> operationIds, bool isExpense)
    {
        const string TblPhase = "Фаза";

        var result = new List<int>();
        if (operationIds is null || operationIds.Count == 0)
        {
            return result;
        }

        // ID операций — целые из базы, подставляются литералами (как и в прочих местах: в ACE
        // список «?» внутри IN ненадёжен).
        var opList = string.Join(",", operationIds);

        using var conn = OpenConnection();
        var ids = new List<int>();
        using (var cmd = new OleDbCommand(
            $"SELECT [ID] FROM {Q(TblPhase)} WHERE [Операция] IN ({opList}) AND [Расход] = ? ORDER BY [ID]",
            conn))
        {
            cmd.Parameters.Add("@exp", OleDbType.Boolean).Value = isExpense;
            using var r = cmd.ExecuteReader();
            while (r.Read())
            {
                ids.Add(Convert.ToInt32(r["ID"]));
            }
        }

        foreach (var id in ids)
        {
            var actual = ResolveActual(conn, null, TblPhase, id);
            if (!result.Contains(actual))
            {
                result.Add(actual);
            }
        }

        return result;
    }

    /// <inheritdoc />
    public int? FindCreatingOperationOf(int objectId)
    {
        try
        {
            using var conn = OpenConnection();
            using var cmd = new OleDbCommand(
                "SELECT f.[Операция] AS Op " +
                "FROM ([Группы] g INNER JOIN [Фаза] f ON g.[Фаза] = f.[ID]) " +
                "WHERE g.[Объект] = ? AND f.[Расход] = False", conn);
            cmd.Parameters.Add("?", OleDbType.Integer).Value = objectId;

            var value = cmd.ExecuteScalar();
            return value is null or DBNull ? null : Convert.ToInt32(value);
        }
        catch
        {
            // Не прочли — зовущий скажет об этом сам.
            return null;
        }
    }

    /// <inheritdoc />
    public (DateTime? Registered, DateTime? Moment) GetOperationMoments(int operationId)
    {
        DateTime? registered = null;
        DateTime? moment = null;

        try
        {
            using var conn = OpenConnection();
            operationId = OriginalOperationId(conn, operationId);

            // Регистрация хранится у ОПЕРАЦИОННОГО БЛОКА: операции одного блока записаны
            // одним действием пользователя и регистрируются вместе.
            using (var cmd = new OleDbCommand(
                "SELECT blk.[Дата регистрации] AS R " +
                "FROM [Операции] op INNER JOIN [Операционные блоки] blk ON op.[Блок] = blk.[ID] " +
                "WHERE op.[ID] = ?", conn))
            {
                cmd.Parameters.Add("?", OleDbType.Integer).Value = operationId;
                if (cmd.ExecuteScalar() is DateTime reg)
                {
                    registered = reg;
                }
            }

            // Момент самой операции — наименьшая «Дата создания» её приходных объектов
            // (тем же расчётом, что и в отчёте остатков и оборотов).
            using (var cmd = new OleDbCommand(
                "SELECT MIN(o.[Дата создания]) AS D " +
                "FROM ([Группы] g INNER JOIN [Фаза] f ON g.[Фаза] = f.[ID]) " +
                "INNER JOIN [Объекты] o ON g.[Объект] = o.[ID] " +
                "WHERE f.[Расход] = False AND f.[Операция] = ?", conn))
            {
                cmd.Parameters.Add("?", OleDbType.Integer).Value = operationId;
                if (cmd.ExecuteScalar() is DateTime d)
                {
                    moment = d;
                }
            }

            // ПРИХОДА НЕТ («Потребить», «Удалить», «Передать» – ошибка пользователя, 20.10.2026: в «Детализации» не было момента) –
            // момент выбытия её расходных объектов: операция и есть их выбытие.
            if (moment is null)
            {
                using var cmd = new OleDbCommand(
                    "SELECT MIN(o.[Дата выбытия]) AS D " +
                    "FROM ([Группы] g INNER JOIN [Фаза] f ON g.[Фаза] = f.[ID]) " +
                    "INNER JOIN [Объекты] o ON g.[Объект] = o.[ID] " +
                    "WHERE f.[Расход] = True AND f.[Операция] = ?", conn);
                cmd.Parameters.Add("?", OleDbType.Integer).Value = operationId;
                if (cmd.ExecuteScalar() is DateTime d)
                {
                    moment = d;
                }
            }
        }
        catch
        {
            // Не прочли — строки дат просто не покажем.
        }

        return (registered, moment);
    }

    /// <inheritdoc />
    public (int Number, int Creation, int? Initiator)? GetOperationKind(int operationId)
    {
        try
        {
            using var conn = OpenConnection();
            using var cmd = new OleDbCommand(
                "SELECT [Номер операции] AS N, [Создание] AS C, [Инициатор] AS I " +
                "FROM [Операции] WHERE [ID] = ?", conn);
            cmd.Parameters.Add("?", OleDbType.Integer).Value = operationId;

            using var reader = cmd.ExecuteReader();
            if (!reader.Read() || reader["N"] is null or DBNull)
            {
                return null;
            }

            // ПУСТОЕ «Создание» — не служебная запись, а старая база: считаем такую
            // операцию пользовательской (0), как и отбор в списке операций.
            var creation = reader["C"] is null or DBNull ? 0 : Convert.ToInt32(reader["C"]);
            var initiator = reader["I"] is null or DBNull ? (int?)null : Convert.ToInt32(reader["I"]);
            return (Convert.ToInt32(reader["N"]), creation, initiator);
        }
        catch
        {
            return null;
        }
    }

    /// <summary>
    /// Данные для детализации операции исправления: характеристики до и после правки.
    /// Новые фазы принадлежат самой операции исправления, старые находятся по обратной
    /// ссылке «Актуальность»; по цепочкам фаз и версий операции определяется, ЧТО именно и
    /// В КАКОЙ РАЗ исправляли. Возвращает null, если это не операция исправления.
    /// </summary>
    public CorrectionBreakdownData? GetCorrectionBreakdown(int fixOperationId)
    {
        const string TblOperations = "Операции";
        const string TblPhase = "Фаза";

        using var conn = OpenConnection();

        // Новые фазы — те, что привязаны к операции исправления.
        var newPhases = new List<(int Id, bool IsExpense)>();
        using (var cmd = new OleDbCommand(
            $"SELECT [ID], [Расход] FROM {Q(TblPhase)} WHERE [Операция] = ? ORDER BY [Расход], [ID]", conn))
        {
            cmd.Parameters.Add("@op", OleDbType.Integer).Value = fixOperationId;
            using var r = cmd.ExecuteReader();
            while (r.Read())
            {
                newPhases.Add((Convert.ToInt32(r["ID"]),
                    r["Расход"] is not (null or DBNull) && Convert.ToBoolean(r["Расход"])));
            }
        }

        if (newPhases.Count == 0)
        {
            return null;
        }

        // Для каждой новой фазы — та старая, что на неё указывает.
        var oldPhases = new List<(int Id, bool IsExpense)>();
        var previousPhaseId = 0;
        foreach (var np in newPhases)
        {
            using var cmd = new OleDbCommand(
                $"SELECT [ID], [Расход] FROM {Q(TblPhase)} WHERE [Актуальность] = ?", conn);
            cmd.Parameters.Add("@new", OleDbType.Integer).Value = np.Id;

            using var r = cmd.ExecuteReader();
            if (!r.Read())
            {
                continue;
            }

            var prevId = Convert.ToInt32(r["ID"]);
            oldPhases.Add((prevId,
                r["Расход"] is not (null or DBNull) && Convert.ToBoolean(r["Расход"])));

            if (previousPhaseId == 0)
            {
                previousPhaseId = prevId;
            }
        }

        if (previousPhaseId == 0)
        {
            return null;
        }

        // ===== КАКУЮ ОПЕРАЦИЮ ИСПРАВИЛИ ЭТИМ ИСПРАВЛЕНИЕМ =====
        //
        // Исправление пишет записи в неизменном порядке: сперва новые фазы, следом ИСПРАВЛЕННУЮ
        // КОПИЮ операции, и только потом — саму операцию исправления. Значит, копия — это
        // ближайшая запись ПЕРЕД операцией исправления, на которую указывает чья-то
        // «Актуальность»: номера в базе растут, и между копией и исправлением ничего не
        // вклинивается. По копии находится и версия ДО правки — та, что на копию указывает.
        //
        // ЧЕГО ЭТО ПРАВИЛО ТРЕБУЕТ: чтобы между копией и исправлением никто не вписал в
        // «Операции» свою запись. Внутри одной работы это так по построению (обе записи идут
        // одной сделкой, подряд). Двум ЗАПУЩЕННЫМ ОДНОВРЕМЕННО программам на одном файле базы
        // это не гарантировано — но так с ней и не работают.
        //
        // ПОЧЕМУ НЕ «ОПЕРАЦИЯ СТАРОЙ ФАЗЫ», КАК БЫЛО. Фаза числится за той операцией, которая её
        // ЗАВЕЛА, а не за той, которую она описывает: при втором исправлении старую фазу заводило
        // ПЕРВОЕ исправление — и «исправленной операцией» оказывалось оно само. Детализация
        // выходила с двумя пустыми ярлыками, а «Было» и «Стало» показывали один и тот же текст.
        var copyOperationId = 0;
        using (var cmd = new OleDbCommand(
            $"SELECT MAX([ID]) FROM {Q(TblOperations)} WHERE [ID] < ? AND [ID] IN "
            + $"(SELECT [Актуальность] FROM {Q(TblOperations)} WHERE [Актуальность] IS NOT NULL)",
            conn))
        {
            cmd.Parameters.Add("@fix", OleDbType.Integer).Value = fixOperationId;
            var v = cmd.ExecuteScalar();
            if (v is not (null or DBNull))
            {
                copyOperationId = Convert.ToInt32(v);
            }
        }

        var oldOperationId = 0;
        if (copyOperationId > 0)
        {
            using var cmd = new OleDbCommand(
                $"SELECT [ID] FROM {Q(TblOperations)} WHERE [Актуальность] = ?", conn);
            cmd.Parameters.Add("@copy", OleDbType.Integer).Value = copyOperationId;
            var v = cmd.ExecuteScalar();
            if (v is not (null or DBNull))
            {
                oldOperationId = Convert.ToInt32(v);
            }
        }

        // Не нашлось (база правилась помимо программы) — прежнее правило: операция старой фазы.
        if (oldOperationId == 0)
        {
            using (var cmd = new OleDbCommand(
                $"SELECT [Операция] FROM {Q(TblPhase)} WHERE [ID] = ?", conn))
            {
                cmd.Parameters.Add("@id", OleDbType.Integer).Value = previousPhaseId;
                var v = cmd.ExecuteScalar();
                oldOperationId = v is null or DBNull ? 0 : Convert.ToInt32(v);
            }

            if (oldOperationId == 0)
            {
                return null;
            }

            copyOperationId = 0;
            using (var cmd = new OleDbCommand(
                $"SELECT [Актуальность] FROM {Q(TblOperations)} WHERE [ID] = ?", conn))
            {
                cmd.Parameters.Add("@id", OleDbType.Integer).Value = oldOperationId;
                var v = cmd.ExecuteScalar();
                if (v is not (null or DBNull))
                {
                    copyOperationId = Convert.ToInt32(v);
                }
            }
        }

        var newOperationId = copyOperationId > 0 ? copyOperationId : oldOperationId;

        // ОБЪЕКТЫ — У ПЕРВОЙ ВЕРСИИ. Копии операции объектов не несут (они остались за фазами
        // исходной записи), поэтому идём по «Актуальности» НАЗАД, до самой первой версии.
        var objectsOperationId = oldOperationId;
        for (var guard = 0; guard < 100; guard++)
        {
            using var cmd = new OleDbCommand(
                $"SELECT [ID] FROM {Q(TblOperations)} WHERE [Актуальность] = ?", conn);
            cmd.Parameters.Add("@next", OleDbType.Integer).Value = objectsOperationId;
            var v = cmd.ExecuteScalar();
            if (v is null or DBNull)
            {
                break;
            }

            var prev = Convert.ToInt32(v);
            if (prev == 0 || prev == objectsOperationId)
            {
                break;
            }

            objectsOperationId = prev;
        }

        string ReadComment(int opId)
        {
            using var cmd = new OleDbCommand(
                $"SELECT [Комментарий] FROM {Q(TblOperations)} WHERE [ID] = ?", conn);
            cmd.Parameters.Add("@id", OleDbType.Integer).Value = opId;
            var v = cmd.ExecuteScalar();
            return v is null or DBNull ? string.Empty : v.ToString() ?? string.Empty;
        }


        var oldSnapshots = oldPhases
            .Select(p => new CorrectionPhaseSnapshot(p.IsExpense,
                ReadValues(conn, "Значения фазы", "Фаза", p.Id)))
            .ToList();

        var newSnapshots = newPhases
            .Select(p => new CorrectionPhaseSnapshot(p.IsExpense,
                ReadValues(conn, "Значения фазы", "Фаза", p.Id)))
            .ToList();

        // CorrectedOperationId = ИСХОДНАЯ операция: объекты числятся за её фазами (исправление
        // заводит новые фазы без объектов и объекты не трогает), поэтому детализация объектов
        // берётся по ней — и на первом исправлении, и на любом последующем.
        return new CorrectionBreakdownData(
            objectsOperationId,
            ReadComment(oldOperationId),
            ReadValues(conn, "Значения операции", "Операция", oldOperationId),
            oldSnapshots,
            ReadComment(newOperationId),
            ReadValues(conn, "Значения операции", "Операция", newOperationId),
            newSnapshots);
    }
}
