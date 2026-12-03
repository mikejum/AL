using System.Collections.ObjectModel;
using System.Data;
using System.Globalization;
using AL.Data;
using AL.Services;
using AL.Views;
using CommunityToolkit.Mvvm.ComponentModel;

namespace AL.ViewModels;

/// <summary>Орудие «Выполнить работу» в окнах: объект-субъект (живое) либо вещь; работник – с выплатой.</summary>
public sealed record WorkTool(int Id, string Name, bool Living, int? WorkerId, string? WorkerName,
    DateTime? ReserveUntil, bool Reserved);

/// <summary>
/// «15. ВЫПОЛНИТЬ РАБОТУ», ПЕРВОЕ ОКНО (задание пользователя, 08.10.2026; вместо «Отработать самому», «Выплатить зарплату»,
/// «Начислить амортизацию»): выбор ОРУДИЙ – объектов-субъектов (живых) и фактических вещей, вместе или порознь.
///
/// ЦЕПОЧКА: орудия → [срок выбытия незарезервированных вещей, если резервирование включено] → предметы труда → окно
/// выполнения (зарплата – своим действием «21. Выплатить зарплату», решение пользователя, 26.10.2026) («Орудия» с Рв, «Предметы»).
/// • объект-субъект – орудие по определению; вещь под необязательством – уже орудие; вещь без резерва – резервируется в
///   блоке действия до указанного срока; вещь под обязательством – начисление без резервирования (решения пользователя).
/// </summary>
public sealed class WorkToolsViewModel : CurrentObjectsViewModel
{
    protected override bool AllowsSubjective => true;

    // «Ст» по умолчанию «Орудия труда» (16.10.2026) снят решением пользователя 18.10.2026 – отбор «Все».

    protected override bool AbstractMixes => true;

    private readonly IShellHost _shell;

    public WorkToolsViewModel(IReferenceRepository repo, IAppState appState, IDialogService dialog, IShellHost shell)
        : base(repo, appState, dialog, shell)
    {
        _shell = shell;
    }

    public override string Title => "15. Выполнить работу";

    public override string MenuTitle => "15. Выполнить работу";

    public override string HeaderText => Step(1, "Выбрать орудия");

    /// <summary>Орудия – то, что есть (фактические).</summary>
    protected override int? LockedPlanned => PlannedActual;

    protected override string? LockedQuantity => ">=0";

    protected override bool RememberFilter => false;

    /// <summary>Орудие не тратится: резерв остаётся при нём (преемник служебного «Изменить»).</summary>
    protected override bool SkipReserveWarning => true;

    public override bool IsMergeable => true;

    public override string MergeActionText => "Выбрать орудия";

    public override string MergeActionTooltip => "Перейти к выбору предметов труда";

    /// <summary>Вопрос «не перепутаны ли окна» (текст пользователя, 15.10.2026).</summary>
    public const string ToolsQuestion =
        "В первом окне выбираются орудия, во втором – предметы. Вы уверены, что выбрали правильно?";

    /// <summary>Срок выбытия орудия не будущий (текст пользователя, 23.10.2026): операция не идёт, как по «Назад».</summary>
    public const string NoFutureDateMessage = "Для орудия нужно указать предполагаемую (будущую) дату выбытия.";

    /// <summary>
    /// ВЫБРАННОЕ ПОХОЖЕ НА ОРУДИЯ – ВОПРОСА НЕТ (решение пользователя, 15.10.2026): каждый выбранный объект – субъект, вещь под
    /// необязательством либо вещь, уже поработавшая орудием (Ов &gt; 0). Иначе при нажатии кнопки – вопрос <see cref="ToolsQuestion"/>.
    /// </summary>
    public bool LookLikeTools(IReadOnlyList<int> ids)
    {
        var infos = Repo.GetObjectsInfo(ids);
        return LookLikeTools(infos, Repo.SubjectsOfObjects(ids));
    }

