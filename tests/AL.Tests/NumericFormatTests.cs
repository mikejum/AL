using System;
using System.Collections.Generic;
using System.Linq;
using AL.Data;
using AL.Services;
using AL.ViewModels;
using Xunit;
using Xunit.Abstractions;

namespace AL.Tests;

/// <summary>
/// ТЕКСТ В ЧИСЛОВОМ ПОЛЕ (тесты пользователя № 16–17, 14.09.2026). Действия 2–8, где на «Станет»
/// (№ 16) либо на «Было» (№ 17) правится числовой измеритель. Название объекта меняется на новое,
/// затем в числовое поле вписывается текст «ошибка». Должно быть:
/// а) сообщение о недопустимом формате;
/// б) курсор — на ошибочное поле (поле помечено и названо окну: FieldEntry.Invalid и FieldFocus).
/// Операция при этом не записывается.
///
/// Где такого поля нет вовсе, проверять нечего: у «Разобрать» числа на обеих вкладках заперты,
/// у «Разрезать», «Разделить», «Расплавить» заперта вкладка «Было».
/// </summary>
public sealed class NumericFormatTests : IDisposable
{
    private readonly TestBase _db;
    private readonly ITestOutputHelper _out;
    private readonly DateTime _t0 = new(2026, 1, 1, 10, 0, 0);
    private int _step;

    /// <summary>Поля, которые окна просили показать курсором, пока идёт тест.</summary>
    private readonly List<FieldEntry> _focusRequests = new();

    public NumericFormatTests(ITestOutputHelper output)
    {
        _db = new TestBase();
        _out = output;
        FieldFocus.Requested += OnFocusRequested;
    }

    public void Dispose()
    {
        FieldFocus.Requested -= OnFocusRequested;
        FieldFocus.Done();
        _db.Dispose();
    }

    private void OnFocusRequested(FieldFocus.Target target)
    {
        if (target.Field is not null)
        {
            lock (_focusRequests)
            {
                _focusRequests.Add(target.Field);
            }
        }
    }

    private DateTime Moment() => _t0.AddMinutes(++_step);

    private static readonly IReadOnlyList<PhaseValueData> NoValues = Array.Empty<PhaseValueData>();

    private const string Bad = "ошибка";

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
    private IAppState NewState() => new State { CurrentSubjectId = _db.Me };

    // ---------------- данные ----------------

    private int CatalogRef(string name)
        => _db.Repo.FindId("Справочник объектов", "Название", name) is { } id
            ? Convert.ToInt32(id)
            : _db.Repo.InsertReturningId("Справочник объектов", new Dictionary<string, object?> { ["Название"] = name });

    private int Add(string name, int? qty = null, double? mass = null)
    {
        var moment = Moment();
        _db.Repo.AddObjectsWithMerge(_db.Me, null, moment,
            new[] { new ObjectAddData(CatalogRef(name), moment, qty, mass, null) }, NoValues, NoValues);
        return _db.Repo.FindCurrentObjectByCatalog(_db.Me, CatalogRef(name), allowNegative: true)
               ?? throw new InvalidOperationException($"объекта «{name}» нет");
    }

    /// <summary>Сплав песка и глины — сложный объект для «Разложить».</summary>
    private int Alloy()
    {
        var sand = Add("Песок", mass: 10d);
        var clay = Add("Глина", mass: 5d);
        var moment = Moment();
        _db.Repo.MergeObjectParts(
            new[] { new MergePartInput(sand, true, null, null, null), new MergePartInput(clay, true, null, null, null) },
            moment, moment, "Смесь", new Dictionary<string, object?>(), null, NoValues, NoValues, NoValues,
            mix: true, newSum: null, newQty: 0, newMass: 15d);
        return _db.Repo.FindCurrentObjectByCatalog(_db.Me, CatalogRef("Смесь"), allowNegative: true)
               ?? throw new InvalidOperationException("сплава нет");
    }

    // ---------------- проверка ----------------

