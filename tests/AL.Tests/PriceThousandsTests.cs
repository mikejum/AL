using System.Data;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using AL.Data;
using AL.Services;
using AL.ViewModels;
using AL.Views;
using Xunit;

namespace AL.Tests;

/// <summary>
/// ТЕСТ 132 (замечание пользователя, 03.10.2026): «Цена» в таблицах «Свойств объектов» и «Архива
/// цен» показывается с разделителем тысяч («2 000 000,34»), как числа в прочих таблицах; таблицы
/// только для чтения, а в полях ввода формы и окна записи разделителя нет – текст разбирается при
/// записи. Цена в тесте – 12 345,67: влезает в числовой столбец ширины по умолчанию (не влезшее
/// число показывается звёздочками).
/// </summary>
[Collection("Настройки программы")]
public sealed class PriceThousandsTests : IDisposable
{
    private readonly TestBase _db = new();

    public void Dispose() => _db.Dispose();

    private sealed class Dialog : IDialogService
    {
        public void ShowMessage(string message, string title = "AL") { }
        public void ShowError(string message, string title = "Ошибка") { }
        public bool Confirm(string message, string title = "Подтверждение") => true;
        public string? Prompt(string message, string title = "AL", string initial = "") => null;
    }

    private sealed class Shell : IShellHost
    {
        public object? OverlayContent => null;
        public bool IsModalActive => false;
        public int ModalGeneration => 0;
        public bool IsMenuBlocked => false;
        public bool? ShowModal(object content, bool blocksMenu = true) => true;
        public void CloseModal(bool? result) { }
        public void CloseAllModals() { }
    }

    [Fact]
    public void Цена_в_таблице_с_разделителем_тысяч_правка_без_него()
        => UiThread.Run(() =>
        {
            var reference = _db.Repo.InsertReturningId("Справочник объектов",
                new Dictionary<string, object?> { ["Название"] = "Станок" });
            _db.Repo.SetNamePrice(reference, 12345.67m, new DateTime(2026, 1, 1));
            var vm = new ObjectsRefViewModel(Microsoft.Extensions.Options.Options.Create(_db.DbOptions),
                _db.Repo, new Dialog(), new Shell()).CreatePriceView(); // цена – в «Цене и коэффициентах» (06.10.2026)
            vm.Load();
            vm.IsFormMode = false;

            var view = new ReferenceTableView { DataContext = vm };
            var window = new Window { Content = view, Width = 1400, Height = 800, ShowActivated = false,
                WindowStartupLocation = WindowStartupLocation.Manual, Left = -10000, Top = -10000 };
            window.Show();
            UiThread.DoEvents();
            try
            {
                var grid = (DataGrid)view.FindName("Grid");
                var price = grid.Columns.Single(c => Equals(c.Header, PriceCatalog.Price));
                var row = vm.View!.Cast<DataRowView>().First(r => Equals(r["Название"], "Станок"));

                DataGridCell PriceCell() => UiThread.Find<DataGridCell>(grid)
                    .Single(c => c.Column == price && ReferenceEquals(c.DataContext, row));

                // Показ – с разделителем тысяч, культурой программы.
                var shown = string.Concat(UiThread.Find<TextBlock>(PriceCell()).Select(t => t.Text));
                var expected = 12345.67m.ToString("#,##0.00", CultureInfo.CurrentCulture);
                Assert.Contains(CultureInfo.CurrentCulture.NumberFormat.NumberGroupSeparator, expected);
                Assert.Equal(expected, shown);

                // Таблица только для чтения – цену правят форма и окно записи.
                Assert.True(grid.IsReadOnly);
            }
            finally
            {
                window.Close();
            }

            // Поля ввода (форма, окно записи) – без разделителя: их текст разбирается при записи.
            vm.IsFormMode = true;
            vm.SelectedRow = vm.View!.Cast<DataRowView>().First(r => Equals(r["Название"], "Станок"));
            var form = vm.CurrentFields.First(f => f.Name == PriceCatalog.Price).Value;
            var record = vm.BuildFields(vm.SelectedRow).First(f => f.Name == PriceCatalog.Price).Value;
            foreach (var text in new[] { form, record })
            {
                Assert.DoesNotContain(CultureInfo.CurrentCulture.NumberFormat.NumberGroupSeparator, text);
                Assert.Equal(12345.67m, decimal.Parse(text, CultureInfo.CurrentCulture));
            }
        });

    /// <summary>То же в «Архиве цен» (решение пользователя, 03.10.2026).</summary>
    [Fact]
    public void Архив_цен_цена_с_разделителем_тысяч()
        => UiThread.Run(() =>
        {
            _db.Repo.InsertReturningId("Справочник объектов", new Dictionary<string, object?> { ["Название"] = "Станок" });
            _db.Repo.ArchivePrice("Станок", 12345.67m, FactorValues.Empty, null);

            var archive = PriceArchiveViewModel.Create(_db.Repo, new Dialog(), new Shell(), 1);
            archive.Load();
            archive.IsFormMode = false;

            var view = new ReferenceTableView { DataContext = archive };
            var window = new Window { Content = view, Width = 1400, Height = 800, ShowActivated = false,
                WindowStartupLocation = WindowStartupLocation.Manual, Left = -10000, Top = -10000 };
            window.Show();
            UiThread.DoEvents();
            try
            {
                var grid = (DataGrid)view.FindName("Grid");
                Assert.True(grid.IsReadOnly);
                var price = grid.Columns.Single(c => Equals(c.Header, PriceCatalog.Price));
                var row = archive.View!.Cast<DataRowView>().First(r => Equals(r["Название"], "Станок"));
                var cell = UiThread.Find<DataGridCell>(grid)
                    .Single(c => c.Column == price && ReferenceEquals(c.DataContext, row));
                Assert.Equal(12345.67m.ToString("#,##0.00", CultureInfo.CurrentCulture),
                    string.Concat(UiThread.Find<TextBlock>(cell).Select(t => t.Text)));
            }
            finally
            {
                window.Close();
            }
        });
}
