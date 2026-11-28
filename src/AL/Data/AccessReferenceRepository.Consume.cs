using System.Data.OleDb;

namespace AL.Data;

/// <summary>
/// «17. ПОТРЕБИТЬ» (решения пользователя, 05.10.2026; см. <see cref="Consumption"/>): фактические объекты (целиком
/// либо часть) выбывают, потреблённые своим субъектом или работником. Запись – та же, что у «Удалить» текущим
/// моментом (<see cref="DeleteObjectPartsCore"/>): изъятие части служебным разделением, партии, освобождение и утеря
/// резерва, авто-резервирование и сверки форматов в конце блока; отличаются действие блока (20), номер операции
/// (33) и ключ потребителя в поле «Потребители» расходной фазы.
/// </summary>
public sealed partial class AccessReferenceRepository
{
    /// <inheritdoc />
    public int ConsumeObjects(int consumerId, IReadOnlyList<MergePartInput> parts, DateTime registrationDate,
        DateTime operationTime, string? comment, IReadOnlyList<PhaseValueData> expensePhaseValues,
        IReadOnlyList<PhaseValueData> operationValues, double addedWork = 0d, int? replacesOperationId = null,
        int? initiatorSubjectId = null)
    {
        if (consumerId <= 0 || GetSubjectById(consumerId) is null)
        {
            throw new InvalidOperationException("Выберите потребителя.");
        }

        // ПОТРЕБИТЕЛЬ – ЧЕЛОВЕК УЧЁТА: свой субъект (и «Я сам») либо работник; «чужой» потребителем не бывает
        // (решение пользователя, 05.10.2026) – ему вещь передают.
        if (GetSubjectGroup(consumerId) == SubjectSide.OtherTab)
        {
            throw new InvalidOperationException(
                "Потребителем может быть только свой субъект или работник. «Чужому» объекты передают («Передать/Получить»).");
        }

        // ДЕНЬГИ НЕ ПОТРЕБЛЯЮТ (решение пользователя, 09.10.2026): окно их не показывает (отбор «Кроме субъектных и
        // денежных»), здесь – страховка.
        using (var conn = OpenConnection())
        {
            foreach (var part in parts)
            {
                var (objRef, amounts) = ReadObjectRefAmounts(conn, null, part.SourceId);
                if (MeasureOfObjectTx(conn, null, objRef, amounts)?.IsMoney == true)
                {
                    throw new InvalidOperationException("Деньги потребить нельзя: их тратят, передавая («Передать/Получить»).");
                }
            }
        }

        EnsurePhaseServiceFields();
        return DeleteObjectPartsCore(parts, registrationDate, operationTime, comment, expensePhaseValues,
            operationValues, consumerId, addedWork, replacesOperationId, initiatorSubjectId);
    }

    /// <summary>
    /// Записать потребителя в поле «Потребители» расходной фазы. Поля ещё нет (база без фаз) – заводится здесь же,
    /// в той же транзакции (тот же приём, что у сторон сделки – WriteDealParty). Кэша нет: откат транзакции оставил
    /// бы в кэше ключ несуществующего поля.
    /// </summary>
    /// <summary>
    /// Потребитель ПЛАНОВОГО потребления (05.10.2026): значение «Потребители» в фазе операции 33, создавшей
    /// отрицательный плановый объект; нет – null (плановое удаление).
    /// </summary>
    private static int? PlannedConsumerOf(OleDbConnection conn, OleDbTransaction tx, int negativeId)
    {
        // ОСТАТОК ПЛАНА ПОМНИТ ПОТРЕБИТЕЛЯ (14.10.2026): недоизъятый план частичной актуализации рождается служебным изъятием части
        // (3, 4; прежде – самой актуализацией, 10), и без прохода назад следующая актуализация теряла потребителя. Идём к плану,
        // от которого остаток отделён, пока не найдём операцию 33.
        var id = negativeId;
        for (var guard = 0; guard < 100; guard++)
        {
            if (DirectPlannedConsumerOf(conn, tx, id) is int consumer)
            {
                return consumer;
            }

            using var up = new OleDbCommand(
                "SELECT TOP 1 e.[Объект] FROM (((([Группы] AS g INNER JOIN [Фаза] AS f ON g.[Фаза] = f.[ID]) "
                + "INNER JOIN [Операции] AS op ON f.[Операция] = op.[ID]) "
                + "INNER JOIN [Фаза] AS fe ON fe.[Операция] = op.[ID]) INNER JOIN [Группы] AS e ON e.[Фаза] = fe.[ID]) "
                + "INNER JOIN [Объекты] AS o ON e.[Объект] = o.[ID] "
                + "WHERE g.[Объект] = ? AND f.[Расход] = False AND fe.[Расход] = True AND o.[Плановый] = True "
                + "AND op.[Номер операции] IN (3, 4, 10)", conn, tx);
            up.Parameters.Add("?", OleDbType.Integer).Value = id;
            if (up.ExecuteScalar() is not { } prev || prev is DBNull || Convert.ToInt32(prev) == id)
            {
                return null;
            }

            id = Convert.ToInt32(prev);
        }

        return null;
    }