    /// <summary>
    /// Запись не прошла, показано сообщение о формате именно этого поля, курсор идёт на поле;
    /// живые объекты — те же, что до попытки. Курсор окно ставит по ПОМЕТКЕ поля (FieldEntry.Invalid,
    /// EditFlow.FocusInvalid) либо по просьбе модели (FieldFocus) — оба пути штатные (CLAUDE.md);
    /// пометка обязательна, просьба — где окно ею пользуется.
    /// </summary>
    private void AssertFormatError(bool committed, FieldEntry field, string fieldName, IReadOnlyList<int> liveBefore,
        string? prefix = null, bool requestsFocus = true)
    {
        foreach (var m in _dialog.Messages) _out.WriteLine("сообщение: " + m);

        Assert.False(committed);
        Assert.Contains((prefix ?? string.Empty) + ObjectNumericRule.FormatMessage(fieldName), _dialog.Messages);
        Assert.True(field.Invalid, "ошибочное поле помечено — по пометке окно ставит курсор");
        if (requestsFocus)
        {
            lock (_focusRequests)
            {
                Assert.Contains(field, _focusRequests);
            }
        }

        Assert.Equal(liveBefore, _db.LiveObjectIds());
    }

    private static FieldEntry Named(IEnumerable<FieldEntry> fields, string name) => fields.First(f => f.Name == name);

    // ================= Тест 16: «Станет» =================

    [Fact]
    public void Тест16_Собрать_текст_в_пустой_массе()
    {
        var ids = new[] { Add("Болт", qty: 5), Add("Песок", mass: 10d) };
        var live = _db.LiveObjectIds();
        var w = new MergeOperationViewModel(_db.Repo, NewState(), _dialog, new Shell(), ids, mix: false);
        Assert.True(w.Load());
        Named(w.Fields, "Название").Value = "Новая смесь";
        var mass = Named(w.Fields, "Масса");
        Assert.Equal(string.Empty, mass.Value);   // поле было пустым
        mass.Value = Bad;

        AssertFormatError(w.TryCommit(), mass, "Масса", live);
    }

    [Fact]
    public void Тест16_Сплавить_текст_в_пустом_количестве()
    {
        var ids = new[] { Add("Песок", mass: 10d), Add("Глина", mass: 5d) };
        var live = _db.LiveObjectIds();
        var w = new MergeOperationViewModel(_db.Repo, NewState(), _dialog, new Shell(), ids, mix: true);
        Assert.True(w.Load());
        Named(w.Fields, "Название").Value = "Новая смесь";
        var qty = Named(w.Fields, "Количество");
        Assert.Equal(string.Empty, qty.Value);
        qty.Value = Bad;

        AssertFormatError(w.TryCommit(), qty, "Количество", live);
    }

    [Theory]
    [InlineData(false)]   // «Разрезать»
    [InlineData(true)]    // «Разделить»
    public void Тест16_Разрезать_Разделить_текст_в_числе_части(bool byCount)
    {
        // «Разрезать» весовой: у части пустое «Количество». «Разделить» штучный: пустых чисел нет —
        // поле стирают и вписывают текст, путь тот же.
        var source = byCount ? Add("Болт", qty: 6) : Add("Песок", mass: 10d);
        var live = _db.LiveObjectIds();
        var w = new SplitOperationViewModel(_db.Repo, NewState(), _dialog, new Shell(), source, byCount);
        Assert.True(w.Load());
        var part = w.Parts[0];
        part.NameField.Value = byCount ? "Болт новый" : "Песок новый";
        var field = part.QtyField;
        Assert.False(field.IsReadOnly);

        w.BeginSaveCommit();
        field.Value = Bad;
        var hadInvalid = w.FinishSaveCommit();

        Assert.True(hadInvalid || w.HasInvalid);
        var committed = !(hadInvalid || w.HasInvalid) && w.TryCommit();

        // Окно «Разрезать» ставит курсор по пометке (FinishSaveCommit → EditFlow.FocusInvalid).
        AssertFormatError(committed, field, "Количество", live, requestsFocus: false);
    }

