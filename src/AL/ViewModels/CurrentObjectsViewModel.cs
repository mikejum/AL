using System;
using System.Collections.Generic;
using System.Data;
using System.Globalization;
using System.Linq;
using AL.Data;
using AL.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace AL.ViewModels;

/// <summary>
/// Отчёт «Текущие объекты»: «Объекты» ⋈ «Справочник объектов».
/// Показывает Название + доп. поля справочника + Количество/Масса/Сумма.
/// Отбор: Субъект = текущий и состояние **на момент фильтра** — объект создан не позже
/// момента и не выбыл до него (дата выбытия пуста или позже момента).
/// Экраны без фильтра по дате берут только объекты в наличии.
/// </summary>
public partial class CurrentObjectsViewModel : ReportViewModelBase
{
    private const string TblObjects = "Объекты";
    private const string CatalogObjects = "Справочник объектов";
    private const string CatalogSubjects = "Справочник субъектов";

    private readonly IShellHost? _jumpShell;

    /// <summary>
    /// <paramref name="shell"/> нужна только для быстрых переходов: без неё меню
    /// перехода не показывается. Экраны операций передают свою оболочку сами.
    /// </summary>
    public CurrentObjectsViewModel(IReferenceRepository repo, IAppState appState, IDialogService dialog,
        IShellHost? shell = null)
        : base(repo, appState, dialog)
    {
        _jumpShell = shell;
    }

    public override string Title => "Текущие объекты";

    /// <summary>Помощь: сам экран «Текущие объекты» → своя глава; подклассы — это первые окна
    /// операций/отчётов (выбор объектов), у них общая глава «Окно выбора в Операциях».</summary>
    public override string HelpTopic => GetType() == typeof(CurrentObjectsViewModel)
        ? "Текущие объекты"
        : "Окно выбора в Операциях";

    /// <summary>Показывать ли фильтр по дате-времени (в «Актуализации»/«Детализации» — скрыт).</summary>
    public virtual bool ShowDateFilter => true;

    /// <summary>Показывать ли строку поиска (в «Детализации» — скрыта, там поиск на уровне ярлыка).</summary>
    public virtual bool ShowSearch => true;

    /// <summary>Показывать верхнюю панель, если есть хотя бы фильтр по дате или поиск.</summary>
    public virtual bool ShowTopPanel => ShowDateFilter || ShowSearch;

    private bool _suppressReload;

    /// <summary>
    /// Не перечитывать таблицу на смену фильтров. Нужно наследникам, которые выставляют
    /// фильтры в КОНСТРУКТОРЕ: окна — часть дерева меню и создаются при запуске программы,
    /// а каждое присвоение фильтра иначе идёт в базу (и на недоступной базе покажет ошибку
    /// ещё до появления главного окна). Данные всё равно читает <see cref="Activate"/>.
    /// </summary>
    protected bool SuppressReload
    {
        get => _suppressReload;
        set => _suppressReload = value;
    }

    /// <summary>Пользователь вручную менял фильтр (тогда он запоминается в пределах сеанса).</summary>
    private bool _filterUserChanged;

    /// <summary>Дата фильтра.</summary>
    [ObservableProperty]
    private DateTime? _filterDate = AppClock.Now;

    /// <summary>Время фильтра «ЧЧ:ММ».</summary>
    [ObservableProperty]
    private string _filterTime = AppClock.Now.ToString("HH:mm");

    partial void OnFilterDateChanged(DateTime? value)
    {
        OnPropertyChanged(nameof(DateFilterChanged));
        if (!_suppressReload)
        {
            _filterUserChanged = true;
            Load();
        }
    }

    /// <summary>
    /// МОМЕНТ ОТБОРА СДВИНУТ ПРОТИВ УМОЛЧАНИЯ. По этому признаку поле берётся в жёлтую рамку —
    /// ту же, что у значковых отборов с заданным критерием (решение пользователя): список
    /// показан НЕ НА ТЕКУЩИЙ момент, и об этом надо помнить, разглядывая его. Прежде сдвиг
    /// даты не отмечался ничем, и неполный список выглядел как полный.
    ///
    /// Умолчание у окон разное («Все объекты» берут весь диапазон), поэтому сверяемся не с
    /// «сейчас», а с тем же DefaultFilterMoment, к которому сбрасывает и кнопка.
    /// </summary>
    public bool DateFilterChanged
    {
        get
        {
            var moment = DefaultFilterMoment;
            return FilterDate?.Date != moment.Date
                   || !string.Equals((FilterTime ?? string.Empty).Trim(),
                       moment.ToString("HH:mm"), StringComparison.Ordinal);
        }
    }

    /// <summary>
    /// ВЕРНУТЬ МОМЕНТ ОТБОРА К УМОЛЧАНИЮ (у обычных окон — «сейчас»). Отдельной кнопкой:
    /// общий сброс отборов снимает и значковые, а вернуть один только момент бывает нужно чаще.
    /// </summary>
    [RelayCommand]
    private void ResetDateToDefault()
    {
        _suppressReload = true;
        ResetDateFilter();
        _suppressReload = false;
        Load();
    }

    partial void OnFilterTimeChanged(string value)
    {
        OnPropertyChanged(nameof(DateFilterChanged));
        if (!_suppressReload)
        {
            _filterUserChanged = true;
            Load();
        }
    }

    /// <summary>
    /// Момент фильтра по умолчанию при открытии – «СЕЙЧАС», в том числе в первых окнах операций
    /// и отчётов (решение пользователя, 22.09.2026). 3000 год – только там, где без плановых
    /// объектов окно теряет смысл: «Актуализировать», «Плановые объекты», «Все объекты» и
    /// «Изменить» (свои переопределения). Прежде 3000 год стоял у всех наследников.
    /// </summary>
    protected virtual DateTime DefaultFilterMoment => AppClock.Now;

    /// <summary>
    /// Учитывать ли фильтр по дате-времени в запросе. В «Операции → Актуализировать»
    /// отключается — показываются все будущие объекты без выборки по времени.
    /// </summary>
    protected virtual bool FilterByDate => true;

    /// <summary>
    /// Перечитать список после выполненной операции.
    ///
    /// Момент отбора сдвигается к «сейчас» только тогда, когда пользователь его не
    /// задавал: операция пишет объекты «на сейчас», и при фильтре по умолчанию (взятом
    /// при открытии экрана) они иначе не появились бы. Заданный вручную фильтр не
    /// трогаем — его могли увести в прошлое намеренно, например чтобы добраться до
    /// выбывших плановых объектов.
    /// </summary>
    public void RefreshAfterOperation()
    {
        if (_filterUserChanged && RememberFilter)
        {
            Load();
        }
        else
        {
            ResetToNow();
        }

        // Появился новый ДЕНЕЖНЫЙ объект без валюты — напомнить о ней. Здесь, а не в каждом окне
        // операции: денежный объект создаёт не одна операция, и раскладывать одно и то же
        // напоминание по дюжине окон значило бы забыть его в тринадцатой (см. MoneyObjectNotice).
        //
        // ВАЛЮТУ ЗАДАЛИ — СПИСОК ПЕРЕЧИТЫВАЕМ. Объект только что стал денежным, а тип строки
        // (значок и отбор «денежный»/«кроме денег») считается по набору валютных названий.
        // Сам набор обновится при чтении (он привязан к поколению валют), нам остаётся
        // перестроить список — иначе на экране остался бы прежний тип.
        if (MoneyObjectNotice.Check())
        {
            Load();
        }
    }

    /// <summary>Установить фильтр по умолчанию и построить отчёт (при открытии).</summary>
    public void ResetToNow()
    {
        _suppressReload = true;
        var moment = DefaultFilterMoment;
        FilterDate = moment.Date;
        FilterTime = moment.ToString("HH:mm");
        // Обязательные отборы операции всегда выставлены (свободные — не трогаем).
        ApplyLockedFilters();
        _suppressReload = false;
        Load();
    }

    /// <summary>
    /// Запоминать ли выбранную пользователем дату-время фильтра между заходами.
    ///
    /// В ОТЧЁТАХ — да: пользователь настроил окно и возвращается к нему. В ЭКРАНАХ
    /// ОПЕРАЦИЙ — нет: там фильтр всегда идёт от текущего времени, иначе только что
    /// добавленный объект не попадает в прежнее окно (минута успела смениться) и
    /// выглядит пропавшим.
    /// </summary>
    protected virtual bool RememberFilter => true;

    /// <summary>
    /// Открытие отчёта. При первом входе в сеансе — восстановить режим просмотра и
    /// выставить фильтр по умолчанию; при повторных — перечитать данные, сохранив
    /// выбранную пользователем дату-время фильтра (см. <see cref="RememberFilter"/>).
    /// </summary>
    public virtual void Activate()
    {
        if (FirstActivation())
        {
            RestoreFormMode();
            ResetToNow();
        }
        else if (_filterUserChanged && RememberFilter)
        {
            Load(); // пользователь задал свой фильтр — сохраняем его в пределах сеанса
        }
        else
        {
            // Фильтр по умолчанию отслеживает «сейчас», чтобы показывать вновь добавленные
            // данные (иначе объект с более поздним временем не попадал бы в прежнее окно).
            ResetToNow();
        }

    }

    // ==================== ПОСМОТРЕТЬ РЕЗЕРВ ====================
    //
    // Резерв — это ПАРА объектов: отложенная вещь и её основание, отрицательный плановый объект
    // (см. ObjectReserve). Кнопка ведёт от одной половины к другой. Половины живут в разных
    // окнах, поэтому порядок поиска задан пользователем (12.09.2026, п. 15 ТЗ): сперва своё
    // окно, затем противоположное («Текущие объекты» ↔ «Плановые объекты»), затем «Все объекты».

    /// <summary>Ключ второй половины резерва у выбранной строки (0 — свободна либо не выбрана).</summary>
    public int SelectedReserveKey
        => SelectedRow is { } r && r.Row.Table.Columns.Contains(AL.Data.ObjectReserve.RowKeyColumn)
            ? AL.Data.ObjectReserve.KeyOf(r[AL.Data.ObjectReserve.RowKeyColumn])
            : 0;

    /// <summary>Выбран ли зарезервированный объект: у свободного переходить некуда.</summary>
    public bool SelectedIsReserved => ReserveEnabled && SelectedReserveKey != 0;

    /// <summary>
    /// ВКЛЮЧЕНО ЛИ РЕЗЕРВИРОВАНИЕ (параметр системы, решение пользователя, 17.09.2026). Выключено —
    /// поле «Рз» скрыто везде: ни столбца, ни строки формы, ни отбора, ни перехода к резерву, ни
    /// вопроса о зарезервированном. Читается при каждом обращении — окна настраиваются при открытии.
    /// </summary>
    public static bool ReserveEnabled => UserSettings.Current.ReserveEnabled;

    /// <summary>Объект, который надо выделить при показе окна (0 — нечего).</summary>
    private int _pendingFocusId;

    /// <summary>
    /// ПОПРОСИТЬ ВЫДЕЛИТЬ ОБЪЕКТ. Просьба держится признаком, а не одним действием: окно могло
    /// быть ещё не открыто, а его <see cref="Activate"/> перечитывает список и снимает выделение
    /// (тот же приём, что у PendingChosen). Возвращает true, если объект уже найден и выделен.
    /// </summary>
    public bool RequestFocus(int objectId)
    {
        _pendingFocusId = objectId;

        // ПРОСЬБА ЖИВЁТ, ПОКА СТРОКА НЕ ПОКАЗАНА (замечено пользователем дважды). Окно, куда
        // мы перешли, ещё не построено; открываясь, оно перечитает список — и всякое чтение
        // снимает выделение. Поэтому выделяем не здесь, а В КОНЦЕ КАЖДОЙ ЗАГРУЗКИ (AfterLoad),
        // а гасит просьбу сама таблица, когда строка до неё дошла (FocusDelivered).
        Load();

        var found = SelectedRow is not null && RowIdOf(SelectedRow) == objectId;
        if (!found)
        {
            // В ЭТОМ окне объекта нет — просьбу не держим: иначе она сработала бы потом, при
            // случайном заходе сюда, и выделила бы что-то «из прошлого».
            _pendingFocusId = 0;
            return false;
        }

        // ЭКРАН МОЖЕТ БЫТЬ УЖЕ НА МЕСТЕ — тогда таблица не перестраивается, и сама она о
        // переходе не узнает: выделение остаётся БЕЗ ФОКУСА, то есть серым (замечено
        // пользователем). Говорим ей прямо — она поставит фокус на строку.
        FocusRequested?.Invoke();
        return true;
    }

    /// <summary>Просьба открытому экрану: выделить строку перехода и поставить на неё фокус.</summary>
    public event System.Action? FocusRequested;

    /// <summary>Выделить строку перехода, если она есть в списке (после каждой загрузки).</summary>
    protected override void AfterLoad()
    {
        if (_pendingFocusId == 0)
        {
            return;
        }

        if (RowOf(_pendingFocusId) is { } row)
        {
            SelectedRow = row;
        }
    }

    /// <summary>
    /// ТАБЛИЦА ПОКАЗАЛА СТРОКУ — просьбу о переходе гасим. Раньше гасить нельзя: до того, как
    /// окно построится, список успевает перечитаться не раз, и выделение каждый раз слетает.
    /// </summary>
    /// <summary>
    /// ПОВТОРИТЬ ВЫДЕЛЕНИЕ строки перехода. Зовётся окном ПОСЛЕ того, как таблица перестроилась:
    /// сетка, получив новый источник, сбрасывает выделение и, по двусторонней привязке, стирает
    /// его и в модели — поэтому одного выделения при загрузке мало (замечено пользователем:
    /// «из окна в окно переходит, а строку не выделяет»).
    /// </summary>
    public bool TryFocusPending()
    {
        if (_pendingFocusId == 0 || RowOf(_pendingFocusId) is not { } row)
        {
            return false;
        }

        SelectedRow = row;
        return true;
    }

    /// <summary>Окно показало строку и поставило на неё фокус — просьба своё отслужила.</summary>
    public void FocusShown() => _pendingFocusId = 0;

    /// <summary>Ключ строки списка (0 — столбца нет).</summary>
    private static int RowIdOf(System.Data.DataRowView row)
        => row.Row.Table.Columns.Contains("ID") && row["ID"] is not (null or DBNull)
            ? System.Convert.ToInt32(row["ID"])
            : 0;


    /// <summary>Строка показанного списка с этим ключом (null — такой нет либо её скрыл отбор).</summary>
    private System.Data.DataRowView? RowOf(int objectId)
    {
        if (View is null)
        {
            return null;
        }

        foreach (System.Data.DataRowView r in View)
        {
            if (r.Row.Table.Columns.Contains("ID") && r["ID"] is not (null or DBNull)
                && System.Convert.ToInt32(r["ID"]) == objectId)
            {
                return r;
            }
        }

        return null;
    }

    /// <summary>Окно объектов ровно этого вида (наследники не годятся: их окна свои).</summary>
    private static CurrentObjectsViewModel? PageOfKind(MainViewModel main, System.Type kind)
        => main.Nodes.SelectMany(n => n.Children).Concat(main.Nodes)
            .OfType<CurrentObjectsViewModel>()
            .FirstOrDefault(p => p.GetType() == kind);

