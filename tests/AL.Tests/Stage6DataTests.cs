using System.Data;
using System.Data.OleDb;
using AL.Data;
using AL.Services;
using Xunit;
using Xunit.Abstractions;

namespace AL.Tests;

/// <summary>
/// ТЕСТ 123 (этап 6 «новых измерителей», слой данных, 02.10.2026). Объём, длина и площадь в
/// репозитории ведут себя как масса – там, где прежде была зашита тройка К/М/Н:
/// а) авто-соединение: второй объёмный итог «Сплавить» и «Сплавить единицы» под тем же названием
///    соединяется с первым (прежде – «другое числовое поле»); актуализированный объёмный – с тёзкой;
/// б) отрицательный плановый объёмный объект – основание резерва (необязательство) и отрицательный
///    для отбора «Рз»;
/// в) «Начислить амортизацию» (и зарплата – общий AddWorkByChange) не теряет объём объекта;
/// г) стоимость объёмного орудия для амортизации – объём × цена (прежде ноль);
/// д) «Разрезать» протяжённый под необязательством – резерв продолжается на частях того же названия;
/// е) ничтожный остаток объёма (меньше двух хранимых долей) обнуляется служебным «Изменить», как масса;
/// ж) купленный (полученный за деньги) объёмный объект получает цену; итог «Сплавить» объёмных – тоже.
/// з) служебный случай «Обнуление массы» переименован в «Обнуление величины» (решение пользователя,
///    02.10.2026): вписанное пользователем умолчание переносится, прежний заводской текст – нет.
/// </summary>
[Collection("Настройки программы")]
public sealed class Stage6DataTests : IDisposable
{
    private const string Currency = "RUB";

    private readonly TestBase _db;
    private readonly ITestOutputHelper _out;
    private readonly DateTime _t0 = new(2026, 1, 1, 10, 0, 0);
    private int _step;

    private readonly bool _wasReserve = UserSettings.Current.ReserveEnabled;
    private readonly bool _wasAutoPrice = UserSettings.Current.AutoPrice;
    private readonly string _wasCurrency = UserSettings.Current.MainCurrency;

    public Stage6DataTests(ITestOutputHelper output)
    {
        _db = new TestBase();
        _out = output;
        AppClock.UseSystemTime = true;
        UserSettings.Current.ReserveEnabled = true;
        UserSettings.Current.AutoPrice = true;
        UserSettings.Current.MainCurrency = Currency;
    }

    public void Dispose()
    {
        UserSettings.Current.ReserveEnabled = _wasReserve;
        UserSettings.Current.AutoPrice = _wasAutoPrice;
        UserSettings.Current.MainCurrency = _wasCurrency;
        _db.Dispose();
    }

    private static readonly IReadOnlyList<PhaseValueData> NoValues = Array.Empty<PhaseValueData>();

    private DateTime Moment() => _t0.AddMinutes(++_step);

    private DateTime Term => _t0.AddDays(30);

    // ---------------- данные ----------------

    private OleDbConnection Open()
    {
        var conn = new OleDbConnection(_db.ConnectionString);
        conn.Open();
        return conn;
    }

    private void Run(string sql, params object?[] args)
    {
        using var conn = Open();
        using var cmd = new OleDbCommand(sql, conn);
        foreach (var a in args)
        {
            cmd.Parameters.AddWithValue("?", a ?? DBNull.Value);
        }

        cmd.ExecuteNonQuery();
    }

    private int CatalogRef(string name)
        => _db.Repo.FindId("Справочник объектов", "Название", name) is { } id
            ? Convert.ToInt32(id)
            : _db.Repo.InsertReturningId("Справочник объектов", new Dictionary<string, object?> { ["Название"] = name });

    /// <summary>Объект с величинами по любым измерителям («Добавить»); term позже момента – плановый.</summary>
    private int Add(string name, Amounts values, DateTime? term = null)
    {
        var moment = Moment();
        _db.Repo.AddObjectsWithMerge(_db.Me, null, moment,
            new[] { new ObjectAddData(CatalogRef(name), term ?? moment, null, null, null, Values: values) }, NoValues, NoValues);
        return LiveAll(name).Max(i => i.Id);
    }

