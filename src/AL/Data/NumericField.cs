using System.Globalization;

namespace AL.Data;

/// <summary>
/// ЧИСЛОВЫЕ ПОЛЯ «СВОЙСТВ» (решения пользователя, 05.10.2026; тест 155). Пользователь заводит их
/// второй кнопкой дерева («плюс в круге») – только В ЗАВИСИМОЙ ВЕТВИ: столбец принадлежит таблице
/// допсправочника («Доп справочник N»), а не самому справочнику. Пример: под «Названием» – «Калории»,
/// число для каждого названия.
///
/// ПРИЗНАК ЧИСЛОВОГО – ТИП СТОЛБЦА В БАЗЕ (DOUBLE), отдельного реестра нет: столбец допсправочника
/// с типом DOUBLE заводит только эта кнопка, пользовательские текстовые поля – TEXT(255).
///
/// Видны и правятся только в «Свойствах» (таблицы и формы справочников); в окнах действий их нет –
/// там показываются лишь поля самого справочника объектов. В дереве и в шапках таблиц «Свойств» имя
/// поля помечено звёздочкой («Калории*»), под таблицей – пояснение «* – числовое поле».
/// Ввод – число (запятая или точка), не более 4 знаков после запятой, минус допускается.
/// В отчёте «Остатки и обороты» поля объектов – «Пользовательские измерители»: значение поля у
/// названия × собственная величина объекта.
/// </summary>
public static class NumericField
{
    public const string InvalidFormatMessage = "Недопустимый формат для числового поля.";
    public const string PositiveMessage = "Число должно быть положительным.";
    public const string GreaterThanZeroMessage = "Укажите число больше нуля.";
    public const string NotZeroMessage = "Число не может равняться нулю.";
    public const string IntegerMessage = "Требуется целое число.";
    public const string PositiveIntegerMessage = "Требуется целое число больше нуля.";
    public const string AvailableIntegerMessage = "Требуется целое число больше нуля, но не больше исходного количества.";
    public const string MinimumQuantityMessage = "Количество не может быть меньше 1.";
    public const string ExceedsOriginalMessage = "Итоговая величина не может быть больше исходной.";
    public const string EqualOriginalMessage = "Итоговая величина должна равняться исходной.";
    public const string NonNegativeMessage = "Укажите неотрицательное число.";
    public const string EmptyMessage = "Не заполнено поле.";
    public const string TwoDecimalsMessage = "Допускается не более двух знаков после запятой.";
    public const string FourDecimalsMessage = "Допускается не более четырех знаков после запятой.";
    public const string RoundingMessage = "Ошибка округления.";
    public const string InsufficientResultMessage = "Недостаток итоговой величины. Увеличьте ее.";

    /// <summary>Пометка имени числового поля в дереве и в шапках таблиц.</summary>
    public const string Mark = "*";

    /// <summary>Пояснение под таблицей, где есть числовое поле.</summary>
    public const string Caption = "* – числовое поле";

    /// <summary>Сколько знаков после запятой допускается.</summary>
    public const int Decimals = 4;

    /// <summary>Тип столбца Access (DDL).</summary>
    public const string DdlType = "DOUBLE";

    /// <summary>Отказ при неверном вводе.</summary>
    public const string BadNumber =
        "Введите число: целое или дробное (запятая или точка), не более 4 знаков после запятой; допускается минус.";

    /// <summary>Таблица, где числовые поля бывают: таблица допсправочника («Доп справочник N»).</summary>
    public static bool CanLiveIn(string? table) => table is not null && DatabaseSchema.IsExtraReferenceTable(table);

    /// <summary>Тип столбца данных – числовой (DOUBLE).</summary>
    public static bool IsNumericType(Type? type) => type == typeof(double) || type == typeof(double?);

    /// <summary>Разобрать введённое: пусто – null (значение снимается); неверно – false.</summary>
    public static bool TryParse(string? text, out double? value)
    {
        value = null;
        var t = (text ?? string.Empty).Replace(" ", string.Empty).Replace(" ", string.Empty).Trim();
        if (t.Length == 0)
        {
            return true;
        }

        t = t.Replace(',', '.');
        var dot = t.IndexOf('.');
        if (dot >= 0 && t.Length - dot - 1 > Decimals)
        {
            return false;
        }

        if (!double.TryParse(t, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint,
                CultureInfo.InvariantCulture, out var v) || double.IsNaN(v) || double.IsInfinity(v))
        {
            return false;
        }

        value = v;
        return true;
    }

    /// <summary>Проверка ввода: null – годится, иначе текст отказа.</summary>
    public static string? Validate(string? text) => TryParse(text, out _) ? null : BadNumber;

    /// <summary>Значение для записи: число либо NULL.</summary>
    public static object ToValue(string? text)
        => TryParse(text, out var v) && v is double d ? d : DBNull.Value;

    /// <summary>
    /// Значение поля, прочитанное из базы текстом (отчёт получает свойства строками): текущая
    /// культура, затем инвариантная. null – значения нет либо оно не число.
    /// </summary>
    public static double? Read(string? text)
    {
        var t = (text ?? string.Empty).Trim();
        if (t.Length == 0)
        {
            return null;
        }

        if (double.TryParse(t, NumberStyles.Float | NumberStyles.AllowThousands, CultureInfo.CurrentCulture, out var v)
            || double.TryParse(t.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out v))
        {
            return v;
        }

        return null;
    }
}
