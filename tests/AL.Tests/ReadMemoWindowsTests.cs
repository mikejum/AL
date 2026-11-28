using AL.Data;
using AL.ViewModels;
using Xunit;

namespace AL.Tests;

/// <summary>
/// ТЕСТ 364 (решение пользователя, 18.10.2026; проверка оптимизации открытия окон): а) список окна выбора читается ОДНИМ
/// соединением (прежде 9 соединений на 8 запросов – ~60 мс из ~90); б) окно ручного выбытия (Ctrl+Delete, «Удалить» без
/// выбора) строится одним соединением (прежде 17). Число запросов не проверяется – только соединения.
/// </summary>
[Collection("Настройки программы")]
public sealed class ReadMemoWindowsTests : IDisposable
{
    private readonly TestBase _db = new();

    public void Dispose() => _db.Dispose();

    private void Seed(string name)
    {
        var n = DateTime.Now.AddMinutes(-10);
        var m = new DateTime(n.Year, n.Month, n.Day, n.Hour, n.Minute, n.Second);
        var reference = _db.Repo.InsertReturningId("Справочник объектов", new Dictionary<string, object?> { ["Название"] = name });
        _db.Repo.AddObjectsWithMerge(_db.Me, null, m, new[] { new ObjectAddData(reference, m, 1, null, null) },
            Array.Empty<PhaseValueData>(), Array.Empty<PhaseValueData>());
    }

    [Fact]
    public void а_Список_одним_соединением()
    {
        Seed("Стол Т364");
        Seed("Стул Т364");
        using var host = new MainHost(_db);
        UiThread.Run(() =>
        {
            var chooser = ((OperationsViewModel)host.Main.Nodes[0]).Objects;
            var list = (CurrentObjectsViewModel)chooser.Entries.First(e => e.Number == 1).Target!;
            host.Main.Navigate(list);
            list.Activate();

            var before = DbCounter.Opened;
            list.Load();
            Assert.Equal(1, DbCounter.Opened - before);
            Assert.Equal(2, list.View!.Count);
        });
    }

    [Fact]
    public void б_Ручное_выбытие_одним_соединением()
    {
        Seed("Стол Т364");
        using var host = new MainHost(_db);
        UiThread.Run(() =>
        {
            var delete = host.Main.FindPage<DeleteObjectsViewModel>()!;
            var before = DbCounter.Opened;
            delete.RunSelectionAction(Array.Empty<System.Data.DataRowView>());   // заглушка оболочки окно не показывает – «Назад»
            Assert.Equal(1, DbCounter.Opened - before);
            Assert.IsType<ManualDepartureViewModel>(host.Shell.Contents.Last());
        });
    }
}
