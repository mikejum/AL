using System.Data.OleDb;

namespace AL.Data;

/// <summary>Плановая передача с «Работой выполнена», а зарезервированного под неё объекта нет – Рв отнести не на что.</summary>
public sealed class NoReserveForWorkException : InvalidOperationException
{
    public const string Text =
        "При плановой передаче трудовое время записывается на зарезервированный под неё объект, а такого нет. Очистите поле «Работа выполнена».";

    public NoReserveForWorkException() : base(Text) { }
}

/// <summary>
/// «РАБОТА ВЫПОЛНЕНА» В СДЕЛКАХ (решение пользователя, 04.10.2026): «Передать/Получить», «Обменять», «Одолжить» –
/// рабочее время получения относится на ПОЛУЧЕННОЕ (фактический объект либо обязательство), время передачи – на передаваемое.
/// Сделка пишется разными путями (по объектам и по названиям, фактически и планово),
/// поэтому Рв дописывается ОДНИМ общим шагом сразу после записи: на полученные объекты только что записанного
/// блока, поровну, операцией «Начислить труд» (34) того же блока (15.10.2026) – «Отменить» снимает его вместе с блоком.
/// </summary>
public sealed partial class AccessReferenceRepository
{
    /// <summary>
    /// «РАБОТА ВЫПОЛНЕНА» ПРИ ПЕРЕДАЧЕ (решение пользователя, 04.10.2026) – на ПЕРЕДАВАЕМЫЕ объекты, поровну, ВНУТРИ блока
    /// передачи: операцией «Начислить труд» (34) того же блока (15.10.2026), и передаётся уже преемник. Так «Отменить»
    /// снимает и Рв, и передачу разом. Возвращает: прежний ключ → ключ, который передавать.
    /// </summary>
    private Dictionary<int, int> AddWorkToGivenTx(OleDbConnection conn, OleDbTransaction tx, int blockId,
        IReadOnlyList<int> given, double work, DateTime opTime)
    {
        var map = given.Distinct().ToDictionary(id => id, id => id);
        if (work <= 0d || map.Count == 0)
        {
            return map;
        }

        // ОДНОЙ ОПЕРАЦИЕЙ «НАЧИСЛИТЬ ТРУД» (34) ДО ПЕРЕДАЧИ (решение пользователя, 15.10.2026; прежде – прямо в рождённое блоком
        // и служебной «Рабочее время» (15) существующему): передаётся уже преемник.
        var share = WorkTimeRule.Round(work / map.Count) ?? 0d;
        foreach (var id in map.Keys)
        {
            CreditLabour(tx, SubjectOfObjectTx(conn, tx, id), id, share);
        }

        var successors = WriteLabourOfBlock(conn, tx, blockId);
        foreach (var id in map.Keys.ToList())
        {
            if (successors.TryGetValue(id, out var newId))
            {
                map[id] = newId;
            }
        }

        return map;
    }

    /// <summary>
    /// ПЛАНОВАЯ ПЕРЕДАЧА (решение пользователя, 04.10.2026): на отрицательный объект (обязательство) Рв не пишется –
    /// только на ЗАРЕЗЕРВИРОВАННЫЙ под передачу положительный (вещь, заменённая в блоке такой же с резервом, рождена
    /// блоком – Рв вписывается ей). Зарезервированного нет (резервирование выключено, вещи нет – передача по названиям)
    /// – отказ <see cref="NoReserveForWorkException"/>, транзакция не фиксируется.
    /// </summary>
    private void AddWorkToPlannedGivenTx(OleDbConnection conn, OleDbTransaction tx, int blockId, int subjectId,
        double work, DateTime opTime)
    {
        if (work <= 0d)
        {
            return;
        }

        var reserved = new List<int>();
        using (var cmd = new OleDbCommand(
                   "SELECT DISTINCT o.[ID] FROM (([Объекты] AS o INNER JOIN [Группы] AS g ON g.[Объект] = o.[ID]) "
                   + "INNER JOIN [Фаза] AS f ON g.[Фаза] = f.[ID]) INNER JOIN [Операции] AS op ON f.[Операция] = op.[ID] "
                   + $"WHERE op.[Блок] = ? AND f.[Расход] = False AND o.[Субъект] = ? AND o.[Дата выбытия] IS NULL "
                   + $"AND (o.[Плановый] = False OR o.[Плановый] IS NULL) AND o.{Q(ObjectReserve.Column)} IS NOT NULL "
                   + $"AND o.{Q(ObjectReserve.Column)} <> {ObjectReserve.Free}", conn, tx))
        {
            cmd.Parameters.Add("?", OleDbType.Integer).Value = blockId;
            cmd.Parameters.Add("?", OleDbType.Integer).Value = subjectId;
            using var r = cmd.ExecuteReader();
            while (r.Read())
            {
                reserved.Add(Convert.ToInt32(r[0]));
            }
        }

        if (reserved.Count == 0)
        {
            throw new NoReserveForWorkException();
        }

        AddWorkToGivenTx(conn, tx, blockId, reserved, work, opTime);
    }

