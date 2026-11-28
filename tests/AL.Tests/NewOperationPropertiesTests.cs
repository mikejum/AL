using AL.Data;
using AL.Services;
using AL.ViewModels;
using Xunit;
using Xunit.Abstractions;

namespace AL.Tests;

/// <summary>
/// ТЕСТ ПОЛЬЗОВАТЕЛЯ № 41 (16.09.2026). Новые свойства в справочниках операций и фаз (в корне):
/// а) во вторых окнах операций свойства появились — сначала свойства операции, за ними фаз;
/// б) в «Умолчаниях» появились новые строки: каждое свойство у каждой операции, но свойство фазы —
///    только у той операции, у которой эта фаза есть («Добавить» без расхода, «Удалить» без
///    прихода, «Исправить» и «Отменить» без фаз);
/// в) новые строки заполнены умолчаниями по образцу имеющихся: «[Разобрали]» и т. п.
///
/// Умолчания новых свойств НЕ задаются заранее: проверяется именно то, что Система подставит сама.
/// Названия свойств — свои у каждой стороны, чтобы было видно, какая фаза попала в окно.
/// </summary>
[Collection("Настройки программы")]
public sealed class NewOperationPropertiesTests : IDisposable
{
    private const string OpField = "Исполнитель";
    private const string ExpenseField = "Склад отгрузки";
    private const string IncomeField = "Склад приёмки";

    private static readonly int[] UserNumbers = { 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15, 16, 17, 22, 25, 26, 27, 34 };

    private readonly TestBase _db;
    private readonly ITestOutputHelper _out;
    private readonly DateTime _t0 = new(2026, 1, 1, 10, 0, 0);
    private int _step;
    private readonly Dictionary<string, string> _saved = new();

    public NewOperationPropertiesTests(ITestOutputHelper output)
    {
        _db = new TestBase();
        _out = output;
        AppClock.UseSystemTime = true;

        // Свойства заводим так же, как окно справочника полей (ReferenceNavViewModel.CreateField).
        _db.Repo.InsertReturningId("Поля операции",
            new Dictionary<string, object?> { ["Название поля"] = OpField, ["Порядок"] = 100 });
        _db.Repo.EnsureFieldDictionary(OpField);
        _db.Repo.InsertReturningId("Поля фазы",
            new Dictionary<string, object?> { ["Название поля"] = ExpenseField, ["Расходы"] = true, ["Порядок"] = 100 });
        _db.Repo.EnsureFieldDictionary(ExpenseField);
        _db.Repo.InsertReturningId("Поля фазы",
            new Dictionary<string, object?> { ["Название поля"] = IncomeField, ["Расходы"] = false, ["Порядок"] = 101 });
        _db.Repo.EnsureFieldDictionary(IncomeField);

        // Умолчаний по новым свойствам быть не должно — ни от прошлых запусков, ни у пользователя.
        // Прежние записи возвращаются в Dispose.
        foreach (var n in UserNumbers)
        {
            foreach (var p in new[] { OpField, ExpenseField, IncomeField })
            {
                var key = OperationDefaults.Key(n, p);
                if (UserSettings.HasDefault(key))
                {
                    _saved[key] = UserSettings.GetDefault(key);
                    UserSettings.Current.OperationDefaults.Remove(key);
                }
            }
        }
    }

    public void Dispose()
    {
        foreach (var (key, value) in _saved)
        {
            UserSettings.Current.OperationDefaults[key] = value;
        }

        _db.Dispose();
    }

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

    private int Add(string name, int? qty = null, double? mass = null, DateTime? operation = null, int? subject = null)
    {
        var moment = Moment();
        var who = subject ?? _db.Me;
        _db.Repo.AddObjectsWithMerge(who, null, moment,
            new[] { new ObjectAddData(CatalogRef(name), operation ?? moment, qty, mass, null) }, NoValues, NoValues);
        return _db.Repo.GetObjectsInfo(_db.LiveObjectIds())
            .Where(i => i.Name.Trim() == name && i.SubjectId == who).Max(i => i.Id);
    }

    private int Merge(string name, bool mix, params int[] ids)
    {
        var m = Moment();
        _db.Repo.MergeObjectParts(ids.Select(i => new MergePartInput(i, true, null, null, null)).ToList(),
            m, m, name, new Dictionary<string, object?>(), null, NoValues, NoValues, NoValues,
            mix: mix, newSum: null, newQty: mix ? 0 : 1, newMass: mix ? 15d : null);
        return _db.Repo.FindCurrentObjectByCatalog(_db.Me, CatalogRef(name), allowNegative: true)!.Value;
    }

    /// <summary>Образец умолчания Системы — текст операции, как у «Комментария»: «[Разобрали]» и т. п.</summary>
    private static string Sample(int number) => OperationDefaults.CommentFallback(number);

    private static string ExpenseName => PhaseFieldRule.Named(ExpenseField, true);

