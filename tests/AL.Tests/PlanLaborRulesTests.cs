using System.Data.OleDb;
using AL.Data;
using AL.Services;
using Xunit;

namespace AL.Tests;

/// <summary>
/// ТЕСТ 352 (решения пользователя, 18.10.2026): Пв и Ов при переходе факт → план → факт.
/// а) «Изменить» будущим моментом – плановая копия Пв и Ов не несёт (прежде несла: труд удваивался);
/// б–г) свои приравнены к себе самому – Пв и Ов отданного своему переходят целиком (сразу; планово, и по названиям, – при актуализации любой
///      из сторон; отданный своему план – на его «+план» сразу);
/// д) отданный в обмене ПЛАН передаёт положительный Труд полученному, как факт (прежде пропадал с удалённым планом);
/// е, ж) «Работа выполнена» в «Актуализировать»: положительного – на создаваемый факт, отрицательного – на списываемый факт;
/// з) «Работа выполнена» в «Удалить» – на удаляемый объект, затем он выбывает.
/// </summary>
[Collection("Настройки программы")]
public sealed class PlanLaborRulesTests : IDisposable
{
    private readonly TestBase _db = new();
    private static readonly IReadOnlyList<PhaseValueData> NoValues = Array.Empty<PhaseValueData>();
    private static readonly DateTime M = new(2026, 1, 1, 10, 0, 0);
    private readonly DateTime _reg;

    public PlanLaborRulesTests()
    {
        _db.Repo.EnsureSelfSubjectObject();
        var now = AppClock.Now.AddMinutes(-5);
        _reg = now.AddTicks(-(now.Ticks % TimeSpan.TicksPerSecond));
    }

    public void Dispose() => _db.Dispose();

    private DateTime Term => _reg.AddDays(10);

    private int Ref(string name)
        => _db.Repo.FindId("Справочник объектов", "Название", name) is { } f
            ? Convert.ToInt32(f)
            : _db.Repo.InsertReturningId("Справочник объектов", new Dictionary<string, object?> { ["Название"] = name });

    private IReadOnlyList<MergeObjectInfo> Live(string name, int? subject = null)
        => _db.Repo.GetObjectsInfo(_db.LiveObjectIds())
            .Where(i => i.Name.Trim() == name && i.SubjectId == (subject ?? _db.Me)).ToList();

    private MergeObjectInfo Fact(string name, int? subject = null) => Live(name, subject).Single(i => !i.Planned);

    private MergeObjectInfo PlusPlan(string name, int? subject = null)
        => Live(name, subject).Single(i => i.Planned && !i.Amounts.AnyNegative);

    private MergeObjectInfo MinusPlan(string name, int? subject = null)
        => Live(name, subject).Single(i => i.Planned && i.Amounts.AnyNegative);

    private OleDbConnection Open()
    {
        var conn = new OleDbConnection(_db.ConnectionString);
        conn.Open();
        return conn;
    }

    private Labor LaborOf(int id)
    {
        using var conn = Open();
        using var cmd = new OleDbCommand($"SELECT {Labor.ColumnsSql()} FROM [Объекты] WHERE [ID] = ?", conn);
        cmd.Parameters.Add("?", OleDbType.Integer).Value = id;
        using var r = cmd.ExecuteReader();
        Assert.True(r.Read());
        return Labor.Read(r);
    }

    /// <summary>Фактический объект, выбывший пользовательской операцией с номером <paramref name="number"/> последнего блока.</summary>
    private int DepartedInLastBlock(int number)
    {
        using var conn = Open();
        using var cmd = new OleDbCommand(
            "SELECT TOP 1 o.[ID] FROM ((([Объекты] o INNER JOIN [Группы] g ON g.[Объект] = o.[ID]) "
            + "INNER JOIN [Фаза] f ON g.[Фаза] = f.[ID]) INNER JOIN [Операции] op ON f.[Операция] = op.[ID]) "
            + $"WHERE op.[Блок] = (SELECT MAX([ID]) FROM [Операционные блоки]) AND f.[Расход] = True AND op.[Номер операции] = {number} "
            + "AND op.[Создание] = 0 AND (o.[Плановый] = False OR o.[Плановый] IS NULL)", conn);
        return Convert.ToInt32(cmd.ExecuteScalar());
    }

    /// <summary>Вещь с Пв 10 и Ов 4 (Пв – добавлением, Ов – правкой в «Изменить»).</summary>
    private int Thing(string name, int? subject = null)
    {
        var owner = subject ?? _db.Me;
        _db.Repo.AddObjectsWithMerge(owner, null, M, new[] { new ObjectAddData(Ref(name), M, 1, null, null) }, NoValues, NoValues);
        var at = M.AddMinutes(1);
        _db.Repo.ModifyObjects(new[] { new ModifyObjectInput(Fact(name, owner).Id, 1, null, null, Labor: new Labor(10d, 4d)) },
            at, at, null, NoValues, NoValues, NoValues);
        var id = Fact(name, owner).Id;
        Assert.Equal(new Labor(10d, 4d), LaborOf(id));
        return id;
    }

