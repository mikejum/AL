using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using AL.Data;
using AL.Services;
using AL.ViewModels;
using AL.Views;
using Xunit;

namespace AL.Tests;

[Collection("Настройки программы")]
public sealed class ActionPriceUnitUiTests : IDisposable
{
    private readonly TestBase _db = new();
    private readonly string _main = UserSettings.Current.MainCurrency;
    public void Dispose() { UserSettings.Current.MainCurrency = _main; _db.Dispose(); }

    private static IEnumerable<T> Children<T>(DependencyObject root) where T : DependencyObject
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is T match) yield return match;
            foreach (var nested in Children<T>(child)) yield return nested;
        }
    }

    [Theory]
    [InlineData(false, false, false)]
    [InlineData(true, false, false)]
    [InlineData(false, false, true)]
    [InlineData(true, false, true)]
    [InlineData(false, true, false)]
    [InlineData(true, true, false)]
    public void Selected_price_unit_survives_edit_and_save(bool table, bool money, bool foreignPrice)
        => UiThread.Run(() =>
        {
            UserSettings.Current.MainCurrency = "Рубли";
            _db.Repo.AddCurrencyToDictionary("Евро");
            var euro = _db.Repo.InsertReturningId(PriceCatalog.OwnerTable,
                new Dictionary<string, object?> { ["Название"] = "Евро", ["Валюта"] = "Евро" });
            _db.Repo.SetNamePrice(euro, 90m, DateTime.Now.AddDays(-1));
            var dialog = new MainHost.DialogStub();
            var shell = new MainHost.ShellStub();
            var catalog = new ObjectsRefViewModel(Microsoft.Extensions.Options.Options.Create(_db.DbOptions), _db.Repo, dialog, shell);
            catalog.Load();
            var vm = new AddOperationViewModel(catalog, _db.Repo,
                new MainHost.StateStub { CurrentSubjectId = _db.Me }, dialog, shell) { UnitInput = true };
            var fields = vm.BuildOperationFieldsFor(null);
            fields.Single(f => f.Name == "Название").Value = "Проверка цены";
            var unit = fields.Single(f => f.Name == AddOperationViewModel.FUnit);
            unit.SelectedUnit = unit.UnitItems!.First(u => u.Unit is { IsBase: true }
                && (money ? u.Currency == "Евро" : u.Measure == Measures.Qty));
            fields.Single(f => f.Name == "Число").Value = "2";
            var price = fields.Single(f => f.Name is "Цена" or "Курс");
            var operations = vm.BuildOperationLevelFields();
            var saved = false;
            var panel = new TabbedAddPanel(shell, dialog, "Добавить",
                new List<ObjectTab> { new(fields, null, "Запись № 1") }, () => vm.BuildOperationFieldsFor(null), "Название", operations,
                (records, opFields) => saved = vm.CommitObjects(records, opFields), tableView: table);
            var window = new Window { Content = panel, Width = 1400, Height = 850, ShowInTaskbar = false,
                Left = -10000, Top = -10000, WindowStartupLocation = WindowStartupLocation.Manual };
            window.Show();
            try
            {
                window.Activate();
                UiThread.DoEvents(); window.UpdateLayout();
                var grid = (DataGrid)panel.FindName(table ? "RecordTable" : "RecordGrid");
                var item = table ? grid.Items[0] : price;
                var column = grid.Columns[table ? fields.IndexOf(price) : 1];
                Assert.True(grid.IsVisible);
                Assert.True(grid.CommitEdit(DataGridEditingUnit.Row, true));
                grid.Focus();
                grid.CurrentCell = new DataGridCellInfo(item, column);
                grid.ScrollIntoView(item, column);
                UiThread.DoEvents(); window.UpdateLayout();
                var combo = Assert.Single(Children<ComboBox>(grid), c => c.IsVisible && ReferenceEquals(c.DataContext, price));
                var selected = price.TimeUnits!.First(u => foreignPrice ? u.Currency == "Евро" && u.IsBase
                    : u.Currency == "Рубли" && u.Name == "копейки");
                combo.SelectedItem = selected;
                UiThread.DoEvents();
                Assert.Equal(selected, price.TimeUnit);
                Assert.True(grid.BeginEdit(), "Ячейка цены должна открыться на редактирование");
                UiThread.DoEvents(); window.UpdateLayout();
                var editor = Assert.Single(Children<TextBox>(grid), c => c.IsVisible && ReferenceEquals(c.DataContext, price));
                Assert.True(editor.IsKeyboardFocusWithin, "Ввод цены должен идти через активный редактор");
                Assert.Equal(selected, price.TimeUnit);
                var editingCombo = Assert.Single(Children<ComboBox>(grid), c => c.IsVisible && ReferenceEquals(c.DataContext, price));
                Assert.Equal(selected, editingCombo.SelectedItem);
                // Вводим через привязку редактора: прямая запись в модель во время правки
                // оставляла старый текст TextBox, который мог записаться обратно при CommitEdit.
                editor.Text = "500";
                editor.GetBindingExpression(TextBox.TextProperty)!.UpdateSource();
                Assert.True(grid.CommitEdit(DataGridEditingUnit.Row, true));
                UiThread.DoEvents();
                Assert.Equal("500", price.Value);
                Assert.Equal(selected, price.TimeUnit);
                ((Button)panel.FindName("OkButton")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Assert.True(saved, string.Join(" | ", dialog.Messages.Concat(fields.Concat(operations)
                    .Select(f => $"{f.Name}={f.Value}; invalid={f.Invalid}; unit={f.SelectedUnit}; priceUnit={f.TimeUnit}"))));
                Assert.Equal(selected, price.TimeUnit);
                Assert.Equal(foreignPrice ? 45000m : 5m, _db.Repo.GetCatalogPrices()["Проверка цены"]);
            }
            finally { window.Close(); }
        });
}
