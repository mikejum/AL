using System.Windows;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;

namespace AL.Views;

/// <summary>
/// ГРАНИЦА, КОТОРУЮ ТЯНУТ МЫШЬЮ (решение пользователя, 20.10.2026; «Детализация»): полоса между двумя окнами – протяжка вверх
/// делает выше окно под ней (<see cref="Target"/>), вниз – ниже. Работает в любой раскладке (Grid, DockPanel): меняет высоту самого
/// окна. Высота окна под полосой – ПОСТОЯННАЯ (задана в разметке либо запомнена), от числа строк не зависит: при листании «Детализации» окна не прыгают (решение пользователя, 20.10.2026).
/// Окно внутри прокручивается само, если содержимое не помещается.
/// </summary>
public sealed class HeightSplitter : Thumb
{
    private FrameworkElement? _resizeParent;

    public static readonly DependencyProperty TargetProperty =
        DependencyProperty.Register(nameof(Target), typeof(FrameworkElement), typeof(HeightSplitter));

    /// <summary>Окно под полосой – его высота меняется.</summary>
    public FrameworkElement? Target
    {
        get => (FrameworkElement?)GetValue(TargetProperty);
        set => SetValue(TargetProperty, value);
    }

    /// <summary>Наименьшая высота окна под полосой.</summary>
    public double MinTargetHeight { get; set; } = 60d;

    /// <summary>Наименьшая высота, остающаяся окну над полосой (родитель минус окно под ней).</summary>
    public double MinAboveHeight { get; set; } = 120d;

    public HeightSplitter()
    {
        // ВИД – ОБЩИЙ С ГРАНИЦЕЙ ТАБЛИЦ «1. ОБЪЕКТЫ» (решение пользователя, 20.10.2026): шаблон «SplitterGrip» (Styles.xaml) –
        // короткая чёрточка у правого края, без рамки; размеры и подсказка – те же.
        Height = 7;
        Margin = new Thickness(0, 1, 0, 1);
        Cursor = Cursors.SizeNS;
        Focusable = false;
        ToolTip = AL.Services.Lang.T("Перетащите, чтобы изменить высоту окна");
        SetResourceReference(TemplateProperty, "SplitterGrip");
        DragDelta += OnDragDelta;
        DragCompleted += (_, _) => Remember();
        Loaded += (_, _) =>
        {
            Restore();
            DetachResizeParent();
            _resizeParent = VisualTreeHelper.GetParent(this) as FrameworkElement;
            if (_resizeParent is not null) _resizeParent.SizeChanged += OnParentSizeChanged;
            Dispatcher.BeginInvoke(new Action(ClampHeight));
        };
        Unloaded += (_, _) => DetachResizeParent();
    }

    private void DetachResizeParent()
    {
        if (_resizeParent is not null) _resizeParent.SizeChanged -= OnParentSizeChanged;
        _resizeParent = null;
    }

    /// <summary>
    /// Ключ памяти высоты между сеансами (решение пользователя, 20.10.2026; хранилище – как у границы «1. Объекты»). Пусто – не помнится.
    /// </summary>
    public string? MemoryKey { get; set; }

    private void Restore()
    {
        if (MemoryKey is not { Length: > 0 } key || Target is not { } target
            || AL.Services.UserSettings.Current.GetViewMode(key, 0) is not (> 0 and var height))
        {
            return;
        }

        target.MaxHeight = double.PositiveInfinity;
        target.MinHeight = MinTargetHeight;
        target.Height = System.Math.Max(MinTargetHeight, height);
    }

    private void Remember()
    {
        if (MemoryKey is not { Length: > 0 } key || Target is not { } target)
        {
            return;
        }

        // Заданная высота, а не фактическая: раскладка после последнего шага ещё могла не пройти.
        var height = double.IsNaN(target.Height) ? target.ActualHeight : target.Height;
        AL.Services.UserSettings.Current.SetViewMode(key, (int)System.Math.Round(height));
        AL.Services.UserSettings.Current.Save();
    }

    private void OnDragDelta(object sender, DragDeltaEventArgs e)
    {
        if (Target is not { } target)
        {
            return;
        }

        var current = double.IsNaN(target.Height) ? target.ActualHeight : target.Height;
        SetHeight(current - e.VerticalChange);
    }

    private void OnParentSizeChanged(object sender, SizeChangedEventArgs e) => ClampHeight();

    private void ClampHeight()
    {
        if (IsLoaded && Target is { } target && !double.IsNaN(target.Height)) SetHeight(target.Height);
    }

