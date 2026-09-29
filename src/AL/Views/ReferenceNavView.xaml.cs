using System;
using System.Collections.Generic;
using System.Linq;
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
public partial class ReferenceNavView : UserControl
{
    public ReferenceNavView()
    {
        InitializeComponent();

        // ПОЛЕ «ОСНОВНАЯ ВАЛЮТА» НЕ ТЕРЯЕТ ТЕКСТ ПРИ ПРОГУЛКЕ ПО ДЕРЕВУ (найдено пользователем,
        // 22.09.2026; тест 78). Уход с ветки «Валюта» опустошает список выбора, а редактируемый
        // ComboBox, потеряв выбранный элемент, стирает и текст – по возврату поле пусто, и пустота
        // ушла бы в параметр по потере фокуса. Выбранным элемент становится, когда список стои́т
        // раньше текста (представление создано с уже выбранной веткой – возврат на страницу).
        // Поэтому при всякой смене списка и при появлении поля текст перечитывается из параметра.
        MainCurrencyBox.IsVisibleChanged += (_, e) =>
        {
            if (e.NewValue is true)
            {
                RestoreMainCurrencyText();
            }
        };
        System.ComponentModel.DependencyPropertyDescriptor
            .FromProperty(ItemsControl.ItemsSourceProperty, typeof(ComboBox))
            .AddValueChanged(MainCurrencyBox, (_, _) => RestoreMainCurrencyText());

        // Ввод имени прямо в строке дерева: события поля ввода всплывают к дереву, здесь их и ловим.
        NavTree.AddHandler(TextBox.LostFocusEvent, new RoutedEventHandler(OnInlineLostFocus), true);
        NavTree.AddHandler(UIElement.KeyDownEvent, new KeyEventHandler(OnInlineKeyDown), true);

        // Представление ПЕРЕИСПОЛЬЗУЕТСЯ для деревьев объектов/субъектов/операций (один
        // экземпляр, разные DataContext). OnLoaded срабатывает один раз — подписка EditRequested
        // тогда доставалась лишь первому дереву, и авто-фокус ячейки работал только в нём.
        // Переподписываемся при каждой смене DataContext, чтобы фокус работал во всех справочниках.
        DataContextChanged += OnNavDataContextChanged;

        // На вкладках фаз (приход/расход) представление пересоздаётся при переключении вкладок:
        // при выгрузке отписываемся от модели, иначе на ней копились бы подписки старых
        // (уже мёртвых) представлений — лишние вызовы EditRequested и утечка.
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

            if (vm.OpenCommand.CanExecute(null))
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
        Flatten(vm.Roots, visible);
        if (visible.Count == 0)
        {
            return;
        }

        var index = vm.Selected is null ? -1 : visible.IndexOf(vm.Selected);
        var next = index < 0
            ? 0
            : e.Key == Key.Down
                ? Math.Min(index + 1, visible.Count - 1)
                : Math.Max(index - 1, 0);

        var target = visible[next];

        // Выбор ветви: тот же путь, что при щелчке (IsSelectedNode ведёт выделение в дереве,
        // Selected — подсветку и «хлебные крошки»).
        target.IsSelectedNode = true;
        vm.Selected = target;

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
            vm.Selected = node;
            if (ValueSearchBox is not null)
            {
                ValueSearchBox.Text = string.Empty; // новая ветвь — словарь показываем полностью
            }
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

        if (DataContext is ReferenceNavViewModel vm && vm.OpenCommand.CanExecute(null))
        {
            vm.OpenCommand.Execute(null);
        }
    }

    /// <summary>
    /// ЗАКРЫЛСЯ СПИСОК ОСНОВНОЙ ВАЛЮТЫ — отдаём выбранное модели немедленно, не дожидаясь
    /// ухода фокуса.
    ///
    /// Связывание поля намеренно берёт текст по LostFocus: поле редактируемое, и при обычной
    /// правке модель не должна дёргаться на каждую букву. Но выбор из выпадающего списка —
    /// это уже законченное действие, а следом за ним Система задаёт вопрос о пересчёте цен;
    /// спрашивать о нём при переходе в другое окно поздно и странно.
    ///
    /// ИМЕННО ЗАКРЫТИЕ СПИСКА, А НЕ СМЕНА ВЫБОРА: у редактируемого поля выбор меняется и при
    /// наборе (автоподстановка ищет совпадение с каждой буквой), и вопрос о пересчёте цен
    /// выскакивал бы посреди ввода.
    ///
    /// ОТЛОЖЕННО: к моменту события список ещё разбирается, а Text проставляется самим
    /// ComboBox по выбору — снимать его надо ПОСЛЕ, а не в середине.
    /// </summary>
    /// <summary>
    /// Перечитать текст поля «Основная валюта» из параметра – ОТЛОЖЕННО: список ComboBox ещё
    /// разбирается, и снятие выбора (со стиранием текста) случится после смены списка, а не в ней.
    /// </summary>
    private void RestoreMainCurrencyText()
        => Dispatcher.BeginInvoke(
            new Action(() => MainCurrencyBox.GetBindingExpression(ComboBox.TextProperty)?.UpdateTarget()),
            DispatcherPriority.Background);

    private void OnMainCurrencyDropDownClosed(object? sender, EventArgs e)
    {
        if (sender is not ComboBox box)
        {
            return;
        }

        Dispatcher.BeginInvoke(
            new Action(() => box.GetBindingExpression(ComboBox.TextProperty)?.UpdateSource()),
            System.Windows.Threading.DispatcherPriority.Background);
    }

    /// <summary>
    /// Двойной щелчок или Enter по ОСНОВНОЙ ВАЛЮТЕ в словаре — курсор в поле «Основная
    /// валюта» внизу панели: там она теперь и задаётся (прежде отсюда уходили в «Параметры
    /// системы»). По прочим значениям словаря не делаем ничего: словарь смотровой.
    /// </summary>
    private void OnValueActivated(object sender, RoutedEventArgs e)
    {
        if (DataContext is not ReferenceNavViewModel { IsCurrencyDictionary: true })
        {
            return;
        }

        var main = AL.Data.TextNorm.Normalize(UserSettings.Current.MainCurrency);
        if (main.Length == 0)
        {
            return;
        }

        var value = AL.Data.TextNorm.Normalize(ValueList.SelectedItem?.ToString());
        if (!string.Equals(value, main, StringComparison.CurrentCultureIgnoreCase))
        {
            return;
        }

        MainCurrencyBox.Focus();
    }

    /// <summary>Enter в словаре — то же, что двойной щелчок.</summary>
    private void OnValueKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            OnValueActivated(sender, e);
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
}
