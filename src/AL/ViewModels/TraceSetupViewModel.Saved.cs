using System.Collections.ObjectModel;
using AL.Data;
using AL.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace AL.ViewModels;

/// <summary>
/// СОХРАНЁННЫЕ ОТЧЁТЫ «ТРАССИРОВКИ» (решение пользователя, 13.10.2026): пункт меню «4. Трассировка» – список отчётов пользователя
/// (как «Отчёты пользователя» «Остатков и оборотов», но без «Показать»: отчёту нужен объект); настройка открывается оттуда БЕЗ
/// ОБЪЕКТА – строить нечего, только сохранить. Сохранённый отчёт появляется в кнопке-списке «1. Объекты»; там он строится по
/// выбранному объекту сразу, без настройки (режим запуска: «Назад» с итога закрывает окно).
/// </summary>
public sealed partial class TraceSetupViewModel
{
    /// <summary>Объект указан – отчёт можно построить («Дальше» на второй странице).</summary>
    public bool HasRoot => RootId > 0;

    /// <summary>Отчёт запущен из «1. Объекты» – показан только итог.</summary>
    public bool RunMode { get; private set; }

    /// <summary>Название, под которым отчёт сохраняется (выбор из сохранённых – перезаписать).</summary>
    [ObservableProperty]
    private string _reportName = string.Empty;

    partial void OnReportNameChanged(string value) => OnPropertyChanged(nameof(HeaderText));

    /// <summary>
    /// ПОРЯДОК СТОЛБЦОВ ИТОГА – У СОХРАНЁННОГО ОТЧЁТА, как в «Остатках и оборотах» (решение пользователя, 19.10.2026): столбцы перетаскиваются,
    /// порядок запоминается по названию отчёта; без названия – обычный.
    /// </summary>
    public string? ColumnOrderKey => string.IsNullOrWhiteSpace(ReportName) ? null : "Трассировка · порядок · " + ReportName.Trim().ToUpperInvariant();

    /// <summary>Названия сохранённых отчётов – выпадающий список у поля названия.</summary>
    public ObservableCollection<string> SavedReportNames { get; } = new();

    /// <summary>
    /// Перечитать названия. Поле названия связано со списком двусторонне: опустевший на миг список стёр бы его (как в
    /// «Остатках и оборотах») – название запоминается до чистки и возвращается после.
    /// </summary>
    private void RefreshSavedReportNames()
    {
        var name = ReportName;
        SavedReportNames.Clear();
        foreach (var r in TraceReportStore.Loaded())
        {
            SavedReportNames.Add(r.Name);
        }

        if (!string.Equals(ReportName, name, StringComparison.Ordinal))
        {
            ReportName = name;
        }
    }

    [RelayCommand]
    private void SaveReport()
    {
        // Имя исходной записи могло измениться в списке, пока настройка оставалась открыта.
        if (_savedSetup is not null && string.Equals(ReportName, _loadedReportName, StringComparison.OrdinalIgnoreCase))
            ReportName = _savedSetup.Name;
        var name = TextNorm.Normalize(ReportName);
        if (name.Length == 0)
        {
            _dialog.ShowMessage(Lang.T("Введите название отчёта."));
            Page = FindPage;
            SaveNameFocusRequested?.Invoke();
            return;
        }

        // ОШИБКА ФОРМУЛЫ – ПРИ СОХРАНЕНИИ (решение пользователя, 18.10.2026; прежде – только при построении): отчёт не сохраняется.
        if (FormulaFailed())
        {
            return;
        }

        ReportName = name;
        _savedSetup = BuildSaved(name);
        // После проверки и пересохранения удалённые числовые поля больше не запрошены.
        CheckUserMeasures(_savedSetup.UserMeasures);
        _loadedReportName = name;
        _leaveSnapshot = LeaveSnapshot();
        if (!TraceReportStore.Save(_savedSetup))
        {
            _dialog.ShowMessage(Lang.T("Отчёт сохранён только до конца работы программы: файл настроек недоступен "
                                       + "(или не прочитался при запуске). Проверьте папку настроек."));
        }
        else
        {
            AL.Views.UiFlash.Ok();
        }

        RefreshSavedReportNames();
    }

