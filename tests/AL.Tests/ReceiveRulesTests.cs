using AL.Data;
using AL.Services;
using AL.Services.Exchange;
using Xunit;
using Xunit.Abstractions;

namespace AL.Tests;

/// <summary>
/// ТЕСТ 92 (решение пользователя, 25.09.2026; с 12.10.2026 – получение по извещению). ПРАВИЛА ПРИЁМА ПРИСЛАННОГО – они
/// хранились в «Параметрах системы» и в индивидуальных настройках контрагента, но при исполнении
/// сделки не применялись (пропали вместе с пакетным обменом 07.09.2026):
/// а) «записывать за объектом наши свойства» – объект под тем же названием с нашими свойствами;
///    другой измеритель переводится коэффициентом нашего названия, без коэффициента – отказ;
/// б) «принимать объект под другим названием» – «Название 2», «Название 3»… (первое свободное
///    либо совместимое), с присланными свойствами;
/// в) «Создавать новые свойства, указанные в документах контрагентов» – недостающее свойство
///    справочника заводится только при галочке;
/// г) синонимы – сперва: присланное название переводится в наше.
/// </summary>
[Collection("Настройки программы")]
public sealed class ReceiveRulesTests : IDisposable
{
    private readonly TestBase _db;
    private readonly ITestOutputHelper _out;
    private readonly int _petr;
    private readonly bool _rename0 = UserSettings.Current.RenameConflictingObjects;
    private readonly bool _create0 = UserSettings.Current.CreatePacketFields;

    public ReceiveRulesTests(ITestOutputHelper output)
    {
        _db = new TestBase();
        _out = output;
        AppClock.UseSystemTime = true;
        _petr = _db.AddSubject("Пётр");
        SynonymBook.Provider = _db.Repo.GetAllSynonyms;
        SynonymBook.Invalidate();
    }

    public void Dispose()
    {
        UserSettings.Current.RenameConflictingObjects = _rename0;
        UserSettings.Current.CreatePacketFields = _create0;
        SynonymBook.Invalidate();
        _db.Dispose();
    }

    private static readonly IReadOnlyList<PhaseValueData> NoValues = Array.Empty<PhaseValueData>();

    private sealed class Dialog : IDialogService
    {
        public string Last { get; private set; } = string.Empty;
        public void ShowMessage(string message, string title = "AL") => Last = message;
        public void ShowError(string message, string title = "Ошибка") => Last = message;
        public bool Confirm(string message, string title = "Подтверждение") => true;
        public string? Prompt(string message, string title = "AL", string initial = "") => null;
    }

    private int CatalogRef(string name)
        => _db.Repo.FindId("Справочник объектов", "Название", name) is { } id
            ? Convert.ToInt32(id)
            : _db.Repo.InsertReturningId("Справочник объектов", new Dictionary<string, object?> { ["Название"] = name });

    /// <summary>Наш объект (задаёт эталон названия).</summary>
    private void Add(string name, int qty, ObjectTraitValues traits = default)
    {
        var n = DateTime.Now.AddMinutes(-5);
        var m = new DateTime(n.Year, n.Month, n.Day, n.Hour, n.Minute, n.Second);
        _db.Repo.AddObjectsWithMerge(_db.Me, null, m,
            new[] { new ObjectAddData(CatalogRef(name), m, qty, null, null, Traits: traits) }, NoValues, NoValues);
    }

    /// <summary>Пётр прислал извещение, получение оформлено по нему (с 12.10.2026; прежде – исполнение документа сделки).</summary>
    private void Receive(params DealItem[] items) => NoticeReceive.Run(_db, "Пётр", items);

    private static DealItem Mass(string name, double mass, params (string, string)[] fields)
        => new() { Name = name, Mass = mass, Fields = fields.Select(f => new PacketField { Name = f.Item1, Value = f.Item2 }).ToList() };

    private static DealItem Qty(string name, int qty, int structure = 0, params (string, string)[] fields)
        => new() { Name = name, Quantity = qty, Structure = structure, Fields = fields.Select(f => new PacketField { Name = f.Item1, Value = f.Item2 }).ToList() };

    /// <summary>Наличие по названию: (объектов, количество, масса).</summary>
    private (int Count, int Qty, double Mass) Live(string name)
    {
        var info = _db.Repo.GetObjectsInfo(_db.LiveObjectIds()).Where(i => i.Name.Trim() == name).ToList();
        return (info.Count, info.Sum(i => i.Quantity ?? 0), info.Sum(i => i.Mass ?? 0d));
    }

