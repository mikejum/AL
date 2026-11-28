using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;

namespace AL.Views;

/// <summary>
/// ПОСЛЕДНИЙ СТОЛБЕЦ ЗАПОЛНЯЕТ ТАБЛИЦУ, НО ТЯНЕТСЯ В ОБЕ СТОРОНЫ (ошибка пользователя, 11.10.2026 – форма «Коэффициентов»; 14.10.2026
/// – списки «Отчётов пользователя» «Трассировки» и «Остатков и оборотов»): растягивающийся («*») столбец в настоящем окне программы
/// (масштаб экрана) не сужался мышью – курсор шёл влево, ширина стояла. В тестах так не выходит. Поэтому ширину ведём сами, в
/// пикселях: по умолчанию – вся ширина таблицы за вычетом прочих столбцов (пересчёт при смене размера таблицы, прочих столбцов и
/// появлении полосы прокрутки); потянули край мышью – держится выбранная. Подключение – <c>views:FillLastColumn.Enabled="True"</c>
/// у таблицы либо <see cref="Attach"/> из кода.
/// </summary>
public static class FillLastColumn
{
    public static readonly DependencyProperty EnabledProperty = DependencyProperty.RegisterAttached(
        "Enabled", typeof(bool), typeof(FillLastColumn), new PropertyMetadata(false, (d, e) =>
        {
            if (d is DataGrid grid && e.NewValue is true)
            {
                Attach(grid);
            }
        }));

    public static bool GetEnabled(DependencyObject d) => (bool)d.GetValue(EnabledProperty);

    public static void SetEnabled(DependencyObject d, bool value) => d.SetValue(EnabledProperty, value);

    /// <summary>Ширину последнего столбца задал пользователь – подгонка по таблице больше не вмешивается.</summary>
    private sealed class State
    {
        public bool ByUser;
    }

    private static readonly ConditionalWeakTable<DataGrid, State> States = new();

    public static void Attach(DataGrid grid)
    {
        if (States.TryGetValue(grid, out _))
        {
            return;
        }

        var state = new State();
        States.Add(grid, state);
        grid.SizeChanged += (_, _) => Fit(grid, state);
        grid.IsVisibleChanged += (_, _) => FitLater(grid, state);
        grid.Loaded += (_, _) => FitLater(grid, state);
        grid.AddHandler(ScrollViewer.ScrollChangedEvent, new ScrollChangedEventHandler((_, e) =>
        {
            if (Math.Abs(e.ViewportWidthChange) > 0.5)
            {
                Fit(grid, state);   // появилась или ушла вертикальная полоса прокрутки
            }
        }), true);
        grid.AddHandler(Thumb.DragCompletedEvent, new DragCompletedEventHandler((_, e) => OnDragged(grid, state, e)), true);

        var actualWidth = DependencyPropertyDescriptor.FromProperty(DataGridColumn.ActualWidthProperty, typeof(DataGridColumn));
        foreach (var column in grid.Columns)
        {
            if (!ReferenceEquals(column, Last(grid)))
            {
                actualWidth.AddValueChanged(column, (_, _) => Fit(grid, state));   // прочие столбцы по содержимому меняются
            }
        }
    }

    private static DataGridColumn? Last(DataGrid grid) => grid.Columns.Count > 0 ? grid.Columns[grid.Columns.Count - 1] : null;

    private static void FitLater(DataGrid grid, State state)
        => grid.Dispatcher.BeginInvoke(new Action(() => Fit(grid, state)), System.Windows.Threading.DispatcherPriority.Loaded);

    private static void Fit(DataGrid grid, State state)
    {
        if (state.ByUser || !grid.IsVisible || Last(grid) is not { } value || grid.ActualWidth <= 0)
        {
            return;
        }

        var viewport = grid.Template?.FindName("DG_ScrollViewer", grid) is ScrollViewer { ViewportWidth: > 0 } sv
            ? sv.ViewportWidth
            : grid.ActualWidth - grid.BorderThickness.Left - grid.BorderThickness.Right;
        var others = 0d;
        foreach (var column in grid.Columns)
        {
            if (!ReferenceEquals(column, value) && column.Visibility == Visibility.Visible)
            {
                others += column.ActualWidth;
            }
        }

        // Пиксель про запас – чтобы не появлялась горизонтальная полоса прокрутки от округления.
        var width = Math.Max(value.MinWidth, Math.Floor(viewport - others - 1));
        if (value.Width.UnitType != DataGridLengthUnitType.Pixel || Math.Abs(value.Width.Value - width) > 0.5)
        {
            value.Width = new DataGridLength(width);
        }
    }

    /// <summary>Тянули край последнего столбца – дальше его ширину держит пользователь.</summary>
    private static void OnDragged(DataGrid grid, State state, DragCompletedEventArgs e)
    {
        if (e.OriginalSource is not Thumb thumb)
        {
            return;
        }

        DependencyObject? node = thumb;
        while (node is not null and not DataGridColumnHeader)
        {
            node = VisualTreeHelper.GetParent(node);
        }

        if (node is DataGridColumnHeader header && ReferenceEquals(header.Column, Last(grid))
            && thumb.Name == "PART_RightHeaderGripper")
        {
            state.ByUser = true;
        }
    }
}
