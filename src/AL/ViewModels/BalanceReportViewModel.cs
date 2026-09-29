using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Data;
using System.Globalization;
using System.Linq;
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
    /// ПОКАЗЫВАТЬ ЛИ ПУСТОЕ ЗНАЧЕНИЕ ПОДПИСЬЮ «(н/з)». Снят — пустое значение выводится
    /// пустотой: подпись стои́т в каждой строке развёрнутого отчёта и в шапке перекрёстного,
    /// и, когда пустых значений много, отчёт из неё одной и состоит. Поставлен по умолчанию:
    /// пустая клетка сама по себе не говорит, ЧЕМ она пуста — значения нет или строки нет.
    /// </summary>
    bool ShowUnset = true,
    /// <summary>
    /// На какой момент брать цену: false — на ТЕКУЩИЙ момент Системы («Параметры системы»),
    /// true — на КОНЕЦ ПЕРИОДА отчёта. Цена берётся из «Архива цен» — последняя запись не позже
    /// этого момента.
    /// </summary>
    bool PriceAtPeriodEnd = false,
    // Коэффициенты перевода для «Количества» и «Массы»: false — современные, true — на конец
    // периода отчёта (см. PriceCatalog: «К→М» даёт массу, «М→К» — количество).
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
    bool? FilterReserve = null,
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
    /// <summary>Развернуть отчётную иерархию в строки: показать ВСЕ уровни сразу отступным
    /// списком (родитель, ниже — его дети с отступом), а не листать по одному уровню. Это только
    /// форма показа — вычисления остатков/оборотов те же.</summary>
    bool ExpandRows = false,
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
    bool TurnoverCumulative = false);

