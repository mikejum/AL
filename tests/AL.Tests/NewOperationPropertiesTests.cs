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

    private static readonly int[] UserNumbers = { 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15, 16, 17, 22, 25, 26, 27 };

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
                var root = _db.Repo.GetObjectHistory(node, false, 10, new[] { 3, 4, 6, 7, 8 })!;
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
                // «По факту» — приходная сторона актуализации: свойство операции и приход.
                return new[] { new FieldSet(name, active.BottomFields, 10, true, false, true) };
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
            case "15. Рабочее время":
            {
                var w = new WorkTimeOperationViewModel(_db.Repo, NewState(), _dialog, _shell, new[] { Add("Болт", qty: 5) });
                Assert.True(w.Load());
                return new[] { new FieldSet(name, w.Fields, 15, true, true, true) };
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
        "12. Обменять", "13. Дать в долг", "14. Удалить", "14. Удалить по названию", "15. Рабочее время",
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
