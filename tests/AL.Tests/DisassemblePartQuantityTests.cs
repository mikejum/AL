using AL.Data;
using AL.Services;
using AL.ViewModels;
using Xunit;
using Xunit.Abstractions;

namespace AL.Tests;

/// <summary>
/// ТЕСТ ПОЛЬЗОВАТЕЛЯ № 70 (20.09.2026). Разборка: ИЗЪЯТИЕ ЧАСТИ КУЧИ.
///
/// Задача: собрать штучные объекты, среди них множественные, в один составной; вынуть из него
/// не всю множественную часть, а её количественную долю.
/// Что должно получиться: изъятое количество выходит наружу отдельным объектом, оставшееся
/// остаётся частью составного.
///
/// Здесь: «Болт» 5 шт. и «Гайка» 2 шт. собраны в «Механизм»; вынимается 2 болта из 5.
/// Ожидается: в наличии «Болт» 2 шт., а в составе «Механизма» — «Болт» 3 шт. и «Гайка» 2 шт.
/// Окна проходятся тем же путём, что у пользователя: второе окно «Разобрать» → «Дальше» →
/// третье окно → правка количества изымаемой части → «Разобрать».
/// </summary>
[Collection("Настройки программы")]
public sealed class DisassemblePartQuantityTests : IDisposable
{
    private readonly TestBase _db;
    private readonly ITestOutputHelper _out;
    private readonly DateTime _t0 = new(2026, 1, 1, 10, 0, 0);
    private int _step;
    private readonly bool _wasSingleUnit;

    public DisassemblePartQuantityTests(ITestOutputHelper output)
    {
        _db = new TestBase();
        _out = output;
        _wasSingleUnit = UserSettings.Current.CompositionForSingleUnit;
        UserSettings.Current.CompositionForSingleUnit = false;
    }

    public void Dispose()
    {
        UserSettings.Current.CompositionForSingleUnit = _wasSingleUnit;
        _db.Dispose();
    }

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

    /// <summary>Окно, открытое модально, отдаётся тесту — он и «нажимает» в нём кнопки.</summary>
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

