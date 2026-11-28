using AL.Data;
using AL.Services;
using AL.ViewModels;
using Xunit;
using Xunit.Abstractions;

namespace AL.Tests;

/// <summary>
/// ТЕСТ 206 (ошибка пользователя, 10.10.2026): «Кабачки-Брюква» собраны ДВАЖДЫ одним названием – вторая сборка
/// авто-соединилась с первой в кучу 2 шт., «Разделить» отделил штуку «Кабачки-Брюква 2». «Составные части» у обеих
/// показывают состав (спуск по партиям: у каждой штуки исток – своя сборка), а «Разобрать» отвечал «Объект не имеет ни
/// одной части … Разборка невозможна.»: поиск сборки по цепочке предков (FindMergeOperationUpChain) упирался в
/// авто-соединение (20). Ожидается: у обеих штук две части, разборка записывается.
/// </summary>
[Collection("Настройки программы")]
public sealed class DisassembleMergedHeapTests : IDisposable
{
    private readonly TestBase _db = new();
    private readonly ITestOutputHelper _out;
    private readonly DateTime _t0 = new(2026, 1, 1, 10, 0, 0);
    private int _step;

    public DisassembleMergedHeapTests(ITestOutputHelper output) => _out = output;

    public void Dispose() => _db.Dispose();

    private DateTime Moment() => _t0.AddMinutes(++_step);

    private static readonly IReadOnlyList<PhaseValueData> NoValues = Array.Empty<PhaseValueData>();

    private sealed class Dialog : IDialogService
    {
        public List<string> Messages { get; } = new();
        public void ShowMessage(string message, string title = "AL") => Messages.Add(message);
        public void ShowError(string message, string title = "Ошибка") => Messages.Add("ОШИБКА: " + message);
        public bool Confirm(string message, string title = "Подтверждение") => true;
        public string? Prompt(string message, string title = "AL", string initial = "") => null;
    }

    private sealed class Shell : IShellHost
    {
        public Func<object, bool>? OnModal { get; set; }
        public object? OverlayContent => null;
        public bool IsModalActive => false;
        public int ModalGeneration => 0;
        public bool IsMenuBlocked => false;
        public bool? ShowModal(object content, bool blocksMenu = true) => OnModal?.Invoke(content) ?? true;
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

    private int CatalogRef(string name)
        => _db.Repo.FindId("Справочник объектов", "Название", name) is { } id
            ? Convert.ToInt32(id)
            : _db.Repo.InsertReturningId("Справочник объектов", new Dictionary<string, object?> { ["Название"] = name });

    private int Obj(string name)
        => _db.Repo.FindCurrentObjectByCatalog(_db.Me, CatalogRef(name), allowNegative: true)
           ?? throw new InvalidOperationException($"объекта «{name}» нет среди текущих");

    private void Add(string name, Amounts values)
    {
        var moment = Moment();
        _db.Repo.AddObjectsWithMerge(_db.Me, null, moment,
            new[] { new ObjectAddData(CatalogRef(name), moment, null, null, null, Values: values) }, NoValues, NoValues);
    }

    private void Assemble()
    {
        var moment = Moment();
        _db.Repo.MergeObjectParts(
            new[]
            {
                MergePartInput.Of(Obj("Кабачки"), false, Amounts.Single(Measures.Qty, 1m)),
                MergePartInput.Of(Obj("Брюква"), false, Amounts.Single(Measures.Mass, 1m))
            },
            moment, moment, "Кабачки-Брюква", new Dictionary<string, object?>(), null, NoValues, NoValues, NoValues,
            mix: false, newSum: null, newQty: 1, newMass: null);
    }

    /// <summary>Как у пользователя: две сборки → куча 2 шт. → «Разделить» на «Кабачки-Брюква» и «Кабачки-Брюква 2».</summary>
    private void Scenario()
    {
        Add("Кабачки", Amounts.Single(Measures.Qty, 3m));
        Add("Брюква", Amounts.Single(Measures.Mass, 3m));
        Assemble();
        Assemble();   // авто-соединение (20) с первой сборкой
        Assert.Equal(2m, _db.Repo.GetObjectsInfo(new[] { Obj("Кабачки-Брюква") }).Single().Values.Value(Measures.Qty));

        var moment = Moment();
        _db.Repo.SplitObjectElementary(Obj("Кабачки-Брюква"),
            new[] { new SplitPartInput("Кабачки-Брюква", 1, null, null), new SplitPartInput("Кабачки-Брюква 2", 1, null, null) },
            moment, moment, null, NoValues, NoValues, NoValues, byCount: true);
    }

    [Fact]
    public void а_У_обеих_штук_две_части()
    {
        Scenario();
        Assert.Equal(2, _db.Repo.CountDisassemblyParts(Obj("Кабачки-Брюква")));
        Assert.Equal(2, _db.Repo.CountDisassemblyParts(Obj("Кабачки-Брюква 2")));
    }

    [Theory]
    [InlineData("Кабачки-Брюква")]
    [InlineData("Кабачки-Брюква 2")]
    public void б_Разборка_штуки_записывается(string name)
    {
        Scenario();
        var set = Obj(name);
        var dialog = new Dialog();
        var shell = new Shell();
        var parts = new DisassemblePartsViewModel(_db.Repo, new State { CurrentSubjectId = _db.Me }, dialog, shell, set);
        Assert.True(parts.Load());
        var part = Walk(parts.ItemById(set)!).First(x => x.Name.Trim() == "Брюква");
        Assert.True(parts.TryAdd(part));

        var committed = false;
        shell.OnModal = content =>
        {
            committed = Assert.IsType<DisassembleOperationViewModel>(content).TryCommit();
            return committed;
        };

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
            _out.WriteLine("окно: " + m);
        }

        Assert.True(committed, "разборка не записана: " + string.Join(" | ", dialog.Messages));
        // Брюква: 1 кг осталась в наличии, 1 кг вынут из этой штуки (вторая штука свою брюкву хранит).
        var bruk = _db.Repo.GetObjectsInfo(_db.LiveObjectIds()).Where(i => i.Name.Trim() == "Брюква").ToList();
        Assert.Equal(2m, bruk.Sum(i => i.Values.Value(Measures.Mass)));
        // Другая штука не тронута: её состав по-прежнему из двух частей.
        var other = name == "Кабачки-Брюква" ? "Кабачки-Брюква 2" : "Кабачки-Брюква";
        Assert.Equal(2, _db.Repo.CountDisassemblyParts(Obj(other)));
    }

    private static IEnumerable<ObjectHistoryItem> Walk(ObjectHistoryItem item)
    {
        yield return item;
        foreach (var child in item.Children)
        {
            foreach (var x in Walk(child))
            {
                yield return x;
            }
        }
    }
}