    /// <summary>Сообщение пустой «Отчетной иерархии» (19.10.2026).</summary>
    public const string LevelsRequiredMessage = "Заполните «Отчетную иерархию»: отчет показывает выбранную в ней характеристику.";

    /// <summary>
    /// ПРОВЕРКА ОТЧЁТНОЙ ИЕРАРХИИ (19.10.2026) И ФОРМУЛ УСЛОВИЙ (18.10.2026) – общая сохранению и построению: ошибка – сообщение, окно «Что ищем», курсор в строку формулы.
    /// </summary>
    private bool FormulaFailed()
    {
        // «ОТЧЕТНАЯ ИЕРАРХИЯ» ОБЯЗАТЕЛЬНА (решение пользователя, 19.10.2026): отчёт показывает выбранную в ней характеристику, «Детализация» –
        // нижнюю по иерархии. Составной отчёт уровни берёт у входящих.
        if (!Quiet && !IsComposite && ReportRows.Any(r => !r.Levels.Any(l => Works(l, WorkingLevels))))
        {
            if (!Quiet)
            {
                Page = FindPage;
                ActivePane = 2;
                _dialog.ShowMessage(Lang.T(LevelsRequiredMessage));
            }

            return true;
        }

        foreach (var r in ReportRows)
        {
            foreach (var stop in new[] { false, true })
            {
                if (stop && (r.StopAfterTake ?? StopAfterTake))
                {
                    continue;
                }

                r.ParsedFormula(stop, out var formulaError, FormulaFields);
                if (formulaError is not null)
                {
                    if (!Quiet)
                    {
                        Page = FindPage;
                        SelectedReportRow = r;
                        ActivePane = stop ? 0 : 1;
                        _dialog.ShowMessage(Lang.T(stop ? "Формула условий останова: " : "Формула условий забора данных: ") + formulaError);
                        FormulaFocusRequested?.Invoke(stop);
                    }

                    return true;
                }
            }
        }

        return false;
    }

    /// <summary>Скрыт ли отчёт в «1. Объекты» – переносится при пересохранении из настройки (14.10.2026).</summary>
    private bool _hidden;

    public SavedTraceReport BuildSaved(string name) => new()
    {
        Name = name,
        Id = TraceReportStore.Find(name)?.Id,
        Rows = ReportRows.Select(r => new SavedTraceRow
        {
            Name = r.Name,
            Conditions = r.Conditions.Select(c => new SavedTraceCondition
            {
                Section = SectionName(c.Field.Section), Field = c.Field.Name, Values = c.Values.ToList(), Group = c.Group, Negated = c.Negated,
            }).ToList(),
            Levels = r.Levels.Select(l => new SavedTraceField { Section = SectionName(l.Section), Field = l.Name }).ToList(),
            Formula = r.FormulaOn ? r.Formula.Trim() : null,   // формула условий (18.10.2026); галочка снята – null
            StopFormula = r.StopFormulaOn ? r.StopFormula.Trim() : null,
            StopConditions = r.StopConditions.Select(c => new SavedTraceCondition
            {
                Section = SectionName(c.Field.Section), Field = c.Field.Name, Values = c.Values.ToList(), Group = c.Group, Negated = c.Negated,
            }).ToList(),
        }).ToList(),
        HeapMode = HeapMode,
        UseQuantity = UseQuantity,
        UseMass = UseMass,
        UseSum = UseSum,
        UseVolume = UseVolume,
        UseLength = UseLength,
        UseArea = UseArea,
        UserMeasures = CheckedUserMeasures(),
        UseCost = UseCost,
        UseCostWear = UseCostWear,
        ReportStandard = ReportStandard,
        UseLabor = UseLabor,
        UseSpent = UseSpent,
        UseConsumed = UseConsumed,
        UseNameCount = UseNameCount,
        CostMoment = CostMoment,
        ShareMode = ShareMode,
        UseFactors = UseFactors,
        FactorMode = FactorMode,
        ViewMode = ViewMode,
        ShowTotal = ShowTotal,
        HideZeros = HideZeros,
        HideEmptyBranches = HideEmptyBranches,
        StopAfterTake = StopAfterTake,
        DetailFields = DetailFields.Select(d => new SavedTraceField { Section = SectionName(d.Section), Field = d.Name }).ToList(),
        Direction = Direction,
        AllDirections = AllDirections,
        Tracked = Tracked,
        SpentMode = SpentMode,
        ConsumedMode = ConsumedMode,
        Hidden = _hidden,   // скрытость в «1. Объекты» настройкой не меняется (14.10.2026)
        UnitIds = UnitIds(),
    };

