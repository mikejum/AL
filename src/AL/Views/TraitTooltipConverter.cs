using System.Globalization;
using System.Windows.Data;

namespace AL.Views;

/// <summary>
/// ПОДСКАЗКА К СОКРАЩЁННОМУ НАЗВАНИЮ ПОЛЯ (решение пользователя, 24.09.2026): в дереве
/// «Справочника объектов» и в отчётной иерархии «Остатков и оборотов» служебные поля названы
/// коротко («К↔М», «Фт», «Рз»…), и при наведении курсора показывается полное название. У прочих
/// названий подсказки нет (null – WPF её не показывает). Слова переводятся по общему словарю.
///
/// С ПАРАМЕТРОМ «long» – ПОДСКАЗКА С ЗНАЧЕНИЯМИ («Формат: штучный, весовой, денежный»): так
/// подписаны заголовки столбцов и названия полей в таблицах и формах всех окон действий (решение
/// пользователя, 25.09.2026). Сокращение узнаётся и по-русски, и в переводе («Fm», «Cm»…).
/// </summary>
public sealed class TraitTooltipConverter : IValueConverter
{
    /// <summary>Полное название по сокращению; null – не сокращение.</summary>
    public static string? FullNameOf(string? name)
        // Коэффициент перевода («К↔М», «М↔О»…) – полными названиями измерителей пары.
        => FactorOf(name) is { } factor ? factor.Title : Russian(name) switch
        {
            AL.Data.ObjectTraits.Format => "Формат",
            AL.Data.ObjectTraits.Structure => "Составные части",
            AL.Data.ObjectTraits.Matter => "Вещественный состав",
            AL.Data.ObjectPlanned.ShortName => "Планирование",
            AL.Data.ObjectReserve.ShortName => "Резервирование",
            AL.Data.WorkTimeRule.Short => AL.Data.WorkTimeRule.Tip,
            AL.Data.Labor.ConsumedShort => AL.Data.Labor.ConsumedColumn,
            AL.Data.Labor.SpentShort => AL.Data.Labor.SpentColumn,
            _ => null,
        };

    /// <summary>
    /// Подсказка со значениями – та же, что у столбцов списков объектов (CurrentObjectsView);
    /// null – не сокращение свойства объекта.
    /// </summary>
    public static string? DescriptionOf(string? name)
        => Russian(name) switch
        {
            AL.Data.ObjectTraits.Format => "Формат: " + AL.Data.ObjectTraits.FormatWordsList,
            AL.Data.ObjectTraits.Structure => "Составные части: элементарный, составной",
            AL.Data.ObjectTraits.Matter => "Вещественный состав: простой, сложный",
            AL.Data.ObjectPlanned.ShortName => "Планирование: фактический, обязательство, плановый не обязательство",
            AL.Data.ObjectReserve.ShortName => "Резервирование: свободно, зарезервировано",
            // «Рв» – как подсказка столбца в списках объектов (CurrentObjectsView).
            AL.Data.WorkTimeRule.Short => AL.Data.WorkTimeRule.Tip,
            AL.Data.Labor.ConsumedShort => AL.Data.Labor.ConsumedColumn,
            AL.Data.Labor.SpentShort => AL.Data.Labor.SpentColumn,
            _ => null,
        };

    /// <summary>
    /// ИМЯ ПОЛЯ ДЛЯ ПОКАЗА — СОКРАЩЁННО (решение пользователя, 29.09.2026): «Фт», «Сч», «Вщ»,
    /// «Пл», «Рз», «Рв» во ВСЕХ таблицах и формах пишутся коротко, полное название – в подсказке.
    /// Сокращается только показ: в моделях поле «Рабочее время» зовётся полностью, и по этому
    /// имени его ищут (умолчания, пометки ошибок), поэтому подменять имя в модели нельзя.
    /// </summary>
    public static string? ShortOf(string? name)
        => name switch
        {
            "Ед." or "Единица измерения" => "Ед. измерения",
            AL.Data.Labor.ConsumedColumn => AL.Data.Labor.ConsumedShort,
            AL.Data.Labor.SpentColumn => AL.Data.Labor.SpentShort,
            _ => name,
        };

