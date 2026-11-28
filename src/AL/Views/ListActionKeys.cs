using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Media3D;

namespace AL.Views;

public enum ListAction
{
    None, Add, Delete, Edit, Copy, Composite
}

/// <summary>Клавиши списков отчётов, форм и шаблонов выполняют те же действия, что кнопки панели.</summary>
public static class ListActionKeys
{
    public static readonly DependencyProperty EnabledProperty = DependencyProperty.RegisterAttached(
        "Enabled", typeof(bool), typeof(ListActionKeys), new PropertyMetadata(false));

    public static bool GetEnabled(DependencyObject obj) => (bool)obj.GetValue(EnabledProperty);
    public static void SetEnabled(DependencyObject obj, bool value) => obj.SetValue(EnabledProperty, value);

    public static readonly DependencyProperty ActionProperty = DependencyProperty.RegisterAttached(
        "Action", typeof(ListAction), typeof(ListActionKeys), new PropertyMetadata(ListAction.None));

    public static ListAction GetAction(DependencyObject obj) => (ListAction)obj.GetValue(ActionProperty);
    public static void SetAction(DependencyObject obj, ListAction value) => obj.SetValue(ActionProperty, value);

    /// <summary>Выбирает список в показанной панели, даже если клавиатурный фокус остался за её пределами.</summary>
    public static bool TryRunIn(DependencyObject? host, Key key, ModifierKeys modifiers,
        DependencyObject? source = null, bool repeat = false)
    {
        if (host is null || key is not (Key.Insert or Key.Delete or Key.F4 or Key.F5)
            || FindScope(host) is not { } scope) return false;
        return TryRun(scope, key, modifiers, source, repeat);
    }

    public static bool TryRun(FrameworkElement scope, Key key, ModifierKeys modifiers,
        DependencyObject? source = null, bool repeat = false)
    {
        var action = (key, modifiers) switch
        {
            (Key.Insert, ModifierKeys.None) => ListAction.Add,
            (Key.Delete, ModifierKeys.None) => ListAction.Delete,
            (Key.F4, ModifierKeys.None) => ListAction.Edit,
            (Key.F5, ModifierKeys.None) => ListAction.Copy,
            (Key.Insert, ModifierKeys.Shift) => ListAction.Composite,
            _ => ListAction.None
        };
        if (action == ListAction.None || IsEditor(source, key)) return false;
        var button = FindButton(scope, action);
        if (button is null) return false;
        if (repeat || !button.IsEnabled) return true;

        button.Focus();
        button.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent, button));
        var parameter = button.CommandParameter;
        if (button.Command is RoutedCommand routed)
        {
            var target = button.CommandTarget ?? button;
            if (routed.CanExecute(parameter, target)) routed.Execute(parameter, target);
        }
        else if (button.Command?.CanExecute(parameter) == true)
        {
            button.Command.Execute(parameter);
        }
        return true;
    }

    private static bool IsEditor(DependencyObject? source, Key key)
    {
        for (var current = source; current is not null; current = Parent(current))
        {
            if ((key is Key.Insert or Key.Delete) && (current is TextBoxBase or ComboBox or PasswordBox)) return true;
            if (key == Key.F4 && current is ComboBox) return true;
        }
        return false;
    }

    private static DependencyObject? Parent(DependencyObject obj)
        => obj is Visual or Visual3D ? VisualTreeHelper.GetParent(obj) : LogicalTreeHelper.GetParent(obj);

    private static FrameworkElement? FindScope(DependencyObject host)
    {
        if (host is UIElement { IsVisible: false }) return null;
        if (host is FrameworkElement scope && GetEnabled(scope)) return scope;
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(host); i++)
            if (FindScope(VisualTreeHelper.GetChild(host, i)) is { } found) return found;
        return null;
    }

    private static Button? FindButton(DependencyObject scope, ListAction action)
    {
        if (scope is UIElement { IsVisible: false }) return null;
        if (scope is Button button && GetAction(button) == action) return button;
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(scope); i++)
            if (FindButton(VisualTreeHelper.GetChild(scope, i), action) is { } found) return found;
        return null;
    }
}
