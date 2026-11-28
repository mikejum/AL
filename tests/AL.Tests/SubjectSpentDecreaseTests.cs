using AL.Data;
using Xunit;

namespace AL.Tests;

/// <summary>
/// ТЕСТ 196 (решения пользователя, 09.10.2026; переписан 10.10.2026 под Труд): объект-субъект ПОЛУЧАЕТ Труд выбывшего
/// а) при «Потребить» – свой субъект и работник: Труд потреблённого (взятой части; «я съел помидор с Труд = 4 – моё Труд выросло на 4»);
/// б) при выплате зарплаты («Выполнить работу») – работник: Труд выплаченных денег (доля по сумме).
/// Труд со знаком; перенос – служебным «Изменить» в том же блоке. Работа субъекта – минусом.
/// </summary>
[Collection("Настройки программы")]
public sealed class SubjectSpentDecreaseTests : IDisposable
{
    private readonly TestBase _db = new();

    public SubjectSpentDecreaseTests() => _db.Repo.EnsureSelfSubjectObject();

    public void Dispose() => _db.Dispose();

    private static readonly IReadOnlyList<PhaseValueData> NoValues = Array.Empty<PhaseValueData>();
    private static readonly DateTime M = new(2026, 1, 1, 10, 0, 0);

    private int Ref(string name)
        => _db.Repo.FindId("Справочник объектов", "Название", name) is { } f
            ? Convert.ToInt32(f)
            : _db.Repo.InsertReturningId("Справочник объектов", new Dictionary<string, object?> { ["Название"] = name });

    private MergeObjectInfo One(string name)
        => _db.Repo.GetObjectsInfo(_db.LiveObjectIds()).Single(i => i.Name.Trim() == name);

    /// <summary>Номера операций последнего блока (служебные – с пометкой «*»).</summary>
    private List<string> LastBlockOps()
    {
        using var conn = new OleDbConnection(_db.ConnectionString);
        conn.Open();
        using var cmd = new OleDbCommand(
            "SELECT [Номер операции], [Создание] FROM [Операции] WHERE [Блок] = (SELECT MAX([ID]) FROM [Операционные блоки]) ORDER BY [ID]", conn);
        using var r = cmd.ExecuteReader();
        var list = new List<string>();
        while (r.Read())
        {
            list.Add(r[0] + (r[1] is not DBNull && Convert.ToInt32(r[1]) == 1 ? "*" : string.Empty));
        }

        return list;
    }

    [Fact]
    public void а_Потребить_Труд_потреблённого_потребителю()
    {
        var worker = _db.AddSubject("Иван", SubjectSide.WorkerTab);
        _db.Repo.EnsureSubjectObject(worker, M);
        // «Хлеб» 2 шт. с Труд 10: «Работа выполнена» «Добавить» – «Я сам» −10.
        _db.Repo.AddObjectsWithMerge(_db.Me, null, M, new[] { new ObjectAddData(Ref("Хлеб"), M, 2, null, null, WorkTime: 10d) },
            NoValues, NoValues);
        Assert.Equal(-10d, One("Я сам").WorkTime);

        // «Я сам» потребил одну штуку из двух (Труд 5) – его Труд −10 + 5.
        var at = M.AddHours(1);
        _db.Repo.ConsumeObjects(_db.Me, new[] { new MergePartInput(One("Хлеб").Id, false, 1, null, null) }, at, at, null, NoValues, NoValues);
        Assert.Equal(-5d, One("Я сам").WorkTime);
        Assert.Equal(5d, One("Хлеб").WorkTime);
        Assert.Contains("34*", LastBlockOps());   // акт «Начислить труд» – в блоке потребления (16.10.2026)
        Assert.Contains(Consumption.Operation.ToString(), LastBlockOps());

        // Работник потребил остаток (Труд 5), сам не отработал ничего – его Труд +5.
        _db.Repo.ConsumeObjects(worker, new[] { new MergePartInput(One("Хлеб").Id, true, null, null, null) }, at.AddHours(1), at.AddHours(1),
            null, NoValues, NoValues);
        Assert.Equal(5d, One("Иван").WorkTime);
        Assert.Equal(-5d, One("Я сам").WorkTime);
    }

