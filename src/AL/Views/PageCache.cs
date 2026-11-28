using System.Collections;
using System.Diagnostics;
using System.Windows.Threading;
using System.Windows;
using System.Windows.Controls;
using AL.ViewModels;

namespace AL.Views;

/// <summary>
/// ПРАВАЯ ПАНЕЛЬ ГЛАВНОГО ОКНА, ЗАПОМИНАЮЩАЯ ОКНА (решение пользователя, 08.10.2026, этап 1). Прежде – ContentControl:
/// при смене типа страницы её разметка уничтожалась, а новая строилась заново (шаблон, стили, столбцы, первая разметка) –
/// это 60–90 % времени перехода. Окна с признаком <see cref="NavItemViewModel.KeepsView"/> (окна выбора «Действий» и
/// «Отчётов», «Умолчания») строятся один раз: при уходе разметка СНИМАЕТСЯ С ЭКРАНА, а не уничтожается, при возврате –
/// ставится обратно.
///
/// СНИМАЕТСЯ, А НЕ ПРЯЧЕТСЯ: окна построены на паре Loaded/Unloaded – при появлении перечитывают список на момент «сейчас»
/// и подписываются на модель, при уходе отписываются, останавливают таймеры, пишут настройки. Снятая разметка получает
/// Unloaded, поставленная обратно – Loaded, как и прежде; спрятанная не получила бы ни того, ни другого, да ещё и попадалась
/// бы поиску по дереву (Ctrl+F, Insert в справочниках).
///
/// Прочие страницы показываются как прежде – одной общей разметкой (у той же разметки с новой моделью шаблон не строится
/// заново, «разметка прежняя»).
/// </summary>
public sealed class PageCache : Decorator
{
    public static readonly DependencyProperty PageProperty = DependencyProperty.Register(
        nameof(Page), typeof(object), typeof(PageCache), new PropertyMetadata(null, (d, _) => ((PageCache)d).Show()));

    /// <summary>Страница (SelectedContent главной модели); окно действия показывается своим окном выбора.</summary>
    public object? Page
    {
        get => GetValue(PageProperty);
        set => SetValue(PageProperty, value);
    }

    /// <summary>Запомненные окна: страница → её разметка.</summary>
    private readonly Dictionary<NavItemViewModel, ContentPresenter> _kept = new(ReferenceEqualityComparer.Instance);

    /// <summary>Разметка прочих страниц – одна, как у прежнего ContentControl.</summary>
    private ContentPresenter _plain = new();

