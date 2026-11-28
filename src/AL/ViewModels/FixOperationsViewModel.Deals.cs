using AL.Data;
using AL.Services;

namespace AL.ViewModels;

public sealed partial class FixOperationsViewModel
{
    private bool? TryOpenExchangeCorrection(int operationId)
    {
        if (AppState.CurrentSubjectId is not int subject
            || Repo.GetTemplateSample(operationId) is not { Operations.Count: 2 } sample)
        {
            return null;
        }

        if (sample.Sources.Count == 0 && sample.Operations.All(o => o.SelectedSources is null))
        {
            return TryOpenPlannedExchangeByNames(sample, operationId, subject);
        }

        var given = sample.Operations.FirstOrDefault(o => o.SelectedSources is { Count: > 0 }
            || o.Expense.Count > 0 && o.Income.Count == 0);
        var received = sample.Operations.FirstOrDefault(o => o.Id != given?.Id && o.Expense.Count == 0 && o.Income.Count > 0);
        var sources = given?.SelectedSources ?? sample.Sources;
        if (given is null || received is null || received.Income.Any(i => i.SubjectId != subject || i.Amounts.AnyNegative)
            || sources.Count == 0 || sources.Any(s => s.Origin.SubjectId != subject || s.Origin.Amounts.AnyNegative)
            || Repo.GetSubjectById(RecordedParty(given.Receiver, given.Income.Where(i => i.SubjectId == subject).ToArray())) is not { } receiver
            || Repo.GetSubjectById(RecordedParty(received.Sender, received.Income)) is not { } sender
            || Repo.GetOperationMoments(given.Id).Moment is not { } giveMoment
            || Repo.GetOperationMoments(received.Id).Moment is not { } receiveMoment)
        {
            return null;
        }

        ExchangeOperationViewModel giveEditor;
        ManualExchangeViewModel receiveEditor;
        using (Repo.ReadMemo())
        {
            giveEditor = new ExchangeOperationViewModel(Repo, Dialog, _shell, subject, AppState.CurrentSubjectName,
                receiver.Id, receiver.Name, sources.Select(s => s.Origin.Id).ToArray(), Array.Empty<int>())
            {
                CorrectionOperationId = given.Id,
                DeferWrite = true
            };
            if (!giveEditor.Load())
            {
                return false;
            }

            giveEditor.FillCorrection(sample with { Operations = new[] { given }, Sources = sources }, giveMoment);
            var items = received.Income.Select(i => ManualExchangeViewModel.Sample.Of(i.Name, i.Amounts.Abs())).ToArray();
            receiveEditor = new ManualExchangeViewModel(Repo, AppState, Dialog, _shell, sender.Id, sender.Name,
                receive: true, samples: items)
            {
                CorrectionOperationId = received.Id,
                DeferWrite = true
            };
            receiveEditor.FillCorrection(sample with { Operations = new[] { received } }, receiveMoment);
        }

        bool ConfirmGive() => _shell.ShowModal(giveEditor) == true;
        bool ConfirmReceipt() => _shell.ShowModal(receiveEditor) == true;
        try
        {
            if (!(sample.ExchangeReceiptFirst ? ConfirmReceipt() && ConfirmGive() : ConfirmGive() && ConfirmReceipt())
                || giveEditor.CollectedGiven is not { } parts || giveEditor.CollectedGiveSide is not { } giveSide
                || receiveEditor.CollectedItems is not { } items || receiveEditor.CollectedSide is not { } receiveSide)
            {
                return false;
            }

            if (!giveEditor.Labour.ToolChanged && !receiveEditor.Labour.ToolChanged
                && giveEditor.TransferInputsUnchanged(giveSide, giveEditor.GivenWork, parts)
                && receiveEditor.ReceiptInputsUnchanged(receiveSide, receiveEditor.CollectedWork))
            {
                var giveFields = giveEditor.Fields.Concat(giveEditor.GiveExpenseFields).Concat(giveEditor.GiveIncomeFields);
                Repo.CorrectOperations(new[]
                {
                    ReadSideCorrection(given.Id, giveSide, giveFields),
                    ReadSideCorrection(received.Id, receiveSide, receiveEditor.GiveOpFields)
                }, subject);
            }
            else
            {
                Repo.StageReceivedWork(subject, receiveEditor.CollectedWork, receiveEditor.Labour.ToolId);
                using var labourToolScope = giveEditor.Labour.UseTool();
                Repo.ExchangeWithoutSync(subject, receiver.Id, parts, giveSide, items, receiveSide,
                    UserSettings.Current.MainCurrency, giveEditor.GivenWork, sender.Id, operationId);
            }

            return true;
        }
        finally
        {
            Repo.DiscardStaged();
        }
    }

