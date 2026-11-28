using System.Collections.Specialized;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;

namespace AL.Views;

/// <summary>
/// ВИРТУАЛИЗИРОВАННАЯ ПЛИТКА ИКОНОК (решение пользователя, 09.10.2026; тест 182 `IconWrapPanelTests`): вместо WrapPanel в режиме
/// «Иконки». WrapPanel строит элемент на каждую запись – 50 000 объектов: около двух минут на показ (замер, тест 181). Эта
/// плитка строит только видимые иконки (и строку-другую про запас), положение прочих вычисляет: у иконок одна ширина
/// (шаблоны – 96 и 220), а высота ячейки – по самой высокой из построенных (название в одну или две строки).
///
/// Направления – как у WrapPanel: Horizontal – строками, прокрутка вниз («Крупные», «Мелкие»); Vertical – столбцами, прокрутка
/// вбок («Список»). Прокрутку ведёт сама (IScrollInfo; у списка нужен ScrollViewer.CanContentScroll="True"), колёсико в
/// «Списке» листает вбок. КЛАВИШИ – ТОЖЕ САМА (стрелки, Home/End, PageUp/PageDown; Shift – диапазон, Ctrl – только курсор):
/// навигация ListBox рассчитана на построенные элементы и на краю построенной части упиралась бы.
/// </summary>
public sealed class IconWrapPanel : VirtualizingPanel, IScrollInfo
{
    public static readonly DependencyProperty OrientationProperty = DependencyProperty.Register(
        nameof(Orientation), typeof(Orientation), typeof(IconWrapPanel),
        new FrameworkPropertyMetadata(Orientation.Horizontal, FrameworkPropertyMetadataOptions.AffectsMeasure));

    public Orientation Orientation
    {
        get => (Orientation)GetValue(OrientationProperty);
        set => SetValue(OrientationProperty, value);
    }

    /// <summary>Строк (столбцов) про запас с каждой стороны видимой части – прокрутка колёсиком не видит пустоты.</summary>
    private const int SpareLines = 1;

    private bool Horizontal => Orientation == Orientation.Horizontal;

    /// <summary>Размер ячейки – наибольший из построенных иконок (с полями).</summary>
    private Size _cell = Size.Empty;

    private Size _viewport;
    private Size _extent;
    private Vector _offset;
    private int _perLine = 1;
    private int _anchor = -1;
    private ItemsControl? _owner;

    /// <summary>
    /// Иконка, которую просили показать (BringIndexIntoView), – пока пользователь не прокрутил сам. Смещение к ней пересчитывается
    /// при каждой раскладке: в «Списке» прокрутка в конец выводит полосу прокрутки, окно становится ниже, в столбце иконок меньше –
    /// и последняя уезжала на несколько столбцов вправо, за край (тест 189, найдено полным прогоном 14.10.2026).
    /// </summary>
    private int _bringIndex = -1;

    // ==================== Разметка ====================

    protected override Size MeasureOverride(Size availableSize)
    {
        _ = InternalChildren;   // генератор панели заводится при первом обращении к детям
        var owner = ItemsControl.GetItemsOwner(this);
        HookOwner(IsLoaded ? owner : null);
        var count = owner?.Items.Count ?? 0;
        var viewport = new Size(
            double.IsInfinity(availableSize.Width) ? 800 : availableSize.Width,
            double.IsInfinity(availableSize.Height) ? 600 : availableSize.Height);

        if (count == 0)
        {
            CleanUp(0, -1);
            UpdateScroll(viewport, new Size(0, 0));
            return new Size(0, 0);
        }

        if (_cell.IsEmpty)
        {
            Realize(0, 0);    // по первой иконке – размер ячейки
        }

        // Ячейка могла вырасти на новых иконках (две строки названия) – тогда раскладка ещё раз, по новому размеру.
        for (var pass = 0; pass < 2; pass++)
        {
            var before = _cell;
            Layout(viewport, count, out var first, out var last);
            CleanUp(first, last);   // сперва – убрать ушедшие: они переработаются и тут же послужат новым (тест 211)
            Realize(first, last);
            if (before == _cell)
            {
                break;
            }
        }

        Layout(viewport, count, out _, out _);
        return viewport;
    }

