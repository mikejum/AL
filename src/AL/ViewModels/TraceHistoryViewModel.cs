using System.Collections.ObjectModel;
using AL.Data;
using AL.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace AL.ViewModels;

/// <summary>
/// Одна половина истории — ярлык «Предки» либо «Потомки». Держит своё дерево, свой
/// плоский список строк (для режимов «Таблица» и «Форма»), свою текущую строку и
/// навигацию по ней. Режим просмотра общий на окно, поэтому берётся у владельца.
/// </summary>
public sealed partial class TraceHistorySideViewModel : ObservableObject
{
    private readonly TraceHistoryViewModel _owner;

    public TraceHistorySideViewModel(TraceHistoryViewModel owner, bool forward)
    {
        _owner = owner;
        Forward = forward;
    }

    /// <summary>true — ярлык «Потомки».</summary>
    public bool Forward { get; }

    /// <summary>Корень ярлыка — одна запись, дальше ветви.</summary>
    public ObservableCollection<ObjectHistoryNode> Roots { get; } = new();

    /// <summary>То же дерево, развёрнутое в плоский список, — для таблицы и формы.</summary>
    public ObservableCollection<ObjectHistoryNode> Rows { get; } = new();

    /// <summary>
    /// СЕТЬ ярлыка — те же объекты, каждый один раз, связи дорожками (см. ObjectNetwork).
    /// Узлы свои (не из дерева): в дереве объект может стоять несколько раз, в сети — один.
    /// </summary>
    public ObservableCollection<ObjectHistoryNode> NetRows { get; } = new();

    /// <summary>Строки, по которым ходят навигация и подсветка в ТЕКУЩЕМ виде: сеть или прочие.</summary>
    private IList<ObjectHistoryNode> Current => _owner.IsNetworkMode ? NetRows : Rows;

    private static readonly List<FieldEntry> NoFields = new();

    /// <summary>
    /// ПОКАЗ «Рв» ПЕРЕКЛЮЧИЛИ — собрать строки формы заново. Данных это не касается, поэтому
    /// историю из базы не перечитываем: перечитывание сбросило бы раскрытые ветви и текущую
    /// строку, а на удалённом объекте ещё и показало бы окно «Объект не найден».
    /// </summary>
    internal void RefreshWorkTimeRow()
    {
        foreach (var node in Rows)
        {
            node.ForgetFormFields();
        }

        foreach (var node in NetRows)
        {
            node.ForgetFormFields();
        }

        OnPropertyChanged(nameof(FormFields));
    }

    /// <summary>Показываемые измерители окна (столбцы О, Д, П таблицы ярлыка).</summary>
    public ShownMeasures Shown => _owner.Shown;

    // Поля труда в шапке сети – по настройкам отчёта (17.10.2026).
    public bool ShowWork => _owner.ShowWork;

    public bool ShowSpent => _owner.ShowSpent;

    public bool ShowConsumed => _owner.ShowConsumed;

    /// <summary>
    /// ПРАВИЛО ПОКАЗА О, Д, П – строкам формы (этап 6 «новых измерителей», 02.10.2026): узлы
    /// строятся раньше, чем известен весь набор объектов окна.
    /// </summary>
    internal void SetMeasureShown(Func<Measure, bool> shown)
    {
        foreach (var node in Rows.Concat(NetRows))
        {
            node.MeasureShown = shown;
            node.ForgetFormFields();
        }

        OnPropertyChanged(nameof(FormFields));
    }

    /// <summary>Текущая строка: она же выделяется в дереве и правит подсветку родства.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(FormFields))]
    private ObjectHistoryNode? _selected;

    partial void OnSelectedChanged(ObjectHistoryNode? value)
    {
        var found = value is null ? -1 : Current.IndexOf(value);
        if (found >= 0)
        {
            _index = found;
        }

        ObjectHistoryNode.ApplyHighlight(Current, value);
        OnPropertyChanged(nameof(Position));

        // Хвост строки пути показывает, где текущий объект в иерархии.
        _owner.OnSideSelectionChanged(this);
    }

    /// <summary>
    /// Сделать узел текущим и выделить его в дереве: щелчок по звену пути должен
    /// двигать не только подсветку, но и само выделение.
    /// </summary>
    internal void SelectNode(ObjectHistoryNode node)
    {
        Selected = node;
        node.IsSelectedNode = true;
    }

    /// <summary>Поля текущей строки для режима «Форма».</summary>
    public List<FieldEntry> FormFields => Selected?.FormFields ?? NoFields;

    private int _index;

    public string Position => Current.Count == 0 ? "0 / 0" : $"{_index + 1} / {Current.Count}";

    public bool IsTableMode => _owner.IsTableMode;

    public bool IsFormMode => _owner.IsFormMode;

    public bool IsTreeMode => _owner.IsTreeMode;

    /// <summary>Вид «Сеть» (см. NetRows).</summary>
    public bool IsNetworkMode => _owner.IsNetworkMode;

