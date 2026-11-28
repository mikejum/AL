using System.Reflection;
using System.Windows;
using AL.Data;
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

    /// <summary>Настоящий составной (и потому сложный) объект: с 08.10.2026 меню сверяет объект с базой (ShowsObjects), выдуманные
    /// признаки узла «Составные части» и «Вещественный состав» больше не обманывают.</summary>
    private readonly int _assembly;

    public DepartedNodeMenuTests()
    {
        _db = new TestBase();
        AppClock.UseSystemTime = true;
        MainHost.SeedObject(_db);
        _assembly = SeedAssembly();
        _host = new MainHost(_db);
    }

    private int SeedAssembly()
    {
        var n = DateTime.Now.AddMinutes(-4);
        var m = new DateTime(n.Year, n.Month, n.Day, n.Hour, n.Minute, 0);
        var none = Array.Empty<PhaseValueData>();
        var parts = new List<int>();
        foreach (var name in new[] { "Винт", "Шайба" })
        {
            var reference = _db.Repo.InsertReturningId("Справочник объектов", new Dictionary<string, object?> { ["Название"] = name });
            _db.Repo.AddObjectsWithMerge(_db.Me, null, m, new[] { new ObjectAddData(reference, m, 1, null, null) }, none, none);
            parts.Add(_db.LiveObjectIds().Max());
        }

        var t = m.AddMinutes(1);
        _db.Repo.MergeObjectParts(parts.Select(i => new MergePartInput(i, true, null, null, null)).ToList(),
            t, t, "Узел", new Dictionary<string, object?>(), null, none, none, none, mix: false, newSum: null, newQty: 1, newMass: null);
        return _db.LiveObjectIds().Max();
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
            var items = _host.Main.Nodes.SelectMany(n => n.Children)   // окна действий и отчётов живут в окнах выбора (07.10.2026)
                .SelectMany(c => c is ActionHostViewModel h ? h.ExecutionActions : new[] { c }).OfType<CurrentObjectsViewModel>().ToList();
            var modify = items.First(i => i.Title.EndsWith("Изменить", StringComparison.Ordinal));
            var delete = items.First(i => i.Title.EndsWith("Удалить", StringComparison.Ordinal));

            var departed = new DraggedObject(_assembly, true, true, false, Departed: true);
            var live = new DraggedObject(_assembly, true, true, false);

            Assert.False(Accepts(modify, departed));
            Assert.False(Accepts(delete, departed));

            Assert.True(Accepts(modify, live));
            Assert.True(Accepts(delete, live));
        });
}
