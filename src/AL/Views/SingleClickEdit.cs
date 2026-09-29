using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace AL.Views;

/// <summary>
/// Одинарный клик открывает редактирование ячейки <see cref="DataGrid"/> (если ячейка
/// доступна для правки — не read-only и правка не отменяется окном). Включается
/// присоединённым свойством <c>views:SingleClickEdit.Enabled="True"</c> на самом гриде.
///
/// По клику (после отпускания кнопки) делаем ячейку текущей и открываем правку, а затем —
/// следующим тактом — находим появившийся редактор (TextBox) ВНУТРИ ячейки и фокусируем его
/// напрямую. Это то же, что делает второй клик: без явной фокусировки редактора в «Форме»
/// (шаблонная колонка) ячейка входит в правку — белеет, но курсора нет.
/// </summary>
public static class SingleClickEdit
{
    public static readonly DependencyProperty EnabledProperty =
        DependencyProperty.RegisterAttached(
            "Enabled", typeof(bool), typeof(SingleClickEdit),
            new PropertyMetadata(false, OnEnabledChanged));

    public static bool GetEnabled(DependencyObject o) => (bool)o.GetValue(EnabledProperty);

    public static void SetEnabled(DependencyObject o, bool value) => o.SetValue(EnabledProperty, value);

    private static void OnEnabledChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not DataGrid grid || e.NewValue is not true)
        {
            return;
        }

        grid.AddHandler(UIElement.PreviewMouseLeftButtonUpEvent,
            new MouseButtonEventHandler(OnMouseUp), handledEventsToo: true);
    }

    private static void OnMouseUp(object sender, MouseButtonEventArgs e)
    {
        if (sender is not DataGrid grid || grid.IsReadOnly)
        {
            return;
        }

        // ЩЕЛЧОК ПО КНОПКЕ В ЯЧЕЙКЕ (календарь у поля-даты) — не повод открывать правку
        // (замечено пользователем, 22.09.2026): правка подменяла шаблон ячейки, кнопка с
        // раскрытым календарём пропадала вместе с ним, а фокус уходил на выделенное значение.
        // Щелчок по самому полю по-прежнему открывает правку и выделяет значение. То же правило
        // у EditFlow.OnMouseUp.
        if (FindParent<System.Windows.Controls.Primitives.ButtonBase>(e.OriginalSource as DependencyObject) is not null)
        {
            return;
        }

        var cell = FindParent<DataGridCell>(e.OriginalSource as DependencyObject);
        if (cell is not { IsEditing: false, IsReadOnly: false })
        {
            return;
        }

        var item = cell.DataContext;
        var column = cell.Column;
        var clicked = cell;

        grid.Dispatcher.BeginInvoke(
            new Action(() =>
            {
                grid.SelectedItem = item;
                grid.CurrentCell = new DataGridCellInfo(item, column);
                grid.ScrollIntoView(item);
                grid.BeginEdit();

                // Следующим тактом — редактор уже построен: фокусируем его напрямую и
                // выделяем значение (как это происходит при повторном клике по ячейке).
                grid.Dispatcher.BeginInvoke(
                    new Action(() =>
                    {
                        var editor = FindChild<TextBox>(clicked);
                        if (editor is not null)
                        {
                            editor.Focus();
                            editor.SelectAll();
                        }
                        else
                        {
                            clicked.Focus();
                        }
                    }),
                    DispatcherPriority.Input);
            }),
            DispatcherPriority.Background);
    }

    private static T? FindParent<T>(DependencyObject? source) where T : DependencyObject
    {
        while (source is not null and not T)
        {
            source = VisualTreeHelper.GetParent(source);
        }

        return source as T;
    }

    private static T? FindChild<T>(DependencyObject? root) where T : DependencyObject
    {
        if (root is null)
        {
            return null;
        }

        var count = VisualTreeHelper.GetChildrenCount(root);
        for (var i = 0; i < count; i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is T typed)
            {
                return typed;
            }

            var found = FindChild<T>(child);
            if (found is not null)
            {
                return found;
            }
        }

        return null;
    }
}
