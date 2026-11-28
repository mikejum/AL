using System.Data;
using AL.Data;
using AL.Services;
using AL.Views;

namespace AL.ViewModels;

/// <summary>
/// «Действия → 21. ВЫПЛАТИТЬ ЗАРПЛАТУ», ПЕРВОЕ ОКНО (решение пользователя, 26.10.2026: выделено из «Выполнить работу», «Потребить» –
/// 22-е). Как первое окно «Потребить»: строка «Работник:» и наши фактические деньги (отбор «Фт» заперт на денежных, «Пл» – на
/// «Фактический»). ФИЛЬТРАЦИЯ ПО РАБОТНИКАМ: окно выбора субъекта – только ярлык «Работники». Дальше – второе окно
/// (<see cref="SalaryOperationViewModel"/>), запись – <see cref="IReferenceRepository.PaySalary"/>.
/// </summary>
public sealed class SalaryObjectsViewModel : ExchangeObjectsViewModel, IGiveFirstWindow
{
    /// <summary>Переключатель «Удалить» новой кнопки (ставит GiveFlow; 27.10.2026) – окну выполнения.</summary>
    public GiveSwitch? Switch { get; set; }

    /// <summary>Сообщение, когда работник не выбран.</summary>
    public const string ChooseWorker = "Выберите работника.";

    /// <summary>Сообщение, когда выбран не работник (поле «Субъект:» окна выбора общее у всех действий).</summary>
    public const string WorkerOnly = "Зарплату выплачивают только работнику.";

    public SalaryObjectsViewModel(IReferenceRepository repo, IAppState appState, IDialogService dialog, IShellHost shell)
        : base(repo, appState, dialog, shell)
    {
        // Контрагент прошлых окон сюда не подставляется: там им бывает и «чужой».
        _counterpartyId = 0;
        _counterpartyName = string.Empty;
    }

    public override string Title => "21. Выплатить зарплату";

    public override string MenuTitle => "21. Выплатить зарплату";

    public override string CounterpartyLabel => "Работник:";

    public override string HeaderText => Step(1, "Выбрать деньги");

    /// <summary>Платят тем, что есть: только фактические.</summary>
    protected override int? LockedPlanned => PlannedActual;

    /// <summary>Только деньги (код отбора «Фт» денежных – как у прежнего выбора денег «Выполнить работу»).</summary>
    protected override int? LockedObjectType => 2;

    protected override bool AllowsAbstract => false;

    protected override bool ShowCounterparty => false;

    /// <summary>Ручного ввода нет: платят имеющимися деньгами.</summary>
    public override bool SupportsManualEntry => false;

    public override string MergeActionText => "Выбрать для выплаты";

    public override string MergeActionTooltip => "Перейти к выплате зарплаты выбранными деньгами";

    // Работника по умолчанию нет – правое меню без него открывает первое окно, поле мигает (общее у сделок).

    /// <summary>Выбранный работник (0 – не выбран); для проверок.</summary>
    public int WorkerId => _counterpartyId;

    /// <summary>Поставить работника без окна выбора (проверки); не работник – false.</summary>
    public bool SetWorker(int subjectId)
    {
        if (subjectId <= 0 || Repo.GetSubjectById(subjectId) is not { } subject
            || Repo.GetSubjectGroup(subjectId) != SubjectSide.WorkerTab)
        {
            return false;
        }

        AdoptSubject(subject.Id, subject.Name);
        return true;
    }

    /// <summary>ВЫБОР РАБОТНИКА – только ярлык «Работники» (решение пользователя, 26.10.2026: «фильтрация по Работникам»).</summary>
    public override void PickCounterparty()
    {
        var panel = new SubjectPickPanel(Repo, _shell, Dialog, onlyGroup: SubjectSide.WorkerTab,
            startTab: SubjectSide.WorkerTab, header: "Выбрать работника");
        if (_shell.ShowModal(panel) != true || panel.ChosenId == 0)
        {
            return;
        }

        if (Repo.GetSubjectGroup(panel.ChosenId) != SubjectSide.WorkerTab)
        {
            Dialog.ShowMessage(WorkerOnly);
            return;
        }

        AdoptSubject(panel.ChosenId, panel.ChosenName);
    }

