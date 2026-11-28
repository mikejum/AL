using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using AL.Services;

namespace AL.Views;

public static class BackNavigation
{
    public static bool Press(DependencyObject root)
    {
        var button = Find(root);
        if (button is null) return false;
        button.Focus();
        button.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        if (button.Command is System.Windows.Input.RoutedCommand routed)
        {
            if (routed.CanExecute(button.CommandParameter, button.CommandTarget ?? button))
                routed.Execute(button.CommandParameter, button.CommandTarget ?? button);
        }
        else if (button.Command is { } command && command.CanExecute(button.CommandParameter))
            command.Execute(button.CommandParameter);
        return true;
    }

    private static Button? Find(DependencyObject root)
    {
        if (root is UIElement { IsVisible: false }) return null;
        if (root is Button b && b.IsEnabled && Lang.Ru(b.Content as string) == "Назад") return b;
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
            if (Find(VisualTreeHelper.GetChild(root, i)) is { } found) return found;
        return null;
    }
}
