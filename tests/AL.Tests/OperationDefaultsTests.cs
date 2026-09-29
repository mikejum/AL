using System;
using System.Collections.Generic;
using System.Data.OleDb;
using System.Linq;
using AL.Data;
using AL.Services;
using AL.ViewModels;
using Xunit;
using Xunit.Abstractions;

namespace AL.Tests;

/// <summary>
/// УМОЛЧАНИЯ (тест пользователя № 28, 14.09.2026). Добавлены новые свойства фазы и операции — в
/// «Умолчаниях» появились новые строки; они заполнены. Для каждой операции (каждой строки):
/// а) в окне выполнения действия («Станет») предлагается значение из «Умолчаний»;
/// б) значение записывается в базу в результате операции.
///
/// У каждой операции своё значение («Проект 9», «Место 9»…): так видно не только, что умолчание
/// подставилось, но и что взято оно из строки ИМЕННО ЭТОЙ операции.
///
/// Сделки — ПО ДЕЙСТВИЮ (решение пользователя, 14.09.2026): окно «Передать» (11), «Обменять» (12),
/// «Дать в долг» (13) берёт строку своего действия для своей стороны — свойства операции и свои
/// фазы; фазы контрагента — зеркальная строка: «Получить» (22) для 11 и 12, «Взять в долг» (25) для 13.
/// «Исправить» (16) и «Отменить» (17) фаз с полями не имеют — у них проверяется свойство операции.
/// </summary>
[Collection("Настройки программы")]
public sealed class OperationDefaultsTests : IDisposable
{
    private const string OpField = "Проект";
    private const string PhaseField = "Место";

    private static readonly int[] Numbers = { 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15, 16, 17, 21, 22, 25, 26, 27 };

    private readonly TestBase _db;
    private readonly ITestOutputHelper _out;
    private readonly DateTime _t0 = new(2026, 1, 1, 10, 0, 0);
    private int _step;
    private readonly Dictionary<string, string?> _saved = new();
    private readonly int _opFieldId;
    private readonly int _expenseFieldId;
    private readonly int _incomeFieldId;

    public OperationDefaultsTests(ITestOutputHelper output)
    {
        _db = new TestBase();
        _out = output;
        AppClock.UseSystemTime = true;

        // Новые свойства фазы (по расходу и по приходу) и операции — как их заводит окно полей.
        _opFieldId = _db.Repo.InsertReturningId("Поля операции",
            new Dictionary<string, object?> { ["Название поля"] = OpField, ["Порядок"] = 100 });
        _expenseFieldId = _db.Repo.InsertReturningId("Поля фазы",
            new Dictionary<string, object?> { ["Расходы"] = true, ["Название поля"] = PhaseField, ["Порядок"] = 100 });
        _incomeFieldId = _db.Repo.InsertReturningId("Поля фазы",
            new Dictionary<string, object?> { ["Расходы"] = false, ["Название поля"] = PhaseField, ["Порядок"] = 101 });

        // Умолчания — прямо в настройки программы, БЕЗ записи в файл: тест не должен трогать
        // настройки пользователя. Прежние значения возвращаются в Dispose.
        foreach (var n in Numbers)
        {
            foreach (var p in new[] { OpField, PhaseField })
            {
                var key = OperationDefaults.Key(n, p);
                _saved[key] = UserSettings.HasDefault(key) ? UserSettings.GetDefault(key) : null;
                UserSettings.Current.OperationDefaults[key] = Value(p, n);
            }
        }
    }

    public void Dispose()
    {
        foreach (var (key, value) in _saved)
        {
            if (value is null)
            {
                UserSettings.Current.OperationDefaults.Remove(key);
            }
            else
            {
                UserSettings.Current.OperationDefaults[key] = value;
            }
        }

        _db.Dispose();
    }

    private static string Value(string property, int number) => $"{property} {number}";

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
    private IAppState NewState() => new State { CurrentSubjectId = _db.Me };

    // ---------------- данные ----------------

