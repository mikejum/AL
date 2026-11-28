using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;

namespace AL.Views;

/// <summary>Отчёт с деревом строк: раскрыть либо свернуть ветвь строки (кружок первого столбца).</summary>
public interface IRowTree
{
    void ToggleRow(System.Data.DataRowView row);
}

/// <summary>
/// ПЕРВЫЙ СТОЛБЕЦ ОТЧЁТА ДЕРЕВОМ (решения пользователя, 15.10.2026: «Остатки и обороты», затем «Трассировка»): отступ ступени, кружок с
/// плюсом/минусом – значок раскрытия деревьев «TreeExpander»; у строки без ветвей место пустое, подписи одной ступени стоят ровно.
/// КАК В ДЕРЕВЕ «СВОЙСТВ»: кружок по центру ячейки шириной 16, подпись – через 5 точек, ступень – 16. Служебные столбцы строки:
/// «__depth» (ступень), «__toggle» (0 – ветвей нет, 1 – свёрнуто, 2 – раскрыто). Нажатие – <see cref="IRowTree"/> у DataContext таблицы.
/// </summary>
public static class ReportTreeColumn
{
    /// <summary>Шаг отступа ступени, точки (как ObjectHistoryNode.Step).</summary>
    public const double Step = 16;

    /// <summary>Добавка к подобранной ширине первого столбца: кружок и отступ шире пробелов подписи.</summary>
    public const double ExtraWidth = 24;

    /// <summary>Столбец-дерево вместо текстового: шапка, ширина и ключ – прежние, подпись – та же привязка, без пробелов отступа.</summary>
    public static DataGridTemplateColumn From(DataGridColumn text, string labelPath)
    {
        var toggle = new FrameworkElementFactory(typeof(ToggleButton));
        toggle.SetValue(FrameworkElement.StyleProperty, Application.Current.FindResource("TreeExpander"));
        toggle.SetValue(ToggleButton.ClickModeProperty, ClickMode.Press);
        toggle.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
        toggle.SetValue(FrameworkElement.HorizontalAlignmentProperty, HorizontalAlignment.Center);
        toggle.SetBinding(ToggleButton.IsCheckedProperty, new Binding("[__toggle]") { Converter = Open.Instance, Mode = BindingMode.OneWay });
        toggle.SetBinding(UIElement.VisibilityProperty, new Binding("[__toggle]") { Converter = HasBranches.Instance });
        toggle.AddHandler(ButtonBase.ClickEvent, new RoutedEventHandler(OnToggle));

        var label = new FrameworkElementFactory(typeof(TextBlock));
        label.SetBinding(TextBlock.TextProperty, new Binding(labelPath) { Converter = TrimIndent.Instance });
        label.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
        label.SetValue(FrameworkElement.MarginProperty, new Thickness(5, 0, 4, 0));   // как Padding подписи в «Свойствах»
        label.SetValue(TextBlock.TextTrimmingProperty, TextTrimming.CharacterEllipsis);

        var slot = new FrameworkElementFactory(typeof(Grid));
        slot.SetValue(FrameworkElement.WidthProperty, 16d);
        slot.SetBinding(FrameworkElement.MarginProperty, new Binding("[__depth]") { Converter = Indent.Instance });
        slot.AppendChild(toggle);

        var panel = new FrameworkElementFactory(typeof(DockPanel));
        panel.AppendChild(slot);
        panel.AppendChild(label);

        return new DataGridTemplateColumn
        {
            Header = text.Header,
            HeaderStyle = text.HeaderStyle,
            Width = text.Width,
            MinWidth = text.MinWidth,
            SortMemberPath = text.SortMemberPath,
            CanUserSort = false,
            CellTemplate = new DataTemplate { VisualTree = panel }
        };
    }

    /// <summary>Нажатие пришлось на кружок (двойное нажатие на него – не раскрытие строки сверху).</summary>
    public static bool IsToggle(DependencyObject? source)
    {
        for (var node = source; node is not null and not DataGridCell; node = node is System.Windows.Media.Visual or System.Windows.Media.Media3D.Visual3D
                 ? System.Windows.Media.VisualTreeHelper.GetParent(node)
                 : LogicalTreeHelper.GetParent(node))
        {
            if (node is ToggleButton)
            {
                return true;
            }
        }

        return false;
    }

    private static void OnToggle(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        if (sender is FrameworkElement { DataContext: System.Data.DataRowView row } element
            && FindRow(element) is { } container
            && ItemsControl.ItemsControlFromItemContainer(container) is DataGrid { DataContext: IRowTree tree })
        {
            tree.ToggleRow(row);
        }
    }

    private static DataGridRow? FindRow(DependencyObject element)
    {
        for (var node = element; node is not null; node = System.Windows.Media.VisualTreeHelper.GetParent(node))
        {
            if (node is DataGridRow r)
            {
                return r;
            }
        }

        return null;
    }

    private sealed class Indent : IValueConverter
    {
        public static readonly Indent Instance = new();

        public object Convert(object value, System.Type t, object p, System.Globalization.CultureInfo c)
            => new Thickness(4 + (value is int d ? d : 0) * Step, 0, 0, 0);

        public object ConvertBack(object v, System.Type t, object p, System.Globalization.CultureInfo c) => Binding.DoNothing;
    }

    private sealed class Open : IValueConverter
    {
        public static readonly Open Instance = new();

        public object Convert(object value, System.Type t, object p, System.Globalization.CultureInfo c) => value is 2;

        public object ConvertBack(object v, System.Type t, object p, System.Globalization.CultureInfo c) => Binding.DoNothing;
    }

    /// <summary>Нет ветвей – кружка нет, но место за ним (Hidden): подписи одной ступени стоят ровно.</summary>
    private sealed class HasBranches : IValueConverter
    {
        public static readonly HasBranches Instance = new();

        public object Convert(object value, System.Type t, object p, System.Globalization.CultureInfo c)
            => value is 1 or 2 ? Visibility.Visible : Visibility.Hidden;

        public object ConvertBack(object v, System.Type t, object p, System.Globalization.CultureInfo c) => Binding.DoNothing;
    }

    /// <summary>Подпись без пробелов отступа (отступ рисует дерево; в выгрузке пробелы остаются). ⚠️ Отступ – неразрывные пробелы (U+00A0).</summary>
    private sealed class TrimIndent : IValueConverter
    {
        public static readonly TrimIndent Instance = new();

        public object Convert(object value, System.Type t, object p, System.Globalization.CultureInfo c)
            => (value as string)?.TrimStart() ?? string.Empty;

        public object ConvertBack(object v, System.Type t, object p, System.Globalization.CultureInfo c) => Binding.DoNothing;
    }
}
