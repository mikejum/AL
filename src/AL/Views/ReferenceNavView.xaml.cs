using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using AL.Services;
using AL.ViewModels;

namespace AL.Views;

/// <summary>Первая страница справочника: дерево связанных таблиц.</summary>
public partial class ReferenceNavView : UserControl, IPageShownAgain
{
    public ReferenceNavView()
    {
        InitializeComponent();

        // Ввод имени прямо в строке дерева: события поля ввода всплывают к дереву, здесь их и ловим.
        NavTree.AddHandler(TextBox.LostFocusEvent, new RoutedEventHandler(OnInlineLostFocus), true);
        NavTree.AddHandler(UIElement.KeyDownEvent, new KeyEventHandler(OnInlineKeyDown), true);

        // Представление ПЕРЕИСПОЛЬЗУЕТСЯ для деревьев объектов/субъектов/операций (один
        // экземпляр, разные DataContext). OnLoaded срабатывает один раз — подписка EditRequested
        // тогда доставалась лишь первому дереву, и авто-фокус ячейки работал только в нём.
        // Переподписываемся при каждой смене DataContext, чтобы фокус работал во всех справочниках.
        DataContextChanged += OnNavDataContextChanged;

        // Представление пересоздаётся при каждом заходе на страницу: при выгрузке отписываемся от модели, иначе на ней
        // копились бы подписки старых (уже мёртвых) представлений — лишние вызовы EditRequested и утечка. В общем дереве
        // «Свойства» (07.10.2026) представление одно на все разделы: модель меняется с выбором ветви.
        Unloaded += OnNavUnloaded;
    }

    private void OnNavUnloaded(object sender, RoutedEventArgs e)
    {
        if (DataContext is ReferenceNavViewModel vm)
        {
            vm.EditRequested -= OnEditRequested;
        }

        LiveViews.RemoveAll(w => !w.TryGetTarget(out var v) || ReferenceEquals(v, this));
    }

    /// <summary>
    /// ЖИВЫЕ ПРЕДСТАВЛЕНИЯ ДЕРЕВЬЕВ — в порядке появления (последнее — самое верхнее).
    ///
    /// ОДНА МОДЕЛЬ БЫВАЕТ ПОКАЗАНА ДВАЖДЫ (ошибка, найденная пользователем 17.09.2026): страница
    /// меню «Справочник субъектов» остаётся под окном, а поверх таблицы тем же деревом открыто
    /// окно. Оба представления ставили курсор каждое в своё поле ввода новой ветки, и поле,
    /// у которого курсор отняли, «мягко» подтверждало пустое имя — ветка тут же пропадала.
    /// Теперь ввод ведёт одно представление (см. <see cref="LeadsEditing"/>).
    /// </summary>
    private static readonly List<WeakReference<ReferenceNavView>> LiveViews = new();

    /// <summary>
    /// Ведёт ли это представление ввод имени своей модели: то, где сейчас клавиатурный фокус
    /// (там нажата кнопка или клавиша); фокуса ни в одном нет — показанное последним (окно поверх
    /// страницы).
    /// </summary>
    private bool LeadsEditing()
    {
        LiveViews.RemoveAll(w => !w.TryGetTarget(out _));
        var mates = LiveViews
            .Select(w => w.TryGetTarget(out var v) ? v : null)
            .Where(v => v is not null && v.IsVisible && ReferenceEquals(v.DataContext, DataContext))
            .ToList();
        if (mates.Count <= 1)
        {
            return true;
        }

        var focused = mates.FirstOrDefault(v => v!.IsKeyboardFocusWithin);
        return ReferenceEquals(focused ?? mates[^1], this);
    }

    private void OnNavDataContextChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (e.OldValue is ReferenceNavViewModel oldVm)
        {
            oldVm.EditRequested -= OnEditRequested;
        }

        if (e.NewValue is ReferenceNavViewModel newVm)
        {
            newVm.EditRequested -= OnEditRequested; // без дублей, если OnLoaded уже подписал
            newVm.EditRequested += OnEditRequested;
        }