    private List<string> Strings(string sql, params object[] args)
    {
        using var conn = new OleDbConnection($"Provider={_db.DbOptions.Provider};Data Source={_db.DbOptions.Path}");
        conn.Open();
        using var cmd = new OleDbCommand(sql, conn);
        foreach (var a in args)
        {
            cmd.Parameters.AddWithValue("?", a);
        }

        using var r = cmd.ExecuteReader();
        var list = new List<string>();
        while (r.Read())
        {
            list.Add(r[0] is DBNull ? string.Empty : Convert.ToString(r[0]) ?? string.Empty);
        }

        return list;
    }

    private int LastOperationId() => int.Parse(Strings("SELECT IIF(MAX([ID]) IS NULL, 0, MAX([ID])) FROM [Операции]").Single());

    private int LastUserOperation() => int.Parse(Strings("SELECT TOP 1 [ID] FROM [Операции] WHERE [Создание] = 0 ORDER BY [ID] DESC").Single());

    private int CatalogRef(string name)
        => _db.Repo.FindId("Справочник объектов", "Название", name) is { } id
            ? Convert.ToInt32(id)
            : _db.Repo.InsertReturningId("Справочник объектов", new Dictionary<string, object?> { ["Название"] = name });

    private int Add(string name, int? qty = null, double? mass = null, DateTime? operation = null, int? subject = null)
    {
        var moment = Moment();
        var who = subject ?? _db.Me;
        _db.Repo.AddObjectsWithMerge(who, null, moment,
            new[] { new ObjectAddData(CatalogRef(name), operation ?? moment, qty, mass, null) }, NoValues, NoValues);
        return _db.Repo.FindCurrentObjectByCatalog(who, CatalogRef(name), allowNegative: true)
               ?? throw new InvalidOperationException($"объекта «{name}» нет");
    }

    // ---------------- проверки ----------------

    private static string ExpenseName => PhaseFieldRule.Named(PhaseField, true);

    private static string IncomeName => PhaseFieldRule.Named(PhaseField, false);

    /// <summary>а) Поле показано и в нём — умолчание строки <paramref name="number"/>.</summary>
    private static void Offered(IEnumerable<FieldEntry> fields, string name, int number, string where)
    {
        var field = fields.FirstOrDefault(f => f.Name == name);
        Assert.True(field is not null, $"{where}: нет поля «{name}»");
        Assert.True(Value(name.StartsWith(PhaseField) ? PhaseField : OpField, number) == field!.Value,
            $"{where}: «{name}» = «{field.Value}», ожидалось «{Value(name.StartsWith(PhaseField) ? PhaseField : OpField, number)}»");
    }

    /// <summary>б) Что записано новыми операциями в значения поля (операции — после <paramref name="after"/>).</summary>
    private List<string> WrittenOperation(int after)
        => Strings("SELECT [Значение] FROM [Значения операции] WHERE [Поле] = ? AND [Операция] > ?", _opFieldId, after)
            .Distinct().OrderBy(s => s).ToList();

    private List<string> WrittenPhase(int fieldId, int after)
        => Strings("SELECT v.[Значение] FROM [Значения фазы] AS v INNER JOIN [Фаза] AS f ON v.[Фаза] = f.[ID] "
                   + "WHERE v.[Поле] = ? AND f.[Операция] > ?", fieldId, after)
            .Distinct().OrderBy(s => s).ToList();

    private void AssertWritten(int after, int[] operation, int[] expense, int[] income)
    {
        static List<string> Expected(string p, int[] ns) => ns.Select(n => Value(p, n)).Distinct().OrderBy(s => s).ToList();

        var op = WrittenOperation(after);
        var exp = WrittenPhase(_expenseFieldId, after);
        var inc = WrittenPhase(_incomeFieldId, after);
        _out.WriteLine($"записано: операция [{string.Join(", ", op)}], расход [{string.Join(", ", exp)}], приход [{string.Join(", ", inc)}]");

        Assert.Equal(Expected(OpField, operation), op);
        Assert.Equal(Expected(PhaseField, expense), exp);
        Assert.Equal(Expected(PhaseField, income), inc);
    }

    private void Committed(bool ok, string operation)
    {
        foreach (var m in _dialog.Messages)
        {
            _out.WriteLine($"«{operation}»: {m}");
        }

        Assert.True(ok, $"«{operation}» не записалась: {string.Join(" | ", _dialog.Messages)}");
    }

    private static FieldEntry Named(IEnumerable<FieldEntry> fields, string name) => fields.First(f => f.Name == name);

