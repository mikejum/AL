using AL.Data;
using AL.Services;

namespace AL.ViewModels;

/// <summary>
/// «Операции → Исправить», первый экран: тот же список операций, что и в «Текущих
/// операциях», но с кнопкой «Исправить». Операция выбирается одна — та, на которой
/// стоит курсор.
/// </summary>
public sealed partial class FixOperationsViewModel : CurrentOperationsViewModel
{
    private readonly IShellHost _shell;
    private readonly AddOperationViewModel? _addition;

    public FixOperationsViewModel(IReferenceRepository repo, IAppState appState, IDialogService dialog,
        IShellHost shell, AddOperationViewModel? addition = null)
        : base(repo, appState, dialog, shell)
    {
        _shell = shell;
        _addition = addition;
    }

    /// <summary>Окно ВЫБОРА операции: фильтр встаёт на «сейчас» — исправляют состоявшееся,
    /// а не всё подряд (у списка «Операции» момент уведён в будущее).</summary>
    protected override DateTime DefaultFilterMoment => AppClock.Now;

    public override string Title => "18. Исправить";

    /// <summary>Подпись только в левом меню (заголовок окна и прочее — по <see cref="Title"/>).</summary>
    public override string MenuTitle => "1. Исправить";

    /// <summary>Перетащенная операция идёт в собственное действие экрана, а не в детализацию.</summary>
    public override bool RunDroppedAction() => RunAction();

    public override string HeaderText => Step(1, "Выбрать текущую операцию");

    /// <summary>Экран служит для выбора исправляемой операции — детализация здесь лишняя.</summary>
    public override bool ShowBreakdownButton => false;

    public override bool ShowActionButton => true;

    public override string ActionText => "Выбрать для исправления";

    /// <summary>Открыть окно исправления для выбранной операции.</summary>
    public override bool RunAction()
    {
        var row = SelectedRow;
        if (row is null)
        {
            Dialog.ShowMessage("Выберите операцию.");
            return false;
        }

        if (SelectedOperationHasUndoMark)
        {
            Dialog.ShowMessage("Исправить эту операцию невозможно.");
            return false;
        }

        if (!row.Row.Table.Columns.Contains("ID") || row["ID"] is null or DBNull)
        {
            return false;
        }

        var operationId = Convert.ToInt32(row["ID"]);

        try
        {
            var action = Repo.GetLatestOperationAction(operationId);
            var saved = action switch
            {
                1 => _addition?.TryOpenCorrection(operationId),
                14 or Consumption.Action or OperationAction.PaySalary => TryOpenDepartureCorrection(operationId, action.Value),
                9 or ObjectStorage.MoveAction => TryOpenModificationCorrection(operationId, action.Value),
                3 or 4 => TryOpenSplitCorrection(operationId, action.Value),
                2 => TryOpenMergeCorrection(operationId, 2),
                6 => TryOpenMergeCorrection(operationId, 6) ?? TryOpenStructureCorrection(operationId, 6),
                5 or 7 or 8 => TryOpenStructureCorrection(operationId, action.Value),
                10 => TryOpenActualizationCorrection(operationId),
                AccessReferenceRepository.DoWorkAction => TryOpenWorkCorrection(operationId),
                11 => TryOpenTransferCorrection(operationId),
                12 => TryOpenExchangeCorrection(operationId),
                13 => TryOpenLendCorrection(operationId),
                OperationAction.Receive => TryOpenReceiptCorrection(operationId),
                OperationAction.Borrow => TryOpenBorrowCorrection(operationId),
                _ => null
            };
            if (saved is bool committed)
            {
                if (committed)
                {
                    ResetFilterMoment();
                }

                return committed;
            }
        }
        catch (Exception ex)
        {
            Dialog.ShowError($"Не удалось открыть исправление. {ex.Message}");
            return false;
        }

        // Область чтения (07.10.2026): окно при открытии спрашивает одни и те же поля и названия – раз.
        CorrectOperationViewModel editor;
        try
        {
            using var read = Repo.ReadMemo();
            if (row.Row.Table.Columns.Contains("Блок") && row["Блок"] is not DBNull
                && Repo.GetUndoneOperationBlocks().Contains(Convert.ToInt32(row["Блок"])))
            {
                Dialog.ShowMessage("Исправить эту операцию невозможно.");
                return false;
            }

            editor = new CorrectOperationViewModel(Repo, AppState, Dialog, _shell, operationId);
            if (!editor.Load())
            {
                return false;
            }
        }
        catch (Exception ex)
        {
            Dialog.ShowError($"Не удалось проверить возможность исправления. {ex.Message}");
            return false;
        }

        if (_shell.ShowModal(editor) != true)
        {
            return false;
        }

        // Момент отбора имеет точность до минуты, а исправление только что записано —
        // сдвигаем его на «сейчас», иначе новая операция не попадёт в список.
        ResetFilterMoment();
        return true;
    }

