using AL.Data;
using Xunit;

namespace AL.Tests;

/// <summary>
/// ТЕСТ 126 (02.10.2026, найдено при сверке рабочей базы с эталоном). «Очистить базу» удаляет и
/// партии («Фифо»): прежде таблицы не было в перечне очистки, и партии удалённых объектов оставались.
/// После сжатия базы номера объектов могут начаться заново – новый объект унаследовал бы чужие партии.
/// </summary>
public sealed class ClearDatabaseLotsTests : IDisposable
{
    private readonly TestBase _db = new();
    private readonly DateTime _t0 = new(2026, 1, 1, 10, 0, 0);
    private int _step;

    public void Dispose() => _db.Dispose();

    private static readonly IReadOnlyList<PhaseValueData> NoValues = Array.Empty<PhaseValueData>();

    private int CatalogRef(string name)
        => _db.Repo.FindId("Справочник объектов", "Название", name) is { } id
            ? Convert.ToInt32(id)
            : _db.Repo.InsertReturningId("Справочник объектов", new Dictionary<string, object?> { ["Название"] = name });

    private void Add(string name, int qty)
    {
        var moment = _t0.AddMinutes(++_step);
        _db.Repo.AddObjectsWithMerge(_db.Me, null, moment,
            new[] { new ObjectAddData(CatalogRef(name), moment, qty, null, null) }, NoValues, NoValues);
    }

    private int LotRows()
    {
        using var conn = new OleDbConnection(_db.ConnectionString);
        conn.Open();
        using var cmd = new OleDbCommand($"SELECT COUNT(*) FROM [{Lots.Table}]", conn);
        return Convert.ToInt32(cmd.ExecuteScalar());
    }

    [Fact]
    public void Очистка_базы_удаляет_партии()
    {
        // Два добавления одного названия – авто-соединение заводит партии кучи.
        Add("Болт", 2);
        Add("Болт", 3);
        Assert.True(LotRows() > 0, "партии не заведены – тест ничего не проверил бы");

        _db.Repo.ClearAllData();

        Assert.Equal(0, LotRows());
    }
}
