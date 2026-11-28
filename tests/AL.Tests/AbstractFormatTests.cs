using AL.Data;
using AL.Services;
using Xunit;

namespace AL.Tests;

/// <summary>
/// ТЕСТ 150 – АБСТРАКТНЫЙ ФОРМАТ (решения пользователя, 04.10.2026): нематериальный актив, «Фт» = 7,
/// величина – целое число в поле «Количество».
/// а) «Добавить» с выбранным абстрактным форматом – эталон 7, Сч/Вщ элементарный и простой, число в
///    «Количестве»; второй тёзка авто-соединяется;
/// б) в одной операции – только с одноимёнными («Добавить» с другим объектом, «Обменять» – отказ,
///    ничего не записано); «Передать» одного – можно;
/// в) «Собрать» и «Разрезать» с абстрактным – отказ; «Разделить» – можно, часть под новым названием –
///    тоже абстрактная;
/// г) «Изменить»: величина и переименование в несуществующее название (новое – абстрактное);
///    в существующее – отказ; штучный в абстрактное название – отказ;
/// д) «Отработать самому» – Рв и на абстрактный, вместе с другим объектом;
/// е) коэффициенты: у абстрактного все невозможны (крестик), запись их стирает;
/// ж) отбор «Фт»: «абстрактный» – только он, «штучный» – без него; слова и значок.
/// з) значок ловит мышь (прозрачный фон) и несёт подсказку.
/// и) документ сделки (.alx, версия 3) несёт «фт»: приём абстрактным, отказ, «Название 2», прежняя версия.
/// </summary>
public sealed class AbstractFormatTests : IDisposable
{
    private readonly TestBase _db;
    private readonly DateTime _t0 = new(2026, 1, 1, 10, 0, 0);
    private int _step;

    private static readonly IReadOnlyList<PhaseValueData> NoValues = Array.Empty<PhaseValueData>();

    private static readonly ObjectTraitValues Abstract = new(ObjectTraits.AbstractFormat, 0, 0);

    public AbstractFormatTests()
    {
        _db = new TestBase();
        AppClock.UseSystemTime = true;
    }

    public void Dispose() => _db.Dispose();

    private DateTime Moment() => _t0.AddMinutes(++_step);

    private int CatalogRef(string name)
        => _db.Repo.FindId("Справочник объектов", "Название", name) is { } id
            ? Convert.ToInt32(id)
            : _db.Repo.InsertReturningId("Справочник объектов", new Dictionary<string, object?> { ["Название"] = name });

    private void Add(int subject, params (string Name, int Qty, ObjectTraitValues Traits)[] items)
    {
        var moment = Moment();
        _db.Repo.AddObjectsWithMerge(subject, null, moment,
            items.Select(i => new ObjectAddData(CatalogRef(i.Name), moment, i.Qty, null, null, Traits: i.Traits)).ToList(),
            NoValues, NoValues);
    }

    private int Obj(string name, int? subject = null)
        => _db.Repo.FindCurrentObjectByCatalog(subject ?? _db.Me, CatalogRef(name), allowNegative: true)
           ?? throw new InvalidOperationException($"объекта «{name}» нет среди текущих");

    private IReadOnlyList<MergeObjectInfo> Live(string name)
        => _db.Repo.GetObjectsInfo(_db.LiveObjectIds()).Where(i => i.Name == name).ToList();

    private int Count(string where)
    {
        using var conn = new OleDbConnection(_db.ConnectionString);
        conn.Open();
        using var cmd = new OleDbCommand("SELECT COUNT(*) FROM [Объекты] AS o WHERE o.[Дата выбытия] IS NULL AND " + where, conn);
        return Convert.ToInt32(cmd.ExecuteScalar());
    }

    private void Exec(string sql)
    {
        using var conn = new OleDbConnection(_db.ConnectionString);
        conn.Open();
        using var cmd = new OleDbCommand(sql, conn);
        cmd.ExecuteNonQuery();
    }

    private int Blocks() => Convert.ToInt32(_db.Repo.Query("SELECT COUNT(*) FROM [Операционные блоки]", Array.Empty<object?>()).Rows[0][0]);

    private static void Refused(Action act, string fragment)
    {
        var e = Assert.ThrowsAny<Exception>(act);
        Assert.Contains(fragment, e.Message);
    }

    // ---------------- а ----------------

