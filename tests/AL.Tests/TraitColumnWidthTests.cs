using System.Data;
using System.Windows.Controls;
using System.Windows.Data;
using AL.Views;
using Xunit;

namespace AL.Tests;

/// <summary>
/// ТЕСТ 76 (замечено пользователем, 22.09.2026). В таблицах объектов столбец «Фт» («ТипОбъекта»,
/// хранится числом 0/1/2) получал от GridColumns.Apply пиксельную ширину ЧИСЛОВОГО поля – шире
/// «Сч» (bool, по содержимому), и эта ширина ещё и запоминалась в настройках. Значковый столбец
/// (шаблон ячейки) идёт по содержимому, каким бы типом ни хранилось значение: «Фт» по умолчанию
/// той же ширины, что «Сч».
/// </summary>
public sealed class TraitColumnWidthTests
{
    [Fact]
    public void Фт_по_содержимому_как_Сч()
    {
        UiThread.Run(() =>
        {
            var table = new DataTable();
            table.Columns.Add("ID", typeof(int));
            table.Columns.Add("ТипОбъекта", typeof(int));
            table.Columns.Add("Составной", typeof(bool));
            table.Columns.Add("Название", typeof(string));
            table.Columns.Add("Количество", typeof(decimal));

            var grid = new DataGrid { AutoGenerateColumns = false };
            var format = new DataGridTemplateColumn { Header = "Фт", SortMemberPath = "ТипОбъекта", MinWidth = 26 };
            var structure = new DataGridTemplateColumn { Header = "Сч", SortMemberPath = "Составной", MinWidth = 26 };
            var number = new DataGridTextColumn
            {
                Header = "К", SortMemberPath = "Количество", Binding = new Binding("[Количество]")
            };
            grid.Columns.Add(format);
            grid.Columns.Add(structure);
            grid.Columns.Add(new DataGridTextColumn
            {
                Header = "Название", SortMemberPath = "Название", Binding = new Binding("[Название]")
            });
            grid.Columns.Add(number);

            GridColumns.Apply(grid, table.DefaultView);

            Assert.Equal(DataGridLengthUnitType.Auto, format.Width.UnitType);
            Assert.Equal(DataGridLengthUnitType.Auto, structure.Width.UnitType);
            Assert.Equal(structure.MinWidth, format.MinWidth);

            // Настоящее числовое поле ширину числа сохраняет.
            Assert.Equal(DataGridLengthUnitType.Pixel, number.Width.UnitType);
        });
    }
}
