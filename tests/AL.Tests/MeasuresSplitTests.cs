using AL.Data;
using AL.Services;
using AL.ViewModels;
using Xunit;
using Xunit.Abstractions;

namespace AL.Tests;

/// <summary>
/// ТЕСТ 115 (этап 3 «новых измерителей», 27.09.2026). Окна «Разрезать/Разделить», «Разложить»,
/// «Разобрать» с объёмом, длиной, площадью — новые измерители ведут себя как масса:
/// а) объёмный объект режется на две части по объёму, остаток считается сам;
/// б) куча штучных с сопутствующим объёмом делится по количеству — объём уходит в той же доле;
/// в) протяжённый объект раскладывается на вещества по длине, остаток — сам считается;
/// г) составной с объёмной частью разбирается — объём части показан в окне и записан в базу.
/// После каждой операции проверяются строки «Объекты» по столбцам «Объём»/«Длина».
/// </summary>
[Collection("Настройки программы")]
public sealed class MeasuresSplitTests : IDisposable
{
    private readonly TestBase _db;
    // Окна здесь заполняют «Работу выполнена» не всегда: «Принудительный расчёт трудовой стоимости» (по умолчанию
    // включён) выключается на время теста, иначе исход зависел от настроек, оставленных другими классами.
    private readonly bool _force = UserSettings.Current.ForceCostCalculation;
    private readonly ITestOutputHelper _out;
    private readonly DateTime _t0 = new(2026, 1, 1, 10, 0, 0);
    private int _step;

    public MeasuresSplitTests(ITestOutputHelper output)
    {
        _db = new TestBase();
        UserSettings.Current.ForceCostCalculation = false;
        _out = output;
        AppClock.UseSystemTime = true;
    }

    public void Dispose()
    {
        UserSettings.Current.ForceCostCalculation = _force;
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
        public int TreeDepth { get; set; } = 10;
        public bool UseSystemTime { get; set; } = true;
        public bool UseCustomTime { get; set; }
        public DateTime CustomNow { get; set; }
        public string CustomNowText { get; set; } = string.Empty;
    }

    private State NewState() => new() { CurrentSubjectId = _db.Me };

    // ---------------- данные ----------------

    private int CatalogRef(string name)
        => _db.Repo.FindId("Справочник объектов", "Название", name) is { } id
            ? Convert.ToInt32(id)
            : _db.Repo.InsertReturningId("Справочник объектов", new Dictionary<string, object?> { ["Название"] = name });

    private int Obj(string name)
        => _db.Repo.FindCurrentObjectByCatalog(_db.Me, CatalogRef(name), allowNegative: true)
           ?? throw new InvalidOperationException($"объекта «{name}» нет среди текущих");

    /// <summary>Добавить объект с величинами по всем измерителям (объём, длина — через Values).</summary>
    private int Add(string name, Amounts values)
    {
        var moment = Moment();
        _db.Repo.AddObjectsWithMerge(_db.Me, null, moment,
            new[] { new ObjectAddData(CatalogRef(name), moment, null, null, null, Values: values) }, NoValues, NoValues);
        return Obj(name);
    }

    /// <summary>Живые строки «Объекты»: название → величины по столбцам измерителей.</summary>
    private List<(string Name, Amounts A)> Live()
    {
        var rows = new List<(string, Amounts)>();
        using var conn = new OleDbConnection(_db.ConnectionString);
        conn.Open();
        using var cmd = new OleDbCommand(
            $"SELECT so.[Название] AS Nm, {Measures.ColumnsSql("o")} FROM [Объекты] AS o " +
            "LEFT JOIN [Справочник объектов] AS so ON o.[Объект] = so.[ID] " +
            "WHERE o.[Дата выбытия] IS NULL ORDER BY o.[ID]", conn);
        using var r = cmd.ExecuteReader();
        while (r.Read())
        {
            rows.Add(((r["Nm"]?.ToString() ?? string.Empty).Trim(), Amounts.Read(r)));
        }

        foreach (var (name, a) in rows)
        {
            _out.WriteLine($"в наличии: {name} {a}");
        }

        return rows;
    }

    private static Amounts Of(string name, IReadOnlyList<(string Name, Amounts A)> live)
        => live.Single(x => x.Name == name).A;