    public override bool RunSelectionAction(IReadOnlyList<DataRowView> rows)
    {
        if (RejectSelfCounterparty()) return false;
        if (_counterpartyId == 0 || CounterpartyGone())
        {
            ShowMissingSubject(ChooseWorker);
            return false;
        }

        if (Repo.GetSubjectGroup(_counterpartyId) != SubjectSide.WorkerTab)
        {
            ShowOffSelection(WorkerOnly);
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
            Dialog.ShowMessage("Поместите в нижнюю таблицу или выделите деньги.");
            return false;
        }

        if (ResolveSurvivingTargets(ids) is not { } targets
            || KeepOwnedBy(targets, subjectId, "выплатить") is not { Count: > 0 } owned)
        {
            return false;
        }

        SalaryOperationViewModel editor;
        using (Repo.ReadMemo())
        {
            editor = Switch?.Draft?.Find<SalaryOperationViewModel>() ?? new SalaryOperationViewModel(Repo, AppState, Dialog, _shell, owned, subjectId, _counterpartyId,
                _counterpartyName) { GiveSwitch = Switch };
            editor.GiveSwitch = Switch;
            if (Switch?.Draft?.Find<SalaryOperationViewModel>() is null && !editor.Load())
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

/// <summary>
/// «21. Выплатить зарплату», ВТОРОЕ ОКНО (26.10.2026): окно «Удалить» текущим моментом, как у «Потребить». «Было» – выбранные деньги,
/// от каждых можно взять часть (сумму выплаты); «Станет» – пусто: деньги уходят работнику. Внизу – свойства операции и расходной
/// фазы с умолчаниями «Выплатить зарплату» (ключ 31); «Работа выполнена» – труд, вписанный на выплачиваемые деньги (решение пользователя, 26.10.2026); будущим моментом – плановая выплата.
/// </summary>
public sealed class SalaryOperationViewModel : DeleteOperationViewModel
{
    private readonly IReferenceRepository _repo;
    private readonly int _subjectId;
    private int _workerId;
    private string _workerName;

    /// <summary>Ключ «Умолчаний» «Выплатить зарплату» (прежний ключ 31 – сохранённые значения пользователя подхватываются).</summary>
    public const int SalaryDefaultsKey = 31;

    public SalaryOperationViewModel(IReferenceRepository repo, IAppState appState, IDialogService dialog,
        IShellHost shell, IReadOnlyList<int> sourceIds, int subjectId, int workerId, string workerName)
        : base(repo, appState, dialog, shell, sourceIds)
    {
        _repo = repo;
        _subjectId = subjectId;
        _workerId = workerId;
        _workerName = workerName ?? string.Empty;
    }

    public override string HelpTopic => "Выплатить зарплату";

    public override string HeaderText => CorrectionOperationId.HasValue ? "2. Исправить" : "Выплатить зарплату";

    public override bool Load()
    {
        if (!base.Load()) return false;
        var recipient = new FieldEntry { Name = "Получатель", Value = _workerName,
            FieldGroup = "phaseExpense", IsCounterpartyChoice = true,
            Suggestions = ObjectCounterpartyField.Suggestions(_repo) };
        recipient.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(FieldEntry.Value)) _workerName = ObjectCounterpartyField.ReadName(recipient.Value);
        };
        Fields.Insert(Math.Max(0, Fields.IndexOf(Labour.Field)), recipient);
        return true;
    }

    public override string OkText => CorrectionOperationId.HasValue ? "Исправить" : "Выплатить";

    protected override int DefaultsKey => SalaryDefaultsKey;

    /// <summary>Режима «Создать отрицательный плановый объект» нет: будущим моментом – плановая выплата тех же денег.</summary>
    protected override bool AllowsPlannedMoment => false;

    /// <summary>ПЛАНОВАЯ ВЫПЛАТА (решение пользователя, 26.10.2026: «как было в «Выполнить работу»»).</summary>
    protected override bool AllowsFutureMoment => true;

    protected override string PartVerb => "выплатить";

    protected override string WriteErrorText => "Не удалось выплатить зарплату.";

    protected override void Write(IReadOnlyList<MergePartInput> parts, DateTime regDate, DateTime opTime, string? comment,
        IReadOnlyList<PhaseValueData> expensePhaseValues, IReadOnlyList<PhaseValueData> operationValues, double addedWork)
    {
        var worker = _repo.FindId("Справочник субъектов", "Имя", _workerName);
        if (worker is null or DBNull || _repo.GetSubjectGroup(Convert.ToInt32(worker)) != SubjectSide.WorkerTab)
            throw new InvalidOperationException("Зарплату выплачивают работнику.");
        _workerId = Convert.ToInt32(worker);
        _repo.PaySalary(_subjectId, _workerId, parts, regDate, opTime, comment, expensePhaseValues, operationValues,
            addedWork, CorrectionOperationId);
    }
}
