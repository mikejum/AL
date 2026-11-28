using System.Globalization;

namespace AL.Data;

/// <summary>
/// ЕДИНИЦА ИЗМЕРЕНИЯ (решения пользователя, 04.10.2026): у каждого измерителя – свои единицы с
/// соотношением к ОСНОВНОЙ (той, что показывается в таблицах и пишется в базу: штуки, килограмм, литр,
/// метр, квадратный метр; у номинала – сама валюта). У номинала единицы – свои у каждой валюты.
/// Основная используется по умолчанию. Соотношение – сколько основных единиц в одной этой (тонна – 1000 кг).
/// </summary>
public sealed record MeasureUnit(int Id, Measure Measure, string Currency, string Name, double Ratio,
    bool IsBase)
{
    /// <summary>Название: так единицу показывает список (рамка выбранного пункта берёт текст пункта; 09.10.2026).</summary>
    public string CurrencyAndName => Currency + " / " + (Name.Length == 0 ? Name : char.ToLower(Name[0], CultureInfo.CurrentCulture) + Name[1..]);
    public override string ToString() => Name;
}

/// <summary>Таблица «Единицы измерения» (служебная, пользователю не видна; заводится при первом обращении).</summary>
public static class MeasureUnits
{
    public const string Table = "Единицы измерения";
    public const string Id = "ID";
    public const string MeasureCode = "Измеритель";
    public const string Currency = "Валюта";
    public const string Name = "Название";
    public const string Ratio = "Соотношение";
    public const string IsBase = "Основная";
    // Прежний столбец сохранён для совместимости схемы; при выборе единиц не используется.
    public const string IsCurrent = "Текущая";

    /// <summary>
    /// ЕДИНИЦА НАЗВАНИЯ (решение пользователя, 05.10.2026): в какой единице название добавляли последний раз – в ней его
    /// величину предлагают «Добавить» и показывают таблицы. Служебная таблица: Название (ключ «Свойств объектов»),
    /// Единица (ключ «Единиц измерения»); заводится при первом обращении, очищается с базой.
    /// </summary>
    public const string NameUnitsTable = "Единицы названий";
    public const string NameUnitName = "Название";
    public const string NameUnitUnit = "Единица";

    /// <summary>Наибольшая длина названия (поле TEXT базы).</summary>
    public const int NameLength = 64;

    /// <summary>Наибольшее соотношение: больше – величина в основной единице не уместится в поле базы.</summary>
    public const double MaxRatio = 1e12;

    /// <summary>Единицы по умолчанию (решение пользователя): первая – основная.</summary>
    public static IReadOnlyList<(string Name, double Ratio)> Defaults(Measure m)
    {
        if (m == Measures.Qty) return new[] { ("штуки", 1d) };
        if (m == Measures.Mass) return new[] { ("килограмм", 1d), ("тонна", 1000d), ("центнер", 100d), ("грамм", 0.001d) };
        if (m == Measures.Volume) return new[] { ("литр", 1d), ("куб. метр", 1000d), ("миллилитр", 0.001d) };
        if (m == Measures.Length) return new[] { ("метр", 1d), ("сантиметр", 0.01d), ("километр", 1000d) };
        if (m == Measures.Area) return new[] { ("кв. метр", 1d), ("кв. сантиметр", 0.0001d), ("гектар", 10000d) };
        // Время (решение пользователя, 09.10.2026): основная – час; в часе 60 минут.
        if (m == Measures.Time) return new[] { ("час", 1d), ("минута", 1d / 60d), ("день", 24d), ("рабочий день", 8d) };
        // Измеритель без своих умолчаний (их может прибавиться – решение пользователя): основная единица по
        // имени измерителя, остальные пользователь заведёт сам.
        return new[] { (m.Field.ToLowerInvariant(), 1d) };
    }

    /// <summary>Единицы валюты по умолчанию: основная – сама валюта; у рублей – ещё копейки (решение пользователя).</summary>
    public static IReadOnlyList<(string Name, double Ratio)> CurrencyDefaults(string currency)
        => string.Equals(currency.Trim(), "Рубли", StringComparison.CurrentCultureIgnoreCase)
            ? new[] { (currency.Trim(), 1d), ("копейки", 0.01d) }
            : new[] { (currency.Trim(), 1d) };