    private void Show()
    {
        var shown = PageContentConverter.Shown(Page);
        ContentPresenter target;
        if (shown is NavItemViewModel { KeepsView: true } page)
        {
            if (!_kept.TryGetValue(page, out target!))
            {
                target = new ContentPresenter { Content = page };
                _kept[page] = target;
            }

            // Построено заранее – логический ребёнок панели; на экран – обычным порядком.
            if (_waiting.Remove(target))
            {
                RemoveLogicalChild(target);
            }

            page.ViewBuilt = true;

            // Ушли с прочей страницы на запомненную – её разметку отпускаем, как отпускал прежний ContentControl при смене
            // типа: иначе следующая прочая страница того же типа получила бы старую разметку («разметка прежняя»).
            // Новой разметкой, а не очисткой: снятый с экрана ContentPresenter шаблон не пересчитывает, и прежнее окно
            // вернулось бы с новой моделью (тест 180 «б»).
            if (_plain.Content is not null)
            {
                _plain.Content = null;
                _plain = new ContentPresenter();
            }
        }
        else
        {
            target = _plain;
            _plain.Content = shown;
        }

        // ОКНО, ОСТАЮЩЕЕСЯ НА ЭКРАНЕ (NavItemViewModel.StaysAttached, 09.10.2026): при уходе не снимается, а прячется. Снятие и
        // возврат заново подключают весь зрительный состав окна к ресурсам и наследуемым свойствам и заново раскладывают его –
        // у «Умолчаний» ~200 мс; спрятанное (Collapsed) показывается сразу. Loaded/Unloaded у такого окна при уходе и
        // возврате не приходят – признак только окнам, которым они не нужны.
        var stays = shown is NavItemViewModel { KeepsView: true, StaysAttached: true };
        if (stays)
        {
            if (!_layers.Children.Contains(target))
            {
                _layers.Children.Add(target);
            }

            if (_swap is not null)
            {
                _layers.Children.Remove(_swap);
                _swap = null;
            }
        }
        else if (!ReferenceEquals(_swap, target))
        {
            if (_swap is not null)
            {
                _layers.Children.Remove(_swap);
            }

            _layers.Children.Add(target);
            _swap = target;
        }

        var shownAgain = stays && target.IsLoaded && target.Visibility != Visibility.Visible;
        var focusHidden = false;
        var hidden = new List<UIElement>();
        foreach (UIElement layer in _layers.Children)
        {
            var visible = ReferenceEquals(layer, target);
            focusHidden |= !visible && layer.IsKeyboardFocusWithin;
            if (!visible && layer.Visibility == Visibility.Visible)
            {
                hidden.Add(layer);
            }

            layer.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
        }

        // Спрятанному окну – сигнал «спрятано» (вместо Unloaded): отписки и прочее, что окно делает при уходе.
        foreach (var layer in hidden)
        {
            Notify<IPageHidden>(layer, h => h.OnHidden());
        }

        // ФОКУС НЕ ОСТАЁТСЯ В СПРЯТАННОМ ОКНЕ (09.10.2026): клавиши (Delete, стрелки) иначе уходили бы в невидимое дерево или таблицу.
        if (focusHidden)
        {
            System.Windows.Input.Keyboard.ClearFocus();
        }

        // Спрятанное окно показано снова – Loaded не будет: элементам, которым при появлении есть что сделать, – сигнал.
        if (shownAgain)
        {
            Notify<IPageShownAgain>(target, s => s.OnShownAgain());
        }

        if (!ReferenceEquals(Child, _layers))
        {
            Child = _layers;
        }

        // КЛАВИАТУРНЫЙ ФОКУС НЕ ТЕРЯЕТСЯ (ошибка пользователя, 11.10.2026: на «3. Остатки и обороты» и «4. Отчёты пользователя»
        // горячие клавиши переставали работать). Фокус стоял в спрятанном окне выбора (снят выше) либо в снятой с экрана
        // странице – и оставался ни на чём: нажатия не доходили даже до главного окна. Окно, ставящее курсор само, успело
        // (Loaded раньше простоя) – тогда не трогаем; иначе фокус – главному окну, как после щелчка по пустому месту.
        Dispatcher.BeginInvoke(new Action(() =>
        {
            if (System.Windows.Input.Keyboard.FocusedElement is DependencyObject d
                && PresentationSource.FromDependencyObject(d) is not null
                && (d is not UIElement u || u.IsVisible))
            {
                return;
            }

            Window.GetWindow(this)?.Focus();
        }), System.Windows.Threading.DispatcherPriority.ContextIdle);
    }

    /// <summary>Сигнал элементам окна, отвечающим на него; внутрь ответившего не спускаемся (его строки и ячейки обходить незачем).</summary>
    private static void Notify<T>(DependencyObject root, Action<T> signal) where T : class
    {
        if (root is T listener)
        {
            signal(listener);
            return;
        }

        for (var i = 0; i < System.Windows.Media.VisualTreeHelper.GetChildrenCount(root); i++)
        {
            Notify(System.Windows.Media.VisualTreeHelper.GetChild(root, i), signal);
        }
    }

    /// <summary>Слои панели: показанная страница (снимаемая) и остающиеся на экране (спрятанные).</summary>
    private readonly Grid _layers = new();

    /// <summary>Показанная страница, снимаемая при уходе (обычный порядок).</summary>
    private ContentPresenter? _swap;

    // ==================== Построение заранее (этап 2) ====================

    /// <summary>Построены заранее и ещё не показаны: логические дети панели, на экране их нет.</summary>
    private readonly List<ContentPresenter> _waiting = new();

    /// <summary>Очередь окон на построение заранее.</summary>
    private readonly Queue<NavItemViewModel> _queue = new();

    /// <summary>Логические дети – показанное окно и построенные заранее (по ним идут поиск ресурсов и наследование свойств).</summary>
    protected override IEnumerator LogicalChildren
    {
        get
        {
            var children = new List<object>();
            if (Child is not null)
            {
                children.Add(Child);
            }

            children.AddRange(_waiting);
            return children.GetEnumerator();
        }
    }

