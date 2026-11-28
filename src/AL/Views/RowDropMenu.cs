using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using AL.Services;
using AL.ViewModels;

namespace AL.Views;

/// <summary>
/// ПРАВОЕ МЕНЮ СТРОК – ДУБЛЬ ПЕРЕТАСКИВАНИЯ НА ПУНКТЫ МЕНЮ (решение пользователя, 22.09.2026):
/// окна объектов и окна операций, режимы «Таблица» и «Форма», а с 25.09.2026 – и ДЕРЕВЬЯ
/// «Истории объекта» (дерево и сеть) и «Составных частей». Видны ТОЛЬКО доступные позиции:
/// правила те же, что зажигают зелёный ободок (MainWindow.DropTargetsFor), а выбор позиции – тот же
/// бросок (MainWindow.DropOnto). Своих правил меню не держит: окно отдаёт ему ровно тот перенос,
/// с которым начало бы перетаскивание.
/// </summary>
internal static class RowDropMenu
{
    /// <summary>
    /// Подключить меню к таблице, дереву или списку. <paramref name="data"/> – перенос для
    /// выделенного (null – меню не показывать); спрашивается при каждом открытии.
    /// </summary>
    public static void Attach(FrameworkElement control, Func<IDataObject?> data, Func<ContextMenu, bool>? fillCustom = null)
    {
        var menu = new ContextMenu();
        if (Application.Current?.TryFindResource("PlainContextMenu") is Style style)
        {
            menu.Style = style;
        }

        // ВЫДЕЛЕНИЕ НЕ ПРИТУШИВАЕТСЯ (решение пользователя): меню забирает фокус, и выделенные
        // строки из синих становились серыми, как у неактивной таблицы, – будто выбор сбился.
        // На время показа «серые» кисти таблицы подменяются синими (штатная ячейка берёт их
        // динамически), а текст со СВОИМ цветом белеет по признаку SelectionLook.HoldActive.
        // У деревьев выделение рисует свой стиль (HistoryTreeItem), и подмена им не мешает.
        menu.Opened += (_, _) =>
        {
            control.Resources[SystemColors.InactiveSelectionHighlightBrushKey] = SystemColors.HighlightBrush;
            control.Resources[SystemColors.InactiveSelectionHighlightTextBrushKey] = SystemColors.HighlightTextBrush;
            SelectionLook.SetHoldActive(control, true);
        };
        menu.Closed += (_, _) =>
        {
            control.Resources.Remove(SystemColors.InactiveSelectionHighlightBrushKey);
            control.Resources.Remove(SystemColors.InactiveSelectionHighlightTextBrushKey);
            SelectionLook.SetHoldActive(control, false);
        };

        control.ContextMenu = menu;
        control.ContextMenuOpening += (_, e) =>
        {
            menu.Items.Clear();
            if (fillCustom?.Invoke(menu) != true)
            {
                Fill(menu, data(), e);
            }
        };
    }

    /// <summary>
    /// Правый щелчок по строке вне выделения делает её выделенной – как в проводнике: меню
    /// относится к тому, по чему щёлкнули. По выделенной строке выделение не трогаем – меню
    /// берёт все выделенные.
    /// </summary>
    public static void SelectRowOnRightClick(DataGrid grid)
        => grid.PreviewMouseRightButtonDown += (_, e) =>
        {
            var row = ItemsControl.ContainerFromElement(grid, e.OriginalSource as DependencyObject) as DataGridRow;
            if (row?.Item is { } item && !grid.SelectedItems.Contains(item))
            {
                // Только SelectedItem: он и снимает прежнее выделение, а трогать SelectedItems при
                // одиночном выделении WPF не даёт (исключение).
                grid.SelectedItem = item;
            }
        };

    /// <summary>
    /// То же для ДЕРЕВА: правый щелчок выделяет узел под курсором (вложенные узлы – ближайший
    /// контейнер вверх по визуальному дереву; ContainerFromElement у вложенных отдаёт внешний).
    /// Стиль узла (HistoryTreeItem) связывает IsSelected с моделью – выделение доходит до окна.
    /// </summary>
    public static void SelectNodeOnRightClick(TreeView tree)
        => tree.PreviewMouseRightButtonDown += (_, e) =>
        {
            if (Ancestor<TreeViewItem>(e.OriginalSource as DependencyObject) is { } item && !item.IsSelected)
            {
                item.IsSelected = true;
            }
        };