    private static string IncomeName => PhaseFieldRule.Named(IncomeField, false);

    // ---------------- окна ----------------

    /// <summary>Набор полей второго окна: где он, чьи умолчания в нём и какие фазы у него ожидаются.</summary>
    private sealed record FieldSet(string Where, IReadOnlyList<FieldEntry> Fields, int Number,
        bool Operation, bool Expense, bool Income);

    private IReadOnlyList<FieldSet> Window(string name)
    {
        switch (name)
        {
            case "1. Добавить":
            {
                var catalog = new ObjectsRefViewModel(Microsoft.Extensions.Options.Options.Create(_db.DbOptions), _db.Repo, _dialog, shell: null!);
                catalog.Load();
                var w = new AddOperationViewModel(catalog, _db.Repo, NewState(), _dialog, _shell);
                return new[] { new FieldSet(name, w.BuildOperationLevelFields(), 1, true, false, true) };
            }
            case "2. Собрать":
            case "6. Сплавить":
            {
                var mix = name.StartsWith("6");
                var ids = mix ? new[] { Add("Песок", mass: 10d), Add("Глина", mass: 5d) } : new[] { Add("Болт", qty: 5), Add("Гайка", qty: 3) };
                var w = new MergeOperationViewModel(_db.Repo, NewState(), _dialog, _shell, ids, mix);
                Assert.True(w.Load());
                return new[] { new FieldSet(name, w.OperationFields, mix ? 6 : 2, true, true, true) };
            }
            case "3. Разрезать":
            case "4. Разделить":
            {
                var byCount = name.StartsWith("4");
                var w = new SplitOperationViewModel(_db.Repo, NewState(), _dialog, _shell,
                    byCount ? Add("Болт", qty: 6) : Add("Песок", mass: 10d), byCount);
                Assert.True(w.Load());
                return new[] { new FieldSet(name, w.Fields, byCount ? 4 : 3, true, true, true) };
            }
            case "5. Разобрать":
            {
                var node = Merge("Узел", false, Add("Болт", qty: 1), Add("Гайка", qty: 1));
                var root = _db.Repo.GetComposition(node, 10)!;
                var w = new DisassembleOperationViewModel(_db.Repo, _dialog, _shell, root,
                    new List<(ComplectRow, IReadOnlyList<int>)> { (new ComplectRow(root.Children[0]), new[] { 0 }) });
                Assert.True(w.Load());
                return new[] { new FieldSet(name, w.Fields, 5, true, true, true) };
            }
            case "7. Расплавить":
            {
                var node = Merge("Узел", false, Add("Болт", qty: 1), Add("Гайка", qty: 1));
                var w = new RemeltOperationViewModel(_db.Repo, NewState(), _dialog, _shell, node, meltUnits: false);
                Assert.True(w.Load());
                return new[] { new FieldSet(name, w.Fields, 7, true, true, true) };
            }
            case "8. Разложить":
            {
                var alloy = Merge("Смесь", true, Add("Песок", mass: 10d), Add("Глина", mass: 5d));
                var parts = _db.Repo.GetMaterialComposition(alloy).Parts;
                var input = parts.Select((p, i) => new DecomposePartInput(p.ObjectRef, p.Name, p.Mass, null,
                    Chosen: i == 0, Quantity: p.Quantity, SourceId: p.SourceId)).ToList();
                var w = new DecomposeOperationViewModel(_db.Repo, NewState(), _dialog, _shell, alloy, input);
                Assert.True(w.Load());
                return new[] { new FieldSet(name, w.Fields, 8, true, true, true) };
            }
            case "9. Изменить":
            {
                var w = new ModifyOperationViewModel(_db.Repo, NewState(), _dialog, _shell, new[] { Add("Болт", qty: 5) });
                Assert.True(w.Load());
                return new[] { new FieldSet(name, w.Fields, 9, true, true, true) };
            }
            case "10. Актуализировать":
            {
                var planned = Add("Шайба", qty: 3, operation: DateTime.Today.AddDays(7).AddHours(12));
                var w = new ActualizeOperationViewModel(_db.Repo, NewState(), _dialog, _shell, new[] { planned });
                Assert.True(w.Load());
                var active = (ActualizeSideViewModel)w.GetType().GetProperty("ActiveSide")!.GetValue(w)!;
                // «Станет» — свойство операции, расход (выбывает план; 20.10.2026) и приход.
                return new[] { new FieldSet(name, active.BottomFields, 10, true, true, true) };
            }
            case "11. Передать":
            {
                var w = new ExchangeOperationViewModel(_db.Repo, _dialog, _shell, _db.Me, "Я сам",
                    _db.AddSubject("Пётр", own: true), "Пётр", new[] { Add("Болт", qty: 5) }, Array.Empty<int>(), operationNumber: 11);
                Assert.True(w.Load());
                return new[]
                {
                    new FieldSet(name, w.Fields, 11, true, true, false),
                    new FieldSet(name + ", приход получателя", w.GiveIncomeFields, 22, false, false, true)
                };
            }
            case "12. Обменять":
            {
                var own = _db.AddSubject("Павел", own: true);
                var w = new ExchangeOperationViewModel(_db.Repo, _dialog, _shell, _db.Me, "Я сам", own, "Павел",
                    new[] { Add("Болт", qty: 5) }, new[] { Add("Гайка", qty: 3, subject: own) }, operationNumber: 12);
                Assert.True(w.Load());
                return new[]
                {
                    new FieldSet(name + ", передача", w.Fields, 12, true, true, false),
                    new FieldSet(name + ", получение", w.CounterpartyFields, 12, true, false, true),
                    new FieldSet(name + ", приход контрагента", w.GiveIncomeFields, 22, false, false, true),
                    new FieldSet(name + ", расход контрагента", w.TakeExpenseFields, 22, false, true, false)
                };
            }
            case "13. Дать в долг":
            {
                var w = new LendOperationViewModel(_db.Repo, _dialog, _shell, _db.Me, "Я сам",
                    _db.AddSubject("Пётр", own: true), "Пётр", new[] { Add("Болт", qty: 5) });
                Assert.True(w.Load());
                return new[]
                {
                    new FieldSet(name + ", передача", w.Fields, 13, true, true, false),
                    new FieldSet(name + ", возврат", w.CounterpartyFields, 13, true, false, true),
                    new FieldSet(name + ", приход контрагента", w.GiveIncomeFields, 25, false, false, true),
                    new FieldSet(name + ", расход контрагента", w.TakeExpenseFields, 25, false, true, false)
                };
            }
            case "14. Удалить":
            {
                var w = new DeleteOperationViewModel(_db.Repo, NewState(), _dialog, _shell, new[] { Add("Болт", qty: 5) });
                Assert.True(w.Load());
                return new[] { new FieldSet(name, w.Fields, 14, true, true, false) };
            }
            case "14. Удалить по названию":
            {
                var w = new ManualDepartureViewModel(_db.Repo, NewState(), _dialog, _shell);
                return new[] { new FieldSet(name, w.Fields, 14, true, true, false) };
            }
            case "15. Выполнить работу":
            {
                // ТЕСТ 395 (ошибка пользователя, 20.10.2026): свойств фаз не было – акт «Начислить труд» имеет обе.
                _db.Repo.EnsureSelfSubjectObject();
                var self = _db.Repo.GetObjectsInfo(_db.LiveObjectIds()).Single(i => i.Name.Trim() == "Я сам").Id;
                var w = new DoWorkOperationViewModel(_db.Repo, _dialog, _shell, _db.Me,
                    new[] { new WorkTool(self, "Я сам", true, null, null, null, false) }, new[] { Add("Болт", qty: 5) },
                    Array.Empty<WorkPaymentDraft>());
                Assert.True(w.Load());
                return new[] { new FieldSet(name, w.Fields, 34, true, true, true) };
            }
            case "По названиям: передать":
            case "По названиям: получить":
            case "По названиям: обменять":
            case "По названиям: дать в долг":
            case "По названиям: взять в долг":
            {
                // ТЕСТ 395: окна сделок по названиям (Ctrl+) – свойства операции и своей фазы у каждой таблицы.
                var peter = _db.AddSubject("Пётр");
                var transfer = name.EndsWith("передать");
                var receive = name.EndsWith("получить");
                var lend = name.EndsWith("дать в долг") && !name.EndsWith("взять в долг");
                var borrow = name.EndsWith("взять в долг");
                var w = new ManualExchangeViewModel(_db.Repo, NewState(), _dialog, _shell, peter, "Пётр",
                    oneWay: transfer || receive, receive: receive, borrow: borrow, lend: lend);
                var number = borrow ? 25 : receive ? 22 : lend ? 13 : transfer ? 11 : 12;
                var giveIncome = receive || borrow;
                var sets = new List<FieldSet> { new(name + ", первая таблица", w.GiveOpFields, number, true, !giveIncome, giveIncome) };
                if (!transfer && !receive)
                {
                    sets.Add(new FieldSet(name + ", вторая таблица", w.ReceiveOpFields, number, true, giveIncome, !giveIncome));
                }

                return sets;
            }
            case "16. Исправить":
            {
                Add("Болт", qty: 5);
                var w = new CorrectOperationViewModel(_db.Repo, NewState(), _dialog, _shell, LastUserOperation());
                Assert.True(w.Load());
                return new[] { new FieldSet(name, w.CorrectionFields, 16, true, false, false) };
            }
            case "17. Отменить":
            {
                Add("Болт", qty: 5);
                var w = new UndoOperationViewModel(_db.Repo, NewState(), _dialog, _shell, LastUserOperation());
                Assert.True(w.Load());
                return new[] { new FieldSet(name, w.CorrectionFields, 17, true, false, false) };
            }
            default:
                throw new ArgumentOutOfRangeException(nameof(name));
        }
    }

