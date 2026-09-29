using System.Collections.Generic;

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

        // Пункт меню справочника ведёт СРАЗУ в корневую таблицу; дерево связанных таблиц
        // (ReferenceNavViewModel) вызывается иконкой из окна таблицы. Пункт меню остаётся
        // моделью дерева (у неё название «Справочник …»), но при выборе показывает свою
        // таблицу-владельца — за это отвечает MainViewModel.Navigate. Каждой таблице
        // передаём её дерево, чтобы иконка знала, что открывать.
        SubjectsNav = navFactory.Create("Справочник субъектов", "Справочник субъектов", () => subjects);
        SubjectsNav.HeaderCaption = "Связанные таблицы: Субъекты";
        subjects.Tree = SubjectsNav;

        ObjectsNav = navFactory.Create("Справочник объектов", "Справочник объектов", () => objects);
        ObjectsNav.HeaderCaption = "Связанные таблицы: Объекты";
        objects.Tree = ObjectsNav;

        // ОСНОВНАЯ ВАЛЮТА — внизу панели «Словарь» дерева объектов (валюта живёт свойством
        // названия, там же её и задают). Логика остаётся в модели параметров системы.
        ObjectsNav.Currency = systemParameters;

        // Дерево — ПЕРВЫЙ экран пункта меню (структура полей ведётся в дереве). Таблица/страница
        // открывается из дерева по «Перейти»; у столбцовых справочников (объекты/субъекты)
        // кнопки создания/правки полей на таблице скрыты (StructureViaTree — структура в дереве).
        ObjectsNav.OpensAsPage = true;
        objects.StructureViaTree = true;

        // «Справочник субъектов» — так же (столбцовый справочник, как объекты). Запрет удаления
        // поля с использованными значениями — ТОЛЬКО у объектов; у субъектов удаление разрешено
        // (дерево спрашивает подтверждение) — за это отвечает DeleteField в самом дереве.
        SubjectsNav.OpensAsPage = true;
        subjects.StructureViaTree = true;

        // «Справочник фаз» — дерево ПЕРВЫМ экраном, но на ДВУХ вкладках: у прихода и расхода
        // поля разные. Два дерева одной таблицы «Поля фазы», каждое привязано к своей стороне
        // (PhaseSide), обёрнуты в страницу-контейнер с ярлыками «Приход»/«Расход». Владельцем
        // (что открывает «Перейти» на корне) остаётся старый редактор фаз.
        var phaseIncome = navFactory.Create("Справочник фаз – приход", "Поля фазы", () => phaseFields);
        phaseIncome.PhaseSide = false; // приход (Расходы=false)
        phaseIncome.OpensAsPage = true;
        phaseIncome.IsEmbedded = true; // кнопки — общие, в контейнере вкладок

        var phaseExpense = navFactory.Create("Справочник фаз – расход", "Поля фазы", () => phaseFields);
        phaseExpense.PhaseSide = true; // расход (Расходы=true)
        phaseExpense.OpensAsPage = true;
        phaseExpense.IsEmbedded = true;

        var phaseNav = new PhaseStructureViewModel(phaseIncome, phaseExpense);
        phaseFields.Tree = phaseIncome; // иконка «дерево» из старого редактора ведёт к дереву прихода

        var operationNav = navFactory.Create("Справочник операций", "Поля операции", () => operationFields);
        operationNav.HeaderCaption = "Связанные таблицы: Операции";
        operationFields.Tree = operationNav;

        // «Справочник операций»: дерево первым экраном. Владелец — страница «Поля операции»
        // (не таблица-данные), поэтому StructureViaTree к ней не применяется; её допсправочники,
        // открытые из дерева, получают StructureViaTree сами (см. ReferenceNavViewModel.Open).
        operationNav.OpensAsPage = true;

        SystemParameters = systemParameters;

        _children = new NavItemViewModel[]
        {
            SubjectsNav,     // «Справочник субъектов» — первым под «Настройкой»
            ObjectsNav,
            phaseNav,
            operationNav,
            defaults,        // «Умолчания» — после справочников: они про их свойства
            systemParameters // «Параметры системы» — последним
        };

        // Нумерация подпунктов в меню — по образцу «Операций» («N. …»). Только подпись в левом
        // меню (MenuTitle), не заголовки окон/ключи настроек (Title). Заодно — подсветка раздела
        // (красная полоска слева) у заголовка и подпунктов.
        SectionBrush = MenuSection.Settings;
        for (var i = 0; i < _children.Length; i++)
        {
            _children[i].MenuTitleOverride = $"{i + 1}. {_children[i].MenuTitle}";
            _children[i].SectionBrush = MenuSection.Settings;
            _children[i].MenuDepth = 1;
        }
        // Ветвь по умолчанию свёрнута (пункты меню при старте свёрнуты).
    }

    public override string Title => "Настройка";

    public SubjectsViewModel Subjects { get; }

    /// <summary>Дерево навигации «Справочник субъектов» (пункт меню-обёртка над таблицей).</summary>
    public ReferenceNavViewModel SubjectsNav { get; }

    public ObjectsRefViewModel Objects { get; }

    /// <summary>Дерево навигации «Справочник объектов» (пункт меню-обёртка над таблицей).</summary>
    public ReferenceNavViewModel ObjectsNav { get; }

    /// <summary>«Параметры системы» — нужны быстрым переходам (напр. из словаря валют).</summary>
    public SystemParametersViewModel SystemParameters { get; }

    public override IReadOnlyList<NavItemViewModel> Children => _children;
}
