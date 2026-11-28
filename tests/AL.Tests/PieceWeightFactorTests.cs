using System.Globalization;
using AL.Data;
using AL.Services;
using AL.ViewModels;
using Xunit;
using Xunit.Abstractions;

namespace AL.Tests;

/// <summary>Тест пользователя № 1 (13.09.2026): коэффициент перевода при «Собрать».</summary>
[Collection("Настройки программы")]
public sealed class PieceWeightFactorAssembleTests : PieceWeightFactorTests
{
    public PieceWeightFactorAssembleTests(ITestOutputHelper output) : base(output, mix: false) { }

    // Без коэффициентов «Собрать» предлагает одну штуку и пустую массу.
    protected override string MassWithoutFactors => string.Empty;
}

/// <summary>Тест пользователя № 2 (13.09.2026): то же, что № 1, но для «Сплавить».</summary>
[Collection("Настройки программы")]
public sealed class PieceWeightFactorMeltTests : PieceWeightFactorTests
{
    public PieceWeightFactorMeltTests(ITestOutputHelper output) : base(output, mix: true) { }

    // Без коэффициентов «Сплавить» из штучных и весовых предлагает массу весовых.
    protected override string MassWithoutFactors => "10";
}

/// <summary>
/// КОЭФФИЦИЕНТ ПЕРЕВОДА ПРИ СБОРКЕ (СПЛАВЛЕНИИ) ШТУЧНЫХ С ВЕСОВЫМ, РЕЗУЛЬТАТ ВЕСОВОЙ.
/// 22.10.2026 (решение пользователя): ПАРЫ – ТОЛЬКО У ОДНОИМЁННЫХ ИСХОДНЫХ – болт и песок разноимённы, поэтому пункты «а» и «в»
/// ниже переведены: пары итог не предлагают, не пишутся и не переписываются; «б» и плановые – как были.
/// (13.10.2026: коэффициенты с количеством – у пар «исходное → итог»: «К↔М» болта – пара «Болт → Смесь», «К↔М» песка – пара
/// «Песок → Смесь» (штук смеси на килограмм песка), количество предлагается, когда пары всех исходных дают одно число.)
/// а) окно берёт пары «Болт → Смесь» и «Песок → Смесь» и предлагает по ним массу и количество
///    результата; заполнены оба — запись просит стереть лишнее;
/// б) масса результата обязана превышать массу весовых — иначе запрет (и в окне, и в базе);
/// в) масса не изменена против предложенной — коэффициент тот же, ничего не пишется;
///    изменена (или предложить было нечего) — вес штуки = (масса − масса весовых) / штуки,
///    новый пишется без вопроса, если включено «Высчитывать коэффициенты перевода автоматически»
///    (решение пользователя, 19.09.2026), известный переписывается по вопросу; выключено — масса
///    только по коэффициенту (решения пользователя, 12.10.2026; тест 244).
/// Решения пользователя: у штучных разных названий коэффициент не определяется; у плановой
/// операции — тоже (масса — прогноз).
/// </summary>
public abstract class PieceWeightFactorTests : IDisposable
{
    private readonly TestBase _db;
    // Окна здесь заполняют «Работу выполнена» не всегда: «Принудительный расчёт трудовой стоимости» (по умолчанию
    // включён) выключается на время теста, иначе исход зависел от настроек, оставленных другими классами.
    private readonly bool _force = UserSettings.Current.ForceCostCalculation;
    private readonly ITestOutputHelper _out;
    private readonly bool _mix;
    private readonly DateTime _t0 = new(2026, 1, 1, 10, 0, 0);
    private int _step;

    protected PieceWeightFactorTests(ITestOutputHelper output, bool mix)
    {
        _db = new TestBase();
        UserSettings.Current.ForceCostCalculation = false;
        _out = output;
        _mix = mix;
    }

    public void Dispose()
    {
        UserSettings.Current.ForceCostCalculation = _force;
        _db.Dispose();
    }

    protected abstract string MassWithoutFactors { get; }

    private static readonly IReadOnlyList<PhaseValueData> NoValues = Array.Empty<PhaseValueData>();

    private DateTime Moment() => _t0.AddMinutes(++_step);

