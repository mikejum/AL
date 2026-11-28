using System.Collections.ObjectModel;
using System.Text.Json;
using System.Windows;
using System.Windows.Media;
using AL.Data;
using AL.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace AL.ViewModels;

/// <summary>
/// Элемент на листе формы: текстовый блок (этап 1) либо живая ссылка на отчёт (этап 3: ячейка – текстом, строка и столбец –
/// таблицей); положение, размер, оформление; текст правится прямо на листе, у ссылки текст – из отчёта.
/// </summary>
public sealed partial class FormElementViewModel : ObservableObject
{
    private readonly FormElement _link;

    public FormElementViewModel(FormElement source)
    {
        _link = source.Copy();
        _x = source.X;
        _y = source.Y;
        _width = source.Width;
        _height = source.Height;
        _text = source.Text;
        _fontFamily = string.IsNullOrWhiteSpace(source.FontFamily) ? FormSheet.DefaultFont : source.FontFamily;
        _fontSize = source.FontSize > 0 ? source.FontSize : 14;
        _bold = source.Bold;
        _italic = source.Italic;
        _underline = source.Underline;
        _align = source.Align is "Center" or "Right" ? source.Align : "Left";
        _color = string.IsNullOrWhiteSpace(source.Color) ? "#000000" : source.Color;
        _columnWidths = source.ColumnWidths is null ? null : new List<double>(source.ColumnWidths);
        _chartType = source.ChartType is >= 0 and <= 3 ? source.ChartType : 0;
    }

    /// <summary>Наименьший размер блока – чтобы его можно было взять мышью.</summary>
    public const double MinSize = 16;

    [ObservableProperty] private double _x;
    [ObservableProperty] private double _y;
    [ObservableProperty] private double _width;
    [ObservableProperty] private double _height;
    [ObservableProperty] private string _text;

