
namespace AL.Data;

/// <summary>
/// ИЗМЕРИТЕЛИ В ОТЧЁТЕ «ОСТАТКИ И ОБОРОТЫ» (этап 6 «новых измерителей», 02.10.2026): ключ поля
/// отчёта (qty, mass, sum – прежние, по ним названы ячейки и сохранённые ширины; vol, len, area –
/// новые), служебный столбец данных («__qty» …) и подпись поля (имя поля измерителя; у номинала –
/// «Номинал»). Одно описание на репозиторий, модель отчёта и шапку.
/// </summary>
public static class ReportMeasure
{
    /// <summary>Ключ поля отчёта.</summary>
    public static string Key(Measure m) => m.Code switch
    {
        0 => "qty",
        1 => "mass",
        2 => "sum",
        3 => "vol",
        4 => "len",
        // Пользовательский измеритель (09.10.2026) – ключ сохранённой единицы отчёта: по полю.
        Measures.UserCode => "user:" + m.Column,
        // Время – единица «Трудового времени» отчёта (11.10.2026).
        50 => "time",
        _ => "area"
    };

    /// <summary>Служебный столбец данных отчёта.</summary>
    public static string Column(Measure m) => "__" + Key(m);

    /// <summary>Измеритель по ключу поля отчёта (null – поле не измеритель: стоимость, труд…).</summary>
    public static Measure? ByKey(string key) => Measures.All.FirstOrDefault(m => Key(m) == key);

    /// <summary>Все служебные столбцы измерителей.</summary>
    public static IEnumerable<string> Columns => Measures.All.Select(Column);

    /// <summary>
    /// Служебный столбец данных отчёта – СОБСТВЕННАЯ ВЕЛИЧИНА объекта до перевода коэффициентами
    /// (решение пользователя, 05.10.2026): множитель пользовательских измерителей.
    /// </summary>
    public const string OwnAmount = "__own";

    /// <summary>
    /// Служебный столбец данных отчёта – КЛЮЧ НАЗВАНИЯ объекта (запись «Справочника объектов»): по нему поле «Число
    /// одноименных объектов (куч)» считает различные названия (решение пользователя, 12.10.2026).
    /// </summary>
    public const string NameRef = "__nameRef";

    /// <summary>Префикс ключа поля пользовательского измерителя («um0», «um1»…).</summary>
    public const string UserPrefix = "um";

    /// <summary>Ключ поля пользовательского измерителя по номеру в списке.</summary>
    public static string UserKey(int index) => UserPrefix + index.ToString(System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>Столбец данных с числом пользовательского измерителя у объекта (09.10.2026).</summary>
    public static string UserColumn(int index) => "__" + UserKey(index);

    /// <summary>Номер пользовательского измерителя по ключу поля; −1 – не он.</summary>
    public static int UserIndex(string? key)
        => key is not null && key.StartsWith(UserPrefix, System.StringComparison.Ordinal)
           && int.TryParse(key[UserPrefix.Length..], System.Globalization.NumberStyles.None,
               System.Globalization.CultureInfo.InvariantCulture, out var i) ? i : -1;
}
