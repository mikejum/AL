
namespace AL.Data;

/// <summary>
/// «ТРАССИРОВКА» – ОБРАЗЕЦ УНИВЕРСАЛЬНОГО ОТЧЁТА (решение пользователя, 11.10.2026): обход объектной иерархии НАЗАД от
/// корня по правилам ДЛЯ ТИПОВ СВЯЗЕЙ (а; классификатор связей, 12.10.2026 – прежде по номерам операций), поиск узлов
/// по условиям (б), числа в доле корня (в). Делается отдельно от прежних
/// отчётов – их обходы не трогаются (они будут удалены целиком, когда «Трассировка» будет готова).
/// </summary>
public enum TraceWay
{
    /// <summary>Тот же объект: уровня не образует, строки не даёт (если не находка); глубины не тратит.</summary>
    Through,

    /// <summary>«Забрать данные и пройти»: узел – в отчёт (если отвечает условиям забора), обход идёт дальше.</summary>
    Node,

    /// <summary>«Забрать данные и остановиться»: узел – в отчёт (если отвечает условиям забора), дальше не идём.</summary>
    Stop,

    /// <summary>«Пройти» (17.10.2026): узел в отчёт не берётся, обход идёт дальше.</summary>
    Pass,

    /// <summary>«Остановиться» (17.10.2026): узел в отчёт не берётся, дальше не идём.</summary>
    Halt,
}

/// <summary>Свойства способа прохода (решение пользователя, 17.10.2026).</summary>
public static class TraceWays
{
    /// <summary>Способ берёт узел в отчёт (при условиях забора – если они выполнены).</summary>
    public static bool Takes(this TraceWay w) => w is TraceWay.Node or TraceWay.Stop or TraceWay.Through;

    /// <summary>Способ ведёт обход дальше.</summary>
    public static bool Continues(this TraceWay w) => w is TraceWay.Node or TraceWay.Pass or TraceWay.Through;
}

/// <summary>
/// КЛЮЧ ПРАВИЛА ОБХОДА – ОПЕРАЦИЯ, СОЗДАВШАЯ ОБЪЕКТ, И ТИП СВЯЗИ (решение пользователя, 14.10.2026): пользователь задаёт правила по
/// операциям, Система – работает со своей классификацией. Одна операция даёт разные связи («Разрезать» элементарного и
/// составного), один тип связи – разные операции («Доля» – «Разрезать» и «Разделить»), поэтому ключ – сочетание.
/// Все сделки – операция 11.
/// </summary>
public readonly record struct TraceRuleKey(int Operation, LinkKind Kind, int Variant = 0)
{
    /// <summary>
    /// ВАРИАНТ СВЯЗИ «АКТУАЛИЗАЦИЯ» – НЕОБЯЗАТЕЛЬСТВО (решение пользователя, 16.10.2026): исполнен план без контрагента («Добавить»
    /// будущим моментом); 0 – обязательство (план с контрагентом). Прочим связям вариант не нужен.
    /// </summary>
    public const int NonObligation = 1;

    /// <summary>
    /// СЛУЖЕБНЫЕ СТРОКИ ПРАВИЛ (решение пользователя, 17.10.2026): «Корень» – выбранный объект; концы ветви вниз – объект без предков
    /// («Добавить», «Получить от чужого», «Отменить»); концы ветви вверх – объект, выбывший без преемника («Удалить», «Потребить»,
    /// «Передать»). Тип связи у них – Unknown, вид строки – вариант.
    /// </summary>
    public static readonly TraceRuleKey Root = new(0, LinkKind.Unknown, 300);

    public static TraceRuleKey Boundary(LinkBoundary b) => new(0, LinkKind.Unknown, 200 + (int)b);

    public static TraceRuleKey Departure(int operation) => new(operation, LinkKind.Unknown, 400);

    public static TraceRuleKey Of(int operation, LinkKind kind, int variant = 0)
        => new(operation, kind, variant);

    // Ключ сохранённого правила; без варианта – прежний вид (сохранённые отчёты читаются).
    public override string ToString() => Variant == 0 ? $"{Operation}:{Kind}" : $"{Operation}:{Kind}:{Variant}";
}

