using AL.Data;
using AL.Services;
using AL.ViewModels;
using Xunit;
using Xunit.Abstractions;

namespace AL.Tests;

/// <summary>
/// ТЕСТ 170 (ошибка пользователя, 07.10.2026): «РАЗОБРАТЬ» ОТКАЗЫВАЛ ОБЪЁМНОЙ ЧАСТИ – «Объект «Водка» зарегистрирован в
/// «Свойствах объектов» как объёмный. Объект с другими свойствами под этим названием зарегистрировать нельзя».
/// Причина: разборка воссоздавала часть с пустым «Количеством» единицей, а количество с 26.09.2026 пишется только
/// штучным – объёмная «Водка», полученная разрезанием, становилась по числам штучной.
/// «Собрать» берёт по 0,1 от «Водки» (объём 2) и «Салата овощного» (масса 2) в «Водка-Салат овощной»; разборка окнами,
/// как у пользователя, вынимает одну из частей (в обоих интерфейсах величин).
/// Ожидается: разборка записана, «Водка» в наличии – объёмная, без количества (или с нулём), всего объём 2.
/// </summary>
[Collection("Настройки программы")]
public sealed class DisassembleVolumeTests : IDisposable
{
    private readonly TestBase _db = new();
    private readonly ITestOutputHelper _out;
    private readonly DateTime _t0 = new(2026, 1, 1, 10, 0, 0);
    private int _step;

    public DisassembleVolumeTests(ITestOutputHelper output) => _out = output;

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

    [Theory]
    [InlineData(false, "Водка")]
    [InlineData(true, "Водка")]     // новый интерфейс величин («Число + Ед.») – у пользователя он всегда
    [InlineData(false, "Салат овощной")]  // остаток – одна «Водка»: уровень схлопывается в неё
    [InlineData(true, "Салат овощной")]
    public void Объёмная_часть_вынимается_разборкой(bool newInterface, string taken)
    {
        var was = UserSettings.Current.NumberUnitMode;
        UserSettings.Current.NumberUnitMode = newInterface;   // только в памяти
        try
        {
            Disassemble(taken);
        }
        finally
        {
            UserSettings.Current.NumberUnitMode = was;
        }
    }

    private void Disassemble(string taken)
    {
        // Как у пользователя: «Собрать» берёт ЧАСТЬ «Водки» и «Салата» – служебное разрезание даёт части без количества.
        Add("Водка", Amounts.Single(Measures.Volume, 2m));
        Add("Салат овощной", Amounts.Single(Measures.Mass, 2m));
        var moment = Moment();
        _db.Repo.MergeObjectParts(
            new[]
            {
                MergePartInput.Of(Obj("Водка"), false, Amounts.Single(Measures.Volume, 0.1m)),
                MergePartInput.Of(Obj("Салат овощной"), false, Amounts.Single(Measures.Mass, 0.1m))
            },
            moment, moment, "Водка-Салат овощной", new Dictionary<string, object?>(), null, NoValues, NoValues, NoValues,
            mix: false, newSum: null, newQty: 1, newMass: null);
        var set = Obj("Водка-Салат овощной");

        var dialog = new Dialog();
        var shell = new Shell();
        var parts = new DisassemblePartsViewModel(_db.Repo, new State { CurrentSubjectId = _db.Me }, dialog, shell, set);
        Assert.True(parts.Load());
        var part = Walk(parts.ItemById(set)!).First(x => x.Name.Trim() == taken);
        Assert.True(parts.TryAdd(part));

        var committed = false;
        shell.OnModal = content =>
        {
            var operation = Assert.IsType<DisassembleOperationViewModel>(content);
            foreach (var r in operation.AfterRows)
            {
                _out.WriteLine($"Станет: {r.NameField.Value} К={r.QtyField.Value} О={r.VolumeField.Value} Число={r.UnitNumberField?.Value} Ед={r.UnitField?.Value} изм={r.UnitMeasure?.Field}");
            }

            committed = operation.TryCommit();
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
        var vodka = _db.Repo.GetObjectsInfo(_db.LiveObjectIds()).Where(i => i.Name.Trim() == "Водка").ToList();
        Assert.Equal(2m, vodka.Sum(i => i.Values.Value(Measures.Volume)));
        Assert.All(vodka, i => Assert.Equal(0m, i.Values.Value(Measures.Qty)));
        Assert.Equal(Measures.Volume.Format, _db.Repo.GetObjectTraitsByName("Водка")!.Value.Format);
    }

    private void Dump(ObjectHistoryItem item, int level = 0)
    {
        _out.WriteLine($"{new string(' ', level * 2)}{item.Name} id={item.ObjectId} оп={item.OperationNumber} изм={item.IsChange} сост={item.Composite}");
        foreach (var c in item.Children)
        {
            Dump(c, level + 1);
        }
    }

    /// <summary>
    /// ТЕСТ 171 (ошибка пользователя, 07.10.2026): «Карамель» в составе «Карамель-Калина» получена авто-соединением двух
    /// «Карамелей»; окно выбора частей показывало их под ней, и выбор вложенной давал отказ «Не удалось определить состав
    /// части (нет операции соединения)». Ожидается: части – только «Карамель» и «Калина», вложенных под «Карамелью» нет.
    /// </summary>
    [Fact]
    public void Части_авто_соединения_не_показываются_частями()
    {
        Add("Карамель", Amounts.Single(Measures.Mass, 2m));
        Add("Карамель", Amounts.Single(Measures.Mass, 3m));   // авто-соединение (20) с первой
        Add("Калина", Amounts.Single(Measures.Mass, 10m));
        var moment = Moment();
        _db.Repo.MergeObjectParts(
            new[]
            {
                new MergePartInput(Obj("Карамель"), true, null, null, null),
                new MergePartInput(Obj("Калина"), true, null, null, null)
            },
            moment, moment, "Карамель-Калина", new Dictionary<string, object?>(), null, NoValues, NoValues, NoValues,
            mix: false, newSum: null, newQty: 1, newMass: null);
        var set = Obj("Карамель-Калина");

        var parts = new DisassemblePartsViewModel(_db.Repo, new State { CurrentSubjectId = _db.Me }, new Dialog(), new Shell(), set);
        Assert.True(parts.Load());
        var root = parts.ItemById(set)!;
        Dump(root);

        // Под частями – ни одной «части» (у элементарных их нет); правки (тот же объект на шаг назад) не в счёт.
        var nested = Walk(root).Skip(1)
            .SelectMany(p => p.Children.Where(c => !c.IsChange))
            .Where(c => !c.IsUnknownRow)
            .Select(c => c.Name.Trim())
            .ToList();
        Assert.Empty(nested);
    }
}
