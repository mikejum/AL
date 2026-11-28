using AL.ViewModels;
using Xunit;

namespace AL.Tests;

/// <summary>
/// ТЕСТ 100 (решение пользователя, 29.09.2026): «Справочник …» в интерфейсе зовётся «Свойства …». С 07.10.2026 четыре пункта
/// меню слиты в один «1. Свойства» (тест 171, <see cref="PropertiesTreeTests"/>): здесь остаётся Помощь – главы прежних
/// окон названы «Свойства …», прежние ключи («Справочник …») ведут к ним же.
/// </summary>
[Collection("Настройки программы")]
public sealed class CatalogCaptionTests : IDisposable
{
    private readonly TestBase _db = new();
    private readonly MainHost _host;

    public CatalogCaptionTests() => _host = new MainHost(_db);

    public void Dispose()
    {
        _host.Dispose();
        _db.Dispose();
    }

    [Fact]
    public void Справочники_названы_свойствами()
        => UiThread.Run(() =>
        {
            var settings = _host.Main.Nodes[2].Children;   // с 28.10.2026 «Настройка» – III
            Assert.Equal("1. Свойства", settings[0].MenuTitle);
            Assert.IsType<PropertiesViewModel>(settings[0]);

            foreach (var (shown, key) in new[]
                     {
                         ("Свойства субъектов", "Справочник субъектов"), ("Свойства объектов", "Справочник объектов"),
                         ("Свойства фаз", "Справочник фаз"), ("Свойства операций", "Справочник операций")
                     })
            {
                var byNew = HelpCatalog.Find(shown);
                Assert.NotNull(byNew);
                Assert.Same(byNew, HelpCatalog.Find(key));
                Assert.Equal(shown, byNew!.Title);
            }
        });
}
