using System.Data;
using AL.Data;
using AL.Services;
using AL.ViewModels;
using Xunit;
using Xunit.Abstractions;

namespace AL.Tests;

/// <summary>
/// ТЕСТ 251 – КОЭФФИЦИЕНТЫ ПАР «ИСХОДНЫЙ → ИТОГОВЫЙ» (решения пользователя, 13.10.2026): с количеством перевод неоднозначен (из
/// 1 кг муки – 20 пирожков или 1 торт), поэтому К↔М, К↔П, К↔О, К↔Д и новый К↔К принадлежат паре названий.
/// а) модель: у названия – М↔П, М↔О, М↔Д; пары – пять видов; в «Справочнике объектов» и «Архиве цен» К-столбцов нет;
/// б) пара записывается окном «Коэффициенты»: обратное направление – 1/значение, повтор и чужой вид – отказ, журнал, удаление;
/// в) «Собрать» штучного итога пишет пару каждому исходному (прежде при штучном итоге коэффициент не вычислялся), следующая сборка
///    предлагает количество по парам (рецепт, а не сумма штук);
/// г) «Изменить» штучного в весовой под новым названием – пара «прежнее → новое», а не коэффициенты обоих названий;
/// д) отмена операции снимает записанную ею пару; удаление названия удаляет его пары;
/// е) «Коэффициенты» и «Архив цен» – ярлыки «Основные» и пять видов пар; значки правки и поиск над ярлыками – для открытой таблицы.
/// </summary>
[Collection("Настройки программы")]
public sealed class PairFactorsTests : IDisposable
{
    private static readonly IReadOnlyList<PhaseValueData> NoValues = Array.Empty<PhaseValueData>();
    private readonly TestBase _db = new();
    private readonly ITestOutputHelper _out;
    private readonly bool _auto = UserSettings.Current.AutoFactors;
    private readonly DateTime _t0 = new(2026, 1, 1, 10, 0, 0);
    private int _step;

    public PairFactorsTests(ITestOutputHelper output)
    {
        _out = output;
        UserSettings.Current.AutoFactors = true;
        AppClock.UseSystemTime = true;
    }

    public void Dispose()
    {
        UserSettings.Current.AutoFactors = _auto;
        _db.Dispose();
    }

    private DateTime Moment() => _t0.AddMinutes(++_step);

    private int CatalogRef(string name)
        => _db.Repo.FindId("Справочник объектов", "Название", name) is { } id
            ? Convert.ToInt32(id)
            : _db.Repo.InsertReturningId("Справочник объектов", new Dictionary<string, object?> { ["Название"] = name });

    private int Add(string name, int? qty = null, double? mass = null)
    {
        var moment = Moment();
        _db.Repo.AddObjectsWithMerge(_db.Me, null, moment,
            new[] { new ObjectAddData(CatalogRef(name), moment, qty, mass, null) }, NoValues, NoValues);
        return _db.Repo.FindCurrentObjectByCatalog(_db.Me, CatalogRef(name), allowNegative: true)
               ?? throw new InvalidOperationException($"объекта «{name}» нет среди текущих");
    }

    private object? Scalar(string sql, params object[] args)
    {
        using var conn = new System.Data.OleDb.OleDbConnection(_db.ConnectionString);
        conn.Open();
        using var cmd = new System.Data.OleDb.OleDbCommand(sql, conn);
        foreach (var a in args)
        {
            cmd.Parameters.AddWithValue("?", a);
        }

        return cmd.ExecuteScalar();
    }

    private MergeOperationViewModel OpenMerge(MainHost.DialogStub dialog, string result, params int[] ids)
    {
        var w = new MergeOperationViewModel(_db.Repo, new MainHost.StateStub { CurrentSubjectId = _db.Me }, dialog,
            new MainHost.ShellStub(), ids, mix: false);
        Assert.True(w.Load());
        Field(w, "Название").Value = result;
        return w;
    }

    private static FieldEntry Field(MergeOperationViewModel w, string name)
        => w.Fields.Concat(w.OperationFields).First(f => f.Name == name);

    // ================= а) модель =================

