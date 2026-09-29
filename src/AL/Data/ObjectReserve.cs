using System;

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

    /// <summary>Оба значения — для словаря узла дерева и отбора в отчёте.</summary>
    public static IReadOnlyList<string> Values { get; } = new[] { FreeWord, HeldWord };

    /// <summary>Значение словами по ключу второй половины.</summary>
    public static string WordOf(object? value) => IsReserved(value) ? HeldWord : FreeWord;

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

    /// <summary>
    /// Отбор по значению фильтра «Рз»: null — «Все», false — «Свободно», true — «Зарезервировано».
    /// </summary>
    public static string? Where(bool? reserved, string? alias = null)
        => reserved is null ? null : reserved.Value ? ReservedWhere(alias) : FreeWhere(alias);
}
