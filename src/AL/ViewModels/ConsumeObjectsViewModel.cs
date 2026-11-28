using System.Data;
using AL.Data;
using AL.Services;
using AL.Views;

namespace AL.ViewModels;

/// <summary>
/// «Действия → 17. Потребить», ПЕРВОЕ ОКНО (решения пользователя, 05.10.2026): как первое окно «Передать/Получить» –
/// строка «Потребитель:» и наши фактические объекты (отбор «Пл» заперт на «Фактический»). Потребитель – человек
/// учёта: свой субъект (и «Я сам») либо работник; окно выбора открывается на «Своих», ярлыка «Чужие» нет.
/// Отрицательные и субъектные объекты не принимаются (общие правила окон), абстрактные – по общему правилу (только
/// с одноимёнными). Дальше – второе окно (<see cref="ConsumeOperationViewModel"/>), окно «Удалить» без будущего
/// момента; запись – <see cref="IReferenceRepository.ConsumeObjects"/>.
/// </summary>
public sealed class ConsumeObjectsViewModel : ExchangeObjectsViewModel, IGiveFirstWindow
{
    /// <summary>Переключатель «Удалить» новой кнопки (ставит GiveFlow; 27.10.2026) – окну выполнения.</summary>
    public GiveSwitch? Switch { get; set; }

    /// <summary>Сообщение, когда потребитель не выбран.</summary>
    public const string ChooseConsumer = "Выберите потребителя.";

    /// <summary>
    /// ВЫБРАНО ОРУДИЕ (вещь под необязательством либо с Ов &gt; 0) – ВОПРОС ПЕРЕД ПОТРЕБЛЕНИЕМ (тексты пользователя, 15.10.2026): потребитель –
    /// другой свой либо работник.
    /// </summary>
    public const string FoodQuestion =
        "Потребляется только пища. В других случаях используйте действие Передать. Вы уверены, что все выбранные объекты – пища?";

    /// <summary>То же, когда потребляет сам текущий субъект (передавать себе нечего).</summary>
    public const string FoodQuestionSelf = "Потребляется только пища. Вы уверены, что все выбранные объекты – пища?";

    /// <summary>Сообщение, когда выбран «чужой».</summary>
    public const string OwnOrWorkerOnly = "Чужой субъект потребителем быть не может: потребитель – только свой субъект или работник.";

    public ConsumeObjectsViewModel(IReferenceRepository repo, IAppState appState, IDialogService dialog,
        IShellHost shell)
        : base(repo, appState, dialog, shell)
    {
        // КОНТРАГЕНТ ПРОШЛЫХ ОКОН СЮДА НЕ ПОДСТАВЛЯЕТСЯ: там им бывает и «чужой», а потребитель – только свой
        // или работник. Потребителя окно помнит само, в пределах сеанса (как работника «Выплатить зарплату»).
        _counterpartyId = 0;
        _counterpartyName = string.Empty;
    }

    public override string Title => "17. Потребить";

    public override string MenuTitle => "16. Потребить";

    /// <summary>В строке выбора – «Потребитель:».</summary>
    public override string CounterpartyLabel => "Потребитель:";

    public override string HeaderText => Step(1, "Выбрать текущие объекты");

    /// <summary>Потребляют то, что есть: только фактические.</summary>
    protected override int? LockedPlanned => PlannedActual;

    /// <summary>Людей не потребляют: отбор «Фт» – «Кроме субъектных» (решение пользователя, 05.10.2026), с 09.10.2026 – «Кроме субъектных и
    /// денежных», с 10.10.2026 – «Кроме денежных, абстрактных и субъектных».</summary>
    protected override int? LockedObjectType => AL.Data.Measures.ExceptSubjectAbstractMoneyCode;

    /// <summary>Абстрактное потреблять нельзя (решение пользователя, 10.10.2026).</summary>
    protected override bool AllowsAbstract => false;

    /// <summary>Деньги потреблять нельзя (решение пользователя, 09.10.2026): отбор «Кроме субъектных и денежных».</summary>
    protected override bool AllowsMoney => false;

    /// <summary>«Сб» по умолчанию – «Все предметы» (решения пользователя, 16.10.2026, 22.10.2026; не запирается).</summary>
    protected override int? DefaultArticle => AL.Data.ObjectArticle.LabourOrConsumptionSubjects;

    /// <summary>У фактического объекта контрагента нет – столбец не нужен.</summary>
    protected override bool ShowCounterparty => false;

    /// <summary>Ручного ввода нет: потребляют только имеющееся.</summary>
    public override bool SupportsManualEntry => false;

