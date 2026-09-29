using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using AL.Data;
using AL.Services;
using AL.ViewModels;
using Xunit;
using Xunit.Abstractions;

namespace AL.Tests;

/// <summary>
/// НЕДОПУСТИМЫЙ ФОРМАТ ДАТЫ (тест пользователя № 18, 14.09.2026). Во всех операциях в «Момент
/// операции» вписывается текст, и операцию пытаются выполнить. Должно быть:
/// а) сообщение о недопустимом формате;
/// б) курсор — на ошибочное поле (поле названо окну: FieldFocus либо помечено FieldEntry.Invalid).
/// Операция при этом не записывается.
///
/// Окно поднимается так же, как его открывает программа (конструктор, Load), поле «Момент
/// операции» ищется среди его таблиц полей, запись — TryCommit.
/// </summary>
public sealed class OperationTimeFormatTests : IDisposable
{
    private readonly TestBase _db;
    private readonly ITestOutputHelper _out;
    private readonly DateTime _t0 = new(2026, 1, 1, 10, 0, 0);
    private int _step;
    private readonly List<FieldEntry> _focusRequests = new();

    public OperationTimeFormatTests(ITestOutputHelper output)
    {
        _db = new TestBase();
        _out = output;
        AppClock.UseSystemTime = true;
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

    private const string OperationTime = "Момент операции";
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

    private int LastUserOperation()
    {
        var table = _db.Repo.Query("SELECT TOP 1 [ID] FROM [Операции] WHERE [Создание] = 0 ORDER BY [ID] DESC", Array.Empty<object?>());
        return Convert.ToInt32(table.Rows[0][0]);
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

    /// <summary>Окно операции — так, как его открывает программа.</summary>
    private object Window(string operation)
    {
        var state = NewState();
        switch (operation)
        {
            case "Собрать":
                return new MergeOperationViewModel(_db.Repo, state, _dialog, _shell, new[] { Add("Болт", qty: 5), Add("Песок", mass: 10d) });
            case "Сплавить":
                return new MergeOperationViewModel(_db.Repo, state, _dialog, _shell, new[] { Add("Песок", mass: 10d), Add("Глина", mass: 5d) }, mix: true);
            case "Разрезать":
                return new SplitOperationViewModel(_db.Repo, state, _dialog, _shell, Add("Песок", mass: 10d));
            case "Разделить":
                return new SplitOperationViewModel(_db.Repo, state, _dialog, _shell, Add("Болт", qty: 6), byCount: true);
            case "Расплавить":
                return new RemeltOperationViewModel(_db.Repo, state, _dialog, _shell, Add("Болт", qty: 5), meltUnits: true);
            case "Разложить":
            {
                var alloy = Alloy();
                var parts = _db.Repo.GetMaterialComposition(alloy).Parts;
                var input = parts.Select((p, i) => new DecomposePartInput(p.ObjectRef, p.Name, p.Mass, null,
                    Chosen: i == 0, Quantity: p.Quantity, SourceId: p.SourceId)).ToList();
                return new DecomposeOperationViewModel(_db.Repo, state, _dialog, _shell, alloy, input);
            }
            case "Изменить":
                return new ModifyOperationViewModel(_db.Repo, state, _dialog, _shell, new[] { Add("Болт", qty: 5) });
            case "Актуализировать":
            {
                // Плановый объект: момент операции позже регистрации.
                var nut = Add("Гайка", qty: 3, operation: Moment().AddDays(7));
                return new ActualizeOperationViewModel(_db.Repo, state, _dialog, _shell, new[] { nut });
            }
            case "Передать":
                return new ExchangeOperationViewModel(_db.Repo, _dialog, _shell, _db.Me, "Я сам",
                    _db.AddSubject("Пётр"), "Пётр", new[] { Add("Болт", qty: 5) }, Array.Empty<int>(), operationNumber: 11);
            case "Обменять":
            {
                var own = _db.AddSubject("Павел", own: true);
                var bolt = Add("Болт", qty: 5);
                var moment = Moment();
                _db.Repo.AddObjectsWithMerge(own, null, moment,
                    new[] { new ObjectAddData(CatalogRef("Гайка"), moment, 3, null, null) }, NoValues, NoValues);
                var nut = _db.Repo.FindCurrentObjectByCatalog(own, CatalogRef("Гайка"), allowNegative: true)!.Value;
                return new ExchangeOperationViewModel(_db.Repo, _dialog, _shell, _db.Me, "Я сам",
                    own, "Павел", new[] { bolt }, new[] { nut }, operationNumber: 12);
            }
            case "Одолжить":
                return new LendOperationViewModel(_db.Repo, _dialog, _shell, _db.Me, "Я сам",
                    _db.AddSubject("Пётр"), "Пётр", new[] { Add("Болт", qty: 5) });
            case "Удалить":
                return new DeleteOperationViewModel(_db.Repo, state, _dialog, _shell, new[] { Add("Болт", qty: 5) });
            case "Удалить по названию":
                return new ManualDepartureViewModel(_db.Repo, state, _dialog, _shell);
            case "Рабочее время":
                return new WorkTimeOperationViewModel(_db.Repo, state, _dialog, _shell, new[] { Add("Болт", qty: 5) });
            case "Исправить":
                Add("Болт", qty: 5);
                return new CorrectOperationViewModel(_db.Repo, state, _dialog, _shell, LastUserOperation());
            case "Отменить":
                Add("Болт", qty: 5);
                return new UndoOperationViewModel(_db.Repo, state, _dialog, _shell, LastUserOperation());
            default:
                throw new ArgumentOutOfRangeException(nameof(operation));
        }
    }

    /// <summary>
    /// Правимое поле «Момент операции» среди таблиц полей окна — и в таблицах его ярлыков (у
    /// «Актуализировать» нижняя таблица живёт в стороне «Станет»).
    /// </summary>
    private static FieldEntry? FindOperationTime(object window)
    {
        var found = new List<FieldEntry>();

        void Scan(object owner, bool deeper)
        {
            foreach (var p in owner.GetType().GetProperties(BindingFlags.Public | BindingFlags.Instance))
            {
                if (p.GetIndexParameters().Length > 0 || !typeof(IEnumerable).IsAssignableFrom(p.PropertyType)
                    || p.PropertyType == typeof(string))
                {
                    continue;
                }

                object? value;
                try
                {
                    value = p.GetValue(owner);
                }
                catch
                {
                    continue;
                }

                if (value is not IEnumerable items)
                {
                    continue;
                }

                foreach (var item in items.Cast<object?>().ToList())
                {
                    if (item is FieldEntry f)
                    {
                        if (f.Name == OperationTime)
                        {
                            found.Add(f);
                        }
                    }
                    else if (deeper && item is not null && item is not string)
                    {
                        Scan(item, deeper: false);
                    }
                }
            }
        }

        // Окно с ярлыками-сторонами («Актуализировать»): поле — у стороны, открытой для правки.
        if (window.GetType().GetProperty("ActiveSide")?.GetValue(window) is { } active)
        {
            Scan(active, deeper: false);
            if (found.FirstOrDefault(f => !f.IsReadOnly) is { } onActive)
            {
                return onActive;
            }
        }

        Scan(window, deeper: true);
        return found.FirstOrDefault(f => !f.IsReadOnly) ?? found.FirstOrDefault();
    }

    public static IEnumerable<object[]> Operations => new[]
    {
        "Собрать", "Сплавить", "Разрезать", "Разделить", "Расплавить", "Разложить", "Изменить",
        "Актуализировать", "Передать", "Обменять", "Одолжить", "Удалить", "Удалить по названию",
        "Рабочее время", "Исправить", "Отменить"
    }.Select(o => new object[] { o });

    [Theory]
    [MemberData(nameof(Operations))]
    public void Тест18_Текст_в_моменте_операции(string operation)
    {
        var window = Window(operation);
        if (window.GetType().GetMethod("Load", Type.EmptyTypes) is { } load)
        {
            var loaded = load.Invoke(window, null);
            Assert.True(loaded is not false, $"окно «{operation}» не открылось: {string.Join(" | ", _dialog.Messages)}");
        }

        // «Удалить по названию»: объект вписывается прежде всего — как это сделал бы человек.
        if (window is ManualDepartureViewModel manual)
        {
            manual.ObjectFields.First(f => f.Name == "Название").Value = "Болт";
            manual.ObjectFields.First(f => f.Name == "Количество").Value = "1";
        }

        var field = FindOperationTime(window);
        Assert.True(field is not null, $"у окна «{operation}» не найдено поле «{OperationTime}»");
        field!.Value = Bad;
        _dialog.Messages.Clear();
        var live = _db.LiveObjectIds();

        var commit = window.GetType().GetMethod("TryCommit", Type.EmptyTypes)!;
        var committed = (bool)commit.Invoke(window, null)!;

        foreach (var m in _dialog.Messages) _out.WriteLine($"«{operation}»: {m}");

        Assert.False(committed);
        Assert.Contains(_dialog.Messages, m => m.Contains("формат", StringComparison.OrdinalIgnoreCase)
                                              || m.Contains("ДД-ММ-ГГГГ", StringComparison.Ordinal));
        bool requested;
        lock (_focusRequests)
        {
            requested = _focusRequests.Contains(field);
        }

        Assert.True(requested || field.Invalid, "курсор на ошибочное поле: поле названо окну либо помечено");
        Assert.Equal(live, _db.LiveObjectIds());
    }
}
