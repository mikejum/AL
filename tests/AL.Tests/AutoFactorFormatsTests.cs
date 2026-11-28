using System.Data.OleDb;
using System.Globalization;
using AL.Data;
using AL.Services;
using AL.ViewModels;
using Xunit;
using Xunit.Abstractions;

namespace AL.Tests;

/// <summary>
/// ТЕСТ 213 (задание пользователя, 10.10.2026): АВТОМАТИЧЕСКАЯ ЗАПИСЬ КОЭФФИЦИЕНТОВ ПО ВСЕМ ФОРМАТАМ («Высчитывать
/// коэффициенты перевода автоматически» в «Параметрах системы»). Правило – CLAUDE.md, этап 4 «новых измерителей»: значение – от
/// собственного измерителя названия (единиц другого измерителя пары на единицу своего); О, Д, П между собой не переводятся,
/// у денежного, абстрактного и субъектного коэффициентов нет; плановые операции не пишут.
/// (13.10.2026: коэффициенты с количеством – у пар «исходное → итог»: сочетания с «К» пишут не «К↔X» названия, а пару
/// «исходное → итог» вида К↔X; М↔О, М↔Д, М↔П – по-прежнему у названий.)
/// а) «Сплавить»: исходный формата Y с исходным формата X в итог X – у названия Y (с «К» – у пары «Y → смесь») записан «Y↔X» =
///    (итог − X остальных) ÷ взятая величина Y; все десять сочетаний с сохраняющим итогом (К→М, К→О, К→Д, К→П, М→О, М→Д,
///    М→П, О→М, Д→М, П→М); строка журнала («Архив цен» либо «Архив коэффициентов пар») – со ссылкой на блок операции; у
///    названия X коэффициента нет;
/// б) «Сплавить» О/Д/П в несовместимый итог – отказ, коэффициента нет (шесть сочетаний);
/// в) итог штучный («Собрать») – пара каждому исходному: количество итога ÷ взятая величина (прежде не вычислялся);
/// г) денежный исходный – коэффициент не вычисляется (операция проходит);
/// д) плановые исходные – коэффициент не пишется;
/// е) «Изменить» со сменой формата и названия – по всем семи переводам в обе стороны: через количество – пара «прежнее →
///    новое» = новая величина ÷ прежняя; М↔О, М↔Д, М↔П – оба названия: прежнему – новая ÷ прежняя, новому – прежняя ÷ новая;
/// ж) «Изменить» без пары (О↔Д, О↔П, Д↔П, денежный) – отказ, коэффициентов нет; «Изменить» в том же формате – не пишет;
/// з) «Расплавить» составной штучный и сплавление единиц – пара «исходное → итог» «К↔X» для каждого сохраняющего X;
/// и) абстрактный и субъектный исходный в «Сплавить» – отказ базы, отложенный коэффициент не записан (транзакция одна).
/// </summary>
[Collection("Настройки программы")]
public sealed class AutoFactorFormatsTests : IDisposable
{
    private readonly TestBase _db;
    private readonly MeasuresShown _shown = new();   // О, Д, П – показ включён
    private readonly ITestOutputHelper _out;
    private readonly DateTime _t0 = new(2026, 1, 1, 10, 0, 0);
    private readonly bool _savedAuto;
    private int _step;

    public AutoFactorFormatsTests(ITestOutputHelper output)
    {
        _db = new TestBase();
        _out = output;
        _savedAuto = UserSettings.Current.AutoFactors;
        UserSettings.Current.AutoFactors = true;   // параметр живёт в settings.json пользователя – ставим сами
    }

    public void Dispose()
    {
        UserSettings.Current.AutoFactors = _savedAuto;
        _shown.Dispose();
        _db.Dispose();
    }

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

    /// <summary>Измеритель по сокращению: К, М, Н, О, Д, П.</summary>
    private static Measure M(string s) => s switch
    {
        "К" => Measures.Qty,
        "М" => Measures.Mass,
        "Н" => Measures.Sum,
        "О" => Measures.Volume,
        "Д" => Measures.Length,
        "П" => Measures.Area,
        _ => throw new ArgumentOutOfRangeException(nameof(s), s, null)
    };

    /// <summary>Название по формату – у каждого сочетания свои названия.</summary>
    private static string NameOf(Measure m) => "Т213 " + m.Short;