    private SavedTraceReport? _savedSetup;
    private string? _loadedReportName;
    private string? _leaveSnapshot;
    public event Action? SaveNameFocusRequested;
    private string LeaveSnapshot() => System.Text.Json.JsonSerializer.Serialize(BuildSaved(ReportName));
    public bool PromptSaveBeforeLeave()
    {
        if (_leaveSnapshot is null || LeaveSnapshot() == _leaveSnapshot) return true;
        if (_dialog.Confirm("Сохранить изменения?"))
        {
            SaveReport();
            return LeaveSnapshot() == _leaveSnapshot;
        }
        DiscardUnsavedChanges();
        return true;
    }

    /// <summary>Вернуть сохранённую настройку перед уходом по меню.</summary>
    public void DiscardUnsavedChanges()
    {
        if (_savedSetup is { } saved) LoadFrom(saved);
    }

    /// <summary>Заполнить окно сохранённым отчётом. Свойства, которых больше нет, пропускаются.</summary>
    public void LoadFrom(SavedTraceReport report)
    {
        _savedSetup = report;
        _loadedReportName = report.Name;
        if (report.Composite)
        {
            LoadComposite(report);
            _savedSetup = report; // LoadComposite загружает также настройки входящих отчётов
            _leaveSnapshot = LeaveSnapshot();
            return;
        }

        ReportName = report.Name;
        _hidden = report.Hidden;
        HeapMode = report.HeapMode;
        UseQuantity = report.UseQuantity;
        UseMass = report.UseMass;
        UseSum = report.UseSum;
        UseVolume = report.UseVolume;
        UseLength = report.UseLength;
        UseArea = report.UseArea;
        UseCost = report.UseCost;
        UseCostWear = report.UseCostWear;
        ReportStandard = report.ReportStandard ?? string.Empty;
        UseLabor = report.UseLabor;
        UseSpent = report.UseSpent;
        UseConsumed = report.UseConsumed;
        UseNameCount = report.UseNameCount;
        CostMoment = report.CostMoment;
        ShareMode = report.ShareMode;
        // ОДИН «МЕТОД ПОДСЧЕТА» (25.10.2026): куча – по доле узла; прежние отчёты с разными значениями приводятся к нему.
        HeapMode = report.ShareMode == 0 ? 1 : 0;
        if (!NameCountEnabled)
        {
            UseNameCount = false;   // «Брать долю» – «Число одноименных» снято (26.10.2026)
        }

        UseFactors = report.UseFactors;
        FactorMode = report.FactorMode;
        ViewMode = report.ViewMode == 3 ? 3 : 2;
        ShowTotal = report.ShowTotal;
        HideZeros = report.HideZeros;
        HideEmptyBranches = report.HideEmptyBranches;
        StopAfterTake = report.StopAfterTake;
        Expanded = false;   // признак «Форм»; сам отчёт при построении раскрывается целиком (21.10.2026, _expandAllOnce)
        DetailFields.Clear();
        foreach (var d in report.DetailFields ?? new())
        {
            DetailFields.Add(new TraceField(d.Field, false) { Section = SectionName(d.Section) });
        }

        Direction = report.Direction == 1 ? 1 : 0;
        AllDirections = report.AllDirections;
        ApplyUnitIds(report.UnitIds);
        CheckUserMeasures(report.UserMeasures);
        // «Отслеживать связи» – после галочек (26.10.2026): смена связи снимает галочки с того, что при ней притушено, – и у прежних отчётов.
        Tracked = report.Tracked is 1 or 2 or TraceRelations.Mode ? report.Tracked : 0;
        // Загрузка связи не является её ручной сменой: восстановить сохранённые галочки
        // времени, сброшенные OnTrackedChanged. Ограничения трудовых связей остаются в силе.
        if (!LaborMode)
        {
            UseSpent = report.UseSpent;
            UseConsumed = report.UseConsumed;
        }
        SpentMode = report.SpentMode == 1 ? 1 : 0;   // после «Отслеживать связи»: та задаёт умолчание
        ConsumedMode = report.ConsumedMode == 1 ? 1 : 0;

        var rows = (report.Rows ?? new()).Select(ToRow).ToList();
        if (rows.Count == 0)
        {
            rows.Add(new TraceReportRow("Строка 1"));
        }

        ReportRows.Clear();
        foreach (var row in rows)
        {
            ReportRows.Add(row);
        }

        SelectedReportRow = ReportRows[0];
        _leaveSnapshot = LeaveSnapshot();
    }

