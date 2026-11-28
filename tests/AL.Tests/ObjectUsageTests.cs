using AL.Data;
using Xunit;

namespace AL.Tests;

/// <summary>
/// ТЕСТ 212 (решение пользователя, 10.10.2026): СЛУЖЕБНАЯ ВЕТКА «ХАРАКТЕР ИСПОЛЬЗОВАНИЯ» – по аналогии с «Типом (разделом
/// баланса)»: значение выводится из объекта и служит уровнем иерархии отчётов. Правило – см. ObjectUsage.
/// а) словарь – в порядке дерева; б) в отчёте у каждого объекта своё значение; в) в дереве «Свойств» и отчёта – узел под
/// «Типом (разделом баланса)», словарь – готовый.
/// </summary>
[Collection("Настройки программы")]
public sealed class ObjectUsageTests : IDisposable
{
    private static readonly IReadOnlyList<PhaseValueData> NoValues = Array.Empty<PhaseValueData>();
    private readonly TestBase _db = new();
    private readonly Xunit.Abstractions.ITestOutputHelper _out;
    private readonly DateTime _t0 = new(2026, 1, 1, 10, 0, 0);
    private readonly bool _wasReserve = AL.Services.UserSettings.Current.ReserveEnabled;
    private int _step;

    public ObjectUsageTests(Xunit.Abstractions.ITestOutputHelper output)
    {
        _out = output;
        AL.Services.UserSettings.Current.ReserveEnabled = true;
    }

    public void Dispose()
    {
        AL.Services.UserSettings.Current.ReserveEnabled = _wasReserve;
        _db.Dispose();
    }

    private DateTime Moment() => _t0.AddMinutes(++_step);

    private int CatalogRef(string name)
        => _db.Repo.FindId("Справочник объектов", "Название", name) is { } id
            ? Convert.ToInt32(id)
            : _db.Repo.InsertReturningId("Справочник объектов", new Dictionary<string, object?> { ["Название"] = name });

    private int Add(string name, int qty, double? work = null, ObjectTraitValues traits = default, DateTime? when = null)
    {
        var moment = Moment();
        _db.Repo.AddObjectsWithMerge(_db.Me, null, moment,
            new[] { new ObjectAddData(CatalogRef(name), when ?? moment, qty, null, null, WorkTime: work, Traits: traits) },
            NoValues, NoValues);
        return _db.Repo.FindCurrentObjectsByName(_db.Me, name).DefaultIfEmpty(0).Max();   // плановый – не текущий
    }

    [Fact]
    public void а_Словарь_в_порядке_дерева()
        => Assert.Equal(new[]
            {
                "Орудия труда", "Орудия потребления", "Работники", "Товары", "Предметы труда", "Предметы потребления", "Запасы",
                "Денежные средства", "Потребители", "Нематериальные активы", "Нельзя использовать"   // порядок показа (16.10.2026, 22.10.2026)
            },
            ObjectUsage.Values);

