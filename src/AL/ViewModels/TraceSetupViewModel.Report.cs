using System.Collections.ObjectModel;
using System.Data;
using AL.Data;
using AL.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace AL.ViewModels;

/// <summary>
/// СТРОКА ОТЧЁТА «ТРАССИРОВКИ» (решения пользователя, 12.10.2026): отчёт – список строк, у каждой свой алгоритм сканирования
/// (правила обхода, условия, уровни, вид сбора); столбцы, «Итого» и вид вывода – общие. Простой отчёт – одна строка.
/// </summary>
public sealed partial class TraceReportRow : ObservableObject
{
    public TraceReportRow(string name)
    {
        _name = name;
        Conditions.CollectionChanged += (_, e) =>
        {
            AppendToFormula(e, FormulaOn, Conditions, f => Formula = f, Formula);
            Renumber();
            OnPropertyChanged(nameof(NoConditions));
        };
        StopConditions.CollectionChanged += (_, e) =>
        {
            AppendToFormula(e, StopFormulaOn, StopConditions, f => StopFormula = f, StopFormula);
            Renumber(StopConditions, StopFormulaOn);
        };
        // «Корень» = «Остановиться» – прочие строки притушены (17.10.2026).
        Rules.First(r => r.IsRoot).PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(TraceOpRule.Choice))
            {
                UpdateRuleStates(_upward);
            }
        };
        UpdateRuleStates(false);
    }

    [ObservableProperty]
    private string _name;

    /// <summary>а) Правила обхода – по типам связей.</summary>
    public ObservableCollection<TraceOpRule> Rules { get; } = new(TraceOpRule.All());

    /// <summary>б) Условия забора данных (17.10.2026; прежде «Условия, прекращающие поиск»).</summary>
    public ObservableCollection<TraceCondition> Conditions { get; } = new();

    /// <summary>Условия останова (17.10.2026).</summary>
    public ObservableCollection<TraceCondition> StopConditions { get; } = new();

    private bool _upward;

    /// <summary>
    /// ДОСТУПНОСТЬ СТРОК ПРАВИЛ (решения пользователя, 17.10.2026): концы ветви вниз («Добавить», «Получить от чужого», «Отменить») – только
    /// при обходе вниз, выбытие («Удалить», «Потребить», «Передать») – только вверх; «Корень» = «Остановиться» – прочие
    /// строки притушены.
    /// </summary>
    public void UpdateRuleStates(bool upward)
    {
        _upward = upward;
        var rootOnly = Rules.First(r => r.IsRoot).Choice == TraceOpRule.Stop;
        foreach (var r in Rules.Where(r => !r.IsRoot))
        {
            AL.Services.ReportBuild.Check();
            r.Editable = !rootOnly && r.Choices.Count > 1 && (r.Scope != 1 || !upward) && (r.Scope != 2 || upward);   // одно значение в списке – строка притушена (17.10.2026)
        }
    }

    /// <summary>г) Уровни внутри строки.</summary>
    public ObservableCollection<TraceField> Levels { get; } = new();

    public bool NoConditions => Conditions.Count == 0;

    /// <summary>Строка составного отчёта (14.10.2026) – свои «куча», «величина узла» и «направление обхода» входящего отчёта; null – общие.</summary>
    public bool? HeapUnit { get; set; }

    public bool? Shares { get; set; }

    public bool? Upward { get; set; }

    /// <summary>«По всем направлениям до выбранного объекта» строки составного отчёта (22.10.2026); null – общий выбор.</summary>
    public bool? AllDirections { get; set; }

    /// <summary>Строка составного отчёта – «Что прослеживаем» своего отчёта (true – труд; 16.10.2026); null – общий выбор.</summary>
    public bool? Labor { get; set; }

    /// <summary>Строка составного отчёта – вектор трудовой связи своего отчёта (true – «Предмет – орудие»; 18.10.2026).</summary>
    public bool? LaborToTools { get; set; }
    public bool? ByRelations { get; set; }

    /// <summary>
    /// Склеенные поля «Детализации» своего входящего отчёта (строка составного, решение пользователя, 15.10.2026); null – общие поля окна.
    /// Ниже верхнего уровня составного все находки строки – одной составляющей, и «Детализация» выводит её поля.
    /// </summary>
    public IReadOnlyList<TraceField>? DetailFields { get; set; }

    /// <summary>Строка составного – «Останавливать обход после забора данных» своего отчёта (18.10.2026); null – общий выбор окна.</summary>
    public bool? StopAfterTake { get; set; }

    /// <summary>
    /// ФОРМУЛА УСЛОВИЙ ЗАБОРА (решение пользователя, 18.10.2026; галочка внизу подокна): условия нумеруются, их сочетание вписывается строкой
    /// («(1 или 2) и не 3», AL.Data.TraceFormula); группы «и/или» тогда не действуют. Галочка снята – как прежде.
    /// </summary>
    [ObservableProperty]
    private bool _formulaOn;

    [ObservableProperty]
    private string _formula = string.Empty;

    /// <summary>Формула условий останова – так же.</summary>
    [ObservableProperty]
    private bool _stopFormulaOn;

    [ObservableProperty]
    private string _stopFormula = string.Empty;

    // Галочку поставили – формула нынешних групп (если пусто), номера видны.
    partial void OnFormulaOnChanged(bool value)
    {
        if (value && Formula.Trim().Length == 0)
        {
            Formula = AL.Data.TraceFormula.FromGroups(Conditions.Select(c => c.Group).ToList());
        }

        Renumber();
    }

    partial void OnStopFormulaOnChanged(bool value)
    {
        if (value && StopFormula.Trim().Length == 0)
        {
            StopFormula = AL.Data.TraceFormula.FromGroups(StopConditions.Select(c => c.Group).ToList());
        }

        Renumber(StopConditions, StopFormulaOn);
    }

    /// <summary>Новое условие при формуле – её номером «и» в конец; убранное – долой из формулы (иначе она сразу стала бы ошибочной).</summary>
    private static void AppendToFormula(System.Collections.Specialized.NotifyCollectionChangedEventArgs e, bool on,
        ObservableCollection<TraceCondition> list, Action<string> set, string formula)
    {
        if (!on)
        {
            return;
        }

        // УБРАННОЕ УСЛОВИЕ – ЕГО НОМЕР УХОДИТ ИЗ ФОРМУЛЫ, номера выше сдвигаются (замечание пользователя, 18.10.2026).
        if (e.Action == System.Collections.Specialized.NotifyCollectionChangedAction.Remove && e.OldItems is not null && e.OldStartingIndex >= 0)
        {
            for (var k = e.OldItems.Count - 1; k >= 0; k--)
            {
                AL.Services.ReportBuild.Check();
                formula = AL.Data.TraceFormula.RemoveNumber(formula, e.OldStartingIndex + k + 1);
            }

            set(formula);
            return;
        }

        if (e.Action != System.Collections.Specialized.NotifyCollectionChangedAction.Add || e.NewItems is null)
        {
            return;
        }

        foreach (var item in e.NewItems)
        {
            AL.Services.ReportBuild.Check();
            var n = list.IndexOf((TraceCondition)item) + 1;
            formula = formula.Trim().Length == 0 ? n.ToString(System.Globalization.CultureInfo.InvariantCulture) : formula.Trim() + " и " + n;
        }

        set(formula);
    }

    /// <summary>Разобранная формула (галочка снята – null); ошибка – текст.</summary>
    /// <paramref name="fields"/> – числовые поля дерева для сравнений («Цена» и пользовательские; 18.10.2026).
    public AL.Data.TraceFormula? ParsedFormula(bool stop, out string? error, IReadOnlyList<CharacteristicKey>? fields = null)
    {
        error = null;
        return (stop ? StopFormulaOn : FormulaOn)
            ? AL.Data.TraceFormula.Parse(stop ? StopFormula : Formula, (stop ? StopConditions : Conditions).Count, out error, fields)
            : null;
    }

    /// <summary>
    /// ГРУППЫ «ИЛИ» ПОДРЯД С 0 порядком в списке (13.10.2026): опустевшая группа исчезает; связка «и» – у не первого условия группы.
    /// </summary>
    private void Renumber() => Renumber(Conditions, FormulaOn);

    private static void Renumber(ObservableCollection<TraceCondition> conditions, bool numbered)
    {
        var map = new Dictionary<int, int>();
        var number = 0;
        foreach (var c in conditions)
        {
            AL.Services.ReportBuild.Check();
            c.Number = ++number;   // номер – для формулы (18.10.2026)
            c.ShowNumber = numbered;
            var first = !map.TryGetValue(c.Group, out var n);
            if (first)
            {
                n = map.Count;
                map[c.Group] = n;
            }

            c.Group = n;
            c.Connector = first ? string.Empty : "и";
        }
    }
}

