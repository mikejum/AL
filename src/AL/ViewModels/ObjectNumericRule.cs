using System.Globalization;
using AL.Data;

namespace AL.ViewModels;

/// <summary>
/// Правило типа объекта (штучный/весовой/денежный). У объекта заполнено РОВНО ОДНО
/// числовое поле — количество ЛИБО масса ЛИБО номинал:
///   а) работать с несколькими числовыми полями нельзя;
///   б) не указать ни одного тоже нельзя;
///   в) заполненным считается только значение БОЛЬШЕ НУЛЯ. Ноль (как и пусто) — «поле не
///      задано»: например, у весового объекта количество в базе равно 0 и не выводится.
/// Проверка выполняется ПРИ СОХРАНЕНИИ (пользователь выбрал этот вариант). Тип объекта
/// отдельным полем в базе не хранится — он определяется тем, какое числовое поле > 0.
/// </summary>
public static class ObjectNumericRule
{
    /// <summary>
    /// Считается ли поле заданным: непустое, число и СТРОГО больше нуля. Ноль и пусто —
    /// «поле не задано» (правило «в»).
    /// </summary>
    public static bool IsSet(string? s) => TryNum(s, out var v) && v > 0;

    /// <summary>
    /// «Испорченное» значение: непустое, но НЕ корректное неотрицательное число. Такое поле
    /// нельзя молча считать «незаданным» (иначе мусорный ввод отбрасывается без предупреждения,
    /// а второе, корректное поле записывается). Пусто и «0» — не испорчено (это «поле не задано»).
    /// </summary>
    public static bool IsBad(string? s)
        => !string.IsNullOrWhiteSpace(s) && !(TryNum(s, out var v) && v >= 0);

    /// <summary>
    /// СООБЩЕНИЕ О НЕДОПУСТИМОМ ФОРМАТЕ ЧИСЛА (тесты пользователя № 16–17, 14.09.2026): одно на
    /// все окна действий. <paramref name="fieldName"/> — имя поля без кавычек.
    /// </summary>
    public static string FormatMessage(string fieldName, string? value = null)
        => NumericField.InvalidFormatMessage;

    /// <summary>
    /// Первое «испорченное» (не число) поле среди данных; null — все в порядке. Запертые поля не
    /// проверяются: вписать в них пользователь ничего не мог.
    /// </summary>
    public static FieldEntry? FirstBad(params FieldEntry?[] fields)
        => fields.FirstOrDefault(f => f is { IsReadOnly: false } && IsBad(f.Value));

    /// <summary>Первое «испорченное» поле по перечню измерителей (значения в порядке <see cref="Measures.All"/>); null — нет.</summary>
    public static Measure? BadMeasure(IReadOnlyList<string?> values)
        => Measures.All.FirstOrDefault(m => IsBad(At(values, m)));

    private static string? At(IReadOnlyList<string?> values, Measure m) => m.Code < values.Count ? values[m.Code] : null;

    /// <summary>То же по перечню измерителей: значения в порядке <see cref="Measures.All"/>.</summary>
    public static string? Validate(IReadOnlyList<string?> values, string suffix = "")
    {
        var tail = string.IsNullOrEmpty(suffix) ? "." : $" {suffix}.";

        // Непустое, но некорректное значение — ошибка (иначе оно молча отбрасывалось бы, а
        // второе поле записывалось). Проверяем ДО подсчёта «сколько полей задано».
        if (BadMeasure(values) is { } bad)
        {
            return TryNum(At(values, bad), out _)
                ? NumericField.NonNegativeMessage
                : NumericField.InvalidFormatMessage;
        }

        var set = Measures.All.Where(m => IsSet(At(values, m))).ToList();

        if (set.Count == 0)
        {
            return NumericField.GreaterThanZeroMessage;
        }

        if (set.Count > 1)
        {
            return $"Заполняйте только одно числовое поле: {FieldListAccusative()}" + tail;
        }

        // Ровно одно поле > 0 — для целочисленного (количество) дополнительно требуем целое.
        if (set[0].IsInteger && !IsInteger(At(values, set[0])!))
        {
            return NumericField.PositiveIntegerMessage;
        }

        return null;
    }

    /// <summary>
    /// Перечень полей в винительном падеже для сообщений: «количество, массу или номинал». Слова
    /// склоняются здесь: у перечня измерителей падежей нет.
    /// </summary>
    public static string FieldListAccusative()
    {
        var words = Measures.All.Select(m => Accusative(m.Field)).ToList();
        return words.Count <= 1
            ? string.Join(string.Empty, words)
            : string.Join(", ", words.Take(words.Count - 1)) + " или " + words[^1];
    }

    private static string Accusative(string field) => field switch
    {
        "Количество" => "количество",
        "Масса" => "массу",
        "Номинал" => "номинал",
        "Объём" => "объём",
        "Длина" => "длину",
        "Площадь" => "площадь",
        _ => field.ToLowerInvariant()
    };

