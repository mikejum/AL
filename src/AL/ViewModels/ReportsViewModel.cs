using System.Collections.Generic;
using AL.Data;
using AL.Services;

namespace AL.ViewModels;

/// <summary>Раздел «Отчёты» с подпунктами (ветвь дерева меню).</summary>
public sealed class ReportsViewModel : PageViewModel
{
    private readonly NavItemViewModel[] _children;

    public ReportsViewModel(IReferenceRepository repo, IAppState appState, IDialogService dialog, IShellHost shell)
    {
        Setup = new BalanceReportSetupViewModel(repo, appState, dialog, shell);
        // Список сохранённых спрашивает у настройки, не устарели ли свойства отчёта
        // (см. SavedReportsViewModel.Show) — поэтому она создаётся первой.
        SavedReports = new SavedReportsViewModel(repo, shell, dialog, appState, Setup);

        _children = new NavItemViewModel[]
        {
            new CurrentObjectsViewModel(repo, appState, dialog, shell),
            new FutureObjectsViewModel(repo, appState, dialog, shell),
            // «Все объекты» (включая выбывшие) — за «Плановыми». «Текущие операции» — следом за
            // «Все объекты». Нумерация проставляется автоматически (цикл ниже, «N. …»).
            // ⚠️ «ОБЪЕКТОВ В ОЖИДАНИИ» БОЛЬШЕ НЕТ (решение пользователя): зарезервированная вещь
            // никуда не делась, и смотреть её надо в «Текущих объектах» — там отбор «Ож» теперь
            // свободен. Одно окно вместо двух.
            new AllObjectsViewModel(repo, appState, dialog, shell),
            new CurrentOperationsViewModel(repo, appState, dialog, shell),
            Setup,
            // «Отчёты пользователя» — сразу за «Остатками и оборотами»: это они и есть,
            // только сохранённые.
            SavedReports,
            new ComplectObjectsViewModel(repo, appState, dialog, shell),
            new MaterialObjectsViewModel(repo, appState, dialog, shell),
            // «Поставщики объекта» — ПЕРЕД «Историей» (решение пользователя, 24.09.2026; прежде
            // сразу за ней): «9. Поставщики объекта», «10. История объекта». Тот же разбор предков,
            // только ищется не состав вещи, а тот, от кого она пришла.
            new SupplierObjectsViewModel(repo, appState, dialog, shell),
            new ObjectHistoryViewModel(repo, appState, dialog, shell)
        };

        // Нумерация подпунктов в меню — по образцу «Операций» («N. …»). Затрагивает только
        // подпись в левом меню (MenuTitle), не заголовки окон и ключи настроек (Title).
        // Заодно — подсветка раздела (зелёная полоска слева) у заголовка и подпунктов.
        SectionBrush = MenuSection.Reports;
        for (var i = 0; i < _children.Length; i++)
        {
            _children[i].MenuTitleOverride = $"{i + 1}. {_children[i].MenuTitle}";
            _children[i].SectionBrush = MenuSection.Reports;
            _children[i].MenuDepth = 1;
        }
    }

    /// <summary>Настройка отчёта «Остатки-обороты» (для перехода из «Отчётов сохранённых»).</summary>
    public BalanceReportSetupViewModel Setup { get; }

    /// <summary>Список сохранённых отчётов.</summary>
    public SavedReportsViewModel SavedReports { get; }

    public override string Title => "Отчёты";

    public override IReadOnlyList<NavItemViewModel> Children => _children;
}
