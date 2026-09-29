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
/// ТЕСТ 89 (решение пользователя, 25.09.2026). НАЗВАНИЕ ИТОГОВОГО ОБЪЕКТА ПО УМОЛЧАНИЮ:
/// «Собрать» – исходные через дефис («Помидор-Огурец»); «Разрезать» – «Огурец, часть 1»,
/// «Огурец, часть 2»; «Расплавить» – «Узел расплавленный»; «Сплавить» – «Помидор-Огурец
/// расплавленный». Занятое объектом с другими свойствами название – с цифрой 2, 3 …
/// </summary>
public sealed class DefaultNameTests : IDisposable
{
    private readonly TestBase _db;
    private readonly ITestOutputHelper _out;

    public DefaultNameTests(ITestOutputHelper output)
    {
        _db = new TestBase();
        _out = output;
        AppClock.UseSystemTime = true;
    }

    public void Dispose() => _db.Dispose();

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
        public bool? ShowModal(object content, bool blocksMenu = true) => false;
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

    private int CatalogRef(string name)
        => _db.Repo.FindId("Справочник объектов", "Название", name) is { } id
            ? Convert.ToInt32(id)
            : _db.Repo.InsertReturningId("Справочник объектов", new Dictionary<string, object?> { ["Название"] = name });

    private static DateTime Now() { var n = DateTime.Now; return new DateTime(n.Year, n.Month, n.Day, n.Hour, n.Minute, n.Second); }

    private int Add(string name, int qty, double? mass = null)
    {
        var m = Now().AddMinutes(-3);
        _db.Repo.AddObjectsWithMerge(_db.Me, null, m,
            new[] { new ObjectAddData(CatalogRef(name), m, qty, mass, (decimal?)null) }, NoValues, NoValues);
        return _db.LiveObjectIds().Max();
    }

    private int Merge(string name, params int[] ids)
    {
        CatalogRef(name);
        var m = Now().AddMinutes(-2);
        _db.Repo.MergeObjectParts(ids.Select(i => new MergePartInput(i, true, null, null, null)).ToList(),
            m, m, name, new Dictionary<string, object?>(), null, NoValues, NoValues, NoValues,
            mix: false, newSum: null, newQty: 1, newMass: null);
        return _db.Repo.FindCurrentObjectByCatalog(_db.Me, CatalogRef(name), allowNegative: true)!.Value;
    }

    private static string NameOf(MergeOperationViewModel w)
        => w.Fields.First(f => f.Name == MergeOperationViewModel.FName).Value;

    [Fact]
    public void Собрать_и_сплавить_называют_итог_через_дефис()
    {
        var tomato = Add("Помидор", 1);
        var cucumber = Add("Огурец", 1);

        var merge = new MergeOperationViewModel(_db.Repo, NewState(), _dialog, _shell, new[] { tomato, cucumber });
        Assert.True(merge.Load());
        _out.WriteLine($"Собрать: {NameOf(merge)}");
        Assert.Equal("Помидор-Огурец", NameOf(merge));

        var sand = Add("Песок", 0, 10d);
        var clay = Add("Глина", 0, 5d);
        var mix = new MergeOperationViewModel(_db.Repo, NewState(), _dialog, _shell, new[] { sand, clay }, mix: true);
        Assert.True(mix.Load());
        _out.WriteLine($"Сплавить: {NameOf(mix)}");
        Assert.Equal("Песок-Глина расплавленный", NameOf(mix));
    }