    private static int? DirectPlannedConsumerOf(OleDbConnection conn, OleDbTransaction tx, int negativeId)
    {
        using var cmd = new OleDbCommand(
            "SELECT TOP 1 v.[Значение] FROM ((([Группы] AS g INNER JOIN [Фаза] AS ph ON g.[Фаза] = ph.[ID]) "
            + "INNER JOIN [Операции] AS op ON ph.[Операция] = op.[ID]) INNER JOIN [Значения фазы] AS v ON v.[Фаза] = ph.[ID]) "
            + "INNER JOIN [Поля фазы] AS f ON v.[Поле] = f.[ID] "
            + "WHERE g.[Объект] = ? AND ph.[Расход] = False AND op.[Номер операции] = ? AND f.[Название поля] = ?", conn, tx);
        cmd.Parameters.Add("?", OleDbType.Integer).Value = negativeId;
        cmd.Parameters.Add("?", OleDbType.Integer).Value = Consumption.Operation;
        cmd.Parameters.Add("?", OleDbType.VarWChar).Value = DealParty.Consumers;
        var v = cmd.ExecuteScalar();
        return v is not (null or DBNull) && int.TryParse(v.ToString(), out var id) && id > 0 ? id : null;
    }

    private static void WriteConsumer(OleDbConnection conn, OleDbTransaction tx, int phaseId, int consumerId)
    {
        if (phaseId <= 0 || consumerId <= 0)
        {
            return;
        }

        int fieldId;
        using (var find = new OleDbCommand(
                   "SELECT [ID] FROM [Поля фазы] WHERE [Название поля] = ? AND [Расходы] = True", conn, tx))
        {
            find.Parameters.Add("?", OleDbType.VarWChar).Value = DealParty.Consumers;
            var v = find.ExecuteScalar();
            if (v is null or DBNull)
            {
                int order;
                using (var last = new OleDbCommand("SELECT MAX([Порядок]) FROM [Поля фазы] WHERE [Расходы] = True", conn, tx))
                {
                    var m = last.ExecuteScalar();
                    order = m is null or DBNull ? 1 : Convert.ToInt32(m) + 1;
                }

                fieldId = InsertTx(conn, tx, "Поля фазы",
                    ("Название поля", OleDbType.VarWChar, DealParty.Consumers),
                    ("Расходы", OleDbType.Boolean, true),
                    ("Порядок", OleDbType.Integer, order));
            }
            else
            {
                fieldId = Convert.ToInt32(v);
            }
        }

        InsertRowTx(conn, tx, "Значения фазы",
            ("Фаза", OleDbType.Integer, phaseId),
            ("Поле", OleDbType.Integer, fieldId),
            ("Значение", OleDbType.LongVarWChar, consumerId.ToString(System.Globalization.CultureInfo.InvariantCulture)));
    }
}
