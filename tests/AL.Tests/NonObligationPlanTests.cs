using System.Globalization;
using AL.Data;
using AL.Services;
using AL.ViewModels;
using Xunit;
using Xunit.Abstractions;

namespace AL.Tests;

/// <summary>
/// НЕОБЯЗАТЕЛЬСТВА — плановые объекты без контрагента (тесты пользователя № 29–32, 15.09.2026).
/// № 29: положительное необязательство создаётся разными операциями (кроме сделок) — с указанным сроком.
/// № 30: положительное необязательство актуализируется.
/// № 31: отрицательное необязательство создаётся «Удалить» — с указанным сроком.
/// № 32: отрицательное необязательство актуализируется:
///       а) факт равен плану — факт удалён полностью, план актуализирован полностью;
///       б) факт больше — факт удалён частично, план актуализирован полностью;
///       в) факт меньше — факт удалён полностью, план актуализирован частично;
///       г) факта нет — актуализация не проведена.
/// Окна проходятся так же, как их открывает программа (конструктор, Load, правка полей, TryCommit).
/// </summary>
public sealed class NonObligationPlanTests : IDisposable
{
    private const string DateFormat = "dd-MM-yyyy HH:mm";

    private readonly TestBase _db;
    private readonly ITestOutputHelper _out;
    private readonly DateTime _t0 = new(2026, 1, 1, 10, 0, 0);
    private int _step;

    /// <summary>Срок исполнения — через десять дней, в полдень.</summary>
    private readonly DateTime _term = DateTime.Today.AddDays(10).AddHours(12);

    public NonObligationPlanTests(ITestOutputHelper output)
    {
        _db = new TestBase();
        _out = output;
        AppClock.UseSystemTime = true;
    }

    public void Dispose() => _db.Dispose();

    private DateTime Moment() => _t0.AddMinutes(++_step);

    private static readonly IReadOnlyList<PhaseValueData> NoValues = Array.Empty<PhaseValueData>();

    private string TermText => _term.ToString(DateFormat, CultureInfo.CurrentCulture);

    // ---------------- заглушки окружения окна ----------------

    private sealed class Dialog : IDialogService
    {
        public List<string> Messages { get; } = new();
        public List<string> Questions { get; } = new();
        public void ShowMessage(string message, string title = "AL") => Messages.Add(message);
        public void ShowError(string message, string title = "Ошибка") => Messages.Add(message);

        public bool Confirm(string message, string title = "Подтверждение")
        {
            Questions.Add(message);
            return true;
        }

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