    /// <summary>
    /// ПОСТРОИТЬ ЗАПОМИНАЕМЫЕ ОКНА ЗАРАНЕЕ (решение пользователя, 08.10.2026, этап 2): первый заход в окно строит его
    /// разметку – самый медленный. Окна строятся при запуске, в простое, по одному (между ними программа принимает ввод):
    /// разметка по шаблону и раскладка по размеру панели. БЕЗ ДАННЫХ: окно – логический ребёнок панели (ресурсы и шрифты
    /// главного окна ему видны), но не на экране, и Loaded не получает – список читается при настоящем показе, на момент
    /// «сейчас», как прежде. Начинается через <paramref name="delay"/> после вызова – запуск и первый кадр не ждут.
    /// </summary>
    public void Prebuild(IEnumerable<NavItemViewModel> pages, TimeSpan delay)
    {
        foreach (var page in pages.Where(p => p.KeepsView))
        {
            _queue.Enqueue(page);
        }

        var timer = new DispatcherTimer(DispatcherPriority.ApplicationIdle) { Interval = delay };
        timer.Tick += (_, _) =>
        {
            timer.Stop();
            BuildNext();
        };
        timer.Start();
    }

    /// <summary>Очередь пуста – всё построено (для тестов).</summary>
    public bool PrebuildDone => _queue.Count == 0;

    private void BuildNext()
    {
        // Окно закрыто (выход из программы до конца построения) – строить незачем: модели уже могли освободиться.
        if (!IsLoaded)
        {
            _queue.Clear();
            return;
        }

        while (_queue.Count > 0)
        {
            var page = _queue.Dequeue();
            if (_kept.ContainsKey(page))
            {
                continue;   // уже показано
            }

            var started = Stopwatch.GetTimestamp();
            var presenter = new ContentPresenter { Content = page };
            try
            {
                page.PrepareForPrebuild();   // данные – до раскладки: строки таблицы строятся сейчас, в простое (09.10.2026)
                _kept[page] = presenter;

                // ОСТАЮЩЕЕСЯ НА ЭКРАНЕ ОКНО – СРАЗУ В СЛОИ, НЕВИДИМЫМ (09.10.2026): подключение к экрану (ресурсы, наследуемые свойства,
                // Loaded) происходит сейчас, в простое, а не при первом заходе. Hidden – чтобы раскладка дошла до строк таблицы
                // (Collapsed не раскладывается); после неё – Collapsed.
                var stays = page.StaysAttached && page.PrebuildAttached;
                if (stays)
                {
                    if (Child is null)
                    {
                        Child = _layers;
                    }

                    presenter.Visibility = Visibility.Hidden;
                    _layers.Children.Add(presenter);
                }
                else
                {
                    _waiting.Add(presenter);
                    AddLogicalChild(presenter);
                }

                // Разметка окна – сразу, и стили механизма ввода – до раскладки: иначе первый показ (Loaded) сменил бы стиль строк
                // и таблица построила бы их заново (09.10.2026).
                presenter.ApplyTemplate();
                if (System.Windows.Media.VisualTreeHelper.GetChildrenCount(presenter) > 0
                    && System.Windows.Media.VisualTreeHelper.GetChild(presenter, 0) is { } view)
                {
                    EditFlow.ApplyMarksNow(view);
                }

                var size = new Size(Math.Max(ActualWidth, 400), Math.Max(ActualHeight, 300));
                presenter.Measure(size);
                presenter.Arrange(new Rect(size));
                if (stays)
                {
                    presenter.Visibility = Visibility.Collapsed;
                }

                page.ViewBuilt = true;
                AL.Services.DebugLog.Write(
                    $"окно построено заранее: {page.Title}, {(Stopwatch.GetTimestamp() - started) * 1000 / Stopwatch.Frequency} мс");
            }
            catch (Exception ex)
            {
                // Не построилось – построится обычным порядком при первом заходе.
                _kept.Remove(page);
                if (_waiting.Remove(presenter))
                {
                    RemoveLogicalChild(presenter);
                }

                _layers.Children.Remove(presenter);

                AL.Services.DebugLog.Write($"окно не построено заранее: {page.Title}: {ex}");
            }

            break;
        }

        if (_queue.Count > 0)
        {
            Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, new Action(BuildNext));
        }
    }
}
