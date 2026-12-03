using System.Collections.ObjectModel;
using AL.Data;
using AL.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace AL.ViewModels;

/// <summary>
/// ПУНКТ МЕНЮ «4. ТРАССИРОВКА» (решения пользователя, 13.10.2026) – первое окно, отчёты пользователя: КОПИЯ «Отчётов пользователя»
/// «Остатков и оборотов» (SavedReportsViewModel: «Добавить» – название, затем настройка; «Переименовать»; «Удалить»; поиск;
/// «Настроить», с Ctrl – без привязки), НО БЕЗ «ПОКАЗАТЬ»: отчёту по трассировке нужны объекты – он строится кнопкой-списком в
/// «1. Объекты». Настройка открывается без объекта – только сохраняет.
/// </summary>
public sealed partial class TraceReportsViewModel : NavItemViewModel
{
    private readonly IReferenceRepository _repo;
    private readonly IAppState _appState;
    private readonly IDialogService _dialog;
    private readonly IShellHost _shell;

    /// <param name="onPick">РЕЖИМ ВЫБОРА (составной отчёт, «Добавить»; 14.10.2026): кнопки «Выбрать» и «Назад», правки нет; составные в списке есть – выбранный копирует свой набор (14.10.2026).</param>
    public TraceReportsViewModel(IReferenceRepository repo, IAppState appState, IDialogService dialog, IShellHost shell,
        Action<IReadOnlyList<SavedTraceReport>>? onPick = null)
    {
        _onPick = onPick;
        _repo = repo;
        _appState = appState;
        _dialog = dialog;
        _shell = shell;
        Reports.CollectionChanged += (_, _) => RefreshMoveCommands();
    }

    public override string Title => "Отчёты трассировки";

    /// <summary>Заголовок – с видом отчётов, чтобы не путать с «Остатками и оборотами» (решение пользователя, 13.10.2026).</summary>
    public override string HeaderText => IsPickMode
        ? Lang.T("3. Выбрать отчёты: Трассировка")
        : Lang.T("1. Отчёты пользователя: Трассировка");

    private readonly Action<IReadOnlyList<SavedTraceReport>>? _onPick;

    /// <summary>Окно выбора отчётов для составного (встроенное окно – своя шапка и отступы).</summary>
    public bool IsPickMode => _onPick is not null;

    public bool IsListMode => !IsPickMode;

    public System.Windows.Thickness ContentMargin => IsPickMode ? new System.Windows.Thickness(28, 20, 28, 28) : new System.Windows.Thickness(0);

    /// <summary>Выделенные строки (множественное выделение – для «Объединить в составной отчёт» и выбора; ставит разметка).</summary>
    public IReadOnlyList<SavedTraceReport> SelectedReports { get; set; } = Array.Empty<SavedTraceReport>();

    public IShellHost Shell => _shell;

    public IDialogService Dialogs => _dialog;