    public void AddWorkToReceived(int subjectId, double work)
    {
        if (work <= 0d || subjectId == 0)
        {
            return;
        }

        using var conn = OpenConnection();
        using var tx = BeginTx(conn);
        try
        {
            AddWorkToReceivedTx(conn, tx, subjectId, work);
            CommitTx(conn, tx);
        }
        catch
        {
            try { tx.Rollback(); } catch { /* игнорируем */ }
            throw;
        }
    }

    /// <summary>Рв, отложенное окном сделки (StageReceivedWork): пишется перед фиксацией её транзакции.</summary>
    private (int Subject, double Work, int? ToolId)? _stagedReceivedWork;

    /// <inheritdoc />
    public void StageReceivedWork(int subjectId, double work)
        => StageReceivedWork(subjectId, work, LabourTool.EffectiveObjectId);

    public void StageReceivedWork(int subjectId, double work, int? toolId)
        => _stagedReceivedWork = work > 0d && subjectId != 0 ? (subjectId, work, toolId) : null;

    /// <summary>
    /// «РАБОТА ВЫПОЛНЕНА» НА ПОЛУЧЕННОЕ – В ТРАНЗАКЦИИ СДЕЛКИ (решение пользователя, 08.10.2026: все записи действия – одной
    /// транзакцией; прежде окно писало Рв отдельно после сделки). Зовётся перед tx.Commit() всех сделок; отложенное расходуется.
    /// </summary>
    private void ApplyStagedReceivedWorkTx(OleDbConnection conn, OleDbTransaction tx)
    {
        if (_stagedReceivedWork is not { } w)
        {
            return;
        }

        _stagedReceivedWork = null;
        using var tool = LabourTool.UseForOperation(w.ToolId);
        AddWorkToReceivedTx(conn, tx, w.Subject, w.Work);
    }

    /// <summary>Рв поровну на полученное субъектом в последнем блоке (блок только что записанной сделки).</summary>
    private void AddWorkToReceivedTx(OleDbConnection conn, OleDbTransaction tx, int subjectId, double work)
    {
        {
            int blockId;
            using (var cmd = new OleDbCommand("SELECT MAX([ID]) FROM [Операционные блоки]", conn, tx))
            {
                blockId = cmd.ExecuteScalar() is { } v and not DBNull ? Convert.ToInt32(v) : 0;
            }

            // Полученное: приход сделок блока (11; 12, 13 – прежние записи; 21 – возврат) у нашего субъекта.
            var received = new List<(int Id, bool Departed)>();
            using (var cmd = new OleDbCommand(
                       "SELECT o.[ID], o.[Дата выбытия] FROM (([Объекты] AS o INNER JOIN [Группы] AS g ON g.[Объект] = o.[ID]) "
                       + "INNER JOIN [Фаза] AS f ON g.[Фаза] = f.[ID]) INNER JOIN [Операции] AS op ON f.[Операция] = op.[ID] "
                       + "WHERE op.[Блок] = ? AND f.[Расход] = False AND op.[Номер операции] = 11 "
                       + "AND o.[Субъект] = ?", conn, tx))
            {
                cmd.Parameters.Add("?", OleDbType.Integer).Value = blockId;
                cmd.Parameters.Add("?", OleDbType.Integer).Value = subjectId;
                using var r = cmd.ExecuteReader();
                while (r.Read())
                {
                    received.Add((Convert.ToInt32(r[0]), r[1] is not (null or DBNull)));
                }
            }

            if (received.Count == 0)
            {
                return;
            }

            // ПОЛУЧЕННОЕ ТУТ ЖЕ АВТО-СОЕДИНИЛОСЬ с тёзкой (20) – Рв ложится на итоговую кучу (FinalOfMerge в WriteLabourOfBlock);
            // начисляет «Начислить труд» (34), прямо в полученное не пишется (решение пользователя, 15.10.2026).
            var share = work / received.Count;
            foreach (var x in received)
            {
                CreditLabour(tx, subjectId, x.Id, WorkTimeRule.Round(share) ?? 0d);
            }

            WriteLabourOfBlock(conn, tx, blockId);
        }
    }

    /// <summary>Субъект – владелец объекта (0 – нет).</summary>
    private static int SubjectOfObjectTx(OleDbConnection conn, OleDbTransaction tx, int objectId)
    {
        using var cmd = new OleDbCommand("SELECT [Субъект] FROM [Объекты] WHERE [ID] = ?", conn, tx);
        cmd.Parameters.Add("?", OleDbType.Integer).Value = objectId;
        return cmd.ExecuteScalar() is { } v and not DBNull ? Convert.ToInt32(v) : 0;
    }
}
