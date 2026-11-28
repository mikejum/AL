using System.Data;
using AL.Data;
using AL.Services;
using AL.ViewModels;
using Xunit;

namespace AL.Tests;

/// <summary>
/// ТЕСТ 209 (решение пользователя, 10.10.2026): «ПОТРЕБИТЬ» АБСТРАКТНОЕ НЕЛЬЗЯ. Отбор «Фт» окна – «Кроме субъектных, денежных и
/// абстрактных» (код 95), абстрактного в списке нет; база отказывает и при записи мимо окна.
/// </summary>
[Collection("Настройки программы")]
public sealed class ConsumeAbstractTests : IDisposable
{
    private static readonly IReadOnlyList<PhaseValueData> NoValues = Array.Empty<PhaseValueData>();
    private static readonly DateTime M = new(2026, 1, 1, 10, 0, 0);
    private readonly TestBase _db = new();

    public ConsumeAbstractTests() => AppClock.UseSystemTime = true;

    public void Dispose() => _db.Dispose();

    private void Add(string name, int qty, ObjectTraitValues traits)
    {
        var reference = _db.Repo.InsertReturningId("Справочник объектов", new Dictionary<string, object?> { ["Название"] = name });
        _db.Repo.AddObjectsWithMerge(_db.Me, null, M, new[] { new ObjectAddData(reference, M, qty, null, null, Traits: traits) },
            NoValues, NoValues);
    }

    private MergeObjectInfo One(string name)
        => _db.Repo.GetObjectsInfo(_db.LiveObjectIds()).Single(i => i.Name.Trim() == name);

    [Fact]
    public void Абстрактное_не_потребляется()
    {
        Add("Лицензия", 2, new ObjectTraitValues(ObjectTraits.AbstractFormat, 0, 0));
        Add("Хлеб", 2, default);
        AbstractNames.Init(_db.Repo);

        var vm = new ConsumeObjectsViewModel(_db.Repo, new MainHost.StateStub { CurrentSubjectId = _db.Me },
            new MainHost.DialogStub(), new MainHost.ShellStub());
        vm.Activate();
        Assert.Equal(Measures.ExceptSubjectAbstractMoneyCode, vm.FilterObjectType);
        var names = vm.View!.Cast<DataRowView>().Select(r => r["Название"]?.ToString()?.Trim()).ToList();
        Assert.Contains("Хлеб", names);
        Assert.DoesNotContain("Лицензия", names);

        var lic = One("Лицензия").Id;
        Assert.ThrowsAny<Exception>(() => _db.Repo.ConsumeObjects(_db.Me,
            new[] { new MergePartInput(lic, true, null, null, null) }, M.AddHours(1), M.AddHours(1), null, NoValues, NoValues));
        Assert.Equal(2, One("Лицензия").Values.Value(Measures.Qty));
    }
}