    /// <summary>Иконок в строке, протяжённость, видимый диапазон по смещению.</summary>
    private void Layout(Size viewport, int count, out int first, out int last)
    {
        var cell = CellOrDefault();
        var across = Horizontal ? viewport.Width : viewport.Height;
        var cellAcross = Horizontal ? cell.Width : cell.Height;
        var cellAlong = Horizontal ? cell.Height : cell.Width;
        _perLine = Math.Max(1, (int)Math.Floor(across / cellAcross));
        var lines = (count + _perLine - 1) / _perLine;
        var extent = Horizontal
            ? new Size(Math.Max(viewport.Width, _perLine * cell.Width), lines * cell.Height)
            : new Size(lines * cell.Width, Math.Max(viewport.Height, _perLine * cell.Height));
        UpdateScroll(viewport, extent);
        if (_bringIndex >= 0 && _bringIndex < count)
        {
            var wanted = OffsetToShow(_bringIndex, cell);
            var clamped = Math.Max(0, Math.Min(wanted, Horizontal ? _extent.Height - _viewport.Height : _extent.Width - _viewport.Width));
            if (clamped != (Horizontal ? _offset.Y : _offset.X))
            {
                if (Horizontal)
                {
                    _offset.Y = clamped;
                }
                else
                {
                    _offset.X = clamped;
                }

                ScrollOwner?.InvalidateScrollInfo();
            }
        }

        var along = Horizontal ? _offset.Y : _offset.X;
        var visible = Horizontal ? viewport.Height : viewport.Width;
        var firstLine = Math.Max(0, (int)Math.Floor(along / cellAlong) - SpareLines);
        var lastLine = Math.Min(lines - 1, (int)Math.Ceiling((along + visible) / cellAlong) + SpareLines);
        first = firstLine * _perLine;
        last = Math.Min(count - 1, (lastLine + 1) * _perLine - 1);
    }

    private Size CellOrDefault() => _cell.IsEmpty || _cell.Width <= 0 || _cell.Height <= 0 ? new Size(100, 100) : _cell;

    /// <summary>Построить иконки диапазона (уже построенные – только измерить).</summary>
    private void Realize(int first, int last)
    {
        if (last < first)
        {
            return;
        }

        var generator = ItemContainerGenerator;
        var start = generator.GeneratorPositionFromIndex(first);
        var childIndex = start.Offset == 0 ? start.Index : start.Index + 1;
        using (generator.StartAt(start, GeneratorDirection.Forward, true))
        {
            for (var i = first; i <= last; i++, childIndex++)
            {
                if (generator.GenerateNext(out var isNew) is not UIElement child)
                {
                    break;
                }

                // Переработанная иконка (см. CleanUp) приходит «не новой», но в плитке её нет – вставить и подготовить к записи.
                var recycled = !isNew && !ReferenceEquals(VisualTreeHelper.GetParent(child), this);
                if (isNew || recycled)
                {
                    if (childIndex >= InternalChildren.Count)
                    {
                        AddInternalChild(child);
                    }
                    else
                    {
                        InsertInternalChild(childIndex, child);
                    }

                    generator.PrepareItemContainer(child);
                }

                child.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
                var size = child.DesiredSize;
                _cell = _cell.IsEmpty
                    ? size
                    : new Size(Math.Max(_cell.Width, size.Width), Math.Max(_cell.Height, size.Height));
            }
        }
    }