    /// <summary>
    /// ЕДИНИЦУ, КОТОРУЮ НЕЛЬЗЯ ХРАНИТЬ, ЗАПРЕЩАЕМ (решение пользователя): величина пишется в базу в
    /// основной единице с точностью измерителя (количество – целое, номинал – 2 знака, прочие – 4), и одна
    /// такая единица обязана записываться точно. null – годится.
    /// </summary>
    public static string? RatioError(Measure m, double ratio, string baseName)
    {
        if (double.IsNaN(ratio) || double.IsInfinity(ratio) || ratio <= 0)
        {
            return "Соотношение должно быть положительным числом.";
        }

        if (ratio > MaxRatio)
        {
            return $"Соотношение больше {MaxRatio.ToString("#,##0", CultureInfo.CurrentCulture)}: величину в такой единице база не сохранит.";
        }

        // ВРЕМЯ – ЛЮБОЕ ПОЛОЖИТЕЛЬНОЕ (минута – 1/60 часа, решение пользователя, 09.10.2026): Рв округляется при записи.
        if (m == Measures.Time || m.IsUser)   // и пользовательский (09.10.2026): число хранится дробным
        {
            return null;
        }

        var step = (double)m.Epsilon;
        var units = ratio / step;
        if (Math.Abs(units - Math.Round(units)) > 1e-6 * Math.Max(1d, units) || Math.Round(units) < 1)
        {
            var stepText = step.ToString(m.IsInteger ? "0" : "0." + new string('#', m.Decimals), CultureInfo.CurrentCulture);
            return m.IsInteger
                ? "Соотношение должно быть целым числом не меньше 1: количество хранится в целых штуках."
                : $"Соотношение должно быть кратно {stepText}: величина хранится в единицах «{baseName}» с точностью до {stepText}.";
        }

        return null;
    }

    /// <summary>
    /// Разобрать соотношение, набранное пользователем (запятая или точка, пробелы между разрядами). ДРОБЬЮ – тоже
    /// («1/60», «2,5/3»; решение пользователя, 09.10.2026): минута – 1/60 часа десятичной дробью точно не пишется.
    /// </summary>
    public static bool TryParseRatio(string? text, out double ratio)
    {
        var s = (text ?? string.Empty).Replace(" ", string.Empty).Replace((char)0xA0, (char)0x20).Replace(" ", string.Empty).Replace('.', ',');
        var ru = CultureInfo.GetCultureInfo("ru-RU");
        var slash = s.IndexOf('/');
        if (slash < 0)
        {
            return double.TryParse(s, NumberStyles.Float, ru, out ratio);
        }

        ratio = 0d;
        if (s.IndexOf('/', slash + 1) >= 0
            || !double.TryParse(s[..slash], NumberStyles.Float, ru, out var top)
            || !double.TryParse(s[(slash + 1)..], NumberStyles.Float, ru, out var bottom)
            || bottom == 0d)
        {
            return false;
        }

        ratio = top / bottom;
        return true;
    }

    /// <summary>
    /// Соотношение для показа: с разделителем тысяч, без лишних нулей. Доля вида 1/n, которую десятичной дробью точно не
    /// записать (минута – 1/60), – дробью (09.10.2026).
    /// </summary>
    public static string FormatRatio(double ratio)
    {
        var ru = CultureInfo.GetCultureInfo("ru-RU");
        if (ratio > 0d && ratio < 1d)
        {
            var n = Math.Round(1d / ratio);
            var exact = Math.Round(ratio, 10) == Math.Round(1d / n, 10) && n <= 1e9;
            var decimalExact = Math.Abs(Math.Round(ratio, 10) - ratio) < 1e-15;
            if (exact && !decimalExact)
            {
                return "1/" + n.ToString("#,##0", ru);
            }
        }

        return ratio.ToString("#,##0.##########", ru);
    }
}