public sealed partial class TraceSetupViewModel
{
    // ===== Строки отчёта =====

    public ObservableCollection<TraceReportRow> ReportRows { get; } = new();

    private TraceReportRow? _selectedReportRow;

    /// <summary>
    /// Выделенная строка отчёта: правила, условия и уровни окна – её. Пустой не бывает (список при очистке на миг снимает
    /// выделение – оно игнорируется).
    /// </summary>
    public TraceReportRow? SelectedReportRow
    {
        get => _selectedReportRow;
        set
        {
            if (value is null || ReferenceEquals(value, _selectedReportRow))
            {
                return;
            }

            if (_selectedReportRow is { } old)
            {
                old.Conditions.CollectionChanged -= OnRowConditionsChanged;
                old.StopConditions.CollectionChanged -= OnRowConditionsChanged;
                old.Levels.CollectionChanged -= OnOrderChanged;
                old.PropertyChanged -= OnRowPropertyChanged;
            }

            _selectedReportRow = value;
            value.Conditions.CollectionChanged += OnRowConditionsChanged;
            value.StopConditions.CollectionChanged += OnRowConditionsChanged;
            value.Levels.CollectionChanged += OnOrderChanged;
            value.PropertyChanged += OnRowPropertyChanged;
            OnPropertyChanged();
            OnPropertyChanged(nameof(Rules));
            OnPropertyChanged(nameof(StopConditions));
            OnPropertyChanged(nameof(StopConditionsView));
            OnPropertyChanged(nameof(NoStopConditions));
            value.UpdateRuleStates(Upward);
            OnPropertyChanged(nameof(Conditions));
            OnPropertyChanged(nameof(ConditionsView));
            OnPropertyChanged(nameof(Levels));
            OnPropertyChanged(nameof(PaneFormula));
            OnPropertyChanged(nameof(PaneHasLogic));
            OnPropertyChanged(nameof(NoConditions));
            RefreshOrderCommands();
        }
    }

