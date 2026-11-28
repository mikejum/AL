using System.Collections.ObjectModel;
using AL.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace AL.ViewModels;

/// <summary>
/// «6. ТРАССИРОВКА» – ОКНО НАСТРОЙКИ (решение пользователя, 11.10.2026): макет по образцу «Остатков и оборотов» для
/// согласования списка настроек универсального отчёта по обходу объектов. ОБРАЗЕЦ ОТ НАЧАЛА ДО КОНЦА (решение пользователя,
/// 11.10.2026): часть настроек действует – обход идёт по настоящей базе (IReferenceRepository.Trace), третья страница –
/// итог и детализация; прочие настройки окно перечисляет как «в образце не действуют». Ничего не сохраняется. Обход – ТОЛЬКО НАЗАД, корнем годятся и выбывшие объекты; какие объекты берутся,
/// решится позже (решения пользователя, 11.10.2026). Наборы правил – а) правила обхода, б) что ищем, в) какие данные берём,
/// г) порядок вывода (страница «Универсальный отчёт по обходу объектов»).
/// </summary>
public sealed partial class TraceSetupViewModel : NavItemViewModel, AL.Views.IRowTree, IBackStep, IReturnableWindow
{
    private readonly IDialogService _dialog;
    private readonly AL.Data.IReferenceRepository _repo;
    private readonly IAppState _appState;
    private readonly IShellHost _shell;

    /// <summary>Объект-корень – выбран в «1. Объекты» (пункт «Трассировка (временно)», 11.10.2026).</summary>
    public int RootId { get; }

    public string RootName { get; }

    /// <summary>
    /// ОБЪЕКТЫ ОТЧЁТА (решение пользователя, 14.10.2026): несколько выбранных – одним общим итогом и только списком (сеть строится от
    /// одного корня). Первый – <see cref="RootId"/>.
    /// </summary>
    public IReadOnlyList<int> RootIds { get; }

    public TraceSetupViewModel(AL.Data.IReferenceRepository repo, IAppState appState, IDialogService dialog, IShellHost shell,
        int rootId, string rootName, SavedTraceReport? saved = null, IReadOnlyList<int>? rootIds = null)
    {
        RootIds = rootIds is { Count: > 0 } ? rootIds : rootId > 0 ? new[] { rootId } : Array.Empty<int>();
        _repo = repo;
        _appState = appState;
        _dialog = dialog;
        _shell = shell;
        RootId = rootId;
        RootName = rootName;
        ReportRows.Add(new TraceReportRow("Строка 1"));
        SelectedReportRow = ReportRows[0];
        DetailFields.CollectionChanged += OnOrderChanged;
        BuildTrees();
        if (saved is not null)
        {
            LoadFrom(saved);
        }

        _savedSetup ??= BuildSaved(string.Empty);
        _leaveSnapshot = LeaveSnapshot();
        RefreshSavedReportNames();
    }

    /// <summary>Условий нет – в отчёт попадают все узлы (подсказка в пустом списке).</summary>
    public bool NoConditions => Conditions.Count == 0;

    public override string Title => "Трассировка";

    // ===== Страницы =====