    /// <summary>
    /// ПЕРЕЙТИ К ВТОРОЙ ПОЛОВИНЕ РЕЗЕРВА (решение пользователя, 12.09.2026, п. 15 ТЗ): от
    /// отложенной вещи — к плановому объекту, от планового — к вещи.
    /// </summary>
    public void OpenReserve()
    {
        var key = SelectedReserveKey;
        if (key == 0)
        {
            Dialog.ShowMessage("Выбранный объект свободен: второй половины у него нет.");
            return;
        }

        // 1) СВОЁ ОКНО: половина могла оказаться в том же списке.
        if (RequestFocus(key))
        {
            return;
        }

        var main = System.Windows.Application.Current?.MainWindow?.DataContext as MainViewModel;
        if (main is null)
        {
            Dialog.ShowMessage("Окно объектов не найдено.");
            return;
        }

        // 2) ПРОТИВОПОЛОЖНОЕ ОКНО — только из «Текущих» и «Плановых»: у прочих окон пары нет.
        var order = new System.Collections.Generic.List<CurrentObjectsViewModel?>();
        if (GetType() == typeof(CurrentObjectsViewModel))
        {
            order.Add(PageOfKind(main, typeof(FutureObjectsViewModel)));
        }
        else if (GetType() == typeof(FutureObjectsViewModel))
        {
            order.Add(PageOfKind(main, typeof(CurrentObjectsViewModel)));
        }

        // 3) «ВСЕ ОБЪЕКТЫ» — последняя остановка: там видно и выбывшее.
        order.Add(PageOfKind(main, typeof(AllObjectsViewModel)));

        foreach (var page in order)
        {
            if (page is null || ReferenceEquals(page, this))
            {
                continue;
            }

            main.Navigate(page);
            if (page.RequestFocus(key))
            {
                return;
            }
        }

        // Ссылка может указывать на объект, которого больше нет (его удалили ещё до того, как
        // Система научилась снимать резерв у пары). Сообщение короткое — по просьбе пользователя.
        Dialog.ShowMessage("Ссылка не найдена.");
    }

    /// <summary>
    /// Пункт отбора по значку: пусто, «да» или «нет». Признаки нужны разметке, чтобы
    /// нарисовать тот же значок, что в столбце.
    /// </summary>
    public sealed record IconChoice(bool? Value, string Text, int Kind)
    {
        public bool HasIcon => Value is not null;

        public bool IsComposite => Kind == 0 && Value is not null;

        public bool IsPlannedNo => Kind == 2 && Value == false;

        public bool IsCompositeYes => Kind == 0 && Value == true;

        public bool IsComplexYes => Kind == 1 && Value == true;

        public bool IsComplexNo => Kind == 1 && Value == false;

        public bool IsPlannedYes => Kind == 2 && Value == true;

        /// <summary>Пункт отбора «Рз» (решение пользователя, 12.09.2026): зарезервирован.</summary>
        public bool IsReserveYes => Kind == 3 && Value == true;

        /// <summary>Пункт отбора «Рз»: свободен.</summary>
        public bool IsReserveNo => Kind == 3 && Value == false;
    }

    /// <summary>Пункты отбора: пусто (не отбирать), «да», «нет».</summary>
    /// <summary>
    /// Пункты отбора: «Все» словом, остальные — ОДНИМ ЗНАЧКОМ. Подписи «да»/«нет» лишние:
    /// значок сам говорит, что отбирается, а название поля вынесено в пояснение слева.
    /// </summary>
    private static IReadOnlyList<IconChoice> Choices(int kind) => new List<IconChoice>
    {
        // ПОРЯДОК — ОТ ПРОСТОГО К СЛОЖНОМУ (правило пользователя): элементарный → составной,
        // простой → сложный. Прежде «да» шло впереди «нет», и список читался наоборот.
        //
        // ПОДПИСИ видны ТОЛЬКО В РАСКРЫТОМ СПИСКЕ: в самом фильтре (выбранное значение)
        // остаётся один значок — иначе узкая плашка отбора не вместила бы слово.
        new(null, "Все", kind),
        new(false, kind == 0 ? "Элементарный" : "Простой", kind),
        new(true, kind == 0 ? "Составной" : "Сложный", kind)
    };

    public IReadOnlyList<IconChoice> CompositeChoices { get; } = Choices(0);

    public IReadOnlyList<IconChoice> ComplexChoices { get; } = Choices(1);

    /// <summary>
    /// Пункты отбора «Рз» (решение пользователя, 12.09.2026): Все, Свободно, Зарезервировано.
    /// Значок тот же, что в столбце, — звёздочка: пустая у свободного, закрашенная у резерва.
    /// </summary>
    public IReadOnlyList<IconChoice> ReserveChoices { get; } = new List<IconChoice>
    {
        new(null, "Все", 3),
        new(false, "Свободно", 3),
        new(true, "Зарезервировано", 3)
    };

    // ==================== Отбор «Пл»: ПЯТЬ СОСТОЯНИЙ ====================
    //
    // Прежде отбор был трёхзначным (пусто / плановые / фактические). С разделением плановых
    // на обязательства и не обязательства трёх значений мало: нужно уметь отобрать и «всё
    // плановое», и «всё, что не обязательство».

    /// <summary>Отбор «Пл»: только ФАКТИЧЕСКИЕ объекты (значок фактического).</summary>
    public const int PlannedActual = 0;

    /// <summary>Отбор «Пл»: ВСЕ ПЛАНОВЫЕ — и обязательства, и нет (окружность с вопросом:
    /// общий знак планирования).</summary>
    public const int PlannedAny = 1;

    /// <summary>Отбор «Пл»: только ОБЯЗАТЕЛЬСТВА (закрашенный круг с вопросом).</summary>
    public const int PlannedObligation = 2;

    /// <summary>Отбор «Пл»: НЕ ОБЯЗАТЕЛЬСТВА — фактические плюс плановые без контрагента
    /// (перечёркнутый значок обязательства).</summary>
    public const int PlannedNotObligation = 3;

    /// <summary>
    /// Отбор «Пл»: ПРОСРОЧЕННЫЕ — плановые объекты, чей срок уже прошёл (значок просроченного,
    /// решение пользователя, 16.09.2026). Просрочка — свойство не записи, а СЕГОДНЯШНЕГО дня,
    /// поэтому отбирается она по тому же служебному столбцу «ПлановыйСтатус», по которому
    /// рисуется значок (см. AddFutureStatus), а не условием запроса.
    /// </summary>
    public const int PlannedOverdue = 4;

    /// <summary>
    /// Отбор «Пл»: НЕ ПРОСРОЧЕННЫЕ — ВСЁ, КРОМЕ просроченных (значок просроченного,
    /// перечёркнутый, по образцу «Не обязательства»): фактические и плановые, чей срок ещё не
    /// прошёл.
    /// </summary>
    public const int PlannedNotOverdue = 5;

    /// <summary>Пункт отбора «Пл»: пусто (не отбирать) либо один из кодов выше.</summary>
    public sealed record PlannedChoice(int? Value, string Text = "");

    /// <summary>Пункты отбора «Пл» — по образцу отбора «Тип»: пусто и четыре значка.
    /// Порядок задан пользователем: все → фактические → плановые → обязательства →
    /// не обязательства.</summary>
    public IReadOnlyList<PlannedChoice> PlannedChoices { get; } = new List<PlannedChoice>
    {
        new(null, "Все"),                              // пусто = не отбирать
        new(PlannedActual, "Фактический"),
        new(PlannedAny, "Плановый"),
        new(PlannedObligation, "Обязательство"),
        new(PlannedNotObligation, "Не обязательство"),
        new(PlannedOverdue, "Просроченное"),
        new(PlannedNotOverdue, "Не просроченное")
    };

    /// <summary>
    /// Пункт отбора по ТИПУ объекта: пусто (не отбирать) либо код типа
    /// (0 — штучный, 1 — весовой, 2 — денежный). Значение int? нужно разметке,
    /// чтобы нарисовать тот же значок, что в столбце «Тип».
    /// </summary>
    public sealed record ObjectTypeChoice(int? Value, string Text = "");

    /// <summary>Код отбора «кроме денег» (не денежный: штучный ИЛИ весовой). Отдельное
    /// значение сверх 0/1/2 — операции, которым деньги запрещены, выставляют его
    /// заблокированным критерием (перечёркнутая монета), как прочие обязательные отборы.</summary>
    public const int ObjectTypeExceptMoney = 3;

    /// <summary>Пункты отбора по типу: пусто (не отбирать), штучный, весовой, денежный, кроме денег.</summary>
    public IReadOnlyList<ObjectTypeChoice> ObjectTypeChoices { get; } = new List<ObjectTypeChoice>
    {
        new(null, "Все"),                          // пусто = не отбирать
        new(0, "Штучный"),
        new(1, "Весовой"),
        new(2, "Денежный"),
        new(ObjectTypeExceptMoney, "Кроме денежных")
    };

    // ==================== Отбор по значкам ====================
    //
    // Пусто — не отбирать (столбец показывает всё), «да»/«нет» — только такие объекты.
    // Пустое значение обязательно: иначе, отобрав однажды, пользователь не вернёт список
    // в прежний вид.

    [ObservableProperty]
    private bool? _filterComposite;

    [ObservableProperty]
    private bool? _filterComplex;

    [ObservableProperty]
    private int? _filterPlanned;

    /// <summary>Отбор «Рз»: null — все, false — свободные, true — зарезервированные.</summary>
    [ObservableProperty]
    private bool? _filterReserve;

    partial void OnFilterCompositeChanged(bool? value)
    {
        if (!_suppressReload)
        {
            Load();
        }
    }

    partial void OnFilterComplexChanged(bool? value)
    {
        if (!_suppressReload)
        {
            Load();
        }
    }

    partial void OnFilterReserveChanged(bool? value)
    {
        if (!_suppressReload)
        {
            Load();
        }
    }

    partial void OnFilterPlannedChanged(int? value)
    {
        if (!_suppressReload)
        {
            Load();
        }
    }

    /// <summary>
    /// ⚠️ В «ТЕКУЩИХ ОБЪЕКТАХ» ОТБОР СВОБОДЕН (решение пользователя). Отдельного окна
    /// «Объекты в ожидании» больше нет: зарезервированная вещь никуда не делась — она стои́т на
    /// месте, просто распорядиться ею нельзя, — и смотреть её надо там же, где все прочие. Кому
    /// нужны только рабочие, ставит отбор.
    ///
    /// Прочие окна (операции, обмен) состояние по-прежнему навязывают: там ожидающему объекту
    /// не место. Отличаем по ТИПУ — тем же приёмом, каким отличается простой список в
    /// AcceptsDrop: «Текущие объекты» — это сам базовый класс, без наследника.
    /// </summary>
    // ==================== Отбор по типу объекта ====================
    //
    // Пусто (null) — не отбирать; 0 — штучный, 1 — весовой, 2 — денежный. Тип не хранится
    // в БД, а выводится из числовых полей (см. IconFilter/AddObjectTypeStatus), поэтому
    // условие отбора повторяет то же правило.

    [ObservableProperty]
    private int? _filterObjectType;

    partial void OnFilterObjectTypeChanged(int? value)
    {
        if (!_suppressReload)
        {
            Load();
        }
    }

    // ==================== Отбор по количеству ====================
    //
    // Пусто (null) — не отбирать; «=1» — ровно одна штука (или без количества);
    // «>1» — больше одной. Тем же критерием операции задают свой обязательный отбор
    // (например, «Разрезать» — «=1», «Разделить» — «>1»), только у них он заблокирован.

    /// <summary>Пункт отбора по количеству: значение для SQL и подпись для списка.</summary>
    public sealed record QuantityChoice(string? Value, string Text);

    public IReadOnlyList<QuantityChoice> QuantityChoices { get; } = new List<QuantityChoice>
    {
        new(null, string.Empty),   // пусто = не отбирать (по образцу значковых фильтров)
        // «< 0» — ОТРИЦАТЕЛЬНОЕ КОЛИЧЕСТВО (просьба пользователя): такое бывает у
        // обязательств (плановое выбытие записывается со знаком минус), и найти их иначе
        // было нечем: «≤ 1» показывает их вперемешку со штучными.
        new("<0", "< 0"),
        // «≥ 0» и «> 0» — ПОЛОЖИТЕЛЬНАЯ СТОРОНА (решение пользователя, 16.09.2026). «≥ 0» берёт и
        // объекты без количества (весовые, денежные: у них оно 0 или пусто), «> 0» — только
        // настоящие штуки. Тем же «≥ 0» операции, которым отрицательный объект не годится,
        // навязывают свой отбор — вместо невидимого условия.
        new(">=0", "≥ 0"),
        new(">0", "> 0"),
        // «= 1» — РОВНО ОДНА ШТУКА (просьба 10.09.2026), в отличие от «≤ 1»: та берёт и
        // объекты без количества (весовые и денежные), а здесь их нет.
        new("=1", "= 1"),
        // «0 ≤ К ≤ 1» — одна штука либо объект без количества, но НЕ отрицательный (решение
        // пользователя, 16.09.2026): его навязывают «Разрезать», «Расплавить» и «Разобрать»,
        // которым прежнее «≤ 1» приводило в список и плановые выбытия со знаком минус.
        new("0..1", "0…1"),
        new("<=1", "≤ 1"),         // «≤ 1»: ровно одна штука ЛИБО без количества (0 ≡ 1)
        new(">1", "> 1")
    };

    [ObservableProperty]
    private string? _filterQuantity;

    partial void OnFilterQuantityChanged(string? value)
    {
        if (!_suppressReload)
        {
            Load();
        }
    }

    /// <summary>SQL-условие отбора по количеству (пусто — не отбирать).</summary>
    protected virtual string QuantityFilterWhere() => FilterQuantity switch
    {
        // «≤ 1»: количество ≤ 1 или не задано (0 приравнивается к 1). Так «Разрезать»/«Расплавить»
        // принимают и весовые/денежные объекты (у них количество 0), и штучные в количестве 1.
        // «< 0»: ТОЛЬКО ОТРИЦАТЕЛЬНОЕ — пустое количество (NULL) сюда не идёт: «не задано» и
        // «меньше нуля» — разные вещи.
        "<0" => " AND o.[Количество] < 0",
        // «≥ 0»: не отрицательное. Пустое количество — тоже «не отрицательное»: так в списке
        // остаются весовые и денежные объекты (у них количество 0 или пусто).
        ">=0" => " AND (o.[Количество] >= 0 OR o.[Количество] IS NULL)",
        // «> 0»: настоящие штуки. Пустое количество сюда не идёт — там штук нет вовсе.
        ">0" => " AND o.[Количество] > 0",
        // «= 1» — ровно одна штука: пустое количество (весовые, денежные) сюда не идёт.
        "=1" => " AND o.[Количество] = 1",
        // «0 ≤ К ≤ 1» — «≤ 1» без отрицательных: одна штука либо объект без количества.
        "0..1" => " AND ((o.[Количество] >= 0 AND o.[Количество] <= 1) OR o.[Количество] IS NULL)",
        "<=1" => " AND (o.[Количество] <= 1 OR o.[Количество] IS NULL)",
        ">1" => " AND o.[Количество] > 1",
        _ => string.Empty
    };

    /// <summary>SQL-условие «строка — денежный объект» (номинал > 0, без количества и массы).</summary>
    // НОМИНАЛ СВЕРЯЕМ С НУЛЁМ НА НЕРАВЕНСТВО: у обязательства (планового выбытия) он
    // отрицательный, а объект от этого денежным быть не перестаёт. С «> 0» отбор SQL
    // и проверки в коде (IsMoneyRow, IsMoneyInfo) расходились на отрицательных деньгах.
    protected const string MoneyRowSql =
        "(o.[Сумма] <> 0 AND (o.[Количество] IS NULL OR o.[Количество] = 0) " +
        "AND (o.[Масса] IS NULL OR o.[Масса] = 0))";

