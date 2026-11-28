using AL.Data;
using Xunit;

namespace AL.Tests;

/// <summary>
/// УТЕРЯ РЕЗЕРВА И НЕОБЯЗАТЕЛЬСТВО (тест 111, решения пользователя, 01.10.2026). Резерв под
/// необязательством – учёт износа орудия: пока вещь сохраняет название, резерв остаётся (изъятие
/// части уменьшает необязательство, «Разделить» делит его между частями); утеря – удаление вещи,
/// «Свободно», смена названия – удаляет необязательство (служебным «Удалить» в том же блоке).
/// Обязательство отдать не удаляется – освобождается. Отмена операции необязательство возвращает.
/// </summary>
[Collection("Настройки программы")]
public sealed class ReserveLossTests : IDisposable
{
    private readonly TestBase _db;
    private readonly DateTime _t0 = new(2026, 1, 1, 10, 0, 0);
    private int _step;
    private readonly bool _wasReserve = AL.Services.UserSettings.Current.ReserveEnabled;

    public ReserveLossTests()
    {
        _db = new TestBase();
        AL.Services.UserSettings.Current.ReserveEnabled = true;
    }

    public void Dispose()
    {
        AL.Services.UserSettings.Current.ReserveEnabled = _wasReserve;
        _db.Dispose();
    }

    private DateTime Moment() => _t0.AddMinutes(++_step);

    private static readonly IReadOnlyList<PhaseValueData> NoValues = Array.Empty<PhaseValueData>();

    private int CatalogRef(string name)
        => _db.Repo.FindId("Справочник объектов", "Название", name) is { } id
            ? Convert.ToInt32(id)
            : _db.Repo.InsertReturningId("Справочник объектов", new Dictionary<string, object?> { ["Название"] = name });

    private int Add(string name, int qty)
    {
        var moment = Moment();
        _db.Repo.AddObjectsWithMerge(_db.Me, null, moment,
            new[] { new ObjectAddData(CatalogRef(name), moment, qty, null, null) }, NoValues, NoValues);
        return _db.Repo.FindCurrentObjectsByName(_db.Me, name).Max();
    }

    /// <summary>Будущее «Удалить» целиком: вещь под необязательство.</summary>
    private int ReserveUnderNonObligation(string name, int qty)
    {
        var id = Add(name, qty);
        _db.Repo.DeleteObjectParts(new[] { new MergePartInput(id, true, null, null, null) },
            Moment(), _t0.AddDays(30), null, NoValues, NoValues);
        return Thing(name).Id;
    }

    private IReadOnlyList<MergeObjectInfo> LiveAll(string name)
        => _db.Repo.GetObjectsInfo(_db.LiveObjectIds()).Where(i => i.Name == name && i.SubjectId == _db.Me).ToList();

    private MergeObjectInfo Thing(string name) => LiveAll(name).Single(i => !i.Planned);

    private IReadOnlyList<MergeObjectInfo> Grounds(string name) => LiveAll(name).Where(i => i.Planned).ToList();

    private int LastBlock()
        => Convert.ToInt32(_db.Repo.Query("SELECT MAX([ID]) FROM [Операционные блоки]", Array.Empty<object?>()).Rows[0][0]);

    private int UserOperation(int block)
        => Convert.ToInt32(_db.Repo.Query(
            $"SELECT TOP 1 [ID] FROM [Операции] WHERE [Блок] = {block} AND [Создание] = 0",
            Array.Empty<object?>()).Rows[0][0]);