    private bool LookLikeTools(IReadOnlyList<MergeObjectInfo> infos, IReadOnlyDictionary<int, int> subjects)
    {
        var tools = ToolLikeIds(Repo, infos);
        return infos.All(i => subjects.ContainsKey(i.Id) || tools.Contains(i.Id));
    }

    /// <summary>
    /// ВЕЩЬ-ОРУДИЕ (решения пользователя, 15.10.2026; общее «Выполнить работу» и «Потребить»): с 16.10.2026 – поле «Статья» = «Орудия
    /// труда» либо «Орудия потребления» (22.10.2026) (решение пользователя; прежде – свой признак: под необязательством либо Ов &gt; 0, тем же событиям статья и ставится). Так
    /// орудием считается и вещь, которой статью выбрали в «Изменить», и вещь со снятым резервом. Возвращает ключи таких объектов.
    /// </summary>
    public static HashSet<int> ToolLikeIds(IReferenceRepository repo, IReadOnlyList<MergeObjectInfo> infos)
        => repo.GetArticles(infos.Select(i => i.Id).ToList())
            .Where(a => ObjectArticle.IsTool(a.Value)).Select(a => a.Key).ToHashSet();

    public const string DateFormat = "dd-MM-yyyy HH:mm";

    public override bool RunSelectionAction(IReadOnlyList<DataRowView> rows)
    {
        var ids = ExchangeObjectsViewModel.CollectIds(rows);
        if (ids.Count == 0)
        {
            Dialog.ShowMessage("Поместите в нижнюю таблицу или выделите орудия труда.");
            return false;
        }

        var subjectId = CurrentSubjectId() ?? 0;
        if (subjectId == 0)
        {
            ShowOffSelection("Не определён текущий субъект.");
            return false;
        }

        if (ResolveSurvivingTargets(ids) is not { } targets
            || KeepOwnedBy(targets, subjectId, "выполнить работу") is not { Count: > 0 } owned)
        {
            return false;
        }

        var infos = Repo.GetObjectsInfo(owned);
        if (infos.FirstOrDefault(i => i.Planned) is { } planned)
        {
            ShowOffSelection(Lang.F("Орудие труда – фактический объект: «{0}» – плановый.", planned.Name));
            return false;
        }

        var subjects = Repo.SubjectsOfObjects(owned);
        if (!LookLikeTools(infos, subjects) && !Dialog.Confirm(ToolsQuestion))
        {
            return false;
        }

        var tools = new List<WorkTool>();
        foreach (var info in infos)
        {
            var living = subjects.TryGetValue(info.Id, out var s);
            var worker = living && Repo.GetSubjectGroup(s) == SubjectSide.WorkerTab;
            tools.Add(new WorkTool(info.Id, info.Name.Trim(), living, worker ? s : null, worker ? info.Name.Trim() : null,
                null, info.Reserved));
        }

        // СРОК ВЫБЫТИЯ – только при включённом резервировании и только у незарезервированных вещей (решение пользователя:
        // выключено – ничего не резервируем и не проверяем).
        if (ReserveEnabled && tools.Any(t => !t.Living && !t.Reserved))
        {
            if (AskReserveDeadlines(tools) is not { } withDates)
            {
                return false;
            }

            tools = withDates;
        }

        // ЗАРПЛАТЫ ЗДЕСЬ НЕТ (решение пользователя, 26.10.2026): она выделена в действие «21. Выплатить зарплату» (SalaryObjectsViewModel).
        // Прежде – раньше выбора предметов: выбор денег, затем окно выплат работникам-орудиям.
        var payments = new List<WorkPaymentDraft>();

        var pick = new WorkTargetsViewModel(Repo, AppState, Dialog, _shell, subjectId, tools, payments);
        if (_shell.ShowModal(pick, blocksMenu: false) != true)
        {
            return false;
        }

        Load();
        return true;
    }

    /// <summary>Окно сроков выбытия: запись на каждую незарезервированную вещь (null – «Назад»). Открыт для теста 450.</summary>
    public List<WorkTool>? AskReserveDeadlines(List<WorkTool> tools)
        => AskReserveDeadlines(tools, _shell, Dialog);