    private int LastUserOperation()
    {
        var t = _db.Repo.Query("SELECT TOP 1 [ID] FROM [Операции] WHERE [Создание] = 0 ORDER BY [ID] DESC", Array.Empty<object?>());
        return Convert.ToInt32(t.Rows[0][0]);
    }

    public static IEnumerable<object[]> Windows => new[]
    {
        "1. Добавить", "2. Собрать", "3. Разрезать", "4. Разделить", "5. Разобрать", "6. Сплавить",
        "7. Расплавить", "8. Разложить", "9. Изменить", "10. Актуализировать", "11. Передать",
        "12. Обменять", "13. Дать в долг", "14. Удалить", "14. Удалить по названию",
        "15. Выполнить работу", "По названиям: передать", "По названиям: получить", "По названиям: обменять",
        "По названиям: дать в долг", "По названиям: взять в долг",
        "16. Исправить", "17. Отменить"
    }.Select(w => new object[] { w });

    // ================= а) и в) во вторых окнах =================

    [Theory]
    [MemberData(nameof(Windows))]
    public void Тест41а_свойства_во_втором_окне_сначала_операции_затем_фаз(string window)
    {
        var failures = new List<string>();

        foreach (var set in Window(window))
        {
            var names = set.Fields.Select(f => f.Name).ToList();
            _out.WriteLine($"«{set.Where}»: {string.Join(" | ", set.Fields.Select(f => $"{f.Name}={f.Value}"))}");

            int Index(string field) => names.IndexOf(field);

            void Expect(string field, bool present)
            {
                var at = Index(field);
                if (present && at < 0)
                {
                    failures.Add($"«{set.Where}»: нет свойства «{field}»");
                }
                else if (!present && at >= 0)
                {
                    failures.Add($"«{set.Where}»: лишнее свойство «{field}» — такой фазы у операции нет");
                }
                else if (present)
                {
                    // в) Умолчание — образец операции («[Разобрали]» и т. п.).
                    var value = set.Fields[at].Value;
                    if (!string.Equals(value, Sample(set.Number), StringComparison.Ordinal))
                    {
                        failures.Add($"«{set.Where}»: «{field}» = «{value}», ожидалось «{Sample(set.Number)}»");
                    }
                }
            }

            Expect(OpField, set.Operation);
            Expect(ExpenseName, set.Expense);
            Expect(IncomeName, set.Income);

            // а) Сначала свойства операции, за ними свойства фаз.
            var op = Index(OpField);
            foreach (var phase in new[] { ExpenseName, IncomeName }.Select(Index).Where(i => i >= 0))
            {
                if (op >= 0 && phase < op)
                {
                    failures.Add($"«{set.Where}»: свойство фазы стоит выше свойства операции");
                }
            }
        }

        Assert.True(failures.Count == 0, string.Join("; ", failures));
    }