    [Fact]
    public void а_Модель_и_схема()
    {
        Assert.Equal(new[] { "М↔П", "М↔О", "М↔Д" }, Factors.All.Select(f => f.Column));
        Assert.Equal(new[] { "К↔М", "К↔П", "К↔О", "К↔Д", "К↔К" }, Factors.Pairs.Select(f => f.Column));
        Assert.Same(Factors.QtyQty, Factors.PairBetween(Measures.Qty, Measures.Qty));
        Assert.Same(Factors.QtyMass, Factors.PairBetween(Measures.Mass, Measures.Qty));
        Assert.Null(Factors.PairBetween(Measures.Mass, Measures.Volume));
        Assert.Same(Factors.MassVolume, Factors.Kind(Measures.Volume, Measures.Mass));
        Assert.Null(Factors.Between(Measures.Qty, Measures.Mass));
        Assert.True(Factors.Convertible(Measures.Qty, Measures.Mass));
        Assert.False(Factors.Convertible(Measures.Sum, Measures.Qty));
        Assert.Null(FactorValues.Empty[Factors.QtyMass]);
        Assert.Throws<ArgumentException>(() => FactorValues.Empty.With(Factors.QtyMass, 1d));

        foreach (var table in new[] { "Справочник объектов", "Архив цен" })
        {
            var columns = _db.Repo.GetColumnNames(table);
            Assert.DoesNotContain("К↔М", columns);
            Assert.Contains("М↔О", columns);
        }

        using var conn = new OleDbConnection(_db.ConnectionString);
        conn.Open();
        var schema = DatabaseSchema.Read(conn);
        Assert.Contains(PairFactors.Table, schema.Keys);
        Assert.Contains(PairFactors.Archive, schema.Keys);
        Assert.Contains(PairFactors.Result, schema[PairFactors.Table]);
    }

    // ================= б) окно «Коэффициенты»: запись пары =================

    [Fact]
    public void б_Пара_обратное_направление_отказы_журнал_удаление()
    {
        Add("Мука", mass: 5d);
        Add("Пирожок", qty: 3);

        Assert.Null(_db.Repo.SavePairFactor(null, Factors.QtyMass, "Мука", "Пирожок", 20d));
        Assert.Equal(20d, _db.Repo.PairFactor("Мука", "Пирожок", Factors.QtyMass)!.Value, 6);
        Assert.Equal(0.05d, _db.Repo.PairFactor("Пирожок", "Мука", Factors.QtyMass)!.Value, 6);

        // Та же пара в обратном порядке – отказ; вид не по форматам – отказ; несуществующее название – отказ.
        Assert.NotNull(_db.Repo.SavePairFactor(null, Factors.QtyMass, "Пирожок", "Мука", 0.05d));
        Assert.NotNull(_db.Repo.SavePairFactor(null, Factors.QtyQty, "Мука", "Пирожок", 1d));
        Assert.NotNull(_db.Repo.SavePairFactor(null, Factors.QtyMass, "Мука", "Торт", 1d));
        Assert.NotNull(_db.Repo.SavePairFactor(null, Factors.QtyMass, "Мука", "Пирожок", 0d));

        var rows = _db.Repo.GetPairFactors(Factors.QtyMass);
        var row = Assert.Single(rows.Rows.Cast<DataRow>());
        Assert.Equal("Мука", row[PairFactors.Source]);
        Assert.Equal("Пирожок", row[PairFactors.Result]);

        // Правка значения – журнал растёт; удаление – пара пропадает, в журнале пустое значение.
        Assert.Null(_db.Repo.SavePairFactor((int)row[PairFactors.Id], Factors.QtyMass, "Мука", "Пирожок", 25d));
        Assert.Equal(25d, _db.Repo.PairFactor("Мука", "Пирожок", Factors.QtyMass)!.Value, 6);
        var id = (int)_db.Repo.GetPairFactors(Factors.QtyMass).Rows[0][PairFactors.Id];
        _db.Repo.DeletePairFactor(id);
        Assert.Null(_db.Repo.PairFactor("Мука", "Пирожок", Factors.QtyMass));
        var log = _db.Repo.GetPairFactorArchive(Factors.QtyMass).Rows.Cast<DataRow>().ToList();
        Assert.Equal(3, log.Count);
        Assert.Equal(DBNull.Value, log[^1][Factors.QtyMass.Column]);
        Assert.Empty(_db.Repo.GetPairFactorArchive(Factors.QtyQty).Rows);
    }

    // ================= б2) дробь «1/3» (решение пользователя, 13.10.2026) =================

    [Fact]
    public void б2_Коэффициент_дробью_одна_треть()
    {
        // Ввод: число до четырёх знаков либо дробь; дробь хранится точным частным.
        Assert.Null(FactorRule.Check("1/3"));
        Assert.Null(FactorRule.Check("2,5/7"));
        Assert.Null(FactorRule.Check("0,25"));
        Assert.NotNull(FactorRule.Check("0,33333"));   // пятый знак – запишите дробью
        Assert.NotNull(FactorRule.Check("1/0"));
        Assert.NotNull(FactorRule.Check("-1/3"));
        Assert.NotNull(FactorRule.Check("1/3/4"));
        Assert.NotNull(FactorRule.Check("треть"));
        Assert.Equal(1d / 3d, (double)FactorRule.ToValue("1/3"), 15);
        Assert.Equal(0.25d, (double)FactorRule.ToValue("0.25"), 15);
        Assert.Null(FactorRule.Validate("М↔О", "1/3"));

        // Показ: десятичное – как есть, 1/3 и 2/7 – дробью (правка без изменений не портит значение).
        Assert.Equal("1/3", FactorRule.Format(1d / 3d));
        Assert.Equal("2/7", FactorRule.Format(2d / 7d));
        Assert.Equal(0.25d.ToString("0.####", System.Globalization.CultureInfo.CurrentCulture), FactorRule.Format(0.25d));
        Assert.Equal("3", FactorRule.Format(3d));

        // Пара 1/3: обратное направление – ровно 3, без «3,0003».
        Add("Пирог", qty: 1);
        Add("Кусок пирога", qty: 1);
        FactorRule.TryParse("1/3", out var third, out var fraction);
        Assert.True(fraction);
        Assert.Null(_db.Repo.SavePairFactor(null, Factors.QtyQty, "Кусок пирога", "Пирог", third));
        Assert.Equal(3d, _db.Repo.PairFactor("Пирог", "Кусок пирога", Factors.QtyQty)!.Value, 12);
        var row = _db.Repo.GetPairFactors(Factors.QtyQty).Rows[0];
        Assert.Equal("1/3", FactorRule.Format((double)row[Factors.QtyQty.Column]));
    }

