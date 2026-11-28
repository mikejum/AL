using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Controls;

namespace AL.Views;

/// <summary>У пустой таблицы WPF не учитывает заголовки в горизонтальной прокрутке.</summary>
internal static class EmptyGridScroll
{
    private static readonly ConditionalWeakTable<DataGrid, Tracker> Trackers = new();

    public static void Attach(DataGrid grid)
    {
        if (Trackers.TryGetValue(grid, out _)) return;
        var tracker = new Tracker(grid);
        Trackers.Add(grid, tracker);
        grid.Loaded += (_, _) => tracker.Load();
        grid.Unloaded += (_, _) => tracker.Unload();
        if (grid.IsLoaded) tracker.Load();
    }

    private sealed class Tracker(DataGrid grid)
    {
        private ScrollViewer? _scroll;
        private FrameworkElement? _content;
        private bool _logical;
        private double _minimum;

        public void Load()
        {
            grid.LayoutUpdated -= Update;
            grid.LayoutUpdated += Update;
            Update(null, EventArgs.Empty);
        }

        public void Unload()
        {
            grid.LayoutUpdated -= Update;
            Restore();
        }

        private void Restore()
        {
            if (_content is not null) _content.SetCurrentValue(FrameworkElement.MinWidthProperty, _minimum);
            if (_scroll is not null) _scroll.SetCurrentValue(ScrollViewer.CanContentScrollProperty, _logical);
            _content = null;
            _scroll = null;
        }

        private void Update(object? sender, EventArgs e)
        {
            if (grid.HasItems)
            {
                Restore();
                return;
            }
            if (!grid.IsVisible || grid.Template?.FindName("DG_ScrollViewer", grid) is not ScrollViewer scroll
                || scroll.Content is not FrameworkElement content) return;
            if (!ReferenceEquals(scroll, _scroll))
            {
                Restore();
                _scroll = scroll;
                _content = content;
                _logical = scroll.CanContentScroll;
                _minimum = content.MinWidth;
                scroll.SetCurrentValue(ScrollViewer.CanContentScrollProperty, false);
            }
            // Без строк логическая прокрутка сообщает ExtentWidth=0. Оставляем место
            // под заголовки и ручку последнего столбца; с появлением строк возвращаем
            // обычную виртуализацию и исходную минимальную ширину.
            var width = Math.Max(_minimum, grid.Columns.Where(c => c.Visibility == Visibility.Visible)
                .Sum(c => c.ActualWidth) + 4);
            if (Math.Abs(content.MinWidth - width) > 0.5)
                content.SetCurrentValue(FrameworkElement.MinWidthProperty, width);
        }
    }
}