    // ==================== Обязательные (заблокированные) отборы операции ====================
    //
    // Раньше отбор операции («только составные», «только плановые», «количество = 1» …)
    // задавался невидимым условием SQL (FutureFilter), и пользователь не понимал, почему в
    // разных окнах разный набор объектов. Теперь операция ВЫСТАВЛЯЕТ соответствующий фильтр
    // на панели (с жёлтым ободком) и БЛОКИРУЕТ его — сразу видно, по какому признаку отобран
    // список. Значение null означает «операция этот отбор не навязывает» (фильтр свободен).

    /// <summary>Обязательный отбор «Составной» (null — свободный).</summary>
    protected virtual bool? LockedComposite => null;

    /// <summary>Обязательный отбор «Сложный» (null — свободный).</summary>
    protected virtual bool? LockedComplex => null;

    /// <summary>Обязательный отбор «Пл» (null — свободный). Значения — коды PlannedActual /
    /// PlannedAny / PlannedObligation / PlannedNotObligation.</summary>
    protected virtual int? LockedPlanned => null;

    /// <summary>
    /// Тот же навязанный отбор, но видимый снаружи: его смотрит перетаскивание С ДЕРЕВА (у узла
    /// дерева нет строки списка, и общая проверка строки к нему неприменима).
    /// </summary>
    public int? LockedPlannedKind => LockedPlanned;

    /// <summary>
    /// ПОДХОДИТ ЛИ ОБЪЕКТ ПОД ОТБОР «Пл». Одно правило на все места: SQL-отбор, проверку строки
    /// и проверку перетаскиваемого узла — чтобы список, бросок и запись не расходились.
    /// </summary>
    public static bool PlannedChoiceAccepts(int? choice, bool planned, bool obligation) => choice switch
    {
        null => true,
        PlannedActual => !planned,
        PlannedAny => planned,
        PlannedObligation => planned && obligation,
        PlannedNotObligation => !planned || !obligation,
        // «Просроченное»/«Не просроченное» операции не навязывают: это отбор ПОЛЬЗОВАТЕЛЯ, а
        // просрочка здесь неизвестна (срока в этих данных нет). Для навязанных отборов правило
        // и не спрашивают — см. LockedPlanned.
        _ => true,
    };

    /// <summary>
    /// Показывать крайний правый столбец «Контрагент» — имя субъекта из поля «Контрагент»
    /// объекта. Заполнено у ПЛАНОВЫХ (перед кем обязательство) и у ЗАРЕЗЕРВИРОВАННЫХ (кому
    /// предложено).
    ///
    /// В «ТЕКУЩИХ ОБЪЕКТАХ» СТОЛБЕЦ ЕСТЬ (решение пользователя): с тех пор как отбор «Ож» там
    /// свободен, в списке видны и зарезервированные вещи — а по ним первое, что нужно знать,
    /// кому они обещаны. Отличаем по ТИПУ: «Текущие объекты» — это сам базовый класс, без
    /// наследника (тот же приём, что у AcceptsDrop).
    ///
    /// В окнах операций столбца нет: там работают со своими рабочими вещами.
    /// </summary>
    protected virtual bool ShowCounterparty => GetType() == typeof(CurrentObjectsViewModel);

    /// <summary>Обязательный отбор по количеству (null — свободный).</summary>
    protected virtual string? LockedQuantity => null;

    /// <summary>
    /// Обязательный отбор «Рз» (null — свободный). Резерв ничего не запрещает (решение
    /// пользователя): операции его не навязывают, но правило общее с прочими отборами.
    /// </summary>
    protected virtual bool? LockedReserve => null;

    /// <summary>
    /// Обязательный отбор по типу объекта (null — свободный). По умолчанию выводится из
    /// <see cref="AllowsMoney"/>: операциям, которым деньги запрещены (AllowsMoney=false),
    /// навязывается видимый заблокированный критерий «кроме денег» — вместо прежнего
    /// невидимого условия SQL. Так запрет денег единообразен с остальными обязательными
    /// отборами (составной/сложный/плановый/количество) на панели.
    /// </summary>
    protected virtual int? LockedObjectType => AllowsMoney ? null : ObjectTypeExceptMoney;

    /// <summary>
    /// Допускает ли операция ДЕНЕЖНЫЕ объекты (правила г/д). По умолчанию да. Операции,
    /// которые деньгам запрещены (Соединить, Сплавить, Расплавить, Разложить, Разобрать,
    /// Вложенность), переопределяют на false — денежные объекты не попадают в их список
    /// и не принимаются перетаскиванием. Разрешённые деньгам операции (Добавить, Изменить,
    /// Разрезать/Разделить, Передать, Обменять, Актуализировать, Удалить) флаг не трогают.
    /// </summary>
    protected virtual bool AllowsMoney => true;

    /// <summary>Фильтр «Составной» доступен пользователю (не навязан операцией).</summary>
    public bool CompositeFilterEnabled => LockedComposite is null;

    public bool ComplexFilterEnabled => LockedComplex is null;

    /// <summary>Фильтр «Рз» доступен пользователю (не навязан операцией).</summary>
    public bool ReserveFilterEnabled => LockedReserve is null;

    public bool PlannedFilterEnabled => LockedPlanned is null;

    public bool QuantityFilterEnabled => LockedQuantity is null;

    // ==================== Подсказки отборов ====================
    //
    // У СВОБОДНОГО отбора подсказка перечисляет, что вообще можно отобрать. У ЗАБЛОКИРОВАННОГО
    // (навязанного операцией) перечень бесполезен — выбрать всё равно нельзя; там подсказка
    // называет УСТАНОВЛЕННОЕ значение, чтобы было видно, по чему отобран список.

    // ПЕРЕВОД — ПО ЧАСТЯМ: подпись отбора собирается из зачина и перечня (или из зачина и
    // выбранного значения), и целиком в словаре её быть не может.
    private static string Tip(bool free, string all, string current)
        => free
            ? AL.Services.Lang.F("Отбор: {0}", AL.Services.Lang.T(all))
            : AL.Services.Lang.F("Задан отбор: {0}", AL.Services.Lang.T(current));

    // ЧИТАЕМ НАВЯЗАННОЕ ЗНАЧЕНИЕ (Locked*), А НЕ ТЕКУЩЕЕ (Filter*). Подсказка вычисляется
    // привязкой ОДИН РАЗ, при построении окна, — а отборы операции выставляются позже
    // (ApplyLockedFilters). По Filter* подсказка успевала прочитать ещё пустое значение и
    // говорила «Все» там, где отбор на деле навязан.
    private static string ChoiceText(IReadOnlyList<IconChoice> list, bool? value)
        => list.FirstOrDefault(c => c.Value == value)?.Text ?? "Все";

    public string CompositeFilterTip
        => Tip(CompositeFilterEnabled, "элементарный, составной",
            ChoiceText(CompositeChoices, LockedComposite));

    public string ComplexFilterTip
        => Tip(ComplexFilterEnabled, "простой, сложный",
            ChoiceText(ComplexChoices, LockedComplex));

    public string ReserveFilterTip
        => Tip(ReserveFilterEnabled, "свободные, зарезервированные",
            ChoiceText(ReserveChoices, LockedReserve));

    public string PlannedFilterTip
        => Tip(PlannedFilterEnabled,
            "фактические, плановые, обязательства, не обязательства, просроченные, не просроченные",
            PlannedChoices.FirstOrDefault(c => c.Value == LockedPlanned)?.Text ?? "Все");

    public string ObjectTypeFilterTip
        => Tip(ObjectTypeFilterEnabled, "штучный, весовой, денежный, кроме денежных",
            ObjectTypeChoices.FirstOrDefault(c => c.Value == LockedObjectType)?.Text ?? "Все");

    public string QuantityFilterTip
        => Tip(QuantityFilterEnabled, "количество: < 0, ≥ 0, > 0, = 1, 0…1, ≤ 1, > 1",
            LockedQuantity switch
            {
                "<0" => "количество < 0",
                ">=0" => "количество ≥ 0 (не отрицательное)",
                ">0" => "количество > 0",
                "=1" => "количество = 1",
                "0..1" => "количество от 0 до 1",
                "<=1" => "количество ≤ 1",
                ">1" => "количество > 1",
                _ => "Все"
            });

    /// <summary>Фильтр по типу объекта доступен пользователю (не навязан операцией).</summary>
    public bool ObjectTypeFilterEnabled => LockedObjectType is null;

    /// <summary>Выставить обязательные (заблокированные) отборы, не трогая свободные.</summary>
    private void ApplyLockedFilters()
    {
        if (LockedComposite is { } lc)
        {
            FilterComposite = lc;
        }

        if (LockedComplex is { } lx)
        {
            FilterComplex = lx;
        }

        if (LockedPlanned is { } lp)
        {
            FilterPlanned = lp;
        }

        if (LockedReserve is { } lr)
        {
            FilterReserve = lr;
        }

        if (LockedQuantity is { } lq)
        {
            FilterQuantity = lq;
        }

        if (LockedObjectType is { } lt)
        {
            FilterObjectType = lt;
        }
    }

    /// <summary>
    /// Обнулить отборы окна текущих объектов: значки «Составной»/«Сложный»/«Плановый»
    /// и дату-время (к моменту по умолчанию). Один проход перезагрузки: пока идёт
    /// сброс, реакция сеттеров подавлена, данные читаются в самом конце.
    /// </summary>
    protected override void ClearFilters()
    {
        _suppressReload = true;
        // Свободные отборы сбрасываем, обязательные (навязанные операцией) — оставляем на
        // их значении: Locked* даёт null для свободных (обнулит) и заданное для обязательных.
        FilterComposite = LockedComposite;
        FilterComplex = LockedComplex;
        FilterPlanned = LockedPlanned;
        FilterReserve = LockedReserve;
        FilterQuantity = LockedQuantity;
        FilterObjectType = LockedObjectType;
        ResetDateFilter();
        _filterUserChanged = false;
        _suppressReload = false;
        Load();
    }

    /// <summary>Сбросить дату-время фильтра к умолчанию. Обычные окна — «сейчас»; «Все объекты»
    /// переопределяют на полный диапазон 0001–3000 (иначе после сброса остались бы лишь текущие).</summary>
    protected virtual void ResetDateFilter()
    {
        var moment = DefaultFilterMoment;
        FilterDate = moment.Date;
        FilterTime = moment.ToString("HH:mm");
    }

    /// <summary>Условие по значкам — общее для всех списков объектов.</summary>
    private string IconFilter()
    {
        var parts = new List<string>();

        // СОСТАВНОСТЬ И ВЕЩЕСТВЕННОСТЬ — ПО ЭТАЛОНУ названия (снятие чтений из «Объектов»,
        // 11.09.2026): so — «Справочник объектов», он соединён во всех запросах списков.
        if (FilterComposite is { } composite)
        {
            parts.Add(AL.Data.ObjectTraits.CompositeWhere("so", composite));
        }

        if (FilterComplex is { } complex)
        {
            parts.Add(AL.Data.ObjectTraits.ComplexWhere("so", complex));
        }

        // РЕЗЕРВ (решение пользователя, 12.09.2026): ключ второй половины в поле
        // «Зарезервировано»; пусто или 0 — свободен (см. ObjectReserve).
        // Резервирование выключено — отбор не применяется, даже если остался выбранным.
        if (ReserveEnabled && AL.Data.ObjectReserve.Where(FilterReserve, "o") is { } reserveWhere)
        {
            parts.Add(reserveWhere);
        }

        if (FilterPlanned is { } planned)
        {
            // ОБЯЗАТЕЛЬСТВО = плановый объект С КОНТРАГЕНТОМ. Пустой контрагент в базе бывает
            // и как NULL, и как 0 (старые записи), поэтому проверяем оба вида.
            const string isFuture = "o.[Плановый] = True";
            const string notFuture = "(o.[Плановый] = False OR o.[Плановый] IS NULL)";
            const string hasContra = "(o.[Контрагент] IS NOT NULL AND o.[Контрагент] <> 0)";
            const string noContra = "(o.[Контрагент] IS NULL OR o.[Контрагент] = 0)";
            parts.Add(planned switch
            {
                PlannedActual => notFuture,
                PlannedAny => isFuture,
                PlannedObligation => $"({isFuture} AND {hasContra})",
                PlannedNotObligation => $"({notFuture} OR {noContra})",
                // ПРОСРОЧЕННЫЕ отбираются НЕ ЗАПРОСОМ (решение пользователя, 16.09.2026):
                // просрочка считается от текущего момента, и считает её общий расчёт значка
                // «Пл» (AddFutureStatus). Здесь лишь сужаем выборку до плановых, а сам отбор
                // делает ApplyOverdueFilter — так список и значок не разойдутся.
                PlannedOverdue => isFuture,
                _ => "True",
            });
        }

        // Отбор по ТИПУ объекта (штучный/весовой/денежный). Тип в БД не хранится: он
        // выводится из числовых полей — количество ≠ 0 → штучный; иначе масса ≠ 0 → весовой;
        // иначе номинал (столбец «Сумма») ≠ 0 → денежный; иначе (все пустые) → штучный.
        // Условия повторяют это правило (то же, что рисует значком AddObjectTypeStatus).
        //
        // ИМЕННО «НЕ РАВНО НУЛЮ», А НЕ «БОЛЬШЕ НУЛЯ». Плановое ОБЯЗАТЕЛЬСТВО записывается
        // отрицательным числом («Сахар, масса −50»), и отбор по «больше нуля» такие строки
        // терял: значок весов на экране стои́т, а отбор «весовой» их не показывает — зато
        // показывает отбор «штучный» (там их подбирал catch-all «все поля пусты»).
        if (FilterObjectType is { } objType)
        {
            const string qNon = "(o.[Количество] IS NULL OR o.[Количество] = 0)";
            const string mNon = "(o.[Масса] IS NULL OR o.[Масса] = 0)";
            const string sNon = "(o.[Сумма] IS NULL OR o.[Сумма] = 0)";
            parts.Add(objType switch
            {
                // штучный: количество ≠ 0 ЛИБО все числовые поля пусты (тип по умолчанию —
                // тот же catch-all, что рисует значок; таких объектов вводить нельзя, но
                // условие держит фильтр согласованным со значком на любых данных).
                0 => $"((o.[Количество] IS NOT NULL AND o.[Количество] <> 0) OR ({qNon} AND {mNon} AND {sNon}))",
                // весовой: без количества, масса ≠ 0 (номинал не важен — масса выше по приоритету).
                1 => $"({qNon} AND o.[Масса] IS NOT NULL AND o.[Масса] <> 0)",
                // денежный: без количества и массы, номинал ≠ 0.
                2 => $"({qNon} AND {mNon} AND o.[Сумма] IS NOT NULL AND o.[Сумма] <> 0)",
                // кроме денег (ObjectTypeExceptMoney): любой НЕ денежный. Ровно то условие,
                // что прежде накладывалось невидимо для операций с AllowsMoney=false.
                // КРОМЕ ДЕНЕГ. Пишем условие «сумма пуста ИЛИ равна нулю» ЯВНО, а не отрицанием:
                // в Access сравнение с пустым полем даёт не «ложь», а «неизвестно», и отрицание
                // такого условия строку не возвращает — объекты, у которых номинал не заполнен
                // вовсе (а это все неденежные), выпадали из списка целиком.
                _ => "((o.[Сумма] IS NULL OR o.[Сумма] = 0) "
                     + "OR (o.[Количество] IS NOT NULL AND o.[Количество] <> 0) "
                     + "OR (o.[Масса] IS NOT NULL AND o.[Масса] <> 0))"
            });
        }

        // Запрет денег операциям с AllowsMoney=false теперь выражен ВИДИМЫМ заблокированным
        // критерием «кроме денег» (LockedObjectType => ObjectTypeExceptMoney), поэтому
        // отдельного невидимого условия здесь больше нет — всё идёт через отбор по типу.

        // Прежде здесь был ещё отбор «кроме простых» (составной ЛИБО сложный) для «Разложить».
        // Он снят: раскладывать можно СЛОЖНЫЙ объект, а это обычный отбор «Вщ», и операция
        // навязывает его как все прочие (LockedComplex). Составные под него подходят сами:
        // по правилу Системы составной объект всегда считается сложным.

        return parts.Count == 0 ? string.Empty : " AND " + string.Join(" AND ", parts);
    }