    // ---------------- заглушки окружения окна ----------------

    private sealed class Dialog : IDialogService
    {
        public bool Answer { get; set; } = true;

        public List<string> Messages { get; } = new();

        public List<string> Questions { get; } = new();

        public void ShowMessage(string message, string title = "AL") => Messages.Add(message);

        public void ShowError(string message, string title = "Ошибка") => Messages.Add(message);

        public bool Confirm(string message, string title = "Подтверждение")
        {
            Questions.Add(message);
            return Answer;
        }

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

    // ---------------- данные ----------------

    private int CatalogRef(string name)
        => _db.Repo.FindId("Справочник объектов", "Название", name) is { } id
            ? Convert.ToInt32(id)
            : _db.Repo.InsertReturningId("Справочник объектов",
                new Dictionary<string, object?> { ["Название"] = name });

    private int Add(string name, int? qty = null, double? mass = null, DateTime? operation = null)
    {
        var moment = Moment();
        _db.Repo.AddObjectsWithMerge(_db.Me, null, moment,
            new[] { new ObjectAddData(CatalogRef(name), operation ?? moment, qty, mass, null) }, NoValues, NoValues);
        return _db.Repo.FindCurrentObjectByCatalog(_db.Me, CatalogRef(name), allowNegative: true)
               ?? throw new InvalidOperationException($"объекта «{name}» нет среди текущих");
    }

    /// <summary>
    /// 5 болтов и 10 кг песка; с коэффициентами – пары итога «Смесь» (13.10.2026: коэффициенты с количеством – у пар):
    /// «Болт → Смесь» К↔М 0,4 (кг смеси на болт) и К↔К 5 (штук смеси на болт), «Песок → Смесь» К↔М 2,5 (штук смеси на кг).
    /// Прежде – «К↔М» названий: болт 0,4, песок 2 (количество складывалось: 5 + 10 × 2 = 25).
    /// </summary>
    private (int Bolts, int Sand) BoltsAndSand(bool withFactors)
    {
        var bolts = Add("Болт", qty: 5);
        var sand = Add("Песок", mass: 10d);
        if (withFactors)
        {
            CatalogRef("Смесь");   // итог заведён заранее, формат не известен – подходит любой вид пары
            Assert.Null(_db.Repo.SavePairFactor(null, Factors.QtyMass, "Болт", "Смесь", 0.4d));
            Assert.Null(_db.Repo.SavePairFactor(null, Factors.QtyQty, "Болт", "Смесь", 5d));
            Assert.Null(_db.Repo.SavePairFactor(null, Factors.QtyMass, "Песок", "Смесь", 2.5d));
        }

        return (bolts, sand);
    }

    /// <summary>Пара «название → Смесь» К↔М (у болта – масса смеси на штуку).</summary>
    private double? ToMass(string name) => _db.Repo.PairFactor(name, "Смесь", Factors.QtyMass);

    // ---------------- окно ----------------

    private MergeOperationViewModel Open(params int[] ids)
    {
        var window = new MergeOperationViewModel(_db.Repo, new State { CurrentSubjectId = _db.Me },
            _dialog, new Shell(), ids, _mix);
        Assert.True(window.Load());
        Field(window, "Название").Value = "Смесь";
        return window;
    }

    private static FieldEntry Field(MergeOperationViewModel w, string name)
        => w.Fields.Concat(w.OperationFields).First(f => f.Name == name);

    private static string Qty(MergeOperationViewModel w) => Field(w, "Количество").Value;

    private static string Mass(MergeOperationViewModel w) => Field(w, "Масса").Value;

    /// <summary>Оставить результат весовым с заданной массой (количество стёрто).</summary>
    private static void SetWeight(MergeOperationViewModel w, string mass)
    {
        Field(w, "Количество").Value = string.Empty;
        Field(w, "Масса").Value = mass;
    }

    private bool Commit(MergeOperationViewModel w)
    {
        var ok = w.TryCommit();
        foreach (var m in _dialog.Messages) _out.WriteLine("сообщение: " + m);
        foreach (var q in _dialog.Questions) _out.WriteLine("вопрос: " + q);
        return ok;
    }