    private int AddVolume(string name, decimal v, DateTime? term = null) => Add(name, Amounts.Single(Measures.Volume, v), term);

    private IReadOnlyList<MergeObjectInfo> LiveAll(string name)
        => _db.Repo.GetObjectsInfo(_db.LiveObjectIds()).Where(i => i.Name.Trim() == name && i.SubjectId == _db.Me).ToList();

    private MergeObjectInfo Thing(string name) => LiveAll(name).Single(i => !i.Planned);

    private IReadOnlyList<MergeObjectInfo> Grounds(string name) => LiveAll(name).Where(i => i.Planned).ToList();

    private Amounts AmountsOf(int objectId)
    {
        using var conn = Open();
        using var cmd = new OleDbCommand($"SELECT {Measures.ColumnsSql()} FROM [Объекты] WHERE [ID] = ?", conn);
        cmd.Parameters.Add("?", OleDbType.Integer).Value = objectId;
        using var r = cmd.ExecuteReader();
        Assert.True(r.Read(), $"объект {objectId} не найден");
        var a = Amounts.Read(r);
        _out.WriteLine($"объект {objectId}: {a}");
        return a;
    }

    private int LastBlock()
        => Convert.ToInt32(_db.Repo.Query("SELECT MAX([ID]) FROM [Операционные блоки]", Array.Empty<object?>()).Rows[0][0]);

    /// <summary>Операции блока: номер и признак создания.</summary>
    private List<(int Number, int Creation)> OpsOfBlock(int block)
        => _db.Repo.Query($"SELECT [Номер операции], [Создание] FROM [Операции] WHERE [Блок] = {block}", Array.Empty<object?>())
            .Rows.Cast<DataRow>().Select(r => (Convert.ToInt32(r[0]), Convert.ToInt32(r[1]))).ToList();

    private void SetPrice(string name, decimal price, DateTime moment)
    {
        Run($"UPDATE [{PriceCatalog.OwnerTable}] SET [{PriceCatalog.Price}] = ? WHERE [ID] = ?", price, CatalogRef(name));
        _db.Repo.ArchivePrice(name, price, FactorValues.Empty, moment);
    }

    private decimal? PriceOf(string name)
    {
        var v = _db.Repo.Query($"SELECT [{PriceCatalog.Price}] FROM [{PriceCatalog.OwnerTable}] WHERE [Название] = ?",
            new object?[] { name }).Rows[0][0];
        return v is DBNull ? null : Convert.ToDecimal(v);
    }

    /// <summary>Название – деньги в основной валюте («Валюта» справочника объектов).</summary>
    private void MarkMoney(string name)
    {
        CatalogRef(name);

        // «Валюта» – столбец самого справочника объектов (решение пользователя, 05.10.2026).
        _db.Repo.SetObjectCurrency(name, Currency);
    }

    /// <summary>Будущее «Удалить» целиком: вещь под необязательство.</summary>
    private void ReserveUnderNonObligation(int id, DateTime registered, DateTime term)
        => _db.Repo.DeleteObjectParts(new[] { new MergePartInput(id, true, null, null, null) },
            registered, term, null, NoValues, NoValues);

    private static MergePartInput Whole(int id) => new(id, true, null, null, null);

    // ================= а) авто-соединение =================

    [Fact]
    public void а_Сплавить_объёмные_дважды_итог_соединяется_с_тёзкой()
    {
        for (var i = 0; i < 2; i++)
        {
            var water = AddVolume("Вода", 5m);
            var oil = AddVolume("Масло", 3m);
            var moment = Moment();
            _db.Repo.MergeObjectParts(new[] { Whole(water), Whole(oil) }, moment, moment, "Смесь",
                new Dictionary<string, object?>(), null, NoValues, NoValues, NoValues,
                mix: true, newValues: Amounts.Single(Measures.Volume, 8m));
        }

        var mixture = Assert.Single(LiveAll("Смесь"));
        Assert.Equal(16m, AmountsOf(mixture.Id).Value(Measures.Volume));
        Assert.Contains(OpsOfBlock(LastBlock()), o => o.Number == 20);
    }

