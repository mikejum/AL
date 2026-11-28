using System.Data.OleDb;
using System.Globalization;
using AL.Data;
using AL.Services;
using AL.ViewModels;
using Xunit;
using Xunit.Abstractions;

namespace AL.Tests;

/// <summary>
/// ТЕСТ 119 (этап 4 «новых измерителей», вторая волна, 01.10.2026). КОЭФФИЦИЕНТЫ В ОПЕРАЦИЯХ – для
/// всех семи пар (решения пользователя: «коэффициенты высчитываются в операциях и для новых полей»;
/// «О/Д/П между собой не переводятся – в операциях это запрещено»):
/// (13.10.2026: коэффициенты с количеством – у пар «исходное → итог»: «К↔О», «К↔Д» штучного названия стали парами
/// «Болт → Смесь», «Узел → …», «Саморез → …»; М↔О – по-прежнему у названий.)
/// а) «Сплавить» штучный с объёмным в объёмный итог – записана пара «Болт → Смесь» «К↔О»
///    (и строка «Архива коэффициентов пар» со ссылкой на блок операции);
/// б) «Сплавить» весовой с объёмным в весовой итог – «М↔О» объёмного названия;
/// в) объём итога предлагается по заданной паре «К↔О»;
/// г) штучный + объёмный → протяжённый итог – отказ и в окне, и в базе;
/// д) «Изменить»: весовой → объёмный с новым названием – оба «М↔О»; объёмный → протяжённый – отказ
///    (в окне и в базе);
/// е) «Расплавить» составной штучный в объёмный – пара «исходное → итог» «К↔О»; сплавление единиц – так же;
/// ж) снята галочка «Высчитывать коэффициенты перевода автоматически» – коэффициенты не пишутся.
/// Ожидаемые значения считаются из введённых чисел.
/// </summary>
[Collection("Настройки программы")]
public sealed class FactorOperationsTests : IDisposable
{
    private readonly TestBase _db;
    private readonly MeasuresShown _shown = new();   // О, Д, П – показ включён (этап 5)
    private readonly ITestOutputHelper _out;
    private readonly DateTime _t0 = new(2026, 1, 1, 10, 0, 0);
    private int _step;

    public FactorOperationsTests(ITestOutputHelper output)
    {
        _db = new TestBase();
        _out = output;
    }

    public void Dispose()
    {
        _shown.Dispose();
        _db.Dispose();
    }

    private static readonly IReadOnlyList<PhaseValueData> NoValues = Array.Empty<PhaseValueData>();

    private DateTime Moment() => _t0.AddMinutes(++_step);

    // ---------------- заглушки окружения окна ----------------

    private sealed class Dialog : IDialogService
    {
        public List<string> Messages { get; } = new();

        public List<string> Questions { get; } = new();

        public void ShowMessage(string message, string title = "AL") => Messages.Add(message);

        public void ShowError(string message, string title = "Ошибка") => Messages.Add(message);

