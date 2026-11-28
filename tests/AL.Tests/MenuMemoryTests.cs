using AL.Services;
using Xunit;

namespace AL.Tests;

/// <summary>
/// ПАМЯТЬ МЕНЮ МЕЖДУ СЕАНСАМИ (тест 84, решение пользователя, 23.09.2026): при закрытии
/// программа запоминает открытый пункт, раскрытые ветви и прокрутку левого меню (вместе с
/// размерами и положением окна), при запуске восстанавливает их. Модель отдаёт и принимает
/// снимок (<see cref="MenuMemory"/>): пункты названы путями от корня по <c>Title</c>, окно
/// добавляет к снимку прокрутку. Неизвестный путь (пункта больше нет) молча пропускается —
/// программа остаётся на «О программе».
/// </summary>
[Collection("Настройки программы")]
public sealed class MenuMemoryTests : IDisposable
{
    private readonly TestBase _db;
    private readonly MainHost _host;

    public MenuMemoryTests()
    {
        _db = new TestBase();
        AppClock.UseSystemTime = true;
        MainHost.SeedObject(_db);
        _host = new MainHost(_db);
    }

    public void Dispose()
    {
        _host.Dispose();
        _db.Dispose();
    }

    [Fact]
    public void Открытый_пункт_и_раскрытые_ветви_запоминаются_и_восстанавливаются()
        => UiThread.Run(Scenario);

    private void Scenario()
    {
        var main = _host.Main;
        // С 28.10.2026 «Остатки и обороты» – в разделе «II. Отчёты», «Настройка» – III.
        var reports = main.Nodes[1];
        var setup = reports.Children.First(n => n is AL.ViewModels.SavedReportsViewModel);   // 12.10.2026: пункт «3. Остатки и обороты» – «Отчёты пользователя»
        var settings = main.Nodes[2];

        // Пользователь раскрыл «Отчёты» и «Настройку», открыл «Остатки и обороты».
        reports.IsExpanded = true;
        settings.IsExpanded = true;
        main.Navigate(setup);

        var memory = main.CaptureMenu();
        Assert.Equal(new[] { "Отчёты", "Отчёты пользователя" }, memory.Selected);
        Assert.Contains(memory.Expanded, p => p.SequenceEqual(new[] { "Отчёты" }));
        Assert.Contains(memory.Expanded, p => p.SequenceEqual(new[] { "Настройка" }));

        // «Новый сеанс»: всё свёрнуто, показана «О программе».
        main.ShowHelpHome();
        reports.IsExpanded = false;
        settings.IsExpanded = false;

        main.RestoreMenu(memory);
        Assert.Same(setup, main.SelectedContent);
        Assert.True(setup.IsSelected);
        Assert.True(reports.IsExpanded);
        Assert.True(settings.IsExpanded);
        Assert.False(main.HelpHome.IsSelected);

        // Пункта из прошлого сеанса больше нет – остаёмся на «О программе».
        main.ShowHelpHome();
        main.RestoreMenu(new MenuMemory { Selected = new List<string> { "Отчёты", "Нет такого" } });
        Assert.Same(main.HelpHome, main.SelectedContent);
        Assert.True(main.HelpHome.IsSelected);

        // Пустая память (первый запуск) – тоже «О программе».
        main.RestoreMenu(null);
        Assert.Same(main.HelpHome, main.SelectedContent);
        Assert.All(main.Nodes.Where(node => node.Children.Count > 0), node => Assert.True(node.IsExpanded));
    }
}