    /// <summary>
    /// ОКНА (решение пользователя, 13.10.2026): 2 «Данные», 3 «Правила обхода», 4 «Что ищем» и «Отчетная иерархия», 5 «Вывод», 6 – итог.
    /// Правила обхода – прежний ярлык «Обход» отдельным окном; таблица «Строки отчёта» снята с экрана (составной отчёт будет
    /// собираться из отдельных отчётов), окна показывают первую строку.
    /// </summary>
    // ОКНО 3 «ПРАВИЛА ОБХОДА» СНЯТО (решение пользователя, 18.10.2026: «его функции могут исполнить условия останова»): окна –
    // 2 «Данные», 3 «Что ищем» и «Отчетная иерархия», 4 – итог. Окно 5 «Вывод» снято 14.10.2026.
    public const int DataPage = 0, FindPage = 1, ResultPage = 2;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsPage0), nameof(IsFindPage), nameof(IsResultPage),
        nameof(IsSetupPage), nameof(ShowsNextButton), nameof(ShowsGroupNav), nameof(ShowsRowsNav), nameof(ResultModes))]
    private int _page;

    /// <summary>Окно «Данные» (ярлыки «Числовые измерители» и «Нечисловые параметры»).</summary>
    public bool IsPage0 => Page == DataPage;

    public bool IsFindPage => Page == FindPage;


    /// <summary>Итог отчёта.</summary>
    public bool IsResultPage => Page == ResultPage;

    /// <summary>Нижняя панель вывода уровнями (как в «Остатках и оборотах», 14.10.2026): только на итоге уровнями.</summary>
    public bool ShowsGroupNav => IsResultPage && ShowsGroups;

    /// <summary>Итог списком – переключатель «Таблица/Сеть» (17.10.2026).</summary>
    public bool ShowsRowsNav => IsResultPage && !ShowsGroups;

    /// <summary>Страницы настройки.</summary>
    public bool IsSetupPage => Page != ResultPage;

    /// <summary>«Дальше» – листает настройку (на последнем окне настройки – строит отчёт, ShowsBuildButton).</summary>
    public bool ShowsNextButton => Page < FindPage;   // окно 4 – последнее: «Дальше» на нём нет (14.10.2026)
    /// <summary>Заголовок встроенного окна. Без объекта (настройка из пункта меню «4. Трассировка») – название отчёта; запуск из «1. Объекты» – отчёт и объект.</summary>
    public override string HeaderText => HeaderFor(RootName);

    /// <summary>
    /// Заголовок окна с объектом <paramref name="rootName"/>: его же берёт «СЕТЬ» итога (решение пользователя, 19.10.2026: прежде у сети был
    /// свой – «4. Трассировка: …», а нужен тот же, что у «Таблицы» и «Формы»; объект – текущий в сети).
    /// </summary>
    public string HeaderFor(string rootName) => RunMode
        ? "2. " + ReportName + ": " + rootName
        : !HasRoot
            ? (Page + 2) + ". Трассировка"
                + " (" + (ReportName.Length > 0 ? ReportName : Lang.T("без имени")) + ")"   // как у «Остатков и оборотов» (14.10.2026)
            : (Page + 2) + ". Трассировка: " + rootName;

    partial void OnPageChanged(int value)
    {
        OnPropertyChanged(nameof(HeaderText));
        OnPropertyChanged(nameof(ShowsBuildButton));
        if (value == FindPage)
        {
            EnsureTrees();   // деревья нужны только окну «Что ищем»; обычно они уже прочитаны в простое после открытия
        }
    }

    /// <summary>«Дальше» на второй странице строит отчёт – только при объекте (без него отчёт лишь сохраняется).</summary>
    public bool ShowsBuildButton => IsFindPage && HasRoot;

    [RelayCommand]
    private void Next() => Page = Math.Min(Page + 1, FindPage);

    /// <summary>«Назад»: на первой странице (и с итога, запущенного из «1. Объекты») – закрыть окно.</summary>
    public void StepBack() => Back();   // значок «Вернуться в предыдущее окно» – тот же шаг (18.10.2026)

    [RelayCommand]
    private void Back()
    {
        if (Page > 0 && !RunMode)
        {
            Page--;
        }
        else
        {
            if (RunMode || PromptSaveBeforeLeave()) _shell.CloseModal(false);
        }
    }

    // ОБРАЗЦЫ ОТКЛЮЧЕНЫ ОТ ОКНА (решение пользователя, 13.10.2026): набор настроек нынешних отчётов ставит только ApplySample –
    // тесты сверки «Трассировки» с прежними отчётами («Составные части», «Вещественный состав», «Поставщики», «История»; сверка с «Себестоимостью» снята 14.10.2026).

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HeapWhole), nameof(HeapUnit))]
    private int _heapMode = 1;   // умолчание нового отчёта – одна штука, как и «Доля» у величины узла (решение пользователя, 14.10.2026)

    public bool HeapWhole { get => HeapMode == 0; set { if (value) HeapMode = 0; } }
    public bool HeapUnit { get => HeapMode == 1; set { if (value) HeapMode = 1; } }

    // ===== а) Правила обхода =====

    /// <summary>Правила обхода выделенной строки отчёта.</summary>
    public ObservableCollection<TraceOpRule> Rules => SelectedReportRow!.Rules;

    // ===== в) Какие данные берём =====

    [ObservableProperty] private bool _useQuantity = true;
    [ObservableProperty] private bool _useMass = true;
    [ObservableProperty] private bool _useSum;
    [ObservableProperty] private bool _useVolume;
    [ObservableProperty] private bool _useLength;
    [ObservableProperty] private bool _useArea;
    [ObservableProperty] private bool _useCost;
    [ObservableProperty] private bool _useLabor;
    [ObservableProperty] private bool _useSpent;      // «Отработанное время (Ов)» – как в «Остатках и оборотах» (14.10.2026)
    [ObservableProperty] private bool _useConsumed;   // «Потребленное время (Пв)»
    [ObservableProperty] private bool _useNameCount;  // «Число одноименных объектов (куч)» – как в «Остатках и оборотах» (21.10.2026)

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CostAtFind), nameof(CostNow))]
    private int _costMoment;

    public bool CostAtFind { get => CostMoment == 0; set { if (value) CostMoment = 0; } }
    public bool CostNow { get => CostMoment == 1; set { if (value) CostMoment = 1; } }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShareBySource), nameof(ShareNone))]
    private int _shareMode;

    public bool ShareBySource { get => ShareMode == 0; set { if (value) ShareMode = 0; } }
    public bool ShareNone { get => ShareMode == 1; set { if (value) ShareMode = 1; } }

    /// <summary>
    /// «МЕТОД ПОДСЧЕТА» – ОДИН ПЕРЕКЛЮЧАТЕЛЬ ВМЕСТО ДВУХ (решение пользователя, 25.10.2026; прежде – «Весовые и др. нештучные объекты» и
    /// «Множественные штучные объекты»): «Брать целиком» – узел целиком и куча целиком; «Брать долю, приходящуюся на текущий объект» – доля
    /// узла и одна штука кучи (по методу выбытия).
    /// </summary>
    public bool CountWhole
    {
        get => TrackedRelations || ShareMode == 1;
        set
        {
            if (value && TraversalOptionsEnabled)
            {
                SetCountMethod(share: false);
            }
        }
    }

    public bool CountShare
    {
        get => TraversalOptionsEnabled && ShareMode == 0;
        set
        {
            if (value && TraversalOptionsEnabled)
            {
                SetCountMethod(share: true);
            }
        }
    }

    private void SetCountMethod(bool share)
    {
        ShareMode = share ? 0 : 1;
        HeapMode = share ? 1 : 0;
    }

    /// <summary>
    /// «ЧИСЛО ОДНОИМЕННЫХ ОБЪЕКТОВ (КУЧ)» – ТОЛЬКО ПРИ «БРАТЬ ЦЕЛИКОМ» (решение пользователя, 26.10.2026): при «Брать долю» в строку попадают
    /// и доли объектов, и счёт названий по ним бессмыслен – галочка притушена и снята. У составного решают его входящие отчёты.
    /// </summary>
    public bool NameCountEnabled => IsComposite || CountWhole;

    partial void OnShareModeChanged(int value)
    {
        OnPropertyChanged(nameof(CountWhole));
        OnPropertyChanged(nameof(CountShare));
        OnPropertyChanged(nameof(NameCountEnabled));
        if (!NameCountEnabled)
        {
            UseNameCount = false;
        }

        NotifyLaborFieldsEnabled();
    }

    /// <summary>
    /// ТРУДОВЫЕ СВЯЗИ – ОДИН ИЗМЕРИТЕЛЬ (решение пользователя, 26.10.2026; прежние варианты 25.10.2026 сняты): связь – вектор акта «Начислить
    /// труд», Ов орудия и Пв предмета – одни и те же часы с двух сторон акта, другие измерители при таком обходе смысла не имеют.
    /// «Орудие 🡪 Предмет» – активен только Ов, «Предмет 🡨 Орудие» – только Пв (выбор связи ставит на нём галочку); К, М, Н, О, Д, П,
    /// «Стоимость», пользовательские измерители, второй накопитель и «Тр» притушены и не считаются – при любом «Методе подсчета».
    /// «Число одноименных объектов» – доступно (пользователь ещё решает). Число столбца у узла – см. <see cref="AL.Data.TraceNode.OtherSide"/>.
    /// </summary>
    public bool MaterialMeasuresEnabled => !LaborMode;

    public bool SpentEnabled => Tracked != 2;

    public bool ConsumedEnabled => Tracked != 1;

    public bool LaborResultEnabled => !LaborMode;

    /// <summary>Поля труда, идущие в итог: выбранные и не притушенные.</summary>
    private bool SpentShownInReport => UseSpent && SpentEnabled;

    private bool ConsumedShownInReport => UseConsumed && ConsumedEnabled;

    private bool LaborShownInReport => UseLabor && LaborResultEnabled;

    private void NotifyLaborFieldsEnabled()
    {
        OnPropertyChanged(nameof(MaterialMeasuresEnabled));
        OnPropertyChanged(nameof(SpentEnabled));
        OnPropertyChanged(nameof(ConsumedEnabled));
        OnPropertyChanged(nameof(LaborResultEnabled));
    }

    /// <summary>
    /// НЕСКОЛЬКО ИСТОЧНИКОВ – ВСЕГДА ПРОПОРЦИОНАЛЬНО (решение пользователя, 13.10.2026: переключатель «каждому целиком» снят – итог
    /// сплава равен сумме взятого, разница была бы лишь от коэффициентов и старых записей).
    /// </summary>
    private const bool SeveralProportional = true;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(FactorsAtOperation), nameof(FactorsNow))]
    private int _factorMode;

    [ObservableProperty] private bool _useFactors;

    public bool FactorsAtOperation { get => FactorMode == 0; set { if (value) FactorMode = 0; } }
    public bool FactorsNow { get => FactorMode == 1; set { if (value) FactorMode = 1; } }

    // ===== г) Порядок вывода и ветви без находки =====

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ViewList), nameof(ViewNet), nameof(ResultMode))]
    private int _viewMode = 2;   // «Дерево» (0) снято (решение пользователя, 14.10.2026): при пересечениях неудобно, сеть его заменяет

    public bool ViewList { get => ViewMode == 2; set { if (value) ViewMode = 2; } }
    public bool ViewNet { get => ViewMode == 3; set { if (value) ViewMode = 3; } }

    [ObservableProperty] private bool _showTotal = true;
    // «НЕ ПОКАЗЫВАТЬ СТРОКИ И СТОЛБЦЫ С НУЛЕВЫМИ ЗНАЧЕНИЯМИ» (прежде «Не показывать нули» – только строки) и «НЕ ПОКАЗЫВАТЬ ВЕТВИ С ПУСТЫМ
    // ЗНАЧЕНИЕМ» – как в «Остатках и оборотах» (решение пользователя, 18.10.2026). ПО УМОЛЧАНИЮ – ДА (решение пользователя, 19.10.2026).
    [ObservableProperty] private bool _hideZeros = true;
    [ObservableProperty] private bool _hideEmptyBranches;   // по умолчанию – нет (решение пользователя, 26.10.2026; с 19.10.2026 было «да»)

    /// <summary>Не создавать для отчёта служебные находки «[Определить невозможно]»; причина остаётся у узла Сети.</summary>
    public bool NotFoundShow => false;

    // ===== Страница 2: б) условия и г) уровни =====

    /// <summary>
    /// Поле, выбранное на левой панели: на ярлыке «Трассировка» – своё свойство, на ярлыке дерева – выбранная ветвь (раздел
    /// дерева – раздел поля) и значения её словаря. Пусто – с сообщением.
    /// </summary>
    private (TraceField Field, IReadOnlyList<string> Values)? PickedField()
    {
        if (ShownLeft is not ReportTreeTab tab)
        {
            return null;
        }

        var nav = tab.Nav;
        var node = nav.Selected;
        if (node is null || node.NavKind == 0)
        {
            _dialog.ShowMessage(Lang.T("Выберите поле (лист) в дереве."));
            return null;
        }

        if (nav.IsPickBlocked(node))
        {
            _dialog.ShowMessage(Lang.T("«Название» выбирается на вкладке «Свойства», в ветви «Объекты»."));
            return null;
        }

        var section = _sectionCaptions.TryGetValue(nav, out var caption) ? caption : tab.Header;
        return (new TraceField(node.Name, false) { Section = section }, nav.SelectedDictionaryValues);
    }

    /// <summary>Условия выделенной строки отчёта.</summary>
    public ObservableCollection<TraceCondition> Conditions => SelectedReportRow!.Conditions;

    [ObservableProperty]
    private TraceCondition? _selectedCondition;

    /// <summary>
    /// ДОПОЛНИТЕЛЬНЫЕ УСЛОВИЯ ОСТАНОВА выделенной строки (решение пользователя, 17.10.2026): узел им отвечает – дальше не идём (данные
    /// узла забираются по правилу и «Условиям забора данных»).
    /// </summary>
    public ObservableCollection<TraceCondition> StopConditions => SelectedReportRow!.StopConditions;

    [ObservableProperty]
    private TraceCondition? _selectedStopCondition;

    public bool NoStopConditions => StopConditions.Count == 0;

    /// <summary>Перетаскивание в условия останова – как стрелка «и».</summary>
    public void DropStopCondition(IReadOnlyList<string> values) => AddStop(orGroup: false, dropped: values);

    private void AddStop(bool orGroup, IReadOnlyList<string>? dropped = null, bool negated = false)
    {
        if (PickedField() is not var (field, picked))
        {
            return;
        }

        var values = dropped ?? picked;
        if (field.Values.Count == 0 && values.Count == 0)
        {
            _dialog.ShowMessage(Lang.T("Выберите в словаре справа от дерева значения, на которых останавливаемся."));
            return;
        }

        foreach (var c in SplitForOr(field, values, orGroup, negated))
        {
            PutStop(c, orGroup);
        }
    }

    /// <summary>Условие – в группу выделенного условия останова («и»; нет выделенного – в последнюю) либо новой группой «или».</summary>
    private void PutStop(TraceCondition c, bool orGroup)
    {
        var groups = StopConditions.Select(x => x.Group).ToList();
        if (orGroup || groups.Count == 0)
        {
            c.Group = groups.Count == 0 ? 0 : groups.Max() + 1;
            StopConditions.Add(c);
        }
        else
        {
            c.Group = SelectedStopCondition is { } s && StopConditions.Contains(s) ? s.Group : groups[^1];
            StopConditions.Insert(groups.LastIndexOf(c.Group) + 1, c);
        }

        SelectedStopCondition = c;
    }

    /// <summary>
    /// ПЕРЕТАСКИВАНИЕ УСЛОВИЯ МЕЖДУ «УСЛОВИЯМИ ЗАБОРА ДАННЫХ» И «ДОПОЛНИТЕЛЬНЫМИ УСЛОВИЯМИ ОСТАНОВА» (решение пользователя, 17.10.2026): копия
    /// (то же поле и значения) – в группу выделенного условия того окна («и»), исходное остаётся.
    /// </summary>
    public void CopyCondition(TraceCondition source, bool toStop)
    {
        var copy = new TraceCondition(source.Field, source.Picked) { Value = source.Value, Negated = source.Negated };
        if (toStop)
        {
            PutStop(copy, orGroup: false);
        }
        else
        {
            AddToGroup(copy, orGroup: false);
        }
    }

    [RelayCommand]
    private void RemoveStopCondition()
    {
        if (SelectedStopCondition is { } c)
        {
            StopConditions.Remove(c);
        }
    }

    // ===== ОБЩИЕ КНОПКИ ЧЕТВЁРТОГО ОКНА (решение пользователя, 17.10.2026): куда добавляют – текущее подокно (последнее, где щёлкнули) =====

    /// <summary>Текущее подокно: 0 – условия останова, 1 – условия забора, 2 – отчётная иерархия, 3 – склеенные поля.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsPaneStop), nameof(IsPaneTake), nameof(IsPaneLevels), nameof(IsPaneDetail), nameof(PaneHasOr), nameof(PaneHasOrder), nameof(PaneFormula), nameof(PaneHasLogic))]
    [NotifyCanExecuteChangedFor(nameof(LevelUpCommand), nameof(LevelDownCommand))]
    private int _activePane = 1;

    public bool IsPaneStop => ActivePane == 0;

    public bool IsPaneTake => ActivePane == 1;

    public bool IsPaneLevels => ActivePane == 2;

    public bool IsPaneDetail => ActivePane == 3;

    /// <summary>«или» – только у условий.</summary>
    public bool PaneHasOr => ActivePane is 0 or 1;

    /// <summary>У текущего подокна условий поставлена галочка формулы (18.10.2026): «или» и «не» притушены, у «и» – просто стрелка.</summary>
    public bool PaneFormula => SelectedReportRow is { } r && (ActivePane == 1 ? r.FormulaOn : ActivePane == 0 && r.StopFormulaOn);

    /// <summary>«или», «не» и подпись «и» – у условий без формулы.</summary>
    public bool PaneHasLogic => PaneHasOr && !PaneFormula;

    /// <summary>«Выше»/«Ниже» – только у отчётной иерархии.</summary>
    public bool PaneHasOrder => ActivePane is 2 or 3;   // иерархия и детализация (19.10.2026)

    [RelayCommand]
    private void PaneAdd()
    {
        switch (ActivePane)
        {
            case 0: AddStop(orGroup: false); break;
            case 1: AddCondition(orGroup: false); break;
            case 2: AddLevel(); break;
            default: AddDetailField(); break;
        }
    }

    [RelayCommand]
    private void PaneAddOr()
    {
        if (PaneFormula)
        {
            return;   // при формуле сочетание задаётся ею (18.10.2026)
        }

        if (ActivePane == 0)
        {
            AddStop(orGroup: true);
        }
        else if (ActivePane == 1)
        {
            AddCondition(orGroup: true);
        }
    }

    /// <summary>
    /// УСЛОВИЕ «НЕ» (решение пользователя, 18.10.2026): стрелка «не» – как «и» (в группу выделенного условия), но условие выполнено, когда
    /// значение узла НЕ среди выбранных.
    /// </summary>
    [RelayCommand]
    private void PaneAddNot()
    {
        if (PaneFormula)
        {
            return;
        }

        if (ActivePane == 0)
        {
            AddStop(orGroup: false, negated: true);
        }
        else if (ActivePane == 1)
        {
            AddCondition(orGroup: false, negated: true);
        }
    }

    [RelayCommand]
    private void PaneRemove()
    {
        switch (ActivePane)
        {
            case 0: RemoveStopCondition(); break;
            case 1: RemoveCondition(); break;
            case 2: RemoveLevel(); break;
            default: RemoveDetailField(); break;
        }
    }

    /// <summary>
    /// «ОЧИСТИТЬ ТЕКУЩЕЕ ОКНО» (решение пользователя, 18.10.2026): всё из текущего подокна. Условия убираются по одному с конца – их номера
    /// уходят из формулы, как при «Убрать» (сравнения формулы остаются).
    /// </summary>
    [RelayCommand]
    private void PaneClear()
    {
        if (SelectedReportRow is null)
        {
            return;
        }

        static void Clear<T>(System.Collections.ObjectModel.ObservableCollection<T> list)
        {
            while (list.Count > 0)
            {
                list.RemoveAt(list.Count - 1);
            }
        }

        switch (ActivePane)
        {
            case 0: Clear(StopConditions); break;
            case 1: Clear(Conditions); break;
            case 2: Clear(Levels); break;
            default: Clear(DetailFields); break;
        }
    }

    /// <summary>Уровни выделенной строки отчёта.</summary>
    public ObservableCollection<TraceField> Levels => SelectedReportRow!.Levels;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(LevelUpCommand), nameof(LevelDownCommand))]
    private TraceField? _selectedLevel;

    [RelayCommand]
    private void AddCondition() => AddCondition(orGroup: false);

    /// <summary>
    /// ПЕРЕТАСКИВАНИЕ В УСЛОВИЯ (решение пользователя, 13.10.2026; как в «Остатках и оборотах»): поле выбранной ветви, значения – те, что
    /// перетащены из словаря (с ветви дерева – без значений).
    /// </summary>
    public void DropCondition(IReadOnlyList<string> values) => AddCondition(orGroup: false, dropped: values);

    /// <summary>Перетаскивание в отчётную иерархию – как стрелка «Добавить в порядок вывода».</summary>
    public void DropLevel() => AddLevel();

    private void AddCondition(bool orGroup, IReadOnlyList<string>? dropped = null, bool negated = false)
    {
        if (PickedField() is not var (field, picked))
        {
            return;
        }

        var values = dropped ?? picked;

        if (field.PathOnly)
        {
            _dialog.ShowMessage(Lang.T("Свойство пути годится только для порядка вывода: ветвь по нему не закрывается."));
            return;
        }

        // У свойства из дерева условие – выбранные в словаре значения (как допкритерий уровня «Остатков и оборотов»).
        if (field.Values.Count == 0 && values.Count == 0)
        {
            _dialog.ShowMessage(Lang.T("Выберите в словаре справа от дерева значения, которые ищем."));
            return;
        }

        foreach (var c in SplitForOr(field, values, orGroup, negated))
        {
            AddToGroup(c, orGroup);
        }
    }

    /// <summary>
    /// «ИЛИ» С НЕСКОЛЬКИМИ ВЫБРАННЫМИ ЗНАЧЕНИЯМИ (решение пользователя, 19.10.2026; из двух вариантов выбран «отдельными условиями»): каждое
    /// значение – своё условие своей группой «или» («Типаж = Работники» или «Типаж = Чужие»); прежде «и» и «или» давали одно условие «= Работники,
    /// Чужие». У «и» – по-прежнему одно условие со всеми значениями (подходит любое).
    /// </summary>
    public static IEnumerable<TraceCondition> SplitForOr(TraceField field, IReadOnlyList<string> values, bool orGroup, bool negated)
        => orGroup && values.Count > 1
            ? values.Select(v => new TraceCondition(field, new[] { v }) { Negated = negated })
            : new[] { new TraceCondition(field, values) { Negated = negated } };

    /// <summary>
    /// Условие – в группу выделенного условия («и»; нет выделенного – в последнюю группу) либо новой группой «или», в конец списка.
    /// </summary>
    private void AddToGroup(TraceCondition c, bool orGroup)
    {
        var groups = Conditions.Select(x => x.Group).ToList();
        if (orGroup || groups.Count == 0)
        {
            c.Group = groups.Count == 0 ? 0 : groups.Max() + 1;
            Conditions.Add(c);
        }
        else
        {
            c.Group = SelectedCondition is { } s && Conditions.Contains(s) ? s.Group : groups[^1];
            Conditions.Insert(groups.LastIndexOf(c.Group) + 1, c);
        }

        SelectedCondition = c;
    }

    [RelayCommand]
    private void RemoveCondition()
    {
        if (SelectedCondition is { } c)
        {
            Conditions.Remove(c);
        }
    }

    [RelayCommand]
    private void AddLevel()
    {
        if (PickedField() is not var (level, _) || Levels.Contains(level))
        {
            return;
        }

        Levels.Add(level);
        SelectedLevel = level;
    }

    [RelayCommand]
    private void RemoveLevel()
    {
        if (SelectedLevel is { } l)
        {
            Levels.Remove(l);
        }
    }

    /// <summary>
    /// «СКЛЕЕННЫЕ ПОЛЯ В ДЕТАЛИЗАЦИИ» (решение пользователя, 15.10.2026): третье, нижнее окно правой панели – плоский список полей; каждое
    /// – столбцом «Детализации» сразу после «Объекта» (строка «Детализации» – один объект, значение поля у него одно).
    /// </summary>
    public ObservableCollection<TraceField> DetailFields { get; } = new();

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(LevelUpCommand), nameof(LevelDownCommand))]
    private TraceField? _selectedDetailField;

    /// <summary>Перетаскивание поля в «Детализация» (прежде «Склеенные поля в Детализации») – как стрелка.</summary>
    public void DropDetailField() => AddDetailField();

    /// <summary>Поле выбранной ветви – в «Детализация» (прежде «Склеенные поля в Детализации») (повтор не добавляется).</summary>
    [RelayCommand]
    private void AddDetailField()
    {
        if (PickedField() is not var (field, _)
            || DetailFields.Any(d => d.Name == field.Name && d.Section == field.Section))
        {
            return;
        }

        DetailFields.Add(field);
        SelectedDetailField = field;
    }

    /// <summary>
    /// ПЕРЕТАСКИВАНИЕ ПОЛЯ МЕЖДУ «ОТЧЕТНОЙ ИЕРАРХИЕЙ» И «ДЕТАЛИЗАЦИЕЙ» (решение пользователя, 19.10.2026; как у окон условий): копия поля – в
    /// конец другого окна, исходное остаётся; уже есть там – не добавляется.
    /// </summary>
    public void CopyField(TraceField source, bool toDetail)
    {
        var target = toDetail ? DetailFields : Levels;
        if (target.Any(d => d.Name == source.Name && d.Section == source.Section))
        {
            return;
        }

        var copy = new TraceField(source.Name, false) { Section = source.Section };
        target.Add(copy);
        if (toDetail)
        {
            SelectedDetailField = copy;
        }
        else
        {
            SelectedLevel = copy;
        }
    }

    [RelayCommand]
    private void RemoveDetailField()
    {
        if (SelectedDetailField is { } d)
        {
            DetailFields.Remove(d);
        }
    }

    [RelayCommand(CanExecute = nameof(CanLevelUp))]
    private void LevelUp() => MoveLevel(-1);

    [RelayCommand(CanExecute = nameof(CanLevelDown))]
    private void LevelDown() => MoveLevel(1);

    private bool CanLevelUp() => CanMoveLevel(-1);
    private bool CanLevelDown() => CanMoveLevel(1);
    private bool CanMoveLevel(int step)
    {
        if (!PaneHasOrder) return false;
        var fields = ActivePane == 3 ? DetailFields : Levels;
        var selected = ActivePane == 3 ? SelectedDetailField : SelectedLevel;
        var i = selected is null ? -1 : fields.IndexOf(selected);
        return i >= 0 && i + step >= 0 && i + step < fields.Count;
    }
    private void OnOrderChanged(object? sender, System.Collections.Specialized.NotifyCollectionChangedEventArgs e)
        => RefreshOrderCommands();

    private void RefreshOrderCommands()
    {
        LevelUpCommand.NotifyCanExecuteChanged();
        LevelDownCommand.NotifyCanExecuteChanged();
    }

    private void MoveLevel(int step)
    {
        // «▲/▼» – И У «ДЕТАЛИЗАЦИИ» (решение пользователя, 19.10.2026): текущее подокно – оно; порядок полей – порядок столбцов.
        if (ActivePane == 3)
        {
            if (SelectedDetailField is { } d && DetailFields.IndexOf(d) is var k && k + step >= 0 && k + step < DetailFields.Count)
            {
                DetailFields.Move(k, k + step);
                SelectedDetailField = d;
            }

            return;
        }


        if (SelectedLevel is not { } l)
        {
            return;
        }

        var i = Levels.IndexOf(l);
        var j = i + step;
        if (j >= 0 && j < Levels.Count)
        {
            // НЕ Move (ошибка пользователя, 19.10.2026): после Move WPF даёт переставленной строке AlternationIndex 999 вместо её номера –
            // ступень уровня (отступ по номеру) уезжала на 999 × 20 точек вправо: пустая выделенная строка и горизонтальная прокрутка.
            // Вставка в начало – тоже 999; номера верны только после очистки и добавления по порядку.
            var order = Levels.ToList();
            order.RemoveAt(i);
            order.Insert(j, l);
            Levels.Clear();
            foreach (var level in order)
            {
                Levels.Add(level);
            }

            SelectedLevel = l;
        }
    }

    // ===== Образцы: нынешние отчёты набором настроек (страница, раздел «Нынешние отчёты как наборы а–д») =====

    /// <summary>Набор настроек нынешнего отчёта (только тесты сверки; в окне образцов нет).</summary>
    public void ApplySample(string name)
    {
        HeapMode = 0;
        UseQuantity = UseMass = true;
        UseSum = UseVolume = UseLength = UseArea = UseCost = UseLabor = UseSpent = UseConsumed = UseNameCount = false;
        ShareMode = 0;
        ShowTotal = true;
        ReportRows.Clear();
        ReportRows.Add(new TraceReportRow(name));
        SelectedReportRow = ReportRows[0];

        switch (name)
        {
            // Правила – по типам связей, порядком SampleKinds (ставятся всем операциям типа).
            case "Составные части":
                SetRules("насквозь", "насквозь", "остановиться", "насквозь", "узлом", "остановиться", "насквозь",
                    "остановиться", "остановиться");
                Condition("Служебные", "Сч", "Элементарный");
                UseSum = true;
                ViewMode = 2;
                break;
            case "Вещественный состав":
                SetRules("насквозь", "насквозь", "насквозь", "насквозь", "узлом", "узлом", "насквозь",
                    "остановиться", "остановиться");
                Condition("Служебные", "Сч", "Элементарный");
                Condition("Служебные", "Вщ", "Простой");
                UseQuantity = false;
                Level("Объекты", "Название");
                ViewMode = 2;
                break;
            case "История":
                SetRules("узлом", "узлом", "узлом", "узлом", "узлом", "узлом", "узлом", "узлом", "узлом");
                UseSum = true;
                ShareMode = 1;
                ShowTotal = false;
                ViewMode = 3;
                break;
        }

        // Прежде корень забирался только по условиям (17.10.2026 – строка «Корень»).
        Rules.First(r => r.IsRoot).Choice = TraceOpRule.Pass;
    }

    // Образцы (тесты сверки с прежними отчётами) задают правило по ТИПУ СВЯЗИ – порядком: продолжение, доля, часть составного, штука
    // кучи, составной объект, сплав, прежняя часть, извлечённое вещество, актуализация; оно ставится всем операциям этого типа
    // («насквозь» и «узлом» – «Пройти», 14.10.2026).
    private static readonly AL.Data.LinkKind[] SampleKinds =
    {
        AL.Data.LinkKind.Continuation, AL.Data.LinkKind.Share, AL.Data.LinkKind.CompositePiece, AL.Data.LinkKind.HeapTerm,
        AL.Data.LinkKind.Assembly, AL.Data.LinkKind.Melt, AL.Data.LinkKind.PreviousSelf, AL.Data.LinkKind.Extraction,
        AL.Data.LinkKind.PlanFulfilment,
    };

    private void SetRules(params string[] choices)
    {
        for (var i = 0; i < SampleKinds.Length && i < choices.Length; i++)
        {
            foreach (var rule in Rules.Where(r => r.Kind == SampleKinds[i]))
            {
                rule.Choice = choices[i] == "остановиться" ? TraceOpRule.Stop : TraceOpRule.Pass;
            }
        }
    }

    /// <summary>Условие образца – свойство из дерева значением словаря.</summary>
    private void Condition(string section, string field, params string[] values)
    {
        Conditions.Add(new TraceCondition(new TraceField(field, false) { Section = section }, values));
        // Прежние отчёты: находка закрывала ветвь – то же условие и останавливает (17.10.2026).
        StopConditions.Add(new TraceCondition(new TraceField(field, false) { Section = section }, values));
    }

    private void Level(string section, string field) => Levels.Add(new TraceField(field, false) { Section = section });
}