    [Fact]
    public void б_Зарплата_Труд_денег_работнику()
    {
        var worker = _db.AddSubject("Иван", SubjectSide.WorkerTab);
        _db.Repo.EnsureSubjectObject(worker, M);
        _db.Repo.SetObjectCurrency("Рубль", AL.Services.UserSettings.Current.MainCurrency);
        // 1000 руб. с Рв 50: выплата 100 руб. несёт Рв 5.
        _db.Repo.AddObjectsWithMerge(_db.Me, null, M, new[] { new ObjectAddData(Ref("Рубль"), M, null, null, 1000m, WorkTime: 50d) },
            NoValues, NoValues);
        _db.Repo.AddObjectsWithMerge(_db.Me, null, M, new[] { new ObjectAddData(Ref("Стул"), M, 1, null, null) }, NoValues, NoValues);

        var at = M.AddHours(1);
        _db.Repo.PerformWork(new WorkDoneInput(_db.Me, new[] { new WorkToolInput(One("Иван").Id, 3d) },
                new[] { One("Стул").Id }, new[] { new WorkPayment(worker, One("Рубль").Id, 100m) },
                new ExchangeSideInput(at, at, null, NoValues, NoValues, NoValues), at),
            new[] { 3d });

        Assert.Equal(900m, One("Рубль").Amounts.Sum);
        Assert.Equal(45d, One("Рубль").WorkTime);
        Assert.Equal(-3d + 5d, One("Иван").WorkTime);   // отработал 3 (−3), получил с деньгами 5
        Assert.DoesNotContain("9*", LastBlockOps());   // с 16.10.2026 – актом «Начислить труд» (тест 321)
        Assert.Contains("34*", LastBlockOps());
    }

    private IReadOnlyList<MergeObjectInfo> Live(string name)
        => _db.Repo.GetObjectsInfo(_db.LiveObjectIds()).Where(i => i.Name.Trim() == name).ToList();

    [Fact]
    public void в_Плановое_потребление_Труд_при_актуализации()
    {
        var worker = _db.AddSubject("Иван", SubjectSide.WorkerTab);
        _db.Repo.EnsureSubjectObject(worker, M);
        _db.Repo.AddObjectsWithMerge(_db.Me, null, M, new[] { new ObjectAddData(Ref("Кефир"), M, 3, null, null, WorkTime: 9d) },
            NoValues, NoValues);
        var reg = M.AddHours(1);
        _db.Repo.ConsumeObjects(worker, new[] { new MergePartInput(Live("Кефир").Single().Id, false, 2, null, null) },
            reg, reg.AddDays(3), null, NoValues, NoValues);
        Assert.Equal(0d, One("Иван").WorkTime);   // план – Труд ещё не тронуто

        var negative = Live("Кефир").Single(i => i.Planned);
        _db.Repo.ActualizeNegativePlan(negative.Id, out _, operationTime: AL.Services.AppClock.Now);
        Assert.Equal(6d, One("Иван").WorkTime);   // потреблены 2 шт. из 3 с Труд 9 – Труд 6
        Assert.Contains("34*", LastBlockOps());
    }

    [Fact]
    public void г_Плановая_зарплата_Труд_при_актуализации_и_частями()
    {
        var worker = _db.AddSubject("Иван", SubjectSide.WorkerTab);
        _db.Repo.EnsureSubjectObject(worker, M);
        _db.Repo.SetObjectCurrency("Рубль", AL.Services.UserSettings.Current.MainCurrency);
        _db.Repo.AddObjectsWithMerge(_db.Me, null, M, new[] { new ObjectAddData(Ref("Рубль"), M, null, null, 1000m, WorkTime: 50d) },
            NoValues, NoValues);
        _db.Repo.AddObjectsWithMerge(_db.Me, null, M, new[] { new ObjectAddData(Ref("Стул"), M, 1, null, null) }, NoValues, NoValues);

        // Выплата 100 руб. будущим моментом – обязательство; Труд работника – только его работа (минус).
        var at = M.AddHours(1);
        using (TestBase.Reserve(false))
        {
            _db.Repo.PerformWork(new WorkDoneInput(_db.Me, new[] { new WorkToolInput(One("Иван").Id, 3d) },
                    new[] { One("Стул").Id }, new[] { new WorkPayment(worker, Live("Рубль").Single().Id, 100m) },
                    new ExchangeSideInput(at, at.AddDays(3), null, NoValues, NoValues, NoValues), at),
                new[] { 3d });
        }

        Assert.Equal(-3d, One("Иван").WorkTime);

        // Сначала 40 руб. (Труд 2), затем остаток 60 (Труд 3; остаток плана – из частичной актуализации).
        var obligation = Live("Рубль").Single(i => i.Planned);
        Assert.True(_db.Repo.ActualizeNegativePlan(obligation.Id, out _, requestedAmount: 40m, operationTime: AL.Services.AppClock.Now));
        Assert.Equal(-1d, One("Иван").WorkTime);
        var rest = Live("Рубль").Single(i => i.Planned);
        _db.Repo.ActualizeNegativePlan(rest.Id, out _, operationTime: AL.Services.AppClock.Now);
        Assert.Equal(2d, One("Иван").WorkTime);    }

