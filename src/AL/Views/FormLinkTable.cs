using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using AL.Services;

namespace AL.Views;

/// <summary>
/// ТАБЛИЦА ССЫЛКИ НА ЛИСТЕ ФОРМЫ (решение пользователя, 15.10.2026): шапка ярусами, как в отчётах, объединённые клетки; строки делят
/// высоту блока; шапка – полужирным по центру на сером, подпись строки – слева, числа – справа; тонкие серые линии. Шрифт и цвет –
/// наследуются от блока.
/// ШИРИНЫ СТОЛБЦОВ (решение пользователя, 23.10.2026): доли <see cref="ColumnWeights"/> (нет либо не то число – поровну); в правке листа
/// (<see cref="CanResizeColumns"/>) граница столбцов тянется мышью, отпустили – новые доли уходят в блок.
/// </summary>
public sealed class FormLinkTable : Grid
{
    public static readonly DependencyProperty SourceProperty = DependencyProperty.Register(
        nameof(Source), typeof(LinkGrid), typeof(FormLinkTable), new PropertyMetadata(null, (d, _) => ((FormLinkTable)d).Rebuild()));

    public LinkGrid? Source
    {
        get => (LinkGrid?)GetValue(SourceProperty);
        set => SetValue(SourceProperty, value);
    }