/// <summary>
/// Строка таблицы «Правила обхода»: ОПЕРАЦИЯ (вариант операции – «Разрезать элементарный», «Разрезать составной») и способ
/// пройти её; ключ правила – сочетание операции и типа связи (<see cref="AL.Data.TraceRuleKey"/>). СПОСОБОВ ДВА (решение пользователя,
/// 17.10.2026): «Пройти», «Остановиться» – правило у узла, созданного операцией; забор данных – только условиями четвёртого окна. Строка
/// «Корень» – выбранный объект; концы ветви («Добавить», «Получить от чужого», «Отменить» – вниз; «Удалить», «Потребить», «Передать» –
/// вверх) – только «Остановиться».
/// </summary>
public sealed partial class TraceOpRule : ObservableObject
{
    // ДВА СПОСОБА – «ПРОЙТИ» И «ОСТАНОВИТЬСЯ» (решение пользователя, 17.10.2026): забор данных задают только условия забора четвёртого окна,
    // узел, отвечающий им, забирается при любом способе.
    public const string Pass = "Пройти", Stop = "Остановиться";

    private static readonly string[] Full = { Pass, Stop };
    private static readonly string[] EndChoices = { Stop };

    public TraceOpRule(AL.Data.TraceOperations.Row row)
    {
        OperationNumber = row.Operation;
        Kind = row.Kind;
        Variant = row.Variant;
        Key = row.Key;
        Operation = row.Caption;
        Actions = row.Actions;
        IsRoot = row.IsRoot;
        Scope = row.Scope;
        Choices = row.Choices == 2 ? EndChoices : Full;
        // ВСЕ ОПЕРАЦИИ – «ПРОЙТИ» (решение пользователя, 18.10.2026: окна правил нет, останов – условиями останова); концы ветви – «Остановиться».
        DefaultChoice = row.Choices == 2 ? Stop : Pass;
        _choice = DefaultChoice;
    }