    /// <summary>
    /// ТЕСТ 279 (решение пользователя, 15.10.2026): потреблённая вещь перед выбытием отдаёт Труд – он записывается в её Ов, выбывает
    /// она с Труд = 0; «Удалить» не пишет ничего – удалённая вещь уходит со своим Трудом. По выбывшим видно, что потреблено с пользой,
    /// а что выброшено.
    /// </summary>
    [Fact]
    public void в_Тест279_потреблённое_с_Труд_0_удалённое_со_своим()
    {
        _db.Repo.AddObjectsWithMerge(_db.Me, null, M, new[] { new ObjectAddData(Ref("Яблоко"), M, 1, null, null, WorkTime: 4d) },
            NoValues, NoValues);
        _db.Repo.AddObjectsWithMerge(_db.Me, null, M, new[] { new ObjectAddData(Ref("Груша"), M, 1, null, null, WorkTime: 3d) },
            NoValues, NoValues);
        var meBefore = One("Я сам").WorkTime ?? 0d;

        var at = M.AddHours(1);
        _db.Repo.ConsumeObjects(_db.Me, new[] { new MergePartInput(One("Яблоко").Id, true, null, null, null) }, at, at, null, NoValues, NoValues);
        Assert.Equal(meBefore + 4d, One("Я сам").WorkTime);
        var apple = Departed("Яблоко");
        Assert.Equal(0d, apple.Work);          // потреблено с пользой
        Assert.Equal(4d, apple.Spent);         // Труд записан в Ов
        Assert.Contains("34*", LastBlockOps());

        _db.Repo.DeleteObjectParts(new[] { new MergePartInput(One("Груша").Id, true, null, null, null) },
            at.AddHours(1), at.AddHours(1), null, NoValues, NoValues);
        var pear = Departed("Груша");
        Assert.Equal(3d, pear.Work);           // выброшено со своим Трудом
        Assert.DoesNotContain("34*", LastBlockOps());
    }

    /// <summary>ТЕСТ 310 (решение пользователя, 16.10.2026): потребителю переходит только положительный Труд (Пв > Ов).</summary>
    [Fact]
    public void д_Тест310_отрицательный_Труд_потребителю_не_переходит()
    {
        _db.Repo.AddObjectsWithMerge(_db.Me, null, M, new[] { new ObjectAddData(Ref("Пила"), M, 1, null, null) }, NoValues, NoValues);
        var saw = One("Пила");
        var t1 = M.AddMinutes(10);
        _db.Repo.ModifyObjects(new[] { new ModifyObjectInput(saw.Id, 1, null, null, Name: "Пила", WorkTime: -2d) },
            t1, t1, null, NoValues, NoValues, NoValues);
        Assert.Equal(-2d, One("Пила").WorkTime);
        var meBefore = One("Я сам").WorkTime ?? 0d;

        var at = M.AddHours(1);
        _db.Repo.ConsumeObjects(_db.Me, new[] { new MergePartInput(One("Пила").Id, true, null, null, null) }, at, at, null, NoValues, NoValues);
        Assert.Equal(meBefore, One("Я сам").WorkTime ?? 0d);
        Assert.Equal(-2d, Departed("Пила").Work);   // ушла со своим Трудом
        Assert.DoesNotContain("34*", LastBlockOps());
    }