    private string? CatalogValue(string name, string column)
    {
        if (!_db.Repo.GetColumnNames("Справочник объектов").Contains(column, StringComparer.OrdinalIgnoreCase))
        {
            return null;
        }

        var t = _db.Repo.Query($"SELECT [{column}] FROM [Справочник объектов] WHERE [Название] = ?", new object?[] { name });
        return t.Rows.Count == 0 || t.Rows[0][0] is DBNull ? null : t.Rows[0][0]?.ToString();
    }

    [Fact]
    public void а_Наши_свойства_масса_в_штуки_не_переводится_даже_при_паре()
    {
        // 13.10.2026: коэффициенты с количеством – у пар «исходный → итоговый»; при приёме превращения нет, и масса в
        // штуки не переводится автоматически, даже при наличии пары. Получение ждёт ручного числа (26.11.2026).
        UserSettings.Current.RenameConflictingObjects = false;
        Add("Болт", 5);
        CatalogRef("Лом болтов");   // формат не известен – пара «К↔М» подходит
        Assert.Null(_db.Repo.SavePairFactor(null, Factors.QtyMass, "Болт", "Лом болтов", 0.1));

        var ex = Assert.Throws<InvalidOperationException>(() => Receive(Mass("Болт", 2.0)));
        _out.WriteLine(ex.Message);
        Assert.Contains("впишите количество", ex.Message);

        Assert.Equal((1, 5, 0d), Live("Болт"));
        Assert.Null(_db.Repo.GetObjectTraitsByName("Болт 2"));
    }

    [Fact]
    public void а_Наши_свойства_без_коэффициента_отказ()
    {
        UserSettings.Current.RenameConflictingObjects = false;
        Add("Гвоздь", 5);

        var ex = Assert.Throws<InvalidOperationException>(() => Receive(Mass("Гвоздь", 2.0)));
        _out.WriteLine(ex.Message);
        // Без ручного ввода числа получить объект с другим измерителем нельзя.
        Assert.Contains("впишите количество", ex.Message);
        Assert.Equal((1, 5, 0d), Live("Гвоздь"));
    }

    [Fact]
    public void а_Наши_свойства_составной_остаётся_составным()
    {
        UserSettings.Current.RenameConflictingObjects = false;
        Add("Стол", 1, new ObjectTraitValues(1, 2, 2));

        Receive(Qty("Стол", 2, structure: 1));

        Assert.Equal(2, _db.Repo.GetObjectTraitsByName("Стол")!.Value.Structure);
        Assert.Equal(3, Live("Стол").Qty);
        Assert.Null(_db.Repo.GetObjectTraitsByName("Стол 2"));
    }

    [Fact]
    public void б_Другое_название_с_цифрой_и_следующие_поставки_туда_же()
    {
        UserSettings.Current.RenameConflictingObjects = true;
        Add("Болт", 5);

        Receive(Mass("Болт", 2.0));
        Receive(Mass("Болт", 1.5));

        Assert.Equal((1, 5, 0d), Live("Болт"));
        Assert.Equal((1, 0, 3.5), Live("Болт 2"));
        Assert.Equal(2, _db.Repo.GetObjectTraitsByName("Болт 2")!.Value.Format);
    }

    [Fact]
    public void б_Занятое_несовместимым_название_пропускается()
    {
        UserSettings.Current.RenameConflictingObjects = true;
        Add("Болт", 5);
        Add("Болт 2", 1);

        Receive(Mass("Болт", 2.0));

        Assert.Equal((1, 0, 2.0), Live("Болт 3"));
        Assert.Equal((1, 1, 0d), Live("Болт 2"));
    }

    [Fact]
    public void б_Совпадающие_свойства_без_переименования()
    {
        UserSettings.Current.RenameConflictingObjects = true;
        Add("Болт", 5);

        Receive(Qty("Болт", 3));

        Assert.Equal((1, 8, 0d), Live("Болт"));
        Assert.Null(_db.Repo.GetObjectTraitsByName("Болт 2"));
    }

    [Fact]
    public void в_Новое_свойство_только_при_галочке()
    {
        UserSettings.Current.CreatePacketFields = false;
        Receive(Qty("Шайба", 3, 0, ("Цвет", "Красный")));
        Assert.Null(CatalogValue("Шайба", "Цвет"));
        Assert.Equal(3, Live("Шайба").Qty);

        UserSettings.Current.CreatePacketFields = true;
        Receive(Qty("Гайка", 2, 0, ("Цвет", "Синий")));
        Assert.Equal("Синий", CatalogValue("Гайка", "Цвет"));

        // У известного названия – только в пустое: наше значение не перезаписывается.
        Receive(Qty("Шайба", 1, 0, ("Цвет", "Зелёный")));
        Assert.Equal("Зелёный", CatalogValue("Шайба", "Цвет"));
        Receive(Qty("Шайба", 1, 0, ("Цвет", "Белый")));
        Assert.Equal("Зелёный", CatalogValue("Шайба", "Цвет"));
    }