    // ================= операции =================

    [Fact]
    public void Добавить_1()
    {
        var catalog = new ObjectsRefViewModel(Microsoft.Extensions.Options.Options.Create(_db.DbOptions), _db.Repo, _dialog, shell: null!);
        catalog.Load();
        var w = new AddOperationViewModel(catalog, _db.Repo, NewState(), _dialog, _shell);

        var level = w.BuildOperationLevelFields();
        Offered(level, OpField, 1, "Добавить");
        Offered(level, IncomeName, 1, "Добавить");

        var tab = w.BuildOperationFieldsFor(null);
        Named(tab, "Название").Value = "Болт";
        Named(tab, "Количество").Value = "5";
        var before = LastOperationId();
        Committed(w.CommitObjects(new[] { ((IReadOnlyList<FieldEntry>)tab, (System.Data.DataRowView?)null) }, level), "Добавить");

        AssertWritten(before, operation: new[] { 1 }, expense: Array.Empty<int>(), income: new[] { 1 });
    }

    [Theory]
    [InlineData(false)]   // 2 «Собрать»
    [InlineData(true)]    // 6 «Сплавить»
    public void Собрать_2_Сплавить_6(bool mix)
    {
        var n = mix ? 6 : 2;
        var ids = mix ? new[] { Add("Песок", mass: 10d), Add("Глина", mass: 5d) } : new[] { Add("Болт", qty: 5), Add("Гайка", qty: 3) };
        var w = new MergeOperationViewModel(_db.Repo, NewState(), _dialog, _shell, ids, mix);
        Assert.True(w.Load());
        Offered(w.OperationFields, OpField, n, $"{n}");
        Offered(w.OperationFields, ExpenseName, n, $"{n}");
        Offered(w.OperationFields, IncomeName, n, $"{n}");

        Named(w.Fields, "Название").Value = mix ? "Смесь" : "Набор";
        if (mix)
        {
            Named(w.Fields, "Масса").Value = "15";
        }
        else
        {
            Named(w.Fields, "Количество").Value = "1";
        }

        var before = LastOperationId();
        Committed(w.TryCommit(), $"{n}");
        AssertWritten(before, new[] { n }, new[] { n }, new[] { n });
    }

    [Theory]
    [InlineData(false)]   // 3 «Разрезать»
    [InlineData(true)]    // 4 «Разделить»
    public void Разрезать_3_Разделить_4(bool byCount)
    {
        var n = byCount ? 4 : 3;
        var source = byCount ? Add("Болт", qty: 6) : Add("Песок", mass: 10d);
        var w = new SplitOperationViewModel(_db.Repo, NewState(), _dialog, _shell, source, byCount);
        Assert.True(w.Load());
        Offered(w.Fields, OpField, n, $"{n}");
        Offered(w.Fields, ExpenseName, n, $"{n}");
        Offered(w.Fields, IncomeName, n, $"{n}");

        var part = w.Parts[0];
        w.BeginSaveCommit();
        for (var i = 0; i < w.Parts.Count; i++)
        {
            if (string.IsNullOrWhiteSpace(w.Parts[i].NameField.Value))
            {
                w.Parts[i].NameField.Value = $"Часть {i + 1}";
            }
        }

        part.NameField.Value = byCount ? "Болт отделённый" : "Песок отрезанный";
        if (byCount)
        {
            part.QtyField.Value = "2";
        }
        else
        {
            part.MassField.Value = "4";
        }

        Assert.False(w.FinishSaveCommit());
        var before = LastOperationId();
        Committed(w.TryCommit(), $"{n}");
        AssertWritten(before, new[] { n }, new[] { n }, new[] { n });
    }

