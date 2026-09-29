using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Data.OleDb;
using System.Globalization;
using System.Linq;
using AL.Data;
using AL.Services;
using AL.ViewModels;
using Xunit;
using Xunit.Abstractions;

namespace AL.Tests;

/// <summary>
/// ТЕСТ ПОЛЬЗОВАТЕЛЯ № 35 (15.09.2026). «Удалить» фактического объекта будущим сроком — резервирование:
/// а) заголовок по числу объектов: «Удалить объекты из базы» / «Удалить объект из базы»;
/// б) после будущей даты: «Создать отрицательные плановые объекты» / «Создать отрицательный плановый объект»;
/// в) кнопка: «Удалить» → «Создать»;
/// г) числовой измеритель — отрицательный;
/// д) создано отрицательное необязательство с указанным сроком, в «Зарезервировано» — ссылка на факт;
/// е) в «Зарезервировано» фактического объекта — ссылка на плановый.
/// </summary>
[Collection("Настройки программы")]
public sealed class PlannedDeleteReserveTests : IDisposable
{
    private const string DateFormat = "dd-MM-yyyy HH:mm";

    private readonly TestBase _db;
    private readonly ITestOutputHelper _out;
    private readonly DateTime _t0 = new(2026, 1, 1, 10, 0, 0);
    private int _step;

    /// <summary>Срок исполнения — через десять дней, в полдень.</summary>
    private readonly DateTime _term = DateTime.Today.AddDays(10).AddHours(12);

    public PlannedDeleteReserveTests(ITestOutputHelper output)
    {
        _db = new TestBase();
        _out = output;
        AppClock.UseSystemTime = true;
        AL.Services.UserSettings.Current.ReserveEnabled = true;   // резервирование — по параметру системы
    }

    private readonly bool _wasReserve = AL.Services.UserSettings.Current.ReserveEnabled;

    public void Dispose()
    {
        AL.Services.UserSettings.Current.ReserveEnabled = _wasReserve;
        _db.Dispose();
    }

    private static readonly IReadOnlyList<PhaseValueData> NoValues = Array.Empty<PhaseValueData>();

    private sealed class Dialog : IDialogService
    {
        public List<string> Messages { get; } = new();
        public void ShowMessage(string message, string title = "AL") => Messages.Add(message);
        public void ShowError(string message, string title = "Ошибка") => Messages.Add(message);
        public bool Confirm(string message, string title = "Подтверждение") => true;
        public string? Prompt(string message, string title = "AL", string initial = "") => null;
    }

    private sealed class Shell : IShellHost
    {
        public object? OverlayContent => null;
        public bool IsModalActive => false;
        public int ModalGeneration => 0;
        public bool IsMenuBlocked => false;
        public bool? ShowModal(object content, bool blocksMenu = true) => true;
        public void CloseModal(bool? result) { }
        public void CloseAllModals() { }
    }

    private sealed class State : IAppState
    {
        public event PropertyChangedEventHandler? PropertyChanged { add { } remove { } }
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

    private int CatalogRef(string name)
        => _db.Repo.FindId("Справочник объектов", "Название", name) is { } id
            ? Convert.ToInt32(id)
            : _db.Repo.InsertReturningId("Справочник объектов", new Dictionary<string, object?> { ["Название"] = name });

    private int Add(string name, int? qty = null, double? mass = null)
    {
        var moment = _t0.AddMinutes(++_step);
        _db.Repo.AddObjectsWithMerge(_db.Me, null, moment,
            new[] { new ObjectAddData(CatalogRef(name), moment, qty, mass, null) }, NoValues, NoValues);
        return _db.Repo.FindCurrentObjectByCatalog(_db.Me, CatalogRef(name), allowNegative: true)
               ?? throw new InvalidOperationException($"объекта «{name}» нет");
    }

    private List<MergeObjectInfo> LiveOf(string name)
    {
        var ids = _db.LiveObjectIds();
        return ids.Count == 0
            ? new List<MergeObjectInfo>()
            : _db.Repo.GetObjectsInfo(ids).Where(i => i.Name.Trim() == name).ToList();
    }