    private bool? TryOpenDepartureCorrection(int operationId, int action)
    {
        var salary = action == OperationAction.PaySalary;
        if (Repo.GetTemplateSample(operationId) is not { } sample
            || (!salary && sample.Operations.Count != 1)
            || Repo.GetOperationMoments(operationId).Moment is not { } moment
            || AppState.CurrentSubjectId is not int subject)
        {
            return null;
        }

        if (salary && sample.Operations.All(o => o.SelectedSources is not null))
        {
            sample = sample with { Sources = sample.Operations.SelectMany(o => o.SelectedSources!).ToArray() };
        }
        else if (!salary && sample.Main.SelectedSources is { } selected)
        {
            sample = sample with
            {
                Sources = selected,
                Operations = new[] { sample.Main with { ExpenseValues = sample.Main.IncomeValues } },
                LabourHours = sample.Main.Income.Sum(i => i.Labor.Consumed)
            };
        }

        var cancelsPlan = action == 14 && sample.Sources is [var negative]
            && negative.Origin.Planned && negative.Origin.Amounts.AnyNegative;
        if (cancelsPlan)
        {
            var source = sample.Sources[0];
            var remainder = sample.Main.Income.FirstOrDefault();
            sample = sample with
            {
                Sources = new[] { source with { Taken = source.Origin.Amounts.Minus(remainder?.Amounts ?? Amounts.Empty) } },
                Operations = new[] { sample.Main with { ExpenseValues = remainder is null
                    ? sample.Main.ExpenseValues : sample.Main.IncomeValues } }
            };
            moment = sample.Registered;
        }

        if (sample.Sources.Any(s => s.Origin.SubjectId != subject || (!cancelsPlan && s.Origin.Amounts.AnyNegative)))
        {
            return null;
        }

        if (action == 14 && sample.Sources.Count == 0 && sample.Main.Income is [var planned]
            && planned.Planned && planned.Amounts.AnyNegative && planned.SubjectId == subject)
        {
            ManualDepartureViewModel manual;
            using (Repo.ReadMemo())
            {
                manual = new ManualDepartureViewModel(Repo, AppState, Dialog, _shell);
                manual.FillCorrection(sample, moment);
            }

            return _shell.ShowModal(manual) == true;
        }

        if (sample.Sources.Count == 0 || (!salary && !cancelsPlan && sample.Main.Income.Count != 0
            && sample.Main.SelectedSources is null))
        {
            return null;
        }

        var ids = sample.Sources.Select(s => s.Origin.Id).ToArray();
        DeleteOperationViewModel editor;
        using (Repo.ReadMemo())
        {
            if (salary)
            {
                var recipients = sample.Operations.Select(o => RecordedParty(o.Receiver,
                    o.Income.Where(i => i.SubjectId == subject).ToArray())).Distinct().ToArray();
                if (recipients is not [var recipient] || Repo.GetSubjectById(recipient) is not { } worker)
                {
                    return null;
                }

                editor = new SalaryOperationViewModel(Repo, AppState, Dialog, _shell, ids, subject, worker.Id, worker.Name)
                {
                    CorrectionOperationId = operationId,
                    CorrectionInitiator = subject
                };
            }
            else if (action == Consumption.Action)
            {
                if (Repo.GetSubjectById(sample.Main.Consumer) is not { } consumer)
                {
                    return null;
                }

                editor = new ConsumeOperationViewModel(Repo, AppState, Dialog, _shell, ids, consumer.Id, consumer.Name)
                {
                    CorrectionOperationId = operationId,
                    CorrectionInitiator = subject
                };
            }
            else
            {
                editor = new DeleteOperationViewModel(Repo, AppState, Dialog, _shell, ids)
                {
                    CorrectionOperationId = operationId,
                    CorrectionInitiator = subject
                };
            }

            if (!editor.Load())
            {
                return false;
            }

            editor.FillCorrection(sample, moment);
        }

        return _shell.ShowModal(editor) == true;
    }