    [Fact]
    public void г_Синоним_названия_сперва()
    {
        Add("Болт", 5);
        _db.Repo.AddSynonym("Название", "Болт", "Болтик");
        SynonymBook.Invalidate();

        Receive(Qty("Болтик", 3));

        Assert.Equal((1, 8, 0d), Live("Болт"));
        Assert.Null(_db.Repo.GetObjectTraitsByName("Болтик"));
    }

    [Theory]
    [InlineData(false, 2, 2, 1, 2)]
    [InlineData(true, 2, 2, 1, 2)]
    [InlineData(false, 1, 2, 1, 1)]
    [InlineData(true, 1, 2, 1, 1)]
    [InlineData(false, 2, 2, 1, 1)]
    [InlineData(true, 2, 2, 1, 1)]
    public void Различия_Сч_и_Вщ_обрабатываются_обоими_правилами(
        bool rename, int ourStructure, int ourMatter, int structure, int matter)
    {
        UserSettings.Current.RenameConflictingObjects = rename;
        var ours = new ObjectTraitValues(Measures.Qty.Format, ourStructure, ourMatter);
        Add("Прибор", 5, ours);
        var incoming = new DealItem { Name = "Прибор", Quantity = 3, Format = Measures.Qty.Format,
            Structure = structure, Matter = matter };

        Receive(incoming);

        Assert.Equal(ours, _db.Repo.GetObjectTraitsByName("Прибор")!.Value);
        if (rename)
        {
            Assert.Equal((1, 5, 0d), Live("Прибор"));
            Assert.Equal((1, 3, 0d), Live("Прибор 2"));
            Assert.Equal(new ObjectTraitValues(Measures.Qty.Format, structure, matter),
                _db.Repo.GetObjectTraitsByName("Прибор 2")!.Value);
        }
        else
        {
            Assert.Equal((1, 8, 0d), Live("Прибор"));
            Assert.Null(_db.Repo.GetObjectTraitsByName("Прибор 2"));
        }
    }

    [Theory]
    [InlineData(false, false, false)]
    [InlineData(false, false, true)]
    [InlineData(false, true, false)]
    [InlineData(false, true, true)]
    [InlineData(true, false, false)]
    [InlineData(true, false, true)]
    [InlineData(true, true, false)]
    [InlineData(true, true, true)]
    public void Индивидуальные_правила_приоритетны_только_при_их_включении(
        bool individual, bool globalRename, bool globalCreate)
    {
        UserSettings.Current.RenameConflictingObjects = globalRename;
        UserSettings.Current.CreatePacketFields = globalCreate;
        _db.Repo.SaveSubjectSettings(_petr, new SubjectSettingsData(individual, "", "",
            Rename: !globalRename, CreateFields: !globalCreate));
        var rename = individual ? !globalRename : globalRename;
        var create = individual ? !globalCreate : globalCreate;
        Assert.Equal((rename, create), IncomingRules.RulesFor(_db.Repo, _petr));
        Add("Прибор", 5, new ObjectTraitValues(Measures.Qty.Format, 2, 2));

        Receive(new DealItem { Name = "Прибор", Quantity = 3, Format = Measures.Qty.Format,
            Structure = 1, Matter = 1,
            Fields = new() { new PacketField { Name = "Материал корпуса", Value = "Сталь" } } });

        var target = rename ? "Прибор 2" : "Прибор";
        Assert.Equal(rename ? 5 : 8, Live("Прибор").Qty);
        Assert.Equal(rename ? 3 : 0, Live("Прибор 2").Qty);
        Assert.Equal(create ? "Сталь" : null, CatalogValue(target, "Материал корпуса"));
        Assert.Equal(create, _db.Repo.GetColumnNames("Справочник объектов").Contains("Материал корпуса"));
        Assert.Equal(new ObjectTraitValues(Measures.Qty.Format, rename ? 1 : 2, rename ? 1 : 2),
            _db.Repo.GetObjectTraitsByName(target)!.Value);
        Assert.Equal(globalRename, UserSettings.Current.RenameConflictingObjects);
        Assert.Equal(globalCreate, UserSettings.Current.CreatePacketFields);
    }
}
