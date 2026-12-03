using System.Data;
using System.Windows.Controls;

namespace AL.Views;

/// <summary>
/// Согласование таблицы с текущей записью при переключении «Таблица ↔ Форма».
///
/// ЗАЧЕМ. Таблица и форма показывают одну и ту же текущую запись, но пока таблица скрыта,
/// её собственное выделение остаётся прежним. Возвращаясь, она — как двусторонняя
/// привязка — навязывает модели СВОЁ старое значение: пролистав в форме до записи 28,
/// пользователь возвращался в таблицу и видел снова 20-ю, а счётчик показывал прежнее
/// число. В «Добавить» вдобавок список прыгал в начало.
///
/// Поэтому при появлении таблицы текущая запись ставится ЗАНОВО из модели: выделяется,
/// делается действующей и прокручивается в видимую часть — в том числе если оказалась на
/// другой странице.
/// </summary>
public static class GridSelectionSync
{
    public static void Attach(DataGrid grid, System.Func<DataRowView?> currentRow)
    {
        grid.IsVisibleChanged += (_, e) =>
        {
            if (e.NewValue is not true)
            {
                return;
            }

            // Отложенно: таблица только что стала видимой, строки ещё не построены.
            grid.Dispatcher.BeginInvoke(new System.Action(() => Apply(grid, currentRow())),
                System.Windows.Threading.DispatcherPriority.Loaded);
        };
    }

    /// <summary>Показать запись как текущую: выделение, действующая ячейка, прокрутка.</summary>
    public static void Apply(DataGrid grid, DataRowView? row)
    {
        if (row is null || grid.Items.Count == 0)
        {
            return;
        }

        grid.SelectedItem = row;

        if (grid.Columns.Count > 0)
        {
            grid.CurrentCell = new DataGridCellInfo(row, grid.Columns[0]);
        }

        grid.ScrollIntoView(row);
    }

    internal static void SelectByNames(DataGrid grid, string column, IReadOnlySet<string> names)
    {
        var rows = grid.Items.OfType<DataRowView>()
            .Where(row => names.Contains(row[column]?.ToString()?.Trim() ?? string.Empty)).ToList();
        if (rows.Count == 0)
            return;

        grid.UnselectAll();
        Apply(grid, rows[0]);
        if (grid.SelectionMode == DataGridSelectionMode.Extended)
        {
            foreach (var row in rows.Skip(1))
                grid.SelectedItems.Add(row);
        }
        FocusSelected(grid);
    }

    internal static void FocusSelected(DataGrid grid)
    {
        grid.Dispatcher.BeginInvoke(new Action(() =>
        {
            if (grid.SelectedItem is not { } item) return;
            grid.ScrollIntoView(item);
            grid.UpdateLayout();
            grid.Focus();
            if (grid.ItemContainerGenerator.ContainerFromItem(item) is DataGridRow row) row.Focus();
        }), System.Windows.Threading.DispatcherPriority.Background);
    }

    internal static HashSet<string> RecordNames(
        IEnumerable<IReadOnlyList<AL.ViewModels.FieldEntry>> records, string column)
        => records.Select(fields => AL.Data.TextNorm.Normalize(fields.FirstOrDefault(f => f.Name == column)?.Value))
            .Where(name => name.Length > 0).ToHashSet(StringComparer.OrdinalIgnoreCase);
}
