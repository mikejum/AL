using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using AL.ViewModels;

namespace AL.Views;

/// <summary>
/// Дерево справочника для ВЫБОРА в настройке иерархии отчёта. Правило взаимодействия:
/// <list type="bullet">
///   <item>переход по дереву и выбор значений в словаре сами по себе НИЧЕГО не меняют в иерархии
///     («при простом гулянии по словарю ничего не должно происходить»);</item>
///   <item>лист дерева → поле в иерархию БЕЗ фильтра (перетащить или кнопкой-стрелкой);</item>
///   <item>выбранные значения словаря → поле с ФИЛЬТРОМ (перетащить или кнопкой-стрелкой).</item>
/// </list>
/// Само добавление/фильтрация выполняет модель окна отчёта (<see cref="BalanceReportSetupViewModel.ApplyPick"/>).
/// Редактирования структуры здесь нет.
/// </summary>
public partial class ReportTreeView : UserControl
{
    public ReportTreeView()
    {
        InitializeComponent();
        Loaded += (_, _) => RestoreWidths();
    }

    // ==================== Ширины дерева и «Словаря» (решение пользователя, 07.10.2026) ====================
    // Общий ключ на все вкладки второго окна отчёта: у каждой вкладки своя панель, а ширины одни.

    /// <summary>Ключ хранения ширин (дерево / «Словарь»).</summary>
    public const string WidthsKey = "ReportSetupTreeDictionary";

    private void RestoreWidths()
    {
        var s = AL.Services.UserSettings.Current;
        if (s.GetColumnWidth(WidthsKey, "tree") is double t and > 0
            && s.GetColumnWidth(WidthsKey, "dictionary") is double d and > 0)
        {
            // Звёздными долями – панели и дальше тянутся вместе с окном.
            TreeCol.Width = new GridLength(t, GridUnitType.Star);
            DictionaryCol.Width = new GridLength(d, GridUnitType.Star);
        }
    }

    /// <summary>Разделитель отпущен – запомнить ширины (и раздать их прочим вкладкам при следующем показе).</summary>
    private void OnSplitterDragCompleted(object sender, DragCompletedEventArgs e)
    {
        if (TreeCol.ActualWidth <= 0 || DictionaryCol.ActualWidth <= 0)
        {
            return;
        }

        var s = AL.Services.UserSettings.Current;
        s.SetColumnWidth(WidthsKey, "tree", TreeCol.ActualWidth);
        s.SetColumnWidth(WidthsKey, "dictionary", DictionaryCol.ActualWidth);
        s.Save();
    }