    /// <summary>То же для СПИСКА (сеть «Истории объекта»).</summary>
    public static void SelectItemOnRightClick(ListBox list)
        => list.PreviewMouseRightButtonDown += (_, e) =>
        {
            if (Ancestor<ListBoxItem>(e.OriginalSource as DependencyObject) is { } item
                && !ReferenceEquals(list.SelectedItem, item.DataContext))
            {
                list.SelectedItem = item.DataContext;
            }
        };

    /// <summary>Ближайший предок нужного типа по визуальному (а у не-Visual – логическому) дереву.</summary>
    private static T? Ancestor<T>(DependencyObject? source) where T : DependencyObject
    {
        while (source is not null and not T)
        {
            source = source is Visual or System.Windows.Media.Media3D.Visual3D
                ? VisualTreeHelper.GetParent(source)
                : LogicalTreeHelper.GetParent(source);
        }

        return source as T;
    }

    private static void Fill(ContextMenu menu, IDataObject? data, ContextMenuEventArgs e)
    {
        menu.Items.Clear();

        if (data is null || Application.Current?.MainWindow is not MainWindow main)
        {
            e.Handled = true; // меню нет вовсе
            return;
        }

        var targets = main.DropTargetsFor(data);
        if (targets.Count == 0)
        {
            e.Handled = true; // доступных позиций нет – и меню не показываем
            return;
        }

        var itemStyle = Application.Current.TryFindResource("PlainMenuItem") as Style;
        var separatorStyle = Application.Current.TryFindResource("PlainMenuSeparator") as Style;

        // Разделы меню (действия, отчёты…) – через черту, в порядке левого меню. Внутри раздела – черта и между окнами выбора
        // (решение пользователя, 08.10.2026; с 09.10.2026 «Добавить (Пл.+)» – в «1. Выбрать объект», вместе с действиями).
        NavItemViewModel? section = null;
        NavItemViewModel? host = null;
        bool? report = null;
        foreach (var (sec, target) in targets)
        {
            // Пункты отчётов внутри окна выбора – отдельно от действий (решение пользователя, 09.10.2026).
            var isReport = target.Host?.Entries.FirstOrDefault(en => ReferenceEquals(en.Target, target))?.Report ?? false;
            if (section is not null && (!ReferenceEquals(section, sec) || !ReferenceEquals(host, target.Host) || report != isReport))
            {
                menu.Items.Add(new Separator { Style = separatorStyle });
            }

            section = sec;
            host = target.Host;
            report = isReport;
            // ОКНО С ДВУМЯ ДЕЙСТВИЯМИ («Передать»/«Получить», «Дать в долг»/«Взять в долг») – ДВА ПУНКТА, как в списке кнопки
            // (решение пользователя, 10.10.2026); пункт ставит на кнопке своё действие.
            var chooser = target.Host;
            var entries = chooser?.EntriesOf(target) ?? Array.Empty<ActionEntry>();
            if (entries.Count > 1)
            {
                foreach (var entry in entries)
                {
                    var one = entry;
                    var split = new MenuItem { Header = one.ListText, Style = itemStyle };
                    split.Click += (_, _) => main.Dispatcher.BeginInvoke(new Action(() =>
                    {
                        chooser!.PrepareEntry(one);
                        main.DropOnto(target, data);
                    }), DispatcherPriority.Background);
                    menu.Items.Add(split);
                }

                continue;
            }

            var item = new MenuItem { Header = Lang.T(target.DropMenuTitle), Style = itemStyle };
            item.Click += (_, _) =>
                // Отложенно: меню сперва закрывается, а бросок уводит на другую страницу.
                main.Dispatcher.BeginInvoke(new Action(() => main.DropOnto(target, data)),
                    DispatcherPriority.Background);
            menu.Items.Add(item);
        }
    }
}
