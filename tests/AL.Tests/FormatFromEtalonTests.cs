using AL.Data;
using Xunit;

namespace AL.Tests;

/// <summary>
/// ФОРМАТ НАЗВАНИЯ — ТОЛЬКО ИЗ ЭТАЛОНА (решение пользователя, 11.09.2026): «Фт» в «Справочнике
/// объектов», без перебора самих объектов.
/// </summary>
public sealed class FormatFromEtalonTests : IDisposable
{
    private readonly TestBase _db = new();

    public void Dispose() => _db.Dispose();

    private static readonly IReadOnlyList<PhaseValueData> NoValues = Array.Empty<PhaseValueData>();

    /// <summary>Название без единого объекта, но с форматом в эталоне.</summary>
    private int NameWithFormat(string name, int format, Dictionary<string, object?>? extra = null)
    {
        var values = new Dictionary<string, object?> { ["Название"] = name, [ObjectTraits.Format] = format };
        foreach (var (k, v) in extra ?? new Dictionary<string, object?>())
        {
            values[k] = v;
        }

        return _db.Repo.InsertReturningId("Справочник объектов", values);
    }

    [Fact]
    public void Формат_берётся_из_эталона_без_объектов()
    {
        var reference = NameWithFormat("Песок", 2);   // весовой

        Assert.Equal(1, _db.Repo.GetObjectTypeByName("Песок", _db.Me));
        Assert.Equal(1, _db.Repo.MeasureOfObjectName("Песок"));
        Assert.Equal(1, _db.Repo.GetCatalogObjectTraits()[reference].Measure);
    }

    [Fact]
    public void Без_формата_в_эталоне_измеритель_свободен()
    {
        _db.Repo.InsertReturningId("Справочник объектов", new Dictionary<string, object?> { ["Название"] = "Новинка" });

        Assert.Null(_db.Repo.GetObjectTypeByName("Новинка", _db.Me));
        Assert.Null(_db.Repo.MeasureOfObjectName("Новинка"));
    }

    [Fact]
    public void Формат_остаётся_за_названием_после_выбытия_всех_объектов()
    {
        var reference = _db.Repo.InsertReturningId("Справочник объектов",
            new Dictionary<string, object?> { ["Название"] = "Гвоздь" });
        var moment = new DateTime(2026, 1, 1, 10, 0, 0);
        _db.Repo.AddObjectsWithMerge(_db.Me, null, moment,
            new[] { new ObjectAddData(reference, moment, 5, null, null) }, NoValues, NoValues);
        var nail = _db.Repo.FindCurrentObjectByCatalog(_db.Me, reference)!.Value;
        _db.Repo.DeleteObjectParts(new[] { new MergePartInput(nail, WholeObject: true, null, null, null) },
            moment.AddMinutes(1), moment.AddMinutes(1), null, NoValues, NoValues);

        Assert.Equal(0, _db.Repo.GetObjectTypeByName("Гвоздь", _db.Me));
        Assert.Equal(0, _db.Repo.GetCatalogObjectTraits()[reference].Measure);
    }

    [Fact]
    public void Лишний_коэффициент_стирается_по_формату_эталона()
    {
        // 13.10.2026: коэффициенты с количеством – у пар; у названия – М↔П, М↔О, М↔Д. Объёмный («Фт» 4).
        var reference = NameWithFormat("Масло", Measures.Volume.Format, new Dictionary<string, object?>
        {
            [Factors.MassVolume.Column] = 0.5d,
            [Factors.MassArea.Column] = 2d
        });

        _db.Repo.DropMeaninglessFactor(reference);

        var row = _db.Repo.Query(
            $"SELECT [{Factors.MassVolume.Column}], [{Factors.MassArea.Column}] FROM [Справочник объектов] WHERE [ID] = ?",
            new object?[] { reference }).Rows[0];
        Assert.Equal(0.5d, Convert.ToDouble(row[0]), 4);   // «М↔О» у объёмного осмыслен
        Assert.True(row[1] is DBNull);                      // «М↔П» (пара без объёма) — нет
    }
}