    /// <summary>Набор объектов всех статей; возвращает «своего» Ивана (у него свой объект-субъект).</summary>
    private int Scenario()
    {
        var mate = _db.AddSubject("Иван", own: true);
        var petr = _db.AddSubject("Пётр", SubjectSide.WorkerTab);
        _db.Repo.EnsureSelfSubjectObject();   // «Я сам», «Иван» (свои) и «Пётр» (работник) – объекты-субъекты

        var brick = Add("Кирпич", 10);                                       // под обязательство – товар
        var board = Add("Доска", 5);                                         // под необязательство – орудие труда
        Add("Гвоздь", 7);                                                    // запасы
        Add("Заготовка", 2, work: 3d);                                       // Рв при поступлении – ещё запасы
        var blank = Add("Болванка", 2, work: 1d);
        var worked = Moment();
        var self = _db.Repo.GetObjectsInfo(_db.LiveObjectIds()).Single(i => i.Name.Trim() == "Я сам").Id;
        _db.Repo.PerformWork(new WorkDoneInput(_db.Me, new[] { new WorkToolInput(self, 2d) }, new[] { blank }, Array.Empty<WorkPayment>(),
            new ExchangeSideInput(worked, worked, null, NoValues, NoValues, NoValues), worked), new[] { 2d });
                                                                             // Рв после поступления – предмет труда (10.10.2026)
        Add("Лицензия", 1, traits: new ObjectTraitValues(ObjectTraits.AbstractFormat, 0, 0));   // НМА
        Add("Рассада", 4, when: _t0.AddDays(10));                            // плановый положительный – использование невозможно (16.10.2026)

        var side = new ExchangeSideInput(Moment(), _t0.AddDays(5), null, NoValues, NoValues, NoValues);
        // Обязательство перед работником – товар; перед «своим» статья не меняется (решение пользователя, 22.10.2026).
        _db.Repo.ExchangePlanned(_db.Me, petr, new[] { new MergePartInput(brick, true, null, null, null) },
            Array.Empty<MergePartInput>(), side, side, operationNumber: 11);
        _db.Repo.DeleteObjectParts(new[] { new MergePartInput(board, true, null, null, null) },
            Moment(), _t0.AddDays(7), null, NoValues, NoValues);
        return mate;
    }

    [Fact]
    public void б_Значения_в_отчёте()
    {
        var mate = Scenario();
        var byName = new CharacteristicKey("Объект", "Название");
        var usage = new CharacteristicKey("Объект", ObjectUsage.Field);
        var planned = new CharacteristicKey("Объект", ObjectPlanned.ShortName);
        var data = _db.Repo.GetBalanceData(new[] { _db.Me, mate }, DateTime.Now.AddDays(1),   // объекты-субъекты заводятся по часам
             new[] { byName, usage, planned }, planned: null);
        var rows = data.Rows.Cast<System.Data.DataRow>()
            .Select(r => (Name: r[CharacteristicKey.ColumnKey("Объект", "Название")]?.ToString()?.Trim(),
                Pl: r[CharacteristicKey.ColumnKey("Объект", ObjectPlanned.ShortName)]?.ToString(),
                Use: r[CharacteristicKey.ColumnKey("Объект", ObjectUsage.Field)]?.ToString()))
            .Distinct().ToList();

        foreach (var r in rows) { _out.WriteLine($"{r.Name} | {r.Pl} | {r.Use}"); }

        string Actual(string name) => rows.Where(r => r.Name == name && r.Pl == ObjectPlanned.WordOf(false))
            .Select(r => r.Use).Distinct().Single()!;
        string Planned(string name) => rows.Where(r => r.Name == name && r.Pl == ObjectPlanned.WordOf(true))
            .Select(r => r.Use).Distinct().Single()!;

        // До резерва вещь была запасом – в отчёте и эта версия.
        Assert.Contains(("Кирпич", ObjectPlanned.WordOf(false), ObjectUsage.Goods), rows);
        Assert.Contains(("Кирпич", ObjectPlanned.WordOf(true), ObjectUsage.Impossible), rows);   // обязательство отдать
        Assert.Contains(("Доска", ObjectPlanned.WordOf(false), ObjectUsage.Tools), rows);
        Assert.Contains(("Доска", ObjectPlanned.WordOf(true), ObjectUsage.Impossible), rows);
        Assert.Equal(ObjectUsage.Stocks, Actual("Гвоздь"));
        Assert.Equal(ObjectUsage.Stocks, Actual("Заготовка"));
        Assert.Contains(("Болванка", ObjectPlanned.WordOf(false), ObjectUsage.LabourSubjects), rows);   // до работы – запасы
        Assert.Equal(ObjectUsage.Intangibles, Actual("Лицензия"));
        Assert.Equal(ObjectUsage.Impossible, Planned("Рассада"));
        Assert.Equal(ObjectUsage.Consumers, Actual("Я сам"));
        Assert.Equal(ObjectUsage.Consumers, Actual("Иван"));
        Assert.Equal(ObjectUsage.Workers, Actual("Пётр"));   // работники выделены из орудий (10.10.2026)
    }