    private bool? TryOpenPlannedExchangeByNames(TemplateSample sample, int operationId, int subject)
    {
        var given = sample.Operations.FirstOrDefault(o => o.Income.Any(i => i.SubjectId == subject && i.Amounts.AnyNegative));
        var received = sample.Operations.FirstOrDefault(o => o.Income.Any(i => i.SubjectId == subject && !i.Amounts.AnyNegative));
        if (given is null || received is null || given.Id == received.Id
            || sample.Operations.Any(o => o.Income.Any(i => !i.Planned))
            || Repo.GetOperationMoments(given.Id).Moment is not { } giveMoment
            || Repo.GetOperationMoments(received.Id).Moment is not { } receiveMoment)
        {
            return null;
        }

        var outgoing = given.Income.Where(i => i.SubjectId == subject && i.Amounts.AnyNegative).ToArray();
        var incoming = received.Income.Where(i => i.SubjectId == subject && !i.Amounts.AnyNegative).ToArray();
        if (outgoing.Length != incoming.Length
            || Repo.GetSubjectById(RecordedParty(0, outgoing.Concat(incoming).ToArray())) is not { } party)
        {
            return null;
        }

        ManualExchangeViewModel editor;
        using (Repo.ReadMemo())
        {
            var items = outgoing.Select(i => ManualExchangeViewModel.Sample.Of(i.Name, i.Amounts.Abs())).ToArray();
            editor = new ManualExchangeViewModel(Repo, AppState, Dialog, _shell, party.Id, party.Name, samples: items)
            {
                CorrectionOperationId = operationId
            };
            editor.FillTwoSideCorrection(sample with
            {
                Operations = new[] { given with { Income = outgoing }, received with { Income = incoming } }
            }, giveMoment, receiveMoment);
        }

        return _shell.ShowModal(editor) == true;
    }

    private OperationTextCorrection ReadSideCorrection(int id, ExchangeSideInput side, IEnumerable<FieldEntry> fields)
        => LatestOperationEdit.ReadText(Repo, id, side.Comment ?? string.Empty, fields, group => group switch
        {
            "phaseExpense" => side.ExpensePhaseValues,
            "phaseIncome" => side.IncomePhaseValues,
            _ => side.OperationValues
        });

    private bool? TryOpenBorrowCorrection(int operationId)
    {
        if (Repo.GetTemplateSample(operationId, includeServiceOperation: OperationVerbs.Transfer) is not { Operations: [var received, var returned] } sample
            || returned.Number != OperationVerbs.Transfer || received.Income.Count == 0
            || Repo.GetOperationMoments(received.Id).Moment is not { } moment
            || Repo.GetOperationMoments(returned.Id).Moment is not { } returnMoment
            || AppState.CurrentSubjectId is not int subject
            || received.Income.Any(i => i.SubjectId != subject || i.Amounts.AnyNegative)
            || Repo.GetSubjectById(RecordedParty(received.Sender, received.Income)) is not { } party)
        {
            return null;
        }

        var items = received.Income.Select(i => ManualExchangeViewModel.Sample.Of(i.Name, i.Amounts.Abs())).ToList();
        ManualExchangeViewModel editor;
        using (Repo.ReadMemo())
        {
            editor = new ManualExchangeViewModel(Repo, AppState, Dialog, _shell, party.Id, party.Name,
                receive: true, samples: items, borrow: true)
            {
                CorrectionOperationId = operationId
            };
            editor.FillTwoSideCorrection(sample, moment, returnMoment);
        }

        return _shell.ShowModal(editor) == true;
    }

    private bool? TryOpenLendCorrection(int operationId)
    {
        if (AppState.CurrentSubjectId is not int subject
            || Repo.GetTemplateSample(operationId, includeServiceOperation: OperationVerbs.Transfer) is not { Operations: [var given, var returned] } sample
            || returned.Number != OperationVerbs.Transfer || returned.Income.Count == 0
            || Repo.GetOperationMoments(given.Id).Moment is not { } moment
            || Repo.GetOperationMoments(returned.Id).Moment is not { } returnMoment)
        {
            return null;
        }

        var partyId = RecordedParty(given.Receiver, given.Income.Where(i => i.SubjectId == subject).ToArray());
        if (Repo.GetSubjectById(partyId) is not { } party)
        {
            return null;
        }

        object editor;
        if (given.SelectedSources is { } selected)
        {
            sample = sample with { Sources = selected };
        }

        using (Repo.ReadMemo())
        {
            if (sample.Sources.Count == 0 && given.Income.Count > 0
                && given.Income.All(i => i.SubjectId == subject && i.Amounts.AnyNegative && i.CounterpartyId == partyId)
                && given.Income.Select(i => (i.Name, i.Amounts.Abs()))
                    .SequenceEqual(returned.Income.Select(i => (i.Name, i.Amounts.Abs()))))
            {
                var items = given.Income.Select(i => ManualExchangeViewModel.Sample.Of(i.Name, i.Amounts.Abs())).ToArray();
                var manual = new ManualExchangeViewModel(Repo, AppState, Dialog, _shell, party.Id, party.Name,
                    oneWay: true, samples: items, lend: true) { CorrectionOperationId = operationId };
                manual.FillTwoSideCorrection(sample, moment, returnMoment);
                editor = manual;
            }
            else if (sample.Sources.Count > 0
                && sample.Sources.All(s => s.Origin.SubjectId == subject && !s.Origin.Amounts.AnyNegative))
            {
                var lend = new LendOperationViewModel(Repo, Dialog, _shell, subject, AppState.CurrentSubjectName,
                    party.Id, party.Name, sample.Sources.Select(s => s.Origin.Id).ToArray())
                {
                    CorrectionOperationId = operationId
                };
                if (!lend.Load() || !lend.FillLoanCorrection(sample, moment, returnMoment))
                {
                    return null;
                }

                editor = lend;
            }
            else
            {
                return null;
            }
        }

        return _shell.ShowModal(editor) == true;
    }