/// <summary>
/// СТРОКИ ТАБЛИЦЫ «ПРАВИЛА ОБХОДА» – ВСЕ СОЧЕТАНИЯ «ОПЕРАЦИЯ × ВАРИАНТ», которые знает классификатор связей
/// (AccessReferenceRepository.Links.cs), порядком номеров операций. Операций без предков («Добавить», получение от чужого,
/// «Отменить») в списке нет (решение пользователя, 14.10.2026): дальше пути нет, выбирать нечего.
/// </summary>
public static class TraceOperations
{
    /// <param name="Actions">ДЕЙСТВИЯ, СОЗДАЮЩИЕ ОБЪЕКТ ЭТОЙ ОПЕРАЦИЕЙ (решение пользователя, 15.10.2026) – столбец «Действие» окна правил: какие
    /// пункты списка кнопки «1. Объекты» (и служебные шаги Системы) пишут эту операцию.</param>
    /// <param name="Scope">0 – оба направления; 1 – только вниз (концы ветви без предков); 2 – только вверх (выбытие).</param>
    /// <param name="Choices">0 – все четыре способа; 1 – корень (без «Остановиться»); 2 – конец ветви («Забрать данные и
    /// остановиться», «Остановиться»).</param>
    public sealed record Row(int Operation, LinkKind? Kind, string Caption, bool StopByDefault = false, string Actions = "", int Variant = 0,
        int Scope = 0, int Choices = 0, TraceRuleKey? FixedKey = null)
    {
        public TraceRuleKey Key => FixedKey ?? TraceRuleKey.Of(Operation, Kind ?? LinkKind.Unknown, Variant);

        public bool IsRoot => FixedKey == TraceRuleKey.Root;
    }

    public static readonly IReadOnlyList<Row> All = new Row[]
    {
        // КОРЕНЬ (решение пользователя, 17.10.2026): «Забрать данные и остановиться» – данные только выбранного объекта, прочие строки притушены.
        new(0, null, "Корень", Actions: "Выбранный объект", Choices: 1, FixedKey: TraceRuleKey.Root),
        // КОНЦЫ ВЕТВИ ВНИЗ – объекты без предков (17.10.2026): забрать либо нет; при обходе вверх притушены.
        new(1, null, "Добавить", true, "Добавить (Пл.+)", Scope: 1, Choices: 2, FixedKey: TraceRuleKey.Boundary(LinkBoundary.Added)),
        new(AL.Services.OperationVerbs.Transfer, null, "Получить от чужого", true, "Получить, Обменять, Взять в долг", Scope: 1, Choices: 2,
            FixedKey: TraceRuleKey.Boundary(LinkBoundary.Received)),
        new(17, null, "Отменить", true, "Отменить операцию (восстановленные объекты)", Scope: 1, Choices: 2,
            FixedKey: TraceRuleKey.Boundary(LinkBoundary.Undone)),
        new(2, LinkKind.Assembly, "Собрать", Actions: "Собрать в целое; Разобрать/Вынуть (остаток пересобирается служебно)"),
        new(3, LinkKind.Share, "Разрезать элементарный",
            Actions: "Разрезать на части; любое действие, берущее часть нештучного объекта (служебное разрезание)"),
        new(3, LinkKind.CompositePiece, "Разрезать составной", true, "Разрезать на части"),
        new(3, LinkKind.HeapTerm, "Разрезать кучу из нескольких партий",
            Actions: "Разрезать на части; любое действие, берущее часть кучи (служебное разрезание)"),
        new(4, LinkKind.Share, "Разделить",
            Actions: "Разделить по количеству; любое действие, берущее часть штук (служебное разделение)"),
        new(4, LinkKind.HeapTerm, "Разделить кучу из нескольких партий",
            Actions: "Разделить по количеству; любое действие, берущее часть штук (служебное разделение)"),
        new(5, LinkKind.PreviousSelf, "Разобрать", Actions: "Разобрать/Вынуть"),
        new(6, LinkKind.Melt, "Сплавить", Actions: "Расплавить/Смешать (несколько объектов либо куча составных)"),
        new(7, LinkKind.Melt, "Расплавить", Actions: "Расплавить/Смешать (один составной объект)"),
        new(8, LinkKind.Extraction, "Разложить", true, "Разложить на вещества"),
        new(9, LinkKind.Continuation, "Изменить",
            Actions: "Изменить (Пл.+); Переместить; служебные изменения (резерв, Труд в сделках и при потреблении)"),
        // Актуализация – только положительного плана (решение пользователя, 14.10.2026): остаток – изъятие части («Разделить»,
        // «Разрезать»; и у отрицательного плана – с 14.10.2026), отдельной строки нет. Обязательства и необязательства (план без
        // контрагента) – разными строками (решение пользователя, 16.10.2026).
        new(10, LinkKind.PlanFulfilment, "Актуализировать обязательства", true, "Актуализировать"),
        new(10, LinkKind.PlanFulfilment, "Актуализировать необязательства", true, "Актуализировать", TraceRuleKey.NonObligation),
        new(AL.Services.OperationVerbs.Transfer, LinkKind.Continuation, "Получить от своего",
            Actions: "Передать/Получить между своими"),
        // ВЫБЫТИЕ – не строкой операции (14.10.2026), а концом ветви вверх – строки в конце таблицы (17.10.2026).
        // Строки «Отработать» (15) нет (решение пользователя, 16.10.2026): её писало прежнее «Отработать самому», которого нет в меню; труд с
        // 15.10.2026 начисляет «Начислить труд» (34), прежние записи не учитываются – база будет очищена.
        new(20, LinkKind.HeapTerm, "Авто-соединить", Actions: "Любое действие, создающее объекты"),
        new(OperationLabor.Operation, LinkKind.Continuation, "Начислить труд",
            Actions: "Выполнить работу; строка «Работа выполнена» любого действия (служебно)"),
        // ВЫБЫТИЕ – концы ветви вверх (решение пользователя, 17.10.2026): забрать выбывший объект либо нет; при обходе вниз притушены.
        new(14, null, "Удалить", true, "Удалить (Пл.–)", Scope: 2, Choices: 2, FixedKey: TraceRuleKey.Departure(14)),
        new(33, null, "Потребить", true, "Потребить", Scope: 2, Choices: 2, FixedKey: TraceRuleKey.Departure(33)),
        new(AL.Services.OperationVerbs.Transfer, null, "Передать", true, "Передать, Обменять, Дать в долг", Scope: 2, Choices: 2,
            FixedKey: TraceRuleKey.Departure(AL.Services.OperationVerbs.Transfer)),
    };

