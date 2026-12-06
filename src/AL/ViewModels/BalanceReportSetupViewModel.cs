using System.Collections.ObjectModel;
using System.Data;
using System.Globalization;
using AL.Data;
using AL.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace AL.ViewModels;

/// <summary>Субъект в списке выбора: имя и ID (выбор — выделением в списке).</summary>
public sealed class SubjectChoice
{
    public SubjectChoice(int id, string name)
    {
        Id = id;
        Name = name;
    }

    public int Id { get; }

    public string Name { get; }
}

/// <summary>
/// ПОЛЬЗОВАТЕЛЬСКИЙ ИЗМЕРИТЕЛЬ (решение пользователя, 05.10.2026): числовое поле объектов (категория-путь
/// и имя) с галочкой – строка списка «Пользовательские измерители» вкладки «Числовые измерители».
/// </summary>
public sealed partial class UserMeasureChoice : ObservableObject
{
    public UserMeasureChoice(string category, string name)
    {
        Category = category;
        Name = name;
    }

    public string Category { get; }

    public string Name { get; }

    /// <summary>Подпись: имя поля и (мельче) путь – у одноимённых полей разных ветвей.</summary>
    public string Caption => Name + AL.Data.NumericField.Mark;

    public string Path => Category;

    /// <summary>Единица, в которой строится столбец (решение пользователя, 09.10.2026; ярлык поля «Единиц измерения»).</summary>
    public ReportUnitPick? Unit { get; init; }

    [ObservableProperty]
    private bool _isChecked;

    /// <summary>Галочку переставили – настройка отчёта изменилась.</summary>
    public event Action? Changed;

    partial void OnIsCheckedChanged(bool value) => Changed?.Invoke();
}

/// <summary>
/// Свойства для группировки отчёта. Названия полей уникальны, поэтому в списке
/// показывается только имя (без «Субъект/Объект/Фаза/Операция»); категория хранится
/// для построения самого отчёта.
/// </summary>
public sealed partial class CharacteristicItem : ObservableObject
{
    public CharacteristicItem(string category, string name)
    {
        Category = category;
        Name = name;
    }

    public string Category { get; }

    public string Name { get; }

    /// <summary>
    /// Как показывать в списке иерархии: ПОЛНЫМ ПУТЁМ — «Субъект: Город», «Фаза: Вес»,
    /// «Операция: Основание». Так сразу видно, откуда свойство, и не нужно помнить, в
    /// каком справочнике оно заведено.
    ///
    /// Прежде «Имя» и «Название» были исключениями («Имя субъекта», «Название объекта»),
    /// а остальные показывались без пути. Исключения сняты: единый порядок понятнее двух
    /// правил, из которых одно надо помнить.
    ///
    /// Это только для отображения; само имя поля (Name) не меняется.
    /// </summary>
    public string DisplayName
    {
        get
        {
            // Связка фаз: приходная фаза + привязанная расходная показываются одной строкой
            // «Фаза (связка): X ⇄ Y» — это один уровень отчёта.
            // ПЕРЕВОД — ТОЛЬКО ДЛЯ ПОКАЗА. Разряд («Субъект», «Фаза») — наше слово и
            // переводится; имя поля — по общему правилу имён (встроенные переводятся, поля
            // пользователя нет). Сами Category и Name при этом не меняются: по ним идут
            // сравнения и по ним же отчёт собирается.
            var cat = AL.Services.Lang.T(Category);
            var nm = AL.Services.Lang.Field(Name);
            // Связка однородная (фазы, стороны) зовётся своим словом; разнородная (отправитель с
            // фазой по расходу и т.п.) показывается с категориями обеих половин.
            var title = CharacteristicKey.LinkTitle(Category, LinkedCategory);
            var baseName = IsLinkedPhase
                ? title is not null
                    ? AL.Services.Lang.F(title + ": {0} ⇄ {1}", nm, AL.Services.Lang.Field(LinkedExpenseName))
                    : AL.Services.Lang.F("Связка: {0} ⇄ {1}", $"{cat}: {nm}",
                        $"{AL.Services.Lang.T(LinkedCategory)}: {AL.Services.Lang.Field(LinkedExpenseName)}")
                : string.IsNullOrWhiteSpace(Category) ? nm : $"{cat}: {nm}";
            if (FilterValues is not { Count: > 0 })
            {
                return baseName;
            }

            // ЗНАЧЕНИЯ ФИЛЬТРА — ИЗ БАЗЫ, и переводить их нельзя: это данные учёта, а не
            // надписи Системы (значение «Все» или «Возврат» переписывалось бы словарём).
            // Переводится ОДИН особый знак — «текущий субъект»: он не значение словаря,
            // а наша метка, и слова в ней наши.
            var shown = FilterValues.Select(ShownFilterValue);
            return baseName + (FilterNegated ? " ≠ " : " = ") + string.Join(", ", shown);
        }
    }

    /// <summary>Язык сменился — перечитать подпись уровня (она складывается в DisplayName).</summary>
    public void RefreshTexts() => OnPropertyChanged(nameof(DisplayName));

    /// <summary>Значение фильтра для показа: переводится только наша метка «текущий субъект».</summary>
    private static string ShownFilterValue(string value)
        => string.Equals(value, CharacteristicKey.CurrentSubjectToken, System.StringComparison.Ordinal)
            ? AL.Services.Lang.T(value)
            : value;

    /// <summary>
    /// Привязанная РАСХОДНАЯ фаза (для связки фаз). Если задано — этот элемент представляет ОДИН
    /// уровень отчёта из пары «Фаза (приход): Name» + «Фаза (расход): LinkedExpenseName». Пусто —
    /// обычная одиночная характеристика.
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(DisplayName))]
    [NotifyPropertyChangedFor(nameof(IsLinkedPhase))]
    private string? _linkedExpenseName;

    public bool IsLinkedPhase => !string.IsNullOrEmpty(LinkedExpenseName);

    /// <summary>Категория расходной половины связки (см. CharacteristicKey.LinkedExpenseCategory).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(DisplayName))]
    private string? _linkedExpenseCategory;

    /// <summary>Категория расходной половины — заданная либо парная приходной (старые отчёты).</summary>
    public string LinkedCategory
        => LinkedExpenseCategory ?? CharacteristicKey.ExpenseSideOf(Category) ?? CharacteristicKey.PhaseExpenseCategory;

    /// <summary>
    /// Дополнительный критерий фильтрации на этом уровне иерархии: выбранные в словаре значения
    /// поля. Пусто — фильтра нет. Показывается в правом окне как «[Поле] = знач1, знач2».
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(DisplayName))]
    private bool _filterNegated;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(DisplayName))]
    private System.Collections.Generic.IReadOnlyList<string> _filterValues = System.Array.Empty<string>();

    /// <summary>Уровень в иерархии (позиция) — задаётся при перестроении.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Indent))]
    private int _level;

    /// <summary>Отступ ветви: каждая следующая свойство — на уровень ниже.</summary>
    public System.Windows.Thickness Indent => new(Level * 20, 0, 0, 0);

    // ==================== Склейка зависимых свойств ====================

    /// <summary>
    /// НОМЕР СКЛЕЙКИ. 0 — свойство само по себе; одинаковый ненулевой номер у нескольких
    /// ПОДРЯД идущих свойств означает, что они показываются НЕ уровнями иерархии, а
    /// СТОЛБЦАМИ рядом: первое — родитель, остальные — зависимые от него.
    ///
    /// ЗАЧЕМ. В допсправочниках родительскому значению отвечает ровно одно сыновье: у названия
    /// объекта — одна цена. Отдельным уровнем такое свойство даёт под каждой строкой ещё одну,
    /// с единственным потомком: иерархия растёт, сведений не прибавляется. Склеенное, оно
    /// встаёт рядом — «Название | Цена», одной строкой.
    ///
    /// СКЛЕИТЬ МОЖНО ЛЮБЫЕ СОСЕДНИЕ СВОЙСТВА, не только зависимые. Группировка при этом идёт по
    /// каждому из них: строк выходит столько, сколько сочетаний значений, а родительское значение
    /// повторяется в каждой строке. У зависимого свойства сочетание одно — оттого и строка одна.
    ///
    /// Свойства НЕ СЛИВАЮТСЯ в одну строку списка (в отличие от связки фаз): пользователь
    /// видит их порознь и правит по отдельности, а принадлежность к склейке показывает
    /// подсветка и фигурная скобка справа.
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsAttached))]
    private int _groupId;

    /// <summary>Свойство входит в склейку.</summary>
    public bool IsAttached => GroupId != 0;

}

/// <summary>
/// «Отчёты → Остатки-обороты», настройка отчёта. Две страницы (Дальше/Назад):
/// на первой — субъекты, период, числовые поля и что показывать; на второй —
/// свойства с порядком (иерархия). По «Показать» откроется сам отчёт
/// (следующее окно). Все параметры запоминаются между сеансами
/// (<see cref="UserSettings.LastReportSetup"/>) и не сбрасываются при переходе по меню.
/// </summary>
/// <summary>Вкладка выбора в настройке иерархии отчёта: заголовок + дерево справочника (только выбор).</summary>
public sealed class ReportTreeTab : ObservableObject
{
    public ReportTreeTab(string header, ReferenceNavViewModel nav)
    {
        Header = header;
        _nav = nav;
        if (header is "Коэффициенты" or "Служебные" or "Периоды") nav.RootCaption = header;
    }

    /// <summary>Вкладка общего дерева разделов («Свойства», 07.10.2026): окно дерева – модель раздела выбранной ветви.</summary>
    public ReportTreeTab(string header, PropertiesViewModel combined)
    {
        Header = header;
        Combined = combined;
        combined.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(PropertiesViewModel.Active))
            {
                OnPropertyChanged(nameof(Nav));
            }
        };
    }

    private readonly ReferenceNavViewModel? _nav;

    /// <summary>Общее дерево разделов (null – вкладка одного справочника).</summary>
    public PropertiesViewModel? Combined { get; }

    public string Header { get; }

    /// <summary>
    /// Язык сменился — перечитать подпись ярлыка. Подпись хранится по-русски и переводится
    /// привязкой (обычный переводчик, а не привязка к языку), поэтому сама она о смене языка
    /// не узнаёт: ярлыки оставались на прежнем языке до следующего захода в окно.
    /// </summary>
    public void RefreshTexts() => OnPropertyChanged(nameof(Header));

    /// <summary>Дерево структуры справочника — здесь используется только для ВЫБОРА ветви (+ словарь).</summary>
    public ReferenceNavViewModel Nav => Combined?.Active ?? _nav!;
}

public sealed partial class BalanceReportSetupViewModel : PageViewModel, IBackStep
{
    private const string DateFormat = "dd-MM-yyyy HH:mm";

    /// <summary>Заголовок вкладки промежуточных периодов (по нему же определяется её категория).</summary>
    private const string PeriodsTab = "Периоды";

    /// <summary>
    /// Заголовок вкладки полей КОНТРАГЕНТА объекта (категория «Контрагент»). Прежде «Контрагенты»,
    /// переименована в «Обязательства» (решение пользователя, 17.09.2026): контрагент есть только у
    /// обязательств. Категорию вкладки код узнаёт по этой константе, а не по началу заголовка.
    /// </summary>
    private const string CounterpartyTab = "Контрагенты";   // прежде «Обязательства» (07.10.2026)

    /// <summary>
    /// Разделы «Связанные (поле)» вкладки «Отношения» – по разделу на каждое ссылочное поле «Свойств объектов» (решения
    /// пользователя, 10.10.2026; 14.10.2026 сняты и в тот же день ВОЗВРАЩЕНЫ – решение пользователя: по ним получают списки
    /// объектов, связанных с одним субъектом). Поля читаются при загрузке деревьев (LoadTrees): при создании окна к базе не ходим.
    /// </summary>
    private static string LinkedTabOf(string field) => $"Связанные ({field}**)";   // «**» – ссылка на субъект, как в дереве «Свойств» (19.10.2026)

    private IReadOnlyList<string> _linkFields = Array.Empty<string>();

    /// <summary>Ссылочные поля, для которых построены деревья (BuildTrees).</summary>
    private IReadOnlyList<string> _linkTreeFields = Array.Empty<string>();

    /// <summary>
    /// РАЗДЕЛЫ «ОРУДИЯ (Ов)» И «ПРЕДМЕТЫ (Пв)» вкладки «Отношения» (решения пользователя, 14.10.2026): кто начислил себе
    /// отработанное время (орудие) и кто получил потребленное (предмет) – признак ДВИЖЕНИЯ трудового воздействия (операции с
    /// «Временем рабочим», OperationLabor). Дерево – субъекты и ветвь «Вещи» (орудием и предметом бывает и вещь).
    /// </summary>
    private const string ToolsTab = "Орудия (труд)";   // прежде «Орудия (Ов)» (решение пользователя, 19.10.2026)

    private const string TargetsTab = "Предметы (труд)";   // прежде «Предметы (Пв)»

    /// <summary>
    /// СЛУЖЕБНЫЕ СВОЙСТВА ОБЪЕКТА – ДВЕ ВКЛАДКИ (решение пользователя, 07.10.2026; прежде одна «Служебное»): «Цены и
    /// коэффициенты» – «Валюта», «Цена», коэффициенты; «Служебные» – «Фт», «Сч», «Вщ», «Пл», «Рз». «Названия» на обеих нет.
    /// </summary>
    private const string PricesTab = "Коэффициенты";   // прежде «Цены и коэффициенты» (решение пользователя, 07.10.2026)

    private const string TraitsTab = "Служебные";

    /// <summary>Начало периода по умолчанию — минимально возможная дата (01-01-0001 00:00): по
    /// смыслу «с самого начала». Показывается как обычная дата.</summary>
    private static readonly string BeginningDate =
        DateTime.MinValue.ToString(DateFormat, CultureInfo.CurrentCulture);

    private const string SubjectTable = "Справочник субъектов";
    private const string ObjectTable = "Справочник объектов";

    public const string Custom = "Произвольный";

    private readonly IReferenceRepository _repo;
    private readonly IAppState _appState;
    private readonly IDialogService _dialog;
    private readonly IShellHost _shell;

    /// <summary>Все субъекты базы (для окна выбора).</summary>
    private readonly List<SubjectChoice> _allSubjects = new();

    /// <summary>Не сохранять во время начальной загрузки/восстановления.</summary>
    private bool _loading;

    /// <summary>
    /// Критерий «Субъект: Имя» в иерархии — АВТО-умолчание (подставлен сам, а не выбран
    /// пользователем). Пока он авто, при каждом открытии окна его фильтр обновляется на ТЕКУЩЕГО
    /// субъекта. Как только пользователь сам задал субъекта в иерархии (или загрузил сохранённый
    /// отчёт), флаг снимается — выбор пользователя больше не перетирается.
    /// </summary>
    private bool _autoSubject = true;

    public BalanceReportSetupViewModel(IReferenceRepository repo, IAppState appState, IDialogService dialog,
        IShellHost shell)
    {
        _repo = repo;
        _appState = appState;
        _dialog = dialog;
        _shell = shell;

        Chosen.CollectionChanged += (_, _) => RefreshOrderCommands();
        ColumnChosen.CollectionChanged += (_, _) => RefreshOrderCommands();
        LoadSubjects();
        LoadCharacteristics();
        Restore();
        EnsureDefaultHierarchy();
        _defaultReport = BuildReport(string.Empty);
        _savedSetup = _defaultReport;
        _leaveSnapshot = LeaveSnapshot();

        // НАСТРОЙКА ПРОШЛОГО СЕАНСА. Восстанавливается поверх умолчаний — тем же путём, что и
        // сохранённый отчёт (одна дорога, одни правила). Ничего не запоминалось — остаются
        // умолчания.
        if (UserSettings.Current.LastReportSetup is { } last)
        {
            // Имя (и поиск) LoadFrom восстановит сам: у безымянной настройки имя пусто,
            // и сверка в FillSearch отработает верно. Гасить его здесь нельзя — иначе
            // сохранение под тем же именем обнулило бы отчёту строку поиска.
            LoadFrom(last);
            if (string.IsNullOrWhiteSpace(ReportName)) StartUnbound();
        }

        RefreshSavedReportNames();
        // Деревья строятся/грузятся ЛЕНИВО — только когда пользователь переходит на 2-ю страницу
        // (иерархия). Так вход в «Остатки-обороты» (1-я страница) открывается быстро.
        BuildTrees();

        // Переименование денежного объекта должно доходить до выбранного эталона: он зовётся
        // по имени. Отписки нет — модель живёт столько же, сколько программа (её держит левое
        // меню), и подписчик единственный.
        UserSettings.ReportStandardRenamed += OnStandardRenamed;
        AL.Services.DataEvents.DatabaseCleared += OnDatabaseCleared;
    }

    /// <summary>
    /// ЭТАЛОН ПЕРЕИМЕНОВАЛИ (в справочнике объектов). Меняем выбор на новое имя и сбрасываем
    /// список — он читался при первом показе страницы и держит старое название.
    ///
    /// ВСЁ ПОД ФЛАГОМ ЗАГРУЗКИ. Во-первых, это не правка настроек пользователем: без флага
    /// сработал бы <see cref="SettingsChanged"/> и стёр название сохранённого отчёта, к
    /// которому переименование объекта отношения не имеет. Во-вторых, обновлённый список
    /// меню на миг оставит выбор без пары (старого имени в нём уже нет), и связывание
    /// запишет сюда пустоту — тоже мимо флага пройти не должно.
    /// </summary>
    private void OnStandardRenamed(string oldName, string newName)
    {
        if (!string.Equals((ReportStandard ?? string.Empty).Trim(), oldName,
                StringComparison.CurrentCultureIgnoreCase))
        {
            _standards = null;   // сам выбор не наш, но список устарел и у нас
            OnPropertyChanged(nameof(Standards));
            return;
        }

        var wasLoading = _loading;
        _loading = true;
        try
        {
            _standards = null;
            OnPropertyChanged(nameof(Standards));
            ReportStandard = newName;
        }
        finally
        {
            _loading = wasLoading;
        }
    }

    /// <summary>Деревья нужно перечитать при следующем показе 2-й страницы (структура могла измениться).</summary>
    private bool _treesNeedLoad = true;

    partial void OnPageChanged(int value)
    {
        if (value == 2)
        {
            // Список для выпадающего меню «Сохранить отчёт как» — свежий на каждый вход.
            RefreshSavedReportNames();

            if (_treesNeedLoad)
            {
                _treesNeedLoad = false;
                using (UiBusy.Scope())
                {
                    LoadTrees();
                }
            }
        }
    }

    // ==================== Деревья выбора (левая панель страницы 2) ====================

    /// <summary>Вкладки-деревья для выбора полей в иерархию: объекты, субъекты, фазы (расход/приход), операции.</summary>
    public ObservableCollection<ReportTreeTab> Trees { get; } = new();

    /// <summary>
    /// ВКЛАДКИ НА ЭКРАНЕ (решение пользователя, 07.10.2026): «Свойства» – одно дерево вместо пяти вкладок «Объекты»,
    /// «Субъекты», «Фазы (приход)», «Фазы (расход)», «Операции» (иерархия – как в «Настройке → 1. Свойства»), затем прочие
    /// вкладки. <see cref="Trees"/> – прежние вкладки-разделы: по ним определяется категория поля (специфика ветвей).
    /// </summary>
    public ObservableCollection<ReportTreeTab> ShownTrees { get; } = new();

    /// <summary>
    /// Вкладки общих деревьев («Свойства», «Отношения с...» – 07.10.2026): у каждой разделы – прежние вкладки
    /// <see cref="Trees"/>.
    /// </summary>
    private readonly List<ReportTreeTab> _combinedTabs = new();

    /// <summary>Общая вкладка, в которой раздел с этим деревом (null – вкладка сама по себе).</summary>
    private ReportTreeTab? CombinedTabOf(ReferenceNavViewModel nav)
        => _combinedTabs.FirstOrDefault(c => c.Combined!.Sections.Contains(nav));

    /// <summary>Вкладка на экране (ярлык).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ActiveTree))]
    private ReportTreeTab? _shownTree;

    /// <summary>
    /// Активная вкладка-РАЗДЕЛ (её выбранная ветвь добавляется в иерархию): на ярлыке «Свойства» – раздел выбранной ветви
    /// общего дерева, иначе – сам ярлык. Поставить раздел – показать «Свойства» и сделать его активным.
    /// </summary>
    public ReportTreeTab? ActiveTree
    {
        get => ShownTree is { Combined: { } combined } ? Trees.FirstOrDefault(t => ReferenceEquals(t.Nav, combined.Active)) : ShownTree;
        set
        {
            if (value is not null && CombinedTabOf(value.Nav) is { } combinedTab)
            {
                ShownTree = combinedTab;
                combinedTab.Combined!.Active = value.Nav;
            }
            else
            {
                ShownTree = value;
            }

            OnPropertyChanged();
        }
    }