    // ================= в) «Собрать» штучного итога =================

    /// <summary>
    /// Одноимённые кучи (коэффициенты пар – только у одноимённых исходных, решение пользователя, 22.10.2026): «Разделить»/«Разрезать»
    /// на части одного названия (части одной операции между собой не соединяются).
    /// </summary>
    private int[] Heaps(string name, int? qtyA, int? qtyB, double? massA = null, double? massB = null)
    {
        var heap = Add(name, qty: qtyA + qtyB, mass: massA + massB);
        var m = Moment();
        _db.Repo.SplitObjectElementary(heap, new[] { new SplitPartInput(name, qtyA, massA, null), new SplitPartInput(name, qtyB, massB, null) },
            m, m, null, NoValues, NoValues, NoValues, byCount: qtyA is not null);
        return _db.Repo.FindCurrentObjectsByName(_db.Me, name).ToArray();
    }

    [Fact]
    public void в_Собрать_штучный_итог_пишет_пары_и_предлагает_по_ним()
    {
        var dialog = new MainHost.DialogStub();

        // 1 кг муки из двух куч (0,5 + 0,5) → 2 пирожка: «К↔М» «Мука → Пирожок» = 2.
        var flour = Heaps("Мука", null, null, 0.5d, 0.5d);
        Assert.Equal(2, flour.Length);
        var w = OpenMerge(dialog, "Пирожок", flour);
        Field(w, "Количество").Value = "2";
        Assert.True(w.TryCommit(), string.Join("; ", dialog.Messages));
        Assert.Empty(dialog.Questions);   // новые пары – без вопроса
        Assert.Equal(2d, _db.Repo.PairFactor("Мука", "Пирожок", Factors.QtyMass)!.Value, 6);
        Assert.Equal(0.5d, _db.Repo.PairFactor("Пирожок", "Мука", Factors.QtyMass)!.Value, 6);

        // Вторая сборка: 2 кг → по паре 4 пирожка.
        var more = Heaps("Мука", null, null, 1d, 1d);
        var w2 = OpenMerge(dialog, "Пирожок", more);
        Assert.Equal("4", Field(w2, "Количество").Value);

        // Мука с яйцами в торт – пар нет (решение пользователя, 22.10.2026): 1 кг муки, собранный с яйцами, – не «1 торт».
        var eggs = Add("Яйца", qty: 6);
        var w3 = OpenMerge(dialog, "Торт", more[0], eggs);
        w3.BeforeRows.First(r => r.ObjectId == eggs).QtyField.Value = "2";
        Field(w3, "Количество").Value = "1";
        Assert.True(w3.TryCommit(), string.Join("; ", dialog.Messages));
        Assert.Null(_db.Repo.PairFactor("Мука", "Торт", Factors.QtyMass));
        Assert.Null(_db.Repo.PairFactor("Яйца", "Торт", Factors.QtyQty));
    }

    [Fact]
    public void в_Изменённая_пара_переписывается_по_вопросу()
    {
        var flour = Heaps("Мука", null, null, 1d, 1d);
        CatalogRef("Пирожок");   // название заведено заранее, формат не известен – пара любого подходящего вида
        Assert.Null(_db.Repo.SavePairFactor(null, Factors.QtyMass, "Мука", "Пирожок", 2d));
        var dialog = new MainHost.DialogStub { Answer = false };

        var w = OpenMerge(dialog, "Пирожок", flour);
        Assert.Equal("4", Field(w, "Количество").Value);
        Field(w, "Количество").Value = "3";

        Assert.False(w.TryCommit());   // «Нет» – не записано
        Assert.Contains(dialog.Questions, q => q.Contains("«Мука» → «Пирожок»"));
        Assert.Equal(2d, _db.Repo.PairFactor("Мука", "Пирожок", Factors.QtyMass)!.Value, 6);

        dialog.Answer = true;
        Assert.True(w.TryCommit(), string.Join("; ", dialog.Messages));
        Assert.Equal(1.5d, _db.Repo.PairFactor("Мука", "Пирожок", Factors.QtyMass)!.Value, 6);
    }