    /// <summary>Правила по типам связей (тесты сверки с прежними отчётами): всякая операция данного типа – тем же способом.</summary>
    public static Dictionary<TraceRuleKey, TraceWay> ByKind(IReadOnlyDictionary<LinkKind, TraceWay> ways)
        => All.Where(r => r.Kind is { } k && ways.ContainsKey(k))
            .ToDictionary(r => r.Key, r => ways[r.Kind!.Value]);
}

/// <summary>
/// Условие «б) Что ищем»: поле и значения – подходит любое из них. Свойство дерева (как в «Остатках и оборотах») – ключом
/// <paramref name="Key"/>, значение узла считает общий кусок (CharacteristicFiller, 13.10.2026); своё свойство «Трассировки»
/// («Тип связи», «Начало ветви») – именем <paramref name="Field"/>. Прежние имена свойств узла («Название»,
/// «Фт», «Сч», «Вщ», «Пл», «Владелец», «Действие») обход переводит в ключи сам (TraceKeys.Legacy).
/// </summary>
public sealed record TraceCondition(string Field, IReadOnlyList<string> Values, CharacteristicKey? Key = null)
{
    /// <summary>Группа «или» (13.10.2026): условия одной группы – «и», группы между собой – «или».</summary>
    public int Group { get; init; }

    /// <summary>УСЛОВИЕ «НЕ» (решение пользователя, 18.10.2026): выполнено, когда значение узла НЕ среди значений условия.</summary>
    public bool Negated { get; init; }

    /// <summary>Условия выполнены: хотя бы одна группа – целиком (нет условий – истина).</summary>
    public static bool Holds(IReadOnlyCollection<TraceCondition> conditions, Func<TraceCondition, bool> one)
        => conditions.Count == 0 || conditions.GroupBy(c => c.Group).Any(g => g.All(one));
}

/// <summary>Ключи свойств «Трассировки».</summary>
public static class TraceKeys
{
    /// <summary>Прежнее имя свойства узла – ключ свойства дерева (null – своё свойство обхода).</summary>
    public static CharacteristicKey? Legacy(string field) => field switch
    {
        "Название" => new CharacteristicKey("Объект", "Название"),
        "Фт" or "Сч" or "Вщ" or "Пл" => new CharacteristicKey("Объект", field),
        "Владелец" => new CharacteristicKey("Субъект", "Имя"),
        "Действие" => new CharacteristicKey(OperationAction.Category, OperationAction.Field),
        _ => null,
    };
}

