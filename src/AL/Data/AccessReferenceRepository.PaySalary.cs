using System.Data.OleDb;
using AL.Services;

namespace AL.Data;

/// <summary>
/// «21. ВЫПЛАТИТЬ ЗАРПЛАТУ» (решение пользователя, 26.10.2026: выделено из «Выполнить работу»). НОМЕРА ОПЕРАЦИЙ ПРЕЖНИЕ, ДЕЙСТВИЕ
/// БЛОКА – НОВОЕ (<see cref="OperationAction.PaySalary"/>). Запись – та же, что у выплат «Выполнить работу»: каждая выплата –
/// отдельной передачей (11) работнику, Труд денег перед выбытием – работнику актом «Начислить труд» (34, случай «Зарплата»).
/// Только фактические деньги своего субъекта; будущим моментом – плановая выплата (обязательство перед работником).
/// </summary>
public sealed partial class AccessReferenceRepository
{
    /// <inheritdoc />
    public void PaySalary(int subjectId, int workerId, IReadOnlyList<MergePartInput> parts, DateTime registrationDate,
        DateTime operationTime, string? comment, IReadOnlyList<PhaseValueData> expensePhaseValues,
        IReadOnlyList<PhaseValueData> operationValues, double addedWork = 0d, int? replacesOperationId = null)
    {
        if (workerId <= 0 || GetSubjectById(workerId) is null || GetSubjectGroup(workerId) != SubjectSide.WorkerTab)
        {
            throw new InvalidOperationException("Зарплату выплачивают работнику.");
        }

        if (parts.Count == 0)
        {
            throw new InvalidOperationException("Не выбраны деньги.");
        }

        var regDate = Sec(registrationDate);
        var opTime = Sec(operationTime);
        // ПЛАНОВАЯ ВЫПЛАТА (решение пользователя, 26.10.2026: «как было в «Выполнить работу»»): будущим моментом – отрицательное
        // обязательство перед работником; Труд денег перейдёт к нему при актуализации (PlanOriginAction узнаёт действие блока).
        var planned = opTime > regDate;

        var side = new ExchangeSideInput(regDate, opTime, comment, expensePhaseValues, Array.Empty<PhaseValueData>(), operationValues);
        var step = "старт";
        using var conn = OpenConnection();
        using var tx = BeginTx(conn);
        try
        {
            if (replacesOperationId is int original)
            {
                step = "отмена исправляемой операции";
                UndoLatestOperationTx(conn, tx, original, OperationAction.PaySalary, subjectId);
            }

            step = "проверка денег";
            foreach (var part in parts)
            {
                var (objRef, amounts) = ReadObjectRefAmounts(conn, tx, part.SourceId);
                if (MeasureOfObjectTx(conn, tx, objRef, amounts)?.IsMoney != true)
                {
                    throw new AutoMergeStructureException("Зарплату выплачивают деньгами.");
                }
            }

            step = "блок";
            var blockId = InsertTx(conn, tx, "Операционные блоки",
                ("Дата регистрации", OleDbType.DBTimeStamp, regDate),
                ("Действие", OleDbType.Integer, OperationAction.PaySalary));

            step = "выплаты";
            var none = Array.Empty<MergePartInput>();
            // «РАБОТА ВЫПОЛНЕНА» – НА ВЫПЛАЧИВАЕМЫЕ ДЕНЬГИ (решение пользователя, 26.10.2026), поровну между выплатами, как у «Передать»:
            // сейчас – на отдаваемое до выбытия, будущим моментом – на зарезервированные под обязательство деньги.
            var share = addedWork > 0d ? addedWork / parts.Count : 0d;
            foreach (var part in parts)
            {
                if (planned)
                {
                    ExchangePlannedCore(conn, tx, subjectId, workerId, new[] { part }, none,
                        side, side, OperationVerbs.Transfer, UserSettings.Current.MainCurrency, blockId);
                    continue;
                }

                ExchangeObjectsCore(conn, tx, subjectId, workerId, new[] { part }, none,
                    side, side, OperationVerbs.Transfer, UserSettings.Current.MainCurrency, blockId, givenWork: share,
                    salaryTransfer: true);
            }

            if (planned && addedWork > 0d)
            {
                AddWorkToPlannedGivenTx(conn, tx, blockId, subjectId, addedWork, regDate);
            }

            AutoReserveOfBlock(conn, tx, blockId);
            CommitTx(conn, tx);
        }
        catch (Exception ex)
        {
            try { tx.Rollback(); } catch { /* уже откачена */ }
            throw ex is AutoMergeStructureException
                ? new AutoMergeStructureException(ex.Message)
                : ex is NoReserveForWorkException ? ex : StepError(step, ex);
        }
    }
}
