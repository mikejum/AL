using AL.Data;
using AL.Services;
using Xunit;

namespace AL.Tests;

/// <summary>
/// ТЕСТ 239 (решение пользователя, 12.10.2026): между «своими» – только передача и получение. Обмен и одалживание (дать
/// и взять в долг) со своим контрагентом запись отклоняет (<see cref="SubjectSide.OwnSwapRefusal"/>; окна «Обменять» и
/// «Одолжить» отвечают тем же при нажатии); передача своему – как прежде. Работник – наравне с чужим: с ним обмен идёт.
/// </summary>
[Collection("Настройки программы")]
public sealed class OwnSwapForbiddenTests : IDisposable
{
    private readonly TestBase _db;
    private readonly DateTime _t0 = new(2026, 1, 1, 10, 0, 0);
    private int _step;

    private static readonly IReadOnlyList<PhaseValueData> NoValues = Array.Empty<PhaseValueData>();

    public OwnSwapForbiddenTests()
    {
        _db = new TestBase();
        AppClock.UseSystemTime = true;
    }

    public void Dispose() => _db.Dispose();

    private DateTime Moment() => _t0.AddMinutes(++_step);

    private int CatalogRef(string name)
        => _db.Repo.FindId("Справочник объектов", "Название", name) is { } id
            ? Convert.ToInt32(id)
            : _db.Repo.InsertReturningId("Справочник объектов", new Dictionary<string, object?> { ["Название"] = name });

    private int Add(int subject, string name, int qty)
    {
        var moment = Moment();
        _db.Repo.AddObjectsWithMerge(subject, null, moment,
            new[] { new ObjectAddData(CatalogRef(name), moment, qty, null, null) }, NoValues, NoValues);
        return _db.Repo.FindCurrentObjectByCatalog(subject, CatalogRef(name), allowNegative: true)!.Value;
    }

    private ExchangeSideInput Side()
    {
        var m = Moment();
        return new ExchangeSideInput(m, m, null, NoValues, NoValues, NoValues);
    }

    private static void Refused(Action write)
    {
        var ex = Assert.ThrowsAny<Exception>(write);
        Assert.Contains(SubjectSide.OwnSwapRefusal, ex.ToString());
    }

    [Fact]
    public void а_Обмен_со_своим_отклонён_передача_идёт()
    {
        var second = _db.AddSubject("Второй", own: true);
        var brick = Add(_db.Me, "Кирпич", 10);
        var nail = Add(second, "Гвоздь", 5);

        Refused(() => _db.Repo.ExchangeObjects(_db.Me, second,
            new[] { new MergePartInput(brick, true, null, null, null) },
            new[] { new MergePartInput(nail, true, null, null, null) }, Side(), Side(), 12));
        Refused(() => _db.Repo.ExchangeObjects(_db.Me, second,
            new[] { new MergePartInput(brick, true, null, null, null) },
            new[] { new MergePartInput(nail, true, null, null, null) }, Side(), Side(), OperationVerbs.Transfer));

        // Ничего не записано: кирпич на месте.
        Assert.Equal(brick, _db.Repo.FindCurrentObjectByCatalog(_db.Me, CatalogRef("Кирпич"), allowNegative: true));

        // Передача своему – как прежде.
        _db.Repo.ExchangeObjects(_db.Me, second, new[] { new MergePartInput(brick, true, null, null, null) },
            Array.Empty<MergePartInput>(), Side(), Side(), OperationVerbs.Transfer);
        Assert.NotNull(_db.Repo.FindCurrentObjectByCatalog(second, CatalogRef("Кирпич"), allowNegative: true));
    }

    [Fact]
    public void б_Одолжить_и_взять_в_долг_у_своего_отклонены()
    {
        var second = _db.AddSubject("Второй", own: true);
        var brick = Add(_db.Me, "Кирпич", 10);
        var give = Side();
        var back = new ExchangeSideInput(give.RegistrationDate, give.OperationTime.AddDays(10), null, NoValues, NoValues, NoValues);

        Refused(() => _db.Repo.LendObjects(_db.Me, second, new[] { new MergePartInput(brick, true, null, null, null) },
            new[] { new PlannedExchangeItem("Кирпич", 0, 10m) }, give, back, transferPlanned: false));
        Refused(() => _db.Repo.LendObjectsByNames(_db.Me, second, new[] { new PlannedExchangeItem("Доска", 0, 1m) }, give,
            new[] { new PlannedExchangeItem("Доска", 0, 1m) }, back));
        Refused(() => _db.Repo.BorrowObjects(_db.Me, second, new[] { new PlannedExchangeItem("Доска", 0, 1m) }, give,
            new[] { new PlannedExchangeItem("Доска", 0, 1m) }, back));
    }

    [Fact]
    public void в_С_работником_обмен_идёт()
    {
        var worker = _db.AddSubject("Работник", SubjectSide.WorkerTab);
        var brick = Add(_db.Me, "Кирпич", 10);
        _db.Repo.ExchangeWithoutSync(_db.Me, worker, new[] { new MergePartInput(brick, true, null, null, null) }, Side(),
            new[] { new PlannedExchangeItem("Гвоздь", 0, 5m) }, Side());
        Assert.NotNull(_db.Repo.FindCurrentObjectByCatalog(_db.Me, CatalogRef("Гвоздь"), allowNegative: true));
    }
}