    // ===== СОСТАВНОЙ ОТЧЁТ (решения пользователя, 14.10.2026) =====

    /// <summary>Отчёт составной: строки – входящие отчёты, верхний уровень – показатели, вывод – всегда списком.</summary>
    public bool IsComposite { get; private set; }

    /// <summary>Входящие отчёты, которых нет (удалены) либо которые сами составные, – пропускаются с сообщением.</summary>
    private readonly List<string> _missingParts = new();

    /// <summary>
    /// Составной отчёт: своих настроек нет. Общие параметры – первого входящего отчёта; измерители – ВСЕ, заданные во входящих (как если
    /// бы были указаны в настройках), единицы – первого, где измеритель задан; у каждой строки – правила, условия и уровни своего отчёта
    /// (первой его строки), его «куча», «величина узла» и «направление обхода». Вывод – списком (уровнями), что бы ни стояло во входящих.
    /// </summary>
    private void LoadComposite(SavedTraceReport report)
    {
        var parts = (report.Parts ?? new List<SavedTracePart>())
            .Select(p => (Part: p, Sub: TraceReportStore.Find(p.Report)))
            .ToList();
        _missingParts.Clear();
        _missingParts.AddRange(parts.Where(x => x.Sub is null or { Composite: true }).Select(x => x.Part.Report));
        var found = parts.Where(x => x.Sub is { Composite: false }).Select(x => (x.Part, Sub: x.Sub!)).ToList();

        if (found.Count > 0)
        {
            LoadFrom(found[0].Sub);
        }

        IsComposite = true;
        OnPropertyChanged(nameof(NameCountEnabled));
        ReportName = report.Name;
        DetailFields.Clear();   // своих склеенных полей у составного нет – у каждой строки поля её отчёта (15.10.2026)
        _hidden = report.Hidden;

        foreach (var (_, sub) in found.Skip(1))
        {
            UseQuantity |= sub.UseQuantity;
            UseMass |= sub.UseMass;
            UseSum |= sub.UseSum;
            UseVolume |= sub.UseVolume;
            UseLength |= sub.UseLength;
            UseArea |= sub.UseArea;
            UseLabor |= sub.UseLabor;
            UseSpent |= sub.UseSpent;
            UseConsumed |= sub.UseConsumed;
            UseNameCount |= sub.UseNameCount && sub.ShareMode == 1;   // только «Брать целиком» (26.10.2026)
            if (!UseCost && sub.UseCost)
            {
                UseCost = true;
                UseCostWear = sub.UseCostWear;
                ReportStandard = sub.ReportStandard ?? string.Empty;
                CostMoment = sub.CostMoment;
            }
        }

        // ЕДИНИЦЫ: у измерителя одна единица во всех входящих – она; разные – ТЕКУЩАЯ из «Единиц измерения» (решение пользователя,
        // 14.10.2026; ключа нет – SelectById ставит текущую).
        var units = found
            .SelectMany(x => x.Sub.UnitIds ?? new Dictionary<string, int>())
            .GroupBy(kv => kv.Key)
            .Where(g => g.Select(kv => kv.Value).Distinct().Count() == 1)
            .ToDictionary(g => g.Key, g => g.First().Value);
        ApplyUnitIds(units);
        CheckUserMeasures(found.SelectMany(x => x.Sub.UserMeasures ?? new List<AL.Services.SavedUserMeasure>()).ToList());

        ReportRows.Clear();
        foreach (var (part, sub) in found)
        {
            var row = ToRow(sub.Rows?.FirstOrDefault() ?? new SavedTraceRow());
            row.Name = string.IsNullOrWhiteSpace(part.Indicator) ? sub.Name : part.Indicator.Trim();
            row.HeapUnit = sub.ShareMode == 0;   // один «Метод подсчета» (25.10.2026): куча – по доле узла
            row.Shares = sub.ShareMode == 0;
            row.Upward = sub.Direction == 1;
            row.AllDirections = sub.AllDirections;
            row.Labor = sub.Tracked is 1 or 2;
            row.ByRelations = sub.Tracked == TraceRelations.Mode;
            row.LaborToTools = sub.Tracked == 2;
            row.DetailFields = (sub.DetailFields ?? new()).Select(d => new TraceField(d.Field, false) { Section = SectionName(d.Section) }).ToList();
            row.StopAfterTake = sub.StopAfterTake;
            ReportRows.Add(row);
        }

        if (ReportRows.Count == 0)
        {
            ReportRows.Add(new TraceReportRow("Строка 1"));
        }

        SelectedReportRow = ReportRows[0];
        ViewMode = 2;   // только списком (решение пользователя, 14.10.2026)
        Direction = 0;
        AllDirections = false;
        // «Итого», нули, развёрнутый вид – как в первом входящем отчёте (решение пользователя, 14.10.2026: «Итого» не убирать – не
        // нужно, юзер снимет в настройках).
    }