    /// <summary>
    /// ТЕСТ 447 (решение пользователя, 22.10.2026): К↔К при «Собрать» – только у одноимённых исходных. Две кучи стульев по стулу в
    /// «Мебельный набор» – стул – половина набора (0,5), следующая сборка четырёх стульев предлагает два набора; стол и стул в
    /// «Мебельный гарнитур» – пар К↔К нет (они не половины гарнитура).
    /// </summary>
    [Fact]
    public void в_Тест438_КК_только_у_одноимённых()
    {
        var dialog = new MainHost.DialogStub();
        var two = Heaps("Стул", 1, 1);
        Assert.Equal(2, two.Length);
        var w = OpenMerge(dialog, "Мебельный набор", two);
        Field(w, "Количество").Value = "1";
        Assert.True(w.TryCommit(), string.Join("; ", dialog.Messages));
        Assert.Equal(0.5d, _db.Repo.PairFactor("Стул", "Мебельный набор", Factors.QtyQty)!.Value, 6);

        var four = Heaps("Стул", 2, 2);
        var w2 = OpenMerge(dialog, "Мебельный набор", four);
        Assert.Equal("2", Field(w2, "Количество").Value);   // по паре: 4 × 0,5

        var table = Add("Стол", qty: 1);
        var w3 = OpenMerge(dialog, "Мебельный гарнитур", table, four[0]);
        Field(w3, "Количество").Value = "1";
        Assert.True(w3.TryCommit(), string.Join("; ", dialog.Messages));
        Assert.Null(_db.Repo.PairFactor("Стол", "Мебельный гарнитур", Factors.QtyQty));
        Assert.Null(_db.Repo.PairFactor("Стул", "Мебельный гарнитур", Factors.QtyQty));
    }

    /// <summary>
    /// ТЕСТ 448 (решение пользователя, 22.10.2026): коэффициенты определяются и пишутся только при пользовательском названии итога –
    /// название, предложенное окном («Стул-Стул», «… расплавленный», «…, часть 1»), коэффициентов не даёт.
    /// </summary>
    [Fact]
    public void в_Тест439_коэффициенты_только_при_пользовательском_названии()
    {
        var dialog = new MainHost.DialogStub();

        // «Собрать» под предложенным названием – пары нет.
        var two = Heaps("Стул", 1, 1);
        var w = new MergeOperationViewModel(_db.Repo, new MainHost.StateStub { CurrentSubjectId = _db.Me }, dialog,
            new MainHost.ShellStub(), two, mix: false);
        Assert.True(w.Load());
        var auto = Field(w, "Название").Value!.Trim();
        _out.WriteLine("Собрать: " + auto);
        Field(w, "Количество").Value = "1";
        Assert.True(w.TryCommit(), string.Join("; ", dialog.Messages));
        Assert.Null(_db.Repo.PairFactor("Стул", auto, Factors.QtyQty));

        // «Расплавить» (сплавление единиц) под предложенным названием – коэффициента нет; под своим – есть.
        Assert.False(MeltWritesPair(dialog, "Яблоко А", rename: null));
        Assert.True(MeltWritesPair(dialog, "Яблоко Б", rename: "Пюре Т439"));

        // «Разрезать» весового на штучную часть: под предложенным названием – пары нет, под своим – есть.
        Assert.False(CutWritesPair(dialog, "Брус А", rename: null));
        Assert.True(CutWritesPair(dialog, "Брус Б", rename: "Опилки Т439"));
    }

    /// <summary>Сплавление единиц штучного в массу: пишется ли пара «исходное → итог».</summary>
    private bool MeltWritesPair(MainHost.DialogStub dialog, string name, string? rename)
    {
        var apples = Add(name, qty: 2);
        var w = new RemeltOperationViewModel(_db.Repo, new MainHost.StateStub { CurrentSubjectId = _db.Me }, dialog,
            new MainHost.ShellStub(), apples, meltUnits: true);
        Assert.True(w.Load(), string.Join("; ", dialog.Messages));
        var row = w.AfterRows[0];
        if (rename is not null)
        {
            row.NameField.Value = rename;
        }

        foreach (var m in Measures.All.Where(m => m != Measures.Mass))
        {
            row.FieldOf(m).Value = string.Empty;
        }

        row.FieldOf(Measures.Mass).Value = "0,4";
        var result = row.NameField.Value!.Trim();
        _out.WriteLine("Расплавить: " + result);
        Assert.True(w.TryCommit(), string.Join("; ", dialog.Messages));
        return _db.Repo.PairFactor(name, result, Factors.QtyMass) is not null;
    }