    public override string MergeActionText => "Выбрать для потребления";

    public override string MergeActionTooltip => "Перейти к потреблению выбранных объектов";

    /// <summary>Выбранный потребитель (0 – не выбран); для проверок.</summary>
    public int ConsumerId => _counterpartyId;

    /// <summary>Поставить потребителя без окна выбора (проверки); «чужой» не принимается.</summary>
    public bool SetConsumer(int subjectId)
    {
        if (subjectId <= 0 || Repo.GetSubjectById(subjectId) is not { } subject
            || Repo.GetSubjectGroup(subjectId) == SubjectSide.OtherTab)
        {
            return false;
        }

        _counterpartyId = subject.Id;
        _counterpartyName = subject.Name;
        OnPropertyChanged(nameof(CounterpartyName));
        return true;
    }

    // ПОТРЕБИТЕЛЯ ПО УМОЛЧАНИЮ НЕТ (решение пользователя, 22.10.2026; с 07.10.2026 им был текущий субъект): его выбирают в поле
    // «Субъект:». Правое меню без потребителя открывает первое окно, поле мигает (общее у сделок – ExchangeObjectsViewModel.FlashesMissingSubject).

    /// <summary>
    /// Выбрать ПОТРЕБИТЕЛЯ: окно выбора субъектов, открытое на «Своих» (чужого выбрать нельзя – сообщение); текущий субъект в списке
    /// есть («Я сам» потребляет чаще всех).
    /// </summary>
    public override void PickCounterparty()
    {
        // Ярлык «Чужие» ЕСТЬ (решение пользователя, 05.10.2026): выбор чужого – сообщение, что это запрещено.
        var panel = new SubjectPickPanel(Repo, _shell, Dialog, startTab: SubjectSide.OwnTab,
            header: "Выбрать потребителя");
        if (_shell.ShowModal(panel) != true || panel.ChosenId == 0)
        {
            return;
        }

        if (Repo.GetSubjectGroup(panel.ChosenId) == SubjectSide.OtherTab)
        {
            Dialog.ShowMessage(OwnOrWorkerOnly);
            return;
        }

        _counterpartyId = panel.ChosenId;
        _counterpartyName = panel.ChosenName;
        OnPropertyChanged(nameof(CounterpartyName));
    }

    public override bool RunSelectionAction(IReadOnlyList<DataRowView> rows)
    {
        if (_counterpartyId == 0 || CounterpartyGone())
        {
            ShowMissingSubject(ChooseConsumer);
            return false;
        }

        if (Repo.GetSubjectGroup(_counterpartyId) == SubjectSide.OtherTab)
        {
            ShowOffSelection(OwnOrWorkerOnly);
            return false;
        }

        var subjectId = CurrentSubjectId() ?? 0;
        if (subjectId == 0)
        {
            ShowOffSelection("Не определён текущий субъект.");
            return false;
        }

        var ids = CollectIds(rows);
        if (ids.Count < 1)
        {
            Dialog.ShowMessage("Поместите в нижнюю таблицу или выделите хотя бы один объект.");
            return false;
        }

        var targets = ResolveSurvivingTargets(ids);
        if (targets is null)
        {
            return false;
        }

        if (KeepOwnedBy(targets, subjectId, "потребить") is not { } owned)
        {
            return false;
        }

        // СРЕДИ ВЫБРАННЫХ ЕСТЬ ОРУДИЕ – ВОПРОС (решение пользователя, 15.10.2026): потребляется только пища.
        if (owned.Count > 0 && WorkToolsViewModel.ToolLikeIds(Repo, Repo.GetObjectsInfo(owned)).Count > 0
            && !Dialog.Confirm(_counterpartyId == subjectId ? FoodQuestionSelf : FoodQuestion))
        {
            return false;
        }

        // Область чтения (07.10.2026): окно при открытии спрашивает одни и те же поля и названия – раз.
        ConsumeOperationViewModel editor;
        using (Repo.ReadMemo())
        {
            editor = Switch?.Draft?.Find<ConsumeOperationViewModel>() ?? new ConsumeOperationViewModel(Repo, AppState, Dialog, _shell, owned, _counterpartyId,
                _counterpartyName) { GiveSwitch = Switch };
            editor.GiveSwitch = Switch;
            if (Switch?.Draft?.Find<ConsumeOperationViewModel>() is null && !editor.Load())
            {
                return false;
            }
        }

        Switch?.Draft?.Prepare(editor);
        var result = _shell.ShowModal(editor);
        Switch?.Draft?.Capture(editor);
        if (result != true)
        {
            return false;
        }

        Load();
        return true;
    }
}