    [Fact]
    public void а_Сплавить_единицы_в_объём_дважды_итог_соединяется()
    {
        for (var i = 0; i < 2; i++)
        {
            var bricks = Add("Брикет", Amounts.Single(Measures.Qty, 2));
            var moment = Moment();
            _db.Repo.MeltUnits(bricks, "Масса брикетов", null, moment, moment, null, NoValues, NoValues, NoValues,
                resultValues: Amounts.Single(Measures.Volume, 1.5m));
        }

        var melted = Assert.Single(LiveAll("Масса брикетов"));
        Assert.Equal(3m, AmountsOf(melted.Id).Value(Measures.Volume));
    }

    [Fact]
    public void а_Актуализированный_объёмный_соединяется_с_тёзкой()
    {
        AddVolume("Песок", 5m);
        var planned = AddVolume("Песок", 3m, Term);
        Assert.True(LiveAll("Песок").Single(i => i.Id == planned).Planned);

        _db.Repo.ActualizeObjectsEdited(new[] { Whole(planned) }, Moment(), Term, null, NoValues, NoValues);

        var sand = Assert.Single(LiveAll("Песок"));
        Assert.False(sand.Planned);
        Assert.Equal(8m, AmountsOf(sand.Id).Value(Measures.Volume));
    }

    // ================= б) отрицательный объёмный – основание =================

    [Fact]
    public void б_Отрицательный_плановый_объёмный_основание_необязательство()
    {
        var tank = AddVolume("Бочка", 10m);
        ReserveUnderNonObligation(tank, Moment(), Term);

        var thing = Thing("Бочка");
        var ground = Assert.Single(Grounds("Бочка"));
        Assert.True(thing.Reserved);
        Assert.Equal(ground.Id, thing.ReserveKey);
        Assert.Equal(-10m, AmountsOf(ground.Id).Value(Measures.Volume));
        Assert.True(ground.Amounts.AnyNegative);

        // Отбор «Рз»: «зарезервировано необязательством» – и вещь, и само основание; «обязательством» – никто.
        IReadOnlyList<int> By(int filter)
            => _db.Repo.Query("SELECT o.[ID] FROM [Объекты] AS o WHERE o.[Дата выбытия] IS NULL AND "
                              + ObjectReserve.Where(filter, "o"), Array.Empty<object?>())
                .Rows.Cast<DataRow>().Select(r => Convert.ToInt32(r[0])).ToList();

        Assert.Equal(new[] { thing.Id, ground.Id }.OrderBy(x => x), By(ObjectReserve.FilterNonObligation).OrderBy(x => x));
        Assert.Empty(By(ObjectReserve.FilterObligation));

        // Отрицательность в SQL – по всем измерителям.
        var negatives = _db.Repo.Query("SELECT o.[ID] FROM [Объекты] AS o WHERE o.[Дата выбытия] IS NULL AND "
                                       + Measures.AnyNegativeSql("o"), Array.Empty<object?>());
        Assert.Equal(ground.Id, Convert.ToInt32(Assert.Single(negatives.Rows.Cast<DataRow>())[0]));

        // Удаление вещи – утеря резерва: необязательство удаляется (оно признано основанием).
        var now = Moment();
        _db.Repo.DeleteObjectParts(new[] { Whole(thing.Id) }, now, now, null, NoValues, NoValues);
        Assert.Empty(LiveAll("Бочка"));
    }

    // ================= в), г) амортизация =================

    private static readonly DateTime Arrival = new(2025, 1, 1);
    private static readonly DateTime Due = new(2026, 1, 1);
    private static readonly DateTime From = new(2025, 3, 1);
    private static readonly DateTime To = new(2025, 3, 31, 23, 59, 0);

    private static double W(DateTime at) => (at - Arrival).TotalSeconds / (Due - Arrival).TotalSeconds;

    private int AddAt(string name, Amounts values, DateTime moment)
    {
        _db.Repo.AddObjectsWithMerge(_db.Me, null, moment,
            new[] { new ObjectAddData(CatalogRef(name), moment, null, null, null, Values: values) }, NoValues, NoValues);
        return LiveAll(name).Where(i => !i.Planned).Max(i => i.Id);
    }

