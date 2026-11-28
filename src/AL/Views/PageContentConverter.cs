using System.Globalization;
using System.Windows.Data;
using AL.ViewModels;

namespace AL.Views;

/// <summary>
/// СОДЕРЖИМОЕ ПРАВОЙ ПАНЕЛИ: окно действия, живущее в окне выбора («2. Выбрать объект», «3. Выбрать операцию»), показывается
/// разметкой самого окна выбора (решение пользователя, 07.10.2026). Содержимое панели при смене действия не меняется, и
/// разметка списка не строится заново – меняется только её модель (см. шаблоны ObjectChooserViewModel в Templates.xaml).
/// </summary>
public sealed class PageContentConverter : IValueConverter
{
    public static readonly PageContentConverter Instance = new();

    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture) => Shown(value);

    /// <summary>Что показывает правая панель для страницы (общее с PageCache).</summary>
    public static object? Shown(object? value) => value is NavItemViewModel { Host: { } host } ? host : value;

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        => Binding.DoNothing;
}
