using System;
using System.Globalization;
using System.Windows.Data;

namespace AL.Views;

/// <summary>
/// ПОДСКАЗКА К СОКРАЩЁННОМУ НАЗВАНИЮ ПОЛЯ (решение пользователя, 24.09.2026): в дереве
/// «Справочника объектов» и в отчётной иерархии «Остатков и оборотов» служебные поля названы
/// коротко («К→М», «Фт», «Рз»…), и при наведении курсора показывается полное название. У прочих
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
        => Russian(name) switch
        {
            "К→М" => "Количество→Масса",
            "М→К" => "Масса→Количество",
            AL.Data.ObjectTraits.Format => "Формат",
            AL.Data.ObjectTraits.Structure => "Составные части",
            AL.Data.ObjectTraits.Matter => "Вещественный состав",
            AL.Data.ObjectPlanned.ShortName => "Планирование",
            AL.Data.ObjectReserve.ShortName => "Резервирование",
            AL.Data.WorkTimeRule.Short => AL.Data.WorkTimeRule.Column,
            _ => null,
        };

    /// <summary>
    /// Подсказка со значениями – та же, что у столбцов списков объектов (CurrentObjectsView);
    /// null – не сокращение свойства объекта.
    /// </summary>
    public static string? DescriptionOf(string? name)
        => Russian(name) switch
        {
            AL.Data.ObjectTraits.Format => "Формат: штучный, весовой, денежный",
            AL.Data.ObjectTraits.Structure => "Составные части: элементарный, составной",
            AL.Data.ObjectTraits.Matter => "Вещественный состав: простой, сложный",
            AL.Data.ObjectPlanned.ShortName => "Планирование: фактический, обязательство, плановый не обязательство",
            AL.Data.ObjectReserve.ShortName => "Резервирование: свободно, зарезервировано",
            // «Рв» – как подсказка столбца в списках объектов (CurrentObjectsView).
            AL.Data.WorkTimeRule.Short => AL.Data.WorkTimeRule.Column,
            _ => null,
        };

    /// <summary>
    /// ИМЯ ПОЛЯ ДЛЯ ПОКАЗА — СОКРАЩЁННО (решение пользователя, 29.09.2026): «Фт», «Сч», «Вщ»,
    /// «Пл», «Рз», «Рв» во ВСЕХ таблицах и формах пишутся коротко, полное название – в подсказке.
    /// Сокращается только показ: в моделях поле «Рабочее время» зовётся полностью, и по этому
    /// имени его ищут (умолчания, пометки ошибок), поэтому подменять имя в модели нельзя.
    /// </summary>
    public static string? ShortOf(string? name)
        => name is AL.Data.WorkTimeRule.Column ? AL.Data.WorkTimeRule.Short : name;

    /// <summary>Сокращение по-русски: показанное может быть переводом («Fm» → «Фт»).</summary>
    private static string? Russian(string? name)
    {
        var n = name?.Trim();
        return string.IsNullOrEmpty(n) ? n : AL.Services.Lang.Ru(n);
    }

    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        var full = parameter as string == "long" ? DescriptionOf(value as string) : FullNameOf(value as string);
        return full is null ? null : AL.Services.Lang.T(full);
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        => throw new NotSupportedException();
}
