
namespace AL.ViewModels;

/// <summary>
/// Раздел «Настройка». Это ветвь дерева меню: содержит подпункты
/// «Субъекты» и «Объекты», которые показываются в левом меню.
/// </summary>
public sealed class SettingsViewModel : PageViewModel
{
    private readonly NavItemViewModel[] _children;

    public SettingsViewModel(
        SubjectsViewModel subjects,
        ObjectsRefViewModel objects,
        SystemParametersViewModel systemParameters,
        PhaseFieldsViewModel phaseFields,
        OperationFieldsViewModel operationFields,
        DefaultsViewModel defaults,
        ReferenceNavFactory navFactory)
    {
        Subjects = subjects;
        Objects = objects;

        // Деревья справочников – разделы общего дерева «1. Свойства» (ниже). Каждой таблице передаём её дерево: значок
        // «дерево» в таблице ведёт на страницу «Свойства» к этому разделу.
        SubjectsNav = navFactory.Create("Справочник субъектов", "Справочник субъектов", () => subjects);
        SubjectsNav.HeaderCaption = "Связанные таблицы: Субъекты";
        subjects.Tree = SubjectsNav;

        ObjectsNav = navFactory.Create("Справочник объектов", "Справочник объектов", () => objects);
        ObjectsNav.HeaderCaption = "Связанные таблицы: Объекты";
        objects.Tree = ObjectsNav;

        // «СВОЙСТВА ОБЪЕКТОВ» – БЕЗ ВАЛЮТЫ, ЦЕНЫ, КОЭФФИЦИЕНТОВ И ПРИЗНАКОВ (решение пользователя, 06.10.2026): валюта,
        // цена и коэффициенты – таблица «Цены и коэффициенты» (свой пункт «Настройки», прежде – кнопка «Дерево» в
        // «Единицах измерения»), признаки – только в отчётах.
        ObjectsNav.ObjectScope = ObjectFieldsScope.Regular;

        // «ЦЕНЫ И КОЭФФИЦИЕНТЫ» – БЕЗ ДЕРЕВА (решение пользователя, 07.10.2026): структура здесь заперта целиком, дерево ни для
        // чего не служило – пункт меню ведёт сразу в таблицу. Дерево «Цен и коэффициентов» в отчёте (вкладка) не тронуто.
        PriceObjects = objects.CreatePriceView();
        PriceObjects.StructureViaTree = true; // кнопки правки полей не показываются – структура задана Системой
        PriceObjects.MenuTitleOverride = "Цены и коэффициенты";

        // Дерево — ПЕРВЫЙ экран пункта меню (структура полей ведётся в дереве). Таблица/страница
        // открывается из дерева по «Перейти»; у столбцовых справочников (объекты/субъекты)
        // кнопки создания/правки полей на таблице скрыты (StructureViaTree — структура в дереве).
        ObjectsNav.OpensAsPage = true;
        objects.StructureViaTree = true;

        // «Справочник субъектов» — так же (столбцовый справочник, как объекты). Запрет удаления
        // поля с использованными значениями — ТОЛЬКО у объектов; у субъектов удаление разрешено
        // (дерево спрашивает подтверждение) — за это отвечает DeleteField в самом дереве.
        SubjectsNav.OpensAsPage = true;

        // «КОНТРАГЕНТЫ» – ВМЕСТО ВЕТВИ «КОНТРАГЕНТ» В «ОБЪЕКТАХ» (решение пользователя, 19.10.2026): копия дерева субъектов, как в отчётах
        // со всеми группами субъектов, веткой под «Статьёй баланса»; только просмотр – поля субъекта правятся в «Субъектах».
        var counterpartiesNav = navFactory.Create("Справочник субъектов", "Справочник субъектов", () => subjects);
        counterpartiesNav.KeyAsRoot = true;
        counterpartiesNav.ReadOnlyTree = true;
        counterpartiesNav.RootTip = "Субъект по обязательству (остатки)";
        subjects.StructureViaTree = true;

        // «Справочник фаз» – ДВА дерева одной таблицы «Поля фазы»: у прихода и расхода поля разные, каждое привязано к
        // своей стороне (PhaseSide). В общем дереве «Свойства» – две ветви (решение пользователя, 07.10.2026). Владельцем
        // (что открывает «Перейти» на корне) остаётся старый редактор фаз.
        var phaseIncome = navFactory.Create("Справочник фаз – приход", "Поля фазы", () => phaseFields);
        phaseIncome.PhaseSide = false; // приход (Расходы=false)

        var phaseExpense = navFactory.Create("Справочник фаз – расход", "Поля фазы", () => phaseFields);
        phaseExpense.PhaseSide = true; // расход (Расходы=true)
        phaseFields.Tree = phaseIncome; // иконка «дерево» из старого редактора ведёт к дереву прихода

        var operationNav = navFactory.Create("Справочник операций", "Поля операции", () => operationFields);
        operationNav.HeaderCaption = "Связанные таблицы: Операции";
        operationFields.Tree = operationNav;

        // «Справочник операций»: дерево первым экраном. Владелец — страница «Поля операции»
        // (не таблица-данные), поэтому StructureViaTree к ней не применяется; её допсправочники,
        // открытые из дерева, получают StructureViaTree сами (см. ReferenceNavViewModel.Open).
        operationNav.OpensAsPage = true;

        SystemParameters = systemParameters;

        // «Умолчания» открывались много дольше прочих пунктов – окно запоминается (решение пользователя, 08.10.2026;
        // см. Views/PageCache).
        defaults.KeepsView = true;
        defaults.StaysAttached = true;   // и при уходе не снимается, а прячется – возврат без раскладки заново (09.10.2026)
        defaults.PrebuildAttached = true;
        // «Коэффициенты» и «Единицы измерения» – тоже запоминаются (решение пользователя, 09.10.2026): прежде строились при каждом
        // заходе (530–1060 и 140–340 мс). Не прячутся: «Коэффициентам» нужен Loaded (переходы «Посмотреть цену»).
        PriceObjects.KeepsView = true;

        _children = new NavItemViewModel[]
        {
            // «1. СВОЙСТВА» – ОДНО ДЕРЕВО ВМЕСТО ЧЕТЫРЁХ ПУНКТОВ (решение пользователя, 07.10.2026): разделы – корни прежних
            // деревьев; в отчётах деревья прежние.
            Properties = new PropertiesViewModel(
                (ObjectsNav, "Объекты"), (SubjectsNav, "Субъекты"),
                (phaseIncome, "Фаза (приход)"), (phaseExpense, "Фаза (расход)"),
                (operationNav, "Операции"), (counterpartiesNav, "Контрагенты")),
            // «Единицы измерения» – перед «Параметрами системы» (решение пользователя, 05.10.2026; прежде – значок в
            // «Свойствах объектов»). Номера пунктов ставятся ниже по порядку.
            UnitsPage = new MeasureUnitsViewModel(() => objects.CreateMeasureUnitsPanel(page: true),
                panel => ((AL.Views.MeasureUnitsPanel)panel).Refresh()),
            systemParameters // «Параметры системы» — последним
        };
        UnitsPage.KeepsView = true;   // окно единиц – одно, запоминается (09.10.2026)
        // «Свойства» и «Параметры системы» – тоже, и прячутся (StaysAttached; просьба пользователя, 09.10.2026). Loaded «Свойствам»
        // заменяет сигнал IPageShownAgain (фокус на ветвь), подписки дерева живут с окном.
        Properties.Nest(counterpartiesNav, ObjectsNav,
            AL.Data.Operators.SignInEnabled ? AL.Data.Operators.Field : AL.Data.Labor.ConsumedShort);

        // «УМОЛЧАНИЯ» И «КОЭФФИЦИЕНТЫ» – НЕ ПУНКТЫ МЕНЮ (решение пользователя, 28.10.2026): «Умолчания» открываются кнопкой справа
        // внизу дерева «Свойства», «Коэффициенты» – кнопкой справа внизу таблицы «Свойства объектов»; в меню подсвечен «1. Свойства».
        Defaults = defaults;
        defaults.MenuOwner = Properties;
        PriceObjects.MenuOwner = Properties;
        defaults.SectionBrush = MenuSection.Settings;
        PriceObjects.SectionBrush = MenuSection.Settings;
        Properties.KeepsView = true;
        Properties.StaysAttached = true;
        Properties.PrebuildAttached = true;
        systemParameters.KeepsView = true;
        systemParameters.StaysAttached = true;
        systemParameters.PrebuildAttached = true;

        // Нумерация подпунктов в меню — по образцу «Операций» («N. …»). Только подпись в левом
        // меню (MenuTitle), не заголовки окон/ключи настроек (Title). Заодно — подсветка раздела
        // (красная полоска слева) у заголовка и подпунктов.
        SectionBrush = MenuSection.Settings;
        for (var i = 0; i < _children.Length; i++)
        {
            _children[i].MenuTitleOverride = $"{i + 1}. {Shown(_children[i].MenuTitle)}";
            _children[i].SectionBrush = MenuSection.Settings;
            _children[i].MenuDepth = 1;
        }
        // Ветвь по умолчанию свёрнута (пункты меню при старте свёрнуты).
    }