    /// <summary>Показанные отчёты – общий список (TraceReportStore), отобранный строкой поиска.</summary>
    public ObservableCollection<SavedTraceReport> Reports { get; } = new();

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(MoveUpCommand), nameof(MoveDownCommand))]
    [NotifyPropertyChangedFor(nameof(HasSelection))]
    private SavedTraceReport? _selected;

    public bool HasSelection => Selected is not null;

    /// <summary>Строка поиска – по названию отчёта, как в «Отчётах пользователя».</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSearchText))]
    private string _searchText = string.Empty;

    public bool HasSearchText => !string.IsNullOrEmpty(SearchText);

    partial void OnSearchTextChanged(string value) => Reload();

    [RelayCommand]
    private void ClearSearch() => SearchText = string.Empty;

    /// <summary>Перечитать (вход в пункт, набор в строке поиска). Выделение – только пользователя, список сам ничего не выделяет.</summary>
    public void Reload()
    {
        var keep = Selected?.Name;
        TraceReportStore.Reload();
        var needle = (SearchText ?? string.Empty).Trim();
        Reports.Clear();
        foreach (var r in TraceReportStore.Reports.Where(r => (
                     needle.Length == 0 || r.Name.IndexOf(needle, StringComparison.CurrentCultureIgnoreCase) >= 0)))
        {
            Reports.Add(r);
        }

        Selected = Reports.FirstOrDefault(r => string.Equals(r.Name, keep, StringComparison.CurrentCultureIgnoreCase));
    }

    /// <summary>«Настроить»: при выделенном отчёте – его настройки (название – в поле сохранения); с Ctrl или без выделенного – без привязки.</summary>
    public void Configure(bool unbound)
    {
        Selected = Selected is { } current ? Fresh(current) : null;
        // У составного отчёта настроек нет – его окно – список входящих отчётов (14.10.2026).
        if (!unbound && Selected is { Composite: true } composite)
        {
            OpenComposite(composite, null);
            return;
        }

        OpenSetup(unbound ? null : Selected, null);
    }

    /// <summary>
    /// «ОБЪЕДИНИТЬ В СОСТАВНОЙ ОТЧЁТ» (решение пользователя, 14.10.2026): выделенные отчёты – строками нового составного; ничего не
    /// выделено – пустой составной отчёт.
    /// </summary>
    [RelayCommand]
    private void Combine(bool? empty)
    {
        var chosen = empty == true ? Array.Empty<SavedTraceReport>() : SelectedReports.Count > 0
            ? SelectedReports
            : Selected is { } one ? new[] { one } : Array.Empty<SavedTraceReport>();
        chosen = chosen.Select(Fresh).ToList();
        OpenComposite(null, chosen);
    }

    private void OpenComposite(SavedTraceReport? existing, IEnumerable<SavedTraceReport>? reports)
        => _shell.ShowModal(new TraceCompositeViewModel(_repo, _appState, _dialog, _shell, existing, reports, Reload), blocksMenu: false);

    /// <summary>
    /// ДЕЙСТВУЮЩИЙ ЭКЗЕМПЛЯР ОТЧЁТА (ошибка пользователя, 18.10.2026; тест 366): сохранение из настройки заменяет отчёт новым, а список,
    /// не перечитанный после настройки, держит прежний – «Настроить» открывала старые уровни, «Удалить», «Скрыть» действовали мимо настроек.
    /// </summary>
    private static SavedTraceReport Fresh(SavedTraceReport report) => TraceReportStore.Find(report.Name) ?? report;

    /// <summary>Режим выбора: «Выбрать» – выделенные отчёты в составной; ничего не выделено – сообщение.</summary>
    [RelayCommand]
    private void Pick()
    {
        var chosen = SelectedReports.Count > 0
            ? SelectedReports
            : Selected is { } one ? new[] { one } : Array.Empty<SavedTraceReport>();
        chosen = chosen.Select(Fresh).ToList();
        if (chosen.Count == 0)
        {
            _dialog.ShowMessage(Lang.T("Выберите отчёт."));
            return;
        }

        _shell.CloseModal(true);
        _onPick?.Invoke(chosen);
    }

    /// <summary>Режим выбора: «Назад» – без выбора.</summary>
    [RelayCommand]
    private void BackFromPick() => _shell.CloseModal(false);

    /// <summary>«Добавить»: проверить название нового отчёта; годное – нормализованное, иначе null (сообщение показано).</summary>
    public string? CheckNewName(string? newName)
    {
        var name = TextNorm.Normalize(newName ?? string.Empty);
        if (name.Length == 0)
        {
            _dialog.ShowMessage(Lang.T("Название не может быть пустым."));
            return null;
        }

        if (TraceReportStore.Find(name) is not null)
        {
            _dialog.ShowMessage(Lang.F("Отчёт с названием «{0}» уже имеется.", name));
            return null;
        }

        return name;
    }

    /// <summary>
    /// «ДОБАВИТЬ» – ОТЧЁТ ПОЯВЛЯЕТСЯ СРАЗУ, С НАСТРОЙКАМИ ПО УМОЛЧАНИЮ (решение пользователя, 13.10.2026): записывается в список (и в
    /// кнопку-список «1. Объекты»), затем открывается его настройка. Название уже проверено <see cref="CheckNewName"/>.
    /// </summary>
    public void StartNew(string name)
    {
        var setup = new TraceSetupViewModel(_repo, _appState, _dialog, _shell, 0, string.Empty);
        if (!TraceReportStore.Save(setup.BuildSaved(name)))
        {
            _dialog.ShowMessage(Lang.T("Отчёт сохранён только до конца работы программы: файл настроек недоступен "
                                       + "(или не прочитался при запуске). Проверьте папку настроек."));
        }

        Reload();
        Selected = Reports.FirstOrDefault(r => string.Equals(r.Name, name, StringComparison.CurrentCultureIgnoreCase));
        OpenSetup(Selected ?? TraceReportStore.Find(name), null);
    }

    public void StartCopy(SavedTraceReport source, string name)
    {
        if (CheckNewName(name) is not { } accepted) return;
        name = accepted;
        var copy = source.CopyAs(name);
        ReportViewMemory.Copy(source.Name, name, ReportViewMemory.TraceMode, ReportViewMemory.TraceChart, ReportViewMemory.TraceChartKind, ReportViewMemory.TraceDetail);
        var orderPrefix = "Трассировка · порядок · ";
        if (UserSettings.Current.ColumnWidthsByReport.TryGetValue(orderPrefix + source.Name.Trim().ToUpperInvariant(), out var order))
            UserSettings.Current.ColumnWidthsByReport[orderPrefix + name.Trim().ToUpperInvariant()] = new Dictionary<string, double>(order);
        if (!TraceReportStore.Save(copy))
            _dialog.ShowMessage(Lang.T("Отчёт сохранён только до конца работы программы: файл настроек недоступен "
                + "(или не прочитался при запуске). Проверьте папку настроек."));
        Reload();
        Selected = Reports.FirstOrDefault(r => r.Id == copy.Id);
        if (copy.Composite) OpenComposite(copy, null);
        else OpenSetup(copy, null);
    }

    private void OpenSetup(SavedTraceReport? report, string? newName)
    {
        var setup = new TraceSetupViewModel(_repo, _appState, _dialog, _shell, 0, string.Empty, report);
        if (newName is not null)
        {
            setup.ReportName = newName;
        }

        _shell.ShowModal(setup, blocksMenu: false);
    }

    [RelayCommand]
    private void Delete(SavedTraceReport? report)
    {
        // При множественном выделении удаляем все выделенные строки.
        var chosen = report is not null ? new[] { report }
            : SelectedReports.Count > 0 ? SelectedReports
            : Selected is { } one ? new[] { one } : Array.Empty<SavedTraceReport>();
        chosen = chosen.Select(Fresh).ToList();
        if (chosen.Count == 0)
        {
            _dialog.ShowMessage(Lang.T("Выберите отчёт."));
            return;
        }

        var question = chosen.Count == 1
            ? Lang.F(SavedReportsViewModel.DeleteOneQuestion, chosen[0].Name)
            : Lang.T(DeleteManyQuestion);
        if (!_dialog.Confirm(question))
        {
            return;
        }

        var toDelete = chosen.ToHashSet();
        var names = chosen.Select(r => r.Name).ToHashSet(StringComparer.CurrentCultureIgnoreCase);
        foreach (var composite in TraceReportStore.Loaded().Where(r => r.Composite && !toDelete.Contains(r)))
        {
            if (composite.Parts?.Any(p => names.Contains(p.Report)) == true
                && _dialog.Confirm(Lang.F("Отчет, который вы удаляете, входит в составной: {0}. Удалить составной отчет?", composite.Name)))
            {
                toDelete.Add(composite);
            }
        }

        TraceReportStore.Remove(toDelete);
        Reload();
    }

    /// <summary>Вопрос перед удалением нескольких отчётов (текст пользователя, 15.10.2026).</summary>
    public const string DeleteManyQuestion = "Вы действительно хотите удалить выбранные отчеты?";

    /// <summary>
    /// «СКРЫТЬ/ПОКАЗАТЬ ОТЧЁТ» (решение пользователя, 14.10.2026; механизм – как «Скрыть/показать поле» в «Свойствах»): отчёт остаётся
    /// здесь, но в кнопке-списке «1. Объекты» скрытого нет. Выделение сохраняется.
    /// </summary>
    [RelayCommand]
    private void ToggleHidden()
    {
        if (Selected is not { } report)
        {
            _dialog.ShowMessage(Lang.T("Выберите отчёт."));
            return;
        }

        report = Fresh(report);

        if (!TraceReportStore.ToggleHidden(report))
        {
            _dialog.ShowMessage(Lang.T("Файл настроек недоступен: изменение действует только до конца работы программы."));
        }

        Reload();
    }

    /// <summary>«ВЫШЕ»/«НИЖЕ» (решение пользователя, 21.10.2026; значки – из окна «Что ищем»): порядок отчётов – и в кнопке-списке «1. Объекты».</summary>
    [RelayCommand(CanExecute = nameof(CanMoveUp))]
    private void MoveUp() => MoveSelected(-1);

    [RelayCommand(CanExecute = nameof(CanMoveDown))]
    private void MoveDown() => MoveSelected(1);

    private bool CanMoveUp() => Selected is { } row && Reports.IndexOf(row) > 0;
    private bool CanMoveDown() => Selected is { } row && Reports.IndexOf(row) is var i && i >= 0 && i < Reports.Count - 1;
    private void RefreshMoveCommands()
    {
        MoveUpCommand.NotifyCanExecuteChanged();
        MoveDownCommand.NotifyCanExecuteChanged();
    }

    private void MoveSelected(int delta)
    {
        if (Selected is not { } report)
        {
            _dialog.ShowMessage(Lang.T("Выберите отчёт."));
            return;
        }

        report = Fresh(report);
        TraceReportStore.Move(report, delta);
        Reload();
        Selected = Reports.FirstOrDefault(r => ReferenceEquals(r, report)) ?? Selected;
    }

    /// <summary>Перетаскивание (22.10.2026): отчёт <paramref name="dragged"/> брошен на <paramref name="target"/> – встаёт на его место.</summary>
    public void MoveOnto(SavedTraceReport dragged, SavedTraceReport target)
    {
        dragged = Fresh(dragged);
        target = Fresh(target);
        if (ReferenceEquals(dragged, target))
        {
            return;
        }

        TraceReportStore.MoveTo(dragged, target);
        Reload();
        Selected = Reports.FirstOrDefault(r => ReferenceEquals(r, dragged)) ?? Selected;
    }

    /// <summary>Переименовать (окно правки записи); false – отказ с сообщением, окно остаётся.</summary>
    public bool ApplyRename(SavedTraceReport report, string? newName)
    {
        report = Fresh(report);
        if (TraceReportStore.Rename(report, newName) is { } error)
        {
            _dialog.ShowMessage(Lang.T(error));
            return false;
        }

        Reload();
        if (!Reports.Any(r => r.Name == report.Name) && !string.IsNullOrWhiteSpace(SearchText)) SearchText = string.Empty;
        Selected = Reports.FirstOrDefault(r => r.Name == report.Name);
        return true;
    }
}