    private bool? TryOpenReceiptCorrection(int operationId)
    {
        if (Repo.GetTemplateSample(operationId) is not { Operations.Count: 1, Sources.Count: 0 } sample
            || sample.Main.Income.Count == 0
            || Repo.GetOperationMoments(operationId).Moment is not { } moment
            || AppState.CurrentSubjectId is not int subject
            || sample.Main.Income.Any(i => i.SubjectId != subject || i.Amounts.AnyNegative)
            || Repo.GetSubjectById(RecordedParty(sample.Main.Sender, sample.Main.Income)) is not { } party)
        {
            return null;
        }

        var items = sample.Main.Income.Select(i => ManualExchangeViewModel.Sample.Of(i.Name, i.Amounts.Abs())).ToList();
        ManualExchangeViewModel editor;
        using (Repo.ReadMemo())
        {
            editor = new ManualExchangeViewModel(Repo, AppState, Dialog, _shell, party.Id, party.Name,
                receive: true, samples: items)
            {
                CorrectionOperationId = operationId
            };
            editor.FillCorrection(sample, moment);
        }

        return _shell.ShowModal(editor) == true;
    }

    private bool? TryOpenTransferCorrection(int operationId)
    {
        if (Repo.GetTemplateSample(operationId) is not { Operations.Count: 1 } sample
            || Repo.GetOperationMoments(operationId).Moment is not { } moment
            || AppState.CurrentSubjectId is not int subject
            || Repo.GetSubjectById(RecordedParty(sample.Main.Receiver,
                sample.Main.Income.Where(i => i.SubjectId == subject).ToArray())) is not { } party)
        {
            return null;
        }

        if (sample.Main.SelectedSources is { } selected)
        {
            sample = sample with { Sources = selected };
        }

        if (sample.Sources.Any(s => s.Origin.SubjectId != subject || s.Origin.Amounts.AnyNegative))
        {
            return null;
        }

        var obligations = sample.Main.Income.Where(i => i.SubjectId == subject && i.Planned && i.Amounts.AnyNegative).ToArray();
        if (sample.Sources.Count == 0 && obligations.Length > 0 && sample.Main.Income.All(i => i.Planned &&
            (i.SubjectId == subject && i.Amounts.AnyNegative || i.SubjectId == party.Id && !i.Amounts.AnyNegative)))
        {
            ManualExchangeViewModel manual;
            using (Repo.ReadMemo())
            {
                var items = obligations.Select(i => ManualExchangeViewModel.Sample.Of(i.Name, i.Amounts.Abs())).ToArray();
                manual = new ManualExchangeViewModel(Repo, AppState, Dialog, _shell, party.Id, party.Name,
                    oneWay: true, samples: items) { CorrectionOperationId = operationId };
                manual.FillCorrection(sample, moment);
            }

            return _shell.ShowModal(manual) == true;
        }

        if (sample.Sources.Count == 0 || sample.Main.Income.Any(i => i.SubjectId != party.Id && !obligations.Contains(i)))
        {
            return null;
        }

        var ids = sample.Sources.Select(s => s.Origin.Id).ToArray();
        ExchangeOperationViewModel editor;
        using (Repo.ReadMemo())
        {
            editor = new ExchangeOperationViewModel(Repo, Dialog, _shell, subject, AppState.CurrentSubjectName,
                party.Id, party.Name, ids, Array.Empty<int>(), operationNumber: 11)
            {
                CorrectionOperationId = operationId
            };
            if (!editor.Load())
            {
                return false;
            }

            editor.FillCorrection(sample, moment);
        }

        return _shell.ShowModal(editor) == true;
    }

    private static int RecordedParty(int phaseParty, IReadOnlyList<TemplateSampleObject> objects)
    {
        if (phaseParty > 0)
        {
            return phaseParty;
        }

        var counterparties = objects.Select(i => i.CounterpartyId).Distinct().ToArray();
        return counterparties.Length == 1 ? counterparties[0] : 0;
    }
}
