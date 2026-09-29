using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Globalization;
using System.Linq;
using AL.Data;
using AL.Services;
using AL.ViewModels;
using Xunit;

namespace AL.Tests;

/// <summary>
/// ЗАДАНИЕ ПОЛЬЗОВАТЕЛЯ 18.09.2026 — «Удалить» будущим моментом: отрицательный плановый объект
/// описывает пользователь.
/// 1. Фактический объект К=1: будущий момент → число минусом и ОТКРЫТО, название открыто; заголовок
///    «Удалить: Создать отрицательный плановый объект», кнопка «Создать»; текущий момент — всё как было.
/// 2. То же при К&gt;1 (число открыто и в текущем моменте).
/// 3. Ручной ввод (Ctrl-Del): заголовок «Удалить – вписать объект»; будущий момент — тот же заголовок и
///    кнопка, что в п. 1; текущий — прежние; у фактической единственной штуки количество заперто.
/// И запись: величина больше наличия и другое название доходят до базы.
/// </summary>
[Collection("Настройки программы")]
public sealed class PlannedDeleteEditTests : IDisposable
{
    private const string DateFormat = "dd-MM-yyyy HH:mm";
    private const string PlannedTitle = "2. Удалить: Создать отрицательный плановый объект";

    private readonly TestBase _db;
    private readonly DateTime _t0 = new(2026, 1, 1, 10, 0, 0);
    private int _step;
    private readonly DateTime _term = DateTime.Today.AddDays(10).AddHours(12);

    public PlannedDeleteEditTests()
    {
        _db = new TestBase();
        AppClock.UseSystemTime = true;
    }

    public void Dispose() => _db.Dispose();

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

    private DeleteOperationViewModel Open(params int[] ids)
    {
        var w = new DeleteOperationViewModel(_db.Repo, new State { CurrentSubjectId = _db.Me }, _dialog, _shell, ids);
        Assert.True(w.Load());
        return w;
    }

    private static FieldEntry OpTime(IEnumerable<FieldEntry> fields) => fields.First(f => f.Name == "Момент операции");

    private string TermText => _term.ToString(DateFormat, CultureInfo.CurrentCulture);

    private static string NowText => AppClock.Now.ToString(DateFormat, CultureInfo.CurrentCulture);

    // ================= п. 1: К = 1 =================

    [Fact]
    public void П1_единственная_штука_будущим_моментом_число_и_название_открыты()
    {
        var w = Open(Add("Болт", qty: 1));
        var row = w.BeforeRows[0];

        Assert.Equal("2. Удалить объект из базы", w.HeaderText);
        Assert.Equal("Удалить", w.OkText);
        Assert.Equal("1", row.QtyField.Value);
        Assert.True(row.QtyField.IsReadOnly);
        Assert.True(row.NameField.IsReadOnly);

        OpTime(w.Fields).Value = TermText;

        Assert.Equal(PlannedTitle, w.HeaderText);
        Assert.Equal("Создать", w.OkText);
        Assert.Equal("-1", row.QtyField.Value);
        Assert.False(row.QtyField.IsReadOnly);
        Assert.False(row.NameField.IsReadOnly);

        // Величина и название нового объекта — свои; минус можно не набирать.
        row.QtyField.Value = "3";
        Assert.Equal("-3", row.QtyField.Value);
        row.NameField.Value = "Гайка";

        // Текущий момент — всё как было.
        OpTime(w.Fields).Value = NowText;

        Assert.Equal("2. Удалить объект из базы", w.HeaderText);
        Assert.Equal("Удалить", w.OkText);
        Assert.Equal("1", row.QtyField.Value);
        Assert.True(row.QtyField.IsReadOnly);
        Assert.Equal("Болт", row.NameField.Value);
        Assert.True(row.NameField.IsReadOnly);
    }

    // ================= п. 2: К > 1 =================

    [Fact]
    public void П2_куча_будущим_моментом_число_открыто_возврат_к_прежнему()
    {
        var w = Open(Add("Болт", qty: 5));
        var row = w.BeforeRows[0];
        Assert.False(row.QtyField.IsReadOnly);
        Assert.True(row.NameField.IsReadOnly);

        OpTime(w.Fields).Value = TermText;

        Assert.Equal(PlannedTitle, w.HeaderText);
        Assert.Equal("Создать", w.OkText);
        Assert.Equal("-5", row.QtyField.Value);
        Assert.False(row.QtyField.IsReadOnly);
        Assert.False(row.NameField.IsReadOnly);

        // Больше наличного — можно: выбытие замышляют впрок.
        row.QtyField.Value = "-8";
        Assert.Null(row.ValidateCurrent());

        OpTime(w.Fields).Value = NowText;

        Assert.Equal("2. Удалить объект из базы", w.HeaderText);
        Assert.Equal("5", row.QtyField.Value);
        Assert.False(row.QtyField.IsReadOnly);
        Assert.True(row.NameField.IsReadOnly);
    }

