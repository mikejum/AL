using System;
using System.Collections.Generic;
using System.Data.OleDb;
using System.Linq;
using AL.Data;
using AL.Services;
using Xunit;

namespace AL.Tests;

/// <summary>
/// ОТМЕНА — ПО ОПЕРАЦИИ НА КАЖДУЮ ОПЕРАЦИЮ БЛОКА (ошибка, найденная пользователем 14.09.2026).
/// «Добавить», за которым последовало авто-соединение, отменялось верно, но записывалось одной
/// операцией отмены на весь блок: в её «Было»/«Стало» попадали объекты всех операций сразу —
/// отменённый и тот, с которым он авто-соединился. Отмена обязана записываться (и потому
/// показываться) последовательными операциями в обратном порядке: а) отмена авто-соединения,
/// б) отмена добавления. Пользовательская — только последняя (отмена самой операции пользователя).
/// </summary>
public sealed class UndoPerOperationTests : IDisposable
{
    private readonly TestBase _db;
    private readonly DateTime _t0 = new(2026, 1, 1, 10, 0, 0);
    private int _step;

    public UndoPerOperationTests() => _db = new TestBase();

    public void Dispose() => _db.Dispose();

    private DateTime Moment() => _t0.AddMinutes(++_step);

    private static readonly IReadOnlyList<PhaseValueData> NoValues = Array.Empty<PhaseValueData>();

    private OleDbConnection Open()
    {
        var conn = new OleDbConnection($"Provider={_db.DbOptions.Provider};Data Source={_db.DbOptions.Path}");
        conn.Open();
        return conn;
    }

    private List<int> Ints(string sql, params object[] args)
    {
        using var conn = Open();
        using var cmd = new OleDbCommand(sql, conn);
        foreach (var a in args)
        {
            cmd.Parameters.AddWithValue("?", a);
        }

        using var r = cmd.ExecuteReader();
        var list = new List<int>();
        while (r.Read())
        {
            list.Add(r[0] is DBNull ? 0 : Convert.ToInt32(r[0]));
        }

        return list;
    }

    private int CatalogRef(string name)
        => _db.Repo.FindId("Справочник объектов", "Название", name) is { } id
            ? Convert.ToInt32(id)
            : _db.Repo.InsertReturningId("Справочник объектов", new Dictionary<string, object?> { ["Название"] = name });

    /// <summary>Добавить объект; вернуть блок операции и живой объект этого названия после неё.</summary>
    private (int Block, int Live) Add(string name, int qty)
    {
        var moment = Moment();
        _db.Repo.AddObjectsWithMerge(_db.Me, null, moment,
            new[] { new ObjectAddData(CatalogRef(name), moment, qty, null, null) }, NoValues, NoValues);
        var block = Ints("SELECT MAX([ID]) FROM [Операционные блоки]").Single();
        var live = _db.Repo.FindCurrentObjectByCatalog(_db.Me, CatalogRef(name), allowNegative: true)
                   ?? throw new InvalidOperationException($"объекта «{name}» нет");
        return (block, live);
    }

    private int UserOperationOf(int block)
        => Ints("SELECT TOP 1 [ID] FROM [Операции] WHERE [Блок] = ? AND [Создание] = 0 ORDER BY [ID]", block).Single();

    /// <summary>Объекты фазы операции: Расход = true — «Было», false — «Стало».</summary>
    private List<int> Phase(int op, bool expense)
        => Ints("SELECT g.[Объект] FROM [Группы] AS g INNER JOIN [Фаза] AS f ON g.[Фаза] = f.[ID] " +
                "WHERE f.[Операция] = ? AND f.[Расход] = ? ORDER BY g.[Объект]", op, expense);

    private int Creation(int op) => Ints("SELECT IIF([Создание] IS NULL, 0, [Создание]) FROM [Операции] WHERE [ID] = ?", op).Single();

    [Fact]
    public void Отмена_добавления_с_авто_соединением_пишется_двумя_операциями()
    {
        var (_, earlier) = Add("Болт", 3);            // прежний объект
        var (block, merged) = Add("Болт", 2);          // добавленный + авто-соединение в новую кучу
        var added = Phase(UserOperationOf(block), expense: false).Single();
        Assert.NotEqual(earlier, merged);

        var undoOp = _db.Repo.UndoOperation(UserOperationOf(block), null, NoValues, Moment());

        var undoBlock = Ints("SELECT [Блок] FROM [Операции] WHERE [ID] = ?", undoOp).Single();
        var undoOps = Ints("SELECT [ID] FROM [Операции] WHERE [Блок] = ? AND [Номер операции] = 17 ORDER BY [ID]", undoBlock);
        Assert.Equal(2, undoOps.Count);

        // а) отмена авто-соединения — служебная: Было — куча, Стало — добавленный и прежний.
        Assert.Equal(1, Creation(undoOps[0]));
        Assert.Equal(new[] { merged }, Phase(undoOps[0], expense: true));
        Assert.Equal(new[] { earlier, added }.OrderBy(x => x), Phase(undoOps[0], expense: false));

        // б) отмена добавления — пользовательская, её и возвращает запись: Было — добавленный, Стало — пусто.
        Assert.Equal(undoOp, undoOps[1]);
        Assert.Equal(0, Creation(undoOps[1]));
        Assert.Equal(new[] { added }, Phase(undoOps[1], expense: true));
        Assert.Empty(Phase(undoOps[1], expense: false));

        // Состояние — как прежде: жив только прежний объект.
        var live = _db.LiveObjectIds();
        Assert.Contains(earlier, live);
        Assert.DoesNotContain(added, live);
        Assert.DoesNotContain(merged, live);
    }

    [Fact]
    public void Отмена_простого_добавления_пишется_одной_операцией()
    {
        var (block, added) = Add("Гайка", 4);

        var undoOp = _db.Repo.UndoOperation(UserOperationOf(block), null, NoValues, Moment());

        var undoBlock = Ints("SELECT [Блок] FROM [Операции] WHERE [ID] = ?", undoOp).Single();
        var undoOps = Ints("SELECT [ID] FROM [Операции] WHERE [Блок] = ? AND [Номер операции] = 17", undoBlock);
        Assert.Equal(new[] { undoOp }, undoOps);
        Assert.Equal(new[] { added }, Phase(undoOp, expense: true));
        Assert.DoesNotContain(added, _db.LiveObjectIds());
    }
}