    [Fact]
    public void а_Разрезать_объёмный_объект_по_объёму_остаток_считается_сам()
    {
        var barrel = Add("Бочка", Amounts.Single(Measures.Volume, 10m));
        var dialog = new Dialog();
        var w = new SplitOperationViewModel(_db.Repo, NewState(), dialog, new Shell(), barrel);
        Assert.True(w.Load());

        // Поровну: 5 и 5; объём правится, масса — нет.
        Assert.Equal("5", w.Parts[0].VolumeField.Value);
        Assert.Equal("5", w.Parts[1].VolumeField.Value);
        Assert.False(w.Parts[0].VolumeField.IsReadOnly);
        Assert.True(w.Parts[0].MassField.IsReadOnly);

        // Первой части — 4, вторая добирает до целого сама.
        w.Parts[0].VolumeField.Value = "4";
        Assert.Equal("6", w.Parts[1].VolumeField.Value);

        Assert.True(w.TryCommit(), string.Join(" | ", dialog.Messages));

        var live = Live();
        Assert.Equal(2, live.Count);
        Assert.Equal(4m, Of("Бочка, часть 1", live)[Measures.Volume]);
        Assert.Equal(6m, Of("Бочка, часть 2", live)[Measures.Volume]);
        Assert.All(live, x => Assert.Null(x.A[Measures.Mass]));
        Assert.All(live, x => Assert.Equal(0m, x.A.Value(Measures.Qty)));
    }

    [Fact]
    public void б_Разделить_кучу_штучных_с_объёмом_объём_в_доле()
    {
        var pipes = Add("Труба", Amounts.Single(Measures.Qty, 4m).With(Measures.Volume, 8m));
        var dialog = new Dialog();
        var w = new SplitOperationViewModel(_db.Repo, NewState(), dialog, new Shell(), pipes, byCount: true);
        Assert.True(w.Load());

        // Поровну: 2 + 2, объём 4 + 4; объём не правится (доля количества).
        Assert.Equal("4", w.Parts[0].VolumeField.Value);
        Assert.True(w.Parts[0].VolumeField.IsReadOnly);

        w.Parts[0].NameField.Value = "Труба короткая";
        w.Parts[0].QtyField.Value = "1";
        Assert.Equal("3", w.Parts[1].QtyField.Value);
        Assert.Equal("2", w.Parts[0].VolumeField.Value);
        Assert.Equal("6", w.Parts[1].VolumeField.Value);

        Assert.True(w.TryCommit(), string.Join(" | ", dialog.Messages));

        var live = Live();
        Assert.Equal(2, live.Count);
        var shortPipe = Of("Труба короткая", live);
        Assert.Equal(1, shortPipe.Qty);
        Assert.Equal(2m, shortPipe[Measures.Volume]);
        var rest = Of("Труба", live);
        Assert.Equal(3, rest.Qty);
        Assert.Equal(6m, rest[Measures.Volume]);
    }

    [Fact]
    public void в_Разложить_протяжённый_объект_на_вещества_по_длине()
    {
        Add("Сталь", Amounts.Single(Measures.Length, 6m));
        Add("Медь", Amounts.Single(Measures.Length, 4m));
        var moment = Moment();
        _db.Repo.MergeObjectParts(
            new[]
            {
                MergePartInput.Of(Obj("Сталь"), true, Amounts.Empty),
                MergePartInput.Of(Obj("Медь"), true, Amounts.Empty),
            },
            moment, moment, "Провод", new Dictionary<string, object?>(), null, NoValues, NoValues, NoValues,
            mix: true, newValues: Amounts.Single(Measures.Length, 10m));
        var wire = Obj("Провод");
        Assert.Equal(10m, Of("Провод", Live())[Measures.Length]);

        var parts = _db.Repo.GetMaterialComposition(wire).Parts;
        Assert.Equal(2, parts.Count);
        var steel = parts.Single(p => p.Name.Trim() == "Сталь").ObjectRef;
        var input = parts.Select(p => new DecomposePartInput(p.ObjectRef, p.Name, p.Mass, null,
            Chosen: p.ObjectRef == steel, Quantity: p.Quantity, SourceId: p.SourceId)).ToList();

        var dialog = new Dialog();
        var w = new DecomposeOperationViewModel(_db.Repo, NewState(), dialog, new Shell(), wire, input);
        Assert.True(w.Load());

        // Строка 0 — остаток (единственное невыбранное вещество, «Медь»), строка 1 — «Сталь».
        Assert.Equal(2, w.Parts.Count);
        var rest = w.Parts[0];
        var chosen = w.Parts[1];
        Assert.Equal("Сталь", chosen.NameField.Value.Trim());
        Assert.False(chosen.LengthField.IsReadOnly);
        Assert.True(chosen.MassField.IsReadOnly);

        // Длина стали — 6; остаток считается сам: 10 − 6 = 4.
        chosen.LengthField.Value = "6";
        Assert.Equal("4", rest.LengthField.Value);

        Assert.True(w.TryCommit(), string.Join(" | ", dialog.Messages));

        var live = Live();
        Assert.Equal(6m, Of("Сталь", live)[Measures.Length]);
        Assert.Equal(4m, Of("Медь", live)[Measures.Length]);
        Assert.DoesNotContain(live, x => x.Name == "Провод");
        Assert.All(live, x => Assert.Null(x.A[Measures.Mass]));
    }