    [Fact]
    public void а_Добавить_абстрактный_и_авто_соединение()
    {
        Add(_db.Me, ("Лицензия", 2, Abstract));
        var traits = _db.Repo.GetObjectTraits(CatalogRef("Лицензия"));
        Assert.Equal(new ObjectTraitValues(ObjectTraits.AbstractFormat, 1, 1), traits);

        Add(_db.Me, ("Лицензия", 3, default));   // формат не выбран – эталон уже знает
        var live = Live("Лицензия");
        Assert.Single(live);
        Assert.Equal(5, live[0].Amounts.Qty);
        Assert.Equal(0m, live[0].Amounts.Value(Measures.Mass));
        Assert.Contains("Лицензия", _db.Repo.GetAbstractNames());
    }

    // ---------------- б ----------------

    [Fact]
    public void б_Добавить_вместе_с_другим_объектом_отказ()
    {
        var before = Blocks();
        Refused(() => Add(_db.Me, ("Лицензия", 1, Abstract), ("Стол", 1, default)), "только с одноимёнными");
        Assert.Equal(before, Blocks());
        Assert.Empty(Live("Лицензия"));
        Assert.Empty(Live("Стол"));

        // Одноимённые – можно.
        Add(_db.Me, ("Лицензия", 1, Abstract), ("Лицензия", 2, Abstract));
        Assert.Equal(3, Live("Лицензия").Sum(i => i.Amounts.Qty ?? 0));
    }

    [Fact]
    public void б_Обменять_абстрактный_на_другой_объект_отказ_Передать_можно()
    {
        var own = _db.AddSubject("Павел", own: true);
        var foreign = _db.AddSubject("Пётр");   // обмен со своим запрещён вовсе (12.10.2026) – меняемся с чужим
        Add(_db.Me, ("Патент", 2, Abstract));
        var reg = Moment();
        var side = new ExchangeSideInput(reg, reg, null, NoValues, NoValues, NoValues);

        Refused(() => _db.Repo.ExchangeWithoutSync(_db.Me, foreign,
                new[] { new MergePartInput(Obj("Патент"), true, null, null, null) }, side,
                new[] { new PlannedExchangeItem("Болт", 0, 5m) }, side),
            "только с одноимёнными");
        Assert.Single(Live("Патент"));

        _db.Repo.ExchangeObjects(_db.Me, own,
            new[] { new MergePartInput(Obj("Патент"), false, 1, null, null) },
            Array.Empty<MergePartInput>(), side, side, 11);
        Assert.Equal(1, Live("Патент").Single(i => i.SubjectId == own).Amounts.Qty);
    }

    // ---------------- в ----------------

    [Fact]
    public void в_Собрать_и_Разрезать_отказ_Разделить_можно()
    {
        Add(_db.Me, ("Патент", 4, Abstract));
        Add(_db.Me, ("Доска", 2, default));
        var m = Moment();

        Refused(() => _db.Repo.MergeObjectParts(
                new[] { new MergePartInput(Obj("Патент"), true, null, null, null), new MergePartInput(Obj("Доска"), true, null, null, null) },
                m, m, "Ящик", new Dictionary<string, object?>(), null, NoValues, NoValues, NoValues, newQty: 1),
            "не участвует");

        Refused(() => _db.Repo.SplitObjectElementary(Obj("Патент"),
                new[] { new SplitPartInput("Патент А", 1, null, null), new SplitPartInput("Патент Б", 3, null, null) },
                m, m, null, NoValues, NoValues, NoValues),
            "не участвует");
        Assert.Equal(4, Live("Патент").Single().Amounts.Qty);

        _db.Repo.SplitObjectElementary(Obj("Патент"),
            new[] { new SplitPartInput("Патент", 3, null, null), new SplitPartInput("Патент малый", 1, null, null) },
            m, m, null, NoValues, NoValues, NoValues, byCount: true);
        Assert.Equal(3, Live("Патент").Single().Amounts.Qty);
        Assert.Equal(ObjectTraits.AbstractFormat, _db.Repo.GetObjectTraits(CatalogRef("Патент малый")).Format);
    }

    // ---------------- г ----------------

