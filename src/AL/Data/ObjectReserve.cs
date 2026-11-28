
namespace AL.Data;

/// <summary>
/// РЕЗЕРВИРОВАНИЕ ОБЪЕКТОВ (решение пользователя, 12.09.2026). Поле «Зарезервировано» («Рз») в
/// таблице «Объекты» хранит ВЗАИМНУЮ ССЫЛКУ двух объектов:
/// • РЕЗЕРВ — объект (фактический или плановый), отложенный под замысел;
/// • ОСНОВАНИЕ — отрицательный плановый объект: необязательство (будущее «Удалить») либо
///   обязательство отдать (плановая передача, обмен, одалживание).
/// Каждая половина ссылается на ключ другой; пусто или 0 — «Свободно».
///
/// ПОЛЬЗОВАТЕЛЮ ВИДНЫ ТОЛЬКО ДВА ЗНАЧЕНИЯ — «Свободно» и «Зарезервировано»: сам ключ нигде не
/// показывается, он нужен переходу «Посмотреть резерв» и снятию резерва.
///
/// РЕЗЕРВ УСЛОВНО СЧИТАЕТСЯ СВОЙСТВОМ: одноимённые объекты с разным резервом — разные объекты.
/// Отсюда правило: ЗАРЕЗЕРВИРОВАННЫЕ НЕ АВТО-СОЕДИНЯЮТСЯ (решение пользователя, 12.09.2026), и
/// в базе становится возможной пара живых тёзок — свободный и зарезервированный.
///
/// РЕЗЕРВ НЕ ВПИСЫВАЕТСЯ В ЖИВУЩИЙ ОБЪЕКТ (решение пользователя): он появляется вместе с новым
/// объектом — прежний выбывает, вместо него встаёт такой же с заполненным «Рз» (авто-изменение),
/// а при резервировании части объект сперва делится (авто-разрезание). Снимается резерв тем же
/// порядком. Простой записью в поле обходятся только две вещи: дописывание второй половины
/// ссылки сразу после рождения обеих (ключ известен лишь после вставки) и ПЕРЕНАПРАВЛЕНИЕ ссылки,
/// когда одна из половин пересоздана другой операцией, — иначе половины пересоздавали бы друг
/// друга без конца.
/// </summary>
public static class ObjectReserve
{
    /// <summary>Таблица объектов.</summary>
    public const string Table = "Объекты";

    /// <summary>Столбец-ссылка.</summary>
    public const string Column = "Зарезервировано";

    /// <summary>Короткое имя столбца в таблицах окон (рядом с «Фт», «Сч», «Вщ», «Пл»).</summary>
    public const string ShortName = "Рз";

    /// <summary>«Свободно»: объект ни на что не ссылается.</summary>
    public const int Free = 0;

    /// <summary>Значение словами: свободен.</summary>
    public const string FreeWord = "Свободно";

    /// <summary>Значение словами: отложен под основание.</summary>
    public const string HeldWord = "Зарезервировано";

    /// <summary>Значение словами: отложен под обязательство (основание – плановый с контрагентом).</summary>
    public const string ObligationWord = "Зарезервировано обязательством";

    /// <summary>Значение словами: отложен под необязательство (основание – плановый без контрагента).</summary>
    public const string NonObligationWord = "Зарезервировано необязательством";

    /// <summary>
    /// Значения для словаря узла дерева и отчётной иерархии – те же, что у отбора «Рз» (решение
    /// пользователя, 02.10.2026; прежде только «Свободно»/«Зарезервировано»). «Зарезервировано» любым
    /// основанием – это оба вида вместе: у строки отчёта значение одно, и зарезервированный объект
    /// всегда отложен под основание одного из видов.
    /// «ЗАРЕЗЕРВИРОВАНО» – ПОСЛЕДНИМ, КАК В ОТБОРЕ «Рз» (решение пользователя, 07.10.2026; прежде его в словаре не было):
    /// выбранное допкритерием уровня, оно отбирает оба вида (и висячую ссылку) – см. BalanceReportViewModel.ReserveAnyKind;
    /// строкой отчёта оно встаёт только у висячей ссылки.
    /// </summary>
    public static IReadOnlyList<string> Values { get; } = new[] { FreeWord, ObligationWord, NonObligationWord, HeldWord };

    /// <summary>Ключи оснований нужного вида (обязательство либо необязательство) – подзапрос.</summary>
    public static string GroundIdsSql(bool obligation)
        => $"SELECT [ID] FROM [{Table}] WHERE {GroundSql} AND {(obligation ? HasContraSql : NoContraSql)}";

