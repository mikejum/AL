using AL.Data;
using AL.Services;
using Xunit;
using Xunit.Abstractions;

namespace AL.Tests;

/// <summary>
/// ТЕСТ 218 (решения пользователя, 10.10.2026; «Трудовое время», этап 3 – сделки и актуализация):
/// а) плановый обмен: в момент сделки Труд отдаваемой вещи (связь – резерв) переходит на положительное обязательство;
/// б) Труд, отнесённое на вещь позже, – на ещё не исполненное обязательство;
/// в) при актуализации обязательства Труд переходит на фактический объект; исполнено – новое Труд остаётся на вещи;
/// г) резервирование выключено – связь не определить, Труд остаётся на передаваемом;
/// д) отдали сейчас, получим позже – Труд отданного на обязательство к получению.
/// </summary>
[Collection("Настройки программы")]
public sealed class LaborTimeDealTests : IDisposable
{
    private readonly TestBase _db = new();
    private readonly ITestOutputHelper _out;
    private static readonly IReadOnlyList<PhaseValueData> NoValues = Array.Empty<PhaseValueData>();
    private static readonly DateTime M = new(2026, 1, 1, 10, 0, 0);

    public LaborTimeDealTests(ITestOutputHelper output)
    {
        _out = output;
        _db.Repo.EnsureSelfSubjectObject();
    }

    public void Dispose() => _db.Dispose();

    private int Ref(string name)
        => _db.Repo.FindId("Справочник объектов", "Название", name) is { } f
            ? Convert.ToInt32(f)
            : _db.Repo.InsertReturningId("Справочник объектов", new Dictionary<string, object?> { ["Название"] = name });

    private IReadOnlyList<MergeObjectInfo> Live(string name)
        => _db.Repo.GetObjectsInfo(_db.LiveObjectIds()).Where(i => i.Name.Trim() == name).ToList();

    private MergeObjectInfo Fact(string name) => Live(name).Single(i => !i.Planned);

    private MergeObjectInfo Plan(string name) => Live(name).Single(i => i.Planned && !i.Amounts.AnyNegative);

    private void Dump(string what)
    {
        foreach (var i in _db.Repo.GetObjectsInfo(_db.LiveObjectIds()))
        {
            _out.WriteLine($"{what}: {i.Name.Trim()} план={i.Planned} Труд={i.WorkTime} рз={i.Reserved}");
        }
    }

    /// <summary>100 руб. с Труд 5.</summary>
    private void Money()
    {
        _db.Repo.SetObjectCurrency("Рубль", UserSettings.Current.MainCurrency);
        _db.Repo.AddObjectsWithMerge(_db.Me, null, M, new[] { new ObjectAddData(Ref("Рубль"), M, null, null, 100m, WorkTime: 5d) },
            NoValues, NoValues);
        Ref("Помидоры");
    }

    /// <summary>Обмен с чужим без синхронизации: деньги отдаём через <paramref name="giveDays"/> дн., помидоры – через 10.</summary>
    private void Exchange(int giveDays)
    {
        var petr = _db.AddSubject("Пётр");
        var reg = M.AddHours(1);
        _db.Repo.ExchangeWithoutSync(_db.Me, petr,
            new[] { new MergePartInput(Fact("Рубль").Id, true, null, null, null) },
            new ExchangeSideInput(reg, reg.AddDays(giveDays), null, NoValues, NoValues, NoValues),
            new[] { new PlannedExchangeItem("Помидоры", 1, 3m) },
            new ExchangeSideInput(reg, reg.AddDays(10), null, NoValues, NoValues, NoValues));
        Dump("после сделки");
    }

    private void Work(int targetId, double hours, DateTime at)
        => _db.Repo.PerformWork(new WorkDoneInput(_db.Me, new[] { new WorkToolInput(Fact("Я сам").Id, hours) },
                new[] { targetId }, Array.Empty<WorkPayment>(), new ExchangeSideInput(at, at, null, NoValues, NoValues, NoValues), at),
            new[] { hours });

    [Fact]
    public void а_в_Плановый_обмен_Труд_вещи_на_обязательство_и_далее_на_факт()
    {
        using var reserve = TestBase.Reserve(true);
        Money();
        Exchange(giveDays: 3);

        Assert.True(Fact("Рубль").Reserved);
        Assert.Equal(0d, Fact("Рубль").WorkTime ?? 0d, 4);
        Assert.Equal(5d, Plan("Помидоры").WorkTime ?? 0d, 4);

        // б) позже – ещё 2 ч на деньги: уходят на обязательство.
        Work(Fact("Рубль").Id, 2d, M.AddHours(2));
        Dump("после работы");
        Assert.Equal(0d, Fact("Рубль").WorkTime ?? 0d, 4);
        Assert.Equal(7d, Plan("Помидоры").WorkTime ?? 0d, 4);
        Assert.Equal(-7d, Fact("Я сам").WorkTime ?? 0d, 4);

        // в) обязательство исполнено – Труд на фактических помидорах; новое Труд денег остаётся на них.
        _db.Repo.ActualizeObject(Plan("Помидоры").Id);
        Dump("после актуализации");
        Assert.Equal(7d, Fact("Помидоры").WorkTime ?? 0d, 4);
        Work(Fact("Рубль").Id, 1d, M.AddHours(3));
        Assert.Equal(1d, Fact("Рубль").WorkTime ?? 0d, 4);
        Assert.Equal(7d, Fact("Помидоры").WorkTime ?? 0d, 4);
    }

    [Fact]
    public void г_Резерв_выключен_Труд_остаётся_на_передаваемом()
    {
        using var reserve = TestBase.Reserve(false);
        Money();
        Exchange(giveDays: 3);

        Assert.Equal(5d, Fact("Рубль").WorkTime ?? 0d, 4);
        Assert.Equal(0d, Plan("Помидоры").WorkTime ?? 0d, 4);
    }

    [Fact]
    public void д_Отдали_сейчас_получим_позже()
    {
        using var reserve = TestBase.Reserve(true);
        Money();
        Exchange(giveDays: 0);

        Assert.Empty(Live("Рубль"));
        Assert.Equal(5d, Plan("Помидоры").WorkTime ?? 0d, 4);
        _db.Repo.ActualizeObject(Plan("Помидоры").Id);
        Assert.Equal(5d, Fact("Помидоры").WorkTime ?? 0d, 4);
    }
}
