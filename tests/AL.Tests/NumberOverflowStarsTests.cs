using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using Xunit;

namespace AL.Tests;

/// <summary>
/// ТЕСТ 130 (решение пользователя, 02.10.2026). Число не влезает в столбец таблицы – вместо него звёздочки
/// (как «#####» в электронных таблицах); столбец раздвинули – число вернулось. Текст не трогается, привязка,
/// пишущая в данные, – тоже (звёздочки не должны уйти в источник).
/// </summary>
public sealed class NumberOverflowStarsTests
{
    public sealed class Row
    {
        public string Number { get; set; } = "12 345 678,25";
        public string Name { get; set; } = "Очень длинное название";
    }

    private static TextBlock CellText(DataGrid grid, int column)
    {
        var cell = UiThread.Find<DataGridCell>(grid).First(c => c.Column == grid.Columns[column]);
        return (TextBlock)cell.Content;
    }

    [Fact]
    public void Узкий_столбец_звёздочки_широкий_число()
        => UiThread.Run(() =>
        {
            var items = new List<Row> { new() };
            var grid = new DataGrid { AutoGenerateColumns = false, ItemsSource = items, CanUserAddRows = false };
            grid.Columns.Add(new DataGridTextColumn { Binding = new Binding(nameof(Row.Number)) { Mode = BindingMode.OneWay }, Width = 30 });
            grid.Columns.Add(new DataGridTextColumn { Binding = new Binding(nameof(Row.Name)) { Mode = BindingMode.OneWay }, Width = 30 });
            grid.Columns.Add(new DataGridTextColumn { Binding = new Binding(nameof(Row.Number)) { Mode = BindingMode.TwoWay }, Width = 30 });
            var win = new Window { Content = grid, Width = 600, Height = 300, Left = -3000, ShowInTaskbar = false };
            win.Show();
            try
            {
                for (var i = 0; i < 4; i++) { UiThread.DoEvents(); win.UpdateLayout(); }

                var number = CellText(grid, 0);
                Assert.Matches("^\\*+$", number.Text);
                Assert.Equal("Очень длинное название", CellText(grid, 1).Text);   // текст – как есть
                Assert.Equal("12 345 678,25", CellText(grid, 2).Text);           // TwoWay не трогаем
                Assert.Equal("12 345 678,25", items[0].Number);

                grid.Columns[0].Width = 300;
                for (var i = 0; i < 4; i++) { UiThread.DoEvents(); win.UpdateLayout(); }
                Assert.Equal("12 345 678,25", CellText(grid, 0).Text);
            }
            finally
            {
                win.Close();
            }
        });
}