    [Fact]
    public void Разобрать_5()
    {
        var a = Add("Болт", qty: 1);
        var b = Add("Гайка", qty: 1);
        var m = Moment();
        _db.Repo.MergeObjectParts(new[] { new MergePartInput(a, true, null, null, null), new MergePartInput(b, true, null, null, null) },
            m, m, "Узел", new Dictionary<string, object?>(), null, NoValues, NoValues, NoValues, newQty: 1);
        var node = _db.Repo.FindCurrentObjectByCatalog(_db.Me, CatalogRef("Узел"))!.Value;
        var root = _db.Repo.GetObjectHistory(node, false, 10, new[] { 3, 4, 6, 7, 8 })!;
        var w = new DisassembleOperationViewModel(_db.Repo, _dialog, _shell, root,
            new List<(ComplectRow, IReadOnlyList<int>)> { (new ComplectRow(root.Children[0]), new[] { 0 }) });
        Assert.True(w.Load());
        Offered(w.Fields, OpField, 5, "5");
        Offered(w.Fields, ExpenseName, 5, "5");
        Offered(w.Fields, IncomeName, 5, "5");

        var before = LastOperationId();
        Committed(w.TryCommit(), "5");
        AssertWritten(before, new[] { 5 }, new[] { 5 }, new[] { 5 });
    }

    [Theory]
    [InlineData(true)]    // 6 «Сплавить» единицы
    [InlineData(false)]   // 7 «Расплавить»
    public void Сплавить_единицы_6_Расплавить_7(bool meltUnits)
    {
        var n = meltUnits ? 6 : 7;
        var source = meltUnits ? Add("Болт", qty: 5) : MixedAlloy();
        var w = new RemeltOperationViewModel(_db.Repo, NewState(), _dialog, _shell, source, meltUnits);
        Assert.True(w.Load());
        Offered(w.Fields, OpField, n, $"{n}");
        Offered(w.Fields, ExpenseName, n, $"{n}");
        Offered(w.Fields, IncomeName, n, $"{n}");

        var after = w.AfterRows[0];
        after.NameField.Value = meltUnits ? "Болт плавленый" : "Сплав";
        after.MassField.Value = "3";

        var before = LastOperationId();
        Committed(w.TryCommit(), $"{n}");
        AssertWritten(before, new[] { n }, new[] { n }, new[] { n });
    }

    /// <summary>Составной «Узел» из болта и гайки — объект, который можно расплавить.</summary>
    private int MixedAlloy()
    {
        var a = Add("Болт", qty: 1);
        var b = Add("Гайка", qty: 1);
        var m = Moment();
        _db.Repo.MergeObjectParts(new[] { new MergePartInput(a, true, null, null, null), new MergePartInput(b, true, null, null, null) },
            m, m, "Узел", new Dictionary<string, object?>(), null, NoValues, NoValues, NoValues, newQty: 1);
        return _db.Repo.FindCurrentObjectByCatalog(_db.Me, CatalogRef("Узел"))!.Value;
    }

    [Fact]
    public void Разложить_8()
    {
        var sand = Add("Песок", mass: 10d);
        var clay = Add("Глина", mass: 5d);
        var m = Moment();
        _db.Repo.MergeObjectParts(new[] { new MergePartInput(sand, true, null, null, null), new MergePartInput(clay, true, null, null, null) },
            m, m, "Смесь", new Dictionary<string, object?>(), null, NoValues, NoValues, NoValues, mix: true, newSum: null, newQty: 0, newMass: 15d);
        var alloy = _db.Repo.FindCurrentObjectByCatalog(_db.Me, CatalogRef("Смесь"))!.Value;
        var parts = _db.Repo.GetMaterialComposition(alloy).Parts;
        var input = parts.Select((p, i) => new DecomposePartInput(p.ObjectRef, p.Name, p.Mass, null,
            Chosen: i == 0, Quantity: p.Quantity, SourceId: p.SourceId)).ToList();
        var w = new DecomposeOperationViewModel(_db.Repo, NewState(), _dialog, _shell, alloy, input);
        Assert.True(w.Load());
        Offered(w.Fields, OpField, 8, "8");
        Offered(w.Fields, ExpenseName, 8, "8");
        Offered(w.Fields, IncomeName, 8, "8");

        var before = LastOperationId();
        Committed(w.TryCommit(), "8");
        AssertWritten(before, new[] { 8 }, new[] { 8 }, new[] { 8 });
    }

    [Fact]
    public void Изменить_9()
    {
        var w = new ModifyOperationViewModel(_db.Repo, NewState(), _dialog, _shell, new[] { Add("Болт", qty: 5) });
        Assert.True(w.Load());
        Offered(w.Fields, OpField, 9, "9");
        Offered(w.Fields, ExpenseName, 9, "9");
        Offered(w.Fields, IncomeName, 9, "9");

        w.AfterRows[0].NameField.Value = "Болт новый";
        var before = LastOperationId();
        Committed(w.TryCommit(), "9");
        AssertWritten(before, new[] { 9 }, new[] { 9 }, new[] { 9 });
    }

