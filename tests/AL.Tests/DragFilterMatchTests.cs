using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Data;
using System.Linq;
using AL.Data;
using AL.Services;
using AL.ViewModels;
using Xunit;
using Xunit.Abstractions;

namespace AL.Tests;

/// <summary>
/// ТЕСТ ПОЛЬЗОВАТЕЛЯ № 40 (16.09.2026). Перетаскивание объекта на пункт меню обязано следовать тому
/// же отбору, каким первое окно операции отбирает объекты:
/// а) объект, который окно ПОКАЗЫВАЕТ, принимается (ободок зелёный);
/// б) объект, которого в окне НЕТ, не принимается (ободок красный);
/// в) пункт, который объекты вообще не берёт («Текущие объекты», «Плановые объекты», «Все объекты»),
///    не приёмник вовсе: ободка нет, курсор показывает запрет.
/// Отдельно — КОСВЕННОЕ перетаскивание: «Отменить» работает с операциями, но объект на него бросить
/// можно — загружается операция, которой объект создан.
///
/// Решение о приёме принимает MainWindow.DropTarget, а правила ему дают свойства самого окна
/// (AcceptsDrop, AcceptsRow, OpensObjectViewer, MaxChosen) — они здесь и проверяются: строка берётся
/// из списка «Все объекты», ровно так её и тащат.
/// </summary>
public sealed class DragFilterMatchTests : IDisposable
{
    private readonly TestBase _db;
    private readonly ITestOutputHelper _out;
    private readonly DateTime _t0 = new(2026, 1, 1, 10, 0, 0);
    private int _step;

    /// <summary>Срок плановых объектов — через десять дней, в полдень.</summary>
    private readonly DateTime _term = DateTime.Today.AddDays(10).AddHours(12);

    public DragFilterMatchTests(ITestOutputHelper output)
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
    private IAppState NewState() => new State { CurrentSubjectId = _db.Me };

    // ---------------- объекты для проб ----------------

    private int CatalogRef(string name)
        => _db.Repo.FindId("Справочник объектов", "Название", name) is { } id
            ? Convert.ToInt32(id)
            : _db.Repo.InsertReturningId("Справочник объектов", new Dictionary<string, object?> { ["Название"] = name });

    private int Add(string name, int? qty = null, double? mass = null, decimal? sum = null, DateTime? operation = null)
    {
        var moment = Moment();
        _db.Repo.AddObjectsWithMerge(_db.Me, null, moment,
            new[] { new ObjectAddData(CatalogRef(name), operation ?? moment, qty, mass, sum) }, NoValues, NoValues);

        // Ищем по живым объектам, а не поиском «в наличии»: добавленное будущим сроком —
        // плановый объект, и обычный поиск его не отдаёт.
        return _db.Repo.GetObjectsInfo(_db.LiveObjectIds())
            .Where(i => i.Name.Trim() == name && i.SubjectId == _db.Me)
            .Max(i => i.Id);
    }

    private int Merge(string name, bool mix, params int[] ids)
    {
        var m = Moment();
        _db.Repo.MergeObjectParts(ids.Select(i => new MergePartInput(i, true, null, null, null)).ToList(),
            m, m, name, new Dictionary<string, object?>(), null, NoValues, NoValues, NoValues,
            mix: mix, newSum: null, newQty: mix ? 0 : 1, newMass: mix ? 15d : null);
        return _db.Repo.FindCurrentObjectByCatalog(_db.Me, CatalogRef(name), allowNegative: true)!.Value;
    }

    /// <summary>Пробные объекты: по одному на каждый разряд, вид и состояние.</summary>
    private Dictionary<string, int> BuildProbes()
    {
        var probes = new Dictionary<string, int>();

        probes["штучный (5 шт.)"] = Add("Болт", qty: 5);
        probes["штучный (1 шт.)"] = Add("Гайка", qty: 1);
        probes["составной"] = Merge("Узел", false, Add("Винт", qty: 1), Add("Шайба", qty: 1));
        probes["сложный"] = Merge("Смесь", true, Add("Песок", mass: 10d), Add("Глина", mass: 5d));
        probes["весовой"] = Add("Щебень", mass: 8d);
        probes["денежный"] = Add("Рубль", sum: 100m);

        // Положительное необязательство (плановый объект со сроком).
        probes["плановый положительный"] = Add("Гвоздь", qty: 4, operation: _term);

        // Отрицательное необязательство — «Удалить» по названию несуществующего объекта.
        _db.Repo.RegisterPlannedDeparture(_db.Me, "Скоба", 0, 3m, _term, null);
        probes["плановый отрицательный"] = _db.Repo.GetObjectsInfo(_db.LiveObjectIds())
            .Single(i => i.Name.Trim() == "Скоба").Id;

        // Обязательство отдать и зарезервированная под него вещь — плановая передача контрагенту.
        var mate = _db.AddSubject("Иван", own: true);
        var plank = Add("Доска", qty: 6);
        var reg = Moment();
        _db.Repo.ExchangePlanned(_db.Me, mate,
            new[] { new MergePartInput(plank, true, null, null, null) }, Array.Empty<MergePartInput>(),
            new ExchangeSideInput(reg, _term, null, NoValues, NoValues, NoValues),
            new ExchangeSideInput(reg, _term, null, NoValues, NoValues, NoValues),
            operationNumber: 11);
        var planks = _db.Repo.GetObjectsInfo(_db.LiveObjectIds())
            .Where(i => i.Name.Trim() == "Доска" && i.SubjectId == _db.Me).ToList();
        probes["обязательство отдать"] = planks.Single(i => i.Planned).Id;
        probes["зарезервированная вещь"] = planks.Single(i => !i.Planned).Id;

        // Выбывший объект: добавлен и удалён.
        var gone = Add("Скрепка", qty: 2);
        _db.Repo.DeleteObjectParts(new[] { new MergePartInput(gone, true, null, null, null) },
            Moment(), Moment(), null, NoValues, NoValues);
        probes["выбывший"] = gone;

        return probes;
    }

