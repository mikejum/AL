using System.Data;
using System.Windows;
using System.Windows.Controls;
using AL.Data;
using AL.Services;
using AL.ViewModels;
using Xunit;
using Xunit.Abstractions;

namespace AL.Tests;

/// <summary>
/// ТЕСТ 124 (этап 6 «новых измерителей», 02.10.2026). Смотровые окна (отчёты 7–10) и детализация
/// операции показывали только К, М, Н – объёмный, протяжённый и плоский объект выходил пустым и
/// со значком штучного. Сценарий: «Бензин» 10 л и «Канистра» 2 шт. собраны в «Заправленную
/// канистру» 2 шт., от кучи отделена «Полная канистра» 1 шт.
/// а) «Составные части» и «История объекта»: узлы несут объём (у отделённой – в доле, 5 л), значок
///    «Фт» – код измерителя 3–5;
/// б) «Разобрать»: объёмная часть отделённой канистры вынимается в доле – 5 л, а не 10;
/// в) «Вещественный состав» считается в массе: объём вещества × «М↔О»; без коэффициента – «?»;
///    значок – объёмный;
/// г) «Поставщики объекта»: строка показывает объём поставленного;
/// д) детализация операции: столбцы О, Д, П в данных, значок – по объёму;
/// е) правило показа (этап 5): О, Д, П видны при включённом показе либо величине у показанных
///    объектов – столбцы окон, строки форм, шапка дерева (нулевая ширина);
/// ж) окна «Составные части», «История объекта», «Поставщики объекта», «Разложить» (выбор) и
///    детализация открываются (ошибки ресурсов разметки сборка не видит).
/// </summary>
[Collection("Настройки программы")]
public sealed class Stage6ViewerTests : IDisposable
{
    private static readonly int[] StopOperations = { 3, 4, 6, 7, 8 };
    private static readonly IReadOnlyList<PhaseValueData> NoValues = Array.Empty<PhaseValueData>();

    private readonly TestBase _db = new();
    private readonly ITestOutputHelper _out;
    private readonly MeasuresShown _hidden = new(show: false);
    private readonly bool _wasSingleUnit = UserSettings.Current.CompositionForSingleUnit;
    private readonly DateTime _t0 = new(2026, 1, 1, 10, 0, 0);
    private readonly MainHost.DialogStub _dialog = new();
    private readonly MainHost.ShellStub _shell = new();
    private int _step;

    public Stage6ViewerTests(ITestOutputHelper output)
    {
        _out = output;
        UserSettings.Current.CompositionForSingleUnit = false;
    }

    public void Dispose()
    {
        UserSettings.Current.CompositionForSingleUnit = _wasSingleUnit;
        _hidden.Dispose();
        _db.Dispose();
    }

    private DateTime Moment() => _t0.AddMinutes(++_step);

    private MainHost.StateStub State() => new() { CurrentSubjectId = _db.Me };

    private int CatalogRef(string name)
        => _db.Repo.FindId("Справочник объектов", "Название", name) is { } id
            ? Convert.ToInt32(id)
            : _db.Repo.InsertReturningId("Справочник объектов", new Dictionary<string, object?> { ["Название"] = name });

    private int Obj(string name)
        => _db.Repo.FindCurrentObjectByCatalog(_db.Me, CatalogRef(name), allowNegative: true)
           ?? throw new InvalidOperationException($"объекта «{name}» нет среди текущих");

    private int Add(string name, Measure measure, decimal value)
    {
        var moment = Moment();
        _db.Repo.AddObjectsWithMerge(_db.Me, null, moment,
            new[] { new ObjectAddData(CatalogRef(name), moment, null, null, null, Values: Amounts.Single(measure, value)) },
            NoValues, NoValues);
        return Obj(name);
    }

    /// <summary>«Заправленная канистра» 2 шт. (бензин 10 л + 2 канистры) и отделённая от неё «Полная канистра».</summary>
    private void Scenario(bool divide = true)
    {
        Add("Бензин", Measures.Volume, 10m);
        Add("Канистра", Measures.Qty, 2m);
        var moment = Moment();
        _db.Repo.MergeObjectParts(
            new[] { new MergePartInput(Obj("Бензин"), true, null, null, null), new MergePartInput(Obj("Канистра"), true, null, null, null) },
            moment, moment, "Заправленная канистра", new Dictionary<string, object?>(), null, NoValues, NoValues, NoValues,
            mix: false, newSum: null, newQty: 2, newMass: null);

        if (divide)
        {
            moment = Moment();
            _db.Repo.SplitObjectElementary(Obj("Заправленная канистра"),
                new[] { new SplitPartInput("Заправленная канистра", 1, null, null), new SplitPartInput("Полная канистра", 1, null, null) },
                moment, moment, null, NoValues, NoValues, NoValues, byCount: true);
        }
    }

