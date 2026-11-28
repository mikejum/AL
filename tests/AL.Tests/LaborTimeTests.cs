using System.Data.OleDb;
using AL.Data;
using Xunit;

namespace AL.Tests;

/// <summary>
/// ТЕСТ 180 (задание пользователя, 08.10.2026; переписан 10.10.2026 под ТРУДОВОЕ ВРЕМЯ): одно поле «Трудовое время» (Труд) в
/// «Объектах» вместо прежних Рв и Ов, СО ЗНАКОМ (у орудия – минус). Правится в «Изменить» (и в минус), а при операциях
/// переходит прежним порядком: сумма при соединении (противоположные зачитываются), доля при разделении. В ОБМЕНЕ Труд
/// отданного ложится на полученное (купили помидоры за деньги с 5 ч и вписали 1 ч «Работы выполнена» – на помидорах 6 ч).
/// Прежняя схема базы («Рабочее время», «Отработанное время») переводится при открытии (EnsureLaborColumn).
/// </summary>
public sealed class LaborTimeTests : IDisposable
{
    private readonly TestBase _db = new();

    public void Dispose() => _db.Dispose();

    private static readonly IReadOnlyList<PhaseValueData> NoValues = Array.Empty<PhaseValueData>();

    private static readonly DateTime M = new(2026, 1, 1, 10, 0, 0);

    /// <summary>Завести название (с ценой либо без) и вернуть его ключ.</summary>
    private int Name(string name, decimal? price = null)
    {
        var values = new Dictionary<string, object?> { ["Название"] = name };
        if (price is decimal p)
        {
            values[PriceCatalog.Price] = p;
        }

        return Convert.ToInt32(_db.Repo.InsertReturningId("Справочник объектов", values));
    }

    private void Add(int nameRef, int qty, DateTime? at = null, double? work = null)
        => _db.Repo.AddObjectsWithMerge(_db.Me, null, at ?? M,
            new[] { new ObjectAddData(nameRef, at ?? M, qty, null, null, WorkTime: work) }, NoValues, NoValues);

    private IReadOnlyList<MergeObjectInfo> Live(string name)
        => _db.Repo.GetObjectsInfo(_db.LiveObjectIds()).Where(i => i.Name.Trim() == name).ToList();

    private OleDbConnection Open()
    {
        var conn = new OleDbConnection(_db.ConnectionString);
        conn.Open();
        return conn;
    }

    private double Work(int objectId)
    {
        using var conn = Open();
        using var cmd = new OleDbCommand($"SELECT [{WorkTimeRule.Column}] FROM [Объекты] WHERE [ID] = ?", conn);
        cmd.Parameters.Add("?", OleDbType.Integer).Value = objectId;
        return cmd.ExecuteScalar() is { } v and not DBNull ? Convert.ToDouble(v) : 0d;
    }

    private double Column(int objectId, string column)
    {
        using var conn = Open();
        using var cmd = new OleDbCommand($"SELECT [{column}] FROM [Объекты] WHERE [ID] = ?", conn);
        cmd.Parameters.Add("?", OleDbType.Integer).Value = objectId;
        return cmd.ExecuteScalar() is { } v and not DBNull ? Convert.ToDouble(v) : 0d;
    }

    private DateTime _t = M;

    /// <summary>Вписать объекту Труд «Изменить» (как пользователь в «Станет»).</summary>
    private void SetWork(string name, double work)
    {
        _t = _t.AddMinutes(1);
        var info = Live(name).Single();
        _db.Repo.ModifyObjects(new[]
            {
                new ModifyObjectInput(info.Id, info.Amounts.Qty, info.Amounts.Mass, info.Amounts.Sum, Name: name, WorkTime: work)
            },
            _t, _t, null, NoValues, NoValues, NoValues);
    }

    [Fact]
    public void а_Добавить_Труд_от_цены_не_зависит()
    {
        Add(Name("Стул", 150m), 4, work: 5d);

        var chair = Live("Стул").Single();
        Assert.Equal(5d, Work(chair.Id));
        Assert.Equal(5d, chair.WorkTime);
    }

