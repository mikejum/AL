using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using AL.Services;

namespace AL.Views;

/// <summary>
/// СТОПКА ВСТРОЕННЫХ ОКОН (решение пользователя, 20.10.2026; замер на копии рабочей базы): прежде встроенное окно показывалось в одной
/// ячейке (ContentControl), и окно, поверх которого открывалось следующее (сообщение, вопрос, окно выполнения поверх списка предметов
/// «Выполнить работу», окно цены), УНИЧТОЖАЛОСЬ, а при возврате СТРОИЛОСЬ ЗАНОВО: «Назад» в список предметов – около 1 с, закрытое
/// сообщение над окном действия – 0,2–0,5 с. Теперь каждое окно – свой слой: открывается следующее – нижнее ПРЯЧЕТСЯ (остаётся в дереве,
/// Loaded/Unloaded не приходят, правка, выделение и прокрутка сохраняются), закрывается верхнее – нижнее показывается как было, и
/// клавиатурный фокус возвращается на элемент, где стоял. Порядок слоёв ведёт ShellHost (OverlayContent: новое – наверх, прежнее –
/// возврат к нему).
/// </summary>
public sealed class OverlayStack : Grid
{
    public static readonly DependencyProperty HostProperty = DependencyProperty.Register(
        nameof(Host), typeof(IShellHost), typeof(OverlayStack), new PropertyMetadata(null));

    public IShellHost? Host
    {
        get => (IShellHost?)GetValue(HostProperty);
        set => SetValue(HostProperty, value);
    }
    public static readonly DependencyProperty TopProperty = DependencyProperty.Register(
        nameof(Top), typeof(object), typeof(OverlayStack), new PropertyMetadata(null, (d, e) => ((OverlayStack)d).OnTopChanged(e.NewValue)));

    /// <summary>Верхнее (показанное) окно – Shell.OverlayContent.</summary>
    public object? Top
    {
        get => GetValue(TopProperty);
        set => SetValue(TopProperty, value);
    }

    /// <summary>Признак спрятанного слоя (окно под другим окном).</summary>
    private static readonly DependencyProperty CoveredProperty = DependencyProperty.RegisterAttached(
        "Covered", typeof(bool), typeof(OverlayStack), new PropertyMetadata(false));

    internal static void SetCovered(ContentControl control, bool covered) => control.SetValue(CoveredProperty, covered);

    private sealed class Layer
    {
        public required object Content { get; set; }
        public required ContentControl Host { get; init; }
        public IInputElement? Focus { get; set; }
    }

    private readonly List<Layer> _layers = new();
    private readonly Dictionary<object, Layer> _retained = new(ReferenceEqualityComparer.Instance);

    /// <summary>Элемент лежит в спрятанном слое (окно под другим окном): поиски по окну его пропускают.</summary>
    public static bool IsCovered(DependencyObject? node)
    {
        while (node is not null)
        {
            if (node is ContentControl c && (bool)c.GetValue(CoveredProperty))
            {
                return true;
            }

            node = ParentOf(node);
        }

        return false;
    }

