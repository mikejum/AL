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
/// ЗАПОМИНАНИЕ ОКОН (тест пользователя № 33, 15.09.2026). В Системе у окон несколько режимов
/// просмотра: таблица, форма, дерево, сеть. В каждый зашли и вышли. Должно быть:
/// а) окно открывается на том режиме, с которого пользователь последний раз вышел.
///
/// По каждому окну и каждому его режиму: окно открыто, режим переключён, окно закрыто — и открытое
/// заново окно стоит на том же режиме. Режимы запоминаются в настройках программы; тест возвращает
/// прежние записи, чтобы не менять вид окон у пользователя.
/// </summary>
[Collection("Настройки программы")]
public sealed class ViewModeMemoryTests : IDisposable
{
    private readonly TestBase _db;
    private readonly ITestOutputHelper _out;
    private readonly DateTime _t0 = new(2026, 1, 1, 10, 0, 0);
    private int _step;
    private readonly Dictionary<string, bool> _formModes;
    private readonly Dictionary<string, int> _viewModes;

    public ViewModeMemoryTests(ITestOutputHelper output)
    {
        _db = new TestBase();
        _out = output;
        AppClock.UseSystemTime = true;
        _formModes = new Dictionary<string, bool>(UserSettings.Current.FormModeByReport);
        _viewModes = new Dictionary<string, int>(UserSettings.Current.ViewModeByReport);
    }

    public void Dispose()
    {
        UserSettings.Current.FormModeByReport = _formModes;
        UserSettings.Current.ViewModeByReport = _viewModes;
        UserSettings.Current.Save();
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
        public bool Confirm(string message, string title = "Подтверждение") => false;
        public string? Prompt(string message, string title = "AL", string initial = "") => null;
    }

    private sealed class Shell : IShellHost
    {
        public object? OverlayContent => null;
        public bool IsModalActive => false;
        public int ModalGeneration => 0;
        public bool IsMenuBlocked => false;
        public bool? ShowModal(object content, bool blocksMenu = true) => false;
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

    private int Add(string name, int? qty = null, double? mass = null, DateTime? operation = null)
    {
        var moment = Moment();
        _db.Repo.AddObjectsWithMerge(_db.Me, null, moment,
            new[] { new ObjectAddData(CatalogRef(name), operation ?? moment, qty, mass, null) }, NoValues, NoValues);
        return _db.Repo.FindCurrentObjectByCatalog(_db.Me, CatalogRef(name), allowNegative: true)
               ?? throw new InvalidOperationException($"объекта «{name}» нет");
    }

    private int Merge(string name, bool mix, params int[] ids)
    {
        var m = Moment();
        _db.Repo.MergeObjectParts(ids.Select(i => new MergePartInput(i, true, null, null, null)).ToList(),
            m, m, name, new Dictionary<string, object?>(), null, NoValues, NoValues, NoValues,
            mix: mix, newSum: null, newQty: mix ? 0 : 1, newMass: mix ? 15d : null);
        return _db.Repo.FindCurrentObjectByCatalog(_db.Me, CatalogRef(name), allowNegative: true)!.Value;
    }

    /// <summary>Окно, свойство режима и значения режимов.</summary>
    private sealed record Case(Func<object> Open, string Property, object[] Modes);

    private static readonly object[] TableForm = { true, false };

