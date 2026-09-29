using System;
using System.Collections.Generic;
using System.Data;
using System.Data.OleDb;
using System.Linq;
using AL.Data;
using AL.Services;
using AL.ViewModels;
using Xunit;
using Xunit.Abstractions;

namespace AL.Tests;

/// <summary>
/// КАСКАДНАЯ ОТМЕНА ОПЕРАЦИИ (тесты пользователя № 22–23, 14.09.2026).
/// № 22: добавлен объект 1; 1 разделён на 2 и 3; 2 — на 4 и 5; 3 — на 6 и 7. Отменяется добавление 1:
///       а) предупреждение о каскадной отмене; б) при согласии все операции отменяются последовательно,
///       в обратном порядке, и все названные объекты исчезают.
/// № 23: добавлен объект 1, затем отдельно объект 7; далее те же деления — при делении 3 на 6 и 7
///       новый 7 авто-соединяется с прежним. Отменяется добавление 1: а) предупреждение о
///       невозможности отмены — один из потомков соединился со сторонним объектом.
/// Окно проходится тем же путём, что у пользователя: «Отменить» → «Выбрать для отмены» → окно отмены.
/// </summary>
public sealed class CascadeUndoTests : IDisposable
{
    private readonly TestBase _db;
    private readonly ITestOutputHelper _out;
    private readonly DateTime _t0 = new(2026, 1, 1, 10, 0, 0);
    private int _step;

    public CascadeUndoTests(ITestOutputHelper output)
    {
        _db = new TestBase();
        _out = output;
    }

    public void Dispose() => _db.Dispose();

    private DateTime Moment() => _t0.AddMinutes(++_step);

    private static readonly IReadOnlyList<PhaseValueData> NoValues = Array.Empty<PhaseValueData>();

    private static string N(int i) => $"Объект {i}";

    // ---------------- заглушки окружения окна ----------------

    private sealed class Dialog : IDialogService
    {
        public bool Answer { get; set; } = true;
        public List<string> Messages { get; } = new();
        public List<string> Questions { get; } = new();
        public void ShowMessage(string message, string title = "AL") => Messages.Add(message);
        public void ShowError(string message, string title = "Ошибка") => Messages.Add(message);

        public bool Confirm(string message, string title = "Подтверждение")
        {
            Questions.Add(message);
            return Answer;
        }

        public string? Prompt(string message, string title = "AL", string initial = "") => null;
    }

    /// <summary>Окно отмены отдаётся тесту — он «нажимает» в нём «Отменить».</summary>
    private sealed class Shell : IShellHost
    {
        public Func<object, bool?> OnModal { get; set; } = _ => false;
        public object? OverlayContent => null;
        public bool IsModalActive => false;
        public int ModalGeneration => 0;
        public bool IsMenuBlocked => false;
        public bool? ShowModal(object content, bool blocksMenu = true) => OnModal(content);
        public void CloseModal(bool? result) { }
        public void CloseAllModals() { }
    }

    private sealed class State : IAppState
    {
        public event System.ComponentModel.PropertyChangedEventHandler? PropertyChanged { add { } remove { } }
        public string CurrentSubjectName { get; set; } = "Я сам";
        public int? CurrentSubjectId { get; set; }
        public int? LastCounterpartyId { get; set; }
        public string LastCounterpartyName { get; set; } = string.Empty;
        public bool IncludeFutureInReports { get; set; }
        public bool ShowServiceRecords { get; set; }
        public bool AutoPrice { get; set; }
        public bool SyncWithCounterparties { get; set; }
        public bool AutoLoadMail { get; set; }
        public string WriteOffMethod { get; set; } = "ФИФО";
        public bool CompositionForSingleUnit { get; set; }
        public bool CreatePacketFields { get; set; }
        public bool RenameConflictingObjects { get; set; }
        public bool ShowWorkTime { get; set; }
        public bool ShowElementaryIcon { get; set; }
        public bool ShowSimpleIcon { get; set; }
        public bool ShowNonPlannedIcon { get; set; }
        public bool ShowUserTypeIcon { get; set; }
        public int TreeDepth { get; set; } = 10;
        public bool UseSystemTime { get; set; } = true;
        public bool UseCustomTime { get; set; }
        public DateTime CustomNow { get; set; }
        public string CustomNowText { get; set; } = string.Empty;
    }

    private readonly Dialog _dialog = new();
    private readonly Shell _shell = new();

    // ---------------- данные ----------------