    // ================= б) и в) в «Умолчаниях» =================

    /// <summary>Какие фазы есть у операции пользователя: приход, расход.</summary>
    private static (bool Income, bool Expense) Sides(int number) => number switch
    {
        1 => (true, false),                // Добавить
        11 or 13 or 14 => (false, true),   // Передать, Дать в долг, Удалить
        16 or 17 => (false, false),        // Исправить, Отменить — фаз со свойствами нет
        22 or 25 => (true, false),         // Получить, Взять в долг
        _ => (true, true)
    };

    /// <summary>
    /// ТЕСТ 395 (ошибка пользователя, 20.10.2026): свойства фаз «Выполнить работу» пишутся в акт «Начислить труд» (обе фазы), свойства
    /// операции и прихода окна «Получить» по названиям – в его операцию.
    /// </summary>
    [Fact]
    public void Тест395_свойства_фаз_Выполнить_работу_и_сделок_по_названиям_пишутся()
    {
        string? Value(int operationNumber, bool? expense, string field)
        {
            var phase = expense is bool e
                ? $"SELECT v.[Значение] FROM ((([Значения фазы] AS v INNER JOIN [Фаза] AS f ON v.[Фаза] = f.[ID]) "
                  + "INNER JOIN [Операции] AS o ON f.[Операция] = o.[ID]) INNER JOIN [Поля фазы] AS p ON v.[Поле] = p.[ID]) "
                  + $"WHERE o.[Номер операции] = {operationNumber} AND f.[Расход] = {(e ? "True" : "False")} AND p.[Название поля] = ?"
                : "SELECT v.[Значение] FROM (([Значения операции] AS v INNER JOIN [Операции] AS o ON v.[Операция] = o.[ID]) "
                  + "INNER JOIN [Поля операции] AS p ON v.[Поле] = p.[ID]) "
                  + $"WHERE o.[Номер операции] = {operationNumber} AND p.[Название поля] = ?";
            var t = _db.Repo.Query(phase, new object?[] { field });
            return t.Rows.Count == 0 ? null : t.Rows[0][0]?.ToString();
        }

        // «Выполнить работу»: расход и приход – в акт 34.
        _db.Repo.EnsureSelfSubjectObject();
        var self = _db.Repo.GetObjectsInfo(_db.LiveObjectIds()).Single(i => i.Name.Trim() == "Я сам").Id;
        var work = new DoWorkOperationViewModel(_db.Repo, _dialog, _shell, _db.Me,
            new[] { new WorkTool(self, "Я сам", true, null, null, null, false) }, new[] { Add("Болт", qty: 5) },
            Array.Empty<WorkPaymentDraft>());
        Assert.True(work.Load());
        work.Fields.Single(f => f.Name == ExpenseName).Value = "Цех 1";
        work.Fields.Single(f => f.Name == IncomeName).Value = "Цех 2";
        work.LabourField.Value = "2";
        Assert.True(work.TryCommit(), string.Join(" | ", _dialog.Messages));
        Assert.Equal("Цех 1", Value(OperationLabor.Operation, true, ExpenseField));
        Assert.Equal("Цех 2", Value(OperationLabor.Operation, false, IncomeField));

        // «Получить» по названиям: свойство операции и прихода – в операцию получения.
        var peter = _db.AddSubject("Пётр");
        var receive = new ManualExchangeViewModel(_db.Repo, NewState(), _dialog, _shell, peter, "Пётр", oneWay: true, receive: true);
        receive.GiveFields.First(f => f.Name == "Название").Value = "Гвоздь";
        receive.GiveFields.First(f => f.Name == "Количество").Value = "3";
        receive.GiveOpFields.Single(f => f.Name == OpField).Value = "Иванов";
        receive.GiveOpFields.Single(f => f.Name == IncomeName).Value = "Склад 3";
        Assert.True(receive.TryCommit(), string.Join(" | ", _dialog.Messages));
        Assert.Equal("Склад 3", Value(OperationVerbs.Transfer, false, IncomeField));
        Assert.Equal("Иванов", Value(OperationVerbs.Transfer, null, OpField));

        // «Актуализировать» положительного плана (20.10.2026): свойства расхода – в фазу расхода операции 10, прихода – в приход.
        var planned = Add("Шайба", qty: 3, operation: DateTime.Today.AddDays(7).AddHours(12));
        var actualize = new ActualizeOperationViewModel(_db.Repo, NewState(), _dialog, _shell, new[] { planned });
        Assert.True(actualize.Load());
        var stanet = (ActualizeSideViewModel)actualize.GetType().GetProperty("ActiveSide")!.GetValue(actualize)!;
        stanet.BottomFields.Single(f => f.Name == ExpenseName).Value = "План исполнен";
        stanet.BottomFields.Single(f => f.Name == IncomeName).Value = "Склад 4";
        Assert.True(actualize.TryCommit(), string.Join(" | ", _dialog.Messages));
        Assert.Equal("План исполнен", Value(10, true, ExpenseField));
        Assert.Equal("Склад 4", Value(10, false, IncomeField));
    }

