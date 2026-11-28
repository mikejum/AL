using AL.Data;
using AL.Services;
using Xunit;

namespace AL.Tests;

/// <summary>
/// ТЕСТ 492. «ОПЕРАЦИИ (ВЫБЫТИЕ)» – РАЗДЕЛ ВКЛАДКИ «ОТНОШЕНИЯ» «ТРАССИРОВКИ» (решение пользователя, 26.10.2026): свойства операции, по которой
/// объект выбыл (расходная фаза с объектом), – копия «Операций» со своей категорией (CharacteristicKey.DepartureOpCategory). Пример пользователя:
/// выбрать объекты, выбывшие удалением. Не выбывший – пусто. Свойства «Операций» у узла – по-прежнему операция, создавшая его.
/// В «Остатках и оборотах» раздела нет (тест 493 в TraceTreeParityTests): у строки выбытия «Операции» и так дают операцию выбытия.
/// </summary>
public sealed class DepartureOperationTests : IDisposable
{
    private readonly TestBase _db = new();
    private static readonly IReadOnlyList<PhaseValueData> NoValues = Array.Empty<PhaseValueData>();
    private static readonly DateTime T0 = new(2026, 1, 1, 10, 0, 0);
    private int _step;

    public DepartureOperationTests() => AppClock.UseSystemTime = true;

    public void Dispose() => _db.Dispose();

    private DateTime M() => T0.AddMinutes(++_step);

    private int Ref(string name)
        => _db.Repo.FindId("Справочник объектов", "Название", name) is { } id
            ? Convert.ToInt32(id)
            : _db.Repo.InsertReturningId("Справочник объектов", new Dictionary<string, object?> { ["Название"] = name });

    private int Add(string name, int qty)
    {
        var m = M();
        _db.Repo.AddObjectsWithMerge(_db.Me, null, m, new[] { new ObjectAddData(Ref(name), m, qty, null, null) }, NoValues, NoValues);
        return _db.Repo.GetObjectsInfo(_db.LiveObjectIds()).Where(i => i.Name.Trim() == name).Max(i => i.Id);
    }

    /// <summary>Значение свойства у корня обхода «Трассировки».</summary>
    private string Value(int id, CharacteristicKey key)
        => _db.Repo.Trace(new TraceRequest(id, false,
                TraceOperations.ByKind(Enum.GetValues<LinkKind>().ToDictionary(k => k, _ => TraceWay.Stop)), 50,
                Array.Empty<AL.Data.TraceCondition>(), true, true, false, new[] { key }))
            .Root!.Props.TryGetValue(CharacteristicKey.ColumnKey(key.Category, key.Name), out var v) ? v : "?";

    [Fact]
    public void Тест492_Объекты_выбывшие_удалением()
    {
        var bolt = Add("Болт", 5);
        var nut = Add("Гайка", 3);
        var m = M();
        _db.Repo.DeleteObjectParts(new[] { new MergePartInput(bolt, true, null, null, null) }, m, m, null, NoValues, NoValues);

        var departureNo = new CharacteristicKey(CharacteristicKey.DepartureOpCategory, OperationNumber.Field);
        var departureAction = new CharacteristicKey(CharacteristicKey.DepartureOpCategory, OperationAction.Field);
        var createdNo = new CharacteristicKey(OperationAction.Category, OperationNumber.Field);

        Assert.Equal("14. Удалить", Value(bolt, departureNo));        // удалённый «Болт»
        Assert.Equal(OperationAction.NameOf(14), Value(bolt, departureAction));
        Assert.Equal("1. Добавить", Value(bolt, createdNo));          // «Операции» – операция, создавшая узел
        Assert.Equal(string.Empty, Value(nut, departureNo));          // «Гайка» не выбыла – пусто

        // Ключ столбца – свой, не совпадает с «№» операции движения.
        Assert.NotEqual(CharacteristicKey.ColumnKey(OperationAction.Category, OperationNumber.Field),
            CharacteristicKey.ColumnKey(CharacteristicKey.DepartureOpCategory, OperationNumber.Field));
    }
}