    public static readonly DependencyProperty ColumnWeightsProperty = DependencyProperty.Register(
        nameof(ColumnWeights), typeof(IReadOnlyList<double>), typeof(FormLinkTable),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.BindsTwoWayByDefault,
            (d, _) => ((FormLinkTable)d).ApplyWidths()));

    /// <summary>Доли ширин столбцов (по одной на столбец таблицы).</summary>
    public IReadOnlyList<double>? ColumnWeights
    {
        get => (IReadOnlyList<double>?)GetValue(ColumnWeightsProperty);
        set => SetValue(ColumnWeightsProperty, value);
    }

    public static readonly DependencyProperty CanResizeColumnsProperty = DependencyProperty.Register(
        nameof(CanResizeColumns), typeof(bool), typeof(FormLinkTable),
        new PropertyMetadata(false, (d, _) => ((FormLinkTable)d).ShowGrips()));

    /// <summary>Границы столбцов тянутся мышью (правка листа).</summary>
    public bool CanResizeColumns
    {
        get => (bool)GetValue(CanResizeColumnsProperty);
        set => SetValue(CanResizeColumnsProperty, value);
    }

    /// <summary>Наименьшая ширина столбца при растягивании, точки листа.</summary>
    public const double MinColumn = 12;

    private static readonly Brush Line = Frozen(Color.FromRgb(0xC0, 0xC0, 0xC0));
    private static readonly Brush HeaderFill = Frozen(Color.FromRgb(0xF0, 0xF0, 0xF0));

    private readonly List<Thumb> _grips = new();

    private static Brush Frozen(Color color)
    {
        var brush = new SolidColorBrush(color);
        brush.Freeze();
        return brush;
    }

    /// <summary>Доли годны для таблицы из <paramref name="cols"/> столбцов.</summary>
    public static bool Fits(IReadOnlyList<double>? weights, int cols)
        => weights is not null && weights.Count == cols && weights.All(w => w > 0 && double.IsFinite(w));

    private void Rebuild()
    {
        Children.Clear();
        RowDefinitions.Clear();
        ColumnDefinitions.Clear();
        _grips.Clear();
        if (Source is not { Rows: > 0, Cols: > 0 } grid)
        {
            return;
        }

        for (var r = 0; r < grid.Rows; r++)
        {
            RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        }

        for (var c = 0; c < grid.Cols; c++)
        {
            ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        }

        foreach (var cell in grid.Cells)
        {
            var text = new TextBlock
            {
                Text = cell.Text,
                VerticalAlignment = VerticalAlignment.Center,
                TextTrimming = TextTrimming.CharacterEllipsis,
                TextAlignment = cell.IsHeader ? TextAlignment.Center : cell.IsLabel ? TextAlignment.Left : TextAlignment.Right
            };
            if (cell.IsHeader)
            {
                text.FontWeight = FontWeights.SemiBold;
                text.TextWrapping = TextWrapping.Wrap;
            }

            // Клетки мышь не видят: нажатие – блоку (выделить, сдвинуть), границы – ручкам.
            var border = new Border
            {
                BorderBrush = Line,
                BorderThickness = new Thickness(0.5),
                Padding = new Thickness(3, 1, 3, 1),
                Background = cell.IsHeader ? HeaderFill : null,
                Child = text,
                SnapsToDevicePixels = true,
                IsHitTestVisible = false
            };
            SetRow(border, cell.Row);
            SetColumn(border, cell.Col);
            SetRowSpan(border, cell.RowSpan);
            SetColumnSpan(border, cell.ColSpan);
            Children.Add(border);
        }

        // Ручка – у правого края каждого столбца, кроме последнего, на всю высоту таблицы.
        for (var c = 0; c + 1 < grid.Cols; c++)
        {
            var grip = new Thumb
            {
                Width = 7,
                Margin = new Thickness(0, 0, -3.5, 0),
                HorizontalAlignment = HorizontalAlignment.Right,
                Cursor = Cursors.SizeWE,
                Tag = c,
                ToolTip = Lang.T("Перетащите, чтобы изменить ширину столбца"),
                Template = GripTemplate
            };
            grip.DragDelta += OnGripDrag;
            grip.DragCompleted += OnGripDone;
            SetColumn(grip, c);
            SetRowSpan(grip, grid.Rows);
            SetZIndex(grip, 1);
            _grips.Add(grip);
            Children.Add(grip);
        }

        ApplyWidths();
        ShowGrips();
    }

    private static readonly ControlTemplate GripTemplate = MakeGripTemplate();

    private static ControlTemplate MakeGripTemplate()
    {
        var template = new ControlTemplate(typeof(Thumb));
        var fill = new FrameworkElementFactory(typeof(Border));
        fill.SetValue(Border.BackgroundProperty, Brushes.Transparent);
        template.VisualTree = fill;
        return template;
    }

    private void ShowGrips()
    {
        foreach (var grip in _grips)
        {
            grip.Visibility = CanResizeColumns ? Visibility.Visible : Visibility.Collapsed;
        }
    }

    private void ApplyWidths()
    {
        var weights = ColumnWeights;
        var fits = Fits(weights, ColumnDefinitions.Count);
        for (var c = 0; c < ColumnDefinitions.Count; c++)
        {
            ColumnDefinitions[c].Width = new GridLength(fits ? weights![c] : 1, GridUnitType.Star);
        }
    }

    /// <summary>Тянется граница столбца c: он шире на смещение, правый сосед – уже на столько же; ширина таблицы прежняя.</summary>
    private void OnGripDrag(object sender, DragDeltaEventArgs e)
    {
        if (sender is not Thumb { Tag: int c } || c + 1 >= ColumnDefinitions.Count)
        {
            return;
        }

        var widths = ColumnDefinitions.Select(d => d.ActualWidth).ToList();
        var pair = widths[c] + widths[c + 1];
        var left = Math.Clamp(widths[c] + e.HorizontalChange, MinColumn, Math.Max(MinColumn, pair - MinColumn));
        widths[c] = left;
        widths[c + 1] = pair - left;
        for (var k = 0; k < widths.Count; k++)
        {
            ColumnDefinitions[k].Width = new GridLength(Math.Max(1, widths[k]), GridUnitType.Star);
        }
    }

    /// <summary>Отпустили – доли (ширины, округлённые до точки) уходят в блок.</summary>
    private void OnGripDone(object sender, DragCompletedEventArgs e)
    {
        var weights = ColumnDefinitions.Select(d => Math.Max(1, Math.Round(d.Width.Value))).ToList();
        SetCurrentValue(ColumnWeightsProperty, weights);
        e.Handled = true;
    }
}
