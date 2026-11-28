using System.Data.OleDb;

namespace AL.Data;

/// <summary>
/// СЛУЖЕБНОЕ ИЗЪЯТИЕ ЧАСТИ ОДНИМ ВЫЗОВОМ: объект делится служебным «Разделить» (штучный) либо «Разрезать» (прочие) на взятую часть и
/// остаток – точные копии исходного (субъект, название, срок, плановость, контрагент, устройство), различаются величиной и трудом;
/// партии – по методу выбытия (TakeLots). Резерв – забота вызывающего.
/// Заведено для актуализации отрицательного плана (решение пользователя, 14.10.2026: «остатки актуализации отрицательного – тоже
/// изъятием части»; прежде остатки факта и плана писала сама операция «Актуализировать» в своей приходной фазе).
/// </summary>
public sealed partial class AccessReferenceRepository
{
    private (int PartId, int RestId) SplitOffTx(OleDbConnection conn, OleDbTransaction tx, int blockId, int objectId,
        Amounts taken, Amounts rest, Labor partWork, Labor restWork, DateTime at)
    {
        int subj, objRef;
        DateTime created;
        bool planned, composite, complex;
        object? contra;
        using (var cmd = new OleDbCommand(
                   $"SELECT [Субъект],[Объект],[Дата создания],[Плановый],[Контрагент],{ObjectTraits.CompositeOfObjectSql()}," +
                   $"{ObjectTraits.ComplexOfObjectSql()} FROM [Объекты] WHERE [ID] = ?", conn, tx))
        {
            cmd.Parameters.Add("?", OleDbType.Integer).Value = objectId;
            using var r = cmd.ExecuteReader();
            if (!r.Read())
            {
                throw new InvalidOperationException("Объект для изъятия части не найден.");
            }

            subj = r["Субъект"] is null or DBNull ? 0 : Convert.ToInt32(r["Субъект"]);
            objRef = r["Объект"] is null or DBNull ? 0 : Convert.ToInt32(r["Объект"]);
            created = r["Дата создания"] is null or DBNull ? at : Convert.ToDateTime(r["Дата создания"]);
            planned = r["Плановый"] is not (null or DBNull) && Convert.ToBoolean(r["Плановый"]);
            contra = r["Контрагент"] is null or DBNull ? null : Convert.ToInt32(r["Контрагент"]);
            composite = r["Составной"] is not (null or DBNull) && Convert.ToBoolean(r["Составной"]);
            complex = r["Сложный"] is not (null or DBNull) && Convert.ToBoolean(r["Сложный"]);
        }

        var splitNum = SplitOpNumber(IsPieceObjectTx(conn, tx, objectId));
        var splitOpId = InsertTx(conn, tx, "Операции",
            ("Блок", OleDbType.Integer, blockId),
            ("Номер операции", OleDbType.Integer, splitNum),
            ("Создание", OleDbType.Integer, 1),
            ("Плановая", OleDbType.Boolean, planned),
            ("Комментарий", OleDbType.LongVarWChar,
                AL.Services.OperationDefaults.ForService(splitNum, "Разделение при изъятии", SplitOpFallback(splitNum))));

        var splitExpense = InsertTx(conn, tx, "Фаза",
            ("Операция", OleDbType.Integer, splitOpId), ("Расход", OleDbType.Boolean, true));
        InsertRowTx(conn, tx, "Группы",
            ("Фаза", OleDbType.Integer, splitExpense), ("Объект", OleDbType.Integer, objectId));
        SetDeparted(conn, tx, "Объекты", objectId, at);

        var splitIncome = InsertTx(conn, tx, "Фаза",
            ("Операция", OleDbType.Integer, splitOpId), ("Расход", OleDbType.Boolean, false));

        int Half(Amounts amount, Labor work)
        {
            var id = InsertTx(conn, tx, "Объекты", ObjectFields(amount,
                ("Субъект", OleDbType.Integer, subj),
                ("Объект", OleDbType.Integer, objRef),
                ("Дата создания", OleDbType.DBTimeStamp, created),
                (WorkTimeRule.Column, OleDbType.Double, work),
                ("Составной", OleDbType.Boolean, composite),
                ("Сложный", OleDbType.Boolean, complex),
                ("Плановый", OleDbType.Boolean, planned),
                ("Контрагент", OleDbType.Integer, contra)));
            InsertRowTx(conn, tx, "Группы",
                ("Фаза", OleDbType.Integer, splitIncome), ("Объект", OleDbType.Integer, id));
            return id;
        }

        var partId = Half(taken, partWork);
        var restId = Half(rest, restWork);
        TakeLots(conn, tx, objectId, partId, restId, at);
        return (partId, restId);
    }
}
