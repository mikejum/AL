using System.Data;
using AL.Data;
using AL.Services;

namespace AL.ViewModels;

/// <summary>
/// «ДОБАВИТЬ» С СУБЪЕКТОМ – ПОЛУЧЕНИЕ (задание пользователя, 27.10.2026). Окно получения (ввод по названиям, образцы – названия
/// выбранных объектов без чисел) с кнопкой-списком:
///   • «Получить» – запись в нём же, на этом всё;
///   • «Обменять» – вписанное собрано, следом окно выбора отдаваемого (<see cref="ExchangeGivePickViewModel"/>), затем окно операции
///     отдаваемого («Дальше») – и обмен пишется одной транзакцией (ExchangeWithoutSync), как прежний обмен с «чужим»;
///   • «Взять в долг» – вписанное уходит в окно взятия в долг (объекты известны, выбирать не нужно), оно и пишет.
/// Получают только от «чужого» или работника – как прежде.
/// </summary>
public sealed class ReceiveFlow
{
    private readonly IReferenceRepository _repo;
    private readonly IAppState _appState;
    private readonly IDialogService _dialog;
    private readonly IShellHost _shell;

    public ReceiveFlow(IReferenceRepository repo, IAppState appState, IDialogService dialog, IShellHost shell)
    {
        _repo = repo;
        _appState = appState;
        _dialog = dialog;
        _shell = shell;
    }

    /// <summary>Провести получение от <paramref name="counterpartyId"/>. true – что-то записано.</summary>
    public bool Run(int counterpartyId, string counterpartyName, IReadOnlyList<string> names)
    {
        using var templateDraft = TemplateSaving.RetainDraft();
        using var presentation = _shell.RetainModalPresentation();
        if (SubjectChoiceRules.IsCurrent(counterpartyId, _repo, _appState))
        {
            _dialog.ShowMessage(SubjectChoiceRules.SelfOnlyConsumption);
            return false;
        }
        if (_repo.IsOwnSubject(counterpartyId))
        {
            _dialog.ShowMessage("Получить объекты можно только от «чужого» контрагента или работника. Для получения от «своего» "
                                + "сделайте его текущим и передайте объекты.");
            return false;
        }

        // Текущий субъект – как у окон действий: выбранный в сеансе, иначе по имени в справочнике.
        var subjectId = _appState.CurrentSubjectId
                        ?? (_repo.FindId("Справочник субъектов", "Имя", _appState.CurrentSubjectName) is { } found and not DBNull
                            ? Convert.ToInt32(found) : 0);
        if (subjectId == 0)
        {
            _dialog.ShowMessage("Не определён текущий субъект.");
            return false;
        }

        // Образцы – только названия: числа не копируются (решение пользователя, 27.10.2026), свойства – у названия.
        var samples = names.Count == 0
            ? null
            : names.Select(n => new ManualExchangeViewModel.Sample(n, null, null, null)).ToList();

        ManualExchangeViewModel receive;
        using (_repo.ReadMemo())
        {
            receive = new ManualExchangeViewModel(_repo, _appState, _dialog, _shell, counterpartyId, counterpartyName,
                receive: true, samples: samples, allowCounterpartyChange: true)
            {
                ReceiveMenu = true
            };
        }

        while (_shell.ShowModal(receive) == true)
        {
            counterpartyId = receive.CollectedCounterpartyId ?? counterpartyId;
            counterpartyName = _repo.GetSubjectById(counterpartyId)?.Name ?? counterpartyName;
            if (receive.Next == ReceiveNext.Exchange)
            {
                var result = Exchange(receive, subjectId, counterpartyId, counterpartyName);
                if (result is null) continue;
                return result.Value;
            }
            return receive.Next == ReceiveNext.Borrow
                ? Borrow(receive, counterpartyId, counterpartyName) : true;
        }
        _repo.DiscardStaged();
        return false;
    }

    private bool Borrow(ManualExchangeViewModel receive, int counterpartyId, string counterpartyName)
    {
        ManualExchangeViewModel borrow;
        using (_repo.ReadMemo())
        {
            borrow = new ManualExchangeViewModel(_repo, _appState, _dialog, _shell, counterpartyId, counterpartyName,
                borrow: true, samples: receive.CollectedSamples)
            {
                // Получение оформлено окном получения – здесь только «Передача» (срок возврата; решение пользователя, 27.10.2026).
                TemplateName = receive.TemplateName,
                ReceivedSide = receive.CollectedSide,
                ReceivedWork = receive.CollectedWork,
                ReceivedToolId = receive.Labour.ToolId,
                FinalCommit = true
            };
        }

        return _shell.ShowModal(borrow) == true;
    }

    private bool? Exchange(ManualExchangeViewModel receive, int subjectId, int counterpartyId, string counterpartyName)
    {
        if (receive.CollectedItems is not { } received || receive.CollectedSide is not { } receivedSide)
        {
            _repo.DiscardStaged();
            return false;
        }

        return Exchange(subjectId, counterpartyId, counterpartyName, received, receivedSide,
            receive.CollectedWork, receive.Labour.ToolId, receive.TemplateName, receive.CollectedCounterpartyId);
    }