    [Fact]
    public void Актуализировать_10()
    {
        // Плановый объект: момент операции позже регистрации.
        var planned = Add("Шайба", qty: 3, operation: Moment().AddDays(7));
        var w = new ActualizeOperationViewModel(_db.Repo, NewState(), _dialog, _shell, new[] { planned });
        Assert.True(w.Load());
        var active = (ActualizeSideViewModel)w.GetType().GetProperty("ActiveSide")!.GetValue(w)!;
        Offered(active.BottomFields, OpField, 10, "10");
        Offered(active.BottomFields, IncomeName, 10, "10");

        var before = LastOperationId();
        Committed(w.TryCommit(), "10");
        var op = WrittenOperation(before);
        var inc = WrittenPhase(_incomeFieldId, before);
        _out.WriteLine($"записано: операция [{string.Join(", ", op)}], приход [{string.Join(", ", inc)}]");
        Assert.Equal(new[] { Value(OpField, 10) }, op);
        Assert.Equal(new[] { Value(PhaseField, 10) }, inc);
    }

    /// <summary>Свой контрагент: его учёт ведётся в этой же базе, и фазы обеих сторон пишутся сюда.</summary>
    [Fact]
    public void Передать_11()
    {
        var w = new ExchangeOperationViewModel(_db.Repo, _dialog, _shell, _db.Me, "Я сам",
            _db.AddSubject("Пётр", own: true), "Пётр", new[] { Add("Болт", qty: 5) }, Array.Empty<int>(), operationNumber: 11);
        Assert.True(w.Load());
        Offered(w.Fields, OpField, 11, "11");
        Offered(w.Fields, ExpenseName, 11, "11");
        Offered(w.GiveIncomeFields, IncomeName, 22, "11, приход получателя");

        var before = LastOperationId();
        Committed(w.TryCommit(), "11");
        AssertWritten(before, operation: new[] { 11 }, expense: new[] { 11 }, income: new[] { 22 });
    }

    [Fact]
    public void Обменять_12()
    {
        var own = _db.AddSubject("Павел", own: true);
        var bolt = Add("Болт", qty: 5);
        var nut = Add("Гайка", qty: 3, subject: own);
        var w = new ExchangeOperationViewModel(_db.Repo, _dialog, _shell, _db.Me, "Я сам", own, "Павел",
            new[] { bolt }, new[] { nut }, operationNumber: 12);
        Assert.True(w.Load());
        Offered(w.Fields, OpField, 12, "12, передача");
        Offered(w.Fields, ExpenseName, 12, "12, передача");
        Offered(w.CounterpartyFields, OpField, 12, "12, получение");
        Offered(w.CounterpartyFields, IncomeName, 12, "12, получение");
        Offered(w.GiveIncomeFields, IncomeName, 22, "12, приход контрагента");
        Offered(w.TakeExpenseFields, ExpenseName, 22, "12, расход контрагента");

        var before = LastOperationId();
        Committed(w.TryCommit(), "12");
        AssertWritten(before, operation: new[] { 12 }, expense: new[] { 12, 22 }, income: new[] { 12, 22 });
    }

    [Fact]
    public void Дать_в_долг_13()
    {
        var w = new LendOperationViewModel(_db.Repo, _dialog, _shell, _db.Me, "Я сам",
            _db.AddSubject("Пётр", own: true), "Пётр", new[] { Add("Болт", qty: 5) });
        Assert.True(w.Load());
        Offered(w.Fields, OpField, 13, "13, передача");
        Offered(w.Fields, ExpenseName, 13, "13, передача");
        Offered(w.CounterpartyFields, OpField, 13, "13, возврат");
        Offered(w.CounterpartyFields, IncomeName, 13, "13, возврат");
        Offered(w.GiveIncomeFields, IncomeName, 25, "13, приход контрагента");
        Offered(w.TakeExpenseFields, ExpenseName, 25, "13, расход контрагента");

        // Срок возврата — через неделю: получение обязано быть позже передачи.
        Named(w.CounterpartyFields, "Момент операции").Value =
            AppClock.Now.AddDays(7).ToString("dd-MM-yyyy HH:mm", System.Globalization.CultureInfo.InvariantCulture);
        var before = LastOperationId();
        Committed(w.TryCommit(), "13");
        AssertWritten(before, operation: new[] { 13 }, expense: new[] { 13, 25 }, income: new[] { 13, 25 });
    }