    /// <summary>«Разрезать» весового (5 кг): остаток – сам брус 3 кг, одна новая часть – 4 шт.; пишется ли пара «брус → часть».</summary>
    private bool CutWritesPair(MainHost.DialogStub dialog, string name, string? rename)
    {
        var plank = Add(name, mass: 5d);
        var w = new SplitOperationViewModel(_db.Repo, new MainHost.StateStub { CurrentSubjectId = _db.Me }, dialog,
            new MainHost.ShellStub(), plank);
        Assert.True(w.Load(), string.Join("; ", dialog.Messages));
        var rest = w.Parts[0];
        var part = w.Parts[1];
        rest.NameField.Value = name;
        if (rename is not null)
        {
            part.NameField.Value = rename;
        }

        part.FieldOf(Measures.Mass).Value = string.Empty;
        part.QtyField.Value = "4";
        rest.FieldOf(Measures.Mass).Value = "3";   // последним: остаток пересчитывается при правке части
        var partName = part.NameField.Value!.Trim();
        _out.WriteLine("Разрезать: " + partName);
        Assert.True(w.TryCommit(), string.Join("; ", dialog.Messages));
        return _db.Repo.PairFactor(name, partName, Factors.QtyMass) is not null;
    }

    // ================= г) «Изменить» со сменой формата =================

    [Fact]
    public void г_Изменить_штучный_в_весовой_пишет_пару()
    {
        var bolts = Add("Болт", qty: 10);
        var dialog = new MainHost.DialogStub();
        var w = new ModifyOperationViewModel(_db.Repo, new MainHost.StateStub { CurrentSubjectId = _db.Me }, dialog,
            new MainHost.ShellStub(), new[] { bolts });
        Assert.True(w.Load());
        var after = w.AfterRows[0];
        after.NameField.Value = "Лом болтов";
        after.QtyField.Value = string.Empty;
        after.FieldOf(Measures.Mass).Value = "2";

        var ok = w.TryCommit();
        foreach (var m in dialog.Messages) _out.WriteLine("сообщение: " + m);
        Assert.True(ok);
        Assert.Equal(0.2d, _db.Repo.PairFactor("Болт", "Лом болтов", Factors.QtyMass)!.Value, 6);
        Assert.Null(_db.Repo.FactorsOfName("Болт")?[Factors.QtyMass]);
    }

    // ================= д) отмена и удаление названия =================

    [Fact]
    public void д_Отмена_снимает_пару_удаление_названия_удаляет_пары()
    {
        var dialog = new MainHost.DialogStub();
        var w = OpenMerge(dialog, "Торт", Heaps("Мука", null, null, 0.5d, 0.5d));   // пары – только у одноимённых (22.10.2026)
        Field(w, "Количество").Value = "1";
        Assert.True(w.TryCommit(), string.Join("; ", dialog.Messages));
        Assert.NotNull(_db.Repo.PairFactor("Мука", "Торт", Factors.QtyMass));

        var block = Convert.ToInt32(Scalar("SELECT MAX([ID]) FROM [Операционные блоки]"));
        var op = Convert.ToInt32(Scalar("SELECT TOP 1 [ID] FROM [Операции] WHERE [Блок] = ? AND [Создание] = 0 ORDER BY [ID]", block));
        _db.Repo.UndoOperation(op, null, NoValues, AppClock.Now);
        Assert.Null(_db.Repo.PairFactor("Мука", "Торт", Factors.QtyMass));
        Assert.Null(_db.Repo.PairFactor("Яйца", "Торт", Factors.QtyQty));

        Assert.Null(_db.Repo.SavePairFactor(null, Factors.QtyMass, "Мука", "Торт", 0.5d));
        _db.Repo.DeletePairFactorsOfName(CatalogRef("Торт"));
        Assert.Null(_db.Repo.PairFactor("Мука", "Торт", Factors.QtyMass));
        Assert.Empty(_db.Repo.GetPairFactorArchive(Factors.QtyMass).Rows);
    }

    // ================= е) ярлыки =================