    private bool? TryOpenModificationCorrection(int operationId, int action)
    {
        if (Repo.GetTemplateSample(operationId) is not { Operations.Count: 1, Sources.Count: > 0 } sample
            || Repo.GetOperationMoments(operationId).Moment is not { } moment
            || AppState.CurrentSubjectId is not int subject
            || sample.Sources.Any(s => s.Result is null || s.Origin.SubjectId != subject))
        {
            return null;
        }

        var ids = sample.Sources.Select(s => s.Origin.Id).ToArray();
        ModifyOperationViewModel editor;
        using (Repo.ReadMemo())
        {
            editor = new ModifyOperationViewModel(Repo, AppState, Dialog, _shell, ids, move: action == ObjectStorage.MoveAction)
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

    private bool? TryOpenSplitCorrection(int operationId, int action)
    {
        if (Repo.GetTemplateSample(operationId) is not { Operations.Count: 1, Sources: [var source] } sample
            || sample.Main.Income.Count < 2
            || Repo.GetOperationMoments(operationId).Moment is not { } moment
            || AppState.CurrentSubjectId is not int subject || source.Origin.SubjectId != subject
            || source.Origin.CounterpartyId != 0 || source.Origin.Amounts.AnyNegative)
        {
            return null;
        }

        SplitOperationViewModel editor;
        using (Repo.ReadMemo())
        {
            editor = new SplitOperationViewModel(Repo, AppState, Dialog, _shell, source.Origin.Id, byCount: action == 4)
            {
                CorrectionOperationId = operationId,
                CorrectionInitiator = subject
            };
            if (!editor.Load())
            {
                return false;
            }

            editor.FillCorrection(sample, moment);
        }

        return _shell.ShowModal(editor) == true;
    }

    private bool? TryOpenMergeCorrection(int operationId, int action)
    {
        if (Repo.GetTemplateSample(operationId) is not { Operations.Count: 1, Sources.Count: >= 2 } sample
            || sample.Main.Income.Count != 1
            || Repo.GetOperationMoments(operationId).Moment is not { } moment
            || AppState.CurrentSubjectId is not int subject
            || sample.Sources.Any(s => s.Origin.SubjectId != subject || s.Origin.CounterpartyId != 0 || s.Origin.Amounts.AnyNegative))
        {
            return null;
        }

        var ids = sample.Sources.Select(s => s.Origin.Id).ToArray();
        MergeOperationViewModel editor;
        using (Repo.ReadMemo())
        {
            editor = new MergeOperationViewModel(Repo, AppState, Dialog, _shell, ids, mix: action == 6)
            {
                CorrectionOperationId = operationId,
                CorrectionInitiator = subject
            };
            if (!editor.Load())
            {
                return false;
            }

            editor.FillCorrection(sample, moment);
        }

        return _shell.ShowModal(editor) == true;
    }
}
