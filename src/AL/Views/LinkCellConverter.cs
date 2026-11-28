using System.Globalization;
using System.Windows.Data;
using AL.ViewModels;

namespace AL.Views;

/// <summary>
/// Ячейка ссылочного поля таблицы «Свойств» (связь с субъектом, решение пользователя, 10.10.2026): в столбце – ключ субъекта,
/// показывается его имя (<see cref="ReferenceTableViewModel.LinkText"/>).
/// </summary>
public sealed class LinkCellConverter : IValueConverter
{
    private readonly ReferenceTableViewModel _owner;

    public LinkCellConverter(ReferenceTableViewModel owner) => _owner = owner;

    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) => _owner.LinkText(value);

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        => throw new NotSupportedException();
}
