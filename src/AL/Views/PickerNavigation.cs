using System;
using System.Linq;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Threading;
using AL.ViewModels;

namespace AL.Views;

/// <summary>
/// ЕДИНЫЙ механизм навигации «таблица/форма» для окон выбора: справочник «Добавить»
/// (<see cref="ReferenceTableView"/>) и списки объектов всех операций
/// (<see cref="CurrentObjectsView"/>). Держит поведение в одном месте, чтобы не
/// повторять его в каждом окне:
///
///  — при показе ТАБЛИЦЫ фокус встаёт в ЯЧЕЙКУ текущей строки. Без этого выделение
///    оставалось «неактивным» (серым) и стрелки не ходили, пока не встанешь мышью;
///  — при показе ФОРМЫ фокус встаёт в ячейку поля: ↑/↓ ходят по полям записи (это делает
///    сама таблица), ←/→ листают записи;
///  — ←/→ листают записи заданными командами навигации.
///
/// Фокус на СТРОКЕ мало: активное (синее) выделение и ходьба стрелками включаются только
/// когда сфокусирована сама ячейка (DataGridCell) и она же назначена текущей.
/// </summary>
public static class PickerNavigation
{
    /// <summary>
    /// Отложенно навести фокус на ячейку текущей строки грида — для активной подсветки и
    /// стрелок. <paramref name="selectFirstIfNone"/>: если выбранной строки нет, встать на
    /// первую (для формы) либо оставить как есть (для таблицы при старте).
    /// <paramref name="preferEditable"/>: в РЕДАКТИРУЕМОЙ форме встать не на первое поле, а
    /// на первое РЕДАКТИРУЕМОЕ (значение) — тогда после навигации сразу видно, что правится.
    /// </summary>
    public static void FocusCurrentCell(DataGrid grid, bool selectFirstIfNone, bool preferEditable = false)
    {
        grid.Dispatcher.BeginInvoke(new Action(() =>
        {
            if (!grid.IsVisible || grid.Items.Count == 0)
            {
                return;
            }

            int idx;
            if (preferEditable && FirstEditableIndex(grid) is { } editable)
            {
                idx = editable;
            }
            else
            {
                idx = grid.SelectedIndex;
                if (idx < 0)
                {
                    if (!selectFirstIfNone)
                    {
                        return;
                    }

                    idx = 0;
                }
            }

            FocusCell(grid, idx, 0);
        }), DispatcherPriority.Background);
    }

    /// <summary>Индекс первой РЕДАКТИРУЕМОЙ строки-поля (FieldEntry без «только чтение») или null.</summary>
    private static int? FirstEditableIndex(DataGrid grid)
    {
        for (var i = 0; i < grid.Items.Count; i++)
        {
            if (grid.Items[i] is FieldEntry { IsReadOnly: false })
            {
                return i;
            }
        }

        return null;
    }

    /// <summary>
    /// ←/→ листают записи заданными командами (в форме показана одна запись). Возвращает
    /// true, если клавиша обработана (тогда вызывающему остаётся вернуть фокус в ячейку).
    /// </summary>
    public static bool TryRecordArrows(KeyEventArgs e, ICommand? prev, ICommand? next)
    {
        var cmd = e.Key switch
        {
            Key.Left => prev,
            Key.Right => next,
            _ => (ICommand?)null
        };

        if (cmd is null)
        {
            return false;
        }

        e.Handled = true;
        if (cmd.CanExecute(null))
        {
            cmd.Execute(null);
        }

        return true;
    }

    /// <summary>
    /// Поставить клавиатурный фокус в конкретную ячейку. Множественное выделение (в
    /// «Собрать» и подобных) НЕ сбрасываем — только назначаем текущую ячейку и фокус, чтобы
    /// вся выборка стала активной (синей).
    /// </summary>
    public static void FocusCell(DataGrid grid, int itemIndex, int columnIndex)
    {
        if (itemIndex < 0 || itemIndex >= grid.Items.Count || columnIndex >= grid.Columns.Count)
        {
            return;
        }

        var item = grid.Items[itemIndex];

        // Одиночное (или пустое) выделение — назначаем; множественное не трогаем.
        if (grid.SelectedItems.Count <= 1)
        {
            grid.SelectedItem = item;
        }

        grid.CurrentCell = new DataGridCellInfo(item, grid.Columns[columnIndex]);
        grid.ScrollIntoView(item);
        grid.UpdateLayout();

        if (grid.ItemContainerGenerator.ContainerFromIndex(itemIndex) is not DataGridRow row)
        {
            grid.Focus();
            return;
        }

        var presenter = VisualTreeSearch.FindChild<DataGridCellsPresenter>(row);
        if (presenter?.ItemContainerGenerator.ContainerFromIndex(columnIndex) is DataGridCell cell)
        {
            cell.Focus();
        }
        else
        {
            row.Focus();
        }
    }
}