/// <summary>Столбец таблицы отчёта: ключ данных и двухстрочная шапка группы + поле.</summary>
public sealed record ReportColumn(string Key, string GroupLine1, string GroupLine2, string FieldCaption, bool RightAlign,
    string ComboLine = "");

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
public sealed partial class BalanceReportViewModel : ObservableObject, IExportableView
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

    private readonly List<(string Name, string Value)> _drill = new();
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

    /// <summary>Притушить неактивные элементы навигатора (счётчик уровней, строку пути) в
    /// развёрнутом режиме: проваливания и пути там нет.</summary>
    public double NavDim => _p.ExpandRows ? 0.4 : 1.0;

    public BalanceReportViewModel(IReferenceRepository repo, IShellHost shell, IDialogService dialog,
        BalanceReportParams p,
        IReadOnlyList<(string Name, string Value)>? initialDrill = null,
        string? initialSearch = null,
        string? reportName = null)
    {
        _repo = repo;
        _shell = shell;
        _dialog = dialog;
        _p = p;
        _reportName = reportName ?? string.Empty;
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
            var size = 1 + (h.Attached?.Count ?? 0);
            for (var k = 0; k < size; k++)
            {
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
            // ЦЕНА ТРУДА — только когда её попросили учесть в стоимости И стоимость вообще
            // показывается: иначе прибавлять не к чему.
            p.UseCost && p.UseWorkCost ? UserSettings.Current.WorkTimePrice : null,
            // КОЭФФИЦИЕНТЫ ПЕРЕВОДА — только когда показывается то, что ими считают:
            // «Количество» или «Масса». Момент свой (см. FactorAtPeriodEnd); не показываются
            // оба — не читаем и коэффициентов, это лишние запросы к базе.
            p.UseFactors && (p.UseQty || p.UseMass)
                ? (p.FactorAtPeriodEnd ? p.To : AppClock.Now)
                : (DateTime?)null,
            // «Считать плановые по моменту операции»: порог — ТЕКУЩИЙ момент. Плановый объект,
            // чей момент операции (срок) позже него, в отчёт не идёт: он ещё и не обещан к
            // этому дню (решение пользователя, 10.09.2026).
            p.PlannedByArrival ? AppClock.Now : (DateTime?)null);

        // Восстановление пути (провала) при открытии сохранённого отчёта.
        if (initialDrill is not null)
        {
            _drill.AddRange(initialDrill);

            // СОХРАНЁННЫЙ ПУТЬ СВЕРЯЕМ С ИЕРАРХИЕЙ. Звенья пути подписаны именами уровней; если
            // иерархию с тех пор правили (свойство убрали, переставили, склеили или расклеили),
            // звено пришлось бы на ЧУЖОЙ уровень — и отчёт молча открылся бы пустым, отобранный
            // по значению не того свойства. Держим путь до первого расхождения.
            var kept = 0;
            while (kept < _drill.Count && kept < _levels.Count
                   && string.Equals(_drill[kept].Name, DisplayName(_levels[kept]),
                       System.StringComparison.Ordinal))
            {
                kept++;
            }

            while (_drill.Count > kept)
            {
                _drill.RemoveAt(_drill.Count - 1);
            }

            // ПРОВАЛ НЕ ГЛУБЖЕ САМОЙ ИЕРАРХИИ. Иерархию сохранённого отчёта могли с тех пор
            // укоротить, а путь остался прежним: провалившись «ниже последнего уровня», отчёт
            // открывался пустым — показывать на такой глубине нечего, а сообщения об этом нет.
            while (_drill.Count > 0 && _drill.Count >= _levels.Count)
            {
                _drill.RemoveAt(_drill.Count - 1);
            }

            // ПРОВАЛ НЕ ОСТАНАВЛИВАЕТСЯ ПОСРЕДИ СКЛЕЙКИ: её уровни показываются одной строкой, и
            // провалиться в половину блока нельзя.
            while (_drill.Count > 0 && _drill.Count < _levels.Count
                   && BlockStart(_drill.Count) != _drill.Count)
            {
                _drill.RemoveAt(_drill.Count - 1);
            }
        }

        Rebuild();

        // Первая сборка позади: дальше окно уже на экране, и о превышении числа столбцов
        // сообщает сам отчёт (см. Rebuild). При первой сборке сообщение показывает тот, кто
        // открывает окно, — окна ещё нет.
        _shown = true;

        // Строку поиска ставим после построения — она отфильтрует уже готовые строки.
        if (!string.IsNullOrEmpty(initialSearch))
        {
            SearchText = initialSearch;
        }
    }

    /// <summary>Окно отчёта уже показано (первая сборка позади) — см. Rebuild.</summary>
    private bool _shown;

    /// <summary>Текущий путь провала (сырые значения) — для сохранения отчёта.</summary>
    public IReadOnlyList<(string Name, string Value)> DrillPath => _drill;

    /// <summary>Имя пользовательского отчёта (пусто — не сохранён).</summary>
    private readonly string _reportName;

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
    public string HeaderText => AL.Services.Lang.F("3. Остатки и обороты ({0})",
            string.IsNullOrWhiteSpace(_reportName) ? AL.Services.Lang.T("без имени") : _reportName)
        + (_p.UseCost && !string.IsNullOrWhiteSpace(_p.ReportStandard)
            ? ": " + _p.ReportStandard!.Trim()
            : string.Empty);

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
            if (c.ColumnName.Contains("__", System.StringComparison.Ordinal))
            {
                continue;
            }

            cols.Add(c);
        }

        var hit = new bool[_display.Rows.Count];
        for (var i = 0; i < _display.Rows.Count; i++)
        {
            var row = _display.Rows[i];
            foreach (var c in cols)
            {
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
            if (!hit[i])
            {
                continue;
            }

            var depth = _rowIndent[i];
            for (var j = i - 1; j >= 0 && depth > 0; j--)
            {
                if (_rowIndent[j] < depth)
                {
                    hit[j] = true;
                    depth = _rowIndent[j];
                }
            }
        }

        for (var i = 0; i < _display.Rows.Count; i++)
        {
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
            _display.DefaultView.RowFilter = string.Empty;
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
            byId[r.Index] = r;
        }

        var keep = Selected;
        Rows.Clear();
        foreach (System.Data.DataRowView drv in _display.DefaultView)
        {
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

    /// <summary>Таблица режима «Форма» — та же таблица отчёта, ПОВЁРНУТАЯ на бок.</summary>
    private readonly DataTable _form = new();

    public DataView FormView => _form.DefaultView;

    /// <summary>
    /// Столбцы ЗНАЧЕНИЙ формы: по одному на строку отчёта, подпись — значение этой строки
    /// («Я сам», «2026-08-15», …). Перед ними идут столбцы значений заголовка (см.
    /// <see cref="FormNameColumns"/>) и два постоянных из разметки — «Фаза» и «Измеритель».
    /// </summary>
    public List<ReportFormColumn> FormColumns { get; } = new();

    /// <summary>
    /// СТОЛБЦЫ ЗНАЧЕНИЙ ЗАГОЛОВКА в форме — по одному на каждое свойство, вынесенное в
    /// заголовок, включая приклеенные: «Название» и «Цена» становятся ДВУМЯ столбцами формы,
    /// а не одним на двух строках. Пусто — отчёт не перекрёстный, заголовочных свойств нет.
    /// </summary>
    public List<ReportFormNameColumn> FormNameColumns { get; } = new();

    /// <summary>Номер пересборки столбцов формы — по нему окно перестраивает сетку.</summary>
    public int FormColumnsVersion { get; private set; }

    /// <summary>Глубина каждого столбца формы (по порядку <see cref="FormColumns"/>).</summary>
    private int[] _formDepths = Array.Empty<int>();

    /// <summary>
    /// РОДСТВО СТОЛБЦОВ ФОРМЫ с текущим: 3 — сам текущий, 1 — родитель, 2 — прямой потомок,
    /// 0 — остальные. Тот же приём и те же цвета, что у строк таблицы (см.
    /// <see cref="ApplyLineageHighlight"/>): форма — повёрнутая таблица, и родство в ней
    /// показывают столбцы. Список ЗАМЕНЯЕТСЯ целиком: по смене ссылки перерисовываются
    /// привязки всех ячеек.
    /// </summary>
    public IReadOnlyList<int> FormRelations { get; private set; } = Array.Empty<int>();

    /// <summary>
    /// Текущий столбец формы (номер среди <see cref="FormColumns"/>; -1 — курсор не в столбце
    /// значений). Ставится по текущей ЯЧЕЙКЕ: иначе столбец не определить — выделение в
    /// таблице строчное.
    /// </summary>
    public void SetFormColumn(int index)
    {
        var rel = new int[FormColumns.Count];
        if (index >= 0 && index < rel.Length && index < _formDepths.Length)
        {
            rel[index] = 3;
            var depth = _formDepths[index];

            // Только ОДИН уровень в каждую сторону — как у строк таблицы: прямые потомки идут
            // следом, пока глубина больше своей; родитель — ближайший слева уровнем выше.
            for (var j = index + 1; j < rel.Length && j < _formDepths.Length && _formDepths[j] > depth; j++)
            {
                if (_formDepths[j] == depth + 1)
                {
                    rel[j] = 2;
                }
            }

            for (var k = index - 1; k >= 0 && k < _formDepths.Length; k--)
            {
                if (_formDepths[k] < depth)
                {
                    if (_formDepths[k] == depth - 1)
                    {
                        rel[k] = 1;
                    }

                    break;
                }
            }
        }

        FormRelations = rel;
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

    private void RebuildForm()
    {
        // Сетка, теряя строки, сбрасывает выделение и обнуляет FormRowIndex — запоминаем ДО.
        // Строк в форме от поиска обычно не меняется (они по измерителям, а не по строкам
        // отчёта), и терять запись из-за каждой набранной буквы незачем.
        var keepRow = FormRowIndex;

        _form.Rows.Clear();
        _form.Columns.Clear();
        FormColumns.Clear();
        FormNameColumns.Clear();

        // ПО СТОЛБЦУ НА КАЖДУЮ СТРОКУ ШАПКИ: со склейкой «Название» и «Цена» — два разных
        // столбца формы, без склеек — один, как и было. Список тот же самый, по которому
        // складывается метка комбинации, — столбцов ровно столько, сколько в ней строк.
        foreach (var n in ComboHeaderNames())
        {
            _form.Columns.Add(n.Key, typeof(string));
            FormNameColumns.Add(n);
        }

        _form.Columns.Add("phase", typeof(string));
        _form.Columns.Add("measure", typeof(string));

        _formDepths = new int[Rows.Count];
        FormRelations = new int[Rows.Count];   // прежняя подсветка к новым столбцам не относится

        for (var i = 0; i < Rows.Count; i++)
        {
            var key = "v" + i.ToString(CultureInfo.InvariantCulture);
            _form.Columns.Add(key, typeof(string));

            // Подпись — без отступа СЛЕВА: он показывает подчинение СТРОК, а здесь строки стали
            // столбцами. Но саму ГЛУБИНУ теряем не совсем: в развёрнутом режиме подписи
            // повторяются («(не задано)» под каждым объектом), и без неё соседние столбцы стали
            // бы неразличимы. Точка на уровень — то же подчинение, только в подписи.
            var label = (Rows[i].BlockLabel ?? string.Empty).Trim();
            var depth = Rows[i].Index >= 0 && Rows[i].Index < _rowIndent.Count
                ? _rowIndent[Rows[i].Index]
                : 0;
            _formDepths[i] = depth;
            FormColumns.Add(new ReportFormColumn(key,
                depth > 0 ? new string('·', depth) + " " + label : label));
        }

        // Столбцы объявлены — сообщаем окну ДО заполнения строк, тем же порядком, каким
        // собирается сама таблица (сперва столбцы, потом данные).
        FormColumnsVersion++;
        OnPropertyChanged(nameof(FormView));
        OnPropertyChanged(nameof(FormColumnsVersion));
        OnPropertyChanged(nameof(FormRelations));

        foreach (var c in Columns)
        {
            if (c.Key == "char")
            {
                continue;   // свойство иерархии ушло в подписи столбцов
            }

            var dr = _form.NewRow();

            // Метка комбинации приходит строками — по строке на заголовочное свойство; здесь
            // они расходятся по своим столбцам.
            var comboLines = c.ComboLine.Length == 0
                ? Array.Empty<string>()
                : c.ComboLine.Split('\n');
            for (var k = 0; k < FormNameColumns.Count; k++)
            {
                dr[FormNameColumns[k].Key] = k < comboLines.Length ? comboLines[k] : string.Empty;
            }

            // ПЕРЕВОД — КАК В ШАПКЕ ТАБЛИЦЫ: подписи мер наши, словарём; название поля — через
            // Lang.Field (пользовательское остаётся как названо). Иначе одно и то же окно в
            // режиме таблицы читалось бы по-английски, а в режиме формы — по-русски.
            dr["phase"] = $"{AL.Services.Lang.T(c.GroupLine1)} {AL.Services.Lang.T(c.GroupLine2)}".Trim();
            dr["measure"] = AL.Services.Lang.Field(c.FieldCaption);
            for (var i = 0; i < Rows.Count; i++)
            {
                dr["v" + i.ToString(CultureInfo.InvariantCulture)] =
                    Rows[i].Cells.TryGetValue(c.Key, out var v) ? v : string.Empty;
            }

            _form.Rows.Add(dr);
        }

        // Запись возвращаем на прежнее место (её могло не стать — тогда на первую), и счётчик
        // пересчитываем: строк в форме могло стать другое число.
        FormRowIndex = keepRow >= 0 && keepRow < _form.Rows.Count
            ? keepRow
            : _form.Rows.Count > 0 ? 0 : -1;
        NavChanged();
    }

    // ==================== Столбцы ====================

    public List<ReportColumn> Columns { get; } = new();

    [ObservableProperty]
    private int _columnsVersion;

    private (string Key, string Caption)[] Fields()
    {
        var list = new List<(string, string)>();
        if (_p.UseQty)
        {
            list.Add(("qty", "Количество"));
        }

        if (_p.UseMass)
        {
            list.Add(("mass", "Масса"));
        }

        if (_p.UseSum)
        {
            list.Add(("sum", "Номинал"));
        }

        if (_p.UseWorkTime)
        {
            list.Add(("work", "Рабочее время"));
        }

        if (_p.UseCost)
        {
            // Подпись столбца — просто «Стоимость». ЭТАЛОН стои́т В ЗАГОЛОВКЕ ОКНА
            // (см. HeaderText): он один на весь отчёт, а столбцов «Стоимости» в отчёте
            // несколько (остаток на начало, обороты, остаток на конец, а в перекрёстном — по
            // столбцу на каждое сочетание), и повторять её в каждом значило бы гонять по
            // экрану одно и то же слово, отнимая место у чисел.
            list.Add(("cost", "Стоимость"));
        }

        return list.ToArray();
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
        HideOptionsChanged?.Invoke(_p.HideEmpty, _p.HideZeroRows);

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
            var attached = AttachedOf(level);
            for (var j = 0; j < attached.Count; j++)
            {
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
                foreach (var (measureKey, line1, line2) in measures)
                {
                    var key = $"{comboPrefix}{measureKey}_{f.Key}";
                    // Заголовок для файла — одной строкой: [комбинация · ] измеритель · поле.
                    var measure = string.IsNullOrEmpty(line2) ? line1 : $"{line1} {line2}";
                    // Заголовок ДЛЯ ФАЙЛА — всегда одной строкой: в Excel/Access шапка одна, и
                    // перевод строки из многострочной метки склейки там был бы лишним.
                    var comboCaption = comboLabel.Replace("\n", " / ", System.StringComparison.Ordinal);
                    var caption = CrossTab && !string.IsNullOrEmpty(comboLabel)
                        ? $"{comboCaption} · {measure} · {f.Caption}"
                        : $"{measure} · {f.Caption}";
                    _display.Columns.Add(key, typeof(string)).Caption = caption;
                    // Скрытый ЧИСЛОВОЙ столбец для сортировки (видимая ячейка — строка).
                    _display.Columns.Add(key + SortSuffix, typeof(decimal));
                    // Перекрёстный: верхняя строка шапки — метка комбинации (ComboLine), под ней —
                    // измеритель в ДВЕ строки («Обороты» / «приход»), затем числовое поле. Обычный —
                    // без ComboLine, измеритель в две строки как прежде.
                    Columns.Add(new ReportColumn(key, line1, line2, f.Caption, RightAlign: true,
                        ComboLine: CrossTab ? comboLabel : string.Empty));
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
                EmitMeasureGroups($"x{ci}_", ComboLabel(ci));
            }
        }

        ColumnsVersion++;
    }

    /// <summary>
    /// Уровни иерархии, чьи приклеенные свойства показываются столбцами. Обычный режим — только
    /// ТЕКУЩИЙ уровень (отчёт показывает его одного); развёрнутый — все уровни разом.
    /// </summary>
    private IEnumerable<int> AttachedLevels()
    {
        if (_p.ExpandRows)
        {
            for (var i = 0; i < _levels.Count; i++)
            {
                if (BlockStart(i) == i && AttachedOf(i).Count > 0)
                {
                    yield return i;
                }
            }
        }
        else if (AttachedOf(Level).Count > 0)
        {
            yield return BlockStart(Level);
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
        || ch.Category.StartsWith(CharacteristicKey.ReceiverCategory, System.StringComparison.OrdinalIgnoreCase);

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
    /// СТРОКИ ДЛЯ ОСТАТКОВ УЗЛА, ЛЕЖАЩЕГО В ПРОМЕЖУТКЕ. Обычная строка считает свои остатки по
    /// своим же движениям — и это верно: строка «Груша» и есть все груши. Но строка «Груша»
    /// ВНУТРИ марта держит только мартовские движения, а на 1 марта на складе лежат ещё и
    /// январские груши, которых в мартовской группе нет вовсе.
    ///
    /// Поэтому остатки такого узла считаются по НАБОРУ БЕЗ ПРОМЕЖУТКОВ: берём все строки отчёта
    /// (с отборами уровней и «скрыть пустые») и оставляем те, что совпадают с узлом по всем
    /// НЕпромежуточным уровням его пути. Промежуток в отборе не участвует — он задаёт не набор
    /// объектов, а МОМЕНТ, на который остаток считается (см. границы промежутка).
    ///
    /// Набор запоминается по пути без промежутков: у всех месяцев одной груши он один и тот же,
    /// и пересчитывать его на каждый месяц — работа впустую.
    /// </summary>
    private List<DataRow> BalanceRowsFor(IReadOnlyList<(int Level, string Value)> path)
    {
        var keep = path.Where(p => p.Level >= _levels.Count || !PeriodLevel(_levels[p.Level]))
            .ToList();
        var key = string.Join("\u0001", keep.Select(p => p.Level + "=" + p.Value));
        if (_balanceRows.TryGetValue(key, out var cached))
        {
            return cached;
        }

        // СЧИТАЕМ ОТ РОДИТЕЛЬСКОГО НАБОРА, а не от всех строк отчёта. Наборы вложены друг в
        // друга («Груша» ⊂ «Все»), родительский уже посчитан и запомнен, и остаётся отсеять по
        // одному последнему уровню. Иначе каждый узел заново обходил бы ВСЮ историю базы:
        // тысяча объектов на пятидесяти тысячах строк — это десятки миллионов сравнений на
        // каждое построение отчёта, то есть застывшее окно.
        List<DataRow> list;
        if (keep.Count == 0)
        {
            list = FilteredRows(0).ToList();
        }
        else
        {
            var parent = BalanceRowsFor(keep.Take(keep.Count - 1).ToList());
            var (l, v) = keep[keep.Count - 1];
            list = parent.Where(r => LevelValue(r, l) == v).ToList();
        }

        _balanceRows[key] = list;
        return list;
    }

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

    /// <summary>Строки набора, существовавшие в этих границах (см. <see cref="ExistsBetween"/>).</summary>
    private IEnumerable<DataRow> ExistingWithin(IEnumerable<DataRow> rows,
        DateTime periodStart, DateTime periodEnd)
    {
        var (bFrom, bTo) = ClampBounds(periodStart, periodEnd);
        return rows.Where(r => ExistsBetween(r, bFrom, bTo));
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

        // СТОЛБЦЫ СЧИТАЮТСЯ И ПО НАБОРУ ДЛЯ ОСТАТКОВ. Провалившись в промежуток, отчёт заводит
        // строки всему, что в нём ЛЕЖАЛО (а не только двигалось), — а столбцы брались по одним
        // движениям: столбец, в котором в марте движений не было, пропадал вместе с остатком, и
        // уровень переставал складываться в родителя.
        var basePath = _drill.Select((d, i) => (Level: i, d.Value)).ToList();

        // УСЛОВИЯ — ТЕ ЖЕ, ЧТО У СТРОК (см. useBal в Walk): набор для остатков заводит строки
        // только когда остатки вообще показываются, отчёт не «итоговый» и выше не стоял
        // уровень-движение (у фаз и операций остатка нет). Иначе столбцов вышло бы больше, чем
        // строк, и все лишние — пустые; на большом справочнике отчёт упёрся бы в предел столбцов
        // и не построился вовсе.
        // Показываемый уровень (блок) тоже считается: если это фаза или операция, остатка у строк
        // нет — они крестики, и столбцы по набору остатков были бы пустыми от первого до
        // последнего (а на большом справочнике ещё и уперлись бы в предел столбцов).
        var shownBlock = Level < _levels.Count
            ? Enumerable.Range(Level, BlockLast(Level) - Level + 1)
            : Enumerable.Empty<int>();

        var drilledPeriod = !_p.ExpandRows
            && (_p.UseOpening || _p.UseClosing)
            && !TotalsMode
            && !basePath.Any(pp => pp.Level < _levels.Count && MovementLevel(_levels[pp.Level]))
            && !shownBlock.Any(i => i < _levels.Count && MovementLevel(_levels[i]))
            && basePath.Any(pp => pp.Level < _levels.Count && PeriodLevel(_levels[pp.Level]));

        IEnumerable<DataRow> baseRows;
        if (_p.ExpandRows)
        {
            baseRows = FilteredRows(0);
        }
        else if (drilledPeriod)
        {
            // ТОЛЬКО ТО, ЧТО В ЭТОМ ПРОМЕЖУТКЕ БЫЛО. Набор для остатков временем не ограничен
            // вовсе (промежутки из пути в нём отброшены), и без этой проверки в столбцы попало бы
            // всё, что когда-либо лежало в базе: столбцов вышло бы сотни, отчёт упёрся бы в их
            // предел и не построился. Строки отбираются тем же правилом (см. Walk).
            var (winStart, winEnd) = PeriodWindow(basePath);
            baseRows = FilteredRows(_drill.Count)
                .Concat(ExistingWithin(BalanceRowsFor(basePath), winStart, winEnd));
        }
        else
        {
            baseRows = FilteredRows(_drill.Count);
        }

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
                    var fixedPart = part;
                    combos = combos.SelectMany(prefix => fixedPart.Select(v => prefix.Append(v).ToArray()));
                }

                foreach (var vals in combos)
                {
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

    private int Level => _drill.Count;

    /// <summary>Подпись текущего уровня группировки. У «Контрагент» — квалифицированная
    /// («Контрагент: Имя»), чтобы отличать от одноимённого поля «Субъект».</summary>
    private string CurrentCharName => Level < _levels.Count
        ? DisplayName(_levels[Level])
        : "Свойства";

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
    /// ЧИСЛО, ПРИТВОРЯЮЩЕЕСЯ ТЕКСТОМ: «Цена» и оба коэффициента перевода («К→М», «М→К»).
    /// В отчёте они идут характеристиками — то есть текстовыми столбцами, — а читаются как
    /// числа, и жать их к левому краю значило бы ломать разряды (замечено пользователем:
    /// коэффициенты прижимались влево). Прежде здесь стояла одна «Цена»: коэффициентов ещё
    /// не было.
    /// </summary>
    private static bool IsPriceLike(CharacteristicKey ch) => AL.Data.PriceCatalog.IsService(ch.Name);

    /// <summary>Значение УРОВНЯ иерархии (по индексу) для строки — с учётом связки фаз. За пределами
    /// иерархии (псевдоуровень «Свойства»/провал) — прямой столбец.</summary>
    private string LevelValue(DataRow r, int level)
    {
        if (level < _levels.Count)
        {
            return CharValue(r, _levels[level]);
        }

        var col = level < _drill.Count ? _drill[level].Name : "Свойства";
        return Cell(r, col);
    }

    // В развёрнутом режиме иерархия показана целиком — проваливаться некуда, кнопки уровня выключены.
    public bool CanGoUp => !_p.ExpandRows && _drill.Count > 0;

    public bool CanGoDown => !_p.ExpandRows && BlockLast(Level) + 1 < _levels.Count;

    // ==================== Листание по ВЕРХНЕМУ списку (◄►) ====================
    //
    // На нижних уровнях листаем пункты РОДИТЕЛЬСКОГО уровня, как в «Детализации», не возвращаясь
    // в таблицу: заменяем значение последнего провала на соседнее и пересобираем.

    /// <summary>Значения родительского уровня и позиция текущего среди них — кэш, пересчитывается
    /// в конце Rebuild (для кнопок ◄► и счётчика).</summary>
    private List<string> _parentSiblings = new();
    private int _parentIndex = -1;

    /// <summary>Есть предыдущий/следующий пункт верхнего (родительского) списка. Активно только
    /// после хотя бы одного провала (иначе кнопки притушены).</summary>
    public bool CanPagePrev => _parentIndex > 0;

    public bool CanPageNext => _parentIndex >= 0 && _parentIndex < _parentSiblings.Count - 1;

    /// <summary>
    /// Счётчик пункта верхнего списка «текущий / всего». ВИДЕН ВСЕГДА: пока листать нечего
    /// (не провалились ни на уровень), он показывает «1 / 1» и притушен — как счётчик уровней.
    /// Пустое место между стрелками читалось как поломка: стрелки есть, счётчика нет.
    /// </summary>
    public string PageText => CanPage
        ? $"{_parentIndex + 1} / {_parentSiblings.Count}"
        : "1 / 1";

    /// <summary>Есть ли по чему листать: провалились хотя бы на уровень и пункт опознан.</summary>
    private bool CanPage => _drill.Count > 0 && _parentIndex >= 0;

    /// <summary>Притушить счётчик листания, пока листать нечего (см. <see cref="PageText"/>).</summary>
    public double PageDim => CanPage ? 1.0 : 0.4;

    /// <summary>
    /// Счётчик уровней отчётной иерархии «текущий / всего» (напр. «3 / 6») — по образцу
    /// позиции в панели навигации. Всего уровней = глубина иерархии, заданной в окне
    /// настройки; текущий = глубина проваливания + 1. Пусто, если иерархия не задана.
    /// </summary>
    public string LevelText => _levels.Count > 0
        // СЧЁТ ПО БЛОКАМ, А НЕ ПО УРОВНЯМ: склейка показана одной строкой и для пользователя
        // это ОДНА ступень иерархии — столько же, сколько он видит в окне настройки.
        ? $"{(Level < _levels.Count ? _blockNo[Level] : BlockCount - 1) + 1} / {BlockCount}"
        : string.Empty;

    public ObservableCollection<ReportPathItem> Path { get; } = new();

    private void RebuildPath()
    {
        Path.Clear();
        Path.Add(new ReportPathItem(AL.Services.Lang.T("Всё"), string.Empty, 0, IsChar: false, IsLast: _drill.Count == 0));

        // ЗВЕНО НА БЛОК, а не на уровень: склейка показана одной строкой и провалом идёт одним
        // шагом, — значит, и в пути ей место одно. Иначе счётчик уровней («2 / 3») расходился бы
        // с числом звеньев, а щелчок по половине склейки означал бы возврат в никуда.
        var at = 0;
        while (at < _drill.Count)
        {
            var end = Math.Min(BlockLast(at), _drill.Count - 1);
            var value = JoinLabels(
                Enumerable.Range(at, end - at + 1).Select(i => _drill[i].Value), " | ");
            Path.Add(new ReportPathItem(_drill[at].Name, value, end + 1,
                IsChar: true, IsLast: end == _drill.Count - 1));
            at = end + 1;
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
    }

    /// <summary>
    /// Подсветка родства в РАЗВЁРНУТОМ режиме (как в дереве «Истории»): предки выбранной строки —
    /// бледно-зелёные, все её потомки — бледно-розовые, братья и посторонние — без подсветки.
    /// В обычном режиме дерева нет — подсветки нет. Родство берём по отступам строк (_rowIndent).
    /// </summary>
    private void ApplyLineageHighlight(ReportRow? current)
    {
        if (!_p.ExpandRows || _display.Columns.Count == 0 || !_display.Columns.Contains("__relation"))
        {
            return;
        }

        // Сброс прежней подсветки.
        foreach (DataRow dr in _display.Rows)
        {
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
            if (_rowIndent[j] == depth + 1)
            {
                _display.Rows[j]["__relation"] = 2;
            }
        }

        // Непосредственный РОДИТЕЛЬ — ближайшая вышестоящая строка на один уровень выше (и всё).
        for (var k = i - 1; k >= 0; k--)
        {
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
    private int NavCount => IsFormMode ? (Rows.Count == 0 ? 0 : _form.Rows.Count) : Rows.Count;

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
    ///
    /// Промежутки словаря не имеют: они перечисляются календарём. Критерий уровня
    /// (<c>FilterValues</c>) набор сужает: раз уровень отобран по значениям, чужих в нём нет.
    /// </summary>
    private IReadOnlyList<string> DictionaryKeys(int level)
        => _p.HideZeroRows || level < 0 || level >= _levels.Count
            ? System.Array.Empty<string>()
            : DictionaryValuesOf(_levels[level]);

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
            try
            {
                values.AddRange(_repo.GetCharacteristicValues(ch.Category, ch.Name));

                // СВЯЗКА СТОРОН — ОДИН УРОВЕНЬ ИЗ ДВУХ ПОЛЕЙ: значения берём у обоих, иначе
                // расходная половина осталась бы без своих строк.
                if (!string.IsNullOrEmpty(ch.LinkedExpenseName))
                {
                    values.AddRange(_repo.GetCharacteristicValues(ch.LinkedCategory, ch.LinkedExpenseName!));
                }
            }
            catch
            {
                // словарь не прочитался — отчёт строится по данным, как прежде
            }

            if (ch.FilterValues is { Count: > 0 } vals)
            {
                var allowed = new HashSet<string>(vals, StringComparer.CurrentCulture);
                values = values.Where(allowed.Contains).ToList();
            }
        }

        var result = values
            .Where(v => !string.IsNullOrWhiteSpace(v))
            .Distinct(StringComparer.CurrentCulture)
            .ToList();

        _dictKeys[cacheKey] = result;
        return result;
    }

    /// <summary>
    /// СОЧЕТАНИЯ СЛОВАРНЫХ ЗНАЧЕНИЙ склеенного блока уровней — для листания ◄►. Уровень без
    /// словаря (промежуток) сочетаний не даёт вовсе: перечислять его по календарю — дело самих
    /// строк. Предохранитель по числу сочетаний: на большом справочнике их произведение растёт
    /// быстро, а листание должно оставаться мгновенным.
    /// </summary>
    private IEnumerable<string> DictionaryCombos(IReadOnlyList<int> span)
    {
        const int MaxCombos = 5000;

        if (_p.HideZeroRows || span.Count == 0)
        {
            return System.Array.Empty<string>();
        }

        var parts = span.Select(DictionaryKeys).ToList();
        if (parts.Any(p => p.Count == 0))
        {
            return System.Array.Empty<string>();
        }

        var total = 1L;
        foreach (var p in parts)
        {
            total *= p.Count;
            if (total > MaxCombos)
            {
                return System.Array.Empty<string>();
            }
        }

        IEnumerable<string> combos = new[] { string.Empty };
        for (var i = 0; i < parts.Count; i++)
        {
            var part = parts[i];
            var first = i == 0;
            combos = combos.SelectMany(prefix => part.Select(v => first ? v : prefix + PartSep + v));
        }

        return combos.ToList();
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
            if (ch.FilterValues is { Count: > 0 } vals)
            {
                var set = new HashSet<string>(vals, StringComparer.CurrentCulture);
                rows = rows.Where(r => set.Contains(CharValue(r, ch)));
            }
        }

        // Провал по уровням: _drill[i] — значение, выбранное на уровне i (с учётом связки фаз).
        // ВАЖНО: level/v — ЛОКАЛЬНЫЕ копии на итерацию. rows — ЛЕНИВАЯ последовательность, её
        // Where(...) вычисляется позже (в GroupBy). Если захватить переменную цикла i напрямую,
        // все лямбды увидят её КОНЕЧНОЕ значение — фильтр провала считал бы не тот уровень, и на
        // нижних уровнях не оставалось бы строк (корень при этом считал бы, т.к. провалов нет).
        for (var i = 0; i < drillDepth && i < _drill.Count; i++)
        {
            var level = i;
            var v = _drill[i].Value;
            rows = rows.Where(r => LevelValue(r, level) == v);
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

    /// <summary>Упорядоченные значения РОДИТЕЛЬСКОГО уровня (последнего провала) — по ним листаем
    /// ◄► на нижних уровнях (как «верхний список»). Пусто, если не провалено ни разу.</summary>
    private List<string> ParentSiblings()
    {
        var last = _drill.Count - 1;
        if (last < 0)
        {
            return new List<string>();
        }

        // ЛИСТАЕМ ПО БЛОКУ, А НЕ ПО УРОВНЮ. Родительская строка, из которой провалились, — это
        // строка склейки целиком («Груша | 100,00»), и соседями ей приходятся такие же строки,
        // а не значения одного её столбца. Иначе под склейкой «Название + Цена» листать было бы
        // нечего: цена у названия одна, и сосед у неё всегда один — он сам.
        var start = BlockStart(last);
        var span = Enumerable.Range(start, last - start + 1).ToArray();

        // Соседи считаются ПО ТЕМ ЖЕ ПРАВИЛАМ, что и строки отчёта: промежутки вне отчётного
        // периода в отчёт не попали (см. KeepLevelGroup), и листать по ним нельзя — счётчик
        // «n / N» показывал бы сотни несуществующих месяцев, а стрелка уводила бы в пустоту.
        var periodParent = span.Any(i => i < _levels.Count
            && string.Equals(_levels[i].Category, CharacteristicKey.PeriodCategory,
                System.StringComparison.Ordinal));

        // ПРОМЕЖУТКИ ЛИСТАЮТСЯ ПО КАЛЕНДАРЮ — тем же перечислением, каким они заводятся
        // строками: месяц без движений в отчёте есть, и листать по нему тоже надо. Годится
        // только для блока из ОДНОГО промежутка (склеивать промежуток с чем-то ещё нельзя).
        if (periodParent && span.Length == 1)
        {
            var above = _drill.Take(start).Select((d, i) => (Level: i, d.Value)).ToList();
            var (winStart, winEnd) = PeriodWindow(above);
            var slices = PeriodsWithin(_levels[start].Name, winStart, winEnd);
            if (slices is not null)
            {
                // ПО ТЕМ ЖЕ ПРАВИЛАМ, ЧТО И СТРОКИ (см. Walk): промежуток попадает в список,
                // если в нём было движение ЛИБО в его границах что-то существовало. Иначе
                // счётчик обещал бы двенадцать месяцев там, где строк шесть, а стрелка ◄
                // уводила бы в месяцы, которых в отчёте нет.
                // ДВИЖЕНИЕ — ЛЮБОЕ, как и в Walk (там перечисленный промежуток проверку
                // «есть ли оборот» не проходит вовсе: он отчётный по построению). Отбор по
                // обороту здесь расходился бы со строками: месяц, в котором движение есть, но
                // оно за границей периода, на экране был бы, а в списке соседей — нет.
                var moved = new HashSet<string>(
                    FilteredRows(start).Select(r => LevelValue(r, start)),
                    StringComparer.Ordinal);
                var pool = BalanceRowsFor(above);
                return slices
                    .Where(x => moved.Contains(x.Label)
                                || ExistedWithin(pool,
                                    x.Start > winStart ? x.Start : winStart,
                                    x.End < winEnd ? x.End : winEnd))
                    .Select(x => x.Label)
                    .ToList();
            }
        }

        // СОСЕДИ СЧИТАЮТСЯ ПО СТРОКАМ ОТЧЁТА, А НЕ ПО ОДНИМ ДВИЖЕНИЯМ (правило пользователя).
        // Под промежутком строка заводится всему, что в нём ЛЕЖАЛО: у такой строки движений нет
        // вовсе, и в списке соседей её не находилось — стрелки ◄► гасли, а счётчик уверял
        // «1 / 1». Набор для остатков даёт ровно те же строки, что показаны в отчёте.
        var rows = FilteredRows(start);
        var upto = Math.Min(start, _levels.Count);
        var periodAbove = Enumerable.Range(0, upto).Any(i => PeriodLevel(_levels[i]));

        // Условия — ТЕ ЖЕ, ЧТО У СТРОК (useBal в Walk): у уровней-движений остатка нет, и строк
        // «по тому, что лежало», там не заводится — соседей по ним считать тоже не из чего.
        var movementAbove = Enumerable.Range(0, upto).Any(i => MovementLevel(_levels[i]))
            || span.Any(i => i < _levels.Count && MovementLevel(_levels[i]));

        // И НЕ ПОПОЛНЯЕМ БЛОК-ПРОМЕЖУТОК: у уровня-промежутка строки заводятся по движениям
        // (см. useBal: там же !isPeriod), а набор для остатков промежутками не ограничен —
        // в соседи попали бы месяцы за пределами того года, в который провалились.
        if (!_p.ExpandRows && periodAbove && !movementAbove && !periodParent
            && (_p.UseOpening || _p.UseClosing) && !TotalsMode)
        {
            // И ЗДЕСЬ — ТОЛЬКО СУЩЕСТВОВАВШЕЕ В ГРАНИЦАХ промежутков пути: набор для остатков
            // временем не ограничен, и в соседи попало бы всё, что когда-либо было в базе.
            var above = _drill.Take(start).Select((d, i) => (Level: i, d.Value)).ToList();
            var (winStart, winEnd) = PeriodWindow(above);
            rows = rows.Concat(ExistingWithin(BalanceRowsFor(above), winStart, winEnd));
        }

        var keys = rows
            .Where(r => !periodParent || InTurnover(r))
            .Select(r => string.Join(PartSep, span.Select(i => LevelValue(r, i))))
            .Distinct(StringComparer.Ordinal)
            .ToList();

        // ЛИСТАНИЕ ◄► ИДЁТ ПО ТЕМ ЖЕ СТРОКАМ, ЧТО И ОТЧЁТ: со снятой галочкой «не показывать
        // нулевые» строки заводятся по словарю (см. DictionaryKeys), значит и соседей столько
        // же. Склейка нескольких уровней даёт сочетания их значений — как и сами строки.
        keys = keys.Concat(DictionaryCombos(span)).Distinct(StringComparer.Ordinal).ToList();

        // «Не показывать пустые» — как и в самих строках, но уровень без единого соседа эта
        // галочка не оставляет (иначе листать было бы нечего там, где строка на экране есть).
        var shown = keys.Where(v => !v.Split(PartSep).Any(string.IsNullOrEmpty)).ToList();
        var result = !_p.HideEmpty || shown.Count == 0 ? keys : shown;

        // ПО ЧАСТЯМ, А НЕ ПО СКЛЕЕННОЙ СТРОКЕ. Разделитель блока — служебный знак, и языковое
        // сравнение его попросту не замечает: «Груша|Я» и «Грушевка|А» сравнивались бы как
        // «ГрушаЯ» и «ГрушевкаА», и порядок листания разошёлся бы с порядком строк отчёта.
        // Одинаковость — строгая (Ordinal): по ней же ищется текущий пункт (IndexOf).
        return result.OrderBy(v => v, BlockKeyOrder).ToList();
    }

    /// <summary>
    /// ГРАНИЦЫ, ЗАДАННЫЕ ПРОМЕЖУТКАМИ ПУТИ (пересечение). Нужны там, где промежуток стои́т под
    /// промежутком: «Месяц» внутри «2026-1 кв.» перечисляется только по этому кварталу.
    /// </summary>
    private (DateTime Start, DateTime End) PeriodWindow(
        IReadOnlyList<(int Level, string Value)> path)
    {
        var start = DateTime.MinValue;
        var end = DateTime.MaxValue;
        foreach (var (level, value) in path)
        {
            if (level >= _levels.Count || !PeriodLevel(_levels[level]))
            {
                continue;
            }

            var slice = PeriodsWithin(_levels[level].Name, start, end)
                ?.FirstOrDefault(x => string.Equals(x.Label, value, System.StringComparison.Ordinal));
            if (slice is { } sl && sl.Label is not null)
            {
                if (sl.Start > start) { start = sl.Start; }
                if (sl.End < end) { end = sl.End; }
                continue;
            }

            // ПЕРЕЧИСЛИТЬ НЕ ВЫШЛО (открытое начало отчёта, слишком мелкая нарезка) — берём
            // ОБРАЗЕЦ ДАТЫ, как это делает сама сборка. Без него границы оставались бы во всю
            // ось времени, и «что существовало в этом промежутке» считалось бы на края отчёта:
            // столбец, нужный строке, в отчёт бы не попал, а в соседи попало бы всё подряд.
            var sample = FilteredRows(level + 1).FirstOrDefault();
            if (sample is not null && sample["__date"] is DateTime sd)
            {
                var (ps, pe) = CharacteristicKey.PeriodBounds(_levels[level].Name, sd);
                if (ps > start) { start = ps; }
                if (pe < end) { end = pe; }
            }
        }

        return (start, end);
    }

    /// <summary>Порядок строк блока: сравнение ПО ЧАСТЯМ, каждая — по языковым правилам.</summary>
    private static readonly IComparer<string> BlockKeyOrder = Comparer<string>.Create((a, b) =>
    {
        var pa = a.Split(PartSep);
        var pb = b.Split(PartSep);
        for (var i = 0; i < pa.Length && i < pb.Length; i++)
        {
            var cmp = StringComparer.CurrentCulture.Compare(pa[i], pb[i]);
            if (cmp != 0)
            {
                return cmp;
            }
        }

        return pa.Length.CompareTo(pb.Length);
    });

    /// <summary>Значения блока последнего провала, склеенные в один ключ (как в ParentSiblings).</summary>
    private string CurrentSiblingKey()
    {
        var last = _drill.Count - 1;
        if (last < 0)
        {
            return string.Empty;
        }

        var start = BlockStart(last);
        return string.Join(PartSep,
            Enumerable.Range(start, last - start + 1).Select(i => _drill[i].Value));
    }

    private void Rebuild()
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

        // УЗЛЫ отчёта. Обычный режим — группы ОДНОГО (текущего) уровня. Развёрнутый режим —
        // ВСЯ иерархия сверху вниз: родитель, затем его дети с бо́льшим отступом (как дерево, но
        // одной таблицей). Провал (_drill) в развёрнутом режиме не применяется — показывается всё.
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
                    if (_p.HideEmpty && !allowEmpty && string.IsNullOrEmpty(key))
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
                    // пользователя, 10.09.2026): показывается ВЕСЬ словарь, в каждом промежутке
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
                    One(key, allowEmpty: false);
                }

                // ГАЛОЧКА «НЕ ПОКАЗЫВАТЬ ПУСТЫЕ» НЕ ОСТАВЛЯЕТ УРОВЕНЬ БЕЗ СТРОК (правило
                // пользователя). Провалившись в грушу, у которой цвет не указан, пользователь
                // попадал на пустой уровень: единственное значение — «(не задано)» — убирала
                // галочка. Показать его лучше, чем показать пустоту: строка есть, и она одна.
                if (madeHere == 0 && _p.HideEmpty
                    && (mvGroups.ContainsKey(string.Empty) || balGroups.ContainsKey(string.Empty)))
                {
                    One(string.Empty, allowEmpty: true);
                }
            }

            Walk(movements, balance, first, path, new List<string>(), hasPeriod, pStart, pEnd, crossOut);
        }

        if (_p.ExpandRows && _levels.Count > 0)
        {
            var all = FilteredRows(0).ToList();
            Step(all, all, 0, 0, new List<(int Level, string Value)>(),
                false, DateTime.MinValue, DateTime.MaxValue, false, expand: true);
        }
        else
        {
            // Данные текущей ступени: допкритерии + провал + «скрыть пустые» (FilteredRows).
            // Провал уже задал значения верхних уровней — от них и берём начальные границы
            // промежутков, набор для остатков и признак «выше стоял уровень-движение».
            var basePath = _drill.Select((d, i) => (Level: i, d.Value)).ToList();
            var stepMv = FilteredRows(_drill.Count).ToList();

            var baseHasPeriod = false;
            var baseStart = DateTime.MinValue;
            var baseEnd = DateTime.MaxValue;
            var baseCross = false;
            for (var i = 0; i < _drill.Count && i < _levels.Count; i++)
            {
                if (MovementLevel(_levels[i]))
                {
                    baseCross = true;
                }

                if (!PeriodLevel(_levels[i]))
                {
                    continue;
                }

                // ГРАНИЦЫ ПРОМЕЖУТКА — ПО ЕГО ПОДПИСИ, А НЕ ПО ОБРАЗЦУ ДАТЫ ИЗ ДВИЖЕНИЙ. Прежде
                // брали дату первого движения ступени, а их там может не быть ни одного: груша,
                // купленная в январе, в марте не двигалась. Признак «выше стоял промежуток» тогда
                // не ставился, набор для остатков не подставлялся — и следующий уровень выходил
                // ПУСТЫМ, хотя строка с остатком в родителе стояла.
                var slice = PeriodsWithin(_levels[i].Name, baseStart, baseEnd)
                    ?.FirstOrDefault(x =>
                        string.Equals(x.Label, _drill[i].Value, System.StringComparison.Ordinal));

                if (slice is { } sl && sl.Label is not null)
                {
                    baseHasPeriod = true;
                    if (sl.Start > baseStart) { baseStart = sl.Start; }
                    if (sl.End < baseEnd) { baseEnd = sl.End; }
                    continue;
                }

                if (stepMv.Count == 0)
                {
                    continue;   // перечислить нельзя и движений нет — границы взять неоткуда
                }

                baseHasPeriod = true;
                var sample = stepMv[0]["__date"] is DateTime sd ? sd : to;
                var (ps, pe) = CharacteristicKey.PeriodBounds(_levels[i].Name, sample);
                if (ps > baseStart) { baseStart = ps; }
                if (pe < baseEnd) { baseEnd = pe; }
            }

            var stepBal = baseHasPeriod ? BalanceRowsFor(basePath) : stepMv;

            Step(stepMv, stepBal, Level, 0, basePath,
                baseHasPeriod, baseStart, baseEnd, baseCross, expand: false);
        }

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
            string Label, string? BlockLabel, Dictionary<string, string> Cells)>();

        foreach (var node in nodes)
        {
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
                    if (r["__kind"] is int bk && bk != 0)
                    {
                        continue;   // расходная строка — то же движение, что и приходная: не задваиваем
                    }

                    var d = r["__date"] is DateTime dt ? dt : DateTime.MinValue;
                    var dep = r["__departure"] is DateTime dv ? (DateTime?)dv : null;
                    var val = FieldValue(r, f.Key);
                    var unk = f.Key == "cost" && CostUnknown(r);

                    bool ExistsAt(DateTime b) => d <= b && (dep is null || dep > b);
                    if (bFrom.HasValue && ExistsAt(bFrom.Value)) { openBal += val; openUnk |= unk; }
                    if (ExistsAt(bTo)) { closeBal += val; closeUnk |= unk; }
                }

                // ОБОРОТЫ — по движениям САМОЙ строки и по границам ОТЧЁТА. Границы промежутка
                // здесь не нужны: в группе промежутка других движений и нет, а обрезку по краям
                // отчёта делают те же условия, что и всегда.
                foreach (var r in mv)
                {
                    var d = r["__date"] is DateTime dt ? dt : DateTime.MinValue;
                    var kind = r["__kind"] is int k ? k : 0;          // 0 — приход (создание), 1 — расход
                    var isUser = r["__user"] is not int u || u == 1;  // служебные в обороты не идут
                    if (!isUser || d > to || (from.HasValue && d <= from.Value))
                    {
                        continue;
                    }

                    var val = FieldValue(r, f.Key);
                    var unk = f.Key == "cost" && CostUnknown(r);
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
                        var d = r["__date"] is DateTime dt ? dt : DateTime.MinValue;
                        var kind = r["__kind"] is int k ? k : 0;
                        var isUser = r["__user"] is not int u || u == 1;
                        if (!isUser || d > upTo || (from.HasValue && d <= from.Value))
                        {
                            continue;
                        }

                        var val = FieldValue(r, f.Key);
                        var unk = f.Key == "cost" && CostUnknown(r);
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
                cells));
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

            // ВСЕ ГРУППЫ ПУСТЫ — не трогаем: отчёт без единого столбца хуже отчёта с нулями
            // (так же поступает и галочка «не показывать пустые» с уровнем без строк).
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
            visible[i] = !_p.HideZeroRows || built[i].NonZero;
        }

        if (_p.HideZeroRows)
        {
            for (var i = built.Count - 1; i >= 0; i--)
            {
                if (!visible[i])
                {
                    continue;
                }

                // Предки видимой строки — ближайшие строки выше с меньшим отступом.
                var depth = built[i].Indent;
                for (var j = i - 1; j >= 0 && depth > 0; j--)
                {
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
            _allRows.Add(new ReportRow(rowIndex, b.Raw, b.Label, b.Cells, b.BlockLabel));
            _rowIndent.Add(b.Indent); // параллельно _display.Rows/_allRows — для подсветки родства
        }

        FinishRebuild();
    }

    /// <summary>
    /// ОБЩИЙ ХВОСТ ПЕРЕСБОРКИ: кэш листания, путь, извещения привязкам и отбор. Вынесен потому,
    /// что нужен ОБОИМ исходам — и обычному, и отказу по числу столбцов: путь провала при отказе
    /// уже изменился, и оставить кнопки навигации в прежнем виде значило бы запереть пользователя
    /// на пустом отчёте.
    /// </summary>
    private void FinishRebuild()
    {
        // Кэш листания по верхнему списку: значения родительского уровня и позиция текущего.
        _parentSiblings = ParentSiblings();
        _parentIndex = _drill.Count > 0
            ? _parentSiblings.IndexOf(CurrentSiblingKey())
            : -1;

        RebuildPath();
        OnPropertyChanged(nameof(View));
        OnPropertyChanged(nameof(CanGoUp));
        OnPropertyChanged(nameof(CanGoDown));
        OnPropertyChanged(nameof(LevelText));
        OnPropertyChanged(nameof(CanPagePrev));
        OnPropertyChanged(nameof(CanPageNext));
        OnPropertyChanged(nameof(PageText));
        OnPropertyChanged(nameof(PageDim));
        OnPropertyChanged(nameof(PositionText));
        OnPropertyChanged(nameof(CanMovePrev));
        OnPropertyChanged(nameof(CanMoveNext));
        ApplyFilter();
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
    /// значению: нет значения — нет и разделителя. Иначе подпись без «(н/з)» (галочка
    /// «Показывать пустые значения», см. ShowUnset) оставляла от пустого значения одну голую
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
        ? (_p.ShowUnset ? AL.Services.Lang.T("(н/з)") : string.Empty)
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
        var col = field switch
        {
            "qty" => "__qty", "mass" => "__mass", "cost" => "__cost", "work" => "__work", _ => "__sum"
        };
        var value = r[col] is null or DBNull ? 0m : Convert.ToDecimal(r[col]);
        return field == "work" && WorkPrice is { } price ? value * price : value;
    }

    /// <summary>
    /// Цена единицы труда, когда «Рв» показывается в стоимостном измерителе (иначе null —
    /// столбец остаётся временем). Читается из «Параметров системы»: там она одна на всю
    /// Систему.
    ///
    /// ВАЛЮТА. Цена труда задана В ОСНОВНОЙ ВАЛЮТЕ, а отчёт может считаться в другой — тогда
    /// её надо поделить на цену единицы валюты отчёта, ровно как это делает прибавка труда к
    /// «Стоимости» (см. workTimePrice в AccessReferenceRepository). Иначе в отчёте по доллару
    /// два часа труда по 100 рублей дали бы 200 «долларов», и рядом стояли бы два столбца в
    /// разных валютах.
    ///
    /// ЗАПИСАННЫЙ НОЛЬ — ОБЫЧНОЕ ЧИСЛО, а не «цена не задана»: так считают и «Стоимость», и
    /// сам справочник цен. Нулевая цена труда значит «труд не стоит ничего» — столбец выйдет
    /// нулевым, и это верный ответ. «Не задана» — это ПУСТО (null).
    ///
    /// КУРС НЕИЗВЕСТЕН (цена самой валюты отчёта не задана) — пересчитывать нечем, и столбец
    /// остаётся временем: показать непересчитанные деньги значило бы соврать о валюте.
    /// </summary>
    private decimal? WorkPrice
    {
        get
        {
            if (!_p.WorkInMoney || UserSettings.Current.WorkTimePrice is not { } price)
            {
                return null;
            }

            if (_p.ReportCurrencyPrice is not { } rate)
            {
                return null;
            }

            return rate == 0m ? 0m : price / rate;
        }
    }

    /// <summary>Знак неизвестной цены в ячейке «Стоимости».</summary>
    private const string Unknown = "?";

    /// <summary>
    /// Стоимость этого движения посчитать было нечем: цена не задана ни объекту, ни (в отчёте
    /// по неосновной валюте) самой валюте отчёта. Признак ставит чтение данных; столбца может
    /// не быть у таблиц, построенных прежней версией, — тогда неизвестности нет.
    /// </summary>
    private static bool CostUnknown(DataRow r)
        => r.Table.Columns.Contains("__costUnknown")
           && r["__costUnknown"] is not (null or DBNull)
           && Convert.ToInt32(r["__costUnknown"]) == 1;

    private string Format(string field, decimal v) => field switch
    {
        "qty" => v == decimal.Truncate(v) ? v.ToString("N0", CultureInfo.CurrentCulture) : v.ToString("0.####", CultureInfo.CurrentCulture),
        "mass" => v.ToString("0.####", CultureInfo.CurrentCulture),
        // Рабочее время ПОКАЗЫВАЕТСЯ ДВУМЯ знаками, как и всюду (хранится четырьмя).
        // В СТОИМОСТНОМ ИЗМЕРИТЕЛЕ это уже деньги — и вид у них денежный, как у «Номинала»
        // и «Стоимости»: иначе тысячи стояли бы без разрядов, рядом с такими же по смыслу
        // числами, набранными иначе.
        "work" => WorkPrice is null
            ? v.ToString(AL.Data.WorkTimeRule.DisplayFormat, CultureInfo.CurrentCulture)
            : v.ToString("N2", CultureInfo.CurrentCulture),
        _ => v.ToString("N2", CultureInfo.CurrentCulture)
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

    [RelayCommand]
    private void Down()
    {
        if (!CanGoDown || Selected is null)
        {
            return;
        }

        // ПРОВАЛ ЦЕЛЫМ БЛОКОМ: склейка показана одной строкой, и значений у этой строки
        // столько, сколько в блоке уровней, — записываем каждое на свой уровень.
        var start = Level;
        var last = BlockLast(start);
        var parts = Selected.RawValue.Split(PartSep);
        for (var lvl = start; lvl <= last; lvl++)
        {
            _drill.Add((DisplayName(_levels[lvl]),
                lvl - start < parts.Length ? parts[lvl - start] : string.Empty));
        }

        Rebuild();
    }

    [RelayCommand]
    private void Up()
    {
        if (!CanGoUp)
        {
            return;
        }

        // Вверх — тоже целым блоком: половина склейки уровнем не бывает.
        var back = BlockStart(_drill.Count - 1);
        while (_drill.Count > back)
        {
            _drill.RemoveAt(_drill.Count - 1);
        }

        Rebuild();
    }

    // ==================== Горячие клавиши показа строк (Ctrl+0, Ctrl+Пробел) ====================

    /// <summary>
    /// ГАЛОЧКИ ПОКАЗА ПЕРЕКЛЮЧИЛИ ИЗ ОКНА ОТЧЁТА. Слушает окно настройки: у него эти же две
    /// галочки, и они обязаны показать новое положение — переключение клавишей есть правка
    /// настройки, а не разовый взгляд. Порядок значений: «пустые», «нулевые».
    /// </summary>
    public event Action<bool, bool>? HideOptionsChanged;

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

    /// <summary>Строки с нулевыми значениями скрыты (для кнопки-переключателя в окне отчёта).</summary>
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
        HideOptionsChanged?.Invoke(_p.HideEmpty, _p.HideZeroRows);
    }

    /// <summary>Убрать/показать строки с пустым значением хотя бы в одном текстовом
    /// столбце (Ctrl+Пробел).</summary>
    [RelayCommand]
    private void ToggleHideEmpty()
    {
        _p = _p with { HideEmpty = !_p.HideEmpty };
        Rebuild();
        NotifyHideOptions();
    }

    // Листание по верхнему списку: заменяем значение последнего провала на соседнее (по порядку
    // родительского уровня) и пересобираем — на нижнем уровне видно следующий/предыдущий пункт.
    [RelayCommand]
    private void PagePrev() => PageBy(-1);

    [RelayCommand]
    private void PageNext() => PageBy(1);

    private void PageBy(int step)
    {
        if (_drill.Count == 0 || _parentIndex < 0)
        {
            return;
        }

        var target = _parentIndex + step;
        if (target < 0 || target >= _parentSiblings.Count)
        {
            return;
        }

        // Курсор занятости на время пересборки (по клику ◄/►): гаснет, как только отрисовано.
        UiBusy.UntilRendered();

        // Сосед — строка блока целиком: раскладываем её значения по уровням блока.
        var last = _drill.Count - 1;
        var start = BlockStart(last);
        var parts = _parentSiblings[target].Split(PartSep);
        for (var i = start; i <= last; i++)
        {
            _drill[i] = (_drill[i].Name, i - start < parts.Length ? parts[i - start] : string.Empty);
        }

        Rebuild();
    }

    public void GoToLevel(int level)
    {
        if (level < 0 || level > _drill.Count)
        {
            return;
        }

        // ЩЕЛЧОК ПО ЗВЕНУ, НА КОТОРОМ И СТОИМ, — НИЧЕГО НЕ ДЕЛАЕТ. Убирать из пути нечего, а
        // пересборка тут не безобидна: строки создаются заново, выбранная строка теряется
        // (выделение уходит на первую), таблица прокручивается к началу, и в форме сбивается
        // запись — за щелчок, который ничего не менял.
        if (level == _drill.Count)
        {
            return;
        }

        // ГРАНИЦА БЛОКА: щёлкнув по звену пути, попавшему внутрь склейки, возвращаемся к её
        // началу — остановиться на половине блока нельзя, он показывается одной строкой.
        if (level > 0 && level < _levels.Count && BlockStart(level) != level)
        {
            level = BlockStart(level);
        }

        while (_drill.Count > level)
        {
            _drill.RemoveAt(_drill.Count - 1);
        }

        Rebuild();
    }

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
        IReadOnlyDictionary<string, string> cells, string? blockLabel = null)
    {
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
}