    private DateTime FilterMoment()
    {
        var date = (FilterDate ?? AppClock.Now).Date;
        return date + (ParseClockTime(FilterTime) ?? AppClock.Now.TimeOfDay);
    }

    /// <summary>
    /// Субъект, чьи объекты показывает экран. По умолчанию — текущий субъект;
    /// в «Обменять» экран получения переопределяет его на контрагента.
    /// </summary>
    protected virtual object? SubjectFilterId() => CurrentSubjectId();

    /// <summary>
    /// КОНТРАГЕНТ ОКАЗАЛСЯ САМИМ ТЕКУЩИМ СУБЪЕКТОМ. Такое случается не при выборе (там текущий
    /// субъект из списка исключён), а позже: контрагента, подставленного по памяти сеанса,
    /// человек затем делает текущим субъектом. Окна передачи, обмена и одалживания спрашивают
    /// об этом и забывают подстановку — иначе операция шла бы «сам с собой» и обрывалась
    /// проверкой лишь при записи.
    /// </summary>
    protected bool CounterpartyIsSelf(int counterpartyId)
        => counterpartyId != 0 && counterpartyId == (CurrentSubjectId() ?? 0);

    /// <summary>
    /// ID текущего субъекта: из состояния приложения, а если там пусто (субъекта в этом
    /// сеансе ещё не выбирали) — поиском по имени в справочнике.
    /// </summary>
    protected int? CurrentSubjectId()
    {
        if (AppState.CurrentSubjectId is int sid)
        {
            return sid;
        }

        var found = Repo.FindId(CatalogSubjects, "Имя", AppState.CurrentSubjectName);
        return found is null or DBNull ? null : Convert.ToInt32(found);
    }

    /// <summary>
    /// Растягивать первый текстовый столбец на всю свободную ширину. На основных
    /// экранах так удобнее, но в узких (детализация внутри окна) растянутый столбец
    /// съедает место у остальных и прокрутка не появляется — там столбцы идут
    /// по содержимому.
    /// </summary>
    public virtual bool StretchTextColumn => true;

    /// <summary>Показывать над таблицей строку «Контрагент:» (только в «Обменять»).</summary>
    public virtual bool ShowCounterpartyBar => false;

    /// <summary>
    /// ПОКАЗЫВАТЬ САМ СПИСОК ОБЪЕКТОВ. Обычно да — ради него экран и открыт. Скрывается там,
    /// где показывать пока НЕЧЕГО: во втором окне обмена, пока контрагент не выбран, а также
    /// когда выбран ЧУЖОЙ (его учёт ведётся в его базе, и объектов его здесь нет вовсе).
    /// Пустая таблица на этом месте только сбивала с толку: человек искал в ней строки.
    /// </summary>
    public virtual bool ShowObjectList => true;

    /// <summary>
    /// Ширина ДОБОРА справа от поля субъекта. В окнах операций поле занимает треть строки, а
    /// добор — остальное: растянутое на всё окно поле с одним коротким именем смотрелось нелепо.
    /// В «Все объекты» рядом стои́т период, места и так немного, и поле там во всю оставшуюся
    /// ширину — добора нет (ноль).
    /// </summary>
    public virtual double CounterpartyPad => double.PositiveInfinity;

    /// <summary>
    /// Показывать справочную надпись и поля по краям внутри самого экрана. Нужно
    /// встроенным экранам (оверлеям): у них нет шапки и отступов главного окна.
    /// </summary>
    public virtual bool ShowEmbeddedHeader => false;

    /// <summary>Показывать кнопку «Назад» (выход из встроенного экрана).</summary>
    public virtual bool ShowBackButton => false;

    /// <summary>
    /// Выбор ровно одного объекта двойным щелчком или Enter, без нижней таблицы выбора
    /// («Разрезать», «Разложить», «История объекта»). Нижняя таблица там ни к чему:
    /// набирать нечего, объект всегда один.
    /// </summary>
    public virtual bool PickSingle => false;

    /// <summary>
    /// Показывать кнопку действия. Нужна и при наборе в нижнюю таблицу, и при одиночном
    /// выборе: двойной щелчок удобен, но кнопка должна быть видна.
    /// </summary>
    public bool ShowMergeButton => IsMergeable || PickSingle;

    /// <summary>
    /// Выполнить действие над строкой под курсором (режим <see cref="PickSingle"/>).
    /// Возвращает true, если действие выполнено.
    /// </summary>
    public bool PickCurrent()
    {
        if (!PickSingle)
        {
            return false;
        }

        var row = SelectedRow;
        if (row is null)
        {
            Dialog.ShowMessage("Выберите объект.");
            return false;
        }

        if (RejectNegativeSelection(new[] { row }))
        {
            return false;
        }

        // Песочные часы — перед самой подготовкой следующего окна (проверки уже пройдены,
        // сообщений под часами не будет). См. тот же приём в CurrentObjectsView.OnMerge.
        UiBusy.UntilRendered();

        if (!ConfirmReservedSelection(new[] { row }))
        {
            return false;
        }

        if (!RunSelectionAction(new[] { row }))
        {
            return false;
        }

        // Операция могла записать объекты «на сейчас» — сдвигаем момент отбора,
        // но только если пользователь фильтр не задавал сам.
        RefreshAfterOperation();
        return true;
    }

    /// <summary>
    /// Сохранять содержимое нижней таблицы выбора между показами экрана. Нужно шагам
    /// обмена: экран-оверлей строится по шаблону заново, и без этого выбор терялся бы
    /// при возврате из следующего окна.
    /// </summary>
    public virtual bool KeepChosen => false;

    /// <summary>ID строк, помещённых в таблицу выбора (для восстановления).</summary>
    public List<int> ChosenIds { get; } = new();

    /// <summary>Выход из встроенного экрана без выполнения действия.</summary>
    public virtual void GoBack()
    {
    }

    /// <summary>Имя выбранного контрагента (для строки «Контрагент:»).</summary>
    public virtual string CounterpartyName => string.Empty;

    /// <summary>Подпись строки выбора субъекта/контрагента (по умолчанию «Контрагент:»).</summary>
    public virtual string CounterpartyLabel => "Контрагент:";

    /// <summary>Выбрать контрагента (кнопка в строке «Контрагент:»).</summary>
    public virtual void PickCounterparty()
    {
    }

    /// <summary>Показывать дату-время В РЯДУ ФИЛЬТРОВ (одна дата). В «Все объекты» — false: там
    /// период задаётся отдельной строкой сверху, а ряд фильтров остаётся как в «Текущих объектах».</summary>
    public virtual bool ShowInlineDate => true;

    /// <summary>Показывать строку ПЕРИОДА (диапазон от/до) сверху — окно «Все объекты».</summary>
    public virtual bool ShowDateTo => false;

    /// <summary>Показывать верхнюю строку «Период/Субъект» (нужна, если есть период ИЛИ субъект).</summary>
    public bool ShowHeaderBar => ShowDateTo || ShowCounterpartyBar;

    /// <summary>Конец диапазона отбора по дате (для окна «Все объекты»).</summary>
    [ObservableProperty]
    private DateTime? _filterDateTo;

    /// <summary>Время конца диапазона отбора (для окна «Все объекты»).</summary>
    [ObservableProperty]
    private string _filterTimeTo = "23:59";

    // Конец диапазона перечитывает так же, как начало. Прежде его применяла кнопка «Найти»
    // («Все объекты» открывались пустыми); кнопки больше нет, и без этих обработчиков
    // введённое «до» не действовало вовсе, пока не тронешь «от».
    partial void OnFilterDateToChanged(DateTime? value)
    {
        if (!_suppressReload)
        {
            _filterUserChanged = true;
            Load();
        }
    }

    partial void OnFilterTimeToChanged(string value)
    {
        if (!_suppressReload)
        {
            _filterUserChanged = true;
            Load();
        }
    }

    /// <summary>Дополнительные столбцы объекта в SELECT (после «Дата создания»). «Все объекты»
    /// добавляют «Дата выбытия» (столбец «Выбыл»).</summary>
    protected virtual string ExtraObjectColumns() => string.Empty;

    /// <summary>
    /// ДОБАВОЧНОЕ УСЛОВИЕ ОТБОРА окна (с ведущим « AND », псевдоним таблицы объектов — «o»).
    /// Пусто — окно берёт объекты по общим правилам.
    ///
    /// Нужно окнам, которые показывают не всё подряд, а определённое состояние объекта, и
    /// показывать это состояние отбором на панели незачем — оно задано самим окном.
    /// </summary>
    protected virtual string ExtraWhere() => string.Empty;



    /// <summary>
    /// Показывать ли кнопку «Загрузить файл» (приём документа сделки от контрагента). Вид
    /// документа определяет сама Система, а не пользователь выбором кнопки.
    /// </summary>
    public virtual bool ShowLoadPacket => false;

    /// <summary>
    /// ПРИНЯТЬ ДОКУМЕНТ СДЕЛКИ ИЗ ФАЙЛА (см. DealFlow.Load).
    ///
    /// Возвращает true, если что-то записано (окно тогда перечитывает список).
    /// </summary>
    public bool LoadPacket(string path)
        // ПРИЁМ — ОБЩИМ ПУТЁМ (см. DealFlow): его же зовёт окно «Корреспонденция», и
        // проверки у обоих обязаны быть одни. Окну остаётся своё — перечитать список и мигнуть.
        => AL.Services.Exchange.DealFlow.Load(Repo, AppState, Dialog, path, () =>
        {
            Load();
            PacketAccepted?.Invoke();
        });


    /// <summary>
    /// Документ принят — окну есть о чём мигнуть. Событие, а не сообщение: о приёме
    /// говорит зелёная вспышка таблицы (см. LoadPacket).
    /// </summary>
    public event Action? PacketAccepted;

    /// <summary>
    /// Кнопка перехода к документу сделки. С 12.09.2026 — ВО ВСЕХ окнах объектов, включая окна
    /// операций (решение пользователя, п. 15в ТЗ): прежде её там не было, а смотреть документ
    /// бывает нужно как раз перед тем, как распорядиться объектом.
    /// </summary>
    public virtual bool ShowDocumentButton => true;