    private int CatalogRef(string name)
        => _db.Repo.FindId("Справочник объектов", "Название", name) is { } id
            ? Convert.ToInt32(id)
            : _db.Repo.InsertReturningId("Справочник объектов",
                new Dictionary<string, object?> { ["Название"] = name });

    private int Add(string name, Measure measure, decimal value, ObjectTraitValues traits = default, bool planned = false)
    {
        var moment = Moment();
        var when = planned ? DateTime.Today.AddDays(9).AddHours(12) : moment;
        if (measure.IsMoney)
        {
            _db.Repo.SetObjectCurrency(name, "Рубли");   // денежное название – с валютой
        }

        _db.Repo.AddObjectsWithMerge(_db.Me, null, moment,
            new[] { new ObjectAddData(CatalogRef(name), when, null, null, null, Traits: traits, Values: Amounts.Single(measure, value)) },
            NoValues, NoValues);
        return _db.Repo.GetObjectsInfo(_db.LiveObjectIds())
            .Where(i => i.Name.Trim() == name).Select(i => i.Id).Max();
    }

    private int Assemble(string name, params int[] ids)
    {
        CatalogRef(name);
        var moment = Moment();
        _db.Repo.MergeObjectParts(ids.Select(i => new MergePartInput(i, true, null, null, null)).ToList(),
            moment, moment, name, new Dictionary<string, object?>(), null, NoValues, NoValues, NoValues,
            mix: false, newSum: null, newQty: 1, newMass: null);
        return _db.Repo.GetObjectsInfo(_db.LiveObjectIds()).Single(i => i.Name.Trim() == name).Id;
    }

    private double? FactorOf(string name, Factor factor) => _db.Repo.FactorsOfName(name)?[factor];

    /// <summary>У названия не записано ни одного коэффициента.</summary>
    private void NoFactors(string name)
    {
        foreach (var f in Factors.All)
        {
            Assert.True(FactorOf(name, f) is null, $"у «{name}» записан «{f.Column}» = {FactorOf(name, f)}");
        }
    }

    /// <summary>Коэффициент пары «исходное → итог» (13.10.2026: коэффициенты с количеством – у пар).</summary>
    private double? PairOf(string source, string result, Factor kind) => _db.Repo.PairFactor(source, result, kind);

    /// <summary>Записанный перевод «исходное → итог» вида <paramref name="kind"/>: у пары – пара, иначе – коэффициент названия исходного.</summary>
    private double? Written(string source, string result, Factor kind)
        => kind.IsPair ? PairOf(source, result, kind) : FactorOf(source, kind);

    /// <summary>Блок последней строки журнала перевода: «Архив коэффициентов пар» у пары, «Архив цен» у названия.</summary>
    private int? WrittenBlock(string source, string result, Factor kind)
    {
        if (!kind.IsPair)
        {
            return ArchiveBlock(source, kind);
        }

        using var conn = Open();
        using var cmd = new OleDbCommand(
            $"SELECT TOP 1 [{PairFactors.Block}] FROM [{PairFactors.Archive}] WHERE [{PairFactors.Kind}] = ? "
            + $"AND [{PairFactors.Source}] = ? AND [{PairFactors.Result}] = ? AND [{PairFactors.Value}] IS NOT NULL ORDER BY [ID] DESC", conn);
        cmd.Parameters.Add("?", OleDbType.VarWChar).Value = kind.Column;
        cmd.Parameters.Add("?", OleDbType.Integer).Value = CatalogRef(source);
        cmd.Parameters.Add("?", OleDbType.Integer).Value = CatalogRef(result);
        return cmd.ExecuteScalar() is { } v and not DBNull ? Convert.ToInt32(v) : null;
    }

    private OleDbConnection Open()
    {
        var conn = new OleDbConnection(_db.ConnectionString);
        conn.Open();
        return conn;
    }

    /// <summary>Блок последней строки «Архива цен» названия с заполненным коэффициентом.</summary>
    private int? ArchiveBlock(string name, Factor factor)
    {
        using var conn = Open();
        using var cmd = new OleDbCommand(
            $"SELECT TOP 1 [Блок] FROM [{PriceCatalog.Archive}] WHERE [{PriceCatalog.Owner}] = ? AND [{factor.Column}] IS NOT NULL ORDER BY [ID] DESC", conn);
        cmd.Parameters.Add("?", OleDbType.VarWChar).Value = name;
        return cmd.ExecuteScalar() is { } v and not DBNull ? Convert.ToInt32(v) : null;
    }