    [ObservableProperty] private string _fontFamily;
    [ObservableProperty] private double _fontSize;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Weight))]
    private bool _bold;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Style))]
    private bool _italic;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Decorations))]
    private bool _underline;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Alignment))]
    private string _align;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Brush))]
    private string _color;

    [ObservableProperty] private bool _isSelected;

    /// <summary>Текст правится (двойной щелчок по блоку): вместо надписи – поле ввода. У ссылки правки нет.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowsText))]
    private bool _isEditing;

    partial void OnIsEditingChanged(bool value)
    {
        if (value && IsLink)
        {
            IsEditing = false;
        }
    }

    /// <summary>Надпись видна: не в правке и не таблица ссылки.</summary>
    public bool ShowsText => !IsEditing && !IsTable && !IsChart;

    public FontWeight Weight => Bold ? FontWeights.Bold : FontWeights.Normal;

    public FontStyle Style => Italic ? FontStyles.Italic : FontStyles.Normal;

    public TextDecorationCollection? Decorations => Underline ? TextDecorations.Underline : null;

    public TextAlignment Alignment => Align switch { "Center" => TextAlignment.Center, "Right" => TextAlignment.Right, _ => TextAlignment.Left };

    public Brush Brush
    {
        get
        {
            try
            {
                return (Brush)new BrushConverter().ConvertFromString(Color)!;
            }
            catch
            {
                return Brushes.Black;
            }
        }
    }

    /// <summary>Сдвинуть, не выходя за лист.</summary>
    public void MoveTo(double x, double y)
    {
        X = Math.Round(Math.Clamp(x, 0, Math.Max(0, FormSheet.Width - Width)));
        Y = Math.Round(Math.Clamp(y, 0, Math.Max(0, FormSheet.Height - Height)));
    }

    /// <summary>Растянуть (правый нижний угол), не меньше наименьшего и не за лист.</summary>
    public void ResizeTo(double width, double height)
    {
        Width = Math.Round(Math.Clamp(width, MinSize, FormSheet.Width - X));
        Height = Math.Round(Math.Clamp(height, MinSize, FormSheet.Height - Y));
    }

    /// <summary>Ссылка на отчёт (этап 3).</summary>
    public bool IsLink => _link.IsLink;

    /// <summary>Ссылка показывается таблицей (строки, столбцы, блок); ячейка – текстом.</summary>
    public bool IsTable => _link.Kind is FormElement.RowKind or FormElement.ColumnKind or FormElement.BlockKind;

    /// <summary>Доли ширин столбцов таблицы ссылки (решение пользователя, 23.10.2026): тянутся мышью на листе; null – поровну.</summary>
    [ObservableProperty] private IReadOnlyList<double>? _columnWidths;

    /// <summary>Диаграмма (решение пользователя, 23.10.2026).</summary>
    public bool IsChart => _link.IsChart;

    /// <summary>Данные диаграммы – из последнего пересчёта; null – не строится (причина – <see cref="Problem"/>).</summary>
    [ObservableProperty] private ChartData? _chart;

    /// <summary>Вид диаграммы (0 – круговая, 1 – кольцевая, 2 – столбчатая, 3 – горизонтальная); смена – перерисовка.</summary>
    [ObservableProperty] private int _chartType;

    partial void OnChartTypeChanged(int value)
    {
        if (_links is not null)
        {
            Refresh(_links);
        }
    }

    /// <summary>Пересчёт последнего раза: смена вида диаграммы берёт отчёт из него, не строит заново.</summary>
    private FormLinks? _links;

    /// <summary>Таблица ссылки – из последнего пересчёта (шапка ярусами, объединённые клетки).</summary>
    [ObservableProperty] private LinkGrid _grid = new();

    /// <summary>Беда пересчёта (строка или столбец пропали) – null, если всё нашлось.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Tip))]
    [NotifyPropertyChangedFor(nameof(HasProblem))]
    private string? _problem;

    public bool HasProblem => Problem is not null;

    /// <summary>Подсказка блока: у ссылки – откуда значения (и беда).</summary>
    public string? Tip => !IsLink ? null : FormLinks.SourceOf(_link) + (Problem is null ? string.Empty : Environment.NewLine + Problem);

    /// <summary>Пересчитать ссылку (у текста – ничего).</summary>
    public void Refresh(FormLinks links)
    {
        if (!IsLink)
        {
            return;
        }

        _links = links;
        if (IsChart)
        {
            var (data, why) = links.ResolveChart(ToElement());
            Chart = data;
            Problem = why;
            return;
        }

        var (grid, problem) = links.Resolve(_link);
        Problem = problem;
        if (IsTable)
        {
            Grid = grid;
        }
        else
        {
            Text = grid.Rows > 0 ? grid.At(0, 0) : FormLinks.Missing;
        }
    }

    public FormElement ToElement() => new()
    {
        Kind = _link.Kind,
        ReportType = _link.ReportType,
        ObjectIds = _link.ObjectIds is null ? null : new List<int>(_link.ObjectIds),
        ObjectNames = _link.ObjectNames,
        ReportId = _link.ReportId,
        ReportName = _link.ReportName,
        Path = _link.Path is null ? null : new List<string>(_link.Path),
        Paths = _link.Paths?.Select(p => new List<string>(p)).ToList(),
        RowLabels = _link.RowLabels is null ? null : new List<string>(_link.RowLabels),
        ColumnKeys = _link.ColumnKeys is null ? null : new List<string>(_link.ColumnKeys),
        ColumnCaptions = _link.ColumnCaptions is null ? null : new List<string>(_link.ColumnCaptions),
        FormView = _link.FormView,
        RowLabel = _link.RowLabel,
        ColumnKey = _link.ColumnKey,
        ColumnCaption = _link.ColumnCaption,
        ColumnWidths = ColumnWidths is null ? null : new List<double>(ColumnWidths),
        ChartBranch = _link.ChartBranch,
        ChartType = ChartType,
        X = X,
        Y = Y,
        Width = Width,
        Height = Height,
        Text = Text,
        FontFamily = FontFamily,
        FontSize = FontSize,
        Bold = Bold,
        Italic = Italic,
        Underline = Underline,
        Align = Align,
        Color = Color
    };
}

/// <summary>
/// ЛИСТ ФОРМЫ (решения пользователя, 14.10.2026; этап 1): одностраничный лист A4, на нём текстовые блоки – добавить, перетащить,
/// растянуть, задать шрифт, размер, начертание, выравнивание, цвет, удалить; текст правится двойным щелчком. «Сохранить» пишет
/// форму в настройки; «Назад» с несохранёнными правками спрашивает, сохранить ли.
/// </summary>
public sealed partial class FormEditorViewModel : NavItemViewModel, IBackStep
{
    private readonly IDialogService _dialog;
    private readonly IShellHost _shell;
    private readonly SavedForm _form;
    private readonly Action? _saved;
    private readonly SavedReportsViewModel? _reports;
    private readonly IReferenceRepository? _repo;
    private readonly IAppState? _appState;
    private string _snapshot;

