using System.Data.OleDb;
using System.Globalization;
using AL.Data;
using AL.Services;
using AL.ViewModels;
using Xunit;
using Xunit.Abstractions;

namespace AL.Tests;

/// <summary>
/// ТЕСТ 114 (этап 3 «новых измерителей», 27.09.2026). Итог «Собрать»/«Сплавить», «Расплавить» и
/// сплавления единиц может быть объёмным, протяжённым или плоским (решение пользователя):
/// а) «Сплавить» два объёмных — по умолчанию итог по объёму, сумма объёмов, количество пусто;
///    значок «Фт» — объёмный; в базе у итога объём, без количества и массы;
/// б) «Собрать» штучный с объёмным в итог по объёму — итог обязан превышать объём исходных объёмных
///    (то же правило, что у массы); заполнены и количество, и объём — запись просит стереть лишнее;
///    коэффициент штуки не пишется (К→О — этап 4);
/// в) «Расплавить» составной в протяжённый — в базе длина;
/// г) сплавление единиц в плоский — в базе площадь.
/// После каждой операции строки «Объекты» сверяются по столбцам «Объём»/«Длина»/«Площадь».
/// </summary>
public sealed class MeasuresMergeTests : IDisposable
{
    private readonly TestBase _db;
    private readonly ITestOutputHelper _out;
    private readonly DateTime _t0 = new(2026, 1, 1, 10, 0, 0);
    private int _step;

    public MeasuresMergeTests(ITestOutputHelper output)
    {
        _db = new TestBase();
        _out = output;
    }

    public void Dispose() => _db.Dispose();

    private static readonly IReadOnlyList<PhaseValueData> NoValues = Array.Empty<PhaseValueData>();