    internal bool? Exchange(int subjectId, int counterpartyId, string counterpartyName,
        IReadOnlyList<PlannedExchangeItem> received, ExchangeSideInput receivedSide,
        double receivedWork, int? toolId, string templateName, int? receivedFrom = null)
    {
        using var presentation = _shell.RetainModalPresentation();
        using var busy = UiBusy.Suspend();

        try
        {
            var pick = new ExchangeGivePickViewModel(_repo, _appState, _dialog, _shell, counterpartyName);
            ExchangeOperationViewModel? editor = null;
            IReadOnlyList<int>? previousIds = null;
            while (true)
            {
                if (_shell.ShowModal(pick, blocksMenu: false) != true || pick.ChosenIds.Count == 0)
                    return null;
                if (editor is null || previousIds is null || !previousIds.SequenceEqual(pick.ChosenIds))
                {
                    using (_repo.ReadMemo())
                    {
                        editor = new ExchangeOperationViewModel(_repo, _dialog, _shell, subjectId, _appState.CurrentSubjectName,
                            counterpartyId, counterpartyName, pick.ChosenIds, Array.Empty<int>())
                        {
                            TemplateName = templateName,
                            DeferWrite = true,
                            FinalCommit = true
                        };
                        if (!editor.Load()) return false;
                        SuggestPayment(editor, received);
                        previousIds = pick.ChosenIds.ToArray();
                    }
                }
                if (_shell.ShowModal(editor) == true) break;
            }
            if (editor.CollectedGiven is not { } given || editor.CollectedGiveSide is not { } giveSide)
                return false;

            // «Работа выполнена» окна получения – на полученное, в транзакции обмена (как прежний обмен с «чужим»).
            _repo.StageReceivedWork(subjectId, receivedWork, toolId);
            using var labourToolScope = editor.Labour.UseTool();
            _repo.ExchangeWithoutSync(subjectId, editor.RecipientId, given, giveSide, received, receivedSide,
                UserSettings.Current.MainCurrency, givenWork: editor.GivenWork,
                receivedFromCounterpartyId: receivedFrom ?? counterpartyId);
            ActionPriceFields.Saved(_repo);
            editor.DeferredTemplate.Complete(exchangeReceiptFirst: true);
            return true;
        }
        catch (Exception ex)
        {
            _dialog.ShowError($"Не удалось выполнить обмен. {ex.Message}");
            return false;
        }
        finally
        {
            _repo.DiscardStaged();   // отложенные окном получения названия не достаются следующему действию
        }
    }

    private void SuggestPayment(ExchangeOperationViewModel editor, IReadOnlyList<PlannedExchangeItem> received)
    {
        // Единственная денежная передача однозначно задаёт оплату. При нескольких
        // отдаваемых объектах распределение суммы оставляем пользователю.
        if (editor.BeforeRows.Count != 1 || editor.BeforeRows[0].ObjectMeasure != Measures.Sum) return;
        var row = editor.BeforeRows[0];
        var prices = new Dictionary<string, decimal?>(_repo.GetCatalogPrices(), StringComparer.CurrentCultureIgnoreCase);
        foreach (var (name, price) in _repo.ActionPrices()) prices[name] = price;
        decimal? Price(string name)
        {
            if (prices.TryGetValue(TextNorm.Normalize(name), out var value) && value is not null) return value;
            return string.Equals(_repo.CurrencyOfObjectName(name), UserSettings.Current.MainCurrency,
                StringComparison.CurrentCultureIgnoreCase) ? 1m : null;
        }
        if (Price(row.Name) is not decimal rate || rate <= 0) return;
        decimal total = 0;
        foreach (var item in received)
        {
            if (Price(item.Name) is not decimal price) return;
            total += item.Magnitude * price;
        }
        row.SumField.Value = Math.Round(total / rate, 2, MidpointRounding.AwayFromZero)
            .ToString("F2", System.Globalization.CultureInfo.CurrentCulture);
    }
}

/// <summary>
/// ВЫБОР ОТДАВАЕМОГО ПРИ ОБМЕНЕ ИЗ «ДОБАВИТЬ» (задание пользователя, 27.10.2026): свои фактические объекты, нижняя таблица выбора;
/// «Выбрать для передачи» – дальше окно операции отдаваемого, «Назад» – обмена нет.
/// </summary>
public sealed class ExchangeGivePickViewModel : CurrentObjectsViewModel
{
    private readonly IShellHost _shell;
    private readonly string _counterpartyName;

    public ExchangeGivePickViewModel(IReferenceRepository repo, IAppState appState, IDialogService dialog, IShellHost shell,
        string counterpartyName)
        : base(repo, appState, dialog, shell)
    {
        _shell = shell;
        _counterpartyName = counterpartyName;
    }

    public override string Title => "11. Обменять";

    public override string HeaderText => Lang.T("3. Выбрать объекты для передачи");

    public override string HelpTopic => "Обменять";

    protected override int? LockedPlanned => PlannedActual;

    protected override bool RememberFilter => false;

    public override bool IsMergeable => true;

    public override string MergeActionText => "Выбрать для передачи";

    public override string MergeActionTooltip => "Перейти к окну обмена";

    public override bool ShowCounterpartyBar => false;

    public override bool ShowEmbeddedHeader => true;

    public override bool ShowBackButton => true;

    public override void GoBack() => _shell.CloseModal(false);

    /// <summary>Выбранное к передаче (после «Выбрать для передачи»).</summary>
    public IReadOnlyList<int> ChosenIds { get; private set; } = Array.Empty<int>();

    public override bool RunSelectionAction(IReadOnlyList<DataRowView> rows)
    {
        var ids = ExchangeObjectsViewModel.CollectIds(rows);
        if (ids.Count == 0)
        {
            Dialog.ShowMessage("Поместите в нижнюю таблицу или выделите объекты для передачи.");
            return false;
        }

        if (ResolveSurvivingTargets(ids) is not { } targets
            || KeepOwnedBy(targets, CurrentSubjectId() ?? 0, "передать") is not { Count: > 0 } owned)
        {
            return false;
        }

        ChosenIds = owned;
        _shell.CloseModal(true);
        return true;
    }
}
