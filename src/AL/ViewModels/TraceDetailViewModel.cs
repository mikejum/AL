using System.Collections.ObjectModel;
using System.Data;
using AL.Data;
using AL.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace AL.ViewModels;

/// <summary>
/// «ТРАССИРОВКА» → «ДЕТАЛИЗАЦИЯ» – ОТДЕЛЬНЫМ ОКНОМ ПО КНОПКЕ (решение пользователя, 13.10.2026; прежде – нижняя панель окна итога):
/// находки выделенной строки (доля корня, величины, путь от корня) либо записи журнала. Таблица – оформлением «Остатков и
/// оборотов» (TraceGridLook), ширины запоминаются; «Назад» – в итог; «Сохранить в файл».
/// НИЖНЯЯ ПАНЕЛЬ – КАК В ОКНАХ ОБЪЕКТОВ (решение пользователя, 19.10.2026): «Таблица/Форма», навигация по записям, значки «Посмотреть
/// операцию», «…цену», «…валюту», «…извещение» по выделенному объекту.
/// </summary>
public sealed partial class TraceDetailViewModel : NavItemViewModel, IExportableView, IReturnableWindow
{
    private readonly IReferenceRepository _repo;
    private readonly IDialogService _dialog;
    private readonly IShellHost _shell;
    private readonly IAppState? _appState;
    private readonly string _header;
    private readonly string _viewMemoryKey;

    public TraceDetailViewModel(IReferenceRepository repo, IDialogService dialog, IShellHost shell, string header, DataView rows,
        IAppState? appState = null, string? reportName = null)
    {
        _repo = repo;
        _dialog = dialog;
        _shell = shell;
        _appState = appState;
        _header = header;
        Rows = rows;
        _viewMemoryKey = ReportViewMemory.Key(ReportViewMemory.TraceDetail, reportName);
        _viewMode = UserSettings.Current.GetViewMode(_viewMemoryKey, 0) == 1 ? 1 : 0;
        Selected = rows.Count > 0 ? rows[0] : null;   // путь от корня виден сразу
    }

    public override string Title => "Трассировка";

    public override string HeaderText => _header;

    public string HelpTopic => "Трассировка";

    public DataView Rows { get; }

    /// <summary>Настройки программы – доступность «Посмотреть извещение» (как в окнах объектов).</summary>
    public IAppState? AppSettings => _appState;

    /// <summary>Выделенная находка: её путь от корня – строкой состояния сверху.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PositionText), nameof(CanMovePrev), nameof(CanMoveNext), nameof(HasSelected), nameof(SelectedIsMoney))]
    private DataRowView? _selected;

    /// <summary>
    /// ПУТЬ ОТ КОРНЯ – СТРОКОЙ СОСТОЯНИЯ СВЕРХУ, оформлением полосы пути «Истории» (решение пользователя, 14.10.2026; прежде – столбец
    /// «Путь от корня»): звенья пути выделенной находки, от корня к ней.
    /// </summary>
    public ObservableCollection<PathItem> PathItems { get; } = new();

    partial void OnSelectedChanged(DataRowView? value)
    {
        PathItems.Clear();
        var path = value is not null && value.Row.Table.Columns.Contains(TraceSetupViewModel.DetailPathColumn)
            ? value[TraceSetupViewModel.DetailPathColumn]?.ToString() ?? string.Empty
            : string.Empty;
        var parts = path.Split(new[] { " ← ", " → " }, System.StringSplitOptions.RemoveEmptyEntries);   // вниз либо вверх (14.10.2026)
        for (var i = 0; i < parts.Length; i++)
        {
            PathItems.Add(new PathItem(parts[i], i, i == parts.Length - 1));
        }

        RebuildForm();
    }

    // ===== Режим просмотра «Таблица/Форма» (19.10.2026) =====