    internal static List<WorkTool>? AskReserveDeadlines(List<WorkTool> tools, IShellHost shell, IDialogService dialog)
    {
        var need = tools.Where(t => !t.Living && !t.Reserved).ToList();
        List<FieldEntry> Fields(WorkTool t) => new()
        {
            new FieldEntry { Name = "Орудие", Value = t.Name, IsReadOnly = true },
            // ПО УМОЛЧАНИЮ – ТЕКУЩИЙ МОМЕНТ (решение пользователя, 23.10.2026): срок надо исправить на будущий.
            new FieldEntry { Name = "Срок выбытия", IsDate = true, IsRequired = true, Value = AppClock.Now.ToString(DateFormat, CultureInfo.CurrentCulture) }
        };

        var dates = new Dictionary<int, DateTime>();
        var noFutureDate = false;
        var records = need.Select((t, i) => new ObjectTab(Fields(t), null, Lang.F("Запись № {0}", i + 1))).ToList();
        var panel = new TabbedAddPanel(shell, dialog, "Укажите срок выбытия орудий (резервирование)", records,
            () => new List<FieldEntry>(), "Срок выбытия", operationFields: null,
            commit: (data, _) =>
            {
                for (var i = 0; i < data.Count; i++)
                {
                    var field = data[i].Fields.First(f => f.Name == "Срок выбытия");
                    // НЕ БУДУЩИЙ СРОК (в том числе оставленный по умолчанию) – КАК «НАЗАД» (решение пользователя, 23.10.2026):
                    // окно закрывается, операция не идёт; сообщение – после закрытия.
                    if (!TryParseDate(field.Value, out var until) || until <= AppClock.Now)
                    {
                        noFutureDate = true;
                        dates.Clear();
                        return true;
                    }

                    dates[need[i].Id] = until;
                }

                return true;
            },
            okText: "Далее", allowRecordAddRemove: false, helpTopic: "Выполнить работу", tableView: need.Count > 1);
        shell.ShowModal(panel);
        if (noFutureDate)
        {
            dialog.ShowMessage(NoFutureDateMessage);
            return null;
        }

        if (dates.Count != need.Count)
        {
            return null;   // «Назад»
        }

        return tools.Select(t => dates.TryGetValue(t.Id, out var d) ? t with { ReserveUntil = d } : t).ToList();
    }

    internal static bool TryParseDate(string? s, out DateTime value)
        => DateTime.TryParseExact(s, DateFormat, CultureInfo.CurrentCulture, DateTimeStyles.None, out value)
           || DateTime.TryParse(s, CultureInfo.CurrentCulture, DateTimeStyles.None, out value);
}

/// <summary>Выплата, набранная в окне: работник, его объект-субъект (орудие), деньги и сумма.</summary>
public sealed record WorkPaymentDraft(int WorkerId, int ToolId, int MoneyId, string MoneyName, decimal Amount);

/// <summary>
/// «15. Выполнить работу», ВЫБОР ПРЕДМЕТОВ ТРУДА (периода нет – решение пользователя, 15.10.2026).
/// «Много ко многим» разрешено; предметами бывают и плановые объекты – обязательства и необязательства, в том числе отрицательные
/// (решения пользователя, 10.10.2026: Труд отрицательных пропадёт при актуализации или удалении, но относить его не запрещено).
/// </summary>
public sealed partial class WorkTargetsViewModel : CurrentObjectsViewModel
{
    protected override bool AllowsSubjective => true;

    protected override bool AbstractMixes => true;

    private readonly IShellHost _shell;
    private readonly int _subjectId;
    private readonly IReadOnlyList<WorkTool> _tools;
    private readonly IReadOnlyList<WorkPaymentDraft> _payments;

