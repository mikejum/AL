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
/// РАЗБОРКА: ИЗЪЯТИЕ НИЖНЕЙ ЧАСТИ (тест пользователя № 19, 14.09.2026).
/// Добавлен объект А, 2 шт. Разделён на А и Б — А остаётся 1 шт. А собран с объектом В (1 шт.)
/// в объект С. Во втором окне «Разобрать» выбирается нижний в дереве объект (некогда добавленный
/// в Систему). Должно быть:
/// а) нижний в иерархии объект показывает количество 1, а не 2;
/// б) в «Станет» служебные поля (Фт, Сч, Вщ) показаны — они известны;
/// в) С разделяется на А (1 шт.) и В (1 шт.).
/// Окна проходятся тем же путём, что у пользователя: второе окно → «Дальше» → третье → «Разобрать».
/// </summary>
[Collection("Настройки программы")]
public sealed class DisassembleLowerPartTests : IDisposable
{
    private readonly TestBase _db;
    private readonly ITestOutputHelper _out;
    private readonly DateTime _t0 = new(2026, 1, 1, 10, 0, 0);
    private int _step;
    private readonly bool _wasSingleUnit;

    public DisassembleLowerPartTests(ITestOutputHelper output)
    {
        _db = new TestBase();
        _out = output;
        _wasSingleUnit = UserSettings.Current.CompositionForSingleUnit;
    }