    [Fact]
    public void Удалить_14()
    {
        var w = new DeleteOperationViewModel(_db.Repo, NewState(), _dialog, _shell, new[] { Add("Болт", qty: 5) });
        Assert.True(w.Load());
        Offered(w.Fields, OpField, 14, "14");
        Offered(w.Fields, ExpenseName, 14, "14");

        var before = LastOperationId();
        Committed(w.TryCommit(), "14");
        AssertWritten(before, new[] { 14 }, new[] { 14 }, Array.Empty<int>());
    }

    [Fact]
    public void Удалить_по_названию_14()
    {
        Add("Болт", qty: 5);
        var w = new ManualDepartureViewModel(_db.Repo, NewState(), _dialog, _shell);
        Named(w.ObjectFields, "Название").Value = "Болт";
        Named(w.ObjectFields, "Количество").Value = "1";
        Offered(w.Fields, OpField, 14, "14 по названию");
        Offered(w.Fields, ExpenseName, 14, "14 по названию");

        var before = LastOperationId();
        Committed(w.TryCommit(), "14 по названию");
        AssertWritten(before, new[] { 14 }, new[] { 14 }, Array.Empty<int>());
    }

    [Fact]
    public void Рабочее_время_15()
    {
        var w = new WorkTimeOperationViewModel(_db.Repo, NewState(), _dialog, _shell, new[] { Add("Болт", qty: 5) });
        Assert.True(w.Load());
        Offered(w.Fields, OpField, 15, "15");
        Offered(w.Fields, ExpenseName, 15, "15");
        Offered(w.Fields, IncomeName, 15, "15");

        w.DeltaRows[0].WorkField.Value = "2";
        var before = LastOperationId();
        Committed(w.TryCommit(), "15");
        AssertWritten(before, new[] { 15 }, new[] { 15 }, new[] { 15 });
    }

    [Fact]
    public void Исправить_16()
    {
        Add("Болт", qty: 5);
        var w = new CorrectOperationViewModel(_db.Repo, NewState(), _dialog, _shell, LastUserOperation());
        Assert.True(w.Load());
        Offered(w.CorrectionFields, OpField, 16, "16");

        var before = LastOperationId();
        Committed(w.TryCommit(), "16");
        Assert.Equal(new[] { Value(OpField, 16) }, WrittenOperation(before));
    }

    [Fact]
    public void Отменить_17()
    {
        Add("Болт", qty: 5);
        var w = new UndoOperationViewModel(_db.Repo, NewState(), _dialog, _shell, LastUserOperation());
        Assert.True(w.Load());
        Offered(w.CorrectionFields, OpField, 17, "17");

        var before = LastOperationId();
        Committed(w.TryCommit(), "17");
        Assert.Equal(new[] { Value(OpField, 17) }, WrittenOperation(before));
    }

    /// <summary>«В Умолчаниях появятся новые строки»: у каждой операции пользователя — строка каждого нового свойства.</summary>
    [Fact]
    public void Строки_новых_свойств_появились_в_Умолчаниях()
    {
        var page = new DefaultsViewModel(_db.Repo, _dialog);
        Assert.True(page.Load());
        foreach (var n in new[] { 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15, 16, 17 })
        {
            Assert.Contains(page.UserRows, r => r.Key == OperationDefaults.Key(n, OpField) && r.Value == Value(OpField, n));

            // У «Исправить» и «Отменить» строк фаз нет (решение пользователя, 14.09.2026).
            if (n is 16 or 17)
            {
                Assert.DoesNotContain(page.UserRows, r => r.Key == OperationDefaults.Key(n, PhaseField));
            }
            else
            {
                Assert.Contains(page.UserRows, r => r.Key == OperationDefaults.Key(n, PhaseField) && r.Value == Value(PhaseField, n));
            }
        }
    }
}
