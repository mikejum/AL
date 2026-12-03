using System.Data;
using AL.Data;
using Xunit;

namespace AL.Tests;

[Collection("Настройки программы")]
public sealed class BackdatedAddMergeTests
{
    [Theory]
    [InlineData(1)]
    [InlineData(30)]
    [InlineData(60)]
    public void Добавление_задним_числом_соединяется_моментом_регистрации(int count)
    {
        using var db = new TestBase();
        var now = new DateTime(2026, 11, 20, 12, 0, 0);
        var earlier = now.AddDays(-10);
        var existing = now.AddDays(-5);
        var refs = Enumerable.Range(0, count).Select(i => db.Repo.InsertReturningId(
            "Справочник объектов", new Dictionary<string, object?> { ["Название"] = $"Тёзка {i}" })).ToArray();
        var values = Array.Empty<PhaseValueData>();
        db.Repo.AddObjectsWithMerge(db.Me, null, existing,
            refs.Select(id => new ObjectAddData(id, existing, 5, null, null)).ToArray(), values, values);
        db.Repo.AddObjectsWithMerge(db.Me, null, now,
            refs.Select(id => new ObjectAddData(id, earlier, 3, null, null)).ToArray(), values, values);

        foreach (var id in refs)
        {
            var rows = db.Repo.Query("SELECT [Дата создания], [Дата выбытия], [Количество] FROM [Объекты] WHERE [Объект] = ?",
                new object?[] { id }).Rows.Cast<DataRow>().ToArray();
            Assert.Equal(3, rows.Length);
            var live = Assert.Single(rows.Where(row => row.IsNull("Дата выбытия")));
            Assert.Equal(now, (DateTime)live["Дата создания"]);
            Assert.Equal(8, Convert.ToInt32(live["Количество"]));
            var sources = rows.Where(row => !row.IsNull("Дата выбытия")).ToArray();
            Assert.All(sources, row => Assert.Equal(now, (DateTime)row["Дата выбытия"]));
            Assert.Contains(sources, row => (DateTime)row["Дата создания"] == earlier);
            Assert.Contains(sources, row => (DateTime)row["Дата создания"] == existing);
        }
    }
}
