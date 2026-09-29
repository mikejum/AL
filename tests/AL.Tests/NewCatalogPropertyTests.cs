using System;
using System.Collections.Generic;
using System.Data;
using System.Linq;
using AL.Data;
using AL.Services;
using AL.ViewModels;
using Xunit;
using Xunit.Abstractions;

namespace AL.Tests;

/// <summary>
/// ТЕСТ ПОЛЬЗОВАТЕЛЯ № 42 (16.09.2026). Новое свойство (в корне) «Справочника объектов» появляется:
/// а) в первых окнах операций (списки выбора) и во вторых окнах (свойства объекта), а также в прочих
///    окнах объектов — в частности, в «Отчётах» («Текущие объекты», «Плановые объекты», «Все объекты»,
///    «Составные части», «Вещественный состав», «История объекта», «Поставщики объекта»).
///
/// Свойство заводится так же, как его заводит окно справочника (столбец таблицы), и у каждого
/// названия оно заполнено: так видно не только, что столбец есть, но и что в нём значение объекта.
/// </summary>
public sealed class NewCatalogPropertyTests : IDisposable
{
    private const string Property = "Сорт";
    private const string Grade = "Высший";

    private readonly TestBase _db;
    private readonly ITestOutputHelper _out;
    private readonly DateTime _t0 = new(2026, 1, 1, 10, 0, 0);
    private int _step;

    public NewCatalogPropertyTests(ITestOutputHelper output)
    {
        _db = new TestBase();
        _out = output;
        AppClock.UseSystemTime = true;

        // Как ReferenceNavViewModel.CreateField: у справочника объектов поле — это столбец.
        _db.Repo.AddTextColumn(
            new ReferenceTableOptions { TableName = "Справочник объектов", IdColumn = "ID", UniqueColumn = Property }, Property);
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
    {
        if (_db.Repo.FindId("Справочник объектов", "Название", name) is { } id)
        {
            return Convert.ToInt32(id);
        }

        return _db.Repo.InsertReturningId("Справочник объектов",
            new Dictionary<string, object?> { ["Название"] = name, [Property] = Grade });
    }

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
        CatalogRef(name); // название со свойством — заранее, как его завёл бы пользователь
        var m = Moment();
        _db.Repo.MergeObjectParts(ids.Select(i => new MergePartInput(i, true, null, null, null)).ToList(),
            m, m, name, new Dictionary<string, object?>(), null, NoValues, NoValues, NoValues,
            mix: mix, newSum: null, newQty: mix ? 0 : 1, newMass: mix ? 15d : null);
        return _db.Repo.FindCurrentObjectByCatalog(_db.Me, CatalogRef(name), allowNegative: true)!.Value;
    }

    /// <summary>Объекты всех видов, чтобы каждое окно нашло что показать.</summary>
    private void Probes()
    {
        Add("Болт", qty: 5);
        Add("Гайка", qty: 1);
        Add("Щебень", mass: 8d);
        Merge("Узел", false, Add("Винт", qty: 1), Add("Шайба", qty: 1));
        Merge("Смесь", true, Add("Песок", mass: 10d), Add("Глина", mass: 5d));
        Add("Гвоздь", qty: 4, operation: DateTime.Today.AddDays(10).AddHours(12));
    }

    // ================= а) первые окна и окна объектов в «Отчётах» =================

    public static IEnumerable<object[]> Lists => new[]
    {
        "1. Добавить (справочник)", "2. Собрать", "3. Разрезать", "4. Разделить", "5. Разобрать", "6. Сплавить",
        "8. Разложить", "9. Изменить", "10. Актуализировать", "11. Передать", "12. Обменять",
        "13. Одолжить", "14. Удалить", "15. Рабочее время",
        "Текущие объекты", "Плановые объекты", "Все объекты",
        "Составные части", "Вещественный состав", "История объекта", "Поставщики объекта"
    }.Select(w => new object[] { w });