    /// <summary>
    /// Режим переключили на окне — сообщить об этом ярлыку. ТЕКУЩАЯ СТРОКА ПЕРЕХОДИТ ВМЕСТЕ С
    /// ВИДОМ: у сети узлы свои, поэтому выбранный объект ищется в строках нового вида по номеру
    /// (в дереве он мог стоять несколько раз — берём первое вхождение).
    /// </summary>
    internal void RaiseModeChanged()
    {
        OnPropertyChanged(nameof(IsTableMode));
        OnPropertyChanged(nameof(IsFormMode));
        OnPropertyChanged(nameof(IsTreeMode));
        OnPropertyChanged(nameof(IsNetworkMode));

        var id = Selected?.Id;
        var rows = Current;
        var at = id is { } wanted ? rows.ToList().FindIndex(r => r.Id == wanted) : -1;
        _index = Math.Max(0, at);
        Selected = rows.Count > 0 ? rows[_index] : null;
        if (Selected is not null && !IsNetworkMode)
        {
            Selected.IsSelectedNode = true;
        }

        OnPropertyChanged(nameof(Position));
    }

    /// <summary>Заполнить ярлык построенным деревом, его плоским списком и сетью.</summary>
    internal void Fill(List<ObjectHistoryNode> roots, List<ObjectHistoryNode> rows,
        List<ObjectHistoryNode>? netRows = null)
    {
        Roots.Clear();
        Rows.Clear();
        NetRows.Clear();

        foreach (var r in roots)
        {
            Roots.Add(r);
        }

        foreach (var row in rows)
        {
            Rows.Add(row);
        }

        foreach (var row in netRows ?? new List<ObjectHistoryNode>())
        {
            NetRows.Add(row);
        }

        // Текущая строка — первая (корень) в том виде, что показан.
        _index = 0;
        Selected = Current.Count > 0 ? Current[0] : null;

        if (roots.Count > 0)
        {
            roots[0].IsSelectedNode = true;
        }

        OnPropertyChanged(nameof(Position));
    }

    [RelayCommand]
    private void First() => MoveTo(0);

    [RelayCommand]
    private void Prev() => MoveTo(_index - 1);

    [RelayCommand]
    private void Next() => MoveTo(_index + 1);

    [RelayCommand]
    private void Last() => MoveTo(Rows.Count - 1);

    private void MoveTo(int index)
    {
        var rows = Current;
        if (rows.Count == 0)
        {
            return;
        }

        _index = Math.Clamp(index, 0, rows.Count - 1);
        Selected = rows[_index];
        OnPropertyChanged(nameof(Position));
    }
}

/// <summary>
/// Встроенное окно «История объекта». Ярлык «Предки» — из чего объект собран, ярлык
/// «Потомки» — во что он превратился. Три режима просмотра (таблица, форма, дерево)
/// и строка пути под заголовком — как в «Комплектности».
///
/// Данные читаются из базы: связи берутся из фаз операций (см.
/// <see cref="IReferenceRepository.GetComposition"/>).
/// </summary>
public sealed partial class TraceHistoryViewModel : ObservableObject, IReturnableWindow
{
    private readonly IReferenceRepository _repo;
    private readonly IAppState _appState;
    private readonly IDialogService _dialog;
    private readonly IShellHost _shell;

    private int _objectId;
    private string _objectName;

    /// <summary>
    /// Пройденный путь: объекты, через которые переходили кнопкой «Перейти». Первое
    /// звено — тот объект, с которого историю открыли.
    /// </summary>
    private readonly List<(int Id, string Name)> _trail = new();

    /// <remarks>
    /// <paramref name="appState"/> самому окну не нужен — он нужен «Детализации операции»,
    /// которую отсюда открывает кнопка «Показать операцию».
    /// </remarks>
    public TraceHistoryViewModel(IReferenceRepository repo, IAppState appState, IDialogService dialog,
        IShellHost shell, int objectId, string objectName, Func<int, bool, ObjectHistoryItem?> source, bool upward = false)
    {
        _source = source;
        _activeTab = upward ? 1 : 0;
        _repo = repo;
        _appState = appState;
        _dialog = dialog;
        _shell = shell;
        _objectId = objectId;
        _objectName = objectName;

        Ancestors = new TraceHistorySideViewModel(this, forward: false);
        Descendants = new TraceHistorySideViewModel(this, forward: true);

        _trail.Add((objectId, objectName));
    }

    public IShellHost Shell => _shell;

    /// <summary>Заголовок пересчитывается при переходе к другому объекту.</summary>
    /// <summary>Источник сети – обход «Трассировки» по её настройкам; второй параметр – вверх.</summary>
    private readonly Func<int, bool, ObjectHistoryItem?> _source;

    /// <summary>
    /// НАПРАВЛЕНИЕ ОБХОДА ОТЧЁТА – ОТКРЫТЫЙ ЯРЛЫК («Вверх» – «Потомки», «Вниз» – «Предки»). ОБА ЯРЛЫКА ДОСТУПНЫ (решение пользователя,
    /// 17.10.2026; прежде встречный был притушен): встречный ярлык – тот же обход по тем же правилам в другую сторону.
    /// </summary>
    public bool AncestorsEnabled => true;

    public bool DescendantsEnabled => true;

