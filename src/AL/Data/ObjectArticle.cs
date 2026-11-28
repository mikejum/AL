
namespace AL.Data;

/// <summary>
/// ПОЛЕ «СТАТЬЯ» НАЗВАНИЯ (решения пользователя, 16.10.2026; прежде «Статья баланса» вычислялась при каждом чтении – отбор по ней
/// был долгим). Число в «СПРАВОЧНИКЕ ОБЪЕКТОВ» – одно на название (17.10.2026: 16.10 по ошибке легло в «Объекты»; служебный столбец,
/// как «Фт»). ПЛАНОВЫЙ ОБЪЕКТ – «Нельзя использовать» при показе (в базу не пишется), прочие – статья своего названия. События
/// (резерв, начисление труда) и выбор в «Свойствах объектов» меняют статью ВСЕГО НАЗВАНИЯ; наследование – только у названия со статьёй
/// «Запасы»; поступление статью названия не трогает. Пишется общим шагом фиксации транзакции (AccessReferenceRepository.Article.cs):
/// • неизменные – по формату и группе субъекта: объект-субъект своего – «Потребители»,
///   работника – «Работники», абстрактный – «Нематериальные активы», денежный – «Денежные средства» (22.10.2026); выбором не меняются;
/// • выбор в «Свойствах объектов» (словарь «Ст» в форме и окне записи: «Запасы», «Орудия труда», «Предметы труда», «Товары»;
///   17.10.2026, прежде – в «Изменить», там теперь только просмотр);
/// • резервирование: необязательством – «Орудия труда», обязательством перед «чужим» или работником – «Товары» (своему – прежняя, 22.10.2026) (снятие резерва статью не меняет);
/// • начисление Ов (операция «Начислить труд») – «Орудия труда», если среди предметов акта есть вещь, иначе (одни люди) – «Орудия
///   потребления»; начисление Пв, кроме блоков «Добавить» и получения, у незарезервированного – «Предметы труда» (орудие остаётся
///   орудием – решение пользователя). ПЕРЕНОС ТРУДА актом «Начислить труд» (обмен, обязательство, потребление, зарплата) статей не
///   ставит (22.10.2026);
/// • продажа – отдано «чужому» или работнику в «Передать»/«Обменять» (сейчас либо обязательством отдать) – «Товары»; потребление (и
///   безвозмездное получение работником) – «Предметы потребления» (22.10.2026);
/// • название со статьёй «Запасы» наследует старшую статью исходных (разделение, изменение, объединение; старшинство: Орудия
///   труда, Товары, Предметы, Запасы); поступление («Добавить», сделки, актуализация) статью названия не меняет.
/// Показывается значком: отбор «Ст» списков, «Изменить» (просмотр), «Свойства объектов» (столбец «Ст», правка – в форме и окне записи); «Статья баланса» отчётов и «Свойств» – это поле.
/// </summary>
public static class ObjectArticle
{
    public const string Table = "Справочник объектов";

    /// <summary>Столбец «Справочника объектов».</summary>
    public const string Column = "Статья";

    /// <summary>Сокращение в отборе и в «Изменить».</summary>
    public const string ShortName = "Сб";   // прежде «Ст» (решение пользователя, 19.10.2026: «Ст» – стоимость)

    public const int Stocks = 0;
    public const int Consumers = 1;
    public const int Tools = 2;
    public const int Workers = 3;
    public const int LabourSubjects = 4;
    public const int Goods = 5;
    public const int Intangibles = 6;
    public const int Impossible = 7;

    /// <summary>Орудие, приложенное к человеку – своему или работнику (решение пользователя, 22.10.2026).</summary>
    public const int ConsumptionTools = 8;

    /// <summary>Потреблённое – попросту пища (решение пользователя, 22.10.2026).</summary>
    public const int ConsumptionSubjects = 9;

    /// <summary>Деньги – ни орудия, ни предметы: особая статья, выбором не меняется (решение пользователя, 22.10.2026).</summary>
    public const int Money = 10;

    /// <summary>Все коды по порядку (словарь, отбор).</summary>
    public static readonly IReadOnlyList<int> All = new[]
    {
        Stocks, Consumers, Tools, Workers, LabourSubjects, Goods, Intangibles, Impossible, ConsumptionTools, ConsumptionSubjects, Money
    };

    /// <summary>
    /// ПОРЯДОК ПОКАЗА (словари, отбор «Сб»; решения пользователя, 16.10.2026, 22.10.2026): Орудия труда, Орудия потребления, Работники,
    /// Товары, Предметы труда, Предметы потребления, Запасы, Денежные средства, Потребители, Нематериальные активы, Нельзя использовать.
    /// </summary>
    public static readonly IReadOnlyList<int> Order = new[]
    {
        Tools, ConsumptionTools, Workers, Goods, LabourSubjects, ConsumptionSubjects, Stocks, Money, Consumers, Intangibles, Impossible
    };