    /// <summary>Способ по умолчанию (возвращается при переходе к связям «Приход – расход», 17.10.2026).</summary>
    public string DefaultChoice { get; }

    /// <summary>Строка «Корень».</summary>
    public bool IsRoot { get; }

    /// <summary>Направление: 0 – оба, 1 – только вниз (концы ветви без предков), 2 – только вверх (выбытие).</summary>
    public int Scope { get; }

    /// <summary>Строка операции (не корень и не конец ветви).</summary>
    public bool IsOperation => !IsRoot && Scope == 0;

    /// <summary>Номер операции, создавшей объект.</summary>
    public int OperationNumber { get; }

    /// <summary>Тип связи, к которому сводится вариант операции (у служебных строк – нет).</summary>
    public AL.Data.LinkKind? Kind { get; }

    /// <summary>Ключ правила для обхода.</summary>
    public AL.Data.TraceRuleKey Key { get; }

    /// <summary>Вариант связи (у актуализации – необязательство, 16.10.2026).</summary>
    public int Variant { get; }

    /// <summary>Подпись строки – операция (вариант операции).</summary>
    public string Operation { get; }

    /// <summary>Действия, создающие объект этой операцией (столбец «Действие», 15.10.2026).</summary>
    public string Actions { get; }

    /// <summary>Выбранный способ – значением обхода.</summary>
    public AL.Data.TraceWay Way => Choice switch
    {
        Stop => AL.Data.TraceWay.Stop,   // забирает по условиям, дальше не идёт
        _ => AL.Data.TraceWay.Node,                   // забирает по условиям, идёт дальше
    };