    public string HeaderText => (HeaderOf is { } header && !string.IsNullOrWhiteSpace(_objectName)
        ? header(_objectName)
        : "4. " + (string.IsNullOrWhiteSpace(_objectName)
            ? AL.Services.Lang.F("Трассировка № {0}", _objectId)
            : AL.Services.Lang.F("Трассировка: {0}", _objectName)))
        // ВЕТВЬ ОБРЕЗАНА ГЛУБИНОЙ — не то же, что «предков больше нет». Прежде отличить было
        // нечем, и обрезанный объект выглядел возникшим сам по себе. Глубина задаётся в
        // «Настройка → Параметры системы».
        + (_truncated ? " " + AL.Services.Lang.T("(показано не полностью)") : string.Empty);

    /// <summary>Где-то в показанных деревьях ветвь обрезана глубиной.</summary>
    private bool _truncated;

    // ОДНОЙ СТРОКОЙ, А НЕ ТРЕМЯ СЛАГАЕМЫМИ: перевод ищется по надписи целиком, и склеенная
    // из кусков фраза не нашлась бы в словаре ни одним из них.
    public string Hint =>
        "«Предки» – из чего объект собран, «Потомки» – во что он превратился. "
        + "Связь на том же уровне – тот же объект до изменения. "
        + "Кнопка «Сделать текущим» делает выбранный объект текущим и перестраивает деревья.";

    /// <summary>Ярлык «Предки»: корень — выбранный объект, ниже то, из чего он собран.</summary>
    public TraceHistorySideViewModel Ancestors { get; }

    /// <summary>Ярлык «Потомки»: корень — он же, ниже то, во что он превратился.</summary>
    public TraceHistorySideViewModel Descendants { get; }

    /// <summary>Открытый ярлык: 0 — «Предки», 1 — «Потомки».</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ActiveSide))]
    private int _activeTab;

    /// <summary>Ярлык, к которому относятся навигация и кнопка «Перейти».</summary>
    public TraceHistorySideViewModel ActiveSide => ActiveTab == 1 ? Descendants : Ancestors;

    /// <summary>
    /// ДОСТУПНА ЛИ КНОПКА «СДЕЛАТЬ ТЕКУЩИМ»: строка выбрана И это НЕ тот объект, чья история
    /// открыта. Прежде кнопка была яркой всегда и на текущем объекте отвечала сообщением «Этот
    /// объект уже текущий» – о запрете человек узнавал только нажав. Сообщение оставлено: тот же
    /// переход делают Enter на строке и двойной щелчок, а они кнопки не спрашивают.
    ///
    /// Пересчитывается вместе со строкой пути (см. UpdatePath): её перестраивает каждая смена
    /// выбранной строки, ярлыка и самого текущего объекта – ровно то, от чего зависит и эта
    /// кнопка.
    /// </summary>
    public bool CanMakeCurrent => ActiveSide.Selected is { } node && node.Id != _objectId;

    /// <summary>Строка пути под заголовком — как в «Комплектности».</summary>
    public ObservableCollection<PathItem> PathItems { get; } = new();

    // ===== Режим просмотра =====