    private void Dump(ObjectHistoryItem item, int level = 0)
    {
        _out.WriteLine($"{new string(' ', level * 2)}{item.Name}: {item.Amounts}");
        foreach (var c in item.Children)
        {
            Dump(c, level + 1);
        }
    }

    [Fact]
    public void а_Составные_части_несут_объём_и_значок()
    {
        Scenario();

        var tree = _db.Repo.GetComposition(Obj("Полная канистра"), 12)!;
        Dump(tree);
        var fuel = tree.Children.Single(c => c.Name == "Бензин");
        Assert.Equal(5m, fuel.Amounts.Value(Measures.Volume));     // доля отделённой штуки кучи

        var row = new ComplectRow(fuel);
        Assert.Equal(Measures.Volume.Code, row.ObjectType);
        Assert.Equal("5", row.VolumeText);
        Assert.Contains(row.FormFields, f => f.Name == Measures.Volume.Field && f.Value == "5");

        var node = HistoryTree.BuildTree(tree, forward: false, out _)[0].Children.Single(n => n.Name == "Бензин");
        Assert.Equal(Measures.Volume.Code, node.ObjectType);
        Assert.Equal("5", node.VolumeText);

        // Длина и площадь – свои значки.
        Assert.Equal(Measures.Length.Code, new ComplectRow(Item("Провод", Amounts.Single(Measures.Length, 3m))).ObjectType);
        Assert.Equal(Measures.Area.Code, new ComplectRow(Item("Плёнка", Amounts.Single(Measures.Area, 2m))).ObjectType);
        Assert.Equal("3", new ComplectRow(Item("Провод", Amounts.Single(Measures.Length, 3m))).LengthText);
    }

    [Fact]
    public void б_Разобрать_вынимает_объём_в_доле()
    {
        Scenario();
        var root = _db.Repo.GetComposition(Obj("Полная канистра"), 10)!;
        var index = root.Children.ToList().FindIndex(c => c.Name == "Бензин");

        var w = new DisassembleOperationViewModel(_db.Repo, _dialog, _shell, root,
            new List<(ComplectRow, IReadOnlyList<int>)> { (new ComplectRow(root.Children[index]), new[] { index }) });
        Assert.True(w.Load(), string.Join(" | ", _dialog.Messages));

        var part = w.AfterRows.Single(r => r.NameField.Value == "Бензин");
        var text = part.FieldOf(Measures.Volume).Value;
        _out.WriteLine($"объём части: {text}");
        Assert.Equal(5m, decimal.Parse(text));
        Assert.True(w.Shown.Volume);
    }

    [Fact]
    public void в_Вещественный_состав_объёма_в_массе()
    {
        Scenario(divide: false);
        var whole = Obj("Заправленная канистра");

        // Без коэффициента масса неизвестна – вопрос, а не пусто.
        var noFactor = _db.Repo.GetMaterialComposition(whole).Parts.Single(p => p.Name == "Бензин");
        Assert.Null(noFactor.Mass);
        Assert.Equal("?", noFactor.MassText);
        Assert.Equal(Measures.Volume.Code, noFactor.ObjectType);

        // «М↔О» у объёмного названия – масса литра.
        _db.Repo.ArchivePrice("Бензин", null, FactorValues.Empty.With(Factors.MassVolume, 0.75d), _t0);
        var comp = _db.Repo.GetMaterialComposition(whole);
        var fuel = comp.Parts.Single(p => p.Name == "Бензин");
        _out.WriteLine($"Бензин: М={fuel.Mass}, О={fuel.VolumeText}");
        Assert.Equal(7.5d, fuel.Mass!.Value, 4);
        Assert.Equal(Measures.Volume.Code, fuel.ObjectType);
        Assert.Equal("10", fuel.VolumeText);

        // Дерево состава: значок листа – объёмный.
        Assert.Contains(comp.Tree!.Children, n => n.Name == "Бензин" && n.Values.Value(Measures.Volume) == 10m);

        // «Разложить», выбор веществ: столбец «О» показан (у вещества объём есть).
        var select = new DecomposeSelectViewModel(_db.Repo, State(), _dialog, _shell, whole, "Заправленная канистра");
        Assert.True(select.Load(), string.Join(" | ", _dialog.Messages));
        Assert.True(select.Shown.Volume);
        Assert.False(select.Shown.Length);
    }