    public IReadOnlyList<string> Choices { get; }

    /// <summary>
    /// ДОСТУПНА ЛИ СТРОКА (17.10.2026): концы ветви вниз притушены при обходе вверх и наоборот; при «Корень» = «Остановиться»
    /// притушены все прочие строки.
    /// </summary>
    [ObservableProperty]
    private bool _editable = true;

    [ObservableProperty]
    private string _choice;

    /// <summary>Все строки – корень, концы ветви вниз, операции, выбытие.</summary>
    public static IEnumerable<TraceOpRule> All() => AL.Data.TraceOperations.All.Select(r => new TraceOpRule(r));

    /// <summary>Правила строк – входом обхода.</summary>
    public static Dictionary<AL.Data.TraceRuleKey, AL.Data.TraceWay> ToRules(IEnumerable<TraceOpRule> rules)
        => rules.ToDictionary(r => r.Key, r => r.Way);
}

/// <summary>
/// Свойство узла (или пути), из которого строится условие «б» либо уровень вывода «г». Свойства справочников берутся из
/// дерева «Остатков и оборотов» (решение пользователя, 11.10.2026; раздел дерева – <see cref="Section"/>), свойства обхода
/// и пути – своим ярлыком «Трассировка».
/// </summary>
public sealed class TraceField
{
    public TraceField(string name, bool pathOnly, params string[] values)
    {
        Name = name;
        PathOnly = pathOnly;
        Values = values;
    }

