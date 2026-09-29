using System;
using System.Globalization;
using System.Linq;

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
    public static string FormatMessage(string fieldName)
        => $"«{fieldName}»: недопустимый формат для числового поля.";

    /// <summary>
    /// Первое «испорченное» (не число) поле среди данных; null — все в порядке. Запертые поля не
    /// проверяются: вписать в них пользователь ничего не мог.
    /// </summary>
    public static FieldEntry? FirstBad(params FieldEntry?[] fields)
        => fields.FirstOrDefault(f => f is { IsReadOnly: false } && IsBad(f.Value));

    /// <summary>Первое «испорченное» поле: 0 — количество, 1 — масса, 2 — номинал, -1 — нет.</summary>
    public static int BadField(string? qty, string? mass, string? nominal)
        => IsBad(qty) ? 0 : IsBad(mass) ? 1 : IsBad(nominal) ? 2 : -1;

    /// <summary>
    /// Проверить набор из трёх строковых значений «как ввёл пользователь». Возвращает текст
    /// ошибки для показа либо <c>null</c>, если всё верно. <paramref name="suffix"/> —
    /// необязательное уточнение в конце сообщения, например «(вкладка 2)».
    /// </summary>
    public static string? Validate(string? qty, string? mass, string? nominal, string suffix = "")
    {
        var tail = string.IsNullOrEmpty(suffix) ? "." : $" {suffix}.";

        // Непустое, но некорректное значение — ошибка (иначе оно молча отбрасывалось бы, а
        // второе поле записывалось). Проверяем ДО подсчёта «сколько полей задано».
        var bad = BadField(qty, mass, nominal);
        if (bad >= 0)
        {
            var name = bad switch { 0 => "«Количество»", 1 => "«Масса»", _ => "«Номинал»" };
            return $"{name}: введите число или оставьте поле пустым" + tail;
        }

        var count = (IsSet(qty) ? 1 : 0) + (IsSet(mass) ? 1 : 0) + (IsSet(nominal) ? 1 : 0);

        if (count == 0)
        {
            return "Укажите одно числовое поле со значением больше нуля: количество, массу или номинал" + tail;
        }

        if (count > 1)
        {
            return "Заполняйте только одно числовое поле: количество, массу или номинал" + tail;
        }

        // Ровно одно поле > 0 — для количества дополнительно требуем целое.
        if (IsSet(qty) && !IsInteger(qty!))
        {
            return "«Количество» должно быть целым числом больше нуля" + tail;
        }

        return null;
    }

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
    /// ДЕНЕЖНАЯ ЛИ СТРОКА — по числовым полям, как они показаны в окне. От <see cref="SetField"/>
    /// отличается двумя вещами, и обе нужны именно для правила валюты:
    ///   • ЗНАК НЕ ВАЖЕН: плановое выбытие записывается минусом, но деньгами быть не перестаёт,
    ///     а <see cref="IsSet"/> считает заданным только значение больше нуля;
    ///   • РАЗБОР ТЕРПИТ РАЗДЕЛИТЕЛИ ГРУПП: окна показывают номинал форматом «N2» («1 000,00»),
    ///     и «сырой» разбор на таком значении спотыкается.
    /// </summary>
    public static bool IsMoneyRow(string? qty, string? mass, string? nominal)
        => NumOrZero(nominal) != 0d && NumOrZero(qty) == 0d && NumOrZero(mass) == 0d;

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

    /// <summary>Какое числовое поле задаёт тип: 0 — количество, 1 — масса, 2 — номинал, -1 — ни одно.</summary>
    public static int SetField(string? qty, string? mass, string? nominal)
        => IsSet(qty) ? 0 : IsSet(mass) ? 1 : IsSet(nominal) ? 2 : -1;

    private static bool IsInteger(string s)
        => TryNum(s, out var v) && Math.Abs(v - Math.Round(v)) <= 1e-9;

    private static bool TryNum(string? s, out double v)
        => double.TryParse((s ?? string.Empty).Trim().Replace(',', '.'),
            NumberStyles.Any, CultureInfo.InvariantCulture, out v);
}
