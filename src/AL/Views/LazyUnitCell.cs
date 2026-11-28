using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;
using AL.ViewModels;

namespace AL.Views;

/// <summary>
/// ЯЧЕЙКА «ЕД.» СПИСКОВ ОБЪЕКТОВ, ПОКА ЕЁ НЕ НАЖАЛИ (07.10.2026; замер – тест 175): та же надпись и та же галочка,
/// что у списка единиц (<see cref="NumberUnitColumns.PlainComboTemplate"/>: отступы, цвет текста по выделению), но без
/// самого списка. Нажали – на месте надписи встаёт настоящий список (<see cref="NumberUnitColumns.ComboCell"/>) и
/// сразу раскрывается; дальше ячейка живёт с ним. Вариант один (галочки нет) – список не нужен вовсе.
/// </summary>
public sealed class LazyUnitCell : Border
{
    private readonly TextBlock _text = new() { VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Left };

    private readonly Path _arrow = new()
    {
        VerticalAlignment = VerticalAlignment.Center,
        Margin = new Thickness(6, 0, 2, 0),
        Data = Geometry.Parse("M0,0 L4,4 L8,0"),
        StrokeThickness = 1.5,
    };

    private bool _real;

    public LazyUnitCell()
    {
        Style = LookStyle.Value;
        Background = Brushes.Transparent;
        Padding = new Thickness(4, 0, 2, 0);
        Cursor = Cursors.Hand;

        // Цвет – свой, а не унаследованный: неявный стиль текста перекрывал цвет выделенной строки (как в списке).
        var color = new Binding { Source = this, Path = new PropertyPath(TextElement.ForegroundProperty) };
        _text.SetBinding(TextBlock.ForegroundProperty, color);
        _arrow.SetBinding(Shape.StrokeProperty, color);
        _text.SetBinding(TextBlock.TextProperty, new Binding($"[{NumberUnitPreview.UnitColumn}]") { Mode = BindingMode.OneWay });
        _arrow.SetBinding(VisibilityProperty, new Binding($"[{NumberUnitPreview.ChoicesColumn}].CanChoose")
        {
            Converter = ChoosableToVisibility.Instance
        });
        // Вариант один – ячейка не отзывается на мышь, нажатие уходит строке (как у списка).
        SetBinding(IsHitTestVisibleProperty, new Binding($"[{NumberUnitPreview.ChoicesColumn}].CanChoose"));

        var dock = new DockPanel { LastChildFill = true };
        DockPanel.SetDock(_arrow, Dock.Right);
        dock.Children.Add(_arrow);
        dock.Children.Add(_text);
        Child = dock;
    }

    protected override void OnPreviewMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        base.OnPreviewMouseLeftButtonDown(e);
        if (_real || _arrow.Visibility != Visibility.Visible)
        {
            return;
        }

        // Настоящий список – на месте надписи; раскрыть, когда разложится (нажатие дойдёт и до таблицы – строка выделится).
        _real = true;
        ClearValue(StyleProperty);
        Padding = new Thickness(0);
        Cursor = null;
        var combo = (FrameworkElement)NumberUnitColumns.ComboCell.Value.LoadContent();
        // Выбор единицы – пересчёт «Числа» (обработчик шаблона LoadContent не подключает, см. NumberUnitColumns).
        combo.AddHandler(System.Windows.Controls.Primitives.Selector.SelectionChangedEvent,
            new SelectionChangedEventHandler(NumberUnitColumns.OnUnitChanged));
        Child = combo;
        Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(() =>
        {
            if (combo is ComboBox { IsLoaded: true } box)
            {
                box.IsDropDownOpen = true;
            }
        }));
    }

    /// <summary>Галочка видна, если выбирать есть из чего; иначе – место остаётся (как у списка: Hidden).</summary>
    private sealed class ChoosableToVisibility : IValueConverter
    {
        public static readonly ChoosableToVisibility Instance = new();

        public object Convert(object? value, Type targetType, object? parameter, System.Globalization.CultureInfo culture)
            => value is true ? Visibility.Visible : Visibility.Hidden;

        public object ConvertBack(object? value, Type targetType, object? parameter, System.Globalization.CultureInfo culture)
            => Binding.DoNothing;
    }

    /// <summary>
    /// Цвет текста – правилами списка единиц (PlainComboTemplate): по умолчанию чёрный; белый только на СИНЕМ (активном)
    /// выделении списка, в таблицах с синей подсветкой и при удержании выделения правым меню.
    /// </summary>
    private static readonly Lazy<Style> LookStyle = new(() => (Style)System.Windows.Markup.XamlReader.Parse(
        """
        <Style TargetType="Border"
               xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
               xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml"
               xmlns:views="clr-namespace:AL.Views;assembly=AL">
          <Setter Property="TextElement.Foreground" Value="{x:Static SystemColors.ControlTextBrush}" />
          <Style.Triggers>
            <MultiDataTrigger>
              <MultiDataTrigger.Conditions>
                <Condition Binding="{Binding IsSelected, RelativeSource={RelativeSource AncestorType=DataGridCell}}" Value="True" />
                <Condition Binding="{Binding (Selector.IsSelectionActive), RelativeSource={RelativeSource AncestorType=DataGridCell}}" Value="True" />
                <Condition Binding="{Binding (views:EditFlow.Enabled), RelativeSource={RelativeSource AncestorType=DataGrid}}" Value="False" />
              </MultiDataTrigger.Conditions>
              <Setter Property="TextElement.Foreground" Value="White" />
            </MultiDataTrigger>
            <MultiDataTrigger>
              <MultiDataTrigger.Conditions>
                <Condition Binding="{Binding IsSelected, RelativeSource={RelativeSource AncestorType=DataGridCell}}" Value="True" />
                <Condition Binding="{Binding (views:EditFlow.Highlight), RelativeSource={RelativeSource AncestorType=DataGrid}}" Value="True" />
              </MultiDataTrigger.Conditions>
              <Setter Property="TextElement.Foreground" Value="White" />
            </MultiDataTrigger>
            <MultiDataTrigger>
              <MultiDataTrigger.Conditions>
                <Condition Binding="{Binding IsSelected, RelativeSource={RelativeSource AncestorType=DataGridCell}}" Value="True" />
                <Condition Binding="{Binding (views:SelectionLook.HoldActive), RelativeSource={RelativeSource AncestorType=DataGridCell}}" Value="True" />
              </MultiDataTrigger.Conditions>
              <Setter Property="TextElement.Foreground" Value="White" />
            </MultiDataTrigger>
          </Style.Triggers>
        </Style>
        """));
}