    /// <summary>г) Переименование 10.10.2026: «Раздел баланса» и «Статья баланса»; прежних имён Система не читает (подготовка к релизу, 20.10.2026).</summary>
    [Fact]
    public void г_Новые_имена()
    {
        Assert.Equal("Раздел баланса", ObjectKind.Field);
        Assert.Equal("Статья баланса", ObjectUsage.Field);
        Assert.Equal("Название", new AL.Services.SavedChar { Name = "Название" }.Name);
    }

    [Fact]
    public void в_Словарь_уровня_иерархии_готовый()
        => Assert.Equal(ObjectUsage.Values, _db.Repo.GetCharacteristicValues("Объект", ObjectUsage.Field));

    /// <summary>
    /// ТЕСТ 305 (решения пользователя, 16.10.2026): «Не используется» слито с «Нельзя использовать» (прежнее значение в
    /// отборах сохранённых отчётов приводится к нынешнему); отбор «Ст» списков объектов – статья по самой записи объекта
    /// (с 16.10.2026 – поле «Статья», условие запроса).
    /// </summary>
    [Fact]
    public void д_Тест305_отбор_Ст_и_слияние_значений()
    {
        Assert.Equal("Нельзя использовать", ObjectUsage.Impossible);

        Scenario();
        var vm = ObjectListTestFactory.All(_db.Repo, new MainHost.StateStub { CurrentSubjectId = _db.Me },
            new MainHost.DialogStub(), new MainHost.ShellStub());
        Assert.Equal(new int?[] { null }.Concat(ObjectArticle.FilterOrder.Select(c => (int?)c)), vm.ArticleChoices.Select(c => c.Value));

        List<string?> Names(string? usage)
        {
            vm.FilterArticle = usage is null ? null : ObjectArticle.All.Single(c => ObjectArticle.WordOf(c) == usage);
            vm.Activate();
            var names = vm.View!.Cast<System.Data.DataRowView>()
                .Where(r => r.Row.Table.Columns.Contains("Дата выбытия") ? r["Дата выбытия"] is DBNull : true)
                .Select(r => r["Название"]?.ToString()?.Trim()).Distinct().OrderBy(n => n).ToList();
            _out.WriteLine($"{usage ?? "Все"}: {string.Join(", ", names)}");
            return names;
        }

        Assert.Equal(new[] { "Гвоздь", "Заготовка" }, Names(ObjectUsage.Stocks));
        Assert.Equal(new[] { "Доска" }, Names(ObjectUsage.Tools));
        Assert.Equal(new[] { "Кирпич" }, Names(ObjectUsage.Goods));
        Assert.Equal(new[] { "Болванка" }, Names(ObjectUsage.LabourSubjects));
        Assert.Equal(new[] { "Лицензия" }, Names(ObjectUsage.Intangibles));
        Assert.Equal(new[] { "Я сам" }, Names(ObjectUsage.Consumers));   // объект Ивана – у самого Ивана
        Assert.Equal(new[] { "Пётр" }, Names(ObjectUsage.Workers));
        Assert.Equal(new[] { "Доска", "Кирпич", "Рассада" }, Names(ObjectUsage.Impossible));   // плановые любого знака
        Assert.Equal(9, Names(null).Count);   // без отбора – все названия
    }

