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
/// ТЕСТЫ ПОЛЬЗОВАТЕЛЯ № 36–38 (15.09.2026). Резервирование.
/// ПЕРЕТАСКИВАНИЕ ОТРИЦАТЕЛЬНОГО ОБЪЕКТА НА «ДОБАВИТЬ» УБРАНО (решение пользователя, 17.09.2026):
/// одноимённые отрицательный и положительный резервируются сами, равными величинами, при появлении
/// любого из них. Тесты переведены на это правило.
/// № 36: «Удалить» без выбора (Ctrl-Del) создаёт отрицательное необязательство; затем обычным
///       «Добавить» добавляют по тому же названию положительный объект:
///       а) положительный объект добавлен и зарезервирован целиком;
///       б) добавлено больше — зарезервирована часть добавленного;
///       в) добавлено меньше — зарезервирована часть отрицательного необязательства.
/// № 37: при зарезервированном отрицательном обязательстве добавляют тёзку — повторного
///       резервирования нет: добавленное свободно, прежняя пара цела.
/// № 38: зарезервированный фактический объект — в «Удалить» будущим моментом:
///       а) создан отрицательный объект;
///       б) повторного резервирования нет.
/// Окна проходятся так же, как их открывает программа (конструктор, правка полей, запись).
/// </summary>
[Collection("Настройки программы")]
public sealed class ReserveDragToAddTests : IDisposable
{
    private const string DateFormat = "dd-MM-yyyy HH:mm";

    private readonly TestBase _db;
    private readonly ITestOutputHelper _out;
    private readonly DateTime _t0 = new(2026, 1, 1, 10, 0, 0);
    private int _step;

    /// <summary>Срок исполнения — через десять дней, в полдень.</summary>
    private readonly DateTime _term = DateTime.Today.AddDays(10).AddHours(12);

    public ReserveDragToAddTests(ITestOutputHelper output)
    {
        _db = new TestBase();
        _out = output;
        AppClock.UseSystemTime = true;
        _wasReserve = UserSettings.Current.ReserveEnabled;
        UserSettings.Current.ReserveEnabled = true;   // резервирование — по параметру системы
    }

    private readonly bool _wasReserve;

    public void Dispose()
    {
        UserSettings.Current.ReserveEnabled = _wasReserve;
        _db.Dispose();
    }

    private DateTime Moment() => _t0.AddMinutes(++_step);

    private static readonly IReadOnlyList<PhaseValueData> NoValues = Array.Empty<PhaseValueData>();

    private static string Text(DateTime moment) => moment.ToString(DateFormat, CultureInfo.CurrentCulture);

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
    private IAppState NewState() => new State { CurrentSubjectId = _db.Me };

    // ---------------- данные ----------------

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

    /// <summary>Живые объекты названия у текущего субъекта (факт и план).</summary>
    private List<MergeObjectInfo> LiveOf(string name)
    {
        var ids = _db.LiveObjectIds();
        return ids.Count == 0
            ? new List<MergeObjectInfo>()
            : _db.Repo.GetObjectsInfo(ids).Where(i => i.Name.Trim() == name && i.SubjectId == _db.Me).ToList();
    }