        RestorePanelWidths();
    }

    // ==================== Ширины дерева, словаря и синонимов (решение пользователя, 07.10.2026) ====================
    // Общие для всех деревьев «Настройки»; у справочника без синонимов («Свойства субъектов») – свой набор: там панелей две.

    /// <summary>Ключ хранения ширин панелей дерева справочников.</summary>
    public const string PanelWidthsKey = "ReferenceNavPanels";

    private bool HasSynonyms => DataContext is ReferenceNavViewModel { ShowSynonyms: true };

    private string WidthsKeyNow => HasSynonyms ? PanelWidthsKey : PanelWidthsKey + ": без синонимов";

    private void RestorePanelWidths()
    {
        // Без синонимов ширину их столбца решает стиль (0) – своё значение, оставшееся от другого дерева или от
        // перетаскивания, стиль перебило бы, и справа висела бы пустая панель.
        if (!HasSynonyms)
        {
            SynonymsCol.ClearValue(ColumnDefinition.WidthProperty);
            SynonymsCol.ClearValue(ColumnDefinition.MinWidthProperty);
        }

        var s = UserSettings.Current;
        var key = WidthsKeyNow;
        if (s.GetColumnWidth(key, "tree") is not double t || t <= 0 || s.GetColumnWidth(key, "dictionary") is not double d || d <= 0)
        {
            return;
        }

        // Звёздными долями – панели и дальше тянутся вместе с окном.
        TreeCol.Width = new GridLength(t, GridUnitType.Star);
        DictionaryCol.Width = new GridLength(d, GridUnitType.Star);
        if (HasSynonyms && s.GetColumnWidth(key, "synonyms") is double syn && syn > 0)
        {
            SynonymsCol.Width = new GridLength(syn, GridUnitType.Star);
        }
    }

    /// <summary>Разделитель отпущен – запомнить ширины панелей.</summary>
    private void OnPanelSplitterDragCompleted(object sender, System.Windows.Controls.Primitives.DragCompletedEventArgs e)
    {
        if (TreeCol.ActualWidth <= 0 || DictionaryCol.ActualWidth <= 0)
        {
            return;
        }

        var s = UserSettings.Current;
        var key = WidthsKeyNow;
        s.SetColumnWidth(key, "tree", TreeCol.ActualWidth);
        s.SetColumnWidth(key, "dictionary", DictionaryCol.ActualWidth);
        if (HasSynonyms && SynonymsCol.ActualWidth > 0)
        {
            s.SetColumnWidth(key, "synonyms", SynonymsCol.ActualWidth);
        }

        s.Save();
    }

    /// <summary>Enter — подтвердить имя, Esc — отменить. Действуют только в поле ввода строки.</summary>
    private void OnInlineKeyDown(object sender, KeyEventArgs e)
    {
        if (DataContext is not ReferenceNavViewModel vm
            || e.OriginalSource is not TextBox tb
            || tb.DataContext is not ObjectHistoryNode node || !node.IsEditing)
        {
            return;
        }

        if (e.Key == Key.Enter)
        {
            vm.CommitEditFromKeyboard(node);
            e.Handled = true;
            FocusSelectedWhenReady();
        }
        else if (e.Key == Key.Escape)
        {
            vm.CancelEdit(node);
            e.Handled = true;
            FocusSelectedWhenReady();
        }
    }

    /// <summary>Уход фокуса из поля ввода — подтвердить имя (мягко).</summary>
    private void OnInlineLostFocus(object sender, RoutedEventArgs e)
    {
        if (DataContext is ReferenceNavViewModel vm
            && e.OriginalSource is TextBox tb
            && tb.DataContext is ObjectHistoryNode node && node.IsEditing)
        {
            // Курсор ушёл в поле ввода ТОЙ ЖЕ ветки в другом представлении этой модели — ввод
            // продолжается там, подтверждать (и тем более отменять пустое имя) нечего.
            if (Keyboard.FocusedElement is TextBox { DataContext: ObjectHistoryNode other } box
                && !ReferenceEquals(box, tb) && ReferenceEquals(other, node))
            {
                return;
            }

            vm.CommitEditFromFocusLoss(node);
        }
    }

    /// <summary>
    /// Модель просит поставить курсор в поле ввода имени — ищем его и фокусируем. Только в том
    /// представлении, которое ведёт ввод (см. <see cref="LeadsEditing"/>).
    /// </summary>
    private void OnEditRequested(ObjectHistoryNode node)
    {
        if (LeadsEditing())
        {
            FocusInlineEditor(node, attemptsLeft: 20);
        }
    }

    private void FocusInlineEditor(ObjectHistoryNode node, int attemptsLeft)
    {
        // ContextIdle: ставим фокус ПОСЛЕ того, как дерево разберётся со своим выделением
        // (иначе выделяемая строка перехватывала фокус у поля ввода — новая ячейка появлялась
        // «неготовой к правке»). Keyboard.Focus — чтобы фокус был именно клавиатурный.
        Dispatcher.BeginInvoke(new Action(() =>
        {
            var container = FindContainer(NavTree, node);
            var box = container is null ? null : FindEditingTextBox(container, node);
            if (box is { IsVisible: true })
            {
                box.Focus();
                Keyboard.Focus(box);
                box.SelectAll();

                // Проверяем: если фокус не «прилип» (перехватила строка дерева) — ещё попытка.
                if (!box.IsKeyboardFocused && attemptsLeft > 0)
                {
                    FocusInlineEditor(node, attemptsLeft - 1);
                }

                return;
            }

            if (attemptsLeft > 0)
            {
                FocusInlineEditor(node, attemptsLeft - 1);
            }
        }), DispatcherPriority.Input);
    }

    /// <summary>Найти видимое поле ввода имени этой строки в дереве визуальных элементов.</summary>
    private static TextBox? FindEditingTextBox(DependencyObject root, ObjectHistoryNode node)
    {
        if (root is TextBox tb && tb.IsVisible && ReferenceEquals(tb.DataContext, node))
        {
            return tb;
        }

        var count = VisualTreeHelper.GetChildrenCount(root);
        for (var i = 0; i < count; i++)
        {
            var found = FindEditingTextBox(VisualTreeHelper.GetChild(root, i), node);
            if (found is not null)
            {
                return found;
            }
        }

        return null;
    }

    /// <summary>
    /// Стрелки ↑/↑ двигают выбор по ветвям НАПРЯМУЮ — не полагаясь на клавиатурный фокус
    /// дерева. У встроенного окна фокус при открытии оказывался не на ветви, и первое
    /// нажатие уходило «вхолостую» (лишь заводило рамку в дерево). Перехватываем стрелки на
    /// всём окне дерева и сами переставляем выбор на соседнюю видимую ветвь — тогда каждое
    /// нажатие сразу двигает выбор.
    /// </summary>
    private void OnNavKeyDown(object sender, KeyEventArgs e)
    {
        if (DataContext is not ReferenceNavViewModel vm)
        {
            return;
        }

        // Enter — «Перейти» (открыть таблицу выбранной ветви), как двойной щелчок. НО в
        // режиме ввода имени поля Enter принадлежит полю ввода (подтверждение имени) —
        // тогда не перехватываем: событие дойдёт до OnInlineKeyDown.
        if (e.Key == Key.Enter)
        {
            if (e.OriginalSource is TextBox)
            {
                return; // фокус в поле ввода — Enter подтвердит имя (OnInlineKeyDown)
            }

            // Идёт ввод имени, но авто-фокус не встал: Enter пришёл на дерево, а не в поле.
            // Раньше это уходило в «Перейти» — отсюда «Enter срабатывает примерно в половине
            // случаев». Теперь подтверждаем имя из модели НЕЗАВИСИМО от фокуса.
            if (vm.IsEditingName)
            {
                vm.CommitEditByKeyboard();
                e.Handled = true;
                FocusSelectedWhenReady();
                return;
            }

            if (vm.Combined is not { TopSelected: true } && vm.OpenCommand.CanExecute(null))
            {
                vm.OpenCommand.Execute(null);
                e.Handled = true;
            }

            return;
        }

        if (e.Key != Key.Up && e.Key != Key.Down)
        {
            return;
        }

        // Плоский список ВИДИМЫХ ветвей (свёрнутые узлы детей не показывают).
        var visible = new List<ObjectHistoryNode>();
        Flatten(vm.TreeRoots, visible);
        if (visible.Count == 0)
        {
            return;
        }

        var current = vm.Combined?.SelectedNode ?? vm.Selected;
        var index = current is null ? -1 : visible.IndexOf(current);
        var next = index < 0
            ? 0
            : e.Key == Key.Down
                ? Math.Min(index + 1, visible.Count - 1)
                : Math.Max(index - 1, 0);

        var target = visible[next];

        // Выбор ветви: тот же путь, что при щелчке (IsSelectedNode ведёт выделение в дереве,
        // Selected — подсветку и «хлебные крошки»).
        target.IsSelectedNode = true;
        SelectNode(vm, target);

        // Прокрутить к ветви и отдать ей фокус — чтобы рамка шла вместе с выбором.
        Dispatcher.BeginInvoke(new Action(() =>
        {
            var container = FindContainer(NavTree, target);
            if (container is not null)
            {
                container.BringIntoView();
                container.Focus();
            }
        }), DispatcherPriority.Input);

        e.Handled = true;
    }

    /// <summary>Плоский список видимых ветвей в порядке дерева (учёт свёрнутых узлов).</summary>
    private static void Flatten(IEnumerable<ObjectHistoryNode> nodes, List<ObjectHistoryNode> result)
    {
        foreach (var node in nodes)
        {
            result.Add(node);
            if (node.IsExpanded && node.Children.Count > 0)
            {
                Flatten(node.Children, result);
            }
        }
    }

    /// <summary>Найти контейнер строки по её узлу (обходя раскрытые ветви).</summary>
    private static TreeViewItem? FindContainer(ItemsControl parent, ObjectHistoryNode node)
    {
        for (var i = 0; i < parent.Items.Count; i++)
        {
            if (parent.ItemContainerGenerator.ContainerFromIndex(i) is not TreeViewItem item)
            {
                continue;
            }

            if (ReferenceEquals(item.DataContext, node))
            {
                return item;
            }

            var found = FindContainer(item, node);
            if (found is not null)
            {
                return found;
            }
        }

        return null;
    }

    /// <summary>
    /// При открытии сразу отдаём КЛАВИАТУРНЫЙ фокус выделенной ветви дерева. Без этого
    /// первое нажатие стрелки лишь переводило фокус в дерево (на выделенную ветвь), а
    /// выбор двигался только со второго нажатия.
    /// </summary>
    /// <summary>Окно «Свойства» показано снова (спрятано, а не снято, 09.10.2026) – то же, что при Loaded: в список живых, фокус на ветвь.</summary>
    public void OnShownAgain() => OnLoaded(this, new RoutedEventArgs());

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        // Показанное последним — в конец списка (см. LiveViews).
        LiveViews.RemoveAll(w => !w.TryGetTarget(out var v) || ReferenceEquals(v, this));
        LiveViews.Add(new WeakReference<ReferenceNavView>(this));

        if (DataContext is ReferenceNavViewModel vm)
        {
            vm.EditRequested -= OnEditRequested;
            vm.EditRequested += OnEditRequested;
        }

        RestorePanelWidths();
        FocusSelectedWhenReady();
    }

    /// <summary>
    /// Контейнеры строк дерева создаются не сразу (и не всегда готовы к моменту Loaded).
    /// Ждём готовности генератора, затем ставим фокус — на «пустом» ContextIdle, уже после
    /// того как оболочка показала окно и разобралась со своим фокусом.
    /// </summary>
    private void FocusSelectedWhenReady()
    {
        var gen = NavTree.ItemContainerGenerator;

        if (gen.Status == GeneratorStatus.ContainersGenerated)
        {
            Dispatcher.BeginInvoke(new Action(FocusSelectedItem), DispatcherPriority.ContextIdle);
            return;
        }

        void Handler(object? s, EventArgs args)
        {
            if (gen.Status != GeneratorStatus.ContainersGenerated)
            {
                return;
            }

            gen.StatusChanged -= Handler;
            Dispatcher.BeginInvoke(new Action(FocusSelectedItem), DispatcherPriority.ContextIdle);
        }

        gen.StatusChanged += Handler;
    }

    private void FocusSelectedItem()
    {
        if (NavTree.Items.Count == 0)
        {
            return;
        }

        // Выделен корень (задаётся при загрузке дерева); если контейнер ещё не готов —
        // берём контейнер первой строки. Клавиатурный фокус на TreeViewItem включает ход
        // стрелками сразу, без «холостого» первого нажатия.
        var container = FindSelectedContainer(NavTree)
                        ?? NavTree.ItemContainerGenerator.ContainerFromIndex(0) as TreeViewItem;

        if (container is null)
        {
            return;
        }

        container.Focus();
        Keyboard.Focus(container);
    }

    /// <summary>Найти контейнер выделенной ветви (обходя раскрытые узлы).</summary>
    private static TreeViewItem? FindSelectedContainer(ItemsControl parent)
    {
        for (var i = 0; i < parent.Items.Count; i++)
        {
            if (parent.ItemContainerGenerator.ContainerFromIndex(i) is not TreeViewItem item)
            {
                continue;
            }

            if (item.IsSelected)
            {
                return item;
            }

            var found = FindSelectedContainer(item);
            if (found is not null)
            {
                return found;
            }
        }

        return null;
    }

    /// <summary>
    /// Выбор в словаре изменился — сообщаем модели набор выделенных значений (для хвоста
    /// строки пути «= Значение 1, Значение 2»).
    /// </summary>
    private void OnValueSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (DataContext is ReferenceNavViewModel vm)
        {
            vm.SetSelectedValues(ValueList.SelectedItems.OfType<string>().ToList());
        }
    }

    /// <summary>
    /// Возврат на дерево (клик по дереву или клавиатурный фокус на нём) — снять выделение
    /// словаря: хвост строки пути гаснет (OnValueSelectionChanged). Выбор ветви при этом не
    /// трогаем.
    /// </summary>
    private void OnTreeFocused(object sender, RoutedEventArgs e)
    {
        // Во время ввода имени поля: если КЛАВИАТУРНЫЙ фокус пришёл на дерево, но не в поле
        // ввода (его перехватила строка дерева) — перенаправляем фокус в поле ввода. Так новая
        // ячейка становится готова к правке даже когда строка дерева «тянет» фокус на себя.
        if (DataContext is ReferenceNavViewModel { IsEditingName: true })
        {
            if (e is KeyboardFocusChangedEventArgs { NewFocus: not TextBox })
            {
                var box = FindAnyEditingTextBox(NavTree);
                if (box is not null)
                {
                    Dispatcher.BeginInvoke(new Action(() =>
                    {
                        box.Focus();
                        Keyboard.Focus(box);
                        box.SelectAll();
                    }), DispatcherPriority.Input);
                }
            }

            return; // словарь при вводе не трогаем
        }

        // Курсор вернулся на дерево — общие значки правки действуют снова на структуру.
        if (DataContext is ReferenceNavViewModel tree)
        {
            tree.SetActivePanel(ReferenceNavViewModel.NavPanel.Tree);
        }

        if (ValueList is { SelectedItems.Count: > 0 })
        {
            ValueList.UnselectAll();
        }
    }

    /// <summary>
    /// Курсор в словаре — общие значки «добавить/изменить/удалить» действуют на его значения
    /// (решение пользователя: один ряд значков на три панели).
    /// </summary>
    private void OnDictionaryFocused(object sender, RoutedEventArgs e)
    {
        if (DataContext is ReferenceNavViewModel vm)
        {
            vm.SetActivePanel(ReferenceNavViewModel.NavPanel.Dictionary);
        }
    }

    /// <summary>Курсор в синонимах — те же значки действуют на них.</summary>
    private void OnSynonymsFocused(object sender, RoutedEventArgs e)
    {
        if (DataContext is ReferenceNavViewModel vm)
        {
            vm.SetActivePanel(ReferenceNavViewModel.NavPanel.Synonyms);
        }
    }

    /// <summary>Найти видимое поле ввода строки, которая сейчас в режиме правки имени.</summary>
    private static TextBox? FindAnyEditingTextBox(DependencyObject root)
    {
        if (root is TextBox { IsVisible: true } tb
            && tb.DataContext is ObjectHistoryNode { IsEditing: true })
        {
            return tb;
        }

        var count = VisualTreeHelper.GetChildrenCount(root);
        for (var i = 0; i < count; i++)
        {
            var found = FindAnyEditingTextBox(VisualTreeHelper.GetChild(root, i));
            if (found is not null)
            {
                return found;
            }
        }

        return null;
    }

    private void OnNodeSelected(object sender, RoutedPropertyChangedEventArgs<object> e)
    {
        // Узел — общий с деревьями истории и вещественности: своего типа у навигации нет,
        // иначе пришлось бы держать вторую копию геометрии строки.
        if (DataContext is ReferenceNavViewModel vm && e.NewValue is ObjectHistoryNode node)
        {
            SelectNode(vm, node);
            if (ValueSearchBox is not null)
            {
                ValueSearchBox.Text = string.Empty; // новая ветвь — словарь показываем полностью
            }
        }
    }

    /// <summary>
    /// Выбрать ветвь. В общем дереве «Свойства» – через контейнер: ветвь другого раздела делает его активным (окно
    /// переходит на его модель – панели и значки его), корень «Свойства» ничей (07.10.2026).
    /// </summary>
    private static void SelectNode(ReferenceNavViewModel vm, ObjectHistoryNode node)
    {
        if (vm.Combined is { } combined)
        {
            combined.Select(node);
        }
        else
        {
            vm.Selected = node;
        }
    }

    /// <summary>Поиск по словарю: фильтрует список значений (по подстроке, без учёта регистра).
    /// Фильтр держим на представлении самого списка — модель дерева не трогаем.</summary>
    private void OnValueSearchChanged(object sender, TextChangedEventArgs e)
    {
        if (ValueList?.Items is null)
        {
            return;
        }

        var text = (ValueSearchBox.Text ?? string.Empty).Trim();
        ValueList.Items.Filter = text.Length == 0
            ? null
            : o => o is string s && s.IndexOf(text, StringComparison.CurrentCultureIgnoreCase) >= 0;
    }

    /// <summary>Крестик очистки строки поиска по словарю: стереть текст (снимет фильтр) и вернуть фокус.</summary>
    private void OnClearValueSearch(object sender, RoutedEventArgs e)
    {
        if (ValueSearchBox is null)
        {
            return;
        }

        ValueSearchBox.Clear();
        ValueSearchBox.Focus();
    }

    /// <summary>Двойной щелчок — то же, что «Перейти».</summary>
    private void OnNodeDoubleClick(object sender, MouseButtonEventArgs e)
    {
        // Двойной клик по «плюсику» (сворачивание/разворачивание ветви) — это НЕ переход.
        // Иначе быстрый двойной щелчок по нему открывал корень (выбор при этом не менялся).
        if (IsWithinExpander(e.OriginalSource as DependencyObject))
        {
            return;
        }

        if (DataContext is ReferenceNavViewModel vm && vm.Combined is not { TopSelected: true } && vm.OpenCommand.CanExecute(null))
        {
            vm.OpenCommand.Execute(null);
        }
    }

    /// <summary>Кнопка «Архив цен» под деревом справочника.</summary>
    private void OnPriceArchive(object sender, RoutedEventArgs e)
    {
        if (DataContext is ReferenceNavViewModel vm)
        {
            vm.OpenPriceArchive();
        }
    }

    /// <summary>Кнопка «Умолчания» под деревом «Свойства» (28.10.2026).</summary>
    private void OnDefaults(object sender, RoutedEventArgs e)
    {
        if (DataContext is ReferenceNavViewModel vm)
        {
            vm.OpenDefaults();
        }
    }

    /// <summary>Щелчок пришёлся на значок раскрытия ветви (а не на саму строку).</summary>
    private static bool IsWithinExpander(DependencyObject? source)
    {
        while (source is not null)
        {
            if (source is ToggleButton)
            {
                return true;
            }

            if (source is TreeViewItem)
            {
                return false; // дошли до строки — значка раскрытия по пути не было
            }

            source = VisualTreeHelper.GetParent(source);
        }

        return false;
    }

    /// <summary>
    /// «+» (решение пользователя, 10.10.2026): курсор в дереве – список видов поля (текстовое, числовое, ссылка на субъект; ссылка
    /// – только в разделе «Объекты»); у словаря и синонимов – добавление сразу.
    /// </summary>
    private void OnAddHereClick(object sender, RoutedEventArgs e)
    {
        if (DataContext is not ReferenceNavViewModel vm)
        {
            return;
        }

        if (!vm.IsTreePanel)
        {
            if (vm.AddHereCommand.CanExecute(null))
            {
                vm.AddHereCommand.Execute(null);
            }

            return;
        }

        var menu = new ContextMenu { PlacementTarget = AddHereButton, Placement = PlacementMode.Bottom };
        if (Application.Current?.TryFindResource("PlainContextMenu") is Style menuStyle)
        {
            menu.Style = menuStyle;
        }

        var itemStyle = Application.Current?.TryFindResource("PlainMenuItem") as Style;
        void Item(string text, System.Windows.Input.ICommand command, bool enabled)
        {
            var item = new MenuItem { Header = Lang.T(text), IsEnabled = enabled };
            if (itemStyle is not null)
            {
                item.Style = itemStyle;
            }

            item.Click += (_, _) => command.Execute(null);
            menu.Items.Add(item);
        }

        Item(TextFieldItem, vm.AddBranchCommand, vm.CanAddBranch);
        Item(NumericFieldItem, vm.AddNumericBranchCommand, vm.CanAddNumericBranch);
        Item(LinkFieldItem, vm.AddLinkBranchCommand, vm.CanAddLinkBranch);
        menu.IsOpen = true;
    }

    /// <summary>Пункты списка кнопки «+» у дерева.</summary>
    public const string TextFieldItem = "Текстовое поле";

    public const string NumericFieldItem = "Числовое поле";

    public const string LinkFieldItem = "Ссылка на субъекта";
}