    // ---------------- окна ----------------

    private CurrentObjectsViewModel Window(string name) => name switch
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
        "Составные части" => new ComplectObjectsViewModel(_db.Repo, NewState(), _dialog, _shell),
        "Вещественный состав" => new MaterialObjectsViewModel(_db.Repo, NewState(), _dialog, _shell),
        "История объекта" => new ObjectHistoryViewModel(_db.Repo, NewState(), _dialog, _shell),
        "Поставщики объекта" => new SupplierObjectsViewModel(_db.Repo, NewState(), _dialog, _shell),
        _ => throw new ArgumentOutOfRangeException(nameof(name))
    };

    public static IEnumerable<object[]> Windows => new[]
    {
        "2. Собрать", "3. Разрезать", "4. Разделить", "5. Разобрать", "6. Сплавить",
        "8. Разложить", "9. Изменить", "10. Актуализировать", "11. Передать", "12. Обменять",
        "13. Одолжить", "14. Удалить", "15. Рабочее время",
        "Составные части", "Вещественный состав", "История объекта", "Поставщики объекта"
    }.Select(w => new object[] { w });

    /// <summary>Ключи объектов, которые окно ПОКАЗЫВАЕТ (его собственный отбор).</summary>
    private static HashSet<int> Shown(CurrentObjectsViewModel vm)
    {
        vm.Activate();
        var ids = new HashSet<int>();
        if (vm.View is null)
        {
            return ids;
        }

        foreach (DataRowView r in vm.View)
        {
            if (r.Row.Table.Columns.Contains("ID") && r["ID"] is not (null or DBNull))
            {
                ids.Add(Convert.ToInt32(r["ID"]));
            }
        }

        return ids;
    }

    /// <summary>
    /// ПРИНИМАЕТ ЛИ ПУНКТ БРОСОК ОДНОЙ СТРОКИ — те же правила, по которым решает
    /// MainWindow.DropTarget: экран берёт объекты, строка подходит его отбору, а выбывший объект
    /// принимают только смотровые экраны.
    /// </summary>
    private static bool DragAccepted(CurrentObjectsViewModel vm, DataRowView row, bool departed)
        => vm.AcceptsDrop
           && (vm.MaxChosen <= 0 || vm.MaxChosen >= 1)
           && vm.AcceptsRow(row)
           && (vm.OpensObjectViewer || !departed);

    /// <summary>Строка выбывшего объекта (столбец «Дата выбытия» есть в «Все объекты»).</summary>
    private static bool IsDeparted(DataRowView row)
        => row.Row.Table.Columns.Contains("Дата выбытия") && row["Дата выбытия"] is not (null or DBNull);

    // ================= а, б: приём соответствует отбору окна =================

    [Theory]
    [MemberData(nameof(Windows))]
    public void Тест40_перетаскивание_следует_отбору_окна(string window)
    {
        var probes = BuildProbes();

        // Строки берём из «Все объекты» — именно оттуда объект и тащат (там есть и выбывшие).
        var all = new AllObjectsViewModel(_db.Repo, NewState(), _dialog, _shell);
        all.Activate();
        Assert.NotNull(all.View);
        var rows = all.View!.Cast<DataRowView>()
            .Where(r => r.Row.Table.Columns.Contains("ID") && r["ID"] is not (null or DBNull))
            .ToDictionary(r => Convert.ToInt32(r["ID"]));

        var vm = Window(window);
        Assert.True(vm.AcceptsDroppedObjects,
            $"«{window}»: экран не помечен приёмником объектов — ободка не будет вовсе");

        var shown = Shown(vm);
        var failures = new List<string>();

        foreach (var (label, id) in probes)
        {
            Assert.True(rows.ContainsKey(id), $"объект «{label}» не показан в «Все объекты»");
            var row = rows[id];
            var departed = IsDeparted(row);

            // Смотровые экраны («История объекта», «Составные части», «Вещественный состав»,
            // «Поставщики») открываются и по ВЫБЫВШЕМУ объекту, которого в их списке нет.
            var expected = shown.Contains(id) || (vm.OpensObjectViewer && departed && vm.AcceptsRow(row));
            var accepted = DragAccepted(vm, row, departed);

            _out.WriteLine($"«{window}» ← {label}: в списке={shown.Contains(id)}, принимается={accepted}");
            if (accepted != expected)
            {
                failures.Add(accepted
                    ? $"«{label}» окном не показан, а перетаскивание его принимает (ободок зелёный)"
                    : $"«{label}» окно показывает, а перетаскивание его не принимает (ободок красный)");
            }
        }

        Assert.True(failures.Count == 0, $"«{window}»: {string.Join("; ", failures)}");
    }

    // ================= в: пункт вообще не приёмник =================

    [Fact]
    public void Тест40в_простые_списки_объектов_не_принимают()
    {
        var probes = BuildProbes();
        var all = new AllObjectsViewModel(_db.Repo, NewState(), _dialog, _shell);
        all.Activate();
        var row = all.View!.Cast<DataRowView>()
            .First(r => Convert.ToInt32(r["ID"]) == probes["штучный (5 шт.)"]);

        foreach (var vm in new CurrentObjectsViewModel[]
                 {
                     new CurrentObjectsViewModel(_db.Repo, NewState(), _dialog, _shell),
                     new FutureObjectsViewModel(_db.Repo, NewState(), _dialog, _shell),
                     all
                 })
        {
            _out.WriteLine($"«{vm.Title}»: приёмник={vm.AcceptsDroppedObjects}, принимает бросок={vm.AcceptsDrop}");

            // Ободка нет (не приёмник) и бросок не принимается — курсор покажет запрет.
            Assert.False(vm.AcceptsDroppedObjects, $"«{vm.Title}»: список помечен приёмником");
            Assert.False(vm.AcceptsDrop, $"«{vm.Title}»: список принимает бросок");
            Assert.False(DragAccepted(vm, row, departed: false), $"«{vm.Title}»: бросок принят");
        }
    }

    // ================= косвенное перетаскивание: «Отменить» и «Текущие операции» =================

    /// <summary>
    /// ОБЪЕКТЫ НА «ОПЕРАЦИИ», «ОТМЕНИТЬ» И «ИСПРАВИТЬ» НЕ ПЕРЕТАСКИВАЮТСЯ (решение пользователя,
    /// 22.09.2026): к операции объекта ведёт кнопка «Посмотреть операцию». Сама механика поиска
    /// операции-создателя осталась – ею пользуется кнопка; она и проверяется ниже.
    /// </summary>
    [Fact]
    public void Тест40_объект_на_Отменить_ведёт_к_операции_создателю()
    {
        var bolt = Add("Болт", qty: 5);

        var undo = new UndoOperationsViewModel(_db.Repo, NewState(), _dialog, _shell);
        Assert.False(undo.UndoesDroppedObject, "«Отменить» принимает объект");
        Assert.False(undo.LocatesDroppedObject, "«Отменить» принимает объект");

        undo.RequestActionByObject(bolt);
        _out.WriteLine($"«Отменить» ← объект {bolt}: загружена операция {undo.PendingOperation}");
        Assert.Empty(_dialog.Messages);

        // Загружена ТА операция, которой объект создан: её номер — 1 («Добавить»).
        Assert.NotNull(undo.PendingOperation);
        Assert.Equal(1, OperationNumber(undo.PendingOperation!.Value));

        // «Операции» объект тоже не принимают.
        var current = new CurrentOperationsViewModel(_db.Repo, NewState(), _dialog, _shell);
        Assert.False(current.LocatesDroppedObject);
        Assert.False(current.UndoesDroppedObject);

        // «Исправить» объектов не принимает вовсе — только операции.
        var fix = new FixOperationsViewModel(_db.Repo, NewState(), _dialog, _shell);
        Assert.False(fix.LocatesDroppedObject);
        Assert.False(fix.UndoesDroppedObject);
    }

    /// <summary>Номер операции (а не её ключ): «Добавить» — 1.</summary>
    private int OperationNumber(int operationId)
    {
        var t = _db.Repo.Query("SELECT [Номер операции] AS N FROM [Операции] WHERE [ID] = ?",
            new object[] { operationId });
        return t is { Rows.Count: > 0 } && t.Rows[0]["N"] is not (null or DBNull)
            ? Convert.ToInt32(t.Rows[0]["N"])
            : 0;
    }
}