    [Fact]
    public void Изменение_связанного_основания_блокирует_исправление_даже_при_наличии_орудия()
    {
        var tool = ReserveUnderNonObligation("Станок", 10);
        var now = Moment();
        var block = _db.Repo.ModifyObjects(new[] { new ModifyObjectInput(tool, 10, null, null, WorkTime: 1d) },
            now, now, null, NoValues, NoValues, NoValues);
        var operation = UserOperation(block);
        var currentTool = Thing("Станок").Id;
        var ground = Assert.Single(Grounds("Станок"));
        Assert.Equal(9, _db.Repo.GetLatestOperationAction(operation));

        now = Moment();
        _db.Repo.ModifyObjects(new[] { new ModifyObjectInput(ground.Id, -10, null, null, WorkTime: 2d) },
            now, now, null, NoValues, NoValues, NoValues);

        Assert.Contains(currentTool, _db.LiveObjectIds()); // ссылка резерва меняется на месте
        Assert.Null(_db.Repo.GetLatestOperationAction(operation));
        var lastBlock = LastBlock();
        now = Moment();
        Assert.ThrowsAny<Exception>(() => _db.Repo.ModifyObjects(
            new[] { new ModifyObjectInput(tool, 10, null, null, WorkTime: 3d) },
            now, now, null, NoValues, NoValues, NoValues, replacesOperationId: operation));
        Assert.Equal(lastBlock, LastBlock());
        Assert.DoesNotContain(block, _db.Repo.GetUndoneOperationBlocks());
        Assert.Contains(currentTool, _db.LiveObjectIds());
    }