    [Fact]
    public void б_Изменить_вписывает_отрицательное_Труд()
    {
        Add(Name("Пила"), 1);
        SetWork("Пила", -3.25d);

        Assert.Equal(-3.25d, Work(Live("Пила").Single().Id));
    }

    [Fact]
    public void в_Авто_соединение_зачитывает_противоположные()
    {
        var chair = Name("Стул");
        Add(chair, 2);
        SetWork("Стул", -7d);
        Add(chair, 3, M.AddHours(1), work: 9d);

        var heap = Live("Стул").Single();
        Assert.Equal(5, heap.Amounts.Qty);
        Assert.Equal(2d, Work(heap.Id));
    }

    [Fact]
    public void г_Разделить_делит_отрицательное_Труд_долями()
    {
        Add(Name("Стул"), 4);
        SetWork("Стул", -8d);
        _db.Repo.SplitObjectElementary(Live("Стул").Single().Id,
            new[] { new SplitPartInput("Стул", 3, null, null), new SplitPartInput("Стульчик", 1, null, null) },
            _t.AddMinutes(1), _t.AddMinutes(1), null, NoValues, NoValues, NoValues, byCount: true);

        Assert.Equal(-6d, Work(Live("Стул").Single().Id));
        Assert.Equal(-2d, Work(Live("Стульчик").Single().Id));
    }

    [Fact]
    public void д_Собрать_складывает_Труд_со_знаком()
    {
        Add(Name("Доска"), 3);
        Add(Name("Болт"), 5);
        SetWork("Доска", 4d);
        SetWork("Болт", -1.5d);
        _db.Repo.MergeObjectParts(
            new[]
            {
                new MergePartInput(Live("Доска").Single().Id, true, null, null, null),
                new MergePartInput(Live("Болт").Single().Id, true, null, null, null)
            },
            _t.AddMinutes(1), _t.AddMinutes(1), "Ящик", new Dictionary<string, object?>(), null, NoValues, NoValues, NoValues,
            mix: false, newSum: null, newQty: 1, newMass: null);

        Assert.Equal(2.5d, Work(Live("Ящик").Single().Id));
    }

    [Fact]
    public void е_Изменить_без_правки_переносит_Труд()
    {
        Add(Name("Стол"), 1);
        SetWork("Стол", 250d);

        _t = _t.AddMinutes(1);
        _db.Repo.ModifyObjects(new[] { new ModifyObjectInput(Live("Стол").Single().Id, 1, null, null, Name: "Стол") },
            _t, _t, null, NoValues, NoValues, NoValues);
        Assert.Equal(250d, Work(Live("Стол").Single().Id));
    }

    [Fact]
    public void ж_Обмен_с_чужим_Труд_отданного_на_полученное()
    {
        var petr = _db.AddSubject("Пётр");
        var rub = Name("Рубль");
        _db.Repo.SetObjectCurrency("Рубль", AL.Services.UserSettings.Current.MainCurrency);
        _db.Repo.AddObjectsWithMerge(_db.Me, null, M,
            new[] { new ObjectAddData(rub, M, null, null, 100m, WorkTime: 5d) }, NoValues, NoValues);
        Name("Помидоры");

        var at = _t.AddMinutes(1);
        var side = new ExchangeSideInput(at, at, null, NoValues, NoValues, NoValues);
        _db.Repo.StageReceivedWork(_db.Me, 1d);   // «Работа выполнена» обмена – 1 ч
        _db.Repo.ExchangeWithoutSync(_db.Me, petr,
            new[] { new MergePartInput(Live("Рубль").Single().Id, true, null, null, null) }, side,
            new[] { new PlannedExchangeItem("Помидоры", 1, 3m) }, side);

        Assert.Equal(6d, Work(Live("Помидоры").Single().Id));
        Assert.Empty(Live("Рубль"));
    }

    [Fact]
    public void з_Получить_без_отдачи_приходит_без_труда()
    {
        var petr = _db.AddSubject("Пётр");
        Name("Доска", 20m);
        var side = new ExchangeSideInput(M, M, null, NoValues, NoValues, NoValues);
        _db.Repo.ReceiveObjects(_db.Me, petr, new[] { new PlannedExchangeItem("Доска", 0, 3m) }, side);

        Assert.Equal(0d, Work(Live("Доска").Single().Id));
    }
}