    /// <summary>
    /// «СПРАВОЧНИК …» ЗОВЁТСЯ «СВОЙСТВА …» – ТОЛЬКО В ИНТЕРФЕЙСЕ (решение пользователя, 29.09.2026):
    /// Title («Справочник объектов» и т. п.) остаётся – он ключ настроек, памяти меню и глав Помощи
    /// (прежние имена глав – синонимы в HelpCatalog), таблицы в базе названы по-прежнему.
    /// </summary>
    internal static string Shown(string title) => title.StartsWith("Справочник ", StringComparison.Ordinal)
        ? "Свойства " + title["Справочник ".Length..]
        : title;

    public override string Title => "Настройка";

    public SubjectsViewModel Subjects { get; }

    /// <summary>Дерево навигации «Справочник субъектов» (пункт меню-обёртка над таблицей).</summary>
    public ReferenceNavViewModel SubjectsNav { get; }

    public ObjectsRefViewModel Objects { get; }

    /// <summary>Дерево навигации «Справочник объектов» (пункт меню-обёртка над таблицей).</summary>
    public ReferenceNavViewModel ObjectsNav { get; }

    /// <summary>Пункт меню «1. Свойства» – общее дерево разделов (07.10.2026).</summary>
    public PropertiesViewModel Properties { get; private set; } = null!;

    /// <summary>Пункт меню «5. Цены и коэффициенты» – таблица того же справочника объектов, служебные поля (06.10.2026; без дерева – 07.10.2026).</summary>
    public ObjectsRefViewModel PriceObjects { get; }

    /// <summary>«Умолчания» – окно под «1. Свойствами» (28.10.2026; прежде пункт меню).</summary>
    public DefaultsViewModel Defaults { get; }

    /// <summary>Пункт меню «Единицы измерения».</summary>
    public MeasureUnitsViewModel UnitsPage { get; }

    /// <summary>«Параметры системы» — нужны быстрым переходам (напр. из словаря валют).</summary>
    public SystemParametersViewModel SystemParameters { get; }

    public override IReadOnlyList<NavItemViewModel> Children => _children;
}
