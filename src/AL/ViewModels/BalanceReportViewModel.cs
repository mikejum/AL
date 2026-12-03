using System.Collections.ObjectModel;
using System.Data;
using System.Globalization;
using AL.Data;
using AL.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace AL.ViewModels;

/// <summary>Параметры отчёта «Остатки-обороты», собранные в окне настройки.</summary>
public sealed record BalanceReportParams(
    IReadOnlyList<int> SubjectIds,
    DateTime? From,
    DateTime To,
    bool UseQty,
    bool UseMass,
    bool UseSum,
    bool UseOpening,
    bool UseTurnover,
    bool UseClosing,
    bool TurnoverNet,
    bool ShowIncome,
    bool ShowExpense,
    IReadOnlyList<CharacteristicKey> Hierarchy,
    /// <summary>
    /// Не показывать строки с ПУСТЫМ значением характеристики («(не задано)»). Нули в
    /// числовых полях при этом остаются видимыми — это не «пустые значения». Пустое
    /// значение известно ДО подсчёта, поэтому такая группа отсекается до вычисления
    /// (см. Rebuild) — это и экономит время.
    /// </summary>
    bool HideEmpty = false,
    /// <summary>
    /// Не показывать строки, где ВСЕ показываемые числовые значения нулевые. Проверяется при
    /// подсчёте строки: если ни одно значение (остатки/обороты) не отлично от нуля — строку
    /// пропускаем (и не показываем, и не считаем далее).
    /// </summary>
    bool HideZeroRows = false,
    /// <summary>
    /// Показывать числовое поле «Стоимость». Стоимость движения = его ИЗМЕРИТЕЛЬ (количество,
    /// масса или номинал — по тому полю, которым объект задан) × ЦЕНА объекта из «Справочника
    /// объектов». ВАЛЮТА ОТЧЁТА берётся по НОМИНАЛУ, есть у неё цена или нет; деньги основной
    /// валюты в отчёте по другой валюте — по номиналу, делённому на цену валюты отчёта.
    /// </summary>
    bool UseCost = false,
    /// <summary>
    /// Показывать числовое поле «Рабочее время» — труд, вложенный в объекты. Складывается по
    /// остаткам и оборотам наравне с количеством, массой и номиналом.
    /// </summary>
    bool UseWorkTime = false,
    /// <summary>
    /// В ЧЁМ ПОКАЗЫВАТЬ «РАБОЧЕЕ ВРЕМЯ»: false — в натуральном измерителе (само время, как и
    /// было), true — в стоимостном (время × «Цена рабочего времени за единицу» из настройки
    /// отчёта). Пара радиокнопок под самим полем; при выключенном
    /// <see cref="UseWorkTime"/> ни на что не влияет.
    ///
    /// НЕ ПУТАТЬ С <see cref="UseWorkCost"/>: тот прибавляет труд К СТОИМОСТИ, а этот меняет
    /// измеритель у САМОГО СТОЛБЦА «Рв» — столбцы разные, и настройки у них разные.
    /// </summary>
    bool WorkInMoney = false,
    /// <summary>
    /// Считать стоимость С УЧЁТОМ ТРУДА: к стоимости движения прибавляется его рабочее время,
    /// умноженное на «Цену рабочего времени за единицу» («Параметры системы»). Осмысленно
    /// только вместе с <see cref="UseCost"/>.
    /// </summary>
    bool UseWorkCost = false,
    /// <summary>
    /// НЕ ПОКАЗЫВАТЬ НУЛИ В ЯЧЕЙКАХ: нулевое значение выводится пустотой. Это не то же, что
    /// «не показывать строки со всеми нулями» (<see cref="HideZeroRows"/>): строка остаётся,
    /// пустеют только её нулевые ячейки — так в таблице видно лишь то, что есть.
    /// </summary>
    bool HideZeroValues = false,
    /// <summary>
    /// На какой момент брать цену: false — на ТЕКУЩИЙ момент Системы («Параметры системы»),
    /// true — на КОНЕЦ ПЕРИОДА отчёта. Цена берётся из «Архива цен» — последняя запись не позже
    /// этого момента.
    /// </summary>
    bool PriceAtPeriodEnd = false,
    // Коэффициенты перевода для «Количества» и «Массы»: false — современные, true — на конец
    // периода отчёта (см. Factor: значение – от собственного измерителя названия).
    bool UseFactors = false,
    bool FactorAtPeriodEnd = false,
    // ===== Иконочные фильтры настройки отчёта (как на панели операций) =====
    /// <summary>Мир: null — оба, false — объекты в наличии, true — плановые. Заменяет прежний
    /// параметр системы «Строить Остатки-обороты по». (Оба мира сразу могут задваивать копии.)</summary>
    // ОТБОР «Пл» — ЧЕТЫРЬМЯ ЗНАЧЕНИЯМИ, как в списках объектов: 0 — фактический, 1 — плановый,
    // 2 — обязательство, 3 — не обязательство; null — не отбирать (оба мира). Прежде отбор был
    // двоичным (bool?) и от того же отбора на прочих экранах отличался и значками, и смыслом.
    int? FilterPlanned = 0,
    /// <summary>Отбор «Составной»: null — не отбирать.</summary>
    bool? FilterComposite = null,
    /// <summary>Отбор «Сложный»: null — не отбирать.</summary>
    bool? FilterComplex = null,
    /// <summary>Отбор по типу: null — не отбирать; 0 штучный, 1 весовой, 2 денежный.</summary>
    int? FilterObjectType = null,
    /// <summary>Отбор «Рз» (резервирование): null — не отбирать, false — свободные,
    /// true — зарезервированные (решение пользователя, 12.09.2026).</summary>
    int? FilterReserve = null,
    /// <summary>Отбор по количеству: null — не отбирать; «&lt;=1» / «&gt;1».</summary>
    string? FilterQuantity = null,
    /// <summary>Считать БЕЗ просроченных плановых объектов: плановый объект, чья плановая дата
    /// прошла на ТЕКУЩИЙ момент (не на дату отчёта), из подсчёта исключается.</summary>
    bool ExcludeOverdue = false,
    /// <summary>
    /// СЧИТАТЬ ПЛАНОВЫЕ ОБЪЕКТЫ ПО МОМЕНТУ ОПЕРАЦИИ (решение пользователя, 10.09.2026):
    /// в отчёт идут только те плановые, чей момент операции (он же срок) не позже ТЕКУЩЕГО
    /// момента. False — по моменту регистрации, как прежде: план виден с того дня, как записан,
    /// даже если срок его ещё не подошёл.
    /// </summary>
    bool PlannedByArrival = false,
    /// <summary>Дерево строк раскрыто целиком с самого начала – ПО УМОЛЧАНИЮ (решение пользователя, 21.10.2026; с 15.10.2026 отчёт
    /// открывался свёрнутым до верхнего уровня). false – свёрнуто (так зовут только тесты).</summary>
    bool TreeAllExpanded = true,
    /// <summary>Свойства, ВЫНЕСЕННЫЕ В ЗАГОЛОВОК (перекрёстный отчёт): их значения становятся
    /// столбцами (вложенно, до двух уровней), а строки — обычная иерархия. Пусто — обычный отчёт.</summary>
    IReadOnlyList<CharacteristicKey>? ColumnHierarchy = null,
    /// <summary>
    /// ПРИНИМАТЬ ВО ВНИМАНИЕ МОМЕНТ РЕГИСТРАЦИИ. Обычно движение считается случившимся в
    /// МОМЕНТ ОПЕРАЦИИ — и это правильно: операция произошла тогда, когда произошла. Но
    /// записать её могли позже, задним числом, и до этой записи о ней никто не знал.
    ///
    /// Включено — движение попадает в отчёт по ПОЗДНЕЙШЕМУ из двух моментов: операции и
    /// регистрации. Смысл: показать не только «что случилось на момент», но и «что на этот
    /// момент было видно». Пример: текущий момент 10 января, операция проведена 5 января, но
    /// зарегистрирована 10-го. Обычный отчёт на 7 января её покажет, отчёт с этой галочкой —
    /// нет: 7-го о ней ещё не знали.
    /// </summary>
    bool UseRegistrationMoment = false,
    /// <summary>
    /// ВАЛЮТА ОТЧЁТА (учётная). Пусто — основная валюта из «Параметров системы», и отчёт
    /// считается как прежде. Иначе «Стоимость» пересчитывается в эту валюту: объекты в ней
    /// берутся по номиналу, прочие — измеритель × цена ÷ <see cref="ReportCurrencyPrice"/>.
    /// </summary>
    string? ReportCurrency = null,
    /// <summary>
    /// ЦЕНА ЕДИНИЦЫ валюты отчёта в основной валюте (сколько рублей за доллар): на неё
    /// делится стоимость прочих объектов. Читает настройка отчёта, сюда приходит готовой.
    /// 1 — отчёт в основной валюте. NULL — цена валюты НЕИЗВЕСТНА: пересчитывать не через
    /// что, и в пересчитываемых ячейках вместо чисел встанет «?».
    /// </summary>
    decimal? ReportCurrencyPrice = 1m,
    /// <summary>
    /// НАЗВАНИЕ ЭТАЛОНА — денежного объекта, по цене которого пересчитана «Стоимость». Идёт
    /// в заголовок окна: валюту могут нести несколько объектов с разными ценами, и сказать
    /// «в долларах» мало — надо назвать, по какому именно доллару считано.
    /// </summary>
    string? ReportStandard = null,
    /// <summary>
    /// ОБОРОТЫ НАРАСТАЮЩИМ ИТОГОМ (решение пользователя, 21.09.2026): у промежутков (вкладка
    /// «Периоды», в строках или в заголовке) оборот считается не за сам промежуток, а с НАЧАЛА
    /// ОТЧЁТНОГО ПЕРИОДА по его конец: январь – за январь, февраль – за январь и февраль. Касается
    /// только оборотов; без промежутков ни на что не влияет.
    /// </summary>
    bool TurnoverCumulative = false,
    /// <summary>
    /// ЧИСЛОВОЕ ПОЛЕ «ИЗНОС» (решение пользователя, 01.10.2026): только у фактических объектов,
    /// зарезервированных НЕОБЯЗАТЕЛЬСТВОМ (будущее «Удалить»), и только в остатках. Износ на момент
    /// остатка = P1 / (P1 + P2): P1 – от поступления партии до момента остатка, P2 – от него до срока
    /// необязательства (предполагаемого выбытия). См. WearRule.
    /// </summary>
    bool UseWear = false,
    /// <summary>
    /// СТОИМОСТЬ С УЧЁТОМ ИЗНОСА (решение пользователя, 01.10.2026): стоимость объекта (сперва с трудом,
    /// если отмечено) уменьшается на его износ – см. WearRule. Только вместе с <see cref="UseCost"/>.
    /// </summary>
    bool UseCostWear = false,
    /// <summary>
    /// ЧИСЛОВЫЕ ПОЛЯ «ОБЪЁМ», «ДЛИНА», «ПЛОЩАДЬ» (этап 6 «новых измерителей», 02.10.2026): как «Масса» –
    /// сумма по остаткам и оборотам; пустое у объекта заполняется переводом по прямому коэффициенту.
    /// </summary>
    bool UseVolume = false,
    bool UseLength = false,
    bool UseArea = false,
    /// <summary>
    /// ПОЛЬЗОВАТЕЛЬСКИЕ ИЗМЕРИТЕЛИ (решение пользователя, 05.10.2026; тест 155): числовые поля объектов
    /// (категория-путь и имя поля, см. NumericField). Значение у объекта – значение поля у его названия
    /// (текущее, без истории) × собственная величина объекта; столбцы ведут себя как «Масса». null – нет.
    /// </summary>
    IReadOnlyList<CharacteristicKey>? UserMeasures = null,
    /// <summary>
    /// ЕДИНИЦЫ ОТЧЁТА (решение пользователя, 06.10.2026): код измерителя → единица, в которой показывать его столбец
    /// (величины в базе – в основной единице, показ делится на соотношение). null либо нет измерителя – основная.
    /// </summary>
    IReadOnlyDictionary<int, AL.Data.MeasureUnit>? Units = null,
    /// <summary>
    /// ЕДИНИЦЫ ПОЛЬЗОВАТЕЛЬСКИХ ИЗМЕРИТЕЛЕЙ (решение пользователя, 09.10.2026): по номеру в <see cref="UserMeasures"/>; null либо
    /// нет номера – основная (имя поля).
    /// </summary>
    IReadOnlyList<AL.Data.MeasureUnit?>? UserUnits = null,
    /// <summary>
    /// «ПРИБЫЛЬ/УБЫТОК» (решение пользователя, 11.10.2026): прирост Труда за промежуток – Труд на конец минус Труд на начало;
    /// характеризует обороты, в остатках – крестик. Во времени.
    /// </summary>
    bool UseProfit = false,
    /// <summary>Единица времени «Прибыли/Убытка» (null – основная, часы).</summary>
    AL.Data.MeasureUnit? ProfitUnit = null,
    /// <summary>
    /// «ЧИСЛО ОДНОИМЕННЫХ ОБЪЕКТОВ (КУЧ)» (решение пользователя, 12.10.2026): одно название – один объект, независимо от прочего
    /// (куч, количества, плана, резерва, знака). Остатки – число названий в наличии, обороты – прирост.
    /// </summary>
    bool UseNameCount = false,
    /// <summary>
    /// «НЕ ПОКАЗЫВАТЬ ВЕТВИ С ПУСТЫМ ЗНАЧЕНИЕМ» (решение пользователя, 12.10.2026; Shift+Пробел): строка со значением «(н/з)» на
    /// любом уровне иерархии прячется ВМЕСТЕ СО ВСЕМ, ЧТО НИЖЕ. Итоги строк выше прежние – прячется только показ. У склейки
    /// уровней ветвь пуста, когда пусты все её поля. Не путать с <see cref="HideEmpty"/>: та прячет пустую строку, лишь если и
    /// ниже одни н/з.
    /// </summary>
    bool HideEmptyBranches = false,
    /// <summary>Числовые поля «Потребленное время» (Пв) и «Отработанное время» (Ов) – накопители Труда (решение пользователя,
    /// 14.10.2026): складываются по остаткам и оборотам, в единице времени Труда.</summary>
    bool UseConsumed = false,
    bool UseSpent = false,
    /// <summary>Единицы Ов и Пв – свои списки единиц времени (14.10.2026); null – текущая.</summary>
    AL.Data.MeasureUnit? SpentUnit = null,
    AL.Data.MeasureUnit? ConsumedUnit = null,
    /// <summary>Пресет периода настройки («Текущий год», «По умолчанию»…; null либо «Произвольный» – даты) – для строки состояния
    /// отчёта (19.10.2026).</summary>
    string? PeriodPreset = null,
    bool? FilterSubjectLink = null)
{
    /// <summary>Показывается ли поле измерителя.</summary>
    public bool Uses(AL.Data.Measure m) => m.Code switch
    {
        0 => UseQty,
        1 => UseMass,
        2 => UseSum,
        3 => UseVolume,
        4 => UseLength,
        _ => UseArea
    };
}

/// <summary>Столбец таблицы отчёта: ключ данных и двухстрочная шапка группы + поле.</summary>
public sealed record ReportColumn(string Key, string GroupLine1, string GroupLine2, string FieldCaption, bool RightAlign,
    string ComboLine = "", string UnitLine = "")
{
    /// <summary>Поле одной строкой (выгрузка, форма): «Масса (тонна)».</summary>
    public string FieldWithUnit(string field) => UnitLine.Length == 0 ? field : $"{field} ({UnitLine})";
}

/// <summary>
/// Столбец ЗНАЧЕНИЙ в режиме «Форма»: ключ данных и подпись — значение строки отчёта
/// (см. <see cref="BalanceReportViewModel.FormColumns"/>).
/// </summary>
public sealed record ReportFormColumn(string Key, string Caption);

/// <summary>Столбец формы со значением заголовочного свойства: ключ, подпись и выравнивание
/// (у «Цены» — по правому краю, она число).</summary>
public sealed record ReportFormNameColumn(string Key, string Caption, bool RightAlign);

/// <summary>Звено пути отчёта: название свойства, её значение, уровень и признак последнего.</summary>
public sealed record ReportPathItem(string Name, string Value, int Level, bool IsChar, bool IsLast)
{
    /// <summary>Подпись сегмента: «Всё» для корня, «Свойства = значение» для звена.</summary>
    public string Label => IsChar ? $"{Name} = {Value}" : Name;
}

/// <summary>
/// Отчёт «Остатки-обороты». ОСТАТКИ и ОБОРОТЫ считаются ПО-РАЗНОМУ:
///  • ОСТАТОК на дату — по НАЛИЧИЮ объектов: берутся объекты, существующие на эту дату (создан
///    не позже, не выбыл к ней), по критериям фильтрации, и суммируются. Операции и фазы здесь
///    ни при чём — учитывается сам факт наличия, независимо от того, пользовательская или
///    служебная операция объект создала.
///  • ОБОРОТ за период — по ВАШИМ (пользовательским) операциям: приход — созданные вами объекты,
///    расход — списанные вами; служебные (авто-соединение/разрезание и пр.) исключены, иначе они
///    задваивали бы обороты внутренними перекладываниями.
/// Группировка — по текущему свойству иерархии; провал добавляет критерий [Свойства] = [значение].
/// У свойств-фаз остатка нет (в их строках — крестик): фаза характеризует только оборот.
/// </summary>
public sealed partial class BalanceReportViewModel : ObservableObject, IExportableView, AL.Views.IRowTree
{
    private readonly IReferenceRepository _repo;
    private readonly IShellHost _shell;
    private readonly IDialogService _dialog;
    /// <summary>
    /// Параметры отчёта. НЕ readonly: две галочки показа — «не показывать строки с пустым
    /// значением» и «…с нулевыми значениями» — переключаются прямо здесь, горячими клавишами
    /// (см. ToggleHideEmpty/ToggleHideZeroRows), и запись пересобирается через `with`. Прочие
    /// параметры отсюда не меняются: они задают ЗАПРОС К БАЗЕ, а он сделан один раз.
    /// </summary>
    private BalanceReportParams _p;

    /// <summary>Движения (приход/расход) до конечной даты — источник для группировок.</summary>
    private readonly DataTable _source;

    private readonly DataTable _display = new();

    /// <summary>Все строки текущего уровня (без учёта строки поиска).</summary>
    private readonly List<ReportRow> _allRows = new();

    /// <summary>Отступ (уровень) каждой строки в порядке _display.Rows/_allRows — только в
    /// развёрнутом режиме. По нему считаем предков и потомков для подсветки родства.</summary>
    private readonly List<int> _rowIndent = new();

    /// <summary>Свойства, вынесенные в ЗАГОЛОВОК (перекрёстный отчёт), не больше двух. Пусто —
    /// обычный отчёт.</summary>
    private readonly List<CharacteristicKey> _columns;

    /// <summary>
    /// УРОВНИ ИЕРАРХИИ ПЛОСКИМ СПИСКОМ: склейка развёрнута обратно — каждый её участник снова
    /// уровень группировки. Показываются участники одного блока ОДНОЙ строкой (столбцами), но
    /// группируется отчёт по каждому из них.
    /// </summary>
    private readonly List<CharacteristicKey> _levels;

    /// <summary>Для каждого уровня — первый уровень его блока (склейки).</summary>
    private readonly int[] _blockStart;

    /// <summary>Для каждого уровня — последний уровень его блока.</summary>
    private readonly int[] _blockLast;

    /// <summary>Для каждого уровня — порядковый номер его блока (для счётчика «уровень N / M»).</summary>
    private readonly int[] _blockNo;

    /// <summary>Сколько БЛОКОВ (склейка — один) в иерархии.</summary>
    private int BlockCount { get; }

    /// <summary>Строки шапки перекрёстного отчёта: свойства заголовка со всеми приклеенными.</summary>
    private readonly List<CharacteristicKey> _columnLines;

    /// <summary>Разделитель значений блока внутри «сырого» значения строки (в данных не встречается).</summary>
    private const char PartSep = '\u0001';

    private int BlockStart(int level) =>
        level >= 0 && level < _blockStart.Length ? _blockStart[level] : level;

    private int BlockLast(int level) =>
        level >= 0 && level < _blockLast.Length ? _blockLast[level] : level;

    /// <summary>Отчёт перекрёстный: есть свойства в заголовке.</summary>
    private bool CrossTab => _columns.Count > 0;

    /// <summary>Комбинации значений столбцовых свойств (упорядоченные) — по ним строятся группы
    /// столбцов. Пересчитываются в Rebuild.</summary>
    private List<string[]> _combos = new();

    /// <summary>Сообщение, когда построение отчёта прервано клавишей Escape («Трассировка»).</summary>
    public const string EscapeCancelledMessage = EscapeCancel.Message;