    /// <summary>
    /// ВАЛЮТА УЧИТЫВАЕТСЯ ТОЛЬКО НОМИНАЛОМ. Объект, помеченный в допсправочнике «Валюта»,
    /// денежный по определению: количеством или массой деньги не меряются. Правило нужно
    /// именно на сохранении, потому что название объекта в операциях правится вручную —
    /// и неденежный результат легко было назвать именем валюты. После авто-соединения он
    /// слился бы с валютой и сделал её весовой/штучной, а на этом держатся Цена и Обмен.
    /// <paramref name="currencyNames"/> — список названий валют (один запрос к базе на всю
    /// проверку, см. <c>GetCurrencyObjectNames</c>); <paramref name="isMoney"/> — учитывается
    /// ли записываемый объект номиналом. null — нарушения нет.
    /// </summary>
    public static string? ValidateCurrencyName(
        System.Collections.Generic.IEnumerable<string>? currencyNames,
        string? name, bool isMoney, string suffix = "")
    {
        if (isMoney || !IsCurrencyName(currencyNames, name))
        {
            return null;
        }

        var target = AL.Data.TextNorm.Normalize(name ?? string.Empty);
        var tail = string.IsNullOrEmpty(suffix) ? "." : $" {suffix}.";
        return $"«{target}» – валюта, а валюта учитывается только номиналом. " +
               "Дайте объекту другое название" + tail;
    }

    /// <summary>
    /// ЗАВЕДЕНО ЛИ НАЗВАНИЕ В ДОПСПРАВОЧНИКЕ ВАЛЮТ — то есть денежное ли оно по самому этому
    /// факту, независимо от чисел. Одно правило на две надобности: запрет на сохранение
    /// (<see cref="ValidateCurrencyName"/>) и значок «Тип» в окнах операций.
    ///
    /// Сравниваем ПО НОРМАЛИЗОВАННОМУ имени — ровно так название попадёт в справочник
    /// (ObjectCatalog.Resolve → TextNorm.Normalize). Иначе «Доллар␣␣США» прошло бы проверку,
    /// а записалось всё равно в валюту: двойной пробел схлопывается при записи.
    /// </summary>
    public static bool IsCurrencyName(
        System.Collections.Generic.IEnumerable<string>? currencyNames, string? name)
    {
        if (currencyNames is null)
        {
            return false;
        }

        var target = AL.Data.TextNorm.Normalize(name ?? string.Empty);
        if (target.Length == 0)
        {
            return false; // пустое название — об этом сообщает своя проверка
        }

        foreach (var c in currencyNames)
        {
            if (string.Equals(AL.Data.TextNorm.Normalize(c ?? string.Empty), target,
                    StringComparison.CurrentCultureIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// ДЕНЕЖНЫЙ ЛИ ОБЪЕКТ ПО ВЕЛИЧИНАМ: номинал не ноль (знак не важен – у обязательства он минус), все
    /// натуральные показатели пусты – по ВСЕМУ перечню (этап 6 «новых измерителей», 02.10.2026: прежде
    /// в окнах сверяли только количество и массу, и объект объёма с номиналом сходил за денежный).
    /// </summary>
    public static bool IsMoneyAmounts(Amounts a)
        => a.Value(Measures.Sum) != 0m
           && Measures.All.Where(m => !m.IsMoney).All(m => Math.Abs(a.Value(m)) < 0.000000001m);

    /// <summary>Денежная ли строка по перечню измерителей: номинал не ноль, прочие показатели нули.</summary>
    public static bool IsMoneyRow(IReadOnlyList<string?> values)
        => NumOrZero(At(values, Measures.Sum)) != 0d
           && Measures.All.Where(m => !m.IsMoney).All(m => NumOrZero(At(values, m)) == 0d);

    /// <summary>Число из показанного значения; не число — ноль. Пробелы и разделители групп
    /// (в том числе неразрывные) убираются, разделитель дробной части — любой.</summary>
    private static double NumOrZero(string? s)
    {
        var t = (s ?? string.Empty).Trim();
        if (t.Length == 0)
        {
            return 0d;
        }

        var ci = CultureInfo.CurrentCulture;
        var group = ci.NumberFormat.NumberGroupSeparator;
        if (group.Length > 0) // Replace("") бросает исключение — у некоторых культур разделителя нет
        {
            t = t.Replace(group, string.Empty);
        }

        t = t.Replace("\u00A0", string.Empty)
             .Replace("\u202F", string.Empty)
             .Replace(" ", string.Empty);

        if (double.TryParse(t, NumberStyles.Any, ci, out var v))
        {
            return v;
        }

        return double.TryParse(t.Replace(',', '.'), NumberStyles.Any, CultureInfo.InvariantCulture, out v)
            ? v : 0d;
    }

    /// <summary>Измеритель, заданный значениями (первый больше нуля в порядке перечня); null — ни один.</summary>
    public static Measure? SetMeasure(IReadOnlyList<string?> values)
        => Measures.All.FirstOrDefault(m => IsSet(At(values, m)));

    private static bool IsInteger(string s)
        => TryNum(s, out var v) && Math.Abs(v - Math.Round(v)) <= 1e-9;

    private static bool TryNum(string? s, out double v)
        => double.TryParse((s ?? string.Empty).Trim().Replace(',', '.'),
            NumberStyles.Any, CultureInfo.InvariantCulture, out v);
}
