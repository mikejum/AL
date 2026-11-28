using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Threading;
using AL.Services;
using AL.ViewModels;

namespace AL.Views;

/// <summary>
/// СПИСОК КНОПКИ «УДАЛИТЬ» НОВОЙ КНОПКИ (задание пользователя, 27.10.2026) в окнах передачи, «Выплатить зарплату», «Потребить»: пункты
/// переключателя (<see cref="GiveSwitch"/>), выбранный – жирным; выбор – <see cref="IGiveWindow.ChooseGive"/>.
/// </summary>
public static class GiveMenu
{
    public static ContextMenu? Open(Button main, Button arrow, IGiveWindow window, bool receiving = false)
    {
        if (window.GiveSwitch is not { } sw)
        {
            return null;
        }

        // Список может закрыть текущее окно: последнее редактируемое значение тоже должно попасть в черновик.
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
                Header = Lang.T(receiving && kind == GiveKind.Transfer ? "Получить" : GiveSwitch.TextOf(kind)),
                Style = itemStyle,
                FontWeight = kind == sw.Chosen ? FontWeights.Bold : FontWeights.Normal
            };
            var k = kind;
            // Отложенно: меню сперва закрывается, а выбор может закрыть и само окно.
            item.Click += (_, _) => main.Dispatcher.BeginInvoke(new Action(() => window.ChooseGive(k)), DispatcherPriority.Normal);
            menu.Items.Add(item);
        }

        menu.IsOpen = true;
        return menu;
    }
}
