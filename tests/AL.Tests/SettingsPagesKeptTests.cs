using System.Windows.Controls;
using AL.Data;
using AL.ViewModels;
using AL.Views;
using Xunit;

namespace AL.Tests;

/// <summary>
/// ТЕСТ 203 (в ветке – 195; просьба пользователя, 09.10.2026): «Коэффициенты» и «Единицы измерения» строились при каждом заходе (530–1060 и
/// 140–340 мс). а) Перечитанный справочник с теми же данными таблицу не заменяет (сетка строк не перестраивает), изменённый –
/// заменяет; б) окно единиц одно, при заходе единицы перечитываются в нём же; в) оба окна запоминаются (PageCache).
/// </summary>
[Collection("Настройки программы")]
public sealed class SettingsPagesKeptTests : IDisposable
{
    private readonly TestBase _db = new();

    public void Dispose() => _db.Dispose();

    [Fact]
    public void а_Те_же_данные_таблицу_не_заменяют()
    {
        MainHost.SeedObject(_db);
        using var host = new MainHost(_db);
        UiThread.Run(() =>
        {
            var settings = (SettingsViewModel)host.Main.Nodes[2];
            var prices = settings.PriceObjects;
            prices.Load();
            var view = prices.View;
            prices.Load();
            Assert.Same(view, prices.View);   // ничего не изменилось – та же таблица

            _db.Repo.InsertReturningId("Справочник объектов", new Dictionary<string, object?> { ["Название"] = "Новое Т195" });
            prices.Load();
            Assert.NotSame(view, prices.View);
            Assert.Contains(prices.View!.Cast<System.Data.DataRowView>(), r => r["Название"].ToString() == "Новое Т195");
        });
    }

    /// <summary>
    /// «Остатки и обороты» (09.10.2026): при заходе список доступных свойств при том же наборе не перестраивается (прежде –
    /// очистка и наполнение по элементу при каждом заходе); новое поле – список заменяется.
    /// </summary>
    [Fact]
    public void в_Остатки_и_обороты_свойства_не_перестраиваются()
    {
        MainHost.SeedObject(_db);
        using var host = new MainHost(_db);
        UiThread.Run(() =>
        {
            var setup = host.Main.Reports.Setup;
            setup.OnOpened();
            var first = setup.Available[0];
            var count = setup.Available.Count;
            setup.OnOpened();
            Assert.Same(first, setup.Available[0]);
            Assert.Equal(count, setup.Available.Count);

            _db.Repo.AddTextColumn(new ReferenceTableOptions { TableName = "Справочник объектов", IdColumn = "ID", UniqueColumn = "Название" }, "Сорт Т195");
            setup.OnOpened();
            Assert.Contains(setup.Available, c => c.Name == "Сорт Т195");
        });
    }

    /// <summary>
    /// Списки окон выбора (09.10.2026, «Выбрать операцию»): перечитанный список с теми же строками таблицу не перезаполняет – сетка
    /// не перестраивает строки; новая строка – добавляется (разницей, без сброса – тест 206).
    /// </summary>
    [Fact]
    public void г_Список_с_теми_же_строками_не_перезаполняется()
    {
        MainHost.SeedObject(_db);
        using var host = new MainHost(_db);
        UiThread.Run(() =>
        {
            var ops = (OperationsViewModel)host.Main.Nodes[0];
            var list = (CurrentOperationsViewModel)ops.OperationsHost.Actions[0];
            list.Activate();
            var resets = 0;
            var added = 0;
            ((System.ComponentModel.IBindingList)list.View!).ListChanged += (_, e) =>
            {
                if (e.ListChangedType == System.ComponentModel.ListChangedType.Reset)
                {
                    resets++;
                }
                else if (e.ListChangedType == System.ComponentModel.ListChangedType.ItemAdded)
                {
                    added++;
                }
            };
            var count = list.View!.Count;
            list.Load();
            Assert.Equal(0, resets);
            Assert.Equal(count, list.View!.Count);

            var n = DateTime.Now.AddMinutes(-3);
            var m = new DateTime(n.Year, n.Month, n.Day, n.Hour, n.Minute, n.Second);
            var reference = _db.Repo.InsertReturningId("Справочник объектов", new Dictionary<string, object?> { ["Название"] = "Второй Т195" });
            _db.Repo.AddObjectsWithMerge(_db.Me, null, m, new[] { new ObjectAddData(reference, m, 1, null, null) },
                Array.Empty<PhaseValueData>(), Array.Empty<PhaseValueData>());
            list.Load();
            Assert.Equal(1, added);   // новая строка – добавлена разницей, без сброса (тест 206)
            Assert.Equal(0, resets);
        });
    }

    [Fact]
    public void б_Окно_единиц_одно_и_перечитывается()
    {
        using var host = new MainHost(_db);
        UiThread.Run(() =>
        {
            var main = host.Main;
            var settings = (SettingsViewModel)main.Nodes[2];
            var units = settings.UnitsPage;
            Assert.True(units.KeepsView);
            Assert.True(settings.PriceObjects.KeepsView);

            var panel = Assert.IsType<MeasureUnitsPanel>(units.Panel);
            Assert.Same(panel, units.Panel);
            var tabs = (TabControl)panel.FindName("MeasureTabs");
            tabs.SelectedItem = tabs.Items.OfType<TabItem>().Single(t => Equals(t.Tag, Measures.Qty));
            var grid = (DataGrid)panel.FindName("UnitsGrid");
            int Rows() => grid.Items.Count;
            var before = Rows();

            _db.Repo.AddMeasureUnit(Measures.Qty, string.Empty, "дюжина Т195", 12);
            main.Navigate(units);   // заход – перечитать в том же окне
            Assert.Same(panel, units.Panel);
            Assert.Equal(before + 1, Rows());
        });
    }
}
