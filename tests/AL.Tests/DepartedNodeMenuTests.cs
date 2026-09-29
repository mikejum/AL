using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Windows;
using AL.Services;
using AL.ViewModels;
using AL.Views;
using Xunit;

namespace AL.Tests;

/// <summary>
/// ТЕСТ 95 (решение пользователя, 25.09.2026). ВЫБЫВШИЙ УЗЕЛ ДЕРЕВА («История объекта»,
/// «Составные части») – объект с потомками – в действиях участвовать не может: правое меню узла и
/// перетаскивание предлагают только смотровые окна («Составные части», «Вещественный состав»,
/// «Поставщики объекта», «История объекта»). Невыбывший узел – и действия тоже.
/// </summary>
[Collection("Настройки программы")]
public sealed class DepartedNodeMenuTests : IDisposable
{
    private readonly TestBase _db;
    private readonly MainHost _host;

    public DepartedNodeMenuTests()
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

    /// <summary>То же правило, что у зелёного ободка и правого меню (MainWindow.MenuAccepts).</summary>
    private static bool Accepts(object node, DraggedObject obj)
    {
        var method = typeof(MainWindow).GetMethod("MenuAccepts", BindingFlags.NonPublic | BindingFlags.Static)!;
        var data = new DataObject(DraggedObject.DragFormat, new List<DraggedObject> { obj });
        return (bool)method.Invoke(null, new object?[] { node, data })!;
    }

    [Fact]
    public void Выбывший_узел_только_в_смотровые_окна()
        => UiThread.Run(() =>
        {
            var items = _host.Main.Nodes.SelectMany(n => n.Children).OfType<CurrentObjectsViewModel>().ToList();
            var modify = items.First(i => i.Title.EndsWith("Изменить", StringComparison.Ordinal));
            var delete = items.First(i => i.Title.EndsWith("Удалить", StringComparison.Ordinal));
            var viewers = items.Where(i => i.OpensObjectViewer).ToList();
            Assert.Equal(4, viewers.Count);

            // Составной сложный – его принимают все четыре смотровых окна («Составные части» берут
            // только составные, «Вещественный состав» – только сложные).
            var departed = new DraggedObject(1, true, true, false, Departed: true);
            var live = new DraggedObject(1, true, true, false);

            Assert.False(Accepts(modify, departed));
            Assert.False(Accepts(delete, departed));
            Assert.All(viewers, v => Assert.True(Accepts(v, departed), v.Title));

            Assert.True(Accepts(modify, live));
            Assert.True(Accepts(delete, live));
            Assert.All(viewers, v => Assert.True(Accepts(v, live), v.Title));
        });
}