    [Fact]
    public void е_Ярлыки_Коэффициентов_и_Архива()
    {
        var objects = new ObjectsRefViewModel(Microsoft.Extensions.Options.Options.Create(_db.DbOptions), _db.Repo,
            new MainHost.DialogStub(), new MainHost.ShellStub());
        Assert.Null(objects.PairTabs);
        Assert.True(objects.ShowsMainTab);

        var prices = objects.CreatePriceView();
        Assert.Equal(new[] { "Основные", "К↔М", "К↔П", "К↔О", "К↔Д", "К↔К" }, prices.PairTabHeaders);
        Add("Мука", mass: 1d);
        Add("Пирожок", qty: 1);
        Assert.Null(_db.Repo.SavePairFactor(null, Factors.QtyMass, "Мука", "Пирожок", 20d));
        // Значки правки и поиск – над ярлыками, для открытой таблицы (решение пользователя, 13.10.2026).
        Assert.False(prices.CanAddShown);   // «Основные»: записи названий здесь не заводятся
        Assert.True(prices.ShowRevalueShown);
        // СТАНДАРТ: невыполнимая команда – притушена. Без выделенной записи «Изменить», «Удалить», «Переоценить» – нет.
        prices.Load();
        prices.SelectedRow = null;
        Assert.False(prices.CanEditShown || prices.CanDeleteShown || prices.CanRevalueShown);
        prices.SelectedRow = prices.View!.Cast<DataRowView>().First();
        Assert.True(prices.CanEditShown && prices.CanRevalueShown);
        prices.PairTabIndex = 1;
        Assert.False(prices.ShowsMainTab);
        Assert.Same(prices.PairTabs![0], prices.SelectedPairTab);
        Assert.Single(prices.SelectedPairTab!.View!.Cast<DataRowView>());
        Assert.True(prices.CanAddShown);
        Assert.False(prices.CanEditShown || prices.CanDeleteShown);   // пара не выделена
        prices.SelectedPairTab.Selected = prices.SelectedPairTab.View!.Cast<DataRowView>().First();
        Assert.True(prices.CanAddShown && prices.CanEditShown && prices.CanDeleteShown);
        Assert.False(prices.ShowRevalueShown);
        prices.SearchText = "пирож";
        Assert.Single(prices.SelectedPairTab.View!.Cast<DataRowView>());
        prices.SearchText = "сахар";
        Assert.Empty(prices.SelectedPairTab.View!.Cast<DataRowView>());
        prices.PairTabIndex = 2;   // новый ярлык получает ту же строку поиска
        prices.PairTabIndex = 1;
        Assert.Empty(prices.SelectedPairTab!.View!.Cast<DataRowView>());
        prices.SearchText = string.Empty;
        Assert.Single(prices.SelectedPairTab.View!.Cast<DataRowView>());

        var archive = PriceArchiveViewModel.Create(_db.Repo, new MainHost.DialogStub(), new MainHost.ShellStub(), 2);
        Assert.Equal(5, archive.PairTabs.Count);
        Assert.All(archive.PairTabs, t => Assert.True(t.IsArchive));
        archive.PairTabIndex = 1;
        Assert.Single(archive.SelectedPairTab!.View!.Cast<DataRowView>());
        // Журнал пар правится, как «Архив цен» (решение пользователя, 13.10.2026).
        Assert.True(archive.CanAddShown);
        archive.SelectedPairTab.Selected = archive.SelectedPairTab.View!.Cast<DataRowView>().First();
        Assert.True(archive.CanEditShown && archive.CanDeleteShown);
    }

    [Fact]
    public void е4_Журнал_пар_правится_как_архив_цен_действующие_пары_не_меняются()
    {
        Add("Мука", mass: 1d);
        Add("Пирожок", qty: 1);
        Assert.Null(_db.Repo.SavePairFactor(null, Factors.QtyMass, "Мука", "Пирожок", 20d));
        var log = _db.Repo.GetPairFactorArchive(Factors.QtyMass);
        var first = Assert.Single(log.Rows.Cast<DataRow>());
        var moment = (DateTime)first[PairFactors.Moment];

        // Новая строка – текущим моментом, пустое значение допустимо («пара удалена»); вид и названия проверяются.
        Assert.Null(_db.Repo.SavePairArchiveRow(null, Factors.QtyMass, "Пирожок", "Мука", null));
        Assert.NotNull(_db.Repo.SavePairArchiveRow(null, Factors.QtyQty, "Мука", "Пирожок", 1d));
        Assert.NotNull(_db.Repo.SavePairArchiveRow(null, Factors.QtyMass, "Мука", "Торт", 1d));
        Assert.Equal(2, _db.Repo.GetPairFactorArchive(Factors.QtyMass).Rows.Count);

        // Правка – момент прежний, значение новое; действующая пара не меняется.
        Assert.Null(_db.Repo.SavePairArchiveRow((int)first[PairFactors.Id], Factors.QtyMass, "Мука", "Пирожок", 25d));
        var edited = _db.Repo.GetPairFactorArchive(Factors.QtyMass).Rows.Cast<DataRow>()
            .Single(r => (int)r[PairFactors.Id] == (int)first[PairFactors.Id]);
        Assert.Equal(25d, (double)edited[Factors.QtyMass.Column], 6);
        Assert.Equal(moment, (DateTime)edited[PairFactors.Moment]);
        Assert.Equal(20d, _db.Repo.PairFactor("Мука", "Пирожок", Factors.QtyMass)!.Value, 6);

        // Удаление строки журнала – пара на месте.
        _db.Repo.DeletePairArchiveRow((int)first[PairFactors.Id]);
        Assert.Single(_db.Repo.GetPairFactorArchive(Factors.QtyMass).Rows);
        Assert.Equal(20d, _db.Repo.PairFactor("Мука", "Пирожок", Factors.QtyMass)!.Value, 6);
    }

