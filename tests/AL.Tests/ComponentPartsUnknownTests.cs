using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using AL.Data;
using AL.Services;
using AL.ViewModels;
using Xunit;
using Xunit.Abstractions;

namespace AL.Tests;

/// <summary>
/// «СОСТАВНЫЕ ЧАСТИ»: ГДЕ СОСТАВ НЕ УСТАНОВИТЬ – ОДНА СТРОКА ВОПРОСОВ (решение пользователя,
/// 18.09.2026). Сценарий пользователя: Ситроен и Порше собраны в «Гараж», гараж разрезан на две
/// половины, половины собраны в «Собранный гараж». Прежде под первой половиной показывался весь
/// «Гараж» с машинами (половина – часть объектов, а не целые объекты), а под второй – ничего.
/// Верно: у собранного гаража две половины, под каждой – одна строка вопросов.
/// Отдельно: составной объект, просто добавленный, – тоже вопрос; собранный из целых – без вопроса.
/// </summary>
[Collection("Настройки программы")]
public sealed class ComponentPartsUnknownTests : IDisposable
{
    private static readonly int[] StopOperations = { 3, 4, 6, 7, 8 };

    private readonly TestBase _db;
    private readonly ITestOutputHelper _out;
    private readonly DateTime _t0 = new(2026, 4, 1, 10, 0, 0);
    private readonly bool _wasSingleUnit = UserSettings.Current.CompositionForSingleUnit;

    // Окно запоминает режим просмотра в настройках – после теста возвращаем как было.
    private readonly Dictionary<string, int> _viewModes = new(UserSettings.Current.ViewModeByReport);
    private int _step;

    public ComponentPartsUnknownTests(ITestOutputHelper output)
    {
        _db = new TestBase();
        _out = output;
        UserSettings.Current.CompositionForSingleUnit = false;
    }

    public void Dispose()
    {
        UserSettings.Current.CompositionForSingleUnit = _wasSingleUnit;
        UserSettings.Current.ViewModeByReport = _viewModes;
        UserSettings.Current.Save();
        _db.Dispose();
    }

    private DateTime Moment() => _t0.AddMinutes(++_step);

    private static readonly IReadOnlyList<PhaseValueData> NoValues = Array.Empty<PhaseValueData>();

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

    private int CatalogRef(string name)
        => _db.Repo.FindId("Справочник объектов", "Название", name) is { } id
            ? Convert.ToInt32(id)
            : _db.Repo.InsertReturningId("Справочник объектов", new Dictionary<string, object?> { ["Название"] = name });

    private int Obj(string name)
        => _db.Repo.FindCurrentObjectByCatalog(_db.Me, CatalogRef(name), allowNegative: true)
           ?? throw new InvalidOperationException($"объекта «{name}» нет");

    private void Add(string name, int qty, ObjectTraitValues traits = default)
    {
        var moment = Moment();
        _db.Repo.AddObjectsWithMerge(_db.Me, null, moment,
            new[] { new ObjectAddData(CatalogRef(name), moment, qty, null, null, null, traits) }, NoValues, NoValues);
    }

    private void Assemble(string result, params string[] parts)
    {
        var moment = Moment();
        _db.Repo.MergeObjectParts(
            parts.Select(p => new MergePartInput(Obj(p), true, null, null, null)).ToList(),
            moment, moment, result, new Dictionary<string, object?>(), null, NoValues, NoValues, NoValues,
            mix: false, newSum: null, newQty: 1, newMass: null);
    }

    private ObjectHistoryItem Tree(string name)
    {
        var tree = _db.Repo.GetObjectHistory(Obj(name), forward: false, maxDepth: 12, stopAt: StopOperations)!;
        Dump(tree);
        return tree;
    }

    private void Dump(ObjectHistoryItem item, int level = 0)
    {
        _out.WriteLine($"{new string(' ', level * 2)}{item.Name} ({item.Quantity}) — операция {item.OperationNumber}, "
                       + $"составной {item.Composite}, состав неизвестен {item.PartsUnknown}");
        foreach (var c in item.Children)
        {
            Dump(c, level + 1);
        }
    }

    private ComplectViewModel Report(string name)
    {
        var w = new ComplectViewModel(_db.Repo, new State { CurrentSubjectId = _db.Me }, _dialog, _shell, Obj(name));
        Assert.True(w.Load(), string.Join(" | ", _dialog.Messages));
        w.ViewMode = 0;   // таблица: «Вниз» берёт строку таблицы, а не узел дерева
        return w;
    }

    [Fact]
    public void Гараж_разрезан_и_собран_заново_под_половинами_вопрос()
    {
        Add("Ситроен", 1);
        Add("Порше", 2);
        Assemble("Гараж", "Ситроен", "Порше");

        var moment = Moment();
        _db.Repo.SplitObjectElementary(Obj("Гараж"),
            new[] { new SplitPartInput("Половина гаража 1", 1, null, null), new SplitPartInput("Половина гаража 2", 1, null, null) },
            moment, moment, null, NoValues, NoValues, NoValues);

        Assemble("Собранный гараж", "Половина гаража 1", "Половина гаража 2");

        var tree = Tree("Собранный гараж");
        Assert.Equal(new[] { "Половина гаража 1", "Половина гаража 2" }, tree.Children.Select(c => c.Name).OrderBy(n => n));
        Assert.False(tree.PartsUnknown);
        foreach (var half in tree.Children)
        {
            Assert.Empty(half.Children);        // ни «Гаража», ни машин: половина – часть, а не целые
            Assert.True(half.PartsUnknown);     // состав половины не установить
        }

        // Окно: под каждой половиной – одна строка вопросов.
        var w = Report("Собранный гараж");
        w.GoDown(w.Rows[0]);
        Assert.DoesNotContain(w.Rows, r => r.IsUnknownRow);
        foreach (var name in new[] { "Половина гаража 1", "Половина гаража 2" })
        {
            w.GoDown(w.Rows.Single(r => r.Name == name));
            var row = Assert.Single(w.Rows);
            Assert.True(row.IsUnknownRow);
            Assert.Equal("?", row.Name);
            Assert.Equal("?", row.QuantityText);
            w.GoUp();
        }
    }

    [Fact]
    public void Добавленный_составной_вопрос_собранный_из_целых_без_вопроса()
    {
        Add("Механизм", 1, new ObjectTraitValues(ObjectTraits.Unknown, 2, 2));
        Add("Корпус", 1);
        Assemble("Станок", "Механизм", "Корпус");

        var tree = Tree("Станок");
        Assert.False(tree.PartsUnknown);
        Assert.True(tree.Children.Single(c => c.Name == "Механизм").PartsUnknown);
        Assert.False(tree.Children.Single(c => c.Name == "Корпус").PartsUnknown);

        var w = Report("Станок");
        w.GoDown(w.Rows[0]);
        Assert.DoesNotContain(w.Rows, r => r.IsUnknownRow);
        w.GoDown(w.Rows.Single(r => r.Name == "Механизм"));
        Assert.True(Assert.Single(w.Rows).IsUnknownRow);
    }
}
