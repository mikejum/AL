using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;

namespace AL.Views;

/// <summary>
/// Автофокус поля ввода при ПОЯВЛЕНИИ (Visibility Collapsed→Visible). Для inline-правки имени
/// поля в дереве структуры: как только ячейка показывается (IsEditing=true), поле ввода само
/// получает клавиатурный фокус и выделяет текст. Надёжнее ручного поиска TextBox в визуальном
/// дереве — срабатывает и при виртуализации/перестройке строки.
/// </summary>
public static class InlineEdit
{
    public static readonly DependencyProperty FocusWhenVisibleProperty =
        DependencyProperty.RegisterAttached(
            "FocusWhenVisible", typeof(bool), typeof(InlineEdit),
            new PropertyMetadata(false, OnFocusWhenVisibleChanged));

    public static void SetFocusWhenVisible(DependencyObject o, bool value) => o.SetValue(FocusWhenVisibleProperty, value);

    public static bool GetFocusWhenVisible(DependencyObject o) => (bool)o.GetValue(FocusWhenVisibleProperty);

    private static void OnFocusWhenVisibleChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not FrameworkElement fe)
        {
            return;
        }

        fe.IsVisibleChanged -= OnIsVisibleChanged;
        if (e.NewValue is true)
        {
            fe.IsVisibleChanged += OnIsVisibleChanged;
        }
    }

    private static void OnIsVisibleChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (sender is not FrameworkElement fe || !fe.IsVisible)
        {
            return;
        }

        // Input-приоритет: после того как элемент реально показан и готов принять фокус.
        fe.Dispatcher.BeginInvoke(new Action(() =>
        {
            if (!fe.IsVisible)
            {
                return;
            }

            fe.Focus();
            Keyboard.Focus(fe);
            (fe as TextBox)?.SelectAll();
        }), DispatcherPriority.Input);
    }
}