        public bool Confirm(string message, string title = "Подтверждение")
        {
            Questions.Add(message);
            return true;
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

    private IAppState NewState() => new State { CurrentSubjectId = _db.Me };

    // ---------------- данные ----------------

    private int CatalogRef(string name)
        => _db.Repo.FindId("Справочник объектов", "Название", name) is { } id
            ? Convert.ToInt32(id)
            : _db.Repo.InsertReturningId("Справочник объектов",
                new Dictionary<string, object?> { ["Название"] = name });

    private int Add(string name, Measure measure, decimal value)
    {
        var moment = Moment();
        _db.Repo.AddObjectsWithMerge(_db.Me, null, moment,
            new[] { new ObjectAddData(CatalogRef(name), moment, null, null, null, Values: Amounts.Single(measure, value)) },
            NoValues, NoValues);
        return Current(name);
    }

    private int Current(string name)
        => _db.Repo.FindCurrentObjectByCatalog(_db.Me, CatalogRef(name), allowNegative: true)
           ?? throw new InvalidOperationException($"объекта «{name}» нет среди текущих");

    /// <summary>Составной объект из штук – репозиторием, как в прочих тестах.</summary>
    private int Assemble(string name, params int[] ids)
    {
        CatalogRef(name);
        var moment = Moment();
        _db.Repo.MergeObjectParts(ids.Select(i => new MergePartInput(i, true, null, null, null)).ToList(),
            moment, moment, name, new Dictionary<string, object?>(), null, NoValues, NoValues, NoValues,
            mix: false, newSum: null, newQty: 1, newMass: null);
        return Current(name);
    }

    private double? FactorOf(string name, Factor factor) => _db.Repo.FactorsOfName(name)?[factor];

    /// <summary>Коэффициент пары «исходное → итог» (13.10.2026: коэффициенты с количеством – у пар).</summary>
    private double? PairOf(string source, string result, Factor kind) => _db.Repo.PairFactor(source, result, kind);

    /// <summary>Последняя строка «Архива коэффициентов пар» пары: значение и блок (строки нет – оба null).</summary>
    private (double? Value, int? Block) LastPairArchive(string source, string result, Factor kind)
    {
        using var conn = Open();
        using var cmd = new OleDbCommand(
            $"SELECT TOP 1 [{PairFactors.Value}], [{PairFactors.Block}] FROM [{PairFactors.Archive}] WHERE [{PairFactors.Kind}] = ? "
            + $"AND [{PairFactors.Source}] = ? AND [{PairFactors.Result}] = ? ORDER BY [ID] DESC", conn);
        cmd.Parameters.Add("?", OleDbType.VarWChar).Value = kind.Column;
        cmd.Parameters.Add("?", OleDbType.Integer).Value = CatalogRef(source);
        cmd.Parameters.Add("?", OleDbType.Integer).Value = CatalogRef(result);
        using var r = cmd.ExecuteReader();
        return r.Read()
            ? (r[0] is null or DBNull ? null : Convert.ToDouble(r[0]), r[1] is null or DBNull ? null : Convert.ToInt32(r[1]))
            : (null, null);
    }

    private OleDbConnection Open()
    {
        var conn = new OleDbConnection(_db.ConnectionString);
        conn.Open();
        return conn;
    }

    /// <summary>Последняя строка «Архива цен» названия: значение коэффициента и блок.</summary>
    private (double? Value, int? Block) LastArchive(string name, Factor factor)
    {
        using var conn = Open();
        using var cmd = new OleDbCommand(
            $"SELECT TOP 1 [{factor.Column}], [Блок] FROM [{PriceCatalog.Archive}] WHERE [{PriceCatalog.Owner}] = ? ORDER BY [ID] DESC", conn);
        cmd.Parameters.Add("?", OleDbType.VarWChar).Value = name;
        using var r = cmd.ExecuteReader();
        Assert.True(r.Read(), $"в «Архиве цен» нет строк названия «{name}»");
        return (r[0] is null or DBNull ? null : Convert.ToDouble(r[0]),
            r[1] is null or DBNull ? null : Convert.ToInt32(r[1]));
    }

    private int NewestBlock()
    {
        using var conn = Open();
        using var cmd = new OleDbCommand("SELECT MAX([ID]) FROM [Операционные блоки]", conn);
        return Convert.ToInt32(cmd.ExecuteScalar());
    }

    // ---------------- окна ----------------

    private static FieldEntry Field(MergeOperationViewModel w, string name)
        => w.Fields.Concat(w.OperationFields).First(f => f.Name == name);

    private MergeOperationViewModel OpenMerge(bool mix, params int[] ids)
    {
        var w = new MergeOperationViewModel(_db.Repo, NewState(), _dialog, new Shell(), ids, mix);
        Assert.True(w.Load());
        Field(w, MergeOperationViewModel.FName).Value = "Смесь";
        return w;
    }

    /// <summary>Оставить итогу ровно одно число – в этом измерителе.</summary>
    private static void SetResult(MergeOperationViewModel w, Measure measure, string value)
    {
        foreach (var m in Measures.All.Where(m => !m.IsMoney && m != measure))
        {
            Field(w, m.Field).Value = string.Empty;
        }

        Field(w, measure.Field).Value = Num(value);
    }

    private ModifyOperationViewModel OpenModify(int id)
    {
        var w = new ModifyOperationViewModel(_db.Repo, NewState(), _dialog, new Shell(), new[] { id });
        Assert.True(w.Load(), string.Join(" | ", _dialog.Messages));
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

    private const string JoinRefusal =
        "Объект «Вода» (объёмный) нельзя включить в протяжённый итог: объём в длину не переводится.";

    private const string FormatRefusal =
        "Объём в длину не переводится: объёмный объект «Вода» нельзя сделать протяжённым.";

    // ================= а) штучный + объёмный → объёмный: «К↔О» штучного =================

    [Fact]
    public void а_Сплав_штучного_с_объёмным_в_объёмный_пары_нет()
    {
        var bolts = Add("Болт", Measures.Qty, 5m);
        var water = Add("Вода", Measures.Volume, 5m);
        var w = OpenMerge(mix: true, bolts, water);
        SetResult(w, Measures.Volume, "6,5");

        Assert.True(Commit(w.TryCommit));
        Assert.Empty(_dialog.Questions);

        // Пара – только у одноимённых исходных (решение пользователя, 22.10.2026; прежде – «Болт → Смесь» = 0,3): болт не доля смеси.
        Assert.Null(PairOf("Болт", "Смесь", Factors.QtyVolume));
        Assert.Null(PairOf("Болт", "Смесь", Factors.QtyMass));
        Assert.Null(FactorOf("Вода", Factors.MassVolume));
    }

    // ================= б) весовой + объёмный → весовой: «М↔О» объёмного =================

    [Fact]
    public void б_Сплав_весового_с_объёмным_в_весовой_пишет_МО_объёмного()
    {
        var sand = Add("Песок", Measures.Mass, 10m);
        var water = Add("Вода", Measures.Volume, 5m);
        var w = OpenMerge(mix: true, sand, water);
        SetResult(w, Measures.Mass, "14");

        Assert.True(Commit(w.TryCommit));

        // (14 − 10) / 5 = 0,8 массы на единицу объёма – значение от собственного измерителя «Воды».
        Assert.Equal((14d - 10d) / 5d, FactorOf("Вода", Factors.MassVolume)!.Value, 6);
        Assert.Null(FactorOf("Песок", Factors.MassVolume));
        Assert.Equal(NewestBlock(), LastArchive("Вода", Factors.MassVolume).Block);
    }

    // ================= в) предложение объёма по «К↔О» =================

    [Fact]
    public void в_Пара_разноимённых_объём_итога_не_предлагает()
    {
        var bolts = Add("Болт", Measures.Qty, 5m);
        var water = Add("Вода", Measures.Volume, 5m);
        CatalogRef("Смесь");   // 13.10.2026: «К↔О» – у пары «Болт → Смесь», итог заведён заранее
        Assert.Null(_db.Repo.SavePairFactor(null, Factors.QtyVolume, "Болт", "Смесь", 0.3d));

        // Пары – только у одноимённых исходных (решение пользователя, 22.10.2026): заданная «Болт → Смесь» здесь не действует –
        // по ней объём не предлагается (прежде 5 + 5 × 0,3 = 6,5), и база итог по ней не проверяет.
        var w = OpenMerge(mix: true, bolts, water);
        Assert.NotEqual("6,5", Field(w, "Объём").Value);
        SetResult(w, Measures.Volume, "7");
        Assert.True(Commit(w.TryCommit));
        Assert.Equal(0.3d, PairOf("Болт", "Смесь", Factors.QtyVolume)!.Value, 6);   // не переписана
    }

    // ================= г) штучный + объёмный → протяжённый: отказ =================

    [Fact]
    public void г_Штучный_и_объёмный_в_протяжённый_итог_отказ_в_окне()
    {
        var bolts = Add("Болт", Measures.Qty, 5m);
        var water = Add("Вода", Measures.Volume, 5m);
        var w = OpenMerge(mix: true, bolts, water);
        SetResult(w, Measures.Length, "3");

        Assert.False(Commit(w.TryCommit));
        Assert.Empty(_dialog.Messages);
        Assert.False(Commit(w.TryCommit));
        Assert.Contains(JoinRefusal, _dialog.Messages);
        Assert.Contains(bolts, _db.LiveObjectIds());
        Assert.Contains(water, _db.LiveObjectIds());
        Assert.Null(PairOf("Болт", "Смесь", Factors.QtyLength));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void г_Штучный_и_объёмный_в_протяжённый_итог_отказ_в_базе(bool mix)
    {
        var bolts = Add("Болт", Measures.Qty, 5m);
        var water = Add("Вода", Measures.Volume, 5m);
        var moment = Moment();

        var error = Record.Exception(() => _db.Repo.MergeObjectParts(
            new[]
            {
                new MergePartInput(bolts, WholeObject: true, null, null, null),
                new MergePartInput(water, WholeObject: true, null, null, null)
            },
            moment, moment, "Смесь", new Dictionary<string, object?>(), null,
            NoValues, NoValues, NoValues, mix: mix,
            newValues: Amounts.Single(Measures.Length, 3m).With(Measures.Qty, 0m)));

        Assert.IsType<InvalidOperationException>(error);
        _out.WriteLine(error!.Message);
        Assert.EndsWith(JoinRefusal, error.Message);
        Assert.Contains(bolts, _db.LiveObjectIds());
        Assert.Contains(water, _db.LiveObjectIds());
    }

    // ================= д) «Изменить»: смена формата =================

    [Fact]
    public void д_Изменить_весовой_в_объёмный_оба_коэффициента_МО()
    {
        var sand = Add("Песок", Measures.Mass, 10m);
        var w = OpenModify(sand);
        var after = w.AfterRows[0];
        after.NameField.Value = "Песок объёмный";
        after.MassField.Value = string.Empty;
        after.VolumeField.Value = "8";

        Assert.True(Commit(w.TryCommit), string.Join(" | ", _dialog.Messages));

        // 10 кг стали 8 единицами объёма: весовому названию – объём единицы массы, объёмному – масса единицы объёма.
        Assert.Equal(8d / 10d, FactorOf("Песок", Factors.MassVolume)!.Value, 6);
        Assert.Equal(10d / 8d, FactorOf("Песок объёмный", Factors.MassVolume)!.Value, 6);
        Assert.Null(PairOf("Песок", "Песок объёмный", Factors.QtyMass));   // без количества – пар нет

        var block = NewestBlock();
        Assert.Equal(block, LastArchive("Песок", Factors.MassVolume).Block);
        Assert.Equal(block, LastArchive("Песок объёмный", Factors.MassVolume).Block);
    }

    [Fact]
    public void д_Изменить_объёмный_в_протяжённый_отказ_в_окне()
    {
        var water = Add("Вода", Measures.Volume, 5m);
        var w = OpenModify(water);
        var after = w.AfterRows[0];
        after.NameField.Value = "Вода длинная";
        after.VolumeField.Value = string.Empty;
        after.LengthField.Value = "2";

        Assert.False(Commit(w.TryCommit));
        Assert.Contains(FormatRefusal, _dialog.Messages);
        Assert.Contains(water, _db.LiveObjectIds());
    }

    [Fact]
    public void д_Изменить_объёмный_в_протяжённый_отказ_в_базе()
    {
        var water = Add("Вода", Measures.Volume, 5m);
        var moment = Moment();

        var error = Record.Exception(() => _db.Repo.ModifyObjects(
            new[]
            {
                new ModifyObjectInput(water, null, null, null, Name: "Вода длинная",
                    Values: Amounts.Single(Measures.Length, 2m))
            },
            moment, moment, null, NoValues, NoValues, NoValues));

        Assert.NotNull(error);
        _out.WriteLine(error!.Message);
        Assert.Contains(FormatRefusal, error.Message);
        Assert.Contains(water, _db.LiveObjectIds());
    }

    // ================= е) «Расплавить» составной штучный в объёмный =================

    [Fact]
    public void е_Расплавить_составной_в_объёмный_пишет_пару_КО()
    {
        var node = Assemble("Узел", Add("Винт", Measures.Qty, 1m), Add("Шайба", Measures.Qty, 1m));
        var w = new RemeltOperationViewModel(_db.Repo, NewState(), _dialog, new Shell(), node, meltUnits: false);
        Assert.True(w.Load());
        w.AfterRows[0].NameField.Value = "Узел расплавленный мой";   // коэффициент – только при пользовательском названии (22.10.2026)
        w.AfterRows[0].VolumeField.Value = Num("2,5");
        var result = w.AfterRows[0].NameField.Value.Trim();

        Assert.True(Commit(w.TryCommit));

        // Одна штука дала 2,5 объёма (13.10.2026: пара «Узел → итог», прежде «К↔О» названия «Узел»).
        Assert.Equal(2.5d / 1d, PairOf("Узел", result, Factors.QtyVolume)!.Value, 6);
        Assert.Equal(NewestBlock(), LastPairArchive("Узел", result, Factors.QtyVolume).Block);
    }

    [Fact]
    public void е_Сплавить_единицы_в_протяжённый_пишет_пару_КД()
    {
        var screws = Add("Саморез", Measures.Qty, 4m);
        var w = new RemeltOperationViewModel(_db.Repo, NewState(), _dialog, new Shell(), screws, meltUnits: true);
        Assert.True(w.Load());
        w.AfterRows[0].NameField.Value = "Проволока";   // коэффициент – только при пользовательском названии (22.10.2026)
        w.AfterRows[0].LengthField.Value = "2";
        var result = w.AfterRows[0].NameField.Value.Trim();

        Assert.True(Commit(w.TryCommit));
        Assert.Equal(2d / 4d, PairOf("Саморез", result, Factors.QtyLength)!.Value, 6);
    }

    // ================= ж) параметр выключен =================

    [Fact]
    public void ж_Параметр_выключен_коэффициенты_не_пишутся()
    {
        var saved = UserSettings.Current.AutoFactors;
        UserSettings.Current.AutoFactors = false;
        try
        {
            // «Сплавить».
            var bolts = Add("Болт", Measures.Qty, 5m);
            var water = Add("Вода", Measures.Volume, 5m);
            var merge = OpenMerge(mix: true, bolts, water);
            SetResult(merge, Measures.Volume, "6,5");
            Assert.True(Commit(merge.TryCommit));
            Assert.DoesNotContain(bolts, _db.LiveObjectIds());   // операция выполнена
            Assert.Null(PairOf("Болт", "Смесь", Factors.QtyVolume));

            // «Изменить».
            var sand = Add("Песок", Measures.Mass, 10m);
            var modify = OpenModify(sand);
            modify.AfterRows[0].NameField.Value = "Песок объёмный";
            modify.AfterRows[0].MassField.Value = string.Empty;
            modify.AfterRows[0].VolumeField.Value = "8";
            Assert.True(Commit(modify.TryCommit), string.Join(" | ", _dialog.Messages));
            Assert.Null(FactorOf("Песок", Factors.MassVolume));
            Assert.Null(FactorOf("Песок объёмный", Factors.MassVolume));

            // Сплавление единиц.
            var screws = Add("Саморез", Measures.Qty, 4m);
            var melt = new RemeltOperationViewModel(_db.Repo, NewState(), _dialog, new Shell(), screws, meltUnits: true);
            Assert.True(melt.Load());
            melt.AfterRows[0].LengthField.Value = "2";
            var result = melt.AfterRows[0].NameField.Value.Trim();
            Assert.True(Commit(melt.TryCommit));
            Assert.Null(PairOf("Саморез", result, Factors.QtyLength));
        }
        finally
        {
            UserSettings.Current.AutoFactors = saved;
        }
    }
}