    public BalanceReportViewModel(IReferenceRepository repo, IShellHost shell, IDialogService dialog,
        BalanceReportParams p,
        string? initialSearch = null,
        string? reportName = null, bool rememberView = true)
    {
        using var build = ReportBuild.Scope();
        ReportBuild.Check();
        _repo = repo;
        _shell = shell;
        _dialog = dialog;
        _rememberView = rememberView;
        // Прежнее значение «Рз» «Зарезервировано» (сохранённые отчёты) – это теперь оба вида резерва.
        p = p with
        {
            // Критерий по группе («Отправитель = Чужие», 18.10.2026) – имена её субъектов (AL.Data.GroupFilter).
            Hierarchy = p.Hierarchy.Select(ReserveAnyKind).Select(k => AL.Data.GroupFilter.Expand(repo, k)).ToList(),
            ColumnHierarchy = p.ColumnHierarchy?.Select(ReserveAnyKind).Select(k => AL.Data.GroupFilter.Expand(repo, k)).ToList()
        };
        _p = p;
        _reportName = reportName ?? string.Empty;
        Chart.RememberAs(ReportViewMemory.Key(ReportViewMemory.BalanceChartKind, _reportName));
        // Мир и прочие иконочные отборы — из фильтров настройки отчёта (мир «Плановый»
        // заменил прежний параметр системы). Пусто в «Плановый» — оба мира.
        // Характеристики движений нужны и по СТРОКАМ (иерархия), и по СТОЛБЦАМ (вынесенные в
        // заголовок): у каждого движения должны быть их значения, чтобы разложить его по ячейкам.
        _columns = (p.ColumnHierarchy ?? (IReadOnlyList<CharacteristicKey>)Array.Empty<CharacteristicKey>())
            .Take(2).ToList(); // не больше двух свойств в заголовке
        // ПРИКЛЕЕННЫЕ СВОЙСТВА — ТОЖЕ В ЗАПРОС. Они не уровни отчёта, но столбец с их значением
        // нужен так же, как всем прочим: без него столбец рядом с уровнем (и лишняя строка шапки)
        // остались бы пустыми. Отдельного запроса не требуется — GetBalanceData отдаёт по столбцу
        // на каждую переданную характеристику.
        // УРОВНИ — ПЛОСКИМ СПИСКОМ. Склейка приходит сюда ОДНОЙ характеристикой со списком
        // приклеенных (так её собирает CharacteristicKey.Collapse), но группировкой она остаётся
        // НЕСКОЛЬКИМИ уровнями: у «Названия» цена одна, а часов у него сколько угодно, и строк
        // должно выйти столько, сколько сочетаний. Разворачиваем её обратно в уровни, а склеенным
        // остаётся только ПОКАЗ: все значения блока встают в одну строку, столбцами.
        _levels = p.Hierarchy.SelectMany(WithAttached).ToList();
        _blockStart = new int[_levels.Count];
        _blockLast = new int[_levels.Count];
        _blockNo = new int[_levels.Count];
        BlockCount = p.Hierarchy.Count;
        var levelAt = 0;
        var blockNo = 0;
        foreach (var h in p.Hierarchy)
        {
            AL.Services.ReportBuild.Check();
            var size = 1 + (h.Attached?.Count ?? 0);
            for (var k = 0; k < size; k++)
            {
                AL.Services.ReportBuild.Check();
                _blockStart[levelAt + k] = levelAt;
                _blockLast[levelAt + k] = levelAt + size - 1;
                _blockNo[levelAt + k] = blockNo;
            }

            levelAt += size;
            blockNo++;
        }

        // То же для заголовка: строки шапки — это уровни, а не одно свойство с приписками.
        _columnLines = _columns.SelectMany(WithAttached).ToList();

        var allChars = _levels.Concat(_columnLines).ToList();

        // ПОЛЬЗОВАТЕЛЬСКИЕ ИЗМЕРИТЕЛИ (решение пользователя, 05.10.2026): значение числового поля у
        // названия приходит обычным столбцом свойства – тем же разбором зависимых справочников.
        _userMeasures = (p.UserMeasures ?? (IReadOnlyList<CharacteristicKey>)Array.Empty<CharacteristicKey>())
            .Select(k => new CharacteristicKey(k.Category, k.Name)).ToList();
        foreach (var um in _userMeasures)
        {
            AL.Services.ReportBuild.Check();
            var key = CharacteristicKey.ColumnKey(um.Category, um.Name);
            if (!allChars.Any(c => CharacteristicKey.ColumnKey(c.Category, c.Name) == key))
            {
                allChars.Add(um);
            }
        }

        _source = repo.GetBalanceData(p.SubjectIds, p.To, allChars,
                p.FilterPlanned, p.FilterComposite, p.FilterComplex, p.FilterObjectType, p.FilterQuantity,
                // Резервирование выключено – отбор «Рз» не применяется, даже сохранённый в отчёте
                // (решение пользователя, 17.09.2026).
                CurrentObjectsViewModel.ReserveEnabled ? p.FilterReserve : null,
                // «Без просроченных»: порог — ТЕКУЩИЙ момент (не дата отчёта). Плановые объекты с
                // плановой датой раньше него в подсчёт не идут.
                p.ExcludeOverdue ? AppClock.Now : (DateTime?)null,
                // Цена для «Стоимости»: на текущий момент Системы либо на конец периода отчёта —
                // как выбрано в настройке. «Стоимость» выключена — момент не передаём вовсе, и
                // цены не читаются (лишние запросы к базе).
                //
                // ВАЛЮТА ОТЧЁТА: выбранная в настройке, иначе основная из «Параметров системы».
                // Объекты в ней идут по номиналу; для прочих цена (она в основной валюте)
                // делится на цену валюты отчёта p.ReportCurrencyPrice.
                string.IsNullOrWhiteSpace(p.ReportCurrency)
                    ? UserSettings.Current.MainCurrency
                    : p.ReportCurrency,
                p.UseCost ? (p.PriceAtPeriodEnd ? p.To : AppClock.Now) : (DateTime?)null,
                p.UseRegistrationMoment,
                p.ReportCurrencyPrice,
                // Основная валюта — отдельно от валюты отчёта: её деньги идут по номиналу,
                // делённому на цену валюты отчёта (пока валюта основная, своя цена ей не нужна).
                UserSettings.Current.MainCurrency,
                // ЦЕНЫ ТРУДА НЕТ (решение пользователя, 10.10.2026): «Стоимость с учётом рабочего времени» снята – средняя цена часа
                // была профанацией.
                null,
                // КОЭФФИЦИЕНТЫ ПЕРЕВОДА — только когда показывается то, что ими считают:
                // неденежный измеритель (К, М, О, Д, П). Момент свой (см. FactorAtPeriodEnd); не показываются
                // оба — не читаем и коэффициентов, это лишние запросы к базе.
                p.UseFactors && AL.Data.Measures.All.Any(m => !m.IsMoney && p.Uses(m))
                    ? (p.FactorAtPeriodEnd ? p.To : AppClock.Now)
                    : (DateTime?)null,
                // «Считать плановые по моменту операции»: порог — ТЕКУЩИЙ момент. Плановый объект,
                // чей момент операции (срок) позже него, в отчёт не идёт: он ещё и не обещан к
                // этому дню (решение пользователя, 10.09.2026).
                p.PlannedByArrival ? AppClock.Now : (DateTime?)null,
                wear: p.UseWear || (p.UseCost && p.UseCostWear),
                // Числа пользовательских измерителей у объектов (09.10.2026) – столбцами «__um0», «__um1»…
                userMeasureKeys: _userMeasures.Select(k => repo.UserMeasureKeyOf(k)).ToList(),
                subjectLink: p.FilterSubjectLink);

        ReportBuild.Check();
        Rebuild();
        ReportBuild.Check();

        // Первая сборка позади: дальше окно уже на экране, и о превышении числа столбцов
        // сообщает сам отчёт (см. Rebuild). При первой сборке сообщение показывает тот, кто
        // открывает окно, — окна ещё нет.
        if (_rememberView) IsFormMode = UserSettings.Current.GetViewMode(ReportViewMemory.Key(ReportViewMemory.BalanceMode, _reportName), 0) == 1;
        _shown = true;

        // Строку поиска ставим после построения — она отфильтрует уже готовые строки.
        if (!string.IsNullOrEmpty(initialSearch))
        {
            SearchText = initialSearch;
        }
    }

    /// <summary>Окно отчёта уже показано (первая сборка позади) — см. Rebuild.</summary>
    private bool _shown;

    /// <summary>Имя пользовательского отчёта (пусто — не сохранён).</summary>
    private readonly string _reportName;
    private readonly bool _rememberView;

    /// <summary>
    /// НОМЕР — ПОРЯДКОВЫЙ НОМЕР ОКНА В ЦЕПОЧКЕ, а не номер пункта меню: «1. Общие параметры» →
    /// «2. Настроить отчетную иерархию» → «3. Остатки и обороты». Прежде здесь стояла пятёрка
    /// (пункт меню «5. Остатки и обороты»), и третье окно выглядело выпавшим из цепочки.
    ///
    /// В скобках: имя сохранённого отчёта, либо «без имени», если отчёт не сохранён. После
    /// двоеточия — ЭТАЛОН, когда он выбран: в чём считана «Стоимость», сказать надо один раз
    /// и на весь отчёт, а не в подписи каждого её столбца. Именно эталон, а не его валюта:
    /// валюту могут нести несколько объектов с разными ценами, и «в долларах» не сказало бы,
    /// по какому именно доллару пересчитано.
    /// </summary>
    public string HeaderText => AL.Services.Lang.F("4. Остатки и обороты ({0})",
            string.IsNullOrWhiteSpace(_reportName) ? AL.Services.Lang.T("без имени") : _reportName)
        + (_p.UseCost && !string.IsNullOrWhiteSpace(_p.ReportStandard)
            ? ": " + _p.ReportStandard!.Trim()
            : string.Empty);

    /// <summary>
    /// СТРОКА СОСТОЯНИЯ ОТЧЁТА – ПЕРИОД И ОТБОРЫ (решения пользователя, 19.10.2026): пресет – «Период = "Текущий год"»; «По умолчанию» –
    /// «← 11-01-2023 12:37» (до текущего момента); произвольный – «10-12-2020 00:00 – 11-01-2023 12:37»; затем заданные отборы
    /// («Сч = "составной"»), не заданные не пишутся.
    /// </summary>
    public string StatusText => BalanceReportStatus.Of(_p);