    private MergeObjectInfo Info(int id) => _db.Repo.GetObjectsInfo(new[] { id })[0];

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
            _out.WriteLine($"  ID={i.Id} {i.Name} субъект={i.SubjectId} К={i.Quantity} план={i.Planned} срок={i.ArrivalDate} контрагент={i.CounterpartyId} Рз={i.ReserveKey}");
        }
    }

    private static FieldEntry Named(IEnumerable<FieldEntry> fields, string name) => fields.First(f => f.Name == name);

    // ---------------- окна ----------------

    /// <summary>«Удалить» без выбора (Ctrl-Del): вписать название и число, момент операции — срок.</summary>
    private MergeObjectInfo NegativeByName(string name, int qty)
    {
        var w = new ManualDepartureViewModel(_db.Repo, NewState(), _dialog, _shell);
        Named(w.ObjectFields, "Название").Value = name;
        Named(w.ObjectFields, "Количество").Value = qty.ToString(CultureInfo.InvariantCulture);
        Named(w.Fields, "Момент операции").Value = Text(_term);
        Assert.True(w.TryCommit(), string.Join(" | ", _dialog.Messages));
        Dump("после «Удалить» по названию:");

        var ground = Assert.Single(LiveOf(name));
        Assert.True(ground.Planned);
        Assert.Equal(-qty, ground.Quantity);
        Assert.Equal(0, ground.CounterpartyId);
        Assert.Equal(_term, ground.ArrivalDate);
        Assert.False(ground.Reserved);
        return ground;
    }

    /// <summary>
    /// ОБЫЧНОЕ «ДОБАВИТЬ» ТОГО ЖЕ НАЗВАНИЯ: строка справочника по названию, число — то, что впишет
    /// пользователь. Момент операции — «сейчас». Резерв ставится сам (AutoReserveOfBlock).
    /// </summary>
    private bool AddUnderGround(MergeObjectInfo ground, int qty)
    {
        var catalog = new ObjectsRefViewModel(Microsoft.Extensions.Options.Options.Create(_db.DbOptions), _db.Repo, _dialog, shell: null!);
        catalog.Load();
        var w = new AddOperationViewModel(catalog, _db.Repo, NewState(), _dialog, _shell);
        var level = w.BuildOperationLevelFields();

        var row = catalog.View?.Cast<DataRowView>()
            .FirstOrDefault(r => string.Equals(r[catalog.UniqueColumn]?.ToString()?.Trim(), ground.Name.Trim(), StringComparison.OrdinalIgnoreCase));
        Assert.NotNull(row);

        var tab = w.BuildOperationFieldsFor(row);
        Assert.Equal(ground.Name.Trim(), Named(tab, "Название").Value.Trim());
        Named(tab, "Количество").Value = qty.ToString(CultureInfo.InvariantCulture);

        return w.CommitObjects(new[] { ((IReadOnlyList<FieldEntry>)tab, (DataRowView?)row) }, level);
    }

    // ================= Тест 36 =================

    [Fact]
    public void Тест36_добавлено_ровно_столько_же_резервируется_целиком()
    {
        var ground = NegativeByName("Кирпич", 10);

        Assert.True(AddUnderGround(ground, 10), string.Join(" | ", _dialog.Messages));
        Dump("после «Добавить» под основание:");

        // а) положительный объект добавлен и стал резервом основания. Основание существовало до
        // операции — в живущий объект резерв не вписывается: его заменило такое же (авто-изменение),
        // тот же срок и та же величина.
        var reserve = Assert.Single(LiveOf("Кирпич"), i => !i.Planned);
        Assert.Equal(10, reserve.Quantity);
        var plan = Assert.Single(LiveOf("Кирпич"), i => i.Planned);
        Assert.Equal(-10, plan.Quantity);
        Assert.Equal(_term, plan.ArrivalDate);
        Assert.Equal(plan.Id, reserve.ReserveKey);
        Assert.Equal(reserve.Id, plan.ReserveKey);
        Assert.Equal(9, _db.OperationThatCreated(plan.Id));
    }

    [Fact]
    public void Тест36б_добавлено_больше_резервируется_часть_добавленного()
    {
        var ground = NegativeByName("Кирпич", 4);

        Assert.True(AddUnderGround(ground, 10), string.Join(" | ", _dialog.Messages));
        Dump("после «Добавить» 10 под основание −4:");

        // а) добавлено: 10 положительных, из них 4 — резерв, 6 свободны
        var factual = LiveOf("Кирпич").Where(i => !i.Planned).ToList();
        Assert.Equal(2, factual.Count);
        Assert.Equal(10, factual.Sum(i => i.Quantity ?? 0));

        var reserve = Assert.Single(factual, i => i.Reserved);
        var free = Assert.Single(factual, i => !i.Reserved);
        Assert.Equal(4, reserve.Quantity);
        Assert.Equal(6, free.Quantity);

        // б) основание не делилось: целиком, со взаимной ссылкой (заменено такой же — авто-изменение)
        var plan = Assert.Single(LiveOf("Кирпич"), i => i.Planned);
        Assert.Equal(-4, plan.Quantity);
        Assert.Equal(_term, plan.ArrivalDate);
        Assert.Equal(plan.Id, reserve.ReserveKey);
        Assert.Equal(reserve.Id, plan.ReserveKey);
        Assert.Equal(ObjectReserve.Free, free.ReserveKey);
    }

    [Fact]
    public void Тест36в_добавлено_меньше_резервируется_часть_необязательства()
    {
        var ground = NegativeByName("Кирпич", 10);

        Assert.True(AddUnderGround(ground, 3), string.Join(" | ", _dialog.Messages));
        Dump("после «Добавить» 3 под основание −10:");

        // а) добавлен положительный объект целиком — он и есть резерв
        var reserve = Assert.Single(LiveOf("Кирпич"), i => !i.Planned);
        Assert.Equal(3, reserve.Quantity);
        Assert.True(reserve.Reserved);

        // в) делилось необязательство: прежнее выбыло, −3 зарезервировано, −7 свободно, срок тот же
        Assert.False(Info(ground.Id).Available);
        var plans = LiveOf("Кирпич").Where(i => i.Planned).ToList();
        Assert.Equal(2, plans.Count);

        var covered = Assert.Single(plans, i => i.Reserved);
        var rest = Assert.Single(plans, i => !i.Reserved);
        Assert.Equal(-3, covered.Quantity);
        Assert.Equal(-7, rest.Quantity);
        Assert.All(plans, p =>
        {
            Assert.Equal(_term, p.ArrivalDate);
            Assert.Equal(0, p.CounterpartyId);
        });

        Assert.Equal(covered.Id, reserve.ReserveKey);
        Assert.Equal(reserve.Id, covered.ReserveKey);
        Assert.Equal(ObjectReserve.Free, rest.ReserveKey);
    }

    // ================= Тест 37 =================

    [Fact]
    public void Тест37_зарезервированное_обязательство_повторно_не_резервируется()
    {
        // Зарезервированное отрицательное обязательство: плановая передача вещи контрагенту.
        var mate = _db.AddSubject("Иван", own: true);
        var brick = Add("Кирпич", 10);
        var reg = Moment();
        _db.Repo.ExchangePlanned(_db.Me, mate,
            new[] { new MergePartInput(brick, true, null, null, null) }, Array.Empty<MergePartInput>(),
            new ExchangeSideInput(reg, _term, null, NoValues, NoValues, NoValues),
            new ExchangeSideInput(reg, _term, null, NoValues, NoValues, NoValues),
            operationNumber: 11);
        Dump("после плановой передачи:");

        var obligation = Assert.Single(LiveOf("Кирпич"), i => i.Planned);
        var reserve = Assert.Single(LiveOf("Кирпич"), i => !i.Planned);
        Assert.Equal(-10, obligation.Quantity);
        Assert.Equal(mate, obligation.CounterpartyId);
        Assert.Equal(reserve.Id, obligation.ReserveKey);
        var objectsBefore = _db.LiveObjectIds();

        // Добавили тёзку обычным «Добавить».
        var ok = AddUnderGround(obligation, 10);
        Dump("после «Добавить» тёзки зарезервированного обязательства:");

        // Повторного резервирования нет: добавленное свободно (с резервом оно и не соединилось).
        Assert.True(ok, string.Join(" | ", _dialog.Messages));
        var added = Assert.Single(LiveOf("Кирпич"), i => !i.Planned && !objectsBefore.Contains(i.Id));
        Assert.Equal(10, added.Quantity);
        Assert.False(added.Reserved);

        // Прежняя пара нетронута.
        Assert.Equal(reserve.Id, Info(obligation.Id).ReserveKey);
        Assert.Equal(obligation.Id, Info(reserve.Id).ReserveKey);
    }

    // ================= Тест 38 =================

    [Fact]
    public void Тест38_зарезервированный_факт_в_Удалить_будущим_моментом()
    {
        // Зарезервированный факт: «Удалить» будущим моментом (тест 35).
        var first = new DeleteOperationViewModel(_db.Repo, NewState(), _dialog, _shell, new[] { Add("Болт", 5) });
        Assert.True(first.Load());
        Named(first.Fields, "Момент операции").Value = Text(_term);
        Assert.True(first.TryCommit(), string.Join(" | ", _dialog.Messages));

        var fact = Assert.Single(LiveOf("Болт"), i => !i.Planned);
        var firstGround = Assert.Single(LiveOf("Болт"), i => i.Planned);
        Assert.Equal(firstGround.Id, fact.ReserveKey);
        Assert.Equal(fact.Id, firstGround.ReserveKey);
        Dump("зарезервированный факт:");

        // Его же — в «Удалить», другой будущий момент.
        var secondTerm = _term.AddDays(2);
        var w = new DeleteOperationViewModel(_db.Repo, NewState(), _dialog, _shell, new[] { fact.Id });
        Assert.True(w.Load());
        Named(w.Fields, "Момент операции").Value = Text(secondTerm);
        Assert.Equal("Создать", w.OkText);
        Assert.True(w.TryCommit(), string.Join(" | ", _dialog.Messages));
        Dump("после второго «Удалить» будущим моментом:");

        // а) создан отрицательный объект: необязательство −5 со вторым сроком
        var grounds = LiveOf("Болт").Where(i => i.Planned).ToList();
        Assert.Equal(2, grounds.Count);
        var second = Assert.Single(grounds, g => g.Id != firstGround.Id);
        Assert.Equal(-5, second.Quantity);
        Assert.Equal(0, second.CounterpartyId);
        Assert.Equal(secondTerm, second.ArrivalDate);

        // б) повторного резервирования нет: второе основание свободно, факт тот же с прежней ссылкой
        Assert.Equal(ObjectReserve.Free, second.ReserveKey);
        var after = Assert.Single(LiveOf("Болт"), i => !i.Planned);
        Assert.Equal(fact.Id, after.Id);
        Assert.Equal(5, after.Quantity);
        Assert.Equal(firstGround.Id, after.ReserveKey);
        Assert.Equal(fact.Id, Info(firstGround.Id).ReserveKey);
    }
}