    [Fact]
    public void г_Изменить_величину_и_переименовать_в_несуществующее()
    {
        Add(_db.Me, ("Права", 2, Abstract));
        Add(_db.Me, ("Стол", 1, default));
        var m = Moment();

        _db.Repo.ModifyObjects(new[] { new ModifyObjectInput(Obj("Права"), 7, null, null) }, m, m, null, NoValues, NoValues, NoValues);
        Assert.Equal(7, Live("Права").Single().Amounts.Qty);

        m = Moment();
        _db.Repo.ModifyObjects(new[] { new ModifyObjectInput(Obj("Права"), 7, null, null, "Права на товарный знак") },
            m, m, null, NoValues, NoValues, NoValues);
        Assert.Equal(ObjectTraits.AbstractFormat, _db.Repo.GetObjectTraits(CatalogRef("Права на товарный знак")).Format);
        Assert.Equal(7, Live("Права на товарный знак").Single().Amounts.Qty);

        m = Moment();
        Refused(() => _db.Repo.ModifyObjects(
                new[] { new ModifyObjectInput(Obj("Права на товарный знак"), 7, null, null, "Стол") },
                m, m, null, NoValues, NoValues, NoValues),
            "только в несуществующий");

        // Штучный стол – в абстрактное название: перевод в абстрактный запрещён.
        Refused(() => _db.Repo.ModifyObjects(
                new[] { new ModifyObjectInput(Obj("Стол"), 1, null, null, "Права на товарный знак") },
                m, m, null, NoValues, NoValues, NoValues),
            "нельзя сделать абстрактным");

        // И вместе со столом абстрактный не изменить.
        Refused(() => _db.Repo.ModifyObjects(
                new[] { new ModifyObjectInput(Obj("Права на товарный знак"), 8, null, null), new ModifyObjectInput(Obj("Стол"), 2, null, null) },
                m, m, null, NoValues, NoValues, NoValues),
            "только с одноимёнными");
    }

    // ---------------- е ----------------

    [Fact]
    public void е_Коэффициенты_у_абстрактного_невозможны()
    {
        Assert.True(AL.ViewModels.ObjectsRefViewModel.FactorImpossible(Measures.AbstractCode, Factors.All[0].Column));
        // 13.10.2026: коэффициенты с количеством – у пар; у названия первый – «М↔П», он применим к весовому.
        Assert.False(AL.ViewModels.ObjectsRefViewModel.FactorImpossible(Measures.Mass.Code, Factors.All[0].Column));

        Add(_db.Me, ("Ноу-хау", 1, Abstract));
        var id = CatalogRef("Ноу-хау");
        Exec($"UPDATE [{PriceCatalog.OwnerTable}] SET [{Factors.All[0].Column}] = 2 WHERE [ID] = {id}");
        _db.Repo.DropMeaninglessFactor(id);
        var factor = _db.Repo.Query($"SELECT [{Factors.All[0].Column}] FROM [{PriceCatalog.OwnerTable}] WHERE [ID] = ?", new object?[] { id });
        Assert.True(factor.Rows[0][0] is DBNull);

        // Справочник: значок «Фт» абстрактного – свой код.
        Assert.Equal(Measures.AbstractCode, _db.Repo.GetCatalogObjectTraits()[id].Measure);
    }

    // ---------------- з ----------------

    /// <summary>
    /// ПОДСКАЗКА ПРИ НАВЕДЕНИИ (замечание пользователя, 04.10.2026): значок из точек – у Canvas без фона
    /// мышь «видит» только сами точки, и подсказка почти не появлялась. У каждого значка абстрактного –
    /// прозрачный фон на всю клетку и подсказка (кроме словаря: у пунктов словаря подсказок нет ни у кого).
    /// </summary>
    [Fact]
    public void з_Значок_ловит_мышь_и_несёт_подсказку()
    {
        var dir = AppContext.BaseDirectory;
        while (dir is not null && !System.IO.File.Exists(System.IO.Path.Combine(dir, "src", "AL", "Resources", "Styles.xaml")))
        {
            dir = System.IO.Path.GetDirectoryName(dir);
        }

        Assert.NotNull(dir);
        var xaml = System.IO.File.ReadAllText(System.IO.Path.Combine(dir!, "src", "AL", "Resources", "Styles.xaml"));
        var canvases = System.Text.RegularExpressions.Regex.Matches(xaml,
                "<Canvas[^>]*>\\s*<Path Data=\"\\{StaticResource MeasureAbstractIcon\\}\"")
            .Select(m => m.Value)
            // Значки отборов «Кроме абстрактных…» (09.10.2026) тоже начинаются с точек абстрактного – не форматы.
            // Значок статьи «Нематериальные активы» (16.10.2026) – тоже точки абстрактного, не формат.
            // TraitChoiceIcon – пункт списка с видимой подписью, а не самостоятельная ячейка формата.
            .Where(c => !c.Contains("Кроме") && !c.Contains("Нематериальные активы") && !c.Contains("Binding IsAbstract"))
            .ToList();

        Assert.NotEmpty(canvases);
        Assert.All(canvases, c => Assert.Contains("Background=\"Transparent\"", c));
        Assert.All(canvases, c => Assert.Contains("ToolTip=", c));
        Assert.Contains(canvases, c => c.Contains("ToolTip=\"{views:Loc Абстрактный объект"));
    }