    /// <summary>
    /// Режим просмотра: 0 — таблица, 1 — форма, 2 — дерево, 3 — сеть. Кнопка переключает их
    /// по кругу, а какой сейчас — видно по её значку. Сейчас это окно открывается только как сеть;
    /// режим самого отчёта запоминает владелец.
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsTableMode))]
    [NotifyPropertyChangedFor(nameof(IsFormMode))]
    [NotifyPropertyChangedFor(nameof(IsTreeMode))]
    [NotifyPropertyChangedFor(nameof(IsNetworkMode))]
    [NotifyPropertyChangedFor(nameof(ShowsTreeHeader))]
    [NotifyPropertyChangedFor(nameof(HierarchyHeader))]
    [NotifyPropertyChangedFor(nameof(ActiveSide))]
    [NotifyPropertyChangedFor(nameof(ModeText))]
    // ⚠️ ТОЛЬКО «СЕТЬ» (решение пользователя, 29.09.2026): таблица, форма и дерево скрыты вместе с
    // переключателем режимов, код оставлен.
    private int _viewMode = 3;

    public bool IsTableMode => ViewMode == 0;

    public bool IsFormMode => ViewMode == 1;

    public bool IsTreeMode => ViewMode == 2;

    /// <summary>Вид «Сеть»: те же ярлыки, объекты по одному разу, связи дорожками (см. ObjectNetwork).</summary>
    public bool IsNetworkMode => ViewMode == 3;

    /// <summary>Своя шапка столбцов нужна дереву и сети: у таблицы и формы шапка своя.</summary>
    public bool ShowsTreeHeader => IsTreeMode || IsNetworkMode;

    /// <summary>Заголовок столбца связей: «Иерархия объекта» у дерева, «Сеть объекта» у сети.</summary>
    public string HierarchyHeader => IsNetworkMode ? "Сеть объекта" : "Иерархия объекта";

    /// <summary>Подсказка кнопки: какой режим показан сейчас.</summary>
    public string ModeText => ViewMode switch
    {
        1 => "Режим просмотра: форма",
        2 => "Режим просмотра: дерево",
        3 => "Режим просмотра: сеть",
        _ => "Режим просмотра: таблица"
    };

    partial void OnViewModeChanged(int value)
    {
        Ancestors.RaiseModeChanged();
        Descendants.RaiseModeChanged();

        // Строка пути и кнопка «Сделать текущим» смотрят на текущую строку ДЕЙСТВУЮЩЕГО вида:
        // у сети узлы свои.
        UpdatePath();
    }

    /// <summary>
    /// Все ветви развёрнуты — одна кнопка в двух положениях (см. «Вещественный состав»).
    /// </summary>
    [ObservableProperty]
    private bool _allExpanded = true;

    partial void OnAllExpandedChanged(bool value) => ForAllNodes(n => n.IsExpanded = value);

    private void ForAllNodes(Action<ObjectHistoryNode> what)
    {
        Walk(Ancestors.Roots, what);
        Walk(Descendants.Roots, what);

        static void Walk(IEnumerable<ObjectHistoryNode> nodes, Action<ObjectHistoryNode> what)
        {
            foreach (var node in nodes)
            {
                what(node);
                Walk(node.Children, what);
            }
        }
    }

    /// <summary>Следующий режим по кругу: таблица → форма → дерево → сеть.</summary>
    [RelayCommand]
    // С ЗАЖАТОЙ CTRL — В ОБРАТНУЮ СТОРОНУ (решение пользователя): режимов несколько, и до
    // предыдущего иначе шли по кругу.
    private void CycleMode() => ViewMode = (ViewMode + (System.Windows.Input.Keyboard.Modifiers.HasFlag(
        System.Windows.Input.ModifierKeys.Control) ? 4 - 1 : 1)) % 4;

    /// <summary>
    /// Прочитать историю. Возвращает false, если прочитать не удалось: вызывающий тогда не
    /// открывает окно, а «Перейти» откатывает заголовок и путь. Прежде отказ оставлял на
    /// экране ЧУЖОЕ дерево под новым заголовком — и следующий переход шёл уже от чужой строки.
    /// </summary>
    public bool Load()
    {
        // ВСТРЕЧНЫЙ ЯРЛЫК – ПРИ ПЕРВОМ ОТКРЫТИИ (ускорение, 21.10.2026): прежде оба обхода шли сразу, хотя встречный – справочный и
        // открывается редко; теперь сразу – только ярлык направления отчёта (открытый), встречный – когда на него перейдут.
        var forward = ActiveTab == 1;
        ObjectHistoryItem? found;
        try
        {
            found = Read(forward);
        }
        catch (OperationCanceledException)
        {
            _dialog.ShowMessage(Lang.T(EscapeCancel.Message));
            return false;
        }
        catch (Exception ex)
        {
            _dialog.ShowError($"Не удалось прочитать историю объекта. {ex.Message}");
            return false;
        }

        if (found is null)
        {
            _dialog.ShowMessage("Объект не найден.");
            return false;
        }

        _back = forward ? null : found;
        _forward = forward ? found : null;
        _otherPending = true;
        _objectName = found.Name;
        _truncated = false;
        FillSide(found, forward);
        (forward ? Ancestors : Descendants).Fill(new List<ObjectHistoryNode>(), new List<ObjectHistoryNode>());
        AfterSides();
        UpdatePath();
        return true;
    }

    /// <summary>Обход в одну сторону – памятью построения итога (<see cref="MemoStore"/>), иначе своей областью чтения.</summary>
    private ObjectHistoryItem? Read(bool forward)
    {
        using var memo = _repo.ReadMemo(MemoStore);
        return _source(_objectId, forward);
    }

    /// <summary>
    /// ПАМЯТЬ ЧТЕНИЯ ПОСТРОЕНИЯ ИТОГА (ускорение, 21.10.2026): сеть обходит те же узлы, что итог, и берёт прочитанное им – запросов почти нет.
    /// </summary>
    public AL.Data.ReadMemoStore? MemoStore { get; init; }

    private ObjectHistoryItem? _back;
    private ObjectHistoryItem? _forward;

    /// <summary>Встречный ярлык ещё не строился.</summary>
    private bool _otherPending;

    /// <summary>Открыли встречный ярлык – построить его.</summary>
    private void EnsureOtherSide()
    {
        var forward = ActiveTab == 1;
        if (!_otherPending || (forward ? _forward : _back) is not null)
        {
            return;
        }

        _otherPending = false;
        ObjectHistoryItem? other;
        try
        {
            using (ReportBuild.Scope())
            {
                other = Read(forward);
                ReportBuild.Check();
            }
        }
        catch (OperationCanceledException)
        {
            _otherPending = true;
            _dialog.ShowMessage(Lang.T(EscapeCancel.Message));
            return;
        }
        catch (Exception ex)
        {
            _dialog.ShowError($"Не удалось прочитать историю объекта. {ex.Message}");
            return;
        }

        if (other is null)
        {
            return;
        }

        if (forward)
        {
            _forward = other;
        }
        else
        {
            _back = other;
        }

        FillSide(other, forward);
        AfterSides();
    }

    /// <summary>Сеть ярлыка — из того же дерева, каждый объект один раз (см. ObjectNetwork).</summary>
    private void FillSide(ObjectHistoryItem item, bool forward)
    {
        var nodes = BuildTree(item, forward, out var rows);
        (forward ? Descendants : Ancestors).Fill(nodes, rows, ObjectNetwork.Build(item, forward));
    }

    /// <summary>Пометка обрыва глубиной и показ О, Д, П – по построенным ярлыкам.</summary>
    private void AfterSides()
    {
        var wasTruncated = _truncated;
        _truncated = (_back is not null && AnyItem(_back, i => i.Truncated))
            || (_forward is not null && AnyItem(_forward, i => i.Truncated));
        OnPropertyChanged(nameof(HeaderText));

        // О, Д, П – ПО ПРАВИЛУ СПИСКОВ (этап 6 «новых измерителей», 02.10.2026): показ включён
        // либо величина есть хотя бы у одного объекта истории (в обе стороны).
        var all = new List<Amounts>();
        if (_back is not null)
        {
            CollectAmounts(_back, all);
        }
        if (_forward is not null)
        {
            CollectAmounts(_forward, all);
        }

        Shown.Update(all);
        if (_selectedReportMeasures is { } reportMeasures)
        {
            var visibleMeasures = HideZeros
                ? reportMeasures.Where(m => all.Any(a => a[m] is decimal value ? value != 0m : ShowMissingMeasures)
                    || _back is not null && AnyItem(_back, i => i.ShowMissingMeasures && i.Amounts[m] is null)
                    || _forward is not null && AnyItem(_forward, i => i.ShowMissingMeasures && i.Amounts[m] is null)).ToArray()
                : reportMeasures.ToArray();
            if (_reportMeasures is null || !_reportMeasures.SequenceEqual(visibleMeasures))
            {
                _reportMeasures = visibleMeasures;
                OnPropertyChanged(nameof(ReportMeasures));
            }
        }

        Ancestors.SetMeasureShown(Shown.Has);
        Descendants.SetMeasureShown(Shown.Has);

        // ПРЕДЕЛ ГЛУБИНЫ (решение пользователя, 06.10.2026): обход дошёл до предела – сказать об этом
        // сообщением, а не только пометкой в заголовке.
        if (_truncated && !wasTruncated)
        {
            _dialog.ShowMessage(Lang.F("Сеть построена не полностью, так как выбран предел глубины ({0} уровней).", UserSettings.Depth));
        }
    }

    /// <summary>Показываемые измерители окна: столбцы О, Д, П таблицы, дерева и сети.</summary>
    public ShownMeasures Shown { get; } = new();

    /// <summary>ПОЛЯ ТРУДА СЕТИ – ПО НАСТРОЙКАМ ОТЧЁТА (решение пользователя, 17.10.2026): «Труд», Ов, Пв окна «Данные».</summary>
    public bool ShowWork { get; init; }

    public bool ShowSpent { get; init; }

    public bool ShowConsumed { get; init; }

    /// <summary>«ЧИСЛО» И «ЕД.» СЕТИ – ТОЛЬКО ЕСЛИ В ОКНЕ «ДАННЫЕ» ВЫБРАН ХОТЬ ОДИН ИЗМЕРИТЕЛЬ (замечание пользователя, 19.10.2026).</summary>
    public bool ShowNumber { get; init; } = true;

    /// <summary>
    /// ПЕРЕКЛЮЧАТЕЛЬ РЕЖИМА ИТОГА ВМЕСТО «НАЗАД» (решение пользователя, 19.10.2026): те же «Таблица/Форма/Сеть», что в окне итога; здесь
    /// стоит «Сеть». Выбор таблицы или формы закрывает сеть и ставит этот режим итогу (<see cref="SwitchMode"/>).
    /// </summary>
    public string ResultModes { get; init; } = "0,1,3";

    /// <summary>
    /// ИЗМЕРИТЕЛИ ОТЧЁТА (решение пользователя, 19.10.2026: «отчёты – не таблицы объектов, комбобоксов нет»): только выбранные в окне
    /// «Данные», каждый своим столбцом, сокращение и единица строкой ниже (<see cref="ReportUnits"/> – подпись единицы по сокращению
    /// столбца: «К», «М»…, «Ов», «Пв»). null – прежний вид («Число» и «Ед.»).
    /// </summary>
    private IReadOnlyList<Measure>? _reportMeasures;
    private IReadOnlyList<Measure>? _selectedReportMeasures;

    public IReadOnlyList<Measure>? ReportMeasures
    {
        get => _reportMeasures;
        init { _selectedReportMeasures = value; _reportMeasures = value; }
    }

    /// <summary>Прятать пустые столбцы измерителей в сетевом виде трассировки.</summary>
    public bool HideZeros { get; init; }

    /// <summary>Пустые измерители показываются вопросом, когда расчёт коэффициентов включён.</summary>
    public bool ShowMissingMeasures { get; init; } = true;

    public IReadOnlyDictionary<string, string>? ReportUnits { get; init; }

    /// <summary>Заголовок окна итога для объекта (решение пользователя, 19.10.2026: у сети – тот же, что у «Таблицы» и «Формы»).</summary>
    public Func<string, string>? HeaderOf { get; init; }

    /// <summary>Режим итога, выбранный в переключателе сети (0 – таблица, 1 – форма).</summary>
    public Action<int>? SwitchMode { get; init; }

    public int ResultMode
    {
        get => 3;
        set
        {
            if (value == 3)
            {
                return;
            }

            _shell.CloseModal(true);
            SwitchMode?.Invoke(value);
        }
    }

    /// <summary>Величины всех узлов дерева.</summary>
    public static void CollectAmounts(ObjectHistoryItem node, List<Amounts> into)
    {
        if (!node.IsUnknownRow)
        {
            into.Add(node.Amounts);
        }

        foreach (var child in node.Children)
        {
            CollectAmounts(child, into);
        }
    }

    /// <summary>
    /// ПОКАЗ «Рв» ПЕРЕКЛЮЧИЛИ, ПОКА ОКНО ОТКРЫТО. Столбец таблицы следит за настройкой
    /// привязкой, столбец дерева — шириной (её ставит окно), а строки формы собраны и
    /// запомнены: их и просим сложить заново. Из базы ничего не перечитываем — данные те же.
    /// </summary>
    public void RefreshWorkTimeRow()
    {
        Ancestors.RefreshWorkTimeRow();
        Descendants.RefreshWorkTimeRow();
    }

    /// <summary>Есть ли в дереве узел с заданным признаком.</summary>
    private static bool AnyItem(ObjectHistoryItem node, Func<ObjectHistoryItem, bool> what)
        => what(node) || node.Children.Any(c => AnyItem(c, what));

    /// <summary>
    /// Перестроить строку пути: сначала объекты, через которые переходили, затем
    /// хвост — где текущая строка находится внутри показанной иерархии. Хвост и
    /// делает путь живым: он меняется при каждой смене текущего объекта.
    /// </summary>
    private void UpdatePath()
    {
        if (_trail.Count > 0)
        {
            // Название читается вместе с историей, поэтому уточняется здесь.
            _trail[^1] = (_objectId, _objectName);
        }

        var chain = ObjectHistoryNode.ChainFromRoot(ActiveSide.Selected);

        PathItems.Clear();
        for (var i = 0; i < _trail.Count; i++)
        {
            var isLast = i == _trail.Count - 1 && chain.Count == 0;
            PathItems.Add(new PathItem(_trail[i].Name, i, isLast));
        }

        for (var i = 0; i < chain.Count; i++)
        {
            PathItems.Add(new PathItem(chain[i].Name, -1, i == chain.Count - 1, chain[i]));
        }

        OnPropertyChanged(nameof(CanMakeCurrent));
        OnPropertyChanged(nameof(HasSelectedNode));
        OnPropertyChanged(nameof(SelectedIsMoney));
    }

    /// <summary>Узел выбран – значкам «Посмотреть цену/извещение» есть что смотреть.</summary>
    public bool HasSelectedNode => ActiveSide.Selected is not null;

    /// <summary>Выбранный узел – денежный объект: «Посмотреть валюту» доступна (у прочих валюты нет).</summary>
    public bool SelectedIsMoney => ActiveSide.Selected?.ObjectType == AL.Data.Measures.Sum.Code;

    /// <summary>Параметры программы для разметки («Посмотреть извещение» – только при обмене извещениями с «чужими»).</summary>
    public IAppState AppSettings => _appState;

    /// <summary>Текущая строка ярлыка сменилась — перестроить хвост пути.</summary>
    internal void OnSideSelectionChanged(TraceHistorySideViewModel side)
    {
        if (ReferenceEquals(side, ActiveSide))
        {
            UpdatePath();
        }
    }

    partial void OnActiveTabChanged(int value)
    {
        EnsureOtherSide();   // встречный ярлык – при первом открытии (21.10.2026)
        UpdatePath();
    }

    /// <summary>
    /// Щелчок по звену строки пути: звено-объект делает своим текущую строку,
    /// звено-переход возвращает к тому объекту, с которого шли дальше.
    /// </summary>
    public void GoToPath(PathItem? item)
    {
        if (item is null)
        {
            return;
        }

        if (item.Node is not null)
        {
            ActiveSide.SelectNode(item.Node);
            return;
        }

        GoToLevel(item.Level);
    }

    /// <summary>Перейти к звену пути (0 — объект, с которого историю открыли).</summary>
    public void GoToLevel(int level)
    {
        if (level < 0 || level >= _trail.Count || level == _trail.Count - 1)
        {
            return;
        }

        // ОТКАТ ПРИ НЕУДАЧЕ: не удалось прочитать — остаёмся там, где были. Прежде заголовок
        // и путь менялись до чтения, и после отказа на экране висело чужое дерево.
        var wasId = _objectId;
        var wasName = _objectName;
        var wasTrail = new List<(int Id, string Name)>(_trail);

        _trail.RemoveRange(level + 1, _trail.Count - level - 1);
        _objectId = _trail[level].Id;
        _objectName = _trail[level].Name;
        if (!Load())
        {
            _objectId = wasId;
            _objectName = wasName;
            _trail.Clear();
            _trail.AddRange(wasTrail);
            OnPropertyChanged(nameof(HeaderText));
            UpdatePath();
        }
    }

    /// <summary>Перейти к выбранному объекту: он становится текущим, деревья строятся заново.</summary>
    public bool GoTo(ObjectHistoryNode? node)
    {
        if (node is null)
        {
            _dialog.ShowMessage("Выберите объект.");
            return false;
        }

        if (node.Id == _objectId)
        {
            _dialog.ShowMessage("Этот объект уже текущий.");
            return false;
        }

        var wasId = _objectId;
        var wasName = _objectName;

        _trail.Add((node.Id, node.Name));
        _objectId = node.Id;
        _objectName = node.Name;

        // Не прочиталось — откатываемся целиком (см. GoToLevel).
        if (!Load())
        {
            _trail.RemoveAt(_trail.Count - 1);
            _objectId = wasId;
            _objectName = wasName;
            OnPropertyChanged(nameof(HeaderText));
            UpdatePath();
            return false;
        }

        return true;
    }

    /// <summary>
    /// Построить дерево из данных репозитория: узлы, уровни, сквозные линии и отметки
    /// смены субъекта. Используется и историей объекта, и вложенностью.
    /// Служебные (авто-) узлы показываются ВСЕГДА: настройка «Показывать служебные
    /// операции» относится только к таблицам. Скрывать их в дереве нельзя — при
    /// выброшенных узлах иерархия отображается неверно, а верно её не построить.
    /// </summary>
    public static List<ObjectHistoryNode> BuildTree(ObjectHistoryItem item, bool forward,
        out List<ObjectHistoryNode> rows)
    {
        var roots = new List<ObjectHistoryNode> { ToNode(item) };

        rows = new List<ObjectHistoryNode>();
        foreach (var r in roots)
        {
            Prepare(r, 0, forward);
            Flatten(r, rows);
        }

        AddGuides(rows);
        return roots;
    }

    /// <summary>Перевести данные репозитория в узлы дерева.</summary>
    private static ObjectHistoryNode ToNode(ObjectHistoryItem item)
    {
        var node = new ObjectHistoryNode(
            item.ObjectId, item.Name, item.EditDate, item.OperationNumber,
            item.Composite, item.Complex,
            // ЗНАЧОК «Пл» СЧИТАЕТСЯ ОДНИМ РАСЧЁТОМ НА ВСЮ СИСТЕМУ. Прежде здесь стояло
            // «плановый → 1», то есть всякий плановый объект — даже собственный замысел без
            // контрагента — рисовался значком ОБЯЗАТЕЛЬСТВА, а просрочка не показывалась
            // никогда: код 2 не выставлялся ни разу.
            ComplectRow.PlannedCode(item.Planned, item.Obligation, item.EditDate),
            item.Subject, item.IsChange,
            item.Quantity, item.Mass, item.Sum, item.IsAuto, item.Creation,
            item.Obligation, item.Departed, item.Truncated, item.WorkTime, item.Reserved, item.Negative)
        {
            IsUnknownRow = item.IsUnknownRow,
            Values = item.Amounts,
            IsFind = item.IsFind,
            Impossible = item.Impossible,
            ShowWork = item.ShowWork,
            ShowSpent = item.ShowSpent,
            ShowConsumed = item.ShowConsumed,
            ShowMissingMeasures = item.ShowMissingMeasures,
            Spent = item.Spent,
            Consumed = item.Consumed,
        };

        foreach (var child in item.Children)
        {
            node.Children.Add(ToNode(child));
        }

        return node;
    }

    /// <summary>Уровни, соседство и признак ярлыка.</summary>
    private static void Prepare(ObjectHistoryNode node, int depth, bool forward)
    {
        node.Depth = depth;
        node.IsForward = forward;

        for (var i = 0; i < node.Children.Count; i++)
        {
            var child = node.Children[i];
            child.IsLastChild = i == node.Children.Count - 1;
            child.Consumer = node;

            // Изменение — тот же объект, остаётся на уровне родителя.
            Prepare(child, child.IsChange ? depth : depth + 1, forward);
        }
    }

    private static void Flatten(ObjectHistoryNode node, List<ObjectHistoryNode> into)
    {
        into.Add(node);
        foreach (var child in node.Children)
        {
            Flatten(child, into);
        }
    }

    /// <summary>
    /// Сквозные вертикали: связь родителя с потомком может перекрываться строками,
    /// вклинившимися между ними, — по ним линию нужно провести насквозь.
    /// </summary>
    private static void AddGuides(List<ObjectHistoryNode> flat)
    {
        var rowOf = new Dictionary<ObjectHistoryNode, int>();
        for (var i = 0; i < flat.Count; i++)
        {
            rowOf[flat[i]] = i;
        }

        foreach (var node in flat)
        {
            if (!rowOf.TryGetValue(node, out var pi))
            {
                continue;
            }

            foreach (var child in node.Children)
            {
                if (!rowOf.TryGetValue(child, out var ci))
                {
                    continue;
                }

                // Изменение связывается по значку родителя, часть — по своему столбцу.
                var x = child.IsChange
                    ? child.Depth * ObjectHistoryNode.Step + ObjectHistoryNode.Step + ObjectHistoryNode.Half
                    : child.Depth * ObjectHistoryNode.Step + ObjectHistoryNode.Half;

                for (var r = pi + 1; r < ci; r++)
                {
                    // Промежуточная строка ТОГО ЖЕ уровня — это сосед по тому же стволу: она
                    // сама рисует свою вертикаль (LineUp+LineDown) на этом же x. Направляющая
                    // легла бы поверх, двумя прямоугольниками в разных контейнерах разметки на
                    // одном x, и ствол выглядел бы толще горизонталей. Пропускаем — линию уже
                    // рисует сама строка. Направляющая нужна лишь там, где строка ГЛУБЖE
                    // (проходит сквозь чужой подствол).
                    if (!child.IsChange && !flat[r].IsChange && flat[r].Depth == child.Depth)
                    {
                        continue;
                    }

                    flat[r].Guides.Add(new System.Windows.Thickness(x, 0, 0, 0));
                }
            }
        }
    }

    /// <summary>
    /// «Показать операцию»: детализация той операции, которой создан ВЫБРАННЫЙ узел
    /// открытого ярлыка (строка одна на все три режима — таблицу, форму и дерево).
    /// </summary>
    [RelayCommand]
    private void ShowOperation()
        => OperationDetailOpener.ShowForObject(_repo, _appState, _dialog, _shell,
            ActiveSide.Selected?.Id);

    /// <summary>
    /// «ПОСМОТРЕТЬ ОПЕРАЦИЮ» (решение пользователя, 06.10.2026): как в окнах объектов
    /// (CurrentObjectsViewModel.OpenOperation) – страница «Операции», операция-создатель
    /// выбранного узла выделена синим; годится и для выбывшего объекта.
    /// </summary>
    [RelayCommand]
    private void OpenOperation()
    {
        if (ActiveSide.Selected is not { } node)
        {
            _dialog.ShowMessage("Выберите объект.");
            return;
        }

        var main = System.Windows.Application.Current?.MainWindow?.DataContext as MainViewModel;
        var operations = main?.FindPage<CurrentOperationsViewModel>();
        if (main is null || operations is null)
        {
            _dialog.ShowMessage("Страница «Операции» не найдена.");
            return;
        }

        var source = main.SelectedContent;
        operations.ReturnToSource = source is null
            ? null
            : () =>
            {
                main.Navigate(source);
                source.IsSelected = true;
            };

        if (!operations.LocateByObject(node.Id)) return;
        main.Navigate(operations);
        operations.IsSelected = true;
    }

    /// <summary>
    /// «ПОСМОТРЕТЬ ЦЕНУ», «ПОСМОТРЕТЬ ВАЛЮТУ» (решение пользователя, 11.10.2026) – как в окнах объектов: «Цены и коэффициенты» на
    /// записи названия выбранного узла (и выбывшего); с Ctrl – сразу правка.
    /// </summary>
    [RelayCommand]
    private void OpenPrice()
    {
        if (ActiveSide.Selected is { } node)
        {
            (System.Windows.Application.Current?.MainWindow?.DataContext as MainViewModel)
                ?.OpenObjectPrice(node.Name, edit: System.Windows.Input.Keyboard.Modifiers.HasFlag(System.Windows.Input.ModifierKeys.Control));
        }
    }

    [RelayCommand]
    private void OpenCurrency()
    {
        if (ActiveSide.Selected is { } node)
        {
            (System.Windows.Application.Current?.MainWindow?.DataContext as MainViewModel)
                ?.OpenObjectCurrency(node.Name, edit: System.Windows.Input.Keyboard.Modifiers.HasFlag(System.Windows.Input.ModifierKeys.Control));
        }
    }

    /// <summary>«ПОСМОТРЕТЬ ДОКУМЕНТ» (11.10.2026): документ сделки, по которому записана операция-создатель выбранного узла.</summary>
    [RelayCommand]
    private void OpenDocument()
    {
        if (ActiveSide.Selected is not { } node)
        {
            _dialog.ShowMessage("Выберите объект.");
            return;
        }

        var operation = _repo.FindCreatingOperationOf(node.Id);
        var block = operation is { } op ? _repo.BlockOfOperation(op) : null;
        DealListViewModel.OpenBlock(_repo, _appState, _dialog, _shell, block);
    }

    [RelayCommand]
    private void Back() => _shell.CloseModal(true);

    /// <summary>
    /// «НАЗАД» ВНИЗУ – КАК В «ТАБЛИЦЕ» И «ФОРМЕ» ИТОГА (решение пользователя, 21.10.2026): сеть закрывается, и итог делает свой «Назад» (в окно
    /// настройки либо, если отчёт запущен из «1. Объекты», закрывается). Владелец получает запрос и продолжает возврат сразу после
    /// выхода из ShowModal сети, без промежуточного такта отрисовки итога.
    /// Без итога (ResultBack не задан) – просто закрыть сеть.
    /// </summary>
    public Action? ResultBack { get; init; }

    [RelayCommand]
    private void BackToPrevious()
    {
        _shell.CloseModal(true);
        ResultBack?.Invoke();
    }
}
