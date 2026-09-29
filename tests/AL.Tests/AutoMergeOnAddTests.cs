using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Data;
using System.Globalization;
using System.Linq;
using AL.Data;
using AL.Services;
using AL.ViewModels;
using Xunit;
using Xunit.Abstractions;

namespace AL.Tests;

/// <summary>
/// ТЕСТ ПОЛЬЗОВАТЕЛЯ № 39 (15.09.2026). Авто-соединение при «Добавить» — штучный, весовой и денежный
/// объект (9 комбинаций):
/// а) соединяется с одноимённым фактическим свободным объектом;
/// б) не соединяется с одноимённым плановым;
/// в) не соединяется с одноимённым зарезервированным.
/// Добавление идёт через окно «Добавить» (поля вкладки, запись), как его проходит пользователь.
/// </summary>
[Collection("Настройки программы")]
public sealed class AutoMergeOnAddTests : IDisposable
{
    private const string DateFormat = "dd-MM-yyyy HH:mm";

    private readonly TestBase _db;
    private readonly ITestOutputHelper _out;
    private readonly DateTime _t0 = new(2026, 1, 1, 10, 0, 0);
    private int _step;

    /// <summary>Срок планового и резервного тёзки — через десять дней, в полдень.</summary>
    private readonly DateTime _term = DateTime.Today.AddDays(10).AddHours(12);

    public AutoMergeOnAddTests(ITestOutputHelper output)
    {
        _db = new TestBase();
        _out = output;
        AppClock.UseSystemTime = true;
    }

    public void Dispose() => _db.Dispose();

    private DateTime Moment() => _t0.AddMinutes(++_step);

    private static readonly IReadOnlyList<PhaseValueData> NoValues = Array.Empty<PhaseValueData>();

    // ---------------- заглушки окружения окна ----------------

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

    // ---------------- форматы ----------------

    /// <summary>Формат объекта: название, поле окна и величины — тёзки и добавляемого.</summary>
    private sealed record Format(string Name, string Field, decimal Existing, decimal Added);

    private static Format FormatOf(string kind) => kind switch
    {
        "штучный" => new Format("Болт", "Количество", 5m, 3m),
        "весовой" => new Format("Песок", "Масса", 2.5m, 1.5m),
        "денежный" => new Format("Рубль", "Номинал", 100m, 50m),
        _ => throw new ArgumentOutOfRangeException(nameof(kind))
    };

    private static decimal Amount(MergeObjectInfo i)
        => (i.Mass ?? 0d) != 0d ? (decimal)i.Mass!.Value : (i.Sum ?? 0m) != 0m ? i.Sum!.Value : i.Quantity ?? 0;

    // ---------------- данные ----------------

    private int CatalogRef(string name)
        => _db.Repo.FindId("Справочник объектов", "Название", name) is { } id
            ? Convert.ToInt32(id)
            : _db.Repo.InsertReturningId("Справочник объектов", new Dictionary<string, object?> { ["Название"] = name });

    /// <summary>Фактический тёзка — служебно, репозиторием (момент — в прошлом).</summary>
    private int AddFact(Format f)
    {
        var moment = Moment();
        _db.Repo.AddObjectsWithMerge(_db.Me, null, moment,
            new[]
            {
                new ObjectAddData(CatalogRef(f.Name), moment,
                    f.Field == "Количество" ? (int)f.Existing : 0,
                    f.Field == "Масса" ? (double)f.Existing : null,
                    f.Field == "Номинал" ? f.Existing : null)
            },
            NoValues, NoValues);
        return _db.Repo.FindCurrentObjectsByName(_db.Me, f.Name).Max();
    }

    private List<MergeObjectInfo> LiveOf(string name)
    {
        var ids = _db.LiveObjectIds();
        return ids.Count == 0
            ? new List<MergeObjectInfo>()
            : _db.Repo.GetObjectsInfo(ids).Where(i => i.Name.Trim() == name).ToList();
    }

    private void Dump(string title)
    {
        _out.WriteLine(title);
        foreach (var m in _dialog.Messages)
        {
            _out.WriteLine("  окно: " + m);
        }

        var ids = _db.LiveObjectIds();
        if (ids.Count == 0)
        {
            return;
        }

        foreach (var i in _db.Repo.GetObjectsInfo(ids))
        {
            _out.WriteLine($"  ID={i.Id} {i.Name} К={i.Quantity} М={i.Mass} Н={i.Sum} план={i.Planned} срок={i.ArrivalDate} Рз={i.ReserveKey}");
        }
    }

    private static FieldEntry Named(IEnumerable<FieldEntry> fields, string name) => fields.First(f => f.Name == name);