    /// <summary>
    /// Убрать иконки вне диапазона (у выделенной с фокусом – оставить: фокус ушёл бы из списка). ИКОНКИ ПЕРЕРАБАТЫВАЮТСЯ
    /// (решение пользователя, 10.10.2026; тест 211): ушедшая с экрана отдаётся генератору (Recycle) и служит следующей записи
    /// уже построенным шаблоном – меняются только данные. Прежде она уничтожалась, и прокрутка на страницу строила все
    /// новые иконки с нуля (замер: 200–330 → 100–165 мс на страницу).
    /// </summary>
    private void CleanUp(int first, int last)
    {
        var generator = ItemContainerGenerator;
        for (var i = InternalChildren.Count - 1; i >= 0; i--)
        {
            var index = generator.IndexFromGeneratorPosition(new GeneratorPosition(i, 0));
            if (index >= first && index <= last)
            {
                continue;
            }

            if (InternalChildren[i].IsKeyboardFocusWithin)
            {
                continue;
            }

            ((IRecyclingItemContainerGenerator)generator).Recycle(new GeneratorPosition(i, 0), 1);
            RemoveInternalChildRange(i, 1);
        }
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        var generator = ItemContainerGenerator;
        var cell = CellOrDefault();
        for (var i = 0; i < InternalChildren.Count; i++)
        {
            var child = InternalChildren[i];
            var index = generator.IndexFromGeneratorPosition(new GeneratorPosition(i, 0));
            if (index < 0)
            {
                continue;
            }

            var line = index / _perLine;
            var place = index % _perLine;
            var position = Horizontal
                ? new Point(place * cell.Width - _offset.X, line * cell.Height - _offset.Y)
                : new Point(line * cell.Width - _offset.X, place * cell.Height - _offset.Y);
            child.Arrange(new Rect(position, child.DesiredSize));
        }

        return finalSize;
    }

    protected override void OnItemsChanged(object sender, ItemsChangedEventArgs args)
    {
        switch (args.Action)
        {
            case NotifyCollectionChangedAction.Remove:
            case NotifyCollectionChangedAction.Replace:
            case NotifyCollectionChangedAction.Move:
                RemoveInternalChildRange(args.Position.Index, args.ItemUICount);
                break;
            case NotifyCollectionChangedAction.Reset:
                if (InternalChildren.Count > 0)
                {
                    RemoveInternalChildRange(0, InternalChildren.Count);
                }

                _anchor = -1;
                _bringIndex = -1;
                _cell = Size.Empty;   // сменился шаблон иконок или список – ячейка заново
                break;
        }

        base.OnItemsChanged(sender, args);
    }

    /// <summary>Сменился шаблон иконок («Крупные» ↔ «Мелкие») – ячейка заново.</summary>
    protected override void OnClearChildren()
    {
        base.OnClearChildren();
        _cell = Size.Empty;
    }

    // ==================== Прокрутка ====================

    private void UpdateScroll(Size viewport, Size extent)
    {
        var changed = viewport != _viewport || extent != _extent;
        _viewport = viewport;
        _extent = extent;
        var clamped = new Vector(
            Math.Max(0, Math.Min(_offset.X, _extent.Width - _viewport.Width)),
            Math.Max(0, Math.Min(_offset.Y, _extent.Height - _viewport.Height)));
        if (clamped != _offset)
        {
            _offset = clamped;
            changed = true;
        }

        if (changed)
        {
            ScrollOwner?.InvalidateScrollInfo();
        }
    }

    public bool CanHorizontallyScroll { get; set; }

    public bool CanVerticallyScroll { get; set; }

    public double ExtentWidth => _extent.Width;

    public double ExtentHeight => _extent.Height;

    public double ViewportWidth => _viewport.Width;

    public double ViewportHeight => _viewport.Height;

    public double HorizontalOffset => _offset.X;

    public double VerticalOffset => _offset.Y;

    public ScrollViewer? ScrollOwner { get; set; }

    private const double Line = 24;

    public void LineUp() => SetVerticalOffset(VerticalOffset - Line);