    public string Name { get; }

    /// <summary>Раздел дерева («Объекты», «Служебные», «Субъекты»…), у свойств «Трассировки» – «Трассировка».</summary>
    public string Section { get; init; } = TraceFieldGroup.OwnSection;

    /// <summary>Свойство пути (корень, глубина…) – только для вывода, ветвь по нему не закрывается.</summary>
    public bool PathOnly { get; }

    /// <summary>Значения своего свойства «Трассировки» (у свойства из дерева – пусто: значения выбираются в словаре).</summary>
    public IReadOnlyList<string> Values { get; }

    public string Caption => Section == TraceFieldGroup.OwnSection ? Name : Section + ": " + Name;

    public override bool Equals(object? obj) => obj is TraceField f && f.Name == Name && f.Section == Section;

    public override int GetHashCode() => HashCode.Combine(Name, Section);

    public override string ToString() => Caption;
}

/// <summary>Ярлык левой панели первой страницы со своими свойствами «Трассировки» (их в справочниках нет).</summary>
public sealed class TraceFieldGroup
{
    public const string OwnSection = "Трассировка";

    public TraceFieldGroup(string header, params TraceField[] fields)
    {
        Header = header;
        Fields = fields;
    }

    public string Header { get; }

    public IReadOnlyList<TraceField> Fields { get; }

}