    /// <summary>Запрет по массе: песок (10) стоит второй строкой «Было», после болтов.</summary>
    private const string MassMessage =
        "Масса на выходе должна превышать массу исходных весовых объектов: величина 10, строка 2.";


    // ================= а) умолчания: пары разноимённых не действуют =================

    [Fact]
    public void а_Пары_разноимённых_итог_не_предлагают()
    {
        // ПРЕЖДЕ (13.10.2026) по парам «Болт → Смесь», «Песок → Смесь» предлагались масса 12 и количество 25; с 22.10.2026 пары –
        // только у одноимённых исходных (решение пользователя: болт и песок не доли смеси) – умолчания прежние.
        var (bolts, sand) = BoltsAndSand(withFactors: true);
        var w = Open(bolts, sand);

        Assert.Equal("1", Qty(w));
        Assert.Equal(MassWithoutFactors, Mass(w));
    }

    [Fact]
    public void а_Без_коэффициентов_прежние_умолчания()
    {
        var (bolts, sand) = BoltsAndSand(withFactors: false);
        var w = Open(bolts, sand);

        Assert.Equal("1", Qty(w));
        Assert.Equal(MassWithoutFactors, Mass(w));
    }

    [Fact]
    public void а_Заполнены_оба_поля_запись_просит_стереть_лишнее()
    {
        var (bolts, sand) = BoltsAndSand(withFactors: false);
        var w = Open(bolts, sand);
        Field(w, "Количество").Value = "1";
        Field(w, "Масса").Value = "12";

        Assert.False(Commit(w));
        Assert.Empty(_dialog.Messages);
        Assert.False(Commit(w));
        Assert.Contains("Заполните одно числовое поле: либо «Количество» (штучный объект), либо «Масса» (весовой).",
            _dialog.Messages);
        Assert.Contains(bolts, _db.LiveObjectIds());
    }

    // ================= б) запрет по массе =================

    [Theory]
    [InlineData("10")]
    [InlineData("9,5")]
    public void б_Масса_не_больше_весовых_запрещена_в_окне(string mass)
    {
        var (bolts, sand) = BoltsAndSand(withFactors: false);
        var w = Open(bolts, sand);
        SetWeight(w, mass.Replace(",", CultureInfo.CurrentCulture.NumberFormat.NumberDecimalSeparator));

        Assert.False(Commit(w));
        Assert.Empty(_dialog.Messages);
        Assert.False(Commit(w));
        // Формат — решение пользователя: величина массы весовых и строка «Было», где весовой стоит.
        Assert.Contains(MassMessage, _dialog.Messages);
        Assert.Empty(_dialog.Questions);
        Assert.Contains(bolts, _db.LiveObjectIds());
        Assert.Contains(sand, _db.LiveObjectIds());
    }

    [Theory]
    [InlineData(10d)]
    [InlineData(9.5d)]
    public void б_Масса_не_больше_весовых_запрещена_в_базе(double mass)
    {
        var (bolts, sand) = BoltsAndSand(withFactors: false);
        var moment = Moment();

        var error = Record.Exception(() => _db.Repo.MergeObjectParts(
            new[]
            {
                new MergePartInput(bolts, WholeObject: true, null, null, null),
                new MergePartInput(sand, WholeObject: true, null, null, null)
            },
            moment, moment, "Смесь", new Dictionary<string, object?>(), null,
            NoValues, NoValues, NoValues, mix: _mix, newSum: null, newQty: 0, newMass: mass));

        Assert.IsType<InvalidOperationException>(error);
        Assert.EndsWith(MassMessage, error!.Message);
        Assert.Contains(bolts, _db.LiveObjectIds());
    }

    // ================= в) запись коэффициента: пары разноимённых не пишутся =================

    [Fact]
    public void в_Пара_разноимённых_не_переписывается()
    {
        // ПРЕЖДЕ масса 13 против предложенных 12 переписывала «Болт → Смесь» по вопросу (12.10.2026); с 22.10.2026 пары – только у
        // одноимённых исходных: заданная пара здесь не действует – ни вопроса, ни правки, ни новой пары песка.
        var (bolts, sand) = BoltsAndSand(withFactors: true);
        var w = Open(bolts, sand);
        SetWeight(w, "13");

        Assert.True(Commit(w));
        Assert.Empty(_dialog.Questions);
        Assert.Equal(0.4d, ToMass("Болт")!.Value, 6);
        Assert.Equal(2.5d, ToMass("Песок")!.Value, 6);
    }