    private TraceReportRow ToRow(SavedTraceRow saved)
    {
        var row = new TraceReportRow(saved.Name ?? string.Empty);
        // ПРАВИЛА ОБХОДА СОХРАНЁННОГО ОТЧЁТА НЕ ЧИТАЮТСЯ (решение пользователя, 18.10.2026): окна правил нет, а скрытых настроек не бывает –
        // все операции «Пройти», останов – условиями останова.

        foreach (var c in saved.Conditions ?? new())
        {
            row.Conditions.Add(new TraceCondition(new TraceField(c.Field, false) { Section = SectionName(c.Section) }, c.Values ?? new()) { Group = c.Group, Negated = c.Negated });
        }

        foreach (var c in saved.StopConditions ?? new())
        {
            row.StopConditions.Add(new TraceCondition(new TraceField(c.Field, false) { Section = SectionName(c.Section) }, c.Values ?? new()) { Group = c.Group, Negated = c.Negated });
        }

        foreach (var l in saved.Levels ?? new())
        {
            row.Levels.Add(new TraceField(l.Field, false) { Section = SectionName(l.Section) });
        }

        // ФОРМУЛЫ (18.10.2026) – после условий: при включённой формуле добавление условия дописало бы его в формулу.
        row.Formula = saved.Formula ?? string.Empty;
        row.FormulaOn = saved.Formula is not null;
        row.StopFormula = saved.StopFormula ?? string.Empty;
        row.StopFormulaOn = saved.StopFormula is not null;

        return row;
    }


    /// <summary>
    /// Построить сохранённый отчёт по объекту (кнопка-список «1. Объекты»): настройка не показывается – сразу итог (третья
    /// страница либо окно «Дерева»/«Сети»).
    /// </summary>
    /// <returns>true – итог пуст («Ничего не найдено.», 19.10.2026), окно итога не открывалось.</returns>
    public bool RunSaved()
    {
        RunMode = true;
        Show();
        if (Page == ResultPage)
        {
            // ПОСЛЕДНИЙ РЕЖИМ «СЕТЬ» – ПОВЕРХ ПОКАЗАННОГО ИТОГА (19.10.2026). ShowModal ждёт закрытия окна, поэтому сеть – тактом позже, пока
            // итог на экране (ошибка пользователя, 21.10.2026): прежде вызов стоял ПОСЛЕ ShowModal и открывал сеть, когда итог уже закрыли, –
            // уход по меню из сети или «Детализации» снова открывал сеть (выход – лишь вторым щелчком, и долго: обход заново).
            System.Windows.Application.Current?.Dispatcher.BeginInvoke(new Action(() =>
            {
                if (ReferenceEquals(_shell.OverlayContent, this))
                {
                    OpenRememberedNet();
                }
            }), System.Windows.Threading.DispatcherPriority.Normal);   // до отрисовки итога: таблица не мелькает (22.10.2026)
            _shell.ShowModal(this, blocksMenu: false);
        }

        return NothingFound;
    }
}