    /// <summary>
    /// К ОПЕРАЦИИ, КОТОРОЙ СОЗДАН ВЫДЕЛЕННЫЙ ОБЪЕКТ (решение пользователя, 22.09.2026): страница
    /// «Операции», строка операции-создателя выделена синим. Путь тот же, что у перетаскивания
    /// объекта на «Операции» (MainWindow): операция скрыта отбором – вопрос, снять ли его; не
    /// нашлась – возврат сюда же.
    /// </summary>
    public void OpenOperation()
    {
        var row = SelectedRow;
        if (row is null || !row.Row.Table.Columns.Contains("ID") || row["ID"] is null or DBNull)
        {
            Dialog.ShowMessage("Выберите объект.");
            return;
        }

        // Номер – до перехода: переход перестраивает страницы, строка могла бы отвязаться.
        var objectId = Convert.ToInt32(row["ID"]);
        var main = System.Windows.Application.Current?.MainWindow?.DataContext as MainViewModel;
        var operations = main?.FindPage<CurrentOperationsViewModel>();
        if (main is null || operations is null)
        {
            Dialog.ShowMessage("Страница «Операции» не найдена.");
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

        main.Navigate(operations);
        operations.IsSelected = true;
        operations.LocateByObject(objectId);
    }

    /// <summary>
    /// К ДОКУМЕНТУ ВЫДЕЛЕННОГО ОБЪЕКТА (решение пользователя): архив, открытый на документе, по
    /// которому записан блок операции, создавшей объект.
    /// </summary>
    public void OpenDocument()
    {
        var row = SelectedRow;
        if (row is null || !row.Row.Table.Columns.Contains("ID") || row["ID"] is null or DBNull)
        {
            Dialog.ShowMessage("Выберите объект.");
            return;
        }

        var operation = Repo.FindCreatingOperationOf(Convert.ToInt32(row["ID"]));
        var block = operation is { } op ? Repo.BlockOfOperation(op) : null;
        if (_jumpShell is null)
        {
            return;
        }

        DealListViewModel.OpenBlock(Repo, AppState, Dialog, _jumpShell, block);
    }
    /// <summary>
    /// Показывать ли столбец «Рв» (рабочее время). Решает параметр системы: труд Система
    /// считает всегда, но выводить его нужно не всякому хозяйству.
    /// </summary>
    protected bool ShowWorkTime => AppState.ShowWorkTime;

    /// <summary>
    /// Условие существования объекта в WHERE (с ведущим « AND »), плюс параметры в <paramref name="args"/>.
    /// По умолчанию: на момент (или «в наличии» без даты). «Все объекты» переопределяют на ДИАПАЗОН.
    /// </summary>
    protected virtual string ExistenceWhere(List<object?> args)
    {
        if (FilterByDate)
        {
            // ГРАНИЦА — ПО КОНЕЦ УКАЗАННОЙ МИНУТЫ (замечено пользователем): отбор задаёт время с
            // точностью до минуты, а моменты объектов пишутся с секундами, и объект, созданный в
            // 14:07:32, при границе «14:07» не показывался до 14:08 — отбор работал как «>», а
            // нужен «>=». Тот же приём, что у отбора операций (см. EndOfMinute). Это окно —
            // основа и «Плановых объектов», и первых окон операций: правило одно на всех.
            var moment = EndOfMinute(FilterMoment());
            // Объект существовал на момент, если создан не позже него и не выбыл до него.
            // Дата выбытия хранится прямо у объекта (пусто — объект в наличии), поэтому
            // всё решается одним условием по одной таблице: ни разбора истории, ни
            // списка `IN (...)`, которые прежде заметно замедляли открытие окон.
            args.Add(moment);
            args.Add(moment);
            return " AND o.[Дата создания] <= ? " +
                   "AND (o.[Дата выбытия] IS NULL OR o.[Дата выбытия] > ?)";
        }

        return " AND o.[Дата выбытия] IS NULL";
    }

    protected override DataTable? BuildData()
    {
        // НАБОР ВАЛЮТ ПЕРЕЧИТЫВАЕМ НА КАЖДОЕ ПОСТРОЕНИЕ. Прежде он снимался заново только тогда,
        // когда валюту записали через напоминание «Денежный объект», а её можно задать и прямо в
        // допсправочнике «Валюта» — тогда экран до конца сеанса показывал объекту прежний тип
        // (значок и отбор по типу считаются по этому набору). Один запрос на построение экрана
        // рядом с основным запросом незаметен.
        _currencyNames = null;

        var subjectId = SubjectFilterId();

        if (subjectId is null)
        {
            return null;
        }

        // Столбцы справочника объектов в списке. «Цена» и коэффициенты перевода — служебные
        // поля справочника: они задаются и правятся только там, а в операциях и списках
        // объектов не участвуют (см. PriceCatalog).
        // СКРЫТОЕ ПОЛЕ ПРЯЧЕТСЯ ВЕЗДЕ (решение пользователя, 10.09.2026): прежде глазок убирал
        // свойство только из окон операций, а в списках объектов оно оставалось — и «скрыто»
        // означало «скрыто наполовину». Правится оно по-прежнему в справочнике: там глазок и
        // стои́т, там же поле видно закрытым.
        var hiddenCols = Repo.GetHiddenFieldNames();

        var catalogCols = Repo.GetColumnNames(CatalogObjects)
            .Where(c => !string.Equals(c, "ID", StringComparison.OrdinalIgnoreCase)
                        && !AL.Data.PriceCatalog.IsService(c)
                        && !hiddenCols.Contains(c))
            .ToList();

        var selectCols = string.Join(", ", catalogCols.Select(c => $"so.[{c}]"));

        // Условие отбора: субъект + существование (см. ExistenceWhere: на момент / диапазон / в наличии).
        var where = "o.[Субъект] = ?";
        var args = new List<object?> { subjectId };
        where += ExistenceWhere(args);

        // Отбор операции теперь выражен обязательными фильтрами панели (см. ApplyLockedFilters),
        // поэтому отдельного невидимого условия больше нет — всё идёт через IconFilter/количество.
        where += IconFilter();
        where += QuantityFilterWhere();
        where += ExtraWhere();

        // «Контрагент» (имя субъекта) — крайним справа, только где включено (Плановые объекты,
        // Актуализировать). LEFT JOIN: у большинства объектов поле пустое. Псевдоним столбца —
        // «Контрагент», по нему представление рисует крайний правый текстовый столбец.
        // РАБОЧЕЕ ВРЕМЯ («Рв») — только когда показ включён в «Параметрах системы». Не
        // прячем готовый столбец, а вовсе его не запрашиваем: труд считают не в каждом
        // хозяйстве, и незачем тянуть из базы то, чего никто не увидит.
        var workTimeCol = ShowWorkTime ? $", o.[{WorkTimeRule.Column}]" : string.Empty;

        // ⚠️ ОТДЕЛЬНОГО СТОЛБЦА СРОКА НЕТ И НЕ НУЖНО (проверено пользователем): у планового
        // объекта «Дата создания» И ЕСТЬ срок, и показывает его «Поступил». Заведённое было
        // «Пл. выбытие» повторяло тот же столбец слово в слово.
        var counterpartyCol = ShowCounterparty ? ", cp.[Имя] AS [Контрагент]" : string.Empty;
        var counterpartyJoin = ShowCounterparty
            ? $" LEFT JOIN [{CatalogSubjects}] AS cp ON o.[Контрагент] = cp.[ID]"
            : string.Empty;

        var sql =
            // Значковые «Составной»/«Сложный»/«Плановый» — сразу после ID (порядок столбцов = порядок в SELECT).
            // «Плановый» — знаком вопроса следом за «Вщ» (Сложный); также участвует в фильтре (WHERE).
            // «КонтрагентИД» — СЛУЖЕБНЫЙ столбец (в таблице скрыт, как «ПлановыйСтатус»): по нему
            // отличается ОБЯЗАТЕЛЬСТВО от планового объекта без контрагента. Берётся всегда, не
            // только там, где показан текстовый «Контрагент», — значок нужен в каждом списке.
            // Составность и вещественность — по эталону названия (к «да/нет» приводит AddFutureStatus).
            $"SELECT o.[ID], {AL.Data.ObjectTraits.CompositeSql("so")} AS [Составной], " +
            $"{AL.Data.ObjectTraits.ComplexSql("so")} AS [Сложный], o.[Плановый], " +
            // Ключ второй половины резерва — служебным столбцом (см. ObjectReserve): по нему
            // рисуется значок «Рз», работает отбор и запрещается перетаскивание уже
            // зарезервированного основания на «Добавить».
            $"o.[{AL.Data.ObjectReserve.Column}] AS [{AL.Data.ObjectReserve.RowKeyColumn}], " +
            $"o.[Дата создания]{ExtraObjectColumns()}, {selectCols}, " +
            $"o.[Количество], o.[Масса], o.[Сумма]{workTimeCol}, o.[Контрагент] AS [{CounterpartyIdColumn}]{counterpartyCol} " +
            $"FROM ([{TblObjects}] AS o INNER JOIN [{CatalogObjects}] AS so ON o.[Объект] = so.[ID]){counterpartyJoin} " +
            $"WHERE {where} " +
            // Новые записи сверху: единый порядок для всех таблиц приложения.
            $"ORDER BY o.[ID] DESC";

        var dt = Repo.Query(sql, args.ToArray());
        AddFutureStatus(dt);
        ApplyOverdueFilter(dt);
        AddReserveStatus(dt);
        AddObjectTypeStatus(dt, CurrencyObjectNames);
        ApplyCurrencyTypeFilter(dt);
        return dt;
    }

    /// <summary>
    /// ОБЯЗАТЕЛЬСТВО — ПЛАНОВЫЙ ОБЪЕКТ С КОНТРАГЕНТОМ. Это и есть обещанное: у него есть тот,
    /// перед кем обещано (или кто обещал нам). Плановый объект БЕЗ контрагента — собственный
    /// замысел субъекта, ничем не связанный: «не обязательство». Фактические объекты — тоже
    /// не обязательства.
    ///
    /// Различие не косметическое: обязательство передаётся в том виде, в котором обещано, —
    /// его нельзя ни собрать в целое, ни разрезать, разделить, сплавить, расплавить, разложить
    /// или разобрать (пообещал объект А — вернуть должен А, а не Б и В, и не АБ).
    /// Передавать, обменивать, изменять, актуализировать и удалять обещанное можно: от этого
    /// оно остаётся собой.
    /// </summary>
    protected static bool IsObligationRow(DataRow r)
        => r.Table.Columns.Contains("Плановый") && r["Плановый"] is bool pb && pb
            && r.Table.Columns.Contains(CounterpartyIdColumn)
            && r[CounterpartyIdColumn] is not (null or DBNull)
            && Convert.ToInt32(r[CounterpartyIdColumn]) != 0;

    /// <summary>Служебный столбец с ID контрагента (в таблице скрыт): по нему различаются
    /// обязательства и не обязательства.</summary>
    /// Имя начинается с двойного подчёркивания: такие столбцы не уходят в выгрузку в файл
    /// (см. ExportView) и не показываются нигде.
    public const string CounterpartyIdColumn = "__КонтрагентИД";

    /// <summary>
    /// Добавить служебный столбец «ПлановыйСтатус»: 0 — фактический; 1 — ОБЯЗАТЕЛЬСТВО в срок;
    /// 2 — ОБЯЗАТЕЛЬСТВО просроченное; 3 — плановое НЕ обязательство в срок; 4 — плановое
    /// НЕ обязательство просроченное. По нему разметка выбирает значок и его цвет
    /// (серый/красный). В самой таблице столбец скрыт.
    /// </summary>
    protected static void AddFutureStatus(DataTable? dt)
    {
        // Признаки «Составной»/«Сложный» пришли из эталона числами — к «да/нет» (см. ObjectTraits).
        // Здесь, в общем для всех списков объектов шаге после чтения: ни один список не забыть.
        AL.Data.ObjectTraits.FlagColumnsToBool(dt);

        if (dt is null || !dt.Columns.Contains("Плановый"))
        {
            return;
        }

        if (!dt.Columns.Contains("ПлановыйСтатус"))
        {
            dt.Columns.Add("ПлановыйСтатус", typeof(int));
        }

        // Столбец служебный: в сетке он скрыт, в форму и в выгрузку идти не должен.
        ServiceColumn.Mark(dt, "ПлановыйСтатус");

        var now = AppClock.Now;
        var hasDate = dt.Columns.Contains("Дата создания");
        foreach (DataRow r in dt.Rows)
        {
            var isFuture = r["Плановый"] is bool b && b;
            var status = 0;
            if (isFuture)
            {
                var overdue = hasDate && r["Дата создания"] is DateTime d && d < now;
                // Обязательство — 1/2, не обязательство — 3/4. Просроченность внутри пары
                // одна и та же: срок прошёл, а объект не актуализирован.
                status = IsObligationRow(r)
                    ? (overdue ? 2 : 1)
                    : (overdue ? 4 : 3);
            }

            r["ПлановыйСтатус"] = status;
        }
    }

    /// <summary>
    /// СЛУЖЕБНЫЙ СТОЛБЕЦ «Резерв» (да/нет) по ключу второй половины (решение пользователя,
    /// 12.09.2026): по нему в таблице рисуется значок «Рз». САМ КЛЮЧ ПОЛЬЗОВАТЕЛЮ НЕ ПОКАЗЫВАЕТСЯ
    /// — у поля два значения, «Свободно» и «Зарезервировано»; ключ нужен переходу «Посмотреть
    /// резерв» и запретам. Столбец ставим сразу за «Плановый», следом за прочими значками.
    /// </summary>
    protected static void AddReserveStatus(DataTable? dt)
    {
        if (dt is null || !dt.Columns.Contains(AL.Data.ObjectReserve.RowKeyColumn))
        {
            return;
        }

        ServiceColumn.Mark(dt, AL.Data.ObjectReserve.RowKeyColumn);

        // Резервирование выключено — столбца «Резерв» нет: ни «Рз» в таблице, ни строки в форме
        // (ключ остаётся служебным и невидимым).
        if (!ReserveEnabled)
        {
            return;
        }

        if (!dt.Columns.Contains("Резерв"))
        {
            dt.Columns.Add("Резерв", typeof(bool));
        }

        foreach (DataRow r in dt.Rows)
        {
            r["Резерв"] = AL.Data.ObjectReserve.IsReserved(r[AL.Data.ObjectReserve.RowKeyColumn]);
        }

        if (dt.Columns.Contains("Плановый"))
        {
            dt.Columns["Резерв"]!.SetOrdinal(dt.Columns["Плановый"]!.Ordinal + 1);
        }
    }

    /// <summary>
    /// Добавить служебный столбец «ТипОбъекта» (0 — штучный, 1 — весовой, 2 — денежный) —
    /// по нему в таблице рисуется значок типа. Тип объекта определяется тем, какое ЧИСЛОВОЕ
    /// поле у объекта заполнено: количество &gt; 0 → штучный (учёт по количеству); иначе масса
    /// &gt; 0 → весовой; иначе номинал (столбец «Сумма») &gt; 0 → денежный; иначе штучный.
    /// (У «правильных» объектов заполнено ровно одно поле; порядок разбирает и старые данные.)
    /// Столбец ставим сразу за «Плановый», рядом с прочими значками объекта.
    /// </summary>
    protected static void AddObjectTypeStatus(DataTable? dt, IReadOnlyCollection<string>? currencyNames = null)
    {
        if (dt is null)
        {
            return;
        }

        if (!dt.Columns.Contains("ТипОбъекта"))
        {
            dt.Columns.Add("ТипОбъекта", typeof(int));
        }

        var hasQty = dt.Columns.Contains("Количество");
        var hasMass = dt.Columns.Contains("Масса");
        var hasSum = dt.Columns.Contains("Сумма");

        // Объекты из допсправочника «Валюта» — принудительно денежные (независимо от чисел).
        var hasName = dt.Columns.Contains("Название");
        // СРАВНЕНИЕ — ПО НОРМАЛИЗОВАННОМУ ИМЕНИ, тем же правилом, что и в окнах операций
        // (см. ObjectNumericRule.IsCurrencyName): иначе «Доллар␣␣США» из старой записи
        // считался бы валютой в окне и не считался в списке – ровно тот разнобой, ради
        // устранения которого правило и распространили. Набор строится ОДИН раз на таблицу:
        // нормализовать имя на каждой строке и без того приходится.
        var currency = currencyNames is { Count: > 0 }
            ? new HashSet<string>(currencyNames.Select(AL.Data.TextNorm.Normalize),
                StringComparer.CurrentCultureIgnoreCase)
            : null;

        foreach (DataRow r in dt.Rows)
        {
            var qty = hasQty && r["Количество"] is not (null or DBNull) ? Convert.ToInt32(r["Количество"]) : 0;
            var mass = hasMass && r["Масса"] is not (null or DBNull) ? Convert.ToDouble(r["Масса"]) : 0d;
            var sum = hasSum && r["Сумма"] is not (null or DBNull) ? Convert.ToDecimal(r["Сумма"]) : 0m;

            // Тип определяется НЕНУЛЕВЫМ полем (а не «> 0»): у планового удаления величина
            // отрицательная, но тип объекта тот же (штучный/весовой/денежный).
            var type = qty != 0 ? 0 : mass != 0d ? 1 : sum != 0m ? 2 : 0;

            // «Валюта» перекрывает числовое правило: такой объект всегда денежный.
            if (currency is not null && hasName)
            {
                var nm = AL.Data.TextNorm.Normalize(
                    r["Название"] is null or DBNull ? string.Empty : r["Название"].ToString());
                if (nm.Length > 0 && currency.Contains(nm))
                {
                    type = 2;
                }
            }

            r["ТипОбъекта"] = type;
        }

        // «Тип» — ПЕРВЫМ столбцом (по требованию): ставим ординал 0, тогда автогенерация
        // сделает его первой видимой колонкой (служебный ID идёт следом и отменяется).
        dt.Columns["ТипОбъекта"]!.SetOrdinal(0);

        // Сам столбец служебный: в таблице по нему рисуется значок, а числом (1, 2) он не
        // показывается нигде — ни в форме, ни в выгруженном файле.
        ServiceColumn.Mark(dt, "ТипОбъекта");
    }

    /// <summary>Названия объектов, помеченных допсправочником «Валюта» (любой валютой). Кэш на
    /// время жизни окна: членство в «Валюте» за сеанс окна практически не меняется.</summary>
    private HashSet<string>? _currencyNames;

    /// <summary>Поколение валют, на котором снят кэш (см. <see cref="MoneyObjectNotice"/>).</summary>
    private int _currencyGeneration = -1;

    /// <summary>
    /// Кэш живёт, пока валюты не меняли. Экраны создаются один раз на весь сеанс, и вечный кэш
    /// означал бы вот что: задав объекту валюту, пользователь до конца работы видел бы его
    /// прежним типом («штучный»/«весовой») — и значок, и отбор по типу считаются по этому
    /// набору. Поэтому набор снимается заново, как только валюту где-то записали.
    /// </summary>
    protected HashSet<string> CurrencyObjectNames
    {
        get
        {
            if (_currencyNames is null || _currencyGeneration != MoneyObjectNotice.CurrencyGeneration)
            {
                _currencyGeneration = MoneyObjectNotice.CurrencyGeneration;
                _currencyNames = new HashSet<string>(
                    Repo.GetCurrencyObjectNames(), StringComparer.CurrentCultureIgnoreCase);
            }

            return _currencyNames;
        }
    }

    /// <summary>
    /// Согласовать отбор по типу с валютным правилом: SQL-условие типа опирается на числовые
    /// поля и про валюты не знает. Валютные объекты, отнесённые к деньгам, убираем из отборов
    /// «штучный»/«весовой»/«кроме денег» (только удаление строк — под эти отборы SQL лишнего не
    /// добавит; при отборе «денежный» ничего не теряется).
    /// </summary>
    /// <summary>
    /// ОТБОР «ПРОСРОЧЕННОЕ» / «НЕ ПРОСРОЧЕННОЕ» (решение пользователя, 16.09.2026). Просрочка —
    /// не запись в базе, а положение дел на СЕГОДНЯ: срок планового объекта прошёл, а он не
    /// актуализирован. Считает её общий расчёт значка «Пл» (см. AddFutureStatus, статусы 2 и 4),
    /// и отбор идёт по нему же — иначе список и значок разошлись бы.
    ///
    /// «Не просроченное» — ВСЁ, КРОМЕ просроченных (так просил пользователь): и фактические,
    /// и плановые в срок.
    /// </summary>
    protected void ApplyOverdueFilter(DataTable? dt)
    {
        if (dt is null || FilterPlanned is not (PlannedOverdue or PlannedNotOverdue)
            || !dt.Columns.Contains("ПлановыйСтатус"))
        {
            return;
        }

        var wantOverdue = FilterPlanned == PlannedOverdue;
        var remove = new List<DataRow>();
        foreach (DataRow r in dt.Rows)
        {
            var status = r["ПлановыйСтатус"] is int i ? i : 0;
            var overdue = status is 2 or 4;   // 2 — обязательство, 4 — не обязательство
            if (overdue != wantOverdue)
            {
                remove.Add(r);
            }
        }

        foreach (var r in remove)
        {
            dt.Rows.Remove(r);
        }
    }

    protected void ApplyCurrencyTypeFilter(DataTable? dt)
    {
        if (dt is null || FilterObjectType is not { } t || CurrencyObjectNames.Count == 0
            || !dt.Columns.Contains("ТипОбъекта"))
        {
            return;
        }

        var remove = new List<DataRow>();
        foreach (DataRow r in dt.Rows)
        {
            var ot = r["ТипОбъекта"] is int i ? i : 0;
            var ok = t == ObjectTypeExceptMoney ? ot != 2 : ot == t;
            if (!ok)
            {
                remove.Add(r);
            }
        }

        foreach (var r in remove)
        {
            dt.Rows.Remove(r);
        }
    }

    /// <summary>
    /// «ТИП ОБЪЕКТА» — единственный служебный столбец, который форма показывает: у неё есть
    /// для него значок (см. MapFormField). Прочие служебные столбцы остаются скрытыми.
    /// </summary>
    protected override bool ShowsServiceInForm(DataColumn col)
        => string.Equals(col.ColumnName, "ТипОбъекта", StringComparison.Ordinal);

    /// <summary>
    /// Режим «Форма»: названия столбцов (не из базы) и значки — «Фт», «Сч», «Вщ», «Пл», «Рз»
    /// СОКРАЩЁННО, как в таблице, с подсказкой (решение пользователя, 29.09.2026).
    ///
    /// ИМЯ СТОЛБЦА БАЗЫ В ФОРМУ НЕ ПОПАДАЕТ: форма зовёт поле так же, как таблица, — «Поступил»,
    /// «Выбыл», «Номинал». Иначе одно и то же поле звалось бы в двух режимах по-разному.
    /// </summary>
    protected override FieldEntry? MapFormField(DataColumn col, DataRow dr)
    {
        var v = dr[col.ColumnName];
        return col.ColumnName switch
        {
            // В таблице столбец называется «Поступил» — в форме должно быть так же.
            "Дата создания" => new FieldEntry
            {
                Name = "Поступил",
                Value = v is DateTime t ? t.ToString("dd-MM-yyyy HH:mm", System.Globalization.CultureInfo.CurrentCulture) : string.Empty,
                IsReadOnly = true
            },
            // «НОМИНАЛ», А НЕ «СУММА» (замечено пользователем, 12.09.2026): имя столбца в базе —
            // «Сумма», но пользователю он ВЕЗДЕ зовётся «Номиналом» (в таблице — кратко «Н»).
            // Формат тот же, что в таблице: ноль — пусто, иначе два знака после запятой.
            "Сумма" => new FieldEntry
            {
                Name = "Номинал",
                Value = v is null or DBNull || System.Convert.ToDecimal(v) == 0m
                    ? string.Empty
                    : System.Convert.ToDecimal(v).ToString("N2",
                        System.Globalization.CultureInfo.CurrentCulture)
            },
            "Составной" => new FieldEntry
            {
                Name = AL.Data.ObjectTraits.Structure, // «Сч», как в таблице (решение пользователя, 29.09.2026)
                IconKind = "Composite",
                IconValue = v is bool b && b
            },
            "Сложный" => new FieldEntry
            {
                Name = AL.Data.ObjectTraits.Matter,
                IconKind = "Complex",
                IconValue = v is bool c && c
            },
            "Плановый" => new FieldEntry
            {
                Name = AL.Data.ObjectPlanned.ShortName,
                IconKind = "Future",
                // Те же коды, что в столбце (см. AddFutureStatus): 0 — фактический;
                // 1/2 — обязательство в срок/просроченное; 3/4 — плановое НЕ обязательство.
                IconValue = (v is bool fb && fb)
                    ? (dr.Table.Columns.Contains("Дата создания") && dr["Дата создания"] is DateTime dd && dd < AppClock.Now
                        ? (IsObligationRow(dr) ? 2 : 4)
                        : (IsObligationRow(dr) ? 1 : 3))
                    : 0
            },
            "ПлановыйСтатус" => null, // служебный столбец в форме не показываем
            // РЕЗЕРВ — ЗНАЧКОМ, как и в таблице (решение пользователя, 12.09.2026): звёздочка
            // пустая у свободного, закрашенная у зарезервированного. Ключ второй половины
            // (служебный столбец) в форме не показываем вовсе.
            "Резерв" => new FieldEntry
            {
                Name = AL.Data.ObjectReserve.ShortName,
                IconKind = "Reserve",
                IconValue = v is bool rb && rb,
                IsReadOnly = true
            },
            AL.Data.ObjectReserve.RowKeyColumn => null,
            // «Фт» — ЗНАЧКОМ, как и в таблице (замечание пользователя: в форме поля не было
            // вовсе; имя поля выровнено со столбцом таблицы 20.09.2026 – прежде «Тип»).
            // Столбец служебный, поэтому форма пропускает его только с разрешения
            // ShowsServiceInForm; числом он и здесь не показывается.
            "ТипОбъекта" => new FieldEntry
            {
                Name = "Фт",
                IconKind = "ObjectType",
                IconValue = v is null or DBNull ? 0 : Convert.ToInt32(v),
                IsReadOnly = true
            },
            // В таблице столбец называется «Выбыл» — в форме должно быть так же, и формат
            // тот же, что у «Поступил» (иначе рядом стояли бы «20-08-2026 14:05» и
            // «21.08.2026 9:30:00» — одна дата в двух видах).
            "Дата выбытия" => new FieldEntry
            {
                Name = "Выбыл",
                Value = v is DateTime dv
                    ? dv.ToString("dd-MM-yyyy HH:mm", System.Globalization.CultureInfo.CurrentCulture)
                    : string.Empty,
                IsReadOnly = true
            },
            CounterpartyIdColumn => null, // служебный ID контрагента — тоже
            _ => base.MapFormField(col, dr)
        };
    }

    /// <summary>
    /// Плановые объекты вступают в операции только с плановыми, фактические — только
    /// с фактическими. Объекты обрабатываются каждый сам по себе, но смешанный выбор
    /// запрещён: так пользователю понятнее, над чем идёт операция. Возвращает false и
    /// показывает сообщение, если в выборе оба разряда.
    /// </summary>
    protected bool EnsureSamePlannedKind(IReadOnlyList<DataRowView>? rows)
    {
        if (rows is null || rows.Count < 2)
        {
            return true;
        }

        var planned = 0;
        var actual = 0;
        foreach (var row in rows)
        {
            if (!row.Row.Table.Columns.Contains("Плановый"))
            {
                continue;
            }

            var v = row["Плановый"];
            if (v is null or DBNull)
            {
                actual++;
            }
            else if (Convert.ToBoolean(v))
            {
                planned++;
            }
            else
            {
                actual++;
            }
        }

        if (planned > 0 && actual > 0)
        {
            Dialog.ShowMessage(
                "В одной операции нельзя объединять плановые (уже созданные) и фактические "
                    + "объекты.");
            return false;
        }

        return true;
    }

    /// <summary>
    /// Заменить выбранные объекты их <b>уцелевшими плановыми потомками</b>.
    ///
    /// Нужно плановым объектам. Пользователь указывает плановый объект — возможно, уже
    /// выбывший, — а операция идёт над тем, что от него осталось: иначе удалять или
    /// актуализировать план пришлось бы по цепочке вручную. Соответствие однозначно:
    /// дерево плановых объектов ветвится в одну сторону.
    ///
    /// Правила:
    /// — объект в наличии остаётся как есть (он сам себе потомок), поэтому метод
    ///   безопасно звать для любого выбора: фактических объектов он не касается;
    /// — выбывший <b>плановый</b> объект заменяется потомками, которые уцелели и
    ///   <b>сами остались плановыми</b>. Потомок, ставший фактическим, — это уже
    ///   актуализированный объект: по предку с ним ничего не делают;
    /// — выбывший <b>фактический</b> объект не заменяется ничем: операции возможны
    ///   только с объектами в наличии.
    ///
    /// Возвращает null, если продолжать нечем — сообщение уже показано. Иначе список
    /// для операции; если подмена случилась, пользователю о ней сообщается.
    /// </summary>
    protected List<int>? ResolveSurvivingTargets(IReadOnlyList<int> ids)
    {
        IReadOnlyList<MergeObjectInfo> selected;
        try
        {
            selected = Repo.GetObjectsInfo(ids);
        }
        catch (Exception ex)
        {
            Dialog.ShowError($"Не удалось считать информацию об объектах.\n{ex.Message}");
            return null;
        }

        var resolved = new List<int>();
        var substituted = 0; // сколько выбранных заменено потомками
        var lost = 0;        // выбывшие плановые, от которых не осталось планового
        var goneActual = 0;  // выбывшие фактические — с ними операции невозможны

        foreach (var info in selected)
        {
            if (info.Available)
            {
                if (!resolved.Contains(info.Id))
                {
                    resolved.Add(info.Id);
                }

                continue;
            }

            if (!info.Planned)
            {
                goneActual++;
                continue;
            }

            List<int> survivors;
            try
            {
                var descendants = Repo.GetSurvivingDescendants(info.Id);
                survivors = descendants.Count == 0
                    ? new List<int>()
                    : Repo.GetObjectsInfo(descendants)
                        .Where(o => o.Available && o.Planned
                            // ОТРИЦАТЕЛЬНЫЙ потомок (обязанность отдать) годится в замену не
                            // всякому экрану: от планового объекта могло остаться и плановое
                            // ВЫБЫТИЕ (половина пары передачи), а операции, кроме «Удалить»,
                            // «Изменить» и «Актуализировать», с ним невозможны. Там, где
                            // отрицательные разрешены, отбор не сужаем: иначе «Удалить» вместо
                            // недоизъятого −плана подставило бы остаток +плана КОНТРАГЕНТА.
                            && (AllowsNegativeObjects
                                || ((o.Quantity ?? 0) >= 0 && (o.Mass ?? 0d) >= 0d && (o.Sum ?? 0m) >= 0m)))
                        .Select(o => o.Id)
                        .ToList();
            }
            catch (Exception ex)
            {
                Dialog.ShowError($"Не удалось определить, что осталось от выбранного объекта.\n{ex.Message}");
                return null;
            }

            if (survivors.Count == 0)
            {
                lost++;
                continue;
            }

            substituted++;
            foreach (var s in survivors)
            {
                if (!resolved.Contains(s))
                {
                    resolved.Add(s);
                }
            }
        }

        if (resolved.Count == 0)
        {
            if (goneActual > 0 && lost == 0)
            {
                Dialog.ShowMessage(goneActual == 1
                    ? "Объект выбыл: операция с ним невозможна."
                    : "Объекты выбыли: операция с ними невозможна.");
            }
            else
            {
                Dialog.ShowMessage(
                    "Плановый объект выбыл. Операция невозможна.");
            }

            return null;
        }

        if (substituted > 0)
        {
            var tail = string.Empty;
            if (lost > 0)
            {
                tail += $"\nОт {lost} из объектов ничего планового не осталось: объекты пропущены.";
            }

            if (goneActual > 0)
            {
                tail += $"\nПропущено выбывших фактических объектов: {goneActual}.";
            }

            Dialog.ShowMessage(
                (substituted == 1
                    ? "Плановый объект выбыл, но имеет потомков. "
                    : "Некоторые из плановых объектов выбыли, но у них имеются потомки. ")
                + $"Операция будет выполнена над ними: таких объектов {resolved.Count}."
                + tail);
        }
        else if (goneActual > 0 || lost > 0)
        {
            Dialog.ShowMessage(
                $"Некоторые из выбранных объектов выбыли. Операция будет выполнена "
                    + $"над остальными: таких объектов {resolved.Count}.");
        }

        return resolved;
    }

    /// <summary>
    /// ПРЕДУПРЕЖДЕНИЕ О ЗАРЕЗЕРВИРОВАННОМ ОБЪЕКТЕ (решение пользователя, 12.09.2026, п. 13 ТЗ).
    ///
    /// Резерв не запрещает НИЧЕГО — он лишь говорит, что у вещи есть плановый двойник (а у
    /// планового объекта — отложенная под него вещь). Поэтому не отказ, а вопрос: «Да» — работаем
    /// дальше, «Нет» — операция не начинается. Спрашиваем ОДИН раз на весь выбор и ДО второго
    /// окна: там выбор уже сделан.
    ///
    /// Признак берём из базы, а не из строки: строку сюда приносит и перетаскивание из
    /// СПРАВОЧНИКА, где столбцов объекта нет вовсе.
    ///
    /// «Актуализировать» не спрашивает (см. SkipReserveWarning): исполнение плана — это то, ради
    /// чего резерв и заводился. Не спрашивают и СМОТРОВЫЕ окна: там операции нет вовсе.
    /// </summary>
    public bool ConfirmReservedSelection(
        System.Collections.Generic.IReadOnlyList<System.Data.DataRowView> rows)
    {
        if (!ReserveEnabled || SkipReserveWarning || rows is null || rows.Count == 0)
        {
            return true;
        }

        var ids = new System.Collections.Generic.List<int>();
        foreach (var r in rows)
        {
            if (r.Row.Table.Columns.Contains("ID") && r["ID"] is not (null or DBNull))
            {
                ids.Add(System.Convert.ToInt32(r["ID"]));
            }
        }

        if (ids.Count == 0)
        {
            return true;
        }

        bool anyReserved;
        try
        {
            anyReserved = Repo.GetObjectsInfo(ids).Any(i => i.Reserved);
        }
        catch
        {
            // Не прочиталось — не мешаем работать: резерв ничего не запрещает.
            return true;
        }

        if (!anyReserved)
        {
            return true;
        }

        // Вопрос — это ожидание ОТВЕТА пользователя, а не работа Системы: песочные часы,
        // поставленные вызывающим, на время вопроса снимаем (тот же приём, что в MoneyObjectNotice).
        using (UiBusy.Suspend())
        {
            return Dialog.Confirm(
                "Вы выбрали зарезервированный объект. Операция с ним может привести к отмене "
                    + "резервирования. Продолжить?");
        }
    }

    /// <summary>
    /// Не спрашивать про резерв. «Актуализировать» ставит true: она исполняет тот самый план,
    /// ради которого вещь и отложена (п. 15 ТЗ).
    ///
    /// СМОТРОВЫЕ ОКНА НЕ СПРАШИВАЮТ (решение пользователя, 12.09.2026): «Вещественный состав»,
    /// «Составные части», «История объекта», «Поставщики объекта» только ПОКАЗЫВАЮТ объект —
    /// никакой операции, а значит и отмены резерва, за ними не следует.
    /// </summary>
    protected virtual bool SkipReserveWarning => OpensObjectViewer;

    /// <summary>
    /// Оставить из списка только объекты указанного субъекта.
    ///
    /// Нужно обмену после подстановки потомков: уцелевший потомок планового объекта мог
    /// уйти к другому субъекту (его обменяли раньше). Передать чужой объект нельзя, как и
    /// получить объект, не принадлежащий контрагенту, — такие пропускаем и говорим об этом.
    ///
    /// <paramref name="side"/> — как назвать сторону в сообщении: «передать», «получить».
    /// Возвращает null, если не осталось ничего.
    /// </summary>
    protected List<int>? KeepOwnedBy(IReadOnlyList<int> ids, int subjectId, string side)
    {
        if (ids.Count == 0)
        {
            return new List<int>();
        }

        List<int> own;
        try
        {
            own = Repo.GetObjectsInfo(ids)
                .Where(o => o.SubjectId == subjectId)
                .Select(o => o.Id)
                .ToList();
        }
        catch (Exception ex)
        {
            Dialog.ShowError($"Не удалось прочитать владельцев объектов.\n{ex.Message}");
            return null;
        }

        var dropped = ids.Count - own.Count;
        if (dropped > 0)
        {
            Dialog.ShowMessage(own.Count == 0
                ? $"Нечего {side}: всё, что осталось от планового объекта, принадлежит другому субъекту."
                : $"Часть объектов принадлежит другому субъекту и пропущена ({dropped}). "
                    + $"Осталось {side}: {own.Count}.");
        }

        return own.Count == 0 ? null : own;
    }

    /// <summary>Доступна ли кнопка «Актуализировать» (только в «Актуализации»).</summary>
    public virtual bool IsActualizable => false;

    /// <summary>Доступна ли кнопка «Соединить»/«Сплавить» (в «Операции → Соединить»/«Сплавить»).</summary>
    public virtual bool IsMergeable => false;

    /// <summary>
    /// Осмыслен ли ПУСТОЙ ввод (кнопка при отсутствии выбора). Тогда Ctrl+кнопка открывает
    /// пустое окно ручного ввода независимо от выбора (см. CurrentObjectsView.OnMerge).
    /// «Удалить» — вписать объект и запланировать его выбытие без выбора из списка; «Передать»,
    /// «Обменять», «Одолжить» — вписать ещё не существующий объект и провести операцию планово
    /// (решение пользователя).
    /// </summary>
    public virtual bool SupportsManualEntry => false;

    /// <summary>
    /// РУЧНОЙ ВВОД ПО Ctrl+КНОПКА. Обычно это то же, что кнопка при пустом выборе; экран, у
    /// которого пустой выбор ведёт ещё через промежуточное окно («Обменять» со своим
    /// контрагентом — через выбор его объектов), по Ctrl открывает окно ввода сразу.
    /// </summary>
    public virtual bool RunManualEntry()
        => RunSelectionAction(System.Array.Empty<System.Data.DataRowView>());

    /// <summary>
    /// Разрешён ли множественный выбор строк.
    ///
    /// ТЕПЕРЬ ПО УМОЛЧАНИЮ ДА — из любого списка объектов можно ухватить несколько записей
    /// и перетащить их на пункт меню. Прежде выделение было одиночным везде, кроме
    /// «Соединить» и подобных, и перетащить несколько записей не получалось: таблица при
    /// нажатии сбрасывала выделение до одной строки.
    ///
    /// Сколько объектов возьмёт операция — решает она сама (<see cref="MaxChosen"/> и
    /// её собственные проверки), а выделить в списке можно любое число.
    ///
    /// Экраны одиночного выбора (<see cref="PickSingle"/> — «Разрезать», «Разделить»,
    /// «Расплавить», «Разобрать», «Разложить», история) работают ровно с ОДНИМ объектом,
    /// поэтому у них выделение одиночное: множественное только путало (выделить можно
    /// несколько, а операция берёт один).
    /// </summary>
    public virtual bool MultiSelect => !PickSingle;

    /// <summary>Надпись кнопки действия («Соединить» либо «Сплавить»).</summary>
    public virtual string MergeActionText => "Выбрать";

    /// <summary>Подсказка кнопки действия.</summary>
    public virtual string MergeActionTooltip => "Соединить выбранные объекты (не менее двух) в один";

    /// <summary>
    /// Действие кнопки выбора (Соединить/Сплавить/Удалить) над строками нижней таблицы
    /// «выбор». Возвращает true, если действие выполнено (нижнюю таблицу нужно очистить).
    /// Переопределяется в экранах операций.
    /// </summary>
    public virtual bool RunSelectionAction(
        System.Collections.Generic.IReadOnlyList<System.Data.DataRowView> rows) => false;


    // ==================== ВТОРАЯ КНОПКА ДЕЙСТВИЯ ====================
    //
    // Обычному экрану операции кнопка нужна одна: он делает одно дело. Но «Передать/Получить»
    // делает два противоположных, и различить их можно только до перехода во второе окно —
    // там выбор уже сделан (решение пользователя). Отсюда вторая кнопка рядом с первой.
    //
    // Образец — «Выбрать для актуализации»: она тоже стои́т рядом и тоже показывается не
    // всегда. Экранам, которым второе действие ни к чему, здесь ничего переопределять не надо.

    /// <summary>Надпись второй кнопки действия (пусто — кнопки нет).</summary>
    public virtual string SecondActionText => string.Empty;

    /// <summary>Подсказка второй кнопки действия.</summary>
    public virtual string SecondActionTooltip => string.Empty;

    /// <summary>Показывать ли вторую кнопку вообще.</summary>
    public virtual bool ShowSecondAction => false;

    /// <summary>
    /// Доступна ли вторая кнопка сейчас. Показанная, но недоступная кнопка честнее спрятанной:
    /// человек видит, что возможность есть, и понимает по подсказке, чего ей недостаёт.
    /// </summary>
    public virtual bool SecondActionEnabled => true;

    /// <summary>
    /// Второе действие над строками нижней таблицы. <paramref name="blank"/> — начать с чистого
    /// листа (человек держал Ctrl либо ничего не выбрал): выбранное тогда не переносится.
    /// </summary>
    public virtual bool RunSecondSelectionAction(
        System.Collections.Generic.IReadOnlyList<System.Data.DataRowView> rows, bool blank) => false;

    /// <summary>
    /// Принимает ли экран объекты, брошенные на его пункт меню.
    ///
    /// НЕ принимают «Текущие объекты» и «Плановые объекты»: это просто списки, они с
    /// выбором ничего не делают, и бросать в них объекты незачем. Отличаем по типу —
    /// таких классов ровно два, а все прочие экраны наследуются от этого и что-то с
    /// выбором делают.
    /// </summary>
    public virtual bool AcceptsDrop
        => GetType() != typeof(CurrentObjectsViewModel)
           && GetType() != typeof(FutureObjectsViewModel)
           // «Все объекты» — такой же простой список (только ещё и с выбывшими). Бросок на
           // него подсвечивался «плюсиком», а заканчивался отказом «объект не подходит».
           && GetType() != typeof(AllObjectsViewModel);

    /// <summary>
    /// Годится ли объект для этого экрана. Нужно быстрым переходам: записи тащат на
    /// пункт меню из чужого списка, и до открытия операции надо понять, примет ли она
    /// такой объект (элементарный объект нельзя разобрать, фактический —
    /// актуализировать).
    ///
    /// ДОЛЖНО СОГЛАСОВЫВАТЬСЯ с обязательными отборами операции (Locked* / отбор на
    /// панели): там тот же критерий, только на языке запроса. Правя одно, править и другое.
    /// </summary>
    /// <summary>
    /// Годится ли этот экран как приёмник перетаскивания. По умолчанию НЕТ: «Текущие
    /// объекты» и «Плановые объекты» — простые списки, бросать в них объект бессмысленно,
    /// и подсвечивать их не надо. Экраны, которые что-то делают с выбором, отвечают «да».
    /// </summary>
    public virtual bool AcceptsDroppedObjects => false;

    /// <summary>
    /// Экран — СМОТРОВОЙ отчёт по ОДНОМУ объекту (История, Составные части, Вещественный
    /// состав): при перетаскивании открывается прямо по объекту, в т. ч. ВЫБЫВШЕМУ. Такому
    /// экрану не нужен объект в собственном списке «в наличии» — иначе выбывший не открыть.
    /// </summary>
    public virtual bool OpensObjectViewer => false;

    public virtual bool Accepts(bool composite, bool complex, bool planned) => true;

    /// <summary>
    /// Разрешает ли экран работу с ОТРИЦАТЕЛЬНЫМИ (плановое выбытие) объектами. Отрицательный
    /// объект — не полноценный объект, а предполагаемая вторая фаза (выбытие): обычные операции
    /// (соединение, разделение, обмен…) с ним невозможны. Разрешено лишь «Удалить», «Изменить»
    /// и «Актуализировать» — они это переопределяют.
    /// </summary>
    protected virtual bool AllowsNegativeObjects => false;

    /// <summary>
    /// То же для внешних проверок (перетаскивание С ДЕРЕВА в левое меню): у узла дерева строки
    /// списка нет, и <see cref="AcceptsRow"/> к нему неприменим — признак приезжает в
    /// <see cref="DraggedObject.Negative"/>, а сверяться ему надо с этим свойством.
    /// </summary>
    public bool AcceptsNegativeObjects => AllowsNegativeObjects;

    /// <summary>Строка — отрицательный (плановое выбытие) объект: любое число &lt; 0.</summary>
    private static bool IsRowNegative(DataRowView row)
        => Num(row, "Количество") < 0 || Num(row, "Масса") < 0 || Num(row, "Сумма") < 0;

    /// <summary>
    /// Отклонить выбор, если среди строк есть отрицательный (плановое выбытие) объект, а экран
    /// такие не принимает. Для выбора кнопкой/двойным щелчком (перетаскивание отсекает
    /// <see cref="AcceptsRow"/>). Возвращает true и показывает сообщение — операцию не начинать.
    /// </summary>
    public bool RejectNegativeSelection(IReadOnlyList<DataRowView> rows)
    {
        if (AllowsNegativeObjects || rows is null)
        {
            return false;
        }

        foreach (var row in rows)
        {
            if (IsRowNegative(row))
            {
                Dialog.ShowMessage(
                    "Операция с ним невозможна: для отрицательного планового объекта "
                        + "доступны «Удалить», «Изменить» и «Актуализировать».");
                return true;
            }
        }

        return false;
    }

    /// <summary>То же по строке списка — признаки берутся из её столбцов.</summary>
    public bool AcceptsRow(DataRowView row)
    {
        // Отрицательный (плановое выбытие) объект: обычные операции с ним невозможны — только
        // «Удалить»/«Изменить»/«Актуализировать» (они разрешают). Курсор покажет запрет ещё до броска.
        if (!AllowsNegativeObjects && IsRowNegative(row))
        {
            return false;
        }

        // Денежный объект (правила г/д): номинал > 0 и нет количества/массы. Если операция
        // деньги не принимает — сразу отказ (курсор покажет запрет ещё до броска).
        if (!AllowsMoney && IsMoneyRow(row))
        {
            return false;
        }

        // Обязательный отбор по количеству операции (Locked*) — проверяем и при перетаскивании,
        // а не только по кнопке. Иначе объект с «неподходящим» количеством (например, 0 при
        // «Разделить» c отбором «>1») разрешалось бросить, и запрет срабатывал уже после броска.
        if (!QuantityMatchesLock(row))
        {
            return false;
        }

        // ТО ЖЕ ПРО РАЗРЯД. Операция может навязывать мир (LockedPlanned): актуализация берёт
        // только плановые объекты, одалживание — только фактические (одолжить можно лишь то, что
        // есть). Передача и обмен разряд НЕ навязывают (LockedPlanned = null): плановый объект
        // передать можно, он при этом авто-удаляется, а между субъектами пишется плановая пара.
        // В списке неподходящий объект и не показан, а вот перетаскиванию отбор был не виден:
        // пункт зеленел, а после броска приходило «объект не подходит для этой операции».
        if (LockedPlanned is { } lp
            && !PlannedChoiceAccepts(lp, Flag(row, "Плановый"), IsObligationRow(row.Row)))
        {
            return false;
        }

        // И ПРО МОМЕНТ ОТБОРА. Первые окна операций открываются на «сейчас» (решение пользователя,
        // 22.09.2026), и плановый объект со сроком позже него окно не показывает. Перетаскиванию
        // это тоже должно быть видно – иначе пункт зеленел, а после броска приходило «объект не
        // подходит». Выбывшие объекты смотровых окон здесь не отсекаются: их решает DropTarget.
        //
        // СВЕРЯЕМСЯ С УМОЛЧАНИЕМ ОКНА, А НЕ С ЕГО ТЕКУЩИМ ОТБОРОМ (найдено пользователем,
        // 22.09.2026, тест 74): текущий отбор – случайность хождения по меню. Он ставится при
        // ОТКРЫТИИ окна («сейчас» на тот миг) и потом не двигается, поэтому объект, созданный
        // позже последнего захода, посещённые окна отвергали, а непосещённые принимали – и набор
        // доступных пунктов в правом меню менялся от того, гуляли ли по меню. Умолчание постоянно,
        // и окно всё равно приводит отбор к нему, когда его открывают броском.
        if (FilterByDate
            && row.Row.Table.Columns.Contains("Дата создания")
            && row["Дата создания"] is DateTime created
            && created > EndOfMinute(DefaultFilterMoment))
        {
            return false;
        }

        return Accepts(Flag(row, "Составной"), Flag(row, "Сложный"), Flag(row, "Плановый"));
    }

    /// <summary>Подходит ли количество строки под обязательный отбор операции (Locked = «&lt;=1» / «&gt;1»).</summary>
    private bool QuantityMatchesLock(DataRowView row)
    {
        if (LockedQuantity is not { } lq)
        {
            return true; // операция не навязывает отбор по количеству
        }

        var qty = Num(row, "Количество"); // нет/пусто → 0
        return lq switch
        {
            // Пустое количество считается нулём (см. выше), поэтому весовой и денежный объект
            // проходят «≥ 0» и «0 ≤ К ≤ 1» — ровно как в отборе списка (QuantityFilterWhere).
            ">=0" => qty >= 0,
            ">0" => qty > 0,
            "=1" => qty == 1,
            "0..1" => qty >= 0 && qty <= 1,
            "<0" => qty < 0,
            "<=1" => qty <= 1,
            ">1" => qty > 1,
            _ => true,
        };
    }

    /// <summary>Денежный ли объект строки: номинал (столбец БД «Сумма») > 0 и нет количества/массы.</summary>
    private static bool IsMoneyRow(DataRowView row)
        => Num(row, "Сумма") != 0 && Num(row, "Количество") == 0 && Num(row, "Масса") == 0;

    /// <summary>Числовое значение столбца строки (нет столбца/пусто — 0).</summary>
    private static double Num(DataRowView row, string column)
        => row.Row.Table.Columns.Contains(column) && row[column] is not (null or DBNull)
            ? Convert.ToDouble(row[column])
            : 0;

    /// <summary>Признак объекта из строки списка (нет столбца — считаем, что не задан).</summary>
    protected static bool Flag(DataRowView row, string column)
        => row.Row.Table.Columns.Contains(column)
           && row[column] is not (null or DBNull)
           && Convert.ToBoolean(row[column]);

    /// <summary>
    /// Просьба к экрану: положить эти объекты в нижнюю таблицу выбора и запустить
    /// действие операции. Так работает быстрый переход перетаскиванием.
    ///
    /// Таблицей выбора распоряжается сам экран (она живёт в разметке, а не в модели),
    /// поэтому модель лишь передаёт просьбу. Заполнить таблицу ОБЯЗАТЕЛЬНО: иначе, нажав
    /// «Назад» во втором окне, пользователь увидит пустой выбор, хотя объекты выбирал.
    /// </summary>
    public event Action<IReadOnlyList<int>>? ChosenRequested;

    /// <summary>
    /// Объект не годится этой операции — сообщение с ТОЧНОЙ причиной: не найден, выбыл,
    /// принадлежит другому субъекту, либо не подходит по структуре/количеству/разряду
    /// (последнее уточняет <see cref="SuitabilityHint"/>, переопределяемый экранами).
    /// </summary>
    public void ShowNotSuitableMessage(IReadOnlyList<int> ids)
        => Dialog.ShowMessage(BuildNotSuitableMessage(ids));

    private string BuildNotSuitableMessage(IReadOnlyList<int> ids)
    {
        const string generic = "Объект не подходит для этой операции или уже выбыл.";
        if (ids is null || ids.Count == 0)
        {
            return generic;
        }

        try
        {
            var infos = Repo.GetObjectsInfo(ids);
            var mine = CurrentSubjectId() ?? 0;

            foreach (var id in ids)
            {
                var info = infos.FirstOrDefault(i => i.Id == id);
                if (info is null)
                {
                    return "Объект не найден – возможно, он уже удалён или изменён. Обновите список и повторите.";
                }

                if (!info.Available)
                {
                    return $"Объект «{info.Name}» уже выбыл – операция с ним невозможна.";
                }

                if (!AllowsNegativeObjects && (info.Quantity < 0 || info.Mass < 0 || info.Sum < 0))
                {
                    return $"Объект «{info.Name}» – плановое выбытие (отрицательный плановый объект). " +
                           "Эта операция с ним невозможна: доступны «Удалить», «Изменить» и «Актуализировать».";
                }

                if (mine != 0 && info.SubjectId != 0 && info.SubjectId != mine)
                {
                    return $"Объект «{info.Name}» принадлежит другому субъекту (возможно, передан контрагенту) – операция невозможна.";
                }

                // ОБЯЗАТЕЛЬСТВО там, где операция его не берёт. Причина своя, а не общая:
                // отбор «Пл» навязан перечёркнутым значком, но по значку не догадаться, почему
                // именно этот объект отвергнут.
                if (LockedPlanned == PlannedNotObligation && info.Obligation)
                {
                    return $"Объект «{info.Name}» – обязательство (плановый, с контрагентом). " +
                           "Обещанное передаётся в том виде, в котором обещано, поэтому его нельзя " +
                           "собирать, резать, делить, разбирать, сплавлять, расплавлять и раскладывать. " +
                           "Доступны «Передать», «Обменять», «Изменить», «Актуализировать» и «Удалить».";
                }

                if (LockedPlanned is { } lockedPl
                    && !PlannedChoiceAccepts(lockedPl, info.Planned, info.Obligation))
                {
                    return lockedPl == PlannedActual
                        ? $"Объект «{info.Name}» – плановый, а эта операция берёт только фактические."
                        : $"Объект «{info.Name}» – фактический, а эта операция берёт только плановые.";
                }

                var hint = SuitabilityHint(info);
                if (hint is not null)
                {
                    return hint;
                }
            }
        }
        catch
        {
            // Не удалось прочитать объекты — покажем общее сообщение.
        }

        return generic;
    }

    /// <summary>
    /// Точная причина, по которой ИМЕННО ЭТОТ объект не годится экрану (не та структура,
    /// не то количество, не тот разряд). null — по этим признакам подходит. Экраны с
    /// ограничениями (Разрезать, Разделить, Разобрать, Расплавить, Разложить,
    /// Актуализировать) переопределяют.
    /// </summary>
    protected virtual string? SuitabilityHint(MergeObjectInfo info) => null;

    /// <summary>Передать экрану объекты, перетащенные на пункт меню.</summary>
    /// <summary>
    /// Объекты, ждущие своего экрана. Нужны, потому что бросок случается РАНЬШЕ, чем
    /// экран построен: сделать его текущим — не то же, что создать его разметку. Пока
    /// разметки нет, слушателя тоже нет, и просьбу некому исполнить.
    ///
    /// Поэтому просьба сохраняется здесь, а экран, появившись, забирает её сам.
    /// </summary>
    public IReadOnlyList<int>? PendingChosen { get; set; }

    /// <summary>Передать экрану объекты, перетащенные на пункт меню.</summary>
    public bool RequestChosen(IReadOnlyList<int> ids)
    {
        PendingChosen = ids;

        // Экран уже есть — исполнит сразу; иначе заберёт при открытии.
        ChosenRequested?.Invoke(ids);
        return true;
    }

    /// <summary>
    /// ОТКРЫТЬ СМОТРОВОЙ ОТЧЁТ ПРЯМО ПО НОМЕРУ ОБЪЕКТА — для переноса С ДЕРЕВА ИЛИ ИЗ СЕТИ
    /// (решение пользователя, 10.09.2026): там строки списка нет, есть только объект.
    ///
    /// ЗАЧЕМ МИМО ТАБЛИЦЫ ВЫБОРА. Таблица выбора смотрового окна показывает НАЛИЧИЕ, и
    /// ВЫБЫВШИЙ объект в ней не находится — бросок отвергался словами «объект уже выбыл». Но
    /// вещественность, вложенность, история и поставщики у выбывшего объекта определяются так
    /// же, как у текущего: прошлое никуда не делось. Строку списка подделываем той же парой
    /// значений, что читает <see cref="RunSelectionAction"/>, — номером и названием.
    /// </summary>
    public bool RunSelectionActionById(int objectId)
    {
        if (objectId <= 0)
        {
            return false;
        }

        var name = string.Empty;
        try
        {
            name = Repo.GetObjectsInfo(new[] { objectId }).FirstOrDefault()?.Name ?? string.Empty;
        }
        catch
        {
            // Имя — только для заголовка окна: не прочиталось, значит окно назовётся номером.
        }

        var table = new DataTable("Объекты");
        table.Columns.Add("ID", typeof(int));
        table.Columns.Add("Название", typeof(string));
        table.Rows.Add(objectId, name);
        return RunSelectionAction(new[] { table.DefaultView[0] });
    }

    /// <summary>
    /// РАЗРЕШИТЬ ОБРАЗЕЦ СПРАВОЧНИКА В ОБЪЕКТ: текущий объект субъекта по этому названию, а
    /// если такого нет — последний ВЫБЫВШИЙ. Возвращает 0, когда объекта нет вовсе, и −1,
    /// когда искать не у кого: текущий субъект не выбран.
    ///
    /// ДВА РАЗНЫХ «НЕТ» РАЗЛИЧАЮТСЯ НАРОЧНО: зовущий говорит человеку «Выберите субъекта» или
    /// «объектов по такому образцу нет» — это разные причины и разные действия. Общее «объект
    /// не подходит» на смотровом окне («История», «Составные части», «Вещественный состав»)
    /// было бы вдобавок неправдой: они не операции, и «подходить» им нечему.
    ///
    /// Нужен смотровым окнам, которые открываются прямо по перетащенному объекту: им довольно
    /// знать его номер, собственный список им не нужен.
    /// </summary>
    public int ResolveObjectByCatalog(int catalogRef)
    {
        var subj = CurrentSubjectId() ?? 0;
        if (subj == 0)
        {
            return -1;
        }

        return Repo.FindCurrentObjectByCatalog(subj, catalogRef, AllowsNegativeObjects)
               ?? (OpensObjectViewer
                   ? Repo.FindDepartedObjectByCatalog(subj, catalogRef, AllowsNegativeObjects) ?? 0
                   : 0);
    }

    /// <summary>
    /// Сказать, почему по образцу справочника объект не нашёлся: <paramref name="resolved"/> —
    /// то, что вернул <see cref="ResolveObjectByCatalog"/> (−1 — субъект не выбран, 0 — объектов
    /// по образцу нет). Слова те же, что и на общем пути через таблицу выбора.
    /// </summary>
    public void ShowCatalogResolveFailure(int resolved)
        => Dialog.ShowMessage(resolved < 0
            ? "Выберите субъекта."
            : "Объектов по указанному образцу из справочника нет ни среди текущих, ни среди выбывших.");

    /// <summary>
    /// Объекты перетащены ИЗ СПРАВОЧНИКА («Добавить» или экран «Объекты»): пришли ссылки
    /// справочника (образцы), а не сами текущие объекты. По каждому образцу ищем ЕДИНСТВЕННЫЙ
    /// текущий объект субъекта (такой в базе один — одинаковые авто-соединяются) и передаём
    /// уже его. Если ни по одному образцу текущего объекта нет — сообщаем причину, а не общее
    /// «объект не найден».
    /// </summary>
    public bool RequestChosenFromCatalog(IReadOnlyList<int> catalogRefs)
    {
        var subj = CurrentSubjectId() ?? 0;
        if (subj == 0)
        {
            Dialog.ShowMessage("Выберите субъекта.");
            return false;
        }

        var objectIds = new List<int>();
        foreach (var cref in catalogRefs)
        {
            // Отрицательный (плановое выбытие) объект образцом годится только там, где он вообще
            // допустим: «Удалить», «Изменить», «Актуализировать». Прочим операциям он не нужен —
            // подставленный, он лишь довёл бы пользователя до отказа в самом конце.
            var found = Repo.FindCurrentObjectByCatalog(subj, cref, AllowsNegativeObjects);

            // ТЕКУЩЕГО НЕТ — ИЩЕМ СРЕДИ ВЫБЫВШИХ, но только там, где выбывший вообще годится
            // (смотровые окна: «История объекта»). Операциям выбывший объект ни к чему — с ним
            // ничего не сделать, — а истории он нужен наравне с текущим: она для того и есть,
            // чтобы посмотреть, что с объектом сталось (замечено пользователем).
            if (found is null && OpensObjectViewer)
            {
                found = Repo.FindDepartedObjectByCatalog(subj, cref, AllowsNegativeObjects);
            }

            if (found is int oid && !objectIds.Contains(oid))
            {
                objectIds.Add(oid);
            }
        }

        if (objectIds.Count == 0)
        {
            Dialog.ShowMessage(OpensObjectViewer
                ? "Объектов по указанному образцу из справочника нет ни среди текущих, ни среди выбывших."
                : "Среди текущих объектов нет ни одного по указанному образцу из справочника.");
            return false;
        }

        return RequestChosen(objectIds);
    }

    /// <summary>
    /// Сколько объектов операции нужно как минимум. «Соединить» — два, остальным хватает
    /// одного.
    ///
    /// Нужно быстрым переходам: перетащили меньше, чем требуется, — открывается ПЕРВОЕ
    /// окно с уже заполненной таблицей выбора, чтобы добавить остальные. Перетащили
    /// достаточно — сразу второе окно, ведь выбор сделан.
    /// </summary>
    public virtual int MinChosen => 1;

    /// <summary>
    /// Запускать ли действие сразу, как только объекты набраны перетаскиванием на пункт
    /// меню. Для большинства операций — да (выбор сделан, ждать нечего). «Передать»
    /// возвращает false: получателя выбирают в этом же окне уже ПОСЛЕ набора объектов,
    /// поэтому экран должен остаться открытым, а не проваливаться в действие.
    /// </summary>
    public virtual bool AutoRunAfterChosen => true;

    /// <summary>Максимум объектов в таблице выбора (0 — без ограничения). Для «Разрезать» — 1.</summary>
    public virtual int MaxChosen => 0;

    /// <summary>Сообщение при попытке выбрать больше объектов, чем допустимо.</summary>
    public void ShowChosenLimitMessage()
        => Dialog.ShowMessage("Для этой операции можно выбрать только один объект.");

    /// <summary>
    /// Отказ показан сообщением НЕ О СОСТАВЕ ВЫБОРА (контрагент не выбран, нет текущего субъекта):
    /// нижней таблицей выбора тогда не мигаем (решение пользователя, 22.09.2026). Сбрасывает окно
    /// перед каждым действием (см. CurrentObjectsView.RunWatched).
    /// </summary>
    public bool OffSelectionMessage { get; set; }

    /// <summary>Сообщение-отказ, к составу выбора не относящееся (см. <see cref="OffSelectionMessage"/>).</summary>
    protected void ShowOffSelection(string message)
    {
        OffSelectionMessage = true;
        Dialog.ShowMessage(message);
    }

    /// <summary>
    /// СКОЛЬКО ОБЪЕКТОВ ВЗЯТО — СЛОВАМИ, А НЕ ЧИСЛОМ (правка формулировок по замечанию
    /// пользователя). «а выбрано: 1» читается как отладочная строка; человеку надо «а выбран
    /// один». Точное число здесь ничего и не решает: важно только «ни одного / один /
    /// несколько», а что именно делать дальше, сообщение говорит отдельной фразой.
    ///
    /// ПОБОЧНАЯ ПОЛЬЗА — ПЕРЕВОД. Число внутри строки делало её неповторимой, и словарь
    /// (Lang.T ищет сообщение целиком) такую строку найти не мог: по-английски эти сообщения
    /// не показывались вовсе. Строка без числа переводится как всякая другая.
    /// </summary>
    protected static string ChosenCountWords(int chosen) => chosen switch
    {
        0 => "не выбрано ни одного",
        1 => "выбран один",
        _ => "выбрано несколько",
    };

    /// <summary>
    /// Актуализировать выбранный объект. Базовое поведение переопределяется в
    /// «Операции → Актуализировать» (там открывается окно правки).
    /// </summary>
    [RelayCommand]
    private void Actualize()
    {
        var row = SelectedRow;
        if (row is null)
        {
            Dialog.ShowMessage("Выберите объект для актуализации.");
            return;
        }

        if (!row.Row.Table.Columns.Contains("ID"))
        {
            return;
        }

        var idVal = row["ID"];
        if (idVal is null or DBNull)
        {
            return;
        }

        PerformActualize(idVal);
    }

    /// <summary>
    /// Выполнить актуализацию выбранного объекта. По умолчанию — прямой перевод в
    /// текущие (с подтверждением). «Операции → Актуализировать» переопределяет, открывая
    /// окно правки свойств.
    /// </summary>
    protected virtual void PerformActualize(object idVal)
    {
        if (!Dialog.Confirm("Перевести объект в разряд фактических (реально существующих)?", "Актуализация"))
        {
            return;
        }

        try
        {
            Repo.ActualizeObject(idVal);
            Load();
        }
        catch (Exception ex)
        {
            Dialog.ShowError($"Не удалось актуализировать объект.\n{ex.Message}");
        }
    }
}
