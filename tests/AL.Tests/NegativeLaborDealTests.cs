using AL.Data;
using AL.Services;
using Xunit;

namespace AL.Tests;

/// <summary>
/// ТЕСТ 320 (решение пользователя, 16.10.2026): при обмене и сделке будущим моментом на полученное переходит только положительный
/// Труд каждой отданной вещи (Пв больше Ов) – в Пв полученного. Отрицательный Труд (орудие отдало больше, чем приняло: выгода уже
/// получена, это не долг) уходит с вещью и плюса другой вещи не съедает. Пила: Пв 4, Ов 100 (Труд −96); стол: Труд +10.
/// </summary>
[Collection("Настройки программы")]
public sealed class NegativeLaborDealTests : IDisposable
{
    private readonly TestBase _db = new();
    private static readonly IReadOnlyList<PhaseValueData> NoValues = Array.Empty<PhaseValueData>();
    private static readonly DateTime M = new(2026, 1, 1, 10, 0, 0);

    public NegativeLaborDealTests() => _db.Repo.EnsureSelfSubjectObject();

    public void Dispose() => _db.Dispose();

    private int Ref(string name)
        => _db.Repo.FindId("Справочник объектов", "Название", name) is { } f
            ? Convert.ToInt32(f)
            : _db.Repo.InsertReturningId("Справочник объектов", new Dictionary<string, object?> { ["Название"] = name });

    private IReadOnlyList<MergeObjectInfo> Live(string name)
        => _db.Repo.GetObjectsInfo(_db.LiveObjectIds()).Where(i => i.Name.Trim() == name).ToList();

    private MergeObjectInfo Fact(string name) => Live(name).Single(i => !i.Planned);

    private MergeObjectInfo Plan(string name) => Live(name).Single(i => i.Planned && !i.Amounts.AnyNegative);

    /// <summary>Объект с заданными Пв и Ов («Изменить» правит накопители).</summary>
    private void Thing(string name, double consumed, double spent)
    {
        _db.Repo.AddObjectsWithMerge(_db.Me, null, M, new[] { new ObjectAddData(Ref(name), M, 1, null, null) }, NoValues, NoValues);
        var t = M.AddMinutes(5);
        _db.Repo.ModifyObjects(new[] { new ModifyObjectInput(Fact(name).Id, 1, null, null, Name: name, Labor: new Labor(consumed, spent)) },
            t, t, null, NoValues, NoValues, NoValues);
        Assert.Equal(consumed - spent, Fact(name).WorkTime ?? 0d, 4);
    }

    /// <summary>Обмен с чужим: отдаём вещи (через <paramref name="giveDays"/> дн.), получаем 100 руб. (через <paramref name="getDays"/>).</summary>
    private void Sell(int giveDays, int getDays, params string[] things)
    {
        _db.Repo.SetObjectCurrency("Рубль", UserSettings.Current.MainCurrency);
        var petr = _db.AddSubject("Пётр");
        var reg = M.AddHours(1);
        _db.Repo.ExchangeWithoutSync(_db.Me, petr,
            things.Select(n => new MergePartInput(Fact(n).Id, true, null, null, null)).ToList(),
            new ExchangeSideInput(reg, reg.AddDays(giveDays), null, NoValues, NoValues, NoValues),
            new[] { new PlannedExchangeItem("Рубль", Measures.Sum.Code, 100m) },
            new ExchangeSideInput(reg, reg.AddDays(getDays), null, NoValues, NoValues, NoValues));
    }

    [Fact]
    public void а_Продажа_пилы_деньги_без_минуса()
    {
        Thing("Пила", 4d, 100d);
        Sell(0, 0, "Пила");
        Assert.Equal(0d, Fact("Рубль").WorkTime ?? 0d, 4);
    }

    [Fact]
    public void б_Пила_и_стол_минус_не_съедает_плюс()
    {
        Thing("Пила", 4d, 100d);
        Thing("Стол", 10d, 0d);
        Sell(0, 0, "Пила", "Стол");
        Assert.Equal(10d, Fact("Рубль").WorkTime ?? 0d, 4);
    }

    [Fact]
    public void в_Сделка_будущим_моментом_минус_не_переходит()
    {
        using var reserve = TestBase.Reserve(true);
        Thing("Пила", 4d, 100d);
        Sell(3, 10, "Пила");
        Assert.Equal(0d, Plan("Рубль").WorkTime ?? 0d, 4);
        Assert.Equal(-96d, Fact("Пила").WorkTime ?? 0d, 4);   // минус остаётся на вещи
    }

    [Fact]
    public void г_Сделка_будущим_моментом_плюс_переходит()
    {
        using var reserve = TestBase.Reserve(true);
        Thing("Стол", 10d, 0d);
        Sell(3, 10, "Стол");
        Assert.Equal(10d, Plan("Рубль").WorkTime ?? 0d, 4);
        Assert.Equal(0d, Fact("Стол").WorkTime ?? 0d, 4);
    }
}
