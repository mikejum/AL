using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;

namespace AL.Views;

/// <summary>
/// Высота таблицы РОВНО В ЦЕЛОЕ ЧИСЛО СТРОК: <c>views:WholeRows.Count="5"</c>.
///
/// Прежде высота задавалась числом «на глаз» (176, потом 162), и последняя строка то
/// обрезалась, то оставляла щель: заголовок, рамка и строка зависят от шрифта и темы, и
/// угадать сумму нельзя. Здесь она СЧИТАЕТСЯ по фактической высоте заголовка.
/// </summary>
public static class WholeRows
{
    public static readonly DependencyProperty CountProperty =
        DependencyProperty.RegisterAttached("Count", typeof(int), typeof(WholeRows),
            new PropertyMetadata(0, OnCountChanged));

    public static int GetCount(DependencyObject o) => (int)o.GetValue(CountProperty);

    public static void SetCount(DependencyObject o, int v) => o.SetValue(CountProperty, v);

    // ПОДГОНКА РАСТЯНУТЫХ ТАБЛИЦ ПОД ЦЕЛЫЕ СТРОКИ — УБРАНА, и вот почему.
    //
    // Растянутая таблица (высота «сколько дадут») не знает, сколько ей дадут: она видит
    // лишь то, что получила. Ограничив её, мы делаем это же значение «доступным» на
    // следующем замере — и таблица съедает сама себя. Учёт отрезанного помогает лишь
    // отчасти: если первый замер случился до того, как окно разложилось, потолок
    // остаётся низким навсегда — списки объектов занимали половину экрана.
    //
    // Половина строки внизу — недостаток заметный, но безобидный; половина пустого окна —
    // недостаток куда худший. Если понадобится вернуться, делать надо иначе: не
    // ограничивать таблицу, а добавлять отступ внутри её прокрутки.

    private static void OnCountChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not DataGrid grid)
        {
            return;
        }

        grid.Loaded -= OnCountGridLoaded;
        grid.Loaded += OnCountGridLoaded;

        if (grid.IsLoaded)
        {
            OnCountGridLoaded(grid, new RoutedEventArgs());
        }
    }

    /// <summary>
    /// Задать высоту в ЗАДАННОЕ число строк. Считается ПОСЛЕ раскладки: до неё заголовок
    /// и строки ещё не измерены, и любая арифметика будет гаданием — именно оно и давало
    /// обрезанную строку.
    /// </summary>
    private static void OnCountGridLoaded(object sender, RoutedEventArgs e)
    {
        if (sender is not DataGrid grid)
        {
            return;
        }

        grid.Dispatcher.BeginInvoke(new System.Action(() =>
        {
            var rows = GetCount(grid);
            if (rows <= 0)
            {
                return;
            }

            var rowHeight = FindRow(grid)?.ActualHeight ?? 0;
            if (rowHeight <= 0)
            {
                rowHeight = double.IsNaN(grid.RowHeight) || grid.RowHeight <= 0 ? 26 : grid.RowHeight;
            }

            var header = FindHeader(grid)?.ActualHeight ?? 28;
            var scroll = FindScroll(grid);
            var bar = scroll is { ComputedHorizontalScrollBarVisibility: Visibility.Visible }
                ? SystemParameters.HorizontalScrollBarHeight
                : 0;

            grid.Height = header + rows * rowHeight + bar
                          + grid.BorderThickness.Top + grid.BorderThickness.Bottom;
        }), System.Windows.Threading.DispatcherPriority.Loaded);
    }

    private static DataGridRow? FindRow(DependencyObject node) => Find<DataGridRow>(node);

    private static ScrollViewer? FindScroll(DependencyObject node) => Find<ScrollViewer>(node);

    private static T? Find<T>(DependencyObject node) where T : DependencyObject
    {
        if (node is T found)
        {
            return found;
        }

        var count = VisualTreeHelper.GetChildrenCount(node);
        for (var i = 0; i < count; i++)
        {
            if (Find<T>(VisualTreeHelper.GetChild(node, i)) is { } deeper)
            {
                return deeper;
            }
        }

        return null;
    }

    private static DataGridColumnHeadersPresenter? FindHeader(DependencyObject node)
        => Find<DataGridColumnHeadersPresenter>(node);
}