/// <summary>Запрос «Трассировки».</summary>
public sealed record TraceRequest(
    int RootId,
    bool HeapUnit,
    IReadOnlyDictionary<TraceRuleKey, TraceWay> Rules,
    int MaxDepth,
    IReadOnlyList<TraceCondition> Conditions,
    bool Shares,
    bool SeveralProportional,
    bool ShowNotFound,
    // СВОЙСТВА ДЛЯ ВЫВОДА (уровни строк), сверх условий: их значения у узлов – в TraceNode.Props (13.10.2026).
    IReadOnlyList<CharacteristicKey>? Characteristics = null,
    // ОТМЕНА ПО ESCAPE (решение пользователя, 14.10.2026): спрашивается на каждом узле; да – обход прерывается OperationCanceledException
    // (сообщение – EscapeCancel.Reason, как у «Себестоимости» «Остатков и оборотов»).
    Func<bool>? Cancelled = null,
    // НАПРАВЛЕНИЕ ОБХОДА (решение пользователя, 14.10.2026): false – вниз (в прошлое, к предкам), true – вверх (в будущее, к потомкам).
    // Рёбра те же (классификатор связей), только обращённые; правила, условия и прочее – одинаковы.
    bool Upward = false,
    // ЧТО ПРОСЛЕЖИВАЕМ (решение пользователя, 16.10.2026; «Модель AL», Ф18.10, Т2): false – вещество (доля корня), true – труд: величина
    // узла – часы Пв корня, рёбра – и вещественные, и трудовые (пары «орудие → предмет» актов 34).
    bool Labor = false,
    // ДОПОЛНИТЕЛЬНЫЕ УСЛОВИЯ ОСТАНОВА (решение пользователя, 17.10.2026): узел им отвечает – дальше не идём. null – прежнее поведение (тесты
    // сверки): условия забора и останавливают («находка закрывает ветвь»); список (и пустой) – условия забора лишь забирают данные.
    IReadOnlyList<TraceCondition>? StopConditions = null,
    // ПРАВИЛО КОРНЯ (строка «Корень», 17.10.2026); null – прежнее: корень забирается только по условиям, обход идёт дальше.
    TraceWay? RootWay = null,
    // ТЕКУЩИЙ СУБЪЕКТ (17.10.2026): его объект-субъект – всегда остановка (кроме корня).
    int? CurrentSubjectId = null,
    // ОСТАНАВЛИВАТЬ ОБХОД ПОСЛЕ ЗАБОРА ДАННЫХ (решение пользователя, 18.10.2026; галочка окна «Данные»): забранный узел – и останов, как по
    // условию останова; условий останова тогда нет.
    bool StopAfterTake = false,
    // ФОРМУЛЫ УСЛОВИЙ (18.10.2026): заданы – условия забора (останова) сочетаются формулой над их номерами, группы «и/или» не действуют.
    TraceFormula? Formula = null,
    TraceFormula? StopFormula = null,
    // ВЕЛИЧИНЫ СРАВНЕНИЙ ФОРМУЛ (18.10.2026): единицы и параметры окна «Данные»; null – основные единицы, параметры по умолчанию.
    TraceOperandSettings? OperandSettings = null,
    // ВЕКТОР ТРУДОВОЙ СВЯЗИ (решение пользователя, 18.10.2026; при Labor): false – «Орудие – предмет» (от орудия к его предметам), true – «Предмет –
    // орудие». Направление обхода (Upward) – хронология, вектор – отдельно.
    bool LaborToTools = false,
    // «ОТСЛЕЖИВАТЬ ПО ВСЕМ НАПРАВЛЕНИЯМ ДО ВЫБРАННОГО ОБЪЕКТА» (решение пользователя, 22.10.2026): выбранный объект задаёт лишь момент
    // (появление его версии), направление – по какую сторону от момента обходить (вниз – до него включительно, вверх – от него включительно);
    // внутри промежутка обход идёт по связям в обе стороны – к предкам и к потомкам, у трудовых – тем же вектором. Каждый объект – раз.
    bool AllDirections = false,
    // ГРАНИЦА ОБХОДА ВНИЗ (решение пользователя, 25.10.2026): дата-время панели «1. Объекты»; null – текущий момент.
    DateTime? Moment = null,
    IReadOnlyList<string>? RelationRoles = null);