    /// <summary>Болты (5 шт.) и гайки (2 шт.) собраны в «Механизм».</summary>
    private int BuildMechanism()
    {
        Add("Болт", 5);
        Add("Гайка", 2);
        var moment = Moment();
        _db.Repo.MergeObjectParts(
            new[]
            {
                new MergePartInput(Obj("Болт"), true, null, null, null),
                new MergePartInput(Obj("Гайка"), true, null, null, null)
            },
            moment, moment, "Механизм", new Dictionary<string, object?>(), null, NoValues, NoValues, NoValues,
            mix: false, newSum: null, newQty: 1, newMass: null);
        return Obj("Механизм");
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

    private void Dump(string what, ObjectHistoryItem root)
    {
        _out.WriteLine(what);
        foreach (var (item, level) in Walk(root))
        {
            _out.WriteLine($"{new string(' ', level * 2)}{item.Name} ({item.Quantity})");
        }
    }

    /// <summary>Состав объекта: название → количество (первый уровень дерева вложенности).</summary>
    private Dictionary<string, int> Parts(int objectId, string what)
    {
        var view = new DisassemblePartsViewModel(_db.Repo, new State { CurrentSubjectId = _db.Me },
            new Dialog(), new Shell(), objectId);
        Assert.True(view.Load(), "дерево вложенности не построилось");
        var root = view.ItemById(objectId)!;
        Dump(what, root);
        return root.Children.ToDictionary(c => c.Name.Trim(), c => c.Quantity ?? 0);
    }

    [Fact]
    public void а_Количественная_часть_вынимается_остальное_остаётся_в_составном()
    {
        var mech = BuildMechanism();
        Assert.Equal(new Dictionary<string, int> { ["Болт"] = 5, ["Гайка"] = 2 }, Parts(mech, "до разборки:"));

        TakeOutBolts(mech);

        // а) изъятые два болта — в наличии, три остались в «Механизме».
        var live = _db.Repo.GetObjectsInfo(_db.LiveObjectIds()).ToList();
        foreach (var i in live)
        {
            _out.WriteLine($"в наличии: {i.Name} К={i.Quantity} составной={i.Composite}");
        }

        Assert.Equal(2, live.Single(i => i.Name.Trim() == "Болт").Quantity);
        var mechAfter = live.Single(i => i.Name.Trim() == "Механизм");
        Assert.Equal(new Dictionary<string, int> { ["Болт"] = 3, ["Гайка"] = 2 },
            Parts(mechAfter.Id, "после разборки:"));
    }

    /// <summary>
    /// ВЕЩЕСТВЕННЫЙ СОСТАВ ПОСЛЕ РАЗБОРКИ ПО КОЛИЧЕСТВУ (проверка по просьбе пользователя, 04.10.2026, тест 145): у вынутых
    /// 2 болтов – «Болт» 2 шт., у «Механизма» – 3 болта и 2 гайки; доли известны (не «?»).
    /// </summary>
    [Fact]
    public void в_Вещественный_состав_после_разборки_по_количеству()
    {
        var mech = BuildMechanism();
        TakeOutBolts(mech);

        var live = _db.Repo.GetObjectsInfo(_db.LiveObjectIds()).ToList();
        var bolts = _db.Repo.GetMaterialComposition(live.Single(i => i.Name.Trim() == "Болт").Id);
        var rest = _db.Repo.GetMaterialComposition(live.Single(i => i.Name.Trim() == "Механизм").Id);
        foreach (var p in bolts.Parts.Concat(rest.Parts))
        {
            _out.WriteLine($"{p.Name}: К={p.Quantity} М={p.Mass} неизвестно={p.Unknown}");
        }

        _out.WriteLine($"количества надёжны: {bolts.QuantityKnown} / {rest.QuantityKnown}");
        var taken = Assert.Single(bolts.Parts);
        Assert.Equal(("Болт", 2, false), (taken.Name.Trim(), taken.Quantity, taken.Unknown));
        Assert.True(bolts.QuantityKnown);
        Assert.Equal(new[] { ("Болт", 3, false), ("Гайка", 2, false) },
            rest.Parts.OrderBy(p => p.Name).Select(p => (p.Name.Trim(), p.Quantity, p.Unknown)).ToArray());
        Assert.True(rest.QuantityKnown);
    }

    /// <summary>Вынуть из «Механизма» 2 болта из 5 – окнами, как у пользователя.</summary>
    private void TakeOutBolts(int mech)
    {
        var dialog = new Dialog();
        var shell = new Shell();
        var parts = new DisassemblePartsViewModel(_db.Repo, new State { CurrentSubjectId = _db.Me }, dialog, shell, mech);
        Assert.True(parts.Load());
        var bolts = Walk(parts.ItemById(mech)!).First(x => x.Item.Name.Trim() == "Болт").Item;
        Assert.Equal(5, bolts.Quantity);
        Assert.True(parts.TryAdd(bolts));

        var committed = false;
        shell.OnModal = content =>
        {
            var operation = Assert.IsType<DisassembleOperationViewModel>(content);
            foreach (var r in operation.AfterRows)
            {
                _out.WriteLine($"Станет: {r.NameField.Value} К={r.QtyField.Value} (правится: {!r.QtyField.IsReadOnly})");
            }

            // Строка 0 — остаток «Механизм», строка 1 — изымаемая часть «Болт».
            var withdrawn = operation.AfterRows[1];
            Assert.Equal("Болт", withdrawn.NameField.Value);
            Assert.Equal("5", withdrawn.QtyField.Value);

            // ВЫНИМАЕМ НЕ ВСЮ КУЧУ, А ЧАСТЬ: количество изымаемой части правится.
            Assert.False(withdrawn.QtyField.IsReadOnly, "количество изымаемой части не правится");
            withdrawn.QtyField.Value = "2";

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
    }
}