    /// <param name="reports">«Отчёты пользователя» «Остатков и оборотов» – строят отчёты для половины окна и для пересчёта ссылок
    /// (этап 3); null – ссылки не пересчитываются (тесты листа без базы).</param>
    /// <param name="repo">База и состояние программы – для «Трассировки» (этап 4); null – её отчётов в форме нет.</param>
    /// <param name="viewOnly">Режим просмотра (кнопка «Показать», решение пользователя, 15.10.2026): лист только смотрят – значения ссылок
    /// свежие, «Обновить ссылки» и «Сохранить в PDF»; «Настроить» переводит в правку.</param>
    public FormEditorViewModel(IDialogService dialog, IShellHost shell, SavedForm form, Action? saved = null,
        SavedReportsViewModel? reports = null, IReferenceRepository? repo = null, IAppState? appState = null, bool viewOnly = false)
    {
        _isEditMode = !viewOnly;
        _dialog = dialog;
        _shell = shell;
        _form = form;
        _saved = saved;
        _reports = reports;
        _repo = repo;
        _appState = appState;
        foreach (var e in form.Elements.Where(e => e.Kind == FormElement.TextKind || e.IsLink))
        {
            Elements.Add(new FormElementViewModel(e));
        }

        RefreshLinksCore();
        _snapshot = Snapshot();
    }

    /// <summary>Пересчёт ссылок – отчёты строятся заново (развёрнутыми, без сообщений), значения – по адресам.</summary>
    public FormLinks? Links { get; private set; }

    /// <summary>Пересчитать все ссылки листа (при открытии, значок «Обновить ссылки», перед выгрузкой).</summary>
    [RelayCommand]
    public void RefreshLinks()
    {
        try { RefreshLinksCore(); }
        catch (OperationCanceledException)
        {
            Links = null;
            _dialog.ShowMessage(Lang.T(EscapeCancel.Message));
        }
    }

    private void RefreshLinksCore()
    {
        if (_reports is null)
        {
            Links = null;
            return;
        }

        Links = NewLinks();
        if (Elements.All(e => !e.IsLink))
        {
            return;
        }

        using (ReportBuild.Scope())
        {
            foreach (var e in Elements)
            {
                ReportBuild.Check();
                e.Refresh(Links);
            }
            ReportBuild.Check();
        }
    }

    private FormLinks NewLinks()
        => new(r => _reports!.Build(r, new PaneShell(_shell), quiet: true, expand: true),
            CanShowTrace ? (r, ids, names) => BuildTrace(r, ids, names, quiet: true) : null);

    /// <summary>Отчёт «Трассировки» по объектам – уровнями, в форме; при пересчёте – развёрнутым и без сообщений. null – не строится.</summary>
    private TraceSetupViewModel? BuildTrace(SavedTraceReport report, IReadOnlyList<int> ids, string names, bool quiet,
        IShellHost? shell = null)
    {
        if (_repo is null || _appState is null || ids.Count == 0)
        {
            return null;
        }

        var vm = new TraceSetupViewModel(_repo, _appState, _dialog, shell ?? new PaneShell(_shell), ids[0], names, report, ids)
        {
            Quiet = quiet
        };
        if (quiet)
        {
            vm.Expanded = true;
        }

        return vm.RunEmbedded() ? vm : null;
    }

    // ================= ПОЛОВИНА ОКНА: ОТЧЁТ «ОСТАТКОВ И ОБОРОТОВ» (этап 3) =================

    /// <summary>Отчёты пользователя «Остатков и оборотов» – список значка «Отчёт» – порядком пользователя, как в их первом окне (решение пользователя, 23.10.2026; прежде по алфавиту).</summary>
    public IReadOnlyList<SavedReport> SavedReports
        => (UserSettings.Current.SavedReports ?? new List<SavedReport>())
            .Where(r => !string.IsNullOrWhiteSpace(r.Name)).ToList();

    public bool CanShowReports => _reports is not null;

    /// <summary>Отчёты «Трассировки» – вторая часть списка значка «Отчёт» (этап 4) – тоже порядком пользователя (23.10.2026).</summary>
    public IReadOnlyList<SavedTraceReport> SavedTraceReports
        => (UserSettings.Current.SavedTraceReports ?? new List<SavedTraceReport>())
            .Where(r => !string.IsNullOrWhiteSpace(r.Name)).ToList();