internal static class TraceRelations
{
    public const int Mode = 3;
    public const string SubjectRequiredMessage = "Для обхода по отношениям выберите объект-субъект.";

    public static bool IsRole(string? category) => category is CharacteristicKey.SenderCategory
        or CharacteristicKey.ReceiverCategory or CharacteristicKey.ConsumerCategory;

    public static IReadOnlyList<string> RolesOf(IEnumerable<TraceCondition> conditions)
        => conditions.Select(c => c.Key?.Category).OfType<string>().Where(IsRole).Distinct().ToList();
}

/// <summary>
/// ВЕЛИЧИНЫ СРАВНЕНИЙ ФОРМУЛЫ (решение пользователя, 18.10.2026): единицы – выбранные в окне «Данные» (делители: основных единиц в одной
/// выбранной), параметры без цифры («Ст», «Ов», «Пв») – как там же выбрано; стоимость – в деньгах отчёта.
/// </summary>
public sealed record TraceOperandSettings(
    IReadOnlyDictionary<int, decimal>? Ratios = null,
    decimal SpentRatio = 1m,
    decimal ConsumedRatio = 1m,
    bool SpentGain = false,
    bool ConsumedGain = false,
    bool CostNow = false,
    bool Residual = false,
    string? MainCurrency = null,
    Func<DateTime, decimal?>? StandardPrice = null);

/// <summary>Узел обхода: объект, операция, которой он получен, его величины и доля корня в нём.</summary>
public sealed class TraceNode
{
    public int ObjectId { get; init; }

    /// <summary>Запись «Справочника объектов» (название).</summary>
    public int ObjRef { get; init; }

    public DateTime Created { get; init; }

    /// <summary>Создание операции-создателя: 0 – пользовательская, 1 – служебная.</summary>
    public int Creation { get; init; }

    public DateTime? Departed { get; init; }

    public bool Obligation { get; init; }

    public double? Work { get; init; }

    /// <summary>Накопители Труда узла – «Потребленное время» (Пв) и «Отработанное время» (Ов) (решение пользователя, 14.10.2026).</summary>
    public Labor Labor { get; init; }

    /// <summary>Прирост Пв и Ов в операции, создавшей узел (построчные операции – «Стало» минус «Было»; прочие – ноль; 17.10.2026).</summary>
    public Labor LaborGain { get; init; }

    public bool Reserved { get; init; }

    public string Name { get; init; } = string.Empty;

    public string Subject { get; init; } = string.Empty;

    /// <summary>Номер операции, которой объект получен (0 – не найдена).</summary>
    public int Operation { get; set; }

    /// <summary>Ключ операции, которой объект получен (0 – не найдена): по ней читается «Действие» её блока.</summary>
    public int OperationId { get; init; }

    /// <summary>Действие блока этой операции («Передать/Получить», «Разложить на вещества»…).</summary>
    public string Action { get; init; } = string.Empty;

    /// <summary>Связь, которой к узлу пришли от потомка (у корня – null).</summary>
    public LinkKind? Link { get; init; }

    /// <summary>Граница: почему у узла нет предков (None – предки есть).</summary>
    public LinkBoundary Boundary { get; init; }

    /// <summary>Отправитель (у границы «получен»): от кого объект пришёл; 0 – не записан.</summary>
    public int SenderId { get; init; }

    public int Format { get; init; }

    public bool Composite { get; init; }

    public bool Complex { get; init; }

    public bool Planned { get; init; }

    /// <summary>Собственные величины объекта.</summary>
    public Amounts Own { get; init; }

    /// <summary>Доля корня в объекте (null – неизвестна, «?»).</summary>
    public double? Share { get; set; }   // set – обход «труд» вверх считает часы в самом узле (16.10.2026)

    /// <summary>
    /// ДОЛЯ ВЫБРАННОГО ОБЪЕКТА В ТРУДЕ УЗЛА (решения пользователя, 25.10.2026): при трудовых связях и «Брать долю…» – Пв и Ов узла, пришедшие от
    /// выбранного объекта (общая величина); null – доли нет, Ов и Пв узла умножаются на <see cref="Share"/>, как прежде.
    /// </summary>
    public Labor? RootLabor { get; set; }

