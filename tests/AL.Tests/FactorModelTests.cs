using System.Data;
using System.Globalization;
using AL.Data;
using AL.Services;
using AL.Services.Exchange;
using AL.ViewModels;
using Xunit;
using Xunit.Abstractions;

namespace AL.Tests;

/// <summary>
/// ТЕСТ 118 (этап 4 «новых измерителей», решения пользователя 26.09.2026). КОЭФФИЦИЕНТЫ ПЕРЕВОДА:
/// прежние «К→М» и «М→К» слиты в один «К↔М», добавлены М↔П, К↔П, М↔О, К↔О, М↔Д, К↔Д.
/// а) применимость по формату названия: пары без своего измерителя неприменимы, у денежного – все;
/// б) прямой коэффициент между измерителями (объём, длина, площадь между собой не переводятся);
/// в) запись и чтение каждого из семи (`SetNameFactor` → `FactorsOfName`, строка «Архива цен»
///    хранит цену и все коэффициенты);
/// г) `DropMeaninglessFactor` у объёмного (остаются «М↔О», «К↔О») и денежного (не остаётся ничего);
/// д) «Остатки и обороты»: масса объёмного объекта = объём × «М↔О»;
/// е) правила приёма: присланная масса переводится в наш объём (÷ «М↔О»); длина в объём – отказ;
/// ж) база, начатая раньше: прежние «К→М»/«М→К» убираются без переноса, недостающие заводятся,
///    порядок показа архива – момент, цена, семь коэффициентов.
/// 13.10.2026 (решение пользователя): коэффициенты с количеством (К↔М, К↔П, К↔О, К↔Д и новый К↔К) – у ПАР названий
/// «исходный → итоговый» (тест 251); у названия остались М↔П, М↔О, М↔Д, и проверки ниже переведены на них; отчёт
/// количество в другие измерители больше не переводит.
/// </summary>
[Collection("Настройки программы")]
public sealed class FactorModelTests : IDisposable
{
    private readonly TestBase _db;
    private readonly ITestOutputHelper _out;
    private readonly bool _rename0 = UserSettings.Current.RenameConflictingObjects;
    private readonly DateTime _t0;
    private int _step;
    private readonly int _petr;

    public FactorModelTests(ITestOutputHelper output)
    {
        _db = new TestBase();
        _out = output;
        AppClock.UseSystemTime = true;
        var n = DateTime.Now.AddHours(-2);
        _t0 = new DateTime(n.Year, n.Month, n.Day, n.Hour, n.Minute, 0);
        _petr = _db.AddSubject("Пётр");
        SynonymBook.Provider = _db.Repo.GetAllSynonyms;
        SynonymBook.Invalidate();
    }

    public void Dispose()
    {
        UserSettings.Current.RenameConflictingObjects = _rename0;
        SynonymBook.Invalidate();
        _db.Dispose();
    }

    private DateTime Moment() => _t0.AddMinutes(++_step);

    private static readonly IReadOnlyList<PhaseValueData> NoValues = Array.Empty<PhaseValueData>();

    private sealed class Dialog : IDialogService
    {
        public void ShowMessage(string message, string title = "AL") { }
        public void ShowError(string message, string title = "Ошибка") { }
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

    private int CatalogRef(string name)
        => _db.Repo.FindId("Справочник объектов", "Название", name) is { } id
            ? Convert.ToInt32(id)
            : _db.Repo.InsertReturningId("Справочник объектов", new Dictionary<string, object?> { ["Название"] = name });

    /// <summary>Название без объектов с форматом в эталоне и всеми семью коэффициентами (1, 2, … 7).</summary>
    private int NameWithAllFactors(string name, int format)
    {
        var values = new Dictionary<string, object?> { ["Название"] = name, [ObjectTraits.Format] = format };
        foreach (var f in Factors.All)
        {
            values[f.Column] = (double)(f.Index + 1);
        }

        return _db.Repo.InsertReturningId("Справочник объектов", values);
    }

    private int Add(string name, Amounts values)
    {
        var moment = Moment();
        _db.Repo.AddObjectsWithMerge(_db.Me, null, moment,
            new[] { new ObjectAddData(CatalogRef(name), moment, null, null, null, Values: values) }, NoValues, NoValues);
        return _db.Repo.FindCurrentObjectByCatalog(_db.Me, CatalogRef(name), allowNegative: true)
               ?? throw new InvalidOperationException($"объекта «{name}» нет среди текущих");
    }

    /// <summary>Строки «Архива цен» названия по порядку записи.</summary>
    private List<FactorValues> Archive(string name)
        => _db.Repo.Query($"SELECT * FROM [{PriceCatalog.Archive}] WHERE [{PriceCatalog.Owner}] = ? ORDER BY [ID]",
                new object?[] { name })
            .Rows.Cast<DataRow>().Select(r => FactorValues.Read(r)).ToList();

