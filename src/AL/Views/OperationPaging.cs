using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace AL.Views;

/// <summary>
/// «ДЕТАЛИЗАЦИЯ» – СТРЕЛКИ ← → ЛИСТАЮТ ОПЕРАЦИИ СПИСКА (решения пользователя, 20.10.2026), как кнопки «Детализация предыдущей/следующей
/// операции»:
/// а) И БЕЗ ФОКУСА В ОКНЕ – нажатие ловит главное окно (подписка на время, пока окно детализации на экране);
/// б) ФОКУС БЫЛ В ТАБЛИЦЕ ОКНА – после пролистывания он возвращается в ту же таблицу, на ту же строку и столбец (таблица перестраивается
///    с новой операцией, и прежде фокус пропадал).
/// Без модификаторов; в поле ввода и в раскрытом списке стрелки остаются за ними.
/// </summary>
public static class OperationPaging
{
    /// <summary>Сведения о листании: команды и доступность (null – окно сейчас не листает).</summary>
    public readonly record struct State(ICommand? Prev, bool CanPrev, ICommand? Next, bool CanNext);

    /// <summary>Подключить листание к окну детализации: подписка на главное окно, пока <paramref name="view"/> загружено.</summary>
    public static void Attach(FrameworkElement view, Func<State?> state)
    {
        Window? window = null;
        KeyEventHandler handler = (_, e) =>
        {
            if (view.IsVisible && state() is { } s)
            {
                Handle(e, view, s);
            }
        };

        view.Loaded += (_, _) =>
        {
            if (window is not null)
            {
                window.PreviewKeyDown -= handler;
            }

            window = Window.GetWindow(view);
            if (window is not null)
            {
                window.PreviewKeyDown += handler;
            }
        };

        view.Unloaded += (_, _) =>
        {
            if (window is not null)
            {
                window.PreviewKeyDown -= handler;
                window = null;
            }
        };
    }

    public static void Handle(KeyEventArgs e, FrameworkElement view, State s)
    {
        if (e.Handled || Keyboard.Modifiers != ModifierKeys.None || e.Key is not (Key.Left or Key.Right))
        {
            return;
        }

        if (Keyboard.FocusedElement is TextBoxBase or PasswordBox || Keyboard.FocusedElement is ComboBox { IsDropDownOpen: true }
            || (Keyboard.FocusedElement as DependencyObject) is { } f && Ancestor<ComboBox>(f) is { IsDropDownOpen: true })
        {
            return;
        }

        // ФОКУС ВНЕ ОКНА ДЕТАЛИЗАЦИИ В ДЕРЕВЕ (левое меню: с 20.10.2026 оно при «Детализации» не заблокировано) – стрелки остаются за ним.
        if (Keyboard.FocusedElement is Visual outside && !view.IsAncestorOf(outside) && Ancestor<TreeView>(outside) is not null)
        {
            return;
        }

        var (command, can) = e.Key == Key.Left ? (s.Prev, s.CanPrev) : (s.Next, s.CanNext);
        e.Handled = true;
        if (!can || command?.CanExecute(null) != true)
        {
            return;
        }

        // Где стоял фокус: таблица окна (по порядку среди видимых), строка, столбец.
        var focused = Keyboard.FocusedElement as DependencyObject;
        var grid = focused is null ? null : Ancestor<DataGrid>(focused);
        (int Grid, int Row, int Column)? spot = null;
        if (grid is not null && view.IsAncestorOf(grid))
        {
            var index = Grids(view).IndexOf(grid);
            if (index >= 0)
            {
                spot = (index, Math.Max(grid.SelectedIndex, grid.Items.IndexOf(grid.CurrentItem)), grid.CurrentColumn?.DisplayIndex ?? 0);
            }
        }

        command.Execute(null);

        if (spot is { } at)
        {
            // До отрисовки (DataBind выше Render): иначе курсор успевал показаться на первой строке и прыгал обратно (замечание пользователя).
            view.Dispatcher.BeginInvoke(DispatcherPriority.DataBind, () => Restore(view, at));
        }
    }

    private static void Restore(FrameworkElement view, (int Grid, int Row, int Column) at)
    {
        view.UpdateLayout();
        var grids = Grids(view);
        if (at.Grid >= grids.Count)
        {
            return;
        }

        var grid = grids[at.Grid];
        if (grid.Items.Count == 0)
        {
            grid.Focus();
            return;
        }

        var row = Math.Min(Math.Max(at.Row, 0), grid.Items.Count - 1);
        var item = grid.Items[row];
        grid.SelectedIndex = row;
        grid.ScrollIntoView(item);
        grid.UpdateLayout();
        var column = grid.Columns.Where(c => c.Visibility == Visibility.Visible).OrderBy(c => c.DisplayIndex)
            .FirstOrDefault(c => c.DisplayIndex >= at.Column) ?? grid.Columns.FirstOrDefault(c => c.Visibility == Visibility.Visible);
        if (column is not null)
        {
            grid.CurrentCell = new DataGridCellInfo(item, column);
        }

        if (grid.ItemContainerGenerator.ContainerFromIndex(row) is DataGridRow container
            && column?.GetCellContent(container)?.Parent is DataGridCell cell)
        {
            cell.Focus();
        }
        else
        {
            grid.Focus();
        }
    }

    /// <summary>Видимые таблицы окна в порядке дерева.</summary>
    private static List<DataGrid> Grids(DependencyObject root)
    {
        var list = new List<DataGrid>();
        void Walk(DependencyObject d)
        {
            for (var i = 0; i < VisualTreeHelper.GetChildrenCount(d); i++)
            {
                var child = VisualTreeHelper.GetChild(d, i);
                if (child is DataGrid g)
                {
                    if (g.IsVisible)
                    {
                        list.Add(g);
                    }

                    continue;
                }

                Walk(child);
            }
        }

        Walk(root);
        return list;
    }

    private static T? Ancestor<T>(DependencyObject d) where T : DependencyObject
    {
        for (var x = d; x is not null; x = x is Visual or System.Windows.Media.Media3D.Visual3D ? VisualTreeHelper.GetParent(x) : LogicalTreeHelper.GetParent(x))
        {
            if (x is T t)
            {
                return t;
            }
        }

        return null;
    }
}