    private void OnTopChanged(object? top)
    {
        if (top is null)
        {
            Children.Clear();
            _layers.Clear();
            _retained.Clear();
            return;
        }

        foreach (var pair in _retained.ToArray())
            if (Host is not ShellHost shellHost || !shellHost.RetainsPresentation(pair.Key))
            {
                Children.Remove(pair.Value.Host);
                _retained.Remove(pair.Key);
            }

        // Варианты выбытия имеют одну форму. Даже первый переход меняет лишь её
        // DataContext: ни контейнер, ни таблицы, ни кнопки не удаляются из дерева.
        if (top is AL.ViewModels.IGiveWindow { GiveSwitch.Draft: { } draft }
            && _layers.LastOrDefault() is { } current
            && current.Content is AL.ViewModels.IGiveWindow { GiveSwitch.Draft: { } previousDraft }
            && ReferenceEquals(draft, previousDraft)
            && current.Host.Content is DeleteOperationView shared)
        {
            EditFlow.CommitAllEdits(shared);
            current.Content = top;
            shared.DataContext = top;
            return;
        }

        // При замене варианта действия логическая стопка уже не содержит закрытое окно.
        if (top is AL.ViewModels.IDivideWindow { Switch.PresentationKey: { } key }
            && _layers.LastOrDefault() is { } division
            && division.Content is AL.ViewModels.IDivideWindow { Switch.PresentationKey: { } previousKey }
            && ReferenceEquals(key, previousKey) && division.Host.Content is DivideSelectionView selection)
        {
            division.Content = top;
            selection.Show(top);
            return;
        }

        // При замене варианта действия логическая стопка уже не содержит закрытое окно.
        // Убираем его одновременно с показом подготовленной замены, не открывая нижний экран.
        if (Host is { } shell && ReferenceEquals(top, shell.OverlayContent))
        {
            var active = shell.Overlays;
            for (var i = _layers.Count - 1; i >= 0; i--)
            {
                if (active.Any(content => ReferenceEquals(content, _layers[i].Content))) continue;
                RemoveLayer(i);
            }
        }

        var index = _layers.FindIndex(l => ReferenceEquals(l.Content, top));
        if (index >= 0)
        {
            // ВОЗВРАТ: верхние слои закрыты – снимаем, нижний показываем как был.
            for (var i = _layers.Count - 1; i > index; i--)
            {
                RemoveLayer(i);
            }

            Reveal(_layers[index]);
            return;
        }

        // НОВОЕ ОКНО: нижнее прячется (фокус запоминаем и снимаем – клавиши не должны уходить в невидимое окно).
        if (_layers.Count > 0 && _layers[^1] is { } below)
        {
            // Клавиатурный фокус, а если окно не впереди – логический фокус окна.
            var focused = Keyboard.FocusedElement as DependencyObject;
            if (focused is null || !IsInside(below.Host, focused))
            {
                focused = FocusManager.GetFocusScope(below.Host) is { } scope ? FocusManager.GetFocusedElement(scope) as DependencyObject : null;
            }

            below.Focus = focused is not null && IsInside(below.Host, focused) ? (IInputElement)focused : null;
            below.Host.SetValue(CoveredProperty, true);
            below.Host.Visibility = Visibility.Collapsed;
            if (below.Focus is not null)
            {
                Keyboard.ClearFocus();
            }
        }

        if (_retained.Remove(top, out var retained))
        {
            _layers.Add(retained);
            Reveal(retained);
            return;
        }

        var host = new ContentControl
        {
            Content = top is AL.ViewModels.IGiveWindow { GiveSwitch.Draft: not null }
                ? new DeleteOperationView { DataContext = top }
                : top is AL.ViewModels.IDivideWindow { Switch.PresentationKey: not null }
                    ? new DivideSelectionView(top) : top,
            Focusable = false, IsTabStop = false
        };
        Children.Add(host);
        _layers.Add(new Layer { Content = top, Host = host });
    }

    private void RemoveLayer(int index)
    {
        var layer = _layers[index];
        _layers.RemoveAt(index);
        if (Host is ShellHost shell && shell.RetainsPresentation(layer.Content))
        {
            // Смена варианта действия: сохраняем само дерево элементов, а не только данные.
            // Оно остаётся подключённым, поэтому возврат не вызывает Loaded и автофокус заново.
            if (Keyboard.FocusedElement is DependencyObject focused && IsInside(layer.Host, focused))
            {
                layer.Focus = (IInputElement)focused;
                Keyboard.ClearFocus();
            }
            layer.Host.SetValue(CoveredProperty, true);
            layer.Host.Visibility = Visibility.Collapsed;
            _retained[layer.Content] = layer;
        }
        else Children.Remove(layer.Host);
    }

    private void Reveal(Layer layer)
    {
        layer.Host.ClearValue(CoveredProperty);
        layer.Host.Visibility = Visibility.Visible;

        // ФОКУС – НА ПРЕЖНЕЕ МЕСТО (раньше простоя: просьба модели «курсор на ошибочное поле» придёт позже и победит). Элемент мог
        // исчезнуть (правку в ячейке закрыло сообщение) – тогда фокус главному окну, как после щелчка по пустому месту окна.
        var wanted = layer.Focus;
        layer.Focus = null;
        Dispatcher.BeginInvoke(new Action(() =>
        {
            if (!ReferenceEquals(_layers.LastOrDefault(), layer) || Keyboard.FocusedElement is DependencyObject now && IsInside(layer.Host, now))
            {
                return;
            }

            if (wanted is UIElement { IsVisible: true } element && IsInside(layer.Host, element))
            {
                element.Focus();
                Keyboard.Focus(element);
                if (FocusManager.GetFocusScope(element) is { } scope)
                {
                    FocusManager.SetFocusedElement(scope, element);   // и логический – окно не впереди, Keyboard.Focus не действует
                }
            }
            else if (Keyboard.FocusedElement is null && Window.GetWindow(this) is { } window)
            {
                window.Focus();   // фокуса нет нигде – нажатия иначе не дошли бы и до главного окна (как в PageCache)
            }
        }), DispatcherPriority.Input);
    }

    private static DependencyObject? ParentOf(DependencyObject n)
        => (n is Visual or System.Windows.Media.Media3D.Visual3D ? VisualTreeHelper.GetParent(n) : null) ?? LogicalTreeHelper.GetParent(n);

    private static bool IsInside(DependencyObject root, DependencyObject node)
    {
        for (var n = node; n is not null; n = ParentOf(n))
        {
            if (ReferenceEquals(n, root))
            {
                return true;
            }
        }

        return false;
    }
}