    /// <summary>
    /// ТЕСТ 306 (решения пользователя, 16.10.2026): поле «Статья» живёт само – объединение разных – старшая (Предметы выше Запасов),
    /// выбор в «Изменить» пишется, разделение наследует статью родителя, снятие резерва статью не меняет.
    /// </summary>
    [Fact]
    public void е_Тест306_поле_Статья_наследование_объединение_Изменить_резерв()
    {
        Scenario();
        int Live(string name) => _db.Repo.FindCurrentObjectsByName(_db.Me, name).Max();
        int ArticleOf(string name) => _db.Repo.GetArticles(new[] { Live(name) }).GetValueOrDefault(Live(name));

        // Объединение: запасы + предмет труда → предмет труда.
        var m = Moment();
        _db.Repo.MergeObjectParts(
            new[] { new MergePartInput(Live("Гвоздь"), true, null, null, null), new MergePartInput(Live("Болванка"), true, null, null, null) },
            m, m, "Изделие", new Dictionary<string, object?>(), null, NoValues, NoValues, NoValues, newQty: 1);
        Assert.Equal(ObjectArticle.LabourSubjects, ArticleOf("Изделие"));

        // Статья выбрана в «Свойствах объектов» (17.10.2026; прежде – в «Изменить»), затем «Разделить» – обе части её наследуют.
        _db.Repo.SetNameArticle(CatalogRef("Заготовка"), ObjectArticle.Goods);
        Assert.Equal(ObjectArticle.Goods, ArticleOf("Заготовка"));
        m = Moment();
        _db.Repo.SplitObjectElementary(Live("Заготовка"),
            new[] { new SplitPartInput("Заготовка", 1, null, null), new SplitPartInput("Заготовка малая", 1, null, null) },
            m, m, null, NoValues, NoValues, NoValues, byCount: true);
        Assert.Equal(ObjectArticle.Goods, ArticleOf("Заготовка"));
        Assert.Equal(ObjectArticle.Goods, ArticleOf("Заготовка малая"));

        // Снятие резерва («Свободно») статью не меняет: доска под необязательством – орудие и остаётся им.
        var board = _db.Repo.FindCurrentObjectsByName(_db.Me, "Доска")
            .Single(id => _db.Repo.GetObjectsInfo(new[] { id }).Single().Reserved);
        Assert.Equal(ObjectArticle.Tools, _db.Repo.GetArticles(new[] { board })[board]);
        m = Moment();
        _db.Repo.ModifyObjects(new[] { new ModifyObjectInput(board, 5, null, null, FreeReserve: true) }, m, m, null, NoValues, NoValues, NoValues);
        Assert.Equal(ObjectArticle.Tools, ArticleOf("Доска"));
    }
    /// <summary>
    /// ТЕСТ 326 (решения пользователя, 17.10.2026): «Статья» – столбец «Справочника объектов», а не «Объектов»; одна на название:
    /// события (резерв, выбор в «Изменить») меняют статью всех куч названия, поступление её не сбрасывает; плановый объект того же
    /// названия показывается «Нельзя использовать» (не пишется) и так же отбирается.
    /// </summary>
    [Fact]
    public void ж_Тест326_Статья_в_справочнике_одна_на_название()
    {
        Scenario();
        using (var conn = new System.Data.OleDb.OleDbConnection(_db.ConnectionString))
        {
            conn.Open();
            bool Has(string table)
            {
                var t = conn.GetOleDbSchemaTable(System.Data.OleDb.OleDbSchemaGuid.Columns, new object?[] { null, null, table, ObjectArticle.Column });
                return t is { Rows.Count: > 0 };
            }

            Assert.True(Has("Справочник объектов"));
            Assert.False(Has("Объекты"));
        }

        int[] Heaps(string name) => _db.Repo.FindCurrentObjectsByName(_db.Me, name).ToArray();
        IEnumerable<int> Articles(string name) => _db.Repo.GetArticles(Heaps(name)).Values;

        // Доска под необязательством – орудие; новая куча того же названия (резерв не соединяется) – тоже орудие.
        Add("Доска", 3);
        Assert.True(Heaps("Доска").Length >= 2);
        Assert.All(Articles("Доска"), a => Assert.Equal(ObjectArticle.Tools, a));

        // Гвоздям выбрали «Товары» в «Свойствах объектов» – все кучи гвоздей «Товары»; новое поступление статьи не сбрасывает.
        _db.Repo.SetNameArticle(CatalogRef("Гвоздь"), ObjectArticle.Goods);

        // Неизменную статью и статью абстрактного названия выбрать нельзя.
        Assert.Throws<InvalidOperationException>(() => _db.Repo.SetNameArticle(CatalogRef("Гвоздь"), ObjectArticle.Consumers));
        Assert.Throws<InvalidOperationException>(() => _db.Repo.SetNameArticle(CatalogRef("Лицензия"), ObjectArticle.Tools));
        Add("Гвоздь", 2);
        Assert.All(Articles("Гвоздь"), a => Assert.Equal(ObjectArticle.Goods, a));

        // Плановый объект того же названия – «Нельзя использовать», фактические – статья названия.
        var plan = new List<int>();
        using (var conn = new System.Data.OleDb.OleDbConnection(_db.ConnectionString))
        {
            conn.Open();
            using var cmd = new System.Data.OleDb.OleDbCommand(
                "SELECT o.[ID] FROM [Объекты] AS o INNER JOIN [Справочник объектов] AS so ON o.[Объект] = so.[ID] "
                + "WHERE so.[Название] = 'Доска' AND o.[Плановый] = True AND o.[Дата выбытия] IS NULL", conn);
            using var r = cmd.ExecuteReader();
            while (r.Read())
            {
                plan.Add(Convert.ToInt32(r[0]));
            }
        }

        Assert.NotEmpty(plan);
        Assert.All(_db.Repo.GetArticles(plan).Values, a => Assert.Equal(ObjectArticle.Impossible, a));
    }