    public bool CanShowTrace => _reports is not null && _repo is not null && _appState is not null;

    public IShellHost Shell => _shell;

    /// <summary>Отчёт в половине окна – «Остатки и обороты» (BalanceReportViewModel) либо «Трассировка» (TraceSetupViewModel); null –
    /// лист во всё окно.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasReport))]
    private object? _reportPane;

    /// <summary>«Трассировка» половины окна и объекты, по которым она построена.</summary>
    public SavedTraceReport? PaneTrace { get; private set; }

    public IReadOnlyList<int> PaneObjectIds { get; private set; } = Array.Empty<int>();

    public string PaneObjectNames { get; private set; } = string.Empty;

    /// <summary>Сохранённый отчёт половины окна – из него берутся ссылки.</summary>
    public SavedReport? PaneReport { get; private set; }

    public bool HasReport => ReportPane is not null;

    /// <summary>Разделение: true – лист и отчёт рядом (вертикальная граница), false – отчёт под листом (горизонтальная).</summary>
    [ObservableProperty] private bool _splitSideBySide = true;

    [RelayCommand]
    private void ToggleSplit() => SplitSideBySide = !SplitSideBySide;

    /// <summary>Показать сохранённый отчёт в половине окна; его «Назад» убирает половину.</summary>
    public void ShowReport(SavedReport report)
    {
        if (_reports is null)
        {
            return;
        }

        var pane = new PaneShell(_shell);
        var vm = _reports.Build(report, pane);
        if (vm is null)
        {
            return;
        }

        pane.Closed += () =>
        {
            if (ReferenceEquals(ReportPane, vm))
            {
                CloseReport();
            }
        };
        PaneTrace = null;
        PaneReport = report;
        ReportPane = vm;
    }

    /// <summary>Показать «Трассировку» по объектам в половине окна (всегда уровнями); её «Назад» убирает половину.</summary>
    public void ShowTrace(SavedTraceReport report, IReadOnlyList<int> ids, string names)
    {
        var pane = new PaneShell(_shell);
        if (BuildTrace(report, ids, names, quiet: false, pane) is not { } vm)
        {
            return;
        }

        pane.Closed += () =>
        {
            if (ReferenceEquals(ReportPane, vm))
            {
                CloseReport();
            }
        };
        PaneReport = null;
        PaneTrace = report;
        PaneObjectIds = ids.ToList();
        PaneObjectNames = names;
        ReportPane = vm;
    }

    /// <summary>«Трассировка» из списка значка «Отчёт»: сперва объекты (окно выбора), затем отчёт в половину окна.</summary>
    public void PickTrace(SavedTraceReport report)
    {
        if (_repo is null || _appState is null)
        {
            return;
        }

        var picker = new FormObjectPickViewModel(_repo, _appState, _dialog, _shell, report.Name);
        if (_shell.ShowModal(picker, blocksMenu: false) == true && picker.Chosen.Count > 0)
        {
            ShowTrace(report, picker.Chosen.Select(o => o.Id).ToList(), FormObjectPickViewModel.NamesOf(picker.Chosen));
        }
    }

    [RelayCommand]
    private void CloseReport()
    {
        ReportPane = null;
        PaneReport = null;
        PaneTrace = null;
    }

    /// <summary>Ссылка на выделенное в отчёте половины окна (ячейка, блок, строки, столбцы; 15.10.2026). null – не на что.</summary>
    public FormElement? MakeLink(LinkPick pick)
        => ReportPane switch
        {
            BalanceReportViewModel shown when PaneReport is { } report
                => FormLinks.Create(report, shown, pick),
            TraceSetupViewModel trace when PaneTrace is { } traceReport
                => FormLinks.Create(traceReport, PaneObjectIds, PaneObjectNames, trace, pick),
            _ => null
        };

    /// <summary>
    /// Ссылка из отчёта половины окна (перетаскивание, вставка): на лист в точку (x, y) либо под последним блоком; сразу
    /// пересчитана и выделена. null – ссылку не на что сделать.
    /// </summary>
    public FormElementViewModel? AddLink(string kind, object? row, string? columnKey, double? x = null, double? y = null)
        => AddLink(LinkPick.Of(kind, row, columnKey), x, y);

