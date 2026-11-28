using System.Data;
using AL.Data;
using AL.Services;
using CommunityToolkit.Mvvm.ComponentModel;

namespace AL.ViewModels;

/// <summary>Выбытие с субъектом в «Удалить» новой кнопки «1. Объекты».</summary>
public enum GiveKind
{
    Transfer,
    Exchange,
    Lend,
    Salary, // Совместимость с прежними окнами и образцами; в меню больше не предлагается.
    Consume,
}

/// <summary>
/// ВЫБОР ОПЕРАЦИИ ВНУТРИ «УДАЛИТЬ» С СУБЪЕКТОМ (задание пользователя, 27.10.2026) – по образцу «Добавить» (там первым шло получение, здесь
/// передача). Окно передачи («Передать», «Обменять», «Дать в долг») – одно: «Передать» пишет, «Обменять» и «Дать в долг» собирают отдаваемое,
/// дальше – окно полученного либо окно срока возврата. «Выплатить зарплату» и «Потребить» – свои окна: выбор другого окна закрывает текущее
/// (<see cref="SwitchTo"/>) и открывает нужное.
/// </summary>
public sealed partial class GiveSwitch : ObservableObject
{
    public string? MemoryKey { get; init; } = "Execution.TransferChoice";
    private readonly Func<GiveKind, bool>? _allowChoice;

    public GiveSwitch(GiveKind chosen, IReadOnlyList<GiveKind> choices, Func<GiveKind, bool>? allowChoice = null)
    {
        Choices = choices;
        _chosen = chosen;
        Own = WindowOf(chosen);
        _allowChoice = allowChoice;
    }

    /// <summary>Окно, в котором стоит переключатель (Transfer – общее окно передачи).</summary>
    public GiveKind Own { get; }

    public IReadOnlyList<GiveKind> Choices { get; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ButtonText))]
    private GiveKind _chosen;

    /// <summary>Надпись кнопки – название выбранной операции.</summary>
    public string ButtonText => Lang.T(TextOf(Chosen));

    /// <summary>Окно передачи только собирает отдаваемое («Обменять», «Дать в долг»).</summary>
    public bool Collects => Chosen is GiveKind.Exchange or GiveKind.Lend;

    /// <summary>Куда перейти после закрытия окна (null – не переходить).</summary>
    public GiveKind? SwitchTo { get; set; }

    public static GiveKind WindowOf(GiveKind kind) => kind is GiveKind.Salary or GiveKind.Consume ? kind : GiveKind.Transfer;

    public static string TextOf(GiveKind kind) => kind switch
    {
        GiveKind.Transfer => "Передать",
        GiveKind.Exchange => "Обменять",
        GiveKind.Lend => "Дать в долг",
        GiveKind.Salary => "Выплатить зарплату",
        _ => "Потребить",
    };

    /// <summary>Выбор в списке. true – операция в другом окне: текущее надо закрыть.</summary>
    public bool Choose(GiveKind kind)
    {
        if (_allowChoice?.Invoke(kind) == false) return false;
        Chosen = kind;
        if (MemoryKey is { } key && kind is GiveKind.Transfer or GiveKind.Exchange)
        {
            UserSettings.Current.SetViewMode(key, (int)kind);
            UserSettings.Current.Save();
        }
        if (WindowOf(kind) != Own)
        {
            SwitchTo = kind;
            return true;
        }

        return false;
    }
}

/// <summary>Окно с переключателем «Удалить» (окно передачи, «Выплатить зарплату», «Потребить»).</summary>
public interface IGiveWindow
{
    GiveSwitch? GiveSwitch { get; }

    void ChooseGive(GiveKind kind);
}

/// <summary>
/// «ОТПРАВИТЬ» С СУБЪЕКТОМ: работник и деньги – «Обменять», «Передать» (по умолчанию);
/// передача денег записывается как зарплата. Для вещей работнику также доступно «Потребить» (выбор пользователя).
/// «Чужой» – «Обменять» (по умолчанию), «Передать»; «свой» – «Потребить», «Передать»
/// (по умолчанию «Потребить», если все объекты – предметы потребления).
/// </summary>
public sealed class GiveFlow
{
    private readonly IReadOnlyList<NavItemViewModel> _actions;
    private readonly IReferenceRepository _repo;
    private readonly IAppState _appState;
    private readonly IDialogService _dialog;
    private readonly IShellHost _shell;

    public GiveFlow(ActionHostViewModel host, IReferenceRepository repo, IAppState appState, IDialogService dialog, IShellHost shell)
    {
        _actions = host.ExecutionActions;
        _repo = repo;
        _appState = appState;
        _dialog = dialog;
        _shell = shell;
    }