    private List<int> Ints(string sql, params object[] args)
    {
        using var conn = new OleDbConnection(_db.ConnectionString);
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

    private int LastObjectId() => Ints("SELECT IIF(MAX([ID]) IS NULL, 0, MAX([ID])) FROM [Объекты]").Single();

    private int CatalogRef(string name)
        => _db.Repo.FindId("Справочник объектов", "Название", name) is { } id
            ? Convert.ToInt32(id)
            : _db.Repo.InsertReturningId("Справочник объектов", new Dictionary<string, object?> { ["Название"] = name });

    private int Add(string name, int? qty = null, double? mass = null, DateTime? operation = null)
    {
        var moment = Moment();
        _db.Repo.AddObjectsWithMerge(_db.Me, null, moment,
            new[] { new ObjectAddData(CatalogRef(name), operation ?? moment, qty, mass, null) }, NoValues, NoValues);
        return _db.Repo.FindCurrentObjectByCatalog(_db.Me, CatalogRef(name), allowNegative: true)
               ?? throw new InvalidOperationException($"объекта «{name}» нет");
    }

    /// <summary>Живые объекты названия (факт и план) — с числами и признаками.</summary>
    private List<MergeObjectInfo> LiveOf(string name)
    {
        var ids = _db.LiveObjectIds();
        return ids.Count == 0
            ? new List<MergeObjectInfo>()
            : _db.Repo.GetObjectsInfo(ids).Where(i => i.Name.Trim() == name).ToList();
    }

    private static decimal Amount(MergeObjectInfo i) => (i.Mass ?? 0d) != 0d ? (decimal)i.Mass!.Value : (i.Sum ?? 0m) != 0m ? i.Sum!.Value : i.Quantity ?? 0;

    private void Dump(string title)
    {
        _out.WriteLine(title);
        var ids = _db.LiveObjectIds();
        if (ids.Count == 0)
        {
            return;
        }

        foreach (var i in _db.Repo.GetObjectsInfo(ids))
        {
            _out.WriteLine($"  {i.Name} К={i.Quantity} М={i.Mass} Н={i.Sum} план={i.Planned} срок={i.ArrivalDate} контрагент={i.CounterpartyId}");
        }
    }

    private static FieldEntry Named(IEnumerable<FieldEntry> fields, string name) => fields.First(f => f.Name == name);

    private void Committed(bool ok, string operation)
    {
        foreach (var m in _dialog.Messages)
        {
            _out.WriteLine($"«{operation}»: {m}");
        }

        Assert.True(ok, $"«{operation}» не записалась: {string.Join(" | ", _dialog.Messages)}");
    }

    /// <summary>а) Созданы положительные необязательства: плановые, без контрагента, со сроком.</summary>
    private void AssertPositivePlans(int objectsBefore, string operation)
    {
        Dump($"после «{operation}»:");
        var created = _db.LiveObjectIds().Where(id => id > objectsBefore).ToList();
        var plans = _db.Repo.GetObjectsInfo(created).Where(i => i.Planned).ToList();
        Assert.True(plans.Count > 0, $"«{operation}»: плановый объект не создан");
        Assert.All(plans, p =>
        {
            Assert.True(Amount(p) > 0m, $"«{operation}»: «{p.Name}» не положительный");
            Assert.Equal(0, p.CounterpartyId);
            Assert.Equal(_term, p.ArrivalDate);
        });
    }

    // ================= Тест 29: создание положительного необязательства =================

    /// <summary>
    /// ПЛАНОВАЯ ОПЕРАЦИЯ НАД ФАКТИЧЕСКИМИ ОБЪЕКТАМИ НЕ ДОПУСКАЕТСЯ (решение пользователя, 15.09.2026) —
    /// в «Собрать», «Сплавить», «Разрезать», «Разделить», «Разобрать», «Расплавить», «Разложить»: они
    /// будущим сроком списывали факт сразу. Положительное необязательство создают «Добавить»,
    /// «Изменить» (над фактом — плановой копией), а прочие операции — над ПЛАНОВЫМИ объектами.
    /// </summary>
    private const string FactForbidden =
        "Плановая операция над фактическими объектами не допускается: укажите момент операции не позже момента регистрации.";

    private static readonly string[] ForbiddenOverFact =
        { "Собрать", "Сплавить", "Разрезать", "Разделить", "Разобрать", "Сплавить единицы", "Расплавить", "Разложить" };

    public static IEnumerable<object[]> PositiveOperations =>
        new[] { "Добавить", "Изменить" }.Select(o => new object[] { o, false })
            .Concat(ForbiddenOverFact.Select(o => new object[] { o, false }))
            .Concat(ForbiddenOverFact.Concat(new[] { "Изменить" }).Select(o => new object[] { o, true }));

    /// <param name="plannedSources">Исходные объекты — плановые (со сроком), иначе фактические.</param>
    [Theory]
    [MemberData(nameof(PositiveOperations))]
    public void Тест29_положительное_необязательство(string operation, bool plannedSources)
    {
        var state = NewState();
        var arrival = plannedSources ? _term : (DateTime?)null;
        FieldEntry? opField = null;
        Func<bool>? retry = null;
        int before;
        bool ok;
        switch (operation)
        {
            case "Добавить":
            {
                var catalog = new ObjectsRefViewModel(Microsoft.Extensions.Options.Options.Create(_db.DbOptions), _db.Repo, _dialog, shell: null!);
                catalog.Load();
                var w = new AddOperationViewModel(catalog, _db.Repo, state, _dialog, _shell);
                var level = w.BuildOperationLevelFields();
                opField = Named(level, "Момент операции");
                opField.Value = TermText;
                var tab = w.BuildOperationFieldsFor(null);
                Named(tab, "Название").Value = "Болт";
                Named(tab, "Количество").Value = "5";
                before = LastObjectId();
                ok = w.CommitObjects(new[] { ((IReadOnlyList<FieldEntry>)tab, (System.Data.DataRowView?)null) }, level);
                break;
            }

            case "Собрать":
            case "Сплавить":
            {
                var mix = operation == "Сплавить";
                var ids = mix
                    ? new[] { Add("Песок", mass: 10d, operation: arrival), Add("Глина", mass: 5d, operation: arrival) }
                    : new[] { Add("Болт", qty: 5, operation: arrival), Add("Гайка", qty: 3, operation: arrival) };
                var w = new MergeOperationViewModel(_db.Repo, state, _dialog, _shell, ids, mix);
                Assert.True(w.Load());
                Named(w.Fields, "Название").Value = mix ? "Смесь" : "Набор";
                Named(w.Fields, mix ? "Масса" : "Количество").Value = mix ? "15" : "1";
                opField = Named(w.OperationFields.Concat(w.Fields), "Момент операции");
                retry = w.TryCommit;
                opField.Value = TermText;
                before = LastObjectId();
                if (!plannedSources)
                {
                    Assert.Equal(TermText, opField.Value);
                    Assert.Empty(_dialog.Messages);
                    ok = w.TryCommit();
                    break;
                }
                ok = w.TryCommit();
                break;
            }

            case "Разрезать":
            case "Разделить":
            {
                var byCount = operation == "Разделить";
                var source = byCount ? Add("Болт", qty: 6, operation: arrival) : Add("Песок", mass: 10d, operation: arrival);
                var w = new SplitOperationViewModel(_db.Repo, state, _dialog, _shell, source, byCount);
                Assert.True(w.Load());
                opField = Named(w.Fields, "Момент операции");
                retry = w.TryCommit;
                opField.Value = TermText;
                if (!plannedSources)
                {
                    Assert.Equal(TermText, opField.Value);
                    Assert.Empty(_dialog.Messages);
                    before = LastObjectId();
                    ok = w.TryCommit();
                    break;
                }
                w.BeginSaveCommit();
                for (var i = 0; i < w.Parts.Count; i++)
                {
                    if (string.IsNullOrWhiteSpace(w.Parts[i].NameField.Value))
                    {
                        w.Parts[i].NameField.Value = $"Часть {i + 1}";
                    }
                }

                w.Parts[0].NameField.Value = byCount ? "Болт отделённый" : "Песок отрезанный";
                (byCount ? w.Parts[0].QtyField : w.Parts[0].MassField).Value = byCount ? "2" : "4";
                Assert.False(w.FinishSaveCommit());
                before = LastObjectId();
                ok = w.TryCommit();
                break;
            }

            case "Разобрать":
            {
                var node = Kit(arrival);
                var root = _db.Repo.GetComposition(node, 10)!;
                var w = new DisassembleOperationViewModel(_db.Repo, _dialog, _shell, root,
                    new List<(ComplectRow, IReadOnlyList<int>)> { (new ComplectRow(root.Children[0]), new[] { 0 }) });
                Assert.True(w.Load());
                retry = w.TryCommit;
                opField = Named(w.Fields, "Момент операции");
                opField.Value = TermText;
                before = LastObjectId();
                ok = w.TryCommit();
                break;
            }

            case "Сплавить единицы":
            case "Расплавить":
            {
                var units = operation == "Сплавить единицы";
                var w = new RemeltOperationViewModel(_db.Repo, state, _dialog, _shell,
                    units ? Add("Болт", qty: 5, operation: arrival) : Kit(arrival), units);
                Assert.True(w.Load());
                retry = w.TryCommit;
                w.AfterRows[0].NameField.Value = units ? "Болт плавленый" : "Сплав";
                w.AfterRows[0].MassField.Value = "3";
                opField = Named(w.Fields, "Момент операции");
                opField.Value = TermText;
                before = LastObjectId();
                ok = w.TryCommit();
                break;
            }

            case "Разложить":
            {
                var sand = Add("Песок", mass: 10d, operation: arrival);
                var clay = Add("Глина", mass: 5d, operation: arrival);
                var m = Moment();
                _db.Repo.MergeObjectParts(new[] { new MergePartInput(sand, true, null, null, null), new MergePartInput(clay, true, null, null, null) },
                    m, arrival ?? m, "Смесь", new Dictionary<string, object?>(), null, NoValues, NoValues, NoValues, mix: true, newSum: null, newQty: 0, newMass: 15d);
                var alloy = _db.Repo.FindCurrentObjectByCatalog(_db.Me, CatalogRef("Смесь"), allowNegative: true)!.Value;
                var parts = _db.Repo.GetMaterialComposition(alloy).Parts;
                var input = parts.Select((p, i) => new DecomposePartInput(p.ObjectRef, p.Name, p.Mass, null,
                    Chosen: i == 0, Quantity: p.Quantity, SourceId: p.SourceId)).ToList();
                var w = new DecomposeOperationViewModel(_db.Repo, state, _dialog, _shell, alloy, input);
                Assert.True(w.Load());
                retry = w.TryCommit;
                opField = Named(w.Fields, "Момент операции");
                opField.Value = TermText;
                before = LastObjectId();
                ok = w.TryCommit();
                break;
            }

            case "Изменить":
            {
                var w = new ModifyOperationViewModel(_db.Repo, state, _dialog, _shell, new[] { Add("Болт", qty: 5, operation: arrival) });
                Assert.True(w.Load());
                w.AfterRows[0].NameField.Value = "Болт новый";
                opField = Named(w.Fields, "Момент операции");
                opField.Value = TermText;
                before = LastObjectId();
                ok = w.TryCommit();
                break;
            }

            default:
                throw new ArgumentOutOfRangeException(nameof(operation));
        }

        if (!plannedSources && ForbiddenOverFact.Contains(operation))
        {
            // Над фактом — запрет: сообщение, курсор в «Момент операции», в базе ничего не изменилось.
            foreach (var m in _dialog.Messages)
            {
                _out.WriteLine($"«{operation}»: {m}");
            }

            Assert.False(ok);
            Assert.Equal(TermText, opField!.Value); // ошибочная дата остаётся до исправления
            Assert.NotNull(retry);
            Assert.False(retry());
            Assert.Contains(FactForbidden, _dialog.Messages);
            Assert.True(opField!.Invalid, "курсор на «Момент операции»");
            Assert.Equal(before, LastObjectId());
            return;
        }

        Committed(ok, operation);
        AssertPositivePlans(before, operation);
    }

    /// <summary>Составной «Узел» из болта и гайки (плановый, если задан срок).</summary>
    private int Kit(DateTime? arrival = null)
    {
        var a = Add("Болт", qty: 1, operation: arrival);
        var b = Add("Гайка", qty: 1, operation: arrival);
        var m = Moment();
        _db.Repo.MergeObjectParts(new[] { new MergePartInput(a, true, null, null, null), new MergePartInput(b, true, null, null, null) },
            m, arrival ?? m, "Узел", new Dictionary<string, object?>(), null, NoValues, NoValues, NoValues, newQty: 1);
        return _db.Repo.FindCurrentObjectByCatalog(_db.Me, CatalogRef("Узел"), allowNegative: true)!.Value;
    }

    // ================= Тест 30: актуализация положительного необязательства =================

    [Fact]
    public void Тест30_актуализация_положительного_необязательства()
    {
        var planned = Add("Шайба", qty: 4, operation: _term);
        var plan = _db.Repo.GetObjectsInfo(new[] { planned })[0];
        Assert.True(plan.Planned);
        Assert.Equal(0, plan.CounterpartyId);
        Dump("до актуализации:");

        var w = new ActualizeOperationViewModel(_db.Repo, NewState(), _dialog, _shell, new[] { planned });
        Assert.True(w.Load());
        Committed(w.TryCommit(), "Актуализировать");
        Dump("после актуализации:");

        // а) Необязательство актуализировано: плана нет, есть фактическая «Шайба» 4 шт.
        var live = LiveOf("Шайба");
        Assert.DoesNotContain(live, i => i.Planned);
        var fact = Assert.Single(live);
        Assert.Equal(4, fact.Quantity);
    }

    // ================= Тест 31: создание отрицательного необязательства =================

    [Fact]
    public void Тест31_отрицательное_необязательство_из_списка_объектов()
    {
        var bolt = Add("Болт", qty: 5);
        var w = new DeleteOperationViewModel(_db.Repo, NewState(), _dialog, _shell, new[] { bolt });
        Assert.True(w.Load());
        Named(w.Fields, "Момент операции").Value = TermText;
        Committed(w.TryCommit(), "Удалить");
        Dump("после «Удалить» будущим сроком:");

        var minus = Assert.Single(LiveOf("Болт"), i => i.Planned);
        Assert.True(Amount(minus) < 0m, "отрицательный плановый объект");
        Assert.Equal(-5, minus.Quantity);
        Assert.Equal(0, minus.CounterpartyId);
        Assert.Equal(_term, minus.ArrivalDate);
    }

    [Fact]
    public void Тест31_отрицательное_необязательство_по_названию()
    {
        var w = new ManualDepartureViewModel(_db.Repo, NewState(), _dialog, _shell);
        Named(w.ObjectFields, "Название").Value = "Болт";
        Named(w.ObjectFields, "Количество").Value = "3";
        Named(w.Fields, "Момент операции").Value = TermText;
        Committed(w.TryCommit(), "Удалить по названию");
        Dump("после «Удалить» по названию:");

        var minus = Assert.Single(LiveOf("Болт"), i => i.Planned);
        Assert.Equal(-3, minus.Quantity);
        Assert.Equal(0, minus.CounterpartyId);
        Assert.Equal(_term, minus.ArrivalDate);
    }

    // ================= Тест 32: актуализация отрицательного необязательства =================

    [Theory]
    [InlineData(5, "а) факт равен плану")]
    [InlineData(8, "б) факт больше плана")]
    [InlineData(3, "в) факт меньше плана")]
    [InlineData(0, "г) факта нет")]
    public void Тест32_актуализация_отрицательного_необязательства(int fact, string variant)
    {
        _out.WriteLine(variant);
        _db.Repo.RegisterPlannedDeparture(_db.Me, "Болт", 0, 5m, _term, null);
        if (fact > 0)
        {
            Add("Болт", qty: fact);
        }

        var minus = Assert.Single(LiveOf("Болт"), i => i.Planned);
        Assert.Equal(-5, minus.Quantity);
        Dump("до актуализации:");

        var w = ActualizeDeleteViewModel.TryCreate(_db.Repo, _dialog, _shell, minus.Id);
        Assert.NotNull(w);
        var ok = w!.TryCommit();
        foreach (var m in _dialog.Messages.Concat(_dialog.Questions))
        {
            _out.WriteLine("окно: " + m);
        }

        Dump("после актуализации:");
        var live = LiveOf("Болт");
        var plans = live.Where(i => i.Planned).ToList();
        var facts = live.Where(i => !i.Planned).ToList();

        switch (fact)
        {
            case 5:   // а) факт удалён полностью, план актуализирован полностью
                Assert.True(ok);
                Assert.Empty(facts);
                Assert.Empty(plans);
                break;
            case 8:   // б) факт удалён частично, план актуализирован полностью
                Assert.True(ok);
                Assert.Equal(3, Assert.Single(facts).Quantity);
                Assert.Empty(plans);
                break;
            case 3:   // в) факт удалён полностью, план актуализирован частично
                Assert.True(ok);
                Assert.Empty(facts);
                Assert.Equal(-2, Assert.Single(plans).Quantity);
                break;
            default:  // г) актуализация не проведена
                Assert.False(ok);
                Assert.Contains(_dialog.Messages, m => m.Contains("Нет фактического объекта"));
                Assert.Empty(facts);
                Assert.Equal(-5, Assert.Single(plans).Quantity);
                break;
        }
    }
}
