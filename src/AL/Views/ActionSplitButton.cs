using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Media;
using AL.Services;
using AL.ViewModels;

namespace AL.Views;

/// <summary>
/// КНОПКА ДЕЙСТВИЯ С ВЫПАДАЮЩЕЙ ЧАСТЬЮ (решение пользователя, 07.10.2026) – в окнах «2. Выбрать объект» и
/// «3. Выбрать операцию». Левая часть – выбранное действие («Собрать в целое»): нажатие выполняет его, как
/// прежняя кнопка «Выбрать для …» (её же нажимает Ctrl+Enter – пометка <see cref="ActionButton"/>). Стрелка
/// справа – список действий окна с номерами (Alt+№); выбор в списке меняет отбор окна, но не выполняет.
/// Притушенные на этой базе действия в списке недоступны. Модель – <see cref="ActionHostViewModel"/>
/// (свойство <see cref="Host"/>).
/// </summary>
public sealed class ActionSplitButton : StackPanel
{
    public static readonly DependencyProperty HostProperty =
        DependencyProperty.Register(nameof(Host), typeof(ActionHostViewModel), typeof(ActionSplitButton),
            new PropertyMetadata(null));

    public ActionHostViewModel? Host
    {
        get => (ActionHostViewModel?)GetValue(HostProperty);
        set => SetValue(HostProperty, value);
    }

    /// <summary>Нажата левая часть – выполнить выбранное действие.</summary>
    public event RoutedEventHandler? Run;

    private readonly Button _main;
    private readonly Button _arrow;

    public ActionSplitButton()
    {
        Orientation = Orientation.Horizontal;
        VerticalAlignment = VerticalAlignment.Center;

        _main = new Button { MinWidth = 180, Padding = new Thickness(16, 7, 16, 7), VerticalAlignment = VerticalAlignment.Stretch };
        ActionButton.SetIsAction(_main, true);
        _main.SetBinding(ContentControl.ContentProperty, new Binding("Host.ButtonText")
        {
            Source = this,
            Converter = new LocConverter()
        });
        // Отчёт-список («Текущие», «Плановые», «Все объекты») выполнять нечего – кнопка притушена (08.10.2026).
        _main.SetBinding(IsEnabledProperty, new Binding("Host.CanRun") { Source = this, FallbackValue = true });
        _main.Click += (s, e) => Run?.Invoke(this, e);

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

    /// <summary>Раскрыть список действий под кнопкой (возвращает раскрытое меню – для проверок).</summary>
    public ContextMenu? OpenList()
    {
        if (Host is not { } host)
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

        foreach (var entry in host.Entries)
        {
            var item = new MenuItem
            {
                Header = entry.ListText,
                Style = itemStyle,
                IsEnabled = !entry.Target.IsDimmed,
                FontWeight = ReferenceEquals(entry, host.ActiveEntry) ? FontWeights.Bold : FontWeights.Normal,
                ToolTip = entry.Target.IsDimmed ? entry.Target.DimmedTip : null
            };
            ToolTipService.SetShowOnDisabled(item, true);

            // Притушенный пункт – серым: свой шаблон пункта цвета недоступности не знает.
            if (entry.Target.IsDimmed)
            {
                item.Foreground = Brushes.Gray;
            }

            var chosen = entry;
            item.Click += (_, _) =>
                // Отложенно: меню сперва закрывается, а смена действия перестраивает окно.
                Dispatcher.BeginInvoke(new Action(() => host.Select(chosen)),
                    System.Windows.Threading.DispatcherPriority.Background);
            menu.Items.Add(item);
            if (entry.SeparatorAfter)
            {
                menu.Items.Add(new Separator { Style = Application.Current?.TryFindResource("PlainMenuSeparator") as Style });
            }
        }

        // Меню забирает фокус, но выбранная операция остаётся активным контекстом действия.
        DependencyObject? parent = this;
        while (parent is not null && parent is not CurrentOperationsView)
            parent = VisualTreeHelper.GetParent(parent);
        if (parent is CurrentOperationsView operations)
        {
            menu.Opened += (_, _) =>
            {
                operations.Resources[SystemColors.InactiveSelectionHighlightBrushKey] = SystemColors.HighlightBrush;
                operations.Resources[SystemColors.InactiveSelectionHighlightTextBrushKey] = SystemColors.HighlightTextBrush;
                SelectionLook.SetHoldActive(operations, true);
            };
            menu.Closed += (_, _) =>
            {
                operations.Resources.Remove(SystemColors.InactiveSelectionHighlightBrushKey);
                operations.Resources.Remove(SystemColors.InactiveSelectionHighlightTextBrushKey);
                SelectionLook.SetHoldActive(operations, false);
            };
        }

        menu.IsOpen = true;
        return menu;
    }

    /// <summary>Перевод подписи кнопки (подписи действий – русские, как в меню).</summary>
    private sealed class LocConverter : IValueConverter
    {
        public object Convert(object? value, Type targetType, object? parameter, System.Globalization.CultureInfo culture)
            => value is string s ? Lang.T(s) : string.Empty;

        public object ConvertBack(object? value, Type targetType, object? parameter, System.Globalization.CultureInfo culture)
            => Binding.DoNothing;
    }
}