    /// <summary>Пункты и пункт по умолчанию для субъекта и выбранных объектов.</summary>
    public (IReadOnlyList<GiveKind> Choices, GiveKind Default) ChoicesFor(int subjectId, IReadOnlyList<DataRowView> rows)
    {
        if (SubjectChoiceRules.IsCurrent(subjectId, _repo, _appState))
        {
            return (new[] { GiveKind.Consume, GiveKind.Transfer }, GiveKind.Consume);
        }
        var ids = ExchangeObjectsViewModel.CollectIds(rows);
        var group = _repo.GetSubjectGroup(subjectId);
        if (group == SubjectSide.OwnTab)
        {
            var articles = ids.Count == 0 ? new Dictionary<int, int>() : _repo.GetArticles(ids);
            var consumption = ids.Count > 0 && ids.All(i => articles.TryGetValue(i, out var a) && a == ObjectArticle.ConsumptionSubjects);
            return (new[] { GiveKind.Consume, GiveKind.Transfer }, consumption ? GiveKind.Consume : GiveKind.Transfer);
        }

        // «Дать в долг» снят (решение пользователя, 28.10.2026): то же – через «Обменять», да ещё с процентами. Ветка Lend в коде осталась.
        if (group == SubjectSide.WorkerTab)
        {
            var money = rows.Count > 0 && rows.All(CurrentObjectsViewModel.IsRowMoney);
            var articles = ids.Count == 0 ? new Dictionary<int, int>() : _repo.GetArticles(ids);
            var consumption = ids.Count > 0 && ids.All(i => articles.TryGetValue(i, out var a) && a == ObjectArticle.ConsumptionSubjects);
            return money
                ? (new[] { GiveKind.Exchange, GiveKind.Transfer }, GiveKind.Transfer)
                : (new[] { GiveKind.Exchange, GiveKind.Transfer, GiveKind.Consume }, consumption ? GiveKind.Consume : GiveKind.Transfer);
        }

        return (new[] { GiveKind.Exchange, GiveKind.Transfer }, GiveKind.Exchange);
    }

    public GiveFlow(IReadOnlyList<NavItemViewModel> actions, IReferenceRepository repo, IAppState appState, IDialogService dialog, IShellHost shell)
    {
        _actions = actions; _repo = repo; _appState = appState; _dialog = dialog; _shell = shell;
    }

    public bool Run(int subjectId, string subjectName, IReadOnlyList<DataRowView> rows, GiveKind? initial = null)
    {
        using var templateDraft = TemplateSaving.RetainDraft();
        var (choices, kind) = ChoicesFor(subjectId, rows);
        if (kind != GiveKind.Consume && choices.Contains(GiveKind.Exchange))
        {
            var remembered = (GiveKind)UserSettings.Current.GetViewMode("Execution.TransferChoice", (int)kind);
            if (remembered is GiveKind.Transfer or GiveKind.Exchange && choices.Contains(remembered)) kind = remembered;
        }
        if (initial is { } selected && choices.Contains(selected)) kind = selected;
        using var presentation = _shell.RetainModalPresentation();
        var asked = false;
        var draft = new GiveDraft();
        ExchangeOperationViewModel? savedEditor = null;
        while (true)
        {
            var sw = new GiveSwitch(kind, choices, next =>
            {
                if (next != GiveKind.Transfer || !SubjectChoiceRules.IsCurrent(subjectId, _repo, _appState)) return true;
                _dialog.ShowMessage("Нельзя передать объект самому себе.");
                return false;
            });
            sw.Editor = savedEditor;
            sw.Draft = draft;
            CurrentObjectsViewModel? target = GiveSwitch.WindowOf(kind) switch
            {
                GiveKind.Salary => _actions.OfType<SalaryObjectsViewModel>().FirstOrDefault(),
                GiveKind.Consume => _actions.OfType<ConsumeObjectsViewModel>().FirstOrDefault(),
                _ => _actions.OfType<TransferObjectsViewModel>().FirstOrDefault(),
            };
            if (target is null)
            {
                return false;
            }

            if (!asked && target.RejectNegativeSelection(rows))
            {
                return false;
            }

            if (!asked && !target.AcceptsButtonRows(rows, second: false))
            {
                _dialog.ShowMessage("Выбранные объекты нельзя отправить этой операцией. Проверьте типы объектов, плановый статус и количество.");
                return false;
            }
            if (target is ExchangeObjectsViewModel exchange)
            {
                exchange.AdoptSubject(subjectId, subjectName);
            }

            if (target is IGiveFirstWindow first)
            {
                first.Switch = sw;
            }

            bool ran;
            try
            {
                ran = asked ? target.RunSelectionAction(rows) : target.RunSelectionActionAsked(rows);
            }
            finally
            {
                if (target is IGiveFirstWindow first2)
                {
                    first2.Switch = null;
                }
            }

            asked = true;
            if (ran)
            {
                return true;
            }

            // «Обменять» / «Дать в долг»: окно передачи собрало отдаваемое – следующее окно.
            if (sw.Collected is { } collected)
            {
                if (Continue(sw, collected, sw.Editor?.RecipientId ?? subjectId, sw.Editor?.RecipientName ?? subjectName))
                {
                    return true;
                }

                savedEditor = sw.Editor;
                kind = sw.Chosen;   // «Назад» из следующего окна – снова окно передачи
                continue;
            }

            if (sw.SwitchTo is { } next)
            {
                kind = next;
                continue;
            }

            return false;
        }
    }