    public WorkTargetsViewModel(IReferenceRepository repo, IAppState appState, IDialogService dialog, IShellHost shell,
        int subjectId, IReadOnlyList<WorkTool> tools, IReadOnlyList<WorkPaymentDraft> payments)
        : base(repo, appState, dialog, shell)
    {
        _shell = shell;
        _subjectId = subjectId;
        _tools = tools;
        _payments = payments;
    }

    public override string Title => "15. Выполнить работу";

    public override string HeaderText => Step(_payments.Count > 0 ? 3 : 2, "Выбрать предметы труда");

    protected override bool AllowsNegativeObjects => true;

    protected override bool RememberFilter => false;

    protected override bool SkipReserveWarning => true;

    public override bool IsMergeable => true;

    public override bool KeepChosen => true;

    public override string MergeActionText => "Выбрать предметы";

    public override string MergeActionTooltip => "Перейти к начислению трудового времени";

    public override bool ShowCounterpartyBar => false;

    public override bool ShowEmbeddedHeader => true;

    public override bool ShowBackButton => true;

    public override void GoBack() => _shell.CloseModal(false);


    public override bool RunSelectionAction(IReadOnlyList<DataRowView> rows)
    {
        var ids = ExchangeObjectsViewModel.CollectIds(rows);
        if (ids.Count == 0)
        {
            Dialog.ShowMessage("Поместите в нижнюю таблицу или выделите предметы труда.");
            return false;
        }

        if (ResolveSurvivingTargets(ids) is not { } targets
            || KeepOwnedBy(targets, _subjectId, "начислить трудовое время") is not { Count: > 0 } owned)
        {
            return false;
        }

        if (owned.Any(id => _tools.Any(t => t.Id == id)))
        {
            ShowOffSelection("Один и тот же объект нельзя сделать и орудием, и предметом труда.");
            return false;
        }


        // Окно строится в области чтения – одним соединением (18.10.2026; прежде 25 соединений, 226 → 43 мс); запись – вне её.
        DoWorkOperationViewModel editor;
        bool loaded;
        using (Repo.ReadMemo())
        {
            editor = new DoWorkOperationViewModel(Repo, Dialog, _shell, _subjectId, _tools, owned, _payments);
            loaded = editor.Load();
        }

        // «РАБОТА ВЫПОЛНЕНА» МИГАЕТ ЗЕЛЁНЫМ при открытии окна, курсор в ней (решение пользователя, 19.10.2026; образец – «Переместить»
        // после броска на ярлык места). Исполнит главное окно, когда окно выполнения построится.
        if (loaded)
        {
            FieldFocus.RequestWithFlash(editor.LabourField);
        }

        if (!loaded || _shell.ShowModal(editor) != true)
        {
            return false;
        }

        _shell.CloseModal(true);
        return true;
    }
}

/// <summary>
/// «15. Выполнить работу», ОКНО ВЫПОЛНЕНИЯ (решения пользователя, 10.10.2026): выполненная работа – ОДНО ЧИСЛО Труд (строка «Работа
/// выполнена» нижней таблицы; при выплате по умолчанию – сумма выплат ÷ цены часа работников, правится). Оно делится ПОРОВНУ ПО
/// НАЗВАНИЯМ (внутри названия – по величине, AmortizationRules) и между орудиями – люди и вещи равны, ручного неравного деления
/// нет, – и между предметами. Ярлык «Орудия» – Труд орудий после работы (минус их доля), «Предметы» – после (плюс доля). Запись – одной
/// операцией «Начислить труд» (34; 15.10.2026), периода нет.
/// </summary>
public sealed partial class DoWorkOperationViewModel : ObservableObject, IBeforeAfterOperation
{
    public const string DateFormat = "dd-MM-yyyy HH:mm";
    public const string FRegTime = "Момент регистрации";
    public const string FOpTime = "Момент операции";
    public const string FComment = "Комментарий";

    /// <summary>Ключ умолчаний действия (см. DefaultsViewModel).</summary>
    public const int DefaultsKey = 34;