    /// <summary>
    /// ТОЛЬКО ОТБОР «Сб» (решение пользователя, 22.10.2026): «Все предметы» – статьи 4 и 9 вместе; статьёй названия
    /// не бывает (в All его нет). Им отбирает «Потребить».
    /// </summary>
    public const int LabourOrConsumptionSubjects = 100;

    /// <summary>Пункты отбора «Сб» – порядок показа, «Все предметы» – сразу за «Предметами потребления».</summary>
    public static readonly IReadOnlyList<int> FilterOrder =
        Order.SelectMany(c => c == ConsumptionSubjects ? new[] { c, LabourOrConsumptionSubjects } : new[] { c }).ToArray();

    /// <summary>Значения, которые можно выбрать в «Свойствах объектов» (решения пользователя, 16.10.2026, 22.10.2026).</summary>
    public static readonly IReadOnlyList<int> Editable = new[] { Tools, ConsumptionTools, Goods, LabourSubjects, ConsumptionSubjects, Stocks };

    /// <summary>Неизменные значения: их задают формат, группа субъекта и плановость – выбор заперт.</summary>
    public static bool IsLocked(int code) => code is Consumers or Workers or Intangibles or Impossible or Money;

    /// <summary>Орудие – труда либо потребления: «Предметом труда» такое название не становится.</summary>
    public static bool IsTool(int code) => code is Tools or ConsumptionTools;

    /// <summary>Слово значения – оно же значение «Статьи баланса» в отчётах.</summary>
    public static string WordOf(int code) => code switch
    {
        Consumers => ObjectUsage.Consumers,
        Tools => ObjectUsage.Tools,
        Workers => ObjectUsage.Workers,
        LabourSubjects => ObjectUsage.LabourSubjects,
        Goods => ObjectUsage.Goods,
        Intangibles => ObjectUsage.Intangibles,
        Impossible => ObjectUsage.Impossible,
        ConsumptionTools => ObjectUsage.ConsumptionTools,
        ConsumptionSubjects => ObjectUsage.ConsumptionSubjects,
        Money => ObjectUsage.Money,
        LabourOrConsumptionSubjects => ObjectUsage.LabourOrConsumptionSubjects,
        _ => ObjectUsage.Stocks
    };

    /// <summary>Код из значения поля (пусто – «Запасы»).</summary>
    public static int CodeOf(object? value)
        => value is null or DBNull ? Stocks : Convert.ToInt32(value) is var v && All.Contains(v) ? v : Stocks;

    /// <summary>
    /// ОБЪЕДИНЕНИЕ РАЗНЫХ СТАТЕЙ – СТАРШАЯ (решения пользователя, 16.10.2026, 22.10.2026): Орудия труда, Орудия потребления, Товары, Предметы труда, Предметы потребления, Запасы. Прочие
    /// (неизменные) в объединение не попадают – у итога они свои; встретились – считаются запасами.
    /// </summary>
    public static int Merge(IEnumerable<int> codes)
    {
        var set = codes.ToHashSet();
        return set.Contains(Tools) ? Tools
            : set.Contains(ConsumptionTools) ? ConsumptionTools
            : set.Contains(Goods) ? Goods
            : set.Contains(LabourSubjects) ? LabourSubjects
            : set.Contains(ConsumptionSubjects) ? ConsumptionSubjects
            : Stocks;
    }

    /// <summary>Статья объекта: плановый – «Нельзя использовать», иначе – статья названия.</summary>
    public static int Effective(bool planned, int nameCode) => planned ? Impossible : nameCode;

    /// <summary>
    /// Условие отбора по коду: объект – <paramref name="objectAlias"/> («Объекты»), его название – <paramref name="nameAlias"/>
    /// («Справочник объектов»). «Нельзя использовать» – плановые; прочие – фактические с этой статьёй названия (пусто – «Запасы»).
    /// </summary>
    public static string WhereSql(int code, string objectAlias = "o", string nameAlias = "so")
    {
        var planned = $"{objectAlias}.[Плановый] = True";
        if (code == Impossible)
        {
            return planned;
        }

        var name = code == LabourOrConsumptionSubjects
            ? $"{nameAlias}.[{Column}] IN ({LabourSubjects}, {ConsumptionSubjects})"
            : code == Stocks
            ? $"({nameAlias}.[{Column}] = 0 OR {nameAlias}.[{Column}] IS NULL)"
            : $"{nameAlias}.[{Column}] = {code}";
        return $"(({objectAlias}.[Плановый] = False OR {objectAlias}.[Плановый] IS NULL) AND {name})";
    }
}