/// <summary>
/// Условие «б) Что ищем»: свойство и значения (подходит любое из них). У свойства из дерева значения выбраны в словаре
/// (как допкритерий уровня в «Остатках и оборотах»), у своего свойства «Трассировки» – одно значение выпадающим списком.
/// </summary>
public sealed partial class TraceCondition : ObservableObject
{
    public TraceCondition(TraceField field, IReadOnlyList<string>? picked = null)
    {
        Field = field;
        Picked = picked ?? Array.Empty<string>();
        _value = Picked.FirstOrDefault() ?? field.Values.FirstOrDefault() ?? string.Empty;
    }

    public TraceField Field { get; }

    /// <summary>Значения из словаря (свойство из дерева).</summary>
    public IReadOnlyList<string> Picked { get; }

    /// <summary>
    /// Значение правится списком – у своего свойства «Трассировки», если в словаре ничего не выбрано; выбранные в словаре значения
    /// (вкладка «Путь», 13.10.2026) – как у свойства из дерева.
    /// </summary>
    public bool Editable => Field.Values.Count > 0 && Picked.Count == 0;

    public bool ReadOnly => !Editable;

    /// <summary>Показ значений; ветвь «Источника» без значений – «любое значение» (13.10.2026).</summary>
    public string PickedText => Picked.Count == 0 && !Editable ? "любое значение" : string.Join(", ", Picked);