    [Fact]
    public void е2_Разметка_значки_и_поиск_над_ярлыками()
    {
        Add("Мука", mass: 1d);
        Add("Пирожок", qty: 1);
        Assert.Null(_db.Repo.SavePairFactor(null, Factors.QtyMass, "Мука", "Пирожок", 20d));
        UiThread.Run(() =>
        {
            var objects = new ObjectsRefViewModel(Microsoft.Extensions.Options.Options.Create(_db.DbOptions), _db.Repo,
                new MainHost.DialogStub(), new MainHost.ShellStub());
            var prices = objects.CreatePriceView();
            prices.Load();
            var view = new AL.Views.ReferenceTableView { DataContext = prices };
            var window = new System.Windows.Window { Content = view, Width = 1200, Height = 800, ShowActivated = false,
                WindowStartupLocation = System.Windows.WindowStartupLocation.Manual, Left = -10000, Top = -10000 };
            window.Show();
            UiThread.DoEvents();
            try
            {
                var strip = UiThread.Find<System.Windows.Controls.TabControl>(view).First(t => t.IsVisible && t.Items.Count == 6);
                var add = UiThread.Find<System.Windows.Controls.Button>(view)
                    .First(b => (b.ToolTip as string) == Lang.T("Добавить запись") && b.IsVisible);
                var search = UiThread.Find<System.Windows.Controls.TextBox>(view)
                    .First(t => t.IsVisible && t.Style == (System.Windows.Style)view.FindResource("SearchBox"));
                double Y(System.Windows.FrameworkElement e) => e.TranslatePoint(new System.Windows.Point(0, 0), view).Y;
                Assert.True(Y(add) < Y(strip) && Y(search) < Y(strip), "значки и поиск – над ярлыками");
                Assert.False(add.IsEnabled);   // «Основные»: названия здесь не заводятся

                strip.SelectedIndex = 1;
                UiThread.DoEvents();
                Assert.True(add.IsEnabled);
                Assert.True(add.IsVisible && search.IsVisible);
                Assert.Contains(UiThread.Find<AL.Views.PairFactorsPanel>(view), p => p.IsVisible);

                // Нижняя панель на ярлыке пары (13.10.2026): «Архив цен», переключатель и навигация – для таблицы пар.
                Assert.Contains(UiThread.Find<System.Windows.Controls.Button>(view),
                    b => b.IsVisible && (b.Content as string) == Lang.T("Архив цен и коэффициентов"));
                var mode = UiThread.Find<AL.Views.ViewModeBox>(view).Single(b => b.IsVisible);
                Assert.Same(prices.SelectedPairTab, mode.DataContext);
                var next = UiThread.Find<System.Windows.Controls.Button>(view)
                    .Single(b => b.IsVisible && (b.ToolTip as string) == Lang.T("Следующая запись"));
                Assert.Same(prices.SelectedPairTab, next.DataContext);
                Assert.Equal("0 / 1", prices.SelectedPairTab!.RecordPosition);
                prices.SelectedPairTab.LastRecordCommand.Execute(null);
                Assert.Equal("1 / 1", prices.SelectedPairTab.RecordPosition);
                prices.SelectedPairTab.IsFormMode = true;
                UiThread.DoEvents();
                Assert.Equal(3, prices.SelectedPairTab.FormRows.Count);
                Assert.Equal("Мука", prices.SelectedPairTab.FormRows[0].Value);

                // Пояснения под таблицей пар больше нет.
                Assert.DoesNotContain(UiThread.Find<System.Windows.Controls.TextBlock>(view),
                    t => t.IsVisible && (t.Text ?? string.Empty).Contains("обратное число"));
            }
            finally
            {
                window.Close();
            }
        });
    }