    /// <summary>
    /// ТЕСТ 311 (решение пользователя, 16.10.2026): работник получил безвозмездно («Передать» без встречного) – как потребление: Труд
    /// переданного (положительный) – в его Ов, уходит с Труд = 0, работник получает тот же Труд. Чужому – как прежде.
    /// </summary>
    [Fact]
    public void е_Тест311_подарок_работнику_как_потребление()
    {
        var worker = _db.AddSubject("Иван", SubjectSide.WorkerTab);
        _db.Repo.EnsureSubjectObject(worker, M);
        var stranger = _db.AddSubject("Пётр");
        _db.Repo.AddObjectsWithMerge(_db.Me, null, M, new[] { new ObjectAddData(Ref("Торт"), M, 1, null, null, WorkTime: 4d) },
            NoValues, NoValues);
        _db.Repo.AddObjectsWithMerge(_db.Me, null, M, new[] { new ObjectAddData(Ref("Пирог"), M, 1, null, null, WorkTime: 3d) },
            NoValues, NoValues);

        var at = M.AddHours(1);
        var side = new ExchangeSideInput(at, at, null, NoValues, NoValues, NoValues);
        _db.Repo.ExchangeObjects(_db.Me, worker, new[] { new MergePartInput(One("Торт").Id, true, null, null, null) },
            Array.Empty<MergePartInput>(), side, side, 11);
        Assert.Equal(4d, One("Иван").WorkTime);
        var cake = Departed("Торт");
        Assert.Equal(0d, cake.Work);
        Assert.Equal(4d, cake.Spent);

        var at2 = at.AddHours(1);
        var side2 = new ExchangeSideInput(at2, at2, null, NoValues, NoValues, NoValues);
        _db.Repo.ExchangeObjects(_db.Me, stranger, new[] { new MergePartInput(One("Пирог").Id, true, null, null, null) },
            Array.Empty<MergePartInput>(), side2, side2, 11);
        Assert.Equal(3d, Departed("Пирог").Work);   // чужому – со своим Трудом
        Assert.Equal(4d, One("Иван").WorkTime);
        Assert.DoesNotContain("34*", LastBlockOps());
    }

    /// <summary>ТЕСТ 311 (продолжение): плановая передача работнику без встречного – то же при актуализации.</summary>
    [Fact]
    public void ж_Тест311_плановый_подарок_работнику_при_актуализации()
    {
        var worker = _db.AddSubject("Иван", SubjectSide.WorkerTab);
        _db.Repo.EnsureSubjectObject(worker, M);
        _db.Repo.AddObjectsWithMerge(_db.Me, null, M, new[] { new ObjectAddData(Ref("Торт"), M, 1, null, null, WorkTime: 4d) },
            NoValues, NoValues);

        var reg = M.AddHours(1);
        var side = new ExchangeSideInput(reg, reg.AddDays(3), null, NoValues, NoValues, NoValues);
        _db.Repo.ExchangePlanned(_db.Me, worker, new[] { new MergePartInput(Live("Торт").Single(i => !i.Planned).Id, true, null, null, null) },
            Array.Empty<MergePartInput>(), side, side, 11);
        Assert.Equal(0d, One("Иван").WorkTime ?? 0d);

        var negative = Live("Торт").Single(i => i.Planned);
        _db.Repo.ActualizeNegativePlan(negative.Id, out _, operationTime: AL.Services.AppClock.Now);
        Assert.Equal(4d, One("Иван").WorkTime);
        Assert.Contains("34*", LastBlockOps());
    }

    /// <summary>Труд и Ов последнего выбывшего объекта названия.</summary>
    private (double Work, double Spent) Departed(string name)
    {
        using var conn = new OleDbConnection(_db.ConnectionString);
        conn.Open();
        using var cmd = new OleDbCommand(
            $"SELECT TOP 1 o.[{WorkTimeRule.Column}], o.[{Labor.SpentColumn}] FROM [Объекты] AS o INNER JOIN [Справочник объектов] AS c "
            + "ON o.[Объект] = c.[ID] WHERE c.[Название] = ? AND o.[Дата выбытия] IS NOT NULL ORDER BY o.[ID] DESC", conn);
        cmd.Parameters.AddWithValue("?", name);
        using var r = cmd.ExecuteReader();
        Assert.True(r.Read());
        return (r[0] is DBNull ? 0d : Convert.ToDouble(r[0]), r[1] is DBNull ? 0d : Convert.ToDouble(r[1]));
    }
}
