using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Threading;
using AL.Services;
using AL.ViewModels;

namespace AL.Views;

/// <summary>
/// СПИСОК КНОПКИ «РАЗДЕЛИТЬ» (задание пользователя, 27.10.2026) в окнах выбора частей «Разобрать» и веществ «Разложить»: пункты
/// переключателя (<see cref="DivideSwitch"/>), выбранный – жирным; выбор – <see cref="IDivideWindow.ChooseDivide"/>.
/// </summary>
public static class DivideMenu
{
    public static ContextMenu? Open(Button main, Button arrow, IDivideWindow window)
    {
        if (window.Switch is not { } sw)
        {
            return null;
        }

        EditFlow.CommitAllEdits(main);
        var menu = new ContextMenu
        {
            Style = Application.Current?.TryFindResource("PlainContextMenu") as Style,
            PlacementTarget = main,
            Placement = PlacementMode.Bottom,
            MinWidth = main.ActualWidth + arrow.ActualWidth
        };
        var itemStyle = Application.Current?.TryFindResource("PlainMenuItem") as Style;
        foreach (var kind in sw.Choices)
        {
            var item = new MenuItem
            {
                Header = Lang.T(DivideSwitch.TextOf(kind)),
                Style = itemStyle,
                FontWeight = kind == sw.Chosen ? FontWeights.Bold : FontWeights.Normal
            };
            var k = kind;
            // Отложенно: меню сперва закрывается, а выбор может закрыть и само окно.
            item.Click += (_, _) => main.Dispatcher.BeginInvoke(new Action(() => window.ChooseDivide(k)), DispatcherPriority.Normal);
            menu.Items.Add(item);
        }

        menu.IsOpen = true;
        return menu;
    }
}