    [Fact]
    public void в_Параметр_выключен_пара_разноимённых_не_запирает()
    {
        // ПРЕЖДЕ (12.10.2026) при выключенном параметре итог обязан был равняться массе по паре; пары разноимённых не действуют.
        var saved = UserSettings.Current.AutoFactors;
        UserSettings.Current.AutoFactors = false;
        try
        {
            var (bolts, sand) = BoltsAndSand(withFactors: true);
            var w = Open(bolts, sand);
            SetWeight(w, "13");

            Assert.True(Commit(w));
            Assert.Empty(_dialog.Questions);
            Assert.Equal(0.4d, ToMass("Болт")!.Value, 6);
        }
        finally
        {
            UserSettings.Current.AutoFactors = saved;
        }
    }

    [Fact]
    public void в_Коэффициента_не_было_пара_не_пишется()
    {
        // ПРЕЖДЕ вес болта (12 − 10) / 5 = 0,4 писался без вопроса; с 22.10.2026 – только у одноимённых исходных.
        var (bolts, sand) = BoltsAndSand(withFactors: false);
        var w = Open(bolts, sand);
        SetWeight(w, "12");

        Assert.True(Commit(w));
        Assert.Empty(_dialog.Questions);
        Assert.Null(ToMass("Болт"));
        Assert.Null(ToMass("Песок"));
    }

    [Fact]
    public void в_Штучные_разных_названий_масса_не_спрашивается()
    {
        // ПРЕЖДЕ (12.10.2026, тест 246) окно спрашивало массу взятого у каждого штучного названия и писало пары из ответа; пары
        // разноимённых не пишутся (22.10.2026) – спрашивать нечего.
        var bolts = Add("Болт", qty: 5);
        var nuts = Add("Гайка", qty: 3);
        var sand = Add("Песок", mass: 10d);
        var w = Open(bolts, nuts, sand);
        SetWeight(w, "12");
        w.AskSourceAmounts = (_, _, _) => throw new InvalidOperationException("вопроса быть не должно");

        Assert.True(Commit(w));
        Assert.Empty(_dialog.Questions);
        Assert.Null(ToMass("Болт"));
        Assert.Null(ToMass("Гайка"));
    }

    [Fact]
    public void в_Плановая_операция_вопроса_нет()
    {
        // ПЛАНОВАЯ ОПЕРАЦИЯ — НАД ПЛАНОВЫМИ ОБЪЕКТАМИ: над фактическими она запрещена (решение
        // пользователя, 15.09.2026). Исходные — со сроком через неделю, операция — в тот же срок.
        var term = DateTime.Today.AddDays(7).AddHours(12);
        var bolts = Add("Болт", qty: 5, operation: term);
        var sand = Add("Песок", mass: 10d, operation: term);
        var w = Open(bolts, sand);
        Field(w, MergeOperationViewModel.FOpTime).Value =
            term.ToString(MergeOperationViewModel.DateFormat, CultureInfo.CurrentCulture);
        SetWeight(w, "12");

        Assert.True(Commit(w));
        Assert.Empty(_dialog.Questions);
        Assert.Null(ToMass("Болт"));
    }

    [Fact]
    public void в_База_сама_коэффициент_не_пишет()
    {
        var (bolts, sand) = BoltsAndSand(withFactors: false);
        var moment = Moment();

        _db.Repo.MergeObjectParts(
            new[]
            {
                new MergePartInput(bolts, WholeObject: true, null, null, null),
                new MergePartInput(sand, WholeObject: true, null, null, null)
            },
            moment, moment, "Смесь", new Dictionary<string, object?>(), null,
            NoValues, NoValues, NoValues, mix: _mix, newSum: null, newQty: 0, newMass: 12d);

        Assert.Null(ToMass("Болт"));
    }
}