    [Fact]
    public void в2_Разложить_извлечённое_не_больше_взятого_по_длине()
    {
        Add("Сталь", Amounts.Single(Measures.Length, 6m));
        Add("Медь", Amounts.Single(Measures.Length, 4m));
        var moment = Moment();
        _db.Repo.MergeObjectParts(
            new[]
            {
                MergePartInput.Of(Obj("Сталь"), true, Amounts.Empty),
                MergePartInput.Of(Obj("Медь"), true, Amounts.Empty),
            },
            moment, moment, "Провод", new Dictionary<string, object?>(), null, NoValues, NoValues, NoValues,
            mix: true, newValues: Amounts.Single(Measures.Length, 10m));
        var wire = Obj("Провод");
        var parts = _db.Repo.GetMaterialComposition(wire).Parts;
        var steel = parts.Single(p => p.Name.Trim() == "Сталь").ObjectRef;
        var input = parts.Select(p => new DecomposePartInput(p.ObjectRef, p.Name, p.Mass, null,
            Chosen: p.ObjectRef == steel, Quantity: p.Quantity, SourceId: p.SourceId)).ToList();

        var dialog = new Dialog();
        var w = new DecomposeOperationViewModel(_db.Repo, NewState(), dialog, new Shell(), wire, input);
        Assert.True(w.Load());
        w.Parts[1].LengthField.Value = "12";
        w.Parts[0].LengthField.Value = "1";

        Assert.False(w.TryCommit());
        _out.WriteLine("окно: " + string.Join(" | ", dialog.Messages));
        Assert.Empty(dialog.Messages);
        Assert.False(w.TryCommit());
        Assert.Equal(NumericField.ExceedsOriginalMessage, Assert.Single(dialog.Messages));
        Assert.True(w.Parts[1].LengthField.Invalid);
    }

    [Fact]
    public void г_Разобрать_составной_с_объёмной_частью()
    {
        Add("Бак", Amounts.Single(Measures.Volume, 5m));
        Add("Крышка", Amounts.Single(Measures.Qty, 1m));
        var moment = Moment();
        _db.Repo.MergeObjectParts(
            new[]
            {
                MergePartInput.Of(Obj("Бак"), true, Amounts.Empty),
                MergePartInput.Of(Obj("Крышка"), true, Amounts.Empty),
            },
            moment, moment, "Агрегат", new Dictionary<string, object?>(), null, NoValues, NoValues, NoValues,
            mix: false, newSum: null, newQty: 1, newMass: null);
        var unit = Obj("Агрегат");

        var tree = new DisassemblePartsViewModel(_db.Repo, NewState(), new Dialog(), new Shell(), unit);
        Assert.True(tree.Load(), "дерево вложенности не построилось");
        var root = tree.ItemById(unit)!;
        var children = root.Children.Where(c => !c.IsChange).ToList();
        var tankIndex = children.FindIndex(c => c.Name.Trim() == "Бак");
        Assert.True(tankIndex >= 0, "части «Бак» нет в дереве");

        var dialog = new Dialog();
        var w = new DisassembleOperationViewModel(_db.Repo, dialog, new Shell(), root,
            new[] { (new ComplectRow(children[tankIndex]), (IReadOnlyList<int>)new[] { tankIndex }) });
        Assert.True(w.Load(), string.Join(" | ", dialog.Messages));

        // Строка 0 — остаток (уцелела одна часть — «Крышка»), строка 1 — изымаемый «Бак» с объёмом.
        Assert.Equal(2, w.AfterRows.Count);
        Assert.Equal("Крышка", w.AfterRows[0].NameField.Value.Trim());
        Assert.Equal("Бак", w.AfterRows[1].NameField.Value.Trim());
        Assert.Equal("5", w.AfterRows[1].VolumeField.Value);
        Assert.Equal(string.Empty, w.AfterRows[1].MassField.Value);
        Assert.Equal("5", w.BeforeRows[0].VolumeField.Value);

        Assert.True(w.TryCommit(), string.Join(" | ", dialog.Messages));

        var live = Live();
        Assert.Equal(5m, Of("Бак", live)[Measures.Volume]);
        Assert.Equal(1, Of("Крышка", live).Qty);
        Assert.DoesNotContain(live, x => x.Name == "Агрегат");
    }
}