    public void LineDown() => SetVerticalOffset(VerticalOffset + Line);

    public void LineLeft() => SetHorizontalOffset(HorizontalOffset - Line);

    public void LineRight() => SetHorizontalOffset(HorizontalOffset + Line);

    public void PageUp() => SetVerticalOffset(VerticalOffset - ViewportHeight);

    public void PageDown() => SetVerticalOffset(VerticalOffset + ViewportHeight);

    public void PageLeft() => SetHorizontalOffset(HorizontalOffset - ViewportWidth);

    public void PageRight() => SetHorizontalOffset(HorizontalOffset + ViewportWidth);

    /// <summary>Колёсико: в «Списке» (столбцами) – вбок, как в Проводнике.</summary>
    private double Wheel => SystemParameters.WheelScrollLines * Line;

    public void MouseWheelUp()
    {
        if (Horizontal)
        {
            SetVerticalOffset(VerticalOffset - Wheel);
        }
        else
        {
            SetHorizontalOffset(HorizontalOffset - Wheel);
        }
    }

    public void MouseWheelDown()
    {
        if (Horizontal)
        {
            SetVerticalOffset(VerticalOffset + Wheel);
        }
        else
        {
            SetHorizontalOffset(HorizontalOffset + Wheel);
        }
    }

    public void MouseWheelLeft() => SetHorizontalOffset(HorizontalOffset - Wheel);

    public void MouseWheelRight() => SetHorizontalOffset(HorizontalOffset + Wheel);

    public void SetHorizontalOffset(double offset)
    {
        _bringIndex = -1;   // прокрутили сами – просьба показать иконку снята
        offset = Math.Max(0, Math.Min(offset, _extent.Width - _viewport.Width));
        if (offset != _offset.X)
        {
            _offset.X = offset;
            ScrollOwner?.InvalidateScrollInfo();
            InvalidateMeasure();
        }
    }

    public void SetVerticalOffset(double offset)
    {
        _bringIndex = -1;
        offset = Math.Max(0, Math.Min(offset, _extent.Height - _viewport.Height));
        if (offset != _offset.Y)
        {
            _offset.Y = offset;
            ScrollOwner?.InvalidateScrollInfo();
            InvalidateMeasure();
        }
    }

    public Rect MakeVisible(Visual visual, Rect rectangle)
    {
        for (var i = 0; i < InternalChildren.Count; i++)
        {
            if (ReferenceEquals(InternalChildren[i], visual) || InternalChildren[i].IsAncestorOf(visual))
            {
                var index = ItemContainerGenerator.IndexFromGeneratorPosition(new GeneratorPosition(i, 0));
                if (index >= 0)
                {
                    BringIndexIntoView(index);
                }

                break;
            }
        }

        return rectangle;
    }

    /// <summary>Прокрутить к иконке (ScrollIntoView списка зовёт это для непостроенной).</summary>
    protected override void BringIndexIntoView(int index)
    {
        if (index < 0)
        {
            return;
        }

        var offset = OffsetToShow(index, CellOrDefault());
        if (Horizontal)
        {
            SetVerticalOffset(offset);
        }
        else
        {
            SetHorizontalOffset(offset);
        }

        _bringIndex = index;   // после установки: сеттеры просьбу снимают
        InvalidateMeasure();
    }

    /// <summary>Смещение вдоль прокрутки, при котором иконка видна целиком (ближайшее к нынешнему).</summary>
    private double OffsetToShow(int index, Size cell)
    {
        var line = index / Math.Max(1, _perLine);
        var along = Horizontal ? cell.Height : cell.Width;
        var visible = Horizontal ? _viewport.Height : _viewport.Width;
        var offset = Horizontal ? _offset.Y : _offset.X;
        var start = line * along;
        if (start < offset)
        {
            return start;
        }

        return start + along > offset + visible ? start + along - visible : offset;
    }

    /// <summary>Для проверок: построено иконок.</summary>
    public int RealizedCount => InternalChildren.Count;