    /// <summary>
    /// ТЕСТ 327 (решения пользователя, 17.10.2026): статья названия правится в «Свойствах объектов» – строка «Ст» в форме записи
    /// (словарь значков, выбор пишется сразу); в «Коэффициентах» её нет; в «Изменить» строки «Ст» нет вовсе (ни «Было», ни «Станет»).
    /// </summary>
    [Fact]
    public void з_Тест327_Статья_правится_в_Свойствах_объектов_а_не_в_Изменить()
    {
        Add("Гвоздь", 7);
        var nail = CatalogRef("Гвоздь");
        var dir = AppContext.BaseDirectory;
        while (dir is not null && !System.IO.File.Exists(System.IO.Path.Combine(dir, "src", "AL", "AL.csproj")))
        {
            dir = System.IO.Path.GetDirectoryName(dir);
        }

        var source = System.IO.File.ReadAllText(System.IO.Path.Combine(dir!, "src", "AL", "Views", "ModifyOperationView.xaml"));
        Assert.DoesNotContain("ArticleField", source);

        UiThread.Run(() =>
        {
            var vm = new AL.ViewModels.ObjectsRefViewModel(Microsoft.Extensions.Options.Options.Create(_db.DbOptions), _db.Repo,
                new MainHost.DialogStub(), new MainHost.ShellStub());
            vm.Load();
            vm.IsFormMode = true;
            vm.SelectedRow = vm.View!.Cast<System.Data.DataRowView>().Single(r => Convert.ToInt32(r["ID"]) == nail);
            UiThread.DoEvents();
            var article = vm.CurrentFields.Single(f => f.Name == ObjectArticle.ShortName);
            Assert.False(article.IsReadOnly);
            Assert.Equal(ObjectArticle.Stocks, article.IconValue);
            article.IconValue = ObjectArticle.Tools;
            UiThread.DoEvents();
            Assert.Equal(ObjectArticle.Tools, _db.Repo.GetNameArticles()[nail]);

            var prices = vm.CreatePriceView();
            prices.Load();
            prices.IsFormMode = true;
            prices.SelectedRow = prices.View!.Cast<System.Data.DataRowView>().First();
            Assert.DoesNotContain(prices.CurrentFields, f => f.Name == ObjectArticle.ShortName);
        });
    }