    /// <summary>
    /// ТЕСТ 396 (решение пользователя, 20.10.2026): «Детализация» операции – свойства фаз в нижней таблице за свойствами операции
    /// (расход, затем приход; имя со стороной), а не отдельной таблицей внутри ярлыков «Было/Стало».
    /// </summary>
    [Fact]
    public void Тест396_Детализация_свойства_фаз_в_нижней_таблице()
    {
        var fields = _db.Repo.GetPhaseFields(isExpense: true).Single(f => f.Name == ExpenseField).Id;
        var incomeId = _db.Repo.GetPhaseFields(isExpense: false).Single(f => f.Name == IncomeField).Id;
        var m = Moment();
        _db.Repo.MergeObjectParts(new[] { new MergePartInput(Add("Болт", qty: 1), true, null, null, null),
                new MergePartInput(Add("Гайка", qty: 1), true, null, null, null) },
            m, m, "Узел", new Dictionary<string, object?>(), null,
            new[] { new PhaseValueData(fields, "Цех 1") }, new[] { new PhaseValueData(incomeId, "Склад 2") }, NoValues,
            newQty: 1);
        var op = Convert.ToInt32(_db.Repo.Query("SELECT TOP 1 [ID] FROM [Операции] WHERE [Номер операции] = 2 ORDER BY [ID] DESC",
            Array.Empty<object?>()).Rows[0][0]);

        var vm = new OperationBreakdownViewModel(_db.Repo, NewState(), _dialog, _shell, op)
        {
            ShowPhaseTables = true, ShowOperationLevel = true
        };
        vm.Load();

        Assert.False(vm.Income.ShowPhases);
        Assert.False(vm.Expense.ShowPhases);
        var rows = vm.OperationView!.Cast<System.Data.DataRowView>()
            .Select(r => (Name: r["Поле"]?.ToString(), Value: r["Значение"]?.ToString())).ToList();
        var names = rows.Select(r => r.Name).ToList();
        Assert.Contains((ExpenseName, "Цех 1"), rows);
        Assert.Contains((IncomeName, "Склад 2"), rows);
        Assert.True(names.IndexOf(OpField) < names.IndexOf(ExpenseName));
        Assert.True(names.IndexOf(ExpenseName) < names.IndexOf(IncomeName));
    }

