using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace AL.Views;

/// <summary>Пустой первый столбец залит до низа, в том числе после смены вкладки и ширины.</summary>
internal static class EmptyFirstColumnBackground
{
    private static readonly ConditionalWeakTable<DataGrid, FillState> States = new();

    public static void Apply(DataGrid grid, Brush fill) => States.GetValue(grid, g => new FillState(g)).SetFill(fill);
    public static void Clear(DataGrid grid)
    {
        if (States.TryGetValue(grid, out var state)) state.SetFill(null);
    }

    private sealed class FillState
    {
        private readonly DataGrid _grid;
        private readonly Brush _original;
        private Brush? _fill;
        private Brush? _lastFill;
        private double _width = double.NaN;
        private double _columnWidth;
        private bool _hasItems;

        public FillState(DataGrid grid)
        {
            _grid = grid;
            _original = grid.Background ?? Brushes.Transparent;
            grid.Loaded += (_, _) => Hook();
            grid.Unloaded += (_, _) => grid.LayoutUpdated -= Update;
        }

        public void SetFill(Brush? fill)
        {
            _fill = fill;
            if (_grid.IsLoaded) Hook();
            Update(null, EventArgs.Empty);
        }

        private void Hook()
        {
            _grid.LayoutUpdated -= Update;
            if (_fill is not null) _grid.LayoutUpdated += Update;
        }

        private void Update(object? sender, EventArgs e)
        {
            var width = _grid.ActualWidth;
            var columnWidth = _grid.Columns.Count > 0 ? _grid.Columns[0].ActualWidth : 0;
            var hasItems = _grid.HasItems;
            if (_lastFill == _fill && _width == width && _columnWidth == columnWidth && _hasItems == hasItems) return;
            _lastFill = _fill;
            _width = width;
            _columnWidth = columnWidth;
            _hasItems = hasItems;
            if (_fill is null || hasItems || width <= 0 || columnWidth <= 0)
            {
                _grid.Background = _original;
                return;
            }

            // ActualWidth читается после раскладки: у скрывавшихся таблиц привязка могла хранить ноль.
            var drawing = new DrawingGroup();
            drawing.Children.Add(new GeometryDrawing(_original.CloneCurrentValue(), null,
                new RectangleGeometry(new Rect(0, 0, width, 1))));
            drawing.Children.Add(new GeometryDrawing(_fill.CloneCurrentValue(), null,
                new RectangleGeometry(new Rect(0, 0, Math.Min(columnWidth + _grid.BorderThickness.Left, width), 1))));
            var brush = new DrawingBrush(drawing) { Stretch = Stretch.Fill };
            brush.Freeze();
            _grid.Background = brush;
        }
    }
}