    private int NewestBlock()
    {
        using var conn = Open();
        using var cmd = new OleDbCommand("SELECT MAX([ID]) FROM [Операционные блоки]", conn);
        return Convert.ToInt32(cmd.ExecuteScalar());
    }

    private static string Num(double v) => v.ToString(CultureInfo.CurrentCulture);

    private void Log()
    {
        foreach (var m in _dialog.Messages)
        {
            _out.WriteLine("сообщение: " + m);
        }
    }

    // ---------------- окна ----------------

    private static FieldEntry Field(MergeOperationViewModel w, string name)
        => w.Fields.Concat(w.OperationFields).First(f => f.Name == name);

    private MergeOperationViewModel OpenMerge(bool mix, params int[] ids)
    {
        var w = new MergeOperationViewModel(_db.Repo, NewState(), _dialog, new Shell(), ids, mix);
        Assert.True(w.Load(), string.Join(" | ", _dialog.Messages));
        Field(w, MergeOperationViewModel.FName).Value = "Т213 смесь";
        return w;
    }

    /// <summary>Итогу – ровно одно число, в этом измерителе.</summary>
    private static void SetResult(MergeOperationViewModel w, Measure measure, double value)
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

    /// <summary>«Станет» – новое название и одно число в измерителе <paramref name="to"/>.</summary>
    private static void SetModified(ModifyOperationViewModel w, string name, Measure to, double value)
    {
        var after = w.AfterRows[0];
        after.NameField.Value = name;
        foreach (var m in Measures.All.Where(m => m != to))
        {
            after.FieldOf(m).Value = string.Empty;
        }

        after.FieldOf(to).Value = Num(value);
    }

    // ================= а) «Сплавить» Y + X → X: «Y↔X» у названия Y =================

    [Theory]
    [InlineData("К", "М", 4, 10, 13)]
    [InlineData("К", "О", 5, 5, 6.5)]
    [InlineData("К", "Д", 8, 3, 7)]
    [InlineData("К", "П", 2, 6, 9)]
    [InlineData("М", "О", 10, 4, 9)]
    [InlineData("М", "Д", 2, 5, 6)]
    [InlineData("М", "П", 3, 1, 2.5)]
    [InlineData("О", "М", 5, 10, 14)]
    [InlineData("Д", "М", 4, 2, 3)]
    [InlineData("П", "М", 2, 7, 8.5)]
    public void а_Сплавить_пишет_коэффициент_исходного_другого_формата(string ys, string xs, double y, double x, double result)
    {
        var (my, mx) = (M(ys), M(xs));
        var idY = Add(NameOf(my), my, (decimal)y);
        var idX = Add(NameOf(mx), mx, (decimal)x);
        var w = OpenMerge(mix: true, idY, idX);
        SetResult(w, mx, result);

        Assert.True(w.TryCommit(), string.Join(" | ", _dialog.Messages));
        Log();

        var factor = Factors.Kind(my, mx)!;   // с «К» – пара «исходное → смесь» (13.10.2026)
        if (factor.IsPair)
        {
            // Пара – только у одноимённых исходных (решение пользователя, 22.10.2026): здесь исходные разноимённы – пары нет.
            Assert.Null(Written(NameOf(my), "Т213 смесь", factor));
            NoFactors(NameOf(my));
        }
        else
        {
            Assert.Equal((result - x) / y, Written(NameOf(my), "Т213 смесь", factor)!.Value, 6);
            Assert.Equal(NewestBlock(), WrittenBlock(NameOf(my), "Т213 смесь", factor));
        }

        NoFactors(NameOf(mx));
        NoFactors("Т213 смесь");
    }

    // ================= б) О/Д/П в несовместимый итог – отказ =================

    [Theory]
    [InlineData("О", "Д")]
    [InlineData("О", "П")]
    [InlineData("Д", "О")]
    [InlineData("Д", "П")]
    [InlineData("П", "О")]
    [InlineData("П", "Д")]
    public void б_Сплавить_без_пары_отказ_коэффициента_нет(string ys, string xs)
    {
        var (my, mx) = (M(ys), M(xs));
        var idY = Add(NameOf(my), my, 3m);
        var idX = Add(NameOf(mx), mx, 4m);
        var w = OpenMerge(mix: true, idY, idX);
        SetResult(w, mx, 6);

        Assert.False(w.TryCommit());
        Log();
        Assert.Empty(_dialog.Messages);
        Assert.False(w.TryCommit());
        Assert.Contains(_dialog.Messages, m => m.Contains("не переводится", StringComparison.Ordinal));
        Assert.Contains(idY, _db.LiveObjectIds());
        NoFactors(NameOf(my));
        NoFactors(NameOf(mx));
    }