    [Fact]
    public void в_Начисление_амортизации_не_теряет_объём_объекта()
    {
        UserSettings.Current.AutoPrice = false;
        var paint = AddAt("Краска", Amounts.Single(Measures.Volume, 3m), Arrival);
        var tube = AddAt("Труба", Amounts.Single(Measures.Length, 12.5m), Arrival);

        // С 10.10.2026 начисляет «Выполнить работу» (окна «Начислить амортизацию» нет): «Станок» отдаёт 3 ч – 2 и 1.
        var machine = AddAt("Станок", Amounts.Single(Measures.Qty, 1m), Arrival);
        _db.Repo.PerformWork(new WorkDoneInput(_db.Me, new[] { new WorkToolInput(machine, 3d) }, new[] { paint, tube },
                Array.Empty<WorkPayment>(), new ExchangeSideInput(To, To, null, NoValues, NoValues, NoValues), To),
            new[] { 2d, 1d });

        var newPaint = Thing("Краска");
        Assert.NotEqual(paint, newPaint.Id);
        Assert.Equal(2d, newPaint.WorkTime);
        Assert.Equal(3m, AmountsOf(newPaint.Id).Value(Measures.Volume));
        var newTube = Thing("Труба");
        Assert.Equal(1d, newTube.WorkTime);
        Assert.Equal(12.5m, AmountsOf(newTube.Id).Value(Measures.Length));
    }

    // ================= д) резерв на преемниках =================

    [Fact]
    public void д_Разрезать_протяжённый_резерв_продолжается_на_частях()
    {
        var pipe = Add("Труба", Amounts.Single(Measures.Length, 10m));
        ReserveUnderNonObligation(pipe, Moment(), Term);
        var thing = Thing("Труба");
        Assert.True(thing.Reserved);

        var now = Moment();
        _db.Repo.SplitObjectElementary(thing.Id,
            new[]
            {
                SplitPartInput.Of("Труба", Amounts.Single(Measures.Length, 4m)),
                SplitPartInput.Of("Труба", Amounts.Single(Measures.Length, 6m))
            },
            now, now, null, NoValues, NoValues, NoValues);

        var parts = LiveAll("Труба").Where(i => !i.Planned).ToList();
        Assert.Equal(new[] { 4m, 6m }, parts.Select(p => AmountsOf(p.Id).Value(Measures.Length)).OrderBy(x => x));
        Assert.All(parts, p => Assert.True(p.Reserved));

        var grounds = Grounds("Труба");
        Assert.Equal(2, grounds.Count);
        foreach (var p in parts)
        {
            var g = grounds.Single(x => x.Id == p.ReserveKey);
            Assert.Equal(-AmountsOf(p.Id).Value(Measures.Length), AmountsOf(g.Id).Value(Measures.Length));
            Assert.Equal(p.Id, g.ReserveKey);
        }
    }

    [Fact]
    public void д_Разрезать_с_новым_названием_доля_необязательства_удаляется()
    {
        var beam = Add("Балка", Amounts.Single(Measures.Length, 10m));
        ReserveUnderNonObligation(beam, Moment(), Term);

        var now = Moment();
        _db.Repo.SplitObjectElementary(Thing("Балка").Id,
            new[]
            {
                SplitPartInput.Of("Балка", Amounts.Single(Measures.Length, 4m)),
                SplitPartInput.Of("Обрезок", Amounts.Single(Measures.Length, 6m))
            },
            now, now, null, NoValues, NoValues, NoValues, createdNames: new[] { "Обрезок" });

        // Преемник того же названия остаётся в резерве своей долей, доля переименованной части удалена.
        var kept = Thing("Балка");
        Assert.True(kept.Reserved);
        var ground = Assert.Single(Grounds("Балка"));
        Assert.Equal(-4m, AmountsOf(ground.Id).Value(Measures.Length));
        Assert.Equal(ground.Id, kept.ReserveKey);
        Assert.False(Thing("Обрезок").Reserved);
    }

