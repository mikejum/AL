using AL.Data;
using AL.Services;
using AL.ViewModels;
using Xunit;

namespace AL.Tests;

[Collection("Настройки программы")]
public sealed class BalanceReportDefaultHierarchyTests : IDisposable
{
    private readonly TestBase _db = new();
    private readonly SavedReport? _last = UserSettings.Current.LastReportSetup;

    public BalanceReportDefaultHierarchyTests() => UserSettings.Current.LastReportSetup = null;

    public void Dispose()
    {
        UserSettings.Current.LastReportSetup = _last;
        _db.Dispose();
    }

    private static SavedReport Previous(string name) => new()
    {
        Name = name, UseQuantity = true, UseClosing = true, SubjectAuto = false,
        Hierarchy = new() { new() { Category = "Объект", Name = "Название", FilterValues = new() { "Стол" } } }
    };

    private static void AssertDefault(BalanceReportSetupViewModel setup)
    {
        Assert.Empty(setup.ReportName);
        Assert.Equal(new[] { ("Субъект", "Имя"), ("Объект", "Название") },
            setup.Chosen.Select(c => (c.Category, c.Name)));
        Assert.Equal(new[] { CharacteristicKey.CurrentSubjectToken }, setup.Chosen[0].FilterValues);
        Assert.False(setup.Chosen[0].FilterNegated);
        Assert.Empty(setup.Chosen[1].FilterValues);
        Assert.False(setup.Chosen[1].FilterNegated);
    }

    [Theory]
    [InlineData("fresh")]
    [InlineData("previous")]
    [InlineData("restart")]
    [InlineData("restart-named")]
    public void Безымянный_отчёт_открывается_с_двумя_уровнями_по_умолчанию(string path)
        => UiThread.Run(() =>
        {
            if (path.StartsWith("restart"))
                UserSettings.Current.LastReportSetup = Previous(path == "restart" ? string.Empty : "Склад");
            using var host = new MainHost(_db);
            host.Dialog.Answer = false;
            var setup = host.Main.Reports.Setup;
            if (path == "previous") setup.BindTo(Previous("Склад"));
            if (path is "previous" or "restart-named")
                host.Main.Reports.SavedReports.Configure(unbound: true);
            setup.OnOpened();
            AssertDefault(setup);
            host.Main.AppState.CurrentSubjectName = "Другой субъект";
            setup.OnOpened();
            AssertDefault(setup);
            Assert.True(setup.PromptSaveBeforeLeave());
            Assert.Empty(host.Dialog.Questions);

            // Отмена реальной правки возвращает именно эту исходную иерархию.
            setup.Chosen.RemoveAt(0);
            setup.UseMass = !setup.UseMass;
            Assert.True(setup.PromptSaveBeforeLeave());
            Assert.Single(host.Dialog.Questions);
            AssertDefault(setup);
        });

    [Fact]
    public void Именованный_отчёт_сохраняет_свою_иерархию()
        => UiThread.Run(() =>
        {
            UserSettings.Current.LastReportSetup = Previous("Склад");
            using var host = new MainHost(_db);
            var setup = host.Main.Reports.Setup;
            setup.OnOpened();
            Assert.Equal("Склад", setup.ReportName);
            var level = Assert.Single(setup.Chosen);
            Assert.Equal("Название", level.Name);
            Assert.Equal(new[] { "Стол" }, level.FilterValues);
        });

    [Fact]
    public void Ручная_правка_безымянного_отчёта_не_сбрасывается_при_переходе_между_окнами()
        => UiThread.Run(() =>
        {
            using var host = new MainHost(_db);
            var setup = host.Main.Reports.Setup;
            setup.StartUnbound();
            setup.OnOpened();
            setup.Chosen.RemoveAt(0);
            setup.Page = 2;
            setup.Page = 1;
            setup.OnOpened();
            Assert.Equal("Название", Assert.Single(setup.Chosen).Name);
        });
}