    // ================= в) штучный итог – не вычисляется =================

    [Fact]
    public void в_Собрать_в_штучный_итог_разноимённых_пар_не_пишет()
    {
        // 13.10.2026: коэффициенты с количеством – у пар; штучный итог пишет пару каждому исходному (прежде не вычислялся). Пары – только
        // у одноимённых исходных (решение пользователя, 22.10.2026): болты разноимённы с песком – пар нет.
        var bolts = Add(NameOf(Measures.Qty), Measures.Qty, 3m);
        var sand = Add(NameOf(Measures.Mass), Measures.Mass, 2m);
        var w = OpenMerge(mix: false, bolts, sand);
        SetResult(w, Measures.Qty, 1);

        Assert.True(w.TryCommit(), string.Join(" | ", _dialog.Messages));
        Assert.Null(PairOf(NameOf(Measures.Qty), "Т213 смесь", Factors.QtyQty));
        Assert.Null(PairOf(NameOf(Measures.Mass), "Т213 смесь", Factors.QtyMass));
        NoFactors(NameOf(Measures.Qty));
        NoFactors(NameOf(Measures.Mass));
        NoFactors("Т213 смесь");
    }

    // ================= г) денежный исходный – не вычисляется =================

    [Fact]
    public void г_Денежный_исходный_коэффициент_не_пишется()
    {
        var money = Add(NameOf(Measures.Sum), Measures.Sum, 100m);
        var sand = Add(NameOf(Measures.Mass), Measures.Mass, 10m);
        var w = OpenMerge(mix: true, money, sand);
        SetResult(w, Measures.Mass, 12);

        Assert.True(w.TryCommit(), string.Join(" | ", _dialog.Messages));   // денежный исходный запретом не проверяется
        Assert.DoesNotContain(money, _db.LiveObjectIds());
        NoFactors(NameOf(Measures.Sum));
        NoFactors(NameOf(Measures.Mass));
        Assert.Null(PairOf(NameOf(Measures.Sum), "Т213 смесь", Factors.QtyMass));
    }

    // ================= д) плановые – не пишут =================

    [Theory]
    [InlineData("К", "М")]
    [InlineData("О", "М")]
    [InlineData("М", "П")]
    public void д_Сплавить_плановые_коэффициент_не_пишется(string ys, string xs)
    {
        var (my, mx) = (M(ys), M(xs));
        var idY = Add(NameOf(my), my, 4m, planned: true);
        var idX = Add(NameOf(mx), mx, 10m, planned: true);
        var w = OpenMerge(mix: true, idY, idX);
        SetResult(w, mx, 13);

        Assert.True(w.TryCommit(), string.Join(" | ", _dialog.Messages));
        Assert.DoesNotContain(idY, _db.LiveObjectIds());   // операция выполнена
        NoFactors(NameOf(my));
        NoFactors(NameOf(mx));
        Assert.Null(Written(NameOf(my), "Т213 смесь", Factors.Kind(my, mx)!));
    }

    // ================= е) «Изменить» со сменой формата: оба названия =================