    [Theory]
    [InlineData("удалить")]
    [InlineData("часть")]
    [InlineData("изменить")]
    [InlineData("переименовать")]
    [InlineData("освободить")]
    [InlineData("актуализировать")]
    public void Исправление_с_отменой_восстанавливает_резерв_повторяется_и_отменяется(string action)
    {
        var tool = ReserveUnderNonObligation("Станок", 10);
        var ground = Assert.Single(Grounds("Станок"));

        void Write(bool initial, int? replaces)
        {
            var now = Moment();
            if (action is "удалить" or "часть")
                _db.Repo.DeleteObjectParts(new[] { new MergePartInput(tool,
                        initial && action == "удалить", initial ? 4 : 3, null, null) },
                    now, now, null, NoValues, NoValues, replacesOperationId: replaces);
            else if (action == "актуализировать")
                _db.Repo.ActualizeNegativePlan(ground.Id, out _, initial ? 10 : 3, now,
                    replacesOperationId: replaces);
            else
                _db.Repo.ModifyObjects(new[] { new ModifyObjectInput(tool, 10, null, null,
                        initial && action == "переименовать" ? "Новый станок" : null,
                        WorkTime: initial ? 1d : 2d, FreeReserve: initial && action == "освободить") },
                    now, now, null, NoValues, NoValues, NoValues, replacesOperationId: replaces);
        }

        Write(initial: true, null);
        for (var attempt = 0; attempt < 2; attempt++)
        {
            var oldBlock = LastBlock();
            Write(initial: false, UserOperation(oldBlock));
            Assert.Contains(oldBlock, _db.Repo.GetUndoneOperationBlocks());
            var thing = Thing("Станок");
            AssertRestoredReserve("Станок", thing.Id,
                action is "удалить" or "часть" or "актуализировать" ? 7 : 10);
            Assert.Empty(LiveAll("Новый станок"));
        }

        _db.Repo.UndoOperation(UserOperation(LastBlock()), null, NoValues, Moment());
        AssertRestoredReserve("Станок", tool, 10);
        Assert.Equal(ground.Id, Assert.Single(Grounds("Станок")).Id);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Ошибка_исправления_откатывает_отмену_и_историю_резерва(bool partial)
    {
        var tool = ReserveUnderNonObligation("Станок", 10);
        var now = Moment();
        _db.Repo.DeleteObjectParts(new[] { new MergePartInput(tool, !partial, 4, null, null) },
            now, now, null, NoValues, NoValues);
        var block = LastBlock();
        var operation = UserOperation(block);
        var before = LiveAll("Станок").Select(i => (i.Id, i.Quantity, i.ReserveKey)).ToArray();
        now = Moment();
        Assert.ThrowsAny<Exception>(() => _db.Repo.DeleteObjectParts(
            new[] { new MergePartInput(int.MaxValue, true, null, null, null) },
            now, now, null, NoValues, NoValues, replacesOperationId: operation));
        Assert.Equal(block, LastBlock());
        Assert.DoesNotContain(block, _db.Repo.GetUndoneOperationBlocks());
        Assert.Equal(before, LiveAll("Станок").Select(i => (i.Id, i.Quantity, i.ReserveKey)).ToArray());
        _db.Repo.UndoOperation(operation, null, NoValues, Moment());
        AssertRestoredReserve("Станок", tool, 10);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void Исправить_через_окно_сохраняет_резерв_при_замене_и_правке_текста(bool partial, bool changeAmount)
    {
        var tool = ReserveUnderNonObligation("Станок", 10);
        var now = Moment();
        _db.Repo.DeleteObjectParts(new[] { new MergePartInput(tool, !partial, 4, null, null) },
            now, now, null, NoValues, NoValues);
        var block = LastBlock();
        var operation = UserOperation(block);
        UiThread.Run(() =>
        {
            using var host = new MainHost(_db);
            var fix = new AL.ViewModels.FixOperationsViewModel(_db.Repo,
                new MainHost.StateStub { CurrentSubjectId = _db.Me }, host.Dialog, host.Shell);
            fix.FocusBlock(block);
            host.Shell.Answer = content =>
            {
                var editor = Assert.IsType<AL.ViewModels.DeleteOperationViewModel>(content);
                editor.Fields.Single(f => f.Name == "Комментарий").Value = "Исправленный комментарий";
                if (changeAmount)
                    Assert.Single(editor.BeforeRows).FieldOf(Measures.Qty).Value = "3";
                return editor.TryCommit();
            };
            Assert.True(fix.RunAction(), string.Join(" | ", host.Dialog.Messages));
        });
        Assert.Equal(changeAmount, _db.Repo.GetUndoneOperationBlocks().Contains(block));
        if (changeAmount || partial)
            AssertRestoredReserve("Станок", Thing("Станок").Id, changeAmount ? 7 : 6);
        else
            Assert.Empty(LiveAll("Станок"));
        if (!changeAmount)
            Assert.Equal("Исправленный комментарий", _db.Repo.GetOperationCorrection(operation).Comment);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Цепочка_отмен_возвращает_резерв_и_не_меняет_другую_пару(bool cascade)
    {
        var tool = ReserveUnderNonObligation("Станок", 10);
        var other = ReserveUnderNonObligation("Пресс", 2);
        var now = Moment();
        _db.Repo.DeleteObjectParts(new[] { new MergePartInput(tool, false, 3, null, null) },
            now, now, null, NoValues, NoValues);
        var firstOperation = UserOperation(LastBlock());
        now = Moment();
        _db.Repo.DeleteObjectParts(new[] { new MergePartInput(Thing("Станок").Id, true, null, null, null) },
            now, now, null, NoValues, NoValues);
        var secondOperation = UserOperation(LastBlock());

        if (cascade)
        {
            Assert.True(_db.Repo.CanCascadeUndo(firstOperation, out var reason, out var blocks), reason);
            _db.Repo.UndoOperation(firstOperation, null, NoValues, Moment(), blocks);
        }
        else
        {
            _db.Repo.UndoOperation(secondOperation, null, NoValues, Moment());
            _db.Repo.UndoOperation(firstOperation, null, NoValues, Moment());
        }

        AssertRestoredReserve("Станок", tool, 10);
        AssertRestoredReserve("Пресс", other, 2);
    }

    [Fact]
    public void Удаление_вещи_удаляет_необязательство_а_отмена_возвращает()
    {
        var tool = ReserveUnderNonObligation("Станок", 1);
        Assert.Single(Grounds("Станок"));

        var now = Moment();
        _db.Repo.DeleteObjectParts(new[] { new MergePartInput(tool, true, null, null, null) },
            now, now, null, NoValues, NoValues);
        Assert.Empty(LiveAll("Станок"));

        // Служебное «Удалить» в том же блоке.
        var block = LastBlock();
        var ops = _db.Repo.Query($"SELECT [Номер операции], [Создание] FROM [Операции] WHERE [Блок] = {block}",
            Array.Empty<object?>()).Rows.Cast<System.Data.DataRow>().ToList();
        Assert.Contains(ops, r => Convert.ToInt32(r[0]) == 14 && Convert.ToInt32(r[1]) == 1);

        // Отмена – вещь и необязательство вернулись.
        var userOp = Convert.ToInt32(_db.Repo.Query(
            $"SELECT TOP 1 [ID] FROM [Операции] WHERE [Блок] = {block} AND [Создание] = 0", Array.Empty<object?>()).Rows[0][0]);
        _db.Repo.UndoOperation(userOp, null, NoValues);
        Assert.Single(LiveAll("Станок"), i => !i.Planned);
        Assert.Single(Grounds("Станок"));
        AssertRestoredReserve("Станок", tool, 1);
    }

    private void AssertRestoredReserve(string name, int originalId, int quantity)
    {
        var thing = Thing(name);
        var ground = Assert.Single(Grounds(name));
        Assert.Equal(originalId, thing.Id);
        Assert.Equal(quantity, thing.Quantity);
        Assert.Equal(-quantity, ground.Quantity);
        Assert.True(thing.Reserved);
        Assert.Equal(ground.Id, thing.ReserveKey);
        Assert.Equal(thing.Id, ground.ReserveKey);
    }

    [Theory]
    [InlineData("часть")]
    [InlineData("изменить")]
    [InlineData("переименовать")]
    [InlineData("освободить")]
    [InlineData("разделить")]
    [InlineData("актуализировать")]
    [InlineData("отменить план")]
    public void Отмена_возвращает_исходную_пару_резерва(string action)
    {
        var tool = ReserveUnderNonObligation("Станок", 10);
        var ground = Assert.Single(Grounds("Станок"));
        var now = Moment();
        switch (action)
        {
            case "часть":
                _db.Repo.DeleteObjectParts(new[] { new MergePartInput(tool, false, 3, null, null) },
                    now, now, null, NoValues, NoValues);
                break;
            case "изменить":
            case "переименовать":
            case "освободить":
                _db.Repo.ModifyObjects(new[] { new ModifyObjectInput(tool, 10, null, null,
                    action == "переименовать" ? "Новый станок" : null,
                    WorkTime: 2d, FreeReserve: action == "освободить") },
                    now, now, null, NoValues, NoValues, NoValues);
                break;
            case "разделить":
                _db.Repo.SplitObjectElementary(tool,
                    new[] { new SplitPartInput("Станок", 4, null, null), new SplitPartInput("Станок", 6, null, null) },
                    now, now, null, NoValues, NoValues, NoValues, byCount: true);
                break;
            case "актуализировать":
                _db.Repo.ActualizeNegativePlan(ground.Id, out _, null, now);
                break;
            case "отменить план":
                _db.Repo.CancelNegativePlan(ground.Id, 4m, null);
                break;
        }

        var block = LastBlock();
        var operation = Convert.ToInt32(_db.Repo.Query(
            $"SELECT TOP 1 [ID] FROM [Операции] WHERE [Блок] = {block} AND [Создание] = 0",
            Array.Empty<object?>()).Rows[0][0]);
        // Новый репозиторий читает историю с диска, как после перезапуска программы.
        using var reopened = new AccessReferenceRepository(Microsoft.Extensions.Options.Options.Create(_db.DbOptions));
        reopened.UndoOperation(operation, null, NoValues, Moment());

        AssertRestoredReserve("Станок", tool, 10);
        Assert.Equal(ground.Id, Assert.Single(Grounds("Станок")).Id);
        Assert.Equal(2, _db.Repo.GetObjectsInfo(_db.LiveObjectIds()).Count(i =>
            i.SubjectId == _db.Me && i.Name.Contains("станок", StringComparison.OrdinalIgnoreCase)));
    }

    [Fact]
    public void Свободно_и_смена_названия_удаляют_необязательство()
    {
        var a = ReserveUnderNonObligation("Пресс", 1);
        var now = Moment();
        _db.Repo.ModifyObjects(new[] { new ModifyObjectInput(a, 1, null, null, FreeReserve: true) },
            now, now, null, NoValues, NoValues, NoValues);
        Assert.Empty(Grounds("Пресс"));
        Assert.False(Thing("Пресс").Reserved);

        var b = ReserveUnderNonObligation("Фрезер", 1);
        now = Moment();
        _db.Repo.ModifyObjects(new[] { new ModifyObjectInput(b, 1, null, null, "Фрезер новый") },
            now, now, null, NoValues, NoValues, NoValues);
        Assert.Empty(Grounds("Фрезер"));
        Assert.False(Thing("Фрезер новый").Reserved);

        // Название прежнее – резерв остаётся.
        var c = ReserveUnderNonObligation("Сверлилка", 1);
        now = Moment();
        _db.Repo.ModifyObjects(new[] { new ModifyObjectInput(c, 1, null, null, WorkTime: 3d) },
            now, now, null, NoValues, NoValues, NoValues);
        Assert.Single(Grounds("Сверлилка"));
        Assert.True(Thing("Сверлилка").Reserved);
    }

    [Fact]
    public void Изъятие_части_уменьшает_необязательство()
    {
        var bricks = ReserveUnderNonObligation("Кирпич", 10);
        var now = Moment();
        _db.Repo.DeleteObjectParts(new[] { new MergePartInput(bricks, false, 3, null, null) },
            now, now, null, NoValues, NoValues);

        var thing = Thing("Кирпич");
        Assert.Equal(7, thing.Quantity);
        Assert.True(thing.Reserved);
        var ground = Assert.Single(Grounds("Кирпич"));
        Assert.Equal(-7, ground.Quantity);
        Assert.Equal(ground.Id, thing.ReserveKey);
        Assert.Equal(thing.Id, ground.ReserveKey);
    }

    [Fact]
    public void Разделить_делит_необязательство_между_частями()
    {
        var boards = ReserveUnderNonObligation("Доска", 10);
        var now = Moment();
        _db.Repo.SplitObjectElementary(boards,
            new[] { new SplitPartInput("Доска", 4, null, null), new SplitPartInput("Доска", 6, null, null) },
            now, now, null, NoValues, NoValues, NoValues, byCount: true);

        var parts = LiveAll("Доска").Where(i => !i.Planned).OrderBy(i => i.Quantity).ToList();
        Assert.Equal(new int?[] { 4, 6 }, parts.Select(p => p.Quantity));
        Assert.All(parts, p => Assert.True(p.Reserved));
        var grounds = Grounds("Доска").OrderByDescending(g => g.Quantity).ToList();
        Assert.Equal(new int?[] { -4, -6 }, grounds.Select(g => g.Quantity));
        foreach (var p in parts)
        {
            var g = grounds.Single(x => x.Id == p.ReserveKey);
            Assert.Equal(-p.Quantity, g.Quantity);
            Assert.Equal(p.Id, g.ReserveKey);
        }
    }

    [Fact]
    public void Разделить_с_новым_названием_удаляет_долю_необязательства()
    {
        var beams = ReserveUnderNonObligation("Брус", 10);
        var now = Moment();
        _db.Repo.SplitObjectElementary(beams,
            new[] { new SplitPartInput("Брус короткий", 6, null, null), new SplitPartInput("Брус", 4, null, null) },
            now, now, null, NoValues, NoValues, NoValues, createdNames: new[] { "Брус короткий" }, byCount: true);

        var kept = Thing("Брус");
        Assert.Equal(4, kept.Quantity);
        Assert.True(kept.Reserved);
        var ground = Assert.Single(Grounds("Брус"));
        Assert.Equal(-4, ground.Quantity);
        Assert.False(Thing("Брус короткий").Reserved);
    }

    [Fact]
    public void Обязательство_не_удаляется_а_освобождается()
    {
        var mate = _db.AddSubject("Иван", own: true);
        var bolt = Add("Болт", 5);
        var reg = Moment();
        var side = new ExchangeSideInput(reg, _t0.AddDays(5), null, NoValues, NoValues, NoValues);
        _db.Repo.ExchangePlanned(_db.Me, mate, new[] { new MergePartInput(bolt, true, null, null, null) },
            Array.Empty<MergePartInput>(), side, side, operationNumber: 11);
        var thing = Thing("Болт");
        Assert.True(thing.Reserved);

        var now = Moment();
        _db.Repo.DeleteObjectParts(new[] { new MergePartInput(thing.Id, true, null, null, null) },
            now, now, null, NoValues, NoValues);
        var obligation = Assert.Single(Grounds("Болт"));
        Assert.Equal(mate, obligation.CounterpartyId);
        Assert.False(obligation.Reserved);

        var block = LastBlock();
        var operation = Convert.ToInt32(_db.Repo.Query(
            $"SELECT TOP 1 [ID] FROM [Операции] WHERE [Блок] = {block} AND [Создание] = 0",
            Array.Empty<object?>()).Rows[0][0]);
        _db.Repo.UndoOperation(operation, null, NoValues, Moment());
        AssertRestoredReserve("Болт", thing.Id, 5);
        Assert.Equal(mate, Assert.Single(Grounds("Болт")).CounterpartyId);
    }
}