    // ---------------- и ----------------

    /// <summary>
    /// ИЗВЕЩЕНИЕ (.alx; прежде – документ сделки) ЗНАЕТ АБСТРАКТНЫЙ ФОРМАТ (задание пользователя, 04.10.2026): «фт» эталона
    /// отправителя пишется в файл (версия 3) и читается; приём – абстрактным; наше название другого
    /// формата – отказ либо «Название 2»; документ прежней версии без «фт» с количеством у нашего
    /// абстрактного названия – совместим.
    /// </summary>
    [Fact]
    public void и_Документ_сделки_несёт_абстрактный_формат()
    {
        var item = new AL.Services.Exchange.DealItem { Name = "Лицензия", Format = ObjectTraits.AbstractFormat, Structure = 1, Matter = 1 };
        item.SetAmount(Measures.Qty, 2m);
        var doc = new AL.Services.Exchange.DealDocument { Number = 1, Sender = "Иванов", Receiver = "Я сам" };
        doc.Items.Add(item);
        var text = AL.Services.Exchange.DealFormat.ToText(doc);
        Assert.Contains("\"фт\": 7", text);
        Assert.True(AL.Services.Exchange.DealFormat.Version >= 3);
        var back = AL.Services.Exchange.DealFormat.Parse(text);
        Assert.Equal(ObjectTraits.AbstractFormat, back!.Items.Single().Format);

        // Названия у нас нет – принимается абстрактным.
        var accepted = AL.Services.Exchange.IncomingRules.Apply(_db.Repo, new[] { item }, rename: false, createFields: false).Single();
        Assert.Equal(("Лицензия", Measures.Qty.Code, 2m, ObjectTraits.AbstractFormat),
            (accepted.Name, accepted.TypeField, accepted.Magnitude, accepted.Traits.Format));

        // У нас «Лицензия» – штучная: «наши свойства» – отказ, «другое название» – «Лицензия 2», абстрактная.
        Add(_db.Me, ("Лицензия", 1, default));
        var ex = Assert.Throws<InvalidOperationException>(() =>
            AL.Services.Exchange.IncomingRules.Apply(_db.Repo, new[] { item }, rename: false, createFields: false));
        Assert.Contains("абстрактный объект в другой формат не переводится", ex.Message);
        var renamed = AL.Services.Exchange.IncomingRules.Apply(_db.Repo, new[] { item }, rename: true, createFields: false).Single();
        Assert.Equal(("Лицензия 2", ObjectTraits.AbstractFormat), (renamed.Name, renamed.Traits.Format));

        // Документ прежней версии (без «фт»): количество у нашего абстрактного «Патента» – совместимо.
        Add(_db.Me, ("Патент", 1, Abstract));
        var old = new AL.Services.Exchange.DealItem { Name = "Патент", Structure = 1, Matter = 1 };
        old.SetAmount(Measures.Qty, 3m);
        var oldAccepted = AL.Services.Exchange.IncomingRules.Apply(_db.Repo, new[] { old }, rename: false, createFields: false).Single();
        Assert.Equal(("Патент", 3m, ObjectTraits.AbstractFormat), (oldAccepted.Name, oldAccepted.Magnitude, oldAccepted.Traits.Format));
    }

    // ---------------- ж ----------------

    [Fact]
    public void ж_Отбор_Фт_и_слова()
    {
        Add(_db.Me, ("Лицензия", 2, Abstract));
        Add(_db.Me, ("Стол", 1, default));

        Assert.Equal(1, Count(Measures.TypeFilterSql("o", Measures.AbstractCode)));
        Assert.Equal(1, Count(Measures.TypeFilterSql("o", Measures.Qty.Code)));
        Assert.Equal(2, Count(Measures.TypeFilterSql("o", Measures.ExceptMoneyCode)));

        Assert.Equal("абстрактный", ObjectTraits.FormatWord(ObjectTraits.AbstractFormat));
        Assert.Contains("Абстрактный", ObjectTraits.ValuesOf(ObjectTraits.Format));
        Assert.Same(Measures.Qty, Measures.ByFormat(ObjectTraits.AbstractFormat));
        Assert.Equal(Measures.AbstractCode, Measures.TypeCodeOfFormat(ObjectTraits.AbstractFormat));
    }
}