    /// <summary>Второе окно «Обменять» (полученное по названиям) либо «Дать в долг» (срок возврата). true – записано.</summary>
    private bool Continue(GiveSwitch sw, GiveCollected given, int subjectId, string subjectName)
    {
        var me = _appState.CurrentSubjectId
                 ?? (_repo.FindId("Справочник субъектов", "Имя", _appState.CurrentSubjectName) is { } f and not DBNull ? Convert.ToInt32(f) : 0);
        if (sw.Chosen == GiveKind.Exchange)
        {
            ManualExchangeViewModel receive;
            using (_repo.ReadMemo())
            {
                receive = new ManualExchangeViewModel(_repo, _appState, _dialog, _shell, subjectId, subjectName,
                    receive: true, allowCounterpartyChange: true)
                {
                    TemplateName = sw.TemplateName,
                    DeferWrite = true,
                    FinalCommit = true
                };
            }

            if (_shell.ShowModal(receive) != true || receive.CollectedItems is not { } received
                || receive.CollectedSide is not { } receivedSide)
            {
                _repo.DiscardStaged();
                return false;
            }

            try
            {
                _repo.StageReceivedWork(me, receive.CollectedWork, receive.Labour.ToolId);
                using var labourToolScope = LabourTool.UseForOperation(given.ToolId);
                _repo.ExchangeWithoutSync(me, subjectId, given.Parts, given.Side, received, receivedSide,
                    UserSettings.Current.MainCurrency, givenWork: given.Work,
                    receivedFromCounterpartyId: receive.CollectedCounterpartyId);
                ActionPriceFields.Saved(_repo);
                receive.DeferredTemplate.Complete();
                return true;
            }
            catch (Exception ex)
            {
                _dialog.ShowError($"Не удалось выполнить обмен. {ex.Message}");
                return false;
            }
            finally
            {
                _repo.DiscardStaged();
            }
        }

        // «Дать в долг»: передача оформлена окном передачи – здесь один ярлык «Получение» (срок возврата).
        LendOperationViewModel lend;
        using (_repo.ReadMemo())
        {
            lend = new LendOperationViewModel(_repo, _dialog, _shell, me, _appState.CurrentSubjectName, subjectId, subjectName,
                given.Parts.Select(p => p.SourceId).ToList())
            {
                TemplateName = sw.TemplateName,
                PresetOwnSide = given.Side,
                PresetGivenWork = given.Work,
                PresetGivenToolId = given.ToolId,
                FinalCommit = true
            };
            if (!lend.Load())
            {
                return false;
            }
        }

        foreach (var row in lend.BeforeRows)
        {
            if (given.Parts.FirstOrDefault(p => p.SourceId == row.ObjectId) is { WholeObject: false } part)
            {
                TemplateReplay.SetTaken(row, part.TakenValues.IsEmpty ? Amounts.Of(part.TakenQty, part.TakenMass, part.TakenSum)
                    : part.TakenValues);
            }
        }

        return _shell.ShowModal(lend) == true;
    }
}

/// <summary>Отдаваемое, собранное окном передачи («Обменять», «Дать в долг»).</summary>
public sealed record GiveCollected(IReadOnlyList<MergePartInput> Parts, ExchangeSideInput Side, double Work, int? ToolId = null);

public sealed partial class GiveSwitch
{
    internal GiveDraft? Draft { get; set; }
    /// <summary>Собранное окном передачи (null – не собирало).</summary>
    public GiveCollected? Collected { get; set; }
    public ExchangeOperationViewModel? Editor { get; set; }
    public string TemplateName { get; set; } = string.Empty;
}

/// <summary>Первое окно действия, передающее переключатель «Удалить» своему окну выполнения.</summary>
public interface IGiveFirstWindow
{
    GiveSwitch? Switch { get; set; }
}