    /// <summary>
    /// ТЕСТ 443 (решения пользователя, 22.10.2026): «Орудия потребления» – орудие, приложенное к человеку; «Предметы потребления» –
    /// потреблённое (и безвозмездно отданное работнику); «Денежные средства» – деньги, выбором не меняются; перенос труда актом
    /// «Начислить труд» (потребление, обмен, сделка будущим моментом) орудий не ставит; проданное «чужому» – сейчас либо будущим
    /// моментом – «Товары»; отданное своему и в долг статьи не меняет.
    /// </summary>
    [Fact]
    public void и_Тест434_орудия_и_предметы_потребления_деньги_товары()
    {
        using var noReserve = TestBase.Reserve(false);   // резерв необязательством сам по себе ставит «Орудия труда»
        var mate = _db.AddSubject("Иван", own: true);
        var worker = _db.AddSubject("Пётр", SubjectSide.WorkerTab);
        var guest = _db.AddSubject("Гость", SubjectSide.OtherTab);
        _db.Repo.EnsureSelfSubjectObject();
        int Live(string name) => _db.Repo.FindCurrentObjectsByName(_db.Me, name).Max();
        int NameArticle(string name) => _db.Repo.GetNameArticles()[CatalogRef(name)];
        MergePartInput Whole(string name) => new(Live(name), true, null, null, null);
        ExchangeSideInput Now() { var m = Moment(); return new ExchangeSideInput(m, m, null, NoValues, NoValues, NoValues); }
        ExchangeSideInput Later() { var m = Moment(); return new ExchangeSideInput(m, m.AddDays(5), null, NoValues, NoValues, NoValues); }

        // Потреблённое – «Предметы потребления», и с Трудом (прежде акт переноса делал хлеб «Орудием труда»), и без него.
        Add("Хлеб", 5, work: 2d);
        Add("Вода", 3);
        var m1 = Moment();
        _db.Repo.ConsumeObjects(_db.Me, new[] { new MergePartInput(Live("Хлеб"), false, 1, null, null) }, m1, m1, null, NoValues, NoValues);
        var m2 = Moment();
        _db.Repo.ConsumeObjects(_db.Me, new[] { Whole("Вода") }, m2, m2, null, NoValues, NoValues);
        Assert.Equal(ObjectArticle.ConsumptionSubjects, NameArticle("Хлеб"));
        Assert.Equal(ObjectArticle.ConsumptionSubjects, NameArticle("Вода"));

        // Орудие, приложенное к человеку, – «Орудия потребления»; к вещи – «Орудия труда».
        Add("Массажёр", 1);
        Add("Станок", 1);
        Add("Болванка", 1);
        var self = _db.Repo.GetObjectsInfo(_db.LiveObjectIds()).Single(i => i.Name.Trim() == "Я сам").Id;
        var w1 = Moment();
        _db.Repo.PerformWork(new WorkDoneInput(_db.Me, new[] { new WorkToolInput(Live("Массажёр"), 1d) }, new[] { self },
            Array.Empty<WorkPayment>(), new ExchangeSideInput(w1, w1, null, NoValues, NoValues, NoValues), w1), new[] { 1d });
        var w2 = Moment();
        _db.Repo.PerformWork(new WorkDoneInput(_db.Me, new[] { new WorkToolInput(Live("Станок"), 1d) }, new[] { Live("Болванка") },
            Array.Empty<WorkPayment>(), new ExchangeSideInput(w2, w2, null, NoValues, NoValues, NoValues), w2), new[] { 1d });
        Assert.Equal(ObjectArticle.ConsumptionTools, NameArticle("Массажёр"));
        Assert.Equal(ObjectArticle.Tools, NameArticle("Станок"));
        Assert.Equal(ObjectArticle.LabourSubjects, NameArticle("Болванка"));

        // Деньги – «Денежные средства»; выбрать им другую статью нельзя; на выплату и обмен не меняются.
        _db.Repo.SetObjectCurrency("Рубль", AL.Services.UserSettings.Current.MainCurrency);
        _db.Repo.AddObjectsWithMerge(_db.Me, null, Moment(), new[] { new ObjectAddData(CatalogRef("Рубль"), Moment(), null, null, 500m, WorkTime: 4d) },
            NoValues, NoValues);
        Assert.Equal(ObjectArticle.Money, NameArticle("Рубль"));
        Assert.Throws<InvalidOperationException>(() => _db.Repo.SetNameArticle(CatalogRef("Рубль"), ObjectArticle.Goods));

        // Продано «чужому» сейчас (обмен на деньги, Труд переходит к деньгам актом) – «Товары», не «Орудия труда».
        Add("Стол", 1, work: 6d);
        _db.Repo.ExchangeWithoutSync(_db.Me, guest, new[] { Whole("Стол") }, Now(),
            new[] { new PlannedExchangeItem("Рубль", Measures.Sum.Code, 100m) }, Now());
        Assert.Equal(ObjectArticle.Goods, NameArticle("Стол"));
        Assert.Equal(ObjectArticle.Money, NameArticle("Рубль"));

        // Продано будущим моментом (обязательство отдать) – «Товары»; «Передать» «чужому» сейчас – тоже.
        Add("Шкаф", 1, work: 3d);
        _db.Repo.ExchangePlanned(_db.Me, guest, new[] { Whole("Шкаф") }, Array.Empty<MergePartInput>(), Later(), Later(), operationNumber: 11);
        Assert.Equal(ObjectArticle.Goods, NameArticle("Шкаф"));
        Add("Ящик", 2);
        _db.Repo.ExchangeObjects(_db.Me, guest, new[] { new MergePartInput(Live("Ящик"), false, 1, null, null) },
            Array.Empty<MergePartInput>(), Now(), Now(), operationNumber: 11);
        Assert.Equal(ObjectArticle.Goods, NameArticle("Ящик"));

        // Безвозмездно работнику – как потребление; своему и в долг – статья прежняя.
        Add("Сок", 2);
        _db.Repo.ExchangeObjects(_db.Me, worker, new[] { new MergePartInput(Live("Сок"), false, 1, null, null) },
            Array.Empty<MergePartInput>(), Now(), Now(), operationNumber: 11);
        Assert.Equal(ObjectArticle.ConsumptionSubjects, NameArticle("Сок"));
        Add("Гвоздь", 5);
        _db.Repo.ExchangeObjects(_db.Me, mate, new[] { new MergePartInput(Live("Гвоздь"), false, 1, null, null) },
            Array.Empty<MergePartInput>(), Now(), Now(), operationNumber: 11);
        Assert.Equal(ObjectArticle.Stocks, NameArticle("Гвоздь"));
        Add("Лопата", 1);
        var lend = Now();
        _db.Repo.LendObjects(_db.Me, guest, new[] { Whole("Лопата") },
            new[] { new PlannedExchangeItem("Лопата", Measures.Qty.Code, 1m) }, lend,
            new ExchangeSideInput(lend.RegistrationDate, lend.RegistrationDate.AddDays(3), null, NoValues, NoValues, NoValues), transferPlanned: false);
        Assert.Equal(ObjectArticle.Stocks, NameArticle("Лопата"));

        // Новые статьи выбираются в «Свойствах объектов».
        _db.Repo.SetNameArticle(CatalogRef("Гвоздь"), ObjectArticle.ConsumptionTools);
        Assert.Equal(ObjectArticle.ConsumptionTools, NameArticle("Гвоздь"));
        _db.Repo.SetNameArticle(CatalogRef("Гвоздь"), ObjectArticle.ConsumptionSubjects);
        Assert.Equal(ObjectArticle.ConsumptionSubjects, NameArticle("Гвоздь"));

        // Отбор «Сб» «Все предметы» (им отбирает «Потребить») – статьи 4 и 9 вместе.
        var vm = ObjectListTestFactory.All(_db.Repo, new MainHost.StateStub { CurrentSubjectId = _db.Me },
            new MainHost.DialogStub(), new MainHost.ShellStub());
        Assert.Contains(vm.ArticleChoices, c => c.Value == ObjectArticle.LabourOrConsumptionSubjects);
        vm.FilterArticle = ObjectArticle.LabourOrConsumptionSubjects;
        vm.Activate();
        var shown = vm.View!.Cast<System.Data.DataRowView>().Where(r => r["Дата выбытия"] is DBNull)
            .Select(r => r["Название"]?.ToString()?.Trim()).Distinct().OrderBy(n => n).ToList();
        Assert.Equal(new[] { "Болванка", "Гвоздь", "Сок", "Хлеб" }, shown);
    }