    // ================= е) ничтожный остаток =================

    [Fact]
    public void е_Ничтожный_объём_обнуляется_при_изъятии_части_и_разрезании()
    {
        // Изъятие части: 0,0001 на две половины не делится – служебное «Изменить» (9) обнуляет объём.
        var drop = AddVolume("Лак", 0.0001m);
        var now = Moment();
        _db.Repo.DeleteObjectParts(new[] { MergePartInput.Of(drop, false, Amounts.Single(Measures.Volume, 0.00005m)) },
            now, now, null, NoValues, NoValues);
        Assert.Contains(OpsOfBlock(LastBlock()), o => o.Number == 9 && o.Creation == 1);
        var rest = Thing("Лак");
        Assert.Equal(0m, AmountsOf(rest.Id).Value(Measures.Volume));

        // Разрезание: каждой из двух частей не хватает доли – обе получают нуль, как у массы.
        var film = Add("Плёнка", Amounts.Single(Measures.Area, 0.0001m));
        now = Moment();
        _db.Repo.SplitObjectElementary(film,
            new[]
            {
                SplitPartInput.Of("Плёнка, часть 1", Amounts.Single(Measures.Area, 0.00005m)),
                SplitPartInput.Of("Плёнка, часть 2", Amounts.Single(Measures.Area, 0.00005m))
            },
            now, now, null, NoValues, NoValues, NoValues, createdNames: new[] { "Плёнка, часть 1", "Плёнка, часть 2" });
        Assert.Contains(OpsOfBlock(LastBlock()), o => o.Number == 9 && o.Creation == 1);
        Assert.Equal(0m, AmountsOf(Thing("Плёнка, часть 1").Id).Value(Measures.Area));
        Assert.Equal(0m, AmountsOf(Thing("Плёнка, часть 2").Id).Value(Measures.Area));

        // Масса – как прежде.
        var dust = Add("Пыль", Amounts.Single(Measures.Mass, 0.0001m));
        now = Moment();
        _db.Repo.DeleteObjectParts(new[] { MergePartInput.Of(dust, false, Amounts.Single(Measures.Mass, 0.00005m)) },
            now, now, null, NoValues, NoValues);
        Assert.Contains(OpsOfBlock(LastBlock()), o => o.Number == 9 && o.Creation == 1);
        Assert.Equal(0m, AmountsOf(Thing("Пыль").Id).Value(Measures.Mass));
    }

    // ================= ж) цены =================

    [Fact]
    public void ж_Купленный_объёмный_объект_получает_цену()
    {
        MarkMoney("Рубль");
        var rubles = Add("Рубль", Amounts.Single(Measures.Sum, 100m));
        var seller = _db.AddSubject("Пётр");
        var reg = Moment();

        _db.Repo.ExchangeWithoutSync(_db.Me, seller, new[] { Whole(rubles) },
            new ExchangeSideInput(reg, reg, null, NoValues, NoValues, NoValues),
            new[] { new PlannedExchangeItem("Олифа", Measures.Volume.Code, 4m) },
            new ExchangeSideInput(reg, reg, null, NoValues, NoValues, NoValues), Currency);

        Assert.Equal(4m, AmountsOf(Thing("Олифа").Id).Value(Measures.Volume));
        Assert.Equal(25m, PriceOf("Олифа"));
    }

    [Fact]
    public void ж_Итог_Сплавить_объёмных_получает_цену()
    {
        var water = AddVolume("Вода", 5m);
        var oil = AddVolume("Масло", 3m);
        SetPrice("Вода", 10m, Moment());
        SetPrice("Масло", 20m, Moment());

        var moment = Moment();
        _db.Repo.MergeObjectParts(new[] { Whole(water), Whole(oil) }, moment, moment, "Эмульсия",
            new Dictionary<string, object?>(), null, NoValues, NoValues, NoValues,
            mix: true, newValues: Amounts.Single(Measures.Volume, 8m));

        // (5 × 10 + 3 × 20) ÷ 8 = 13,75 за единицу объёма.
        Assert.Equal(13.75m, PriceOf("Эмульсия"));
    }}