    /// <summary>Сокращение по-русски: показанное может быть переводом («Fm» → «Фт»).</summary>
    private static string? Russian(string? name)
    {
        var n = name?.Trim();
        return string.IsNullOrEmpty(n) ? n : AL.Services.Lang.Ru(n);
    }

    /// <summary>Коэффициент по показанному сокращению («К↔М» либо перевод «Q↔M»); null – не коэффициент.</summary>
    public static AL.Data.Factor? FactorOf(string? name) => AL.Data.Factors.ByShort(Russian(name));   // и пары (ярлыки «Коэффициентов», 13.10.2026)

    /// <summary>
    /// Название пары НА ЯЗЫКЕ ИНТЕРФЕЙСА: «Количество ↔ Масса» / «Quantity ↔ Mass». Собирается из
    /// переведённых имён полей, а не переводится целой строкой – иначе в словаре пришлось бы
    /// держать все семь пар (этап 4 «новых измерителей»).
    /// </summary>
    public static string FactorTitle(AL.Data.Factor factor) => $"{MeasureName(factor.A)} ↔ {MeasureName(factor.B)}";

    /// <summary>
    /// Имя измерителя для подсказки. Имена полей в таблицах не переводятся (решение пользователя,
    /// см. LangEn.ParkedColumns), но подсказка – текст Системы, а не заголовок столбца: в английском
    /// интерфейсе она английская, как прежняя «Quantity→Mass». Перевод берётся из отложенного словаря.
    /// </summary>
    private static string MeasureName(AL.Data.Measure measure)
    {
        var shown = AL.Services.Lang.T(measure.Field);
        return AL.Services.Lang.IsEnglish && shown == measure.Field
               && AL.Services.LangEn.ParkedColumns.TryGetValue(measure.Field, out var english)
            ? english
            : shown;
    }

    /// <summary>
    /// ПОДСКАЗКА К СОКРАЩЕНИЮ КОЭФФИЦИЕНТА – пара полными названиями плюс общий смысл: одно поле
    /// заменило два обратных, и по сокращению не видно, что в нём записано (значение – от
    /// собственного измерителя названия, см. Factor). Одна и та же в деревьях, таблицах и формах.
    /// </summary>
    public static string? FactorTipOf(string? name)
        => FactorOf(name) is { } factor
            // ПО ОБРАЗЦУ ПОЛЬЗОВАТЕЛЯ (09.10.2026): «К↔М: коэффициент перевода количества в массу и обратно».
            ? AL.Services.Lang.IsEnglish
                ? $"{AL.Services.Lang.T(factor.Column)}: factor converting {MeasureName(factor.A).ToLowerInvariant()} to {MeasureName(factor.B).ToLowerInvariant()} and back"
                : $"{factor.Column}: коэффициент перевода {Genitive(factor.A)} в {Accusative(factor.B)} и обратно"
            : null;

    /// <summary>Имя измерителя в родительном падеже («перевод количества»).</summary>
    private static string Genitive(AL.Data.Measure m) => m.Field switch
    {
        "Количество" => "количества",
        "Масса" => "массы",
        "Номинал" => "номинала",
        "Объём" => "объёма",
        "Длина" => "длины",
        "Площадь" => "площади",
        _ => m.Field.ToLowerInvariant()
    };

    /// <summary>Имя измерителя в винительном падеже («в массу»).</summary>
    private static string Accusative(AL.Data.Measure m) => m.Field switch
    {
        "Масса" => "массу",
        "Длина" => "длину",
        _ => m.Field.ToLowerInvariant()
    };

    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        if (FactorTipOf(value as string) is { } factorTip)
        {
            return factorTip;
        }

        var full = parameter as string == "long" ? DescriptionOf(value as string) : FullNameOf(value as string);
        return full is null ? null : AL.Services.Lang.T(full);
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        => throw new NotSupportedException();
}