    private ExchangeSideInput Side(DateTime op) => new(_reg, op, null, NoValues, NoValues, NoValues);

    private static void Same(Labor expected, Labor actual)
    {
        Assert.Equal(expected.Consumed, actual.Consumed, 4);
        Assert.Equal(expected.Spent, actual.Spent, 4);
    }

    [Fact]
    public void а_Изменить_будущим_моментом_копия_без_Пв_и_Ов()
    {
        var id = Thing("Стол");
        _db.Repo.ModifyObjects(new[] { new ModifyObjectInput(id, 1, null, null) }, _reg, Term, null, NoValues, NoValues, NoValues);

        Same(Labor.Zero, PlusPlan("Стол").Labor);
        Same(new Labor(10d, 4d), Fact("Стол").Labor);
    }

    [Fact]
    public void б_Своему_сразу_Пв_и_Ов_целиком()
    {
        var maria = _db.AddSubject("Мария", own: true);
        var id = Thing("Стол");
        _db.Repo.ExchangeObjects(_db.Me, maria, new[] { new MergePartInput(id, true, null, null, null) },
            Array.Empty<MergePartInput>(), Side(_reg), Side(_reg), 11);

        Same(new Labor(10d, 4d), Fact("Стол", maria).Labor);
    }

    [Fact]
    public void в_Своему_планово_актуализирует_отдающий()
    {
        var maria = _db.AddSubject("Мария", own: true);
        var id = Thing("Стол");
        _db.Repo.ExchangePlanned(_db.Me, maria, new[] { new MergePartInput(id, true, null, null, null) },
            Array.Empty<MergePartInput>(), Side(Term), Side(Term), 11);
        Same(Labor.Zero, PlusPlan("Стол", maria).Labor);   // в момент сделки ничего не переносится

        _db.Repo.ActualizeNegativePlan(MinusPlan("Стол").Id, out _, operationTime: _reg);

        Same(new Labor(10d, 4d), Fact("Стол", maria).Labor);
        Assert.Empty(Live("Стол"));
    }

    [Fact]
    public void г_Своему_планово_актуализирует_получатель()
    {
        var maria = _db.AddSubject("Мария", own: true);
        var id = Thing("Стол");
        _db.Repo.ExchangePlanned(_db.Me, maria, new[] { new MergePartInput(id, true, null, null, null) },
            Array.Empty<MergePartInput>(), Side(Term), Side(Term), 11);

        _db.Repo.ActualizeObjectsEdited(new[] { new MergePartInput(PlusPlan("Стол", maria).Id, true, null, null, null) },
            _reg, _reg, null, NoValues, NoValues, maria);

        Same(new Labor(10d, 4d), Fact("Стол", maria).Labor);
    }