    public FormElementViewModel? AddLink(LinkPick pick, double? x = null, double? y = null)
        => MakeLink(pick) is { } link ? Place(link, x, y) : null;

    // ================= ДИАГРАММЫ (решение пользователя, 23.10.2026) =================

    /// <summary>Виды диаграммы – список «Вид» выделенной диаграммы на панели листа.</summary>
    public IReadOnlyList<string> ChartTypes { get; } =
        new[] { Lang.T("Круговая"), Lang.T("Кольцевая"), Lang.T("Столбчатая"), Lang.T("Горизонтальная") };

    /// <summary>Выделена диаграмма – на панели листа её «Вид».</summary>
    public bool SelectedIsChart => Selected?.IsChart == true;

    /// <summary>Сообщение, когда диаграмму не из чего сделать.</summary>
    public static string NoChartMessage
        => Lang.T("Диаграмму не из чего сделать: покажите в половине окна отчёт с числовыми столбцами.");

    /// <summary>
    /// Диаграмма по отчёту половины окна: ветвь, столбец и вид – те, что выбраны у диаграммы рядом с отчётом (её показ включается, если
    /// был снят: видно, что ляжет на лист). null – отчёта нет либо в нём нет числовых столбцов.
    /// </summary>
    public FormElement? MakeChart()
    {
        ReportChartModel model;
        var element = new FormElement { Kind = FormElement.ChartKind, Width = 380, Height = 280, FontSize = 11 };
        switch (ReportPane)
        {
            case BalanceReportViewModel shown when PaneReport is { } report:
                shown.ChartShown = true;
                model = shown.Chart;
                element.ReportId = FormLinks.EnsureId(report);
                element.ReportName = report.Name;
                break;
            case TraceSetupViewModel trace when PaneTrace is { } traceReport:
                trace.ChartShown = true;
                model = trace.Chart;
                element.ReportType = FormElement.TraceReport;
                element.ReportId = FormLinks.EnsureId(traceReport);
                element.ReportName = traceReport.Name;
                element.ObjectIds = PaneObjectIds.ToList();
                element.ObjectNames = PaneObjectNames;
                break;
            default:
                return null;
        }

        if (model.Branch is not { } branch || model.Column is not { } column)
        {
            return null;
        }

        element.ChartBranch = branch.Path;
        element.ColumnKey = column.Key;
        element.ColumnCaption = column.Caption;
        element.ChartType = model.KindIndex;
        return element;
    }

    /// <summary>«Вставить диаграмму» (значок либо перетаскивание диаграммы отчёта на лист): в точку либо под последним блоком.</summary>
    public FormElementViewModel? AddChart(double? x = null, double? y = null)
        => MakeChart() is { } chart ? Place(chart, x, y) : null;

    private FormElementViewModel Place(FormElement source, double? x, double? y)
    {
        var element = new FormElementViewModel(source);
        var last = Elements.LastOrDefault();
        element.MoveTo(x ?? (last?.X ?? 60), y ?? (last is null ? 60 : last.Y + last.Height + 10));
        Elements.Add(element);
        Links ??= _reports is null ? null : NewLinks();
        if (Links is not null)
        {
            element.Refresh(Links);
        }

        Selected = element;
        return element;
    }

    // ================= КОПИРОВАНИЕ (этап 3) =================

    /// <summary>Скопированный элемент (блок листа либо ссылка из отчёта) – вставляется на любой лист.</summary>
    private static FormElement? _clipboard;

    /// <summary>Скопировать элемент во внутренний буфер форм.</summary>
    public static void CopyToClipboard(FormElement element) => _clipboard = element.Copy();

    /// <summary>Ctrl+C на листе – выделенный блок.</summary>
    public void CopySelected()
    {
        if (Selected is { } element)
        {
            CopyToClipboard(element.ToElement());
        }
    }

    /// <summary>Ctrl+C в отчёте половины окна – ссылка. false – ссылку не на что сделать.</summary>
    public bool CopyLink(string kind, object? row, string? columnKey) => CopyLink(LinkPick.Of(kind, row, columnKey));

    /// <summary>Ctrl+C в отчёте половины окна – ссылка на выделенное. false – не на что.</summary>
    public bool CopyLink(LinkPick pick)
    {
        if (MakeLink(pick) is not { } link)
        {
            return false;
        }

        CopyToClipboard(link);
        return true;
    }