    /// <summary>То же – полученное в операции, которой узел создан (прирост; у непострочных операций – ноль).</summary>
    public Labor RootLaborGain { get; set; }

    /// <summary>
    /// ДРУГАЯ СТОРОНА АКТА (решение пользователя, 26.10.2026): при трудовых связях измеритель один – часы акта, Ов у орудия и Пв у предмета.
    /// Узел за трудовой связью стоит по другую сторону вектора, чем выбранный объект, – его часы в другом накопителе: столбец Ов
    /// («Орудие 🡪 Предмет») у него берёт Пв, столбец Пв («Предмет 🡨 Орудие») – Ов. У выбранного объекта и связанного с ним вещественно – свой.
    /// </summary>
    public bool OtherSide { get; set; }

    /// <summary>Ов узла для итога: доля выбранного объекта (при трудовых связях) либо Ов × доля узла; доли нет – null («?»).</summary>
    public double? SpentShown(bool gain) => OtherSide ? OwnConsumed(gain) : OwnSpent(gain);

    /// <summary>Пв узла для итога – как <see cref="SpentShown"/>.</summary>
    public double? ConsumedShown(bool gain) => OtherSide ? OwnSpent(gain) : OwnConsumed(gain);

    private double? OwnSpent(bool gain)
        => RootLabor is Labor r ? (gain ? RootLaborGain.Spent : r.Spent)
            : Share is double k ? (gain ? LaborGain.Spent : Labor.Spent) * k : null;

    private double? OwnConsumed(bool gain)
        => RootLabor is Labor r ? (gain ? RootLaborGain.Consumed : r.Consumed)
            : Share is double k ? (gain ? LaborGain.Consumed : Labor.Consumed) * k : null;

    /// <summary>«Трудовой результат» (Пв − Ов) узла для итога.</summary>
    public double? WorkShown
        => RootLabor is Labor r ? r.Work : Share is double k ? Labor.Work * k : null;

    /// <summary>Узел отвечает условиям «б»: находка.</summary>
    public bool IsFind { get; set; }

    /// <summary>Строка итога «[Определить невозможно]» (17.10.2026) либо, в прежнем поведении, ветвь без находки – причина.</summary>
    public string? NotFound { get; set; }

    /// <summary>
    /// ОПРЕДЕЛИТЬ НЕВОЗМОЖНО (решения пользователя, 17.10.2026): за узлом искомое не установить – утеряна или неизвестна структура (кусок
    /// разрезанного составного, составной добавлен или получен от чужого), предел глубины, цикл, нет операции-создателя. Причина; null – нет.
    /// </summary>
    public string? Impossible { get; set; }

    /// <summary>У строки итога «[Определить невозможно]» – узел дерева, о котором она.</summary>
    public TraceNode? ImpossibleOf { get; init; }

    /// <summary>Путь от корня: названия узлов через «←».</summary>
    public string Path { get; init; } = string.Empty;

    /// <summary>Значения свойств дерева у узла: ключ – CharacteristicKey.ColumnKey (общий кусок с «Остатками и оборотами»).</summary>
    public Dictionary<string, string> Props { get; set; } = new();

    public List<TraceNode> Children { get; } = new();
}

/// <summary>Итог: дерево пути и перечень находок (и ветвей без находки, если их показывают).</summary>
/// <remarks>
/// <see cref="Visited"/> – ВСЕ посещённые узлы с долей корня, и пройденные «насквозь» (сбор по пути: записи журнала «Амортизация»
/// висят на промежуточных версиях объекта, 12.10.2026). Вещественные доли учитываются по путям;
/// при трудовых связях повторяется лишь отличающийся контекст обхода, а вклад версии в каждый накопитель берётся один раз.
/// </remarks>
public sealed record TraceResult(TraceNode? Root, IReadOnlyList<TraceNode> Finds)
{
    public IReadOnlyList<(int ObjectId, double? Share)> Visited { get; init; } = Array.Empty<(int, double?)>();

    /// <summary>Сообщения Системы о случаях «определить невозможно» (предел глубины, цикл, нет операции-создателя; 17.10.2026).</summary>
    public IReadOnlyList<string> Messages { get; init; } = Array.Empty<string>();
}

