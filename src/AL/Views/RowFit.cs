using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Threading;

namespace AL.Views;

/// <summary>
/// Подгоняет высоту таблицы под ЦЕЛОЕ число строк — чтобы снизу не оставалась «обрезанная»
/// половина строки. Включается вложенным свойством: <c>views:RowFit.Enabled="True"</c>.
///
/// Как считает: доступную высоту берёт у РОДИТЕЛЯ грида (она не зависит от того, что мы
/// сами ограничили грид, — поэтому нет зацикливания), вычитает шапку и, если видна,
/// горизонтальную полосу прокрутки, делит остаток на высоту строки и оставляет ровно
/// столько, сколько строк помещается целиком.
///
/// Безопасность: если что-то из промеров не удалось (нет шапки/строки, нулевая высота),
/// НИЧЕГО не делаем — остаётся как было. Пересчёт идёт только на изменение размеров и на
/// появление/скрытие полос прокрутки, но НЕ на само пролистывание (иначе таблица бы
/// подрагивала при скролле).
/// </summary>
public static class RowFit
{
    public static readonly DependencyProperty EnabledProperty =
        DependencyProperty.RegisterAttached("Enabled", typeof(bool), typeof(RowFit),
            new PropertyMetadata(false, OnEnabledChanged));

    public static void SetEnabled(DependencyObject o, bool v) => o.SetValue(EnabledProperty, v);
    public static bool GetEnabled(DependencyObject o) => (bool)o.GetValue(EnabledProperty);

    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<DataGrid, object> Paused = new();

    /// <summary>
    /// ПРИОСТАНОВИТЬ ПОДГОНКУ (граница таблиц окна выбора тянется, 09.10.2026): подгонка идёт тактом позже каждого изменения
    /// размера, и при перетаскивании таблица прыгала дважды за шаг – «моргала». На время перетаскивания таблица занимает всё
    /// место (ограничение снято), по отпусканию – одна подгонка (<see cref="Resume"/>).
    /// </summary>
    public static void Pause(DataGrid grid)
    {
        Paused.AddOrUpdate(grid, new object());
        grid.MaxHeight = double.PositiveInfinity;
    }

    private static void OnEnabledChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not DataGrid grid || !(bool)e.NewValue)
        {
            return;
        }

        void Hook(object? s, RoutedEventArgs a)
        {
            if (grid.Parent is FrameworkElement parent)
            {
                parent.SizeChanged += (_, _2) => Fit(grid);
            }

            if (FindChild<ScrollViewer>(grid) is { } sv)
            {
                // Только смена ВИДИМОЙ области/содержимого (в т.ч. появление полос),
                // а не прокрутка: иначе высота дёргалась бы на каждый щелчок колёсика.
                sv.ScrollChanged += (_, ea) =>
                {
                    // Пересчёт и при изменении ШИРИНЫ содержимого/области: когда столбцы
                    // становятся шире окна, под горизонтальную полосу нужно освободить место
                    // (иначе тесная высота не оставит ей места и прокрутка не появится).
                    if (ea.ViewportHeightChange != 0 || ea.ExtentHeightChange != 0
                        || ea.ViewportWidthChange != 0 || ea.ExtentWidthChange != 0)
                    {
                        Fit(grid);
                    }
                };
            }

            Fit(grid);
        }

        grid.Loaded += Hook;
    }

    private static void Fit(DataGrid grid)
    {
        // Откладываем на «пустой» такт: к этому моменту разметка и полосы прокрутки готовы.
        grid.Dispatcher.BeginInvoke(new Action(() =>
        {
            if (grid.Parent is not FrameworkElement parent || Paused.TryGetValue(grid, out _))
            {
                return;
            }

            var available = parent.ActualHeight;

            // ⚠️ ПУСТАЯ ТАБЛИЦА — ОГРАНИЧЕНИЕ СНИМАЕМ. Подгонять под целое число строк там
            // нечего, а СТАРОЕ ограничение (оставшееся с той поры, когда строки были) держит
            // таблицу короткой — и WPF ставит её ПОСЕРЕДИНЕ свободного места: заголовки столбцов
            // оказываются не вверху, а где-то в середине рамки (замечено пользователем на пустых
            // сторонах передачи-получения, где пустота законна).
            //
            // Сбрасываем В ЛЮБОМ СЛУЧАЕ, а не только при своём ограничении: высоту тут задаём
            // только мы, и держаться за неё, когда строк не стало, не за чем.
            if (grid.Items.Count == 0)
            {
                grid.MaxHeight = double.PositiveInfinity;
                return;
            }

            var header = FindChild<DataGridColumnHeadersPresenter>(grid)?.ActualHeight ?? 0;
            var rowHeight = RowHeight(grid);

            // Без надёжных промеров не трогаем высоту вовсе.
            if (available <= 0 || header <= 0 || rowHeight <= 0)
            {
                return;
            }

            // Высота видимой горизонтальной полосы прокрутки (она отъедает низ строк).
            var scroll = HorizontalScrollBarHeight(grid);

            var rowsArea = available - header - scroll;
            if (rowsArea < rowHeight)
            {
                return; // и одной строки не помещается — оставляем как есть
            }

            var fullRows = Math.Floor((rowsArea + 0.5) / rowHeight);
            var target = header + fullRows * rowHeight + scroll;

            // Ставим предел высоты грида в целое число строк. Убывание — не больше строки,
            // и после первого пересчёта значение устойчиво (target — само кратно строке).
            if (target > 0 && Math.Abs(grid.MaxHeight - target) > 1)
            {
                grid.MaxHeight = target;
            }
        }), DispatcherPriority.Loaded);
    }

    private static double RowHeight(DataGrid grid)
    {
        if (FindChild<DataGridRow>(grid) is { ActualHeight: > 0 } row)
        {
            return row.ActualHeight;
        }

        return double.IsNaN(grid.RowHeight) ? 0 : grid.RowHeight;
    }

    private static double HorizontalScrollBarHeight(DataGrid grid)
    {
        // Если содержимое ШИРЕ видимой области — полосе нужна высота, ДАЖЕ если она сейчас не
        // видна: без запаса тесная MaxHeight не оставляет ей места, и полоса не появляется вовсе
        // (из-за этого горизонтальная прокрутка «пропадала»). Резервируем стандартную высоту.
        if (FindChild<ScrollViewer>(grid) is { } sv && sv.ScrollableWidth > 0.5)
        {
            return SystemParameters.HorizontalScrollBarHeight;
        }

        foreach (var bar in FindChildren<ScrollBar>(grid))
        {
            if (bar.Orientation == Orientation.Horizontal && bar.IsVisible && bar.ActualHeight > 0)
            {
                return bar.ActualHeight;
            }
        }

        return 0;
    }

    private static T? FindChild<T>(DependencyObject root) where T : DependencyObject
    {
        var count = VisualTreeHelper.GetChildrenCount(root);
        for (var i = 0; i < count; i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is T hit)
            {
                return hit;
            }

            if (FindChild<T>(child) is { } deep)
            {
                return deep;
            }
        }

        return null;
    }

    private static System.Collections.Generic.IEnumerable<T> FindChildren<T>(DependencyObject root)
        where T : DependencyObject
    {
        var count = VisualTreeHelper.GetChildrenCount(root);
        for (var i = 0; i < count; i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is T hit)
            {
                yield return hit;
            }

            foreach (var deep in FindChildren<T>(child))
            {
                yield return deep;
            }
        }
    }
}