    [ObservableProperty]
    private string _value;

    /// <summary>Значения для обхода.</summary>
    public IReadOnlyList<string> Values => Editable ? new[] { Value } : Picked;

    /// <summary>
    /// ГРУППА «ИЛИ» (решение пользователя, 13.10.2026): внутри группы условия соединены «и», между группами – «или». Номера – подряд с 0
    /// порядком групп в списке (TraceReportRow.Renumber).
    /// </summary>
    [ObservableProperty]
    private int _group;

    /// <summary>УСЛОВИЕ «НЕ» (решение пользователя, 18.10.2026): значение узла – не среди значений условия.</summary>
    public bool Negated { get; init; }

    /// <summary>Знак между полем и значениями: « = », у условия «не» – « ≠ ».</summary>
    public string EqualsText => Negated ? " ≠ " : " = ";

    /// <summary>НОМЕР В СПИСКЕ – ДЛЯ ФОРМУЛЫ (18.10.2026): виден, когда у подокна поставлена галочка формулы.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(NumberText))]
    private int _number;

    [ObservableProperty]
    private bool _showNumber;

    public string NumberText => Number + ".";

    /// <summary>Связка перед условием: «и» – не первое в своей группе; первое – пусто.</summary>
    [ObservableProperty]
    private string _connector = string.Empty;
}