    [Theory]
    [MemberData(nameof(Lists))]
    public void Тест42_свойство_в_списке_объектов(string window)
    {
        Probes();

        DataView? view;
        if (window.StartsWith("1."))
        {
            var catalog = new ObjectsRefViewModel(Microsoft.Extensions.Options.Options.Create(_db.DbOptions), _db.Repo, _dialog, _shell);
            catalog.Load();
            view = catalog.View;
        }
        else
        {
            CurrentObjectsViewModel vm = window switch
            {
                "2. Собрать" => new MergeObjectsViewModel(_db.Repo, NewState(), _dialog, _shell),
                "3. Разрезать" => new SplitObjectsViewModel(_db.Repo, NewState(), _dialog, _shell),
                "4. Разделить" => new DivideObjectsViewModel(_db.Repo, NewState(), _dialog, _shell),
                "5. Разобрать" => new DisassembleObjectsViewModel(_db.Repo, NewState(), _dialog, _shell),
                "6. Сплавить" => new MixObjectsViewModel(_db.Repo, NewState(), _dialog, _shell),
                "8. Разложить" => new DecomposeObjectsViewModel(_db.Repo, NewState(), _dialog, _shell),
                "9. Изменить" => new ModifyObjectsViewModel(_db.Repo, NewState(), _dialog, _shell),
                "10. Актуализировать" => new ActualizeObjectsViewModel(_db.Repo, NewState(), _dialog, _shell),
                "11. Передать" => new TransferObjectsViewModel(_db.Repo, NewState(), _dialog, _shell),
                "12. Обменять" => new ExchangeObjectsViewModel(_db.Repo, NewState(), _dialog, _shell),
                "13. Одолжить" => new LendObjectsViewModel(_db.Repo, NewState(), _dialog, _shell),
                "14. Удалить" => new DeleteObjectsViewModel(_db.Repo, NewState(), _dialog, _shell),
                "15. Рабочее время" => new WorkTimeObjectsViewModel(_db.Repo, NewState(), _dialog, _shell),
                "Текущие объекты" => new CurrentObjectsViewModel(_db.Repo, NewState(), _dialog, _shell),
                "Плановые объекты" => new FutureObjectsViewModel(_db.Repo, NewState(), _dialog, _shell),
                "Все объекты" => new AllObjectsViewModel(_db.Repo, NewState(), _dialog, _shell),
                "Составные части" => new ComplectObjectsViewModel(_db.Repo, NewState(), _dialog, _shell),
                "Вещественный состав" => new MaterialObjectsViewModel(_db.Repo, NewState(), _dialog, _shell),
                "История объекта" => new ObjectHistoryViewModel(_db.Repo, NewState(), _dialog, _shell),
                "Поставщики объекта" => new SupplierObjectsViewModel(_db.Repo, NewState(), _dialog, _shell),
                _ => throw new ArgumentOutOfRangeException(nameof(window))
            };
            vm.Activate();
            view = vm.View;
        }

        Assert.NotNull(view);
        var columns = view!.Table!.Columns.Cast<DataColumn>().Select(c => c.ColumnName).ToList();
        _out.WriteLine($"«{window}»: строк {view.Count}; столбцы: {string.Join(", ", columns)}");

        Assert.True(view.Count > 0, $"«{window}»: окно ничего не показало — проверять нечего");
        Assert.Contains(Property, columns);
        Assert.All(view.Cast<DataRowView>(), r => Assert.Equal(Grade, r[Property]?.ToString()));
    }

    // ================= а) вторые окна операций =================

    public static IEnumerable<object[]> Operations => new[]
    {
        "2. Собрать", "3. Разрезать", "5. Разобрать", "7. Расплавить", "8. Разложить", "9. Изменить",
        "10. Актуализировать", "11. Передать", "14. Удалить", "15. Рабочее время"
    }.Select(w => new object[] { w });