    /// <summary>
    /// ТЕСТ 444 (решение пользователя, 22.10.2026): резерв под обязательство отдать – «Товары» только перед «чужим» или работником;
    /// перед «своим» статья прежняя.
    /// </summary>
    [Fact]
    public void к_Тест435_резерв_под_обязательство_своему_не_товар()
    {
        using var reserve = TestBase.Reserve(true);
        var mate = _db.AddSubject("Иван", own: true);
        var guest = _db.AddSubject("Гость", SubjectSide.OtherTab);
        var worker = _db.AddSubject("Пётр", SubjectSide.WorkerTab);
        int NameArticle(string name) => _db.Repo.GetNameArticles()[CatalogRef(name)];
        void Promise(string name, int to)
        {
            var id = Add(name, 2);
            var side = new ExchangeSideInput(Moment(), _t0.AddDays(5), null, NoValues, NoValues, NoValues);
            _db.Repo.ExchangePlanned(_db.Me, to, new[] { new MergePartInput(id, true, null, null, null) },
                Array.Empty<MergePartInput>(), side, side, operationNumber: 11);
            Assert.Contains(_db.Repo.FindCurrentObjectsByName(_db.Me, name), o => _db.Repo.GetObjectsInfo(new[] { o }).Single().Reserved);
        }

        Promise("Кирпич", mate);
        Promise("Шкаф", guest);
        Promise("Стул", worker);
        Assert.Equal(ObjectArticle.Stocks, NameArticle("Кирпич"));
        Assert.Equal(ObjectArticle.Goods, NameArticle("Шкаф"));
        Assert.Equal(ObjectArticle.Goods, NameArticle("Стул"));
    }