    // ================= запись: больше наличия и другое название =================

    [Fact]
    public void Запись_больше_наличия()
    {
        var w = Open(Add("Болт", qty: 1));
        OpTime(w.Fields).Value = TermText;
        w.BeforeRows[0].QtyField.Value = "-3";

        Assert.True(w.TryCommit(), string.Join(" | ", _dialog.Messages));

        var live = LiveOf("Болт");
        Assert.Equal(-3, Assert.Single(live, i => i.Planned).Quantity);
        Assert.Equal(1, Assert.Single(live, i => !i.Planned).Quantity);
    }

    [Fact]
    public void Запись_под_другим_названием()
    {
        var w = Open(Add("Болт", qty: 5));
        OpTime(w.Fields).Value = TermText;
        w.BeforeRows[0].NameField.Value = "Гайка";
        w.BeforeRows[0].QtyField.Value = "-2";

        Assert.True(w.TryCommit(), string.Join(" | ", _dialog.Messages));

        var nut = Assert.Single(LiveOf("Гайка"));
        Assert.True(nut.Planned);
        Assert.Equal(-2, nut.Quantity);
        Assert.Equal(_term, nut.ArrivalDate);

        var bolt = Assert.Single(LiveOf("Болт"));
        Assert.False(bolt.Planned);
        Assert.Equal(5, bolt.Quantity);
    }

    [Fact]
    public void Другое_название_с_чужим_измерителем_отвергается()
    {
        Add("Песок", mass: 2.5);
        var w = Open(Add("Болт", qty: 5));
        OpTime(w.Fields).Value = TermText;
        w.BeforeRows[0].NameField.Value = "Песок";

        Assert.False(w.TryCommit());
        Assert.Contains(_dialog.Messages, m => m.Contains("«Песок»") && m.Contains("«Масса»"));
        Assert.Empty(LiveOf("Песок").Where(i => i.Planned));
    }

    // ================= п. 3: ручной ввод =================

    private ManualDepartureViewModel OpenManual()
        => new(_db.Repo, new State { CurrentSubjectId = _db.Me }, _dialog, _shell);

    private static FieldEntry Obj(ManualDepartureViewModel w, string name) => w.ObjectFields.First(f => f.Name == name);

    [Fact]
    public void П3_ручной_ввод_заголовок_кнопка_и_единственная_штука()
    {
        Add("Болт", qty: 1);
        var w = OpenManual();

        Assert.Equal("2. Удалить – вписать объект", w.HeaderText);
        Assert.Equal("Удалить", w.CommitText);

        // Фактическая единственная штука: количество — единица, заперто.
        Obj(w, "Название").Value = "Болт";
        Assert.Equal("1", Obj(w, "Количество").Value);
        Assert.True(Obj(w, "Количество").IsReadOnly);

        OpTime(w.Fields).Value = TermText;

        Assert.Equal(PlannedTitle, w.HeaderText);
        Assert.Equal("Создать", w.CommitText);
        Assert.Equal("-1", Obj(w, "Количество").Value);
        Assert.False(Obj(w, "Количество").IsReadOnly);
        Assert.False(Obj(w, "Название").IsReadOnly);

        OpTime(w.Fields).Value = NowText;

        Assert.Equal("2. Удалить – вписать объект", w.HeaderText);
        Assert.Equal("Удалить", w.CommitText);
        Assert.Equal("1", Obj(w, "Количество").Value);
        Assert.True(Obj(w, "Количество").IsReadOnly);
        Assert.False(Obj(w, "Название").IsReadOnly);
    }

    [Fact]
    public void П3_ручной_ввод_куча_количество_открыто()
    {
        Add("Болт", qty: 5);
        var w = OpenManual();

        Obj(w, "Название").Value = "Болт";
        Obj(w, "Количество").Value = "2";
        Assert.False(Obj(w, "Количество").IsReadOnly);

        OpTime(w.Fields).Value = TermText;
        Assert.Equal("-2", Obj(w, "Количество").Value);

        OpTime(w.Fields).Value = NowText;
        Assert.Equal("2", Obj(w, "Количество").Value);
        Assert.False(Obj(w, "Количество").IsReadOnly);
    }
}