    /// <summary>Передача своему ПО НАЗВАНИЯМ будущим моментом (ExchangePlannedByNames): вещь находится по названию через резерв.</summary>
    private int ByNamesToOwn()
    {
        var maria = _db.AddSubject("Мария", own: true);
        Thing("Стол");
        _db.Repo.ExchangePlannedByNames(_db.Me, maria, new[] { new PlannedExchangeItem("Стол", Measures.Qty.Code, 1m) },
            Array.Empty<PlannedExchangeItem>(), Side(Term), Side(Term), 11);
        Same(Labor.Zero, PlusPlan("Стол", maria).Labor);   // в момент сделки ничего не переносится
        return maria;
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void г1_Своему_по_названиям_планово_актуализирует_отдающий(bool reserve)
    {
        using var reserveSetting = TestBase.Reserve(reserve);
        var maria = ByNamesToOwn();

        _db.Repo.ActualizeNegativePlan(MinusPlan("Стол").Id, out _, operationTime: _reg);

        Same(new Labor(10d, 4d), Fact("Стол", maria).Labor);
        Assert.Empty(Live("Стол"));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void г1б_Своему_по_названиям_планово_актуализирует_получатель(bool reserve)
    {
        using var reserveSetting = TestBase.Reserve(reserve);
        var maria = ByNamesToOwn();

        _db.Repo.ActualizeObjectsEdited(new[] { new MergePartInput(PlusPlan("Стол", maria).Id, true, null, null, null) },
            _reg, _reg, null, NoValues, NoValues, maria);

        Same(new Labor(10d, 4d), Fact("Стол", maria).Labor);
        Assert.Empty(Live("Стол"));
    }

    [Fact]
    public void г2_Своему_отданный_план_переходит_на_его_план_целиком()
    {
        var maria = _db.AddSubject("Мария", own: true);
        _db.Repo.AddObjectsWithMerge(_db.Me, null, _reg, new[] { new ObjectAddData(Ref("Шкаф"), Term, 1, null, null, WorkTime: 7d) },
            NoValues, NoValues);
        Same(new Labor(7d, 0d), PlusPlan("Шкаф").Labor);

        _db.Repo.ExchangePlanned(_db.Me, maria, new[] { new MergePartInput(PlusPlan("Шкаф").Id, true, null, null, null) },
            Array.Empty<MergePartInput>(), Side(Term), Side(Term), 11);

        Same(new Labor(7d, 0d), PlusPlan("Шкаф", maria).Labor);
    }

    [Fact]
    public void д_Отданный_в_обмене_план_передаёт_Труд_полученному()
    {
        var petr = _db.AddSubject("Пётр");
        _db.Repo.SetObjectCurrency("Рубль", UserSettings.Current.MainCurrency);
        _db.Repo.AddObjectsWithMerge(_db.Me, null, _reg, new[] { new ObjectAddData(Ref("Шкаф"), Term, 1, null, null, WorkTime: 7d) },
            NoValues, NoValues);
        _db.Repo.AddObjectsWithMerge(petr, null, M, new[] { new ObjectAddData(Ref("Рубль"), M, null, null, 100m) }, NoValues, NoValues);

        _db.Repo.ExchangePlanned(_db.Me, petr,
            new[] { new MergePartInput(PlusPlan("Шкаф").Id, true, null, null, null) },
            new[] { new MergePartInput(Fact("Рубль", petr).Id, true, null, null, null) },
            Side(Term), Side(Term), 12, UserSettings.Current.MainCurrency);

        Same(new Labor(7d, 0d), PlusPlan("Рубль").Labor);
    }

    [Fact]
    public void е_Актуализировать_положительный_с_работой_на_создаваемый_факт()
    {
        _db.Repo.AddObjectsWithMerge(_db.Me, null, _reg, new[] { new ObjectAddData(Ref("Шкаф"), Term, 1, null, null) }, NoValues, NoValues);
        var spentBefore = Fact("Я сам").Labor.Spent;

        _db.Repo.ActualizeObjectsEdited(new[] { new MergePartInput(PlusPlan("Шкаф").Id, true, null, null, null) },
            _reg, _reg, null, NoValues, NoValues, _db.Me, addedWork: 3d);

        Same(new Labor(3d, 0d), Fact("Шкаф").Labor);
        Assert.Equal(spentBefore + 3d, Fact("Я сам").Labor.Spent, 4);
    }

    [Fact]
    public void ж_Актуализировать_отрицательный_с_работой_на_списываемый_факт()
    {
        var id = Thing("Стол");
        _db.Repo.DeleteObjectParts(new[] { new MergePartInput(id, true, null, null, null) }, _reg, Term, null, NoValues, NoValues);
        var spentBefore = Fact("Я сам").Labor.Spent;

        _db.Repo.ActualizeNegativePlan(MinusPlan("Стол").Id, out _, operationTime: _reg, addedWork: 2d);

        Assert.Empty(Live("Стол"));
        Same(new Labor(12d, 4d), LaborOf(DepartedInLastBlock(10)));
        Assert.Equal(spentBefore + 2d, Fact("Я сам").Labor.Spent, 4);
    }

    [Fact]
    public void з_Удалить_с_работой_на_удаляемый_объект()
    {
        var id = Thing("Стол");
        var spentBefore = Fact("Я сам").Labor.Spent;

        _db.Repo.DeleteObjectParts(new[] { new MergePartInput(id, true, null, null, null) }, _reg, _reg, null, NoValues, NoValues,
            addedWork: 2d);

        Assert.Empty(Live("Стол"));
        Same(new Labor(12d, 4d), LaborOf(DepartedInLastBlock(14)));
        Assert.Equal(spentBefore + 2d, Fact("Я сам").Labor.Spent, 4);
    }

    [Fact]
    public void и_Удалить_будущим_моментом_работы_не_пишет()
    {
        var id = Thing("Стол");
        _db.Repo.DeleteObjectParts(new[] { new MergePartInput(id, true, null, null, null) }, _reg, Term, null, NoValues, NoValues,
            addedWork: 2d);

        Same(new Labor(10d, 4d), Fact("Стол").Labor);
        // Будущая работа хранится на плане; факт и отработанное время орудия пока не меняются.
        Same(new Labor(2d, 0d), MinusPlan("Стол").Labor);
    }
}
