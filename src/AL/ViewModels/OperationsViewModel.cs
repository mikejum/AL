using AL.Data;
using AL.Services;

namespace AL.ViewModels;

/// <summary>Раздел «Действия» с подпунктами (ветвь дерева меню).</summary>
public sealed class OperationsViewModel : PageViewModel
{
    private readonly NavItemViewModel[] _children;

    public OperationsViewModel(
        ObjectsRefViewModel objects,
        IReferenceRepository repo,
        IAppState appState,
        IDialogService dialog,
        IShellHost shell,
        ReportsViewModel reports)
    {
        // ПЕРВЫЕ ОКНА ДЕЙСТВИЙ – прежние; номера в именах классов и Title (ключи настроек) – прежние.
        var merge = new MergeObjectsViewModel(repo, appState, dialog, shell);               // Собрать (оп. 2)
        var split = new SplitObjectsViewModel(repo, appState, dialog, shell);               // Разрезать (оп. 3)
        var divide = new DivideObjectsViewModel(repo, appState, dialog, shell);             // Разделить (оп. 4)
        var disassemble = new DisassembleObjectsViewModel(repo, appState, dialog, shell);   // Разобрать/Вынуть (оп. 5)
        // «РАСПЛАВИТЬ/СМЕШАТЬ» (решение пользователя, 24.09.2026): один объект расплавляется (операция 7),
        // несколько – сплавляются (операция 6).
        var mix = new MixObjectsViewModel(repo, appState, dialog, shell);                   // оп. 6, 7
        var decompose = new DecomposeObjectsViewModel(repo, appState, dialog, shell);       // Разложить (оп. 8)
        var modify = new ModifyObjectsViewModel(repo, appState, dialog, shell);             // Изменить (оп. 9)
        var actualize = new ActualizeObjectsViewModel(repo, appState, dialog, shell);       // Актуализировать (оп. 10)
        var transfer = new TransferObjectsViewModel(repo, appState, dialog, shell);         // Передать/Получить (оп. 11)
        var exchange = new ExchangeObjectsViewModel(repo, appState, dialog, shell);         // Обменять (оп. 12)
        var lend = new LendObjectsViewModel(repo, appState, dialog, shell);                 // Одолжить (оп. 13)
        var delete = new DeleteObjectsViewModel(repo, appState, dialog, shell);             // Удалить (оп. 14)

        // «ВЫПОЛНИТЬ РАБОТУ» (задание пользователя, 08.10.2026): вместо «Отработать самому», «Выплатить зарплату» и «Начислить
        // амортизацию» (их окна в меню больше не показываются; прежние записи читаются и отменяются) – действие 21.
        var doWork = new WorkToolsViewModel(repo, appState, dialog, shell);
        // «ПОТРЕБИТЬ» (решение пользователя, 05.10.2026): действие 20, операция 33 – см. Consumption.
        // Прежнее окно зарплаты оставлено для повтора сохранённых образцов; пункта меню нет.
        // Новая зарплата оформляется через «Передать» работнику, действие блока остаётся 25.
        var salary = new SalaryObjectsViewModel(repo, appState, dialog, shell);
        var consume = new ConsumeObjectsViewModel(repo, appState, dialog, shell);
        // «ПЕРЕМЕСТИТЬ» (задание пользователя, 11.10.2026): действие 22, операция «Изменить» – см. ObjectStorage.
        var move = new MoveObjectsViewModel(repo, appState, dialog, shell);
        var undo = new UndoOperationsViewModel(repo, appState, dialog, shell);               // Отменить (оп. 17)

        // ОКНА ВЫБОРА (решение пользователя, 07.10.2026): первые окна действий почти одинаковы и отличаются
        // отбором – вместо двух десятков пунктов четыре: шаблон («Добавить»), объект (действия 2–17), операция
        // («Исправить», «Отменить»), документ («Одобрить/Отклонить»). Действие выбирается списком у кнопки,
        // номер – горячая клавиша Alt+№ внутри окна. У «Передать/Получить» и «Одолжить» по два действия.
        // «2. ВЫБРАТЬ ОБЪЕКТ» – ДЕЙСТВИЯ И ОТЧЁТЫ В ОДНОМ СПИСКЕ (решение пользователя, 09.10.2026; прежде отчёты – свой раздел «II. Отчёты»):
        // сперва отчёты-списки «Текущие», «Плановые», «Все объекты» (кнопке выполнять нечего – притушена), черта, действия, черта,
        // отчёты по одному объекту. Номера (Alt+№) – подряд.
        // «ДОБАВИТЬ/ПЛАНИРОВАТЬ +» – ПЕРВЫМ ДЕЙСТВИЕМ (решение пользователя, 09.10.2026; прежде – свой пункт «1. Выбрать шаблон»).
        AddEngine = new AddOperationViewModel(objects, repo, appState, dialog, shell);
        Add = new AddObjectsViewModel(AddEngine, repo, appState, dialog, shell);
        var fix = new FixOperationsViewModel(repo, appState, dialog, shell, AddEngine);

        var actions = new (string Text, NavItemViewModel Target, bool Second)[]
        {
            ("Принять", Add, false),
            ("Соединить", merge, false),
            ("Разделить", split, false),
            ("Изменить", modify, false),
            ("Отправить", transfer, false),
        };
        var entries = new List<ActionEntry>();
        for (var i = 0; i < actions.Length; i++)
        {
            var (text, target, second) = actions[i];
            entries.Add(new ActionEntry(entries.Count + 1, text, target, second)
            {
                SeparatorAfter = false,
            });
        }

        Objects = new ObjectChooserViewModel(entries);
        Objects.ExecutionActions = Objects.Actions.Concat(new NavItemViewModel[]
        {
            divide, disassemble, mix, decompose, actualize, exchange, lend, delete, doWork, salary, consume, move,
        }).Distinct().ToList();
        reports.Objects = Objects;

        // Подпись отчётов в правом меню объектов и при перетаскивании – с номером в списке кнопки (как прежде в «Отчётах»).
        foreach (var entry in entries.Where(e => e.Report))
        {
            entry.Target.MenuTitleOverride = $"{entry.Number}. {entry.Text}";
        }

        // «3. ВЫБРАТЬ ОПЕРАЦИЮ»: «Исправить», «Отменить», черта, «Детализация» – список операций прежних «Отчётов»
        // (решение пользователя, 09.10.2026); кнопка у него открывает детализацию выбранной операции.
        reports.Operations.MenuTitleOverride = "3. Детализация";
        OperationsHost = new OperationChooserViewModel(new[]
        {
            new ActionEntry(1, "Исправить", fix),
            new ActionEntry(2, "Отменить", undo) { SeparatorAfter = true },
            new ActionEntry(3, "Детализация", reports.Operations) { Report = true },
        });

        // «ШАБЛОНЫ» – ВСТРОЕННОЕ ОКНО «1. ОБЪЕКТЫ», кнопка внизу слева (решение пользователя, 23.10.2026; 22.10.2026 – пункт «6. Шаблоны»);
        // «Детализация» окна – «2. Операции → 3. Детализация» на операции шаблона.
        Templates = new TemplatesViewModel(repo, dialog, shell, () => Objects!.ExecutionActions, reports.Operations);
        ((ObjectChooserViewModel)Objects).Templates = Templates;
        ((ObjectChooserViewModel)Objects).Configure(repo, appState, dialog, shell);
        _children = new NavItemViewModel[]
        {
            Objects,                                                            // 1. Выбрать объект
            OperationsHost,                                                     // 2. Выбрать операцию
            // «Остатки и обороты», «Трассировка», «Формы» – раздел «II. Отчёты» (решение пользователя, 28.10.2026; ReportsViewModel).
            // «3. ИЗВЕЩЕНИЯ» (28.10.2026; прежде «6. Извещения») (23.10.2026: «Шаблоны» из меню перенесены в «1. Объекты» – кнопка внизу слева; 22.10.2026 – «7. Извещения»)
            // «5. ИЗВЕЩЕНИЯ» (13.10.2026: под «4. Трассировкой»; 12.10.2026 – «4. Извещения», прежде 5-й) (07.10.2026; прежде «Одобрить/Отклонить», решение пользователя, 19.09.2026) –
            // прежние «Корреспонденция» и «Принять решение» в одном пункте; «Корреспонденция» открывается
            // отсюда кнопкой встроенным окном. Пункт меню, а не операция: решение записывается служебными
            // (28–30) и самой сделкой. Последним, после «Отчётов пользователя» (решение пользователя, 09.10.2026).
            new DealListViewModel(repo, appState, dialog, shell, archive: false),
        };
        // Подписи окон выбора (09.10.2026: «Выбрать шаблон» снят); Title – прежние «2. Выбрать объект», «3. Выбрать операцию» (ключи
        // настроек – ширины столбцов, режим просмотра).
        Objects.MenuTitleOverride = "1. Объекты";   // прежде «1. Выбрать объект» (решение пользователя, 10.10.2026)
        OperationsHost.MenuTitleOverride = "2. Операции";   // прежде «2. Выбрать операцию» (10.10.2026)

        // ОКНА ВЫБОРА ЗАПОМИНАЮТСЯ (решение пользователя, 08.10.2026): разметка строится один раз (см. Views/PageCache).
        foreach (var c in _children)
        {
            c.KeepsView = true;
        }

        // «1. Выбрать объект» и «2. Выбрать операцию» при уходе прячутся (09.10.2026): возврат без подключения и раскладки заново;
        // Loaded/Unloaded им заменяют сигналы IPageShownAgain/IPageHidden. На экран при запуске не ставятся – их Loaded читает список.
        Objects.StaysAttached = true;
        OperationsHost.StaysAttached = true;

        // ВЫБОРКА ПО ЗАПРОСУ (решение пользователя, 09.10.2026): флажок и «Показать» в шапке – у списков окон выбора.
        foreach (var c in Objects.Actions.Concat(OperationsHost.Actions))
        {
            c.SupportsOnDemand = true;
        }

        // ⚠️ ПОДПИСЬ РАЗДЕЛА — «ДЕЙСТВИЯ» (решение пользователя, 07.10.2026; прежде «Действия с объектами»).
        // Человек выполняет ДЕЙСТВИЯ; операции по ним записывает Система, и одно к одному они не сводятся:
        // три действия со сделками («Передать», «Обменять», «Дать в долг») пишут одну и ту же операцию —
        // передачу-получение (см. OperationVerbs).
        //
        // Title остаётся прежним ключом, тема Помощи задаётся отдельно.
        MenuTitleOverride = "Действия";

        // Подсветка раздела в меню — полоска слева: у заголовка (this) и всех подпунктов. ЗЕЛЁНАЯ (решение
        // пользователя, 09.10.2026: разделы объединены; прежде у «Действий» – жёлтая).
        SectionBrush = MenuSection.Actions;
        foreach (var c in _children.Concat(Objects.Actions).Concat(OperationsHost.Actions))
        {
            c.SectionBrush = MenuSection.Actions;
            c.MenuDepth = 1;
        }
    }