    private readonly IReferenceRepository _repo;
    private readonly IDialogService _dialog;
    private readonly IShellHost _shell;
    private readonly int _subjectId;
    private IReadOnlyList<WorkTool> _tools;
    private readonly IReadOnlyList<int> _targetIds;
    private readonly IReadOnlyList<WorkPaymentDraft> _payments;
    private readonly ObjectCatalogFields _catalog;
    private readonly List<Labor> _targetBefore = new();
    private readonly List<Labor> _toolBefore = new();
    private readonly List<(string Name, double Measure)> _toolWeights = new();

    /// <summary>«Работа выполнена» – одно число на всю операцию (видна всегда).</summary>
    private readonly LabourField _labour;
    private readonly List<(string Name, double Measure)> _targetWeights = new();
    private IReadOnlyCollection<string>? _currencyNames;

    public DoWorkOperationViewModel(IReferenceRepository repo, IDialogService dialog, IShellHost shell, int subjectId,
        IReadOnlyList<WorkTool> tools, IReadOnlyList<int> targetIds, IReadOnlyList<WorkPaymentDraft> payments)
    {
        _repo = repo;
        _dialog = dialog;
        _shell = shell;
        _subjectId = subjectId;
        _tools = tools;
        _targetIds = targetIds;
        _payments = payments;
        _labour = new LabourField(alwaysVisible: true, toolName: string.Join(", ", tools.Select(t => t.Name)));
        _catalog = new ObjectCatalogFields(repo, dialog);
    }

    public IShellHost Shell => _shell;

    public string CommitText => CorrectionOperationId.HasValue ? "Исправить" : "Выполнить";

    public string HeaderText => CorrectionOperationId.HasValue ? "2. Исправить"
        : (_payments.Count > 0 ? "4. " : "3. ") + Lang.T("Выполнить работу");

    public string HelpTopic => "Выполнить работу";

    public IReadOnlyList<string> CatalogPropertyColumns => _catalog.PropertyColumns();

    [ObservableProperty]
    private int _activeTab;

    /// <summary>
    /// «БЫЛО» – ОРУДИЯ И ПРЕДМЕТЫ ДО НАЧИСЛЕНИЯ, «СТАНЕТ» – ПОСЛЕ (решение пользователя, 16.10.2026: окно – стандартное, как
    /// «Детализация» операции «Начислить труд»): у орудий растёт Ов, у предметов Пв. Труда нет – расчётный.
    /// </summary>
    /// <summary>
    /// СТРОКА – ОРУДИЕ (true), ПРЕДМЕТ (false) либо не строка окна (null): «Было» и «Станет» подсвечивают их разными бледными цветами
    /// (решение пользователя, 18.10.2026). Орудия идут первыми – по числу орудий.
    /// </summary>
    public bool? IsToolRow(object? row)
    {
        var at = row is SplitPartRowViewModel r ? Math.Max(BeforeRows.IndexOf(r), WorkAfterRows.IndexOf(r)) : -1;
        return at < 0 ? null : at < _toolBefore.Count;
    }

    public ObservableCollection<SplitPartRowViewModel> BeforeRows { get; } = new();

    /// <summary>«Станет» – орудия и предметы после начисления (просмотр).</summary>
    public ObservableCollection<SplitPartRowViewModel> WorkAfterRows { get; } = new();

    public ShownMeasures Shown => _shown ??= new ShownMeasures().Track(BeforeRows).Track(WorkAfterRows);

    private ShownMeasures? _shown;

    public BeforeAfterBrowser Browse => _browse ??= new BeforeAfterBrowser("op:dowork:rows", BeforeRows, WorkAfterRows);

    private BeforeAfterBrowser? _browse;

    public List<FieldEntry> Fields { get; } = new();

    private IReadOnlyCollection<string> CurrencyNames => _currencyNames ??= _repo.GetCurrencyObjectNames();

    public bool Load()
    {
        if (_payments.Count == 0 && CorrectionOperationId is null)
        {
            _labour.Field.SelectLabourTool = ReplaceTool;
            _labour.Field.RestoreWorkTools = selection => selection.Tools is { } tools && ApplyTools(tools);
            _labour.Field.SetLabourTool(new FieldEntry.LabourToolState(_labour.Field.LabourToolName, Tools: _tools));
        }

        return Load(rebuildFields: true);
    }