    /// <summary>
    /// ТЕСТ 445 (решение пользователя, 22.10.2026): фактическая передача «своему» статью не меняет – ни у отданного, ни у полученного
    /// (статья одна на название); часть кучи и с Трудом (Пв и Ов переходят без акта «Начислить труд»), «Запасы», «Товары» и «Орудия
    /// труда» – как были, у отдающего и у получателя.
    /// </summary>
    [Fact]
    public void л_Тест436_фактическая_передача_своему_статью_не_меняет()
    {
        using var noReserve = TestBase.Reserve(false);
        var mate = _db.AddSubject("Иван", own: true);
        int NameArticle(string name) => _db.Repo.GetNameArticles()[CatalogRef(name)];

        void Give(string name, int qty, int article)
        {
            var id = Add(name, qty + 1, work: 4d);
            if (article != ObjectArticle.Stocks)
            {
                _db.Repo.SetNameArticle(CatalogRef(name), article);
            }

            var m = Moment();
            var side = new ExchangeSideInput(m, m, null, NoValues, NoValues, NoValues);
            _db.Repo.ExchangeObjects(_db.Me, mate, new[] { new MergePartInput(id, false, qty, null, null) },
                Array.Empty<MergePartInput>(), side, side, operationNumber: 11);

            Assert.NotEmpty(_db.Repo.FindCurrentObjectsByName(mate, name));   // у Ивана – полученное
            Assert.NotEmpty(_db.Repo.FindCurrentObjectsByName(_db.Me, name)); // у отдающего – остаток
            Assert.Equal(article, NameArticle(name));
            var all = _db.Repo.FindCurrentObjectsByName(mate, name).Concat(_db.Repo.FindCurrentObjectsByName(_db.Me, name)).ToList();
            Assert.All(_db.Repo.GetArticles(all).Values, a => Assert.Equal(article, a));
        }

        Give("Гвоздь", 2, ObjectArticle.Stocks);
        Give("Кирпич", 3, ObjectArticle.Goods);
        Give("Пила", 1, ObjectArticle.Tools);
    }
}