    public void Dispose()
    {
        UserSettings.Current.CompositionForSingleUnit = _wasSingleUnit;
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

    /// <summary>Окно, открытое модально, отдаётся тесту — он и «нажимает» в нём кнопки.</summary>
    private sealed class Shell : IShellHost
    {
        public Func<object, bool?> OnModal { get; set; } = _ => false;
        public object? OverlayContent => null;
        public bool IsModalActive => false;
        public int ModalGeneration => 0;
        public bool IsMenuBlocked => false;
        public bool? ShowModal(object content, bool blocksMenu = true) => OnModal(content);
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

    // ---------------- данные ----------------

    private int CatalogRef(string name)
        => _db.Repo.FindId("Справочник объектов", "Название", name) is { } id
            ? Convert.ToInt32(id)
            : _db.Repo.InsertReturningId("Справочник объектов", new Dictionary<string, object?> { ["Название"] = name });

    private int? Find(string name) => _db.Repo.FindCurrentObjectByCatalog(_db.Me, CatalogRef(name), allowNegative: true);

    private int Obj(string name) => Find(name) ?? throw new InvalidOperationException($"объекта «{name}» нет среди текущих");

    private void Add(string name, int qty)
    {
        var moment = Moment();
        _db.Repo.AddObjectsWithMerge(_db.Me, null, moment,
            new[] { new ObjectAddData(CatalogRef(name), moment, qty, null, null) }, NoValues, NoValues);
    }

    /// <summary>Сценарий пользователя: А 2 шт. → А (1) и Б (1) → А + В = С.</summary>
    private int BuildC()
    {
        Add("А", 2);
        var moment = Moment();
        _db.Repo.SplitObjectElementary(Obj("А"),
            new[] { new SplitPartInput("А", 1, null, null), new SplitPartInput("Б", 1, null, null) },
            moment, moment, null, NoValues, NoValues, NoValues, byCount: true);

        Add("В", 1);
        moment = Moment();
        _db.Repo.MergeObjectParts(
            new[] { new MergePartInput(Obj("А"), true, null, null, null), new MergePartInput(Obj("В"), true, null, null, null) },
            moment, moment, "С", new Dictionary<string, object?>(), null, NoValues, NoValues, NoValues,
            mix: false, newSum: null, newQty: 1, newMass: null);
        return Obj("С");
    }

    private static IEnumerable<(ObjectHistoryItem Item, int Level)> Walk(ObjectHistoryItem item, int level = 0)
    {
        yield return (item, level);
        foreach (var child in item.Children)
        {
            foreach (var x in Walk(child, level + 1))
            {
                yield return x;
            }
        }
    }

    private void Dump(ObjectHistoryItem root)
    {
        foreach (var (item, level) in Walk(root))
        {
            _out.WriteLine($"{new string(' ', level * 2)}{item.Name} ({item.Quantity}) — операция {item.OperationNumber}");
        }
    }

    private void DumpAfter(DisassembleOperationViewModel op)
    {
        foreach (var r in op.AfterRows)
        {
            _out.WriteLine($"Станет: {r.NameField.Value} К={r.QtyField.Value} Фт={r.Traits?.Format.IconValue} "
                + $"Сч={r.Traits?.Structure.IconValue} Вщ={r.Traits?.Matter.IconValue}");
        }
    }

    [Theory]
    [InlineData(false)]   // вложенность по куче целиком
    [InlineData(true)]    // по одной штуке
    public void Разборка_С_по_нижней_части(bool singleUnit)
    {
        UserSettings.Current.CompositionForSingleUnit = singleUnit;
        var c = BuildC();

        var dialog = new Dialog();
        var shell = new Shell();
        var parts = new DisassemblePartsViewModel(_db.Repo, new State { CurrentSubjectId = _db.Me }, dialog, shell, c);
        Assert.True(parts.Load());
        var root = parts.ItemById(c)!;
        Dump(root);

        // а) Нижний в дереве объект — А, и количество у него 1, а не 2.
        var lowest = Walk(root).OrderByDescending(x => x.Level).First().Item;
        Assert.Equal("А", lowest.Name);
        Assert.Equal(1, lowest.Quantity);
        Assert.DoesNotContain(Walk(root), x => x.Item.Name == "А" && x.Item.Quantity != 1);

        Assert.True(parts.TryAdd(lowest));

        DisassembleOperationViewModel? operation = null;
        var committed = false;
        shell.OnModal = content =>
        {
            operation = Assert.IsType<DisassembleOperationViewModel>(content);
            DumpAfter(operation);

            // б) «Станет»: остаток В и изъятая А — служебные поля известны и показаны.
            Assert.Equal(new[] { "В", "А" }, operation.AfterRows.Select(r => r.NameField.Value));
            foreach (var row in operation.AfterRows)
            {
                Assert.NotNull(row.Traits);
                Assert.Equal(1, Convert.ToInt32(row.Traits!.Format.IconValue));      // штучный
                Assert.Equal(1, Convert.ToInt32(row.Traits.Structure.IconValue));    // элементарный
                Assert.Equal(1, Convert.ToInt32(row.Traits.Matter.IconValue));       // простой
                Assert.All(row.Traits.All, f => Assert.True(f.IsReadOnly));
                Assert.Equal("1", row.QtyField.Value);
            }

            committed = operation.TryCommit();
            return committed;
        };

        // «Дальше» — в потоке интерфейса (STA), как в программе: окно ставит часы ожидания.
        Exception? failure = null;
        var ui = new System.Threading.Thread(() =>
        {
            try
            {
                parts.PickCommand.Execute(null);
            }
            catch (Exception ex)
            {
                failure = ex;
            }
        });
        ui.SetApartmentState(System.Threading.ApartmentState.STA);
        ui.Start();
        ui.Join();
        if (failure is not null)
        {
            System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failure).Throw();
        }

        foreach (var m in dialog.Messages)
        {
            _out.WriteLine("Сообщение: " + m);
        }

        Assert.NotNull(operation);
        Assert.True(committed);

        // в) С разделился на А (1 шт.) и В (1 шт.); самого С больше нет.
        Assert.Equal(1, _db.Repo.GetObjectsInfo(new[] { Obj("А") })[0].Quantity);
        Assert.Equal(1, _db.Repo.GetObjectsInfo(new[] { Obj("В") })[0].Quantity);
        Assert.Null(Find("С"));
    }
}
