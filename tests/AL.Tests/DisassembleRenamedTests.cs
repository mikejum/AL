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
/// РАЗБОРКА ПЕРЕИМЕНОВАННОГО СОСТАВНОГО ОБЪЕКТА (тесты пользователя № 20–21, 14.09.2026).
/// Созданы объекты 1 и 2 (по 1 шт.), собраны в объект 1-2, затем «Изменить» дал ему название 3.
/// № 20: вынимается объект 1 — в «Станет» должны оказаться объекты 2 и 1 (в составе 3 без 1 остаётся
///       лишь 2, и он, по сути, им и является: единственная оставшаяся часть предлагается по умолчанию).
/// № 21: вынимается объект 1-2 — при переходе в третье окно запрет «Вы пытаетесь вынуть объект из
///       самого себя. Это невозможно: вынимайте составные части.».
/// Окна проходятся тем же путём, что у пользователя: второе окно → «Дальше» → третье.
/// </summary>
[Collection("Настройки программы")]
public sealed class DisassembleRenamedTests : IDisposable
{
    private const string One = "Объект 1";
    private const string Two = "Объект 2";
    private const string OneTwo = "Объект 1-2";
    private const string Three = "Объект 3";

    private readonly TestBase _db;
    private readonly ITestOutputHelper _out;
    private readonly DateTime _t0 = new(2026, 1, 1, 10, 0, 0);
    private int _step;
    private readonly bool _wasSingleUnit;

    public DisassembleRenamedTests(ITestOutputHelper output)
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

    /// <summary>Окно, открытое модально, отдаётся тесту.</summary>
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

    private int Obj(string name)
        => _db.Repo.FindCurrentObjectByCatalog(_db.Me, CatalogRef(name), allowNegative: true)
           ?? throw new InvalidOperationException($"объекта «{name}» нет среди текущих");

    private void Add(string name, int qty)
    {
        var moment = Moment();
        _db.Repo.AddObjectsWithMerge(_db.Me, null, moment,
            new[] { new ObjectAddData(CatalogRef(name), moment, qty, null, null) }, NoValues, NoValues);
    }

    /// <summary>Сценарий пользователя: 1 + 2 = 1-2, затем «Изменить» название на 3.</summary>
    private int BuildThree()
    {
        Add(One, 1);
        Add(Two, 1);
        var moment = Moment();
        _db.Repo.MergeObjectParts(
            new[] { new MergePartInput(Obj(One), true, null, null, null), new MergePartInput(Obj(Two), true, null, null, null) },
            moment, moment, OneTwo, new Dictionary<string, object?>(), null, NoValues, NoValues, NoValues,
            mix: false, newSum: null, newQty: 1, newMass: null);

        moment = Moment();
        _db.Repo.ModifyObjects(new[] { new ModifyObjectInput(Obj(OneTwo), 1, null, null, Three) },
            moment, moment, null, NoValues, NoValues, NoValues);
        return Obj(Three);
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
            _out.WriteLine($"{new string(' ', level * 2)}{item.Name} ({item.Quantity}) — операция {item.OperationNumber}"
                + (item.IsChange ? " [изменение]" : string.Empty));
        }
    }

    /// <summary>Второе окно «Разобрать» по объекту 3, в окошке выбора — узел <paramref name="pick"/>.</summary>
    private (DisassemblePartsViewModel Parts, Dialog Dialog, Shell Shell) SecondWindow(string pick)
    {
        var three = BuildThree();
        var dialog = new Dialog();
        var shell = new Shell();
        var parts = new DisassemblePartsViewModel(_db.Repo, new State { CurrentSubjectId = _db.Me }, dialog, shell, three);
        Assert.True(parts.Load());
        var root = parts.ItemById(three)!;
        Dump(root);

        var node = Walk(root).Select(x => x.Item).First(i => i.Name == pick && i.ObjectId != three);
        parts.TryAdd(node);
        return (parts, dialog, shell);
    }

    /// <summary>«Дальше» — в потоке интерфейса (STA), как в программе: окно ставит часы ожидания.</summary>
    private static void PressNext(DisassemblePartsViewModel parts)
    {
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
    }

    [Theory]
    [InlineData(false)]   // вложенность по куче целиком
    [InlineData(true)]    // по одной штуке
    public void Тест20_вынуть_объект_1_в_Станет_объекты_2_и_1(bool singleUnit)
    {
        UserSettings.Current.CompositionForSingleUnit = singleUnit;
        var (parts, dialog, shell) = SecondWindow(One);

        DisassembleOperationViewModel? operation = null;
        shell.OnModal = content =>
        {
            operation = Assert.IsType<DisassembleOperationViewModel>(content);
            return false;
        };

        PressNext(parts);
        dialog.Messages.ForEach(m => _out.WriteLine("Сообщение: " + m));

        Assert.NotNull(operation);
        var names = operation!.AfterRows.Select(r => r.NameField.Value).ToList();
        _out.WriteLine("Станет: " + string.Join(", ", names));
        Assert.Equal(new[] { Two, One }, names);
    }

    /// <summary>
    /// № 21 (уточнено пользователем 14.09.2026): объект 1-2 — это объект 3 до «Изменить», а не его
    /// часть. а) Среди частей объекта 3 его нет; б) попади он всё же в окошко выбора — «Дальше»
    /// выдаёт запрет и третье окно не открывает.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Тест21_вынуть_объект_1_2_запрет(bool singleUnit)
    {
        UserSettings.Current.CompositionForSingleUnit = singleUnit;
        var three = BuildThree();
        var dialog = new Dialog();
        var shell = new Shell();
        var parts = new DisassemblePartsViewModel(_db.Repo, new State { CurrentSubjectId = _db.Me }, dialog, shell, three);
        Assert.True(parts.Load());
        var root = parts.ItemById(three)!;
        Dump(root);

        // а) Среди частей объекта 3 объекта 1-2 нет.
        Assert.DoesNotContain(Walk(root), x => x.Item.Name == OneTwo);

        // б) Объект 1-2 из «Истории объекта» (там «Изменить» виден) положен в окошко выбора.
        var previous = _db.Repo.GetObjectHistory(three, forward: false, maxDepth: 1)!
            .Children.Single(c => c.Name == OneTwo);
        Assert.True(parts.TryAdd(previous));

        var opened = false;
        shell.OnModal = _ =>
        {
            opened = true;
            return false;
        };

        PressNext(parts);
        dialog.Messages.ForEach(m => _out.WriteLine("Сообщение: " + m));

        Assert.False(opened);
        Assert.Equal("Вы пытаетесь вынуть объект из самого себя. Это невозможно: вынимайте составные части.",
            Assert.Single(dialog.Messages));
    }
}
