using System;
using System.Globalization;
using System.Windows.Data;
using System.Windows.Markup;
using AL.Services;

namespace AL.Views;

/// <summary>
/// ПЕРЕВОД НАДПИСИ ПРЯМО В РАЗМЕТКЕ: <c>Content="{views:Loc Записать}"</c>.
///
/// Возвращает не строку, а ПРИВЯЗКУ — потому надпись и меняется на ходу, без перезапуска: при
/// смене языка <see cref="Lang"/> поднимает уведомление, привязка пересчитывается, и текст
/// заменяется сам. Вернув готовую строку, мы получили бы надписи, застывшие на языке,
/// который стоял в миг открытия окна.
///
/// Привязка идёт к <see cref="Lang.CodeNow"/>, а сама надпись передаётся ПАРАМЕТРОМ
/// преобразователя. Прямая привязка к словарю («[ключ]») не годится: путь привязки WPF
/// разбирает запятые внутри скобок как разделители, а в надписях запятых полно.
/// </summary>
[MarkupExtensionReturnType(typeof(object))]
public sealed class LocExtension : MarkupExtension
{
    public LocExtension()
    {
    }

    public LocExtension(string key) => Key = key;

    /// <summary>Русская надпись — она же ключ перевода.</summary>
    public string Key { get; set; } = string.Empty;

    public override object ProvideValue(IServiceProvider serviceProvider)
        => new Binding(nameof(Lang.CodeNow))
        {
            Source = Lang.Current,
            Mode = BindingMode.OneWay,
            Converter = LocConverter.Instance,
            ConverterParameter = Key,
        }.ProvideValue(serviceProvider);
}

/// <summary>
/// Преобразователь перевода. Работает двумя способами:
/// • параметр задан — переводится ОН (так работает <see cref="LocExtension"/>: привязка
///   нужна лишь затем, чтобы пересчитаться при смене языка);
/// • параметра нет — переводится само значение привязки. Так переводятся надписи, которые
///   приходят из кода: подписи пунктов меню, заголовки окон, названия кнопок.
/// </summary>
public sealed class LocConverter : IValueConverter
{
    public static readonly LocConverter Instance = new();

    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
        => parameter is string key ? Lang.T(key) : Lang.T(value as string);

    /// <summary>
    /// ОБРАТНО НИЧЕГО НЕ ПЕРЕВОДИМ. Переводом оформляют надписи «только для просмотра», и
    /// обратный ход не случается вовсе; исключение здесь было бы опасно (поставь кто-нибудь
    /// перевод на правимую ячейку — правка уронила бы программу), а обратный перевод — тем
    /// более: он переписал бы ЗНАЧЕНИЕ ПОЛЬЗОВАТЕЛЯ, случайно совпавшее с нашей надписью.
    /// </summary>
    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        => value as string ?? string.Empty;
}

/// <summary>
/// Преобразователь ИМЕНИ ПОЛЯ: переводятся только встроенные поля Системы (см.
/// <see cref="Lang.Field"/>). Ставится на заголовки столбцов-имён и на строку «Поле» в
/// формах — там, где рядом с нашими полями стоят заведённые пользователем. Служебные поля
/// показываются сокращённо («Рабочее время» → «Рв», см. <see cref="TraitTooltipConverter.ShortOf"/>).
/// </summary>
public sealed class LocFieldConverter : IValueConverter
{
    public static readonly LocFieldConverter Instance = new();

    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
        => Lang.Field(TraitTooltipConverter.ShortOf(value as string));

    /// <summary>Обратно ничего не переводим: правимых полей с этим преобразователем нет.</summary>
    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        => value as string ?? string.Empty;
}