    /// <summary>Ключ второй половины из поля «Зарезервировано» (0 — «Свободно»).</summary>
    private int ReserveOf(int objectId)
    {
        using var conn = new OleDbConnection($"Provider={_db.DbOptions.Provider};Data Source={_db.DbOptions.Path}");
        conn.Open();
        using var cmd = new OleDbCommand("SELECT [Зарезервировано] FROM [Объекты] WHERE [ID] = ?", conn);
        cmd.Parameters.AddWithValue("?", objectId);
        return ObjectReserve.KeyOf(cmd.ExecuteScalar());
    }

    private DeleteOperationViewModel Open(params int[] ids)
    {
        var w = new DeleteOperationViewModel(_db.Repo, new State { CurrentSubjectId = _db.Me }, _dialog, _shell, ids);
        Assert.True(w.Load());
        return w;
    }

    private static FieldEntry OpTime(DeleteOperationViewModel w) => w.Fields.First(f => f.Name == "Момент операции");

    private string TermText => _term.ToString(DateFormat, CultureInfo.CurrentCulture);

    // ================= а, б, в, г: заголовок, кнопка, знак =================

    [Fact]
    public void Тест35_один_объект_заголовок_кнопка_знак()
    {
        var w = Open(Add("Болт", qty: 5));

        // а) один объект
        Assert.Equal("2. Удалить объект из базы", w.HeaderText);
        Assert.Equal("Удалить", w.OkText);
        Assert.Equal("5", w.BeforeRows[0].QtyField.Value);

        OpTime(w).Value = TermText;

        // б) в) г)
        Assert.Equal("2. Удалить: Создать отрицательный плановый объект", w.HeaderText);
        Assert.Equal("Создать", w.OkText);
        Assert.Equal("-5", w.BeforeRows[0].QtyField.Value);

        // Вернули текущий момент — всё обратно.
        OpTime(w).Value = AppClock.Now.ToString(DateFormat, CultureInfo.CurrentCulture);
        Assert.Equal("2. Удалить объект из базы", w.HeaderText);
        Assert.Equal("Удалить", w.OkText);
        Assert.Equal("5", w.BeforeRows[0].QtyField.Value);
    }

    [Fact]
    public void Тест35_несколько_объектов_заголовок_кнопка_знак()
    {
        var w = Open(Add("Болт", qty: 5), Add("Песок", mass: 2.5));

        // а) несколько объектов
        Assert.Equal("2. Удалить объекты из базы", w.HeaderText);
        Assert.Equal("Удалить", w.OkText);

        OpTime(w).Value = TermText;

        // б) в) г)
        Assert.Equal("2. Удалить: Создать отрицательные плановые объекты", w.HeaderText);
        Assert.Equal("Создать", w.OkText);
        Assert.Equal("-5", w.BeforeRows[0].QtyField.Value);
        Assert.StartsWith("-", w.BeforeRows[1].MassField.Value);

        // Выбросили один объект из операции — заголовок в единственном числе.
        w.DropBeforeCommand.Execute(null);
        Assert.Equal("2. Удалить: Создать отрицательный плановый объект", w.HeaderText);
    }

    // ================= д, е: необязательство и взаимные ссылки резерва =================

    [Fact]
    public void Тест35_необязательство_и_резерв()
    {
        var w = Open(Add("Болт", qty: 5));
        OpTime(w).Value = TermText;
        var ok = w.TryCommit();
        foreach (var m in _dialog.Messages)
        {
            _out.WriteLine("окно: " + m);
        }

        Assert.True(ok, string.Join(" | ", _dialog.Messages));

        var live = LiveOf("Болт");
        foreach (var i in live)
        {
            _out.WriteLine($"  ID={i.Id} {i.Name} К={i.Quantity} план={i.Planned} срок={i.ArrivalDate} контрагент={i.CounterpartyId} Рз={ReserveOf(i.Id)}");
        }

        // д) отрицательное необязательство с указанным сроком
        var plan = Assert.Single(live, i => i.Planned);
        Assert.Equal(-5, plan.Quantity);
        Assert.Equal(0, plan.CounterpartyId);
        Assert.Equal(_term, plan.ArrivalDate);

        var fact = Assert.Single(live, i => !i.Planned);
        Assert.Equal(5, fact.Quantity);

        // д) в «Зарезервировано» плана — ссылка на факт; е) у факта — на план
        Assert.Equal(fact.Id, ReserveOf(plan.Id));
        Assert.Equal(plan.Id, ReserveOf(fact.Id));
        Assert.True(plan.Reserved);
        Assert.True(fact.Reserved);
    }
}