    [Theory]
    [InlineData("К", "М", 4, 2)]
    [InlineData("М", "К", 2, 4)]
    [InlineData("К", "О", 5, 2.5)]
    [InlineData("О", "К", 2.5, 5)]
    [InlineData("К", "Д", 3, 12)]
    [InlineData("Д", "К", 12, 3)]
    [InlineData("К", "П", 6, 1.5)]
    [InlineData("П", "К", 1.5, 6)]
    [InlineData("М", "О", 10, 8)]
    [InlineData("О", "М", 8, 10)]
    [InlineData("М", "Д", 3, 9)]
    [InlineData("Д", "М", 9, 3)]
    [InlineData("М", "П", 5, 2)]
    [InlineData("П", "М", 2, 5)]
    public void е_Изменить_формат_пишет_коэффициент_названий_либо_пары(string froms, string tos, double from, double to)
    {
        var (mf, mt) = (M(froms), M(tos));
        var id = Add(NameOf(mf), mf, (decimal)from);
        var w = OpenModify(id);
        var newName = NameOf(mf) + " в " + mt.Short;
        SetModified(w, newName, mt, to);

        Assert.True(w.TryCommit(), string.Join(" | ", _dialog.Messages));
        Log();

        var block = NewestBlock();
        if (Factors.PairBetween(mf, mt) is { } kind)
        {
            // 13.10.2026: перевод через количество – одна пара «прежнее → новое», у названий коэффициентов нет.
            Assert.Equal(to / from, PairOf(NameOf(mf), newName, kind)!.Value, 6);
            Assert.Equal(from / to, PairOf(newName, NameOf(mf), kind)!.Value, 6);   // обратное направление – 1/значение
            Assert.Equal(block, WrittenBlock(NameOf(mf), newName, kind));
            NoFactors(NameOf(mf));
            NoFactors(newName);
            return;
        }

        var factor = Factors.Between(mf, mt)!;
        Assert.Equal(to / from, FactorOf(NameOf(mf), factor)!.Value, 6);    // единиц нового на единицу прежнего
        Assert.Equal(from / to, FactorOf(newName, factor)!.Value, 6);        // и обратно
        Assert.Equal(block, ArchiveBlock(NameOf(mf), factor));
        Assert.Equal(block, ArchiveBlock(newName, factor));
        foreach (var other in Factors.All.Where(f => f != factor))
        {
            Assert.Null(FactorOf(NameOf(mf), other));
            Assert.Null(FactorOf(newName, other));
        }
    }

    // ================= ж) «Изменить» без пары – отказ; тот же формат – не пишет =================

    [Theory]
    [InlineData("О", "Д")]
    [InlineData("О", "П")]
    [InlineData("Д", "О")]
    [InlineData("Д", "П")]
    [InlineData("П", "О")]
    [InlineData("П", "Д")]
    [InlineData("Н", "М")]
    [InlineData("М", "Н")]
    public void ж_Изменить_формат_без_пары_отказ(string froms, string tos)
    {
        var (mf, mt) = (M(froms), M(tos));
        var id = Add(NameOf(mf), mf, 5m);
        var w = OpenModify(id);
        var newName = NameOf(mf) + " в " + mt.Short;
        SetModified(w, newName, mt, 3);

        Assert.False(w.TryCommit());
        Log();
        Assert.NotEmpty(_dialog.Messages);
        Assert.Contains(id, _db.LiveObjectIds());
        NoFactors(NameOf(mf));
        NoFactors(newName);
    }

    [Theory]
    [InlineData("К")]
    [InlineData("М")]
    [InlineData("О")]
    [InlineData("Д")]
    [InlineData("П")]
    public void ж_Изменить_в_том_же_формате_коэффициентов_названия_не_пишет(string s)
    {
        var m = M(s);
        var id = Add(NameOf(m), m, 4m);
        var w = OpenModify(id);
        var newName = NameOf(m) + " другое";
        SetModified(w, newName, m, 6);

        Assert.True(w.TryCommit(), string.Join(" | ", _dialog.Messages));
        NoFactors(NameOf(m));
        NoFactors(newName);
        // Переименование в том же формате (22.10.2026): у штучного – пара «К↔К» = новое ÷ взятое (6 ÷ 4), у прочих пар нет.
        if (m.IsPiece)
        {
            Assert.Equal(1.5d, PairOf(NameOf(m), newName, Factors.QtyQty)!.Value, 6);
        }
        else
        {
            Assert.Null(PairOf(NameOf(m), newName, Factors.QtyQty));
        }
    }

    // ================= з) «Расплавить» и сплавление единиц: «К↔X» =================

    [Theory]
    [InlineData("М", 2.5)]
    [InlineData("О", 1.5)]
    [InlineData("Д", 4)]
    [InlineData("П", 0.5)]
    public void з_Расплавить_составной_пишет_пару_КX(string xs, double value)
    {
        var x = M(xs);
        var node = Assemble("Т213 узел", Add("Т213 винт", Measures.Qty, 1m), Add("Т213 шайба", Measures.Qty, 1m));
        var w = new RemeltOperationViewModel(_db.Repo, NewState(), _dialog, new Shell(), node, meltUnits: false);
        Assert.True(w.Load(), string.Join(" | ", _dialog.Messages));
        foreach (var m in Measures.All.Where(m => m != x))
        {
            w.AfterRows[0].FieldOf(m).Value = string.Empty;
        }

        w.AfterRows[0].FieldOf(x).Value = Num(value);
        w.AfterRows[0].NameField.Value = "Т213 итог";   // коэффициент – только при пользовательском названии (22.10.2026)
        var result = w.AfterRows[0].NameField.Value.Trim();

        Assert.True(w.TryCommit(), string.Join(" | ", _dialog.Messages));
        var factor = Factors.PairBetween(Measures.Qty, x)!;   // 13.10.2026: пара «исходное → итог», а не «К↔X» названия
        Assert.Equal(value / 1d, PairOf("Т213 узел", result, factor)!.Value, 6);
        Assert.Equal(NewestBlock(), WrittenBlock("Т213 узел", result, factor));
        NoFactors("Т213 узел");
    }