    private static string[] Set(FactorValues v) => Factors.All.Where(f => v[f] is not null).Select(f => f.Column).ToArray();

    // ================= а) применимость =================

    [Fact]
    public void а_Применимость_по_формату()
    {
        string[] Applicable(Measure? own) => Factors.All.Where(f => Factors.Applicable(f, own)).Select(f => f.Column).ToArray();

        // 13.10.2026: коэффициенты с количеством – у пар; у названия – М↔П, М↔О, М↔Д.
        Assert.Equal(new[] { "М↔П", "М↔О", "М↔Д" }, Factors.All.Select(f => f.Column));
        Assert.Equal(new[] { "К↔М", "К↔П", "К↔О", "К↔Д", "К↔К" }, Factors.Pairs.Select(f => f.Column));
        Assert.All(Factors.Pairs, f => Assert.True(f.IsPair));
        Assert.Empty(Applicable(Measures.Qty));                    // штучному у названия переводить нечем – только пары
        Assert.Equal(new[] { "М↔П", "М↔О", "М↔Д" }, Applicable(Measures.Mass));
        Assert.Equal(new[] { "М↔О" }, Applicable(Measures.Volume));
        Assert.Equal(new[] { "М↔Д" }, Applicable(Measures.Length));
        Assert.Equal(new[] { "М↔П" }, Applicable(Measures.Area));
        Assert.Empty(Applicable(Measures.Sum));                    // денежный – ни одного
        Assert.Equal(Factors.Count, Applicable(null).Length);     // формат не известен – любой

        // Служебные поля справочника: цена и коэффициенты названия; прежние имена (и К-столбцы) – уже нет.
        Assert.All(Factors.All, f => Assert.True(PriceCatalog.IsFactor(f.Column) && PriceCatalog.IsService(f.Column)));
        Assert.True(PriceCatalog.IsService(PriceCatalog.Price));
        Assert.False(PriceCatalog.IsFactor(PriceCatalog.Price));
    }

    // ================= б) прямой коэффициент =================

    [Fact]
    public void б_Прямой_коэффициент_и_переводимость()
    {
        // 13.10.2026: коэффициенты с количеством – у пар: у названия перевода с количеством нет (Between), у пары – есть.
        Assert.Null(Factors.Between(Measures.Qty, Measures.Mass));
        Assert.Same(Factors.QtyMass, Factors.PairBetween(Measures.Qty, Measures.Mass));
        Assert.Same(Factors.QtyMass, Factors.PairBetween(Measures.Mass, Measures.Qty));
        Assert.Same(Factors.QtyLength, Factors.PairBetween(Measures.Qty, Measures.Length));
        Assert.Same(Factors.QtyQty, Factors.PairBetween(Measures.Qty, Measures.Qty));
        Assert.Null(Factors.PairBetween(Measures.Mass, Measures.Volume));  // без количества – коэффициент названия
        Assert.Same(Factors.MassVolume, Factors.Between(Measures.Volume, Measures.Mass));
        Assert.Same(Factors.MassVolume, Factors.Kind(Measures.Volume, Measures.Mass));
        Assert.Same(Factors.QtyArea, Factors.Kind(Measures.Area, Measures.Qty));
        Assert.Null(Factors.Between(Measures.Volume, Measures.Length));    // О, Д, П между собой – нет
        Assert.Null(Factors.Between(Measures.Area, Measures.Volume));
        Assert.Null(Factors.Between(Measures.Mass, Measures.Mass));
        Assert.Null(Factors.Between(Measures.Sum, Measures.Mass));

        Assert.True(Factors.Convertible(Measures.Mass, Measures.Area));
        Assert.True(Factors.Convertible(Measures.Qty, Measures.Mass));     // через пару
        Assert.True(Factors.Convertible(Measures.Volume, Measures.Volume));
        Assert.False(Factors.Convertible(Measures.Volume, Measures.Area));
        Assert.False(Factors.Convertible(Measures.Sum, Measures.Qty));     // деньги не переводятся
        Assert.False(Factors.Convertible(Measures.Mass, Measures.Sum));

        // Множитель – от собственного измерителя; у денежного и без пары – нет; с количеством – не у названия.
        var v = FactorValues.Empty.With(Factors.MassVolume, 0.8d).With(Factors.MassArea, 3d);
        Assert.Equal(0.8d, v.To(Measures.Volume, Measures.Mass));
        Assert.Equal(3d, v.To(Measures.Area, Measures.Mass));
        Assert.Null(v.To(Measures.Volume, Measures.Length));
        Assert.Null(v.To(Measures.Sum, Measures.Mass));
        Assert.Null(v.To(Measures.Length, Measures.Mass));                 // «М↔Д» не задан
        Assert.Null(v.To(Measures.Qty, Measures.Mass));                    // количество – только у пар
        Assert.Null(v[Factors.QtyMass]);
        Assert.Throws<ArgumentException>(() => v.With(Factors.QtyMass, 3d));
    }