    // ==================== Клавиши ====================

    /// <summary>
    /// Клавиши списка – ПОКА ПЛИТКА НА ЭКРАНЕ: смена вида иконок ставит новую плитку, а прежняя, оставшись подписанной,
    /// перехватывала бы нажатие и листала себя (тест 182).
    /// </summary>
    public IconWrapPanel()
    {
        Loaded += (_, _) => HookOwner(ItemsControl.GetItemsOwner(this));
        Unloaded += (_, _) => HookOwner(null);
    }

    private void HookOwner(ItemsControl? owner)
    {
        if (ReferenceEquals(owner, _owner))
        {
            return;
        }

        if (_owner is not null)
        {
            _owner.PreviewKeyDown -= OnOwnerKeyDown;
        }

        _owner = owner;
        if (_owner is not null)
        {
            _owner.PreviewKeyDown += OnOwnerKeyDown;
        }
    }

    private void OnOwnerKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Handled || !IsLoaded || sender is not ListBox list || list.Items.Count == 0
            || Keyboard.Modifiers.HasFlag(ModifierKeys.Alt))
        {
            return;
        }

        var current = CurrentIndex(list);
        var lines = Math.Max(1, (int)Math.Floor((Horizontal ? _viewport.Height : _viewport.Width)
                                               / (Horizontal ? CellOrDefault().Height : CellOrDefault().Width)));
        int? target = e.Key switch
        {
            Key.Left => current - (Horizontal ? 1 : _perLine),
            Key.Right => current + (Horizontal ? 1 : _perLine),
            Key.Up => current - (Horizontal ? _perLine : 1),
            Key.Down => current + (Horizontal ? _perLine : 1),
            Key.Home => 0,
            Key.End => list.Items.Count - 1,
            Key.PageUp => current - lines * _perLine,
            Key.PageDown => current + lines * _perLine,
            _ => null,
        };

        if (target is not { } wanted)
        {
            return;
        }

        e.Handled = true;
        var index = Math.Max(0, Math.Min(list.Items.Count - 1, wanted));
        if (index == current && list.SelectedItems.Count == 1 && ReferenceEquals(list.SelectedItem, list.Items[index]))
        {
            return;
        }

        // Сперва – отложенное ScrollViewer'а (просьба показать прежнюю иконку с фокусом): выполнившись после прокрутки, оно
        // вернуло бы плитку назад (тест 182).
        UpdateLayout();
        BringIndexIntoView(index);
        UpdateLayout();
        var item = list.Items[index];
        var shift = Keyboard.Modifiers.HasFlag(ModifierKeys.Shift) && list.SelectionMode != SelectionMode.Single;
        var ctrl = Keyboard.Modifiers.HasFlag(ModifierKeys.Control);
        if (shift)
        {
            var anchor = _anchor >= 0 && _anchor < list.Items.Count ? _anchor : current;
            var from = Math.Min(anchor, index);
            var to = Math.Max(anchor, index);
            list.SelectedItems.Clear();
            for (var i = from; i <= to; i++)
            {
                list.SelectedItems.Add(list.Items[i]);
            }

            _anchor = anchor;
        }
        else if (!ctrl)
        {
            list.SelectedItem = item;
            _anchor = index;
        }

        (list.ItemContainerGenerator.ContainerFromIndex(index) as UIElement)?.Focus();
    }

    /// <summary>Иконка с фокусом, иначе выделенная, иначе первая.</summary>
    private static int CurrentIndex(ListBox list)
    {
        if (Keyboard.FocusedElement is DependencyObject focused
            && ItemsControl.ContainerFromElement(list, focused) is ListBoxItem item)
        {
            var index = list.ItemContainerGenerator.IndexFromContainer(item);
            if (index >= 0)
            {
                return index;
            }
        }

        return list.SelectedIndex >= 0 ? list.SelectedIndex : 0;
    }
}