    public override string Title => "Операции";
    public override string HelpTopic => "Действия";

    public override IReadOnlyList<NavItemViewModel> Children => _children;

    /// <summary>«1. Выбрать объект» – действия и отчёты над объектами.</summary>
    public ActionHostViewModel Objects { get; }

    /// <summary>«Шаблоны» – встроенное окно «1. Объекты» (23.10.2026; прежде пункт «6. Шаблоны»).</summary>
    public TemplatesViewModel Templates { get; }

    /// <summary>«2. Выбрать операцию» – «Исправить», «Отменить», «Детализация».</summary>
    public ActionHostViewModel OperationsHost { get; }

    /// <summary>
    /// ВСЕ ПУНКТЫ ДЕЙСТВИЙ В ПРЕЖНЕМ ПОРЯДКЕ: «Добавить», первые окна действий над объектами, «Исправить»,
    /// «Отменить», «Одобрить/Отклонить» – для поиска окна по типу и для правого меню объектов.
    /// </summary>
    public IEnumerable<NavItemViewModel> AllActions
        => Objects.ExecutionActions.Concat(OperationsHost.Actions).Append(_children.OfType<DealListViewModel>().First());

    /// <summary>«Добавить (Пл.+)» – первое действие «1. Выбрать объект» (09.10.2026).</summary>
    public AddObjectsViewModel Add { get; }

    /// <summary>Окно добавления и запись объектов (прежде – пункт «1. Выбрать шаблон»).</summary>
    public AddOperationViewModel AddEngine { get; }
}
