using System;
using System.Collections.Generic;
using System.Data.OleDb;

namespace AL.Data;

/// <summary>
/// СОЗДАНИЕ ПЛАНОВОЙ ПАРЫ АВТО-СОЕДИНЯЕТ ЕЁ ПОЛОВИНЫ (решение пользователя, 11.09.2026).
/// Обязательства соединяются по тем же правилам, что и фактические объекты; свойства у них —
/// ещё срок, контрагент и знак (см. MergeIdentical). Пара пишется у обеих сторон, поэтому и
/// соединяются обе половины: у получателя плюс с плюсом, у отдающего минус с минусом, — и пара
/// остаётся парой.
/// </summary>
public sealed partial class AccessReferenceRepository
{
    /// <summary>
    /// Авто-соединить живые плановые объекты, пришедшие в блоке <paramref name="blockId"/>, с их
    /// тёзками. Берутся из самого блока, а не из списков вызывающего: половины пишутся в разных
    /// местах (обе стороны, одалживание пишет в один блок передачу и возврат), и ни одну не забыть.
    /// </summary>
    private void MergePlannedOfBlock(OleDbConnection conn, OleDbTransaction tx, int blockId)
    {
        var arrived = new List<(int Id, int Subj, int ObjRef, DateTime Term, int Qty, double Mass, decimal Sum)>();
        using (var cmd = new OleDbCommand(
            "SELECT DISTINCT ob.[ID], ob.[Субъект], ob.[Объект], ob.[Дата создания], " +
            "ob.[Количество], ob.[Масса], ob.[Сумма] " +
            "FROM (([Группы] g INNER JOIN [Фаза] ph ON g.[Фаза] = ph.[ID]) " +
            "INNER JOIN [Операции] o ON ph.[Операция] = o.[ID]) " +
            "INNER JOIN [Объекты] ob ON g.[Объект] = ob.[ID] " +
            "WHERE o.[Блок] = ? AND ph.[Расход] = False AND ob.[Плановый] = True " +
            "AND ob.[Дата выбытия] IS NULL ORDER BY ob.[ID]", conn, tx))
        {
            cmd.Parameters.Add("?", OleDbType.Integer).Value = blockId;
            using var r = cmd.ExecuteReader();
            while (r.Read())
            {
                if (r["Дата создания"] is null or DBNull)
                {
                    continue;
                }

                arrived.Add((
                    Convert.ToInt32(r["ID"]),
                    r["Субъект"] is null or DBNull ? 0 : Convert.ToInt32(r["Субъект"]),
                    r["Объект"] is null or DBNull ? 0 : Convert.ToInt32(r["Объект"]),
                    Convert.ToDateTime(r["Дата создания"]),
                    r["Количество"] is null or DBNull ? 0 : Convert.ToInt32(r["Количество"]),
                    r["Масса"] is null or DBNull ? 0d : Convert.ToDouble(r["Масса"]),
                    r["Сумма"] is null or DBNull ? 0m : Convert.ToDecimal(r["Сумма"])));
            }
        }

        // По порядку записи; уже соединённые предыдущим шагом MergeIdentical пропускает сам.
        foreach (var a in arrived)
        {
            MergeIdentical(conn, tx, a.Subj, blockId, a.Term, a.Id, a.ObjRef, a.Term,
                a.Qty, a.Mass, a.Sum, isFuture: true);
        }
    }

    /// <summary>
    /// Номера объектов, пришедших (фаза-приход) в блоке <paramref name="blockId"/>. Нужны
    /// авто-соединению плановых «только с существовавшими до операции»: у новых плановых частей
    /// срок общий, и по дате их от прежних не отличить.
    /// </summary>
    private static HashSet<int> IncomingOfBlock(OleDbConnection conn, OleDbTransaction tx, int blockId)
    {
        var ids = new HashSet<int>();
        using var cmd = new OleDbCommand(
            "SELECT g.[Объект] FROM ([Группы] g INNER JOIN [Фаза] ph ON g.[Фаза] = ph.[ID]) " +
            "INNER JOIN [Операции] o ON ph.[Операция] = o.[ID] " +
            "WHERE o.[Блок] = ? AND ph.[Расход] = False", conn, tx);
        cmd.Parameters.Add("?", OleDbType.Integer).Value = blockId;
        using var r = cmd.ExecuteReader();
        while (r.Read())
        {
            if (r[0] is not (null or DBNull))
            {
                ids.Add(Convert.ToInt32(r[0]));
            }
        }

        return ids;
    }
}