    [Fact]
    public void Тест16_Расплавить_текст_в_пустом_количестве()
    {
        var bolts = Add("Болт", qty: 5);
        var live = _db.LiveObjectIds();
        var w = new RemeltOperationViewModel(_db.Repo, NewState(), _dialog, new Shell(), bolts, meltUnits: true);
        Assert.True(w.Load());
        var after = w.AfterRows[0];
        after.NameField.Value = "Болт плавленый";
        Assert.Equal(string.Empty, after.QtyField.Value);
        after.QtyField.Value = Bad;

        AssertFormatError(w.TryCommit(), after.QtyField, "Количество", live);
    }

    [Fact]
    public void Тест16_Разложить_текст_в_массе_вещества()
    {
        var alloy = Alloy();
        var parts = _db.Repo.GetMaterialComposition(alloy).Parts;
        var chosen = parts[0].ObjectRef;
        var input = parts.Select(p => new DecomposePartInput(p.ObjectRef, p.Name, p.Mass, null,
            Chosen: p.ObjectRef == chosen, Quantity: p.Quantity, SourceId: p.SourceId)).ToList();
        var live = _db.LiveObjectIds();

        var w = new DecomposeOperationViewModel(_db.Repo, NewState(), _dialog, new Shell(), alloy, input);
        Assert.True(w.Load());
        var part = w.Parts.First(p => !p.MassField.IsReadOnly);
        part.NameField.Value = "Вещество новое";
        part.MassField.Value = string.Empty;
        part.MassField.Value = Bad;

        AssertFormatError(w.TryCommit(), part.MassField, "Масса", live);
    }

    // ================= Тест 17: «Было» =================

    [Theory]
    [InlineData(false)]   // «Собрать»
    [InlineData(true)]    // «Сплавить»
    public void Тест17_Собрать_Сплавить_текст_в_числе_исходного(bool mix)
    {
        var sand = Add("Песок", mass: 10d);
        var ids = new[] { Add("Болт", qty: 5), sand };
        var live = _db.LiveObjectIds();
        var w = new MergeOperationViewModel(_db.Repo, NewState(), _dialog, new Shell(), ids, mix);
        Assert.True(w.Load());
        Named(w.Fields, "Название").Value = "Новая смесь";
        var row = w.BeforeRows.First(r => r.ObjectId == sand);

        // КАК В ОКНЕ: «ОК» включает режим сохранения ДО фиксации ячейки (MergeOperationView.OnOkPreview),
        // и неверный ввод «Было» не откатывается, а помечается. Без этого строка откладывает откат
        // в очередь диспетчера WPF; в полном прогоне оконные тесты уже подняли Application с живым
        // циклом в UiThread, откат шёл в чужом потоке и снимал пометку раньше проверки (26.09.2026).
        w.BeginSaveCommit();
        row.MassField.Value = Bad;

        AssertFormatError(w.TryCommit(), row.MassField, "Масса", live, prefix: "Объект «Песок»: ");
    }

    [Fact]
    public void Тест17_Разложить_текст_в_массе_исходного()
    {
        var alloy = Alloy();
        var parts = _db.Repo.GetMaterialComposition(alloy).Parts;
        var chosen = parts[0].ObjectRef;
        var input = parts.Select(p => new DecomposePartInput(p.ObjectRef, p.Name, p.Mass, null,
            Chosen: p.ObjectRef == chosen, Quantity: p.Quantity, SourceId: p.SourceId)).ToList();
        var live = _db.LiveObjectIds();

        var w = new DecomposeOperationViewModel(_db.Repo, NewState(), _dialog, new Shell(), alloy, input);
        Assert.True(w.Load());
        var before = w.BeforeRows[0];
        before.MassField.Value = Bad;

        AssertFormatError(w.TryCommit(), before.MassField, "Масса", live, prefix: "Объект «Смесь»: ");
    }
}