    /// <summary>Свойства объекта «Было» во втором окне — как их показывает форма.</summary>
    private IEnumerable<FieldEntry> SecondWindowProps(string window)
    {
        switch (window)
        {
            case "2. Собрать":
            {
                var w = new MergeOperationViewModel(_db.Repo, NewState(), _dialog, _shell,
                    new[] { Add("Болт", qty: 5), Add("Гайка", qty: 3) });
                Assert.True(w.Load());
                return w.BeforeRows.SelectMany(r => r.CatalogProps);
            }
            case "3. Разрезать":
            {
                var w = new SplitOperationViewModel(_db.Repo, NewState(), _dialog, _shell, Add("Песок", mass: 10d));
                Assert.True(w.Load());
                return w.BeforeFields;
            }
            case "5. Разобрать":
            {
                var node = Merge("Узел", false, Add("Болт", qty: 1), Add("Гайка", qty: 1));
                var root = _db.Repo.GetObjectHistory(node, false, 10, new[] { 3, 4, 6, 7, 8 })!;
                var w = new DisassembleOperationViewModel(_db.Repo, _dialog, _shell, root,
                    new List<(ComplectRow, IReadOnlyList<int>)> { (new ComplectRow(root.Children[0]), new[] { 0 }) });
                Assert.True(w.Load());
                return w.BeforeRows.SelectMany(r => r.CatalogProps);
            }
            case "7. Расплавить":
            {
                var node = Merge("Узел", false, Add("Болт", qty: 1), Add("Гайка", qty: 1));
                var w = new RemeltOperationViewModel(_db.Repo, NewState(), _dialog, _shell, node, meltUnits: false);
                Assert.True(w.Load());
                return w.BeforeRows.SelectMany(r => r.CatalogProps);
            }
            case "8. Разложить":
            {
                var alloy = Merge("Смесь", true, Add("Песок", mass: 10d), Add("Глина", mass: 5d));
                var parts = _db.Repo.GetMaterialComposition(alloy).Parts;
                var input = parts.Select((p, i) => new DecomposePartInput(p.ObjectRef, p.Name, p.Mass, null,
                    Chosen: i == 0, Quantity: p.Quantity, SourceId: p.SourceId)).ToList();
                var w = new DecomposeOperationViewModel(_db.Repo, NewState(), _dialog, _shell, alloy, input);
                Assert.True(w.Load());
                return w.BeforeRows.SelectMany(r => r.CatalogProps);
            }
            case "9. Изменить":
            {
                var w = new ModifyOperationViewModel(_db.Repo, NewState(), _dialog, _shell, new[] { Add("Болт", qty: 5) });
                Assert.True(w.Load());
                return w.BeforeRows.SelectMany(r => r.CatalogProps).Concat(w.AfterRows.SelectMany(r => r.CatalogProps));
            }
            case "10. Актуализировать":
            {
                var planned = Add("Гвоздь", qty: 3, operation: DateTime.Today.AddDays(7).AddHours(12));
                var w = new ActualizeOperationViewModel(_db.Repo, NewState(), _dialog, _shell, new[] { planned });
                Assert.True(w.Load());
                var active = (ActualizeSideViewModel)w.GetType().GetProperty("ActiveSide")!.GetValue(w)!;
                return active.ObjectFields;
            }
            case "11. Передать":
            {
                var w = new ExchangeOperationViewModel(_db.Repo, _dialog, _shell, _db.Me, "Я сам",
                    _db.AddSubject("Пётр", own: true), "Пётр", new[] { Add("Болт", qty: 5) }, Array.Empty<int>(), operationNumber: 11);
                Assert.True(w.Load());
                return w.BeforeRows.SelectMany(r => r.CatalogProps);
            }
            case "14. Удалить":
            {
                var w = new DeleteOperationViewModel(_db.Repo, NewState(), _dialog, _shell, new[] { Add("Болт", qty: 5) });
                Assert.True(w.Load());
                return w.BeforeRows.SelectMany(r => r.CatalogProps);
            }
            case "15. Рабочее время":
            {
                var w = new WorkTimeOperationViewModel(_db.Repo, NewState(), _dialog, _shell, new[] { Add("Болт", qty: 5) });
                Assert.True(w.Load());
                return w.BeforeRows.Concat(w.DeltaRows).Concat(w.AfterRows).SelectMany(r => r.CatalogProps);
            }
            default:
                throw new ArgumentOutOfRangeException(nameof(window));
        }
    }

    [Theory]
    [MemberData(nameof(Operations))]
    public void Тест42_свойство_во_втором_окне(string window)
    {
        var props = SecondWindowProps(window).ToList();
        _out.WriteLine($"«{window}»: {string.Join(" | ", props.Select(p => $"{p.Name}={p.Value}"))}");

        var grade = props.FirstOrDefault(p => p.Name == Property);
        Assert.True(grade is not null, $"«{window}»: нет свойства «{Property}»");
        Assert.Equal(Grade, grade!.Value);
    }
}
