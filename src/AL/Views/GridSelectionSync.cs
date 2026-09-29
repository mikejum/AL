using System.Data;
using System.Windows;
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
}
