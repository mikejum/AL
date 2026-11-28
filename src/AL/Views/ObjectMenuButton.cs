using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Media;
using AL.Services;
using AL.ViewModels;

namespace AL.Views;

/// <summary>
/// НОВАЯ КНОПКА-СПИСОК «1. ОБЪЕКТЫ» (задание пользователя, 27.10.2026) – по образцу <see cref="ActionSplitButton"/>: левая часть –
/// выбранный пункт (нажатие выполняет, у списков притушена), стрелка – пункты <see cref="ObjectMenuViewModel"/>. Заменит прежнюю
/// кнопку действий, когда действия заработают.
/// </summary>
public sealed class ObjectMenuButton : StackPanel
{
    public static readonly DependencyProperty MenuProperty =
        DependencyProperty.Register(nameof(Menu), typeof(ObjectMenuViewModel), typeof(ObjectMenuButton),
            new PropertyMetadata(null));

    public ObjectMenuViewModel? Menu
    {
        get => (ObjectMenuViewModel?)GetValue(MenuProperty);
        set => SetValue(MenuProperty, value);
    }

    /// <summary>Нажата левая часть – выполнить выбранный пункт (строки собирает окно списка).</summary>
    public event RoutedEventHandler? Run;

    private readonly Button _main;
    private readonly Button _arrow;

    public ObjectMenuButton()
    {
        Orientation = Orientation.Horizontal;
        VerticalAlignment = VerticalAlignment.Center;

        _main = new Button { MinWidth = 160, Padding = new Thickness(16, 7, 16, 7), VerticalAlignment = VerticalAlignment.Stretch };
        _main.SetBinding(ContentControl.ContentProperty, new Binding("Menu.ButtonText")
        {
            Source = this,
            Converter = new LocConverter()
        });
        _main.SetBinding(IsEnabledProperty, new Binding("Menu.CanRun") { Source = this, FallbackValue = false });
        _main.Click += (s, e) => Run?.Invoke(this, e);
        _main.AllowDrop = true;
        _main.DragOver += (_, e) =>
        {
            e.Effects = _main.IsEnabled && e.Data.GetDataPresent(ChosenTableController.DragFormat)
                ? DragDropEffects.Copy : DragDropEffects.None;
            e.Handled = true;
        };
        _main.Drop += (_, e) =>
        {
            e.Handled = true;
            if (!_main.IsEnabled || !e.Data.GetDataPresent(ChosenTableController.DragFormat))
            {
                e.Effects = DragDropEffects.None;
                return;
            }
            e.Effects = DragDropEffects.Copy;
            Dispatcher.BeginInvoke(new Action(() => Run?.Invoke(this, new RoutedEventArgs())));
        };
        ActionButton.SetIsAction(_main, true);   // Ctrl+Enter – её нажимает (28.10.2026: прежняя кнопка действий скрыта)

        _arrow = new Button
        {
            Focusable = false,
            Width = 30,
            Margin = new Thickness(-1, 0, 0, 0),
            Padding = new Thickness(0),
            VerticalAlignment = VerticalAlignment.Stretch,
            ToolTip = Lang.T("Выбрать действие"),
            Content = new System.Windows.Shapes.Path
            {
                Data = Geometry.Parse("M0,0 L10,0 L5,6 Z"),
                Fill = Brushes.Black,
                Width = 10,
                Height = 6,
                Stretch = Stretch.Fill,
                VerticalAlignment = VerticalAlignment.Center,
                HorizontalAlignment = HorizontalAlignment.Center
            }
        };
        _arrow.Click += (_, _) => OpenList();

        Children.Add(_main);
        Children.Add(_arrow);
    }

    /// <summary>Раскрыть список под кнопкой (возвращает меню – для проверок).</summary>
    public ContextMenu? OpenList()
    {
        if (Menu is not { } model)
        {
            return null;
        }

        EditFlow.CommitAllEdits(this);
        var menu = new ContextMenu
        {
            Style = Application.Current?.TryFindResource("PlainContextMenu") as Style,
            PlacementTarget = this,
            Placement = PlacementMode.Bottom,
            MinWidth = ActualWidth
        };
        var itemStyle = Application.Current?.TryFindResource("PlainMenuItem") as Style;

        foreach (var entry in model.Entries)
        {
            var dimmed = ObjectMenuViewModel.IsDimmed(entry);
            var item = new MenuItem
            {
                Header = entry.ListText,
                Style = itemStyle,
                IsEnabled = !dimmed,
                FontWeight = ReferenceEquals(entry, model.Chosen) ? FontWeights.Bold : FontWeights.Normal,
                ToolTip = dimmed ? entry.List?.Target.DimmedTip : null
            };
            ToolTipService.SetShowOnDisabled(item, true);
            if (dimmed)
            {
                item.Foreground = Brushes.Gray;
            }

            var chosen = entry;
            item.Click += (_, _) =>
                // Отложенно: меню сперва закрывается, а смена списка перестраивает окно.
                Dispatcher.BeginInvoke(new Action(() => model.Select(chosen)),
                    System.Windows.Threading.DispatcherPriority.Background);
            menu.Items.Add(item);
            if (entry.SeparatorAfter)
            {
                menu.Items.Add(new Separator { Style = Application.Current?.TryFindResource("PlainMenuSeparator") as Style });
            }
        }

        DependencyObject? parent = this;
        while (parent is not null && parent is not CurrentObjectsView)
            parent = VisualTreeHelper.GetParent(parent);
        if (parent is CurrentObjectsView objects)
            SelectionLook.HoldWhileOpen(menu, objects);

        menu.IsOpen = true;
        return menu;
    }

    /// <summary>Подпись левой части – для проверок.</summary>
    public string MainText => _main.Content?.ToString() ?? string.Empty;

    private sealed class LocConverter : IValueConverter
    {
        public object Convert(object? value, Type targetType, object? parameter, System.Globalization.CultureInfo culture)
            => value is string s ? Lang.T(s) : string.Empty;

        public object ConvertBack(object? value, Type targetType, object? parameter, System.Globalization.CultureInfo culture)
            => Binding.DoNothing;
    }
}