    // ================= в) запись и чтение =================

    [Fact]
    public void в_Каждый_коэффициент_названия_пишется_и_читается_строка_архива_хранит_все()
    {
        CatalogRef("Заранее");   // формат не известен – применим любой
        Assert.True(_db.Repo.FactorsOfName("Заранее")!.Value.IsEmpty);
        Assert.Null(_db.Repo.FactorsOfName("Нет такого"));
        Assert.False(_db.Repo.SetNameFactor("Нет такого", Factors.MassVolume, 1d));

        foreach (var f in Factors.All)
        {
            var value = 1.5d + f.Index;
            Assert.True(_db.Repo.SetNameFactor("Заранее", f, value), f.Column);

            var read = _db.Repo.FactorsOfName("Заранее")!.Value;
            Assert.Equal(value, read[f]!.Value, 9);

            // Строка журнала – со всеми уже записанными коэффициентами, не только с последним.
            var last = Archive("Заранее").Last();
            Assert.True(last.SameAs(read), $"строка архива после {f.Column}: {string.Join(", ", Set(last))}");
            Assert.Equal(f.Index + 1, Set(last).Length);
        }

        Assert.Equal(Factors.Count, Archive("Заранее").Count);

        // По объекту – то же, что по названию.
        var id = Add("Лист", Amounts.Single(Measures.Area, 3m));
        Assert.True(_db.Repo.SetObjectFactor(id, Factors.MassArea, 0.25d));
        Assert.Equal(0.25d, _db.Repo.FactorsOfObject(id)!.Value[Factors.MassArea]!.Value, 9);
        Assert.Equal(0.25d, _db.Repo.FactorsOfName("Лист")!.Value.To(Measures.Area, Measures.Mass)!.Value, 9);

        // Столбцы на месте в обеих таблицах, прежних (и К-столбцов, 13.10.2026) нет.
        foreach (var table in new[] { PriceCatalog.OwnerTable, PriceCatalog.Archive })
        {
            var columns = _db.Repo.GetColumnNames(table);
            Assert.All(Factors.All, f => Assert.Contains(f.Column, columns));
        }
    }

    // ================= г) стирание неприменимых =================

    [Fact]
    public void г_Объёмный_остаются_только_пары_с_объёмом()
    {
        var reference = NameWithAllFactors("Вода", Measures.Volume.Format);

        _db.Repo.DropMeaninglessFactor(reference);

        var now = _db.Repo.FactorsOfName("Вода")!.Value;
        Assert.Equal(new[] { "М↔О" }, Set(now));                // «К↔О» – у пар (13.10.2026)
        Assert.Equal(2d, now[Factors.MassVolume]!.Value, 9);   // значение применимого не тронуто
        Assert.True(Archive("Вода").Last().SameAs(now));        // обычным порядком: строка журнала

        // Повтор ничего не меняет и журнал не пополняет.
        var rows = Archive("Вода").Count;
        _db.Repo.DropMeaninglessFactor(reference);
        Assert.Equal(rows, Archive("Вода").Count);
    }

    [Fact]
    public void г_Денежный_не_остаётся_ни_одного()
    {
        var reference = NameWithAllFactors("Рубль", Measures.Sum.Format);

        _db.Repo.DropMeaninglessFactor(reference);

        Assert.True(_db.Repo.FactorsOfName("Рубль")!.Value.IsEmpty);
        Assert.True(Archive("Рубль").Last().IsEmpty);
    }

    [Fact]
    public void г_Штучный_и_неизвестный_формат()
    {
        var piece = NameWithAllFactors("Болт", Measures.Qty.Format);
        var unknown = NameWithAllFactors("Заранее", ObjectTraits.Unknown);

        _db.Repo.DropMeaninglessFactor(piece);
        _db.Repo.DropMeaninglessFactor(unknown);

        Assert.Empty(Set(_db.Repo.FactorsOfName("Болт")!.Value));   // штучному у названия – ни одного (13.10.2026: К – у пар)
        Assert.Equal(Factors.Count, Set(_db.Repo.FactorsOfName("Заранее")!.Value).Length);   // формат не известен – не трогаем
        Assert.Empty(Archive("Заранее"));
    }

    // ================= д) перевод в отчёте =================