    /// <summary>Режимы переключателя: таблица и форма (как в окнах объектов).</summary>
    public string ViewModes => "0,1";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsFormMode), nameof(IsTableMode))]
    private int _viewMode;

    public bool IsFormMode => ViewMode == 1;

    public bool IsTableMode => ViewMode != 1;

    partial void OnViewModeChanged(int value)
    {
        UserSettings.Current.SetViewMode(_viewMemoryKey, value);
        UserSettings.Current.Save();
    }

    /// <summary>
    /// ФОРМА – ТИПОВАЯ, КАК В ОКНАХ ОБЪЕКТОВ (решение пользователя, 19.10.2026): поля выделенной записи строками <see cref="FieldEntry"/>;
    /// «Фт», «Сч», «Вщ», «Пл», «Рз» – значками (общие шаблоны FormIcon_… и FormValueSelector); служебные столбцы не показываются.
    /// </summary>
    public ObservableCollection<FieldEntry> FormRows { get; } = new();

    private void RebuildForm()
    {
        FormRows.Clear();
        if (Selected is not { } row)
        {
            return;
        }

        foreach (DataColumn c in row.Row.Table.Columns)
        {
            if (c.ColumnName.StartsWith("__", System.StringComparison.Ordinal))
            {
                continue;
            }

            var v = row[c.ColumnName];
            FormRows.Add(c.ColumnName switch
            {
                "ТипОбъекта" => new FieldEntry { Name = "Фт", IconKind = "ObjectType", IconValue = v is int t ? t : 0, IsReadOnly = true },
                "Составной" => new FieldEntry { Name = ObjectTraits.Structure, IconKind = "Composite", IconValue = v is bool b && b, IsReadOnly = true },
                "Сложный" => new FieldEntry { Name = ObjectTraits.Matter, IconKind = "Complex", IconValue = v is bool m && m, IsReadOnly = true },
                "ПлановыйСтатус" => new FieldEntry { Name = ObjectPlanned.ShortName, IconKind = "Future", IconValue = v is int p ? p : 0, IsReadOnly = true },
                "Резерв" => new FieldEntry { Name = ObjectReserve.ShortName, IconKind = "Reserve", IconValue = v is bool r && r, IsReadOnly = true },
                _ => new FieldEntry { Name = c.ColumnName, Value = v is null or System.DBNull ? string.Empty : v.ToString() ?? string.Empty, IsReadOnly = true },
            });
        }
    }

    // ===== Навигация по записям =====

    private int Index => Selected is null ? -1 : Rows.Cast<DataRowView>().ToList().FindIndex(r => ReferenceEquals(r.Row, Selected.Row));

    public string PositionText => Rows.Count == 0 ? "0 / 0" : $"{Index + 1} / {Rows.Count}";

    public bool CanMovePrev => Index > 0;

    public bool CanMoveNext => Index >= 0 && Index < Rows.Count - 1;

    [RelayCommand]
    private void MoveFirst() => Selected = Rows.Count > 0 ? Rows[0] : null;

    [RelayCommand]
    private void MovePrev()
    {
        if (CanMovePrev)
        {
            Selected = Rows[Index - 1];
        }
    }

    [RelayCommand]
    private void MoveNext()
    {
        if (CanMoveNext)
        {
            Selected = Rows[Index + 1];
        }
    }

    [RelayCommand]
    private void MoveLast() => Selected = Rows.Count > 0 ? Rows[Rows.Count - 1] : null;

    // ===== «Посмотреть…» по выделенному объекту (как в окнах объектов и «Истории», 19.10.2026) =====

    public bool HasSelected => SelectedId is not null;

    /// <summary>Денежный объект – «Посмотреть валюту» доступна.</summary>
    public bool SelectedIsMoney => Selected is { } r && r.Row.Table.Columns.Contains("ТипОбъекта")
                                   && r["ТипОбъекта"] is int t && t == Measures.Sum.Code;

    private int? SelectedId => Selected is { } r && r.Row.Table.Columns.Contains(TraceSetupViewModel.DetailIdColumn)
                               && r[TraceSetupViewModel.DetailIdColumn] is int id ? id : null;

    private string? SelectedName => Selected is { } r && r.Row.Table.Columns.Contains(TraceSetupViewModel.DetailNameColumn) ? r[TraceSetupViewModel.DetailNameColumn]?.ToString()?.Trim() : null;

    private static MainViewModel? Main => System.Windows.Application.Current?.MainWindow?.DataContext as MainViewModel;

    private static bool CtrlDown => System.Windows.Input.Keyboard.Modifiers.HasFlag(System.Windows.Input.ModifierKeys.Control);

    /// <summary>«Посмотреть операцию»: «Операции», операция-создатель выделенного объекта выделена синим (и у выбывшего).</summary>
    [RelayCommand]
    private void OpenOperation()
    {
        if (SelectedId is not int id)
        {
            _dialog.ShowMessage(Lang.T("Выберите объект."));
            return;
        }

        var main = Main;
        var operations = main?.FindPage<CurrentOperationsViewModel>();
        if (main is null || operations is null)
        {
            _dialog.ShowMessage(Lang.T("Страница «Операции» не найдена."));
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
        if (!operations.LocateByObject(id)) return;
        main.Navigate(operations);
        operations.IsSelected = true;
    }

    [RelayCommand]
    private void OpenPrice()
    {
        if (SelectedName is { Length: > 0 } name)
        {
            Main?.OpenObjectPrice(name, edit: CtrlDown);
        }
    }

    [RelayCommand]
    private void OpenCurrency()
    {
        if (SelectedName is { Length: > 0 } name)
        {
            Main?.OpenObjectCurrency(name, edit: CtrlDown);
        }
    }

    /// <summary>«Посмотреть извещение»: извещение, по которому записана операция-создатель выделенного объекта.</summary>
    [RelayCommand]
    private void OpenDocument()
    {
        if (SelectedId is not int id || _appState is null)
        {
            _dialog.ShowMessage(Lang.T("Выберите объект."));
            return;
        }

        var operation = _repo.FindCreatingOperationOf(id);
        var block = operation is { } op ? _repo.BlockOfOperation(op) : null;
        DealListViewModel.OpenBlock(_repo, _appState, _dialog, _shell, block);
    }

    [RelayCommand]
    private void Back() => _shell.CloseModal(true);

    public string ExportTitle => _header;

    /// <summary>В файл – видимые столбцы и путь от корня (служебный «__path» – под своим именем).</summary>
    public void ExportCurrent(string accessPath, string excelPath)
    {
        var table = Rows.ToTable();
        if (table.Columns.Contains(TraceSetupViewModel.DetailPathColumn))
        {
            table.Columns[TraceSetupViewModel.DetailPathColumn]!.ColumnName = "Путь от корня";
        }

        foreach (var name in table.Columns.Cast<DataColumn>().Select(c => c.ColumnName)
                     .Where(n => n.StartsWith("__", System.StringComparison.Ordinal)).ToList())
        {
            table.Columns.Remove(name);
        }

        ExportHelper.Run(table.DefaultView, ExportTitle, _repo, _dialog, accessPath, excelPath);
    }
}
