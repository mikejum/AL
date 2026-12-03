using System.Windows;
using System.Windows.Controls;
using AL.Data;
using AL.Services;
using AL.Views;
using Xunit;

namespace AL.Tests;

[Collection("Настройки программы")]
public sealed class CurrencyTabMenuTests : IDisposable
{
    private readonly TestBase _db = new();
    private readonly string _main = UserSettings.Current.MainCurrency;
    public CurrencyTabMenuTests() => UserSettings.Current.MainCurrency = "Рубли";
    public void Dispose() { UserSettings.Current.MainCurrency = _main; _db.Dispose(); }

    private int Name(string currency)
    {
        _db.Repo.AddCurrencyToDictionary(currency);
        var id = _db.Repo.InsertReturningId(PriceCatalog.OwnerTable, new Dictionary<string, object?> { ["Название"] = "Деньги " + currency });
        _db.Repo.SetObjectCurrency("Деньги " + currency, currency);
        return id;
    }

    private void AddObject(int reference, bool departed = false)
    {
        var moment = new DateTime(2026, 1, 1, 10, 0, 0);
        _db.Repo.AddObjectsWithMerge(_db.Me, null, moment,
            new[] { new ObjectAddData(reference, moment, null, null, null, Values: Amounts.Single(Measures.Sum, 100m)) },
            Array.Empty<PhaseValueData>(), Array.Empty<PhaseValueData>());
        if (departed)
            _db.Repo.UpdateRow("Объекты", _db.LiveObjectIds().Single(), new Dictionary<string, object?> { ["Дата выбытия"] = moment.AddDays(1) });
    }

    private void InWindow(Action<MeasureUnitsPanel, TabControl, MainHost.DialogStub> check)
    {
        var dialog = new MainHost.DialogStub();
        var panel = new MeasureUnitsPanel(_db.Repo, new MainHost.ShellStub(), dialog, startMeasure: Measures.Sum);
        var window = new Window { Content = panel, Width = 1000, Height = 750, Left = -10000, Top = -10000, ShowActivated = false, ShowInTaskbar = false };
        window.Show(); UiThread.DoEvents();
        var tabs = (TabControl)panel.FindName("CurrencyTabs");
        try { check(panel, tabs, dialog); }
        finally
        {
            foreach (var tab in tabs.Items.OfType<TabItem>()) if (tab.ContextMenu is { } menu) menu.IsOpen = false;
            window.Close();
        }
    }

    private static (ContextMenu Menu, MenuItem Delete) Open(TabControl tabs, string currency)
    {
        var tab = tabs.Items.OfType<TabItem>().Single(t => Equals(t.Tag, currency));
        var menu = Assert.IsType<ContextMenu>(tab.ContextMenu);
        menu.PlacementTarget = tab;
        menu.IsOpen = true; UiThread.DoEvents();
        var delete = Assert.IsType<MenuItem>(Assert.Single(menu.Items.Cast<object>()));
        Assert.Equal(Lang.T("Удалить"), delete.Header);
        Assert.Same(tab, tabs.SelectedItem);
        return (menu, delete);
    }

    [Theory]
    [InlineData("main")]
    [InlineData("live")]
    [InlineData("departed")]
    public void Запрещённое_удаление_притушено_в_меню_и_корзине(string restriction)
        => UiThread.Run(() =>
        {
            var currency = restriction == "main" ? "Рубли" : "Евро";
            var reference = Name(currency);
            if (restriction != "main") AddObject(reference, restriction == "departed");
            InWindow((panel, tabs, dialog) =>
            {
                var (_, delete) = Open(tabs, currency);
                Assert.False(delete.IsEnabled);
                Assert.False(((Button)panel.FindName("DeleteButton")).IsEnabled);
                Assert.Equal(0, dialog.Confirms);
                Assert.Contains(currency, _db.Repo.GetCurrencyDictionary());
            });
        });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Меню_удаляет_валюту_своего_ярлыка_только_после_подтверждения(bool confirm)
        => UiThread.Run(() =>
        {
            Name("Доллары");
            _db.Repo.AddMeasureUnit(Measures.Sum, "Доллары", "центы", 0.01);
            InWindow((panel, tabs, dialog) =>
            {
                tabs.SelectedItem = tabs.Items.OfType<TabItem>().Single(t => Equals(t.Tag, "Рубли"));
                var (menu, delete) = Open(tabs, "Доллары");
                Assert.True(delete.IsEnabled);
                Assert.True(((Button)panel.FindName("DeleteButton")).IsEnabled);
                dialog.Answer = confirm;
                delete.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
                menu.IsOpen = false; UiThread.DoEvents();
                Assert.Single(dialog.Questions);
                Assert.Contains("Деньги Доллары", dialog.Questions[0]);
                Assert.Equal(!confirm, _db.Repo.GetCurrencyDictionary().Contains("Доллары"));
                Assert.Equal(!confirm, _db.Repo.GetMeasureUnits().Any(u => u.Currency == "Доллары"));
                Assert.Equal(!confirm, _db.Repo.GetCurrencyObjectNames().Contains("Деньги Доллары"));
                Assert.Equal(!confirm, tabs.Items.OfType<TabItem>().Any(t => Equals(t.Tag, "Доллары")));
                Assert.Contains(_db.Repo.GetMeasureUnits(), u => u.Currency == "Рубли");
            });
        });

    [Fact]
    public void Ограничения_перепроверяются_при_удалении_и_повторном_открытии_меню()
        => UiThread.Run(() =>
        {
            var reference = Name("Евро");
            InWindow((panel, tabs, dialog) =>
            {
                var (menu, delete) = Open(tabs, "Евро");
                Assert.True(delete.IsEnabled);
                AddObject(reference);
                delete.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
                Assert.Equal(0, dialog.Confirms);
                Assert.Contains(dialog.Messages, m => m.Contains("удалить нельзя"));
                Assert.Contains("Евро", _db.Repo.GetCurrencyDictionary());
                menu.IsOpen = false; UiThread.DoEvents();
                Assert.False(Open(tabs, "Евро").Delete.IsEnabled);
            });
        });
}