    /// <summary>Ctrl+V – вставить скопированное: копия блока – чуть ниже и правее исходного, ссылка – под последним блоком.</summary>
    public FormElementViewModel? Paste()
    {
        if (_clipboard is not { } copy)
        {
            return null;
        }

        var element = copy.Copy();
        return element.X > 0 || element.Y > 0
            ? Place(element, element.X + 12, element.Y + 12)
            : Place(element, null, null);
    }

    public override string Title => "Формы";

    /// <summary>Просмотр – «2. Форма (…)», правка – «2. Настройка формы (…)»; у новой без имени – «(без имени)».</summary>
    public override string HeaderText
        => "2. " + (IsEditMode ? Lang.T("Настройка формы") : Lang.T("Форма"))
           + " (" + (string.IsNullOrWhiteSpace(_form.Name) ? Lang.T("без имени") : _form.Name) + ")";

    /// <summary>Правка листа (кнопка «Настроить»); иначе – просмотр (кнопка «Показать»).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsViewMode))]
    [NotifyPropertyChangedFor(nameof(HeaderText))]
    private bool _isEditMode;

    public bool IsViewMode => !IsEditMode;

    /// <summary>Строка состояния просмотра: источник значений блока под указателем.</summary>
    [ObservableProperty] private string _status = string.Empty;

    partial void OnIsEditModeChanged(bool value)
    {
        if (!value)
        {
            Selected = null;
            CloseReport();
        }
    }

    /// <summary>«Настроить» в просмотре – перейти к правке того же листа.</summary>
    [RelayCommand]
    private void Edit() => IsEditMode = true;

    public override string HelpTopic => "Формы";

    public IDialogService Dialogs => _dialog;

    public double SheetWidth => FormSheet.Width;

    public double SheetHeight => FormSheet.Height;

    public IReadOnlyList<string> Fonts => FormSheet.Fonts;

    public IReadOnlyList<double> Sizes => FormSheet.Sizes;

    public IReadOnlyList<FormColorChoice> Colors { get; } =
        FormSheet.Colors.Select(c => new FormColorChoice(c.Code, Lang.T(c.Name))).ToList();

