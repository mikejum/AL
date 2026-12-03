using System.Collections.ObjectModel;
using AL.Data;
using AL.Services;
using AL.Views;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace AL.ViewModels;

/// <summary>Поля справочника объектов в дереве (см. <see cref="ReferenceNavViewModel.ObjectScope"/>).</summary>
public enum ObjectFieldsScope
{
    /// <summary>Все поля (прежний вид).</summary>
    All,

    /// <summary>«Свойства объектов» и вкладка «Объекты» отчёта: без валюты, цены, коэффициентов и признаков.</summary>
    Regular,

    /// <summary>«Цены и коэффициенты» (настройка): «Название», «Валюта», «Цена», коэффициенты.</summary>
    Service,

    /// <summary>
    /// Отчёт, вкладка «Цены и коэффициенты» (решение пользователя, 07.10.2026; прежде – половина «Служебного»): «Валюта»,
    /// «Цена», коэффициенты – БЕЗ «Названия»: таблицы здесь нет, а название выбирают на вкладке «Объекты».
    /// </summary>
    Prices,

    /// <summary>Отчёт, вкладка «Служебные» (07.10.2026): признаки «Фт», «Сч», «Вщ», «Пл», «Рз» – тоже без «Названия».</summary>
    Traits,
}

/// <summary>
/// ПЕРВАЯ СТРАНИЦА СПРАВОЧНИКА — дерево навигации.
///
/// Когда у свойств появляются свои справочники, а у их свойств — свои, разобраться в
/// череде таблиц по одним кнопкам невозможно. Дерево показывает всю связку разом:
/// справочник, его свойства и то, какие из них расширены.
///
/// Ветвь выбирают и переходят — в саму таблицу свойств или в дополнительный справочник.
/// </summary>
public sealed partial class ReferenceNavViewModel : NavItemViewModel
{
    private readonly IReferenceRepository _repo;
    private readonly IDialogService _dialog;
    private readonly IShellHost _shell;
    private readonly string _title;
    private readonly string _ownerTable;
    private readonly Func<NavItemViewModel> _openOwner;

    /// <param name="ownerTable">
    /// Таблица-владелец, от которой строится дерево: «Поля операции», «Поля фазы»,
    /// «Справочник субъектов», «Справочник объектов».
    /// </param>
    /// <param name="openOwner">Чем открывается сам справочник (его таблица свойств).</param>
    public ReferenceNavViewModel(IReferenceRepository repo, IDialogService dialog, IShellHost shell,
        string title, string ownerTable, Func<NavItemViewModel> openOwner)
    {
        _repo = repo;
        _dialog = dialog;
        _shell = shell;
        _title = title;
        _ownerTable = ownerTable;
        _openOwner = openOwner;
    }

    public override string Title => _title;

    private string _headerText = "Связанные таблицы";

    public override string HeaderText => _headerText;

    /// <summary>Заголовок ПЕРВОГО окна справочника (страница дерева связей). По умолчанию общий;
    /// в меню задаётся с уточнением справочника — «Связанные таблицы: Объекты» и т. п.</summary>
    public string HeaderCaption
    {
        set => _headerText = value;
    }

    /// <summary>
    /// Дерево — ПЕРВЫЙ экран пункта меню (а не иконка над таблицей). Тогда пункт меню
    /// показывает саму эту модель, таблицы открываются через «Перейти», а структура
    /// (поля) редактируется только в дереве. Ставится при сборке меню (сейчас — только
    /// «Справочник объектов»). От этого зависят: показ страницей (MainViewModel.Navigate),
    /// поведение «Перейти» на корне (открыть таблицу, а не закрыть стопку) и скрытие
    /// кнопок «Поля»/«Дерево» на открываемых таблицах.
    /// </summary>
    public bool OpensAsPage { get; set; }

