using System.Data.OleDb;
using AL.Services;

namespace AL.Data;

public sealed partial class AccessReferenceRepository
{
    private bool IsWorkerTransferTx(OleDbConnection conn, OleDbTransaction tx, int workerId,
        int operationNumber, int givenCount, int takenCount)
        => operationNumber == OperationVerbs.Transfer && givenCount > 0 && takenCount == 0
            && SubjectGroupTx(conn, tx, workerId) == SubjectSide.WorkerTab;

    private bool IsMoneyPartTx(OleDbConnection conn, OleDbTransaction tx, MergePartInput part)
    {
        var (objRef, amounts) = ReadObjectRefAmounts(conn, tx, part.SourceId);
        return MeasureOfObjectTx(conn, tx, objRef, amounts)?.IsMoney == true;
    }

    // Деньги и вещи получают отдельные блоки, но фиксируются одной транзакцией.
    // Внутренняя передача в обмене/займе сюда не попадает.
    private (int OperationId, int BlockId) WriteWorkerTransferTx<T>(OleDbConnection conn, OleDbTransaction tx,
        IReadOnlyList<T> given, ExchangeSideInput side, double givenWork,
        Func<T, bool> isMoney, Func<IReadOnlyList<T>, int?, double, (int OperationId, int BlockId)> write)
    {
        var groups = given.GroupBy(isMoney).OrderByDescending(g => g.Key).ToList();
        (int OperationId, int BlockId) result = default;
        foreach (var group in groups)
        {
            var parts = group.ToArray();
            int? salaryBlock = group.Key
                ? InsertTx(conn, tx, "Операционные блоки",
                    ("Дата регистрации", OleDbType.DBTimeStamp, Sec(side.RegistrationDate)),
                    ("Действие", OleDbType.Integer, OperationAction.PaySalary))
                : null;
            var written = write(parts, salaryBlock, givenWork * parts.Length / given.Count);
            if (result.BlockId == 0) result = written;
        }

        return result;
    }
}