    private void SetHeight(double requested)
    {
        if (Target is not { } target) return;
        var parent = VisualTreeHelper.GetParent(this) as FrameworkElement;
        var max = parent is null ? double.PositiveInfinity
            : parent.ActualHeight - MinAboveHeight - ActualHeight - Margin.Top - Margin.Bottom;
        FrameworkElement cell = target;
        while (VisualTreeHelper.GetParent(cell) is FrameworkElement up && up != parent)
            cell = up;
        if (parent is System.Windows.Controls.Grid grid)
        {
            var row = System.Windows.Controls.Grid.GetRow(this);
            var targetRow = System.Windows.Controls.Grid.GetRow(cell);
            // Auto-строки заголовка и кнопок также занимают высоту. Star-строка сверху
            // должна сохранить место под заголовок и первые строки объектов.
            max -= grid.RowDefinitions.Select((r, i) => (r, i))
                .Where(x => x.i != row && x.i != targetRow && !x.r.Height.IsStar).Sum(x => x.r.ActualHeight);
            max -= cell.Margin.Top + cell.Margin.Bottom;
            if (cell != target) max -= Math.Max(0, cell.ActualHeight - target.ActualHeight);
        }
        if (parent is System.Windows.Controls.DockPanel dock)
        {
            var occupied = dock.Children.OfType<FrameworkElement>()
                .Where(c => c != cell && c != this && c.Visibility != Visibility.Collapsed
                    && !(dock.LastChildFill && ReferenceEquals(c, dock.Children[dock.Children.Count - 1])))
                .Sum(c => c.ActualHeight + c.Margin.Top + c.Margin.Bottom);
            max -= occupied + cell.Margin.Top + cell.Margin.Bottom;
            if (cell != target) max -= Math.Max(0, cell.ActualHeight - target.ActualHeight);
        }
        var next = requested;
        next = System.Math.Max(MinTargetHeight, System.Math.Min(next, System.Math.Max(MinTargetHeight, max)));
        target.MaxHeight = double.PositiveInfinity;
        target.MinHeight = MinTargetHeight;
        target.Height = next;
    }

    // ==================== НИЖНЯЯ ТАБЛИЦА ОКОН ДЕЙСТВИЙ (решение пользователя, 21.10.2026: «как в Объектах, дизайн общий») ====================

    /// <summary>
    /// Ключ памяти высоты окна под полосой. Ставится на само нижнее окно (таблицу свойств операции и фаз либо её прокрутку): при загрузке
    /// над ним, в той же ячейке сетки окна, в его верхнем отступе, появляется полоса <see cref="HeightSplitter"/> – тот же вид, что у границы
    /// «1. Объекты» и «Детализации». Раскладка окна не меняется.
    /// </summary>
    public static readonly DependencyProperty KeyProperty = DependencyProperty.RegisterAttached(
        "Key", typeof(string), typeof(HeightSplitter), new PropertyMetadata(null, OnKeyChanged));

    public static string? GetKey(DependencyObject d) => (string?)d.GetValue(KeyProperty);

    public static void SetKey(DependencyObject d, string? value) => d.SetValue(KeyProperty, value);

    private static readonly DependencyProperty InstalledProperty = DependencyProperty.RegisterAttached(
        "Installed", typeof(HeightSplitter), typeof(HeightSplitter));

    private static void OnKeyChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is FrameworkElement target)
        {
            target.Loaded -= OnTargetLoaded;
            target.Loaded += OnTargetLoaded;
        }
    }

    private static void OnTargetLoaded(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement target || target.GetValue(InstalledProperty) is HeightSplitter
            || GetKey(target) is not { Length: > 0 } key)
        {
            return;
        }

        // Ячейка сетки окна: само окно либо его рамка (Border > ScrollViewer > таблица).
        FrameworkElement cell = target;
        while (VisualTreeHelper.GetParent(cell) is FrameworkElement up
               and not System.Windows.Controls.Grid and not System.Windows.Controls.DockPanel)
        {
            cell = up;
        }

        // Окна на DockPanel («Исправить текст», «Отменить операцию»): полоса – своим элементом над окном, с тем же краем; отступ окна
        // сверху уменьшается на её высоту – раскладка прежняя.
        if (VisualTreeHelper.GetParent(cell) is System.Windows.Controls.DockPanel dock)
        {
            var docked = new HeightSplitter { Target = target, MemoryKey = key };
            System.Windows.Controls.DockPanel.SetDock(docked, System.Windows.Controls.DockPanel.GetDock(cell));
            docked.SetBinding(VisibilityProperty, new System.Windows.Data.Binding(nameof(Visibility)) { Source = cell });
            cell.Margin = new Thickness(cell.Margin.Left, System.Math.Max(0d, cell.Margin.Top - 9d), cell.Margin.Right, cell.Margin.Bottom);
            docked.Margin = new Thickness(cell.Margin.Left, 1, cell.Margin.Right, 1);
            target.SetValue(InstalledProperty, docked);
            dock.Children.Insert(dock.Children.IndexOf(cell) + 1, docked);
            return;
        }

        if (VisualTreeHelper.GetParent(cell) is not System.Windows.Controls.Grid grid)
        {
            return;
        }

        var splitter = new HeightSplitter
        {
            Target = target,
            MemoryKey = key,
            VerticalAlignment = VerticalAlignment.Top,
            // В верхнем отступе ячейки (12–14 точек), по середине.
            Margin = new Thickness(cell.Margin.Left, System.Math.Max(0d, (cell.Margin.Top - 7d) / 2d), cell.Margin.Right, 0)
        };
        System.Windows.Controls.Grid.SetRow(splitter, System.Windows.Controls.Grid.GetRow(cell));
        System.Windows.Controls.Grid.SetRowSpan(splitter, 1);
        System.Windows.Controls.Grid.SetColumn(splitter, System.Windows.Controls.Grid.GetColumn(cell));
        System.Windows.Controls.Grid.SetColumnSpan(splitter, System.Windows.Controls.Grid.GetColumnSpan(cell));
        System.Windows.Controls.Panel.SetZIndex(splitter, 10);
        splitter.SetBinding(VisibilityProperty, new System.Windows.Data.Binding(nameof(Visibility)) { Source = cell });
        target.SetValue(InstalledProperty, splitter);
        grid.Children.Add(splitter);
    }
}