    /// <summary>
    /// ТЕСТ 397 (решение пользователя, 20.10.2026): свойства операции и фаз служебных операций задаются в «Умолчаниях» (строки у
    /// служебного случая), пишутся точкой записи и видны в «Детализации» (прежде у служебных был только комментарий, «Детализация»
    /// свойства авто-операций прятала).
    /// </summary>
    [Fact]
    public void Тест397_свойства_авто_операции_из_Умолчаний()
    {
        const string Case = "Авто-соединение";
        var keys = new[] { OpField, ExpenseField, IncomeField }.Select(p => OperationDefaults.ServicePropertyKey(20, Case, p)).ToList();
        try
        {
            var page = new DefaultsViewModel(_db.Repo, _dialog);
            Assert.True(page.Load());
            foreach (var key in keys)
            {
                Assert.Contains(page.ServiceRows, r => r.Key == key);
            }

            UserSettings.SetDefault(keys[0], "Система");
            UserSettings.SetDefault(keys[1], "Куча");
            UserSettings.SetDefault(keys[2], "Склад");
            Add("Болт", qty: 2);
            Add("Болт", qty: 3);   // авто-соединение (20)
            var op = Convert.ToInt32(_db.Repo.Query(
                "SELECT TOP 1 [ID] FROM [Операции] WHERE [Номер операции] = 20 AND [Создание] <> 0 ORDER BY [ID] DESC",
                Array.Empty<object?>()).Rows[0][0]);

            var vm = new OperationBreakdownViewModel(_db.Repo, NewState(), _dialog, _shell, op)
            {
                ShowPhaseTables = true, ShowOperationLevel = true
            };
            vm.Load();
            var rows = vm.OperationView!.Cast<System.Data.DataRowView>()
                .Select(r => (Name: r["Поле"]?.ToString(), Value: r["Значение"]?.ToString())).ToList();
            Assert.Contains((OpField, "Система"), rows);
            Assert.Contains((ExpenseName, "Куча"), rows);
            Assert.Contains((IncomeName, "Склад"), rows);

            // Граница объектов и нижней таблицы тянется мышью: вверх – таблица выше, ограничение снимается.
            UiThread.Run(() =>
            {
                var view = new AL.Views.OperationBreakdownView { DataContext = vm };
                var window = new System.Windows.Window { Content = view, Width = 1100, Height = 800, ShowActivated = false,
                    WindowStartupLocation = System.Windows.WindowStartupLocation.Manual, Left = -10000, Top = -10000 };
                window.Show();
                UiThread.DoEvents();
                try
                {
                    var splitter = UiThread.Find<AL.Views.HeightSplitter>(view).Single();
                    var grid = (System.Windows.Controls.DataGrid)view.FindName("OperationGrid");
                    var before = grid.ActualHeight;
                    splitter.RaiseEvent(new System.Windows.Controls.Primitives.DragDeltaEventArgs(0, -150));
                    UiThread.DoEvents();
                    Assert.True(grid.ActualHeight > before + 100, $"{before} → {grid.ActualHeight}");

                    // Высота запоминается между сеансами (20.10.2026): отпустили – записана; новое окно открывается с ней.
                    splitter.RaiseEvent(new System.Windows.Controls.Primitives.DragCompletedEventArgs(0, 0, false));
                    var saved = UserSettings.Current.GetViewMode("Детализация: высота нижней таблицы", 0);
                    Assert.Equal((int)Math.Round(grid.Height), saved);
                    var again = new AL.Views.OperationBreakdownView { DataContext = vm };
                    window.Content = again;
                    UiThread.DoEvents();
                    Assert.Equal(saved, (int)Math.Round(((System.Windows.Controls.DataGrid)again.FindName("OperationGrid")).Height));
                    UserSettings.Current.SetViewMode("Детализация: высота нижней таблицы", 0);   // не мешать прочим тестам
                }
                finally
                {
                    window.Close();
                }
            });
        }
        finally
        {
            foreach (var key in keys)
            {
                UserSettings.Current.OperationDefaults.Remove(key);
            }
        }
    }