    private List<int> Ints(string sql, params object[] args)
    {
        using var conn = new OleDbConnection($"Provider={_db.DbOptions.Provider};Data Source={_db.DbOptions.Path}");
        conn.Open();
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

    private int? Find(string name) => _db.Repo.FindCurrentObjectByCatalog(_db.Me, CatalogRef(name), allowNegative: true);

    private int Obj(string name) => Find(name) ?? throw new InvalidOperationException($"объекта «{name}» нет среди текущих");

    /// <summary>Добавить объект; вернуть блок операции.</summary>
    private int Add(string name, int qty)
    {
        var moment = Moment();
        _db.Repo.AddObjectsWithMerge(_db.Me, null, moment,
            new[] { new ObjectAddData(CatalogRef(name), moment, qty, null, null) }, NoValues, NoValues);
        return Ints("SELECT MAX([ID]) FROM [Операционные блоки]").Single();
    }

    /// <summary>Разделить объект по количеству на две части по <paramref name="each"/> шт.</summary>
    private void Split(string source, string first, string second, int each)
    {
        var moment = Moment();
        _db.Repo.SplitObjectElementary(Obj(source),
            new[] { new SplitPartInput(first, each, null, null), new SplitPartInput(second, each, null, null) },
            moment, moment, null, NoValues, NoValues, NoValues, byCount: true);
    }

    /// <summary>Сценарий обоих тестов. Возвращает блок добавления объекта 1.</summary>
    private int Build(bool thirdPartyObject7)
    {
        var addOne = Add(N(1), 4);
        if (thirdPartyObject7)
        {
            Add(N(7), 1);
        }

        Split(N(1), N(2), N(3), 2);
        Split(N(2), N(4), N(5), 1);
        Split(N(3), N(6), N(7), 1);
        return addOne;
    }

    /// <summary>«Отменить»: курсор на добавлении объекта 1, «Выбрать для отмены».</summary>
    private bool UndoFromList(int block)
    {
        var page = new UndoOperationsViewModel(_db.Repo, new State { CurrentSubjectId = _db.Me }, _dialog, _shell);
        page.FocusBlock(block);
        Assert.Equal(Ints("SELECT TOP 1 [ID] FROM [Операции] WHERE [Блок] = ? AND [Создание] = 0 ORDER BY [ID]", block).Single(),
            Convert.ToInt32(((DataRowView)page.SelectedRow!)["ID"]));

        var ok = page.RunAction();
        _dialog.Messages.ForEach(m => _out.WriteLine("сообщение: " + m));
        _dialog.Questions.ForEach(q => _out.WriteLine("вопрос: " + q));
        return ok;
    }

    private string Names(IEnumerable<int> ids)
        => string.Join(", ", _db.Repo.GetObjectsInfo(ids.ToList()).Select(i => i.Name.Trim()).OrderBy(n => n));

    [Fact]
    public void Тест22_каскадная_отмена_убирает_все_объекты()
    {
        var addOne = Build(thirdPartyObject7: false);
        var lastOp = Ints("SELECT MAX([ID]) FROM [Операции]").Single();

        UndoOperationViewModel? window = null;
        _shell.OnModal = content =>
        {
            window = Assert.IsType<UndoOperationViewModel>(content);
            return window.TryCommit();
        };

        Assert.True(UndoFromList(addOne));

        // а) Предупреждение о каскадной отмене: три последующие операции (три деления).
        Assert.Equal("Операция не последняя: чтобы её отменить, придётся отменить и 3 последующие операции в цепочке. "
                     + "Отменить всю цепочку?", Assert.Single(_dialog.Questions));
        Assert.NotNull(window);

        // б) Все названные объекты исчезли.
        foreach (var i in Enumerable.Range(1, 7))
        {
            Assert.Null(Find(N(i)));
        }

        // …и отменялись последовательно, в обратном порядке: «Было» операций отмены — 6 и 7, 4 и 5, 2 и 3, 1.
        var undoOps = Ints("SELECT [ID] FROM [Операции] WHERE [ID] > ? AND [Номер операции] = 17 ORDER BY [ID]", lastOp);
        var was = undoOps
            .Select(op => Ints("SELECT g.[Объект] FROM [Группы] AS g INNER JOIN [Фаза] AS f ON g.[Фаза] = f.[ID] "
                               + "WHERE f.[Операция] = ? AND f.[Расход] = True", op))
            .Where(ids => ids.Count > 0)
            .Select(Names)
            .ToList();
        was.ForEach(w => _out.WriteLine("отмена, было: " + w));
        Assert.Equal(new[] { "Объект 6, Объект 7", "Объект 4, Объект 5", "Объект 2, Объект 3", "Объект 1" }, was);
    }

    [Fact]
    public void Тест23_потомок_соединился_со_сторонним_отмена_невозможна()
    {
        var addOne = Build(thirdPartyObject7: true);
        Assert.Equal(2, _db.Repo.GetObjectsInfo(new[] { Obj(N(7)) })[0].Quantity);   // 7 соединился с прежним
        var live = _db.LiveObjectIds().OrderBy(x => x).ToList();

        var opened = false;
        _shell.OnModal = _ =>
        {
            opened = true;
            return false;
        };

        Assert.False(UndoFromList(addOne));

        // а) Предупреждение о невозможности отмены: один из потомков соединился со сторонним объектом.
        Assert.False(opened);
        Assert.Empty(_dialog.Questions);
        Assert.Equal("В цепочке есть операция, соединяющая объекты цепочки с посторонними "
                     + "(например авто-соединение с чужим одноимённым объектом). Каскадная отмена запрещена.",
            Assert.Single(_dialog.Messages));

        // Ничего не отменено.
        Assert.Equal(live, _db.LiveObjectIds().OrderBy(x => x).ToList());
    }
}
