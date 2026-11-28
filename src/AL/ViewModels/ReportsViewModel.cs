using AL.Data;
using AL.Services;

namespace AL.ViewModels;

/// <summary>
/// РАЗДЕЛ «II. ОТЧЁТЫ» (решение пользователя, 28.10.2026): «1. Остатки и обороты», «2. Трассировка», «3. Формы». Здесь же создаётся
/// список операций («Детализация»), встроенный в «I. Действия → 2. Операции».
/// </summary>
public sealed class ReportsViewModel : PageViewModel
{
    public ReportsViewModel(IReferenceRepository repo, IAppState appState, IDialogService dialog, IShellHost shell)
    {
        Setup = new BalanceReportSetupViewModel(repo, appState, dialog, shell);
        // Список сохранённых спрашивает у настройки, не устарели ли свойства отчёта
        // (см. SavedReportsViewModel.Show) — поэтому она создаётся первой.
        SavedReports = new SavedReportsViewModel(repo, shell, dialog, appState, Setup);
        // «ТРАССИРОВКА» – отчёты пользователя по обходу объектов (решение пользователя, 13.10.2026), пункт под «Остатками и оборотами».
        TraceReports = new TraceReportsViewModel(repo, appState, dialog, shell);

        Operations = new CurrentOperationsViewModel(repo, appState, dialog, shell);

        // «II. ОТЧЁТЫ» – СНОВА СВОЙ РАЗДЕЛ (решение пользователя, 28.10.2026; с 09.10.2026 окна отчётов жили в «I. Действиях»):
        // «1. Остатки и обороты», «2. Трассировка», «3. Формы». Полоска раздела – ЖЁЛТАЯ.
        Forms = new FormsViewModel(dialog, shell, SavedReports, repo, appState);
        _children = new NavItemViewModel[] { SavedReports, TraceReports, Forms };
        SavedReports.MenuTitleOverride = "1. " + Setup.Title;
        Setup.MenuOwner = SavedReports;
        Setup.KeepsView = true;
        TraceReports.MenuTitleOverride = "2. Трассировка";
        Forms.MenuTitleOverride = "3. Формы";
        MenuTitleOverride = "Отчёты";
        SectionBrush = MenuSection.Reports;
        Setup.SectionBrush = MenuSection.Reports;
        foreach (var c in _children)
        {
            c.KeepsView = true;   // окна запоминаются (08.10.2026, см. Views/PageCache)
            c.SectionBrush = MenuSection.Reports;
            c.MenuDepth = 1;
        }
    }

    private readonly NavItemViewModel[] _children;

    /// <summary>«3. Формы» (14.10.2026; с 28.10.2026 – в «Отчётах»).</summary>
    public FormsViewModel Forms { get; }

    /// <summary>
    /// «I. Действия → 2. Выбрать объект» – общее окно выбора действий и отчётов (ставит OperationsViewModel). Через него отчёты
    /// по-прежнему ищут себя (Reports.Objects.Actions).
    /// </summary>
    public ActionHostViewModel Objects { get; internal set; } = null!;

    /// <summary>Список операций – «Детализация» в «3. Выбрать операцию».</summary>
    public CurrentOperationsViewModel Operations { get; }

    /// <summary>Настройка отчёта «Остатки-обороты» (для перехода из «Отчётов сохранённых»).</summary>
    public BalanceReportSetupViewModel Setup { get; }

    /// <summary>Список сохранённых отчётов.</summary>
    public SavedReportsViewModel SavedReports { get; }

    /// <summary>«Трассировка» – сохранённые отчёты по обходу объектов.</summary>
    public TraceReportsViewModel TraceReports { get; }

    public override string Title => "Отчёты";

    public override IReadOnlyList<NavItemViewModel> Children => _children;
}