    /// <summary>Галочка формулы подокна (18.10.2026): у списка – без групп и скобок, кнопки «или»/«не» – по ней.</summary>
    private void OnRowPropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(TraceReportRow.FormulaOn) or nameof(TraceReportRow.StopFormulaOn))
        {
            SyncGrouping();
            OnPropertyChanged(nameof(PaneFormula));
            OnPropertyChanged(nameof(PaneHasLogic));
        }
    }

    /// <summary>Группы «или» – только без формулы: при формуле список плоский, нумерованный.</summary>
    private void SyncGrouping()
    {
        Group(System.Windows.Data.CollectionViewSource.GetDefaultView(Conditions), !(SelectedReportRow?.FormulaOn ?? false));
        Group(System.Windows.Data.CollectionViewSource.GetDefaultView(StopConditions), !(SelectedReportRow?.StopFormulaOn ?? false));
    }

    private static void Group(System.ComponentModel.ICollectionView view, bool grouped)
    {
        if (!grouped)
        {
            view.GroupDescriptions.Clear();
            return;
        }

        if (view.GroupDescriptions.Count == 0)
        {
            view.GroupDescriptions.Add(new System.Windows.Data.PropertyGroupDescription(nameof(TraceCondition.Group)));
            if (view is System.ComponentModel.ICollectionViewLiveShaping live && live.CanChangeLiveGrouping && !live.LiveGroupingProperties.Contains(nameof(TraceCondition.Group)))
            {
                live.LiveGroupingProperties.Add(nameof(TraceCondition.Group));
                live.IsLiveGrouping = true;
            }
        }
    }

    private void OnRowConditionsChanged(object? sender, System.Collections.Specialized.NotifyCollectionChangedEventArgs e)
    {
        OnPropertyChanged(nameof(NoConditions));
        OnPropertyChanged(nameof(NoStopConditions));
    }

    /// <summary>
    /// Условия выделенной строки по группам «или» (13.10.2026): представление с группировкой по TraceCondition.Group, живое – смена
    /// номера группы перекладывает условие.
    /// </summary>
    public System.ComponentModel.ICollectionView ConditionsView
    {
        get
        {
            var view = System.Windows.Data.CollectionViewSource.GetDefaultView(Conditions);
            Group(view, !(SelectedReportRow?.FormulaOn ?? false));   // при формуле – без групп (18.10.2026)

            return view;
        }
    }

    /// <summary>Условия останова выделенной строки по группам «или» (17.10.2026).</summary>
    public System.ComponentModel.ICollectionView StopConditionsView
    {
        get
        {
            var view = System.Windows.Data.CollectionViewSource.GetDefaultView(StopConditions);
            Group(view, !(SelectedReportRow?.StopFormulaOn ?? false));

            return view;
        }
    }

    /// <summary>Строки отчёта – входом строителя (только действующие условия и уровни).</summary>
    private List<TraceRowInput> RowInputs()
        => ReportRows.Select(r => new TraceRowInput(
                r.Name,
                TraceOpRule.ToRules(r.Rules),
                // При формуле – все условия: её номера – номера списка (18.10.2026).
                r.Conditions.Where(c => r.FormulaOn || Works(c.Field, WorkingConditions)).Select(EngineCondition).ToList(),
                r.Levels.Where(l => Works(l, WorkingLevels)).GroupBy(LevelKeyOf).Select(g => g.First())
                    // Подпись уровня – имя поля без раздела («Название», а не «Объекты: Название»; решение пользователя, 14.10.2026).
                    .Select(l => (LevelKeyOf(l), l.Name)).ToList(),
                // Склеенные поля «Детализации» (15.10.2026) – тоже нужны узлам: их значения читаются вместе со значениями уровней.
                r.Levels.Concat(r.DetailFields ?? DetailFields).Select(KeyOf).OfType<CharacteristicKey>().Distinct().ToList(),
                r.HeapUnit, r.Shares, r.Upward, r.AllDirections, r.Labor, r.LaborToTools,   // строка составного отчёта – со своими параметрами (14.10.2026)
                (r.StopAfterTake ?? StopAfterTake) ? new List<AL.Data.TraceCondition>()   // останов – после забора (18.10.2026)
                    : r.StopConditions.Where(c => r.StopFormulaOn || Works(c.Field, WorkingConditions)).Select(EngineCondition).ToList(),
                r.StopAfterTake ?? StopAfterTake,
                r.ParsedFormula(stop: false, out _, FormulaFields),
                (r.StopAfterTake ?? StopAfterTake) ? null : r.ParsedFormula(stop: true, out _, FormulaFields),
                r.ByRelations ?? TrackedRelations))
            .ToList();

    /// <summary>Общие столбцы – по ярлыку «в) Данные».</summary>
    // СВЯЗИ «ОРУДИЕ – ПРЕДМЕТ» (17.10.2026): прежний столбец «Часы» (часы Пв корня, пересчёт по долям) снят – узлы те же, Ов и Пв – записанные
    // (общая величина либо прирост в операции).
    // Вещественные измерители, «Стоимость» и пользовательские при трудовых связях и «Брать долю» притушены и не считаются (25.10.2026).
    private TraceColumns Columns() => new(Shown(), UseCost && MaterialMeasuresEnabled, LaborShownInReport, CostNow, UnitRatios(),
            Residual: UseCost && MaterialMeasuresEnabled && UseCostWear,
            StandardPrice: UseCost && MaterialMeasuresEnabled ? StandardPriceFunc() : null,
            User: MaterialMeasuresEnabled ? UserColumns() : new List<(Measure M, decimal Ratio)>(),
            Spent: SpentShownInReport, Consumed: ConsumedShownInReport, SpentRatio: RatioOf(SpentUnit), ConsumedRatio: RatioOf(ConsumedUnit),
            SpentGain: SpentMode == 1, ConsumedGain: ConsumedMode == 1, Operands: OperandSettings(), Names: UseNameCount && NameCountEnabled,
            UseFactors: UseFactors && MaterialMeasuresEnabled, FactorsNow: FactorsNow);   // «Число одноименных» – только при «Брать целиком» (26.10.2026)

    // ===== Вывод уровнями – по вкладам (как третье окно «Остатков и оборотов») =====

    /// <summary>Вклад на экране: путь уровней (у отчёта из нескольких строк первый уровень – строка отчёта) и подписи уровней.</summary>
    private sealed record ShownItem(TraceItem Item, string[] Path, string[] Captions, bool NotFound);

    private List<ShownItem> _items = new();

    private TraceColumns _columns = new(Array.Empty<Measure>(), false, false, false);

    /// <summary>Группы на экране (по строке таблицы – её вклады).</summary>
    private List<(string[] Key, List<ShownItem> Items, bool NotFound)> _groups = new();

    /// <summary>
    /// РАСКРЫТЬ ВСЕ ВЕТВИ ПРИ ПОСТРОЕНИИ. Итог – ВСЕГДА ДЕРЕВО (решение пользователя, 15.10.2026, как в «Остатках и оборотах»): ветви
    /// раскрываются кружками; галочка «Развернуть отчетную иерархию (строки)» снята с экрана. Признак ставит пересчёт ссылок «Форм» (им
    /// нужны все строки); всякое построение и так раскрывает все ветви (21.10.2026).
    /// </summary>
    [ObservableProperty]
    private bool _expanded;

    partial void OnExpandedChanged(bool value)
    {
        if (value && IsResultPage && ShowsGroups)
        {
            AllExpanded = true;
        }
    }

    // ===== ДЕРЕВО СТРОК (решение пользователя, 15.10.2026; образец – «Остатки и обороты», общий столбец ReportTreeColumn) =====

    /// <summary>Ключи раскрытых ветвей (значения уровней через служебный разделитель); переживают пересборку.</summary>
    private readonly HashSet<string> _expandedNodes = new(StringComparer.Ordinal);

    private static string NodeKey(string[] key) => string.Join("\u001f", key);

    private string? KeyOfRow(DataRow row)
        => row["__row"] is int g && g >= 0 && g < _groups.Count && !_groups[g].NotFound ? NodeKey(_groups[g].Key) : null;

    private static int DepthOf(DataTable table, int k) => table.Rows[k]["__indent"] is int v ? v : 0;

    private static bool HasBranches(DataTable table, int k) => k + 1 < table.Rows.Count && DepthOf(table, k + 1) > DepthOf(table, k);

    /// <summary>Все ветви раскрыты (кнопка «Развернуть/свернуть все ветви»).</summary>
    public bool AllExpanded
    {
        get
        {
            if (ResultView?.Table is not { } table || !table.Columns.Contains("__toggle"))
            {
                return false;
            }

            var any = false;
            foreach (DataRow r in table.Rows)
            {
                AL.Services.ReportBuild.Check();
                if (r["__toggle"] is int tg && tg > 0)
                {
                    any = true;
                    if (tg == 1)
                    {
                        return false;
                    }
                }
            }

            return any;
        }
        set
        {
            if (ResultView?.Table is not { } table)
            {
                return;
            }

            if (!value)
            {
                _expandedNodes.Clear();
            }
            else
            {
                for (var k = 0; k < table.Rows.Count; k++)
                {
                    AL.Services.ReportBuild.Check();
                    if (HasBranches(table, k) && KeyOfRow(table.Rows[k]) is { } key)
                    {
                        _expandedNodes.Add(key);
                    }
                }
            }

            // Выбранная строка ушла в свёрнутую ветвь – выбранной становится её верхний предок.
            var keep = ResultSelected?.Row;
            if (!value && keep is not null && table.Rows.IndexOf(keep) is var at and >= 0)
            {
                while (at > 0 && DepthOf(table, at) > 0)
                {
                    AL.Services.ReportBuild.Check();
                    at--;
                }

                keep = table.Rows[at];
            }

            RefreshTree(keep);
        }
    }

    /// <summary>Кружок первого столбца, двойной щелчок, Enter: раскрыть либо свернуть ветвь строки.</summary>
    public void ToggleRow(DataRowView row)
    {
        var table = row.Row.Table;
        var k = table?.Rows.IndexOf(row.Row) ?? -1;
        if (table is null || k < 0 || !HasBranches(table, k) || KeyOfRow(row.Row) is not { } key)
        {
            return;
        }

        if (!_expandedNodes.Remove(key))
        {
            _expandedNodes.Add(key);
        }

        RefreshTree(row.Row);
    }

    private void RefreshTree(DataRow? select)
    {
        if (ResultView is not { } view)
        {
            return;
        }

        view.RowFilter = string.Empty;   // на время записи – иначе вид перестраивался бы на каждой строке
        ApplyTree(view.Table!);
        view.RowFilter = "[__hidden] = 0";
        if (select is not null)
        {
            foreach (DataRowView r in view)
            {
                AL.Services.ReportBuild.Check();
                if (ReferenceEquals(r.Row, select))
                {
                    ResultSelected = r;
                    break;
                }
            }
        }

        NotifyNavigation();
        OnPropertyChanged(nameof(AllExpanded));
    }

    /// <summary>Раскрыть все ветви при следующей разметке (новое построение отчёта).</summary>
    private bool _expandAllOnce;

    /// <summary>Разметить дерево: ступень, кружок (0 – ветвей нет, 1 – свёрнуто, 2 – раскрыто), строка под свёрнутым предком спрятана.</summary>
    private void ApplyTree(DataTable table)
    {
        if (Expanded || _expandAllOnce)
        {
            _expandAllOnce = false;
            for (var k = 0; k < table.Rows.Count; k++)
            {
                AL.Services.ReportBuild.Check();
                if (HasBranches(table, k) && KeyOfRow(table.Rows[k]) is { } key)
                {
                    _expandedNodes.Add(key);
                }
            }
        }

        var collapsedAt = int.MaxValue;   // ступень ближайшего свёрнутого предка
        for (var k = 0; k < table.Rows.Count; k++)
        {
            AL.Services.ReportBuild.Check();
            var dr = table.Rows[k];
            var depth = DepthOf(table, k);
            var hidden = depth > collapsedAt;
            if (!hidden)
            {
                collapsedAt = int.MaxValue;
            }

            var toggle = 0;
            if (HasBranches(table, k) && KeyOfRow(dr) is { } key)
            {
                var open = _expandedNodes.Contains(key);
                toggle = open ? 2 : 1;
                if (!hidden && !open)
                {
                    collapsedAt = depth;
                }
            }

            SetIfDiffers(dr, "__depth", depth);
            SetIfDiffers(dr, "__toggle", toggle);
            SetIfDiffers(dr, "__hidden", hidden ? 1 : 0);
        }
    }

    private static void SetIfDiffers(DataRow row, string column, int value)
    {
        if (row[column] is not int old || old != value)
        {
            row[column] = value;
        }
    }

    /// <summary>
    /// ПУТЬ – СТРОКОЙ СОСТОЯНИЯ СВЕРХУ, как в «Остатках и оборотах» (решение пользователя, 14.10.2026): «Всё» / «Поле = значение»…;
    /// щелчок по звену выделяет предка (<see cref="GoToLevel"/>).
    /// </summary>
    public System.Collections.ObjectModel.ObservableCollection<ReportPathItem> Path { get; } = new();

    /// <summary>Щелчок по звену пути – выделить предка выбранной строки (0 – «Всё»).</summary>
    public void GoToLevel(int level) => SelectAncestor(level);

    /// <summary>
    /// ПУТЬ В ДЕРЕВЕ – ПО ВЫБРАННОЙ СТРОКЕ (замечание пользователя, 20.10.2026: прежде путь строился только провалом, а в дереве провала нет –
    /// стояло одно «Всё»): «Всё» / «Уровень = значение» предков / сама строка. Щелчок по звену выделяет этого предка (<see cref="SelectAncestor"/>).
    /// </summary>
    private void RebuildTreePath(DataRowView? row)
    {
        var group = row is not null && row.Row.Table.Columns.Contains("__row") && row["__row"] is int g && g >= 0 && g < _groups.Count
            ? _groups[g] : default;
        var key = group.Key ?? Array.Empty<string>();
        var captions = group.Items?.FirstOrDefault(x => !x.NotFound)?.Captions ?? Array.Empty<string>();
        Path.Clear();
        Path.Add(new ReportPathItem(Lang.T("Всё"), string.Empty, 0, IsChar: false, IsLast: key.Length == 0));
        for (var k = 0; k < key.Length; k++)
        {
            AL.Services.ReportBuild.Check();
            Path.Add(new ReportPathItem(k < captions.Length ? captions[k] : "Уровень " + (k + 1), NotSet(key[k]), k + 1,
                IsChar: true, IsLast: k == key.Length - 1));
        }
    }

    /// <summary>Выделить предка выбранной строки на ступени <paramref name="level"/> (0 – «Всё»: первая строка).</summary>
    private void SelectAncestor(int level)
    {
        if (ResultView is not { } view || view.Count == 0)
        {
            return;
        }

        var key = ResultSelected is { } r && r.Row.Table.Columns.Contains("__row") && r["__row"] is int g && g >= 0 && g < _groups.Count
            ? _groups[g].Key : Array.Empty<string>();
        if (level >= key.Length && level > 0)
        {
            return;   // звено самой строки – уже выделена
        }

        var prefix = key.Take(level).ToArray();
        foreach (DataRowView v in view)
        {
            AL.Services.ReportBuild.Check();
            if (v["__row"] is int i && i >= 0 && i < _groups.Count && (level == 0 || _groups[i].Key.SequenceEqual(prefix)))
            {
                ResultSelected = v;
                return;
            }
        }
    }

    // ===== Навигация по строкам (стандартная панель «Остатков и оборотов») =====

    private int NavIndex => ResultSelected is { } r && ResultView is { } v ? IndexOfRow(v, r) : -1;

    private int NavCount => ResultView?.Count ?? 0;

    private static int IndexOfRow(DataView view, DataRowView row)
    {
        for (var i = 0; i < view.Count; i++)
        {
            AL.Services.ReportBuild.Check();
            if (ReferenceEquals(view[i].Row, row.Row))
            {
                return i;
            }
        }

        return -1;
    }

    public string PositionText => NavCount == 0 ? "0 / 0" : $"{NavIndex + 1} / {NavCount}";

    public bool CanMovePrev => NavIndex > 0;

    public bool CanMoveNext => NavCount > 0 && NavIndex < NavCount - 1;

    private void MoveTo(int index)
    {
        if (ResultView is { } v && index >= 0 && index < v.Count)
        {
            ResultSelected = v[index];
        }
    }

    [RelayCommand]
    private void MoveFirst() => MoveTo(0);

    [RelayCommand]
    private void MovePrev() => MoveTo(NavIndex - 1);

    [RelayCommand]
    private void MoveNext() => MoveTo(NavIndex + 1);

    [RelayCommand]
    private void MoveLast() => MoveTo(NavCount - 1);

    private void NotifyNavigation()
    {
        OnPropertyChanged(nameof(PositionText));
        OnPropertyChanged(nameof(CanMovePrev));
        OnPropertyChanged(nameof(CanMoveNext));
    }

    // ДЕРЕВО (15.10.2026): провала нет – двойной щелчок и Enter раскрывают ветвь.
    [RelayCommand]
    public void Down()
    {
        if (ResultSelected is { } selected)
        {
            ToggleRow(selected);
        }
    }

    /// <summary>Построить отчёт строителем и показать уровнями.</summary>
    private void BuildReport()
    {
        var rows = RowInputs();
        _columns = Columns();
        var built = TraceReportBuilder.Build(_repo, RootIds, HeapUnit,
            0, ShareBySource, SeveralProportional,   // без ограничения глубины
            rows, _columns, UserSettings.Current.MainCurrency, NotFoundShow, ReportBuild.IsCancellationRequested, Upward, LaborMode,
            _appState.CurrentSubjectId, _systemMessages, LaborToTools, AllDirections, Moment);   // текущий субъект – всегда остановка (17.10.2026)
        var multi = rows.Count > 1 || IsComposite;   // составной – верхний уровень показателей и при одной строке (14.10.2026)
        _items = built.Select(b =>
        {
            var row = rows[b.RowIndex];
            var captions = row.Levels.Select(l => l.Caption).ToArray();
            var notFound = b.Node?.NotFound is not null;
            var path = notFound ? new[] { TraceRow.NotFoundText } : b.Path;   // одной строкой, без причины (14.10.2026)
            return multi
                ? new ShownItem(b, new[] { b.RowName }.Concat(path).ToArray(), new[] { IsComposite ? "Показатель" : "Строка отчёта" }.Concat(captions).ToArray(), notFound)
                : new ShownItem(b, path, captions, notFound);
        }).ToList();

        // Порядок строк отчёта – порядок списка (решение пользователя, 12.10.2026): у вклада номер строки.
        _items = _items.OrderBy(i => i.Item.RowIndex).ToList();
        // ОТЧЁТ ОТКРЫВАЕТСЯ РАСКРЫТЫМ (решение пользователя, 21.10.2026; образец – «Остатки и обороты», TreeAllExpanded): при каждом
        // построении все ветви раскрыты, дальше пользователь сворачивает сам.
        _expandedNodes.Clear();
        _expandAllOnce = true;
        RebuildGroups();
    }

    private void RebuildGroups()
    {
        const int depth = 0;
        var current = _items;
        // Строки на экране: подпись, ступень (отступ) и группа. РАЗВЁРНУТЫЙ ВИД – КАК В «ОСТАТКАХ И ОБОРОТАХ» (решение пользователя,
        // 13.10.2026; прежде – уровень на столбец): один первый столбец, уровни – строками с отступом, у каждой ветви – свои итоги.
        var groups = new List<(string[] Key, List<ShownItem> Items, bool NotFound)>();
        var lines = new List<(string Text, int Indent, int Group)>();
        var deeper = current.Where(i => i.Path.Length > depth && !(i.NotFound && depth > 0)).ToList();

        void Level(List<ShownItem> items, int level, string[] prefix, bool hidden)
        {
            // Значения уровня – порядком первого появления; ветви без находки – в конце. «Без находки» – только сама строка
            // «[Определить невозможно]» (последний элемент пути): у составного над ней – показатель, и он – общая ветвь с находками
            // (ошибка пользователя, 26.10.2026: показатель выходил второй строкой без чисел).
            foreach (var g in items.Where(i => i.Path.Length > level)
                         .GroupBy(i => (Value: i.Path[level], NotFound: i.NotFound && level == i.Path.Length - 1))
                         .OrderBy(g => g.Key.NotFound))
            {
                AL.Services.ReportBuild.Check();
                var key = prefix.Append(g.Key.Value).ToArray();
                groups.Add((key, g.ToList(), g.Key.NotFound));
                // «НЕ ПОКАЗЫВАТЬ ВЕТВИ С ПУСТЫМ ЗНАЧЕНИЕМ» (решение пользователя, 18.10.2026; как в «Остатках и оборотах»): ветвь «[Пусто]»
                // прячется вместе со всем, что ниже; итоги выше («Итого») прежние – прячется только показ.
                var hide = hidden || HideEmptyBranches && !g.Key.NotFound && string.IsNullOrWhiteSpace(g.Key.Value);
                if (!hide)
                {
                    lines.Add((g.Key.Value, level - depth, groups.Count - 1));
                }

                if (!g.Key.NotFound)   // дерево – всегда все ступени, свёрнутые прячет отбор вида
                {
                    Level(g.ToList(), level + 1, key, hide);
                }
            }
        }

        Level(deeper, depth, Array.Empty<string>(), false);

        // Вклады без уровней (строка отчёта без уровней): одной строкой «всё».
        if (depth == 0 && current.Any(i => i.Path.Length == 0))
        {
            groups.Add((new[] { "всё" }, current.Where(i => i.Path.Length == 0).ToList(), false));
            lines.Add(("всё", 0, groups.Count - 1));
        }

        // «НЕ ПОКАЗЫВАТЬ СТРОКИ И СТОЛБЦЫ С НУЛЕВЫМИ ЗНАЧЕНИЯМИ» (решение пользователя, 18.10.2026; прежде «Не показывать нули» – только
        // строки): строка, где все измерители пусты (ноль либо нет значения), и столбец измерителя, пустой во всех показанных строках, – не
        // показываются. Подпись строки («Название» и прочие уровни) к измерителям не относится.
        var lineValues = lines.Select(l => _columns.Captions.Select(c => Total(groups[l.Group].Items, c)).ToList()).ToList();
        var shownLines = Enumerable.Range(0, lines.Count)
            .Where(n => !(HideZeros && !groups[lines[n].Group].NotFound && lineValues[n].All(v => v.Text.Length == 0))).ToList();
        var shownColumns = Enumerable.Range(0, _columns.Captions.Count)
            .Where(c => !HideZeros || shownLines.Any(n => lineValues[n][c].Text.Length > 0)).ToList();

        var captions = current.FirstOrDefault(i => i.Path.Length > depth && !i.NotFound)?.Captions ?? Array.Empty<string>();
        var table = new DataTable();
        var first = depth < captions.Length ? captions[depth] : "Уровень " + (depth + 1);
        table.Columns.Add(first);
        foreach (var c in shownColumns)
        {
            AL.Services.ReportBuild.Check();
            var caption = _columns.Captions[c];
            table.Columns.Add(caption == first ? caption + " " : caption);
        }

        table.Columns.Add("__row", typeof(int));
        // РОДСТВО СТРОК – подсветка, как в «Остатках и оборотах» (решение пользователя, 13.10.2026): ступень строки и её родство
        // с выделенной (0 – нет, 1 – родитель, 2 – прямой потомок; ApplyLineage).
        table.Columns.Add("__indent", typeof(int));
        table.Columns.Add("__relation", typeof(int));
        // ИТОГИ – ЖИРНЫМ (решение пользователя, 14.10.2026): 1 у строки «Итого» (TraceGridLook).
        table.Columns.Add("__total", typeof(int));
        // ДЕРЕВО (15.10.2026): ступень, кружок, спрятана свёрнутым предком – ReportTreeColumn и ApplyTree.
        table.Columns.Add("__depth", typeof(int));
        table.Columns.Add("__toggle", typeof(int));
        table.Columns.Add("__hidden", typeof(int));
        // Шапка «Остатки» / поле / единица – как в «Остатках и оборотах» (14.10.2026).
        table.ExtendedProperties[TraceColumnHead.TableKey] = ColumnHeads(_columns);
        foreach (var n in shownLines)
        {
            AL.Services.ReportBuild.Check();
            var (text, indent, i) = lines[n];
            var values = shownColumns.Select(c => lineValues[n][c]).ToList();

            // Пустое значение уровня – «[Пусто]» (прежде «(н/з)»), как в «Остатках и оборотах» (решения пользователя, 13 и 18.10.2026); ключ группы (для
            // провала) – прежний, пустой. Ступень – четыре пробела, как у отчёта «Остатки и обороты».
            var label = new string(' ', indent * 4) + NotSet(text);
            table.Rows.Add(new object[] { label }.Concat(values.Select(v => (object)v.Text)).Append(i).Append(indent).Append(0).Append(0).ToArray());
        }

        if (ShowTotal && groups.Count > 0)
        {
            var found = groups.Where(g => !g.NotFound && g.Key.Length == 1).SelectMany(g => g.Items).ToList();
            table.Rows.Add(new object[] { "Итого" }
                .Concat(shownColumns.Select(c => (object)Total(found, _columns.Captions[c]).Text)).Append(-1).Append(0).Append(0).Append(1).ToArray());
        }

        _groups = groups;
        ApplyTree(table);
        table.DefaultView.RowFilter = "[__hidden] = 0";
        ResultView = table.DefaultView;
        OnPropertyChanged(nameof(AllExpanded));
        DetailView = null;

        // Путь – строкой состояния сверху (как в «Остатках и оборотах»): «Всё» / «Поле = значение» предков выбранной строки.
        RebuildTreePath(ResultSelected);
        NotifyNavigation();
        ShowDetailCommand.NotifyCanExecuteChanged();   // верхний уровень составного – «Детализация» притушена (14.10.2026)
    }

    /// <summary>
    /// ПОДСВЕТКА РОДСТВА (решение пользователя, 13.10.2026; образец – «Остатки и обороты», ApplyLineageHighlight): непосредственный
    /// родитель выделенной строки – бледно-зелёный, её прямые потомки – бледно-розовые; родство – по ступеням строк. Действует в
    /// развёрнутом виде (в обычном все строки одной ступени – родства нет).
    /// </summary>
    private void ApplyLineage(DataRowView? current)
    {
        if (ResultView?.Table is not { } table || !table.Columns.Contains("__relation"))
        {
            return;
        }

        foreach (DataRow dr in table.Rows)
        {
            AL.Services.ReportBuild.Check();
            if (dr["__relation"] is int rel && rel != 0)
            {
                dr["__relation"] = 0;
            }
        }

        var i = current is null ? -1 : table.Rows.IndexOf(current.Row);
        if (i < 0)
        {
            return;
        }

        int Indent(int k) => table.Rows[k]["__indent"] is int v ? v : 0;
        var depth = Indent(i);
        for (var j = i + 1; j < table.Rows.Count && Indent(j) > depth; j++)
        {
            AL.Services.ReportBuild.Check();
            if (Indent(j) == depth + 1)
            {
                table.Rows[j]["__relation"] = 2;
            }
        }

        for (var k = i - 1; k >= 0; k--)
        {
            AL.Services.ReportBuild.Check();
            if (Indent(k) < depth)
            {
                if (Indent(k) == depth - 1)
                {
                    table.Rows[k]["__relation"] = 1;
                }

                break;
            }
        }
    }

    /// <summary>Пустое значение уровня на экране – «[Пусто]» (как в «Остатках и оборотах»).</summary>
    private static string NotSet(string value) => string.IsNullOrWhiteSpace(value) ? AL.Services.Lang.T("[Пусто]") : value;

    /// <summary>Сумма известных вкладов с «?» при неизвестных; только неизвестные – «?»; неприменимые не участвуют.</summary>
    private static (decimal? Value, string Text) Total(IEnumerable<ShownItem> items, string column)
    {
        // «ЧИСЛО ОБЪЕКТОВ» (21.10.2026) – различные названия вкладов строки, как в «Остатках и оборотах»: одно название – один объект.
        if (column == TraceColumns.NamesColumn)
        {
            var named = items.Where(it => it.Item.Values.ContainsKey(column) && it.Item.Node is not null).ToList();
            if (named.Count == 0)
            {
                return (null, string.Empty);
            }

            decimal count = named.Select(it => it.Item.Node!.Name.Trim()).Distinct(StringComparer.CurrentCultureIgnoreCase).Count();
            return (count, Text(count, column));
        }

        decimal sum = 0m;
        var any = false;
        var unknown = false;
        var known = false;
        foreach (var it in items)
        {
            AL.Services.ReportBuild.Check();
            if (!it.Item.Values.TryGetValue(column, out var v))
            {
                continue;
            }

            any = true;
            if (v is not decimal d)
            {
                unknown = true;
                continue;
            }

            sum += d;
            known = true;
        }

        if (unknown) return (null, known ? PartialTotalText(sum, column) : "?");
        return any ? (sum, Text(sum, column)) : (null, string.Empty);
    }

    private void FillDetail(DataRowView? row)
    {
        if (row is null || row["__row"] is not int i || i < 0 || i >= _groups.Count)
        {
            DetailView = null;
            return;
        }

        // Находки одной строки составного – склеенные поля её отчёта (15.10.2026).
        var rows = _groups[i].Items.Select(x => x.Item.RowIndex).Distinct().ToList();
        var glued = rows.Count == 1 && rows[0] >= 0 && rows[0] < ReportRows.Count ? ReportRows[rows[0]].DetailFields : null;
        // «ДЕТАЛИЗАЦИЯ» – ВСЕГДА ОБЪЕКТЫ, на которые разбивается строка нижнего уровня иерархии (решение пользователя, 19.10.2026).
        FillDetail(_groups[i].Items.Select(x => x.Item.Node!).ToList(), glued, _groups[i].Items.Select(x => x.Item.ValueIndex).ToList(),
            _groups[i].Items.Select(x => (IReadOnlyDictionary<string, decimal?>)x.Item.Values).ToList());
    }
}