    public ObservableCollection<FormElementViewModel> Elements { get; } = new();

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSelected))]
    [NotifyPropertyChangedFor(nameof(SelectedIsChart))]
    [NotifyCanExecuteChangedFor(nameof(DeleteCommand))]
    private FormElementViewModel? _selected;

    public bool HasSelected => Selected is not null;

    partial void OnSelectedChanged(FormElementViewModel? oldValue, FormElementViewModel? newValue)
    {
        if (oldValue is not null)
        {
            oldValue.IsSelected = false;
            oldValue.IsEditing = false;
        }

        if (newValue is not null)
        {
            newValue.IsSelected = true;
        }
    }

    /// <summary>Есть несохранённые правки.</summary>
    public bool IsDirty => Snapshot() != _snapshot;

    // Текст ссылки – из отчёта: его пересчёт правкой не считается.
    private string Snapshot() => JsonSerializer.Serialize(Elements.Select(e =>
    {
        var x = e.ToElement();
        if (x.IsLink)
        {
            x.Text = string.Empty;
        }

        return x;
    }).ToList());

    /// <summary>«Вставить текст»: новый блок – левее и выше предыдущего не уходит, каждый следующий чуть ниже; сразу в правке.</summary>
    public FormElementViewModel AddText()
    {
        var last = Elements.LastOrDefault();
        var element = new FormElementViewModel(new FormElement { Text = Lang.T("Текст") });
        element.MoveTo(last is null ? 60 : last.X, last is null ? 60 : last.Y + last.Height + 10);
        if (last is not null)
        {
            element.FontFamily = last.FontFamily;
            element.FontSize = last.FontSize;
            element.Color = last.Color;
        }

        Elements.Add(element);
        Selected = element;
        element.IsEditing = true;
        return element;
    }

    [RelayCommand(CanExecute = nameof(HasSelected))]
    private void Delete()
    {
        if (Selected is not { } element)
        {
            return;
        }

        var index = Elements.IndexOf(element);
        Elements.Remove(element);
        Selected = Elements.Count == 0 ? null : Elements[Math.Min(index, Elements.Count - 1)];
    }

    /// <summary>Выравнивание выделенного блока («Left», «Center», «Right»).</summary>
    [RelayCommand]
    private void SetAlign(string? align)
    {
        if (Selected is { } element && align is "Left" or "Center" or "Right")
        {
            element.Align = align;
        }
    }

    /// <summary>Цвет текста выделенного блока.</summary>
    [RelayCommand]
    private void SetColor(string? code)
    {
        if (Selected is { } element && !string.IsNullOrWhiteSpace(code))
        {
            element.Color = code;
        }
    }

    /// <summary>Кнопка «Сохранить»: удалось – зелёная вспышка кнопки, как у прочих «Сохранить» (решение пользователя, 15.10.2026).</summary>
    [RelayCommand]
    private void Store()
    {
        if (Save())
        {
            AL.Views.UiFlash.Ok();
        }
    }

    /// <summary>«Сохранить»: элементы – в форму, форма – в настройки.</summary>
    public bool Save()
    {
        foreach (var e in Elements)
        {
            e.IsEditing = false;
        }

        // ФОРМА БЕЗ ИМЕНИ («Настроить» с Ctrl, 15.10.2026): название спрашивается при первом сохранении – тем же окном, что «Добавить
        // форму» в списке (решение пользователя, 16.10.2026); «Назад» – не сохранять.
        if (string.IsNullOrWhiteSpace(_form.Name))
        {
            if (FormNameWindow.Ask(_shell, _dialog, HelpTopic) is not { } name)
            {
                return false;
            }

            _form.Name = name;
            OnPropertyChanged(nameof(HeaderText));
            OnPropertyChanged(nameof(FileName));
        }

        _form.Elements = Elements.Select(e => e.ToElement()).ToList();
        var ok = FormStore.Save(_form);
        _snapshot = Snapshot();
        if (!ok)
        {
            _dialog.ShowMessage(Lang.T("Форма сохранена только до конца работы программы: файл настроек недоступен."));
        }

        _saved?.Invoke();
        return ok;
    }

    /// <summary>Имя файла по умолчанию – название формы (у новой без имени – «Форма»).</summary>
    public string FileName => string.IsNullOrWhiteSpace(_form.Name) ? Lang.T("Форма") : _form.Name;

    /// <summary>
    /// «СОХРАНИТЬ В PDF» – СНИМОК ТОГО, ЧТО НА ЛИСТЕ СЕЙЧАС (решение пользователя, 14.10.2026; этап 2), в том числе несохранённые
    /// правки. false – не удалось (сообщение показано).
    /// </summary>
    public bool ExportPdf(string path)
    {
        foreach (var e in Elements)
        {
            e.IsEditing = false;
        }

        try
        {
            RefreshLinksCore();
            FormPdf.Export(FileName, Elements.Select(e => e.ToElement()).ToList(), path, Links is { } l ? l.Resolve : null,
                ChartPictures(Links));
            return true;
        }
        catch (OperationCanceledException)
        {
            _dialog.ShowMessage(Lang.T(EscapeCancel.Message));
            return false;
        }
        catch (Exception ex)
        {
            DebugLog.Write("форма в PDF не сохранена: " + ex);
            _dialog.ShowMessage(Lang.F("Не удалось сохранить файл: {0}", ex.Message));
            return false;
        }
    }

    /// <summary>Картинка диаграммы для PDF (PNG вдвое крупнее блока – чёткость при печати); null – диаграмма не строится.</summary>
    public static Func<FormElement, byte[]?>? ChartPictures(FormLinks? links)
        => links is null
            ? null
            : e => links.ResolveChart(e).Data is { } data ? AL.Views.ReportChartView.Png(data, e.Width, e.Height, e.FontSize) : null;

    /// <summary>«Назад»: несохранённые правки – вопрос «Сохранить изменения формы?» («Да» – сохранить, «Нет» – отбросить).</summary>
    public void StepBack() => Back();   // значок «Вернуться в предыдущее окно» – тот же шаг, с вопросом о сохранении (18.10.2026)

    [RelayCommand]
    private void Back()
    {
        foreach (var e in Elements)
        {
            e.IsEditing = false;
        }

        if (IsDirty && _dialog.Confirm(Lang.T("Сохранить изменения формы?")))
        {
            Save();
        }

        _shell.CloseModal(false);
    }
}

/// <summary>Цвет текста на выбор: код «#RRGGBB» и название (подсказка).</summary>
public sealed record FormColorChoice(string Code, string Name)
{
    public Brush Brush => (Brush)new BrushConverter().ConvertFromString(Code)!;
}