    private void BuildTrees()
    {
        _linkTreeFields = _linkFields;
        // openOwner здесь не используется (в отчёте нет «Перейти»), поэтому передаём саму
        // модель — она NavItemViewModel; PhaseSide задаёт сторону фаз.
        ReferenceNavViewModel Tree(string ownerTable, bool? phaseSide = null, ObjectFieldsScope scope = ObjectFieldsScope.All,
            bool keyAsRoot = false)
            => new(_repo, _dialog, _shell, "", ownerTable, () => this)
            {
                PhaseSide = phaseSide,
                // «Отношения с...»: ветвь раздела и есть «Имя» (решение пользователя, 07.10.2026).
                KeyAsRoot = keyAsRoot,
                ObjectScope = scope,
                // Дерево для НАСТРОЙКИ ОТЧЁТА: без служебной «Цены» и без «Комментария»
                // операции — характеристиками они быть не могут.
                ForReport = true
            };

        Trees.Clear();
        Trees.Add(new ReportTreeTab("Субъекты", Tree(SubjectTable)));
        // «Обязательства» (прежде «Контрагенты») — в точности копия дерева «Субъекты» (тот же справочник субъектов),
        // но выбранные из неё поля относятся к КОНТРАГЕНТУ объекта (категория «Контрагент»).
        // Свой контрагентом не бывает – ветви «Свои» нет (решение пользователя, 12.10.2026: между своими только передача и получение).
        var counterparties = Tree(SubjectTable, keyAsRoot: true);
        counterparties.WithoutOwnSide = true;
        Trees.Add(new ReportTreeTab(CounterpartyTab, counterparties));
        // «ОТПРАВИТЕЛИ (ПРИХОД)» и «ПОЛУЧАТЕЛИ (РАСХОД)» — тоже копии дерева субъектов (решение
        // пользователя, 08.09.2026): поля относятся к стороне сделки, записанной в фазе
        // (см. DealParty), — от кого объект получен и кому передан.
        Trees.Add(new ReportTreeTab("Отправители (приход)", Tree(SubjectTable, keyAsRoot: true)));
        Trees.Add(new ReportTreeTab("Получатели (расход)", Tree(SubjectTable, keyAsRoot: true)));
        // «ПОТРЕБИТЕЛИ (РАСХОД)» (решение пользователя, 05.10.2026): кто потребил объект («17. Потребить»).
        // Чужие не потребляют – их ветви в дереве нет (решение пользователя, 11.10.2026).
        var consumers = Tree(SubjectTable, keyAsRoot: true);
        consumers.WithoutOtherSide = true;
        Trees.Add(new ReportTreeTab("Потребители (расход)", consumers));
        // «СВЯЗАННЫЕ (ПОЛЕ)» (решения пользователя, 10.10.2026): субъект, связанный с объектом ссылочным полем «Свойств» (SubjectLink), –
        // по разделу на поле.
        foreach (var field in _linkFields)
        {
            Trees.Add(new ReportTreeTab(LinkedTabOf(field), Tree(SubjectTable, keyAsRoot: true)));
        }
        // «ОРУДИЯ (Ов)» И «ПРЕДМЕТЫ (Пв)» (решения пользователя, 14.10.2026): объект операции трудового воздействия. С 18.10.2026 – ВЕТВИ «Свои», «Работники», «Вещи» (LaborSides); прежде ОРУДИЯ – БЕЗ ВЕТВЕЙ:
        // все орудия трактуются как объекты (решение пользователя), раздел – само «Название» орудия. Предметы – человек (ветви групп)
        // либо вещь (ветвь «Вещи»); «Чужих» нет – предметы чужими быть не могут (решение пользователя, 14.10.2026).
        var tools = Tree(ObjectTable, keyAsRoot: true);
        tools.KeyOnly = true;
        tools.LaborSides = true;   // ветви «Свои», «Работники», «Вещи» (решение пользователя, 18.10.2026)
        Trees.Add(new ReportTreeTab(ToolsTab, tools));
        // ПРЕДМЕТЫ – ТОЖЕ БЕЗ ВЕТВЕЙ (решение пользователя, 14.10.2026, вторые; прежде «Свои», «Работники», «Вещи»): предмет – объект,
        // «Название»; в словаре – все объекты, и объекты-субъекты.
        var targets = Tree(ObjectTable, keyAsRoot: true);
        targets.KeyOnly = true;
        targets.LaborSides = true;   // ветви «Свои», «Работники», «Вещи» (решение пользователя, 18.10.2026)
        Trees.Add(new ReportTreeTab(TargetsTab, targets));
        // «ОБЪЕКТЫ» – БЕЗ ВАЛЮТЫ, ЦЕНЫ, КОЭФФИЦИЕНТОВ И ПРИЗНАКОВ, они – на вкладках «ЦЕНЫ И КОЭФФИЦИЕНТЫ» и «СЛУЖЕБНЫЕ» (решения пользователя, 06.10.2026 и 07.10.2026;
        // прежде – одна «Служебное»). Категория у них прежняя («Объект») – сохранённые отчёты не меняются.
        Trees.Add(new ReportTreeTab("Объекты", Tree(ObjectTable, scope: ObjectFieldsScope.Regular)));
        Trees.Add(new ReportTreeTab(PricesTab, Tree(ObjectTable, scope: ObjectFieldsScope.Prices)));
        Trees.Add(new ReportTreeTab(TraitsTab, Tree(ObjectTable, scope: ObjectFieldsScope.Traits)));
        Trees.Add(new ReportTreeTab("Фазы (расход)", Tree("Поля фазы", phaseSide: true)));
        Trees.Add(new ReportTreeTab("Фазы (приход)", Tree("Поля фазы", phaseSide: false)));
        Trees.Add(new ReportTreeTab("Операции", Tree("Поля операции")));
        var actions = Tree("Поля операции");
        actions.FixedFields = new[] { new FixedBranch(OperationAction.Field, OperationAction.Values) };
        Trees.Add(new ReportTreeTab("Блоки", actions));

        // ПЕРИОДЫ — дерево не из базы, а заданное намертво (см. FixedChain): такого справочника
        // нет и быть не может, промежуток вычисляется из даты движения. Ветви вложены одна в
        // другую, как год в календаре делится на кварталы, а квартал на месяцы; править их
        // нельзя ниоткуда — в этом окне вообще нет правки структуры.
        var periods = new ReportTreeTab(PeriodsTab,
            new ReferenceNavViewModel(_repo, _dialog, _shell, "", ObjectTable, () => this)
            {
                ForReport = true,
                FixedChain = CharacteristicKey.PeriodNames
            });
        // Дерево строится ЛЕНИВО, вместе с прочими (при первом показе 2-й страницы): при старте
        // программы к базе не ходим, а Project всё же читает список скрытых полей.
        Trees.Add(periods);

        // «СВОЙСТВА» – ОДНО ДЕРЕВО ВМЕСТО ПЯТИ ВКЛАДОК (решение пользователя, 07.10.2026), как «Настройка → 1. Свойства»:
        // разделы – прежние деревья вкладок (категория поля – по разделу выбранной ветви), прочие вкладки – как были.
        // «ОТНОШЕНИЯ С...» (прежде «Отношения с субъектами») – так же одной вкладкой (решение пользователя, 07.10.2026): контрагенты (прежде вкладка
        // «Обязательства»), отправители, получатели, потребители – копии дерева субъектов со своими категориями.
        ReportTreeTab Tab(string header) => Trees.Single(t => string.Equals(t.Header, header, StringComparison.Ordinal));
        ReportTreeTab Combine(string header, params (ReportTreeTab Tab, string Caption)[] sections)
        {
            var combined = new PropertiesViewModel(header, sections.Select(s => (s.Tab.Nav, s.Caption)).ToArray());
            combined.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName == nameof(PropertiesViewModel.Active))
                {
                    OnPropertyChanged(nameof(ActiveTree));
                }
            };
            var tab = new ReportTreeTab(header, combined);
            _combinedTabs.Add(tab);
            return tab;
        }

        _combinedTabs.Clear();
        var properties = Combine("Свойства",
            (Tab("Объекты"), "Объекты"), (Tab("Субъекты"), "Субъекты"), (Tab("Фазы (приход)"), "Фаза (приход)"),
            (Tab("Фазы (расход)"), "Фаза (расход)"), (Tab("Операции"), "Операции"), (Tab("Блоки"), "Блоки"), (Tab(CounterpartyTab), CounterpartyTab));
        // «КОНТРАГЕНТЫ» – В «СВОЙСТВАХ», В «ОБЪЕКТАХ» ПОД «СТАТЬЁЙ БАЛАНСА» (решение пользователя, 19.10.2026; прежде – раздел «Отношений»):
        // контрагент – свойство объекта (обязательства). Категория прежняя («Контрагент»).
        properties.Combined!.Nest(Tab(CounterpartyTab).Nav, Tab("Объекты").Nav, AL.Data.Operators.CounterpartyTreeAnchor);
        var relations = Combine("Отношения", new[]
            {
                (Tab("Отправители (приход)"), "Отправители (приход)"),
                (Tab("Получатели (расход)"), "Получатели (расход)"), (Tab("Потребители (расход)"), "Потребители (расход)")
            }.Concat(_linkFields.Select(f => (Tab(LinkedTabOf(f)), LinkedTabOf(f))))
            .Append((Tab(ToolsTab), ToolsTab)).Append((Tab(TargetsTab), TargetsTab)).ToArray());

        // Подсказки разделов – кто этот субъект (решение пользователя, 07.10.2026).
        Tab(CounterpartyTab).Nav.RootTip = AL.Services.Lang.T("Субъект по обязательству (остатки)");
        Tab("Отправители (приход)").Nav.RootTip = AL.Services.Lang.T("Субъект, от которого получено (обороты)");
        Tab("Получатели (расход)").Nav.RootTip = AL.Services.Lang.T("Субъект, которому передано (обороты)");
        Tab("Потребители (расход)").Nav.RootTip = AL.Services.Lang.T("Субъект, который потребил (обороты)");
        foreach (var field in _linkFields)
        {
            Tab(LinkedTabOf(field)).Nav.RootTip = AL.Services.Lang.T("Субъект, связанный с объектом ссылкой") + " «" + field + "»";
        }

        Tab(ToolsTab).Nav.RootTip = AL.Services.Lang.T("Орудие, которым обработан объект (акт «Начислить труд»)");
        Tab(TargetsTab).Nav.RootTip = AL.Services.Lang.T("Предмет, обработанный объектом (акт «Начислить труд»)");

        ShownTrees.Clear();
        ShownTrees.Add(properties);
        ShownTrees.Add(relations);
        foreach (var t in Trees.Where(t => CombinedTabOf(t.Nav) is null))
        {
            ShownTrees.Add(t);
        }

        // По умолчанию – «Свойства», раздел «Объекты» (с них начинают чаще).
        ShownTree = properties;
    }

    /// <summary>Перечитать деревья из базы (структура справочников могла измениться).</summary>
    private void LoadTrees()
    {
        // Разделы «Связанные (поле)» – по нынешним ссылочным полям (их узнаёт LoadCharacteristics): деревья построены для другого
        // набора – строятся заново (10.10.2026).
        if (!_linkFields.SequenceEqual(_linkTreeFields, StringComparer.Ordinal))
        {
            BuildTrees();
        }

        foreach (var t in Trees)
        {
            // Разделы общего дерева – одним заходом (выбор останется у активного раздела, см. PropertiesViewModel.Load).
            if (CombinedTabOf(t.Nav) is not null)
            {
                continue;
            }

            // Дерево, заданное намертво («Периоды»), строится ОДИН раз: перечитывать его не из
            // чего — в базе его нет, и меняться ему не с чего.
            if (t.Nav.FixedChain is { Count: > 0 })
            {
                if (t.Nav.Roots.Count == 0)
                {
                    t.Nav.Load();
                }

                continue;
            }

            t.Nav.Load();
        }

        foreach (var c in _combinedTabs)
        {
            c.Combined!.Load();
        }
    }

    public override string Title => "Остатки и обороты";

    /// <summary>
    /// Заголовок зависит от страницы: 1-я — общие параметры, 2-я — отчётная иерархия. В скобках —
    /// ИМЯ ОТЧЁТА, как и в третьем окне: настройка и отчёт — одна дорога, и на всех трёх окнах
    /// должно быть видно, что именно настраивается.
    /// </summary>
    public override string HeaderText => AL.Services.Lang.F(
        IsPage1 ? "2. Общие параметры отчета ({0})" : "3. Настроить отчетную иерархию ({0})",
        ReportNameOrNone);

    /// <summary>
    /// Имя отчёта для заголовка: набранное в поле сохранения, если такой отчёт СОХРАНЁН, иначе
    /// «без имени». Правка настроек имя гасит (см. SettingsChanged) — заголовок скажет об этом
    /// сам, без отдельного значка.
    /// </summary>
    private string ReportNameOrNone
    {
        get
        {
            // Привязанная к отчёту настройка (12.10.2026) – его название и до сохранения нового.
            var current = TextNorm.Normalize(ReportName);
            return current.Length > 0
                   && (BoundToReport
                       || SavedReportNames.Any(n => string.Equals(n, current, StringComparison.OrdinalIgnoreCase)))
                ? current
                : "без имени";
        }
    }

    /// <summary>
    /// СМЕНА ЯЗЫКА ПРИ ОТКРЫТОМ ОКНЕ. Надписи разметки перечитывает сама привязка, а вот
    /// подписи ЯРЛЫКОВ-ДЕРЕВЬЕВ и строк ИЕРАРХИИ складываются в моделях: их переводит обычный
    /// переводчик, который о языке не оповещает. Без этого правая панель и ярлыки оставались
    /// на прежнем языке до следующего захода в окно (замечено пользователем).
    /// </summary>
    public override void RefreshTexts()
    {
        base.RefreshTexts();

        foreach (var tab in Trees.Concat(ShownTrees).Distinct())
        {
            tab.RefreshTexts();
        }

        foreach (var item in Available.Concat(Chosen).Concat(ColumnChosen))
        {
            item.RefreshTexts();
        }

        OnPropertyChanged(nameof(HeaderText));
    }

    /// <summary>Глава помощи под страницу: 1-я → «первое окно», 2-я → «второе окно».</summary>
    public override string HelpTopic => IsPage1
        ? "Остатки и обороты (второе окно)"
        : "Остатки и обороты (третье окно)";

    // ==================== Страницы (Дальше / Назад) ====================

    /// <summary>Открытая страница настройки: 1 или 2.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsPage1))]
    [NotifyPropertyChangedFor(nameof(IsPage2))]
    [NotifyPropertyChangedFor(nameof(HeaderText))]
    [NotifyPropertyChangedFor(nameof(HelpTopic))]
    private int _page = 1;

    /// <summary>Вход – возврат «Назад» (MainViewModel.GoBack): при открытии оставить показанную страницу (20.10.2026).</summary>
    public bool KeepPageOnOpen { get; set; }

    public bool IsPage1 => Page == 1;

    public bool IsPage2 => Page == 2;

    [RelayCommand]
    private void Next()
    {
        if (Validate1())
        {
            Page = 2;
        }
    }

    /// <summary>
    /// «НАЗАД»: со второй страницы – на первую, с первой – в «Отчёты пользователя», первое окно пункта (12.10.2026).
    /// </summary>
    public void StepBack() => Back();   // значок «Вернуться в предыдущее окно» – тот же шаг (18.10.2026)

    [RelayCommand]
    private void Back()
    {
        if (Page == 2)
        {
            Page = 1;
            return;
        }

        BackToList?.Invoke();
    }

    /// <summary>Вернуться в «Отчёты пользователя» (назначает MainViewModel).</summary>
    public Action? BackToList { get; set; }

    // ==================== 1. Субъекты ====================

    /// <summary>Выбранные субъекты (по умолчанию — текущий).</summary>
    public ObservableCollection<SubjectChoice> SelectedSubjects { get; } = new();

    public string SubjectsText => SelectedSubjects.Count == 0
        ? "(не выбрано)"
        : string.Join(", ", SelectedSubjects.Select(s => s.Name));

    /// <summary>
    /// РАЗРЕШИТЬ ПОДСТАНОВКИ в критерии уровня: «[Текущий субъект]» заменяется именем того, кто
    /// отчёт открыл. Делается ТОЛЬКО при построении отчёта — в настройке и в сохранённом отчёте
    /// живёт сама подстановка, поэтому один и тот же отчёт у каждого показывает его собственные
    /// данные, а правка настроек одна на всех.
    /// </summary>
    private IReadOnlyList<string>? ResolveFilter(IReadOnlyList<string> values)
    {
        if (values is not { Count: > 0 })
        {
            return null;
        }

        var cur = CurrentSubjectName();
        var list = new List<string>(values.Count);
        foreach (var v in values)
        {
            if (string.Equals(v, CharacteristicKey.CurrentSubjectToken, StringComparison.Ordinal))
            {
                if (!string.IsNullOrWhiteSpace(cur))
                {
                    list.Add(cur);
                }

                continue;
            }

            list.Add(v);
        }

        return list.Count > 0 ? list : null;
    }

    /// <summary>
    /// Имя ТЕКУЩЕГО субъекта: сперва по ID, но он пуст до первого явного выбора субъекта,
    /// поэтому дальше — по имени из состояния (по умолчанию «Я сам»), и в крайнем случае — первый.
    /// </summary>
    private string? CurrentSubjectName()
    {
        if (_appState.CurrentSubjectId is int curId)
        {
            var byId = _allSubjects.FirstOrDefault(s => s.Id == curId);
            if (byId is not null)
            {
                return byId.Name;
            }
        }

        if (!string.IsNullOrWhiteSpace(_appState.CurrentSubjectName))
        {
            return _appState.CurrentSubjectName;
        }

        return _allSubjects.FirstOrDefault()?.Name;
    }

    /// <summary>
    /// Пустой отчёт получает готовый критерий иерархии «Субъект: имя = текущий субъект». Если
    /// иерархия уже задана (сеанс/сохранённый отчёт) — не трогаем. Так субъект задаётся в одном
    /// месте (иерархия 2-го окна), без отдельного выбора в 1-м, и не выходит дублирования.
    /// </summary>
    private void EnsureDefaultHierarchy()
    {
        if (Chosen.Count > 0)
        {
            return;
        }

        // Поле «Имя» субъекта (категория «Субъект»); имена полей уникальны.
        var subjectName = Available.FirstOrDefault(c =>
            string.Equals(c.Category, "Субъект", StringComparison.OrdinalIgnoreCase)
            && string.Equals(c.Name, "Имя", StringComparison.OrdinalIgnoreCase));

        if (subjectName is null)
        {
            return; // справочник субъектов ещё не готов
        }

        // ПОДСТАНОВКА, А НЕ ИМЯ. В критерий пишем «[Текущий субъект]»: отчёт покажет того, кто
        // его открыл, — и сохранённый отчёт останется общим для всех, а не отчётом того, кто его
        // настраивал (см. CharacteristicKey.CurrentSubjectToken).
        Chosen.Add(new CharacteristicItem(subjectName.Category, subjectName.Name)
        {
            FilterValues = new[] { CharacteristicKey.CurrentSubjectToken }
        });
        _autoSubject = true; // подставлен сам — при следующих открытиях следует за текущим субъектом

        // И «ОБЪЕКТ: НАЗВАНИЕ» СЛЕДОМ (просьба пользователя). Отчёт из одного субъекта — это
        // одна строка с общим итогом: смотреть в ней нечего, а первое, что спрашивают у
        // остатков, — что именно лежит. Критерия у названия нет: показываются все.
        var objectName = Available.FirstOrDefault(c =>
            string.Equals(c.Category, "Объект", StringComparison.OrdinalIgnoreCase)
            && string.Equals(c.Name, "Название", StringComparison.OrdinalIgnoreCase));

        if (objectName is not null)
        {
            Chosen.Add(new CharacteristicItem(objectName.Category, objectName.Name));
        }

        Renumber();
    }

    /// <summary>
    /// Пока субъект в иерархии — авто-умолчание, держим его фильтр равным ТЕКУЩЕМУ субъекту
    /// (по просьбе: по умолчанию — текущий субъект, а не тот, что был при первом открытии окна).
    /// Если пользователь сам задал субъекта, флаг снят и мы сюда не вмешиваемся.
    /// </summary>
    private void SyncAutoSubjectToCurrent()
    {
        if (!_autoSubject)
        {
            return;
        }

        var subj = Chosen.FirstOrDefault(c =>
            string.Equals(c.Category, "Субъект", StringComparison.OrdinalIgnoreCase)
            && string.Equals(c.Name, "Имя", StringComparison.OrdinalIgnoreCase));
        if (subj is null)
        {
            return;
        }

        // Держим подстановку: имя подставится при построении отчёта.
        subj.FilterValues = new[] { CharacteristicKey.CurrentSubjectToken };
    }

    /// <summary>
    /// Если критерий уровня «Субъект: имя» ссылается на субъекта, которого больше нет среди
    /// текущих (переименован/удалён/после очистки базы), — заменить фильтр на текущего субъекта.
    /// Фильтр, указывающий на СУЩЕСТВУЮЩЕГО субъекта, не трогаем (это осознанный выбор пользователя).
    /// </summary>
    private void RefreshStaleSubjectFilter()
    {
        var subj = Chosen.FirstOrDefault(c =>
            string.Equals(c.Category, "Субъект", StringComparison.OrdinalIgnoreCase)
            && string.Equals(c.Name, "Имя", StringComparison.OrdinalIgnoreCase));

        if (subj is null || subj.FilterValues.Count == 0)
        {
            return;
        }

        var names = new HashSet<string>(_allSubjects.Select(s => s.Name), StringComparer.CurrentCultureIgnoreCase);
        if (subj.FilterValues.Any(v => names.Contains(v)
                || string.Equals(v, CharacteristicKey.CurrentSubjectToken, StringComparison.Ordinal)))
        {
            return; // критерий указывает на существующего субъекта (или на подстановку) — не трогаем
        }

        // Субъекта, на которого настроен отчёт, больше нет — ставим подстановку: она годится
        // всякому, кто отчёт откроет.
        subj.FilterValues = new[] { CharacteristicKey.CurrentSubjectToken };
    }

    /// <summary>
    /// Вызывается при открытии окна. Подставляет текущего субъекта и заново читает
    /// доступные свойства: окно — singleton, а поля в справочниках могли добавиться
    /// уже после старта приложения (иначе новое поле в список бы не попало).
    /// </summary>
    public void OnOpened()
    {
        var wasUnchanged = _leaveSnapshot is not null && LeaveSnapshot() == _leaveSnapshot;
        // ОДНА ОБЛАСТЬ ЧТЕНИЯ (09.10.2026): скрытые поля, доп. справочники и прочие реестры читаются раз, а не в каждом разделе.
        using (_repo.ReadMemo())
        {
            LoadSubjects();
            LoadCharacteristics();
            RefreshStandards();
            RefreshUnitPicks(keepChosen: true);   // единицы могли смениться («Единицы измерения», 11.10.2026)
        }

        // Из иерархии убрать свойства, которых больше нет среди доступных.
        //
        // ТОЛЬКО ЕСЛИ СПРАВОЧНИКИ ДЕЙСТВИТЕЛЬНО ПРОЧИТАЛИСЬ. База могла на миг оказаться занятой
        // (её открыл кто-то ещё, шло резервное копирование) — тогда доступных свойств не видно
        // НИ ОДНОГО, и эта чистка вынесла бы всю настроенную иерархию со всеми допкритериями.
        // Вернуть её нечем: отмены нет, а в памяти настроек лежит она же (и будет переписана
        // очищенной). Молчаливая потеря чужой работы — худшее, что окно может сделать, поэтому
        // при неудачном чтении не трогаем ничего.
        if (!_readFailed)
        {
            var dropped = new List<string>();

            for (var i = Chosen.Count - 1; i >= 0; i--)
            {
                if (FindAvailable(Chosen[i].Name) is null)
                {
                    dropped.Add(Chosen[i].Name);
                    Chosen.RemoveAt(i);
                }
            }

            // То же для ЗАГОЛОВКА (иерархии столбцов): поле могли удалить из справочника либо
            // исключить из отчётных (служебная «Цена»), а в настройке, сделанной раньше, оно бы
            // осталось — и запрет обходился бы через старый отчёт.
            for (var i = ColumnChosen.Count - 1; i >= 0; i--)
            {
                if (FindAvailable(ColumnChosen[i].Name) is null)
                {
                    dropped.Add(ColumnChosen[i].Name);
                    ColumnChosen.RemoveAt(i);
                }
            }

            // ГОВОРИМ, ЧТО УБРАЛИ. Молчаливая чистка выглядит как «настройка сама себя испортила»:
            // пропадает уровень, а с ним — и склейка, в которую он входил. Причина же бывает
            // невинной (поле убрали из справочника) и не всегда очевидной.
            if (dropped.Count > 0)
            {
                _dialog.ShowMessage(
                    "Из отчётной иерархии убраны свойства, которых больше нет среди доступных: "
                        + string.Join(", ", dropped.Select(n => $"«{n}»")) + ". "
                        + "Проверьте настройку отчёта.");

                // ЧИСТКУ ЗАПОМИНАЕМ. Настройка теперь переживает закрытие программы, и без этой
                // строки в памяти оставалось бы прежнее, с уже несуществующим свойством: при
                // каждом запуске оно возвращалось бы в иерархию, а это сообщение — на экран.
                // Не SettingsChanged: чистка сделана не пользователем, и гасить из-за неё
                // название сохранённого отчёта не за что.
                RememberSettings();
            }
        }

        // Пустой отчёт открывается с готовым критерием «Субъект: имя = текущий субъект»:
        // субъект теперь задаётся здесь, в иерархии, а не отдельным выбором в 1-м окне.
        EnsureDefaultHierarchy();

        // Пока субъект в иерархии — авто-умолчание, держим его равным ТЕКУЩЕМУ субъекту (а не
        // тому, что был при первом открытии окна-синглтона).
        SyncAutoSubjectToCurrent();

        // Если критерий по субъекту указывает на субъекта, которого больше нет (напр. после
        // очистки базы), перенастроить его на текущего — иначе отчёт молча ничего не покажет.
        RefreshStaleSubjectFilter();

        AvailableSelected = null;
        _treesNeedLoad = true;  // деревья перечитаем при переходе на 2-ю страницу

        // ВСЕГДА С ПЕРВОЙ СТРАНИЦЫ — и при обычном входе, и когда окно открыто
        // ПРЕДЗАПОЛНЕННЫМ из сохранённого отчёта («Отчёты пользователя» → настройка).
        // Прежде предзаполненное открывалось сразу на 2-й: рассуждение было «его послали за
        // иерархией». Пользователь поправил: настройку смотрят с начала — период и субъекты
        // не менее важны, а перескок через первую страницу выглядит как сбой перехода.
        // ВОЗВРАТ «НАЗАД» – НА ТУ ЖЕ СТРАНИЦУ (замечание пользователя, 20.10.2026: из окна иерархии перешли по меню, «Вернуться в
        // предыдущее окно» вело на окно общих параметров). Вторая страница перечитывает деревья, как при обычном входе на неё.
        // Автоматические умолчания при открытии не являются пользовательской правкой.
        if (wasUnchanged) _leaveSnapshot = LeaveSnapshot();
        if (KeepPageOnOpen && Page == 2)
        {
            _treesNeedLoad = true;
            OnPageChanged(2);
        }
        else
        {
            Page = 1;
        }

        KeepPageOnOpen = false;
        Renumber();

        // И ЗАГОЛОВОК ТОЖЕ. Выше из него могли изъять поле, которого не стало в справочнике; если
        // оно было в склейке, у оставшегося напарника остался бы её номер — свойство светилось бы
        // подсвеченным и со скобкой вокруг себя одного. Перенумерация это снимает.
        RenumberColumns();
    }

    private void LoadSubjects()
    {
        _allSubjects.Clear();
        try
        {
            var table = _repo.Query($"SELECT [ID], [Имя] FROM [{SubjectTable}] ORDER BY [Имя]",
                Array.Empty<object?>());
            foreach (DataRow row in table.Rows)
            {
                if (row["ID"] is null or DBNull)
                {
                    continue;
                }

                var id = Convert.ToInt32(row["ID"]);
                var name = row["Имя"] is null or DBNull ? $"№ {id}" : row["Имя"].ToString() ?? $"№ {id}";
                _allSubjects.Add(new SubjectChoice(id, name));
            }
        }
        catch
        {
            // Справочник ещё не готов — оставляем список пустым.
        }
    }

    // ==================== 2. Период ====================

    /// <summary>Начало периода (пусто — с самого начала). Формат «дд-ММ-гггг ЧЧ:ММ».</summary>
    [ObservableProperty]
    private string _dateFromText = string.Empty;

    /// <summary>Конец периода (пусто — по текущий момент).</summary>
    [ObservableProperty]
    private string _dateToText = string.Empty;

    // ==================== Дата и время по отдельности ====================
    //
    // В разметке период задаётся календарём и полем времени — как в окнах операций.
    // Хранится он по-прежнему одной строкой «дд-мм-гггг чч:мм»: от неё зависят разбор,
    // предустановки периода и сохранённые отчёты. Эти свойства — только вид сбоку.

    /// <summary>Дата начала — для календаря.</summary>
    public DateTime? DateFrom
    {
        get => ParsePart(DateFromText)?.Date;
        set => DateFromText = Combine(value, TimeFromText, TimeSpan.Zero);
    }

    /// <summary>Время начала — «чч:мм».</summary>
    public string TimeFromText
    {
        // Даты нет — и времени нет: «00:00» в пустом периоде выглядит как заполненное
        // поле и сбивает с толку.
        get => ParsePart(DateFromText)?.ToString("HH:mm", CultureInfo.CurrentCulture) ?? string.Empty;
        set => DateFromText = Combine(DateFrom, value, TimeSpan.Zero);
    }

    /// <summary>Дата конца — для календаря.</summary>
    public DateTime? DateTo
    {
        get => ParsePart(DateToText)?.Date;
        set => DateToText = Combine(value, TimeToText, new TimeSpan(23, 59, 0));
    }

    /// <summary>Время конца — «чч:мм».</summary>
    public string TimeToText
    {
        get => ParsePart(DateToText)?.ToString("HH:mm", CultureInfo.CurrentCulture) ?? string.Empty;
        set => DateToText = Combine(DateTo, value, new TimeSpan(23, 59, 0));
    }

    private static DateTime? ParsePart(string? text)
        => DateTime.TryParseExact((text ?? string.Empty).Trim(), DateFormat,
            CultureInfo.CurrentCulture, DateTimeStyles.None, out var dt)
            ? dt
            : DateTime.TryParse(text, CultureInfo.CurrentCulture, DateTimeStyles.None, out var any) ? any : null;

    /// <summary>
    /// Собрать строку периода из даты и времени. Пустая дата — пустая строка.
    /// <paramref name="whenNoTime"/> — что ставить, если время ещё не задано: у начала
    /// периода это полночь, у конца — конец суток, иначе выбор даты «по» отсекал бы
    /// последний день.
    /// </summary>
    private static string Combine(DateTime? date, string? time, TimeSpan whenNoTime)
    {
        if (date is not DateTime d)
        {
            return string.Empty;
        }

        if (!TimeSpan.TryParse((time ?? string.Empty).Trim(), CultureInfo.CurrentCulture, out var t))
        {
            t = whenNoTime;
        }

        return d.Date.Add(t).ToString(DateFormat, CultureInfo.CurrentCulture);
    }


    /// <summary>Пресет «до 3000 года»: конец периода — 31-12-3000, начало открыто (с самого
    /// начала). Нужен, чтобы захватить плановые объекты (их срок — в будущем, вплоть до 3000).</summary>
    public const string Year3000 = "3000 г.";

    /// <summary>Пресет «По умолчанию»: тот период, с которым окно открывается впервые, —
    /// от самого начала до ТЕКУЩЕГО МОМЕНТА (конец «тикает», см. EndIsNow). Заведён по просьбе
    /// пользователя: вернуться к исходному периоду одним движением, не набирая дат.</summary>
    public const string DefaultPeriod = "По умолчанию";

    /// <summary>Быстрый выбор периода из выпадающего списка.</summary>
    public IReadOnlyList<string> PeriodPresets { get; } = new[]
    {
        Custom, DefaultPeriod, "Текущий год", "Текущий квартал", "Текущий месяц", "Текущая неделя", Year3000
    };

    [ObservableProperty]
    private string _periodPreset = Custom;

    private bool _applyingPreset;

    partial void OnPeriodPresetChanged(string value)
    {
        // Применяем только известные пресеты. «Произвольный», пусто или неизвестное
        // (например, null при пересоздании представления) — дат не трогаем.
        var known = value is "Текущий год" or "Текущий квартал" or "Текущий месяц"
            or "Текущая неделя" or Year3000 or DefaultPeriod;
        if (_loading || !known)
        {
            if (!_loading)
            {
                SettingsChanged();
            }

            return;
        }

        var now = AppClock.Now;

        // «ПО УМОЛЧАНИЮ» — ОСОБЫЙ: у него конец не задан числом, а ЖИВОЙ (текущий момент), и
        // ставится он тем же способом, что при первом открытии окна. Прочие пресеты задают
        // конкретный конец периода и потому гасят EndIsNow (см. ниже).
        if (value == DefaultPeriod)
        {
            _applyingPreset = true;
            try
            {
                DateFromText = BeginningDate;
                DateToText = now.ToString(DateFormat, CultureInfo.CurrentCulture);
            }
            finally
            {
                _applyingPreset = false;
            }

            EndIsNow = true;
            SettingsChanged();
            return;
        }

        var (from, to) = ComputePresetPeriod(value, now);

        _applyingPreset = true;
        try
        {
            // «3000 г.» — открытое начало (с самого начала): показываем как 01-01-0000, конец — 31-12-3000.
            DateFromText = from == DateTime.MinValue
                ? BeginningDate
                : from.ToString(DateFormat, CultureInfo.CurrentCulture);
            DateToText = to.ToString(DateFormat, CultureInfo.CurrentCulture);
        }
        finally
        {
            _applyingPreset = false;
        }

        EndIsNow = false; // пресет задаёт конкретный конец периода — уже не «текущий момент»
        SettingsChanged();
    }

    /// <summary>Границы периода по пресету на заданный момент (для настройки и для открытия
    /// сохранённого отчёта — пересчёт «на сейчас»). Известные пресеты: год/квартал/месяц/неделя.</summary>
    public static (DateTime From, DateTime To) ComputePresetPeriod(string preset, DateTime now)
    {
        DateTime from;
        DateTime to;

        // «ПО УМОЛЧАНИЮ» СЧИТАЕМ ДО ВЫХОДА ИЗ switch: у него конец — не конец суток, а РОВНО
        // текущий момент, поэтому общее «дотягивание до 23:59» внизу ему не подходит. Без этой
        // ветки пресет проваливался в default («Текущая неделя») и молча подменял период —
        // при открытии сохранённого отчёта и при восстановлении настройки.
        if (string.Equals(preset, DefaultPeriod, StringComparison.Ordinal))
        {
            return (DateTime.MinValue, now);
        }

        switch (preset)
        {
            case "Текущий год":
                from = new DateTime(now.Year, 1, 1);
                to = new DateTime(now.Year, 12, 31);
                break;
            case "Текущий квартал":
                from = new DateTime(now.Year, (now.Month - 1) / 3 * 3 + 1, 1);
                to = from.AddMonths(3).AddDays(-1);
                break;
            case "Текущий месяц":
                from = new DateTime(now.Year, now.Month, 1);
                to = from.AddMonths(1).AddDays(-1);
                break;
            case Year3000:
                // Открытое начало (с самого начала) до конца 3000 года — чтобы попали плановые
                // объекты. From = MinValue — сигнал «начало пустое» (см. применение выше).
                from = DateTime.MinValue;
                to = new DateTime(3000, 12, 31);
                break;
            default: // Текущая неделя (с понедельника по воскресенье)
                from = now.Date.AddDays(-(((int)now.DayOfWeek + 6) % 7));
                to = from.AddDays(6);
                break;
        }

        // Конец периода — конец последнего дня (23:59; «24:00» в формате ЧЧ:ММ не представить).
        to = to.Date.AddDays(1).AddMinutes(-1);
        return (from, to);
    }

    partial void OnDateFromTextChanged(string value)
    {
        // Календарь и поле времени показывают ту же строку с другой стороны — сообщаем им.
        OnPropertyChanged(nameof(DateFrom));
        OnPropertyChanged(nameof(TimeFromText));
        OnPropertyChanged(nameof(CanUseOpening));

        // Прежде «Остатки на начало периода» гасились и делались недоступными без даты начала.
        // По просьбе — галочку можно ставить всегда: без даты начала остаток считается от самого
        // начала (входящий = 0), а как только начало задано — считается на эту дату.

        OnDateEdited();
    }

    /// <summary>
    /// «Остатки на начало периода» доступны только когда задана ДАТА начала: без неё нет момента,
    /// на который считать входящий остаток. Пустая дата начала — галочка выключена и недоступна.
    /// </summary>
    public bool CanUseOpening => DateFrom is not null;

    partial void OnDateToTextChanged(string value)
    {
        OnPropertyChanged(nameof(DateTo));
        OnPropertyChanged(nameof(TimeToText));

        // Программное «тиканье» текущего момента (SyncEndToNow) — не правка пользователя: не сбиваем
        // пресет, не выключаем «текущий момент».
        if (_tickingEnd)
        {
            return;
        }

        // Пользователь (или пресет) задал КОНКРЕТНЫЙ конец — он больше не «текущий момент».
        if (!_loading && !_applyingPreset)
        {
            EndIsNow = false;
        }

        OnDateEdited();
    }

    /// <summary>
    /// Конец периода «по умолчанию» — ТЕКУЩИЙ МОМЕНT Системы, который тикает вместе с часами (когда
    /// установлено системное время) или показывает заданное «сейчас» (когда время произвольное). Как
    /// только пользователь задаёт конкретную дату конца или выбирает пресет — сбрасывается в false.
    /// </summary>
    public bool EndIsNow { get; private set; } = true;

    /// <summary>Идёт программное обновление конца «на сейчас» (см. <see cref="SyncEndToNow"/>).</summary>
    private bool _tickingEnd;

    /// <summary>
    /// Обновить конец периода на текущий момент, пока он в режиме «текущий момент». Вызывается по
    /// таймеру из представления — так поле «по» тикает вместе с системными часами. Значение при
    /// показе всё равно берётся живым (<c>to ?? AppClock.Now</c>), это только для вида.
    /// </summary>
    public void SyncEndToNow()
    {
        if (!EndIsNow)
        {
            return;
        }

        var now = AppClock.Now.ToString(DateFormat, CultureInfo.CurrentCulture);
        if (string.Equals(now, DateToText, StringComparison.Ordinal))
        {
            return; // в пределах минуты ничего не меняется — не дёргаем привязки
        }

        _tickingEnd = true;
        try
        {
            DateToText = now;
        }
        finally
        {
            _tickingEnd = false;
        }
    }

    private void OnDateEdited()
    {
        if (_loading || _applyingPreset)
        {
            return;
        }

        // Ручная правка сбрасывает пресет на «Произвольный».
        _periodPreset = Custom;
        OnPropertyChanged(nameof(PeriodPreset));
        SettingsChanged();
    }

    // ==================== 3. Числовые поля ====================

    [ObservableProperty]
    private bool _useQuantity;

    [ObservableProperty]
    private bool _useMass;

    [ObservableProperty]
    private bool _useSum;

    // Объём, длина, площадь (этап 6 «новых измерителей», 02.10.2026) – как масса.
    [ObservableProperty]
    private bool _useVolume;

    [ObservableProperty]
    private bool _useLength;

    [ObservableProperty]
    private bool _useArea;

    /// <summary>
    /// Числовое поле «Стоимость» — как прочие поля. Считается как ИЗМЕРИТЕЛЬ объекта
    /// (количество, масса или номинал — смотря чем объект задан) × ЦЕНА из «Справочника
    /// объектов»; основная валюта берётся по номиналу.
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CostOptionsEnabled))]
    private bool _useCost;

    /// <summary>
    /// Числовое поле «Рабочее время» — труд, вложенный в объекты. Такое же числовое поле
    /// отчёта, как количество, масса и номинал: складывается по остаткам и оборотам.
    /// </summary>
    [ObservableProperty]
    private bool _useWorkTime;

    /// <summary>Числовые поля «Потребленное время» (Пв) и «Отработанное время» (Ов) – накопители Труда (14.10.2026).</summary>
    [ObservableProperty]
    private bool _useConsumed;

    /// <summary>См. <see cref="UseConsumed"/>.</summary>
    [ObservableProperty]
    private bool _useSpent;


    /// <summary>
    /// Числовое поле «Износ» (решение пользователя, 01.10.2026): под «Рабочим временем»; только
    /// остатки фактических объектов, зарезервированных необязательством (см. WearRule).
    /// </summary>
    [ObservableProperty]
    private bool _useWear;

    /// <summary>Стоимость с учётом износа (решение пользователя, 01.10.2026; см. WearRule).</summary>
    [ObservableProperty]
    private bool _useCostWear;


    /// <summary>Эталон и момент цены нужны «Стоимости».</summary>
    public bool CostOptionsEnabled => UseCost;

    /// <summary>
    /// В ЧЁМ ПОКАЗЫВАТЬ «РАБОЧЕЕ ВРЕМЯ»: false — в натуральном измерителе (само время),
    /// true — в стоимостном (время × «Цена рабочего времени за единицу», см.
    /// «Цена рабочего времени за единицу» в «Параметрах системы»). Пара радиокнопок под самим полем; вторая половина пары —
    /// <see cref="WorkInNatural"/>. По умолчанию натуральный: так было до этой настройки.
    ///
    /// НЕ ПУТАТЬ С <see cref="UseWorkCost"/>: тот прибавляет труд К СТОЛБЦУ «Стоимость», а
    /// этот меняет измеритель у САМОГО столбца «Рв». Столбцы разные — и настройки разные.
    /// </summary>
    [ObservableProperty]
    private bool _workInMoney;

    /// <summary>Вторая радиокнопка пары: «Рв» в натуральном измерителе (значение по умолчанию).
    /// Своего поля не держит — это обратная сторона <see cref="WorkInMoney"/>.</summary>
    public bool WorkInNatural
    {
        get => !WorkInMoney;
        set
        {
            // Снятие отметки приходит от самой группы радиокнопок — на него не реагируем,
            // иначе выбор тут же отменялся бы (тот же приём, что у пары цены).
            if (value)
            {
                WorkInMoney = false;
            }
        }
    }

    /// <summary>
    /// Считать стоимость С УЧЁТОМ ТРУДА: к стоимости прибавляется рабочее время, умноженное
    /// на «Цену рабочего времени за единицу» («Параметры системы»). По умолчанию НЕТ: труд и
    /// цена — разные вещи, и складывать их следует только когда так задумано. Осмысленно
    /// вместе со «Стоимостью»; цена труда не задана — флажок ничего не меняет.
    /// </summary>
    [ObservableProperty]
    private bool _useWorkCost;

    /// <summary>
    /// На какой момент брать цену: false — на ТЕКУЩИЙ момент Системы, true — на КОНЕЦ ПЕРИОДА
    /// отчёта. Пара радиокнопок; вторая половина пары — <see cref="PriceAtNow"/>.
    /// </summary>
    [ObservableProperty]
    private bool _priceAtPeriodEnd;

    /// <summary>
    /// На какой момент брать КОЭФФИЦИЕНТЫ ПЕРЕВОДА: false — на текущий момент Системы, true — на
    /// конец периода отчёта. Сохраняется отдельно в каждом отчёте.
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(FactorAtNow))]
    private bool _factorAtPeriodEnd = UserSettings.Current.FactorAtPeriodEnd;

    public bool FactorAtNow
    {
        get => !FactorAtPeriodEnd;
        set { if (value) FactorAtPeriodEnd = false; }
    }

    partial void OnFactorAtPeriodEndChanged(bool value) => SettingsChanged();

    /// <summary>Вторая радиокнопка пары: цена на текущий момент Системы (значение по умолчанию).
    /// Отдельного поля не держит — это обратная сторона <see cref="PriceAtPeriodEnd"/>.</summary>
    public bool PriceAtNow
    {
        get => !PriceAtPeriodEnd;
        set
        {
            // Снятие отметки приходит от самой группы радиокнопок (её ставит вторая кнопка) —
            // на него не реагируем, иначе выбор тут же отменялся бы.
            if (value)
            {
                PriceAtPeriodEnd = false;
            }
        }
    }

    /// <summary>
    /// СЧИТАТЬ ЛИ КОЭФФИЦИЕНТАМИ ВООБЩЕ. Снят — «Количество» и «Масса» берутся такими, какие в
    /// базе. Сохраняется отдельно в каждом отчёте.
    /// </summary>
    [ObservableProperty]
    private bool _useFactors = UserSettings.Current.UseFactors;

    partial void OnUseFactorsChanged(bool value) => SettingsChanged();

    partial void OnUseQuantityChanged(bool value) => SettingsChanged();

    partial void OnUseMassChanged(bool value) => SettingsChanged();

    partial void OnUseSumChanged(bool value) => SettingsChanged();

    partial void OnUseVolumeChanged(bool value) => SettingsChanged();

    // ==================== Единицы отчёта (решение пользователя, 06.10.2026) ====================

    /// <summary>Выбор единицы по измерителю (кроме номинала) – лениво, при первом показе вкладки: к базе при старте не ходим.</summary>
    private Dictionary<int, ReportUnitPick>? _unitPicks;

    private Dictionary<int, ReportUnitPick> UnitPicks => _unitPicks ??= BuildUnitPicks();

    /// <summary>Единицы сохранённого отчёта (ключ измерителя → ключ единицы), пока списки не построены; null – текущие.</summary>
    private IReadOnlyDictionary<string, int>? _pendingUnitIds;

    /// <summary>Поставить единицы (null – текущие): построены списки – сразу, нет – при построении.</summary>
    private void ApplyUnitIds(IReadOnlyDictionary<string, int>? ids)
    {
        _pendingUnitIds = ids;
        if (_unitPicks is null)
        {
            return;
        }

        foreach (var pick in _unitPicks.Values.Concat(UserMeasureChoices.Select(c => c.Unit).OfType<ReportUnitPick>()))
        {
            pick.SelectById(ids is not null && ids.TryGetValue(AL.Data.ReportMeasure.Key(pick.Measure), out var id) ? id : null);
        }
    }

    private Dictionary<int, ReportUnitPick> BuildUnitPicks()
    {
        IReadOnlyList<AL.Data.MeasureUnit> units;
        try { units = _repo.GetMeasureUnits(); }
        catch { units = Array.Empty<AL.Data.MeasureUnit>(); }

        var picks = new Dictionary<int, ReportUnitPick>();
        foreach (var m in AL.Data.Measures.All.Where(m => !m.IsMoney).Append(AL.Data.Measures.Time))   // время – единица «Трудового времени» (11.10.2026)
        {
            var pick = new ReportUnitPick(m, units);
            if (_pendingUnitIds is { } ids && ids.TryGetValue(AL.Data.ReportMeasure.Key(m), out var id))
            {
                pick.SelectById(id);
            }

            pick.PropertyChanged += (_, _) => SettingsChanged();
            picks[m.Code] = pick;
        }

        return picks;
    }

    /// <summary>
    /// ПЕРЕЧИТАТЬ СПИСКИ ЕДИНИЦ (11.10.2026): окно – одиночка, а единицы меняются («Единицы измерения», очистка базы).
    /// Прежде списки строились раз за сеанс и после очистки держали удалённые единицы. keepChosen – оставить выбранные
    /// (если они ещё есть); иначе – текущие, после очистки это основные.
    /// </summary>
    private void RefreshUnitPicks(bool keepChosen)
    {
        if (_unitPicks is null)
        {
            return;
        }

        var pending = _pendingUnitIds;
        if (keepChosen)
        {
            _pendingUnitIds = _unitPicks.Values.Where(p => p.Selected is not null)
                .ToDictionary(p => AL.Data.ReportMeasure.Key(p.Measure), p => p.Selected!.Unit.Id);
        }

        _unitPicks = BuildUnitPicks();
        _pendingUnitIds = pending;
        RefreshProfitUnit(keepChosen);
        OnPropertyChanged(nameof(QtyUnit));
        OnPropertyChanged(nameof(MassUnit));
        OnPropertyChanged(nameof(VolumeUnit));
        OnPropertyChanged(nameof(LengthUnit));
        OnPropertyChanged(nameof(AreaUnit));
        OnPropertyChanged(nameof(WorkUnit));
    }

    /// <summary>
    /// БАЗА ОЧИЩЕНА: единицы заведены заново (прежние ключи ушли) – у всех измерителей, и у пользовательских полей, текущие
    /// (основные) единицы; единицы прежней настройки забываются (её и саму очистка сбрасывает – LastReportSetup).
    /// </summary>
    private void OnDatabaseCleared()
    {
        _pendingUnitIds = null;
        RefreshUnitPicks(keepChosen: false);
        foreach (var pick in UserMeasureChoices.Select(c => c.Unit).OfType<ReportUnitPick>())
        {
            pick.Reset();
        }
    }

    public ReportUnitPick QtyUnit => UnitPicks[AL.Data.Measures.Qty.Code];

    public ReportUnitPick MassUnit => UnitPicks[AL.Data.Measures.Mass.Code];

    public ReportUnitPick VolumeUnit => UnitPicks[AL.Data.Measures.Volume.Code];

    public ReportUnitPick LengthUnit => UnitPicks[AL.Data.Measures.Length.Code];

    public ReportUnitPick AreaUnit => UnitPicks[AL.Data.Measures.Area.Code];

    /// <summary>Единица «Трудового времени» (решение пользователя, 11.10.2026) – ярлык «Время» «Единиц измерения».</summary>
    public ReportUnitPick WorkUnit => UnitPicks[AL.Data.Measures.Time.Code];

    /// <summary>Ключ единицы «Прибыли/Убытка» в сохранённом отчёте (у «Трудового времени» – «time»).</summary>
    public const string ProfitUnitKey = "profit";

    /// <summary>Ключи единиц «Отработанного времени» и «Потребленного времени» в сохранённом отчёте (14.10.2026).</summary>
    public const string SpentUnitKey = "spent";

    /// <summary>См. <see cref="SpentUnitKey"/>.</summary>
    public const string ConsumedUnitKey = "consumed";

    /// <summary>Свои списки единиц времени: «Прибыль/Убыток» (11.10.2026), Ов и Пв (14.10.2026) – по ключу.</summary>
    private readonly Dictionary<string, ReportUnitPick> _timePicks = new();

    /// <summary>Единицы сохранённого отчёта, пока списки не построены.</summary>
    private readonly Dictionary<string, int?> _pendingTimeUnitIds = new();

    private ReportUnitPick TimePick(string key)
    {
        if (!_timePicks.TryGetValue(key, out var pick))
        {
            IReadOnlyList<AL.Data.MeasureUnit> units;
            try { units = _repo.GetMeasureUnits(); }
            catch { units = Array.Empty<AL.Data.MeasureUnit>(); }

            pick = new ReportUnitPick(AL.Data.Measures.Time, units);
            if (_pendingTimeUnitIds.TryGetValue(key, out var id) && id is int unitId)
            {
                pick.SelectById(unitId);
            }

            pick.PropertyChanged += (_, _) => SettingsChanged();
            _timePicks[key] = pick;
        }

        return pick;
    }

    /// <summary>Единица «Прибыли/Убытка» (решение пользователя, 11.10.2026) – своя, тоже единица времени.</summary>
    public ReportUnitPick ProfitUnit => TimePick(ProfitUnitKey);

    /// <summary>Единица «Отработанного времени» (решение пользователя, 14.10.2026) – своя единица времени.</summary>
    public ReportUnitPick SpentUnit => TimePick(SpentUnitKey);

    /// <summary>Единица «Потребленного времени» (решение пользователя, 14.10.2026) – своя единица времени.</summary>
    public ReportUnitPick ConsumedUnit => TimePick(ConsumedUnitKey);

    private static readonly (string Key, string Property)[] TimePickKeys =
    {
        (ProfitUnitKey, nameof(ProfitUnit)), (SpentUnitKey, nameof(SpentUnit)), (ConsumedUnitKey, nameof(ConsumedUnit)),
    };

    /// <summary>Поставить единицы своих списков времени (нет ключа – текущая).</summary>
    private void ApplyProfitUnitId(IReadOnlyDictionary<string, int>? ids)
    {
        foreach (var (key, _) in TimePickKeys)
        {
            _pendingTimeUnitIds[key] = ids is not null && ids.TryGetValue(key, out var id) ? id : null;
            if (_timePicks.TryGetValue(key, out var pick))
            {
                pick.SelectById(_pendingTimeUnitIds[key]);
            }
        }
    }

    /// <summary>Единицы перечитаны («Единицы измерения», очистка базы) – свои списки времени строятся заново.</summary>
    private void RefreshProfitUnit(bool keepChosen)
    {
        foreach (var (key, property) in TimePickKeys)
        {
            if (!_timePicks.TryGetValue(key, out var pick))
            {
                continue;
            }

            _pendingTimeUnitIds[key] = keepChosen ? pick.Selected?.Unit.Id : null;
            _timePicks.Remove(key);
            OnPropertyChanged(property);
        }
    }

    /// <summary>Выбранные единицы своих списков времени – для сохранения отчёта.</summary>
    private IEnumerable<KeyValuePair<string, int>> ChosenTimeUnitIds()
        => TimePickKeys.Select(k => (k.Key, Pick: TimePick(k.Key)))
            .Where(k => k.Pick.Selected is not null)
            .Select(k => new KeyValuePair<string, int>(k.Key, k.Pick.Selected!.Unit.Id));

    /// <summary>«Прибыль/Убыток» (решение пользователя, 11.10.2026): прирост Труда за промежуток, только обороты.</summary>
    [ObservableProperty]
    private bool _useProfit;

    partial void OnUseProfitChanged(bool value) => SettingsChanged();

    /// <summary>Выбранные единицы по коду измерителя (для параметров отчёта).</summary>
    public IReadOnlyDictionary<int, AL.Data.MeasureUnit> ChosenUnits()
        => UnitPicks.Values.Where(p => p.Selected is not null).ToDictionary(p => p.Measure.Code, p => p.Selected!.Unit);

    partial void OnUseLengthChanged(bool value) => SettingsChanged();

    partial void OnUseAreaChanged(bool value) => SettingsChanged();

    partial void OnUseCostChanged(bool value) => SettingsChanged();

    partial void OnUseWorkTimeChanged(bool value) => SettingsChanged();

    partial void OnUseConsumedChanged(bool value) => SettingsChanged();

    partial void OnUseSpentChanged(bool value) => SettingsChanged();

    partial void OnUseWearChanged(bool value) => SettingsChanged();

    /// <summary>
    /// «ЧИСЛО ОДНОИМЕННЫХ ОБЪЕКТОВ (КУЧ)» (решение пользователя, 12.10.2026): одно название – один объект, независимо от прочего.
    /// </summary>
    [ObservableProperty]
    private bool _useNameCount;

    partial void OnUseNameCountChanged(bool value) => SettingsChanged();

    partial void OnUseCostWearChanged(bool value) => SettingsChanged();

    partial void OnUseWorkCostChanged(bool value) => SettingsChanged();


    // «ЦЕНА РАБОЧЕГО ВРЕМЕНИ ЗА ЕДИНИЦУ» ПЕРЕЕХАЛА в «Параметры системы» (решение пользователя,
    // 30.09.2026; с 16.09.2026 была здесь): с 10.10.2026 общей цены нет вовсе.

    partial void OnWorkInMoneyChanged(bool value)
    {
        OnPropertyChanged(nameof(WorkInNatural));
        SettingsChanged();
    }

    /// <summary>
    /// НЕ ПОКАЗЫВАТЬ НУЛИ В ЯЧЕЙКАХ (по умолчанию нет). Отличается от «не показывать строки
    /// с нулевыми значениями»: там убирается ВСЯ строка, здесь — только нулевые ячейки.
    /// </summary>
    [ObservableProperty]
    private bool _hideZeroValues = true;   // по умолчанию да (решение пользователя, 21.10.2026)

    partial void OnHideZeroValuesChanged(bool value) => SettingsChanged();

    /// <summary>«Не показывать ветви с пустым значением» (решение пользователя, 12.10.2026; Shift+Пробел в окне отчёта).</summary>
    [ObservableProperty]
    private bool _hideEmptyBranches = true;   // по умолчанию да (решение пользователя, 21.10.2026)

    partial void OnHideEmptyBranchesChanged(bool value) => SettingsChanged();

    partial void OnPriceAtPeriodEndChanged(bool value)
    {
        OnPropertyChanged(nameof(PriceAtNow));
        SettingsChanged();
    }

    // ==================== 3а. Иконочные фильтры (как на панели операций) ====================
    //
    // Те же значковые отборы, что в списках объектов: Тип, Составной, Сложный, Плановый,
    // Количество. «Плановый» здесь ЗАМЕНЯЕТ прежний параметр «Строить Остатки-обороты по»
    // (объекты в наличии / плановые): пусто — оба мира, «нет» — фактические, «да» — плановые.
    // Пункты списков — те же типы, что у панели операций (не дублируем записи).

    // ПУНКТЫ – ТЕ ЖЕ, ЧТО У СПИСКОВ ОБЪЕКТОВ, С ПОДПИСЯМИ в раскрытом списке (решение пользователя,
    // 02.10.2026: прежде подпись была только у «Пл»).
    public IReadOnlyList<CurrentObjectsViewModel.IconChoice> CompositeChoices { get; } = CurrentObjectsViewModel.Choices(0);

    public IReadOnlyList<CurrentObjectsViewModel.IconChoice> ComplexChoices { get; } = CurrentObjectsViewModel.Choices(1);

    /// <summary>
    /// Пункты отбора «Рз» — те же, что в списках объектов (решение пользователя, 12.09.2026):
    /// все, свободные, зарезервированные. Подписи здесь не нужны: отбор показан одними значками.
    /// </summary>
    public IReadOnlyList<CurrentObjectsViewModel.ReserveChoice> ReserveChoices { get; } =
        CurrentObjectsViewModel.ReserveChoice.All(withText: true);

    /// <summary>
    /// Пункты отбора «Пл» — ТЕ ЖЕ, ЧТО В СПИСКАХ ОБЪЕКТОВ (решение пользователя): «Все»,
    /// «Фактический», «Плановый», «Обязательство», «Необязательство». Прежде здесь стояла
    /// двоичная тройка значков (да/нет/все), и один и тот же отбор на разных экранах выглядел
    /// и работал по-разному.
    /// </summary>
    public IReadOnlyList<CurrentObjectsViewModel.PlannedChoice> PlannedChoices { get; } = PlannedList;

    /// <summary>Пункты «Пл» – и для строки состояния отчёта (BalanceReportStatus, 19.10.2026).</summary>
    public static readonly IReadOnlyList<CurrentObjectsViewModel.PlannedChoice> PlannedList =
        new List<CurrentObjectsViewModel.PlannedChoice>
        {
            new(null, "Все"),
            new(CurrentObjectsViewModel.PlannedActual, "Фактический"),
            new(CurrentObjectsViewModel.PlannedAny, "Плановый"),
            new(CurrentObjectsViewModel.PlannedObligation, "Обязательство"),
            new(CurrentObjectsViewModel.PlannedNotObligation, "Необязательство"),
            // ПРОСРОЧЕННОЕ и НЕ ПРОСРОЧЕННОЕ (решение пользователя, 16.09.2026): «Не просроченное»
            // заменило прежнюю галочку «Считать без просроченных» — отбор один и тот же, а место
            // ему на панели отборов, рядом с остальными.
            new(CurrentObjectsViewModel.PlannedOverdue, "Просроченное"),
            new(CurrentObjectsViewModel.PlannedNotOverdue, "Не просроченное"),
            // ПОЛОЖИТЕЛЬНОЕ и ОТРИЦАТЕЛЬНОЕ (решение пользователя, 03.10.2026) – как в списках объектов.
            new(CurrentObjectsViewModel.PlannedPositive, "Положительный"),
            new(CurrentObjectsViewModel.PlannedNegative, "Отрицательный")
        };

    public IReadOnlyList<CurrentObjectsViewModel.ObjectTypeChoice> ObjectTypeChoices { get; } = ObjectTypeList;

    public static readonly IReadOnlyList<CurrentObjectsViewModel.ObjectTypeChoice> ObjectTypeList =
        // Измерители по перечню; «КРОМЕ ДЕНЕЖНЫХ» НУЖЕН И В ОТЧЁТЕ (решение пользователя): пункт был
        // только у операций, а отбирать «всё, кроме денег» в отчёте требуется не реже.
        new[] { new CurrentObjectsViewModel.ObjectTypeChoice(null, "Все") }
            .Concat(AL.Data.Measures.All.Select(m => new CurrentObjectsViewModel.ObjectTypeChoice(m.Code,
                ObjectTraitFields.TextOf(ObjectTraitFields.KindFormat, m.Format))))
            .Append(new CurrentObjectsViewModel.ObjectTypeChoice(AL.Data.Measures.AbstractCode, ObjectTraitFields.TextOf(ObjectTraitFields.KindFormat, AL.Data.ObjectTraits.AbstractFormat)))   // абстрактный (04.10.2026)
            .Append(new CurrentObjectsViewModel.ObjectTypeChoice(AL.Data.Measures.SubjectCode, ObjectTraitFields.TextOf(ObjectTraitFields.KindFormat, AL.Data.ObjectTraits.SubjectFormat)))   // субъектный (05.10.2026)
            .Concat(CurrentObjectsViewModel.ExceptChoices())
            .ToList();

    public IReadOnlyList<CurrentObjectsViewModel.QuantityChoice> QuantityChoices { get; } = QuantityList;

    public static readonly IReadOnlyList<CurrentObjectsViewModel.QuantityChoice> QuantityList =
        new List<CurrentObjectsViewModel.QuantityChoice>
        {
            // Набор — тот же, что в списках объектов, включая «< 0» (отрицательное
            // количество бывает у обязательств), «≥ 0», «> 0» и «0 ≤ К ≤ 1»
            // (решение пользователя, 16.09.2026).
            new(null, string.Empty), new("<0", "< 0"), new(">=0", "≥ 0"), new(">0", "> 0"),
            new("=1", "= 1"), new("0..1", "0…1"), new("<=1", "≤ 1"), new(">1", "> 1")
        };

    [ObservableProperty]
    private bool? _filterComposite;

    [ObservableProperty]
    private bool? _filterComplex;

    /// <summary>Мир отчёта: пусто — оба, false — фактические, true — плановые. По умолчанию
    /// ПУСТО, как и прочие отборы (решение пользователя, 09.09.2026).</summary>
    [ObservableProperty]
    private int? _filterPlanned;

    [ObservableProperty]
    private int? _filterObjectType;

    /// <summary>Отбор «Рз»: код ObjectReserve.Filter… (пусто – все; «О»/«Н» – с 01.10.2026).</summary>
    [ObservableProperty]
    private int? _filterReserve;

    [ObservableProperty]
    private string? _filterQuantity;
    [ObservableProperty] private bool? _filterSubjectLink;
    public IReadOnlyList<CurrentObjectsViewModel.SubjectLinkFilterChoice> SubjectLinkFilterChoices { get; } = new[]
    {
        new CurrentObjectsViewModel.SubjectLinkFilterChoice(null, "Все"),
        new CurrentObjectsViewModel.SubjectLinkFilterChoice(false, "Не связано"),
        new CurrentObjectsViewModel.SubjectLinkFilterChoice(true, "Связано")
    };
    partial void OnFilterSubjectLinkChanged(bool? value) => SettingsChanged();

    /// <summary>Считать БЕЗ просроченных плановых объектов (плановая дата раньше текущего момента).
    /// Имеет смысл, когда в отчёт попадают плановые объекты (мир «оба» или «плановые»).</summary>
    [ObservableProperty]
    private bool _excludeOverdue;

    partial void OnExcludeOverdueChanged(bool value) => SettingsChanged();

    /// <summary>
    /// СЧИТАТЬ ПЛАНОВЫЕ ОБЪЕКТЫ ПО МОМЕНТУ НАСТУПЛЕНИЯ (решение пользователя, 10.09.2026).
    ///
    /// По умолчанию (false) плановый объект попадает в отчёт с того дня, как ЗАПИСАН: план,
    /// заведённый в августе на октябрь, виден и в сентябрьском отчёте. Со второй опцией
    /// считается по СРОКУ: показываются только плановые с моментом наступления не позже
    /// текущего — то есть те, чей срок уже подошёл (по сути просроченные).
    /// </summary>
    [ObservableProperty]
    private bool _plannedByArrival;

    partial void OnPlannedByArrivalChanged(bool value) => SettingsChanged();

    /// <summary>
    /// Принимать во внимание МОМЕНТ РЕГИСТРАЦИИ операции наравне с моментом самой операции:
    /// движение попадает в отчёт по позднейшему из двух. Операцию могли записать задним
    /// числом — до момента записи о ней никто не знал, и отчёт «на тот день» её показывать
    /// не должен. По умолчанию НЕТ: обычный отчёт считает по моменту операции.
    /// </summary>
    [ObservableProperty]
    private bool _useRegistrationMoment;

    partial void OnUseRegistrationMomentChanged(bool value) => SettingsChanged();

    /// <summary>
    /// ЭТАЛОН СТОИМОСТИ — денежный объект, по цене которого пересчитывается «Стоимость».
    /// Пусто — основная валюта из «Параметров системы»: отчёт считается как прежде.
    ///
    /// ПОЧЕМУ ОБЪЕКТ, А НЕ ВАЛЮТА. Одну валюту могут нести несколько объектов («Доллар» и
    /// «Доллар США»), и цены у них разные — коэффициент пересчёта оказывался неопределённым,
    /// Система брала первый попавшийся по порядку справочника. У ОБЪЕКТА цена всегда одна,
    /// и выбор эталона задаёт коэффициент однозначно.
    ///
    /// Валюта эталона при этом работает как прежде: ПО НОМИНАЛУ идут ВСЕ объекты этой валюты,
    /// а не один только эталон — доллар остаётся долларом, каким объектом его ни назови.
    /// </summary>
    /// <remarks>
    /// Тип с вопросом НЕ для красоты: выпадающее меню связано через SelectedValue, и в тот
    /// миг, когда выбранного эталона в списке не оказалось (объект удалили, список перечитали),
    /// оно записывает сюда null. Объявить поле непустым значило бы солгать о нём.
    /// </remarks>
    [ObservableProperty]
    private string? _reportStandard = string.Empty;

    partial void OnReportStandardChanged(string? value)
    {
        OnPropertyChanged(nameof(HasReportStandard));
        SettingsChanged();
    }

    /// <summary>Эталон выбран – значку «Посмотреть цену» рядом со списком есть что показать (решение пользователя, 11.10.2026).</summary>
    public bool HasReportStandard => !string.IsNullOrWhiteSpace(ReportStandard);

    /// <summary>«Посмотреть цену» эталона: «Цены и коэффициенты» на записи выбранного денежного объекта; с Ctrl – правка.</summary>
    [RelayCommand]
    private void OpenStandardPrice()
    {
        if (HasReportStandard)
        {
            (System.Windows.Application.Current?.MainWindow?.DataContext as MainViewModel)?.OpenObjectPrice(
                ReportStandard!.Trim(), edit: System.Windows.Input.Keyboard.Modifiers.HasFlag(System.Windows.Input.ModifierKeys.Control));
        }
    }

    /// <summary>
    /// Список для выпадающего меню эталонов — названия денежных объектов. ПЕРВАЯ строка
    /// пустая — «основная валюта»: так выбор «считать как раньше» делается тем же меню,
    /// без отдельного флажка.
    /// </summary>
    public IReadOnlyList<StandardChoice> Standards
    {
        get
        {
            _standards ??= LoadStandards();
            return _standards.Value.Items;
        }
    }

    private (IReadOnlyList<StandardChoice> Items, IReadOnlyDictionary<string, string> Currencies)? _standards;

    /// <summary>
    /// ЭТАЛОН СОХРАНЁННОГО ОТЧЁТА – если он всё ещё денежный объект; иначе пусто (основная валюта).
    ///
    /// Открыто наружу: список сохранённых отчётов строит отчёт НАПРЯМУЮ, минуя эту страницу,
    /// и подбор эталона нужен ему тот же самый — двух разных правил здесь быть не должно.
    /// </summary>
    public string StandardOf(SavedReport report)
    {
        var standard = (report.ReportStandard ?? string.Empty).Trim();
        if (standard.Length > 0)
        {
            // ЭТАЛОН МОГ ПЕРЕСТАТЬ БЫТЬ ДЕНЬГАМИ — объект переименовали, удалили или сняли с
            // него «Валюту». Проверяем ОБЯЗАТЕЛЬНО, и вот почему: валюта такого эталона пуста,
            // отчёт считался бы в основной (по номиналу пошли бы рубли), а цена у объекта
            // осталась бы прежней — и всё немонетарное молча делилось бы на 90. Хуже ошибки
            // не придумаешь: числа правдоподобны, а сказать о подмене некому.
            // Не нашли — перечитываем список: денежный объект могли завести только что, а
            // список живёт от первого показа страницы настройки.
            if (CurrencyOfStandard(standard).Length > 0)
            {
                return standard;
            }

            _standards = LoadStandards();
            return CurrencyOfStandard(standard).Length > 0 ? standard : string.Empty;
        }

        return string.Empty;
    }

    /// <summary>
    /// ВАЛЮТА ЭТАЛОНА — то, что уходит в отчёт как «валюта отчёта»: по номиналу берутся все
    /// объекты этой валюты. Эталон не выбран (или неизвестен) — пусто, то есть основная.
    /// </summary>
    public string CurrencyOfStandard(string? standard)
    {
        var wanted = (standard ?? string.Empty).Trim();
        if (wanted.Length == 0)
        {
            return string.Empty;
        }

        _standards ??= LoadStandards();
        var map = _standards.Value.Currencies;
        return map.TryGetValue(wanted, out var currency) ? currency : string.Empty;
    }

    /// <summary>
    /// Перечитать список эталонов. Экран настройки живёт всю сессию, а денежный объект могли
    /// завести только что — иначе он не появился бы в списке до перезапуска. Зовётся при
    /// входе на страницу, рядом с обновлением списка сохранённых отчётов.
    /// </summary>
    private void RefreshStandards()
    {
        // ЧИТАЕМ ВЫБОР ДО того, как сообщим виду о новом списке. Порядок существенный:
        // выпадающее меню связано с ReportStandard двусторонне, и, не найдя прежнего значения
        // в новом списке, оно тут же запишет туда пустоту — проверять было бы уже нечего,
        // и об исчезнувшем эталоне мы не сказали бы никогда.
        var wanted = (ReportStandard ?? string.Empty).Trim();

        _standards = LoadStandards();
        OnPropertyChanged(nameof(Standards));

        // Эталон могли переименовать, удалить или перестать считать деньгами (снять «Валюту») —
        // тогда выбор молча слетел бы в пустой (то есть в основную валюту), и отчёт сменил бы
        // смысл незаметно. Говорим об этом.
        if (wanted.Length > 0 && !_standards.Value.Items.Any(c =>
                string.Equals(c.Name, wanted, StringComparison.CurrentCultureIgnoreCase)))
        {
            // СБРОС НЕ ДОЛЖЕН ГАСИТЬ НАЗВАНИЕ ОТЧЁТА. Правка настроек гасит название (отчёт
            // перестал быть тем, что сохранён), но здесь настройку правит не пользователь, а
            // Система — и гасить нечего: иначе сразу за советом «сохраните заново» поле имени
            // оказывалось бы пустым, а сохранение заводило бы ВТОРОЙ отчёт вместо замены.
            var wasLoading = _loading;
            _loading = true;
            ReportStandard = string.Empty;
            _loading = wasLoading;

            _dialog.ShowMessage(
                $"Объекта «{wanted}» больше нет среди денежных – стоимость будет считаться "
                + "в основной валюте. Выберите эталон заново, если нужен другой.");
        }
    }

    // ПРЕДУПРЕЖДЕНИЯ О НЕСОВПАДЕНИИ ОСНОВНОЙ ВАЛЮТЫ ЗДЕСЬ БОЛЬШЕ НЕТ (было в прошлом круге).
    // Оно сравнивало основную валюту из «Параметров системы» со словарём — но теперь вписанное
    // там значение САМО дописывается в словарь, и сверка сходилась бы всегда. Сравнивать же с
    // валютами, проставленными объектам, нельзя: база, где основная валюта «Рубль», а на руках
    // одна валюта иностранная, совершенно законна, и «проверьте написание» было бы ложной
    // тревогой. Отличить опечатку от честного отсутствия рублёвой наличности Система не может,
    // а гадать за пользователя не вправе.


    /// <summary>
    /// Эталоны — денежные объекты справочника (у кого проставлена «Валюта»). Читаем СРАЗУ и
    /// названия для меню, и карту «название → валюта»: валюта нужна на каждом построении
    /// отчёта, а второе чтение стоило бы ещё одного обращения к базе. Первая строка ПУСТАЯ:
    /// это «основная валюта», выбор «считать как раньше».
    /// </summary>
    private (IReadOnlyList<StandardChoice> Items, IReadOnlyDictionary<string, string> Currencies) LoadStandards()
    {
        var items = new List<StandardChoice> { new(string.Empty, string.Empty) };
        var map = new Dictionary<string, string>(StringComparer.CurrentCultureIgnoreCase);
        try
        {
            foreach (var st in _repo.GetPriceStandards())
            {
                // ТОЛЬКО НАЗВАНИЕ ОБЪЕКТА, без валюты в скобках (по просьбе пользователя):
                // если валюту важно видеть в списке, её указывают в самом названии объекта —
                // это решает пользователь, а не Система.
                items.Add(new StandardChoice(st.Name, st.Name));
                map[st.Name] = st.Currency;
            }
        }
        catch
        {
            // справочник недоступен — остаётся только «основная валюта»
        }

        return (items, map);
    }

    /// <summary>
    /// ЦЕНА ВАЛЮТЫ ОТЧЁТА в основной валюте — делитель для пересчёта стоимости.
    ///
    /// Цены в базе выражены в основной валюте, а цена объекта-валюты и говорит, сколько за её
    /// единицу дают в основной. Значит, чтобы выразить сумму в учётной валюте, её надо на эту
    /// цену РАЗДЕЛИТЬ. Отдаём саму цену, а не 1/цену: деление точнее (900 ÷ 90 — ровно 10,
    /// тогда как 900 × (1/90) — 9,999…).
    ///
    /// Валюта не выбрана или совпадает с основной — 1 (отчёт как прежде). Цены нет (или нет
    /// самого объекта такой валюты) — NULL: цена НЕИЗВЕСТНА. Отчёт всё равно строится:
    /// объекты самой валюты отчёта идут по номиналу (им пересчёт не нужен), а прочие покажут
    /// «?» — не ноль. Ноль означал бы «ничего не стоит», а мы не знаем, сколько это стоит.
    /// Записанный пользователем ноль — другое дело: он приходит числом и даёт нулевую
    /// стоимость честно.
    /// </summary>
    private decimal? ReportStandardPrice(DateTime? periodEnd)
        // Момент цены — тот же, что у «Стоимости»: конец периода либо текущий момент Системы.
        // Конец периода приходит уже разобранным: разбирать его второй раз значило бы ещё раз
        // спросить часы, и цена взялась бы на другую минуту, чем сам отчёт.
        => StandardPriceFor(ReportStandard, PriceAtPeriodEnd ? periodEnd : null);

    /// <summary>
    /// Цена ЗАДАННОГО эталона на заданный момент — тем же правилом, что и для текущей
    /// настройки. Нужна ещё и списку сохранённых отчётов: он строит отчёт напрямую, минуя эту
    /// страницу, а цена обязана читаться заново (курс меняется).
    /// <paramref name="periodEnd"/> = null — цена на текущий момент Системы.
    /// </summary>
    public decimal? StandardPriceFor(string? standard, DateTime? periodEnd)
    {
        var wanted = (standard ?? string.Empty).Trim();
        if (wanted.Length == 0)
        {
            return 1m;
        }

        // Эталон В ОСНОВНОЙ ВАЛЮТЕ: пересчитывать не во что. Его собственная цена может быть
        // записана (основную валюту меняют, и вчерашняя цена никуда не девается), но пока
        // валюта основная, роли она не играет — рубль стоит рубль.
        var main = (UserSettings.Current.MainCurrency ?? string.Empty).Trim();
        if (string.Equals(CurrencyOfStandard(wanted), main, StringComparison.CurrentCultureIgnoreCase))
        {
            return 1m;
        }

        try
        {
            // null — цена неизвестна (эталона нет либо цена ему не задана): пересчитывать не
            // через что, и отчёт покажет «?». Записанный ноль приходит числом — это цена,
            // объявленная нулевой.
            return _repo.GetStandardPrice(wanted, periodEnd ?? AppClock.Now);
        }
        catch
        {
            // Не прочли цену — она для нас неизвестна. Отчёт должен строиться.
            return null;
        }
    }

    partial void OnFilterCompositeChanged(bool? value) => SettingsChanged();

    partial void OnFilterComplexChanged(bool? value) => SettingsChanged();

    partial void OnFilterPlannedChanged(int? value) => SettingsChanged();

    partial void OnFilterObjectTypeChanged(int? value) => SettingsChanged();

    partial void OnFilterQuantityChanged(string? value) => SettingsChanged();

    /// <summary>Очистить только отбор объектов, сохранив период, иерархию и остальные параметры отчёта.</summary>
    [RelayCommand]
    private void ResetObjectFilters()
    {
        var wasLoading = _loading;
        _loading = true;
        try
        {
            FilterObjectType = null;
            FilterComposite = null;
            FilterComplex = null;
            FilterPlanned = null;
            FilterReserve = null;
            FilterQuantity = null;
            FilterSubjectLink = null;
        }
        finally
        {
            _loading = wasLoading;
        }
        SettingsChanged();
    }

    // ==================== 4. Остатки / обороты ====================

    [ObservableProperty]
    private bool _useOpening;

    [ObservableProperty]
    private bool _useTurnover;

    [ObservableProperty]
    private bool _useClosing = true;

    partial void OnUseOpeningChanged(bool value) => SettingsChanged();

    // ВКЛАДКА «ПЕРИОДЫ» БОЛЬШЕ НЕ ТУХНЕТ. Она гасла при выключенных оборотах, пока у
    // промежутков не было остатков; теперь остаток считается на границы промежутка, и
    // ведомость по месяцам без оборотов — законный отчёт.
    partial void OnUseTurnoverChanged(bool value) => SettingsChanged();

    partial void OnUseClosingChanged(bool value) => SettingsChanged();

    /// <summary>
    /// Считать обороты нарастающим итогом (решение пользователя, 21.09.2026): только у отчётов с
    /// промежутками (вкладка «Периоды»), по умолчанию нет. См. BalanceReportParams.TurnoverCumulative.
    /// </summary>
    [ObservableProperty]
    private bool _turnoverCumulative;

    partial void OnTurnoverCumulativeChanged(bool value) => SettingsChanged();

    /// <summary>
    /// Не показывать строки с пустым значением характеристики («(не задано)»). По
    /// умолчанию ДА. Нули в числовых полях показываются. Сохраняется вместе с отчётом.
    /// </summary>
    [ObservableProperty]
    private bool _hideEmpty = true;

    partial void OnHideEmptyChanged(bool value) => SettingsChanged();

    /// <summary>
    /// Не показывать строки, где ВСЕ числовые показатели нулевые (по всем показываемым столбцам —
    /// остатки/обороты). По умолчанию НЕТ. Проверяется при подсчёте строки (см. BalanceReportViewModel).
    /// </summary>
    [ObservableProperty]
    private bool _hideZeroRows = true;

    partial void OnHideZeroRowsChanged(bool value) => SettingsChanged();

    // ==================== 4а. Какие обороты ====================

    /// <summary>Обороты развёрнутые (приход/расход раздельно). false — свёрнутые (нетто).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(TurnoverCollapsed))]
    private bool _turnoverExpanded = true;

    /// <summary>Обратное <see cref="TurnoverExpanded"/> — для радиокнопки «Свёрнутые».</summary>
    public bool TurnoverCollapsed
    {
        get => !TurnoverExpanded;
        set => TurnoverExpanded = !value;
    }

    [ObservableProperty]
    private bool _turnoverIncome = true;

    [ObservableProperty]
    private bool _turnoverExpense = true;

    /// <summary>
    /// ОБЕ СТОРОНЫ ОБОРОТА СНЯТЬ НЕЛЬЗЯ: развёрнутые обороты без прихода и без расхода — пустое
    /// место, показывать нечего. Снимая последнюю, пользователь получает обратно ту, что снял
    /// прежде: выбор переключается сам, и запрещать ничего не приходится.
    /// </summary>
    partial void OnTurnoverIncomeChanged(bool value)
    {
        if (!value && !TurnoverExpense)
        {
            TurnoverExpense = true;
        }

        SettingsChanged();
    }

    partial void OnTurnoverExpenseChanged(bool value)
    {
        if (!value && !TurnoverIncome)
        {
            TurnoverIncome = true;
        }

        SettingsChanged();
    }

    // ==================== 5. Свойства и порядок ====================

    /// <summary>Доступные свойства (имена уникальны, категория скрыта).</summary>
    public ObservableCollection<CharacteristicItem> Available { get; } = new();

    /// <summary>Выбранные свойства по порядку — иерархия СТРОК.</summary>
    public ObservableCollection<CharacteristicItem> Chosen { get; } = new();

    /// <summary>Свойства, ВЫНЕСЕННЫЕ В ЗАГОЛОВОК (перекрёстный отчёт) — иерархия СТОЛБЦОВ, не
    /// больше двух. Пусто — обычный отчёт.</summary>
    public ObservableCollection<CharacteristicItem> ColumnChosen { get; } = new();

    [ObservableProperty]
    private CharacteristicItem? _availableSelected;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(MoveUpCommand), nameof(MoveDownCommand))]
    private CharacteristicItem? _chosenSelected;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(MoveUpCommand), nameof(MoveDownCommand))]
    private CharacteristicItem? _columnSelected;

    /// <summary>Максимум свойств в заголовке перекрёстного отчёта.</summary>
    private const int MaxColumns = 2;

    /// <summary>Добавить выбранный в дереве лист в иерархию СТОЛБЦОВ (заголовок), не более двух.</summary>
    /// <summary>Какая иерархия сейчас активна для стрелок ▶◀▲▼: false — строки (верх), true —
    /// столбцы (низ). Ставится по фокусу/выбору в соответствующем списке. Так нижнее окно
    /// заполняется теми же кнопками и тем же перетаскиванием, что и верхнее.</summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(MoveUpCommand), nameof(MoveDownCommand))]
    private bool _columnsActive;

    /// <summary>Вынести выбранный в дереве лист в СТОЛБЦЫ (заголовок), не более двух. Общий код и
    /// для стрелки ▶ (когда активны столбцы), и для перетаскивания листа в нижнее окно.</summary>
    public void AddColumnFromName(string? fieldName, IReadOnlyList<string>? values = null)
    {
        if (string.IsNullOrWhiteSpace(fieldName))
        {
            _dialog.ShowMessage("Выберите поле (лист) в дереве.");
            return;
        }

        var item = FindAvailable(ActiveCategory(), fieldName);
        if (item is null)
        {
            _dialog.ShowMessage(UnavailableFieldMessage(fieldName, "заголовка"));
            return;
        }

        var vals = values is { Count: > 0 } ? values : System.Array.Empty<string>();

        // УЖЕ В ЗАГОЛОВКЕ — значит, пользователь задаёт (или снимает) ФИЛЬТР УРОВНЯ, ровно как
        // в строках: перетащил выбранные значения словаря — фильтр, перетащил сам лист — снял.
        // Прежде выбранные значения тут молча пропадали, и отчёт считался по всем.
        // Связка фаз в заголовке — как и в строках: расходное поле задаёт критерий той же связки.
        // ИЩЕМ ДО ПРОВЕРКИ ПРЕДЕЛА: расходная половина связки по категории и имени не совпадает
        // с самим уровнем, и общая проверка «уже есть?» её не узнаёт — при полном заголовке
        // критерий не удалось бы ни задать, ни снять.
        var linkedColumn = CharacteristicKey.IsExpenseSide(item.Category)
            ? ColumnChosen.FirstOrDefault(
                c => c.IsLinkedPhase
                     && string.Equals(c.LinkedCategory, item.Category, StringComparison.Ordinal)
                     && string.Equals(c.LinkedExpenseName, fieldName, StringComparison.OrdinalIgnoreCase))
            : null;

        var already = linkedColumn ?? ColumnChosen.FirstOrDefault(
            c => string.Equals(c.Category, item.Category, StringComparison.Ordinal)
                 && string.Equals(c.Name, item.Name, StringComparison.OrdinalIgnoreCase));

        // ПРЕДЕЛ — только когда свойство и правда ДОБАВЛЯЕТСЯ.
        if (already is null && ColumnLevelCount() >= MaxColumns)
        {
            _dialog.ShowMessage($"В заголовок можно вынести не больше {MaxColumns} свойств.");
            return;
        }

        if (already is not null)
        {
            if (already.FilterNegated != _addingNegated) { already.FilterValues = Array.Empty<string>(); }
            already.FilterNegated = _addingNegated;
            already.FilterValues = already.IsLinkedPhase && vals.Count > 0
                ? WithoutSideValues(already.FilterValues, fieldName, already)
                    .Concat(vals).Distinct(StringComparer.CurrentCulture).ToList()
                : vals;
            SettingsChanged();
            return;
        }

        // Одно и то же свойство нельзя держать и в строках, и в полях-столбцах одновременно.
        if (Contains(Chosen, item))
        {
            _dialog.ShowMessage("Это свойство уже используется в отчётной иерархии.");
            return;
        }

        if (PeriodsWouldSplit(item, toColumns: true))
        {
            return;
        }

        ColumnChosen.Add(new CharacteristicItem(item.Category, item.Name) { FilterValues = vals, FilterNegated = _addingNegated });
        RenumberColumns();
        SettingsChanged();
    }

    public void RemoveColumnItem(CharacteristicItem item)
    {
        ColumnChosen.Remove(item);
        if (ReferenceEquals(ColumnSelected, item))
        {
            ColumnSelected = null;
        }

        RenumberColumns();
        SettingsChanged();
    }

    private void RenumberColumns()
    {
        RenumberOne(ColumnChosen);
    }

    /// <summary>
    /// Гуляние по «Отчётной иерархии» (правое окно) синхронизирует ЛЕВОЕ окно: открывает вкладку
    /// того справочника, из которого свойство, и делает активным его лист в дереве. Так сразу
    /// видно, откуда критерий, и можно тут же поправить его фильтр в словаре.
    /// </summary>
    partial void OnChosenSelectedChanged(CharacteristicItem? value)
    {
        if (_loading || value is null)
        {
            return;
        }

        SyncTreeToChosen(value);
    }

    private void SyncTreeToChosen(CharacteristicItem item)
    {
        foreach (var tab in CandidateTabs(item.Category))
        {
            var node = FindNode(tab.Nav.Roots, item.Name);
            if (node is null)
            {
                continue;
            }

            if (!ReferenceEquals(ActiveTree, tab))
            {
                ActiveTree = tab; // переключить вкладку слева на нужный справочник
            }

            // Снять прежнее выделение во ВСЕХ деревьях-вкладках и выделить нужный лист. Выделение
            // (IsSelectedNode) связано с TreeViewItem.IsSelected, поэтому дерево само его подсветит;
            // Selected заодно грузит словарь листа (как при щелчке по нему).
            foreach (var t in Trees)
            {
                ClearTreeSelection(t.Nav.Roots);
            }

            // Показать текущий фильтр уровня выделением в словаре (представление применит его при
            // выборе ветви). Пусто — словарь без выделения.
            tab.Nav.PendingValueSelection = item.FilterValues is { Count: > 0 }
                ? item.FilterValues
                : System.Array.Empty<string>();

            // Раздел общего дерева – выбор через него: раздел становится активным, у прочих выбор снят.
            if (CombinedTabOf(tab.Nav) is { Combined: { } combined })
            {
                combined.Select(node);
                return;
            }

            node.IsSelectedNode = true;
            tab.Nav.Selected = node;
            return;
        }
    }

    /// <summary>Вкладки-кандидаты для категории свойства (для фаз без стороны — обе фазовые).</summary>
    private IEnumerable<ReportTreeTab> CandidateTabs(string category)
    {
        var cat = category ?? string.Empty;

        if (cat.StartsWith("Контрагент", StringComparison.OrdinalIgnoreCase))
        {
            return Trees.Where(t => string.Equals(t.Header, CounterpartyTab, StringComparison.Ordinal));
        }

        if (CharacteristicKey.LinkFieldOf(cat) is { } linkField)
        {
            return Trees.Where(t => string.Equals(t.Header, LinkedTabOf(linkField), StringComparison.Ordinal));
        }

        if (CharacteristicKey.IsLaborCategory(cat, tool: true) || CharacteristicKey.IsLaborCategory(cat, tool: false))
        {
            var laborTab = CharacteristicKey.IsLaborCategory(cat, tool: true) ? ToolsTab : TargetsTab;
            return Trees.Where(t => string.Equals(t.Header, laborTab, StringComparison.Ordinal));
        }

        // «Период» — своя вкладка с деревом, заданным намертво: без этой ветки гуляние по
        // иерархии не подсвечивало бы промежуток в левом окне.
        if (string.Equals(cat, CharacteristicKey.PeriodCategory, StringComparison.Ordinal))
        {
            return Trees.Where(t => string.Equals(t.Header, PeriodsTab, StringComparison.Ordinal));
        }

        if (cat.StartsWith("Субъект", StringComparison.OrdinalIgnoreCase))
        {
            return Trees.Where(t => t.Header.StartsWith("Субъект", StringComparison.OrdinalIgnoreCase));
        }

        if (cat.StartsWith("Объект", StringComparison.OrdinalIgnoreCase))
        {
            return Trees.Where(t => t.Header.StartsWith("Объект", StringComparison.OrdinalIgnoreCase)
                                     || t.Header is PricesTab or TraitsTab);
        }

        if (cat.StartsWith("Операц", StringComparison.OrdinalIgnoreCase))
        {
            return Trees.Where(t => t.Header.StartsWith("Операц", StringComparison.OrdinalIgnoreCase));
        }

        if (cat.StartsWith("Фаза", StringComparison.OrdinalIgnoreCase))
        {
            // Сторона — по подписи; для допсправочников фаз путь без стороны, тогда пробуем обе.
            if (cat.Contains("расход", StringComparison.OrdinalIgnoreCase))
            {
                return Trees.Where(t => t.Header.Contains("расход", StringComparison.OrdinalIgnoreCase));
            }

            if (cat.Contains("приход", StringComparison.OrdinalIgnoreCase))
            {
                return Trees.Where(t => t.Header.Contains("приход", StringComparison.OrdinalIgnoreCase));
            }

            return Trees.Where(t => t.Header.StartsWith("Фаз", StringComparison.OrdinalIgnoreCase));
        }

        return Enumerable.Empty<ReportTreeTab>();
    }

    private static ObjectHistoryNode? FindNode(IEnumerable<ObjectHistoryNode> nodes, string name)
    {
        foreach (var n in nodes)
        {
            if (n.NavKind != 0 && string.Equals(n.Name, name, StringComparison.OrdinalIgnoreCase))
            {
                return n;
            }

            var found = FindNode(n.Children, name);
            if (found is not null)
            {
                return found;
            }
        }

        return null;
    }

    private static void ClearTreeSelection(IEnumerable<ObjectHistoryNode> nodes)
    {
        foreach (var n in nodes)
        {
            n.IsSelectedNode = false;
            ClearTreeSelection(n.Children);
        }
    }

    /// <summary>
    /// Собираемый список доступных свойств (LoadCharacteristics): показанный <see cref="Available"/> меняется, только если новый
    /// отличается (09.10.2026) – прежде он очищался и наполнялся по элементу при каждом заходе в окно, и каждое добавление
    /// извещало привязанные списки.
    /// </summary>
    private List<CharacteristicItem> _collected = new();

    private void LoadCharacteristics()
    {
        _collected = new List<CharacteristicItem>();

        // Ссылочные поля «Свойств объектов» – разделы «Связанные (поле)» (10.10.2026).
        try { _linkFields = _repo.GetObjectLinkFields().ToList(); }
        catch { /* база недоступна – прежний набор */ }

        _readFailed = false;

        // Все свойства с их категориями; имена по условию уникальны, но на всякий
        // случай убираем повторы имён, оставляя первое вхождение.
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        void Add(string category, string name)
        {
            if (!string.IsNullOrWhiteSpace(name) && seen.Add(name))
            {
                _collected.Add(new CharacteristicItem(category, name));
            }
        }

        // Порядок: Имя + свойства субъекта, затем Название + свойства объекта,
        // затем фазы и операции. Дубли имён между справочниками запрещены при добавлении
        // (см. проверку добавления поля), поэтому категория однозначна.
        foreach (var name in SubjectCharacteristics())
        {
            Add("Субъект", name);
        }

        // «Обязательства» — те же поля субъекта, но категория «Контрагент» (в отчёте резолвятся
        // на контрагента объекта). Имена СОВПАДАЮТ с «Субъект» намеренно, поэтому добавляем МИМО
        // дедупликации по имени (ключ столбца в отчёте квалифицированный — «Контрагент: Имя»).
        foreach (var name in SubjectCharacteristics())
        {
            if (!string.IsNullOrWhiteSpace(name))
            {
                _collected.Add(new CharacteristicItem(CharacteristicKey.CounterpartyCategory, name));
            }
        }

        // «Отправители»/«Получатели» — те же поля субъекта, свои категории (см. DealParty).
        foreach (var name in SubjectCharacteristics())
        {
            if (!string.IsNullOrWhiteSpace(name))
            {
                _collected.Add(new CharacteristicItem(CharacteristicKey.SenderCategory, name));
                _collected.Add(new CharacteristicItem(CharacteristicKey.ReceiverCategory, name));
                _collected.Add(new CharacteristicItem(CharacteristicKey.ConsumerCategory, name));
                foreach (var field in _linkFields)
                {
                    _collected.Add(new CharacteristicItem(CharacteristicKey.LinkedCategoryOf(field), name));
                }
            }
        }

        // Ветвь «Вещи» раздела «Предметы (Пв)» (14.10.2026): в справочнике субъектов её нет; «Орудия (Ов)» – только «Название».
        _collected.Add(new CharacteristicItem(CharacteristicKey.ToolCategory, "Название"));   // орудие – объект, только название
        _collected.Add(new CharacteristicItem(CharacteristicKey.TargetCategory, "Название"));   // предмет – объект, только название (14.10.2026)
        // «ТИПАЖ» орудия и предмета (19.10.2026): группа субъекта либо «Вещи».
        _collected.Add(new CharacteristicItem(CharacteristicKey.ToolCategory, AL.Data.SubjectSide.KindTitle));
        _collected.Add(new CharacteristicItem(CharacteristicKey.TargetCategory, AL.Data.SubjectSide.KindTitle));

        // ПЕРИОДЫ — свойства не справочника, а самого движения; они заданы Системой
        // (год, квартал, месяц, неделя, день, час).
        // Добавляем МИМО дедупликации по имени: поле с названием «Месяц» никто не мешает завести
        // и в справочнике, а это разные свойства (ключ столбца в отчёте квалифицированный —
        // «Период: Месяц»). Выбор из вкладки «Периоды» приходит со своей категорией и потому
        // не путается с одноимённым чужим полем.
        foreach (var name in CharacteristicKey.PeriodNames)
        {
            _collected.Add(new CharacteristicItem(CharacteristicKey.PeriodCategory, name));
        }

        // СЛУЖЕБНЫЕ СВОЙСТВА ОБЪЕКТА (решение пользователя, 12.09.2026): «Фт», «Сч», «Вщ» и
        // «Рз». Столбцами справочника они не приходят (Фт/Сч/Вщ спрятаны, «Рз» — поле объекта),
        // поэтому добавляем их прямо здесь — как «Тип (раздел баланса)».
        foreach (var trait in new[]
        {
            AL.Data.ObjectTraits.Format,
            AL.Data.ObjectTraits.Structure,
            AL.Data.ObjectTraits.Matter,
            AL.Data.ObjectPlanned.ShortName,   // «Пл» — под «Вщ» (решение пользователя, 19.09.2026)
            AL.Data.ObjectReserve.ShortName
        })
        {
            // «Рз» — ВСЕГДА, и при выключенном резервировании (решение пользователя, 19.09.2026;
            // прежде при выключенном его не предлагали).
            Add("Объект", trait);
        }

        foreach (var name in ReadColumns(ObjectTable))
        {
            // «ЦЕНА» — ТОЖЕ ХАРАКТЕРИСТИКА (решение пользователя). Прежде она отсюда
            // выбрасывалась как «денежное значение, а не признак»; но группировать по ней
            // осмысленно — «что у нас по такой-то цене» — и в отчёт она идёт ТЕКСТОМ, наравне
            // с прочими свойствами, а НЕ числовым измерителем (числовая её роль — отдельная,
            // через «Стоимость»).

            Add("Объект", name);
        }

        // «ТИП ОБЪЕКТА» — СЛУЖЕБНОЕ СВОЙСТВО ОБЪЕКТА (решение пользователя, 10.09.2026): вещь
        // либо обязательство (положительное — обещано получить, отрицательное — отдать).
        // Столбца в справочнике у него нет, значение выводится из самого объекта (см.
        // ObjectKind), но уровнем иерархии оно стои́т наравне с прочими — ради отчётов свойство
        // и заведено.
        // «МЕСТО ХРАНЕНИЯ» (11.10.2026) – поле самого объекта (столбец «Объектов»), уровнем иерархии – наравне с прочими.
        Add("Объект", _repo.StorageColumn);

        Add(AL.Data.ObjectKind.Category, AL.Data.ObjectKind.Field);

        // «ХАРАКТЕР ИСПОЛЬЗОВАНИЯ» – так же (решение пользователя, 10.10.2026; см. ObjectUsage).
        Add(AL.Data.ObjectKind.Category, AL.Data.ObjectUsage.Field);

        // «ОПЕРАТОРЫ» – так же (регистрация, 24.10.2026).
        if (AL.Data.Operators.SignInEnabled)
            Add(AL.Data.ObjectKind.Category, AL.Data.Operators.Field);

        try
        {
            // Приход и расход — разные наборы свойств, и в пути это должно быть видно:
            // «Фаза (расход): Основание» ни с чем не спутаешь.
            //
            // ОБЕ ФАЗОВЫЕ КАТЕГОРИИ ИДУТ МИМО ОБЩЕЙ ДЕДУПЛИКАЦИИ ПО ИМЕНИ (как «Контрагент» и
            // «Период»), отсеиваясь только внутри себя. Одинаковых имён программа завести не
            // даёт (проверка при добавлении поля идёт по ВСЕМ справочникам разом), но база —
            // обычный файл Access, и правят её и снаружи; отсев по имени в этом случае молча
            // съедал бы свойство. Причины две. Первая: имя поля у прихода и
            // расхода нередко одно и то же («Основание»), и общий отсев оставлял бы лишь ту фазу,
            // что читается первой. Вторая: имя фазового поля может совпасть с именем свойства
            // объекта, и тогда фазовое не попадало бы в список вовсе, а поиск по категории (он
            // больше не откатывается на поиск по одному имени) отвечал бы отказом — выбор с
            // фазовой вкладки просто не срабатывал бы. Ключ столбца в отчёте у фаз
            // квалифицированный («Фаза (расход): Основание»), спутать их негде.
            AddPhase(isExpense: true, category: "Фаза (расход)");
            AddPhase(isExpense: false, category: "Фаза (приход)");

            void AddPhase(bool isExpense, string category)
            {
                foreach (var f in _repo.GetPhaseFields(isExpense))
                {
                    if (!string.IsNullOrWhiteSpace(f.Name)
                        && !_collected.Any(c => string.Equals(c.Category, category, StringComparison.Ordinal)
                                               && string.Equals(c.Name, f.Name, StringComparison.OrdinalIgnoreCase)))
                    {
                        _collected.Add(new CharacteristicItem(category, f.Name));
                    }
                }
            }
        }
        catch
        {
            // Таблицы фаз ещё нет ЛИБО она не прочиталась. Второе — беда: пропали бы все
            // свойства фаз разом, а чистка иерархии сочла бы их удалёнными.
            _readFailed = true;
        }

        try
        {
            // Общий порядок служебных свойств: №, тип преобразования, кем выполнено.
            Add(AL.Data.OperationAction.Category, AL.Data.OperationAction.Field);
            Add(AL.Data.OperationAction.Category, AL.Data.OperationNumber.Field);
            Add(AL.Data.OperationAction.Category, AL.Data.OperationTransform.Field);
            // «Кем выполнено» (решение пользователя, 15.10.2026).
            Add(AL.Data.OperationAction.Category, AL.Data.OperationKind.Field);

            foreach (var f in _repo.GetOperationFields())
            {
                if (!string.Equals(f.Name, "Комментарий", StringComparison.OrdinalIgnoreCase)
                    && !AL.Data.OperationAction.IsService(f.Name))
                {
                    Add("Операция", f.Name);
                }
            }


        }
        catch
        {
            // То же и для операций: пусто здесь может значить и «не прочиталось».
            _readFailed = true;
        }

        AddExtraReferenceFields();

        // Тот же набор (категории и имена по порядку) – прежние элементы остаются; иначе – замена.
        if (Available.Count != _collected.Count
            || Available.Zip(_collected).Any(p => p.First.Category != p.Second.Category || p.First.Name != p.Second.Name))
        {
            Available.Clear();
            foreach (var item in _collected)
            {
                Available.Add(item);
            }
        }

        LoadUserMeasures();
    }

    /// <summary>
    /// ПОЛЬЗОВАТЕЛЬСКИЕ ИЗМЕРИТЕЛИ – числовые поля ОБЪЕКТОВ (решение пользователя, 05.10.2026): поля
    /// субъектов, фаз, операций не предлагаются. Отмеченные остаются отмеченными при перечитывании.
    /// </summary>
    public ObservableCollection<UserMeasureChoice> UserMeasureChoices { get; } = new();

    /// <summary>Есть ли что предложить (иначе список с заголовком не показывается).</summary>
    public bool HasUserMeasures => UserMeasureChoices.Count > 0;

    private void LoadUserMeasures()
    {
        var was = UserMeasureChoices.Where(c => c.IsChecked)
            .Select(c => CharacteristicKey.ColumnKey(c.Category, c.Name)).ToHashSet();
        // Выбранные единицы полей – тоже: список строится при каждом входе (11.10.2026; прежде выбор терялся).
        var wasUnits = UserMeasureChoices.Where(c => c.Unit?.Selected is not null)
            .GroupBy(c => CharacteristicKey.ColumnKey(c.Category, c.Name))
            .ToDictionary(g => g.Key, g => g.First().Unit!.Selected!.Unit.Id);
        UserMeasureChoices.Clear();
        try
        {
            IReadOnlyList<AL.Data.MeasureUnit> units;
            try { units = _repo.GetMeasureUnits(); }
            catch { units = Array.Empty<AL.Data.MeasureUnit>(); }

            foreach (var k in _repo.GetObjectNumericFields())
            {
                var m = _repo.UserMeasureKeyOf(k) is { } key ? AL.Data.Measures.UserOf(key) : null;
                var item = new UserMeasureChoice(k.Category, k.Name)
                {
                    IsChecked = was.Contains(CharacteristicKey.ColumnKey(k.Category, k.Name)),
                    Unit = m is null ? null : new ReportUnitPick(m, units)
                };
                if (item.Unit is { } pick)
                {
                    if (wasUnits.TryGetValue(CharacteristicKey.ColumnKey(k.Category, k.Name), out var kept))
                    {
                        pick.SelectById(kept);
                    }
                    else if (_pendingUnitIds is { } ids && ids.TryGetValue(AL.Data.ReportMeasure.Key(m!), out var uid))
                    {
                        pick.SelectById(uid);
                    }

                    pick.PropertyChanged += (_, _) => SettingsChanged();
                }

                item.Changed += SettingsChanged;
                UserMeasureChoices.Add(item);
            }
        }
        catch
        {
            // не прочиталось – список пуст
        }

        OnPropertyChanged(nameof(HasUserMeasures));
    }

    /// <summary>Отмеченные пользовательские измерители – ключами отчёта.</summary>
    private List<CharacteristicKey> CheckedUserMeasures()
        => UserMeasureChoices.Where(c => c.IsChecked).Select(c => new CharacteristicKey(c.Category, c.Name)).ToList();

    /// <summary>Отметить пользовательские измерители сохранённого отчёта (каких полей уже нет – пропускаются).</summary>
    private void CheckUserMeasures(IEnumerable<SavedUserMeasure>? saved)
    {
        var keys = (saved ?? Enumerable.Empty<SavedUserMeasure>())
            .Select(s => CharacteristicKey.ColumnKey(s.Category, s.Name)).ToHashSet();
        foreach (var c in UserMeasureChoices)
        {
            c.IsChecked = keys.Contains(CharacteristicKey.ColumnKey(c.Category, c.Name));
        }
    }

    /// <summary>
    /// Свойства ДОПОЛНИТЕЛЬНЫХ СПРАВОЧНИКОВ — наравне с остальными, полным путём:
    /// «Субъект: Город: Регион». Путь строится от владельца связи, поэтому справочники
    /// второго и следующих уровней встают на место сами.
    /// </summary>
    private void AddExtraReferenceFields()
    {
        List<ExtraReference> links;
        try
        {
            links = _repo.GetExtraReferences().ToList();
        }
        catch
        {
            // Реестра допсправочников ещё нет ЛИБО он не прочитался — во втором случае пропали
            // бы все поля допсправочников сразу.
            _readFailed = true;
            return;
        }

        foreach (var link in links)
        {
            var path = PathOf(link, links, 0);

            foreach (var column in ReadColumns(link.TableName, markFailure: false))
            {
                // Ключевой столбец повторяет поле-владельца — он уже есть в списке.
                if (string.Equals(column, link.Field, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                _collected.Add(new CharacteristicItem(path, column));
            }
        }
    }

    /// <summary>
    /// Путь до справочника: «Субъект: Город» или, для вложенного, «Субъект: Город: Регион».
    /// Глубина ограничена — на случай, если реестр окажется зациклен.
    /// </summary>
    internal static string PathOf(ExtraReference link, List<ExtraReference> all, int depth)
    {
        if (depth > 10)
        {
            return link.Field;
        }

        var owner = all.FirstOrDefault(
            r => string.Equals(r.TableName, link.OwnerTable, StringComparison.OrdinalIgnoreCase));

        if (owner is not null)
        {
            return $"{PathOf(owner, all, depth + 1)}: {link.Field}";
        }

        // Владелец — обычный справочник или список свойств.
        var head = link.OwnerTable switch
        {
            SubjectTable => "Субъект",
            ObjectTable => "Объект",
            AL.Data.ObjectStorage.Table => "Объект",   // зависимая ветвь «Места хранения» (11.10.2026)
            "Поля фазы" => "Фаза",
            "Поля операции" => "Операция",
            _ => link.OwnerTable
        };

        return $"{head}: {link.Field}";
    }

    /// <summary>
    /// СВОЙСТВА СУБЪЕКТА ДЛЯ ОТЧЁТА: столбцы справочника без служебных («Группа», прежний «Свой»,
    /// индивидуальные настройки — прежде «Свой» просачивался сюда свойством) и ВЕТВИ ГРУПП «Свои»,
    /// «Чужие», «Работники» сразу за «Именем» (30.09.2026): значение ветви — имя субъекта этой
    /// группы, у прочих пусто (см. отчёт). «Цена Рв» — обычный столбец, остаётся.
    /// </summary>
    private IReadOnlyList<string> SubjectCharacteristics()
    {
        var names = ReadColumns(SubjectTable)
            .Where(n => !AL.Data.SubjectSide.IsServiceColumn(n) && !AL.Data.SubjectSettings.IsSettingColumn(n))
            .ToList();

        var at = names.FindIndex(n => string.Equals(n, "Имя", StringComparison.OrdinalIgnoreCase)) + 1;
        names.InsertRange(at, AL.Data.SubjectSide.Titles.Prepend(AL.Data.SubjectSide.KindTitle));   // «Типаж» (19.10.2026)
        return names;
    }

    /// <param name="markFailure">
    /// Считать ли неудачу чтения БЕДОЙ ВСЕЙ БАЗЫ (см. <see cref="_readFailed"/>). Для основных
    /// справочников — да. Для таблицы ОТДЕЛЬНОГО допсправочника — нет: её могло не стать по
    /// самой обычной причине (справочник удалили, а запись в реестре осталась), и объявлять из-за
    /// этого всю базу непрочитанной значило бы навсегда отключить и чистку иерархии, и проверку
    /// сохранённых отчётов.
    /// </param>
    private IReadOnlyList<string> ReadColumns(string table, bool markFailure = true)
    {
        try
        {
            var names = _repo.GetColumnNames(table)
                .Where(c => !string.Equals(c, "ID", StringComparison.OrdinalIgnoreCase))
                .ToList();

            // Порядок столбцовых справочников задаётся деревом структуры (реестр «Порядок
            // полей»), а не физическим порядком столбцов Access. Иначе перестановка полей
            // в дереве не отражалась в отчётах. Поля вне реестра — в хвост, в порядке схемы.
            var order = _repo.GetFieldOrder(table);
            if (order.Count > 0)
            {
                names = names
                    .Select((n, i) => (n, i))
                    .OrderBy(x => order.TryGetValue(x.n, out var o) ? o : 1000 + x.i)
                    .Select(x => x.n)
                    .ToList();
            }

            return names;
        }
        catch
        {
            // Не прочиталось — ПОМЕЧАЕМ. Молча вернуть пустой список нельзя: «полей нет» и
            // «поля не прочитались» — разные вещи, а последствия у них противоположные
            // (см. _readFailed).
            if (markFailure)
            {
                _readFailed = true;
            }

            return Array.Empty<string>();
        }
    }

    /// <summary>
    /// СТРУКТУРА СПРАВОЧНИКОВ НЕ ПРОЧИТАЛАСЬ (база занята другим, файл недоступен). Пустой список
    /// доступных свойств в этом случае НЕ означает, что свойств не стало: приняв одно за другое,
    /// окно вычистило бы всю настроенную иерархию — работу, которую никто не вернёт.
    /// </summary>
    private bool _readFailed;

    /// <summary>Найти свойство среди доступных по имени.</summary>
    /// <summary>
    /// Свойство по ОДНОМУ ИМЕНИ (категория неизвестна — так приходит выбор из большинства
    /// деревьев). Ветви «Периодов» ищутся ПОСЛЕДНИМИ: их имена («Год», «Месяц», «День») никто
    /// не мешает дать и полю справочника, и такое поле должно оставаться самим собой. Своя же
    /// ветвь приходит из вкладки «Периоды» вместе с категорией и сюда не попадает.
    /// </summary>
    private CharacteristicItem? FindAvailable(string name)
        // По одному имени – сперва не стороны (контрагент, орудие…): их ищут со своей категорией, а «Название» орудия
        // (14.10.2026) иначе перехватывало «Название» объекта.
        => Available.FirstOrDefault(c =>
               !string.Equals(c.Category, CharacteristicKey.PeriodCategory, StringComparison.Ordinal)
               && !CharacteristicKey.IsPartyCategory(c.Category)
               && string.Equals(c.Name, name, StringComparison.OrdinalIgnoreCase))
           ?? Available.FirstOrDefault(c =>
               !string.Equals(c.Category, CharacteristicKey.PeriodCategory, StringComparison.Ordinal)
               && string.Equals(c.Name, name, StringComparison.OrdinalIgnoreCase))
           ?? Available.FirstOrDefault(c => string.Equals(c.Name, name, StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// Свойства сохранённого отчёта, которых больше нет среди доступных: поле удалили из
    /// справочника либо его исключили из отчётных (служебная «Цена», «Комментарий» операции).
    /// Настройка такое чистит при открытии (<see cref="OnOpened"/>), а отчёт, запущенный НАПРЯМУЮ
    /// из «Отчётов пользователя», настройку не перечитывает — и запрет обходился бы через старый
    /// отчёт. Поэтому список проверяется перед показом.
    ///
    /// Список доступных перечитывается из базы — метод недешёвый и зовётся только оттуда.
    /// </summary>
    public IReadOnlyList<string> MissingCharacteristics(SavedReport report)
    {
        using (UiBusy.Scope())
        {
            LoadCharacteristics();
        }

        // СПРАВОЧНИКИ НЕ ПРОЧИТАЛИСЬ — МОЛЧИМ: тогда «нет такого свойства» неверно для ВСЕХ, и
        // отчёт блокировать нельзя. Прежде здесь стояло «список пуст», но пустым он
        // не бывает: шесть ветвей «Периода» заводятся всегда, безо всякой базы, — и проверка
        // никогда не срабатывала. Тогда при недоступной базе пользователю сообщали, что свойств
        // его отчёта «больше нет», хотя не стало их только на миг.
        if (_readFailed)
        {
            return Array.Empty<string>();
        }

        var missing = new List<string>();

        void Check(IEnumerable<SavedChar>? list)
        {
            foreach (var c in list ?? Enumerable.Empty<SavedChar>())
            {
                if (FindAvailable(c.Name) is null
                    && !missing.Any(m => string.Equals(m, c.Name, StringComparison.OrdinalIgnoreCase)))
                {
                    missing.Add(c.Name);
                }
            }
        }

        Check(report.Hierarchy);
        Check(report.ColumnHierarchy);
        foreach (var measure in report.UserMeasures ?? new())
        {
            if (!UserMeasureChoices.Any(c => c.Category == measure.Category && c.Name == measure.Name)
                && !missing.Contains(measure.Name, StringComparer.OrdinalIgnoreCase))
                missing.Add(measure.Name);
        }
        return missing;
    }

    /// <summary>
    /// ПРОМЕЖУТОК — ЛИБО В СТРОКАХ, ЛИБО В ЗАГОЛОВКЕ, НО НЕ В ОБОИХ СРАЗУ.
    ///
    /// Делить отчёт на промежутки и по строкам, и по столбцам — занятие бессмысленное, а местами
    /// и бессодержательное: на пересечении квартала (строка) и месяца из ДРУГОГО квартала
    /// (столбец) лежит отрезок времени, которого не бывает, — такая клетка пуста по определению.
    /// Даже когда промежутки вложены (год в строках, месяц в столбцах), таблица повторяет одно и
    /// то же: каждый месяц попадает ровно в один год, и строка года дублирует свой столбец.
    ///
    /// Проверяем ДО всякой правки: <paramref name="leaving"/> — свойство, которое из другого окна
    /// как раз уходит (перетаскивание между окнами), его в расчёт не берём.
    /// Возвращает true, если добавлять нельзя (сообщение уже показано).
    /// </summary>
    private bool PeriodsWouldSplit(CharacteristicItem item, bool toColumns, CharacteristicItem? leaving = null)
    {
        if (!string.Equals(item.Category, CharacteristicKey.PeriodCategory, StringComparison.Ordinal))
        {
            return false;
        }

        var other = toColumns ? Chosen : ColumnChosen;
        var clash = other.FirstOrDefault(c =>
            !ReferenceEquals(c, leaving)
            && string.Equals(c.Category, CharacteristicKey.PeriodCategory, StringComparison.Ordinal));
        if (clash is null)
        {
            return false;
        }

        _dialog.ShowMessage(
            "Запрещено одновременно помещать элементы периода в отчётную иерархию "
            + "по строкам и полям.");
        return true;
    }

    /// <summary>Найти свойство с учётом КАТЕГОРИИ (нужно для «Контрагент»: имена полей совпадают
    /// с «Субъект», поэтому по одному имени однозначно не найти). Пустая категория — по имени.</summary>
    private CharacteristicItem? FindAvailable(string category, string name)
    {
        if (string.IsNullOrEmpty(category))
        {
            return FindAvailable(name);
        }

        var exact = Available.FirstOrDefault(
            c => string.Equals(c.Category, category, StringComparison.Ordinal)
                 && string.Equals(c.Name, name, StringComparison.OrdinalIgnoreCase));
        if (exact is not null)
        {
            return exact;
        }

        // КОНТРАГЕНТ ПОДМЕНЯТЬСЯ СУБЪЕКТОМ НЕ ДОЛЖЕН. Вкладка «Обязательства» — копия дерева
        // субъектов, и в ней видны поля СВЯЗАННЫХ справочников («Город: Регион»). Своей,
        // контрагентской, копии у них нет, и общий поиск по имени возвращал субъектово поле:
        // отчёт молча группировал по региону ВЛАДЕЛЬЦА вместо региона контрагента. Лучше
        // отказать, чем показать не то (см. сообщение у вызывающего).
        // То же — у отправителей и получателей: те же поля субъекта, тот же соблазн подменить.
        //
        // СВОЯ КОПИЯ ПОЛЯ СВЯЗАННОГО СПРАВОЧНИКА (решение пользователя, 17.09.2026): поле
        // «Субъект: Город: Страна» берётся с категорией-путём стороны — «Отправитель: Город:
        // Страна», — и отчёт разбирает его от отправителя (получателя, контрагента), а не от
        // владельца объекта (см. CharacteristicKey.PartyOfPath). Прежде такой выбор отклонялся.
        if (CharacteristicKey.IsPartyCategory(category))
        {
            return Dependent("Субъект: ") is { } subjectDep
                ? new CharacteristicItem(category + subjectDep.Category["Субъект".Length..], subjectDep.Name)
                : null;
        }

        // ФАЗЫ — ТО ЖЕ САМОЕ: приходная и расходная стороны это разные свойства с одинаковыми
        // именами. Не найдя своего, подставить чужое значило бы показать в отчёте не ту сторону.
        //
        // НО СНАЧАЛА — ДОПСПРАВОЧНИКИ. Поля, пришедшие по связи от поля фазы, лежат под общим
        // путём «Фаза: Основание» — БЕЗ стороны (сторона у самой связи не спрашивается, см.
        // PathOf). Своей, приходной или расходной, копии у них нет, и отказ по строгому
        // совпадению категории закрыл бы их для отчёта совсем.
        if (string.Equals(category, CharacteristicKey.PhaseIncomeCategory, StringComparison.Ordinal)
            || string.Equals(category, CharacteristicKey.PhaseExpenseCategory, StringComparison.Ordinal))
        {
            return Dependent("Фаза: ");
        }

        // ОПЕРАЦИИ — своя категория, и подмена полем фазы здесь так же недопустима: имена
        // операционных и фазовых полей никто не мешает завести одинаковыми, а поиск по одному
        // имени вернул бы ПЕРВОЕ совпадение — фазовое (оно заводится раньше).
        if (string.Equals(category, "Операция", StringComparison.Ordinal))
        {
            return Dependent("Операция: ");
        }

        return FindAvailable(name);

        CharacteristicItem? Dependent(string prefix)
            => Available.FirstOrDefault(
                c => c.Category.StartsWith(prefix, StringComparison.Ordinal)
                     && string.Equals(c.Name, name, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>
    /// Сообщение об отказе: поле недоступно. Прежнее объяснение для контрагента («лежит в связанном
    /// справочнике») снято: поля связанных справочников сторон сделки теперь выбираются (17.09.2026).
    /// </summary>
    private string UnavailableFieldMessage(string fieldName, string where)
        => $"Поле «{fieldName}» недоступно для {where}.";

    /// <summary>
    /// УБРАТЬ ИЗ КРИТЕРИЯ ЗНАЧЕНИЯ ОДНОГО ПОЛЯ. У связки фаз критерий общий на обе стороны
    /// (приходные строки отбираются приходными значениями, расходные — расходными), и новый выбор
    /// должен заменять прежний ТОЛЬКО по своей стороне. Какие значения чьи — говорит словарь
    /// самого поля: он открыт в дереве, откуда выбор и пришёл.
    /// </summary>
    private IEnumerable<string> WithoutSideValues(
        IReadOnlyList<string> current, string fieldName, CharacteristicItem link)
    {
        // ОДИНАКОВЫЕ ИМЕНА ПОЛОВИН — СТОРОН НЕ РАЗЛИЧИТЬ, И РАЗЛИЧАТЬ НЕЧЕГО. Словарь значений
        // заведён НА ИМЯ ПОЛЯ (одна таблица значений на всю базу), поэтому у связки «Основание —
        // Основание» он общий, и «свои» значения совпадают с «чужими» до единого. Замена по
        // стороне выкинула бы отсюда критерий, поставленный с другой вкладки, — а он тот же
        // самый. Копим, как и прежде: отбор всё равно идёт по одному имени поля.
        if (string.Equals(link.Name, link.LinkedExpenseName, StringComparison.OrdinalIgnoreCase))
        {
            return current;
        }

        var nav = ActiveTree?.Nav;
        if (nav is null || nav.NodeValues.Count == 0
            || !string.Equals(nav.Selected?.Name, fieldName, StringComparison.OrdinalIgnoreCase))
        {
            // Словаря под рукой нет — своей стороны от чужой не отличить; тогда прежний критерий
            // уходит целиком: замена понятнее, чем накопление.
            return System.Array.Empty<string>();
        }

        var own = new HashSet<string>(nav.NodeValues, StringComparer.CurrentCulture);
        return current.Where(v => !own.Contains(v)).ToList();
    }

    /// <summary>Категория активного дерева — нужна лишь чтобы отличить «Обязательства» от «Субъекты»
    /// (у остальных вкладок имена полей уникальны, категория выводится по имени).</summary>
    private string ActiveCategory()
    {
        var header = ActiveTree?.Header ?? string.Empty;
        if (string.Equals(header, CounterpartyTab, StringComparison.Ordinal))
        {
            return CharacteristicKey.CounterpartyCategory;
        }

        if (header.StartsWith("Отправител", StringComparison.OrdinalIgnoreCase))
        {
            return CharacteristicKey.SenderCategory;
        }

        if (header.StartsWith("Получател", StringComparison.OrdinalIgnoreCase))
        {
            return CharacteristicKey.ReceiverCategory;
        }

        if (header.StartsWith("Потребител", StringComparison.OrdinalIgnoreCase))
        {
            return CharacteristicKey.ConsumerCategory;
        }

        if (_linkFields.FirstOrDefault(f => string.Equals(header, LinkedTabOf(f), StringComparison.Ordinal)) is { } linkField)
        {
            return CharacteristicKey.LinkedCategoryOf(linkField);
        }

        if (string.Equals(header, ToolsTab, StringComparison.Ordinal))
        {
            return CharacteristicKey.ToolCategory;
        }

        if (string.Equals(header, TargetsTab, StringComparison.Ordinal))
        {
            return CharacteristicKey.TargetCategory;
        }

        // ФАЗЫ — ДВЕ РАЗНЫЕ КАТЕГОРИИ, и вкладка говорит, какая именно. Прежде обе отдавали
        // пустую категорию, и поиск по одному имени возвращал ПЕРВОЕ совпадение — расходное поле
        // (они заводятся раньше). Выбор с приходной вкладки попадал на расходное свойство.
        if (string.Equals(header, "Фазы (приход)", StringComparison.Ordinal))
        {
            return CharacteristicKey.PhaseIncomeCategory;
        }

        if (string.Equals(header, "Фазы (расход)", StringComparison.Ordinal))
        {
            return CharacteristicKey.PhaseExpenseCategory;
        }

        // «ОПЕРАЦИИ» — тоже своя: имя операционного поля может совпасть с фазовым, и поиск по
        // одному имени отдал бы фазовое (фазы заводятся раньше). Прежде это было незаметно —
        // одноимённое операционное поле в список вообще не попадало из-за общего отсева по
        // имени; теперь фазы идут мимо отсева, и поле есть, а достаться должно именно оно.
        if (header is "Операции" or "Блоки")
        {
            return "Операция";
        }

        // «Периоды» — своя категория обязательно: имена её ветвей («Месяц», «День») никто не
        // мешает завести и полем справочника, а без категории выбор из этого дерева попал бы
        // на одноимённое чужое свойство.
        return string.Equals(header, PeriodsTab, StringComparison.Ordinal)
            ? CharacteristicKey.PeriodCategory
            : string.Empty;
    }

    private bool _addingNegated;

    [RelayCommand]
    private void AddNotCharacteristic()
    {
        if (ActiveTree?.Nav.SelectedDictionaryValues is not { Count: > 0 })
        {
            _dialog.ShowMessage("Выберите значения в словаре.");
            return;
        }
        _addingNegated = true;
        try { AddCharacteristic(); }
        finally { _addingNegated = false; }
    }

    [RelayCommand]
    private void AddCharacteristic()
    {
        // Кнопка-стрелка = «перетащить листом»: берём выбранную ветвь активного дерева и
        // выбранные в её словаре значения. Пусто в словаре — поле без фильтра; есть значения —
        // поле с фильтром (а для уже добавленного поля — задать/снять его фильтр). См. ApplyPick.
        var nav = ActiveTree?.Nav;
        var node = nav?.Selected;
        if (node is null || node.NavKind == 0)
        {
            _dialog.ShowMessage("Выберите поле (лист) в дереве.");
            return;
        }

        // «Название» вкладки «Служебное» не выбирается – оно на вкладке «Объекты» (решение пользователя, 06.10.2026).
        if (nav!.IsPickBlocked(node))
        {
            _dialog.ShowMessage("«Название» выбирается на вкладке «Свойства», в ветви «Объекты».");
            return;
        }

        // Активны СТОЛБЦЫ (нижнее окно) — выносим в заголовок; иначе — в строки (как прежде).
        if (ColumnsActive)
        {
            AddColumnFromName(node.Name, nav!.SelectedDictionaryValues);
            return;
        }

        ApplyPick(node.Name, nav!.SelectedDictionaryValues);
    }

    /// <summary>
    /// Применить выбор из дерева/словаря к отчётной иерархии (кнопкой или перетаскиванием):
    /// <list type="bullet">
    ///   <item>поля ещё нет в иерархии — добавить; если переданы значения словаря, сразу с фильтром;</item>
    ///   <item>поле уже есть — задать его фильтр уровня выбранными значениями, а пустой список — СНЯТЬ фильтр.</item>
    /// </list>
    /// Отсюда: «перетащить лист» (без выбора в словаре) = добавить без фильтра; «перетащить значения
    /// словаря» = добавить/задать фильтр; а лист без выбора в словаре по уже добавленному поле — снимает
    /// фильтр (ответ на «как убрать фильтрацию из правого окна»). Фильтр — критерий уровня иерархии,
    /// показывается в правом окне как «[Поле] = знач1, знач2».
    /// </summary>
    public void ApplyPick(string? fieldName, IReadOnlyList<string>? values)
    {
        if (string.IsNullOrWhiteSpace(fieldName))
        {
            _dialog.ShowMessage("Выберите поле (лист) в дереве.");
            return;
        }

        // Категория — по активной вкладке: с «Обязательства» берём поле-контрагента, не субъекта.
        var item = FindAvailable(ActiveCategory(), fieldName);
        if (item is null)
        {
            _dialog.ShowMessage(UnavailableFieldMessage(fieldName, "иерархии отчёта"));
            return;
        }

        var vals = values is { Count: > 0 } ? values : System.Array.Empty<string>();

        // Одно и то же свойство нельзя держать и в строках, и в полях-столбцах одновременно.
        // (Если оно уже в строках — это не дубль, а задание/смена фильтра уровня, см. ниже.)
        if (Contains(ColumnChosen, item))
        {
            _dialog.ShowMessage("Это свойство уже используется в отчётной иерархии.");
            return;
        }

        // Пользователь сам трогает субъекта в иерархии — это уже не авто-умолчание, больше не
        // перетираем его текущим субъектом при открытии.
        if (string.Equals(item.Category, "Субъект", StringComparison.OrdinalIgnoreCase)
            && string.Equals(item.Name, "Имя", StringComparison.OrdinalIgnoreCase))
        {
            _autoSubject = false;
        }

        // СВЯЗКА ФАЗ: значения берутся С ОБЕИХ СТОРОН. Уровень-связка стои́т под категорией
        // «Фаза (приход)» и именем приходного поля, а расходное живёт в нём отдельным полем
        // (LinkedExpenseName). Выбор значений РАСХОДНОГО поля — это критерий той же связки:
        // приходные строки отбираются по приходным значениям, расходные — по расходным, и в
        // одном списке им тесно не бывает (у своего поля чужие значения просто не встречаются).
        // Прежде такой выбор заводил ОТДЕЛЬНОЕ свойство, и связка оставалась без критерия.
        var linked = CharacteristicKey.IsExpenseSide(item.Category)
            ? Chosen.FirstOrDefault(
                c => c.IsLinkedPhase
                     && string.Equals(c.LinkedCategory, item.Category, StringComparison.Ordinal)
                     && string.Equals(c.LinkedExpenseName, fieldName, StringComparison.OrdinalIgnoreCase))
            : null;
        if (linked is not null)
        {
            // Пустой выбор — снять критерий целиком (как и у обычного уровня). Иначе НОВЫЙ выбор
            // ЗАМЕНЯЕТ прежний по СВОЕЙ стороне: значения чужой стороны остаются на месте, а свои
            // прежние уходят. Прежде выбор только прибавлялся, и указать другой критерий было
            // нельзя — прежний оставался, и отбор выходил шире, чем просили.
            if (linked.FilterNegated != _addingNegated) { linked.FilterValues = Array.Empty<string>(); }
            linked.FilterNegated = _addingNegated;
            linked.FilterValues = vals.Count == 0
                ? System.Array.Empty<string>()
                : WithoutSideValues(linked.FilterValues, fieldName, linked).Concat(vals)
                    .Distinct(StringComparer.CurrentCulture)
                    .ToList();
            SettingsChanged();
            return;
        }

        // Уже добавлено — сверяем И КАТЕГОРИЮ: «Субъект: Имя» и «Контрагент: Имя» сосуществуют.
        var existing = Chosen.FirstOrDefault(
            c => string.Equals(c.Category, item.Category, StringComparison.Ordinal)
                 && string.Equals(c.Name, fieldName, StringComparison.OrdinalIgnoreCase));

        if (existing is null)
        {
            if (PeriodsWouldSplit(item, toColumns: false))
            {
                return;
            }

            Chosen.Add(new CharacteristicItem(item.Category, item.Name) { FilterValues = vals, FilterNegated = _addingNegated });
            Renumber();
        }
        else if (existing.IsLinkedPhase && vals.Count > 0)
        {
            // У связки критерий общий на обе стороны (см. выше): новый выбор заменяет прежний
            // ПО СВОЕЙ стороне, выбранное с другой стороны остаётся.
            if (existing.FilterNegated != _addingNegated) { existing.FilterValues = Array.Empty<string>(); }
            existing.FilterNegated = _addingNegated;
            existing.FilterValues = WithoutSideValues(existing.FilterValues, fieldName, existing)
                .Concat(vals)
                .Distinct(StringComparer.CurrentCulture)
                .ToList();
        }
        else
        {
            if (existing.FilterNegated != _addingNegated) { existing.FilterValues = Array.Empty<string>(); }
            existing.FilterNegated = _addingNegated;
            existing.FilterValues = vals;
        }

        SettingsChanged();
    }

    [RelayCommand]
    private void RemoveCharacteristic()
    {
        // Активны СТОЛБЦЫ — убираем из заголовка; иначе — из строк.
        if (ColumnsActive)
        {
            if (ColumnSelected is { } col)
            {
                RemoveColumnItem(col);
            }
            else
            {
                _dialog.ShowMessage("Выберите свойство в заголовке (нижнее окно).");
            }

            return;
        }

        if (ChosenSelected is null)
        {
            _dialog.ShowMessage("Выберите свойство в иерархии.");
            return;
        }

        Remove(ChosenSelected);
    }

    public void Remove(CharacteristicItem item)
    {
        // СВОЙСТВО ИЗ СКЛЕЙКИ УБИРАЕТСЯ СРАЗУ, БЕЗ ВОПРОСА (решение пользователя, 25.09.2026):
        // склейка при этом снимается сама – в паре не остаётся, с кем клеиться.
        Chosen.Remove(item);
        if (ReferenceEquals(ChosenSelected, item))
        {
            ChosenSelected = null;
        }

        Renumber();
        SettingsChanged();
    }

    /// <summary>Очистить активную правую панель: иерархию строк либо поля заголовка.</summary>
    [RelayCommand]
    private void ClearHierarchy()
    {
        if (ColumnsActive)
        {
            ColumnChosen.Clear();
            ColumnSelected = null;
            RenumberColumns();
        }
        else
        {
            Chosen.Clear();
            ChosenSelected = null;
            Renumber();
        }
        SettingsChanged();
    }

    [RelayCommand(CanExecute = nameof(CanMoveUp))]
    private void MoveUp() => Move(-1);

    [RelayCommand(CanExecute = nameof(CanMoveDown))]
    private void MoveDown() => Move(+1);

    private bool CanMoveUp() => CanMove(-1);
    private bool CanMoveDown() => CanMove(1);
    private bool CanMove(int delta)
    {
        var list = ColumnsActive ? ColumnChosen : Chosen;
        var selected = ColumnsActive ? ColumnSelected : ChosenSelected;
        var i = selected is null ? -1 : list.IndexOf(selected);
        if (i < 0) return false;
        var (start, end) = BlockOf(list, i);
        return delta < 0 ? start > 0 : end < list.Count - 1;
    }
    private void RefreshOrderCommands()
    {
        MoveUpCommand.NotifyCanExecuteChanged();
        MoveDownCommand.NotifyCanExecuteChanged();
    }

    private void Move(int delta)
    {
        // Активны СТОЛБЦЫ — переставляем в заголовке; иначе — в строках.
        var list = ColumnsActive ? ColumnChosen : Chosen;
        var selected = ColumnsActive ? ColumnSelected : ChosenSelected;
        if (selected is null)
        {
            return;
        }

        var i = list.IndexOf(selected);
        if (i < 0)
        {
            return;
        }

        // ШАГ — ЧЕРЕЗ ВЕСЬ СОСЕДНИЙ БЛОК, а сам свой блок едет целиком: склейка «Название +
        // Цена» стои́т в иерархии одним уровнем и переставляться должна как один уровень.
        // Без склеек это ровно прежний шаг на одно свойство.
        var (blockStart, blockEnd) = BlockOf(list, i);
        var j = delta < 0 ? blockStart - 1 : blockEnd + 1;
        if (j < 0 || j >= list.Count)
        {
            return;
        }

        if (!MoveBlock(list, i, j))
        {
            return;
        }

        // Выделение возвращаем на переехавшее свойство: блок переставляется изъятием и вставкой,
        // а изъятие сбрасывает выделение списка — без этого кнопка работала бы один раз.
        if (ColumnsActive)
        {
            ColumnSelected = selected;
            RenumberColumns();
        }
        else
        {
            ChosenSelected = selected;
            Renumber();
        }

        SettingsChanged();
    }

    // СВОЙСТВО ПО ПРИХОДУ / ПО РАСХОДУ: фаза по приходу и отправитель — заурядные свойства по
    // приходу, фаза по расходу и получатель — по расходу (решение пользователя, 09.09.2026).
    private static bool IsIncomePhase(CharacteristicItem c) => CharacteristicKey.IsIncomeSide(c.Category);

    private static bool IsExpensePhase(CharacteristicItem c) => CharacteristicKey.IsExpenseSide(c.Category);

    private static bool IsPhase(CharacteristicItem c) => IsIncomePhase(c) || IsExpensePhase(c);

    /// <summary>
    /// СВЯЗАТЬ / РАЗВЯЗАТЬ соседнюю пару свойств: любое по приходу с любым по расходу — лишь бы
    /// приход с расходом, обязательных пар нет. Связка — ОДИН уровень отчёта: приходные строки группируются
    /// по приходной стороне, расходные — по расходной (противоположные стороны не пересекаются,
    /// поэтому стоят на одном уровне). Если выбранный элемент уже связан — развязывает обратно
    /// на две характеристики.
    /// </summary>
    [RelayCommand]
    private void ToggleLink()
    {
        // Связка фаз работает в АКТИВНОМ окне: строки (верх) или поля-столбцы (низ). Так «связать»
        // доступно и для вынесенных в заголовок фаз (нижнее окно), как и остальные кнопки.
        var columns = ColumnsActive;
        var list = columns ? ColumnChosen : Chosen;
        var sel = columns ? ColumnSelected : ChosenSelected;

        void Reselect(CharacteristicItem item)
        {
            if (columns)
            {
                ColumnSelected = item;
            }
            else
            {
                ChosenSelected = item;
            }
        }

        void RenumberList()
        {
            if (columns)
            {
                RenumberColumns();
            }
            else
            {
                Renumber();
            }
        }

        if (sel is null)
        {
            _dialog.ShowMessage("Выберите в иерархии свойство фазы (по приходу или расходу).");
            return;
        }

        // Уже связано — развязываем на две характеристики (приход и расход) на том же месте.
        if (sel.IsLinkedPhase)
        {
            // РАЗВЯЗКА В ПОЛЯХ ПЛОДИТ УРОВЕНЬ: связка стои́т в заголовке одним уровнем, а порознь
            // фазы станут двумя — и предел «не больше двух» оказался бы превышен молча, а лишнее
            // свойство пропало бы из отчёта (в отчёт уходят первые два). Тот же порядок, что и
            // при расклейке.
            // Свойство В СКЛЕЙКЕ уровня не прибавляет: обе половины останутся в ней же (номер
            // склейки переходит на каждую), и считать их отдельными уровнями неверно.
            if (columns && !sel.IsAttached && ColumnLevelCount() + 1 > MaxColumns)
            {
                _dialog.ShowMessage(
                    $"В заголовок можно вынести не больше {MaxColumns} свойств, а развязанные "
                        + "фазы станут двумя уровнями. Уберите лишнее из заголовка и повторите.");
                return;
            }

            var pos = list.IndexOf(sel);
            // НОМЕР СКЛЕЙКИ ПЕРЕХОДИТ НА ОБЕ ПОЛОВИНЫ. Связка фаз — свойство одного уровня, и
            // если этот уровень был частью склейки, развязка не должна её рвать: обе половины
            // остаются в той же склейке, на том же месте.
            var income = new CharacteristicItem(sel.Category, sel.Name)
            {
                FilterNegated = sel.FilterNegated,
                FilterValues = sel.FilterValues.ToList(),
                GroupId = sel.GroupId
            };
            var expense = new CharacteristicItem(sel.LinkedCategory, sel.LinkedExpenseName!)
            {
                GroupId = sel.GroupId,

                // Критерий связки достаётся обеим половинам: чужие значения у своего поля не
                // встречаются, поэтому каждая отберёт ровно своё, а не потеряет его. Список у
                // каждой СВОЙ — общий на двоих однажды аукнется правкой одного через другое.
                FilterNegated = sel.FilterNegated,
                FilterValues = sel.FilterValues.ToList()
            };
            list.Remove(sel);
            list.Insert(pos, expense);
            list.Insert(pos, income);
            Reselect(income);
            RenumberList();
            SettingsChanged();
            return;
        }

        if (!IsPhase(sel))
        {
            _dialog.ShowMessage("Связать можно только свойство по приходу (фаза, отправитель) "
                + "со свойством по расходу (фаза, получатель).");
            return;
        }

        // Ищем СОСЕДНЮЮ (снизу, затем сверху) характеристику противоположной фазы, ещё не связанную.
        var i = list.IndexOf(sel);
        CharacteristicItem? partner = null;
        foreach (var j in new[] { i + 1, i - 1 })
        {
            if (j >= 0 && j < list.Count)
            {
                var cand = list[j];
                if (IsPhase(cand) && !cand.IsLinkedPhase && IsIncomePhase(cand) != IsIncomePhase(sel))
                {
                    partner = cand;
                    break;
                }
            }
        }

        if (partner is null)
        {
            _dialog.ShowMessage(
                "Связать можно только соседнюю пару: одно свойство по приходу (фаза, отправитель), "
                    + "другое по расходу (фаза, получатель). Поставьте их рядом в иерархии "
                    + "и выберите одно из них.");
            return;
        }

        var incomeItem = IsIncomePhase(sel) ? sel : partner;
        var expenseItem = IsIncomePhase(sel) ? partner : sel;

        // ПОЛОВИНЫ ИЗ РАЗНЫХ СКЛЕЕК СВЯЗЫВАТЬ НЕЛЬЗЯ. Связанная пара — ОДИН уровень и, значит,
        // одна склейка; при разных номерах любой выбор молча выкидывал бы связку из второй
        // склейки, а та теряла бы участника (и, оставшись в одиночестве, распадалась).
        if (incomeItem.GroupId != 0 && expenseItem.GroupId != 0
            && incomeItem.GroupId != expenseItem.GroupId)
        {
            _dialog.ShowMessage(
                "Эти свойства входят в разные склейки, а связанная пара – один уровень "
                    + "и может быть только в одной. Снимите склейку с одного из них и повторите.");
            return;
        }

        if (incomeItem.FilterValues.Count > 0 && expenseItem.FilterValues.Count > 0
            && incomeItem.FilterNegated != expenseItem.FilterNegated)
        {
            _dialog.ShowMessage("Нельзя связать свойства с разными условиями равенства и неравенства.");
            return;
        }
        var at = Math.Min(list.IndexOf(incomeItem), list.IndexOf(expenseItem));

        var merged = new CharacteristicItem(incomeItem.Category, incomeItem.Name)
        {
            LinkedExpenseName = expenseItem.Name,
            LinkedExpenseCategory = expenseItem.Category,
            // КРИТЕРИЙ СОХРАНЯЕТСЯ С ОБЕИХ СТОРОН: связка отбирает приходные строки приходными
            // значениями, расходные — расходными, и общий список этому не мешает. Прежде
            // расходная половина критерия молча пропадала.
            FilterNegated = incomeItem.FilterValues.Count > 0 ? incomeItem.FilterNegated : expenseItem.FilterNegated,
            FilterValues = incomeItem.FilterValues.Concat(expenseItem.FilterValues)
                .Distinct(StringComparer.CurrentCulture)
                .ToList(),
            // Связываемые фазы стояли в склейке — связанная пара остаётся в ней же (номер берём
            // у приходной: обе половины склеены одинаково, иначе связать их было бы нельзя).
            // Номер склейки берём у той половины, у которой он есть: связка фаз к склейке
            // отношения не имеет и рвать её не должна (прежде при разных номерах ставился ноль,
            // и склейка молча распадалась).
            GroupId = incomeItem.GroupId != 0 ? incomeItem.GroupId : expenseItem.GroupId
        };
        list.Remove(incomeItem);
        list.Remove(expenseItem);
        list.Insert(Math.Min(at, list.Count), merged);
        Reselect(merged);
        RenumberList();
        SettingsChanged();
    }

    // ==================== Перетаскивание между окнами (строки ⇄ поля) ====================

    /// <summary>Проверить, есть ли уже такое свойство в списке (по категории и имени).</summary>
    private static bool Contains(System.Collections.Generic.IEnumerable<CharacteristicItem> list, CharacteristicItem item)
        => list.Any(c => string.Equals(c.Category, item.Category, StringComparison.Ordinal)
                         && string.Equals(c.Name, item.Name, StringComparison.OrdinalIgnoreCase));

    /// <summary>Перетащить свойство из НИЖНЕГО окна (поля-столбцы) в ВЕРХНЕЕ (строки).</summary>
    public void MoveColumnToRows(CharacteristicItem item, int targetIndex)
    {
        if (!ColumnChosen.Contains(item))
        {
            return;
        }

        // Промежуток уходит из заголовка в строки — но в заголовке мог остаться ДРУГОЙ.
        if (PeriodsWouldSplit(item, toColumns: false, leaving: item))
        {
            return;
        }

        ColumnChosen.Remove(item);
        if (ReferenceEquals(ColumnSelected, item))
        {
            ColumnSelected = null;
        }

        if (Contains(Chosen, item))
        {
            RenumberColumns();
            SettingsChanged();
            return; // такое свойство уже есть в строках — просто убрали из полей
        }

        // НОМЕР СКЛЕЙКИ НЕ ПЕРЕЕЗЖАЕТ: в другом окне он чужой и мог бы совпасть с тамошним,
        // склеив свойство с посторонним. Переехавшее свойство приходит сам по себе.
        item.GroupId = 0;
        targetIndex = SnapOutsideGroup(Chosen, Math.Clamp(targetIndex, 0, Chosen.Count));
        Chosen.Insert(targetIndex, item);
        ChosenSelected = item;
        Renumber();
        RenumberColumns();
        SettingsChanged();
    }

    /// <summary>Перетащить свойство из ВЕРХНЕГО окна (строки) в НИЖНЕЕ (поля-столбцы), не больше двух.</summary>
    public void MoveRowToColumns(CharacteristicItem item, int targetIndex)
    {
        if (!Chosen.Contains(item))
        {
            return;
        }

        if (!Contains(ColumnChosen, item) && ColumnLevelCount() >= MaxColumns)
        {
            _dialog.ShowMessage($"В заголовок можно вынести не больше {MaxColumns} свойств.");
            return;
        }

        // Промежуток уходит из строк в заголовок — но в строках мог остаться ДРУГОЙ.
        if (PeriodsWouldSplit(item, toColumns: true, leaving: item))
        {
            return;
        }

        Chosen.Remove(item);
        if (ReferenceEquals(ChosenSelected, item))
        {
            ChosenSelected = null;
        }

        if (Contains(ColumnChosen, item))
        {
            Renumber();
            SettingsChanged();
            return; // такое свойство уже в полях — просто убрали из строк
        }

        item.GroupId = 0;
        targetIndex = SnapOutsideGroup(ColumnChosen, Math.Clamp(targetIndex, 0, ColumnChosen.Count));
        ColumnChosen.Insert(targetIndex, item);
        ColumnSelected = item;
        Renumber();
        RenumberColumns();
        SettingsChanged();
    }

    /// <summary>Переставить перетаскиванием ВНУТРИ нижнего окна (поля-столбцы).</summary>
    public void MoveColumnTo(CharacteristicItem item, int targetIndex)
    {
        var from = ColumnChosen.IndexOf(item);
        if (from < 0)
        {
            return;
        }

        if (MoveBlock(ColumnChosen, from, targetIndex))
        {
            ColumnSelected = item;
            RenumberColumns();
            SettingsChanged();
        }
    }

    /// <summary>Переставить перетаскиванием: <paramref name="item"/> → позиция targetIndex.</summary>
    public void MoveTo(CharacteristicItem item, int targetIndex)
    {
        var from = Chosen.IndexOf(item);
        if (from < 0)
        {
            return;
        }

        if (MoveBlock(Chosen, from, targetIndex))
        {
            ChosenSelected = item;
            Renumber();
            SettingsChanged();
        }
    }

    /// <summary>
    /// Границы СКЛЕЙКИ, в которую входит свойство (для одиночного — оно само).
    /// </summary>
    private static (int Start, int End) BlockOf(
        System.Collections.ObjectModel.ObservableCollection<CharacteristicItem> list, int index)
    {
        var id = list[index].GroupId;
        if (id == 0)
        {
            return (index, index);
        }

        var start = index;
        while (start > 0 && list[start - 1].GroupId == id)
        {
            start--;
        }

        var end = index;
        while (end + 1 < list.Count && list[end + 1].GroupId == id)
        {
            end++;
        }

        return (start, end);
    }

    /// <summary>
    /// Место вставки, не попадающее ВНУТРЬ склейки: попав туда, чужое свойство разорвало бы её —
    /// и «Название | Цена» перестало бы значить то, что значит. Внутрь не пускаем: место
    /// сдвигается к началу склейки, свойство встаёт ПЕРЕД ней.
    /// </summary>
    private static int SnapOutsideGroup(
        System.Collections.ObjectModel.ObservableCollection<CharacteristicItem> list, int index)
    {
        if (index <= 0 || index >= list.Count)
        {
            return index;
        }

        var prev = list[index - 1];
        if (!prev.IsAttached || prev.GroupId != list[index].GroupId)
        {
            return index;
        }

        return BlockOf(list, index - 1).Start;
    }

    /// <summary>
    /// Переставить свойство ВМЕСТЕ СО ВСЕЙ ЕГО СКЛЕЙКОЙ на место указанного свойства. Склейка
    /// ходит целиком: утащи из неё одно свойство — она распалась бы молча, а пользователь ждёт,
    /// что «Название с Ценой» переезжают вместе. В цель, стоящую внутри чужой склейки, тоже не
    /// встаём — блок встаёт ПЕРЕД ней или ПОСЛЕ неё.
    ///
    /// Одиночное свойство среди одиночных двигается ровно как прежде (блок из одного, цель — она
    /// сама): порядок операций для несклеенных иерархий не меняется.
    /// </summary>
    private static bool MoveBlock(
        System.Collections.ObjectModel.ObservableCollection<CharacteristicItem> list,
        int from, int targetIndex)
    {
        targetIndex = Math.Clamp(targetIndex, 0, list.Count - 1);
        var (blockStart, blockEnd) = BlockOf(list, from);
        if (targetIndex >= blockStart && targetIndex <= blockEnd)
        {
            return false;   // цель внутри самого блока — двигать некуда
        }

        var size = blockEnd - blockStart + 1;
        var (targetStart, targetEnd) = BlockOf(list, targetIndex);

        // Вверх — встаём на место целевого блока; вниз — сразу за ним. Оба числа считаны в
        // ИСХОДНОЙ нумерации и после изъятия блока указывают ровно туда, куда нужно.
        var dest = targetIndex < blockStart ? targetStart : targetEnd - size + 1;
        if (dest == blockStart)
        {
            return false;
        }

        // ОДИНОЧНОЕ СВОЙСТВО — ПРЕЖНИМ ХОДОМ. Move у наблюдаемого списка — одно событие, и
        // выделение при нём не сбрасывается; изъятие с вставкой сбросило бы его и потянуло за
        // собой пересинхронизацию дерева слева на каждое нажатие ▲▼. Порядок выходит тот же:
        // Move и есть изъятие с вставкой, только одним событием.
        if (size == 1)
        {
            list.Move(blockStart, dest);
            return true;
        }

        var moved = new System.Collections.Generic.List<CharacteristicItem>();
        for (var k = 0; k < size; k++)
        {
            moved.Add(list[blockStart + k]);
        }

        for (var k = size - 1; k >= 0; k--)
        {
            list.RemoveAt(blockStart + k);
        }

        for (var k = 0; k < size; k++)
        {
            list.Insert(dest + k, moved[k]);
        }

        return true;
    }

    /// <summary>Уровни: каждая следующая — на уровень ниже.</summary>
    private void Renumber()
    {
        RenumberOne(Chosen);
    }

    /// <summary>
    /// Номера уровней и пометки склеек для одного списка.
    ///
    /// СКЛЕЙКА — ОДИН УРОВЕНЬ. Приклеенные свойства показываются столбцами рядом с родителем,
    /// а не ступенями иерархии, поэтому уровень у всей склейки общий — родительский, и отступ
    /// в списке у них одинаковый. Иначе список обещал бы ступени, которых в отчёте не будет.
    /// </summary>
    private static void RenumberOne(System.Collections.ObjectModel.ObservableCollection<CharacteristicItem> list)
    {
        // СКЛЕЙКА ИЗ ОДНОГО СВОЙСТВА — НЕ СКЛЕЙКА. Так выходит, когда пару разорвали: свойство
        // убрали из иерархии, перетащили в поля или переставили выше/ниже. Приклеивать одинокому
        // свойству нечего, и номер склейки с него снимается сам — иначе оно осталось бы
        // подсвеченным, со скобкой вокруг себя одного.
        for (var i = 0; i < list.Count; i++)
        {
            var item = list[i];
            if (!item.IsAttached)
            {
                continue;
            }

            var prevSame = i > 0 && list[i - 1].GroupId == item.GroupId;
            var nextSame = i + 1 < list.Count && list[i + 1].GroupId == item.GroupId;
            if (!prevSame && !nextSame)
            {
                item.GroupId = 0;
            }
        }

        var level = 0;
        for (var i = 0; i < list.Count; i++)
        {
            var item = list[i];
            var prev = i > 0 ? list[i - 1] : null;

            // Продолжение склейки — тот же уровень, что у предыдущего; иначе следующая ступень.
            var sameGroup = prev is not null && item.IsAttached && prev.GroupId == item.GroupId;
            if (i > 0 && !sameGroup)
            {
                level++;
            }

            item.Level = level;
        }
    }

    // ==================== Склейка зависимых свойств ====================

    /// <summary>Выделенные свойства верхнего окна (иерархия строк) — их задаёт само окно.</summary>
    public System.Collections.Generic.IReadOnlyList<CharacteristicItem> ChosenMultiSelected { get; set; }
        = System.Array.Empty<CharacteristicItem>();

    /// <summary>Выделенные свойства нижнего окна (иерархия полей).</summary>
    public System.Collections.Generic.IReadOnlyList<CharacteristicItem> ColumnMultiSelected { get; set; }
        = System.Array.Empty<CharacteristicItem>();

    /// <summary>
    /// Сколько УРОВНЕЙ в заголовке (иерархии полей). Склейка — один уровень, сколько бы свойств в
    /// неё ни вошло: зависимые дают не столбцы отчёта, а лишние строки шапки. Предел «не больше
    /// двух» считается именно по уровням — иначе склеенная пара съедала бы весь заголовок.
    /// </summary>
    private int ColumnLevelCount()
    {
        var count = 0;
        for (var i = 0; i < ColumnChosen.Count; i++)
        {
            var item = ColumnChosen[i];
            if (i > 0 && item.IsAttached && ColumnChosen[i - 1].GroupId == item.GroupId)
            {
                continue;   // продолжение склейки — тот же уровень
            }

            count++;
        }

        return count;
    }

    /// <summary>Следующий свободный номер склейки в списке.</summary>
    private static int NextGroupId(System.Collections.Generic.IEnumerable<CharacteristicItem> list)
    {
        var max = 0;
        foreach (var c in list)
        {
            if (c.GroupId > max)
            {
                max = c.GroupId;
            }
        }

        return max + 1;
    }

    /// <summary>
    /// СКЛЕИТЬ / РАСКЛЕИТЬ зависимые свойства.
    ///
    /// ЧТО ЭТО. В допсправочниках родительскому значению отвечает РОВНО ОДНО сыновье: у названия
    /// объекта — одна цена. Поставленное отдельным уровнем, такое свойство даёт под каждой
    /// строкой ещё одну, с единственным потомком: иерархия растёт, а сведений не прибавляется.
    /// Склеенное — встаёт СТОЛБЦОМ рядом с родителем: «Название | Цена», одной строкой. В
    /// иерархии ПОЛЕЙ (нижнее окно) то же самое даёт лишнюю строку шапки: значения зависимого
    /// свойства встают под значениями родительского.
    ///
    /// ЭТО НЕ СВЯЗКА ФАЗ. Та объединяет приход с расходом в ОДИН уровень группировки: две фазы
    /// считаются как одна. Здесь уровни остаются каждый своим — меняется только ПОКАЗ: значения
    /// всех склеенных свойств встают в одну строку, столбцами, вместо ступеней иерархии.
    /// Оттого и кнопка вторая.
    ///
    /// КАК ПОЛЬЗОВАТЬСЯ. Выделить подряд идущие свойства (родителя и зависимых от него, сколько
    /// бы их ни было) и нажать кнопку. Выделено одно уже склеенное — склейка снимается. Ничего
    /// не выделено — ничего и не меняется.
    /// </summary>
    [RelayCommand]
    private void AttachChars()
    {
        var columns = ColumnsActive;
        var list = columns ? ColumnChosen : Chosen;
        var picked = (columns ? ColumnMultiSelected : ChosenMultiSelected)
            .Where(list.Contains)
            .OrderBy(list.IndexOf)
            .ToList();

        if (picked.Count == 0)
        {
            _dialog.ShowMessage(
                "Выделите в иерархии подряд идущие свойства – родительское и зависимые от него, – "
                    + "чтобы показать их столбцами рядом, а не ступенями иерархии.");
            return;
        }

        // РАСКЛЕИТЬ: выделено одно свойство, и оно в склейке — снимаем склейку целиком.
        if (picked.Count == 1 && picked[0].IsAttached)
        {
            // Границы — ПО СОСЕДСТВУ, а не по всему списку: один и тот же номер может достаться
            // двум разным склейкам (развязка фаз внутри склейки делит её надвое), и снимать
            // нужно ту, на которую показали.
            var (start, end) = BlockOf(list, list.IndexOf(picked[0]));

            // РАСКЛЕЙКА В ПОЛЯХ ПЛОДИТ УРОВНИ: склеенные свойства стоя́т одним уровнем, а порознь
            // станут каждое своим — и предел заголовка («не больше двух») оказался бы превышен
            // молча, а лишнее свойство пропало бы из отчёта. Проверяем ДО вопроса: незачем
            // спрашивать о том, чего всё равно нельзя.
            if (columns && ColumnLevelCount() + (end - start) > MaxColumns)
            {
                _dialog.ShowMessage(
                    $"В заголовок можно вынести не больше {MaxColumns} свойств, а расклеенные "
                        + "станут каждое своим уровнем. Уберите лишнее из заголовка и повторите.");
                return;
            }

            // БЕЗ ВОПРОСА (решение пользователя, 09.09.2026): склейка снимается сразу — вернуть её
            // недолго тем же значком, а вопрос на каждое нажатие только мешал.
            for (var k = start; k <= end; k++)
            {
                list[k].GroupId = 0;
            }

            RenumberSide(columns);
            SettingsChanged();
            return;
        }

        if (picked.Count < 2)
        {
            _dialog.ShowMessage("Склеить можно не меньше двух расположенных подряд свойств.");
            return;
        }

        // ПОДРЯД И БЕЗ ЧУЖИХ. Склейка означает «зависимые идут сразу за своим родителем»;
        // разорви её постороннее свойство — вышло бы, что столбцом показывается не то, что
        // зависит от родителя, а что попало.
        var first = list.IndexOf(picked[0]);
        var last = list.IndexOf(picked[^1]);
        if (last - first + 1 != picked.Count)
        {
            _dialog.ShowMessage(
                "Между выделенными свойствами есть посторонние. Склеиваются только подряд "
                    + "идущие свойства: поставьте зависимые сразу за родительским.");
            return;
        }

        if (picked.Any(c => c.IsAttached))
        {
            _dialog.ShowMessage(
                "Среди выделенных есть уже склеенные свойства. Снимите прежнюю склейку "
                    + "(выделите одно свойство склейки и нажмите ту же кнопку) и повторите.");
            return;
        }

        var group = NextGroupId(list);
        foreach (var c in picked)
        {
            c.GroupId = group;
        }

        RenumberSide(columns);
        SettingsChanged();
    }

    /// <summary>Перенумеровать АКТИВНЫЙ список (строки или поля).</summary>
    private void RenumberSide(bool columns)
    {
        if (columns)
        {
            RenumberColumns();
        }
        else
        {
            Renumber();
        }
    }

    // ==================== Кнопки ====================

    [RelayCommand]
    private void Show()
    {
        if (!Validate1())
        {
            Page = 1;
            return;
        }

        if (Chosen.Count == 0)
        {
            _dialog.ShowMessage("Добавьте хотя бы одно свойство в иерархию.");
            return;
        }

        if (UseTurnover && TurnoverExpanded && !(TurnoverIncome || TurnoverExpense))
        {
            _dialog.ShowMessage("Для развёрнутых оборотов выберите приход и/или расход.");
            return;
        }

        if (!TryReadPeriod(out var from, out var to))
        {
            Page = 1;
            return;
        }

        // ПРОМЕЖУТОК — ЛИБО В СТРОКАХ, ЛИБО В ЗАГОЛОВКЕ (см. PeriodsWouldSplit). Добавить их в
        // оба окна настройка не даёт, но сохранённый отчёт мог быть записан ДО этого запрета —
        // а на пересечении квартала (строка) и месяца другого квартала (столбец) лежит отрезок
        // времени, которого не бывает.
        bool HasPeriod(IEnumerable<CharacteristicItem> list) => list.Any(c =>
            string.Equals(c.Category, CharacteristicKey.PeriodCategory, StringComparison.Ordinal));

        if (HasPeriod(Chosen) && HasPeriod(ColumnChosen))
        {
            _dialog.ShowMessage(
                "Запрещено одновременно помещать элементы периода в отчётную иерархию "
                + "по строкам и полям. Уберите промежуток из строк или из заголовка.");
            Page = 2;
            return;
        }

        // ВАЛЮТА ОТЧЁТА: цену читаем ДО построения — на неё будет делиться стоимость. Нет
        // цены (или нет самого объекта такой валюты) — null, «неизвестна»: пересчитанные
        // объекты покажут в ячейках «?», а отчёт при этом СТРОИТСЯ. Читаем только когда
        // показывается «Стоимость»: без неё пересчитывать нечего, а запрос к базе не бесплатный.
        var standardPrice = UseCost ? ReportStandardPrice(to) : 1m;

        var pars = new BalanceReportParams(
            // Субъект не ограничиваем на уровне запроса: отчёт строится по ВСЕМ субъектам
            // (пустой список → все, см. GetBalanceData), а нужного субъекта отбирает критерий
            // иерархии «Субъект: имя = …». Раньше двойной отбор (тут и в иерархии) давал дубли.
            new List<int>(),
            from,
            to ?? AppClock.Now,
            UseQuantity, UseMass, UseSum,
            UseOpening, UseTurnover, UseClosing,
            TurnoverNet: !TurnoverExpanded,
            ShowIncome: TurnoverIncome,
            ShowExpense: TurnoverExpense,
            // СКЛЕЙКИ СХЛОПЫВАЮТСЯ В УРОВНИ: подряд идущие свойства с одним номером дают ОДИН
            // уровень отчёта, где первое — сам уровень, а зависимые приклеены к нему столбцами.
            CharacteristicKey.Collapse(Chosen.Select(c => (new CharacteristicKey(c.Category, c.Name,
                ResolveFilter(c.FilterValues),
                c.LinkedExpenseName, LinkedExpenseCategory: c.LinkedExpenseCategory, FilterNegated: c.FilterNegated), c.GroupId))),
            HideEmpty: HideEmpty,
            HideZeroRows: HideZeroRows,
            UseCost: UseCost,
            UseWorkTime: UseWorkTime,
            UseConsumed: UseConsumed,
            UseSpent: UseSpent,
            UseWear: UseWear,
            UseCostWear: UseCostWear,
            UseProfit: UseProfit,
            ProfitUnit: UseProfit ? ProfitUnit.Selected?.Unit : null,
            SpentUnit: UseSpent ? SpentUnit.Selected?.Unit : null,
            ConsumedUnit: UseConsumed ? ConsumedUnit.Selected?.Unit : null,
            PeriodPreset: PeriodPreset,
            UseNameCount: UseNameCount,
            UseVolume: UseVolume,
            UseLength: UseLength,
            UseArea: UseArea,
            UserMeasures: CheckedUserMeasures(),
            UserUnits: UserMeasureChoices.Where(c => c.IsChecked).Select(c => c.Unit?.Selected?.Unit).ToList(),
            Units: ChosenUnits(),
            WorkInMoney: WorkInMoney,
            UseWorkCost: UseWorkCost,
            HideZeroValues: HideZeroValues,
            HideEmptyBranches: HideEmptyBranches,
            PriceAtPeriodEnd: PriceAtPeriodEnd,
            UseFactors: UseFactors,
            FactorAtPeriodEnd: FactorAtPeriodEnd,
            // Мир и прочие иконочные отборы — из фильтров настройки отчёта (не из параметров системы).
            FilterPlanned: FilterPlanned,
            FilterComposite: FilterComposite,
            FilterComplex: FilterComplex,
            FilterObjectType: FilterObjectType,
            FilterReserve: FilterReserve,
            FilterQuantity: FilterQuantity,
            FilterSubjectLink: FilterSubjectLink,
            ExcludeOverdue: ExcludeOverdue,
            PlannedByArrival: PlannedByArrival,
            UseRegistrationMoment: UseRegistrationMoment,
            // В отчёт уходит ВАЛЮТА эталона (по номиналу идут все объекты этой валюты) и
            // ЦЕНА эталона (коэффициент пересчёта) — плюс само название эталона для заголовка.
            ReportCurrency: CurrencyOfStandard(ReportStandard),
            ReportCurrencyPrice: standardPrice,
            ReportStandard: ReportStandard,
            ColumnHierarchy: CharacteristicKey.Collapse(
                ColumnChosen.Select(c => (new CharacteristicKey(c.Category, c.Name,
                    ResolveFilter(c.FilterValues),
                    c.LinkedExpenseName, LinkedExpenseCategory: c.LinkedExpenseCategory, FilterNegated: c.FilterNegated), c.GroupId))),
            TurnoverCumulative: TurnoverCumulative);

        // Имя в заголовке отчёта — только если текущее имя совпадает с сохранённым отчётом;
        // иначе отчёт считается несохранённым («без имени»).
        var currentName = TextNorm.Normalize(ReportName);
        var savedName = SavedReportNames.Any(n =>
            string.Equals(n, currentName, StringComparison.OrdinalIgnoreCase)) ? currentName : null;

        BalanceReportViewModel report;
        try
        {
            report = new BalanceReportViewModel(_repo, _shell, _dialog, pars, reportName: savedName);
        }
        catch (OperationCanceledException)
        {
            _dialog.ShowMessage(Lang.T(EscapeCancel.Message));
            return;
        }

        // ПРЕДЕЛ СТОЛБЦОВ: отчёт не построен — окна не открываем, а говорим почему. Настройка
        // при этом остаётся на экране, и правку вносить есть куда.
        if (report.ColumnOverflow)
        {
            _dialog.ShowMessage(BalanceReportViewModel.ColumnOverflowMessage);
            return;
        }

        // РЕЖИМ ВКЛЮЧЁН САМОЙ СИСТЕМОЙ (слишком много пустых строк/столбцов): сказать об этом
        // должен тот, кто открывает окно, — в самой сборке окна ещё нет.
        if (report.ZeroModeForced)
        {
            _dialog.ShowMessage(BalanceReportViewModel.ZeroModeForcedMessage);
        }

        // ГОРЯЧИЕ КЛАВИШИ ОТЧЁТА ПЕРЕСТАВЛЯЮТ ЗДЕШНИЕ ГАЛОЧКИ. Ctrl+0 и Ctrl+Пробел в окне
        // отчёта — короткий путь к галочкам «не показывать строки…»; настройка обязана показать
        // их новое положение, иначе окна разошлись бы: в отчёте строки убраны, а галочка снята.
        report.HideOptionsChanged += OnReportHideOptionsChanged;

        _lastReport = report;
        // Меню не блокируется (решение пользователя, 20.10.2026): отчёт только для просмотра, как смотровые окна; уход по меню его закрывает.
        _shell.ShowModal(_lastReport, blocksMenu: false);
    }

    /// <summary>
    /// Галочки показа переставили горячей клавишей в окне отчёта. Ставим их у себя обычным
    /// присваиванием: дальше всё идёт своим чередом — `SettingsChanged` гасит название
    /// сохранённого отчёта (настройку тронули, и она больше не та, под которой он записан) и
    /// запоминает настройку до следующего запуска.
    /// </summary>
    private void OnReportHideOptionsChanged(bool hideEmpty, bool hideZeroRows, bool hideZeroValues, bool hideEmptyBranches)
    {
        HideEmptyBranches = hideEmptyBranches;   // Shift+Пробел (12.10.2026)
        HideEmpty = hideEmpty;
        HideZeroRows = hideZeroRows;
        HideZeroValues = hideZeroValues;   // Shift+0 (30.09.2026)
    }

    // ==================== Сохранение отчёта ====================

    /// <summary>Последний показанный отчёт — источник пути и строки поиска при сохранении.</summary>
    private BalanceReportViewModel? _lastReport;

    /// <summary>
    /// ПОИСК ЗАГРУЖЕННОГО ОТЧЁТА. Открыв настройку сохранённого отчёта, пользователь правит одну галочку и сохраняет заново –
    /// поиск обязан сохраниться вместе с ним (прежде брался только у показанного в этом сеансе отчёта).
    /// </summary>
    private string _loadedSearch = string.Empty;

    /// <summary>Имя отчёта, чьи путь и поиск запомнены выше (пусто — ничего не загружали).</summary>
    private string _loadedName = string.Empty;

    /// <summary>Название для сохранения отчёта.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HeaderText))]
    private string _reportName = string.Empty;

    /// <summary>
    /// Имена уже сохранённых пользовательских отчётов — для выпадающего списка у поля
    /// «Сохранить отчёт как»: юзер выбирает существующий отчёт (перезаписать) или набивает
    /// новое имя вручную. Обновляется при входе на 2-ю страницу и после сохранения.
    /// </summary>
    public ObservableCollection<string> SavedReportNames { get; } = new();

    /// <summary>
    /// Перечитать имена сохранённых отчётов в список для выпадающего меню.
    ///
    /// ИМЯ В ПОЛЕ СОХРАНЯЕТСЯ ЧЕРЕЗ ЭТУ ЧИСТКУ. Меню редактируемое и связано с ReportName
    /// двусторонне: опустевший на миг список сбрасывает выбор, и связывание тут же записывает
    /// в ReportName пустоту. Из-за этого название пропадало сразу после «Сохранить» (список
    /// обновляется как раз там) — хотя стирать его полагается только при правке настроек.
    /// Поэтому запоминаем имя ДО чистки и возвращаем ПОСЛЕ, когда список уже набит.
    /// </summary>
    private void RefreshSavedReportNames()
    {
        var name = ReportName;

        SavedReportNames.Clear();
        foreach (var saved in UserSettings.Current.SavedReports
                     .Select(r => r.Name)
                     .Where(n => !string.IsNullOrWhiteSpace(n)))   // порядком пользователя, как в «Отчётах пользователя» (решение пользователя, 23.10.2026; прежде по алфавиту)
        {
            SavedReportNames.Add(saved);
        }

        if (!string.Equals(ReportName, name, StringComparison.Ordinal))
        {
            ReportName = name;
        }

        // Список имён участвует в заголовке окна (имя показывается, только если отчёт сохранён).
        OnPropertyChanged(nameof(HeaderText));
    }

    [RelayCommand]
    private void SaveReport()
    {
        // Название отчёта — обычный пользовательский текст: обрезка по краям,
        // двойные пробелы в один, первая буква заглавная.
        var name = TextNorm.Normalize(ReportName);
        if (name.Length == 0)
        {
            _dialog.ShowMessage("Введите название отчёта.");
            Page = 2;
            SaveNameFocusRequested?.Invoke();
            return;
        }

        if (!Validate1())
        {
            return;
        }

        if (Chosen.Count == 0)
        {
            _dialog.ShowMessage("Добавьте хотя бы одно свойство в иерархию.");
            return;
        }

        var report = BuildReport(name);

        // Если отчёт был показан (пользователь заходил в 3-е окно) и вернулся — сохраняем строку
        // поиска И текущий провал (путь по уровням иерархии). Так пользовательский отчёт
        // открывается на том же уровне, где его сохранили; уровень = длина пути.
        FillSearch(report);


        // Замена отчёта с тем же именем.
        var list = UserSettings.Current.SavedReports;
        _savedSetup = report;
        UserOrder.Replace(list, report, r => string.Equals(r.Name, name, StringComparison.OrdinalIgnoreCase));   // на своём месте (порядок пользователя, 23.10.2026)

        // ЗАПИСЬ МОГЛА НЕ СОСТОЯТЬСЯ (файл настроек не прочитался, диск недоступен). Тогда отчёт
        // живёт только до конца сеанса — и сказать об этом надо: зелёная вспышка успеха на месте
        // неудачи хуже, чем ничего.
        if (!UserSettings.Current.Save())
        {
            _dialog.ShowMessage(
                "Отчёт сохранён только до конца работы программы: файл настроек недоступен "
                    + "(или не прочитался при запуске). Проверьте папку настроек.");
            RefreshSavedReportNames();
            return;
        }

        // НАЗВАНИЕ ОСТАВЛЯЕМ В ПОЛЕ. Оно нужно дальше: «Показать» подписывает им заголовок
        // третьего окна, а сразу после записи отчёт как раз и открывают. Стирается название
        // при первой же правке настроек (см. SettingsChanged) — тогда оно и правда перестаёт
        // соответствовать сохранённому.
        _leaveSnapshot = LeaveSnapshot();
        RefreshSavedReportNames(); // новый отчёт сразу доступен в выпадающем списке

        // ЗЕЛЁНАЯ ВСПЫШКА УСПЕХА на значке сохранения. Окно после записи не меняется вовсе
        // (название нарочно остаётся в поле), и другого знака, что отчёт сохранён, нет.
        AL.Views.UiFlash.Ok();
    }

    /// <summary>
    /// СОБРАТЬ ЗАПИСЬ НАСТРОЙКИ — одну и ту же и для сохранения пользовательского отчёта, и для
    /// запоминания настроек между сеансами. Два разных сборщика однажды разошлись бы, и одна из
    /// настроек тихо перестала бы сохраняться.
    /// </summary>
    private SavedReport BuildReport(string name)
    {
        return new SavedReport
        {
            Name = name,
            Id = UserSettings.Current.SavedReports.FirstOrDefault(r =>
                string.Equals(r.Name, name, StringComparison.OrdinalIgnoreCase))?.Id,
            // СПИСОК СУБЪЕКТОВ БОЛЬШЕ НЕ ХРАНИМ: окно их выбора убрано, а отбор идёт критерием
            // иерархии «Субъект: Имя». Полуживое поле давало разный отчёт из настройки и из
            // «Отчётов пользователя».
            SubjectIds = new List<int>(),
            SubjectNames = new List<string>(),
            PeriodPreset = PeriodPreset,
            DateFrom = DateFromText.Trim(),
            // «Текущий момент» сохраняем как ОТКРЫТЫЙ конец (пусто): при открытии отчёта он снова
            // станет живым «сейчас», а не замёрзнет на дате сохранения.
            DateTo = EndIsNow ? string.Empty : DateToText.Trim(),
            UseQuantity = UseQuantity,
            UseMass = UseMass,
            UseSum = UseSum,
            UseVolume = UseVolume,
            UseLength = UseLength,
            UseArea = UseArea,
            UserMeasures = CheckedUserMeasures().Select(k => new SavedUserMeasure { Category = k.Category, Name = k.Name }).ToList(),
            UnitIds = UnitPicks.Values.Concat(UserMeasureChoices.Select(c => c.Unit).OfType<ReportUnitPick>())
                .Where(p => p.Selected is not null)
                .ToDictionary(p => AL.Data.ReportMeasure.Key(p.Measure), p => p.Selected!.Unit.Id)
                .Concat(ChosenTimeUnitIds())
                .ToDictionary(kv => kv.Key, kv => kv.Value),
            UseProfit = UseProfit,
            UseNameCount = UseNameCount,
            UseCost = UseCost,
            UseWorkTime = UseWorkTime,
            UseConsumed = UseConsumed,
            UseSpent = UseSpent,
            UseWear = UseWear,
            UseCostWear = UseCostWear,
            WorkInMoney = WorkInMoney,
            UseWorkCost = UseWorkCost,
            HideZeroValues = HideZeroValues,
            HideEmptyBranches = HideEmptyBranches,
            PriceAtPeriodEnd = PriceAtPeriodEnd,
            UseFactors = UseFactors,
            FactorAtPeriodEnd = FactorAtPeriodEnd,
            FilterPlannedKind = FilterPlanned,

            // СТАРОЕ ПОЛЕ ПИШЕМ СОГЛАСОВАННО С НОВЫМ. Без этого «Все» (Kind = пусто)
            // читалось бы обратно как «Фактический»: разбор берёт старое поле, а у него
            // значение по умолчанию — false. Отчёт возвращался бы не тем, каким сохранён.
            FilterPlanned = FilterPlanned switch
            {
                CurrentObjectsViewModel.PlannedActual => (bool?)false,
                CurrentObjectsViewModel.PlannedAny => true,
                _ => null
            },
            FilterComposite = FilterComposite,
            FilterComplex = FilterComplex,
            FilterObjectType = FilterObjectType,
            FilterReserveCode = FilterReserve,
            FilterQuantity = FilterQuantity,
            FilterSubjectLink = FilterSubjectLink,
            ExcludeOverdue = ExcludeOverdue,
            PlannedByArrival = PlannedByArrival,
            UseRegistrationMoment = UseRegistrationMoment,
            ReportStandard = ReportStandard,
            UseOpening = UseOpening,
            UseTurnover = UseTurnover,
            UseClosing = UseClosing,
            TurnoverCumulative = TurnoverCumulative,
            HideEmpty = HideEmpty,
            HideZeroRows = HideZeroRows,
            TurnoverExpanded = TurnoverExpanded,
            TurnoverIncome = TurnoverIncome,
            TurnoverExpense = TurnoverExpense,
            Hierarchy = Chosen.Select(c => new SavedChar
            {
                Category = c.Category,
                Name = c.Name,
                FilterNegated = c.FilterNegated,
                FilterValues = c.FilterValues.ToList(),
                LinkedExpenseName = c.LinkedExpenseName,
                LinkedExpenseCategory = c.LinkedExpenseCategory,
                GroupId = c.GroupId
            }).ToList(),
            ColumnHierarchy = ColumnChosen.Select(c => new SavedChar
            {
                Category = c.Category,
                Name = c.Name,
                FilterNegated = c.FilterNegated,
                FilterValues = c.FilterValues.ToList(),
                LinkedExpenseName = c.LinkedExpenseName,
                LinkedExpenseCategory = c.LinkedExpenseCategory,
                GroupId = c.GroupId
            }).ToList(),
            // Субъект в иерархии — авто (следует за текущим) или зафиксирован пользователем.
            SubjectAuto = _autoSubject
        };
    }

    /// <summary>
    /// Строка поиска: у показанного в этом сеансе отчёта – своя, у загруженного и не показанного – та, с которой он
    /// был сохранён (и только у него же, по имени).
    /// </summary>
    private void FillSearch(SavedReport report)
    {
        if (_lastReport is not null)
        {
            report.SearchText = _lastReport.SearchText ?? string.Empty;
        }
        else if (string.Equals(report.Name, _loadedName, StringComparison.OrdinalIgnoreCase))
        {
            // Отчёт в этом сеансе не показывали — берём путь и поиск ТОГО ЖЕ отчёта, настройку
            // которого правим. Иначе они молча обнулялись бы. Имя сверяем нарочно: сохраняя под
            // ДРУГИМ именем, пользователь заводит другой отчёт, и чужой провал с чужим поиском
            // ему не нужны.
            report.SearchText = _loadedSearch;
        }
    }

    /// <summary>Проверить параметры первой страницы.</summary>
    private bool Validate1()
    {
        // Субъект здесь больше не выбирается: он задаётся критерием иерархии «Субъект: имя = …»
        // во 2-м окне (по умолчанию — текущий субъект). Поэтому проверки выбора субъекта нет.
        if (!(UseQuantity || UseMass || UseSum || UseVolume || UseLength || UseArea
              || UseCost || UseWorkTime || UseConsumed || UseSpent || UseProfit || UseWear || UseNameCount || UserMeasureChoices.Any(c => c.IsChecked)))
        {
            _dialog.ShowMessage(
                "Выберите хотя бы одно числовое поле (количество, масса, номинал, объём, длина, площадь, "
                    + "трудовое время, прибыль/убыток, износ, стоимость или себестоимость).");
            return false;
        }

        if (!(UseOpening || UseTurnover || UseClosing))
        {
            _dialog.ShowMessage("Выберите, что показывать: остатки на начало, обороты или остатки на конец.");
            return false;
        }

        // ЗАПРЕТА «промежутки только при включённых оборотах» ЗДЕСЬ БОЛЬШЕ НЕТ. Он стоял, пока
        // у промежутков не было остатков (одни крестики). Теперь остаток промежутка считается
        // на его ГРАНИЦЫ, и ведомость по месяцам с одними остатками — законный отчёт: конец
        // одного месяца сходится с началом следующего.
        return TryReadPeriod(out _, out _);
    }

    private bool TryReadPeriod(out DateTime? from, out DateTime? to)
    {
        from = null;
        to = null;

        var f = DateFromText.Trim();
        if (f.Length > 0)
        {
            if (!TryParse(f, out var fv))
            {
                _dialog.ShowMessage("Ошибочный формат начала периода. Ожидается ДД-ММ-ГГГГ ЧЧ:ММ.");
                return false;
            }

            from = fv;
        }

        // Конец в режиме «текущий момент» — берём ЖИВОЙ AppClock.Now на момент расчёта (а не то, что
        // показано в поле): так в отчёт попадает всё, добавленное вплоть до нажатия «Показать».
        if (EndIsNow)
        {
            to = AppClock.Now;
        }
        else
        {
            var t = DateToText.Trim();
            if (t.Length > 0)
            {
                if (!TryParse(t, out var tv))
                {
                    _dialog.ShowMessage("Ошибочный формат конца периода. Ожидается ДД-ММ-ГГГГ ЧЧ:ММ.");
                    return false;
                }

                to = tv;
            }
        }

        if (from is not null && to is not null && from > to)
        {
            _dialog.ShowMessage("Начало периода не может быть позже конца.");
            return false;
        }

        return true;
    }

    public static bool TryParse(string s, out DateTime value)
        => DateTime.TryParseExact(s, DateFormat, CultureInfo.CurrentCulture, DateTimeStyles.None, out value)
           || DateTime.TryParse(s, CultureInfo.CurrentCulture, DateTimeStyles.None, out value);

    // ==================== Персистентность ====================

    /// <summary>
    /// Значения по умолчанию (новый сеанс начинается с них — параметры между сеансами
    /// не сохраняются). Текущий субъект подставляется при открытии окна (EnsureDefaultSubject).
    /// </summary>
    private void Restore()
    {
        _loading = true;
        try
        {
            SelectedSubjects.Clear();
            OnPropertyChanged(nameof(SubjectsText));

            // Начало периода по умолчанию — «с самого начала», показанное явно как 01-01-0000
            // (по просьбе: понятнее пустого поля). По смыслу это открытое начало.
            DateFromText = BeginningDate;
            // Конец периода по умолчанию — ТЕКУЩИЙ МОМЕНТ Системы (не пусто), и он «тикает»: таймер
            // в представлении зовёт SyncEndToNow, пока EndIsNow. При показе конец берётся ЖИВЫМ
            // (Show/TryReadPeriod: EndIsNow → to = AppClock.Now на момент расчёта), поэтому объекты,
            // добавленные в текущем сеансе, всегда попадают в отчёт. Прежний баг — замороженный на
            // времени запуска конец — устранён именно тем, что конец живой, а показанное — только вид.
            EndIsNow = true;
            DateToText = AppClock.Now.ToString(DateFormat, CultureInfo.CurrentCulture);
            PeriodPreset = Custom;

            // Значения по умолчанию (по просьбе): числовые поля — нет; остатки на начало и
            // обороты — нет; остатки на конец — да; обороты (когда включат) развёрнутые с
            // приходом и расходом; «прочее» (скрытия) — нет.
            // Числовые поля по умолчанию — ВСЕ включены (по просьбе).
            UseQuantity = true;
            UseMass = true;
            UseSum = true;
            UseFactors = UserSettings.Current.UseFactors;
            FactorAtPeriodEnd = UserSettings.Current.FactorAtPeriodEnd;
            // Объём, длина, площадь – по умолчанию как их показ в «Параметрах системы» (этап 6;
            // показ по умолчанию снят – кто новые измерители не ведёт, пустых столбцов не видит).
            UseVolume = MeasureDisplay.IsOn(AL.Data.Measures.Volume);
            UseLength = MeasureDisplay.IsOn(AL.Data.Measures.Length);
            UseArea = MeasureDisplay.IsOn(AL.Data.Measures.Area);
            CheckUserMeasures(null);
            ApplyUnitIds(null); // единицы – текущие («Единицы измерения»)
            ApplyProfitUnitId(null);
            UseProfit = false;
            UseNameCount = false;

            UseCost = true;
            // Рабочее время и учёт труда в стоимости по умолчанию ВЫКЛЮЧЕНЫ (решение
            // пользователя): труд считают не в каждом хозяйстве.
            UseWorkTime = false;
            UseConsumed = false;
            UseSpent = false;
            UseWear = false;
            UseCostWear = false;
            // Измеритель «Рв» по умолчанию НАТУРАЛЬНЫЙ: так отчёт вёл себя до этой настройки.
            WorkInMoney = false;
            UseWorkCost = false;
            HideZeroValues = true;      // первые четыре галочки «Прочего» – по умолчанию да (решение пользователя, 21.10.2026)
            HideEmptyBranches = true;
            // Цена для «Стоимости» по умолчанию — на ТЕКУЩИЙ момент Системы. Коэффициенты перевода
            // — параметр системы (19.09.2026), настройка отчёта их не сбрасывает.
            PriceAtPeriodEnd = false;

            // Иконочные фильтры «Отбор объектов» — по умолчанию ПУСТЫЕ, ВСЕ ДО ОДНОГО
            // (решение пользователя, 09.09.2026): отбор задаёт человек, а не окно. Прежде «Пл»
            // начинал с «фактических», и объяснить, почему плановых в отчёте нет, было нечем —
            // фильтр выглядел незаданным, а отбирал.
            FilterComposite = null;
            FilterComplex = null;
            FilterPlanned = null;
            FilterObjectType = null;
            FilterReserve = null;
            FilterQuantity = null;
            FilterSubjectLink = null;
            // Нижние чекбоксы по умолчанию: HideEmpty, HideZeroRows – ДА; ExcludeOverdue – НЕТ.
            ExcludeOverdue = false;
            // Плановые — ПО МОМЕНТУ РЕГИСТРАЦИИ (умолчание, как было до 10.09.2026).
            PlannedByArrival = false;
            UseRegistrationMoment = false;
            ReportStandard = string.Empty;

            UseOpening = false;
            UseTurnover = false;
            UseClosing = true;
            TurnoverCumulative = false;
            HideEmpty = true;
            HideZeroRows = true;

            TurnoverExpanded = true;
            TurnoverIncome = true;
            TurnoverExpense = true;

            Chosen.Clear();
            Renumber();
            ColumnChosen.Clear();
            RenumberColumns();
        }
        finally
        {
            _loading = false;
        }
    }

    /// <summary>Показана ли настройка как модальное окно (из «Отчётов сохранённых»):
    /// тогда доступна кнопка «Закрыть», возвращающая к списку.</summary>
    [ObservableProperty]
    private bool _isModalHost;

    [RelayCommand]
    private void Close() => _shell.CloseModal(false);

    /// <summary>Предзаполнить настройку из сохранённого отчёта (для правки и повторного
    /// сохранения). Пресет периода пересчитывается на текущий момент, произвольный — из дат.</summary>
    public void LoadFrom(SavedReport report)
    {
        _savedSetup = report;
        _loading = true;
        try
        {
            // ПОИСК – ТЕПЕРЬ ЭТОГО отчёта, а показанный ранее (может быть, совсем другой) к делу больше не относится.
            _lastReport = null;
            _loadedSearch = report.SearchText ?? string.Empty;
            _loadedName = report.Name ?? string.Empty;

            SelectedSubjects.Clear();
            foreach (var id in report.SubjectIds)
            {
                var s = _allSubjects.FirstOrDefault(x => x.Id == id);
                if (s is not null)
                {
                    SelectedSubjects.Add(s);
                }
            }

            OnPropertyChanged(nameof(SubjectsText));

            var preset = string.IsNullOrEmpty(report.PeriodPreset) ? Custom : report.PeriodPreset;
            PeriodPreset = preset;
            if (!string.Equals(preset, Custom, StringComparison.Ordinal))
            {
                var (f, t) = ComputePresetPeriod(preset, AppClock.Now);
                DateFromText = f == DateTime.MinValue
                    ? BeginningDate   // «3000 г.» и «По умолчанию» — открытое начало, показанное явно
                    : f.ToString(DateFormat, CultureInfo.CurrentCulture);
                DateToText = t.ToString(DateFormat, CultureInfo.CurrentCulture);
                // «По умолчанию» — единственный пресет с ЖИВЫМ концом (текущий момент), у прочих
                // конец задан числом. Здесь идёт восстановление при _loading, поэтому обработчик
                // OnPeriodPresetChanged промолчал и EndIsNow нужно выставить руками.
                EndIsNow = string.Equals(preset, DefaultPeriod, StringComparison.Ordinal);
            }
            else
            {
                DateFromText = report.DateFrom;
                // Пустой конец в сохранённом отчёте = «текущий момент» (живой), иначе — фиксированная дата.
                EndIsNow = string.IsNullOrWhiteSpace(report.DateTo);
                DateToText = EndIsNow
                    ? AppClock.Now.ToString(DateFormat, CultureInfo.CurrentCulture)
                    : report.DateTo;
            }

            UseQuantity = report.UseQuantity;
            UseMass = report.UseMass;
            UseSum = report.UseSum;
            UseVolume = report.UseVolume;
            UseLength = report.UseLength;
            UseArea = report.UseArea;
            CheckUserMeasures(report.UserMeasures);
            ApplyUnitIds(report.UnitIds);
            ApplyProfitUnitId(report.UnitIds);
            UseProfit = report.UseProfit;
            UseNameCount = report.UseNameCount;

            UseCost = report.UseCost;
            UseWorkTime = report.UseWorkTime;
            UseConsumed = report.UseConsumed;
            UseSpent = report.UseSpent;
            UseWear = report.UseWear;
            UseCostWear = report.UseCostWear;
            WorkInMoney = report.WorkInMoney;
            UseWorkCost = report.UseWorkCost;
            HideZeroValues = report.HideZeroValues;
            HideEmptyBranches = report.HideEmptyBranches;
            // ПУСТОЕ ЗНАЧЕНИЕ ПОДПИСЫВАЕТСЯ ВСЕГДА (решение пользователя, 10.09.2026): галочка
            // скрыта, и сохранённый отчёт со снятой её не возвращает.
            PriceAtPeriodEnd = report.PriceAtPeriodEnd;
            UseFactors = report.UseFactors;
            FactorAtPeriodEnd = report.FactorAtPeriodEnd;

            FilterPlanned = report.PlannedKind();
            FilterComposite = report.FilterComposite;
            FilterComplex = report.FilterComplex;
            FilterObjectType = report.FilterObjectType;
            FilterReserve = report.FilterReserveCode;
            FilterQuantity = report.FilterQuantity;
            FilterSubjectLink = report.FilterSubjectLink;
            ExcludeOverdue = report.ExcludeOverdue;
            PlannedByArrival = report.PlannedByArrival;
            UseRegistrationMoment = report.UseRegistrationMoment;
            ReportStandard = StandardOf(report);

            UseOpening = report.UseOpening;
            UseTurnover = report.UseTurnover;
            UseClosing = report.UseClosing;
            TurnoverCumulative = report.TurnoverCumulative;
            HideEmpty = report.HideEmpty;
            HideZeroRows = report.HideZeroRows;

            TurnoverExpanded = report.TurnoverExpanded;
            TurnoverIncome = report.TurnoverIncome;
            TurnoverExpense = report.TurnoverExpense;

            Chosen.Clear();
            foreach (var h in report.Hierarchy)
            {
                Chosen.Add(new CharacteristicItem(h.Category, h.Name)
                {
                    FilterNegated = h.FilterNegated,
                    FilterValues = h.FilterValues is { Count: > 0 }
                        ? h.FilterValues.ToList()
                        : System.Array.Empty<string>(),
                    LinkedExpenseName = h.LinkedExpenseName,
                    LinkedExpenseCategory = h.LinkedExpenseCategory,
                    GroupId = h.GroupId
                });
            }

            ColumnChosen.Clear();
            foreach (var h in report.ColumnHierarchy ?? new System.Collections.Generic.List<SavedChar>())
            {
                ColumnChosen.Add(new CharacteristicItem(h.Category, h.Name)
                {
                    FilterNegated = h.FilterNegated,
                    FilterValues = h.FilterValues is { Count: > 0 }
                        ? h.FilterValues.ToList()
                        : System.Array.Empty<string>(),
                    LinkedExpenseName = h.LinkedExpenseName,
                    LinkedExpenseCategory = h.LinkedExpenseCategory,
                    GroupId = h.GroupId
                });
            }

            // Восстанавливаем режим субъекта из отчёта: авто (следовать за текущим) или
            // зафиксированный. При открытии окна OnOpened → SyncAutoSubjectToCurrent подставит
            // текущего, если режим авто.
            _autoSubject = report.SubjectAuto;

            Renumber();
            RenumberColumns();
            ReportName = report.Name;
        }
        finally
        {
            _loading = false;
        }

        _leaveSnapshot = LeaveSnapshot();

        // СТРАНИЦУ ЗДЕСЬ НЕ СТАВИМ. Окно ещё не открылось, а отложенный `OnOpened` всё равно
        // переставит её сам — на первую (см. там же). Прежнее `Page = 2` тут же грузило
        // деревья, и после `OnOpened` они читались из базы во второй раз: пользователь дважды
        // ждал песочные часы.
    }

    /// <summary>
    /// ЗАПОМНИТЬ НАСТРОЙКУ ДО СЛЕДУЮЩЕГО ЗАПУСКА. Пишем в память настроек ту же запись, что и у
    /// сохранённого отчёта, только безымянную: на диск она уйдёт при выходе из программы (общая
    /// запись настроек). Раньше настройка жила лишь до конца сеанса — и всякий раз собиралась
    /// заново, хотя работают обычно с одним и тем же отчётом.
    /// </summary>
    private void RememberSettings()
    {
        if (_loading)
        {
            return;
        }

        var report = BuildReport(TextNorm.Normalize(ReportName));
        FillSearch(report);
        UserSettings.Current.LastReportSetup = report;
    }

    /// <summary>
    /// НАСТРОЙКА ПРИВЯЗАНА К ОТЧЁТУ ПОЛЬЗОВАТЕЛЯ (решение пользователя, 12.10.2026): в поле «Сохранить отчёт как
    /// пользовательский» – его название, и правка настроек его не стирает. Ставят «Настроить» при выделенном отчёте и
    /// «Добавить»; Ctrl+«Настроить» – проход без привязки (сохранение в общем порядке).
    /// </summary>
    public bool BoundToReport { get; private set; }

    // Переименование в списке не должно превращать открытую настройку в новый отчёт.
    internal void ReportRenamed(string oldName, string newName)
    {
        bool Matches(string? name) => string.Equals(name, oldName, StringComparison.OrdinalIgnoreCase);
        if (UserSettings.Current.LastReportSetup is { } last && Matches(last.Name)) last.Name = newName;
        if (_savedSetup is { } saved && Matches(saved.Name)) saved.Name = newName;
        if (Matches(_loadedName)) _loadedName = newName;
        if (_leaveSnapshot is { } json)
        {
            var snapshot = System.Text.Json.JsonSerializer.Deserialize<SavedReport>(json);
            if (snapshot is not null && Matches(snapshot.Name))
            {
                snapshot.Name = newName;
                _leaveSnapshot = System.Text.Json.JsonSerializer.Serialize(snapshot);
            }
        }
        if (Matches(ReportName))
        {
            var loading = _loading;
            _loading = true;
            try { ReportName = newName; }
            finally { _loading = loading; }
        }
        RefreshSavedReportNames();
    }

    /// <summary>«Настроить» при выделенном отчёте: настройки отчёта, его название в поле сохранения.</summary>
    public void BindTo(SavedReport report)
    {
        // УЖЕ ПРИВЯЗАНЫ К ЭТОМУ ОТЧЁТУ – ПРАВКУ НЕ ТРОГАЕМ (ошибка пользователя, 12.10.2026; тест 236): ушли посмотреть цену эталона
        // и вернулись – повторная загрузка сохранённого стёрла бы несохранённые изменения.
        if (BoundToReport
            && string.Equals(TextNorm.Normalize(ReportName), TextNorm.Normalize(report.Name), StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        LoadFrom(report);
        BoundToReport = true;
        OnPropertyChanged(nameof(HeaderText));
    }

    private readonly SavedReport _defaultReport;
    public event Action? SaveNameFocusRequested;
    private SavedReport? _savedSetup;
    private string? _leaveSnapshot;
    private string LeaveSnapshot() => System.Text.Json.JsonSerializer.Serialize(BuildReport(ReportName));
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

    /// <summary>При уходе из настройки возвращаем последнюю сохранённую версию.</summary>
    public void DiscardUnsavedChanges()
    {
        // Уход уже мог обработать «Нет»; не перечитывать деревья второй раз.
        if (_leaveSnapshot is not null && LeaveSnapshot() == _leaveSnapshot) return;
        LoadFrom(_savedSetup ?? _defaultReport);
        RememberSettings();
    }

    internal SavedReport CreateDefaultReport(string name) => _defaultReport.CopyAs(name);

    /// <summary>Ctrl+«Настроить»: без привязки – поле сохранения пусто, сохраняют в общем порядке.</summary>
    public void StartUnbound()
    {
        BoundToReport = false;
        OnPropertyChanged(nameof(HeaderText));
        _loading = true;
        try
        {
            ReportName = string.Empty;
            // Безымянная настройка начинается с собственной иерархии по умолчанию,
            // даже если перед ней открывали сохранённый отчёт с другими уровнями.
            Chosen.Clear();
            EnsureDefaultHierarchy();
            _savedSetup = BuildReport(string.Empty);
            _leaveSnapshot = LeaveSnapshot();
        }
        finally
        {
            _loading = false;
        }
    }

    /// <summary>Записать запомненную настройку на диск (при уходе с окна настройки). На каждой
    /// правке файл не пишем — правок за сеанс сотни, а толк от записи один и тот же.</summary>
    public void PersistSettings()
    {
        RememberSettings();
        UserSettings.Current.Save();
    }

    /// <summary>
    /// НАСТРОЙКИ ОТЧЁТА ИЗМЕНИЛИСЬ. Зовётся отовсюду, где пользователь что-то переставил:
    /// период, числовые поля, отборы, валюта, иерархия строк и столбцов, субъекты. Само
    /// построение отчёта настроек НЕ меняет и сюда не заходит.
    ///
    /// Что здесь делается: ГАСИТСЯ НАЗВАНИЕ СОХРАНЁННОГО ОТЧЁТА. Название остаётся в поле
    /// после записи — им подписан заголовок третьего окна («Остатки и обороты (Склад)»), и
    /// стирать его сразу было бы неверно: отчёт показывают ПОСЛЕ сохранения, и подписывать
    /// его «без имени» не за что. Но как только настройки тронули, название перестало
    /// соответствовать сохранённому под ним отчёту — вот тогда его и убираем. Дальше отчёт
    /// снова «без имени», пока его не сохранят.
    ///
    /// Загрузка сохранённого отчёта в настройку (<c>LoadFrom</c>) идёт под флагом
    /// <c>_loading</c> — она переставляет всё подряд, и без этой проверки только что
    /// подставленное название стёрлось бы первым же присваиванием.
    ///
    /// ЗАОДНО НАСТРОЙКА ЗАПОМИНАЕТСЯ (RememberSettings) — в память; на диск она уходит при
    /// закрытии окна и при выходе из программы. Так следующий запуск открывает то же, с чем
    /// работали, а не умолчания.
    /// </summary>
    private void SettingsChanged()
    {
        RefreshOrderCommands();
        if (_loading)
        {
            return;
        }

        // ПРИВЯЗАННАЯ НАСТРОЙКА (пришли из «Отчётов пользователя» кнопкой «Настроить» или «Добавить», 12.10.2026) имя
        // хранит: правят именно этот отчёт, сохранение его и перезапишет.
        if (ReportName.Length > 0 && !BoundToReport)
        {
            ReportName = string.Empty;
        }

        // И ЗАПОМИНАЕМ НАСТРОЙКУ — в память; на диск она уйдёт при выходе из программы либо при
        // закрытии окна (PersistSettings). Писать файл на каждую галочку незачем.
        RememberSettings();
    }
}

/// <summary>
/// Строка выпадающего меню эталонов: <see cref="Name"/> — название денежного объекта, оно и
/// записывается в настройку и в сохранённый отчёт; <see cref="Label"/> — то, что видно.
/// Сейчас они совпадают: валюту в скобках Система больше не приписывает — нужна она в списке
/// или нет, решает пользователь, вписывая её в само название объекта.
/// </summary>
public sealed record StandardChoice(string Name, string Label);