    private bool ReplaceTool(int id, string name)
    {
        if (_targetIds.Contains(id))
        {
            _dialog.ShowMessage("Один и тот же объект нельзя сделать и орудием, и предметом труда.");
            return false;
        }

        if (_repo.GetObjectsInfo(new[] { id }).FirstOrDefault() is not { Available: true, Planned: false } info
            || info.SubjectId != _subjectId)
        {
            _dialog.ShowMessage("Выбранное орудие недоступно.");
            return false;
        }

        var living = _repo.SubjectsOfObjects(new[] { id }).ContainsKey(id);
        var tool = _tools.FirstOrDefault(t => t.Id == id) ?? new WorkTool(id, name, living, null, null, null, info.Reserved);
        List<WorkTool>? selected = new() { tool };
        if (CurrentObjectsViewModel.ReserveEnabled && !living && !info.Reserved && tool.ReserveUntil is null)
            selected = WorkToolsViewModel.AskReserveDeadlines(selected, _shell, _dialog);
        if (selected is null)
            return false;

        if (_tools.SequenceEqual(selected))
            return true;

        if (!ApplyTools(selected))
            return false;

        _labour.Field.SetLabourTool(new FieldEntry.LabourToolState(name, Tools: selected));
        return true;
    }

    private bool ApplyTools(IReadOnlyList<WorkTool> tools)
    {
        var previous = _tools;
        _tools = tools;
        if (Load(rebuildFields: false))
            return true;

        _tools = previous;
        return false;
    }

    private bool Load(bool rebuildFields)
    {
        IReadOnlyList<MergeObjectInfo> tools, targets;
        try
        {
            tools = _repo.GetObjectsInfo(_tools.Select(t => t.Id).ToList());
            targets = _repo.GetObjectsInfo(_targetIds);
        }
        catch (Exception ex)
        {
            _dialog.ShowError($"Не удалось считать сведения об объектах. {ex.Message}");
            return false;
        }

        if (tools.Count != _tools.Count || targets.Count != _targetIds.Count
            || CorrectionOperationId is null && tools.Concat(targets).Any(o => !o.Available))
        {
            _dialog.ShowMessage("Один из выбранных объектов выбыл: операция с ним невозможна.");
            return false;
        }


        BeforeRows.Clear();
        WorkAfterRows.Clear();
        _targetBefore.Clear();
        _targetWeights.Clear();
        _toolBefore.Clear();
        _toolWeights.Clear();
        Shown.Update(tools.Concat(targets).Select(i => i.Amounts));

        foreach (var tool in _tools)
        {
            var info = tools.First(i => i.Id == tool.Id);
            _toolBefore.Add(info.Labor);
            _toolWeights.Add((info.Name, AmortizationRules.MeasureOf(info.Amounts)));
            BeforeRows.Add(MakeRow(info, info.Labor));
            WorkAfterRows.Add(MakeRow(info, info.Labor));
        }

        _labour.Changed -= Recompute;

        foreach (var id in _targetIds)
        {
            var info = targets.First(i => i.Id == id);
            _targetBefore.Add(info.Labor);
            _targetWeights.Add((info.Name, AmortizationRules.MeasureOf(info.Amounts)));
            BeforeRows.Add(MakeRow(info, info.Labor));
            WorkAfterRows.Add(MakeRow(info, info.Labor));
        }

        if (rebuildFields)
            BuildCharacteristics();
        _labour.Changed += Recompute;
        Recompute();
        return true;
    }