    [Theory]
    [InlineData("М", 2)]
    [InlineData("О", 3)]
    [InlineData("Д", 6)]
    [InlineData("П", 1)]
    public void з_Сплавить_единицы_пишет_пару_КX(string xs, double value)
    {
        var x = M(xs);
        var screws = Add("Т213 саморез", Measures.Qty, 4m);
        var w = new RemeltOperationViewModel(_db.Repo, NewState(), _dialog, new Shell(), screws, meltUnits: true);
        Assert.True(w.Load(), string.Join(" | ", _dialog.Messages));
        foreach (var m in Measures.All.Where(m => m != x))
        {
            w.AfterRows[0].FieldOf(m).Value = string.Empty;
        }

        w.AfterRows[0].FieldOf(x).Value = Num(value);
        w.AfterRows[0].NameField.Value = "Т213 итог";   // коэффициент – только при пользовательском названии (22.10.2026)
        var result = w.AfterRows[0].NameField.Value.Trim();

        Assert.True(w.TryCommit(), string.Join(" | ", _dialog.Messages));
        var factor = Factors.PairBetween(Measures.Qty, x)!;   // 13.10.2026: пара «исходное → итог», а не «К↔X» названия
        Assert.Equal(value / 4d, PairOf("Т213 саморез", result, factor)!.Value, 6);
        Assert.Equal(NewestBlock(), WrittenBlock("Т213 саморез", result, factor));
        NoFactors("Т213 саморез");
    }

    // ================= и) абстрактный и субъектный – отказ базы, отложенный коэффициент не записан =================

    /// <summary>
    /// Собственный измеритель абстрактного и субъектного – количество, пара «К↔М» есть: окно ВЫЧИСЛЯЕТ коэффициент и
    /// откладывает его, а отказывает уже база в конце блока (GuardAbstractOfBlock, GuardSubjectOfBlock). Отказ откатывает
    /// всю транзакцию действия – и отложенный коэффициент тоже.
    /// </summary>
    [Theory]
    [InlineData(ObjectTraits.AbstractFormat)]
    [InlineData(ObjectTraits.SubjectFormat)]
    public void и_Абстрактный_и_субъектный_в_Сплавить_отказ_коэффициента_нет(int format)
    {
        string name;
        int id;
        if (format == ObjectTraits.AbstractFormat)
        {
            name = "Т213 лицензия";
            id = Add(name, Measures.Qty, 2m, new ObjectTraitValues(ObjectTraits.AbstractFormat, 1, 1));
        }
        else
        {
            _db.Repo.EnsureSelfSubjectObject();   // объект-субъект «Я сам»
            name = "Я сам";
            id = _db.Repo.GetObjectsInfo(_db.LiveObjectIds()).Single(i => i.Name.Trim() == name).Id;
        }

        var sand = Add(NameOf(Measures.Mass), Measures.Mass, 10m);
        var w = OpenMerge(mix: true, id, sand);
        SetResult(w, Measures.Mass, 12);

        Assert.False(w.TryCommit());
        Log();
        Assert.Empty(_dialog.Messages);
        Assert.False(w.TryCommit());
        Assert.Contains(_dialog.Messages, m => m.Contains($"«{name}»", StringComparison.Ordinal)
                                               && m.Contains(format == ObjectTraits.AbstractFormat ? "не участвует" : "не может участвовать", StringComparison.Ordinal));
        Assert.Contains(id, _db.LiveObjectIds());
        Assert.Contains(sand, _db.LiveObjectIds());
        NoFactors(name);
        NoFactors(NameOf(Measures.Mass));
        Assert.Null(PairOf(name, "Т213 смесь", Factors.QtyMass));   // отложенная пара тоже откатилась (13.10.2026)
    }
}
