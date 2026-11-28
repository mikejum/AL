using System.Data.OleDb;
using AL.Data;
using Xunit;

namespace AL.Tests;

/// <summary>
/// ТЕСТ 181 (задание пользователя, 08.10.2026, п. 4; переписан 10.10.2026 под Труд): время, вписанное в действии («Работа
/// выполнена», записи «Добавить»), – трудовое воздействие текущего субъекта: предмет получает плюс, объект-субъект – те же
/// часы МИНУСОМ в Труд служебным «Изменить» в том же блоке; на предмет труда – строка таблицы «Амортизация» (орудие –
/// объект-субъект).
/// </summary>
public sealed class LabourSpentTests : IDisposable
{
    private readonly TestBase _db = new();

    public LabourSpentTests() => _db.Repo.EnsureSelfSubjectObject();   // «Я сам» – объект (как при запуске программы)

    public void Dispose() => _db.Dispose();

    private static readonly IReadOnlyList<PhaseValueData> NoValues = Array.Empty<PhaseValueData>();

    private static readonly DateTime M = new(2026, 1, 1, 10, 0, 0);

    private OleDbConnection Open()
    {
        var conn = new OleDbConnection(_db.ConnectionString);
        conn.Open();
        return conn;
    }

    private int Name(string name)
        => Convert.ToInt32(_db.Repo.InsertReturningId("Справочник объектов", new Dictionary<string, object?> { ["Название"] = name }));

    private IReadOnlyList<MergeObjectInfo> Live(string name)
        => _db.Repo.GetObjectsInfo(_db.LiveObjectIds()).Where(i => i.Name.Trim() == name).ToList();

    /// <summary>Живой объект-субъект «Я сам» и его Труд.</summary>
    private (int Id, double Work) Self()
    {
        using var conn = Open();
        using var cmd = new OleDbCommand(
            $"SELECT o.[ID], o.[{WorkTimeRule.Column}] FROM [Объекты] AS o INNER JOIN [{ObjectTraits.Table}] AS so "
            + $"ON o.[Объект] = so.[ID] WHERE so.[{ObjectTraits.SubjectLink}] = ? AND o.[Дата выбытия] IS NULL", conn);
        cmd.Parameters.Add("?", OleDbType.Integer).Value = _db.Me;
        using var r = cmd.ExecuteReader();
        Assert.True(r.Read());
        return (Convert.ToInt32(r[0]), r[1] is null or DBNull ? 0d : Convert.ToDouble(r[1]));
    }

    /// <summary>Пары воздействия «орудие → предмет» (14.10.2026 – из «Операций»; прежде – таблица «Амортизация»).</summary>
    private List<(int Tool, int Target, double Work)> LogRows()
        => _db.Repo.GetLaborPairs().Select(p => (p.Tool, p.Target, p.Work)).ToList();

    [Fact]
    public void а_Добавить_минус_субъекту_плюс_предмету_и_строка_амортизации()
    {
        _db.Repo.AddObjectsWithMerge(_db.Me, null, M,
            new[] { new ObjectAddData(Name("Стул"), M, 2, null, null, WorkTime: 5d) }, NoValues, NoValues);

        var self = Self();
        Assert.Equal(-5d, self.Work);
        var chair = Live("Стул").Single();
        Assert.Equal(5d, chair.WorkTime);
        var row = Assert.Single(LogRows());
        Assert.Equal(self.Id, row.Tool);
        Assert.Equal(chair.Id, row.Target);
        Assert.Equal(5d, row.Work);
    }

    [Fact]
    public void б_Без_работы_субъект_не_трогается()
    {
        var before = Self();
        _db.Repo.AddObjectsWithMerge(_db.Me, null, M,
            new[] { new ObjectAddData(Name("Стул"), M, 2, null, null) }, NoValues, NoValues);

        Assert.Equal(before, Self());
        Assert.Empty(LogRows());
    }

    [Fact]
    public void в_Собрать_с_работой_выполнена()
    {
        _db.Repo.AddObjectsWithMerge(_db.Me, null, M,
            new[] { new ObjectAddData(Name("Доска"), M, 3, null, null), new ObjectAddData(Name("Болт"), M, 5, null, null) },
            NoValues, NoValues);
        var at = M.AddMinutes(1);
        _db.Repo.MergeObjectParts(
            new[]
            {
                new MergePartInput(Live("Доска").Single().Id, true, null, null, null),
                new MergePartInput(Live("Болт").Single().Id, true, null, null, null)
            },
            at, at, "Ящик", new Dictionary<string, object?>(), null, NoValues, NoValues, NoValues,
            mix: false, newSum: null, newQty: 1, newMass: null, addedWork: 2d);

        Assert.Equal(-2d, Self().Work);
        Assert.Equal(2d, Live("Ящик").Single().WorkTime);
    }

    [Fact]
    public void г_Обмен_час_юзера_минусом_пять_часов_денег_на_помидоры()
    {
        var petr = _db.AddSubject("Пётр");
        var rub = Name("Рубль");
        _db.Repo.SetObjectCurrency("Рубль", AL.Services.UserSettings.Current.MainCurrency);
        _db.Repo.AddObjectsWithMerge(_db.Me, null, M,
            new[] { new ObjectAddData(rub, M, null, null, 100m, WorkTime: 5d) }, NoValues, NoValues);
        Assert.Equal(-5d, Self().Work);   // 5 ч, вписанные при добавлении денег, – минус субъекту
        Name("Помидоры");

        var at = M.AddMinutes(1);
        var side = new ExchangeSideInput(at, at, null, NoValues, NoValues, NoValues);
        _db.Repo.StageReceivedWork(_db.Me, 1d);
        _db.Repo.ExchangeWithoutSync(_db.Me, petr,
            new[] { new MergePartInput(Live("Рубль").Single().Id, true, null, null, null) }, side,
            new[] { new PlannedExchangeItem("Помидоры", 1, 3m) }, side);

        Assert.Equal(6d, Live("Помидоры").Single().WorkTime);
        Assert.Equal(-6d, Self().Work);   // прежние 5 ч и 1 ч обмена
    }

    [Fact]
    public void д_Отмена_снимает_и_Труд_субъекта()
    {
        _db.Repo.AddObjectsWithMerge(_db.Me, null, M,
            new[] { new ObjectAddData(Name("Стул"), M, 2, null, null, WorkTime: 5d) }, NoValues, NoValues);
        var op = _db.Repo.ResolveUndoOperation(_db.Repo.FindCreatingOperationOf(Live("Стул").Single().Id)!.Value, out _);
        _db.Repo.UndoOperation(op, null, NoValues);

        Assert.Empty(Live("Стул"));
        Assert.Equal(0d, Self().Work);
    }
}