    /// <summary>Выбор ветви — в модель дерева (перезаполняет словарь). Ничего в иерархию не пишет:
    /// добавление идёт отдельным действием (перетаскивание/кнопка).</summary>
    private void OnNodeSelected(object sender, RoutedPropertyChangedEventArgs<object> e)
    {
        if (DataContext is ReferenceNavViewModel vm && e.NewValue is ObjectHistoryNode node)
        {
            // Вкладка «Свойства» – общее дерево разделов (07.10.2026): ветвь другого раздела делает его активным – окно
            // переходит на его модель (словарь его).
            if (vm.Combined is { } combined)
            {
                combined.Select(node);
                vm = combined.Active;
            }
            else
            {
                vm.Selected = node; // перезаполняет словарь (NodeValues); прежний выбор в нём сбрасывается
            }

            if (ValueSearchBox is not null)
            {
                ValueSearchBox.Text = string.Empty; // новая ветвь — словарь показываем полностью
            }

            ApplyPendingValueSelection(vm);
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

    /// <summary>Крестик очистки строки поиска по словарю: стереть текст (снимет фильтр
    /// через <see cref="OnValueSearchChanged"/>) и вернуть фокус в поле.</summary>
    private void OnClearValueSearch(object sender, RoutedEventArgs e)
    {
        if (ValueSearchBox is null)
        {
            return;
        }

        ValueSearchBox.Clear();
        ValueSearchBox.Focus();
    }

    /// <summary>Выделить в словаре значения, которые запросила синхронизация из «Отчётной иерархии»
    /// (текущий фильтр уровня). При обычном выборе ветви запроса нет — словарь остаётся без выбора.</summary>
    private void ApplyPendingValueSelection(ReferenceNavViewModel vm)
    {
        var pending = vm.PendingValueSelection;
        if (pending is null)
        {
            return; // обычный клик по дереву — словарь без выделения (см. LoadNodeValues)
        }

        vm.PendingValueSelection = null; // одноразово

        ValueList.SelectedItems.Clear();
        if (pending.Count > 0)
        {
            var set = new System.Collections.Generic.HashSet<string>(pending, System.StringComparer.CurrentCulture);
            foreach (var v in vm.NodeValues)
            {
                if (set.Contains(v))
                {
                    ValueList.SelectedItems.Add(v);
                }
            }
        }
    }

    /// <summary>Выбор значений в словаре — только запоминаем как «отложенный» критерий фильтра
    /// (в иерархию попадёт лишь по кнопке/перетаскиванию). Сам по себе выбор ничего не меняет.</summary>
    private void OnValueSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (DataContext is ReferenceNavViewModel vm)
        {
            vm.SetSelectedValues(ValueList.SelectedItems.OfType<string>().ToList());
        }
    }

    /// <summary>Двойной щелчок по ветви — добавить поле в иерархию (как кнопка-стрелка): с учётом
    /// выбранных в словаре значений (есть — с фильтром, нет — без).</summary>
    private void OnNodeDoubleClick(object sender, MouseButtonEventArgs e)
    {
        // По значку раскрытия ветви не добавляем.
        if (IsWithinExpander(e.OriginalSource as DependencyObject))
        {
            return;
        }

        FindReportViewModel()?.AddCharacteristicCommand.Execute(null);
    }

    // ==================== Перетаскивание в правое окно ====================

    private Point _dragStart;
    private bool _dragging;

    private void OnDragOrigin(object sender, MouseButtonEventArgs e)
    {
        _dragStart = e.GetPosition(null);

        // Клик в ДЕРЕВЕ сбрасывает выделение в словаре. Иначе при повторном щелчке по УЖЕ
        // выбранному листу событие смены выбора дерева не срабатывает, словарь остаётся
        // подсвеченным, и кнопка «добавить» видела бы старые значения как фильтр — тогда как
        // перетаскивание с дерева всегда «без фильтра». Так кнопка и перетаскивание совпадают,
        // и жест «встать на лист без выбора в словаре → снять фильтр» работает и кнопкой.
        if (ReferenceEquals(sender, Tree))
        {
            ValueList.UnselectAll();
        }
    }

    /// <summary>Перетаскивание С ДЕРЕВА — поле БЕЗ фильтра (лист/связанное поле).</summary>
    private void OnTreeMouseMove(object sender, MouseEventArgs e)
    {
        if (!Started(e) || DataContext is not ReferenceNavViewModel vm
            || vm.Selected is not { } node || node.NavKind == 0 || vm.IsPickBlocked(node))
        {
            return;
        }

        StartDrag(Tree, new ReportFieldPick(node.Name, Array.Empty<string>()));
    }

    /// <summary>Перетаскивание ЗНАЧЕНИЙ словаря — поле с ФИЛЬТРОМ по выбранным значениям.</summary>
    private void OnValueMouseMove(object sender, MouseEventArgs e)
    {
        if (!Started(e) || DataContext is not ReferenceNavViewModel vm
            || vm.Selected is not { } node || node.NavKind == 0 || vm.IsPickBlocked(node))
        {
            return;
        }

        var values = ValueList.SelectedItems.OfType<string>().ToList();
        if (values.Count == 0)
        {
            return; // нечего перетаскивать как фильтр
        }

        StartDrag(ValueList, new ReportFieldPick(node.Name, values));
    }

    private bool Started(MouseEventArgs e)
    {
        if (_dragging || e.LeftButton != MouseButtonState.Pressed)
        {
            return false;
        }

        var p = e.GetPosition(null);
        return Math.Abs(p.X - _dragStart.X) > SystemParameters.MinimumHorizontalDragDistance
            || Math.Abs(p.Y - _dragStart.Y) > SystemParameters.MinimumVerticalDragDistance;
    }

    private void StartDrag(DependencyObject source, ReportFieldPick pick)
    {
        _dragging = true;
        try
        {
            DragDrop.DoDragDrop(source, new DataObject(ReportFieldPick.Format, pick), DragDropEffects.Copy);
        }
        finally
        {
            _dragging = false;
        }
    }

    /// <summary>Найти модель окна настройки отчёта вверх по дереву (её команда добавляет в иерархию).</summary>
    private BalanceReportSetupViewModel? FindReportViewModel()
    {
        DependencyObject? node = this;
        while (node is not null)
        {
            if (node is FrameworkElement { DataContext: BalanceReportSetupViewModel vm })
            {
                return vm;
            }

            node = VisualTreeHelper.GetParent(node);
        }

        return null;
    }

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
                return false;
            }

            source = VisualTreeHelper.GetParent(source);
        }

        return false;
    }
}

/// <summary>
/// Что перетаскивается в отчётную иерархию: поле (<see cref="Name"/>) и, для перетаскивания из
/// словаря, выбранные значения-фильтр (<see cref="Values"/>; пусто — поле без фильтра).
/// </summary>
public sealed class ReportFieldPick
{
    public const string Format = "AL.ReportFieldPick";

    public ReportFieldPick(string name, System.Collections.Generic.IReadOnlyList<string> values)
    {
        Name = name;
        Values = values;
    }

    public string Name { get; }

    public System.Collections.Generic.IReadOnlyList<string> Values { get; }
}