    [Fact]
    public void е3_Архив_на_ярлыке_пары_Назад_и_операция()
    {
        var dialog = new MainHost.DialogStub();
        var w = OpenMerge(dialog, "Пирожок", Heaps("Мука", null, null, 1d, 2d));   // пары – только у одноимённых (22.10.2026)
        Field(w, "Количество").Value = "6";
        Assert.True(w.TryCommit(), string.Join("; ", dialog.Messages));

        UiThread.Run(() =>
        {
            var archive = PriceArchiveViewModel.Create(_db.Repo, new MainHost.DialogStub(), new MainHost.ShellStub(), 2);
            archive.Load();
            archive.PairTabIndex = 1;   // К↔М (К↔К у разноимённых не пишется, 22.10.2026)
            var view = new AL.Views.ReferenceTableView { DataContext = archive };
            var window = new System.Windows.Window { Content = view, Width = 1200, Height = 800, ShowActivated = false,
                WindowStartupLocation = System.Windows.WindowStartupLocation.Manual, Left = -10000, Top = -10000 };
            window.Show();
            UiThread.DoEvents();
            try
            {
                Assert.Contains(UiThread.Find<System.Windows.Controls.Button>(view),
                    b => b.IsVisible && (b.Content as string) == Lang.T("Назад"));
                var row = Assert.Single(archive.SelectedPairTab!.View!.Cast<DataRowView>());
                archive.SelectedPairTab.Selected = row;
                Assert.True(archive.SelectedPairTab.HasBlock);   // строка записана операцией – к ней ведёт «Посмотреть операцию»
                Assert.Contains(UiThread.Find<System.Windows.Controls.Button>(view),
                    b => b.IsVisible && b.IsEnabled && (b.ToolTip as string) == Lang.T("Посмотреть операцию"));
            }
            finally
            {
                window.Close();
            }
        });
    }
    /// <summary>
    /// ТЕСТ 449 (решения пользователя, 22.10.2026): «Изменить» с переименованием в том же формате. а) Два стула → один «Мебельный
    /// набор»: оба вошли в набор (излишек не удаляется – служебного «Удалить» в блоке нет, Труд целиком), «К↔К» «Стул → Мебельный
    /// набор» = 0,5; б) простое переименование (то же число) – «К↔К» = 1; в) без смены названия уменьшение – по-прежнему удаление
    /// излишка; г) весовой переименован – коэффициенты названия исходного копируются новому, своё значение нового остаётся.
    /// </summary>
    [Fact]
    public void ж_Тест440_Изменить_переименование_превращает_и_пишет_коэффициенты()
    {
        var dialog = new MainHost.DialogStub();
        int LastBlockOps(int number) => Convert.ToInt32(Scalar(
            "SELECT COUNT(*) FROM [Операции] WHERE [Блок] = (SELECT MAX([ID]) FROM [Операционные блоки]) AND [Номер операции] = ?", number));
        void Modify(int id, string name, Measure m, string value)
        {
            var w = new ModifyOperationViewModel(_db.Repo, new MainHost.StateStub { CurrentSubjectId = _db.Me }, dialog,
                new MainHost.ShellStub(), new[] { id });
            Assert.True(w.Load(), string.Join("; ", dialog.Messages));
            var after = w.AfterRows.Single();
            after.NameField.Value = name;
            after.FieldOf(m).Value = value;
            Assert.True(w.TryCommit(), string.Join("; ", dialog.Messages));
        }

        // а) 2 стула с Трудом 6 → 1 «Мебельный набор».
        var moment = Moment();
        _db.Repo.AddObjectsWithMerge(_db.Me, null, moment,
            new[] { new ObjectAddData(CatalogRef("Стул"), moment, 2, null, null, WorkTime: 6d) }, NoValues, NoValues);
        var chairs = _db.Repo.FindCurrentObjectByCatalog(_db.Me, CatalogRef("Стул"), allowNegative: true)!.Value;
        Modify(chairs, "Мебельный набор", Measures.Qty, "1");
        Assert.Equal(0, LastBlockOps(14));                                  // ни один стул не удалён
        Assert.Empty(_db.Repo.FindCurrentObjectsByName(_db.Me, "Стул"));
        var set = _db.Repo.FindCurrentObjectsByName(_db.Me, "Мебельный набор").Single();
        Assert.Equal(6d, _db.Repo.GetLabors(new[] { set })[set].Work, 4);   // Труд обоих стульев
        Assert.Equal(0.5d, _db.Repo.PairFactor("Стул", "Мебельный набор", Factors.QtyQty)!.Value, 6);

        // б) Простое переименование – «К↔К» = 1.
        var stool = Add("Табурет", qty: 3);
        Modify(stool, "Табурет кухонный", Measures.Qty, "3");
        Assert.Equal(1d, _db.Repo.PairFactor("Табурет", "Табурет кухонный", Factors.QtyQty)!.Value, 6);

        // б2) Увеличение с переименованием – тоже превращение, без служебного «Добавить»: один брусок → две «Скамьи», «К↔К» = 2.
        var bar = Add("Брусок", qty: 1);
        Modify(bar, "Скамья", Measures.Qty, "2");
        Assert.Equal(0, LastBlockOps(1));
        Assert.Equal(2, _db.Repo.GetObjectsInfo(_db.Repo.FindCurrentObjectsByName(_db.Me, "Скамья").ToList()).Single().Amounts.Qty);
        Assert.Equal(2d, _db.Repo.PairFactor("Брусок", "Скамья", Factors.QtyQty)!.Value, 6);

        // в) Без смены названия – излишек удаляется, пары нет.
        var stools = _db.Repo.FindCurrentObjectsByName(_db.Me, "Табурет кухонный").Single();
        Modify(stools, "Табурет кухонный", Measures.Qty, "2");
        Assert.Equal(1, LastBlockOps(14));

        // г) Весовой: коэффициенты названия копируются новому; своё значение нового остаётся.
        var flour = Add("Мука", mass: 5d);
        Assert.True(_db.Repo.SetNameFactor("Мука", Factors.MassVolume, 1.6d));
        Assert.True(_db.Repo.SetNameFactor("Мука", Factors.MassArea, 0.2d));
        Add("Мука высшая", mass: 1d);
        Assert.True(_db.Repo.SetNameFactor("Мука высшая", Factors.MassArea, 0.3d));
        Modify(flour, "Мука высшая", Measures.Mass, "5");
        var copied = _db.Repo.FactorsOfName("Мука высшая")!.Value;
        Assert.Equal(1.6d, copied[Factors.MassVolume]!.Value, 6);
        Assert.Equal(0.3d, copied[Factors.MassArea]!.Value, 6);
    }
}