    private SplitPartRowViewModel MakeRow(MergeObjectInfo info, Labor labor)
    {
        var row = new SplitPartRowViewModel(info.Name, editable: false, Array.Empty<Measure>(),
            withFlags: true, withWork: true, workEditable: false, withPlanned: true, currencyNames: CurrencyNames, repository: _repo);
        row.CounterpartyField.Value = ObjectCounterpartyField.Read(_repo, info.Id).Value;
        row.SetFlags(info.Composite, info.Complex);
        row.PlannedStatus = ComplectRow.PlannedCode(info.Planned, info.Obligation, info.ArrivalDate ?? DateTime.MaxValue);
        row.Reserved = info.Reserved;
        WorkRowRules.FillAmounts(row, info.Amounts);
        row.ShowLabor(labor);
        row.SetCatalogProps(_catalog.BuildReadOnlyFields(info.Name, info.Id));
        return row;
    }

    private void BuildCharacteristics()
    {
        Fields.Clear();
        var now = AppClock.Now.ToString(DateFormat, CultureInfo.CurrentCulture);
        Fields.Add(RegistrationClock.Track(new FieldEntry { Name = FRegTime, Value = now, IsReadOnly = true }));
        Fields.Add(new FieldEntry { Name = FOpTime, IsDate = true, Value = now });
        Fields.Add(new FieldEntry { Name = FComment, IsHidden = _repo.IsFieldHidden("Поля операции", "Комментарий"), Value = OperationDefaults.For(DefaultsKey, FComment) });
        foreach (var of in _repo.GetOperationFields())
        {
            Fields.Add(new FieldEntry
            {
                Name = of.Name, Value = OperationDefaults.For(DefaultsKey, of.Name),
                SourceFieldId = of.Id, FieldGroup = "operation",
                Suggestions = _repo.GetFieldSuggestions(of.Name, null)
            });
        }

        // СВОЙСТВА ОБЕИХ ФАЗ (ошибка пользователя, 20.10.2026; прежде – только расход и только при выплатах): акт «Начислить труд»
        // – орудия и предметы выбывают (расход) и возвращаются (приход). Свойства расхода получают и выплаты работникам.
        foreach (var isExpense in new[] { true, false })
        {
            foreach (var pf in _repo.GetPhaseFields(isExpense))
            {
                Fields.Add(new FieldEntry
                {
                    Name = PhaseFieldRule.Named(pf.Name, isExpense), Value = OperationDefaults.For(DefaultsKey, pf.Name),
                    SourceFieldId = pf.Id, FieldGroup = isExpense ? "phaseExpense" : "phaseIncome",
                    Suggestions = _repo.GetFieldSuggestions(pf.Name, isExpense)
                });
            }
        }

        // «Работа выполнена» – последней строкой, как во всех окнах действий.
        _labour.AddTo(Fields, DefaultsKey, _repo);
    }

    /// <summary>Строка «Работа выполнена» (для тестов и окна).</summary>
    public FieldEntry LabourField => _labour.Field;

    /// <summary>Вписанная работа в часах (пусто и ошибочное – ноль).</summary>
    private double Total => WorkTimeRule.Round(_labour.Current) ?? 0d;

    /// <summary>Доли орудий: поровну по названиям, внутри названия – по величине (люди и вещи равны).</summary>
    public double[] ToolShares() => AmortizationRules.Distribute(Total, _toolWeights);

    /// <summary>Доли предметов: поровну по названиям, внутри названия – по величине.</summary>
    public double[] TargetShares() => AmortizationRules.Distribute(Total, _targetWeights);

    private void Recompute()
    {
        // «Станет»: орудия – Ов += доля, предметы – Пв += доля (как запишет «Начислить труд»).
        var toolShares = ToolShares();
        for (var i = 0; i < _toolBefore.Count && i < WorkAfterRows.Count; i++)
        {
            WorkAfterRows[i].ShowLabor(_toolBefore[i].Accrue(-(WorkTimeRule.Round(toolShares[i]) ?? 0d)));
        }

        var shares = TargetShares();
        for (var i = 0; i < _targetBefore.Count && _toolBefore.Count + i < WorkAfterRows.Count; i++)
        {
            WorkAfterRows[_toolBefore.Count + i].ShowLabor(_targetBefore[i].Accrue(WorkTimeRule.Round(shares[i]) ?? 0d));
        }
    }