    /// <summary>
    /// Дерево показано ВСТРОЕННЫМ ОКНОМ (значком «иерархия» из таблицы, из окна ввода записи),
    /// а не первым экраном пункта меню. Ставится на время показа теми, кто его показывает.
    /// <para>
    /// Нужно ЗАГОЛОВКУ. У дерева-страницы (<see cref="OpensAsPage"/>) своя шапка спрятана:
    /// заголовок страницы рисует главное окно, и две шапки двоились бы. Но встроенным окном то
    /// же самое дерево показывается ПОВЕРХ страницы — главное окно тогда не рисует ничего, и
    /// окно оставалось без заголовка вовсе.
    /// </para>
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowOwnHeader))]
    private bool _shownAsWindow;

    /// <summary>Рисовать СВОЮ шапку: всегда, кроме дерева-страницы, показанного страницей.</summary>
    public bool ShowOwnHeader => !OpensAsPage || ShownAsWindow;

    /// <summary>
    /// Показать дерево по значку «иерархия» из окна таблицы (допсправочник, словарь, старый
    /// редактор) — встроенным окном с «Назад».
    /// <para>
    /// ⚠️ РАЗДЕЛ ОБЩЕГО ДЕРЕВА «СВОЙСТВА» (<see cref="Combined"/>) ОТДЕЛЬНО НЕ ПОКАЗЫВАЕТСЯ (решение пользователя,
    /// 07.10.2026; прежде так – страница фаз): дерево одно на все разделы. Стопка окон закрывается, показывается
    /// страница «Свойства» с выбранным корнем раздела.
    /// </para>
    /// </summary>
    public void ShowFromTable()
    {
        Load();

        if (Combined is { } combined)
        {
            _shell.CloseAllModals();
            combined.Reveal(this);
            return;
        }

        // Своя шапка — у встроенного окна: заголовок страницы главное окно поверх него не рисует.
        // ВОЗВРАЩАЕМ ПРЕЖНЕЕ ЗНАЧЕНИЕ, А НЕ «нет»: одно и то же дерево показывается ВЛОЖЕННО
        // (дерево → таблица по «Перейти» → снова значок иерархии). Закрывшись, внутреннее окно
        // погасило бы признак, и наружное, всё ещё открытое, осталось бы без шапки.
        var wasWindow = ShownAsWindow;
        ShownAsWindow = true;
        try
        {
            _shell.ShowModal(this, blocksMenu: false);
        }
        finally
        {
            ShownAsWindow = wasWindow;
        }
    }

    /// <summary>
    /// Сторона фаз для этого дерева: <c>false</c> — приход, <c>true</c> — расход, <c>null</c> —
    /// дерево не про фазы (обычные справочники). Когда задана, дерево «Поля фазы» показывает и
    /// правит поля ТОЛЬКО этой стороны (у прихода и расхода поля разные). Две стороны — два таких
    /// дерева, два раздела общего дерева «Свойства».
    /// </summary>
    public bool? PhaseSide { get; set; }

    /// <summary>
    /// Дерево показывается в НАСТРОЙКЕ ОТЧЁТА (выбор характеристик), а не в разделе «Настройка».
    /// Тогда из него убираются поля, которые характеристикой отчёта быть не могут: служебная
    /// «Цена» справочника объектов (денежное значение, а не признак) и «Комментарий» операции
    /// (свободный текст). В самом справочнике оба поля показываются как обычно.
    /// </summary>
    public bool ForReport { get; set; }

    /// <summary>
    /// КАКИЕ ПОЛЯ СПРАВОЧНИКА ОБЪЕКТОВ ПОКАЗЫВАЕТ ДЕРЕВО (решение пользователя, 06.10.2026). Служебные поля,
    /// связанные с измерителями, – «Валюта», «Цена», коэффициенты – живут отдельным деревом «Цены и коэффициенты»
    /// (кнопка из «Единиц измерения»), а признаки «Фт», «Сч», «Вщ», «Пл», «Рз» нужны только отчётам (вкладка
    /// «Служебное»). У прочих таблиц не действует.
    /// </summary>
    public ObjectFieldsScope ObjectScope { get; set; }

    /// <summary>Дерево «Цены и коэффициенты» (и вкладка «Служебное» отчёта): структура заперта целиком.</summary>
    private bool IsServiceScope => ObjectScope is ObjectFieldsScope.Service or ObjectFieldsScope.Prices or ObjectFieldsScope.Traits;

    /// <summary>Вкладки отчёта «Цены и коэффициенты» и «Служебные»: без «Названия» (решение пользователя, 07.10.2026).</summary>
    private bool IsNamelessScope => ObjectScope is ObjectFieldsScope.Prices or ObjectFieldsScope.Traits;

    /// <summary>
    /// «НАЗВАНИЕ» ВКЛАДКИ «СЛУЖЕБНОЕ» НЕ ПЕРЕТАСКИВАЕТСЯ (решение пользователя, 06.10.2026): оно есть и на вкладке
    /// «Объекты» – дублировать выбор незачем, а путать пользователя нельзя. Узел показан, к нему привязаны прочие.
    /// </summary>
    public bool IsPickBlocked(ObjectHistoryNode? node)
        => IsServiceScope && node is not null && _map.TryGetValue(node, out var e) && e.IsKey;

    /// <summary>
    /// ДЕРЕВО, ЗАДАННОЕ НАМЕРТВО, — цепочка вложенных ветвей вместо структуры справочника
    /// («Год → Квартал → Месяц → Неделя → День»). Нужна «Периодам»: такого справочника в базе
    /// нет и быть не может (промежуток вычисляется из даты движения), а показывать эти ветви
    /// надо тем же деревом, что и все прочие свойства, — иначе выбор свойств разъехался бы на
    /// два непохожих способа.
    ///
    /// Пусто — обычное дерево из базы. Задано — база не читается вовсе: ни структуры, ни
    /// словаря значений (значений у промежутка нет, есть только он сам).
    /// </summary>
    public IReadOnlyList<string>? FixedChain { get; set; }

    /// <summary>
    /// ВЕТВИ, ЗАДАННЫЕ НАМЕРТВО, РЯДОМ (решение пользователя, 13.10.2026: вкладка «Путь» «Трассировки» – по образцу «Служебных»):
    /// поля прямо под корнем, у каждого – словарь, известный заранее; null – значения числовые либо их неопределённое множество,
    /// словарь притушен. Задано – база не читается вовсе (как <see cref="FixedChain"/>).
    /// </summary>
    public IReadOnlyList<FixedBranch>? FixedFields { get; set; }

    /// <summary>Ветвь, заданная намертво, – её описание (словарь «Пути»: <see cref="FixedFields"/>).</summary>
    private readonly Dictionary<EditNode, FixedBranch> _fixedOf = new();

    /// <summary>
    /// Сам справочник (корневая таблица дерева). Нужен, когда иерархия скрыта: пункт меню
    /// тогда открывает не дерево, а сразу эту таблицу. Для «Субъектов»/«Объектов» это
    /// <see cref="ReferenceTableViewModel"/>, для полей операции/фазы — их страница.
    /// </summary>
    public NavItemViewModel Owner => _openOwner();

    public ObservableCollection<ObjectHistoryNode> Roots { get; } = new();

    // ==================== Общее дерево «1. Свойства» (решение пользователя, 07.10.2026) ====================

    /// <summary>
    /// Дерево – раздел общего дерева «Свойства» (<see cref="PropertiesViewModel"/>): на экране одно дерево всех разделов,
    /// панели и значки – этой модели, пока выбрана её ветвь. null – дерево показывается само по себе.
    /// </summary>
    public PropertiesViewModel? Combined { get; set; }

    /// <summary>Подпись корня («Объекты», «Фаза (по приходу)»…); null – «Свойства», как прежде.</summary>
    public string? RootCaption { get; set; }

    /// <summary>
    /// КОРЕНЬ – ЭТО САМО КЛЮЧЕВОЕ ПОЛЕ (решение пользователя, 07.10.2026; отчёт, вкладка «Отношения с...»): ветвь
    /// «Контрагенты (обязательства)» и есть «Имя» контрагента – у неё словарь имён, её выбирают в иерархию; ветви «Имени»
    /// нет, его подчинённые и прочие поля стоят прямо под корнем. Подпись корня – <see cref="RootCaption"/>.
    /// </summary>
    public bool KeyAsRoot { get; set; }

    /// <summary>Подсказка корня (разделы «Отношений с…»: кто этот субъект, 07.10.2026).</summary>
    public string? RootTip { get; set; }

    /// <summary>Без ветви «Чужие» под «Именем» (раздел «Потребители»: потребляют только свои и работники; решение пользователя, 11.10.2026).</summary>
    public bool WithoutOtherSide { get; set; }

    /// <summary>
    /// Без ветви «Свои» под «Именем» (раздел «Контрагенты»: свой контрагентом не бывает – между своими только передача и
    /// получение; решение пользователя, 12.10.2026).
    /// </summary>
    public bool WithoutOwnSide { get; set; }

    /// <summary>
    /// С ВЕТВЬЮ «ВЕЩИ» под «Именем» (разделы «Орудия (Ов)», «Предметы (Пв)» отчёта; решение пользователя, 14.10.2026): орудием и
    /// предметом бывает и вещь. Ветвь запертая, как ветви групп; словарь – названия вещей.
    /// </summary>
    public bool WithThings { get; set; }

    /// <summary>
    /// ТОЛЬКО КЛЮЧ (с <see cref="KeyAsRoot"/>): раздел – само ключевое поле, ветвей под ним нет (раздел «Орудия (Ов)» отчёта: все орудия
    /// трактуются как объекты – решение пользователя, 14.10.2026).
    /// </summary>
    public bool KeyOnly { get; set; }

    /// <summary>
    /// ВЕТВИ «Свои», «Работники», «Вещи» под «Названием» справочника объектов (разделы «Орудия (Ов)», «Предметы (Пв)» отчёта и
    /// «Трассировки»; решение пользователя, 18.10.2026). С <see cref="KeyOnly"/> прочих ветвей нет – только эти.
    /// </summary>
    public bool LaborSides { get; set; }

    /// <summary>
    /// ТОЛЬКО ПРОСМОТР (решение пользователя, 19.10.2026: «Контрагенты» в «Настройке → Свойства» – вместо ветви «Контрагент»): ветвей
    /// не заводят, не правят, не двигают, словарь и синонимы не меняются. Поля субъекта правятся в разделе «Субъекты».
    /// </summary>
    public bool ReadOnlyTree { get; set; }

    /// <summary>
    /// «[ВЫБРАННЫЙ ОБЪЕКТ]» ПЕРВЫМ В СЛОВАРЕ «НАЗВАНИЯ» (дерево «Трассировки»; решение пользователя, 18.10.2026): только корень
    /// обхода.
    /// </summary>
    public bool WithSelectedObject { get; set; }
    public bool WithSelectedSubject { get; set; }

    /// <summary>Что показывает дерево окна: общее дерево разделов либо своё.</summary>
    public ObservableCollection<ObjectHistoryNode> TreeRoots => Combined?.TreeRoots ?? Roots;

    /// <summary>Узел принадлежит этому дереву.</summary>
    public bool OwnsNode(ObjectHistoryNode node) => _map.ContainsKey(node);

    /// <summary>«Сохранить» окна: в общем дереве – все разделы разом, иначе – своё.</summary>
    public CommunityToolkit.Mvvm.Input.IRelayCommand SaveShownCommand => Combined?.SaveAllCommand ?? SaveCommand;

    /// <summary>Доступность «Сохранить» окна (см. <see cref="SaveShownCommand"/>).</summary>
    public bool CanSaveShown => Combined?.CanSaveAll ?? CanSave;

    /// <summary>Доступность «Сохранить» могла смениться у соседнего раздела – окну пора перечитать.</summary>
    public void NotifySaveShown() => OnPropertyChanged(nameof(CanSaveShown));

    [ObservableProperty]
    private ObjectHistoryNode? _selected;

    /// <summary>
    /// Путь до выбранной ветви — щёлкающимися звеньями, как в деревьях отчётов: по нему
    /// возвращаются к любому узлу выше.
    /// </summary>
    public ObservableCollection<ObjectHistoryNode> PathItems { get; } = new();

    /// <summary>
    /// Словарь ТЕКУЩЕГО поля — уникальные значения его столбца в таблице-владельце (для листа
    /// и связанного поля — по ОСНОВНОМУ полю, не из допсправочника). У корня пусто.
    /// Показывается панелью справа от дерева.
    /// </summary>
    public ObservableCollection<string> NodeValues { get; } = new();

    /// <summary>
    /// Выбранные в словаре значения — хвост строки пути «= Значение 1, Значение 2»
    /// (перед ним путь заканчивается именем листа). Гаснет при возврате на дерево.
    /// </summary>
    [ObservableProperty]
    private string _selectedValuesText = string.Empty;

    /// <summary>
    /// У выбранного узла есть словарь (список значений и поиск по нему). False для «свободных»
    /// полей вроде «Комментарий» операции: словарь не выводим, а строку поиска гасим —
    /// чтобы юзеру было понятно, что искать нечего.
    /// </summary>
    [ObservableProperty]
    private bool _nodeHasDictionary = true;

    /// <summary>
    /// ВЫБРАНО ПОЛЕ «ВАЛЮТА» — показанный словарь есть словарь валют. Даёт красную пометку
    /// основной валюты в списке значений. Признак
    /// ВЫВОДИТСЯ из выделенного узла, а не передаётся снаружи: дерево открывается из
    /// нескольких мест.
    /// </summary>
    [ObservableProperty]
    private bool _isCurrencyDictionary;

    /// <summary>
    /// ПОКАЗЫВАТЬ ЛИ КНОПКУ «АРХИВ ЦЕН» ПОД ДЕРЕВОМ. Только там, где журнал цен вообще ведётся,
    /// — у справочника объектов. Прежде кнопка стояла под ЛЮБЫМ деревом, и в справочниках
    /// субъектов и операций предлагала открыть журнал, к ним не относящийся (замечено
    /// пользователем). Спрашиваем у самой таблицы-владельца: правило там одно на окно и дерево.
    /// </summary>
    public bool ShowPriceArchiveButton
        => Owner is ReferenceTableViewModel table && table.ShowPriceArchiveButton;

    /// <summary>Кнопка «Умолчания» под деревом – только в «Настройка → 1. Свойства» (решение пользователя, 28.10.2026).</summary>
    public bool ShowDefaultsButton => Combined?.OpenDefaults is not null;

    /// <summary>Открыть «Умолчания» (кнопка под деревом «Свойства»).</summary>
    public void OpenDefaults() => Combined?.OpenDefaults?.Invoke();

    /// <summary>
    /// Открыть окно ветви группы — имена субъектов группы (у работников с «Ценой Рв») только для
    /// просмотра. Уровень 2: окно ложится поверх дерева, и «Назад» возвращает в него.
    /// </summary>
    public void OpenSubjectSide(int group)
    {
        var vm = SubjectSideViewModel.Create(_repo, _dialog, _shell, 2, group);
        vm.Load();
        _shell.ShowModal(vm, blocksMenu: false);
    }

    /// <summary>Открыть «Архив цен» встроенным окном — тем же, что и из таблицы справочника.</summary>
    public void OpenPriceArchive()
    {
        var vm = PriceArchiveViewModel.Create(_repo, _dialog, _shell, 2);
        vm.Load();
        _shell.ShowModal(vm, blocksMenu: false);
    }

    /// <summary>
    /// Выбранные в словаре значения текущего поля — тот же выбор, что и в
    /// <see cref="SelectedValuesText"/>, но списком. Настройка отчёта берёт его как критерий
    /// фильтрации уровня иерархии (пусто — фильтра нет). Сбрасывается при смене выбранной ветви.
    /// </summary>
    public IReadOnlyList<string> SelectedDictionaryValues { get; private set; } = System.Array.Empty<string>();

    /// <summary>
    /// Значения, которые представление должно ВЫДЕЛИТЬ в словаре при следующем выборе ветви —
    /// используется синхронизацией из «Отчётной иерархии»: перейдя на поле, показать его текущий
    /// фильтр уровня. Обычные клики по дереву его НЕ ставят (остаётся null), поэтому словарь при
    /// простом гулянии начинается без выделения и жест «снять фильтр листом» не ломается.
    /// Потребляется представлением (сбрасывается в null после применения).
    /// </summary>
    public IReadOnlyList<string>? PendingValueSelection { get; set; }

    /// <summary>
    /// Модель «Параметров системы» – ради основной валюты: дозапись её в словарь валют на переходе к нему и смена
    /// вслед за переименованием валюты в словаре. Задаётся сама валюта в «Параметрах системы» (07.10.2026). null – дерево
    /// не про объекты.
    /// </summary>
    public SystemParametersViewModel? Currency { get; set; }

    /// <summary>Есть несохранённые правки структуры (кнопка «Сохранить» их материализует).</summary>
    [ObservableProperty]
    private bool _dirty;

    /// <summary>
    /// ПОРЯДОК ПОЛЕЙ ИЗМЕНЁН (▲/▼). Отдельный признак нужен затем, что перестановка — правка,
    /// которая не оставляет следа НА УЗЛЕ: узел не новый и не переименован. Пересчёт «есть ли
    /// несохранённое» (<see cref="RecomputeDirty"/>) обходит узлы, и без этого признака
    /// перестановка после отмены другого действия молча забывалась бы.
    /// </summary>
    private bool _orderChanged;

    // Редактируемая структура держится в памяти (EditNode); в базу — только по «Сохранить».
    // Дерево на экране (ObjectHistoryNode) СТРОИТСЯ из неё заново после каждой правки —
    // геометрию строки считает LayoutTree, поэтому мутировать узлы на месте нельзя.
    private EditNode _editRoot = new() { IsRoot = true };
    private readonly Dictionary<ObjectHistoryNode, EditNode> _map = new();
    private EditNode? _selectedEdit;

    /// <summary>
    /// Кэш ВСЕХ имён полей во всех справочниках (для проверки занятости имени). Считается лениво
    /// ОДИН раз (первая фиксация имени) и держится в памяти, чтобы не бить в базу на каждый ввод.
    /// Сбрасывается при перечитке дерева (Load) — тогда пересчитается при следующей проверке.
    /// </summary>
    private ISet<string>? _dbNames;

    // Ввод имени прямо в строке дерева.
    private EditNode? _editingNode;
    private ObjectHistoryNode? _editingDisplay; // строка дерева, где открыт ввод (для коммита без фокуса)
    private bool _editingIsNew;

    /// <summary>
    /// Пока идёт перестройка дерева (<see cref="Project"/>), НЕ дёргаем словарь на каждую
    /// промежуточную смену выделения: дерево пересобирается, выбор в нём «пляшет», и без этого
    /// один коммит бил в базу словарём несколько раз. Словарь считаем ОДИН раз в конце Project
    /// (для итогового выбранного узла).
    /// </summary>
    private bool _suppressValueLoad;

    /// <summary>Идёт ввод имени поля в строке дерева (чтобы представление не мешало фокусу).</summary>
    public bool IsEditingName => _editingNode is not null;

    /// <summary>
    /// Зафиксировать текущий ввод имени по Enter НЕЗАВИСИМО от фокуса (когда авто-фокус не встал,
    /// клавиша Enter приходит не в поле ввода, а на дерево — коммитим отсюда). Пустое имя у
    /// ТОЛЬКО ЧТО ЗАВЕДЁННОГО узла — узел убирается; заполненное — принимается (строка
    /// становится обычной/синей).
    /// </summary>
    public void CommitEditByKeyboard()
    {
        if (_editingDisplay is not null)
        {
            CommitEditCore(_editingDisplay, soft: false);
        }
    }

    /// <summary>
    /// Уход с дерева на другой экран: если есть несохранённые правки структуры — спросить,
    /// сохранять ли их (пользователь просил напоминание — легко забыть нажать «Сохранить»).
    /// «Да» — материализуем правки; «Нет» — уходим без сохранения (при следующем заходе
    /// дерево перечитается из базы, и несохранённое пропадёт).
    /// </summary>
    public void PromptSaveIfDirty()
    {
        // Открыт ввод имени в строке — сперва мягко подтвердим его (пустое имя уберётся,
        // заполненное примется), чтобы вопрос о сохранении был про завершённую структуру.
        if (_editingDisplay is not null)
        {
            CommitEditCore(_editingDisplay, soft: true);

            // Имя не принято (запретные знаки, занято) — сообщение уже показано; при уходе
            // набранное отбрасываем, как по Esc, иначе «Да» снова упёрлось бы в то же имя.
            if (_editingDisplay is not null)
            {
                CancelEdit(_editingDisplay);
            }
        }

        if (!Dirty)
        {
            return;
        }

        // Уход с дерева идёт под курсором ожидания (перечитка справочников в Navigate). Вопрос
        // «Сохранить дерево?» — это ожидание ОТВЕТА пользователя, а не работа системы, поэтому на
        // время диалога курсор ожидания снимаем; если жмут «Да», Save() ставит его снова сам.
        bool save;
        using (UiBusy.Suspend())
        {
            save = _dialog.Confirm("Сохранить дерево?", "Несохранённые изменения структуры");
        }

        if (save)
        {
            Save();
        }
    }

    /// <summary>Просьба к представлению: поставить курсор в поле ввода имени этой строки.</summary>
    public event Action<ObjectHistoryNode>? EditRequested;

    /// <summary>Владелец дерева — таблица свойств фаз «Поля фазы».</summary>
    private bool IsPhaseOwner => string.Equals(_ownerTable, "Поля фазы", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// ПАНЕЛЬ СИНОНИМОВ — НЕ У СПРАВОЧНИКА СУБЪЕКТОВ (решение пользователя): свойства
    /// субъектов пользователем не вписываются, а только показываются в отчётах, и подменять
    /// в них нечего.
    /// </summary>
    public bool ShowSynonyms => !IsSubjectsTable(_ownerTable);

    /// <summary>
    /// Правки по фазам ЗАПРЕЩЕНЫ только если сторона не задана (общее дерево обеих сторон —
    /// угадывать приход/расход нельзя). Когда дерево привязано к стороне (<see cref="PhaseSide"/>),
    /// фазы правятся как обычный справочник — эта сторона.
    /// </summary>
    private bool PhaseEditingBlocked => IsPhaseOwner && PhaseSide is null;

    /// <summary>
    /// Префикс стороны фаз для заголовков открытых из дерева таблиц («Приход · »/«Расход · »);
    /// для обычных справочников — пусто. Чтобы в открытой таблице было видно, приход это или расход.
    /// </summary>
    private string PhasePrefix => PhaseSide is bool expense ? (expense ? "Расход · " : "Приход · ") : string.Empty;

    /// <summary>
    /// Есть ли у справочника ТАБЛИЦА ЗАПИСЕЙ (значений). У объектов и субъектов владелец —
    /// таблица-справочник (записи-строки), «Перейти» ведёт в неё. У операций и фаз владелец —
    /// редактор ПОЛЕЙ (значения вводятся внутри операций, отдельной таблицы записей нет),
    /// поэтому «Перейти» на корне/листе туда НЕ ведём — иначе открывалось бы старое окно-список
    /// полей. У них переходим только в допсправочник поля (если он есть).
    /// </summary>
    private bool OwnerIsRecordsTable => _openOwner() is ReferenceTableViewModel;

    /// <summary>Узел редактируемой модели структуры (в памяти).</summary>
    private sealed class EditNode
    {
        public string Name = string.Empty;
        public bool IsRoot;
        public bool IsNew;          // поле ещё не создано в базе
        public string? OriginalName; // прежнее имя в базе, если поле переименовано (для правки по «Сохранить»)
        public string? SubTable;    // подчинённый справочник (если связано); null — лист/ещё не создан
        public int LinkId;          // номер доп.справочника (для заголовка)
        public bool IsKey;          // обязательное поле (Название/Имя/Комментарий): только чтение
        // Обязательное запертое поле «Валюта» (только у «Справочник объектов»): показывается
        // веткой под «Название», как и IsKey запрещено переименовывать/удалять/скрывать/двигать,
        // но, в отличие от IsKey, под ним НЕЛЬЗЯ заводить зависимую ветку (допсправочник).
        public bool IsCurrency;
        // Служебное поле «Цена» справочника объектов (см. PriceCatalog): обычный столбец
        // верхнего уровня, но запертый — как «Валюта», не переименовывается/не удаляется/
        // не скрывается/не двигается, и зависимой ветви под ним не бывает.
        public bool IsPrice;
        // Служебное свойство операции «Действие» (см. OperationAction): в базе его строки нет,
        // значения выводятся по связи операции с блоком. Заперто, как «Цена»: не переименовать,
        // не удалить, не скрыть, не переместить, зависимой ветви под ним не завести. Из вида
        // спрятано (NavHidden) — правки ему не нужно, а место занимало бы; в дереве же оно
        // быть обязано, иначе его не выбрать уровнем отчёта.
        public bool IsAction;
// Служебный признак «Свой» справочника субъектов — ветвь «Свои» под «Именем» (см.
        // SubjectSide). Запертая, как «Валюта» и «Цена»: не переименовать, не удалить, не
        // скрыть, не переместить, зависимой ветви под ней не завести. Переход по ней
        // открывает таблицу «Имя» + «Свои» только для просмотра (SubjectSideViewModel).
        public bool IsSide;
        // Номер группы ветви (0 свои, 1 чужие, 2 работники; см. SubjectSide), 30.09.2026.
        public int SideGroup;
        // «Типаж» (19.10.2026): группы, допустимые для раздела (его словарь), – вместо снятых ветвей групп.
        public List<int> KindGroups = new();
        // Служебное поле фазы — «Доходы» у прихода, «Расходы» у расхода (см. PhaseCatalog).
        // Замок ЧАСТИЧНЫЙ, не такой, как у «Цены»: переименовать и удалить нельзя, а завести
        // зависимую ветвь, скрыть из вида и переместить — можно (решение пользователя).
        public bool IsPhaseService;
        // Стороны сделки — «Отправители» (приход) и «Получатели» (расход), см. DealParty. Замок
        // ПОЛНЫЙ, как у «Действия»: не переименовать, не удалить, не скрыть, не переместить,
        // ветви и синонимов нет. В дереве видны — закрытым глазом: в операциях их нет.
        public bool IsDealParty;
        // «Тип объекта» (см. ObjectKind): служебное свойство справочника объектов под
        // «Контрагентом». Строки в справочнике нет, таблицы нет; замок полный, синонимов нет,
        // словарь известен заранее — три значения. В настройке отчёта ПОКАЗЫВАЕТСЯ: ради
        // отчётов свойство и заведено.
        public bool IsObjectKind;
        // СВОЙСТВА НАЗВАНИЯ И РЕЗЕРВ (решение пользователя, 12.09.2026): «Фт», «Сч», «Вщ» и «Рз»
        // под «Типом (разделом баланса)». Строки в справочнике у них нет — Фт/Сч/Вщ живут
        // столбцами эталона (см. ObjectTraits), «Рз» — полем объекта (см. ObjectReserve).
        // Замок ПОЛНЫЙ, как у «Действия»: ни переименовать, ни удалить, ни скрыть, ни
        // переместить, ни завести ветвь; словарь виден, но не правится, синонимов нет.
        // Заведены РАДИ ОТЧЁТОВ — как типовые свойства объекта.
        public bool IsObjectTrait;
        // ЧИСЛОВОЕ ПОЛЕ (решение пользователя, 05.10.2026): столбец DOUBLE таблицы допсправочника –
        // заводится второй кнопкой дерева и только в зависимой ветви; под ним ветви не бывает, словаря
        // нет (см. NumericField).
        public bool IsNumeric;
        // ССЫЛОЧНОЕ ПОЛЕ – СВЯЗЬ С СУБЪЕКТОМ: отдельный тип поля справочника, фазы или операции;
        // под ним ветви не бывает (см. SubjectLink).
        public bool IsLink;
        // «МЕСТО ХРАНЕНИЯ» (задание пользователя, 11.10.2026; см. ObjectStorage): столбец таблицы «Объекты» сразу под «Названием».
        // Удалить, скрыть и передвинуть нельзя; переименовать и завести зависимую ветвь (владелец – «Объекты») можно.
        public bool IsStorage;
        public EditNode? Parent;
        public List<EditNode> Children { get; } = new();
        public bool Linked => SubTable is not null || Children.Count > 0;
    }

    partial void OnSelectedChanged(ObjectHistoryNode? value)
    {
        _selectedEdit = value is not null && _map.TryGetValue(value, out var e) ? e : null;
        OnPropertyChanged(nameof(CanNavigateSelected));
        OnPropertyChanged(nameof(CanEditSelectedField));
        OnPropertyChanged(nameof(CanHideSelectedField));
        OnPropertyChanged(nameof(CanRenameSelectedField));
        OnPropertyChanged(nameof(CanDeleteSelectedField));
        OnPropertyChanged(nameof(CanAddBranch));
        OnPropertyChanged(nameof(CanAddNumericBranch));
        OnPropertyChanged(nameof(CanAddLinkBranch));
        OnPropertyChanged(nameof(CanMoveUp));
        OnPropertyChanged(nameof(CanMoveDown));
        Highlight(value);
        PathItems.Clear();

        var path = new List<ObjectHistoryNode>();
        if (value is not null && FindPath(Roots.FirstOrDefault(), value, path))
        {
            for (var i = 0; i < path.Count; i++)
            {
                // Стрелка разделяет звенья, поэтому у последнего её нет.
                path[i].IsLastPathItem = i == path.Count - 1;
                PathItems.Add(path[i]);
            }
        }

        if (!_suppressValueLoad)
        {
            LoadNodeValues(value);
        }

        // Общие значки правки смотрят и на выбранную ветвь, и на то, чем оказался её словарь.
        RefreshEditIcons();
    }

    /// <summary>
    /// Наполнить словарь по выбранному узлу: уникальные значения его столбца в таблице-владельце.
    /// Корень (сам справочник) словаря не имеет — панель пуста. Выбор в словаре сбрасывается.
    /// </summary>
    /// <summary>Словарь ветви «Операторы» – зарегистрированные логины (24.10.2026); не прочитались – пусто.</summary>
    private IReadOnlyList<string> SafeOperatorLogins()
    {
        try { return _repo.GetOperatorLogins(); }
        catch { return Array.Empty<string>(); }
    }

    private void LoadNodeValues(ObjectHistoryNode? node)
    {
        NodeValues.Clear();
        SelectedValuesText = string.Empty;
        SelectedDictionaryValues = System.Array.Empty<string>();
        NodeHasDictionary = true;

        // Откуда словарь взят — решает, что с его значениями можно делать (см. «правка
        // значений словаря»). По умолчанию — ниоткуда: производные словари («Действие»,
        // «Контрагент», «Свои») не правятся.
        _dictIsFieldList = false;
        _dictIsColumn = false;
        _columnValues.Clear();
        _dictOwnerTable = string.Empty;
        _dictColumn = string.Empty;

        // Панель синонимов гаснет вместе со снятым выделением словаря (см. LoadSynonyms).
        SynonymRows.Clear();
        SelectedSynonym = null;
        CanEditSynonyms = false;

        // СЛОВАРЬ ВАЛЮТ — по имени выбранного поля: от него зависит красная пометка основной валюты в списке.
        var isCurrency = node is not null && node.NavKind != 0
            && string.Equals(node.Name, "Валюта", StringComparison.CurrentCultureIgnoreCase);

        // ОСНОВНАЯ ВАЛЮТА – В СЛОВАРЕ ВАЛЮТ: на переходе к нему модель параметров дописывает её туда при нужде (основная
        // валюта задаётся в «Параметрах системы» – решение пользователя, 07.10.2026).
        if (isCurrency && !IsCurrencyDictionary)
        {
            Currency?.OnOpened();
        }

        IsCurrencyDictionary = isCurrency;

        // Словарь только у полей (лист/связанное); у корня («Свойства», NavKind 0) — пусто.
        // ГАСИМ ЕГО ЦЕЛИКОМ: пустая, но яркая панель выглядела недогрузившейся, и человек ждал
        // от неё значений, которых у корня не бывает вовсе (замечено пользователем).
        if (node is null || node.NavKind == 0)
        {
            NodeHasDictionary = false;
            return;
        }

        // Ветви, заданные намертво («Периоды»), словаря не имеют: промежуток не выбирают из
        // списка значений — он вычисляется из даты движения. Гасим и поиск, чтобы пустая
        // панель не выглядела недогрузившейся.
        if (FixedChain is { Count: > 0 })
        {
            NodeHasDictionary = false;
            return;
        }

        // Ветви, заданные намертво рядом («Путь» «Трассировки»): словарь известен заранее; нет его – притушен.
        if (FixedFields is { Count: > 0 })
        {
            var values = _map.TryGetValue(node, out var fixedEdit) && _fixedOf.TryGetValue(fixedEdit, out var branch)
                ? branch.AllValues
                : null;
            if (values is null)
            {
                NodeHasDictionary = false;
                return;
            }

            foreach (var v in values)
            {
                NodeValues.Add(v);
            }

            return;
        }

        // «Комментарий» операции — свободный текст: словаря у него нет. Не выводим список и
        // гасим поиск (NodeHasDictionary=false), чтобы это было наглядно.
        if (string.Equals(node.Name, "Комментарий", StringComparison.OrdinalIgnoreCase)
            || (_map.TryGetValue(node, out var workEdit) && IsWorkNode(workEdit)))
        {
            NodeHasDictionary = false;
            return;
        }

        // «ТИП ОБЪЕКТА» — СЛОВАРЬ ИЗВЕСТЕН ЗАРАНЕЕ и в базе не лежит: три значения, каждое
        // выводится из самого объекта (см. ObjectKind). Правки словарю не положено — служебное
        // свойство; синонимов у него тоже нет (см. LoadSynonyms).
        if (_map.TryGetValue(node, out var kindEdit) && kindEdit.IsObjectKind)
        {
            if (IsLaborNode(kindEdit)) { NodeHasDictionary = false; return; }
            // У «Операторов» в отчётах первым – «[пусто]»: объекты, записанные до входа (служебные при запуске), оператора не имеют.
            if (ForReport && AL.Data.Operators.IsField(node.Name))
            {
                NodeValues.Add(CharacteristicKey.EmptyToken);
            }

            foreach (var v in (AL.Data.Operators.IsField(node.Name) ? SafeOperatorLogins()
                         : AL.Data.ObjectUsage.IsField(node.Name) ? AL.Data.ObjectUsage.Values : AL.Data.ObjectKind.Values))
            {
                NodeValues.Add(v);
            }

            return;
        }

        // «Фт», «Сч», «Вщ», «Рз» — СЛОВАРЬ ИЗВЕСТЕН ЗАРАНЕЕ (решение пользователя, 12.09.2026):
        // у свойств названия он в эталоне (см. ObjectTraits), у резерва значений всего два
        // (см. ObjectReserve). Правке словарь не подлежит — свойства служебные.
        if (_map.TryGetValue(node, out var traitEdit) && traitEdit.IsObjectTrait)
        {
            foreach (var v in TraitNodeValues(node.Name))
            {
                NodeValues.Add(v);
            }

            return;
        }

        // «ДЕЙСТВИЕ» — СЛОВАРЬ ИЗВЕСТЕН ЗАРАНЕЕ и в базе не лежит: это пункты меню действий.
        // Читать его из «Значений операции» бессмысленно — значения там не хранятся вовсе
        // (см. OperationAction).
        if (AL.Data.OperationAction.IsService(node.Name)   // и «№» (12.10.2026)
            && string.Equals(OwnerTableOf(node) ?? _ownerTable, AL.Data.OperationAction.OwnerTable,
                StringComparison.OrdinalIgnoreCase))
        {
            foreach (var v in AL.Data.OperationAction.ValuesOf(node.Name))
            {
                NodeValues.Add(v);
            }

            return;
        }

        // НОВОЕ или переименованное-несохранённое поле: столбца с таким именем в базе ещё нет
        // (он создаётся только по «Сохранить»). Запрос словаря к несуществующему столбцу на
        // Access отваливается с ошибкой МЕДЛЕННО (открытие соединения + разбор ошибки провайдером
        // — несколько секунд) прямо в момент фиксации имени. Пропускаем: словарь пуст до
        // сохранения, а фиксация ячейки становится мгновенной.
        if (_map.TryGetValue(node, out var edit) && (edit.IsNew || edit.OriginalName is not null))
        {
            return;
        }

        // В отчётах — имена задействованных субъектов; в свойствах — служебные статусы связи.
        // Оба словаря только для чтения.
        if (edit is { IsLink: true })
        {
            foreach (var v in ForReport
                         ? _repo.GetLinkSubjectNames(OwnerTableOf(node) ?? _ownerTable, edit.Name, PhaseSide)
                         : AL.Data.SubjectLink.Values)
            {
                NodeValues.Add(v);
            }

            return;
        }

        // ЧИСЛОВОЕ ПОЛЕ (05.10.2026) – как «Цена»: словаря значений нет.
        if (edit is { IsNumeric: true })
        {
            NodeHasDictionary = false;
            return;
        }

        // «Цена» — служебное денежное поле: словарь значений у него не составляем (список
        // сумм ни о чём не говорит, а сам запрос на каждом выделении узла не бесплатен).
        // Гасим и поиск по словарю, чтобы это было наглядно.
        if (edit is { IsPrice: true })
        {
            NodeHasDictionary = false;
            return;
        }

        // СТОРОНЫ СДЕЛКИ («Отправители»/«Получатели») — словаря нет (просьба 09.09.2026):
        // значение там — КЛЮЧ субъекта, а не текст (см. DealParty), и список номеров ни о чём
        // не говорит. Прежде общий путь считал их свойствами фазы, звал DictionaryValuesFor —
        // и тот ЗАВОДИЛ служебному полю словарь-таблицу, которой быть не должно.
        if (edit is { IsDealParty: true })
        {
            NodeHasDictionary = false;
            return;
        }

        // ВЕТВЬ ГРУППЫ («Свои», «Чужие», «Работники») — ЭТО ИМЕНА СУБЪЕКТОВ ГРУППЫ, а не столбец
        // с таким названием. Общий путь ниже читает столбец, НАЗВАННЫЙ КАК ВЕТВЬ, — а такого
        // столбца в базе нет (он зовётся «Группа»), и словарь у ветви выходил пустым (замечено
        // пользователем). Читаем настоящий столбец имён, отбирая группу.
        // КЛЮЧ С ВЕТВЯМИ ГРУПП («Имя» субъектов, корни «Отношений», «Орудия»/«Предметы») – В СЛОВАРЕ НАЗВАНИЯ ВЕТВЕЙ, а не имена всех
        // (решение пользователя, 18.10.2026: критерий «Отправитель = Чужие»; имена – в словаре ветви). Выбранная группа отбирает всех её
        // субъектов (вещи) – AL.Data.GroupFilter. В отчёте первым – «[Текущий субъект]»: им отбирает уровень субъекта по умолчанию.
        if (edit is { IsKey: true } && edit.Children.Any(c => c.IsSide))
        {
            // «[ПУСТО]» ПЕРВЫМ В КОРНЕ РАЗДЕЛА «ОТНОШЕНИЙ» (решение пользователя, 19.10.2026): поле не заполнено – у движения нет такой стороны.
            if (ForReport && KeyAsRoot)
            {
                NodeValues.Add(CharacteristicKey.EmptyToken);
            }

            if (ForReport && IsSubjectsTable(OwnerTableOf(node) ?? _ownerTable) && !WithoutOwnSide)
            {
                NodeValues.Add(CharacteristicKey.CurrentSubjectToken);
            }

            if (ForReport && LaborSides && WithSelectedObject)
            {
                NodeValues.Add(CharacteristicKey.CurrentSubjectToken);
                NodeValues.Add(CharacteristicKey.SelectedObjectToken);
            }

            if (ForReport && KeyAsRoot && WithSelectedSubject)
                NodeValues.Add(CharacteristicKey.SelectedSubjectToken);

            // В ОТЧЁТЕ – ИМЕНА (решение пользователя, 19.10.2026): «[Пусто]», «[Текущий субъект]» и возможные имена раздела; группы – значения
            // ветви «Типаж» (ветвей групп в отчётных деревьях нет – их группы в узле «Типажа»). В «Настройке» – прежние названия ветвей.
            var sides = edit.Children.Where(c => c.IsSide && c.SideGroup != SubjectSide.KindGroup).ToList();
            if (ForReport)
            {
                var groups = edit.Children.FirstOrDefault(c => c.SideGroup == SubjectSide.KindGroup)?.KindGroups ?? sides.Select(s => s.SideGroup).ToList();
                foreach (var name in groups.SelectMany(g => g == SubjectSide.ThingsGroup ? _repo.GetThingNames() : _repo.GetSubjectNames(g))
                             .Select(n => n.Trim()).Where(n => n.Length > 0).Distinct(StringComparer.CurrentCultureIgnoreCase)
                             .OrderBy(n => n, StringComparer.CurrentCulture))
                {
                    NodeValues.Add(name);
                }

                return;
            }

            foreach (var side in sides)
            {
                NodeValues.Add(side.Name);
            }

            return;
        }

        // «ТИПАЖ» (решение пользователя, 19.10.2026): «[пусто]» и допустимые для раздела группы.
        if (edit is { IsSide: true, SideGroup: SubjectSide.KindGroup })
        {
            NodeValues.Add(CharacteristicKey.EmptyToken);
            foreach (var g in edit.KindGroups)
            {
                NodeValues.Add(g == SubjectSide.ThingsGroup ? SubjectSide.ThingsTitle : SubjectSide.KindOf(g));
            }

            return;
        }


        if (edit is { IsSide: true })
        {
            // «[Текущий субъект]» – и в словаре «Своих»: он всегда свой.
            if (ForReport && edit.SideGroup == SubjectSide.OwnTab)
            {
                NodeValues.Add(CharacteristicKey.CurrentSubjectToken);
            }

            if (edit.SideGroup == SubjectSide.ThingsGroup)
            {
                foreach (var v in _repo.GetThingNames())
                {
                    NodeValues.Add(v);
                }

                return;
            }

            foreach (var v in _repo.GetSubjectNames(edit.SideGroup))
            {
                NodeValues.Add(v);
            }

            return;
        }

        var owner = OwnerTableOf(node) ?? _ownerTable;
        try
        {
            // Свойства фаз и операций своего столбца-значений не имеют (это строки в «Поля
            // фазы»/«Поля операции»): их словарь — самостоятельный список (DictionaryValuesFor:
            // из заведённого словаря, иначе из значений операций/фаз). Поля во ВЛОЖЕННОМ
            // допсправочнике — обычные столбцы (owner ≠ этих таблиц), для них путь по столбцу.
            var isFieldEditor =
                string.Equals(owner, "Поля фазы", StringComparison.OrdinalIgnoreCase)
                || string.Equals(owner, "Поля операции", StringComparison.OrdinalIgnoreCase);

            IEnumerable<string> values;
            if (isFieldEditor)
            {
                // Самостоятельный список поля: значения можно добавлять, править и удалять.
                _dictIsFieldList = true;
                _dictColumn = node.Name;
                values = DictionaryValuesFor(node.Name);
            }
            else
            {
                // Словарь СТОЛБЦА: это сами записи справочника. Значение можно переименовать
                // (разом во всех строках), но не завести и не удалить в отрыве от записей.
                _dictIsColumn = true;
                _dictOwnerTable = owner;
                _dictColumn = node.Name;

                // Обычное поле: значения его столбца. У СВЯЗАННОГО поля (есть зависимая ветка) —
                // ОДИН общий словарь на оба поля: значения родительского столбца + значения
                // ключевого столбца допсправочника (сыновьего поля, оно названо так же).
                var parent = _repo.GetDistinctColumnValues(owner, node.Name);
                if (node.NavKind == 2 && node.NavTarget is ReferenceTableOptions dop)
                {
                    var child = _repo.GetDistinctColumnValues(dop.TableName, node.Name);
                    values = parent
                        .Concat(child)
                        .Distinct(StringComparer.CurrentCulture)
                        .OrderBy(v => v, StringComparer.CurrentCulture);
                }
                else
                {
                    values = parent;
                }

                _columnValues = new HashSet<string>(values, StringComparer.CurrentCulture);

                // И ЗНАЧЕНИЯ СЛОВАРЯ ПОЛЯ (решение пользователя, 23.09.2026; тест 79): «+» в этой
                // панели пишет новое значение именно в словарь поля, а «Валюта» получает основную
                // валюту при запуске и после очистки (Помощь: «значение «рубли» в словаре»). Без
                // словаря список показывал только то, что уже проставлено записям, и добавленное
                // здесь же пропадало из виду. Словаря у поля нет – просто нечего добавлять.
                IReadOnlyList<string> dictionary;
                try
                {
                    dictionary = _repo.GetFieldDictionaryValues(node.Name);
                }
                catch
                {
                    dictionary = System.Array.Empty<string>();
                }

                if (dictionary.Count > 0)
                {
                    values = values
                        .Concat(dictionary)
                        .Distinct(StringComparer.CurrentCulture)
                        .OrderBy(v => v, StringComparer.CurrentCulture);
                }

                // «МЕСТО ХРАНЕНИЯ» (11.10.2026): объекты с пустым полем лежат в основном месте – его имя первым, служебным значением
                // словаря (решение пользователя: в базе пусто, в словаре и таблицах – «Основное»; не удаляется, переименовывается).
                if (string.Equals(owner, ObjectStorage.Table, StringComparison.OrdinalIgnoreCase))
                {
                    values = new[] { _repo.MainStorageName }.Concat(values.Where(v => !ObjectStorage.Same(v, _repo.MainStorageName)));
                }
            }

            // «[ТЕКУЩИЙ СУБЪЕКТ]» – ПЕРВЫМ В ИМЕНАХ СУБЪЕКТА НАСТРОЙКИ ОТЧЁТА (решение пользователя,
            // 06.10.2026): подстановка стоит в иерархии по умолчанию, но, стёртая, прежде нигде не
            // выбиралась – в словаре только настоящие имена.
            var subjectNames = IsSubjectsTable(owner) && string.Equals(node.Name, "Имя", StringComparison.OrdinalIgnoreCase);

            // РАЗДЕЛ «КОНТРАГЕНТЫ» – БЕЗ «СВОИХ» (решение пользователя, 12.10.2026: свой контрагентом не бывает): ни их имён,
            // ни подстановки текущего субъекта (он всегда свой).
            if (WithoutOwnSide && subjectNames)
            {
                var own = new HashSet<string>(_repo.GetSubjectNames(SubjectSide.OwnTab), StringComparer.CurrentCultureIgnoreCase);
                values = values.Where(v => !own.Contains(v.Trim()));
            }
            else if (ForReport && subjectNames)
            {
                NodeValues.Add(CharacteristicKey.CurrentSubjectToken);
            }

            // «[ВЫБРАННЫЙ ОБЪЕКТ]» – в «Названии» объектов дерева «Трассировки» (18.10.2026).
            if (WithSelectedObject && edit is { IsKey: true } && string.Equals(owner, "Справочник объектов", StringComparison.OrdinalIgnoreCase))
            {
                NodeValues.Add(CharacteristicKey.SelectedObjectToken);
            }

            // В обоих отчётах можно отобрать сам объект текущего субъекта, а не все принадлежащие ему объекты.
            if (ForReport && !KeyAsRoot && edit is { IsKey: true }
                && string.Equals(owner, "Справочник объектов", StringComparison.OrdinalIgnoreCase))
            {
                NodeValues.Add(CharacteristicKey.CurrentSubjectToken);
            }

            // «[ПУСТО]» ПЕРВЫМ (решение пользователя, 18.10.2026): у пользовательских текстовых полей объектов, субъектов (и их зависимых
            // ветвей) и у полей фаз прихода и расхода – отбор незаполненного. Ключ («Название», «Имя»), место хранения и поля операции – без него.
            // КОРЕНЬ РАЗДЕЛА «ОТНОШЕНИЙ» (контрагенты, отправители, получатели, потребители, связанные, орудия, предметы) – тоже, единственный
            // из ключей (решение пользователя, 19.10.2026): «[Пусто]» – поле не заполнено, у движения нет такой стороны (нет контрагента…).
            if (ForReport && (edit is not { IsKey: true } || KeyAsRoot) && edit is not { IsStorage: true }
                && !string.Equals(owner, "Поля операции", StringComparison.OrdinalIgnoreCase)
                && !string.Equals(owner, ObjectStorage.Table, StringComparison.OrdinalIgnoreCase))
            {
                NodeValues.Insert(0, CharacteristicKey.EmptyToken);   // первым – и перед «[Текущим субъектом]»
            }

            foreach (var v in values)
            {
                NodeValues.Add(v);
            }
        }
        catch
        {
            // не удалось прочитать — словарь остаётся пустым
        }
        finally
        {
            // Значки правки смотрят на то, чем словарь оказался.
            RefreshEditIcons();
        }
    }

    /// <summary>
    /// Значения словаря поля операции/фазы: из САМОСТОЯТЕЛЬНОГО словаря поля (если он уже
    /// заведён и отредактирован), иначе — из значений, введённых в операциях (то, что словарь
    /// показывал раньше). Единый источник для панели дерева, быстрого ввода и наполнения окна
    /// редактирования словаря.
    /// </summary>
    private IReadOnlyList<string> DictionaryValuesFor(string field)
    {
        // Словарь есть всегда. Если у поля его ещё нет (создано старым способом, до словарей),
        // заводим здесь и наполняем тем, что уже введено в операциях; новые поля — пустой словарь.
        if (_repo.FindFieldDictionary(field) is null)
        {
            var used = PhaseSide is bool side
                ? _repo.GetDistinctPhaseValues(field, side)
                : _repo.GetDistinctOperationValues(field);
            _repo.GetOrCreateFieldDictionary(field, used);
        }

        return _repo.GetFieldDictionaryValues(field);
    }

    /// <summary>
    /// Открыть СЛОВАРЬ поля операции/фазы типовым окном справочника (одностолбцовый список,
    /// добавить/изменить/удалить). При первом открытии словарь заводится и наполняется тем, что
    /// уже показывал (значениями из операций).
    /// </summary>
    private void OpenFieldDictionary(ObjectHistoryNode node)
    {
        var seed = DictionaryValuesFor(node.Name);
        var options = _repo.GetOrCreateFieldDictionary(node.Name, seed);

        var vm = ReferenceTableViewModel.ForExtra($"Словарь: {node.Name}", options,
            _repo, _dialog, _shell, 2);
        vm.Tree = this; // та же иерархия — значок возврата в дерево работает и в словаре
        vm.StructureViaTree = true; // словарь — плоский список значений: кнопки «Поля»/«Дерево» не нужны
        vm.Load();
        _shell.ShowModal(vm, blocksMenu: false);
        Load();
    }

    /// <summary>Поле верхнего уровня (прямой ребёнок корня) — не корень и не вложенное.</summary>
    private bool IsTopLevelField(ObjectHistoryNode node)
    {
        if (node.NavKind == 0)
        {
            return false;
        }

        var path = new List<ObjectHistoryNode>();
        return FindPath(Roots.FirstOrDefault(), node, path) && path.Count == 2;
    }

    /// <summary>
    /// Представление сообщает, какие значения выделены в словаре: строим хвост строки пути
    /// «= Значение 1, Значение 2» (перед ним путь заканчивается именем поля). Пусто — гаснет.
    /// </summary>
    public void SetSelectedValues(IReadOnlyList<string> values)
    {
        SelectedDictionaryValues = values is { Count: > 0 } ? values : System.Array.Empty<string>();
        SelectedValuesText = values is { Count: > 0 }
            ? "= " + string.Join(", ", values)
            : string.Empty;

        LoadSynonyms();

        // Правка значения возможна, когда выделено ровно одно — значки пересчитываем.
        RefreshEditIcons();
    }

    // ==================== СИНОНИМЫ выделенного значения словаря ====================
    //
    // Третья панель дерева, правее «Словаря» (решение пользователя, 06.09.2026): у выделенного
    // в словаре значения — список синонимов; добавить, изменить, удалить. Служат автозамене
    // (см. SynonymBook): вписанный или присланный синоним становится основным значением.
    // Панель живёт, пока в словаре выделено РОВНО ОДНО значение; иначе притушена и пуста.

    /// <summary>Синонимы выделенного значения (по алфавиту).</summary>
    public ObservableCollection<SynonymRow> SynonymRows { get; } = new();

    /// <summary>Выделенный в панели синоним — для «Изменить» и «Удалить».</summary>
    [ObservableProperty]
    private SynonymRow? _selectedSynonym;

    /// <summary>В словаре выделено одно значение — синонимы показаны и правятся.</summary>
    [ObservableProperty]
    private bool _canEditSynonyms;

    /// <summary>Поле и значение, чьи синонимы показаны (пусто — ничего не выделено).</summary>
    private string _synonymField = string.Empty;
    private string _synonymValue = string.Empty;

    private void LoadSynonyms()
    {
        SynonymRows.Clear();
        SelectedSynonym = null;

        var node = Selected;
        // СИНОНИМОВ НЕТ у «Действия» (справочник операций: пункты меню, не текст) и у «Валюты»
        // (справочник объектов: синонимы валют задаются в «Названии») — решение пользователя.
        var allowed = node is not null
                      && !AL.Data.OperationAction.IsService(node.Name)
                      && !string.Equals(node.Name, "Валюта", StringComparison.CurrentCultureIgnoreCase)
                      && !DealParty.IsParty(node.Name)
                      // «Тип объекта» — служебное свойство с заданным словарём: синонимов нет
                      // (решение пользователя, 10.09.2026).
                      && !AL.Data.ObjectKind.IsField(node.Name)
                      && !AL.Data.ObjectUsage.IsField(node.Name)
                      && !AL.Data.Operators.IsField(node.Name)
                      // «Фт», «Сч», «Вщ», «Рз» — тоже служебные свойства с готовым словарём
                      // (решение пользователя, 12.09.2026): синонимов у них нет.
                      && !(_map.TryGetValue(node, out var trSyn) && trSyn.IsObjectTrait)
                      // Ссылочное поле («Свободно»/«Связано», 14.10.2026) – служебный словарь: синонимов нет.
                      && !(_map.TryGetValue(node, out var lnSyn) && lnSyn.IsLink);
        var one = allowed && !IsDictionaryPlaceholder && NodeHasDictionary && node is { NavKind: not 0 } && SelectedDictionaryValues.Count == 1
                  && SelectedDictionaryValues[0].Trim().Length > 0;
        CanEditSynonyms = one;
        if (!one)
        {
            _synonymField = string.Empty;
            _synonymValue = string.Empty;
            return;
        }

        _synonymField = node!.Name;
        _synonymValue = SelectedDictionaryValues[0].Trim();
        foreach (var row in _repo.GetSynonyms(_synonymField, _synonymValue))
        {
            SynonymRows.Add(row);
        }
    }

    /// <summary>
    /// ОКНО ВВОДА СИНОНИМА — ТИПОВОЕ ОКНО ЗАПИСИ СПРАВОЧНИКА (решение пользователя): заголовок,
    /// форма «Свойства/Значение», «Назад»/«Сохранить» — как у добавления субъекта. Строка
    /// «Значение» показывает, чей синоним заводится, и не правится; правится одна строка
    /// «Синоним». Запись и отказы — в <see cref="SaveSynonym"/>.
    /// </summary>
    private void OpenSynonymEditor(SynonymRow? current)
    {
        // ЗАПИСИ ОКНА — ВСЕ СИНОНИМЫ ЗНАЧЕНИЯ, по одной строке «Синоним» на запись, с
        // переключателем вида, «+», корзиной и листанием — как в окне записи справочника
        // (решение пользователя). «Добавить» открывает окно на новой пустой записи, «Изменить» —
        // на выбранной. Запись → номер синонима держится по самому набору полей записи: панель
        // отдаёт на запись те же списки, что получила.
        var ids = new Dictionary<IReadOnlyList<FieldEntry>, int>(ReferenceEqualityComparer.Instance);
        var records = new List<ObjectTab>();
        ObjectTab? focusOn = null;
        foreach (var row in SynonymRows)
        {
            var fields = NewSynonymFields(row.Synonym);
            ids[fields] = row.Id;
            var tab = new ObjectTab(fields, null, row.Synonym);
            records.Add(tab);
            if (current is not null && row.Id == current.Id)
            {
                focusOn = tab;
            }
        }

        if (current is null)
        {
            var fresh = new ObjectTab(NewSynonymFields(string.Empty), null, "Синоним", isAdd: true);
            records.Add(fresh);
            focusOn = fresh;
        }

        var header = Lang.F("Синонимы значения «{0}» (поле «{1}»)", _synonymValue, _synonymField);

        var panel = new TabbedAddPanel(
            _shell,
            _dialog,
            header,
            records,
            () => NewSynonymFields(string.Empty),
            "Синоним",
            operationFields: null,
            commit: (data, _) => SaveSynonyms(ids, data),
            singleRecord: false,
            fieldColumnHeader: "Свойства",
            okText: "Сохранить",
            hideTabs: true,
            allowRecordAddRemove: true,
            helpTopic: "Редактирование таблиц справочников",
            confirmDiscard: true,
            focusField: focusOn?.Fields.FirstOrDefault());

        // ОТКРЫТЬ НА НУЖНОЙ ЗАПИСИ: панель встаёт на первую, а «Изменить» и «Добавить» ведут к
        // выбранной либо к новой — панель сама переключается на запись поля курсора (FocusField).
        var saved = _shell.ShowModal(panel) == true;
        var keepId = current?.Id ?? _lastSavedSynonymId;
        LoadSynonyms();
        if (saved)
        {
            SelectedSynonym = SynonymRows.FirstOrDefault(s => s.Id == keepId);
        }
    }

    /// <summary>Набор полей одной записи окна синонимов — единственная строка «Синоним».</summary>
    private static List<FieldEntry> NewSynonymFields(string value)
        => new() { new FieldEntry { Name = "Синоним", Value = value, IsRequired = true } };

    /// <summary>Номер последнего записанного синонима — чтобы выделить его в списке после окна.</summary>
    private int _lastSavedSynonymId;

    /// <summary>
    /// ЗАПИСАТЬ ВСЕ ЗАПИСИ ОКНА: новые — добавить, прежние — изменить, выброшенные корзиной —
    /// удалить. На первом отказе — стоп: поле помечено, панель сама встанет на него; уже
    /// добавленные к тому мигу получают номера, и повторная запись их не задвоит.
    /// </summary>
    private bool SaveSynonyms(Dictionary<IReadOnlyList<FieldEntry>, int> ids,
        IReadOnlyList<(IReadOnlyList<FieldEntry> Fields, System.Data.DataRowView? Source)> data)
    {
        var kept = new HashSet<int>();
        foreach (var rec in data)
        {
            var field = rec.Fields.FirstOrDefault(f => f.Name == "Синоним");
            var text = (field?.Value ?? string.Empty).Trim();
            ids.TryGetValue(rec.Fields, out var id);

            if (text.Length == 0)
            {
                if (field is not null) field.Invalid = true;
                _dialog.ShowMessage("Впишите синоним.");
                return false;
            }

            if (IsDictionaryValue(text))
            {
                if (field is not null) field.Invalid = true;
                _dialog.ShowMessage(Lang.F("«{0}» – само значение словаря этого поля, синонимом оно быть не может.", text));
                return false;
            }

            try
            {
                if (id == 0)
                {
                    id = _repo.AddSynonym(_synonymField, _synonymValue, text);
                    ids[rec.Fields] = id;
                }
                else if (!string.Equals(SynonymRows.FirstOrDefault(s => s.Id == id)?.Synonym, text, StringComparison.Ordinal))
                {
                    _repo.UpdateSynonym(id, text);
                }

                kept.Add(id);
                _lastSavedSynonymId = id;
                SynonymBook.Invalidate();
            }
            catch (Exception ex)
            {
                if (field is not null) field.Invalid = true;
                _dialog.ShowMessage(ex.Message);
                return false;
            }
        }

        // Выброшенные корзиной записи — удалить из базы.
        foreach (var gone in ids.Values.Where(v => v != 0 && !kept.Contains(v)).Distinct().ToList())
        {
            try
            {
                _repo.DeleteSynonym(gone);
            }
            catch (Exception ex)
            {
                _dialog.ShowMessage(ex.Message);
                return false;
            }
        }

        SynonymBook.Invalidate();
        return true;
    }

    /// <summary>
    /// Синоним не должен совпадать с ДРУГИМ основным значением того же поля: автозамена
    /// превратила бы одно значение словаря в другое. Прочие проверки — в репозитории.
    /// </summary>
    private bool IsDictionaryValue(string text)
        => NodeValues.Any(v => string.Equals(v, text, StringComparison.CurrentCultureIgnoreCase))
           && !string.Equals(text, _synonymValue, StringComparison.CurrentCultureIgnoreCase);

    /// <summary>
    /// Синонимы можно ПРАВИТЬ (добавить, изменить, удалить). В «Ценах и коэффициентах» – только смотреть (решение
    /// пользователя, 07.10.2026): синонимы названий заводятся в «Свойствах объектов».
    /// </summary>
    private bool CanChangeSynonyms => CanEditSynonyms && !IsServiceScope && !ReadOnlyTree;

    private bool HasSelectedSynonym => CanChangeSynonyms && SelectedSynonym is not null;

    partial void OnSelectedSynonymChanged(SynonymRow? value)
    {
        EditSynonymCommand.NotifyCanExecuteChanged();
        DeleteSynonymCommand.NotifyCanExecuteChanged();
        RefreshEditIcons();
    }

    partial void OnCanEditSynonymsChanged(bool value)
    {
        AddSynonymCommand.NotifyCanExecuteChanged();
        EditSynonymCommand.NotifyCanExecuteChanged();
        DeleteSynonymCommand.NotifyCanExecuteChanged();
        RefreshEditIcons();
    }

    [RelayCommand(CanExecute = nameof(CanChangeSynonyms))]
    private void AddSynonym()
    {
        if (CanChangeSynonyms)
        {
            OpenSynonymEditor(null);
        }
    }

    [RelayCommand(CanExecute = nameof(HasSelectedSynonym))]
    private void EditSynonym()
    {
        if (CanChangeSynonyms && SelectedSynonym is { } current)
        {
            OpenSynonymEditor(current);
        }
    }

    [RelayCommand(CanExecute = nameof(HasSelectedSynonym))]
    private void DeleteSynonym()
    {
        if (!CanChangeSynonyms || SelectedSynonym is not { } current)
        {
            return;
        }

        try
        {
            _repo.DeleteSynonym(current.Id);
            SynonymBook.Invalidate();
            LoadSynonyms();
        }
        catch (Exception ex)
        {
            _dialog.ShowMessage(ex.Message);
        }
    }

    // ==================== ПРАВКА ЗНАЧЕНИЙ СЛОВАРЯ и ЕДИНЫЕ ЗНАЧКИ ====================
    //
    // ЗНАЧКИ «ДОБАВИТЬ / ИЗМЕНИТЬ / УДАЛИТЬ» ОДНИ НА ТРИ ПАНЕЛИ (решение пользователя,
    // 09.09.2026): действуют на ту панель, где стои́т курсор, — дерево, словарь или синонимы;
    // подсказки меняются вместе с ней. Прежде у дерева и у синонимов были свои ряды, а
    // словарь правился только через отдельное окно — значение приходилось искать в каждой
    // записи. «Глаз» и стрелки остаются древесными, кнопка «Сохранить» — прежней.

    /// <summary>Панель, на которую смотрит курсор: по ней и действуют общие значки.</summary>
    public enum NavPanel
    {
        Tree,
        Dictionary,
        Synonyms
    }

    [ObservableProperty]
    private NavPanel _activePanel = NavPanel.Tree;

    partial void OnActivePanelChanged(NavPanel value) => RefreshEditIcons();

    /// <summary>Панель под курсором сменилась (зовёт представление).</summary>
    public void SetActivePanel(NavPanel panel) => ActivePanel = panel;

    private void RefreshEditIcons()
    {
        OnPropertyChanged(nameof(CanAddHere));
        OnPropertyChanged(nameof(CanAddNumericBranch));
        OnPropertyChanged(nameof(CanAddLinkBranch));
        OnPropertyChanged(nameof(IsTreePanel));
        OnPropertyChanged(nameof(CanEditHere));
        OnPropertyChanged(nameof(CanDeleteHere));
        OnPropertyChanged(nameof(AddTip));
        OnPropertyChanged(nameof(EditTip));
        OnPropertyChanged(nameof(DeleteTip));
        AddHereCommand.NotifyCanExecuteChanged();
        EditHereCommand.NotifyCanExecuteChanged();
        DeleteHereCommand.NotifyCanExecuteChanged();
    }

    // Откуда взяты значения показанного словаря — от этого зависит, что с ними можно делать.
    // Словарь-список поля операции/фазы правится целиком (добавить/изменить/удалить); словарь
    // СТОЛБЦА справочника — это сами записи, туда можно только переименовать значение.
    private bool _dictIsFieldList;
    private bool _dictIsColumn;

    /// <summary>Значения, стоящие в записях столбца (без словаря поля) – их удалять нельзя (см. ValueUsedInBase).</summary>
    private HashSet<string> _columnValues = new(StringComparer.CurrentCulture);
    private string _dictOwnerTable = string.Empty;
    private string _dictColumn = string.Empty;

    /// <summary>Единственное выделенное в словаре значение (пусто — выделено ноль или несколько).</summary>
    private string SingleValue => SelectedDictionaryValues.Count == 1
        ? SelectedDictionaryValues[0].Trim()
        : string.Empty;

    private bool IsDictionaryPlaceholder => ForReport && SingleValue is CharacteristicKey.CurrentSubjectToken
        or CharacteristicKey.SelectedObjectToken or CharacteristicKey.SelectedSubjectToken;

    private bool DictionaryEditable => NodeHasDictionary && (_dictIsFieldList || _dictIsColumn);

    /// <summary>
    /// Значение словаря можно изменить или удалить. В «Ценах и коэффициентах» – нет (решение пользователя, 07.10.2026): значки
    /// притушены, добавлять можно (новая валюта заводится здесь); удаляется валюта в «Единицах измерения».
    /// </summary>
    private bool DictionaryValueEditable => DictionaryEditable && !IsDictionaryPlaceholder && SingleValue.Length > 0 && !IsServiceScope && !ReadOnlyTree;

    /// <summary>Кнопка «Добавить числовое поле» – только у дерева (05.10.2026); на корне – притушена (10.10.2026; команда на корне по-прежнему
    /// отказывает с пояснением).</summary>
    public bool CanAddNumericBranch => NumericBranchesAllowed && ActivePanel == NavPanel.Tree && CanAddBranch && _selectedEdit is { IsRoot: false };

    private bool NumericBranchesAllowed => !string.Equals(_ownerTable, "Поля фазы", StringComparison.OrdinalIgnoreCase)
        && !string.Equals(_ownerTable, "Справочник субъектов", StringComparison.OrdinalIgnoreCase)
        && !string.Equals(_ownerTable, OperationAction.OwnerTable, StringComparison.OrdinalIgnoreCase);

    /// <summary>Курсор в дереве: кнопка «+» раскрывает список видов поля (текстовое, числовое, ссылка), 10.10.2026.</summary>
    public bool IsTreePanel => ActivePanel == NavPanel.Tree;

    /// <summary>
    /// Создание ссылок в разделе субъектов недоступно; пункт меню остаётся видимым.
    /// </summary>
    public bool CanAddLinkBranch => !IsSubjectsTable(_ownerTable) && ActivePanel == NavPanel.Tree && CanAddBranch && _repo.CanHaveLinkColumn(_ownerTable);

    /// <summary>Дерево раздела «Объекты» (корень – «Справочник объектов»).</summary>
    public bool IsObjectsSection
        => string.Equals(_ownerTable, PriceCatalog.OwnerTable, StringComparison.OrdinalIgnoreCase);

    public bool CanAddHere => ActivePanel switch
    {
        NavPanel.Dictionary => NodeHasDictionary && (_dictIsFieldList || (_dictIsColumn && IsObjectsSection && _dictColumn == "Название")) && !ReadOnlyTree,
        NavPanel.Synonyms => CanChangeSynonyms,
        _ => CanAddBranch
    };

    public bool CanEditHere => ActivePanel switch
    {
        NavPanel.Dictionary => DictionaryValueEditable,
        NavPanel.Synonyms => HasSelectedSynonym,
        _ => CanRenameSelectedField
    };

    public bool CanDeleteHere => ActivePanel switch
    {
        NavPanel.Dictionary => DictionaryValueEditable,
        NavPanel.Synonyms => HasSelectedSynonym,
        _ => CanDeleteSelectedField
    };

    public string AddTip => ActivePanel switch
    {
        NavPanel.Dictionary => "Добавить значение в словарь",
        NavPanel.Synonyms => "Добавить синоним",
        _ => "Добавить поле: текстовое, числовое или ссылку на субъект"
    };

    public string EditTip => ActivePanel switch
    {
        NavPanel.Dictionary => "Изменить значение словаря",
        NavPanel.Synonyms => "Изменить синоним",
        _ => "Изменить (переименовать) поле"
    };

    public string DeleteTip => ActivePanel switch
    {
        NavPanel.Dictionary => "Удалить значение из словаря",
        NavPanel.Synonyms => "Удалить синоним",
        _ => "Удалить поле"
    };

    [RelayCommand(CanExecute = nameof(CanAddHere))]
    private void AddHere()
    {
        switch (ActivePanel)
        {
            case NavPanel.Dictionary:
                OpenValueEditor(null);
                break;
            case NavPanel.Synonyms:
                AddSynonym();
                break;
            default:
                AddBranch();
                break;
        }
    }

    [RelayCommand(CanExecute = nameof(CanEditHere))]
    private void EditHere()
    {
        switch (ActivePanel)
        {
            case NavPanel.Dictionary:
                OpenValueEditor(SingleValue);
                break;
            case NavPanel.Synonyms:
                EditSynonym();
                break;
            default:
                EditField();
                break;
        }
    }

    [RelayCommand(CanExecute = nameof(CanDeleteHere))]
    private void DeleteHere()
    {
        switch (ActivePanel)
        {
            case NavPanel.Dictionary:
                DeleteValue();
                break;
            case NavPanel.Synonyms:
                DeleteSynonym();
                break;
            default:
                DeleteField();
                break;
        }
    }

    /// <summary>
    /// УДАЛИТЬ ЗНАЧЕНИЕ ИЗ СЛОВАРЯ. Значение, стоящее хоть в одной записи, не удаляется
    /// (решение пользователя): учёт не должен молча терять слова, которыми уже записан.
    /// </summary>
    private void DeleteValue()
    {
        var value = SingleValue;
        if (value.Length == 0 || Selected is not { } node)
        {
            return;
        }

        if (IsMainPlaceValue(value))
        {
            _dialog.ShowMessage(Lang.F("«{0}» – служебное значение (основное место хранения): его нельзя удалить, можно переименовать.", value));
            return;
        }

        if (ValueUsedInBase(value))
        {
            _dialog.ShowMessage("Удаление невозможно, так как значение используется в базе.");
            return;
        }

        try
        {
            _repo.DeleteFieldDictionaryValue(node.Name, value);

            // Валюта ушла из словаря – и её ярлык в «Единицах измерения» (решение пользователя, 06.10.2026).
            if (IsCurrencyDictionary)
            {
                _repo.DeleteCurrencyUnits(value);
            }

            ReloadDictionary();
        }
        catch (Exception ex)
        {
            _dialog.ShowError(Lang.F("Не удалось удалить значение.\n{0}", ex.Message));
        }
    }

    /// <summary>Значение словаря «Места хранения» – имя основного места (служебное; в базе – пустое поле).</summary>
    private bool IsMainPlaceValue(string value)
        => _dictIsColumn && string.Equals(_dictOwnerTable, ObjectStorage.Table, StringComparison.OrdinalIgnoreCase)
           && ObjectStorage.Same(value, _repo.MainStorageName);

    /// <summary>Стои́т ли значение хоть в одной записи (для словаря столбца — всегда да).</summary>
    private bool ValueUsedInBase(string value)
    {
        if (_dictIsColumn)
        {
            // Словарь столбца – это сами записи, ПЛЮС словарь поля (23.09.2026): значение из записей
            // удалять нельзя, значение только из словаря поля – можно.
            return _columnValues.Contains(value);
        }

        return Selected is { } node && _repo.FieldValueUsed(node.Name, PhaseSide, value);
    }

    /// <summary>
    /// ОКНО ЗНАЧЕНИЯ СЛОВАРЯ — типовое окно записи справочника с единственной строкой
    /// «Значение» (как окно синонима). null — добавление, иначе правка выделенного.
    /// </summary>
    private void OpenValueEditor(string? current)
    {
        if (Selected is not { } node)
        {
            return;
        }

        var fields = new List<FieldEntry>
        {
            new FieldEntry { Name = "Значение", Value = current ?? string.Empty, IsRequired = true }
        };

        var header = current is null
            ? Lang.F("Новое значение словаря (поле «{0}»)", node.Name)
            : Lang.F("Значение словаря «{0}» (поле «{1}»)", current, node.Name);

        var panel = new TabbedAddPanel(
            _shell,
            _dialog,
            header,
            new List<ObjectTab> { new ObjectTab(fields, null, "Значение", isAdd: current is null) },
            () => new List<FieldEntry>
            {
                new FieldEntry { Name = "Значение", Value = string.Empty, IsRequired = true }
            },
            "Значение",
            operationFields: null,
            commit: (data, _) => SaveValue(current, data),
            singleRecord: true,
            fieldColumnHeader: "Свойства",
            okText: "Сохранить",
            hideTabs: true,
            allowRecordAddRemove: false,
            helpTopic: "Редактирование таблиц справочников",
            confirmDiscard: true,
            focusField: fields[0]);

        if (_shell.ShowModal(panel) == true)
        {
            ReloadDictionary();
        }
    }

    /// <summary>
    /// ЗАПИСАТЬ ЗНАЧЕНИЕ СЛОВАРЯ. Новое — дописывается в словарь поля. Правка идёт СРАЗУ ВЕЗДЕ:
    /// сам словарь, записи операций и фаз либо столбец справочника (и допсправочника под ним),
    /// а синонимы прежнего значения переезжают на новое — иначе они осиротели бы.
    /// </summary>
    private bool SaveValue(string? current,
        IReadOnlyList<(IReadOnlyList<FieldEntry> Fields, System.Data.DataRowView? Source)> data)
    {
        if (Selected is not { } node)
        {
            return false;
        }

        var field = data.FirstOrDefault().Fields?.FirstOrDefault(f => f.Name == "Значение");
        var text = TextNorm.Normalize(field?.Value ?? string.Empty);

        if (text.Length == 0)
        {
            if (field is not null) field.Invalid = true;
            _dialog.ShowMessage("Впишите значение.");
            return false;
        }

        // Такое значение в словаре уже есть — второго такого быть не должно: они слились бы
        // в одно, и что стало с записями, человек бы не понял.
        if (!string.Equals(text, current, StringComparison.CurrentCultureIgnoreCase)
            && NodeValues.Any(v => string.Equals(v, text, StringComparison.CurrentCultureIgnoreCase)))
        {
            if (field is not null) field.Invalid = true;
            _dialog.ShowMessage(Lang.F("Значение «{0}» в словаре уже есть.", text));
            return false;
        }

        try
        {
            if (current is null)
            {
                _repo.AddFieldDictionaryValue(node.Name, text);
                return true;
            }

            if (string.Equals(current, text, StringComparison.CurrentCulture))
            {
                return true; // ничего не изменилось
            }

            // ВАЛЮТУ ПЕРЕИМЕНОВАЛИ (решение пользователя, 06.10.2026) – общим путём смены названия валюты: столбец
            // «Валюта», словарь поля (прежде правился только столбец, и в словаре оставалось старое название) и ярлык в
            // «Единицах измерения» со всеми единицами. Основная валюта – параметр – идёт следом.
            // ОСНОВНОЕ МЕСТО ХРАНЕНИЯ ПЕРЕИМЕНОВАНО (11.10.2026): в базе у его объектов пусто – меняется только имя ярлыка.
            if (IsMainPlaceValue(current))
            {
                _repo.RenameMainStorage(text);
                return true;
            }

            if (IsCurrencyDictionary)
            {
                _repo.RenameCurrency(current, text);
                if (string.Equals(TextNorm.Normalize(UserSettings.Current.MainCurrency), TextNorm.Normalize(current),
                        StringComparison.CurrentCultureIgnoreCase))
                {
                    if (Currency is { } parameters)
                    {
                        parameters.AdoptRenamedMainCurrency(TextNorm.Normalize(text));
                    }
                    else
                    {
                        UserSettings.Current.MainCurrency = TextNorm.Normalize(text);
                        UserSettings.Current.Save();
                    }
                }
            }
            else if (_dictIsColumn)
            {
                _repo.RenameColumnValue(_dictOwnerTable, _dictColumn, current, text);

                // Допсправочник под этим полем и журнал цен — тем же путём, что и правка
                // значения в самой таблице справочника (см. ReferenceTableViewModel).
                try { _repo.PropagateOwnerValueRename(_dictOwnerTable, _dictColumn, current, text); }
                catch { /* дочернюю таблицу поправить не удалось — правка владельца уже записана */ }
            }
            else
            {
                _repo.RenameFieldValue(node.Name, PhaseSide, current, text);
            }

            try
            {
                _repo.RenameSynonymsValue(node.Name, current, text);
                SynonymBook.Invalidate();
            }
            catch
            {
                // синонимы перенести не удалось — само значение уже переименовано
            }

            return true;
        }
        catch (Exception ex)
        {
            if (field is not null) field.Invalid = true;
            _dialog.ShowMessage(ex.Message);
            return false;
        }
    }

    /// <summary>Перечитать словарь выбранной ветви, оставив курсор на прежнем месте.</summary>
    private void ReloadDictionary()
    {
        LoadNodeValues(Selected);
        RefreshEditIcons();
    }

    /// <summary>
    /// Подсветка родства — как в «Истории объекта»: выше по пути (владельцы) одним
    /// цветом, ниже (что из свойства выросло) другим. Так видно, где ты в цепочке
    /// таблиц, а ради этого дерево и заводилось.
    /// </summary>
    private void Highlight(ObjectHistoryNode? current)
    {
        ForEachNode(Roots, n =>
        {
            n.Relation = 0;
            n.IsCurrent = false;
        });

        if (current is null)
        {
            return;
        }

        current.IsCurrent = true;

        // Ниже — прямые дети (то, что растёт из этого свойства).
        foreach (var child in current.Children)
        {
            child.Relation = 2;
        }

        // Выше — вся цепочка владельцев: в дереве таблиц важно видеть, откуда пришли.
        var path = new List<ObjectHistoryNode>();
        if (FindPath(Roots.FirstOrDefault(), current, path))
        {
            for (var i = 0; i < path.Count - 1; i++)
            {
                path[i].Relation = 1;
            }
        }
    }

    private static void ForEachNode(IEnumerable<ObjectHistoryNode> nodes, Action<ObjectHistoryNode> what)
    {
        foreach (var node in nodes)
        {
            what(node);
            ForEachNode(node.Children, what);
        }
    }

    private static void SetOverlay(NavItemViewModel page, bool value)
    {
        switch (page)
        {
            case OperationFieldsViewModel fields:
                fields.IsOverlay = value;
                break;

            case PhaseFieldsViewModel phases:
                phases.IsOverlay = value;
                break;

            case ReferenceTableViewModel table:
                table.ShowBackButton = value;
                break;
        }
    }

    /// <summary>Переход по звену пути.</summary>
    [RelayCommand]
    private void GoToNode(ObjectHistoryNode? node)
    {
        if (node is not null)
        {
            node.IsSelectedNode = true;
            Selected = node;
        }
    }

    private static bool FindPath(ObjectHistoryNode? node, ObjectHistoryNode target, List<ObjectHistoryNode> path)
    {
        if (node is null)
        {
            return false;
        }

        path.Add(node);
        if (ReferenceEquals(node, target))
        {
            return true;
        }

        foreach (var child in node.Children)
        {
            if (FindPath(child, target, path))
            {
                return true;
            }
        }

        path.RemoveAt(path.Count - 1);
        return false;
    }

    public void Load()
    {
        if (!ForReport && _ownerTable == OperationAction.OwnerTable && UserSettings.Current.ForceCostCalculation)
            _repo.SetFieldHidden(OperationAction.OwnerTable, LabourField.FieldName, false);
        if (!ForReport && IsObjectsSection && UserSettings.Current.ForceCostCalculation)
            _repo.SetFieldHidden(PriceCatalog.OwnerTable, PriceCatalog.Price, false);
        OnPropertyChanged(nameof(CanHideSelectedField));
        // Запоминаем выбранный узел по ПУТИ ИМЁН, чтобы вернуть выбор на прежнее место после
        // перечитки (переход в таблицу, сохранение, переименование не должны сбрасывать в корень).
        var keepPath = PathOf(_selectedEdit);

        // ВЕТВИ ЗАДАНЫ НАМЕРТВО РЯДОМ («Путь» «Трассировки», 13.10.2026) – прямо под корнем, запертые, как «Периоды».
        if (FixedFields is { Count: > 0 } fields)
        {
            _editRoot = new EditNode { IsRoot = true, Name = "Свойства" };
            _fixedOf.Clear();
            void AddBranches(EditNode parent, IEnumerable<FixedBranch> branches)
            {
                foreach (var b in branches)
                {
                    var edit = new EditNode { Name = b.Name, Parent = parent, IsKey = true };
                    _fixedOf[edit] = b;
                    parent.Children.Add(edit);
                    AddBranches(edit, b.Children ?? Array.Empty<FixedBranch>());
                }
            }

            AddBranches(_editRoot, fields);

            LastLoadChanged = true;
            Dirty = false;
            _orderChanged = false;
            _selectedEdit = FindByPath(keepPath) ?? _editRoot;
            Project();
            return;
        }

        // ДЕРЕВО ЗАДАНО НАМЕРТВО («Периоды») — строим цепочку и в базу не ходим.
        if (FixedChain is { Count: > 0 } chain)
        {
            _editRoot = new EditNode { IsRoot = true, Name = "Свойства" };
            var parent = _editRoot;
            foreach (var name in chain)
            {
                // Каждая следующая ветвь вложена в предыдущую: год делится на кварталы,
                // квартал на месяцы и так далее. Пометка IsKey запирает узел от правки —
                // правится структура справочников, а эти ветви Системой и заданы.
                var node = new EditNode { Name = name, Parent = parent, IsKey = true };
                parent.Children.Add(node);
                parent = node;
            }

            LastLoadChanged = true;
            Dirty = false;
            _orderChanged = false;
            _selectedEdit = FindByPath(keepPath) ?? _editRoot;
            Project();
            return;
        }

        List<ExtraReference> links;
        try
        {
            links = _repo.GetExtraReferences().ToList();
        }
        catch
        {
            links = new List<ExtraReference>();
        }

        // Строим редактируемую модель из базы, затем проецируем её в дерево на экране.
        // Корень дерева подписываем «Свойства» (какой именно справочник — понятно из пункта
        // меню/вкладки; длинное название в корне смотрелось неаккуратно).
        var fresh = new EditNode { IsRoot = true, Name = "Свойства", SubTable = _ownerTable };
        BuildEdit(fresh, _ownerTable, links, 1);

        // СТРУКТУРА ТА ЖЕ – ДЕРЕВО НЕ ПЕРЕСТРАИВАЕМ (09.10.2026, «Свойства» запоминаются): отпечаток – ветви со всеми признаками
        // и скрытые поля. Совпал, правок нет, дерево показано – оставляем прежнее (и выделение); иначе – как прежде.
        string signature;
        try
        {
            signature = Signature(fresh) + "#" + string.Join("|", _repo.GetHiddenFieldNames().OrderBy(n => n, StringComparer.Ordinal));
        }
        catch
        {
            signature = string.Empty;
        }

        if (!Dirty && !_orderChanged && signature.Length > 0 && signature == _shownSignature && Roots.Count > 0)
        {
            LastLoadChanged = false;
            _dbNames = null;
            return;
        }

        LastLoadChanged = true;
        _editRoot = fresh;
        Dirty = false;
        _orderChanged = false;
        _dbNames = null;   // структура могла измениться — кэш имён пересчитаем при следующей проверке
        _selectedEdit = FindByPath(keepPath) ?? _editRoot;
        Project();
        _shownSignature = signature;   // показанное дерево – по базе (Project вне Load отпечаток сбрасывает)
    }

    /// <summary>Есть что сохранять или подтверждать: правки структуры либо открытый ввод имени (PropertiesViewModel.PromptSaveIfDirty).</summary>
    public bool HasPendingChanges => Dirty || _editingDisplay is not null;

    /// <summary>Область чтения репозитория (PropertiesViewModel.Load: пять разделов читают одни и те же реестры – раз, 09.10.2026).</summary>
    public IDisposable ReadScope() => _repo.ReadMemo();

    /// <summary>Отпечаток показанного дерева – по базе (null – дерево перестраивалось не из Load, сравнивать не с чем).</summary>
    private string? _shownSignature;

    /// <summary>Последний Load перестроил дерево (false – структура та же, дерево прежнее), см. PropertiesViewModel.Load.</summary>
    public bool LastLoadChanged { get; private set; } = true;

    /// <summary>Отпечаток ветви: имя и все признаки, рекурсивно по детям.</summary>
    private static string Signature(EditNode n)
    {
        var sb = new System.Text.StringBuilder();
        void Walk(EditNode e)
        {
            sb.Append('(').Append(e.Name).Append('|').Append(e.IsNew).Append(e.SubTable).Append('|').Append(e.LinkId)
                .Append(e.IsKey).Append(e.IsCurrency).Append(e.IsPrice).Append(e.IsAction).Append(e.IsSide).Append(e.SideGroup)
                .Append(e.IsPhaseService).Append(e.IsDealParty).Append(e.IsObjectKind).Append(e.IsStorage)
                .Append(e.IsObjectTrait).Append(e.IsNumeric).Append(e.IsLink);
            foreach (var c in e.Children)
            {
                Walk(c);
            }

            sb.Append(')');
        }

        Walk(n);
        return sb.ToString();
    }

    /// <summary>Путь имён от корня до узла (пусто — корень/не задан). По нему восстанавливаем выбор.</summary>
    private static List<string> PathOf(EditNode? node)
    {
        var path = new List<string>();
        for (var n = node; n is { IsRoot: false }; n = n.Parent)
        {
            path.Insert(0, n.Name);
        }

        return path;
    }

    /// <summary>Найти узел модели по пути имён (null — не нашёлся).</summary>
    private EditNode? FindByPath(List<string> path)
    {
        var node = _editRoot;
        foreach (var name in path)
        {
            node = node.Children.FirstOrDefault(
                c => string.Equals(c.Name, name, StringComparison.OrdinalIgnoreCase));
            if (node is null)
            {
                return null;
            }
        }

        return node;
    }

    /// <summary>Построить модель структуры от таблицы-владельца вглубь.</summary>
    private void BuildEdit(EditNode parent, string ownerTable, List<ExtraReference> links, int level)
    {
        if (level > 10)
        {
            return; // защита от зацикленного реестра
        }

        // Ключевой столбец (имя записи) полем НЕ считаем — как и в списках полей.
        var keyColumn = KeyColumnOf(ownerTable, links);
        var isObjects = string.Equals(ownerTable, PriceCatalog.OwnerTable, StringComparison.OrdinalIgnoreCase);

        // Обязательное поле — ПЕРВЫМ, только для чтения (IsKey): в объектах «Название», в
        // субъектах «Имя», в операциях «Комментарий». Не переименовывается/не перемещается/не
        // удаляется/не скрывается; в БД не пересоздаётся (Materialize его пропускает).
        var mandatory = MandatoryFieldOf(ownerTable);

        // Служебные свойства операций: №, материальное преобразование, кем выполнено.
        if (string.Equals(ownerTable, AL.Data.OperationAction.OwnerTable, StringComparison.OrdinalIgnoreCase))
        {
            // «№» операции — первое служебное свойство.
            parent.Children.Add(new EditNode
            {
                Name = AL.Data.OperationNumber.Field,
                IsAction = true,
                Parent = parent
            });

            parent.Children.Add(new EditNode
            {
                Name = AL.Data.OperationTransform.Field,
                IsAction = true,
                Parent = parent
            });

            // «ТИП (КЕМ ВЫПОЛНЕНО)» – после типа преобразования (решение пользователя, 15.10.2026): служебное, заперто, как «Действие» и «№».
            parent.Children.Add(new EditNode
            {
                Name = AL.Data.OperationKind.Field,
                IsAction = true,
                Parent = parent
            });
        }

        // Настройка отчёта: «Комментарий» операции — свободный текст, характеристикой отчёта не
        // бывает (в списке доступных его тоже нет). Прочие обязательные поля (Название/Имя)
        // остаются: по ним как раз и группируют.
        if (ForReport && mandatory is not null
            && string.Equals(mandatory, "Комментарий", StringComparison.OrdinalIgnoreCase))
        {
            mandatory = null;
        }

        // Вкладки «Цены и коэффициенты» и «Служебные» отчёта – без «Названия»: ветви стоят прямо под корнем
        // (решение пользователя, 07.10.2026; пути полей от этого не меняются – они и прежде были соседями «Названия»).
        if (isObjects && IsNamelessScope)
        {
            mandatory = null;
        }

        if (mandatory is not null)
        {
            var keyNode = new EditNode { Name = mandatory, IsKey = true, Parent = parent };

            // У обязательного поля может быть заведён допсправочник (зависимая ветка) —
            // подхватываем его, чтобы после сохранения ветка снова показывалась под ним.
            var keyLink = links.FirstOrDefault(
                r => string.Equals(r.OwnerTable, ownerTable, StringComparison.OrdinalIgnoreCase)
                     && string.Equals(r.Field, mandatory, StringComparison.OrdinalIgnoreCase));
            // «Цены и коэффициенты»: только служебные поля – зависимые ветви «Названия» здесь не показываются.
            if (keyLink is not null && !(IsServiceScope && isObjects))
            {
                keyNode.SubTable = keyLink.TableName;
                keyNode.LinkId = keyLink.Id;
                BuildEdit(keyNode, keyLink.TableName, links, level + 1);
            }

            // СПРАВОЧНИК СУБЪЕКТОВ: ПОД «ИМЕНЕМ» — ЗАПЕРТЫЕ ВЕТВИ ГРУПП «Свои», «Чужие»,
            // «Работники» (решение пользователя, 30.09.2026; прежде была одна «Свои»). «Имя»
            // показывает всех субъектов, ветвь — свою группу. Это столбец [Группа], и стои́т он там
            // же, где в справочнике объектов «Валюта» под «Названием»: свойство имени, а не
            // отдельное имя.
            //
            // И В НАСТРОЙКЕ ОТЧЁТА (ForReport) — ТОЖЕ (30.09.2026): ветвь группы там характеристика,
            // значение которой — имя субъекта этой группы (у прочих пусто).
            if (IsSubjectsTable(ownerTable))
            {
                for (var g = 0; g < SubjectSide.Titles.Length; g++)
                {
                    if (WithoutOtherSide && g == SubjectSide.OtherTab || WithoutOwnSide && g == SubjectSide.OwnTab)
                    {
                        continue;
                    }

                    var side = new EditNode
                    {
                        Name = SubjectSide.Titles[g], IsSide = true, SideGroup = g, Parent = keyNode
                    };

                    keyNode.Children.Add(side);
                }

                if (WithThings)
                {
                    keyNode.Children.Add(new EditNode
                    {
                        Name = SubjectSide.ThingsTitle, IsSide = true, SideGroup = SubjectSide.ThingsGroup, Parent = keyNode
                    });
                }
            }
            else if (LaborSides && isObjects)
            {
                // «ОРУДИЯ (Ов)», «ПРЕДМЕТЫ (Пв)» (решение пользователя, 18.10.2026): под «Названием» – запертые ветви «Свои», «Работники»,
                // «Вещи»; чужие ни орудиями, ни предметами не бывают.
                foreach (var g in new[] { SubjectSide.OwnTab, SubjectSide.WorkerTab, SubjectSide.ThingsGroup })
                {
                    keyNode.Children.Add(new EditNode
                    {
                        Name = g == SubjectSide.ThingsGroup ? SubjectSide.ThingsTitle : SubjectSide.Titles[g],
                        IsSide = true, SideGroup = g, Parent = keyNode
                    });
                }
            }

            // «ТИПАЖ» ВМЕСТО ВЕТВЕЙ ГРУПП В ОТЧЁТНЫХ ДЕРЕВЬЯХ (решение пользователя, 19.10.2026: «оставить только Типаж, Свои и прочее –
            // удалить»): одна служебная ветвь, её значение – группа стороны; допустимые группы раздела – в узле (KindGroups). В «Настройке»
            // ветви групп прежние.
            if (ForReport)
            {
                var groups = keyNode.Children.Where(c => c.IsSide).Select(c => c.SideGroup).ToList();
                if (groups.Count > 0)
                {
                    keyNode.Children.RemoveAll(c => c.IsSide);
                    keyNode.Children.Insert(0, new EditNode
                    {
                        Name = SubjectSide.KindTitle, IsSide = true, SideGroup = SubjectSide.KindGroup, KindGroups = groups, Parent = keyNode
                    });
                }
            }


            if (!ForReport && isObjects && !IsServiceScope)
                keyNode.Children.Insert(0, new EditNode { Name = PriceCatalog.Price, IsPrice = true, Parent = keyNode });
            parent.Children.Add(keyNode);

            if (!ForReport && ownerTable == OperationAction.OwnerTable && mandatory == "Комментарий")
                parent.Children.Add(new EditNode { Name = LabourField.FieldName, IsAction = true, Parent = parent });

        }

        // «МЕСТО ХРАНЕНИЯ» – СРАЗУ ПОД «НАЗВАНИЕМ» (задание пользователя, 11.10.2026): столбец «Объектов», имя – действующее
        // (переименовывается); зависимая ветвь – допсправочник с владельцем «Объекты».
        if (isObjects && !IsNamelessScope && ObjectScope is ObjectFieldsScope.Regular or ObjectFieldsScope.All)
        {
            var storageName = _repo.StorageColumn;
            var storage = new EditNode { Name = storageName, IsStorage = true, Parent = parent };
            var storageLink = links.FirstOrDefault(
                r => string.Equals(r.OwnerTable, ObjectStorage.Table, StringComparison.OrdinalIgnoreCase)
                     && string.Equals(r.Field, storageName, StringComparison.OrdinalIgnoreCase));
            if (storageLink is not null)
            {
                storage.SubTable = storageLink.TableName;
                storage.LinkId = storageLink.Id;
                BuildEdit(storage, storageLink.TableName, links, level + 1);
            }

            parent.Children.Add(storage);
        }

        // «Свойства объектов» без цены и коэффициентов: «Контрагент» и «Тип» – сразу за «Названием», на месте,
        // которое у них было за последним коэффициентом (решение пользователя, 06.10.2026).
        if (isObjects && ObjectScope == ObjectFieldsScope.Regular)
        {
            AddObjectServiceNodes(parent, withCounterpartyAndKind: true, withTraits: false);
        }

        // Числовые поля этой таблицы (только у допсправочников; признак – тип столбца DOUBLE).
        var numericColumns = NumericField.CanLiveIn(ownerTable)
            ? _repo.GetNumericColumnNames(ownerTable)
            : (IReadOnlySet<string>)new HashSet<string>();

        // Ссылочные поля определяются типом LONG в справочниках и метаданными у фаз/операций.
        var linkColumns = _repo.CanHaveLinkColumn(ownerTable)
            ? _repo.GetLinkColumnNames(ownerTable)
            : (IReadOnlySet<string>)new HashSet<string>();

        foreach (var name in OrderedPropertiesOf(ownerTable))
        {
            if (!ForReport && isObjects && !IsServiceScope && name == PriceCatalog.Price) continue;
            if (keyColumn is not null && string.Equals(name, keyColumn, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            // Обязательное поле уже добавлено выше — не дублируем.
            if (mandatory is not null && string.Equals(name, mandatory, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            // «Свой» в справочнике субъектов полем не показывается: он и ЕСТЬ ветвь «Свои» под
            // «Именем». Отдельной строкой он был бы вторым показом одного и того же — и его
            // можно было бы переименовать или удалить. То же и с индивидуальными настройками
            // контрагента: их место в своём окне, а не в ряду полей справочника.
            if (IsSubjectsTable(ownerTable)
                && (SubjectSide.IsServiceColumn(name)
                    || SubjectSettings.IsSettingColumn(name)))
            {
                continue;
            }

            // «ЦЕНА» В ДЕРЕВЕ ОТЧЁТА ЕСТЬ (решение пользователя): по ней группируют наравне с
            // прочими свойствами объекта, и в отчёт она идёт ТЕКСТОМ, а не числом. Прежде она
            // отсюда выбрасывалась.

            var link = links.FirstOrDefault(
                r => string.Equals(r.OwnerTable, ownerTable, StringComparison.OrdinalIgnoreCase)
                     && string.Equals(r.Field, name, StringComparison.OrdinalIgnoreCase));

            // Поля справочника объектов по области дерева (решение пользователя, 06.10.2026): «Цены и коэффициенты» –
            // только «Валюта», «Цена» и коэффициенты; «Свойства объектов» – всё, кроме них.
            if (isObjects && ObjectScope != ObjectFieldsScope.All
                && (PriceCatalog.IsHiddenInOperations(name) != IsServiceScope || ObjectScope == ObjectFieldsScope.Traits))
            {
                continue; // «Служебные» отчёта – одни признаки, полей справочника нет
            }

            var node = new EditNode
            {
                Name = name, Parent = parent, IsNumeric = numericColumns.Contains(name), IsLink = linkColumns.Contains(name)
            };

            // Служебная «Валюта» — столбец САМОГО справочника объектов, прямо над «Ценой» (решение
            // пользователя, 05.10.2026; прежде – столбец допсправочника «Названия» под «Названием»):
            // запираем ветку.
            if (string.Equals(ownerTable, PriceCatalog.OwnerTable, StringComparison.OrdinalIgnoreCase)
                && PriceCatalog.IsCurrency(name))
            {
                node.IsCurrency = true;
            }

            // Служебная «Цена» — столбец САМОГО справочника объектов (поле верхнего уровня,
            // на одном уровне с «Названием»). Запираем: не переименовать, не удалить, не
            // скрыть, не переместить, зависимой ветви под ней не завести.
            // Заперты все: «Цена» и коэффициенты перевода («К↔М» и прочие, Factors.All) — служебные
            // столбцы самого справочника объектов, заведённые миграцией.
            if (string.Equals(ownerTable, PriceCatalog.OwnerTable, StringComparison.OrdinalIgnoreCase)
                && PriceCatalog.IsService(name))
            {
                node.IsPrice = true;
            }

            // Служебное свойство операции «Действие» — то же обхождение, что с «Ценой».
            if (string.Equals(ownerTable, AL.Data.OperationAction.OwnerTable, StringComparison.OrdinalIgnoreCase)
                && AL.Data.OperationAction.IsService(name))
            {
                node.IsAction = true;
            }

            // Служебное поле фазы своей стороны: «Доходы» у прихода, «Расходы» у расхода.
            // Сторона известна только на странице стороны (PhaseSide); на общем дереве фаз
            // правка и так запрещена целиком (PhaseEditingBlocked).
            if (string.Equals(ownerTable, PhaseCatalog.OwnerTable, StringComparison.OrdinalIgnoreCase)
                && PhaseSide is bool phaseSide && PhaseCatalog.IsService(name, phaseSide))
            {
                node.IsPhaseService = true;
            }

            if (string.Equals(ownerTable, PhaseCatalog.OwnerTable, StringComparison.OrdinalIgnoreCase)
                && DealParty.IsParty(name))
            {
                node.IsDealParty = true;
            }

            if (link is not null)
            {
                node.SubTable = link.TableName;
                node.LinkId = link.Id;
                BuildEdit(node, link.TableName, links, level + 1);
            }

            parent.Children.Add(node);

            // «КОНТРАГЕНТ» — СРАЗУ ЗА ПОСЛЕДНИМ КОЭФФИЦИЕНТОМ (решение пользователя, 08.09.2026; прежде
            // последним был «М→К», с этапа 4 «новых измерителей» — «К↔Д»): служебный узел
            // без строки в справочнике. В настройке отчёта его нет.
            if (isObjects && ObjectScope == ObjectFieldsScope.All
                && string.Equals(name, Factors.All[^1].Column, StringComparison.OrdinalIgnoreCase))
            {
                AddObjectServiceNodes(parent, withCounterpartyAndKind: true, withTraits: true);
            }
        }

        // Вкладка «Служебное» отчёта: признаки «Фт», «Сч», «Вщ», «Пл», «Рз» – за коэффициентами (решение пользователя,
        // 06.10.2026: из «Единиц измерения» их убрали – нужны только отчётам).
        // С 07.10.2026 – своей вкладкой «Служебные» (Traits).
        if (isObjects && ForReport && (ObjectScope == ObjectFieldsScope.Traits || ObjectScope == ObjectFieldsScope.Service))
        {
            AddObjectServiceNodes(parent, withCounterpartyAndKind: false, withTraits: true);
        }
    }

    /// <summary>Служебные узлы справочника объектов без строки в нём: «Контрагент», «Тип», признаки.</summary>
    private void AddObjectServiceNodes(EditNode parent, bool withCounterpartyAndKind, bool withTraits)
    {
        if (withCounterpartyAndKind)
        {
            // «КОНТРАГЕНТ» (служебный узел, 08.09.2026) СНЯТ (решение пользователя, 19.10.2026): вместо него – раздел «Контрагенты»
            // (копия дерева субъектов) веткой под «Статьёй баланса», и в «Настройке», и в отчётах (PropertiesViewModel.Nest).

            // «ТИП ОБЪЕКТА» — ПОД «КОНТРАГЕНТОМ» (решение пользователя, 10.09.2026):
            // служебное свойство без строки в справочнике (см. ObjectKind). В настройке
            // отчёта оно ЕСТЬ — ради отчётов и заведено.
            parent.Children.Add(new EditNode
            {
                Name = AL.Data.ObjectKind.Field, IsObjectKind = true, Parent = parent
            });

            // «ХАРАКТЕР ИСПОЛЬЗОВАНИЯ» – ПОД «ТИПОМ (РАЗДЕЛОМ БАЛАНСА)» (решение пользователя, 10.10.2026; см. ObjectUsage): тот же
            // признак служебного узла – замок полный, словарь известен заранее, синонимов нет.
            parent.Children.Add(new EditNode
            {
                Name = AL.Data.ObjectUsage.Field, IsObjectKind = true, Parent = parent
            });

            if (!ForReport)
                foreach (var name in new[] { Labor.SpentShort, Labor.ConsumedShort })
                    parent.Children.Add(new EditNode { Name = name, IsObjectKind = true, Parent = parent });

            // «ОПЕРАТОРЫ» – ПОД «СТАТЬЁЙ БАЛАНСА» (регистрация, решение пользователя, 24.10.2026): служебная ветвь, правке не
            // подлежит; словарь – зарегистрированные логины, значение – оператор, записавший объект.
            if (AL.Data.Operators.SignInEnabled)
            {
                parent.Children.Add(new EditNode
                {
                    Name = AL.Data.Operators.Field, IsObjectKind = true, Parent = parent
                });
            }
        }

        if (!withTraits)
        {
            return;
        }

        // «Фт», «Сч», «Вщ», «Рз» — СЛЕДОМ (решение пользователя, 12.09.2026): типовые
        // свойства объекта для отчётов. Порядок — как в таблицах объектов. «Пл» — под
        // «Вщ», перед «Рз» (решение пользователя, 19.09.2026).
        foreach (var trait in new[]
        {
            AL.Data.ObjectTraits.Format,
            AL.Data.ObjectTraits.Structure,
            AL.Data.ObjectTraits.Matter,
            AL.Data.ObjectPlanned.ShortName,
            AL.Data.ObjectReserve.ShortName
        })
        {
            // «Рз» — ВСЕГДА, и при выключенном резервировании (решение пользователя,
            // 19.09.2026; прежде при выключенном узла не было).
            parent.Children.Add(new EditNode { Name = trait, IsObjectTrait = true, Parent = parent });
        }
    }

    /// <summary>
    /// Свойства таблицы в порядке из реестра «Порядок полей» (иначе — как есть). Служебная
    /// «Цена» СТОИТ ОСОБНЯКОМ: её место постоянное — сразу за «Названием», перед всеми
    /// пользовательскими полями. В реестре порядка её нет (Materialize туда служебные поля не
    /// кладёт), поэтому без этого правила она уезжала бы в конец списка.
    /// </summary>
    /// <summary>
    /// ЗНАЧЕНИЯ СЛУЖЕБНОГО СВОЙСТВА ОБЪЕКТА (решение пользователя, 12.09.2026): «Фт», «Сч»,
    /// «Вщ» и «Рз». Один источник подписей на всё — и словарь узла дерева, и отбор отчёта берут
    /// их отсюда, иначе одно и то же значение звалось бы в двух местах по-разному.
    /// </summary>
    public static IReadOnlyList<string> TraitNodeValues(string? field)
        => AL.Data.ObjectReserve.IsField(field)
            ? AL.Data.ObjectReserve.Values
            : AL.Data.ObjectPlanned.IsField(field)
                ? AL.Data.ObjectPlanned.Values
                : AL.Data.ObjectTraits.ValuesOf(field);

    private IEnumerable<string> OrderedPropertiesOf(string ownerTable)
    {
        var names = PropertiesOf(ownerTable).ToList();
        var isObjects = string.Equals(ownerTable, PriceCatalog.OwnerTable, StringComparison.OrdinalIgnoreCase);
        var order = _repo.GetFieldOrder(ownerTable);

        if (order.Count > 0)
        {
            names = names
                .Select((n, i) => (n, i))
                .OrderBy(x => order.TryGetValue(x.n, out var o) ? o : 1000 + x.i)
                .Select(x => x.n)
                .ToList();
        }

        if (!isObjects)
        {
            return names;
        }

        // ⚠️ ВАЛЮТА, ЦЕНА И КОЭФФИЦИЕНТЫ — ВПЕРЕДИ И ВМЕСТЕ (решение пользователя). Все они
        // служебные, в реестре порядка их нет, и по общему правилу они уходили в КОНЕЦ списка —
        // причём цену мы поднимали, а коэффициенты оставались, и они отрывались от неё
        // (замечено пользователем). Место у них постоянное: сразу за «Названием», в этом порядке.
        // «ВАЛЮТА» — ПРЯМО НАД «ЦЕНОЙ» (решение пользователя, 05.10.2026; прежде – первой под
        // «Названием», столбцом допсправочника «Названия»).
        // Вставляются с конца: итог – «Валюта», «Цена», затем коэффициенты в порядке перечня.
        foreach (var name in Factors.All.Reverse().Select(f => f.Column)
                     .Append(PriceCatalog.Price).Append(PriceCatalog.Currency))
        {
            var found = names.FirstOrDefault(
                n => string.Equals(n, name, StringComparison.OrdinalIgnoreCase));
            if (found is not null)
            {
                names.Remove(found);
                names.Insert(0, found);
            }
        }

        return names;
    }

    /// <summary>Перестроить дерево на экране из модели структуры (+ геометрия строки).</summary>
    private void Project()
    {
        _shownSignature = null;   // перестройка не из Load – следующий Load перестроит по базе (09.10.2026)
        // Во время перестройки словарь НЕ трогаем на каждую промежуточную смену выделения
        // (иначе один коммит = несколько запросов к базе). Считаем его один раз в конце.
        _suppressValueLoad = true;
        try
        {
            _map.Clear();
            Roots.Clear();

            ObjectHistoryNode? selDisplay = null;

            var hidden = _repo.GetHiddenFieldNames();
            ObjectHistoryNode rootDisplay;
            if (KeyAsRoot && _editRoot.Children.FirstOrDefault(c => c.IsKey) is { } key)
            {
                // Корень – ключевое поле («Имя»): подпись раздела, имя поля – для выбора в иерархию.
                rootDisplay = DisplayOf(key, hidden);
                rootDisplay.NavCaptionOverride = RootCaption ?? key.Name;
                rootDisplay.NavTip = RootTip;
                _map[rootDisplay] = key;
                if (ReferenceEquals(_selectedEdit, key) || ReferenceEquals(_selectedEdit, _editRoot))
                {
                    selDisplay = rootDisplay;
                }

                if (!KeyOnly)
                {
                    MapEdit(key, rootDisplay, hidden, ref selDisplay);
                }
                else
                {
                    // Только ключ – но ветви групп («Орудия», «Предметы»: Свои, Работники, Вещи) остаются (18.10.2026).
                    foreach (var side in key.Children.Where(c => c.IsSide))
                    {
                        MapOne(side, rootDisplay, hidden, ref selDisplay);
                    }
                }

                foreach (var other in _editRoot.Children.Where(c => !KeyOnly && !ReferenceEquals(c, key)))
                {
                    MapOne(other, rootDisplay, hidden, ref selDisplay);
                }
            }
            else
            {
                // Корень — сам справочник; переход в корень закрывает стопку окон (NavKind 0).
                rootDisplay = MakeNode(RootCaption ?? _editRoot.Name, 0, target: null, number: "1");
                rootDisplay.NavTip = RootTip;   // «Операции (выбытие)» (26.10.2026)
                _map[rootDisplay] = _editRoot;
                if (ReferenceEquals(_selectedEdit, _editRoot))
                {
                    selDisplay = rootDisplay;
                }

                MapEdit(_editRoot, rootDisplay, hidden, ref selDisplay);
            }

            HistoryTree.LayoutTree(new[] { rootDisplay });
            Roots.Add(rootDisplay);

            var chosen = selDisplay ?? rootDisplay;
            chosen.IsSelectedNode = true; // выделение ветви в самом дереве
            Selected = chosen;
        }
        finally
        {
            _suppressValueLoad = false;
        }

        // Один запрос словаря — для итогового выбранного узла (новое/несохранённое поле его
        // пропустит, см. LoadNodeValues, поэтому фиксация нового поля вообще не бьёт в базу).
        LoadNodeValues(Selected);
    }

    private void MapEdit(EditNode editParent, ObjectHistoryNode displayParent,
        ISet<string> hidden, ref ObjectHistoryNode? sel)
    {
        foreach (var ec in editParent.Children)
        {
            MapOne(ec, displayParent, hidden, ref sel);
        }
    }

    /// <summary>Одна ветвь модели – строкой дерева под <paramref name="displayParent"/>, с её подчинёнными.</summary>
    private void MapOne(EditNode ec, ObjectHistoryNode displayParent, ISet<string> hidden, ref ObjectHistoryNode? sel)
    {
        var dn = DisplayOf(ec, hidden);
        displayParent.Children.Add(dn);
        _map[dn] = ec;
        if (ReferenceEquals(_selectedEdit, ec))
        {
            sel = dn;
        }

        MapEdit(ec, dn, hidden, ref sel);
    }

    /// <summary>Строка дерева для ветви модели (без подчинённых).</summary>
    private ObjectHistoryNode DisplayOf(EditNode ec, ISet<string> hidden)
    {
        var kind = ec.Linked ? 2 : 1;
        var target = ec.SubTable is not null
            ? new ReferenceTableOptions { TableName = ec.SubTable, IdColumn = "ID", UniqueColumn = ec.Name }
            : null;

        var dn = MakeNode(ec.Name, kind, target, ec.LinkId > 0 ? ec.LinkId.ToString() : string.Empty, ec.IsNumeric, ec.IsLink);
        if (IsActionPriceNode(ec))
        {
            dn.NavCaptionOverride = "Цены и коэффициенты";
        }
        if (ec.IsStorage)
        {
            dn.NavCaptionOverride = ObjectStorage.FieldCaption(ec.Name);
        }

        // Служебные поля цен/коэффициентов сохраняют прежний вид. Исключение — новая
        // ветвь цены под названием в настройке: её глаз управляет ценой в окнах выполнения.
        dn.NavHidden = ((ec.IsPrice && !IsActionPriceNode(ec)) || ec.IsCurrency || (ec.IsAction && !IsWorkNode(ec)) || (ec.IsObjectKind && !IsLaborNode(ec))
                        || ec.IsObjectTrait)
            || (!ec.IsDealParty && !(ForReport && ec.IsStorage) && hidden.Contains(ec.Name));
        dn.NavShowOpenEye = !dn.NavHidden;          // открытый глаз — у видимых полей
        return dn;
    }

    /// <summary>Узел дерева: тот же тип, что в истории, — ради общей геометрии строки.</summary>
    private static ObjectHistoryNode MakeNode(string name, int kind, ReferenceTableOptions? target,
        string number, bool numeric = false, bool link = false)
        => new(0, name, default, 0, false, false, plannedStatus: 0)
        {
            NavKind = kind,
            NavNumeric = numeric,
            NavLink = link,
            NavTarget = target,
            NavNumber = number,
            IsExpanded = true
        };

    // ==================== Редактирование структуры ====================

    /// <summary>Создать зависимую ветку: добавить дочернее поле под выбранным узлом.</summary>
    [RelayCommand]
    private void AddBranch() => AddBranchCore(numeric: false);

    /// <summary>
    /// ДОБАВИТЬ ССЫЛКУ НА СУБЪЕКТ (решение пользователя, 10.10.2026; третий пункт списка кнопки «+»: текстовое, числовое,
    /// ссылка): столбец LONG – в корне раздела «Объекты» (связь у объекта, таблица «Связи с субъектами») либо в его зависимой
    /// ветви (ключ субъекта в записи ветви). Прочие разделы – отказ.
    /// </summary>
    [RelayCommand]
    private void AddLinkBranch()
    {
        if (IsSubjectsTable(_ownerTable)) return;
        if (!_repo.CanHaveLinkColumn(_ownerTable))
        {
            _dialog.ShowMessage(LinkSectionMessage);
            return;
        }

        AddBranchCore(numeric: false, link: true);
    }

    /// <summary>Отказ: таблица не поддерживает ссылочные поля.</summary>
    public const string LinkSectionMessage = "Ссылка на субъекта доступна в разделах «Объекты», «Фазы» и «Операции».";

    /// <summary>
    /// ДОБАВИТЬ ЧИСЛОВОЕ ПОЛЕ (решение пользователя, 05.10.2026; вторая кнопка – «плюс в круге»):
    /// столбец DOUBLE, ТОЛЬКО В ЗАВИСИМОЙ ВЕТВИ – под полем (например, под «Названием»): тогда столбец
    /// принадлежит таблице допсправочника этого поля. На верхнем уровне (под корнем «Свойства») –
    /// отказ: поля самого справочника числовыми не бывают.
    /// </summary>
    [RelayCommand]
    private void AddNumericBranch()
    {
        if (!NumericBranchesAllowed)
        {
            _dialog.ShowMessage("Числовые ветви для субъектов, фаз и операций не создаются.");
            return;
        }
        var node = _selectedEdit;
        if (node is null || node.IsRoot)
        {
            _dialog.ShowMessage(NumericTopLevelMessage);
            return;
        }

        AddBranchCore(numeric: true);
    }

    /// <summary>Отказ: числовое поле на верхнем уровне.</summary>
    public const string NumericTopLevelMessage =
        "Числовое поле заводится только в зависимой ветви: выберите поле (например, «Название») и добавьте числовое поле под ним.";

    private void AddBranchCore(bool numeric, bool link = false)
    {
        // «Цены и коэффициенты»: набор служебных полей задан Системой – ветвей не заводят (решение пользователя, 06.10.2026).
        if (IsServiceScope)
        {
            _dialog.ShowMessage("Здесь только служебные поля: ветви не добавляются.");
            return;
        }

        var node = _selectedEdit;
        if (node is null)
        {
            _dialog.ShowMessage("Выберите узел (справочник или поле).");
            return;
        }

        // Обязательным полям справочников (Название/Имя) зависимую ветку заводить МОЖНО.
        // ИСКЛЮЧЕНИЕ — «Комментарий» операции: это свободный текст, подчинённый справочник у
        // него смысла не имеет, поэтому ветку для него запрещаем.
        if (node.IsKey && string.Equals(node.Name, "Комментарий", StringComparison.OrdinalIgnoreCase))
        {
            _dialog.ShowMessage("У поля «Комментарий» запрещено заводить зависимую ветку.");
            return;
        }

        // Стороны сделки — служебные поля фазы с полным замком (см. DealParty).
        if (node.IsDealParty)
        {
            _dialog.ShowMessage($"«{node.Name}» – служебное поле фазы: зависимой ветки у него не бывает.");
            return;
        }

        // «Тип объекта» — служебное свойство объекта с полным замком (см. ObjectKind).
        if (node.IsObjectKind)
        {
            _dialog.ShowMessage(
                $"«{node.Name}» – служебное свойство объекта: зависимой ветки у него не бывает.");
            return;
        }

        // «Фт», «Сч», «Вщ», «Рз» — тот же полный замок (решение пользователя, 12.09.2026).
        if (node.IsObjectTrait)
        {
            _dialog.ShowMessage(
                $"«{node.Name}» – служебное свойство объекта: зависимой ветки у него не бывает.");
            return;
        }

        // Числовое поле (05.10.2026): зависимой ветки под ним не бывает – её ключ был бы числом.
        if (node.IsNumeric)
        {
            _dialog.ShowMessage($"«{node.Name}» – числовое поле: зависимой ветки у него не бывает.");
            return;
        }

        // Ссылочное поле (10.10.2026): значение – субъект, зависимой ветки под ним не бывает.
        if (node.IsLink)
        {
            _dialog.ShowMessage($"«{node.Name}» – ссылка на субъект: зависимой ветки у неё не бывает.");
            return;
        }

        // «Валюта» — обязательное запертое поле: своей зависимой ветки у него быть не может.
        if (node.IsCurrency)
        {
            _dialog.ShowMessage("У поля «Валюта» запрещено заводить зависимую ветку.");
            return;
        }

        // «Цена» и коэффициенты перевода — служебные поля: своей зависимой ветки у них не бывает.
        if ((node.IsPrice || node.IsAction))
        {
            _dialog.ShowMessage($"У служебного поля «{node.Name}» нельзя заводить зависимую ветку.");
            return;
        }

        // «Свои» — служебный признак справочника: своей зависимой ветки у него быть не может.
        if (node.IsSide)
        {
            _dialog.ShowMessage(
                $"«{node.Name}» – служебный признак справочника: зависимую ветку здесь завести нельзя.");
            return;
        }

        if (PhaseEditingBlocked)
        {
            _dialog.ShowMessage(
                "Не редактируйте структуру фаз. Заведете свойства фаз на их странице, "
                    + "следующим шагом.");
            return;
        }

        // Пустой узел + ввод имени прямо в строке дерева (без модального окна).
        var child = new EditNode { Name = string.Empty, IsNew = true, Parent = node, IsNumeric = numeric, IsLink = link };
        node.Children.Add(child);
        _selectedEdit = child;
        Dirty = true;
        Project();

        if (Selected is not null)
        {
            BeginInlineEdit(Selected, child, isNew: true);
        }
    }

    /// <summary>Начать ввод имени в строке: показать поле ввода и попросить представление о фокусе.</summary>
    private void BeginInlineEdit(ObjectHistoryNode display, EditNode node, bool isNew)
    {
        // Кэш имён базы пересчитаем при первой же проверке в этой правке: между сессиями
        // редактирования база могла измениться ИЗВНЕ (в частности — «Очистка базы» удаляет все
        // поля). Без сброса проверка занятости имени опиралась бы на устаревший кэш и «помнила»
        // бы уже удалённые имена. Пересчёт дешёвый (одно подключение, GetAllCharacteristicNames).
        _dbNames = null;

        _editingNode = node;
        _editingDisplay = display;
        _editingIsNew = isNew;
        display.EditingName = node.Name;
        display.IsEditing = true;
        OnPropertyChanged(nameof(IsEditingName));
        OnPropertyChanged(nameof(CanSave)); // «Сохранить» доступна и во время ввода имени
        OnPropertyChanged(nameof(CanSaveShown));
        Combined?.OnSectionSaveStateChanged();
        EditRequested?.Invoke(display);
    }

    private void EndInlineEdit(ObjectHistoryNode display)
    {
        display.IsEditing = false;
        _editingNode = null;
        _editingDisplay = null;
        OnPropertyChanged(nameof(IsEditingName));
        OnPropertyChanged(nameof(CanSave));
        OnPropertyChanged(nameof(CanSaveShown));
        Combined?.OnSectionSaveStateChanged();
    }

    private bool _suppressLostFocus;

    /// <summary>Подтвердить ввод по Enter: при занятом имени — сообщение, ввод остаётся открытым.</summary>
    public void CommitEditFromKeyboard(ObjectHistoryNode display) => CommitEditCore(display, soft: false);

    /// <summary>Подтвердить ввод по потере фокуса: при занятом/пустом имени — тихо отменяем.</summary>
    public void CommitEditFromFocusLoss(ObjectHistoryNode display)
    {
        if (_suppressLostFocus)
        {
            return;
        }

        CommitEditCore(display, soft: true);
    }

    private void CommitEditCore(ObjectHistoryNode display, bool soft)
    {
        if (display is null || !display.IsEditing || _editingNode is null)
        {
            return;
        }

        // Стандартная нормализация пользовательского ввода (как у значений справочников,
        // полей операций/фаз): обрезка краёв, схлопывание кратных пробелов, первая буква —
        // заглавная. Имя поля проходит её же, чтобы поля создавались единообразно.
        var name = TextNorm.Normalize(display.EditingName);
        var node = _editingNode;

        // Пусто — как отмена: только что заведённый (ещё безымянный) узел убираем, у
        // остальных оставляем прежнее имя.
        if (name.Length == 0)
        {
            CancelEdit(display);
            return;
        }

        // Не изменилось — просто закрыть ввод.
        if (string.Equals(name, node.Name, StringComparison.Ordinal))
        {
            EndInlineEdit(display);
            Project();
            return;
        }

        // ⚠️ ЗАПРЕТНЫЕ ЗНАКИ — ПРИ ВВОДЕ, А НЕ ПРИ ЗАПИСИ (ошибка, найденная пользователем
        // 29.09.2026): Access не принимает в имени столбца . ! ` [ ], и прежде такая ветка падала
        // лишь на «Сохранить» — сырой ошибкой, а исправить её было нельзя (удаление ждёт записи
        // структуры, запись — исправления). Теперь, как у полей таблиц: сообщение и ввод открыт.
        if (ReferenceTableViewModel.InvalidFieldNameReason(name) is { } badName)
        {
            RejectName(display, badName);
            return; // остаёмся в режиме ввода
        }

        if (NameTaken(name, node))
        {
            // И при Enter, и при потере фокуса — СООБЩАЕМ (раньше при потере фокуса имя тихо
            // отбрасывалось, и поле «молча пропадало»). Имя может быть занято невидимо: скрытым
            // полем или полем другого справочника (имена уникальны во всех справочниках), а также
            // столбцом/полем, оставшимся в базе (напр. после неполной очистки).
            RejectName(display,
                $"Имя «{name}» занято. Названия полей уникальны: возможно, такое поле "
                    + $"имеется в другом справочнике или используется в базе. Выберите другое "
                    + $"имя.");
            return; // остаёмся в режиме ввода
        }

        // Существующее поле: запоминаем прежнее имя для переименования по «Сохранить».
        if (!node.IsNew && node.OriginalName is null)
        {
            node.OriginalName = node.Name;
        }

        node.Name = name;
        _selectedEdit = node;
        Dirty = true;
        EndInlineEdit(display);
        Project();
    }

    /// <summary>
    /// Имя не принято: сообщение, ввод остаётся открытым, курсор — снова в поле ввода с
    /// выделенным набранным (общее правило: сообщение об ошибке ведёт к ошибочному значению).
    /// </summary>
    private void RejectName(ObjectHistoryNode display, string message)
    {
        _suppressLostFocus = true; // сообщение отнимет фокус — не даём ему запустить повторную правку
        _dialog.ShowMessage(message);
        _suppressLostFocus = false;
        EditRequested?.Invoke(display);
    }

    /// <summary>Отменить ввод имени (Esc). Новый незаполненный узел убираем.</summary>
    public void CancelEdit(ObjectHistoryNode display)
    {
        var node = _editingNode;
        var wasNew = _editingIsNew;
        if (display is not null)
        {
            EndInlineEdit(display);
        }

        // УБИРАЕМ ТОЛЬКО БЕЗЫМЯННЫЙ узел — тот, что и создан этим вводом. Условие было шире
        // («новый»), а новым узел остаётся до самого сохранения структуры: правка имени уже
        // НАЗВАННОЙ, но несохранённой ветки, отменённая по Esc, уничтожала всю ветку.
        if (node is not null && wasNew && node.Name.Trim().Length == 0)
        {
            node.Parent?.Children.Remove(node);
            _selectedEdit = node.Parent;

            // ОТМЕНА ВОЗВРАЩАЕТ И ПРИЗНАК НЕСОХРАНЁННОГО. «Завести ветку» взводит Dirty
            // АВАНСОМ — ещё до того, как пользователь ввёл имя. Отменив ввод, мы убираем
            // узел из модели, и структура снова совпадает с базой; прежде признак оставался
            // взведённым, и при выходе Система зря спрашивала «Сохранить дерево?» (а ответ
            // «Да» вхолостую ходил в базу).
            RecomputeDirty();
        }
        else if (node is not null)
        {
            _selectedEdit = node;
        }

        Project();
    }

    /// <summary>
    /// Пересчитать признак несохранённых правок ПО СОСТОЯНИЮ МОДЕЛИ. Несохранённое — это
    /// новый узел (<c>IsNew</c>), переименованный (<c>OriginalName</c> заполнено) либо
    /// изменённый порядок полей (<see cref="_orderChanged"/>). Пересчёт, а не сброс: в дереве
    /// могли остаться другие правки, и гасить их отменой одной ветки нельзя.
    /// </summary>
    private void RecomputeDirty()
        => Dirty = _orderChanged
            || AllEditNodes().Any(n => n.IsNew || n.OriginalName is not null);

    /// <summary>Имя занято другим полем (в модели или в базе; своё имя занятым не считаем).</summary>
    private bool NameTaken(string name, EditNode self)
    {
        foreach (var n in AllEditNodes())
        {
            if (!ReferenceEquals(n, self) && string.Equals(n.Name, name, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        var ownDb = self.OriginalName ?? (self.IsNew ? string.Empty : self.Name);
        if (!string.Equals(name, ownDb, StringComparison.OrdinalIgnoreCase))
        {
            // Кэш всех имён в базе — считаем ЛЕНИВО один раз (иначе десяток запросов на каждую
            // фиксацию имени = задержки в несколько секунд). Сбрасывается в Load().
            _dbNames ??= _repo.GetAllCharacteristicNames();
            if (_dbNames.Contains(name))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>Все узлы-поля модели (без корня).</summary>
    private IEnumerable<EditNode> AllEditNodes()
    {
        var list = new List<EditNode>();
        void Walk(EditNode n)
        {
            foreach (var c in n.Children)
            {
                list.Add(c);
                Walk(c);
            }
        }

        Walk(_editRoot);
        return list;
    }

    [RelayCommand]
    private void MoveUp() => Move(-1);

    [RelayCommand]
    private void MoveDown() => Move(1);

    private void Move(int delta)
    {
        var node = _selectedEdit;
        if (node?.Parent is not { } parent)
        {
            return;
        }

        if (node.IsKey)
        {
            _dialog.ShowMessage("Служебное поле не перемещается: оно всегда первое по порядку.");
            return;
        }

        if (node.IsCurrency)
        {
            _dialog.ShowMessage("Поле «Валюта» служебное: его нельзя перемещать.");
            return;
        }

        if ((node.IsPrice || node.IsAction))
        {
            _dialog.ShowMessage($"«{node.Name}» – служебное поле: его нельзя перемещать.");
            return;
        }

        // «Доходы»/«Расходы» стоят на месте (решение пользователя, 08.09.2026).
        if (node.IsPhaseService)
        {
            _dialog.ShowMessage($"«{node.Name}» – служебное поле фазы: его нельзя перемещать.");
            return;
        }

        if (node.IsSide)
        {
            _dialog.ShowMessage("«Свои» – служебный признак справочника: его нельзя перемещать.");
            return;
        }

        if (PhaseEditingBlocked)
        {
            _dialog.ShowMessage("Меняйте порядок полей фаз на их странице.");
            return;
        }

        var siblings = parent.Children;
        var i = siblings.IndexOf(node);
        var j = i + delta;
        if (i < 0 || j < 0 || j >= siblings.Count)
        {
            return;
        }

        // Выше служебной «Цены» не поднимаемся: её место постоянное — сразу за «Названием».
        if ((siblings[j].IsPrice || siblings[j].IsAction))
        {
            _dialog.ShowMessage("Нельзя переместить поле выше «Цены»: это поле служебное.");
            return;
        }

        // Выше служебной «Валюты» не поднимаемся: её место постоянное — первой под «Названием».
        if (siblings[j].IsCurrency)
        {
            _dialog.ShowMessage("Нельзя переместить поле выше «Валюты»: это поле служебное.");
            return;
        }

        // Выше обязательного поля не поднимаемся — оно всегда первое.
        if (siblings[j].IsKey)
        {
            _dialog.ShowMessage("Нельзя переместить поле выше служебного.");
            return;
        }

        (siblings[i], siblings[j]) = (siblings[j], siblings[i]);
        _selectedEdit = node;
        Dirty = true;
        _orderChanged = true;
        Project();

        // Позиция изменилась — на границах ▲/▼ должны притухнуть/ожить.
        OnPropertyChanged(nameof(CanMoveUp));
        OnPropertyChanged(nameof(CanMoveDown));
    }

    /// <summary>Кнопка «Сохранить» доступна и во время ввода имени — иначе нельзя сохранить
    /// значение, оставшееся в состоянии редактирования (без нажатия Enter).</summary>
    public bool CanSave => Dirty || IsEditingName;

    partial void OnDirtyChanged(bool value)
    {
        OnPropertyChanged(nameof(CanSave));
        OnPropertyChanged(nameof(CanSaveShown));
        Combined?.OnSectionSaveStateChanged();
    }

    /// <summary>Сохранить структуру: материализовать модель в связанные таблицы и порядок.</summary>
    [RelayCommand]
    private void Save()
    {
        // Открыт ввод имени (лист/узел ещё редактируется) — по «Сохранить» сперва подтверждаем
        // его, как по Enter. Без этого введённое, но не подтверждённое значение не сохранялось бы.
        if (_editingDisplay is not null)
        {
            CommitEditCore(_editingDisplay, soft: false);
            if (_editingDisplay is not null)
            {
                return; // имя занято/не подтвердилось — остаёмся в правке (сообщение уже показано)
            }
        }

        if (!Dirty)
        {
            _dialog.ShowMessage("Изменений структуры не обнаружено.");
            return;
        }

        try
        {
            // Запись структуры бьёт в базу (создание столбцов/связанных таблиц) и заметно
            // не мгновенна — курсор задумчивости показывает, что система работает.
            using (UiBusy.Scope())
            {
                Materialize(_editRoot, _ownerTable);
                Dirty = false;
                Load(); // перечитать из базы — со свежими номерами связей и порядком

                // ЗЕЛЁНАЯ ВСПЫШКА УСПЕХА (общее правило Системы): дерево после записи выглядит
                // почти так же, и другого знака, что структура записана, у пользователя нет.
                AL.Views.UiFlash.Ok();
            }
        }
        catch (Exception ex)
        {
            _dialog.ShowError($"Не удалось сохранить структуру. {ex.Message}");
        }
    }

    /// <summary>Материализовать детей узла в таблице-владельце: создать новые поля, завести
    /// подчинённые справочники у полей с детьми, записать порядок.</summary>
    private void Materialize(EditNode parent, string ownerTable)
    {
        var ordered = new List<string>();
        foreach (var c in parent.Children)
        {
            // ⚠️ ВЕТВЬ «Свои» — НЕ ПОЛЕ, А ПОКАЗ служебного столбца [Свой], заведённого миграцией.
            // Ни создавать её столбцом, ни упорядочивать, ни считать признаком того, что у
            // «Имени» завёлся допсправочник, нельзя: иначе первое же сохранение структуры
            // подняло бы на «Имени» пустую зависимую таблицу.
            if (c.IsSide)
            {
                continue;
            }

            // Обязательное поле (ключ/встроенное) и «Валюта» (IsCurrency) сами в БД уже есть
            // (столбец и — у «Валюты» — её допсправочник заведены миграцией) и не
            // упорядочиваются/не пересоздаются/не удаляются на сохранении. НО у обязательного
            // поля может быть зависимая ветка (допсправочник) — её создаём и материализуем; у
            // «Валюты» допсправочник уже есть (SubTable задан в BuildEdit), поэтому он не
            // пересоздаётся, лишь материализуются его собственные поля, если они добавлены.
            // Псевдо-ветку «Валюта» при подсчёте детей ключа не учитываем (она сама постоянная),
            // поэтому берём только не-валютных детей. «Цена» — служебный столбец справочника
            // объектов: заведён миграцией, детей не имеет, поэтому тоже пропускается.
            if (c.IsKey || c.IsCurrency || (c.IsPrice || c.IsAction))
            {
                if (c.Children.Any(g => !g.IsCurrency && !g.IsPrice && !g.IsAction && !g.IsSide
                                        && !g.IsObjectTrait))
                {
                    if (c.SubTable is null)
                    {
                        var keyLink = _repo.FindExtraReference(ownerTable, c.Name)
                                      ?? _repo.CreateExtraReference(ownerTable, c.Name);
                        c.SubTable = keyLink.TableName;
                        c.LinkId = keyLink.Id;
                    }

                    Materialize(c, c.SubTable);
                }

                continue;
            }

            // «МЕСТО ХРАНЕНИЯ» (11.10.2026): столбец «Объектов» – переименование там же, ветвь – допсправочник владельца «Объекты»;
            // в порядок полей справочника не входит (место постоянное).
            if (c.IsStorage)
            {
                if (c.OriginalName is not null && !string.Equals(c.OriginalName, c.Name, StringComparison.Ordinal))
                {
                    RenameFieldInDb(ObjectStorage.Table, c.OriginalName, c.Name);
                    c.OriginalName = null;
                }

                if (c.Children.Count > 0)
                {
                    if (c.SubTable is null)
                    {
                        var storageLink = _repo.FindExtraReference(ObjectStorage.Table, c.Name)
                                          ?? _repo.CreateExtraReference(ObjectStorage.Table, c.Name);
                        c.SubTable = storageLink.TableName;
                        c.LinkId = storageLink.Id;
                    }

                    Materialize(c, c.SubTable);
                }

                continue;
            }

            if (c.IsNew)
            {
                CreateField(ownerTable, c.Name, c.IsNumeric, c.IsLink);
                c.IsNew = false;
            }
            else if (c.OriginalName is not null && !string.Equals(c.OriginalName, c.Name, StringComparison.Ordinal))
            {
                RenameFieldInDb(ownerTable, c.OriginalName, c.Name);
                c.OriginalName = null;
            }

            ordered.Add(c.Name);

            if (c.Children.Count > 0)
            {
                if (c.SubTable is null)
                {
                    var link = _repo.FindExtraReference(ownerTable, c.Name)
                               ?? _repo.CreateExtraReference(ownerTable, c.Name);
                    c.SubTable = link.TableName;
                    c.LinkId = link.Id;
                }

                Materialize(c, c.SubTable);
            }
        }

        _repo.SetFieldPositions(ownerTable, ordered);
    }

    /// <summary>Создать поле в таблице-владельце: строку у «Поля операции»,
    /// столбец — у справочников и доп.справочников.</summary>
    private void CreateField(string ownerTable, string name, bool numeric = false, bool link = false)
    {
        // Ссылочное поле: тип и хранение определяются репозиторием для таблицы владельца.
        if (link)
        {
            _repo.AddLinkColumn(ownerTable, name, PhaseSide);
            return;
        }

        // ЧИСЛОВОЕ ПОЛЕ (05.10.2026) – столбец DOUBLE таблицы допсправочника.
        if (numeric)
        {
            _repo.AddNumericColumn(ownerTable, name);
            return;
        }

        if (string.Equals(ownerTable, "Поля операции", StringComparison.OrdinalIgnoreCase))
        {
            _repo.InsertReturningId("Поля операции",
                new Dictionary<string, object?> { ["Название поля"] = name, ["Порядок"] = 0 });
            _repo.EnsureFieldDictionary(name); // у поля операции всегда есть словарь (пока пустой)
            DefaultsViewModel.FillServiceDefaultsForNewField(name, expense: null);   // служебные умолчания – «[Авто. …]» (21.10.2026)
        }
        else if (string.Equals(ownerTable, "Поля фазы", StringComparison.OrdinalIgnoreCase))
        {
            // Свойство фазы — строка «Поля фазы» со стороной (приход/расход). Порядок задаст
            // SetFieldPositions в конце Materialize (по позиции в дереве этой стороны).
            _repo.InsertReturningId("Поля фазы", new Dictionary<string, object?>
            {
                ["Название поля"] = name,
                ["Расходы"] = PhaseSide ?? false,
                ["Порядок"] = 0,
            });
            _repo.EnsureFieldDictionary(name); // у свойства фазы всегда есть словарь (пока пустой)
            DefaultsViewModel.FillServiceDefaultsForNewField(name, expense: PhaseSide ?? false);   // служебные умолчания (21.10.2026)
        }
        else
        {
            // Справочники объектов/субъектов и все доп.справочники — поле это столбец.
            _repo.AddTextColumn(
                new ReferenceTableOptions { TableName = ownerTable, IdColumn = "ID", UniqueColumn = name }, name);
        }
    }

    /// <summary>Переименовать поле в базе (столбец у справочников, строку у полей операции).</summary>
    private void RenameFieldInDb(string ownerTable, string oldName, string newName)
    {
        if (string.Equals(ownerTable, "Поля операции", StringComparison.OrdinalIgnoreCase))
        {
            var f = _repo.GetOperationFields(includeHidden: true)
                .FirstOrDefault(x => string.Equals(x.Name, oldName, StringComparison.OrdinalIgnoreCase));
            if (f is not null)
            {
                _repo.UpdateRow("Поля операции", f.Id,
                    new Dictionary<string, object?> { ["Название поля"] = newName });
            }
        }
        else if (string.Equals(ownerTable, "Поля фазы", StringComparison.OrdinalIgnoreCase))
        {
            var f = _repo.GetPhaseFields(PhaseSide ?? false, includeHidden: true)
                .FirstOrDefault(x => string.Equals(x.Name, oldName, StringComparison.OrdinalIgnoreCase));
            if (f is not null)
            {
                _repo.UpdateRow("Поля фазы", f.Id,
                    new Dictionary<string, object?> { ["Название поля"] = newName });
            }
        }
        else
        {
            _repo.RenameColumn(
                new ReferenceTableOptions { TableName = ownerTable, IdColumn = "ID", UniqueColumn = oldName },
                oldName, newName);
        }

        _repo.RenameHiddenField(ownerTable, oldName, newName);

        // Если у поля есть ЗАВИСИМАЯ ВЕТКА (допсправочник), её ключевой столбец назван по полю —
        // переименовываем его и запись реестра, иначе связь потеряется (а при сохранении
        // завёлся бы новый пустой допсправочник). No-op, если ветки нет. Делаем ДО того, как
        // Materialize по НОВОМУ имени будет искать существующий допсправочник.
        _repo.RenameExtraReferenceField(ownerTable, oldName, newName);

        // Словарь поля операции/фазы переименовываем вслед за полем (у объектов/субъектов
        // словарь-таблицы нет — там значения хранятся столбцом самого справочника).
        if (string.Equals(ownerTable, "Поля операции", StringComparison.OrdinalIgnoreCase)
            || string.Equals(ownerTable, "Поля фазы", StringComparison.OrdinalIgnoreCase)
            || string.Equals(ownerTable, ObjectStorage.Table, StringComparison.OrdinalIgnoreCase))
        {
            _repo.RenameFieldDictionary(oldName, newName);
        }

        // СИНОНИМЫ ПОЛЯ — ПОД НОВОЕ ИМЯ: ключ таблицы «Синонимы» — имя поля (у любого справочника).
        _repo.RenameSynonymsField(oldName, newName);
        SynonymBook.Invalidate();
        // Порядок в реестре перезапишется ниже (SetFieldPositions) по новым именам.
    }

    // ==================== Изменить / удалить / скрыть поле (пока сразу в базу) ====================
    //
    // Эти действия работают по СОХРАНЁННОЙ структуре: если есть несохранённые правки —
    // просим сперва «Сохранить». Ввод имени пока через строку-запрос; правка «в самом
    // дереве» и столбец значений — следующими шагами.

    /// <summary>Проверить, что выбрано поле (не корень) и нет несохранённых правок.</summary>
    private bool TryField(out EditNode node, out string owner)
    {
        node = _selectedEdit!;
        owner = string.Empty;

        if (Selected is null || _selectedEdit is null || _selectedEdit.IsRoot)
        {
            _dialog.ShowMessage("Выберите поле.");
            return false;
        }

        if (_selectedEdit.IsKey)
        {
            _dialog.ShowMessage("Служебное поле нельзя удалить или скрыть.");
            return false;
        }

        if (_selectedEdit.IsCurrency)
        {
            _dialog.ShowMessage("Поле «Валюта» служебное: его нельзя удалить или скрыть.");
            return false;
        }

        if ((_selectedEdit.IsPrice || _selectedEdit.IsAction || _selectedEdit.IsDealParty
            || _selectedEdit.IsObjectKind
            || _selectedEdit.IsObjectTrait))
        {
            _dialog.ShowMessage($"«{_selectedEdit.Name}» – служебное поле: его нельзя удалить или скрыть.");
            return false;
        }

        if (_selectedEdit.IsStorage)
        {
            _dialog.ShowMessage($"«{_selectedEdit.Name}» – служебное поле: его нельзя удалить или скрыть.");
            return false;
        }

        if (_selectedEdit.IsSide)
        {
            _dialog.ShowMessage("«Свои» – служебный признак справочника: его нельзя удалить или скрыть.");
            return false;
        }

        if (Dirty)
        {
            _dialog.ShowMessage("Сначала сохраните изменения структуры (кнопка «Сохранить»), затем правьте поле.");
            return false;
        }

        node = _selectedEdit;
        owner = OwnerTableOf(Selected) ?? _ownerTable;
        return true;
    }

    /// <summary>Переименовать выбранное поле — вводом прямо в строке дерева.</summary>
    [RelayCommand]
    private void EditField()
    {
        var node = _selectedEdit;
        if (node is null || node.IsRoot)
        {
            _dialog.ShowMessage("Выберите поле.");
            return;
        }

        if (node.IsKey)
        {
            _dialog.ShowMessage("Служебное поле нельзя переименовать.");
            return;
        }

        if (node.IsCurrency)
        {
            _dialog.ShowMessage("Поле «Валюта» служебное: его нельзя переименовать.");
            return;
        }

        if ((node.IsPrice || node.IsAction))
        {
            _dialog.ShowMessage($"«{node.Name}» – служебное поле: его нельзя переименовать.");
            return;
        }

        if (node.IsSide)
        {
            _dialog.ShowMessage("«Свои» – служебный признак справочника: его нельзя переименовать.");
            return;
        }

        if (node.IsDealParty)
        {
            _dialog.ShowMessage($"«{node.Name}» – служебное поле фазы: его нельзя переименовать.");
            return;
        }

        if (node.IsObjectKind)
        {
            _dialog.ShowMessage($"«{node.Name}» – служебное свойство объекта: его нельзя переименовать.");
            return;
        }

        if (node.IsObjectTrait)
        {
            _dialog.ShowMessage($"«{node.Name}» – служебное свойство объекта: его нельзя переименовать.");
            return;
        }

        // «Доходы»/«Расходы» — служебные поля фазы: на их названиях держится смысл стороны.
        // Скрыть из вида и завести под ними ветвь можно, переименовать — нет.
        if (node.IsPhaseService)
        {
            _dialog.ShowMessage($"«{node.Name}» – служебное поле фазы: его нельзя переименовать.");
            return;
        }

        if (PhaseEditingBlocked)
        {
            _dialog.ShowMessage("Правьте поля фаз на их странице.");
            return;
        }

        if (Selected is not null)
        {
            BeginInlineEdit(Selected, node, node.IsNew);
        }
    }

    /// <summary>Удалить выбранное поле (лист без подчинённого справочника).</summary>
    [RelayCommand]
    private void DeleteField()
    {
        // «Валюта» — служебное поле со связанной таблицей: удаление поля привело бы к сносу
        // её допсправочника (списка валют). Ни поле, ни его допсправочник удалять нельзя.
        if (_selectedEdit?.IsCurrency == true)
        {
            _dialog.ShowMessage("Служебный допсправочник поля «Валюта»: его нельзя удалить.");
            return;
        }

        // «Цена» — служебное поле: вместе с ним пропала бы и запись цен объектов.
        if (_selectedEdit?.IsSide == true)
        {
            _dialog.ShowMessage("«Свои» – служебный признак справочника: его нельзя удалить.");
            return;
        }

        if ((_selectedEdit?.IsPrice == true || _selectedEdit?.IsAction == true || _selectedEdit?.IsStorage == true))
        {
            _dialog.ShowMessage($"«{_selectedEdit?.Name}» – служебное поле: его нельзя удалить.");
            return;
        }

        // «Доходы»/«Расходы» — служебные поля фазы: удалять нельзя (скрыть из вида можно).
        if (_selectedEdit?.IsPhaseService == true)
        {
            _dialog.ShowMessage($"«{_selectedEdit?.Name}» – служебное поле фазы: его нельзя удалить. "
                + "Вы можете скрыть поле из вида.");
            return;
        }

        // НЕСОХРАНЁННАЯ ВЕТКА УБИРАЕТСЯ ИЗ МОДЕЛИ СРАЗУ (ошибка, найденная пользователем
        // 29.09.2026): в базе её нет, и требовать прежде «Сохранить» нельзя — запись могла на
        // ней же и упасть, и ветка оставалась неустранимой. Вложенные в неё — тоже новые.
        if (_selectedEdit is { IsNew: true, IsRoot: false, Parent: { } newParent } fresh)
        {
            if (_editingDisplay is not null)
            {
                EndInlineEdit(_editingDisplay);
            }

            newParent.Children.Remove(fresh);
            _selectedEdit = newParent;
            RecomputeDirty();
            Project();
            return;
        }

        if (!TryField(out var node, out var owner))
        {
            return;
        }

        if (PhaseEditingBlocked)
        {
            _dialog.ShowMessage("Поля фаз удаляйте на их странице.");
            return;
        }

        // ⚠️ ОТКАЗЫВАЕМ ТОЛЬКО ПРИ ВЛОЖЕННЫХ ПОЛЯХ, а не при самом наличии допсправочника
        // (замечено пользователем). Удалив зависимую ветвь, человек получал отказ словами
        // «сначала удалите вложенные поля» — а полей уже не было: оставалась пустая таблица
        // допсправочника, и отказ выходил про то, чего нет. Пустая уходит вместе с полем
        // (см. DropExtraReference ниже): осиротеть ей мы всё равно не дадим.
        if (node.Children.Count > 0)
        {
            _dialog.ShowMessage("У поля имеется подчинённый справочник: сначала необходимо удалить вложенные "
                + "поля.");
            return;
        }

        // ⚠️ В СПРАВОЧНИКЕ ОБЪЕКТОВ ПОЛЕ С ДАННЫМИ НЕ УДАЛЯЕТСЯ ВОВСЕ (в прочих справочниках
        // удаляется вместе с данными). Отсюда и два разных вопроса ниже: там, где данные
        // потерять нельзя, обещать их удаление незачем.
        var objectsCatalog = string.Equals(owner, "Справочник объектов", StringComparison.OrdinalIgnoreCase);
        if (objectsCatalog && _repo.ColumnHasValues(owner, node.Name))
        {
            _dialog.ShowMessage(
                $"Поле «{node.Name}» задействовано в «Свойствах объектов»: его нельзя "
                    + "удалить. Вы можете скрыть поле из вида.");
            return;
        }

        // РЕДАКЦИЯ ВОПРОСА — ПО СПРАВОЧНИКУ (замечено пользователем). «Со всеми его данными» —
        // правда для прочих справочников; в справочнике объектов данных у поля к этой минуте
        // заведомо нет (иначе отказ выше), и обещать их удаление — говорить неправду.
        if (!_dialog.Confirm(
                objectsCatalog
                    ? $"Удалить поле «{node.Name}»?"
                    : $"Удалить поле «{node.Name}» со всеми его данными?",
                "Удаление поля"))
        {
            return;
        }

        try
        {
            if (string.Equals(owner, "Поля операции", StringComparison.OrdinalIgnoreCase))
            {
                var f = _repo.GetOperationFields(includeHidden: true)
                    .FirstOrDefault(x => string.Equals(x.Name, node.Name, StringComparison.OrdinalIgnoreCase));
                if (f is not null)
                {
                    _repo.DeleteOperationField(f.Id);
                }
            }
            else if (string.Equals(owner, "Поля фазы", StringComparison.OrdinalIgnoreCase))
            {
                var f = _repo.GetPhaseFields(PhaseSide ?? false, includeHidden: true)
                    .FirstOrDefault(x => string.Equals(x.Name, node.Name, StringComparison.OrdinalIgnoreCase));
                if (f is not null)
                {
                    _repo.DeletePhaseField(f.Id); // каскад по «Значения фазы» — как на странице фаз
                }
            }
            else
            {
                _repo.DropColumn(
                    new ReferenceTableOptions { TableName = owner, IdColumn = "ID", UniqueColumn = node.Name },
                    node.Name);
            }

            // Словарь поля операции/фазы удаляем вместе с полем.
            if (string.Equals(owner, "Поля операции", StringComparison.OrdinalIgnoreCase)
                || string.Equals(owner, "Поля фазы", StringComparison.OrdinalIgnoreCase))
            {
                _repo.DropFieldDictionary(node.Name);
            }

            // Синонимы значений поля — вместе с полем (у любого справочника).
            _repo.DropSynonymsOfField(node.Name);
            SynonymBook.Invalidate();

            // ПУСТОЙ ДОПСПРАВОЧНИК — ВМЕСТЕ С ПОЛЕМ: без владельца он осиротел бы, и в реестре
            // осталась бы связь на поле, которого нет.
            if (node.SubTable is not null)
            {
                _repo.DropExtraReference(owner, node.Name);
            }

            _repo.SetFieldHidden(owner, node.Name, false); // убрать из реестра скрытых, если было
            _selectedEdit = node.Parent;                   // выбор — на родителя удалённого поля
            Load();
        }
        catch (Exception ex)
        {
            _dialog.ShowError($"Не удалось удалить поле. {ex.Message}");
        }
    }

    /// <summary>Скрыть/показать выбранное поле (из операций уходит, в базе остаётся).</summary>
    [RelayCommand]
    private void HideField()
    {
        if (_selectedEdit is { } selected && (IsWorkNode(selected) || IsActionPriceNode(selected)) && UserSettings.Current.ForceCostCalculation) return;
        var node = _selectedEdit;
        string owner;
        if (CanHideServiceField && node is not null)
        {
            if (Dirty) { _dialog.ShowMessage("Сначала сохраните изменения структуры (кнопка «Сохранить»), затем правьте поле."); return; }
            owner = node.IsStorage ? ObjectStorage.Table : _ownerTable;
        }
        else if (!TryField(out node, out owner))
        {
            return;
        }

        try
        {
            var nowHidden = !_repo.IsFieldHidden(owner, node.Name);
            _repo.SetFieldHidden(owner, node.Name, nowHidden);
            Project(); // без сообщения — просто обновляем значок в столбце «Вид»
        }
        catch (Exception ex)
        {
            _dialog.ShowError($"Не удалось изменить видимость. {ex.Message}");
        }
    }

    /// <summary>
    /// Какой таблице принадлежит свойство: родитель узла — либо сам справочник, либо
    /// дополнительный справочник уровнем выше.
    /// </summary>
    private string? OwnerTableOf(ObjectHistoryNode node)
    {
        var path = new List<ObjectHistoryNode>();
        if (!FindPath(Roots.FirstOrDefault(), node, path) || path.Count < 2)
        {
            return null;
        }

        var parent = path[^2];
        // «Место хранения» – столбец «Объектов», а не справочника объектов (11.10.2026).
        if (_map.TryGetValue(node, out var storageEdit) && storageEdit.IsStorage)
        {
            return ObjectStorage.Table;
        }

        return parent.NavTarget is ReferenceTableOptions options ? options.TableName : _ownerTable;
    }

    /// <summary>
    /// Ключевой столбец таблицы-владельца (имя записи), который не показываем полем.
    /// Для «Справочника объектов» — «Название», субъектов — «Имя», для допсправочника —
    /// его поле-значение (из реестра связей). У таблиц-полей (фаз/операций) ключа нет —
    /// там все строки суть поля, показываем все.
    /// </summary>
    /// <summary>Таблица-владелец — справочник субъектов (тот, что делится на своих и чужих).</summary>
    private static bool IsSubjectsTable(string ownerTable)
        => string.Equals(ownerTable, SubjectSide.Table, StringComparison.OrdinalIgnoreCase);

    private static string? KeyColumnOf(string ownerTable, List<ExtraReference> links)
    {
        if (string.Equals(ownerTable, "Справочник объектов", StringComparison.OrdinalIgnoreCase))
        {
            return "Название";
        }

        if (string.Equals(ownerTable, "Справочник субъектов", StringComparison.OrdinalIgnoreCase))
        {
            return "Имя";
        }

        // Допсправочник: его ключ — поле, по которому он заведён (совпадает с TableName в реестре).
        var link = links.FirstOrDefault(
            l => string.Equals(l.TableName, ownerTable, StringComparison.OrdinalIgnoreCase));
        return link?.Field;
    }

    /// <summary>
    /// Обязательное поле таблицы-владельца — показывается в дереве ПЕРВЫМ, только для чтения:
    /// объекты — «Название», субъекты — «Имя», операции — «Комментарий». У прочих (допсправочники,
    /// фазы) обязательного узла в дереве нет (null).
    /// </summary>
    private static string? MandatoryFieldOf(string ownerTable)
    {
        if (string.Equals(ownerTable, "Справочник объектов", StringComparison.OrdinalIgnoreCase))
        {
            return "Название";
        }

        if (string.Equals(ownerTable, "Справочник субъектов", StringComparison.OrdinalIgnoreCase))
        {
            return "Имя";
        }

        if (string.Equals(ownerTable, "Поля операции", StringComparison.OrdinalIgnoreCase))
        {
            return "Комментарий";
        }

        return null;
    }

    /// <summary>Названия свойств таблицы-владельца.</summary>
    private IEnumerable<string> PropertiesOf(string ownerTable)
    {
        try
        {
            // includeHidden: дерево — карта СТРУКТУРЫ, показываем все поля, в т.ч. скрытые
            // (скрытость влияет на операции, а не на состав таблицы).
            return ownerTable switch
            {
                // «Действие» сюда НЕ попадает: оно служебное и ставится первым узлом дерева,
                // до обязательного поля (см. BuildEdit).
                "Поля операции" => _repo.GetOperationFields(includeHidden: true)
                    .Select(f => f.Name)
                    .Where(n => !AL.Data.OperationAction.IsService(n)),
                // Сторона задана (дерево одной вкладки) — только её поля; иначе (общее дерево)
                // обе стороны вперемешку, но такое дерево не редактируется.
                // Стороны сделки («Отправители»/«Получатели») в дереве НАСТРОЙКИ ОТЧЁТА не
                // показываются: в отчёте у них свои вкладки (см. DealParty).
                "Поля фазы" when PhaseSide is not null =>
                    _repo.GetPhaseFields(PhaseSide.Value, includeHidden: true).Select(f => f.Name)
                    .Where(n => !ForReport || !DealParty.IsParty(n)),
                "Поля фазы" => _repo.GetPhaseFields(isExpense: true, includeHidden: true)
                    .Concat(_repo.GetPhaseFields(isExpense: false, includeHidden: true))
                    .Select(f => f.Name)
                    .Distinct()
                    .Where(n => !ForReport || !DealParty.IsParty(n)),
                _ => _repo.GetColumnNames(ownerTable)
                    .Where(c => !string.Equals(c, "ID", StringComparison.OrdinalIgnoreCase))
            };
        }
        catch
        {
            return Array.Empty<string>();
        }
    }

    /// <summary>
    /// Открыть КОРЕНЬ (сам справочник) встроенным окном с «Назад» — то же, что выбрать
    /// корневую ветвь и нажать переход, но без ручного выбора. Нужно для перехода из блока
    /// «Текущий субъект»: пользователь попадает в ту же таблицу и с той же кнопкой «Назад»,
    /// что и при заходе через дерево навигации.
    /// </summary>
    /// <param name="selectValue">
    /// Значение ключевого поля, на котором нужно встать (переход «посмотреть цену» из окон
    /// объектов открывает справочник сразу на нужном названии). null — как было.
    /// </param>
    public void OpenRoot(string? selectValue = null, bool edit = false)
    {
        if (Roots.Count == 0)
        {
            Load();
        }

        // Открываем таблицу справочника напрямую (окном с «Назад»). НЕ через Open(): там
        // корень теперь просто закрывает дерево (см. ниже), а здесь дерево и не показано.
        OpenOwnerModal(selectValue, edit);
    }

    /// <summary>
    /// Открыть сам справочник (корневую таблицу) встроенным окном с «Назад». Используется
    /// переходом из блока «Текущий субъект»: дерево при этом не показывается.
    /// </summary>
    private void OpenOwnerModal(string? selectValue = null, bool edit = false, string? editField = null)
    {
        var owner = _openOwner();

        // Таблицу справочника ЗАГРУЖАЕМ ЗДЕСЬ: открытая напрямую, она иначе осталась бы
        // без источника у DataGrid (даже без заголовков). Перечитываем и для свежести —
        // операции могли дописать в справочник новое название.
        if (owner is ReferenceTableViewModel ownerTable)
        {
            // Пришли «за конкретной записью» — снимаем ОТБОР прошлого захода: справочник один
            // на всю программу (и на окно выбора в «Добавить»), строка поиска в нём остаётся, а
            // под чужим отбором нужной записи в таблице просто не окажется.
            if (selectValue is not null)
            {
                ownerTable.SearchText = string.Empty;
            }

            ownerTable.Load();

            // Встаём на запись только после Load: перечитывание таблицы выбор сбрасывает.
            ownerTable.SelectByUnique(selectValue);

            // Нашли — окно откроется с фокусом на этой строке (выделение синее). Без фокуса
            // оно серое, и строка, ради которой шли, теряется среди прочих.
            ownerTable.FocusSelectedOnShow = ownerTable.SelectedRow is not null;

            // Пришли «сразу править» (Ctrl по значку цены): окно правки этой записи откроется
            // само — человеку нужна не таблица, а поле цены.
            ownerTable.EditSelectedOnShow = edit && ownerTable.SelectedRow is not null;

            // Пришли ЗА ЦЕНОЙ: в режиме формы правится текущее поле, и встать надо на неё.
            ownerTable.EditFieldOnShow = edit ? editField ?? AL.Data.PriceCatalog.Price : null;
        }
        else if (owner is PhaseFieldsViewModel phaseFields)
        {
            // Из дерева ОДНОЙ стороны таблицу свойств открываем без ярлыков — одной стороной
            // (сторона указана в заголовке). Только так понятно, в приходе ты или в расходе.
            if (PhaseSide is bool side)
            {
                phaseFields.ShowSingleSide(side);
            }
            else
            {
                phaseFields.EnsureLoaded();
            }
        }

        SetOverlay(owner, true);
        _shell.ShowModal(owner, blocksMenu: false);
        SetOverlay(owner, false);

        Load();
    }

    /// <summary>Можно ли перейти по выбранной ветви. «Комментарий» (обязательное поле операций/фаз) —
    /// свободный текст, отдельной таблицы у него нет, поэтому переход невозможен (кнопка притухает).</summary>
    public bool CanNavigateSelected =>
        Selected is not null // ничего не выбрано (корень «Свойства» общего дерева) – переходить некуда
        && !(_selectedEdit is { IsAction: true } or { IsDealParty: true }
            or { IsObjectKind: true } or { IsObjectTrait: true })
        && !(_selectedEdit is { IsKey: true } && Selected is { } s
          && string.Equals(s.Name, "Комментарий", StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// Служебное (запертое) поле под курсором — обязательное (Название/Имя/Комментарий, IsKey)
    /// либо «Валюта» (IsCurrency). На таком поле кнопки правки СТРУКТУРЫ притухают, а не выдают
    /// сообщение: переименовать/удалить/скрыть/переместить его нельзя.
    /// </summary>
    private bool SelectedFieldLocked =>
        ReadOnlyTree || _selectedEdit is { IsKey: true } or { IsCurrency: true } or { IsPrice: true } or { IsAction: true } or { IsSide: true }
            or { IsDealParty: true } or { IsObjectKind: true }
            or { IsObjectTrait: true };

    /// <summary>Переименование/удаление/скрытие доступно только у НЕслужебного и НЕкорневого поля.
    /// На корне («Свойства») переименовывать/удалять/скрывать нечего — кнопки притухают. Пока
    /// ничего не выбрано — кнопка активна, клик подскажет «Выберите поле».</summary>
    public bool CanEditSelectedField =>
        !TopOfCombined && (_selectedEdit is null || (!_selectedEdit.IsRoot && !SelectedFieldLocked));

    private static bool IsLaborNode(EditNode node)
        => node.IsObjectKind && node.Name is Labor.SpentShort or Labor.ConsumedShort;

    private static bool IsWorkNode(EditNode node) => node.IsAction && node.Name == LabourField.FieldName;

    private bool IsActionPriceNode(EditNode node)
        => !ForReport && IsObjectsSection && !IsServiceScope && node.IsPrice && node.Name == PriceCatalog.Price;

    private bool CanHideServiceField => !ReadOnlyTree && !ForReport && _selectedEdit is { } node
        && (IsLaborNode(node) || node.IsStorage || (IsWorkNode(node) && !UserSettings.Current.ForceCostCalculation)
            || (IsActionPriceNode(node) && !UserSettings.Current.ForceCostCalculation)
            || (node.IsKey && node.Name == "Комментарий"));

    public bool CanHideSelectedField => CanEditSelectedField || CanHideServiceField;

    /// <summary>Выбран корень «Свойства» общего дерева (у раздела выбора нет): все значки притушены (07.10.2026).</summary>
    private bool TopOfCombined => Combined is not null && Selected is null;

    /// <summary>
    /// Переименование и удаление — как правка, но не у служебных полей фазы «Доходы»/«Расходы»:
    /// у них замок частичный — скрыть и переместить можно, переименовать и удалить нет (см.
    /// EditNode.IsPhaseService). Кнопки притухают, а не отвечают отказом (решение пользователя).
    /// </summary>
    public bool CanRenameSelectedField => CanEditSelectedField && _selectedEdit is not { IsPhaseService: true };

    /// <summary>«Место хранения» переименовывается, но не удаляется (задание пользователя, 11.10.2026).</summary>
    public bool CanDeleteSelectedField => CanRenameSelectedField && _selectedEdit is not { IsStorage: true };

    /// <summary>Зависимую ветку нельзя завести под «Валютой» и под «Комментарием» (обязательное
    /// поле-свободный текст). На остальных узлах (в т. ч. на корне) — можно; при пустом выборе активна.</summary>
    public bool CanAddBranch =>
        !IsServiceScope && !TopOfCombined && !ReadOnlyTree
        && !(_selectedEdit is { IsCurrency: true } or { IsPrice: true } or { IsAction: true } or { IsSide: true } or { IsNumeric: true } or { IsLink: true }
            or { IsDealParty: true } or { IsObjectKind: true }
            or { IsObjectTrait: true })
        && !(_selectedEdit is { IsKey: true } && Selected is { } sc
             && string.Equals(sc.Name, "Комментарий", StringComparison.OrdinalIgnoreCase));

    /// <summary>Можно ли переместить выбранный узел на <paramref name="delta"/> (те же условия, что
    /// в <see cref="Move"/>): есть родитель (не корень), поле не служебное, не заблокировано фазами,
    /// и в нужную сторону есть сосед (нельзя выше обязательного поля). По этому притухают ▲/▼ на
    /// границах (в т. ч. «вниз» у последнего элемента и «вверх» у первого) и на корне.</summary>
    private bool CanMove(int delta)
    {
        var node = _selectedEdit;
        if (node is null || ReadOnlyTree || node.Parent is not { } parent)
        {
            return false;
        }

        if (node.IsKey || node.IsCurrency || node.IsPrice || node.IsAction || node.IsSide || node.IsDealParty
            || node.IsObjectKind || node.IsObjectTrait
            || node.IsStorage
            || node.IsPhaseService || PhaseEditingBlocked)
        {
            return false;
        }

        var siblings = parent.Children;
        var i = siblings.IndexOf(node);
        var j = i + delta;
        if (i < 0 || j < 0 || j >= siblings.Count)
        {
            return false;
        }

        // Выше обязательного поля и служебной «Цены» подниматься нельзя: их место постоянное.
        return !(delta < 0 && (siblings[j].IsKey || (siblings[j].IsPrice || siblings[j].IsAction || siblings[j].IsDealParty
                                                     || siblings[j].IsObjectKind || siblings[j].IsStorage
                                                     || siblings[j].IsObjectTrait
                                                     || siblings[j].IsPhaseService)));
    }

    public bool CanMoveUp => CanMove(-1);

    public bool CanMoveDown => CanMove(1);

    /// <summary>Перейти в таблицу выбранной ветви.</summary>
    [RelayCommand]
    private void Open()
    {
        if (_selectedEdit is { } priceNode && IsActionPriceNode(priceNode))
        {
            if (Dirty) PromptSaveIfDirty();
            if (Owner is ObjectsRefViewModel objects) objects.OpenFactors?.Invoke();
            return;
        }
        if (Selected is not { } node)
        {
            _dialog.ShowMessage("Выберите ветвь.");
            return;
        }

        if (_map.TryGetValue(node, out var stNode) && stNode is { IsStorage: true, SubTable: null })
        {
            _dialog.ShowMessage(Lang.F("Переход невозможен: у «{0}» нет отдельной таблицы. Заведите зависимую ветвь.", node.Name));
            return;
        }

        // СЛУЖЕБНЫЕ СВОЙСТВА БЕЗ СВОЕЙ ТАБЛИЦЫ — «Действие» операции и стороны сделки
        // «Отправители»/«Получатели» фазы (просьба 09.09.2026): обхождение то же, что с
        // «Комментарием». Прежде переход открывал типовое окно словаря и ЗАВОДИЛ под него
        // таблицу, которой у служебного свойства быть не должно: действия — пункты меню
        // (см. OperationAction), стороны — ключи субъектов (см. DealParty).
        if (_map.TryGetValue(node, out var svcNode)
            && (svcNode.IsAction || svcNode.IsDealParty || svcNode.IsObjectKind || svcNode.IsObjectTrait))
        {
            _dialog.ShowMessage(Lang.F("Переход невозможен: у «{0}» нет отдельной таблицы.", node.Name));
            return;
        }

        // «Комментарий» — свободный текст: перейти некуда. Сообщаем и остаёмся в дереве.
        if (_map.TryGetValue(node, out var keyComment) && keyComment.IsKey
            && string.Equals(node.Name, "Комментарий", StringComparison.OrdinalIgnoreCase))
        {
            _dialog.ShowMessage("Переход невозможен: у «Комментария» нет отдельной таблицы.");
            return;
        }

        // Незаписанная структура: раньше переход просто отклонялся с просьбой «сначала сохраните».
        // Теперь спрашиваем «Сохранить дерево?», ВЫПОЛНЯЕМ выбор пользователя и в любом случае
        // переходим в таблицу. При «Да» дерево перечитывается (Save → Load), а выбор
        // восстанавливается по пути имён — поэтому берём выбранный узел заново.
        if (Dirty)
        {
            PromptSaveIfDirty();
            if (Selected is not { } fresh)
            {
                return;
            }

            node = fresh;

            // Отказались сохранять, а выбранный узел создан в этой правке — своей таблицы у него ещё
            // нет. Переход в этом случае — не в родительскую таблицу уровнем выше (это сбивало с
            // толку), а сообщение и возврат в дерево. Ветки с уже созданной таблицей (link найдётся
            // ниже) и несохранённые вложенные поля (NavTarget=null) закрыты своими проверками.
            if (Dirty && _map.TryGetValue(node, out var editNode) && editNode.IsNew)
            {
                _dialog.ShowMessage("Пока таблица не создана, вы не можете в неё перейти.");
                return;
            }
        }

        // ВЕТВЬ ГРУППЫ — ОКНО-ВЗГЛЯД: имена субъектов группы, только для просмотра. Ни правки,
        // ни добавления в ней нет: субъектов заводят в корневой таблице, а ярлык там и решает,
        // в какую группу запись попадёт (см. SubjectSideViewModel).
        if (_map.TryGetValue(node, out var sideEdit) && sideEdit.IsSide)
        {
            if (sideEdit.SideGroup is SubjectSide.ThingsGroup or SubjectSide.KindGroup)
            {
                return;   // «Вещи» – только в отчёте, таблицы у ветви нет
            }

            OpenSubjectSide(sideEdit.SideGroup);
            return;
        }

        // Ключ (Название/Имя) — идентификатор записи ВЕРХНЕГО уровня. Двойной клик ведёт в
        // таблицу верхнего уровня (как корень), а НЕ в допсправочник, даже если у ключа заведён
        // допсправочник (напр., служебная «Валюта» — второй уровень). Только для справочников с
        // таблицей записей (объекты/субъекты); у операций/фаз таблицы записей нет.
        if (OwnerIsRecordsTable && _map.TryGetValue(node, out var keyEdit) && keyEdit.IsKey)
        {
            if (OpensAsPage)
            {
                OpenOwnerModal();
            }
            else
            {
                _shell.CloseAllModals();
            }

            return;
        }

        // Операции/фазы: у поля ВЕРХНЕГО УРОВНЯ (кроме «Комментария») двойной клик открывает его
        // СЛОВАРЬ — типовое одностолбцовое окно редактирования. У объектов/субъектов вместо этого
        // открывается таблица записей (OwnerIsRecordsTable). Вложенные поля (в допсправочнике) —
        // по-прежнему таблицей допсправочника.
        if (!OwnerIsRecordsTable && IsTopLevelField(node)
            && !string.Equals(node.Name, "Комментарий", StringComparison.OrdinalIgnoreCase))
        {
            OpenFieldDictionary(node);
            return;
        }

        // Корень ведёт в САМ справочник — это корневая таблица-страница, над которой дерево
        // и открыто (возможно, через несколько окон). Закрываем всю стопку окон разом и
        // попадаем прямо на эту страницу. Так переход виден, а «двойного оверлея» (одна и
        // та же таблица под деревом и в окне поверх) не возникает.
        if (node.NavKind == 0)
        {
            // У операций и фаз таблицы ЗАПИСЕЙ нет — корень не ведёт в таблицу (старое
            // окно-список полей не открываем). Раньше клик по корню там молча ничего не делал;
            // теперь подсказываем, что для открытия таблицы нужно выбрать ветвь.
            if (!OwnerIsRecordsTable)
            {
                _dialog.ShowMessage("Для открытия таблицы выберите или создайте ветвь.");
                return;
            }

            // Справочники с таблицей записей (объекты/субъекты): дерево-страница открывает её
            // окном; дерево-над-таблицей — закрывает стопку окон (попадаем на саму таблицу).
            if (OpensAsPage)
            {
                OpenOwnerModal();
                return;
            }

            _shell.CloseAllModals();
            return;
        }

        // ЛИСТ (поле без подчинённого справочника): «Перейти» открывает ТАБЛИЦУ, В КОТОРОЙ
        // это поле лежит (её родитель в дереве), чтобы заполнять данные. Подчинённый
        // справочник у листа НЕ создаём — это делает отдельное действие «зависимая ветка».
        if (node.NavKind == 1)
        {
            OpenLeafOwner(node);
            return;
        }

        // Связь несёт порядковый номер допсправочника (N) для заголовка. Если таблицы ещё нет
        // (ветку не сохранили), переходить некуда — запрещаем и сообщаем, а не создаём молча.
        var owner = OwnerTableOf(node) ?? _ownerTable;
        var link = _repo.FindExtraReference(owner, node.Name);
        if (link is null)
        {
            _dialog.ShowMessage("Пока таблица не создана, вы не можете в неё перейти.");
            return;
        }

        var options = new ReferenceTableOptions
        {
            TableName = link.TableName,
            IdColumn = "ID",
            UniqueColumn = link.Field
        };

        var vm = ReferenceTableViewModel.ForExtra($"{PhasePrefix}Допсправочник: {link.Field}",
            options, _repo, _dialog, _shell, 2, refNumber: link.Id);
        vm.Tree = this; // та же иерархия — иконка перехода к дереву работает и здесь
        vm.StructureViaTree = OpensAsPage; // структура — в дереве: на таблице «Поля»/«Дерево» скрыты
        vm.Load();
        _shell.ShowModal(vm, blocksMenu: false);
        Load();
    }

    /// <summary>
    /// Открыть таблицу, СОДЕРЖАЩУЮ поле-лист: её родитель в дереве. Если родитель — корень,
    /// это сам справочник; если связанное поле — его подчинённый справочник.
    /// </summary>
    private void OpenLeafOwner(ObjectHistoryNode leaf)
    {
        var path = new List<ObjectHistoryNode>();
        if (!FindPath(Roots.FirstOrDefault(), leaf, path) || path.Count < 2)
        {
            return;
        }

        var parent = path[^2];

        // Поле лежит прямо в корневом справочнике — открываем его таблицу ЗАПИСЕЙ
        // (объекты/субъекты). У операций и фаз таблицы записей нет: заполнять поле-лист негде
        // (значения вводятся в операциях), поэтому старое окно-список полей НЕ открываем.
        if (parent.NavKind == 0)
        {
            if (OwnerIsRecordsTable)
            {
                OpenOwnerModal();
            }

            return;
        }

        // Поле лежит в подчинённом справочнике (родитель — связанное поле). Если у родителя ещё
        // нет таблицы (ветка не сохранена, NavTarget=null) — переходить некуда: запрещаем и говорим.
        if (parent.NavTarget is not ReferenceTableOptions options)
        {
            _dialog.ShowMessage("Пока таблица не создана, вы не можете в неё перейти.");
            return;
        }

        // ЗАГОЛОВОК — ПО ОТКРЫТОМУ ПОЛЮ, а не по ключу таблицы. Ключ допсправочника — поле
        // ВЛАДЕЛЬЦА («Название»), и окно называлось «Допсправочник: Название», хотя открывали
        // его щелчком по «Валюте». Пользователь называет допсправочник по его полю, и то же
        // имя стоит во всех остальных местах, где допсправочник открывается.
        var refNumber = int.TryParse(parent.NavNumber, out var n) ? n : 0;
        var vm = ReferenceTableViewModel.ForExtra(
            $"{PhasePrefix}Допсправочник: {leaf.Name}",
            options, _repo, _dialog, _shell, 2, refNumber: refNumber);
        vm.Tree = this;
        vm.StructureViaTree = OpensAsPage; // структура — в дереве: на таблице «Поля»/«Дерево» скрыты
        vm.Load();
        _shell.ShowModal(vm, blocksMenu: false);
        Load();
    }

    /// <summary>«Назад»: закрыть окно дерева и вернуться в справочник, откуда его открыли.
    /// Как и при уходе по меню — сперва спросить о сохранении несохранённых правок структуры.</summary>
    [RelayCommand]
    private void Back()
    {
        PromptSaveIfDirty();
        _shell.CloseModal(true);
    }
}

/// <summary>
/// ВЕТВЬ, ЗАДАННАЯ НАМЕРТВО (вкладка «Путь» «Трассировки», 13.10.2026): название, словарь (null – словаря нет, притушен) и зависимые
/// ветви. У ветви с зависимыми в словаре – все значения зависимых (решение пользователя).
/// </summary>
public sealed record FixedBranch(string Name, IReadOnlyList<string>? Values, IReadOnlyList<FixedBranch>? Children = null)
{
    /// <summary>Словарь ветви: свой либо, у ветви с зависимыми, все значения зависимых (без повторов, по алфавиту).</summary>
    public IReadOnlyList<string>? AllValues => Children is { Count: > 0 } children
        ? children.SelectMany(c => c.AllValues ?? Array.Empty<string>()).Distinct(StringComparer.CurrentCultureIgnoreCase)
            .OrderBy(v => v, StringComparer.CurrentCultureIgnoreCase).ToList()
        : Values;
}