    /// <summary>Это ли столбец резерва (по короткому имени поля в отчёте и дереве).</summary>
    public static bool IsField(string? name)
        => string.Equals(name, ShortName, StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// СЛУЖЕБНЫЙ СТОЛБЕЦ СПИСКОВ с ключом второй половины: по нему окна узнают о резерве, не
    /// спрашивая базу по каждой строке. В таблице он скрыт — как «ПлановыйСтатус» и «__КонтрагентИД».
    /// </summary>
    public const string RowKeyColumn = "__РезервИД";

    /// <summary>Ключ из значения поля: пусто — «Свободно».</summary>
    public static int KeyOf(object? value)
        => value is null or DBNull ? Free : Convert.ToInt32(value);

    /// <summary>Зарезервирован ли объект (по значению поля).</summary>
    public static bool IsReserved(object? value) => KeyOf(value) != Free;

    /// <summary>Столбец в запросе: без псевдонима или через псевдоним таблицы («so»).</summary>
    public static string ColumnSql(string? alias = null)
        => string.IsNullOrEmpty(alias) ? $"[{Column}]" : $"{alias}.[{Column}]";

    /// <summary>
    /// Отбор «свободен». Проверка на пустоту обязательна: в базах, начатых до этого поля, оно
    /// пустое (NULL), а трёхзначная логика SQL отсеяла бы такие строки целиком (тот же подвох
    /// уже ловили на «Количество &lt; 0», см. авто-соединение).
    /// </summary>
    public static string FreeWhere(string? alias = null)
        => $"({ColumnSql(alias)} IS NULL OR {ColumnSql(alias)} = 0)";

    /// <summary>Отбор «зарезервирован».</summary>
    public static string ReservedWhere(string? alias = null)
        => $"({ColumnSql(alias)} IS NOT NULL AND {ColumnSql(alias)} <> 0)";

    // ===== ЗНАЧЕНИЯ ОТБОРА «Рз» (решение пользователя, 01.10.2026) =====
    // null – «Все»; затем «Свободно», «Зарезервировано обязательством» (звёздочка с белой «О»),
    // «Зарезервировано необязательством» (с белой «Н») и «Зарезервировано» – любым основанием.

    /// <summary>Отбор «Рз»: свободно.</summary>
    public const int FilterFree = 0;

    /// <summary>Отбор «Рз»: зарезервировано обязательством (основание – плановый с контрагентом).</summary>
    public const int FilterObligation = 1;

    /// <summary>Отбор «Рз»: зарезервировано необязательством (основание – плановый без контрагента).</summary>
    public const int FilterNonObligation = 2;

    /// <summary>Отбор «Рз»: зарезервировано (любым основанием).</summary>
    public const int FilterReserved = 3;

    /// <summary>Основание: отрицательный плановый объект (без псевдонима – для подзапроса). Знак – по всем
    /// измерителям (этап 6 «новых измерителей», 02.10.2026: прежде только К, М, Н).</summary>
    private static readonly string GroundSql = "[Плановый] = True AND " + Measures.AnyNegativeSql();

    private const string HasContraSql = "([Контрагент] IS NOT NULL AND [Контрагент] <> 0)";

    private const string NoContraSql = "([Контрагент] IS NULL OR [Контрагент] = 0)";

    /// <summary>
    /// Зарезервировано ОСНОВАНИЕМ нужного вида: сам объект – такое основание, либо его вторая половина.
    /// Подзапрос НЕкоррелированный (IN по ключам): коррелированный и NOT IN Access в отборах молча
    /// не исполнял (см. CLAUDE.md).
    /// </summary>
    private static string ByGroundWhere(bool obligation, string? alias)
    {
        var contra = obligation ? HasContraSql : NoContraSql;
        var p = string.IsNullOrEmpty(alias) ? string.Empty : alias + ".";
        var self = $"({p}[Плановый] = True AND {Measures.AnyNegativeSql(alias)} AND "
                   + (obligation
                       ? $"({p}[Контрагент] IS NOT NULL AND {p}[Контрагент] <> 0))"
                       : $"({p}[Контрагент] IS NULL OR {p}[Контрагент] = 0))");
        return $"({ReservedWhere(alias)} AND ({self} OR {ColumnSql(alias)} IN "
               + $"(SELECT [ID] FROM [{Table}] WHERE {GroundSql} AND {contra})))";
    }

    /// <summary>Отбор по коду фильтра «Рз» (null – не отбирать).</summary>
    public static string? Where(int? filter, string? alias = null) => filter switch
    {
        null => null,
        FilterFree => FreeWhere(alias),
        FilterObligation => ByGroundWhere(true, alias),
        FilterNonObligation => ByGroundWhere(false, alias),
        _ => ReservedWhere(alias)
    };
}
