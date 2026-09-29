using System;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace AL.Views;

/// <summary>
/// Поле даты с календарём — единое для полос отбора и прочих мест, где нужна одна дата.
/// Тот же вид, что у поля-даты в окнах операций: значение и кнопка календаря.
/// </summary>
public partial class DateBox : UserControl
{
    private const string Format = "dd-MM-yyyy";

    public static readonly DependencyProperty SelectedDateProperty =
        DependencyProperty.Register(nameof(SelectedDate), typeof(DateTime?), typeof(DateBox),
            new FrameworkPropertyMetadata(null,
                FrameworkPropertyMetadataOptions.BindsTwoWayByDefault, OnSelectedDateChanged));

    public DateTime? SelectedDate
    {
        get => (DateTime?)GetValue(SelectedDateProperty);
        set => SetValue(SelectedDateProperty, value);
    }

    public DateBox()
    {
        InitializeComponent();
        Show(SelectedDate);
    }

    private static void OnSelectedDateChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is DateBox box)
        {
            box.Show(e.NewValue as DateTime?);
        }
    }

    private void Show(DateTime? value)
    {
        Text.Text = value?.ToString(Format, CultureInfo.CurrentCulture) ?? string.Empty;
        Days.SelectedDate = value;
    }

    /// <summary>Выбор в календаре: закрываем окошко ОТЛОЖЕННО — иначе привязка не успеет.</summary>
    private void OnDayPicked(object sender, SelectionChangedEventArgs e)
    {
        if (Days.SelectedDate is { } day)
        {
            SelectedDate = day.Date;
        }

        Dispatcher.BeginInvoke(new Action(() => Pick.IsChecked = false),
            System.Windows.Threading.DispatcherPriority.Background);
    }

    private void OnTextChanged(object sender, RoutedEventArgs e) => ParseText();

    private void OnTextKey(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            ParseText();
        }
    }

    /// <summary>Разобрать введённое вручную. Непонятное — вернуть прежнее значение.</summary>
    private void ParseText()
    {
        if (DateTime.TryParseExact(Text.Text.Trim(), Format,
                CultureInfo.CurrentCulture, DateTimeStyles.None, out var parsed))
        {
            SelectedDate = parsed.Date;
            return;
        }

        if (string.IsNullOrWhiteSpace(Text.Text))
        {
            SelectedDate = null;
            return;
        }

        Show(SelectedDate);
    }
}