    private Case For(string window)
    {
        var state = NewState();
        switch (window)
        {
            case "Текущие объекты":
                Add("Болт", qty: 5);
                return new(() => new CurrentObjectsViewModel(_db.Repo, NewState(), _dialog, _shell), "IsFormMode", TableForm);
            case "Текущие операции":
                Add("Болт", qty: 5);
                return new(() => new CurrentOperationsViewModel(_db.Repo, NewState(), _dialog, _shell), "IsFormMode", TableForm);
            case "Все объекты":
                Add("Болт", qty: 5);
                return new(() => new AllObjectsViewModel(_db.Repo, NewState(), _dialog, _shell), "IsFormMode", TableForm);
            case "Справочник объектов":
                return new(() => new ObjectsRefViewModel(Microsoft.Extensions.Options.Options.Create(_db.DbOptions), _db.Repo, _dialog, _shell),
                    "IsFormMode", TableForm);
            case "Умолчания":
                return new(() => new DefaultsViewModel(_db.Repo, _dialog), "IsFormMode", TableForm);
            case "Составные части":
            {
                var kit = Merge("Узел", false, Add("Болт", qty: 1), Add("Гайка", qty: 1));
                return new(() => new ComplectViewModel(_db.Repo, NewState(), _dialog, _shell, kit), "ViewMode", new object[] { 0, 1, 2 });
            }
            case "Разобрать (выбор частей)":
            {
                var kit = Merge("Узел", false, Add("Болт", qty: 1), Add("Гайка", qty: 1));
                return new(() => new DisassemblePartsViewModel(_db.Repo, NewState(), _dialog, _shell, kit), "ViewMode", new object[] { 0, 1, 2 });
            }
            case "Вещественный состав":
            {
                var alloy = Merge("Смесь", true, Add("Песок", mass: 10d), Add("Глина", mass: 5d));
                return new(() => new MaterialCompositionViewModel(_db.Repo, NewState(), _dialog, _shell, alloy, "Смесь"), "ViewMode", new object[] { 0, 1, 2 });
            }
            case "История объекта":
            {
                var bolt = Add("Болт", qty: 5);
                return new(() => new ObjectHistoryTreeViewModel(_db.Repo, NewState(), _dialog, _shell, bolt, "Болт"), "ViewMode", new object[] { 3 }); // только «Сеть» (решение пользователя, 29.09.2026)
            }
            case "Поставщики":
            {
                var bolt = Add("Болт", qty: 5);
                return new(() => new ObjectSuppliersViewModel(_db.Repo, _dialog, _shell, bolt, "Болт"), "ViewMode", new object[] { 0, 1 });
            }
            case "Собрать":
            {
                var ids = new[] { Add("Болт", qty: 5), Add("Гайка", qty: 3) };
                return new(() => new MergeOperationViewModel(_db.Repo, NewState(), _dialog, _shell, ids), "BeforeIsFormMode", TableForm);
            }
            case "Разрезать":
            {
                var sand = Add("Песок", mass: 10d);
                return new(() => new SplitOperationViewModel(_db.Repo, NewState(), _dialog, _shell, sand), "PartsIsFormMode", TableForm);
            }
            case "Разобрать":
            {
                var kit = Merge("Узел", false, Add("Болт", qty: 1), Add("Гайка", qty: 1));
                var root = _db.Repo.GetObjectHistory(kit, false, 10, new[] { 3, 4, 6, 7, 8 })!;
                return new(() => new DisassembleOperationViewModel(_db.Repo, _dialog, _shell, root,
                        new List<(ComplectRow, IReadOnlyList<int>)> { (new ComplectRow(root.Children[0]), new[] { 0 }) }),
                    "RowsIsFormMode", TableForm);
            }
            case "Расплавить":
            {
                var bolt = Add("Болт", qty: 5);
                return new(() => new RemeltOperationViewModel(_db.Repo, NewState(), _dialog, _shell, bolt, meltUnits: true), "RowsIsFormMode", TableForm);
            }
            case "Разложить (выбор веществ)":
            {
                var alloy = Merge("Смесь", true, Add("Песок", mass: 10d), Add("Глина", mass: 5d));
                return new(() => new DecomposeSelectViewModel(_db.Repo, NewState(), _dialog, _shell, alloy, "Смесь"), "IsFormMode", TableForm);
            }
            case "Разложить":
            {
                var alloy = Merge("Смесь", true, Add("Песок", mass: 10d), Add("Глина", mass: 5d));
                var parts = _db.Repo.GetMaterialComposition(alloy).Parts;
                var input = parts.Select((p, i) => new DecomposePartInput(p.ObjectRef, p.Name, p.Mass, null,
                    Chosen: i == 0, Quantity: p.Quantity, SourceId: p.SourceId)).ToList();
                return new(() => new DecomposeOperationViewModel(_db.Repo, NewState(), _dialog, _shell, alloy, input), "PartsIsFormMode", TableForm);
            }
            case "Изменить":
            {
                var bolt = Add("Болт", qty: 5);
                return new(() => new ModifyOperationViewModel(_db.Repo, NewState(), _dialog, _shell, new[] { bolt }), "RowsIsFormMode", TableForm);
            }
            case "Актуализировать":
            {
                var planned = Add("Шайба", qty: 3, operation: DateTime.Today.AddDays(10).AddHours(12));
                return new(() => new ActualizeOperationViewModel(_db.Repo, NewState(), _dialog, _shell, new[] { planned }), "IsFormMode", TableForm);
            }
            case "Актуализировать плановое удаление":
            {
                _db.Repo.RegisterPlannedDeparture(_db.Me, "Болт", 0, 2m, DateTime.Today.AddDays(10).AddHours(12), null);
                Add("Болт", qty: 5);
                var minus = _db.Repo.GetObjectsInfo(_db.LiveObjectIds()).First(i => i.Planned).Id;
                return new(() => ActualizeDeleteViewModel.TryCreate(_db.Repo, _dialog, _shell, minus)!, "IsFormMode", TableForm);
            }
            case "Удалить":
            {
                var bolt = Add("Болт", qty: 5);
                return new(() => new DeleteOperationViewModel(_db.Repo, NewState(), _dialog, _shell, new[] { bolt }), "BeforeIsFormMode", TableForm);
            }
            case "Рабочее время":
            {
                var bolt = Add("Болт", qty: 5);
                return new(() => new WorkTimeOperationViewModel(_db.Repo, NewState(), _dialog, _shell, new[] { bolt }), "RowsIsFormMode", TableForm);
            }
            case "Обменять (Было)":
            case "Обменять (Станет)":
            {
                var own = _db.AddSubject("Павел", own: true);
                var bolt = Add("Болт", qty: 5);
                var m = Moment();
                _db.Repo.AddObjectsWithMerge(own, null, m, new[] { new ObjectAddData(CatalogRef("Гайка"), m, 3, null, null) }, NoValues, NoValues);
                var nut = _db.Repo.FindCurrentObjectByCatalog(own, CatalogRef("Гайка"), allowNegative: true)!.Value;
                return new(() => new ExchangeOperationViewModel(_db.Repo, _dialog, _shell, _db.Me, "Я сам", own, "Павел",
                        new[] { bolt }, new[] { nut }, operationNumber: 12),
                    window.EndsWith("(Было)") ? "BeforeIsFormMode" : "AfterIsFormMode", TableForm);
            }
            default:
                throw new ArgumentOutOfRangeException(nameof(window));
        }
    }