    [Fact]
    public void Занятое_другими_свойствами_название_получает_цифру()
    {
        // «Помидор-Огурец» уже есть – ВЕСОВОЙ элементарный простой (эталон известен), а «Собрать»
        // даёт штучный составной сложный: название занято, предлагается «Помидор-Огурец 2».
        Add("Помидор-Огурец", 0, 3d);
        var w = new MergeOperationViewModel(_db.Repo, NewState(), _dialog, _shell, new[] { Add("Помидор", 1), Add("Огурец", 1) });
        Assert.True(w.Load());
        _out.WriteLine($"Собрать при занятом названии: {NameOf(w)}");
        Assert.Equal("Помидор-Огурец 2", NameOf(w));

        // Занято и «… 2» – идёт «… 3».
        Add("Помидор-Огурец 2", 0, 3d);
        var w3 = new MergeOperationViewModel(_db.Repo, NewState(), _dialog, _shell, new[] { Add("Помидор", 1), Add("Огурец", 1) });
        Assert.True(w3.Load());
        Assert.Equal("Помидор-Огурец 3", NameOf(w3));

        // Тёзка с ТЕМИ ЖЕ свойствами (штучный составной сложный – собран прежде) не мешает:
        // название годится, объект авто-соединится.
        Merge("Гайка-Болт", Add("Гайка", 1), Add("Болт", 1));
        var same = new MergeOperationViewModel(_db.Repo, NewState(), _dialog, _shell, new[] { Add("Гайка", 1), Add("Болт", 1) });
        Assert.True(same.Load());
        Assert.Equal("Гайка-Болт", NameOf(same));
    }

    [Fact]
    public void Разрезать_называет_части_по_номерам_а_расплавить_добавляет_слово()
    {
        var cucumber = Add("Огурец", 0, 2d);
        var split = new SplitOperationViewModel(_db.Repo, NewState(), _dialog, _shell, cucumber);
        Assert.True(split.Load());
        var parts = split.Parts.Select(p => p.NameField.Value).ToList();
        _out.WriteLine($"Разрезать: {string.Join(" | ", parts)}");
        Assert.Equal("Огурец, часть 1", parts[0]);
        Assert.Equal("Огурец, часть 2", parts[1]);
        split.AddPartCommand.Execute(null);
        Assert.Equal("Огурец, часть 3", split.Parts[2].NameField.Value);

        // «Разделить» по количеству (решение пользователя, 25.09.2026): первая часть – «Новое название»
        // с правимым количеством, ПОСЛЕДНЯЯ – исходный объект под своим названием, количество заперто
        // (остаток). Новая часть встаёт перед исходным, убирается тоже она.
        var bolts = Add("Болт", 6);
        var divide = new SplitOperationViewModel(_db.Repo, NewState(), _dialog, _shell, bolts, byCount: true);
        Assert.True(divide.Load());
        Assert.Equal("Новое название", divide.Parts[0].NameField.Value);
        Assert.False(divide.Parts[0].QtyField.IsReadOnly);
        Assert.Equal("Болт", divide.Parts[1].NameField.Value);
        Assert.True(divide.Parts[1].QtyField.IsReadOnly);
        divide.AddPartCommand.Execute(null);
        Assert.Equal(new[] { "Новое название", "Новое название", "Болт" }, divide.Parts.Select(p => p.NameField.Value));
        Assert.True(divide.Parts[2].QtyField.IsReadOnly);
        divide.RemovePartCommand.Execute(null);
        Assert.Equal(new[] { "Новое название", "Болт" }, divide.Parts.Select(p => p.NameField.Value));

        var node = Merge("Узел", Add("Винт", 1), Add("Шайба", 1));
        var remelt = new RemeltOperationViewModel(_db.Repo, NewState(), _dialog, _shell, node, meltUnits: false);
        Assert.True(remelt.Load());
        _out.WriteLine($"Расплавить: {remelt.AfterRows[0].NameField.Value}");
        Assert.Equal("Узел расплавленный", remelt.AfterRows[0].NameField.Value);

        var screws = Add("Саморез", 4);
        var units = new RemeltOperationViewModel(_db.Repo, NewState(), _dialog, _shell, screws, meltUnits: true);
        Assert.True(units.Load());
        Assert.Equal("Саморез расплавленный", units.AfterRows[0].NameField.Value);
    }
}
