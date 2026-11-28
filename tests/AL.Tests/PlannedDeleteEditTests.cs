using System.ComponentModel;
using System.Globalization;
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
    private const string PlannedTitle = "2. Удалить объекты";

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

    /// <summary>
    /// «ТЕКУЩИЙ МОМЕНТ» ОКНА – его же «Момент регистрации»: будущее окно определяет сравнением с ним.
    /// Прежде бралось новое AppClock.Now – если между открытием окна и этой строкой сменялась
    /// минута, момент операции выходил позже регистрации и тест падал (нестабильный, 02.10.2026).
    /// </summary>
    private static string RegText(IEnumerable<FieldEntry> fields) => fields.First(f => f.Name == "Момент регистрации").Value;

    // ================= п. 1: К = 1 =================

    [Theory]
    [InlineData(false, "2")]
    [InlineData(true, "2")]
    [InlineData(false, "0")]
    [InlineData(true, "0")]
    public void Ручной_ввод_ошибки_знака_сохраняется_и_запрещает_запись(bool unitMode, string invalid)
    {
        UiThread.Run(() =>
        {
            var oldMode = UserSettings.Current.NumberUnitMode;
            UserSettings.Current.NumberUnitMode = unitMode;
            FieldFocus.Target? focus = null;
            void Requested(FieldFocus.Target target) => focus = target;
            FieldFocus.Requested += Requested;
            try
            {
                Add("Болт", qty: 5);
                var w = OpenManual();
                Obj(w, "Название").Value = "Болт";
                OpTime(w.Fields).Value = TermText;
                var field = Obj(w, "Количество");
                field.Value = "-3";
                field.Value = invalid;
                Assert.False(w.TryCommit());
                UiThread.DoEvents();
                Assert.Equal(invalid, field.Value);
                Assert.Empty(_dialog.Messages);
                Assert.NotNull(focus);
                Assert.True(focus.Flash);
                Assert.True(focus.Error);
                Assert.False(w.TryCommit());
                Assert.Equal("Число должно быть отрицательным.", Assert.Single(_dialog.Messages));
                Assert.Equal(invalid, field.Value);
                Assert.DoesNotContain(LiveOf("Болт"), i => i.Planned);
                field.Value = "-2";
                Assert.Equal("-2", field.Value);
                // Перевод даты в будущее сам по себе не считается неверным вводом знака.
                OpTime(w.Fields).Value = RegText(w.Fields);
                Assert.Equal("2", field.Value);
                var count = _dialog.Messages.Count;
                OpTime(w.Fields).Value = TermText;
                UiThread.DoEvents();
                Assert.Equal("-2", field.Value);
                Assert.Equal(count, _dialog.Messages.Count);
                Assert.True(w.TryCommit(), string.Join(" | ", _dialog.Messages));
                Assert.Equal(-2, Assert.Single(LiveOf("Болт"), i => i.Planned).Quantity);
            }
            finally
            {
                UserSettings.Current.NumberUnitMode = oldMode;
                FieldFocus.Requested -= Requested;
                FieldFocus.Done();
            }
        });
    }

    [Theory]
    [InlineData(false, "2")]
    [InlineData(true, "2")]
    [InlineData(false, "0")]
    [InlineData(true, "0")]
    public void Ошибка_знака_планового_выбытия_сохраняется_и_запрещает_запись(bool form, string invalid)
    {
        UiThread.Run(() =>
        {
            var w = Open(Add("Болт", qty: 5));
            w.BeforeIsFormMode = form;
            OpTime(w.Fields).Value = TermText;
            var row = w.BeforeRows[0];
            row.QtyField.Value = "-3";
            FieldFocus.Target? focus = null;
            void Requested(FieldFocus.Target target) => focus = target;
            FieldFocus.Requested += Requested;
            try
            {
                row.QtyField.Value = invalid;
                Assert.False(w.TryCommit());
                UiThread.DoEvents();
                Assert.Equal(invalid, row.QtyField.Value);
                Assert.Empty(_dialog.Messages);
                Assert.NotNull(focus);
                Assert.True(focus.Flash);
                Assert.True(focus.Error);
                Assert.False(w.TryCommit());
                Assert.Equal("Число должно быть отрицательным.", Assert.Single(_dialog.Messages));
                Assert.Equal(invalid, row.QtyField.Value);
                Assert.DoesNotContain(LiveOf("Болт"), i => i.Planned);
                row.QtyField.Value = "-2";
                Assert.Equal("-2", row.QtyField.Value);
                Assert.Null(row.ValidateCurrent());
                Assert.True(w.TryCommit(), string.Join(" | ", _dialog.Messages));
                Assert.Equal(-2, Assert.Single(LiveOf("Болт"), i => i.Planned).Quantity);
            }
            finally
            {
                FieldFocus.Requested -= Requested;
                FieldFocus.Done();
            }
        });
    }

    [Fact]
    public void П1_единственная_штука_будущим_моментом_число_и_название_открыты()
    {
        var w = Open(Add("Болт", qty: 1));
        var row = w.BeforeRows[0];

        Assert.Equal("2. Удалить объекты", w.HeaderText);
        Assert.Equal("Удалить", w.OkText);
        Assert.Equal("1", row.QtyField.Value);
        Assert.True(row.QtyField.IsReadOnly);
        Assert.True(row.NameField.IsReadOnly);

        OpTime(w.Fields).Value = TermText;

        Assert.Equal(PlannedTitle, w.HeaderText);
        Assert.Equal("Удалить", w.OkText);
        Assert.Equal("-1", row.QtyField.Value);
        Assert.False(row.QtyField.IsReadOnly);
        Assert.False(row.NameField.IsReadOnly);

        // Величина и название нового объекта — свои; отрицательный знак обязателен.
        row.QtyField.Value = "-3";
        Assert.Equal("-3", row.QtyField.Value);
        row.NameField.Value = "Гайка";

        // Текущий момент — всё как было.
        OpTime(w.Fields).Value = RegText(w.Fields);

        Assert.Equal("2. Удалить объекты", w.HeaderText);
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
        Assert.Equal("Удалить", w.OkText);
        Assert.Equal("-5", row.QtyField.Value);
        Assert.False(row.QtyField.IsReadOnly);
        Assert.False(row.NameField.IsReadOnly);

        // Больше наличного — можно: выбытие замышляют впрок.
        row.QtyField.Value = "-8";
        Assert.Null(row.ValidateCurrent());

        OpTime(w.Fields).Value = RegText(w.Fields);

        Assert.Equal("2. Удалить объекты", w.HeaderText);
        Assert.Equal("5", row.QtyField.Value);
        Assert.False(row.QtyField.IsReadOnly);
        Assert.True(row.NameField.IsReadOnly);
    }

    // ================= запись: больше наличия и другое название =================

    /// <summary>
    /// −3 при наличии 1. Резервирование выключено – вещь не трогается, необязательство −3 свободно;
    /// включено – резервируются равные величины: необязательство делится на −1 (за вещью) и свободные
    /// −2 (решение пользователя, 03.10.2026).
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Запись_больше_наличия(bool reserve)
    {
        using var reserveMode = TestBase.Reserve(reserve);
        var bolt = Add("Болт", qty: 1);
        var w = Open(bolt);
        OpTime(w.Fields).Value = TermText;
        w.BeforeRows[0].QtyField.Value = "-3";

        Assert.True(w.TryCommit(), string.Join(" | ", _dialog.Messages));

        var live = LiveOf("Болт");
        var fact = Assert.Single(live, i => !i.Planned);
        Assert.Equal(1, fact.Quantity);
        var plans = live.Where(i => i.Planned).ToList();
        Assert.Equal(-3, plans.Sum(p => p.Quantity));
        if (!reserve)
        {
            Assert.Equal(bolt, fact.Id);
            Assert.False(fact.Reserved);
            Assert.False(Assert.Single(plans).Reserved);
        }
        else
        {
            Assert.Equal(2, plans.Count);
            var held = Assert.Single(plans, p => p.Reserved);
            Assert.Equal(-1, held.Quantity);
            Assert.Equal(fact.Id, held.ReserveKey);
            Assert.Equal(held.Id, fact.ReserveKey);
            Assert.Equal(-2, Assert.Single(plans, p => !p.Reserved).Quantity);
        }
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
        Assert.Empty(_dialog.Messages);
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

        Assert.Equal("2. Удалить объекты", w.HeaderText);
        Assert.Equal("Удалить", w.CommitText);

        // Фактическая единственная штука: количество — единица, заперто.
        Obj(w, "Название").Value = "Болт";
        Assert.Equal("1", Obj(w, "Количество").Value);
        Assert.True(Obj(w, "Количество").IsReadOnly);

        OpTime(w.Fields).Value = TermText;

        Assert.Equal("2. Удалить объекты", w.HeaderText);
        Assert.Equal("Удалить", w.CommitText);
        Assert.Equal("-1", Obj(w, "Количество").Value);
        Assert.False(Obj(w, "Количество").IsReadOnly);
        Assert.False(Obj(w, "Название").IsReadOnly);

        OpTime(w.Fields).Value = RegText(w.Fields);

        Assert.Equal("2. Удалить объекты", w.HeaderText);
        Assert.Equal("Удалить", w.CommitText);
        Assert.Equal("1", Obj(w, "Количество").Value);
        Assert.True(Obj(w, "Количество").IsReadOnly);
        Assert.False(Obj(w, "Название").IsReadOnly);
    }

    /// <summary>
    /// «Удалить» БЕЗ ВЫБОРА ОБЪЕКТА (ручной ввод) будущим моментом НИЧЕГО НЕ РЕЗЕРВИРУЕТ – и при
    /// включённом резервировании, хотя тёзка-вещь свободна (решение пользователя, 03.10.2026).
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void П3_ручной_ввод_будущим_моментом_не_резервирует(bool reserve)
    {
        using var reserveMode = TestBase.Reserve(reserve);
        var bolt = Add("Болт", qty: 5);
        var w = OpenManual();

        Obj(w, "Название").Value = "Болт";
        OpTime(w.Fields).Value = TermText;
        Obj(w, "Количество").Value = "-2";

        Assert.True(w.TryCommit(), string.Join(" | ", _dialog.Messages));

        var live = LiveOf("Болт");
        var fact = Assert.Single(live, i => !i.Planned);
        Assert.Equal(bolt, fact.Id);
        Assert.Equal(5, fact.Quantity);
        Assert.False(fact.Reserved);
        var plan = Assert.Single(live, i => i.Planned);
        Assert.Equal(-2, plan.Quantity);
        Assert.False(plan.Reserved);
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

        OpTime(w.Fields).Value = RegText(w.Fields);
        Assert.Equal("2", Obj(w, "Количество").Value);
        Assert.False(Obj(w, "Количество").IsReadOnly);
    }
}