    public static IEnumerable<object[]> Windows => new[]
    {
        "Текущие объекты", "Текущие операции", "Все объекты", "Справочник объектов", "Умолчания",
        "Составные части", "Разобрать (выбор частей)", "Вещественный состав", "История объекта", "Поставщики",
        // «Расплавить» не входит: обе стороны у него всегда форма, переключатель скрыт (см. окно).
        "Собрать", "Разрезать", "Разобрать", "Разложить (выбор веществ)", "Разложить", "Изменить",
        "Актуализировать", "Актуализировать плановое удаление", "Удалить", "Рабочее время",
        "Обменять (Было)", "Обменять (Станет)"
    }.Select(w => new object[] { w });

    private static object Loaded(object window)
    {
        // Страницы-отчёты программа открывает через Activate (первый вход восстанавливает режим).
        if (window.GetType().GetMethod("Activate", Type.EmptyTypes) is { } activate)
        {
            activate.Invoke(window, null);
        }
        else if (window.GetType().GetMethod("Load", Type.EmptyTypes) is { } load)
        {
            load.Invoke(window, null);
        }

        return window;
    }

    [Theory]
    [MemberData(nameof(Windows))]
    public void Тест33_окно_открывается_на_последнем_режиме(string window)
    {
        var c = For(window);
        var failures = new List<string>();
        foreach (var mode in c.Modes)
        {
            // Зашли в режим и вышли.
            var first = Loaded(c.Open());
            var property = first.GetType().GetProperty(c.Property)!;
            property.SetValue(first, mode);

            // Открыли заново.
            var second = Loaded(c.Open());
            var shown = second.GetType().GetProperty(c.Property)!.GetValue(second);
            _out.WriteLine($"«{window}»: вышли с {c.Property} = {mode}, открылось на {shown}");
            if (!Equals(shown, mode))
            {
                failures.Add($"вышли с {mode}, открылось на {shown}");
            }
        }

        Assert.True(failures.Count == 0, $"«{window}»: {string.Join("; ", failures)}");
    }
}
