using AL.Services;
using AL.ViewModels;
using Xunit;

namespace AL.Tests;

/// <summary>
/// «AL» В ШАПКЕ ЛЕВОЙ ПАНЕЛИ ВЫДЕЛЯЕТСЯ НАРАВНЕ С ПУНКТАМИ МЕНЮ (тест 82, решение пользователя,
/// 23.09.2026). Название программы открывает страницу «О программе», и подсветка должна ходить
/// вместе со страницей: показана она — выделен «AL» и ни один пункт дерева; открыт пункт меню —
/// «AL» гаснет. Признак живёт у самой страницы (<see cref="HelpPageViewModel"/> – тот же
/// <c>IsSelected</c>, что у пунктов) и ставится при любой смене правой панели: щелчок по «AL»,
/// запуск программы, возврат «Назад». При заблокированном меню «AL» заперт, как и пункты.
/// </summary>
[Collection("Настройки программы")]
public sealed class HelpHomeSelectionTests : IDisposable
{
    private readonly TestBase _db;
    private readonly MainHost _host;

    public HelpHomeSelectionTests()
    {
        _db = new TestBase();
        AppClock.UseSystemTime = true;
        _host = new MainHost(_db);
    }

    public void Dispose()
    {
        _host.Dispose();
        _db.Dispose();
    }

    private static bool AnySelected(IEnumerable<NavItemViewModel> nodes)
    {
        foreach (var node in nodes)
        {
            if (node.IsSelected || AnySelected(node.Children))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>Переход ставит курсор ожидания (UiBusy) – нужен STA-поток, общий с оконными тестами.</summary>
    [Fact]
    public void AL_выделен_вместе_со_страницей_О_программе_и_гаснет_при_переходе_по_меню()
        => UiThread.Run(Scenario);

    private void Scenario()
    {
        var main = _host.Main;

        // При запуске показана «О программе»: выделен «AL», пункты меню – нет.
        Assert.Same(main.HelpHome, main.SelectedContent);
        Assert.True(main.HelpHome.IsSelected);
        Assert.False(AnySelected(main.Nodes));
        var about = new HelpLanding(main.HelpHome.HelpTopic);
        Assert.Equal(Lang.T("Оглавление"), about.LinksHeading);
        Assert.Equal(HelpCatalog.Articles, about.Links.Select(link => link.Target));

        // Переход по меню (как щелчок по пункту): «AL» гаснет, пункт выделен.
        var reports = main.Nodes[1];
        main.Navigate(reports);
        Assert.Same(reports, main.SelectedContent);
        Assert.True(reports.IsSelected);
        Assert.False(main.HelpHome.IsSelected);

        // Щелчок по «AL»: страница «О программе», выделен «AL», пункт меню погашен.
        main.ShowHelpHome();
        Assert.Same(main.HelpHome, main.SelectedContent);
        Assert.True(main.HelpHome.IsSelected);
        Assert.False(AnySelected(main.Nodes));

        // «Назад» возвращает на пункт – подсветка идёт за страницей.
        main.GoBack();
        Assert.Same(reports, main.SelectedContent);
        Assert.False(main.HelpHome.IsSelected);
        Assert.True(reports.IsSelected);

        // МЕНЮ ЗАБЛОКИРОВАНО (открыто окно операции) – «AL» заперт наравне с пунктами (решение
        // пользователя, 23.09.2026): щелчок не уводит с начатой операции и ничего не меняет.
        _host.Shell.IsMenuBlocked = true;
        main.ShowHelpHome();
        Assert.Same(reports, main.SelectedContent);
        Assert.False(main.HelpHome.IsSelected);
        Assert.True(reports.IsSelected);
    }
}
