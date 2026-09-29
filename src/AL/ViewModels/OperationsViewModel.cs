using System.Collections.Generic;
using AL.Data;
using AL.Services;

namespace AL.ViewModels;

/// <summary>Раздел «Операции» с подпунктами (ветвь дерева меню).</summary>
public sealed class OperationsViewModel : PageViewModel
{
    private readonly NavItemViewModel[] _children;

    public OperationsViewModel(
        ObjectsRefViewModel objects,
        IReferenceRepository repo,
        IAppState appState,
        IDialogService dialog,
        IShellHost shell)
    {
        _children = new NavItemViewModel[]
        {
            new AddOperationViewModel(objects, repo, appState, dialog, shell), // 1
            new MergeObjectsViewModel(repo, appState, dialog, shell),          // 2  Собрать
            new SplitObjectsViewModel(repo, appState, dialog, shell),          // 3  Разрезать
            new DivideObjectsViewModel(repo, appState, dialog, shell),         // 4  Разделить
            new DisassembleObjectsViewModel(repo, appState, dialog, shell),    // 5  Вынуть/Разобрать
            // «6. РАСПЛАВИТЬ/СМЕШАТЬ» (решение пользователя, 24.09.2026) – прежние «6. Сплавить/Смешать»
            // и «7. Расплавить» одним пунктом: один объект расплавляется (операция 7), несколько –
            // сплавляются (операция 6). Номера ОПЕРАЦИЙ прежние, перенумерованы только пункты меню.
            new MixObjectsViewModel(repo, appState, dialog, shell),            // 6  Расплавить/Смешать (оп. 6, 7)
            new DecomposeObjectsViewModel(repo, appState, dialog, shell),      // 7  Разложить (оп. 8)
            new ModifyObjectsViewModel(repo, appState, dialog, shell),         // 8  Изменить (оп. 9)
            new ActualizeObjectsViewModel(repo, appState, dialog, shell),      // 9  Актуализировать (оп. 10)
            new TransferObjectsViewModel(repo, appState, dialog, shell),       // 10 Передать (оп. 11)
            new ExchangeObjectsViewModel(repo, appState, dialog, shell),       // 11 Обменять (оп. 12)
            new LendObjectsViewModel(repo, appState, dialog, shell),           // 12 Одолжить (оп. 13)
            new DeleteObjectsViewModel(repo, appState, dialog, shell),         // 13 Удалить (оп. 14)
            new WorkTimeObjectsViewModel(repo, appState, dialog, shell),       // 14 Рабочее время (оп. 15)
            new FixOperationsViewModel(repo, appState, dialog, shell),         // 15 Исправить (оп. 16)
            new UndoOperationsViewModel(repo, appState, dialog, shell),        // 16 Отменить (оп. 17)
            // «17. ОДОБРИТЬ/ОТКЛОНИТЬ» (с 24.09.2026 – 17-й; решение пользователя, 19.09.2026) — прежние «18.
            // Корреспонденция» и «19. Принять решение» в одном пункте, на основе «Принять
            // решение»; «Корреспонденция» открывается из него кнопкой встроенным окном. Пункт
            // меню, а не операция: номера операции не занимает — решение записывается
            // служебными (28–30) и самой сделкой.
            new DealListViewModel(repo, appState, dialog, shell, archive: false)    // 17
        };

        // ⚠️ ПОДПИСЬ РАЗДЕЛА — «ДЕЙСТВИЯ С ОБЪЕКТАМИ» (решение пользователя). Человек выполняет
        // над объектами ДЕЙСТВИЯ; операции по ним записывает Система, и одно к одному они не
        // сводятся: три действия со сделками («Передать», «Обменять», «Дать в долг») пишут одну
        // и ту же операцию — передачу-получение (см. OperationVerbs). Прежняя подпись
        // «Операции с объектами» смешивала эти два понятия в самом заметном месте.
        //
        // Заголовок окна (Title) и глава помощи остаются прежними: глава — текст пользователя,
        // а по Title она и разыскивается.
        MenuTitleOverride = "Действия с объектами";

        // Подсветка раздела в меню — жёлтая полоска слева: у заголовка (this) и всех подпунктов.
        SectionBrush = MenuSection.Operations;
        foreach (var c in _children)
        {
            c.SectionBrush = MenuSection.Operations;
            c.MenuDepth = 1;
        }
    }

    public override string Title => "Операции";

    public override IReadOnlyList<NavItemViewModel> Children => _children;
}