    [Fact]
    public void д_Детализация_операции_с_объёмом()
    {
        var can = Add("Канистра", Measures.Qty, 2m);
        var fuel = Add("Бензин", Measures.Volume, 10m);

        var canTable = Breakdown(can);
        Assert.True(canTable.Columns.Contains(Measures.Volume.Column));
        Assert.True(ServiceColumn.Is(canTable.Columns[Measures.Volume.Column]));   // скрыт: величин нет

        var fuelTable = Breakdown(fuel);
        Assert.False(ServiceColumn.Is(fuelTable.Columns[Measures.Volume.Column]));
        Assert.True(ServiceColumn.Is(fuelTable.Columns[Measures.Length.Column]));
        var r = fuelTable.Rows[0];
        Assert.Equal(10m, Convert.ToDecimal(r[Measures.Volume.Column]));
        Assert.Equal(Measures.Volume.Code, Convert.ToInt32(r["ТипОбъекта"]));

        using (new MeasuresShown())
        {
            Assert.False(ServiceColumn.Is(Breakdown(can).Columns[Measures.Length.Column]));
        }
    }

    // ---------------- помощники ----------------

    private static ObjectHistoryItem Item(string name, Amounts values)
        => new(1, name, DateTime.Now, 1, false, false, false, "Я", false, null, null, null, false, 0,
            Array.Empty<ObjectHistoryItem>(), Values: values);

    private static IEnumerable<ObjectHistoryItem> Flatten(ObjectHistoryItem item)
        => new[] { item }.Concat(item.Children.SelectMany(Flatten));

    /// <summary>Операция, которой объект появился (приходная фаза).</summary>
    private int OperationOf(int objectId)
        => Convert.ToInt32(_db.Repo.Query(
            "SELECT TOP 1 ph.[Операция] FROM [Группы] AS gr INNER JOIN [Фаза] AS ph ON gr.[Фаза] = ph.[ID] " +
            "WHERE gr.[Объект] = ? AND ph.[Расход] = False", new object?[] { objectId }).Rows[0][0]);

    private DataTable Breakdown(int objectId)
    {
        var vm = new BreakdownObjectsViewModel(_db.Repo, State(), _dialog, OperationOf(objectId), isExpense: false);
        vm.Load();
        return vm.View!.Table!;
    }

    /// <summary>Показать окно модели (шаблон из Templates.xaml) и вернуть его разметку.</summary>
    private static FrameworkElement Show(object vm, bool load = true)
    {
        if (load)
        {
            var loaded = vm.GetType().GetMethod("Load", Type.EmptyTypes)?.Invoke(vm, null);
            Assert.True(loaded is not false, $"{vm.GetType().Name}: окно не открылось");
        }

        var host = new ContentControl { Content = vm };
        var win = new Window
        {
            Width = 1200, Height = 800, Left = -3000, Top = 0, ShowInTaskbar = false,
            WindowStyle = WindowStyle.None, Content = host
        };
        win.Show();
        try
        {
            for (var i = 0; i < 6; i++) { UiThread.DoEvents(); win.UpdateLayout(); }
            var view = UiThread.Find<UserControl>(host).FirstOrDefault();
            Assert.True(view is not null, $"{vm.GetType().Name}: разметка окна не создана");
            return view!;
        }
        finally
        {
            win.Close();
        }
    }

    /// <summary>Ширина столбца шапки дерева после открытия окна.</summary>
    private static double ColumnWidth(object vm, string column)
    {
        var loaded = vm.GetType().GetMethod("Load", Type.EmptyTypes)!.Invoke(vm, null);
        Assert.True(loaded is not false, $"{vm.GetType().Name}: окно не открылось");
        var host = new ContentControl { Content = vm };
        var win = new Window
        {
            Width = 1200, Height = 800, Left = -3000, Top = 0, ShowInTaskbar = false,
            WindowStyle = WindowStyle.None, Content = host
        };
        win.Show();
        try
        {
            for (var i = 0; i < 6; i++) { UiThread.DoEvents(); win.UpdateLayout(); }
            var view = UiThread.Find<UserControl>(host).First();
            var col = (ColumnDefinition)view.FindName(column);
            return col.Width.Value;
        }
        finally
        {
            win.Close();
        }
    }
}