    [Fact]
    public void д_Отчёт_масса_объёмного_по_МО()
    {
        Add("Масло", Amounts.Single(Measures.Volume, 10m));
        Assert.True(_db.Repo.SetNameFactor("Масло", Factors.MassVolume, 0.9d));   // масса единицы объёма
        Add("Доска", Amounts.Single(Measures.Length, 6m));
        Assert.True(_db.Repo.SetNameFactor("Доска", Factors.MassLength, 0.5d));   // масса единицы длины
        // 13.10.2026: коэффициенты с количеством – у пар; пара «Доска → Брусок» в отчёте количество не даёт.
        CatalogRef("Брусок");
        Assert.Null(_db.Repo.SavePairFactor(null, Factors.QtyLength, "Доска", "Брусок", 2d));
        Add("Ткань", Amounts.Single(Measures.Area, 4m));                           // коэффициентов нет

        var report = new BalanceReportViewModel(_db.Repo, new Shell(), new Dialog(),
            new BalanceReportParams(new List<int>(), null, AppClock.Now,
                UseQty: true, UseMass: true, UseSum: false,
                UseOpening: false, UseTurnover: false, UseClosing: true,
                TurnoverNet: true, ShowIncome: true, ShowExpense: true,
                new[] { new CharacteristicKey("Объект", "Название") },
                UseFactors: true, FactorAtPeriodEnd: false, FilterPlanned: null));

        double? Cell(string name, string key)
        {
            var row = report.Rows.FirstOrDefault(r => r.Label == name);
            Assert.True(row is not null, $"в отчёте нет строки «{name}»");
            var text = row!.Cells.TryGetValue(key, out var v) ? v.Trim() : string.Empty;
            _out.WriteLine($"{name}: {key} = «{text}»");
            return text.Length == 0 || !double.TryParse(text.Replace(" ", string.Empty).Replace(" ", string.Empty),
                NumberStyles.Any, CultureInfo.CurrentCulture, out var d) ? null : d;
        }

        Assert.Equal(9d, Cell("Масло", "close_mass")!.Value, 4);    // 10 × 0,9
        Assert.Equal(3d, Cell("Доска", "close_mass")!.Value, 4);    // 6 × 0,5
        Assert.True((Cell("Доска", "close_qty") ?? 0d) == 0d);      // количество не переводится – ни парой, ни названием
        Assert.True((Cell("Ткань", "close_mass") ?? 0d) == 0d);     // переводить нечем
        Assert.True((Cell("Масло", "close_qty") ?? 0d) == 0d);      // количества у названия нет
    }

    // ================= е) правила приёма =================

    /// <summary>Пётр прислал извещение, получение оформлено по нему (с 12.10.2026; прежде – исполнение документа сделки).</summary>
    private void Receive(params DealItem[] items) => NoticeReceive.Run(_db, "Пётр", items);

    private Amounts Live(string name)
        => _db.Repo.GetObjectsInfo(_db.LiveObjectIds()).Where(i => i.Name.Trim() == name)
            .Aggregate(Amounts.Empty, (acc, i) => acc.Plus(i.Amounts));

    [Fact]
    public void е_Приём_другого_измерителя_требует_числа_даже_при_коэффициенте()
    {
        UserSettings.Current.RenameConflictingObjects = false;
        Add("Масло", Amounts.Single(Measures.Volume, 10m));
        Assert.True(_db.Repo.SetNameFactor("Масло", Factors.MassVolume, 0.8d));   // масса единицы объёма

        var ex = Assert.Throws<InvalidOperationException>(() => Receive(new DealItem { Name = "Масло", Mass = 4.0 }));
        Assert.Contains("впишите объём", ex.Message);

        // Извещение не задаёт число в нашем измерителе: без ввода пользователя записи нет.
        var live = Live("Масло");
        Assert.Equal(10m, live.Value(Measures.Volume));
        Assert.Equal(0m, live.Value(Measures.Mass));
    }

    [Fact]
    public void е_Приём_без_коэффициента_и_без_пары_отказ()
    {
        UserSettings.Current.RenameConflictingObjects = false;
        Add("Масло", Amounts.Single(Measures.Volume, 10m));

        // Коэффициента нет – окно просит число в нашем измерителе.
        var noFactor = Assert.Throws<InvalidOperationException>(() => Receive(new DealItem { Name = "Масло", Mass = 4.0 }));
        _out.WriteLine(noFactor.Message);
        Assert.Contains("впишите объём", noFactor.Message);

        // Длина в объём не переводится – тоже требуется ручной ввод.
        var noPair = Assert.Throws<InvalidOperationException>(() => Receive(new DealItem { Name = "Масло", Length = 2.0 }));
        _out.WriteLine(noPair.Message);
        Assert.Contains("впишите объём", noPair.Message);

        Assert.Equal(10m, Live("Масло").Value(Measures.Volume));
    }

    // ================= ж) база, начатая раньше =================

    private void Run(string sql)
    {
        using var conn = new OleDbConnection(_db.ConnectionString);
        conn.Open();
        using var cmd = new OleDbCommand(sql, conn);
        cmd.ExecuteNonQuery();
    }
}
