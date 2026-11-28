using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace AL.Views;

/// <summary>
/// ПОРЯДОК СТРОК ПЕРЕТАСКИВАНИЕМ (решение пользователя, 23.10.2026; образец – первое окно «4. Трассировка»): нажали на строку и повели –
/// тащится запись под мышью (одна), брошенная на другую строку встаёт на её место. Выделение не трогается.
/// </summary>
public static class RowReorder
{
    /// <summary>
    /// ВЫСОТА СТРОКИ СПИСКОВ ПЕРВЫХ ОКОН («Отчёты пользователя», «Формы») – как в первом окне «4. Трассировка» (решение пользователя,
    /// 23.10.2026): там строку задают значковые столбцы «Тип» и «Вид».
    /// </summary>
    public const double RowHeight = 25;

    public static void Attach<T>(DataGrid grid, Action<T, T> moveOnto) where T : class
    {
        var format = "AL.RowReorder." + typeof(T).FullName;
        Point? start = null;
        T? dragged = null;

        T? RowItem(object source)
            => source is DependencyObject d && ItemsControl.ContainerFromElement(grid, d) is DataGridRow { Item: T item } ? item : null;

        grid.AllowDrop = true;
        grid.PreviewMouseLeftButtonDown += (_, e) =>
        {
            dragged = RowItem(e.OriginalSource);
            start = dragged is null ? null : e.GetPosition(grid);
        };
        grid.PreviewMouseMove += (_, e) =>
        {
            if (e.LeftButton != MouseButtonState.Pressed || start is not { } from || dragged is not { } item)
            {
                return;
            }

            var at = e.GetPosition(grid);
            if (Math.Abs(at.X - from.X) < SystemParameters.MinimumHorizontalDragDistance
                && Math.Abs(at.Y - from.Y) < SystemParameters.MinimumVerticalDragDistance)
            {
                return;
            }

            start = null;
            dragged = null;
            DragDrop.DoDragDrop(grid, new DataObject(format, item), DragDropEffects.Move);
        };
        grid.DragOver += (_, e) =>
        {
            e.Effects = e.Data.GetDataPresent(format) && RowItem(e.OriginalSource) is not null ? DragDropEffects.Move : DragDropEffects.None;
            e.Handled = true;
        };
        grid.Drop += (_, e) =>
        {
            if (e.Data.GetData(format) is T item && RowItem(e.OriginalSource) is { } target)
            {
                e.Handled = true;
                moveOnto(item, target);
            }
        };
    }
}