    /// <summary>
    /// ТЕСТ 398 (решения пользователя, 20.10.2026): «Детализация» – стрелки ← → листают операции списка (как кнопки ◄ ►), в поле
    /// поиска остаются за ним; граница окон – тот же шаблон, что у таблиц «1. Объекты» («SplitterGrip»).
    /// </summary>
    [Fact]
    public void Тест398_Детализация_стрелки_и_граница()
    {
        Add("Болт", qty: 1);
        Add("Гайка", qty: 1);
        Add("Шайба", qty: 1);
        var ops = _db.Repo.Query("SELECT [ID] FROM [Операции] WHERE [Создание] = 0 ORDER BY [ID]", Array.Empty<object?>())
            .Rows.Cast<System.Data.DataRow>().Select(r => Convert.ToInt32(r[0])).ToList();
        var vm = new CorrectionDetailViewModel(_db.Repo, NewState(), _dialog, _shell, ops[1], ops);
        Assert.True(vm.Load());

        UiThread.Run(() =>
        {
            var view = new AL.Views.CorrectionDetailView { DataContext = vm };
            var window = new System.Windows.Window { Content = view, Width = 1100, Height = 800, ShowActivated = false,
                WindowStartupLocation = System.Windows.WindowStartupLocation.Manual, Left = -10000, Top = -10000 };
            window.Show();
            UiThread.DoEvents();
            try
            {
                void Press(System.Windows.Input.Key key, System.Windows.IInputElement target)
                {
                    var args = new System.Windows.Input.KeyEventArgs(System.Windows.Input.Keyboard.PrimaryDevice,
                        System.Windows.PresentationSource.FromVisual(view)!, 0, key)
                    {
                        RoutedEvent = System.Windows.Input.Keyboard.PreviewKeyDownEvent
                    };
                    target.RaiseEvent(args);
                    UiThread.DoEvents();
                }

                Assert.Equal($"2 / {ops.Count}", vm.Position);
                // Листание – та же детализация и то же окно объектов (не строятся заново – не «смаргивают»; 20.10.2026).
                var breakdownBefore = vm.Breakdown;
                var objectsBefore = vm.Breakdown!.Income.Objects;
                var objectsViewBefore = UiThread.Find<AL.Views.CurrentObjectsView>(view).FirstOrDefault(v => v.IsVisible);
                Press(System.Windows.Input.Key.Right, view);
                Assert.Equal($"3 / {ops.Count}", vm.Position);
                Assert.Same(breakdownBefore, vm.Breakdown);
                Assert.Same(objectsBefore, vm.Breakdown!.Income.Objects);
                Assert.Same(objectsViewBefore, UiThread.Find<AL.Views.CurrentObjectsView>(view).FirstOrDefault(v => v.IsVisible));
                Press(System.Windows.Input.Key.Left, view);
                Press(System.Windows.Input.Key.Left, view);
                Assert.Equal($"1 / {ops.Count}", vm.Position);
                Press(System.Windows.Input.Key.Left, view);   // дальше некуда
                Assert.Equal($"1 / {ops.Count}", vm.Position);

                // С фокусом в нижней таблице – после пролистывания фокус и выделение в ней же, на той же строке (если окну дали фокус).
                var lower = (System.Windows.Controls.DataGrid)UiThread.Find<AL.Views.OperationBreakdownView>(view).First().FindName("OperationGrid");
                window.Activate();
                lower.Focus();
                lower.SelectedIndex = 2;
                lower.CurrentCell = new System.Windows.Controls.DataGridCellInfo(lower.Items[2], lower.Columns[1]);
                UiThread.DoEvents();
                _out.WriteLine(lower.IsKeyboardFocusWithin ? "фокус в нижней таблице – проверка выделения идёт" : "окну фокус не дали – проверка выделения пропущена");
                if (lower.IsKeyboardFocusWithin)
                {
                    Press(System.Windows.Input.Key.Right, System.Windows.Input.Keyboard.FocusedElement);
                    UiThread.DoEvents();
                    Assert.Equal($"2 / {ops.Count}", vm.Position);
                    Assert.Equal(2, lower.SelectedIndex);
                    if (window.IsActive)   // фокус WPF даёт только окну на переднем плане – в длинном прогоне его могут отнять
                    {
                        Assert.True(lower.IsKeyboardFocusWithin);
                    }
                }

                // Граница – общий шаблон с окном выбора «1. Объекты».
                var splitter = UiThread.Find<AL.Views.HeightSplitter>(view).First();
                Assert.Same(System.Windows.Application.Current.FindResource("SplitterGrip"), splitter.Template);
                Assert.Equal(7d, splitter.Height);
            }
            finally
            {
                window.Close();
            }
        });
    }