    /// <summary>
    /// «Добавить» через окно: вкладка по строке справочника (название уже заведено тёзкой), одно
    /// числовое поле, момент операции — заданный (по умолчанию «сейчас»).
    /// </summary>
    private void AddViaWindow(Format f, decimal amount, DateTime? operation = null)
    {
        var catalog = new ObjectsRefViewModel(Microsoft.Extensions.Options.Options.Create(_db.DbOptions), _db.Repo, _dialog, shell: null!);
        catalog.Load();
        var w = new AddOperationViewModel(catalog, _db.Repo, new State { CurrentSubjectId = _db.Me }, _dialog, _shell);
        var level = w.BuildOperationLevelFields();
        if (operation is { } op)
        {
            Named(level, "Момент операции").Value = op.ToString(DateFormat, CultureInfo.CurrentCulture);
        }

        var row = catalog.View?.Cast<DataRowView>()
            .FirstOrDefault(r => string.Equals(r[catalog.UniqueColumn]?.ToString()?.Trim(), f.Name, StringComparison.OrdinalIgnoreCase));

        var tab = w.BuildOperationFieldsFor(row);
        Named(tab, "Название").Value = f.Name;
        Named(tab, f.Field).Value = amount.ToString(CultureInfo.CurrentCulture);

        var ok = w.CommitObjects(new[] { ((IReadOnlyList<FieldEntry>)tab, row) }, level);
        Assert.True(ok, $"«Добавить» {f.Name} не записалось: {string.Join(" | ", _dialog.Messages)}");
    }

    public static IEnumerable<object[]> Kinds => new[] { "штучный", "весовой", "денежный" }.Select(k => new object[] { k });

    // ================= а) свободный фактический тёзка =================

    [Theory]
    [MemberData(nameof(Kinds))]
    public void Тест39а_соединяется_с_фактическим_свободным(string kind)
    {
        var f = FormatOf(kind);
        AddFact(f);

        AddViaWindow(f, f.Added);
        Dump($"{kind}: после «Добавить» к фактическому тёзке");

        var fact = Assert.Single(LiveOf(f.Name));
        Assert.False(fact.Planned);
        Assert.False(fact.Reserved);
        Assert.Equal(f.Existing + f.Added, Amount(fact));
    }

    // ================= б) плановый тёзка =================

    [Theory]
    [MemberData(nameof(Kinds))]
    public void Тест39б_не_соединяется_с_плановым(string kind)
    {
        var f = FormatOf(kind);

        // Плановый тёзка: «Добавить» будущим моментом — положительное необязательство.
        AddViaWindow(f, f.Existing, _term);
        var plan = Assert.Single(LiveOf(f.Name));
        Assert.True(plan.Planned);

        AddViaWindow(f, f.Added);
        Dump($"{kind}: после «Добавить» при плановом тёзке");

        var live = LiveOf(f.Name);
        Assert.Equal(2, live.Count);

        var planAfter = Assert.Single(live, i => i.Planned);
        Assert.Equal(plan.Id, planAfter.Id);
        Assert.Equal(f.Existing, Amount(planAfter));

        var fact = Assert.Single(live, i => !i.Planned);
        Assert.Equal(f.Added, Amount(fact));
    }

    // ================= в) зарезервированный тёзка =================

    [Theory]
    [MemberData(nameof(Kinds))]
    public void Тест39в_не_соединяется_с_зарезервированным(string kind)
    {
        using var reserveOn = TestBase.ReserveOn();
        var f = FormatOf(kind);

        // Зарезервированный тёзка: факт, отложенный «Удалить» будущим моментом.
        var brick = AddFact(f);
        _db.Repo.DeleteObjectParts(new[] { new MergePartInput(brick, true, null, null, null) },
            Moment(), _term, null, NoValues, NoValues);
        var reserved = Assert.Single(LiveOf(f.Name), i => !i.Planned);
        Assert.True(reserved.Reserved);

        AddViaWindow(f, f.Added);
        Dump($"{kind}: после «Добавить» при зарезервированном тёзке");

        var facts = LiveOf(f.Name).Where(i => !i.Planned).ToList();
        Assert.Equal(2, facts.Count);

        var reservedAfter = Assert.Single(facts, i => i.Reserved);
        Assert.Equal(reserved.Id, reservedAfter.Id);
        Assert.Equal(reserved.ReserveKey, reservedAfter.ReserveKey);
        Assert.Equal(f.Existing, Amount(reservedAfter));

        var added = Assert.Single(facts, i => !i.Reserved);
        Assert.Equal(f.Added, Amount(added));
    }
}
