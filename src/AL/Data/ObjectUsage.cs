namespace AL.Data;

/// <summary>
/// «СТАТЬЯ БАЛАНСА» (до 10.10.2026 – «Характер использования») – СЛУЖЕБНОЕ СВОЙСТВО ОБЪЕКТА (решение пользователя, 10.10.2026), по аналогии с «Разделом
/// баланса» (<see cref="ObjectKind"/>): строки в справочнике и таблицы нет, замок полный, синонимов нет, словарь известен заранее.
/// Стои́т в дереве под «Разделом баланса»; назначение – отчёты.
///
/// С 16.10.2026 ЗНАЧЕНИЕ – ПОЛЕ «СТАТЬЯ» ОБЪЕКТА (<see cref="ObjectArticle"/>; решение пользователя: вычисление при каждом чтении делало
/// отбор долгим). Здесь – имя свойства и слова значений.
/// </summary>
public static class ObjectUsage
{
    public const string Field = "Статья баланса";   // прежде «Характер использования» (решение пользователя, 10.10.2026)

    public const string Tools = "Орудия труда";
    /// <summary>Работники – выделены из «Орудий труда» (решение пользователя, 10.10.2026).</summary>
    public const string Workers = "Работники";
    public const string LabourSubjects = "Предметы труда";
    public const string Goods = "Товары";
    public const string Intangibles = "Нематериальные активы";
    public const string Stocks = "Запасы";
    public const string Consumers = "Потребители";
    public const string Impossible = "Нельзя использовать";
    public const string ConsumptionTools = "Орудия потребления";      // решения пользователя, 22.10.2026
    public const string ConsumptionSubjects = "Предметы потребления";
    public const string Money = "Денежные средства";
    public const string LabourOrConsumptionSubjects = "Все предметы";   // только отбор «Сб» (22.10.2026)

    /// <summary>Словарь – в порядке показа поля «Статья» (ObjectArticle.Order; решение пользователя, 16.10.2026).</summary>
    public static readonly System.Collections.Generic.IReadOnlyList<string> Values =
        System.Linq.Enumerable.ToList(System.Linq.Enumerable.Select(ObjectArticle.Order, ObjectArticle.WordOf));

    public static bool IsField(string? name)
        => string.Equals((name ?? string.Empty).Trim(), Field, System.StringComparison.CurrentCultureIgnoreCase);
}