    private FieldEntry? Field(string name)
        => Fields.FirstOrDefault(f => string.Equals(f.Name, name, StringComparison.OrdinalIgnoreCase));

    private bool Fail(string message, FieldEntry? field, int tab = 0)
    {
        ActiveTab = tab;
        return OperationInputFeedback.Fail(_dialog, message, field);
    }

    public bool TryCommit()
    {
        if (!TextLengthRule.Validate(_dialog, Fields, BeforeRows.SelectMany(row => row.FormFields))) return false;
        InvalidMarks.Clear(Fields);
        InvalidMarks.ClearRows(BeforeRows);

        string Get(string name) => Field(name)?.Value ?? string.Empty;
        var now = AppClock.Now;
        now = now.AddTicks(-(now.Ticks % TimeSpan.TicksPerSecond));

        if (!WorkToolsViewModel.TryParseDate(Get(FRegTime), out var regDate))
        {
            return Fail("Ошибочный формат «Момента регистрации»: ожидается ДД-ММ-ГГГГ ЧЧ:ММ.", Field(FRegTime));
        }

        if (!WorkToolsViewModel.TryParseDate(Get(FOpTime), out var opTime))
        {
            return Fail("Ошибочный формат «Момента операции»: ожидается ДД-ММ-ГГГГ ЧЧ:ММ.", Field(FOpTime));
        }

        if (regDate > now)
        {
            return Fail("Момент регистрации не может быть позже текущего момента.", Field(FRegTime));
        }

        if (!_labour.TryRead(out var total, out var labourError))
        {
            return Fail(labourError ?? string.Empty, _labour.Field);
        }

        if (CorrectionOperationId is int original && _originalInputs?.IsTextOnly(opTime, total, Array.Empty<FieldEntry>()) == true)
        {
            return SaveWorkText(original, Get(FComment));
        }

        if (!OperationTimeRule.ValidateRegistration(_repo, _payments.Select(p => p.MoneyId).Distinct().ToArray(),
                regDate, _dialog, Field(FRegTime))) return false;

        if (WorkTimeRule.Units(total) <= 0L && _payments.Count == 0)
        {
            return Fail("Впишите выполненную работу.", _labour.Field);
        }

        var toolShares = ToolShares();
        var tools = new List<WorkToolInput>();
        for (var i = 0; i < _tools.Count; i++)
        {
            var row = BeforeRows[i];
            var work = WorkTimeRule.Round(toolShares[i]) ?? 0d;
            // ПЕРИОДА НЕТ (решение пользователя, 15.10.2026): работа – по фактически отработанному времени, устаревание орудия – износ.
            tools.Add(new WorkToolInput(_tools[i].Id, work, _tools[i].ReserveUntil));
        }


        var comment = Get(FComment).Trim();
        var side = new ExchangeSideInput(regDate, opTime, comment.Length == 0 ? null : comment,
            Collect("phaseExpense"), Collect("phaseIncome"), Collect("operation"));
        try
        {
            _repo.PerformWork(new WorkDoneInput(_subjectId, tools, _targetIds,
                    _payments.Select(p => new WorkPayment(p.WorkerId, p.MoneyId, p.Amount)).ToList(),
                    side, opTime < regDate ? opTime : regDate),
                TargetShares(), CorrectionOperationId);
        }
        catch (AutoMergeStructureException ex)
        {
            _dialog.ShowMessage(ex.Message);
            return false;
        }
        catch (Exception ex)
        {
            _dialog.ShowError($"Не удалось выполнить работу. {ex.Message}");
            return false;
        }

        return true;
    }

    private List<PhaseValueData> Collect(string group) => Fields
        .Where(f => f.FieldGroup == group && f.SourceFieldId is not null && !string.IsNullOrWhiteSpace(f.Value))
        .Select(f => new PhaseValueData(f.SourceFieldId!.Value, f.Value!.Trim()))
        .ToList();
}