    /// <summary>
    /// ТЕСТ 400 (ошибки пользователя, 20.10.2026): а) «Момент операции» в «Детализации» есть у всякой операции – и без прихода
    /// («Потребить», «Удалить», «Передать» чужому: момент – выбытие расходных объектов); б) высота нижней таблицы при листании
    /// постоянная, хоть число строк и меняется.
    /// </summary>
    [Fact]
    public void Тест400_момент_операции_и_постоянная_высота()
    {
        _db.Repo.EnsureSelfSubjectObject();
        var bolt = Add("Болт", qty: 5);
        var nut = Add("Гайка", qty: 5);
        var washer = Add("Шайба", qty: 5);
        Merge("Узел", false, Add("Ось", qty: 1), Add("Втулка", qty: 1));
        var m = Moment();
        _db.Repo.DeleteObjectParts(new[] { new MergePartInput(bolt, true, null, null, null) }, m, m, null, NoValues, NoValues);
        m = Moment();
        _db.Repo.ConsumeObjects(_db.Me, new[] { new MergePartInput(nut, true, null, null, null) }, m, m, null, NoValues, NoValues);
        m = Moment();
        _db.Repo.ExchangeObjects(_db.Me, _db.AddSubject("Пётр"), new[] { new MergePartInput(washer, true, null, null, null) },
            Array.Empty<MergePartInput>(), m, m, null, NoValues, NoValues, NoValues);

        var ops = _db.Repo.Query("SELECT [ID], [Номер операции] FROM [Операции] ORDER BY [ID]", Array.Empty<object?>())
            .Rows.Cast<System.Data.DataRow>().Select(r => (Id: Convert.ToInt32(r[0]), Number: Convert.ToInt32(r[1]))).ToList();
        foreach (var (id, number) in ops)
        {
            Assert.True(_db.Repo.GetOperationMoments(id).Moment is not null, $"операция {id} (№ {number}): нет момента");
        }

        foreach (var number in new[] { 14, 33, 11 })
        {
            var vm = new OperationBreakdownViewModel(_db.Repo, NewState(), _dialog, _shell, ops.Last(o => o.Number == number).Id)
            {
                ShowPhaseTables = true, ShowOperationLevel = true
            };
            vm.Load();
            Assert.Contains(vm.OperationView!.Cast<System.Data.DataRowView>(), r => r["Поле"]?.ToString() == "Момент операции");
        }

        // б) Листание по операциям с разным числом строк внизу – высота нижней таблицы та же.
        var user = ops.Where(o => o.Number is 2 or 14 or 11).Select(o => o.Id).ToList();
        var detail = new CorrectionDetailViewModel(_db.Repo, NewState(), _dialog, _shell, user[0], user);
        Assert.True(detail.Load());
        UiThread.Run(() =>
        {
            var view = new AL.Views.CorrectionDetailView { DataContext = detail };
            var window = new System.Windows.Window { Content = view, Width = 1100, Height = 800, ShowActivated = false,
                WindowStartupLocation = System.Windows.WindowStartupLocation.Manual, Left = -10000, Top = -10000 };
            window.Show();
            UiThread.DoEvents();
            try
            {
                var lower = (System.Windows.Controls.DataGrid)UiThread.Find<AL.Views.OperationBreakdownView>(view).First().FindName("OperationGrid");
                var heights = new List<double> { lower.ActualHeight };
                var counts = new List<int> { lower.Items.Count };
                for (var i = 1; i < user.Count; i++)
                {
                    detail.NextOperationCommand.Execute(null);
                    UiThread.DoEvents();
                    heights.Add(lower.ActualHeight);
                    counts.Add(lower.Items.Count);
                }

                Assert.True(counts.Distinct().Count() > 1, "строк у всех одинаково – проверка ни о чём");
                Assert.Single(heights.Distinct());
            }
            finally
            {
                window.Close();
            }
        });
    }

    [Fact]
    public void Тест41б_в_строки_новых_свойств_в_Умолчаниях()
    {
        var page = new DefaultsViewModel(_db.Repo, _dialog);
        Assert.True(page.Load());
        var failures = new List<string>();

        foreach (var n in UserNumbers)
        {
            var (income, expense) = Sides(n);
            foreach (var (property, expected) in new[] { (OpField, true), (ExpenseField, expense), (IncomeField, income) })
            {
                var row = page.UserRows.FirstOrDefault(r => r.Key == OperationDefaults.Key(n, property));
                _out.WriteLine($"{n} · {property}: {(row is null ? "нет строки" : $"«{row.Value}»")}");

                if (expected && row is null)
                {
                    failures.Add($"{n}: нет строки «{property}»");
                }
                else if (!expected && row is not null)
                {
                    failures.Add($"{n}: лишняя строка «{property}» — такой фазы у операции нет");
                }
                else if (row is not null && row.Value != Sample(n))
                {
                    failures.Add($"{n} · {property} = «{row.Value}», ожидалось «{Sample(n)}»");
                }
            }
        }

        Assert.True(failures.Count == 0, string.Join("; ", failures));
    }
}
