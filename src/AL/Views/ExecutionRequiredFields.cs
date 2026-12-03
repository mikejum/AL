using System.Globalization;
using System.Windows;
using System.Windows.Data;
using AL.Services;
using AL.ViewModels;

namespace AL.Views;

/// <summary>Пометки обязательных полей только в окнах выполнения. Имена полей и заголовки данных не меняются.</summary>
public static class ExecutionRequiredFields
{
    public static readonly DependencyProperty EnabledProperty = DependencyProperty.RegisterAttached(
        "Enabled", typeof(bool), typeof(ExecutionRequiredFields),
        new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.Inherits));
    public static bool GetEnabled(DependencyObject target) => (bool)target.GetValue(EnabledProperty);
    public static void SetEnabled(DependencyObject target, bool value) => target.SetValue(EnabledProperty, value);

    public static bool IsRequired(string name, bool forceCost)
        => Lang.Ru(name) is "Название" or "Число" or "Единица измерения" or "Ед. измерения" or "Ед." or "Момент операции"
            || forceCost && Lang.Ru(name) is "Цена" or "Работа выполнена";
}

public sealed class ExecutionFieldCaptionConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        var name = value is FieldEntry field ? field.Name : value as string ?? string.Empty;
        var caption = parameter as string == "header" ? name
            : (string)LocFieldConverter.Instance.Convert(value, targetType, null, culture);
        return caption + (ExecutionRequiredFields.IsRequired(name, UserSettings.Current.ForceCostCalculation) ? " *" : string.Empty);
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
        => Binding.DoNothing;
}