    // ==================== Поиск / сохранение ====================

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSearchText))]
    private string _searchText = string.Empty;

    public bool HasSearchText => !string.IsNullOrEmpty(SearchText);

    [RelayCommand]
    private void ClearSearch() => SearchText = string.Empty;

    partial void OnSearchTextChanged(string value) => ApplyFilter();

    /// <summary>
    /// КЛЮЧ ЗАПОМИНАНИЯ ПОРЯДКА СТОЛБЦОВ — или пусто, если порядок запоминать не следует.
    ///
    /// Порядок помнится У СОХРАНЁННОГО ОТЧЁТА: он на то и сохранён, чтобы открываться в том
    /// виде, в каком его оставили. У безымянного отчёта запоминать нечего — набор столбцов
    /// у него всякий раз свой.
    ///
    /// И ТОЛЬКО ПОКА ЗАГОЛОВОК ПУСТ (нет свойств в «Отчётной иерархии (поля)»). В перекрёстном
    /// отчёте столбцы отвечают ЗНАЧЕНИЯМ свойства — «Авокадо», «Ананас», — а значения приходят
    /// из базы и меняются: сегодня их пять, завтра семь и другие. Запомненный порядок пришлось
    /// бы привязывать к тому, чего в следующий раз может не быть вовсе.
    /// </summary>
    public string? ColumnOrderKey => CrossTab || string.IsNullOrWhiteSpace(_reportName)
        ? null
        // ИМЯ — В ОДНОМ РЕГИСТРЕ: сохранённые отчёты различаются без учёта регистра, а
        // хранилище настроек — строгое. Набрав «склад» там, где сохранён «Склад», пользователь
        // открыл бы тот же отчёт, но с чужим (пустым) порядком столбцов.
        : "Остатки и обороты · порядок · " + _reportName.Trim().ToUpperInvariant();

    public string ExportTitle => "Остатки-обороты";

    public void ExportCurrent(string accessPath, string excelPath)
        => ExportHelper.Run(_display.DefaultView, "Остатки-обороты", _repo, _dialog, accessPath, excelPath);

    /// <summary>
    /// СУФФИКС СКРЫТОГО ЧИСЛОВОГО ДВОЙНИКА при каждом видимом числовом столбце.
    ///
    /// Сортировки по щелчку в отчёте больше нет (решение пользователя: порядок строк задаёт
    /// иерархия), и двойник остался ради ВЫГРУЗКИ: в файл число должно уходить числом, а не
    /// готовой подписью с неразрывным пробелом — иначе Excel его не сложит.
    /// </summary>
    private const string SortSuffix = "__n";

    /// <summary>Скрытый столбец «строка отобрана поиском» (см. <see cref="ApplyFilter"/>).</summary>
    private const string MatchColumn = "__match";

    /// <summary>
    /// ОТМЕТИТЬ СТРОКИ, ОТОБРАННЫЕ ПОИСКОМ.
    ///
    /// ИЩЕМ ПО ВСЕЙ СТРОКЕ, А НЕ ПО ОДНОМУ СТОЛБЦУ СВОЙСТВА (решение пользователя): по
    /// приклеенным столбцам склейки и по числам тоже. Значения ЗАГОЛОВКА перекрёстного отчёта в
    /// поиск не идут — они не в строке, а над столбцами, и отбирать по ним строку не за что.
    /// Сравнение — как видит пользователь: по подписи ячейки, без учёта регистра.
    ///
    /// НАЙДЕННОЙ СТРОКЕ ОСТАВЛЯЕМ И ПРЕДКОВ. В развёрнутом режиме строки идут деревом, и
    /// родительская строка искомого текста обычно не содержит: отбор оставлял детей висеть без
    /// родителей — с отступом, но неизвестно под кем. Так же сделано у «не показывать нулевые».
    /// </summary>
    private void MarkMatches(string text)
    {
        // Столбцы, по которым ищем: видимые столбцы строки (свойство уровня, приклеенные,
        // числовые), кроме служебных («__id», «__relation», числовые двойники «…__n»).
        var cols = new List<System.Data.DataColumn>();
        foreach (System.Data.DataColumn c in _display.Columns)
        {
            AL.Services.ReportBuild.Check();
            if (c.ColumnName.Contains("__", System.StringComparison.Ordinal))
            {
                continue;
            }

            cols.Add(c);
        }

        var hit = new bool[_display.Rows.Count];
        for (var i = 0; i < _display.Rows.Count; i++)
        {
            AL.Services.ReportBuild.Check();
            var row = _display.Rows[i];
            foreach (var c in cols)
            {
                AL.Services.ReportBuild.Check();
                if (row[c] is string cell && cell.Length > 0
                    && cell.IndexOf(text, System.StringComparison.CurrentCultureIgnoreCase) >= 0)
                {
                    hit[i] = true;
                    break;
                }
            }
        }

        // ПРЕДКИ НАЙДЕННОЙ СТРОКИ — вверх по отступам (то же родство, по которому строится
        // подсветка). В обычном режиме отступов нет, и этот проход ничего не меняет.
        for (var i = 0; i < hit.Length && i < _rowIndent.Count; i++)
        {
            AL.Services.ReportBuild.Check();
            if (!hit[i])
            {
                continue;
            }

            var depth = _rowIndent[i];
            for (var j = i - 1; j >= 0 && depth > 0; j--)
            {
                AL.Services.ReportBuild.Check();
                if (_rowIndent[j] < depth)
                {
                    hit[j] = true;
                    depth = _rowIndent[j];
                }
            }
        }

        for (var i = 0; i < _display.Rows.Count; i++)
        {
            AL.Services.ReportBuild.Check();
            _display.Rows[i][MatchColumn] = hit[i] ? 1 : 0;
        }
    }

    /// <summary>
    /// Применить поиск и сортировку к виду и синхронно пересобрать список Rows (навигация/выбор/
    /// провал) под ТОТ ЖЕ порядок, что показывает сетка. Rows строится из DefaultView, поэтому
    /// фильтр и сортировка всегда согласованы с таблицей, а сопоставление строки по индексу
    /// (в code-behind) остаётся верным.
    /// </summary>
    private void ApplyFilter()
    {
        var v = (SearchText ?? string.Empty).Trim();
        if (v.Length == 0)
        {
            // Без поиска – только строки под раскрытыми ветвями; поиск находит и в свёрнутых.
            _display.DefaultView.RowFilter = _display.Columns.Contains(TreeHiddenColumn)
                ? $"[{TreeHiddenColumn}] = 0"
                : string.Empty;
        }
        else if (!_display.Columns.Contains(MatchColumn))
        {
            _display.DefaultView.RowFilter = string.Empty;   // столбцов ещё нет (пустой отчёт)
        }
        else
        {
            MarkMatches(v);
            _display.DefaultView.RowFilter = $"[{MatchColumn}] = 1";
        }

        // ПОРЯДОК СТРОК — ТОЛЬКО СВОЙ, СОБРАННЫЙ. Сортировки по щелчку в отчёте нет, и вид
        // ничего не переставляет: строки идут в том порядке, в каком их собрала иерархия.
        _display.DefaultView.Sort = string.Empty;

        // Сопоставляем строку вида с ReportRow по УНИКАЛЬНОМУ номеру «__id», а не по подписи:
        // в развёрнутом режиме подписи повторяются («(не задано)» под каждым объектом), и по
        // подписи выбор/подсветка уезжали на чужую строку.
        var byId = new Dictionary<int, ReportRow>(_allRows.Count);
        foreach (var r in _allRows)
        {
            AL.Services.ReportBuild.Check();
            byId[r.Index] = r;
        }

        var keep = Selected;
        Rows.Clear();
        foreach (System.Data.DataRowView drv in _display.DefaultView)
        {
            AL.Services.ReportBuild.Check();
            if (drv["__id"] is int id && byId.TryGetValue(id, out var rr))
            {
                Rows.Add(rr);
            }
        }

        Selected = keep is not null && Rows.Contains(keep)
            ? keep
            : Rows.Count > 0 ? Rows[0] : null;
        OnPropertyChanged(nameof(PositionText));

        RebuildFormIfShown();
    }

    // ==================== Режим «Форма» ====================

    /// <summary>
    /// РЕЖИМ «ФОРМА» – ПОВЁРНУТАЯ ТАБЛИЦА, общий механизм отчётов (<see cref="TransposedForm"/>, 15.10.2026; прежде жил здесь). Строками
    /// формы становятся столбцы отчёта, столбцами – его строки. Имена свойств прежние: на них опираются ссылки «Форм» (FormLinks).
    /// </summary>
    private readonly TransposedForm _form = new();

    /// <summary>Повёрнутая таблица – окну (общий механизм построения столбцов, TransposedFormGrid).</summary>
    public TransposedForm Form => _form;

    public DataView FormView => _form.View;

    /// <summary>Столбцы ЗНАЧЕНИЙ формы: по одному на строку отчёта (см. <see cref="TransposedForm.Columns"/>).</summary>
    public List<ReportFormColumn> FormColumns => _form.Columns;

    /// <summary>Столбцы значений заголовка (перекрёстный отчёт; склейки – отдельными столбцами).</summary>
    public List<ReportFormNameColumn> FormNameColumns => _form.NameColumns;

    /// <summary>Номер пересборки столбцов формы — по нему окно перестраивает сетку.</summary>
    public int FormColumnsVersion => _form.Version;

    /// <summary>Родство столбцов формы с текущим (см. <see cref="TransposedForm.Relations"/>).</summary>
    public IReadOnlyList<int> FormRelations => _form.Relations;

    /// <summary>Текущий столбец формы (номер среди <see cref="FormColumns"/>; -1 – курсор не в столбце значений).</summary>
    public void SetFormColumn(int index)
    {
        _form.SetColumn(index);
        OnPropertyChanged(nameof(FormRelations));

        // ВЫБРАННАЯ СТРОКА ОТЧЁТА — ЭТО И ЕСТЬ ТЕКУЩИЙ СТОЛБЕЦ ФОРМЫ. Тогда счётчик записей и
        // кнопки перехода (◄ ►) в форме означают то же, что в таблице, а провал по уровню
        // берёт тот столбец, на котором стои́т курсор. Обратный ход (выбор → столбец) делает
        // окно; повтора не будет: там стои́т проверка «столбец уже тот».
        if (index >= 0 && index < Rows.Count)
        {
            Selected = Rows[index];
        }
    }

    /// <summary>
    /// ФОРМА — ЭТО ПОВЁРНУТАЯ ТАБЛИЦА, а не одна её строка. Показывать по записи здесь нечего:
    /// у отчёта строка — не карточка объекта, а разрез, и понять число можно, только видя
    /// соседние. Поэтому строками формы становятся СТОЛБЦЫ отчёта (значение столбцового
    /// свойства, измеритель, числовое поле), а столбцами — СТРОКИ отчёта: первым итог
    /// («Я сам»), за ним его разбивка (по дням, объектам, …) — ровно в том порядке и с теми
    /// подписями, что в таблице.
    ///
    /// Собирается из <see cref="Rows"/>, то есть уже после поиска и сортировки: форма
    /// показывает ровно то же, что таблица.
    /// </summary>
    /// <summary>
    /// ПЕРЕСОБИРАТЬ ФОРМУ, ПОКА ОНА НЕ ПОКАЗАНА, НЕЗАЧЕМ. Форма — повёрнутая таблица: столбцов в
    /// ней столько же, сколько строк в отчёте, и сборка обходится в число строк × число
    /// измерителей. А зовётся она после КАЖДОЙ буквы, набранной в поиске: на отчёте в две тысячи
    /// строк это десятки тысяч записей в таблицу, которой в это время не видно. Отмечаем, что
    /// форма устарела, и собираем её при переключении режима.
    /// </summary>
    private bool _formStale;

    private void RebuildFormIfShown()
    {
        if (!IsFormMode)
        {
            _formStale = true;
            return;
        }

        _formStale = false;
        RebuildForm();
    }

    /// <summary>Таблица «Формы» для ссылок листа форм (15.10.2026): собрать, если не собрана или устарела.</summary>
    public void EnsureFormTable()
    {
        if (_formStale || (FormColumns.Count == 0 && Rows.Count > 0))
        {
            _formStale = false;
            RebuildForm();
        }
    }

    private void RebuildForm()
    {
        // Сетка, теряя строки, сбрасывает выделение и обнуляет FormRowIndex — запоминаем ДО.
        var keepRow = FormRowIndex;

        // ПО СТОЛБЦУ НА КАЖДУЮ СТРОКУ ШАПКИ (склейки – разными столбцами); столбцы значений – строки отчёта с глубиной уровня.
        _form.Begin(ComboHeaderNames(), Rows.Select(r => ((r.BlockLabel ?? string.Empty),
            r.Index >= 0 && r.Index < _rowIndent.Count ? _rowIndent[r.Index] : 0)).ToList());

        // Столбцы объявлены — сообщаем окну ДО заполнения строк (сперва столбцы, потом данные).
        OnPropertyChanged(nameof(FormView));
        OnPropertyChanged(nameof(FormColumnsVersion));
        OnPropertyChanged(nameof(FormRelations));

        foreach (var c in Columns)
        {
            AL.Services.ReportBuild.Check();
            if (c.Key == "char")
            {
                continue;   // свойство иерархии ушло в подписи столбцов
            }

            // Метка комбинации – по строке на заголовочное свойство; подписи мер – словарём, поле – через Lang.Field (как в шапке).
            var comboLines = c.ComboLine.Length == 0 ? Array.Empty<string>() : c.ComboLine.Split('\n');
            _form.Add(comboLines,
                $"{AL.Services.Lang.T(c.GroupLine1)} {AL.Services.Lang.T(c.GroupLine2)}".Trim(),
                c.FieldWithUnit(AL.Services.Lang.Field(c.FieldCaption)),
                i => Rows[i].Cells.TryGetValue(c.Key, out var v) ? v : string.Empty);
        }

        // Запись возвращаем на прежнее место (её могло не стать — тогда на первую).
        FormRowIndex = keepRow >= 0 && keepRow < _form.Table.Rows.Count
            ? keepRow
            : _form.Table.Rows.Count > 0 ? 0 : -1;
        NavChanged();
    }

    // ==================== Столбцы ====================

    public List<ReportColumn> Columns { get; } = new();

    [ObservableProperty]
    private int _columnsVersion;

    /// <summary>
    /// «Рз» – ТРИ ЗНАЧЕНИЯ (решение пользователя, 02.10.2026): «Свободно», «Зарезервировано обязательством»,
    /// «…необязательством». Отбор по «Зарезервировано» – это оба вида.
    /// </summary>
    private static CharacteristicKey ReserveAnyKind(CharacteristicKey k) => k with
    {
        FilterValues = AL.Data.ObjectReserve.IsField(k.Name) && k.FilterValues is { } v
                       && v.Contains(AL.Data.ObjectReserve.HeldWord)
            // «Зарезервировано» остаётся в отборе (07.10.2026): им же зовётся висячая ссылка.
            ? v.Concat(new[] { AL.Data.ObjectReserve.ObligationWord, AL.Data.ObjectReserve.NonObligationWord })
                .Distinct().ToList()
            : k.FilterValues,
        Attached = k.Attached?.Select(ReserveAnyKind).ToList()
    };

    /// <summary>Подпись поля одной строкой (выгрузка): «Масса (тонна)».</summary>
    private static string WithUnit(string caption, string unit) => unit.Length == 0 ? caption : $"{caption} ({unit})";

    /// <summary>Ключ и подпись поля «Число одноименных объектов (куч)» (решение пользователя, 12.10.2026).</summary>
    public const string NameCountKey = "names";

    /// <summary>Ключи полей «Потребленное время» и «Отработанное время» (14.10.2026).</summary>
    public const string ConsumedKey = "consumed";

    /// <summary>См. <see cref="ConsumedKey"/>.</summary>
    public const string SpentKey = "spent";

    public const string NameCountField = "Число объектов";

    private (string Key, string Caption, string Unit)[] Fields()
    {
        var list = new List<(string, string, string)>();
        // Измерители – по перечню (К, М, Н, О, Д, П; этап 6 «новых измерителей»).
        // ЕДИНИЦА – ВСЕГДА, своей строкой шапки под полем, за чертой (решение пользователя, 08.10.2026; прежде – только
        // не основная, «Масса\n(тонна)»): «Обороты+ / К / штуки». В выгрузке и форме – «Масса (тонна)».
        foreach (var m in AL.Data.Measures.All.Where(_p.Uses))
        {
            AL.Services.ReportBuild.Check();
            list.Add((AL.Data.ReportMeasure.Key(m), m.Field, MeasureUnitCaption(m)));
        }

        // Пользовательские измерители – следом за измерителями (решение пользователя, 05.10.2026); единица – выбранная в
        // первом окне, иначе основная – имя поля (09.10.2026).
        for (var i = 0; i < _userMeasures.Count; i++)
        {
            AL.Services.ReportBuild.Check();
            list.Add((AL.Data.ReportMeasure.UserKey(i), _userMeasures[i].Name,
                (UserUnitOf(i)?.Name ?? _userMeasures[i].Name).ToLower(CultureInfo.CurrentCulture)));
        }

        if (_p.UseWorkTime)
        {
            // ЕДИНИЦА ТРУДА – выбранная единица времени, иначе основная (часы) – по образцу измерителей (решение пользователя,
            // 11.10.2026; прежде – без единицы).
            list.Add(("work", AL.Data.WorkTimeRule.Column, MeasureUnitCaption(AL.Data.Measures.Time)));
        }



        // «ПРИБЫЛЬ/УБЫТОК» – под «Трудовым временем» (решение пользователя, 11.10.2026): прирост Труда, только обороты.
        if (_p.UseProfit)
        {
            list.Add(("profit", "Прибыль/Убыток", _p.ProfitUnit is { } profitUnit
                ? profitUnit.Name.ToLower(CultureInfo.CurrentCulture)
                : BaseUnitCaption(AL.Data.Measures.Time)));
        }

        // ИЗНОС – под «Рабочим временем» (решение пользователя, 01.10.2026); считается не суммой, а
        // средним на момент остатка (см. WearAt).
        if (_p.UseWear)
        {
            list.Add(("wear", "Износ", "%"));
        }


        if (_p.UseCost)
        {
            // Подпись столбца — просто «Стоимость». ЭТАЛОН стои́т В ЗАГОЛОВКЕ ОКНА
            // (см. HeaderText): он один на весь отчёт, а столбцов «Стоимости» в отчёте
            // несколько (остаток на начало, обороты, остаток на конец, а в перекрёстном — по
            // столбцу на каждое сочетание), и повторять её в каждом значило бы гонять по
            // экрану одно и то же слово, отнимая место у чисел.
            list.Add(("cost", "Стоимость", MoneyUnitCaption()));
        }

        // ОВ И ПВ – накопители Труда, сразу после «Стоимости», как в настройке (решения пользователя, 14.10.2026): единица времени Труда.
        if (_p.UseSpent)
        {
            list.Add((SpentKey, AL.Data.Labor.SpentColumn, TimeUnitCaption(_p.SpentUnit)));
        }

        if (_p.UseConsumed)
        {
            list.Add((ConsumedKey, AL.Data.Labor.ConsumedColumn, TimeUnitCaption(_p.ConsumedUnit)));
        }

        // «ЧИСЛО ОДНОИМЕННЫХ ОБЪЕКТОВ (КУЧ)» – ПОСЛЕДНИМ, как в настройке (решение пользователя, 12.10.2026: показатель
        // малоупотребительный).
        if (_p.UseNameCount)
        {
            list.Add((NameCountKey, NameCountField, string.Empty));
        }

        return list.ToArray();
    }

    /// <summary>Единицы измерения базы – раз на окно отчёта (подписи шапки).</summary>
    private IReadOnlyList<AL.Data.MeasureUnit>? _unitList;

    /// <summary>
    /// Единица измерителя в шапке: выбранная в настройке отчёта, иначе основная (величины тогда в ней). У номинала
    /// единицы свои у каждой валюты, а столбец складывает номиналы всех валют – пишется «валюта».
    /// </summary>
    /// <summary>Основная единица измерителя строчными (пусто – нет единиц).</summary>
    private string BaseUnitCaption(AL.Data.Measure m)
    {
        if (_unitList is null)
        {
            try { _unitList = _repo.GetMeasureUnits(); }
            catch { _unitList = Array.Empty<AL.Data.MeasureUnit>(); }
        }

        return _unitList.FirstOrDefault(u => u.Measure.Code == m.Code && u.IsBase)?.Name.ToLower(CultureInfo.CurrentCulture)
               ?? string.Empty;
    }

    /// <summary>Единица своего списка времени (Ов, Пв – 14.10.2026): выбранная, иначе основная (часы).</summary>
    private string TimeUnitCaption(AL.Data.MeasureUnit? unit)
        => unit is { } u ? u.Name.ToLower(CultureInfo.CurrentCulture) : BaseUnitCaption(AL.Data.Measures.Time);

    private string MeasureUnitCaption(AL.Data.Measure m)
    {
        if (m.IsMoney)
        {
            return AL.Services.Lang.T("валюта");
        }

        if (UnitOf(m) is { } chosen)
        {
            return chosen.Name.ToLower(CultureInfo.CurrentCulture);
        }

        if (_unitList is null)
        {
            try { _unitList = _repo.GetMeasureUnits(); }
            catch { _unitList = Array.Empty<AL.Data.MeasureUnit>(); }
        }

        return _unitList.FirstOrDefault(u => u.Measure.Code == m.Code && u.IsBase)?.Name.ToLower(CultureInfo.CurrentCulture)
               ?? string.Empty;
    }

    /// <summary>Деньги отчёта – эталон стоимости, без него – основная валюта (решение пользователя, 08.10.2026).</summary>
    private string MoneyUnitCaption()
    {
        var standard = (_p.ReportStandard ?? string.Empty).Trim();
        return (standard.Length > 0 ? standard : UserSettings.Current.MainCurrency ?? string.Empty)
            .ToLower(CultureInfo.CurrentCulture);
    }

    /// <summary>
    /// ПРЕДЕЛ ЧИСЛА СТОЛБЦОВ (по просьбе пользователя). Перекрёстный отчёт умножает измерители
    /// на КАЖДОЕ встретившееся сочетание вынесенных в заголовок свойств, а сочетаний бывает
    /// сколько угодно: «День» в заголовке за год — это три с половиной сотни столбцов, «Час» —
    /// тысячи. Такую таблицу не прочитать, а сетка на экране от неё встаёт колом. Поэтому отчёт
    /// с бо́льшим числом столбцов не строится вовсе: пользователь меняет настройку.
    /// </summary>
    public const int ColumnLimit = 250;

    /// <summary>
    /// Столбцов вышло больше предела — отчёт не построен (ни столбцов, ни строк). Проверяют те,
    /// кто открывает окно отчёта: показывают сообщение и окна не открывают.
    /// </summary>
    public bool ColumnOverflow { get; private set; }

    /// <summary>Сообщение о превышении (текст пользователя, один на все места показа).</summary>
    public static readonly string ColumnOverflowMessage =
        $"Число столбцов отчета превышает {ColumnLimit}. Построить отчет невозможно – измените настройки.";

    /// <summary>
    /// ПРЕДЕЛ ПУСТЫХ СТРОК. Со снятой галочкой «не показывать строки и столбцы с нулевыми
    /// значениями» отчёт заводит строку каждому значению словаря (см. DictionaryKeys), и на
    /// большом справочнике их выходят тысячи. Переступив предел, Система включает режим сама и
    /// говорит об этом (решение пользователя, 10.09.2026).
    /// </summary>
    public const int ZeroRowLimit = 500;

    /// <summary>Режим включён Системой из-за переполнения — показать при открытии окна.</summary>
    public bool ZeroModeForced { get; private set; }

    /// <summary>Сообщение о самостоятельном включении режима (текст пользователя).</summary>
    public static readonly string ZeroModeForcedMessage =
        "Слишком много пустых строк и(или) столбцов. Включен режим "
        + "«Не показывать строки и столбцы с нулевыми значениями».";

    /// <summary>
    /// ВКЛЮЧИТЬ РЕЖИМ И ПЕРЕСОБРАТЬ ОТЧЁТ. Возвращает true, если сборку нужно прервать: она
    /// пойдёт заново, уже с галочкой. Окно на экране — говорим сразу; окна ещё нет (отчёт
    /// строится в конструкторе) — скажет тот, кто его открывает (см. ZeroModeForced).
    /// </summary>
    private bool ForceHideZeros()
    {
        if (_p.HideZeroRows)
        {
            return false;
        }

        _p = _p with { HideZeroRows = true };
        ZeroModeForced = true;
        OnPropertyChanged(nameof(HideZeroRowsOn));
        HideOptionsChanged?.Invoke(_p.HideEmpty, _p.HideZeroRows, _p.HideZeroValues, _p.HideEmptyBranches);

        if (_shown)
        {
            _dialog.ShowMessage(ZeroModeForcedMessage);
        }

        Rebuild();
        return true;
    }

    /// <summary>
    /// Сколько столбцов ВЫЙДЕТ: по группе на каждое сочетание заголовочных свойств (в обычном
    /// отчёте группа одна), в группе — измеритель × числовое поле, плюс первый столбец со
    /// значением уровня. Считается ДО построения: строить, чтобы потом выбросить, незачем.
    /// </summary>
    private int PlannedColumnCount()
    {
        var measures = 0;
        if (_p.UseOpening) { measures++; }

        if (_p.UseTurnover)
        {
            measures += _p.TurnoverNet
                ? 1
                : (_p.ShowIncome ? 1 : 0) + (_p.ShowExpense ? 1 : 0);
        }

        if (_p.UseClosing) { measures++; }

        var groups = CrossTab ? _combos.Count : 1;

        // Приклеенные свойства тоже занимают столбцы (по одному на каждое) — в развёрнутом
        // режиме их может набраться со всех уровней сразу.
        var attached = AttachedLevels().Sum(level => AttachedOf(level).Count);
        return 1 + attached + groups * measures * Fields().Length;
    }

    private void BuildColumns()
    {
        Columns.Clear();
        _display.Columns.Clear();

        // Предел столбцов: измерители не строим. Сообщение показывает тот, кто открывает отчёт
        // (в конструкторе окна ещё нет, и диалог там был бы не к месту).
        //
        // СТОЛБЕЦ «char» И СЛУЖЕБНЫЕ ЗАВОДИМ ВСЁ РАВНО (ниже): на них опирается вся остальная
        // работа окна — отбор по строке поиска («[char] LIKE …»), подсветка родства
        // («__relation»), сопоставление строк («__id»). Таблица без столбцов роняла бы отбор.
        ColumnOverflow = PlannedColumnCount() > ColumnLimit;

        // Caption у DataColumn — это ЗАГОЛОВОК для выгрузки в Excel/Access (там шапка одной строкой).
        // На экране шапка многострочная (метка/измеритель/поле), а в файл кладём её же одной строкой.
        _display.Columns.Add("char", typeof(string)).Caption = CurrentCharName;
        // Скрытый столбец родства для подсветки (0 — нет, 1 — предок, 2 — потомок). В список
        // Columns не входит — в сетку как столбец не выводится, только как фон строки.
        if (!_display.Columns.Contains("__relation"))
        {
            _display.Columns.Add("__relation", typeof(int));
        }

        // Скрытый уникальный номер строки — для однозначного сопоставления строки вида с ReportRow
        // (подписи в развёрнутом режиме повторяются: «(не задано)» под каждым объектом).
        if (!_display.Columns.Contains("__id"))
        {
            _display.Columns.Add("__id", typeof(int));
        }

        // Скрытый признак «строка отобрана поиском» (1 — да). Поиск больше не выражается
        // условием вида (LIKE по одному столбцу): искать надо по всем видимым столбцам строки,
        // а найденной строке оставлять и её предков — см. ApplyFilter.
        if (!_display.Columns.Contains(MatchColumn))
        {
            _display.Columns.Add(MatchColumn, typeof(int));
        }

        // ДЕРЕВО СТРОК (15.10.2026): ступень отступа, кружок (0 – ветвей нет, 1 – свёрнуто, 2 – раскрыто), строка спрятана свёрнутым
        // предком. Служебные (в имени «__») – в поиск и выгрузку не идут.
        foreach (var c in new[] { TreeDepthColumn, TreeToggleColumn, TreeHiddenColumn })
        {
            AL.Services.ReportBuild.Check();
            if (!_display.Columns.Contains(c))
            {
                _display.Columns.Add(c, typeof(int));
            }
        }

        Columns.Add(new ReportColumn("char", string.Empty, string.Empty, CurrentCharName, RightAlign: false));

        // ПРИКЛЕЕННЫЕ СВОЙСТВА — СТОЛБЦАМИ СРАЗУ ЗА СВОЙСТВОМ УРОВНЯ: «Название | Цена». Значение
        // у них одно на всю строку (связь «один к одному»), считать по ним нечего — это подпись,
        // а не измеритель, поэтому ни скрытого числового двойника, ни выравнивания вправо у них нет.
        //
        // В РАЗВЁРНУТОМ РЕЖИМЕ иерархия показана целиком, и столбцы нужны у КАЖДОГО уровня со
        // склейкой: строка своего уровня заполняет свой столбец, у чужих остаётся пусто.
        // Отчёт объявлен непостроимым (слишком много столбцов) — не строим и эти: показывать
        // подпись уровня без единого измерителя незачем.
        foreach (var level in ColumnOverflow ? Enumerable.Empty<int>() : AttachedLevels())
        {
            AL.Services.ReportBuild.Check();
            var attached = AttachedOf(level);
            for (var j = 0; j < attached.Count; j++)
            {
                AL.Services.ReportBuild.Check();
                var key = AttachedKey(level, j);
                var caption = DisplayName(attached[j]);
                _display.Columns.Add(key, typeof(string)).Caption = caption;
                Columns.Add(new ReportColumn(key, string.Empty, string.Empty, caption,
                    RightAlign: IsPriceLike(attached[j])));
            }
        }

        // Набор измерителей (остатки/обороты × числовые поля) для ОДНОЙ группы столбцов. В обычном
        // отчёте группа одна (comboPrefix пуст). В ПЕРЕКРЁСТНОМ — по группе на каждую комбинацию
        // значений столбцовых свойств: верхняя строка шапки — метка комбинации, ниже — измеритель.
        void EmitMeasureGroups(string comboPrefix, string comboLabel)
        {
            // Набор измерителей по порядку: остаток на начало → обороты → остаток на конец.
            var measures = new List<(string Key, string Line1, string Line2)>();
            if (_p.UseOpening)
            {
                // ОДНОСТРО́ЧНЫЕ ПОДПИСИ ОСТАТКОВ. Стрелка заменяет слова «на начало»/«на конец»:
                // «Остаток→» — что было ДО периода (стрелка ведёт в период), «←Остаток» — что
                // стало ПОСЛЕ (стрелка выходит из периода). Вторая строка пуста — шапка сама
                // разместит один ряд по центру (MakeHeader: groupLine2 пуст → строки нет),
                // перерисовывать её не потребовалось.
                // В РЕЖИМЕ «ИТОГИ» столбец так и называется: остатка там нет, есть сумма
                // оборотов. Столбец «на начало» в этом режиме всегда пуст (см. TotalsMode).
                measures.Add(("open", TotalsMode ? "Итоги→" : "Остаток→", string.Empty));
            }

            if (_p.UseTurnover)
            {
                if (_p.TurnoverNet)
                {
                    measures.Add(("turn", "Обороты", string.Empty));
                }
                else
                {
                    // ЗНАК ВМЕСТО СЛОВА (по просьбе): «Обороты+» и «Обороты-» вместо «Обороты
                    // приход» и «Обороты расход». Подпись однострочная — как у остатков со
                    // стрелками; шапка сама разместит один ряд по центру.
                    if (_p.ShowIncome)
                    {
                        measures.Add(("turnin", "Обороты+", string.Empty));
                    }

                    if (_p.ShowExpense)
                    {
                        measures.Add(("turnout", "Обороты-", string.Empty));
                    }
                }
            }

            if (_p.UseClosing)
            {
                measures.Add(("close", TotalsMode ? "←Итоги" : "←Остаток", string.Empty));
            }

            // Группируем ПО ЧИСЛОВОМУ ПОЛЮ (внешний цикл — поле, внутренний — измеритель): сначала
            // все измерители по Количеству (начало/обороты/конец), затем то же по Массе, Номиналу,
            // Стоимости. Раньше было наоборот (поле внутри измерителя).
            foreach (var f in Fields())
            {
                AL.Services.ReportBuild.Check();
                foreach (var (measureKey, line1, line2) in measures)
                {
                    var key = $"{comboPrefix}{measureKey}_{f.Key}";
                    // Заголовок для файла — одной строкой: [комбинация · ] измеритель · поле.
                    var measure = string.IsNullOrEmpty(line2) ? line1 : $"{line1} {line2}";
                    // Заголовок ДЛЯ ФАЙЛА — всегда одной строкой: в Excel/Access шапка одна, и
                    // перевод строки из многострочной метки склейки там был бы лишним.
                    var comboCaption = comboLabel.Replace("\n", " / ", System.StringComparison.Ordinal);
                    var caption = CrossTab && !string.IsNullOrEmpty(comboLabel)
                        ? $"{comboCaption} · {measure} · {WithUnit(f.Caption, f.Unit)}"
                        : $"{measure} · {WithUnit(f.Caption, f.Unit)}";
                    _display.Columns.Add(key, typeof(string)).Caption = caption;
                    // Скрытый ЧИСЛОВОЙ столбец для сортировки (видимая ячейка — строка).
                    _display.Columns.Add(key + SortSuffix, typeof(decimal));
                    // Перекрёстный: верхняя строка шапки — метка комбинации (ComboLine), под ней —
                    // измеритель в ДВЕ строки («Обороты» / «приход»), затем числовое поле. Обычный —
                    // без ComboLine, измеритель в две строки как прежде.
                    Columns.Add(new ReportColumn(key, line1, line2, f.Caption, RightAlign: true,
                        ComboLine: CrossTab ? comboLabel : string.Empty, UnitLine: f.Unit));
                }
            }
        }

        if (ColumnOverflow)
        {
            // Ни одного измерителя: отчёт объявлен непостроимым.
        }
        else if (!CrossTab)
        {
            EmitMeasureGroups(string.Empty, string.Empty);
        }
        else
        {
            for (var ci = 0; ci < _combos.Count; ci++)
            {
                AL.Services.ReportBuild.Check();
                EmitMeasureGroups($"x{ci}_", ComboLabel(ci));
            }
        }

        ColumnsVersion++;
    }

    /// <summary>
    /// Уровни иерархии, чьи приклеенные свойства показываются столбцами: все уровни разом (отчёт – дерево).
    /// </summary>
    private IEnumerable<int> AttachedLevels()
    {
        for (var i = 0; i < _levels.Count; i++)
        {
            AL.Services.ReportBuild.Check();
            if (BlockStart(i) == i && AttachedOf(i).Count > 0)
            {
                yield return i;
            }
        }
    }

    /// <summary>
    /// Метка комбинации столбцовых свойств для шапки.
    ///
    /// БЕЗ СКЛЕЕК — как было: значения через « / » одной строкой (1–2 поля).
    ///
    /// СО СКЛЕЙКОЙ — по строке на значение: сперва значение столбцового свойства, под ним —
    /// значения приклеенных к нему. Шапка вырастает ровно на число зависимых полей, и значения
    /// стоя́т одно под другим — как в развёрнутой иерархии. Одной строкой их было бы не разобрать:
    /// « / » разделяет РАЗНЫЕ свойства заголовка, а тут они относятся к одному.
    /// </summary>
    private string ComboLabel(int index)
    {
        var vals = _combos[index];

        // Значение комбинации i — строка шапки i (свойство _columnLines[i]): по нему и подпись.
        string Label(string v, int i)
            => ValueLabel(v, vals.Length == _columnLines.Count ? _columnLines[i] : null);

        if (!HasAttachedColumns)
        {
            return string.Join(" / ", vals.Select(Label).Where(s => s.Length > 0));
        }

        // Комбинация уже собрана по строкам шапки (см. ComputeCombos) — просто разводим её
        // значения по строкам.
        return string.Join("\n", vals.Select(Label));
    }

    /// <summary>В заголовке есть склейка — значит, метка комбинации идёт НЕСКОЛЬКИМИ строками.</summary>
    private bool HasAttachedColumns => _columns.Any(c => c.Attached is { Count: > 0 });

    /// <summary>
    /// ПОДПИСИ СТРОК ЗАГОЛОВКА — ровно по строкам метки комбинации (<see cref="ComboLabel"/>).
    /// Одна на строку: без склеек это одна подпись из всех заголовочных свойств через « / »
    /// (метка тоже одна строка), со склейкой — по подписи на каждое свойство, приклеенные
    /// наравне с прочими. По этому же списку форма строит свои столбцы значений заголовка, и
    /// разойтись они не могут: строк в метке ровно столько же, сколько здесь подписей.
    /// </summary>
    private List<ReportFormNameColumn> ComboHeaderNames()
    {
        var list = new List<ReportFormNameColumn>();
        if (_columns.Count == 0)
        {
            return list;
        }

        if (!HasAttachedColumns)
        {
            list.Add(new ReportFormNameColumn("name0",
                string.Join(" / ", _columns.Select(DisplayName)),
                _columns.Count == 1 && IsPriceLike(_columns[0])));
            return list;
        }

        foreach (var ch in _columnLines)
        {
            AL.Services.ReportBuild.Check();
            list.Add(new ReportFormNameColumn(
                "name" + list.Count.ToString(CultureInfo.InvariantCulture),
                DisplayName(ch),
                IsPriceLike(ch)));
        }

        return list;
    }

    /// <summary>Ключ комбинации столбцовых свойств у движения — тем же разделителем, что и _combos.</summary>
    private string ComboKey(DataRow r) => string.Join("", _columnLines.Select(c => CharValue(r, c)));

    /// <summary>
    /// Уровень-ФАЗА описывает движение, а не наличие: остатка у него не существует, и в ячейках
    /// остатков стои́т «×». Промежуток тоже описывает движения, но с ним иначе — см.
    /// <see cref="PeriodLevel"/>.
    /// </summary>
    private static bool PhaseLevel(CharacteristicKey ch) =>
        ch.Category.StartsWith("Фаза", System.StringComparison.OrdinalIgnoreCase)
        // ОТПРАВИТЕЛИ И ПОЛУЧАТЕЛИ — ТЕ ЖЕ ФАЗЫ (решение пользователя, 10.09.2026): это стороны
        // сделки, записанные в самой фазе (см. DealParty), и вынесены они на свои вкладки лишь
        // для удобства выбора. Значит, и ведут себя как фазы: они характеризуют ПОСТУПЛЕНИЕ и
        // ВЫБЫТИЕ, а не наличие, — остатка у такой строки нет, там крестик.
        // ПО НАЧАЛУ КАТЕГОРИИ, как и у фаз: у полей связанных справочников она идёт путём
        // («Отправитель: Склад: Регион»).
        || ch.Category.StartsWith(CharacteristicKey.SenderCategory, System.StringComparison.OrdinalIgnoreCase)
        || ch.Category.StartsWith(CharacteristicKey.ReceiverCategory, System.StringComparison.OrdinalIgnoreCase)
        // ПОТРЕБИТЕЛИ (05.10.2026) – тоже сторона расходной фазы.
        || ch.Category.StartsWith(CharacteristicKey.ConsumerCategory, System.StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Уровень-ОПЕРАЦИЯ. Операция, как и фаза, характеризует не объект, а его ПОСТУПЛЕНИЕ или
    /// ВЫБЫТИЕ: приходная строка несёт свойства операции, которая объект создала, расходная — той,
    /// что его списала. Объекты у этих двух сторон разные, и остаток по такому уровню значит не
    /// то, что кажется, — ровно как у фаз.
    /// </summary>
    private static bool OperationLevel(CharacteristicKey ch) =>
        // Как и у фаз — ПО НАЧАЛУ: у полей связанных справочников категория идёт путём
        // («Операция: Основание», «Операция: Склад: Регион»), и точное сравнение их не ловило.
        ch.Category.StartsWith("Операция", System.StringComparison.OrdinalIgnoreCase);

    /// <summary>Уровень-ДВИЖЕНИЕ: фаза или операция (свойство поступления/выбытия, не объекта).</summary>
    private static bool MovementLevel(CharacteristicKey ch) => PhaseLevel(ch) || OperationLevel(ch);

    /// <summary>Уровень-СУБЪЕКТ (и его связанные справочники): ВЛАДЕЛЕЦ вещи, а не сама вещь.</summary>
    private static bool SubjectLevel(CharacteristicKey ch) =>
        ch.Category.StartsWith("Субъект", System.StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Уровень-СВОЙСТВО ОБЪЕКТА: не движение, не промежуток времени и не субъект.
    ///
    /// СУБЪЕКТ СЮДА НЕ ВХОДИТ НАРОЧНО. Уровень «Субъект: Имя» Система ставит в иерархию САМА
    /// (это критерий «чей отчёт»), он есть почти всегда, — и считай мы его свойством объекта,
    /// режим «Итоги» не включался бы никогда. А отчёт «мои движения по фазам» именно им и
    /// является: свойств самой вещи в нём нет, значит, и остатка по строкам нет — есть итоги.
    /// </summary>
    private static bool ObjectLevel(CharacteristicKey ch) =>
        !MovementLevel(ch) && !PeriodLevel(ch) && !SubjectLevel(ch);

    /// <summary>
    /// РЕЖИМ «ИТОГИ». Иерархия описывает ТОЛЬКО движения (фазы, операции, промежутки) — свойств
    /// самого объекта в ней нет ни в строках, ни в заголовке.
    ///
    /// Тогда остатка в обычном смысле не существует: считать «сколько лежит по фазе Приход»
    /// не по чему — объекты у приходной и расходной сторон разные. Зато осмысленны ИТОГИ:
    /// столбец «на конец» показывает сумму оборотов, положительных за вычетом отрицательных, а
    /// столбец «на начало» ПУСТ (до периода движений не было по определению — уровень их и
    /// описывает). Такой отчёт в хозяйстве востребован не меньше остаточного.
    ///
    /// Если же в иерархии есть хоть одно свойство объекта, всё наоборот: остаток по нему
    /// существует, а у строк-движений его нет — там и стои́т крестик.
    /// </summary>
    private bool TotalsMode =>
        (_levels.Any(MovementLevel) || _columnLines.Any(MovementLevel))
        && !_levels.Any(ObjectLevel) && !_columnLines.Any(ObjectLevel);

    /// <summary>Обороты промежутков — нарастающим итогом (см. <see cref="BalanceReportParams.TurnoverCumulative"/>).</summary>
    private bool CumulativeTurnover => _p.TurnoverCumulative && _p.UseTurnover;

    /// <summary>Уровень-ПРОМЕЖУТОК времени (год, квартал, месяц, неделя, день).</summary>
    private static bool PeriodLevel(CharacteristicKey ch) =>
        string.Equals(ch.Category, CharacteristicKey.PeriodCategory, System.StringComparison.Ordinal);

    /// <summary>
    /// БЫЛА ЛИ ЭТА СТРОКА (объект) в границах — то же правило, что и у остатков. Границы уже
    /// приведены к отчёту (<see cref="ClampBounds"/>).
    /// </summary>
    private static bool ExistsBetween(DataRow r, DateTime? bFrom, DateTime bTo)
    {
        if (r["__kind"] is int k && k != 0)
        {
            return false;   // расходная строка — то же движение, что и приходная
        }

        var d = r["__date"] is DateTime dt ? dt : DateTime.MinValue;
        var dep = r["__departure"] is DateTime dv ? (DateTime?)dv : null;

        bool ExistsAt(DateTime b) => d <= b && (dep is null || dep > b);
        return (bFrom.HasValue && ExistsAt(bFrom.Value)) || ExistsAt(bTo);
    }

    /// <summary>Кэш наборов для остатков на одну перестройку отчёта (см. <see cref="BalanceRowsFor"/>).</summary>
    private readonly Dictionary<string, List<DataRow>> _balanceRows = new();

    /// <summary>
    /// БЫЛО ЛИ ХОТЬ ЧТО-НИБУДЬ из набора в этих границах: объект существует на момент b, если
    /// создан не позже b и не выбыл к b (то же правило, что у самих остатков). Границы приходят
    /// сырыми — приводим их так же, как перед подсчётом (ClampBounds).
    /// </summary>
    private bool ExistedWithin(List<DataRow> rows, DateTime periodStart, DateTime periodEnd)
    {
        var (bFrom, bTo) = ClampBounds(periodStart, periodEnd);
        foreach (var r in rows)
        {
            AL.Services.ReportBuild.Check();
            if (ExistsBetween(r, bFrom, bTo))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// ГРАНИЦЫ ПРОМЕЖУТКА, ПРИВЕДЁННЫЕ К ОТЧЁТУ.
    ///
    /// Начало — ПОСЛЕДНЕЕ МГНОВЕНИЕ ПЕРЕД промежутком: остаток на начало марта это то, что
    /// лежало на складе в конце февраля. Только так конец одного промежутка сходится с началом
    /// следующего, и разность даёт оборот. У самого края оси времени вычитать нечего (имя ветви
    /// неизвестно, границы во всю ось) — берём край как есть, иначе DateTime кинул бы исключение.
    ///
    /// Обрезка по отчёту: отчёт с 28 января даёт в строке «январь» и движения, и остаток на
    /// начало с 28-го, а не с 1-го.
    /// </summary>
    private (DateTime? From, DateTime To) ClampBounds(DateTime periodStart, DateTime periodEnd)
    {
        var open = periodStart > DateTime.MinValue ? periodStart.AddTicks(-1) : DateTime.MinValue;
        if (_p.From is DateTime f && f > open)
        {
            open = f;
        }

        return (open, periodEnd > _p.To ? _p.To : periodEnd);
    }

    /// <summary>Предел перечисления промежутков (см. <see cref="PeriodsWithin"/>).</summary>
    private const int MaxEnumeratedPeriods = 1000;

    /// <summary>
    /// ВСЕ ПРОМЕЖУТКИ УРОВНЯ В ГРАНИЦАХ — подписью и границами каждого.
    ///
    /// ПРОМЕЖУТКИ ПЕРЕЧИСЛЯЮТСЯ ПО КАЛЕНДАРЮ, А НЕ ВЫВОДЯТСЯ ИЗ ДАННЫХ (решение пользователя:
    /// «выводить все значения в промежутке, не сокращать»). Прежде строки заводились по
    /// движениям, и месяц без движений пропадал: остаток «прыгал» с конца января на начало
    /// марта, будто февраля не было вовсе. Заодно это даёт границы промежутка ПО ПОДПИСИ —
    /// провалившись в «2026-02», отчёт знает его границы, даже если движений там нет ни одного.
    ///
    /// Возвращает null, когда перечислить нельзя: открытое начало отчёта (перечислять не от
    /// чего), неизвестное имя ветви или слишком много промежутков (уровень «Час» на годовом
    /// отчёте — это десятки тысяч строк). Тогда остаётся прежний порядок — по данным.
    /// </summary>
    private List<(string Label, DateTime Start, DateTime End)>? PeriodsWithin(
        string name, DateTime windowStart, DateTime windowEnd)
    {
        // ПЕРЕЧИСЛЕНИЕ ЗАПОМИНАЕТСЯ НА СБОРКУ. Оно зависит только от имени ветви и границ окна, а
        // спрашивают его на каждый узел обхода: в развёрнутом отчёте по тысяче объектов с уровнем
        // «Месяц» это тысяча одинаковых календарей подряд.
        var cacheKey = name + "\u0001" + windowStart.Ticks + "\u0001" + windowEnd.Ticks;
        if (_periodSlices.TryGetValue(cacheKey, out var ready))
        {
            return ready;
        }

        var made = PeriodsWithinCore(name, windowStart, windowEnd);
        _periodSlices[cacheKey] = made;
        return made;
    }

    /// <summary>Кэш перечисленных промежутков на одну сборку отчёта (см. <see cref="PeriodsWithin"/>).</summary>
    private readonly Dictionary<string, List<(string Label, DateTime Start, DateTime End)>?> _periodSlices = new();

    private List<(string Label, DateTime Start, DateTime End)>? PeriodsWithinCore(
        string name, DateTime windowStart, DateTime windowEnd)
    {
        if (_p.From is not DateTime from)
        {
            return null;   // открытое начало («3000 г.») — перечислять не от чего
        }

        var s = windowStart > from ? windowStart : from;
        var e = windowEnd < _p.To ? windowEnd : _p.To;
        var list = new List<(string Label, DateTime Start, DateTime End)>();
        if (e < s)
        {
            return list;
        }

        var cursor = s;
        while (cursor <= e)
        {
            AL.Services.ReportBuild.Check();
            var label = CharacteristicKey.PeriodLabel(name, cursor);
            if (label.Length == 0)
            {
                return null;   // имя ветви неизвестно — нарезки нет
            }

            var (ps, pe) = CharacteristicKey.PeriodBounds(name, cursor);
            list.Add((label, ps, pe));
            if (list.Count > MaxEnumeratedPeriods || pe < cursor || pe >= DateTime.MaxValue.AddTicks(-1))
            {
                return list.Count > MaxEnumeratedPeriods ? null : list;
            }

            cursor = pe.AddTicks(1);
        }

        return list;
    }

    /// <summary>
    /// ПОПАДАЕТ ЛИ ДВИЖЕНИЕ В ОБОРОТ отчёта — то есть в промежуток (начало; конец].
    ///
    /// Нужно ПРОМЕЖУТКАМ. В таблице движений лежит ВСЯ история с начала базы, а не только
    /// отчётный период: без неё не посчитать входящий остаток. Для обычных свойств это
    /// безразлично (строка «Груша» одна на любой период), а вот уровень «День» наплодил бы
    /// строку на каждый день существования базы — и все пустые, кроме отчётных. Поэтому группы
    /// промежутков, в которых нет ни одного оборотного движения, в отчёт не идут.
    ///
    /// Служебные движения (не пользовательские) в обороты не входят и промежутка не образуют:
    /// иначе появился бы месяц, в котором «ничего не было», но строка есть.
    /// </summary>
    private bool InTurnover(DataRow r)
    {
        if (r["__user"] is int u && u != 1)
        {
            return false;
        }

        var d = r["__date"] is DateTime dt ? dt : DateTime.MinValue;
        return d <= _p.To && (_p.From is not DateTime f || d > f);
    }

    /// <summary>
    /// Отбросить группы уровня-ПРОМЕЖУТКА, целиком лежащие вне отчётного периода (см.
    /// <see cref="InTurnover"/>). Для прочих уровней — ничего не меняем.
    /// </summary>
    private bool KeepLevelGroup(int level, IEnumerable<DataRow> movements) =>
        level >= _levels.Count
        || !string.Equals(_levels[level].Category, CharacteristicKey.PeriodCategory,
            System.StringComparison.Ordinal)
        || movements.Any(InTurnover);

    /// <summary>Пересчитать набор комбинаций значений столбцовых свойств (упорядоченный) — по нему
    /// строятся группы столбцов перекрёстного отчёта.</summary>
    private void ComputeCombos()
    {
        _combos = new List<string[]>();
        if (!CrossTab)
        {
            return;
        }

        IEnumerable<DataRow> baseRows = FilteredRows(0);

        // ПРОМЕЖУТОК В ЗАГОЛОВКЕ — только отчётный. В таблице движений лежит вся история базы
        // (она нужна входящему остатку), и без этого условия «День» в заголовке дал бы столбец
        // на каждый день существования базы. См. InTurnover.
        var periodColumn = _columnLines.Any(c =>
            string.Equals(c.Category, CharacteristicKey.PeriodCategory, System.StringComparison.Ordinal));

        var seen = new HashSet<string>();
        var list = new List<string[]>();

        // ОБРАЗЕЦ ДАТЫ для каждой комбинации: по нему считаются границы промежутка, вынесенного
        // в заголовок. Взять дату из движений конкретной СТРОКИ нельзя: в этой ячейке их может
        // не быть вовсе (столбец есть, а у этой строки в нём пусто), а остаток на границы всё
        // равно надо посчитать. Поэтому запоминаем дату при сборке столбцов, один раз на весь
        // отчёт: любая строка комбинации лежит в том же промежутке.
        var samples = new Dictionary<string, DateTime>();

        foreach (var r in baseRows)
        {
            AL.Services.ReportBuild.Check();
            if (periodColumn && !InTurnover(r))
            {
                continue;
            }

            // ПО ЗНАЧЕНИЮ НА КАЖДУЮ СТРОКУ ШАПКИ, приклеенные наравне с прочими: склейка в
            // заголовке — это не одно свойство с приписками, а несколько уровней, показанных
            // друг под другом. Взять приклеенное значение с первого движения комбинации (как
            // было) можно, только если оно у комбинации одно; у независимого свойства значений
            // много, и все, кроме первого, пропадали бы из отчёта.
            var vals = _columnLines.Select(c => CharValue(r, c)).ToArray();

            // ГАЛОЧКИ ПОКАЗА УПРАВЛЯЮТ СТРОКАМИ, А НЕ СТОЛБЦАМИ (правило пользователя). Прежде
            // комбинация с пустым значением заголовочного свойства в столбцы не выносилась — и
            // остаток, лежащий «в (не задано)», пропадал из отчёта совсем: спрятать строку
            // значит убрать её из виду, а убрать столбец значит потерять числа.

            var ck = string.Join("", vals);
            if (seen.Add(ck))
            {
                list.Add(vals);
            }

            if (periodColumn && !samples.ContainsKey(ck) && r["__date"] is DateTime sd)
            {
                samples[ck] = sd;
            }
        }

        // СТОЛБЦЫ — ПО СЛОВАРЮ, КОГДА ГАЛОЧКА СНЯТА (решение пользователя, 10.09.2026): то же
        // правило, что и у строк. Прежде столбец заводился только тому значению, что нашлось в
        // движениях, и чего в отчёте нет — было не видно.
        //
        // Промежуток в заголовке словаря не имеет (он перечисляется по датам движений): у
        // такого сочетания словарные значения не строим вовсе — иначе к столбцам-месяцам
        // добавились бы столбцы без месяца.
        if (!_p.HideZeroRows && !periodColumn)
        {
            var parts = _columnLines.Select(c => DictionaryValuesOf(c)).ToList();
            var total = parts.Count == 0 ? 0L : 1L;
            foreach (var p in parts)
            {
                AL.Services.ReportBuild.Check();
                total *= p.Count;
            }

            // Предел тот же, что у самих столбцов: больше строить незачем — отчёт всё равно
            // объявят непостроимым (см. ColumnLimit), и предупреждение о переключении режима
            // выдаст сборка.
            if (total > 0 && total <= ColumnLimit)
            {
                IEnumerable<string[]> combos = new[] { System.Array.Empty<string>() };
                foreach (var part in parts)
                {
                    AL.Services.ReportBuild.Check();
                    var fixedPart = part;
                    combos = combos.SelectMany(prefix => fixedPart.Select(v => prefix.Append(v).ToArray()));
                }

                foreach (var vals in combos)
                {
                    AL.Services.ReportBuild.Check();
                    if (seen.Add(string.Join(string.Empty, vals)))
                    {
                        list.Add(vals);
                    }
                }
            }
        }

        // Порядок столбцов — по значениям СВЕРХУ ВНИЗ по строкам шапки: сперва по первой
        // строке, при равенстве — по второй и так далее (строк шапки бывает и больше двух,
        // когда свойства склеены).
        list.Sort((a, b) =>
        {
            for (var i = 0; i < a.Length && i < b.Length; i++)
            {
                AL.Services.ReportBuild.Check();
                var cmp = StringComparer.CurrentCulture.Compare(a[i], b[i]);
                if (cmp != 0)
                {
                    return cmp;
                }
            }

            return 0;
        });

        // ПУСТЫЕ ГРУППЫ СТОЛБЦОВ — ПРОЧЬ (вторая сборка, см. _emptyCombos): галочка «не
        // показывать строки и столбцы с нулевыми значениями» убирает и столбец, в котором ни у
        // одной строки нет числа.
        if (_p.HideZeroRows && _emptyCombos.Count > 0)
        {
            list = list.Where(v => !_emptyCombos.Contains(string.Join(string.Empty, v))).ToList();
        }

        _combos = list;

        _comboSamples = _combos
            .Select(v => samples.TryGetValue(string.Join("", v), out var d) ? (DateTime?)d : null)
            .ToList();

    }

    /// <summary>Дата-образец каждой комбинации столбцов (параллельно <c>_combos</c>): по ней
    /// считаются границы промежутка, вынесенного в заголовок. Null — промежутка в столбцах нет.</summary>
    private List<DateTime?> _comboSamples = new();

    /// <summary>Ключ комбинации БЕЗ промежутков: промежуток задаёт не набор строк, а момент, на
    /// который считается остаток, — и делить по нему сам набор нельзя.</summary>
    private string ComboKeyNoPeriod(DataRow r) => string.Join("",
        _columnLines.Where(c => !PeriodLevel(c)).Select(c => CharValue(r, c)));

    /// <summary>То же для готовой комбинации значений (она выровнена по <c>_columnLines</c>).</summary>
    private string ComboKeyNoPeriod(string[] vals) => string.Join("",
        vals.Where((_, i) => i < _columnLines.Count && !PeriodLevel(_columnLines[i])));

    // ==================== Уровень, путь ====================

    /// <summary>Подпись текущего уровня группировки. У «Контрагент» — квалифицированная
    /// («Контрагент: Имя»), чтобы отличать от одноимённого поля «Субъект».</summary>
    private string CurrentCharName => _levels.Count > 0 ? DisplayName(_levels[0]) : "Свойства";

    /// <summary>Подпись характеристики: связка фаз «Фаза (связка): X ⇄ Y», «Контрагент: Имя» для
    /// контрагента, иначе имя поля.</summary>
    private static string DisplayName(CharacteristicKey c) =>
        !string.IsNullOrEmpty(c.LinkedExpenseName)
            ? CharacteristicKey.LinkTitle(c.Category, c.LinkedCategory) is { } title
                ? $"{title}: {c.Name} ⇄ {c.LinkedExpenseName}"
                : $"Связка: {c.Category}: {c.Name} ⇄ {c.LinkedCategory}: {c.LinkedExpenseName}"
            : CharacteristicKey.IsPartyCategory(c.Category)
                ? c.Category + ": " + c.Name
                : c.Name;

    /// <summary>
    /// Значение характеристики для строки-движения с учётом СВЯЗКИ ФАЗ: у связанной пары
    /// «Фаза (приход)»+«Фаза (расход)» приходная строка (__kind=0) берёт значение приходной фазы,
    /// расходная (__kind=1) — расходной. Обычная характеристика — просто её столбец.
    /// </summary>
    private static string CharValue(DataRow r, CharacteristicKey ch)
    {
        if (!string.IsNullOrEmpty(ch.LinkedExpenseName))
        {
            var isExpense = r["__kind"] is int k && k == 1;
            return isExpense
                ? Cell(r, CharacteristicKey.ColumnKey(ch.LinkedCategory, ch.LinkedExpenseName!))
                : Cell(r, CharacteristicKey.ColumnKey(ch.Category, ch.Name));
        }

        return Cell(r, CharacteristicKey.ColumnKey(ch.Category, ch.Name));
    }

    /// <summary>Характеристика вместе со всеми приклеенными к ней (сама — первой).</summary>
    private static IEnumerable<CharacteristicKey> WithAttached(CharacteristicKey ch) =>
        ch.Attached is { Count: > 0 } a
            ? new[] { ch }.Concat(a)
            : new[] { ch };

    /// <summary>Приклеенные свойства уровня иерархии (пусто, если склейки нет или уровня нет).</summary>
    private IReadOnlyList<CharacteristicKey> AttachedOf(int level)
    {
        var start = BlockStart(level);
        var last = BlockLast(level);
        if (last <= start)
        {
            return Array.Empty<CharacteristicKey>();
        }

        var list = new List<CharacteristicKey>();
        for (var i = start + 1; i <= last; i++)
        {
            AL.Services.ReportBuild.Check();
            list.Add(_levels[i]);
        }

        return list;
    }

    /// <summary>Ключ столбца приклеенного свойства: уровень иерархии и номер свойства в склейке.</summary>
    private static string AttachedKey(int level, int index) =>
        AttachedPrefix + level.ToString(CultureInfo.InvariantCulture) + "_"
        + index.ToString(CultureInfo.InvariantCulture);

    /// <summary>Приставка ключей столбцов приклеенных свойств (ключи мер её не используют).</summary>
    private const string AttachedPrefix = "att";

    /// <summary>
    /// ЧИСЛО, ПРИТВОРЯЮЩЕЕСЯ ТЕКСТОМ: «Цена» и коэффициенты перевода («К↔М» и прочие).
    /// В отчёте они идут характеристиками — то есть текстовыми столбцами, — а читаются как
    /// числа, и жать их к левому краю значило бы ломать разряды (замечено пользователем:
    /// коэффициенты прижимались влево). Прежде здесь стояла одна «Цена»: коэффициентов ещё
    /// не было.
    /// </summary>
    private static bool IsPriceLike(CharacteristicKey ch) => AL.Data.PriceCatalog.IsService(ch.Name);

    /// <summary>Значение УРОВНЯ иерархии (по индексу) для строки — с учётом связки фаз. За пределами
    /// иерархии (псевдоуровень «Свойства»/провал) — прямой столбец.</summary>
    /// <summary>
    /// НИЖЕ ОДНИ Н/З: у всех строк данных на всех уровнях иерархии под <paramref name="last"/> значения
    /// пусты (нет строк – тоже да). Нужна галочке «не показывать строки с пустым значением ни в одном
    /// текстовом столбце» (решение пользователя, 01.10.2026): пустая строка, под которой есть значения,
    /// остаётся – иначе пропали бы её непустые дети.
    /// </summary>
    private bool DeeperEmpty(IEnumerable<DataRow>? rows, int last)
    {
        if (rows is null)
        {
            return true;
        }

        for (var j = last + 1; j < _levels.Count; j++)
        {
            AL.Services.ReportBuild.Check();
            var level = j;
            if (rows.Any(r => !string.IsNullOrEmpty(LevelValue(r, level))))
            {
                return false;
            }
        }

        return true;
    }

    private string LevelValue(DataRow r, int level)
    {
        if (level < _levels.Count)
        {
            return CharValue(r, _levels[level]);
        }

        return Cell(r, "Свойства");
    }

    public ObservableCollection<ReportPathItem> Path { get; } = new();

    private void RebuildPath() => RebuildTreePath(Selected);

    /// <summary>
    /// ПУТЬ В ДЕРЕВЕ – ПО ВЫБРАННОЙ СТРОКЕ (замечание пользователя, 20.10.2026: прежде путь строился только провалом, а в дереве провала нет –
    /// стояло одно «Всё»): «Всё» / «Свойство = значение» предков / сама строка; звено на блок (склейка – одним звеном). Щелчок по звену
    /// выделяет этого предка (<see cref="GoToLevel"/>).
    /// </summary>
    private void RebuildTreePath(ReportRow? row)
    {
        Path.Clear();
        var values = row?.Path ?? System.Array.Empty<string>();
        Path.Add(new ReportPathItem(AL.Services.Lang.T("Всё"), string.Empty, 0, IsChar: false, IsLast: values.Count == 0));
        var at = 0;
        while (at < values.Count && at < _levels.Count)
        {
            AL.Services.ReportBuild.Check();
            var end = Math.Min(BlockLast(at), values.Count - 1);
            Path.Add(new ReportPathItem(DisplayName(_levels[at]), JoinLabels(Enumerable.Range(at, end - at + 1).Select(i => values[i]), " | "),
                end + 1, IsChar: true, IsLast: end == values.Count - 1));
            at = end + 1;
        }
    }

    /// <summary>Выделить предка выбранной строки с путём длиной <paramref name="length"/> (0 – «Всё»: первая строка).</summary>
    private void SelectTreeAncestor(int length)
    {
        var values = Selected?.Path ?? System.Array.Empty<string>();
        if (length > 0 && length >= values.Count)
        {
            return;   // звено самой строки – уже выделена
        }

        var target = _allRows.FirstOrDefault(r => length == 0
            || r.Path.Count == length && r.Path.Take(length).SequenceEqual(values.Take(length)));
        if (target is not null)
        {
            Selected = target;
        }
    }

    // ==================== Данные / показ ====================

    public DataView View => _display.DefaultView;

    [ObservableProperty]
    private ReportRow? _selected;

    partial void OnSelectedChanged(ReportRow? value)
    {
        OnPropertyChanged(nameof(PositionText));
        OnPropertyChanged(nameof(CanMovePrev));
        OnPropertyChanged(nameof(CanMoveNext));
        ApplyLineageHighlight(value);
        RebuildTreePath(value);   // путь в дереве – по выбранной строке (20.10.2026)
    }

    /// <summary>
    /// Подсветка родства (как в дереве «Истории»): предки выбранной строки –
    /// бледно-зелёные, все её потомки – бледно-розовые, братья и посторонние – без подсветки. Родство берём по отступам строк (_rowIndent).
    /// </summary>
    private void ApplyLineageHighlight(ReportRow? current)
    {
        if (_display.Columns.Count == 0 || !_display.Columns.Contains("__relation"))
        {
            return;
        }

        // Сброс прежней подсветки.
        foreach (DataRow dr in _display.Rows)
        {
            AL.Services.ReportBuild.Check();
            if (dr["__relation"] is int rel && rel != 0)
            {
                dr["__relation"] = 0;
            }
        }

        if (current is null)
        {
            return;
        }

        // Строка сопоставляется по УНИКАЛЬНОМУ номеру (Index), а не по подписи — иначе при
        // повторяющихся подписях («(не задано)») подсветка уезжала на чужую строку.
        var i = current.Index;
        if (i < 0 || i >= _rowIndent.Count || _display.Rows.Count != _rowIndent.Count)
        {
            return;
        }

        var depth = _rowIndent[i];

        // Только ОДИН уровень (как в «Истории»): непосредственные ДЕТИ — идущие ниже строки, пока
        // отступ больше уровня строки; помечаем лишь прямых (отступ ровно на один больше), внуков
        // (глубже) не трогаем.
        for (var j = i + 1; j < _rowIndent.Count && _rowIndent[j] > depth; j++)
        {
            AL.Services.ReportBuild.Check();
            if (_rowIndent[j] == depth + 1)
            {
                _display.Rows[j]["__relation"] = 2;
            }
        }

        // Непосредственный РОДИТЕЛЬ — ближайшая вышестоящая строка на один уровень выше (и всё).
        for (var k = i - 1; k >= 0; k--)
        {
            AL.Services.ReportBuild.Check();
            if (_rowIndent[k] < depth)
            {
                if (_rowIndent[k] == depth - 1)
                {
                    _display.Rows[k]["__relation"] = 1;
                }

                break; // нашли границу родителя — предков выше уже не подсвечиваем
            }
        }
    }

    // ==================== Дерево строк (решение пользователя, 15.10.2026) ====================
    //
    // ИЕРАРХИЯ СТРОК РАСКРЫВАЕТСЯ И СВОРАЧИВАЕТСЯ, КАК ДЕРЕВО: у строки с ветвями слева кружок с плюсом или минусом (вид – значок
    // раскрытия деревьев, «TreeExpander»); отчёт всегда строится развёрнутым, свёрнутые ветви прячет отбор вида. Галочка «Развернуть
    // отчётную иерархию» снята. Раскрытые ветви помнятся по пути строки и переживают пересборку (галочки, Ctrl+0, Shift+Пробел).

    private const string TreeDepthColumn = "__depth";
    private const string TreeToggleColumn = "__toggle";
    private const string TreeHiddenColumn = "__hidden";

    /// <summary>Пути раскрытых строк (значения уровней через служебный разделитель).</summary>
    private readonly HashSet<string> _expandedNodes = new(StringComparer.Ordinal);

    /// <summary>Раскрыть всё при первой сборке (<see cref="BalanceReportParams.TreeAllExpanded"/>) – только раз.</summary>
    private bool _treeSeeded;

    private static string NodeKey(ReportRow row) => string.Join("\u001f", row.Path);

    /// <summary>У строки есть ветви: следующая строка отчёта глубже.</summary>
    private bool HasBranches(int index)
        => index >= 0 && index + 1 < _rowIndent.Count && _rowIndent[index + 1] > _rowIndent[index];

    /// <summary>Все ветви раскрыты (кнопка «Развернуть/свернуть все ветви»).</summary>
    public bool AllExpanded
    {
        get
        {
            var any = false;
            for (var i = 0; i < _allRows.Count; i++)
            {
                AL.Services.ReportBuild.Check();
                if (HasBranches(i))
                {
                    any = true;
                    if (!_expandedNodes.Contains(NodeKey(_allRows[i])))
                    {
                        return false;
                    }
                }
            }

            return any;
        }
        set
        {
            if (value)
            {
                for (var i = 0; i < _allRows.Count; i++)
                {
                    AL.Services.ReportBuild.Check();
                    if (HasBranches(i))
                    {
                        _expandedNodes.Add(NodeKey(_allRows[i]));
                    }
                }
            }
            else
            {
                _expandedNodes.Clear();
            }

            // Выбранная строка ушла в свёрнутую ветвь – выбранным становится её верхний предок.
            var keep = Selected;
            if (!value && keep is not null && keep.Index < _rowIndent.Count)
            {
                var k = keep.Index;
                while (k > 0 && _rowIndent[k] > 0)
                {
                    AL.Services.ReportBuild.Check();
                    k--;
                }

                keep = _allRows[k];
            }

            RefreshTree(keep);
        }
    }

    /// <summary>Кружок первого столбца (ReportTreeColumn).</summary>
    public void ToggleRow(DataRowView row)
    {
        if (row["__id"] is int id)
        {
            ToggleNodeAt(id);
        }
    }

    /// <summary>Кружок строки с номером <paramref name="index"/> (скрытый «__id»).</summary>
    public void ToggleNodeAt(int index)
    {
        if (index >= 0 && index < _allRows.Count)
        {
            ToggleNode(_allRows[index]);
        }
    }

    /// <summary>Раскрыть либо свернуть ветвь строки (кружок, двойной щелчок, Enter).</summary>
    public void ToggleNode(ReportRow? row)
    {
        if (row is null || !HasBranches(row.Index))
        {
            return;
        }

        var key = NodeKey(row);
        if (!_expandedNodes.Remove(key))
        {
            _expandedNodes.Add(key);
        }

        RefreshTree(row);
    }

    /// <summary>Пересчитать кружки и спрятанные строки, отбор вида и выбрать строку.</summary>
    private void RefreshTree(ReportRow? select)
    {
        // Отбор снимаем на время записи: иначе вид перестраивался бы на каждой строке.
        _display.DefaultView.RowFilter = string.Empty;
        ApplyTree();
        ApplyFilter();
        if (select is not null && Rows.Contains(select))
        {
            Selected = select;
        }

        OnPropertyChanged(nameof(AllExpanded));
    }

    /// <summary>Разметить дерево: ступень, кружок, спрятана ли строка (под свёрнутым предком).</summary>
    private void ApplyTree()
    {
        if (!_display.Columns.Contains(TreeHiddenColumn) || _display.Rows.Count != _allRows.Count)
        {
            return;
        }

        if (_p.TreeAllExpanded && !_treeSeeded)
        {
            for (var i = 0; i < _allRows.Count; i++)
            {
                AL.Services.ReportBuild.Check();
                if (HasBranches(i))
                {
                    _expandedNodes.Add(NodeKey(_allRows[i]));
                }
            }
        }

        _treeSeeded = true;
        var collapsedAt = int.MaxValue;   // ступень ближайшего свёрнутого предка
        for (var i = 0; i < _allRows.Count; i++)
        {
            AL.Services.ReportBuild.Check();
            var depth = _rowIndent[i];
            var hidden = depth > collapsedAt;
            if (!hidden)
            {
                collapsedAt = int.MaxValue;
            }

            var toggle = 0;
            if (HasBranches(i))
            {
                var open = _expandedNodes.Contains(NodeKey(_allRows[i]));
                toggle = open ? 2 : 1;
                if (!hidden && !open)
                {
                    collapsedAt = depth;
                }
            }

            var dr = _display.Rows[i];
            SetIfDiffers(dr, TreeDepthColumn, depth);
            SetIfDiffers(dr, TreeToggleColumn, toggle);
            SetIfDiffers(dr, TreeHiddenColumn, hidden ? 1 : 0);
        }

        OnPropertyChanged(nameof(AllExpanded));
    }

    private static void SetIfDiffers(DataRow row, string column, int value)
    {
        if (row[column] is not int old || old != value)
        {
            row[column] = value;
        }
    }

    // ==================== Переход по строкам (для режима «Форма») ====================

    private int SelectedIndex => Selected is null ? -1 : Rows.IndexOf(Selected);

    /// <summary>
    /// ЗАПИСЬ НАВИГАТОРА — ЭТО СТРОКА ТОГО, ЧТО ПОКАЗАНО. В таблице строки отчёта, в форме
    /// (повёрнутой таблице) — её собственные строки, то есть измерители; их и больше, и счётчик
    /// при переключении режима меняется вместе с ними. Раньше навигатор в форме двигал столбцы —
    /// счётчик показывал число строк ОТЧЁТА, а на экране двигалась подсветка столбца.
    /// </summary>
    private int NavIndex => IsFormMode ? FormRowIndex : SelectedIndex;

    // СТРОКИ ФОРМЫ СЧИТАЮТСЯ, ТОЛЬКО ПОКА ЕСТЬ ЧТО ПОКАЗЫВАТЬ. Строки формы — это измерители, и
    // от поиска их число не меняется: не найдя ничего, таблица пустела, а счётчик в форме
    // по-прежнему обещал «1 / 12» и стрелки водили по сетке без единого значения.
    private int NavCount => IsFormMode ? (Rows.Count == 0 ? 0 : _form.Table.Rows.Count) : Rows.Count;

    public string PositionText => NavCount == 0 ? "0 / 0" : $"{NavIndex + 1} / {NavCount}";

    /// <summary>Кнопки «первая/предыдущая» и «следующая/последняя» записи притухают на границах.</summary>
    public bool CanMovePrev => NavIndex > 0;

    public bool CanMoveNext => NavCount > 0 && NavIndex < NavCount - 1;

    /// <summary>Перейти к записи по номеру: в форме это строка формы, в таблице — строка отчёта.</summary>
    private void MoveTo(int index)
    {
        if (index < 0 || index >= NavCount)
        {
            return;
        }

        if (IsFormMode)
        {
            FormRowIndex = index;
        }
        else
        {
            Selected = Rows[index];
        }
    }

    [RelayCommand]
    private void MoveFirst() => MoveTo(0);

    [RelayCommand]
    private void MovePrev() => MoveTo(NavIndex - 1);

    [RelayCommand]
    private void MoveNext() => MoveTo(NavIndex + 1);

    [RelayCommand]
    private void MoveLast() => MoveTo(NavCount - 1);

    public ObservableCollection<ReportRow> Rows { get; } = new();

    /// <summary>
    /// Строки-движения после допкритериев уровней (FilterValues), провала на <paramref name="drillDepth"/>
    /// уровней и «не показывать пустые». Общий источник и для показа уровня, и для листания ◄► по
    /// верхнему списку. Ленивая последовательность (перечисляется вызывающим).
    /// </summary>
    /// <summary>
    /// ГРУППЫ СТОЛБЦОВ, ОКАЗАВШИЕСЯ ПУСТЫМИ (ключ — сочетание значений заголовочных свойств).
    /// Заполняются на первой сборке и выбрасываются на второй; живут одну сборку.
    /// </summary>
    private readonly HashSet<string> _emptyCombos = new(StringComparer.Ordinal);

    /// <summary>Идёт та самая вторая сборка — набор пустых групп уже собран, чистить его нельзя.</summary>
    private bool _droppingEmptyColumns;

    /// <summary>Словари характеристик — читаются раз на отчёт (см. DictionaryValuesOf).</summary>
    private readonly Dictionary<string, IReadOnlyList<string>> _dictKeys = new(StringComparer.Ordinal);

    /// <summary>
    /// ВСЕ ЗНАЧЕНИЯ СЛОВАРЯ УРОВНЯ — когда галочка «не показывать строки с нулевыми значениями»
    /// СНЯТА (решение пользователя, 10.09.2026).
    ///
    /// Прежде строки заводились по тому, что нашлось в движениях и остатках, — и понять, чего в
    /// отчёте НЕТ, было нельзя: отсутствующее значение выглядело так же, как несуществующее.
    /// Теперь набор берётся из СЛОВАРЯ характеристики (тот же, что показывает дерево
    /// справочника), и строка есть у каждого известного значения — с нулями там, где ничего не
    /// было. Не хочет пользователь их видеть — ставит галочку, и всё возвращается к прежнему.
    /// С 01.10.2026 (решение пользователя) «словарь» – значения, ИСПОЛЬЗОВАННЫЕ субъектом отчёта
    /// (см. UsedRows), а не общий словарь справочника.
    ///
    /// Промежутки словаря не имеют: они перечисляются календарём. Критерий уровня
    /// (<c>FilterValues</c>) набор сужает: раз уровень отобран по значениям, чужих в нём нет.
    /// </summary>
    private IReadOnlyList<string> DictionaryKeys(int level)
        => _p.HideZeroRows || level < 0 || level >= _levels.Count
            ? System.Array.Empty<string>()
            : DictionaryValuesOf(_levels[level]);

    /// <summary>Движения отчёта после допкритериев уровней строк и заголовка – раз на отчёт.</summary>
    private List<DataRow>? _usedRows;

    private List<DataRow> UsedRows()
    {
        if (_usedRows is not null)
        {
            return _usedRows;
        }

        IEnumerable<DataRow> rows = _source.Rows.Cast<DataRow>();
        foreach (var c in _levels.Concat(_columnLines))
        {
            AL.Services.ReportBuild.Check();
            if (c.FilterValues is { Count: > 0 } vals)
            {
                var set = new HashSet<string>(vals, StringComparer.CurrentCulture);
                rows = rows.Where(r => (CharacteristicKey.FilterHas(set, CharValue(r, c)) != c.FilterNegated));   // «[пусто]» – и незаполненное (18.10.2026)
            }
        }

        return _usedRows = rows.ToList();
    }

    /// <summary>
    /// Словарь ОДНОЙ характеристики (уровня строк либо строки заголовка). Читается раз на отчёт:
    /// ключ — категория и имя (со связкой), значения одни и те же.
    /// </summary>
    private IReadOnlyList<string> DictionaryValuesOf(CharacteristicKey ch)
    {
        var cacheKey = $"{ch.Category}|{ch.Name}|{ch.LinkedCategory}|{ch.LinkedExpenseName}";
        if (_dictKeys.TryGetValue(cacheKey, out var cached))
        {
            return cached;
        }

        var values = new List<string>();
        if (!string.Equals(ch.Category, CharacteristicKey.PeriodCategory, System.StringComparison.Ordinal))
        {
            // ТОЛЬКО ЗНАЧЕНИЯ, ИСПОЛЬЗОВАННЫЕ СУБЪЕКТОМ ОТЧЁТА (решение пользователя, 01.10.2026):
            // в отчётах субъекта не показываются ни в каком случае значения, им не использованные.
            // Прежде набор брался из общего словаря характеристики (справочника) – и в отчёт
            // Михаила попадали названия чужих объектов. Теперь – из движений отчёта, прошедших
            // допкритерии уровней (субъект задаётся критерием «Субъект: имя = …»), за всё время:
            // значение, бывшее у субъекта и сейчас нулевое, остаётся строкой с нулями.
            // Связка сторон учтена в CharValue (у расхода – расходное поле).
            values.AddRange(UsedRows().Select(r => CharValue(r, ch)));

            if (ch.FilterValues is { Count: > 0 } vals)
            {
                var allowed = new HashSet<string>(vals, StringComparer.CurrentCulture);
                values = values.Where(v => CharacteristicKey.FilterHas(allowed, v) != ch.FilterNegated).ToList();
            }
        }

        var result = values
            .Where(v => !string.IsNullOrWhiteSpace(v))
            .Distinct(StringComparer.CurrentCulture)
            .ToList();

        _dictKeys[cacheKey] = result;
        return result;
    }

    private IEnumerable<DataRow> FilteredRows(int drillDepth)
    {
        IEnumerable<DataRow> rows = _source.Rows.Cast<DataRow>();

        // Допкритерии фильтрации уровней иерархии («[Поле] = знач1, знач2»): действует на ВЕСЬ отчёт.
        // Значение уровня — с учётом связки фаз (CharValue).
        // И ПО СТРОКАМ, И ПО ЗАГОЛОВКУ. Критерий у свойства, вынесенного в заголовок, задаётся
        // так же, как у строк, показывается в настройке — а в отчёте не действовал вовсе: этот
        // перебор шёл по одним уровням строк.
        foreach (var ch in _levels.Concat(_columnLines))
        {
            AL.Services.ReportBuild.Check();
            if (ch.FilterValues is { Count: > 0 } vals)
            {
                var set = new HashSet<string>(vals, StringComparer.CurrentCulture);
                rows = rows.Where(r => (CharacteristicKey.FilterHas(set, CharValue(r, ch)) != ch.FilterNegated));   // «[пусто]» – и незаполненное (18.10.2026)
            }
        }

        // «НЕ ПОКАЗЫВАТЬ ПУСТЫЕ» ЗДЕСЬ НЕ ДЕЙСТВУЕТ — И ЭТО СУЩЕСТВЕННО.
        //
        // Галочка прячет СТРОКУ с пустым значением, а не выбрасывает движение из отчёта. Прежде
        // отсев шёл здесь, по ВСЕМ уровням разом, и получалось трижды неверно:
        //   • движение с пустым значением НИЖНЕГО уровня пропадало из итогов верхнего — груша,
        //     у которой не указан цвет, не входила в собственный остаток;
        //   • провалившись в такую грушу, пользователь попадал на пустой уровень: строк там не
        //     осталось вовсе, хотя показать следовало «(не задано)»;
        //   • столбцы перекрёстного отчёта считались по тем же обрезанным движениям.
        // Теперь пустое значение отсеивается там, где строка и заводится (см. Walk), а уровень
        // без единой строки галочка не оставляет.
        return rows;
    }

    private void Rebuild()
    {
        var outer = !ReportBuild.IsActive;
        using var build = ReportBuild.Scope();
        try
        {
            ReportBuild.Check();
            RebuildCore();
            ReportBuild.Check();
        }
        catch (OperationCanceledException) when (_shown && outer)
        {
            build.Dispose();
            _display.Rows.Clear();
            _allRows.Clear();
            _rowIndent.Clear();
            OnPropertyChanged(nameof(View));
            OnPropertyChanged(nameof(PositionText));
            OnPropertyChanged(nameof(CanMovePrev));
            OnPropertyChanged(nameof(CanMoveNext));
            _dialog.ShowMessage(Lang.T(EscapeCancelledMessage));
        }
    }

    private void RebuildCore()
    {
        // ВАЖНО: снять активный фильтр перед правкой строк. Иначе при добавлении строк
        // DataView пересчитывает индекс и вычисляет [char] LIKE '…' на строке в
        // промежуточном состоянии — и падает с NullReferenceException. Фильтр вернёт
        // ApplyFilter() в конце.
        _display.DefaultView.RowFilter = string.Empty;
        // Порядок вида тоже снимаем перед пересбором столбцов (иначе Sort ссылается на
        // удаляемый столбец).
        _display.DefaultView.Sort = string.Empty;

        _display.Rows.Clear();

        // Пустые группы столбцов — набор ОДНОЙ сборки: на второй он применяется, а всякая
        // новая (провал, отборы, галочки) начинает с чистого листа.
        if (!_droppingEmptyColumns)
        {
            _emptyCombos.Clear();
        }

        _periodSlices.Clear();

        // НАБОРЫ ДЛЯ ОСТАТКОВ — ЧИСТИМ ЗДЕСЬ, ДО ВСЕГО. Кэш живёт одну сборку (провал, отборы и
        // галочки меняют его целиком), а спрашивают его теперь и столбцы (см. ComputeCombos):
        // останься тут прежний, отчёт считал бы столбцы по позавчерашнему набору.
        _balanceRows.Clear();

        ComputeCombos(); // до BuildColumns: столбцы перекрёстного отчёта строятся по комбинациям
        BuildColumns();
        _allRows.Clear();
        _rowIndent.Clear();

        // Столбцов вышло больше предела — отчёт пуст. Строки без столбцов не нужны, а при
        // повторной сборке (провал, переключение режима в уже открытом окне) сообщение
        // показываем здесь: окно уже на экране, и молчать нельзя.
        if (ColumnOverflow)
        {
            // СТОЛБЦОВ МНОГО ИЗ-ЗА СЛОВАРЯ — включаем режим сами и пересобираем (решение
            // пользователя, 10.09.2026): пустые столбцы уйдут, и отчёт, скорее всего,
            // построится. Не поможет — сообщение о пределе выдастся на второй сборке.
            if (ForceHideZeros())
            {
                return;
            }

            if (_shown)
            {
                _dialog.ShowMessage(ColumnOverflowMessage);
            }

            FinishRebuild();
            return;
        }

        var fields = Fields();
        var from = _p.From;
        var to = _p.To;

        // УЗЛЫ отчёта – ВСЯ иерархия сверху вниз: родитель, затем его дети с бо́льшим отступом (дерево одной таблицей).
        // ПУТЬ узла (значения по уровням сверху донизу) нужен ОСТАТКАМ в промежутках: по нему
        // собирается набор строк без отбора по самому промежутку (см. BalanceRowsFor); кэш этих
        // наборов очищен в начале сборки.

        // ОСТАТКИ ВООБЩЕ ПОКАЗЫВАЮТСЯ? От этого зависит, по какому набору заводить строки
        // (см. ниже про промежутки): если показываются одни обороты, строка без движения пуста
        // по определению, и заводить её незачем.
        var balancesShown = _p.UseOpening || _p.UseClosing;
        var totalsMode = TotalsMode;

        var nodes = new List<ReportNode>();

        // РАЗБИЕНИЯ НАБОРОВ ЗАПОМИНАЮТСЯ. Под промежутком набор для остатков у всех соседних
        // промежутков ОДИН И ТОТ ЖЕ (промежуток сужает не набор, а момент), и раскладывать его
        // заново на каждый месяц значило бы обойти всю историю базы столько раз, сколько в
        // отчёте месяцев. Ключ — сам набор (по ссылке) и уровень.
        var splitCache = new Dictionary<(object Set, int Level), Dictionary<string, List<DataRow>>>();

        // Разложить набор по значениям уровня — один проход вместо двух перечислений.
        static Dictionary<string, List<DataRow>> ByValue(
            List<DataRow> rows, System.Func<DataRow, string> value)
        {
            var map = new Dictionary<string, List<DataRow>>(StringComparer.Ordinal);
            foreach (var r in rows)
            {
                AL.Services.ReportBuild.Check();
                var k = value(r);
                if (!map.TryGetValue(k, out var lst))
                {
                    lst = new List<DataRow>();
                    map[k] = lst;
                }

                lst.Add(r);
            }

            return map;
        }

        // ОБХОД ОДНОЙ СТУПЕНИ (блока-склейки) и, в развёрнутом режиме, всего, что под ней.
        //
        // ДВА НАБОРА НА КАЖДЫЙ УЗЕЛ.
        //   movements — движения строки: по ним считаются ОБОРОТЫ;
        //   balance   — набор для ОСТАТКОВ: то же самое, но БЕЗ отбора по промежуткам пути.
        // Пока промежутков в пути нет, это один и тот же набор, и лишней работы не возникает.
        //
        // ЗАЧЕМ ВТОРОЙ НАБОР ЗАВОДИТ СТРОКИ. Под уровнем-промежутком строку нужно завести
        // всему, что в этом промежутке ЛЕЖАЛО, а не только тому, что в нём двигалось: остаток
        // марта состоит из остатков конкретных объектов, и груша, купленная в январе и в марте
        // не тронутая, обязана стоять в марте отдельной строкой со своим остатком. Прежде строки
        // заводились по движениям — и дети не складывались в родителя.
        void Step(List<DataRow> movements, List<DataRow> balance, int first, int indent,
            List<(int Level, string Value)> path, bool hasPeriod, DateTime pStart, DateTime pEnd,
            bool crossOut, bool expand)
        {
            if (first >= _levels.Count)
            {
                return;
            }

            var last = BlockLast(first);

            void Walk(List<DataRow> mvIn, List<DataRow> balIn, int cur,
                List<(int Level, string Value)> pathIn, List<string> values,
                bool hasP, DateTime s0, DateTime e0, bool cross)
            {
                var isPeriod = PeriodLevel(_levels[cur]);
                var isMovement = MovementLevel(_levels[cur]);
                var sameSets = ReferenceEquals(balIn, mvIn);

                // По набору ОСТАТКОВ заводим строки только там, где это осмысленно: под
                // промежутком, при показанных остатках и пока путь не ушёл в уровни-движения
                // (у них остатка нет, и «всё, что лежало» к ним отношения не имеет).
                var useBal = balancesShown && !totalsMode && hasP && !sameSets
                             && !isPeriod && !isMovement && !cross;

                Dictionary<string, List<DataRow>> Split(List<DataRow> rows)
                {
                    var cacheKey = ((object)rows, cur);
                    if (!splitCache.TryGetValue(cacheKey, out var map))
                    {
                        map = ByValue(rows, r => LevelValue(r, cur));
                        splitCache[cacheKey] = map;
                    }

                    return map;
                }

                var mvGroups = Split(mvIn);
                var balGroups = sameSets ? mvGroups : Split(balIn);

                // ПРОМЕЖУТКИ — ПО КАЛЕНДАРЮ, ОСТАЛЬНОЕ — ПО ДАННЫМ. Перечисление даёт и месяцы
                // без движений (их требует ведомость: остаток не должен «прыгать» через
                // пустой месяц), и точные границы каждого — не из образца даты, а из подписи.
                var slices = isPeriod
                    ? PeriodsWithin(_levels[cur].Name, s0, e0)
                    : null;

                var keys = slices is not null
                    ? slices.Select(x => x.Label).ToList()
                    : (useBal ? balGroups.Keys : mvGroups.Keys)
                        .Concat(DictionaryKeys(cur))
                        .Distinct(StringComparer.Ordinal)
                        .OrderBy(k => k, StringComparer.CurrentCulture)
                        .ToList();

                var madeHere = 0;

                void One(string key, bool allowEmpty)
                {
                    // «НЕ ПОКАЗЫВАТЬ ВЕТВИ С ПУСТЫМ ЗНАЧЕНИЕМ» (12.10.2026): ветвь «(н/з)» – прочь вместе со всем, что ниже. Решается на
                    // последнем уровне блока (у склейки – пусты все поля); промежутки «Периодов» пустыми не бывают.
                    if (_p.HideEmptyBranches && !isPeriod && string.IsNullOrEmpty(key) && cur == last && values.All(string.IsNullOrEmpty))
                    {
                        return;
                    }

                    // «НЕ ПОКАЗЫВАТЬ СТРОКИ С ПУСТЫМ ЗНАЧЕНИЕМ НИ В ОДНОМ ТЕКСТОВОМ СТОЛБЦЕ» (решение
                    // пользователя, 01.10.2026; прежде – «хотя бы в одном»): строка прячется, только если
                    // пусто ВСЁ её значение (у склейки – все поля) и ниже по иерархии тоже одни н/з. Решается
                    // на последнем уровне блока, когда известны все его поля; промежуточные поля склейки не
                    // отсекаются.
                    if (_p.HideEmpty && !allowEmpty && string.IsNullOrEmpty(key) && cur == last
                        && values.All(string.IsNullOrEmpty)
                        && DeeperEmpty(mvGroups.TryGetValue(key, out var em) ? em : null, last)
                        && DeeperEmpty(balGroups.TryGetValue(key, out var eb) ? eb : null, last))
                    {
                        return;
                    }

                    var mv2 = mvGroups.TryGetValue(key, out var mvList) ? mvList : new List<DataRow>();

                    // Перечисленный промежуток отчётный по построению — проверять его нечем и
                    // незачем (у проверки нет движений, по которым она судит).
                    if (slices is null && !KeepLevelGroup(cur, mv2))
                    {
                        return;   // промежуток целиком вне отчётного периода
                    }

                    var hasP2 = hasP;
                    var s2 = s0;
                    var e2 = e0;
                    List<DataRow> bal2;

                    if (isPeriod)
                    {
                        // ПРОМЕЖУТОК СУЖАЕТ НЕ НАБОР, А МОМЕНТ. Набор для остатков остаётся
                        // родительским (без отбора по промежутку), а границы пересекаются:
                        // «Год → Месяц» вложены, а «Месяц → Неделя» — нет, и неделя внутри
                        // марта держит только мартовские свои дни. Пересечение это и даёт.
                        bal2 = balIn;
                        var slice = slices?.FirstOrDefault(x =>
                            string.Equals(x.Label, key, System.StringComparison.Ordinal));
                        if (slice is { } sl && sl.Label is not null)
                        {
                            hasP2 = true;
                            if (sl.Start > s2) { s2 = sl.Start; }
                            if (sl.End < e2) { e2 = sl.End; }
                        }
                        else if (mv2.Count > 0)
                        {
                            var sample = mv2[0]["__date"] is DateTime sd ? sd : to;
                            var (ps, pe) = CharacteristicKey.PeriodBounds(_levels[cur].Name, sample);
                            hasP2 = true;
                            if (ps > s2) { s2 = ps; }
                            if (pe < e2) { e2 = pe; }
                        }
                    }
                    else
                    {
                        bal2 = balGroups.TryGetValue(key, out var balList) ? balList : mv2;
                    }

                    // СТРОКА БЕЗ ДВИЖЕНИЙ ЗАВОДИТСЯ, ТОЛЬКО ЕСЛИ В ЭТОМ ПРОМЕЖУТКЕ ЧТО-ТО БЫЛО.
                    // Набор для остатков не ограничен временем вовсе, и без этой проверки в
                    // каждом месяце стояли бы ВСЕ названия справочника, включая заведённые
                    // годом позже, — с нулями во всех ячейках.
                    //
                    // СНЯТА ГАЛОЧКА «НЕ ПОКАЗЫВАТЬ НУЛЕВЫЕ» — ИМЕННО ЭТОГО И ХОТЯТ (решение
                    // пользователя, 10.09.2026): показывается ВЕСЬ словарь (с 01.10.2026 – значения, использованные субъектом отчёта), в каждом промежутке
                    // и на каждом уровне, с нулями там, где ничего не было. Захочет иначе —
                    // поставит галочку.
                    // НАРАСТАЮЩИЙ ИТОГ: строка без движений в промежутке жива, если оборот был
                    // раньше в отчётном периоде (купили и продали в январе – в марте оборот есть).
                    if (_p.HideZeroRows && mv2.Count == 0 && !ExistedWithin(bal2, s2, e2)
                        && !(CumulativeTurnover && hasP2
                             && bal2.Any(r => InTurnover(r) && r["__date"] is DateTime rd && rd <= e2)))
                    {
                        return;
                    }

                    var path2 = new List<(int Level, string Value)>(pathIn) { (cur, key) };
                    var values2 = new List<string>(values) { key };
                    var cross2 = cross || isMovement;
                    madeHere++;

                    if (cur < last)
                    {
                        Walk(mv2, bal2, cur + 1, path2, values2, hasP2, s2, e2, cross2);
                        return;
                    }

                    nodes.Add(new ReportNode
                    {
                        Raw = string.Join(PartSep, values2),
                        Movements = mv2,
                        Balance = bal2,
                        NodeLevel = last,
                        Indent = indent,
                        Path = path2,
                        HasPeriod = hasP2,
                        PStart = s2,
                        PEnd = e2,
                        CrossOut = cross2
                    });

                    if (expand)
                    {
                        Step(mv2, bal2, last + 1, indent + 1, path2, hasP2, s2, e2, cross2, expand);
                    }
                }

                foreach (var key in keys)
                {
                    AL.Services.ReportBuild.Check();
                    One(key, allowEmpty: false);
                }

                // ГАЛОЧКА «НЕ ПОКАЗЫВАТЬ ПУСТЫЕ» НЕ ОСТАВЛЯЕТ УРОВЕНЬ БЕЗ СТРОК (правило
                // пользователя). Провалившись в грушу, у которой цвет не указан, пользователь
                // попадал на пустой уровень: единственное значение — «(не задано)» — убирала
                // галочка. Показать его лучше, чем показать пустоту: строка есть, и она одна.
                // Только при провале (свёрнутый отчёт): в развёрнутом уровня «без строк» не бывает – там
                // пустая строка, под которой одни н/з, прячется (решение пользователя, 01.10.2026).
                if (madeHere == 0 && _p.HideEmpty && !expand
                    && (mvGroups.ContainsKey(string.Empty) || balGroups.ContainsKey(string.Empty)))
                {
                    One(string.Empty, allowEmpty: true);
                }
            }

            Walk(movements, balance, first, path, new List<string>(), hasPeriod, pStart, pEnd, crossOut);
        }

        var all = FilteredRows(0).ToList();
        Step(all, all, 0, 0, new List<(int Level, string Value)>(),
            false, DateTime.MinValue, DateTime.MaxValue, false, expand: _levels.Count > 0);

        // ГРУППЫ СТОЛБЦОВ, В КОТОРЫХ ХОТЬ ЧТО-ТО ЕСТЬ (решение пользователя, 10.09.2026):
        // ключ ячейки перекрёстного отчёта начинается с метки своей группы («x0_», «x1_», …),
        // и Put помечает ту группу, куда легло ненулевое число. Группа, не помеченная ни одной
        // строкой, при включённой галочке из отчёта убирается — как и нулевая строка.
        var liveGroups = new HashSet<string>(StringComparer.Ordinal);

        static string GroupOf(string key)
        {
            var i = key.IndexOf('_');
            return key.Length > 1 && key[0] == 'x' && i > 0 ? key[..(i + 1)] : string.Empty;
        }

        // СОБРАННЫЕ СТРОКИ ДО ОТБОРА: показывать или прятать решаем, когда собраны все.
        var built = new List<(System.Data.DataRow Row, int Indent, bool NonZero, string Raw,
            string Label, string? BlockLabel, Dictionary<string, string> Cells, IReadOnlyList<string> Path)>();

        foreach (var node in nodes)
        {
            AL.Services.ReportBuild.Check();
            // КРЕСТИК ВМЕСТО ОСТАТКА — у СВОЙСТВ ФАЗЫ: фаза характеризует движение (чем оно
            // было), а не наличие; «остаток по фазе Приход» — бессмыслица, и числа там взять
            // неоткуда. Считаем и ВЫШЕЛЕЖАЩИЕ уровни: раз фаза стои́т выше, остатка нет и у
            // всего, что под ней (движения строки уже отобраны фазой). Обороты в таких строках
            // считаются как обычно — крестик стои́т только у остатков.
            //
            // ТО ЖЕ И ДЛЯ ЗАГОЛОВКА перекрёстного отчёта: свойство-ФАЗЫ, вынесенное в столбцы,
            // делит остаток на части ровно так же неправомерно, как и строки. Промежуток в
            // заголовке крестика НЕ даёт — у него, как и в строках, есть границы (см. ниже).
            //
            // ПРОМЕЖУТКИ В СТРОКАХ — ОСОБЫЙ СЛУЧАЙ, И КРЕСТИКА ТАМ НЕТ. Остаток «за март»
            // действительно бессмыслен, но остаток НА ГРАНИЦЫ марта — вполне: на 1-е и на 31-е.
            // Смежные промежутки стыкуются (конец марта = начало апреля), а их разность и есть
            // оборот. Считается такой остаток не по движениям строки, а по всему набору без
            // отбора по промежутку (BalanceRowsFor) на моменты границ.
            // Признаки узла собраны при обходе (см. Step): уровень-движение в пути даёт крестик,
            // промежутки — границы, по которым считается остаток.
            var phaseRows = !totalsMode
                && (node.CrossOut || (CrossTab && _columnLines.Any(MovementLevel)));

            var hasPeriod = node.HasPeriod;

            List<DataRow>? balRows = null;
            var balFrom = from;
            var balTo = to;

            // Промежуток может стоять и в ЗАГОЛОВКЕ: тогда границы у каждой группы столбцов
            // свои, а набор для остатков нужен тот же — без отбора по промежутку.
            var periodColumn = CrossTab && _columnLines.Any(PeriodLevel);

            // При крестиках (движение) и в режиме «Итоги» остатки не считаются вовсе.
            if (!phaseRows && !totalsMode && (hasPeriod || periodColumn))
            {
                // НАЧАЛО — последнее мгновение ПЕРЕД промежутком: остаток на начало марта это
                // то, что лежало на складе в конце февраля. Так конец одного промежутка сходится
                // с началом следующего, и разность даёт оборот.
                // У самого края оси времени вычитать нечего (имя ветви неизвестно — границы во
                // всю ось): берём край как есть, иначе DateTime кинул бы исключение.
                if (hasPeriod)
                {
                    var (bf, bt) = ClampBounds(node.PStart, node.PEnd);
                    balFrom = bf;
                    balTo = bt;
                }

                balRows = node.Balance;
            }

            var dr = _display.NewRow();
            // ЗНАЧЕНИЯ БЛОКА. Первое — подпись строки (столбец свойства), остальные встают
            // рядом столбцами. Строка блока — это СОЧЕТАНИЕ значений, а не одно значение.
            var nodeParts = node.Raw.Split(PartSep);
            var nodeLabel = ValueLabel(nodeParts[0], LevelChar(BlockStart(node.NodeLevel)));
            // Отступ уровня — неразрывными пробелами (развёрнутый режим); обычный режим — без отступа.
            dr["char"] = node.Indent > 0 ? new string(' ', node.Indent * 4) + nodeLabel : nodeLabel;
            var cells = new Dictionary<string, string>();

            // ЗНАЧЕНИЯ ПРИКЛЕЕННЫХ СВОЙСТВ — ИЗ САМОЙ СТРОКИ, а не с первого попавшегося её
            // движения. Прежде бралось движение [0]: пока зависимое значение было ОДНО на
            // родителя (цена у названия), это сходилось, но у независимого свойства (час, фаза)
            // значений много — строка показывала первое, а прочие сочетания пропадали из отчёта
            // вовсе. Теперь блок группируется по каждому своему уровню, и здесь просто
            // раскладываются значения строки.
            var attachedStart = BlockStart(node.NodeLevel);
            for (var j = 1; j < nodeParts.Length; j++)
            {
                AL.Services.ReportBuild.Check();
                var attachedColumn = AttachedKey(attachedStart, j - 1);
                if (!_display.Columns.Contains(attachedColumn))
                {
                    continue;
                }

                var attachedValue = ValueLabel(nodeParts[j], LevelChar(attachedStart + j));
                dr[attachedColumn] = attachedValue;
                cells[attachedColumn] = attachedValue;
            }

            // «Не показывать строки с нулевыми числовыми значениями»: строку с ВСЕМИ нулевыми
            // показываемыми значениями (остатки/обороты) отбросим ниже. Флаг ставит Put.
            var anyNonZero = false;

            // Измерители набора движений с ПРЕФИКСОМ ключей столбцов. Обычный отчёт — префикс пуст
            // (ключи open_/turn_/close_). Перекрёстный — по каждой комбинации столбцовых свойств со
            // своим префиксом «x{номер}_» (тот же префикс задаёт столбцы BuildColumns).
            // bal — набор и границы для ОСТАТКОВ (у строк в промежутке они свои, см. выше);
            // null — считать остатки по тем же движениям и границам отчёта, как обычно.
            // cum/cumEnd — набор и конец для оборотов НАРАСТАЮЩИМ ИТОГОМ; null — обычные обороты.
            void Fill(string prefix, List<DataRow> mv, List<DataRow>? bal, DateTime? bFrom, DateTime bTo,
                List<DataRow>? cum = null, DateTime? cumEnd = null)
            {
            var balSet = bal ?? mv;
            var totals = totalsMode;
            foreach (var f in fields)
            {
                AL.Services.ReportBuild.Check();

                // ИЗНОС (решение пользователя, 01.10.2026) – не сумма, а среднее на МОМЕНТ ОСТАТКА
                // (начало либо конец, у промежутков – их границы). Обороты, «Итоги», строки-движения
                // и строки без объектов под необязательством – крестик (см. WearRule).
                if (f.Key == "wear")
                {
                    void PutWear(string key, DateTime? at)
                    {
                        if (totals || phaseRows || at is not DateTime m || WearAt(balSet, m) is not { } w)
                        {
                            CrossWear(key);
                            return;
                        }

                        if (w.Percent != 0m)
                        {
                            anyNonZero = true;
                            liveGroups.Add(GroupOf(key));
                        }

                        var t = _p.HideZeroValues && w.Percent == 0m
                            ? string.Empty
                            : (w.Approx ? "~ " : string.Empty) + Format(f.Key, w.Percent);
                        dr[key] = t;
                        dr[key + SortSuffix] = w.Percent;
                        cells[key] = t;
                    }

                    void CrossWear(string key)
                    {
                        dr[key] = "×";
                        dr[key + SortSuffix] = 0m;
                        cells[key] = "×";
                    }

                    if (_p.UseOpening)
                    {
                        PutWear($"{prefix}open_{f.Key}", bFrom);
                    }

                    // ОБОРОТ ИЗНОСА – ПРИРОСТ ПРОЦЕНТА за промежуток (решение пользователя, 11.10.2026; прежде крестик): износ на
                    // конец минус износ на начало (нарастающим итогом – с начала отчётного периода). Не было объектов под
                    // необязательством на начало – там ноль: зарезервированный внутри промежутка отдаёт ему весь износ (как и
                    // амортизация). Раздельные обороты: рост – в приходе, убыль (группа сменила состав) – в расходе.
                    (decimal Diff, bool Approx)? WearTurn()
                    {
                        var (set, s, e) = cum is not null
                            ? (cum, from, cumEnd is DateTime ce && ce < to ? ce : to)
                            : (balSet, bFrom ?? from, bTo);
                        if (totals || phaseRows || WearAt(set, e) is not { } end)
                        {
                            return null;
                        }

                        var start = s is DateTime sd ? WearAt(set, sd) : null;   // начала нет (отчёт «с самого начала») – ноль
                        return (end.Percent - (start?.Percent ?? 0m), end.Approx || start?.Approx == true);
                    }

                    void PutWearValue(string key, decimal value, bool approx)
                    {
                        if (value != 0m)
                        {
                            anyNonZero = true;
                            liveGroups.Add(GroupOf(key));
                        }

                        var t = _p.HideZeroValues && value == 0m
                            ? string.Empty
                            : (approx ? "~ " : string.Empty) + Format(f.Key, value);
                        dr[key] = t;
                        dr[key + SortSuffix] = value;
                        cells[key] = t;
                    }

                    if (_p.UseTurnover)
                    {
                        var turn = WearTurn();
                        if (_p.TurnoverNet)
                        {
                            if (turn is { } d)
                            {
                                PutWearValue($"{prefix}turn_{f.Key}", d.Diff, d.Approx);
                            }
                            else
                            {
                                CrossWear($"{prefix}turn_{f.Key}");
                            }
                        }
                        else
                        {
                            if (_p.ShowIncome)
                            {
                                if (turn is { } d)
                                {
                                    PutWearValue($"{prefix}turnin_{f.Key}", Math.Max(d.Diff, 0m), d.Approx);
                                }
                                else
                                {
                                    CrossWear($"{prefix}turnin_{f.Key}");
                                }
                            }

                            if (_p.ShowExpense)
                            {
                                if (turn is { } d)
                                {
                                    PutWearValue($"{prefix}turnout_{f.Key}", Math.Max(-d.Diff, 0m), d.Approx);
                                }
                                else
                                {
                                    CrossWear($"{prefix}turnout_{f.Key}");
                                }
                            }
                        }
                    }

                    if (_p.UseClosing)
                    {
                        PutWear($"{prefix}close_{f.Key}", bTo);
                    }

                    continue;
                }

                // «ЧИСЛО ОДНОИМЕННЫХ ОБЪЕКТОВ (КУЧ)» (решение пользователя, 12.10.2026): одно название – один объект, независимо от
                // прочего (куч, количества, плана, резерва, знака). Остаток – число различных названий в наличии на момент (у итога
                // группы – по всей группе, не сумма строк); оборот – прирост: число на конец минус число на начало (нарастающим
                // итогом – с начала периода), раздельные обороты – рост в приходе, убыль в расходе. Число названий не
                // складывается, поэтому «Итоги» и строки-движения – крестик.
                if (f.Key == NameCountKey)
                {
                    void CrossNames(string key)
                    {
                        dr[key] = "×";
                        dr[key + SortSuffix] = 0m;
                        cells[key] = "×";
                    }

                    decimal NamesAt(List<DataRow> set, DateTime at)
                    {
                        var names = new HashSet<int>();
                        foreach (var r in set)
                        {
                            AL.Services.ReportBuild.Check();
                            if (r["__kind"] is int nk && nk != 0)
                            {
                                continue;   // расходная строка – то же движение, что приходная
                            }

                            var d = r["__date"] is DateTime dt ? dt : DateTime.MinValue;
                            var dep = r["__departure"] is DateTime dv ? (DateTime?)dv : null;
                            if (d <= at && (dep is null || dep > at) && r[AL.Data.ReportMeasure.NameRef] is int nr)
                            {
                                names.Add(nr);
                            }
                        }

                        return names.Count;
                    }

                    void PutNames(string key, decimal value)
                    {
                        if (value != 0m)
                        {
                            anyNonZero = true;
                            liveGroups.Add(GroupOf(key));
                        }

                        var t = _p.HideZeroValues && value == 0m ? string.Empty : Format(f.Key, value);
                        dr[key] = t;
                        dr[key + SortSuffix] = value;
                        cells[key] = t;
                    }

                    if (_p.UseOpening)
                    {
                        if (totals || phaseRows)
                        {
                            CrossNames($"{prefix}open_{f.Key}");
                        }
                        else
                        {
                            PutNames($"{prefix}open_{f.Key}", bFrom is DateTime of ? NamesAt(balSet, of) : 0m);
                        }
                    }

                    if (_p.UseTurnover)
                    {
                        decimal? turn = null;
                        if (!totals && !phaseRows)
                        {
                            var (set, s, e) = cum is not null
                                ? (cum, from, cumEnd is DateTime ce && ce < to ? ce : to)
                                : (balSet, bFrom ?? from, bTo);
                            turn = NamesAt(set, e) - (s is DateTime sd ? NamesAt(set, sd) : 0m);   // начала нет – ноль
                        }

                        void PutTurn(string key, Func<decimal, decimal> part)
                        {
                            if (turn is { } v)
                            {
                                PutNames(key, part(v));
                            }
                            else
                            {
                                CrossNames(key);
                            }
                        }

                        if (_p.TurnoverNet)
                        {
                            PutTurn($"{prefix}turn_{f.Key}", v => v);
                        }
                        else
                        {
                            if (_p.ShowIncome)
                            {
                                PutTurn($"{prefix}turnin_{f.Key}", v => Math.Max(v, 0m));
                            }

                            if (_p.ShowExpense)
                            {
                                PutTurn($"{prefix}turnout_{f.Key}", v => Math.Max(-v, 0m));
                            }
                        }
                    }

                    if (_p.UseClosing)
                    {
                        if (totals || phaseRows)
                        {
                            CrossNames($"{prefix}close_{f.Key}");
                        }
                        else
                        {
                            PutNames($"{prefix}close_{f.Key}", NamesAt(balSet, bTo));
                        }
                    }

                    continue;
                }

                // «ПРИБЫЛЬ/УБЫТОК» (решение пользователя, 11.10.2026) – прирост Труда: Труд на конец промежутка минус Труд на его
                // начало (нарастающим итогом – с начала отчётного периода), по наличию объектов, как остатки. Только обороты; в
                // остатках, «Итогах» и строках-движениях – крестик. Раздельные обороты: прибыль – в приходе, убыль – в расходе.
                if (f.Key == "profit")
                {
                    void CrossProfit(string key)
                    {
                        dr[key] = "×";
                        dr[key + SortSuffix] = 0m;
                        cells[key] = "×";
                    }

                    decimal LaborAt(List<DataRow> set, DateTime at)
                    {
                        var sum = 0m;
                        foreach (var r in set)
                        {
                            AL.Services.ReportBuild.Check();
                            if (r["__kind"] is int lk && lk != 0)
                            {
                                continue;   // расходная строка – то же движение, что приходная
                            }

                            var d = r["__date"] is DateTime dt ? dt : DateTime.MinValue;
                            var dep = r["__departure"] is DateTime dv ? (DateTime?)dv : null;
                            if (d <= at && (dep is null || dep > at))
                            {
                                sum += FieldValue(r, f.Key);
                            }
                        }

                        return sum;
                    }

                    decimal? ProfitTurn()
                    {
                        var (set, s, e) = cum is not null
                            ? (cum, from, cumEnd is DateTime ce && ce < to ? ce : to)
                            : (balSet, bFrom ?? from, bTo);
                        if (totals || phaseRows)
                        {
                            return null;
                        }

                        return LaborAt(set, e) - (s is DateTime sd ? LaborAt(set, sd) : 0m);   // начала нет – ноль
                    }

                    void PutProfit(string key, decimal value)
                    {
                        if (value != 0m)
                        {
                            anyNonZero = true;
                            liveGroups.Add(GroupOf(key));
                        }

                        var t = _p.HideZeroValues && value == 0m ? string.Empty : Format(f.Key, value);
                        dr[key] = t;
                        dr[key + SortSuffix] = value;
                        cells[key] = t;
                    }

                    if (_p.UseOpening)
                    {
                        CrossProfit($"{prefix}open_{f.Key}");
                    }

                    if (_p.UseTurnover)
                    {
                        var turn = ProfitTurn();
                        if (_p.TurnoverNet)
                        {
                            if (turn is { } v)
                            {
                                PutProfit($"{prefix}turn_{f.Key}", v);
                            }
                            else
                            {
                                CrossProfit($"{prefix}turn_{f.Key}");
                            }
                        }
                        else
                        {
                            if (_p.ShowIncome)
                            {
                                if (turn is { } v)
                                {
                                    PutProfit($"{prefix}turnin_{f.Key}", Math.Max(v, 0m));
                                }
                                else
                                {
                                    CrossProfit($"{prefix}turnin_{f.Key}");
                                }
                            }

                            if (_p.ShowExpense)
                            {
                                if (turn is { } v)
                                {
                                    PutProfit($"{prefix}turnout_{f.Key}", Math.Max(-v, 0m));
                                }
                                else
                                {
                                    CrossProfit($"{prefix}turnout_{f.Key}");
                                }
                            }
                        }
                    }

                    if (_p.UseClosing)
                    {
                        CrossProfit($"{prefix}close_{f.Key}");
                    }

                    continue;
                }

                decimal openBal = 0, closeBal = 0, perIn = 0, perOut = 0;

                // ЦЕНА НЕИЗВЕСТНА хотя бы у одного движения, попавшего в ячейку. Копится
                // отдельно по каждой ячейке (остаток на начало, обороты, остаток на конец):
                // движение могло войти в одну и не войти в другую, и помечать вопросом весь
                // столбец было бы враньём. Касается ТОЛЬКО «Стоимости» — у количества, массы
                // и номинала неизвестности не бывает, это записанные числа.
                bool openUnk = false, closeUnk = false, inUnk = false, outUnk = false;

                // ОСТАТКИ — по НАЛИЧИЮ объектов (приход-строка = сам объект): объект есть на
                // момент b, если создан не позже b и не выбыл к b. Операции и фазы здесь ни при
                // чём — просто наличие. Служебно созданные объекты тоже реальны и учитываются.
                // Набор и границы приходят снаружи: у строки внутри промежутка это ВЕСЬ её набор
                // (включая объекты, купленные до промежутка) на границы этого промежутка.
                foreach (var r in balSet)
                {
                    AL.Services.ReportBuild.Check();
                    if (r["__kind"] is int bk && bk != 0)
                    {
                        continue;   // расходная строка — то же движение, что и приходная: не задваиваем
                    }

                    var d = r["__date"] is DateTime dt ? dt : DateTime.MinValue;
                    var dep = r["__departure"] is DateTime dv ? (DateTime?)dv : null;
                    var val = FieldValue(r, f.Key);
                    var unk = UnknownOf(r, f.Key);

                    bool ExistsAt(DateTime b) => d <= b && (dep is null || dep > b);
                    if (bFrom.HasValue && ExistsAt(bFrom.Value)) { openBal += Worn(val, r, f.Key, bFrom.Value); openUnk |= unk; }
                    if (ExistsAt(bTo)) { closeBal += Worn(val, r, f.Key, bTo); closeUnk |= unk; }
                }

                // ОБОРОТЫ — по движениям САМОЙ строки и по границам ОТЧЁТА. Границы промежутка
                // здесь не нужны: в группе промежутка других движений и нет, а обрезку по краям
                // отчёта делают те же условия, что и всегда.
                foreach (var r in mv)
                {
                    AL.Services.ReportBuild.Check();
                    var d = r["__date"] is DateTime dt ? dt : DateTime.MinValue;
                    var kind = r["__kind"] is int k ? k : 0;          // 0 — приход (создание), 1 — расход
                    var isUser = r["__user"] is not int u || u == 1;  // служебные в обороты не идут
                    if (!isUser || d > to || (from.HasValue && d <= from.Value))
                    {
                        continue;
                    }

                    var val = Worn(FieldValue(r, f.Key), r, f.Key, d);
                    var unk = UnknownOf(r, f.Key);
                    if (kind == 0)
                    {
                        perIn += val;
                        inUnk |= unk;
                    }
                    else
                    {
                        perOut += val;
                        outUnk |= unk;
                    }
                }

                // ОБОРОТЫ НАРАСТАЮЩИМ ИТОГОМ (решение пользователя, 21.09.2026): с начала
                // отчётного периода по конец промежутка ячейки — по набору строки БЕЗ отбора по
                // промежутку (cum). Меняют только столбцы оборотов: итог на конец в режиме
                // «Итоги» по-прежнему считается по оборотам самого промежутка (perIn/perOut).
                decimal turnIn = perIn, turnOut = perOut;
                bool turnInUnk = inUnk, turnOutUnk = outUnk;
                if (cum is not null)
                {
                    turnIn = turnOut = 0m;
                    turnInUnk = turnOutUnk = false;
                    var upTo = cumEnd is DateTime ce && ce < to ? ce : to;
                    foreach (var r in cum)
                    {
                        AL.Services.ReportBuild.Check();
                        var d = r["__date"] is DateTime dt ? dt : DateTime.MinValue;
                        var kind = r["__kind"] is int k ? k : 0;
                        var isUser = r["__user"] is not int u || u == 1;
                        if (!isUser || d > upTo || (from.HasValue && d <= from.Value))
                        {
                            continue;
                        }

                        var val = Worn(FieldValue(r, f.Key), r, f.Key, d);
                        var unk = UnknownOf(r, f.Key);
                        if (kind == 0)
                        {
                            turnIn += val;
                            turnInUnk |= unk;
                        }
                        else
                        {
                            turnOut += val;
                            turnOutUnk |= unk;
                        }
                    }
                }

                // ЗАПИСЬ ЯЧЕЙКИ. Неизвестная цена показывается ЗНАКОМ «?» — и именно в ячейке,
                // а не в заголовке столбца: цены не бывает у отдельных объектов, а не у отчёта
                // целиком. Ноль и «?» — разные утверждения: ноль значит «не стоит ничего»,
                // «?» — «неизвестно, сколько стоит».
                //
                // В АРИФМЕТИКЕ «?» — НОЛЬ (иного числа взять неоткуда), поэтому в ячейке,
                // куда вошли и известные величины, и неизвестные, стои́т сумма известных СО
                // ЗНАКОМ ВОПРОСА: «1 000,00 ?» — «не меньше тысячи, и сколько-то сверх того
                // мы посчитать не смогли». Показывать там голый «?» значило бы потерять
                // честно посчитанную тысячу, а голое число — умолчать о неизвестном остатке.
                //
                // Ключ сортировки — всегда ЧИСЛО (сумма известных): сортировка по столбцу
                // должна работать и в таких строках.
                //
                // «?» СЧИТАЕТСЯ НЕНУЛЕВЫМ ЗНАЧЕНИЕМ: иначе настройка «не показывать строки
                // с нулевыми значениями» выбросила бы из отчёта ровно те строки, о которых
                // и надо сказать, что их не удалось оценить. Признак ставится только там, где
                // цена была НУЖНА (движение с ненулевым измерителем), — пустые строки от него
                // не оживают. Плата за это: когда неизвестна цена самой валюты отчёта, вопросы
                // стоя́т во всех пересчитываемых ячейках, и прятать становится нечего — отчёт
                // выходит полным. Это честно: скрывать строки, о которых мы не знаем, нулевые
                // они или нет, значило бы выдать незнание за ноль.
                void Put(string key, decimal v, bool unknown = false)
                {
                    if (v != 0m || unknown)
                    {
                        anyNonZero = true;

                        // И СТОЛБЕЦ ОЖИВИЛИ: ключ ячейки начинается с метки своей группы
                        // столбцов («x0_», «x1_», …). Группа, которую ни одна строка не
                        // оживила, при включённой галочке убирается (см. ниже, пустые столбцы).
                        liveGroups.Add(GroupOf(key));
                    }

                    var t = unknown
                        ? (v == 0m ? Unknown : Format(f.Key, v) + " " + Unknown)
                        // НОЛЬ — ПУСТОТОЙ, если так просили (см. HideZeroValues).
                        : _p.HideZeroValues && v == 0m ? string.Empty : Format(f.Key, v);
                    dr[key] = t;
                    dr[key + SortSuffix] = v; // сырое число — для сортировки по этому столбцу
                    cells[key] = t;
                }

                // Крестик вместо остатка (строки-фазы): не число и не «оживляет» строку —
                // anyNonZero не трогаем, для сортировки ставим ноль.
                void PutCross(string key)
                {
                    dr[key] = "×";
                    dr[key + SortSuffix] = 0m;
                    cells[key] = "×";
                }

                // Пустая ячейка (итоги на начало периода): не ноль и не крестик — сведений нет.
                void PutEmpty(string key)
                {
                    dr[key] = string.Empty;
                    dr[key + SortSuffix] = 0m;
                    cells[key] = string.Empty;
                }

                if (_p.UseOpening)
                {
                    if (totals)
                    {
                        // ИТОГИ НА НАЧАЛО — ПУСТО. Уровни описывают движения, а до периода их
                        // не было: складывать нечего, и ноль тут был бы утверждением, а не
                        // отсутствием сведений.
                        PutEmpty($"{prefix}open_{f.Key}");
                    }
                    else if (phaseRows)
                    {
                        PutCross($"{prefix}open_{f.Key}");
                    }
                    else
                    {
                        Put($"{prefix}open_{f.Key}", openBal, openUnk);
                    }
                }

                if (_p.UseTurnover)
                {
                    if (_p.TurnoverNet)
                    {
                        Put($"{prefix}turn_{f.Key}", turnIn - turnOut, turnInUnk || turnOutUnk);
                    }
                    else
                    {
                        if (_p.ShowIncome)
                        {
                            Put($"{prefix}turnin_{f.Key}", turnIn, turnInUnk);
                        }

                        if (_p.ShowExpense)
                        {
                            Put($"{prefix}turnout_{f.Key}", turnOut, turnOutUnk);
                        }
                    }
                }

                if (_p.UseClosing)
                {
                    if (totals)
                    {
                        // ИТОГ НА КОНЕЦ — СУММА ОБОРОТОВ: приход за вычетом расхода. Это и есть
                        // «остаток», спроецированный на конец периода, когда считать его по
                        // наличию объектов нельзя.
                        Put($"{prefix}close_{f.Key}", perIn - perOut, inUnk || outUnk);
                    }
                    else if (phaseRows)
                    {
                        PutCross($"{prefix}close_{f.Key}");
                    }
                    else
                    {
                        Put($"{prefix}close_{f.Key}", closeBal, closeUnk);
                    }
                }
            }
            }

            // Заполнить ячейки: обычный отчёт — один проход по всем движениям узла; перекрёстный —
            // по каждой комбинации столбцовых свойств отдельно (с её префиксом ключей).
            // НАРАСТАЮЩИЙ ИТОГ — только где есть промежутки (в строке или в заголовке): без них
            // отчёт и так один период, и оборот с его начала – обычный оборот.
            var cumulative = CumulativeTurnover && (hasPeriod || periodColumn);

            if (!CrossTab)
            {
                Fill(string.Empty, node.Movements, balRows, balFrom, balTo,
                    cumulative ? node.Balance : null, node.PEnd);
            }
            else
            {
                var byCombo = new Dictionary<string, List<DataRow>>();
                foreach (var r in node.Movements)
                {
                    AL.Services.ReportBuild.Check();
                    var ck = ComboKey(r);
                    if (!byCombo.TryGetValue(ck, out var lst))
                    {
                        lst = new List<DataRow>();
                        byCombo[ck] = lst;
                    }

                    lst.Add(r);
                }

                // НАБОР ДЛЯ ОСТАТКОВ ДЕЛИТСЯ ПО СТОЛБЦАМ — но БЕЗ промежутков: иначе в каждой
                // группе столбцов стоял бы один и тот же остаток по всей строке, а с
                // промежутком вышло бы наоборот — остаток марта считался бы по одним мартовским
                // объектам. Промежуток в заголовке задаёт не набор, а МОМЕНТ (границы ниже).
                // Для нарастающего итога — тот же набор без промежутков, но всегда: остатки его
                // заводят не во всех строках (у строк-движений и в «Итогах» остатка нет).
                Dictionary<string, List<DataRow>>? cumByCombo = null;
                if (cumulative)
                {
                    cumByCombo = new Dictionary<string, List<DataRow>>();
                    foreach (var r in node.Balance)
                    {
                        AL.Services.ReportBuild.Check();
                        var bk = ComboKeyNoPeriod(r);
                        if (!cumByCombo.TryGetValue(bk, out var clist))
                        {
                            clist = new List<DataRow>();
                            cumByCombo[bk] = clist;
                        }

                        clist.Add(r);
                    }
                }

                Dictionary<string, List<DataRow>>? balByCombo = null;
                if (balRows is not null)
                {
                    balByCombo = new Dictionary<string, List<DataRow>>();
                    foreach (var r in balRows)
                    {
                        AL.Services.ReportBuild.Check();
                        var bk = ComboKeyNoPeriod(r);
                        if (!balByCombo.TryGetValue(bk, out var blst))
                        {
                            blst = new List<DataRow>();
                            balByCombo[bk] = blst;
                        }

                        blst.Add(r);
                    }
                }

                for (var ci = 0; ci < _combos.Count; ci++)
                {
                    AL.Services.ReportBuild.Check();
                    var ck = string.Join("", _combos[ci]);

                    var cumEnd = node.PEnd;   // конец промежутка ячейки: строки ∩ заголовка

                    // ГРАНИЦЫ ЭТОЙ ГРУППЫ СТОЛБЦОВ: к промежуткам строки добавляем промежутки
                    // заголовка — снова пересечением. Дата-образец взята при сборке столбцов:
                    // в этой ячейке движений может не быть вовсе, а остаток на границы всё
                    // равно надо посчитать.
                    var cFrom = balFrom;
                    var cTo = balTo;
                    if (periodColumn && ci < _comboSamples.Count && _comboSamples[ci] is DateTime cs)
                    {
                        var cStart = node.PStart;
                        var cEnd = node.PEnd;
                        for (var k = 0; k < _columnLines.Count; k++)
                        {
                            AL.Services.ReportBuild.Check();
                            if (!PeriodLevel(_columnLines[k]))
                            {
                                continue;
                            }

                            var (s1, e1) = CharacteristicKey.PeriodBounds(_columnLines[k].Name, cs);
                            if (s1 > cStart) { cStart = s1; }
                            if (e1 < cEnd) { cEnd = e1; }
                        }

                        if (cStart > cEnd)
                        {
                            // ПРОМЕЖУТКИ СТРОКИ И ЗАГОЛОВКА НЕ ПЕРЕСЕКАЮТСЯ (квартал в строке
                            // против месяца из другого квартала): такой ячейки во времени не
                            // существует вовсе. Ни оборотов, ни остатка в ней нет — иначе
                            // «остаток на начало» встал бы ПОЗЖЕ «остатка на конец», то есть
                            // два числа с разных концов оси времени в одной строке.
                            Fill($"x{ci}_", new List<DataRow>(), new List<DataRow>(), null, balTo);
                            continue;
                        }

                        (cFrom, cTo) = ClampBounds(cStart, cEnd);
                        cumEnd = cEnd;
                    }

                    Fill($"x{ci}_",
                        byCombo.TryGetValue(ck, out var lst2) ? lst2 : new List<DataRow>(),
                        balByCombo is null
                            ? null
                            : balByCombo.TryGetValue(ComboKeyNoPeriod(_combos[ci]), out var blst2)
                                ? blst2
                                : new List<DataRow>(),
                        cFrom, cTo,
                        cumByCombo is null
                            ? null
                            : cumByCombo.TryGetValue(ComboKeyNoPeriod(_combos[ci]), out var clst)
                                ? clst
                                : new List<DataRow>(),
                        cumEnd);
                }
            }

            // Все числовые значения строки нулевые — по настройке её не показываем.
            // СТРОКА ИЗ ОДНИХ КРЕСТИКОВ ПРОПАДАТЬ НЕ ДОЛЖНА. Крестик не число и «оживить»
            // строку не может (см. PutCross), поэтому у строки-движения без оборотов нулевым
            // выходит всё — и настройка «скрыть нулевые» вымела бы отчёт подчистую, не сказав
            // ни слова. Прячем только те строки, где было ЧТО прятать: где числа вообще есть.
            //
            // РЕШЕНИЕ ОТЛОЖЕНО ДО КОНЦА СБОРКИ: в развёрнутом режиме родитель может выйти нулевым
            // при ненулевых детях (приход и расход сошлись), и, спрятав его, мы оставили бы детей
            // без родителя — с отступом, который ведёт в никуда. Родителя не прячем (см. ниже).
            // Строка, где показывать нечего ПО УСТРОЙСТВУ отчёта (одни крестики или одни пустые
            // итоги на начало), не должна исчезать от настройки «скрыть нулевые»: прятать в ней
            // нечего — там и чисел-то нет.
            var allCrosses = (phaseRows || totalsMode) && !_p.UseTurnover
                && !(totalsMode && _p.UseClosing);
            built.Add((dr, node.Indent, anyNonZero || allCrosses, node.Raw,
                dr["char"]?.ToString() ?? nodeLabel,
                nodeParts.Length > 1 ? NullIfEmpty(JoinLabels(nodeParts, " | ")) : null,
                cells, node.Path.OrderBy(p => p.Level).Select(p => p.Value).ToList()));
        }

        // ПУСТЫЕ СТОЛБЦЫ УБИРАЮТСЯ ТОЙ ЖЕ ГАЛОЧКОЙ (решение пользователя, 10.09.2026): «не
        // показывать строки И СТОЛБЦЫ с нулевыми значениями». Группа столбцов, в которой ни у
        // одной строки нет числа, из отчёта уходит — для этого отчёт пересобирается ОДИН раз,
        // уже без неё (числа строк от этого не меняются, и третьего захода не бывает).
        if (_p.HideZeroRows && CrossTab && !_droppingEmptyColumns && _combos.Count > 0)
        {
            var dead = Enumerable.Range(0, _combos.Count)
                .Where(ci => !liveGroups.Contains($"x{ci}_"))
                .Select(ci => string.Join(string.Empty, _combos[ci]))
                .ToList();

            // Если пусты все группы, повторная сборка не нужна: отдельные числовые столбцы
            // будут убраны после отбора строк, а подписи строк сохранятся.
            if (dead.Count > 0 && dead.Count < _combos.Count)
            {
                _emptyCombos.UnionWith(dead);
                _droppingEmptyColumns = true;
                try
                {
                    Rebuild();
                }
                finally
                {
                    _droppingEmptyColumns = false;
                }

                return;
            }
        }

        // ПУСТЫХ СТРОК СЛИШКОМ МНОГО — ВКЛЮЧАЕМ РЕЖИМ САМИ (решение пользователя, 10.09.2026).
        // Со снятой галочкой строки заводятся по словарям, и на большом справочнике их выходит
        // столько, что читать нечего. Считаем именно ПУСТЫЕ: отчёт с тысячей осмысленных строк
        // — дело пользователя, а тысяча нулевых — уже не отчёт.
        if (!_p.HideZeroRows && built.Count(b => !b.NonZero) > ZeroRowLimit && ForceHideZeros())
        {
            return;
        }

        // ЧТО ПОКАЗАТЬ ИЗ СОБРАННОГО. Без «скрыть нулевые» — всё; с нею — строки, где числа есть,
        // И ИХ РОДИТЕЛЕЙ (строки идут деревом: родитель, следом дети с бо́льшим отступом).
        var visible = new bool[built.Count];
        for (var i = 0; i < built.Count; i++)
        {
            AL.Services.ReportBuild.Check();
            visible[i] = !_p.HideZeroRows || built[i].NonZero;
        }

        if (_p.HideZeroRows)
        {
            for (var i = built.Count - 1; i >= 0; i--)
            {
                AL.Services.ReportBuild.Check();
                if (!visible[i])
                {
                    continue;
                }

                // Предки видимой строки — ближайшие строки выше с меньшим отступом.
                var depth = built[i].Indent;
                for (var j = i - 1; j >= 0 && depth > 0; j--)
                {
                    AL.Services.ReportBuild.Check();
                    if (built[j].Indent < depth)
                    {
                        visible[j] = true;
                        depth = built[j].Indent;
                    }
                }
            }
        }

        for (var i = 0; i < built.Count; i++)
        {
            AL.Services.ReportBuild.Check();
            if (!visible[i])
            {
                continue;
            }

            var b = built[i];
            var rowIndex = _allRows.Count; // = позиция в _display.Rows/_rowIndent = __id строки
            b.Row["__id"] = rowIndex;
            _display.Rows.Add(b.Row);

            // Метка ReportRow = что в столбце «char» (с отступом): по ней ApplyFilter сопоставляет
            // строку вида со строкой навигации.
            _allRows.Add(new ReportRow(rowIndex, b.Raw, b.Label, b.Cells, b.BlockLabel, b.Path));
            _rowIndent.Add(b.Indent); // параллельно _display.Rows/_allRows — для подсветки родства
        }

        HideZeroColumns();
        ApplyTree();
        FinishRebuild();
    }

    /// <summary>Скрыть отдельные нулевые столбцы, в том числе внутри непустой группы перекрёстного отчёта.</summary>
    private void HideZeroColumns()
    {
        if (!_p.HideZeroRows)
        {
            return;
        }

        // Числовой двойник отличает измеритель от подписи и приклеенного свойства.
        // DBNull и пустота равнозначны нулю; неизвестное «?» и неприменимое «×» сохраняем.
        var empty = Columns.Where(c => _display.Columns.Contains(c.Key + SortSuffix)
            && !_display.Rows.Cast<DataRow>().Any(r =>
                r[c.Key + SortSuffix] is decimal value && value != 0m
                || Cell(r, c.Key).Contains(Unknown, StringComparison.Ordinal)
                || Cell(r, c.Key) == "×")).ToList();
        foreach (var column in empty)
        {
            AL.Services.ReportBuild.Check();
            Columns.Remove(column);
            _display.Columns.Remove(column.Key);
            _display.Columns.Remove(column.Key + SortSuffix);
        }

        if (empty.Count > 0)
        {
            ColumnsVersion++;
        }
    }

    /// <summary>
    /// ОБЩИЙ ХВОСТ ПЕРЕСБОРКИ: путь, извещения привязкам и отбор – и обычному исходу, и отказу по числу столбцов.
    /// </summary>
    private void FinishRebuild()
    {
        RebuildPath();
        OnPropertyChanged(nameof(View));
        OnPropertyChanged(nameof(PositionText));
        OnPropertyChanged(nameof(CanMovePrev));
        OnPropertyChanged(nameof(CanMoveNext));
        ApplyFilter();
        ReloadChart();
    }

    private static string Cell(DataRow r, string col)
        => r.Table.Columns.Contains(col) && r[col] is not (null or DBNull) ? r[col].ToString() ?? string.Empty : string.Empty;

    /// <summary>
    /// Подпись значения. ПЕРЕВОДЫ СТРОК ЗАМЕНЯЮТСЯ ПРОБЕЛОМ: значение приходит из поля, где
    /// может стоять и многострочный текст, а в шапке перевод строки означает НОВУЮ СТРОКУ
    /// ШАПКИ — у одного столбца их стало бы больше, чем у соседей, и шапка поехала бы.
    /// </summary>

    /// <summary>
    /// СКЛЕИТЬ ЗНАЧЕНИЯ В ОДНУ ПОДПИСЬ, ПРОПУСКАЯ ПУСТЫЕ. Разделитель принадлежит не месту, а
    /// значению: нет значения — нет и разделителя. Иначе пустое значение оставляло одну голую
    /// палку: «Абрикос |  |» (замечено пользователем в перевёрнутой форме отчёта).
    ///
    /// ⚠️ ПОСТРО́ЧНУЮ склейку шапки перекрёстного отчёта это не касается: там строка на
    /// приклеенное свойство, и пустая строка стои́т ЗА МЕСТО — выброси её, и значения разъедутся
    /// со своими подписями.
    /// </summary>
    private string JoinLabels(IEnumerable<string> values, string separator)
        => string.Join(separator, values.Select(ValueLabel).Where(s => s.Length > 0));

    /// <summary>
    /// Пустая склейка — это ОТСУТСТВИЕ подписи, а не подпись из пустоты: у строки, где все
    /// значения пусты, своей подписи блока нет, и показывать её надо так же, как у строки с
    /// одним значением, — обычной меткой.
    /// </summary>
    private static string? NullIfEmpty(string s) => s.Length == 0 ? null : s;

    private string ValueLabel(string v) => string.IsNullOrEmpty(v)
        // КОРОТКОЕ «(н/з)» ВМЕСТО «(не задано)» (решение пользователя): подпись стои́т в каждой
        // строке развёрнутого отчёта и в шапке перекрёстного, и длинное слово отнимало место
        // у чисел.
        ? AL.Services.Lang.T("[Пусто]")
        : v.Replace('\n', ' ').Replace('\r', ' ');

    /// <summary>
    /// Подпись значения СВОЙСТВА <paramref name="ch"/>. КОЭФФИЦИЕНТЫ ПЕРЕВОДА — ДВА ЗНАКА, округлённо
    /// (решение пользователя, 13.09.2026): в базе они хранятся как есть, и вычисленный вес штуки
    /// показывался хвостом «0,6499999999999999». Округляется только ПОДПИСЬ: группируются и
    /// отбираются строки по-прежнему по точному значению.
    /// </summary>
    private string ValueLabel(string v, CharacteristicKey? ch)
        => ch is not null && AL.Data.PriceCatalog.IsFactor(ch.Name)
           && double.TryParse(v, NumberStyles.Float, CultureInfo.CurrentCulture, out var factor)
            ? factor.ToString("0.00", CultureInfo.CurrentCulture)
            : ValueLabel(v);

    /// <summary>Свойство уровня <paramref name="index"/> (null — за пределами иерархии).</summary>
    private CharacteristicKey? LevelChar(int index)
        => index >= 0 && index < _levels.Count ? _levels[index] : null;

    /// <summary>
    /// Число движения по выбранному полю. РАБОЧЕЕ ВРЕМЯ — ЛИБО ВРЕМЯ, ЛИБО ДЕНЬГИ: в
    /// стоимостном измерителе оно умножается на цену единицы труда из «Параметров системы»
    /// (решение пользователя: «просто умножать на цену»). Цена не задана — умножать не на
    /// что, и остаётся само время: молча показывать нули значило бы соврать, будто труда нет.
    ///
    /// ПЕРЕСЧЁТ ЗДЕСЬ, А НЕ В ЯЧЕЙКЕ: через это место проходят и остатки, и обороты, и ключ
    /// сортировки — иначе столбец сортировался бы по одному числу, а показывал другое.
    /// </summary>
    private decimal FieldValue(DataRow r, string field)
    {
        if (AL.Data.ReportMeasure.UserIndex(field) is var ui and >= 0)
        {
            return UserMeasureValue(r, ui) ?? 0m;
        }

        // Измерители – по ключу (ReportMeasure); прежний «прочее – номинал» выдал бы номинал под
        // чужой подписью.
        var col = AL.Data.ReportMeasure.ByKey(field) is { } measure
            ? AL.Data.ReportMeasure.Column(measure)
            : field switch
            {
                "cost" => "__cost", "work" or "profit" => "__work",
                ConsumedKey => AL.Data.Labor.ConsumedReportColumn, SpentKey => AL.Data.Labor.SpentReportColumn,
                _ => "__sum"
            };
        var value = r[col] is null or DBNull ? 0m : Convert.ToDecimal(r[col]);

        // ЕДИНИЦА ОТЧЁТА (решение пользователя, 06.10.2026): величина в основной единице – в выбранную. Здесь же, где и
        // цена труда: через это место идут остатки, обороты и сортировка.
        if (AL.Data.ReportMeasure.ByKey(field) is { } m && UnitOf(m) is { } unit && unit.Ratio != 1d)
        {
            value /= (decimal)unit.Ratio;
        }
        else if (field == SpentKey && _p.SpentUnit is { Ratio: > 0d and not 1d } spentUnit)
        {
            value /= (decimal)spentUnit.Ratio;   // Ов – в своей единице времени (14.10.2026)
        }
        else if (field == ConsumedKey && _p.ConsumedUnit is { Ratio: > 0d and not 1d } consumedUnit)
        {
            value /= (decimal)consumedUnit.Ratio;   // Пв – в своей единице времени (14.10.2026)
        }
        else if (field == "work" && UnitOf(AL.Data.Measures.Time) is { } timeUnit
                 && timeUnit.Ratio > 0d && timeUnit.Ratio != 1d)
        {
            value /= (decimal)timeUnit.Ratio;   // труд хранится в часах – в выбранную единицу времени (11.10.2026)
        }
        else if (field == "profit" && _p.ProfitUnit is { Ratio: > 0d and not 1d } profitUnit)
        {
            value /= (decimal)profitUnit.Ratio;   // «Прибыль/Убыток» – в своей единице времени (11.10.2026)
        }

        return value;
    }

    /// <summary>Единица отчёта для измерителя (null – основная).</summary>
    private AL.Data.MeasureUnit? UnitOf(AL.Data.Measure m)
        => _p.Units is { } units && units.TryGetValue(m.Code, out var u) ? u : null;

    /// <summary>
    /// Средний износ объектов набора, существующих на момент <paramref name="at"/> (то же наличие,
    /// что у остатков); null – ни одного объекта под необязательством (см. WearRule).
    /// </summary>
    private static (decimal Percent, bool Approx)? WearAt(IEnumerable<DataRow> rows, DateTime at)
    {
        var infos = new List<WearInfo>();
        foreach (var r in rows)
        {
            AL.Services.ReportBuild.Check();
            if (r["__kind"] is int k && k != 0
                || !r.Table.Columns.Contains(WearRule.Column)
                || r[WearRule.Column] is not WearInfo info)
            {
                continue;
            }

            var d = r["__date"] is DateTime dt ? dt : DateTime.MinValue;
            var dep = r["__departure"] is DateTime dv ? (DateTime?)dv : null;
            if (d <= at && (dep is null || dep > at))
            {
                infos.Add(info);
            }
        }

        return WearRule.Average(infos, at);
    }

    /// <summary>
    /// СТОИМОСТЬ С УЧЁТОМ ИЗНОСА (решение пользователя, 01.10.2026): стоимость объекта под
    /// необязательством × (1 − износ на момент) – в остатках момент остатка, в оборотах момент
    /// движения. Труд в стоимость уже вошёл (он считается первым). Прочие поля и объекты – как есть.
    /// </summary>
    private decimal Worn(decimal value, DataRow r, string field, DateTime at)
        => field == "cost" && _p.UseCost && _p.UseCostWear
           && r.Table.Columns.Contains(WearRule.Column) && r[WearRule.Column] is WearInfo w
            ? value * (1m - (decimal)WearRule.OfObject(w, at))
            : value;

    /// <summary>Знак неизвестной цены в ячейке «Стоимости».</summary>
    private const string Unknown = "?";

    /// <summary>
    /// Стоимость этого движения посчитать было нечем: цена не задана ни объекту, ни (в отчёте
    /// по неосновной валюте) самой валюте отчёта. Признак ставит чтение данных; столбца может
    /// не быть у таблиц, построенных прежней версией, — тогда неизвестности нет.
    /// </summary>
    /// <summary>Пользовательские измерители отчёта (ключи свойств), по номеру поля «um…».</summary>
    private readonly List<CharacteristicKey> _userMeasures = new();

    /// <summary>
    /// ЗНАЧЕНИЕ ПОЛЬЗОВАТЕЛЬСКОГО ИЗМЕРИТЕЛЯ у движения (решение пользователя, 05.10.2026): значение
    /// числового поля у названия (текущее, без истории) × собственная величина объекта. null – поля
    /// у названия нет (в ячейке «?», как у неизвестной цены), а величина ненулевая.
    /// </summary>
    /// <summary>Выбранная единица пользовательского измерителя (null – основная).</summary>
    private AL.Data.MeasureUnit? UserUnitOf(int index)
        => _p.UserUnits is { } units && index < units.Count ? units[index] : null;

    private decimal? UserMeasureValue(DataRow r, int index)
    {
        if (index >= _userMeasures.Count)
        {
            return 0m;
        }

        // ЧИСЛО У ОБЪЕКТА (решение пользователя, 09.10.2026): записанное в «Пользовательских измерителях» (у старых объектов – по
        // названию; репозиторий решает сам), в единице отчёта. Пусто – значения нет («?»).
        var stored = AL.Data.ReportMeasure.UserColumn(index);
        if (r.Table.Columns.Contains(stored))
        {
            if (r[stored] is not double sv)
            {
                return null;
            }

            var ratio = UserUnitOf(index)?.Ratio is double ur && ur > 0d ? ur : 1d;
            return (decimal)(sv / ratio);
        }

        var own = r.Table.Columns.Contains(AL.Data.ReportMeasure.OwnAmount) && r[AL.Data.ReportMeasure.OwnAmount] is double d ? d : 0d;
        if (own == 0d)
        {
            return 0m;
        }

        var ch = _userMeasures[index];
        var col = CharacteristicKey.ColumnKey(ch.Category, ch.Name);
        var text = r.Table.Columns.Contains(col) ? r[col] as string : null;
        return AL.Data.NumericField.Read(text) is double v ? (decimal)(v * own) : null;
    }

    /// <summary>Неизвестное слагаемое ячейки: цена у «Стоимости», значение поля у пользовательского измерителя.</summary>
    private bool UnknownOf(DataRow r, string field)
        => field == "cost" ? CostUnknown(r)
            : AL.Data.ReportMeasure.UserIndex(field) is var ui and >= 0 && UserMeasureValue(r, ui) is null;

    private static bool CostUnknown(DataRow r)
        => r.Table.Columns.Contains("__costUnknown")
           && r["__costUnknown"] is not (null or DBNull)
           && Convert.ToInt32(r["__costUnknown"]) == 1;

    private string Format(string field, decimal v) => field switch
    {
        "qty" => v == decimal.Truncate(v) ? v.ToString("N0", CultureInfo.CurrentCulture) : v.ToString("0.####", CultureInfo.CurrentCulture),
        "mass" or "vol" or "len" or "area" => v.ToString("0.####", CultureInfo.CurrentCulture),
        // Пользовательские измерители (05.10.2026) – с разделителем тысяч, до 4 знаков.
        _ when AL.Data.ReportMeasure.UserIndex(field) >= 0 => v.ToString("#,##0.####", CultureInfo.CurrentCulture),
        // Рабочее время ПОКАЗЫВАЕТСЯ ДВУМЯ знаками, как и всюду (хранится четырьмя).
        // В СТОИМОСТНОМ ИЗМЕРИТЕЛЕ это уже деньги — и вид у них денежный, как у «Номинала»
        // и «Стоимости»: иначе тысячи стояли бы без разрядов, рядом с такими же по смыслу
        // числами, набранными иначе.
        "work" or "profit" or ConsumedKey or SpentKey => v.ToString(AL.Data.WorkTimeRule.DisplayFormat, CultureInfo.CurrentCulture),
        // Износ – процент с одним знаком (решение пользователя, 01.10.2026).
        "wear" => v.ToString("0.0", CultureInfo.CurrentCulture) + " %",
        // Число объектов – целое (12.10.2026).
        NameCountKey => v.ToString("N0", CultureInfo.CurrentCulture),
        _ =>v.ToString("N2", CultureInfo.CurrentCulture)
    };

    // ==================== Навигация ====================

    [ObservableProperty]
    private bool _isFormMode;

    public bool IsTableMode => !IsFormMode;

    /// <summary>
    /// Текущая СТРОКА ФОРМЫ (номер в повёрнутой таблице; -1 — нет). Это «запись» навигатора в
    /// режиме формы: счётчик и кнопки перехода считают по ней (см. <see cref="NavIndex"/>).
    /// Связана с выделением сетки в обе стороны.
    /// </summary>
    [ObservableProperty]
    private int _formRowIndex = -1;

    partial void OnFormRowIndexChanged(int value) => NavChanged();

    partial void OnIsFormModeChanged(bool value)
    {
        if (_shown && _rememberView)
        {
            UserSettings.Current.SetViewMode(ReportViewMemory.Key(ReportViewMemory.BalanceMode, _reportName), value ? 1 : 0);
            UserSettings.Current.Save();
        }
        OnPropertyChanged(nameof(IsTableMode));

        // ПЕРЕКЛЮЧИЛИСЬ НА ФОРМУ — СОБИРАЕМ ЕЁ, если она устарела, пока была не видна
        // (см. RebuildFormIfShown). Сборка сама сообщит окну о новых столбцах.
        if (value && _formStale)
        {
            _formStale = false;
            RebuildForm();
        }

        // Записи в режимах РАЗНЫЕ (строки отчёта против строк формы) — счётчик и кнопки
        // пересчитываются при переключении.
        NavChanged();
    }

    /// <summary>Счётчик записей и кнопки перехода — пересчитать (запись или режим сменились).</summary>
    private void NavChanged()
    {
        OnPropertyChanged(nameof(PositionText));
        OnPropertyChanged(nameof(CanMovePrev));
        OnPropertyChanged(nameof(CanMoveNext));
    }

    /// <summary>Двойной щелчок и Enter раскрывают и сворачивают ветвь дерева.</summary>
    [RelayCommand]
    private void Down() => ToggleNode(Selected);

    // ==================== Горячие клавиши показа строк (Ctrl+0, Ctrl+Пробел) ====================

    /// <summary>
    /// ГАЛОЧКИ ПОКАЗА ПЕРЕКЛЮЧИЛИ ИЗ ОКНА ОТЧЁТА. Слушает окно настройки: у него эти же две
    /// галочки, и они обязаны показать новое положение — переключение клавишей есть правка
    /// настройки, а не разовый взгляд. Порядок значений: «пустые», «нулевые строки», «нули пустотой», «пустые ветви».
    /// </summary>
    public event Action<bool, bool, bool, bool>? HideOptionsChanged;

    /// <summary>
    /// Убрать/показать строки с нулевыми значениями во всех числовых столбцах (Ctrl+0).
    ///
    /// ПЕРЕСБОРКИ ХВАТАЕТ: обе галочки отбирают уже прочитанные движения (см. FilteredRows и
    /// отбор по NonZero в конце сборки), к базе за этим ходить не надо. Провал и строка поиска
    /// остаются как были — пересборка их не трогает.
    /// </summary>
    [RelayCommand]
    private void ToggleHideZeroRows()
    {
        _p = _p with { HideZeroRows = !_p.HideZeroRows };
        Rebuild();
        NotifyHideOptions();
    }

    /// <summary>
    /// «НЕ ПОКАЗЫВАТЬ НУЛИ» (Shift+0; решение пользователя, 30.09.2026 – прежде Shift+0 дублировал
    /// Ctrl+0): нулевое значение выводится пустотой, строки остаются. Пересборки хватает.
    /// </summary>
    [RelayCommand]
    private void ToggleHideZeroValues()
    {
        _p = _p with { HideZeroValues = !_p.HideZeroValues };
        Rebuild();
        NotifyHideOptions();
    }

    /// <summary>«Не показывать ветви с пустым значением» (Shift+Пробел; решение пользователя, 12.10.2026). Пересборки хватает.</summary>
    [RelayCommand]
    private void ToggleHideEmptyBranches()
    {
        _p = _p with { HideEmptyBranches = !_p.HideEmptyBranches };
        Rebuild();
        NotifyHideOptions();
    }

    /// <summary>Строки с нулевыми значениями скрыты (для кнопки-переключателя в окне отчёта).</summary>
    /// <summary>Параметры отчёта, как он их понял (после перевода прежних значений, см. ReserveAnyKind).</summary>
    public BalanceReportParams Params => _p;

    public bool HideZeroRowsOn => _p.HideZeroRows;

    /// <summary>Строки с пустым текстовым значением скрыты (для кнопки-переключателя).</summary>
    public bool HideEmptyOn => _p.HideEmpty;

    /// <summary>
    /// Сказать о новом положении переключателей: кнопкам в самом окне отчёта (они показывают
    /// нажатыми то, что сейчас скрыто) и окну настройки — у него это те же две галочки.
    /// </summary>
    private void NotifyHideOptions()
    {
        OnPropertyChanged(nameof(HideZeroRowsOn));
        OnPropertyChanged(nameof(HideEmptyOn));
        HideOptionsChanged?.Invoke(_p.HideEmpty, _p.HideZeroRows, _p.HideZeroValues, _p.HideEmptyBranches);
    }

    /// <summary>Убрать/показать строки с пустым значением ни в одном текстовом
    /// столбце (Ctrl+Пробел).</summary>
    [RelayCommand]
    private void ToggleHideEmpty()
    {
        _p = _p with { HideEmpty = !_p.HideEmpty };
        Rebuild();
        NotifyHideOptions();
    }

    /// <summary>Щелчок по звену пути – выделить этого предка выбранной строки.</summary>
    public void GoToLevel(int level) => SelectTreeAncestor(level);

    [RelayCommand]
    private void Close() => _shell.CloseModal(true);
}

/// <summary>
/// УЗЕЛ ОТЧЁТА — будущая строка. Собирается обходом иерархии (см. Rebuild) и несёт всё, что
/// понадобится при заполнении ячеек: два набора строк-движений, место в иерархии и признаки,
/// добытые по пути (промежутки — границы, уровень-движение — крестик вместо остатка).
/// </summary>
internal sealed class ReportNode
{
    /// <summary>Значения ступени (склейки) через служебный разделитель: первое — подпись строки.</summary>
    public string Raw { get; set; } = string.Empty;

    /// <summary>Движения строки — по ним считаются ОБОРОТЫ.</summary>
    public List<System.Data.DataRow> Movements { get; set; } = new();

    /// <summary>Набор для ОСТАТКОВ: то же самое, но без отбора по промежуткам пути.</summary>
    public List<System.Data.DataRow> Balance { get; set; } = new();

    /// <summary>Глубжайший уровень ступени (у склейки — последний её уровень).</summary>
    public int NodeLevel { get; set; }

    /// <summary>Отступ в развёрнутом режиме (ступень, а не уровень).</summary>
    public int Indent { get; set; }

    /// <summary>Путь узла: значение на каждом уровне сверху донизу.</summary>
    public List<(int Level, string Value)> Path { get; set; } = new();

    /// <summary>В пути есть промежуток — остаток считается на его границы.</summary>
    public bool HasPeriod { get; set; }

    public System.DateTime PStart { get; set; } = System.DateTime.MinValue;

    public System.DateTime PEnd { get; set; } = System.DateTime.MaxValue;

    /// <summary>В пути есть уровень-движение (фаза, операция) — вместо остатка крестик.</summary>
    public bool CrossOut { get; set; }
}

/// <summary>Строка отчёта: сырое значение свойства, подпись и значения ячеек.</summary>
public sealed class ReportRow
{
    public ReportRow(int index, string rawValue, string label,
        IReadOnlyDictionary<string, string> cells, string? blockLabel = null, IReadOnlyList<string>? path = null)
    {
        Path = path ?? System.Array.Empty<string>();
        Index = index;
        RawValue = rawValue;
        Label = label;
        Cells = cells;
        BlockLabel = string.IsNullOrEmpty(blockLabel) ? label : blockLabel!;
    }

    /// <summary>Порядковый номер строки в отчёте (совпадает со скрытым столбцом «__id» и позицией
    /// в _display.Rows/_rowIndent) — по нему строка сопоставляется однозначно, без опоры на подпись
    /// (в развёрнутом режиме подписи повторяются, напр. «(не задано)»).</summary>
    public int Index { get; }

    public string RawValue { get; }

    public string Label { get; }

    /// <summary>
    /// Подпись строки СО ВСЕМИ значениями склейки («Груша | 100,00»). В таблице столбцы у них
    /// свои, и подпись строки — только первое значение; а в ФОРМЕ строка становится столбцом, и
    /// без остальных значений соседние столбцы одной склейки было бы не различить.
    /// </summary>
    public string BlockLabel { get; }

    public IReadOnlyDictionary<string, string> Cells { get; }

    /// <summary>
    /// ПУТЬ СТРОКИ – значения уровней сверху донизу, включая провал (ссылки форм, 14.10.2026): по нему ссылка находит свою строку
    /// при пересчёте отчёта.
    /// </summary>
    public IReadOnlyList<string> Path { get; }
}