    private DateTime Moment() => _t0.AddMinutes(++_step);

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
        public int TreeDepth { get; set; } = 10;
        public bool UseSystemTime { get; set; } = true;
        public bool UseCustomTime { get; set; }
        public DateTime CustomNow { get; set; }
        public string CustomNowText { get; set; } = string.Empty;
    }

    private readonly Dialog _dialog = new();

    private IAppState NewState() => new State { CurrentSubjectId = _db.Me };

    // ---------------- данные ----------------

    private int CatalogRef(string name)
        => _db.Repo.FindId("Справочник объектов", "Название", name) is { } id
            ? Convert.ToInt32(id)
            : _db.Repo.InsertReturningId("Справочник объектов",
                new Dictionary<string, object?> { ["Название"] = name });

    /// <summary>Объект с величинами по любым измерителям («Добавить»).</summary>
    private int Add(string name, Amounts values)
    {
        var moment = Moment();
        _db.Repo.AddObjectsWithMerge(_db.Me, null, moment,
            new[] { new ObjectAddData(CatalogRef(name), moment, null, null, null, Values: values) }, NoValues, NoValues);
        return Current(name);
    }

    private int AddPieces(string name, int qty) => Add(name, Amounts.Single(Measures.Qty, qty));

    private int AddVolume(string name, decimal volume) => Add(name, Amounts.Single(Measures.Volume, volume));

    /// <summary>Текущий (наличный) объект названия.</summary>
    private int Current(string name)
        => _db.Repo.FindCurrentObjectByCatalog(_db.Me, CatalogRef(name), allowNegative: true)
           ?? throw new InvalidOperationException($"объекта «{name}» нет среди текущих");

    /// <summary>Составной объект из двух штук — репозиторием, как в прочих тестах.</summary>
    private int Assemble(string name, params int[] ids)
    {
        CatalogRef(name);
        var moment = Moment();
        _db.Repo.MergeObjectParts(ids.Select(i => new MergePartInput(i, true, null, null, null)).ToList(),
            moment, moment, name, new Dictionary<string, object?>(), null, NoValues, NoValues, NoValues,
            mix: false, newSum: null, newQty: 1, newMass: null);
        return Current(name);
    }

    /// <summary>Величины строки «Объекты» по всем измерителям — прямо из таблицы.</summary>
    private Amounts AmountsOf(int objectId)
    {
        using var conn = new OleDbConnection(_db.ConnectionString);
        conn.Open();
        using var cmd = new OleDbCommand($"SELECT {Measures.ColumnsSql()} FROM [Объекты] WHERE [ID] = ?", conn);
        cmd.Parameters.Add("?", OleDbType.Integer).Value = objectId;
        using var r = cmd.ExecuteReader();
        Assert.True(r.Read(), $"объект {objectId} не найден");
        var a = Amounts.Read(r);
        _out.WriteLine($"объект {objectId}: {a}");
        return a;
    }

    /// <summary>Единственный натуральный показатель итога — этот измеритель с этой величиной, прочие нули.</summary>
    private void AssertSingle(int objectId, Measure measure, decimal value)
    {
        var a = AmountsOf(objectId);
        Assert.Equal(value, a.Value(measure));
        foreach (var m in Measures.All.Where(m => m != measure && !m.IsMoney))
        {
            Assert.Equal(0m, a.Value(m));
        }

        Assert.Same(measure, a.FirstNonZero());
    }

    // ---------------- окна ----------------

    private static FieldEntry Field(MergeOperationViewModel w, string name)
        => w.Fields.Concat(w.OperationFields).First(f => f.Name == name);

    private MergeOperationViewModel OpenMerge(bool mix, params int[] ids)
    {
        var w = new MergeOperationViewModel(_db.Repo, NewState(), _dialog, new Shell(), ids, mix);
        Assert.True(w.Load());
        return w;
    }

    private bool Commit(Func<bool> tryCommit)
    {
        var ok = tryCommit();
        foreach (var m in _dialog.Messages)
        {
            _out.WriteLine("сообщение: " + m);
        }

        return ok;
    }

    private static string Num(string s)
        => s.Replace(",", CultureInfo.CurrentCulture.NumberFormat.NumberDecimalSeparator);

    // ================= а) сплавить два объёмных =================

    [Fact]
    public void а_Сплавить_два_объёмных_итог_по_объёму_сумма_объёмов()
    {
        var water = AddVolume("Вода", 5m);
        var oil = AddVolume("Масло", 3m);
        var w = OpenMerge(mix: true, water, oil);

        // Умолчания: объём — сумма, количество и масса пусты; значок «Фт» — объёмный.
        Assert.Equal("8", Field(w, "Объём").Value);
        Assert.Equal(string.Empty, Field(w, "Количество").Value);
        Assert.Equal(string.Empty, Field(w, "Масса").Value);
        Assert.Equal(Measures.Volume.Code, Field(w, "Фт").IconValue);
        Assert.Equal("Вода-Масло расплавленный", Field(w, MergeOperationViewModel.FName).Value);

        // Взято 2 из 5 л воды — сумма пересчитывается по взятому.
        w.BeforeRows.First(r => r.ObjectId == water).VolumeField.Value = "2";
        Assert.Equal("5", Field(w, "Объём").Value);
        w.BeforeRows.First(r => r.ObjectId == water).VolumeField.Value = "5";
        Assert.Equal("8", Field(w, "Объём").Value);

        Assert.True(Commit(w.TryCommit));

        var result = Current("Вода-Масло расплавленный");
        AssertSingle(result, Measures.Volume, 8m);
        Assert.DoesNotContain(water, _db.LiveObjectIds());
        Assert.DoesNotContain(oil, _db.LiveObjectIds());

        // Формат нового названия в эталоне — объёмный (4).
        Assert.Equal(Measures.Volume.Format, _db.Repo.GetObjectTraitsByName("Вода-Масло расплавленный")!.Value.Format);
    }

    // ================= б) собрать штучный с объёмным =================

    [Fact]
    public void б_Собрать_штучный_и_объёмный_итог_по_объёму_должен_превышать()
    {
        var bolts = AddPieces("Болт", 5);
        var water = AddVolume("Вода", 5m);
        var w = OpenMerge(mix: false, bolts, water);
        Field(w, MergeOperationViewModel.FName).Value = "Смесь";

        // «Собрать» предлагает одну штуку; объём не предлагается — измеритель не у всех исходных.
        Assert.Equal("1", Field(w, "Количество").Value);
        Assert.Equal(string.Empty, Field(w, "Объём").Value);

        // Заполнены и количество, и объём — стереть лишнее (перечисляются заполненные поля).
        Field(w, "Объём").Value = "6";
        Assert.Equal(0, Field(w, "Фт").IconValue);
        Assert.False(Commit(w.TryCommit));
        Assert.False(Commit(w.TryCommit));
        Assert.Contains("Заполните одно числовое поле: либо «Количество» (штучный объект), либо «Объём» (объёмный).",
            _dialog.Messages);

        // Итог по объёму не больше объёма исходных объёмных — запрет; вода стоит второй строкой.
        _dialog.Messages.Clear();
        Field(w, "Количество").Value = string.Empty;
        Assert.Equal(Measures.Volume.Code, Field(w, "Фт").IconValue);
        Field(w, "Объём").Value = "5";
        Assert.False(Commit(w.TryCommit));
        Assert.False(Commit(w.TryCommit));
        Assert.Contains("Объём на выходе должен превышать объём исходных объёмных объектов: величина 5, строка 2.",
            _dialog.Messages);
        Assert.Contains(bolts, _db.LiveObjectIds());

        // Больше — записывается; «К↔М» штуки не пишется (итог не масса), «К↔О» — пишется (этап 4, тест 119).
        _dialog.Messages.Clear();
        Field(w, "Объём").Value = Num("6,5");
        Assert.True(Commit(w.TryCommit));
        AssertSingle(Current("Смесь"), Measures.Volume, 6.5m);
        Assert.DoesNotContain(bolts, _db.LiveObjectIds());
        Assert.Null(_db.Repo.FactorsOfObject(bolts)?[Factors.QtyMass]);
    }

    // ================= в) расплавить в протяжённый =================

    [Fact]
    public void в_Расплавить_составной_в_протяжённый()
    {
        var node = Assemble("Узел", AddPieces("Винт", 1), AddPieces("Шайба", 1));
        var w = new RemeltOperationViewModel(_db.Repo, NewState(), _dialog, new Shell(), node, meltUnits: false);
        Assert.True(w.Load());
        var after = w.AfterRows[0];
        Assert.Equal("Узел расплавленный", after.NameField.Value);
        Assert.False(after.LengthField.IsReadOnly);
        Assert.True(after.SumField.IsReadOnly);
        Assert.Equal(string.Empty, after.LengthField.Value);
        Assert.Equal(string.Empty, w.BeforeRows[0].LengthField.Value);

        // Ни одного числа — все пять полей перечислены в подсказке.
        Assert.False(Commit(w.TryCommit));
        Assert.False(Commit(w.TryCommit));
        Assert.Contains(
            "Впишите число результата: «Количество» (штучный объект), «Масса» (весовой), «Объём» (объёмный), "
            + "«Длина» (протяжённый) либо «Площадь» (плоский).", _dialog.Messages);

        _dialog.Messages.Clear();
        after.LengthField.Value = Num("2,5");
        Assert.Equal(Measures.Length.Code, after.ObjectType);
        Assert.True(Commit(w.TryCommit));
        AssertSingle(Current("Узел расплавленный"), Measures.Length, 2.5m);
        Assert.DoesNotContain(node, _db.LiveObjectIds());
    }

    // ================= г) сплавить единицы в плоский =================

    [Fact]
    public void г_Сплавить_единицы_в_плоский()
    {
        var screws = AddPieces("Саморез", 4);
        var w = new RemeltOperationViewModel(_db.Repo, NewState(), _dialog, new Shell(), screws, meltUnits: true);
        Assert.True(w.Load());
        var after = w.AfterRows[0];
        Assert.Equal("4", w.BeforeRows[0].QtyField.Value);

        // Площадь мельче хранимой доли (округляется в ноль) — отказ с названием поля.
        after.AreaField.Value = Num("0,00001");
        Assert.False(Commit(w.TryCommit));
        Assert.False(Commit(w.TryCommit));
        Assert.Contains("Число должно быть положительным.", _dialog.Messages);

        _dialog.Messages.Clear();
        after.AreaField.Value = Num("1,5");
        Assert.True(Commit(w.TryCommit));
        AssertSingle(Current("Саморез расплавленный"), Measures.Area, 1.5m);
        Assert.DoesNotContain(screws, _db.LiveObjectIds());
    }

    /// <summary>
    /// ТЕСТ 166 (решение пользователя, 06.10.2026): второе окно «Собрать» открывается на «Станет», только если у всех
    /// исходных К = 1; иначе (штук больше одной, весовой без количества) – на «Было».
    /// </summary>
    [Fact]
    public void Тест166_Собрать_ярлык_при_открытии()
    {
        var a = AddPieces("Рама", 1);
        var b = AddPieces("Руль", 1);
        Assert.Equal(1, OpenMerge(false, a, b).ActiveTab);

        var c = AddPieces("Колесо", 2);
        Assert.Equal(0, OpenMerge(false, a, c).ActiveTab);

        var d = Add("Краска", Amounts.Single(Measures.Mass, 2m));
        Assert.Equal(0, OpenMerge(false, a, d).ActiveTab);
    }
}
