using System.Reflection;
using AL.Data;
using AL.Services;
using AL.ViewModels;
using Xunit;

namespace AL.Tests;

/// <summary>
/// ТЕСТ 345 (решения пользователя, 17.10.2026): «Трассировка» – способов два, «Пройти» и «Остановиться», забор – только условиями; ветвь,
/// кончившаяся без забора (сама либо остановленная пользователем), строки не даёт; «[Определить невозможно]» – только где искомое не
/// установить: кусок разрезанного составного, составной добавлен (получен от чужого), предел глубины, цикл, нет операции-создателя – у
/// последних и сообщение Системы. Сеть – путь до итоговых объектов по всем узлам, итоговые подсвечены; встречный ярлык – всё, без подсветки.
/// </summary>
[Collection("Настройки программы")]
public sealed class TraceImpossibleTests : IDisposable
{
    private readonly TestBase _db = new();
    private readonly DateTime _t0 = new(2026, 1, 1, 10, 0, 0);
    private int _step;
    private static readonly IReadOnlyList<PhaseValueData> NoValues = Array.Empty<PhaseValueData>();

    public TraceImpossibleTests() => AppClock.UseSystemTime = true;

    public void Dispose() => _db.Dispose();

    private DateTime Moment() => _t0.AddMinutes(++_step);

    private int CatalogRef(string name)
        => _db.Repo.FindId("Справочник объектов", "Название", name) is { } id
            ? Convert.ToInt32(id)
            : _db.Repo.InsertReturningId("Справочник объектов", new Dictionary<string, object?> { ["Название"] = name });

    private int Obj(string name)
        => _db.Repo.FindCurrentObjectByCatalog(_db.Me, CatalogRef(name), allowNegative: true)
           ?? throw new InvalidOperationException($"объекта «{name}» нет среди текущих");

    private int Add(string name, int? qty = null, double? mass = null, ObjectTraitValues traits = default)
    {
        var m = Moment();
        _db.Repo.AddObjectsWithMerge(_db.Me, null, m, new[] { new ObjectAddData(CatalogRef(name), m, qty, mass, null, Traits: traits) },
            NoValues, NoValues);
        return Obj(name);
    }

    private int Table()
    {
        var leg = Add("Ножка", qty: 4, mass: 4d);
        var top = Add("Доска", qty: 1, mass: 6d);
        var m = Moment();
        _db.Repo.MergeObjectParts(new[] { new MergePartInput(leg, true, null, null, null), new MergePartInput(top, true, null, null, null) },
            m, m, "Стол", new Dictionary<string, object?>(), null, NoValues, NoValues, NoValues, mix: false, newSum: null, newQty: 1, newMass: null);
        return Obj("Стол");
    }

    [Theory]
    [InlineData(1)]
    [InlineData(3)]
    [InlineData(4)]
    [InlineData(5)]
    public void Источники_штучного_сплава_входят_целиком(int measureIndex)
    {
        var measure = Measures.All[measureIndex];
        int Source(string name, decimal value)
        {
            var time = Moment();
            _db.Repo.AddObjectsWithMerge(_db.Me, null, time,
                new[] { new ObjectAddData(CatalogRef(name), time, null, null, null,
                    Values: default(Amounts).With(measure, value)) }, NoValues, NoValues);
            return Obj(name);
        }
        var a = Source("Фрукт 1", 4m);
        var b = Source("Фрукт 2", 6m);
        var m = Moment();
        _db.Repo.MergeObjectParts(new[] { new MergePartInput(a, true, null, null, null),
            new MergePartInput(b, true, null, null, null) }, m, m, "Сплав",
            new Dictionary<string, object?>(), null, NoValues, NoValues, NoValues,
            mix: true, newQty: 1, newMass: null);
        var result = Run(Obj("Сплав"), conditions: new[] {
            new AL.Data.TraceCondition("Название", new[] { "Фрукт 1", "Фрукт 2" }, new CharacteristicKey("Объект", "Название")) });
        Assert.Equal(2, result.Finds.Count);
        Assert.All(result.Finds, n => Assert.Equal(1d, n.Share));
        Assert.Equal(4m, TraceReportBuilder.InShare(result.Finds.Single(n => n.ObjectId == a))!.Value[measure]);
        Assert.Equal(6m, TraceReportBuilder.InShare(result.Finds.Single(n => n.ObjectId == b))!.Value[measure]);
    }

    private static readonly AL.Data.TraceCondition Legs =
        new("Название", new[] { "Ножка" }, new CharacteristicKey("Объект", "Название"));

    private TraceResult Run(int root, TraceWay piece = TraceWay.Node, TraceWay assembly = TraceWay.Node, int depth = 50, IReadOnlyList<AL.Data.TraceCondition>? conditions = null,
        TraceWay rootWay = TraceWay.Node, IReadOnlyList<AL.Data.TraceCondition>? stop = null, bool showNotFound = true)
        => _db.Repo.Trace(new TraceRequest(root, false,
            new Dictionary<TraceRuleKey, TraceWay> { [TraceRuleKey.Of(3, LinkKind.CompositePiece)] = piece, [TraceRuleKey.Of(2, LinkKind.Assembly)] = assembly }, depth,
            conditions ?? new[] { Legs }, true, true, ShowNotFound: showNotFound,
            StopConditions: stop ?? Array.Empty<AL.Data.TraceCondition>(), RootWay: rootWay));

    private static List<TraceNode> Impossible(TraceResult r) => r.Finds.Where(f => f.NotFound is not null).ToList();

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Таблица_и_список_не_создают_неопределимые_итоги_а_сеть_сохраняет_пометку(bool levels)
    {
        var leg = Add("Ножка", qty: 4, mass: 4d);
        var unknown = Add("Неизвестный состав", qty: 1, mass: 6d,
            traits: new ObjectTraitValues(ObjectTraits.Unknown, 2, 2));
        var time = Moment();
        _db.Repo.MergeObjectParts(new[] { new MergePartInput(leg, true, null, null, null),
                new MergePartInput(unknown, true, null, null, null) },
            time, time, "Изделие", new Dictionary<string, object?>(), null, NoValues, NoValues, NoValues,
            mix: false, newSum: null, newQty: 1, newMass: null);
        var root = Obj("Изделие");
        var trace = Run(root, showNotFound: false);
        Assert.Empty(Impossible(trace));
        Assert.All(trace.Finds, f => Assert.Null(f.ImpossibleOf));
        Assert.Contains(trace.Finds, f => f.IsFind && f.Name.Trim() == "Ножка");

        var method = typeof(TraceSetupViewModel).GetMethods(BindingFlags.NonPublic | BindingFlags.Static)
            .Single(m => m.Name == "ToHistory" && m.GetParameters().Length == 3);
        var network = (ObjectHistoryItem)method.Invoke(null, new object?[] { trace.Root, true, null })!;
        Assert.Contains(network.Children, child => child.Name.Trim() == "Неизвестный состав" && child.Impossible);
        // Сведения для разборки сохраняются: неизвестный состав по-прежнему помечен репозиторием.
        Assert.True(_db.Repo.GetComposition(unknown, 50, false)!.PartsUnknown);

        UiThread.Run(() =>
        {
            var vm = new TraceSetupViewModel(_db.Repo, new MainHost.StateStub { CurrentSubjectId = _db.Me },
                new MainHost.DialogStub(), new MainHost.ShellStub(), root, "Изделие");
            Assert.False(vm.NotFoundShow);
            vm.Levels.Clear();
            vm.Conditions.Clear();
            vm.StopConditions.Clear();
            vm.Conditions.Add(new AL.ViewModels.TraceCondition(
                new TraceField("Название", false) { Section = "Объекты" }, new[] { "Ножка" }));
            vm.UseQuantity = true;
            vm.UseMass = true;
            vm.HeapMode = 0;
            vm.StopAfterTake = false;
            if (levels) vm.Levels.Add(new TraceField("Название", false) { Section = "Объекты" });
            // Интерактивный отчёт требует иерархию. Плоский список остаётся расчётным путём без окна.
            vm.Quiet = !levels;
            vm.ShowCommand.Execute(null);
            Assert.False(vm.NothingFound);
            if (levels)
            {
                Assert.DoesNotContain(vm.ResultView!.Cast<System.Data.DataRowView>(),
                    row => row.Row.ItemArray.Any(v => v?.ToString() == TraceRow.NotFoundText));
                Assert.Contains(vm.ResultView.Cast<System.Data.DataRowView>(), row => row[0].ToString()!.Trim() == "Ножка");
            }
            else
            {
                Assert.NotEmpty(vm.Rows);
                Assert.DoesNotContain(vm.Rows, row => row.IsNotFound);
            }
        });
    }

    [Fact]
    public void а_Два_способа()
    {
        var rules = TraceOpRule.All().ToList();
        Assert.All(rules.Where(r => r.Scope == 0), r => Assert.Equal(new[] { TraceOpRule.Pass, TraceOpRule.Stop }, r.Choices));
        Assert.All(rules.Where(r => r.Scope != 0), r => Assert.Equal(new[] { TraceOpRule.Stop }, r.Choices));
        // «Пройти» забирает по условиям и идёт дальше, «Остановиться» – забирает и не идёт.
        var pass = rules.First(r => r.IsOperation);
        pass.Choice = TraceOpRule.Pass;
        Assert.Equal(TraceWay.Node, pass.Way);
        pass.Choice = TraceOpRule.Stop;
        Assert.Equal(TraceWay.Stop, pass.Way);
        Assert.Equal("[Определить невозможно]", TraceRow.NotFoundText);
    }

    [Fact]
    public void б_Кусок_составного_определить_невозможно()
    {
        var table = Table();
        var m = Moment();
        _db.Repo.SplitObjectElementary(table,
            new[] { new SplitPartInput("Обломок А", 1, 4d, null), new SplitPartInput("Обломок Б", 1, 6d, null) },
            m, m, null, NoValues, NoValues, NoValues, byCount: false);
        var piece = Obj("Обломок А");

        // История происхождения известна, но число ножек именно в куске неизвестно.
        var passed = Run(piece);
        var legs = Assert.Single(passed.Finds, f => f.IsFind);
        Assert.Equal("Ножка", legs.Name.Trim());
        Assert.Null(legs.Share);
        Assert.Equal(piece, Assert.Single(Impossible(passed)).ObjectId);
        Assert.Empty(passed.Messages);

        // Остановиться (кусок – корень, его правило – строка «Корень»): пользователь сам остановил обход – ничего.
        Assert.Empty(Run(piece, rootWay: TraceWay.Stop).Finds);

        // Кусок – не корень (изменён в «Обломок В»): правило – строка «Разрезать составной».
        var m2 = Moment();
        _db.Repo.ModifyObjects(new[] { new ModifyObjectInput(piece, 1, 4d, null, Name: "Обломок В") }, m2, m2, null, NoValues, NoValues, NoValues);
        var renamed = Obj("Обломок В");
        Assert.Equal(piece, Assert.Single(Impossible(Run(renamed))).ObjectId);
        // «Остановиться» у «Разрезать составной» – сперва данные за операцией (17.10.2026), а их не установить.
        Assert.Equal(piece, Assert.Single(Impossible(Run(renamed, TraceWay.Stop))).ObjectId);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void История_куска_составного_продолжается_до_исходных_объектов(bool shares)
    {
        var table = Table();
        var m = Moment();
        _db.Repo.SplitObjectElementary(table,
            new[] { new SplitPartInput("Обломок А", 1, 4d, null), new SplitPartInput("Обломок Б", 1, 6d, null) },
            m, m, null, NoValues, NoValues, NoValues, byCount: false);
        var piece = Obj("Обломок А");
        var request = new TraceRequest(piece, false, new Dictionary<TraceRuleKey, TraceWay>(), 50,
            Array.Empty<AL.Data.TraceCondition>(), shares, true, false,
            StopConditions: Array.Empty<AL.Data.TraceCondition>(), RootWay: TraceWay.Node);
        var result = _db.Repo.Trace(request);

        Assert.Empty(result.Messages);
        Assert.Contains(result.Finds, n => n.ObjectId == table);
        foreach (var name in new[] { "Ножка", "Доска" })
        {
            var source = Assert.Single(result.Finds, n => n.Name.Trim() == name);
            if (shares) Assert.Null(source.Share);
            else Assert.Equal(1d, source.Share);
        }
        Assert.Equal("структура утеряна", result.Root!.Impossible);
        Assert.NotEmpty(result.Root.Children);
        Assert.True(_db.Repo.GetComposition(piece, 50, false)!.PartsUnknown);

        // Условия сохранённого отчёта «История»: идти до исходного поступления.
        var history = _db.Repo.Trace(request with
        {
            Conditions = new[] { new AL.Data.TraceCondition(OperationTransform.Field, new[] { OperationTransform.Create },
                new CharacteristicKey("Операция", OperationTransform.Field)) },
            StopAfterTake = true
        });
        Assert.Equal(new[] { "Доска", "Ножка" }, history.Finds.Select(n => n.Name.Trim()).OrderBy(n => n).ToArray());
        Assert.NotEmpty(history.Root!.Children);

        var leg = result.Finds.Single(n => n.Name.Trim() == "Ножка");
        var forward = _db.Repo.Trace(request with { RootId = leg.ObjectId, Upward = true });
        var descendant = Assert.Single(forward.Finds, n => n.ObjectId == piece);
        if (shares) Assert.Null(descendant.Share);
        else Assert.Equal(1d, descendant.Share);
    }

    [Fact]
    public void в_Составной_добавлен_определить_невозможно_элементарный_ничего()
    {
        var wardrobe = Add("Шкаф", qty: 1, traits: new ObjectTraitValues(ObjectTraits.Unknown, 2, 2));
        Assert.Equal(wardrobe, Assert.Single(Impossible(Run(wardrobe))).ObjectId);

        // Ветвь кончилась сама (добавлен элементарный) – строки нет.
        Assert.Empty(Run(Add("Доска", qty: 1)).Finds);

        // Без потери – ножки забраны, строки «невозможно» нет.
        var table = Table();
        var found = Run(table);
        Assert.Contains(found.Finds, f => f.IsFind && f.Name.Trim() == "Ножка");
        Assert.Empty(Impossible(found));
    }

    /// <summary>
    /// «Остановиться» в строке операции – после забора (решение пользователя, 17.10.2026): «Собрать» – части стола забраны, дальше частей
    /// (брус, из которого выпилена ножка) обход не идёт.
    /// </summary>
    [Fact]
    public void ж_Остановиться_после_забора_данных()
    {
        var beam = Add("Брус", qty: 1, mass: 8d);
        var m = Moment();
        _db.Repo.SplitObjectElementary(beam,
            new[] { new SplitPartInput("Ножка", 1, 4d, null), new SplitPartInput("Обрезок", 1, 4d, null) },
            m, m, null, NoValues, NoValues, NoValues, byCount: false);
        var leg = Obj("Ножка");
        var top = Add("Доска", qty: 1, mass: 6d);
        var m1 = Moment();
        _db.Repo.MergeObjectParts(new[] { new MergePartInput(leg, true, null, null, null), new MergePartInput(top, true, null, null, null) },
            m1, m1, "Стол", new Dictionary<string, object?>(), null, NoValues, NoValues, NoValues, mix: false, newSum: null, newQty: 1, newMass: null);
        var m2 = Moment();
        _db.Repo.ModifyObjects(new[] { new ModifyObjectInput(Obj("Стол"), 1, null, null, Name: "Стол 2") }, m2, m2, null, NoValues, NoValues, NoValues);
        var root = Obj("Стол 2");
        var legsAndBeam = new[] { new AL.Data.TraceCondition("Название", new[] { "Ножка", "Брус" }, new CharacteristicKey("Объект", "Название")) };

        string Found(TraceResult r) => string.Join(",", r.Finds.Where(f => f.IsFind).Select(f => f.Name.Trim()).OrderBy(n => n));
        Assert.Equal("Брус,Ножка", Found(Run(root, conditions: legsAndBeam)));
        var stopped = Run(root, assembly: TraceWay.Stop, conditions: legsAndBeam);
        Assert.Equal("Ножка", Found(stopped));
        Assert.Empty(Impossible(stopped));

        // Условие останова (решение пользователя, 17.10.2026): объект, отвечающий ему, забирается сам (по условиям забора) – и обход на нём
        // останавливается; объекты за ним не берутся.
        var atTable = new[] { new AL.Data.TraceCondition("Название", new[] { "Стол" }, new CharacteristicKey("Объект", "Название")) };
        var withTable = new[] { new AL.Data.TraceCondition("Название", new[] { "Стол", "Ножка", "Брус" }, new CharacteristicKey("Объект", "Название")) };
        Assert.Equal("Стол", Found(Run(root, conditions: withTable, stop: atTable)));
        Assert.Equal(string.Empty, Found(Run(root, conditions: legsAndBeam, stop: atTable)));
    }

    [Fact]
    public void г_Предел_глубины_и_сообщение()
    {
        var table = Table();
        var time = Moment();
        _db.Repo.ModifyObjects(new[] { new ModifyObjectInput(table, 1, null, null, Name: "Стол 2") },
            time, time, null, NoValues, NoValues, NoValues);
        var cut = Run(Obj("Стол 2"), depth: 1); // ноль теперь означает неограниченную глубину
        Assert.Equal(table, Assert.Single(Impossible(cut)).ObjectId);
        Assert.Contains("Достигнут предел глубины.", cut.Messages);
    }

    [Fact]
    public void д_Сеть_путь_до_итоговых()
    {
        var a = new TraceNode { ObjectId = 2, Name = "Ножка", IsFind = true };
        var empty = new TraceNode { ObjectId = 3, Name = "Доска" };
        empty.Children.Add(new TraceNode { ObjectId = 4, Name = "Брус" });
        var root = new TraceNode { ObjectId = 1, Name = "Стол" };
        root.Children.Add(a);
        root.Children.Add(empty);

        // Подпись с настройками чисел сети (третий параметр с 17.10.2026; null – без них). Прежде тест искал метод по двум параметрам и
        // с тех пор падал на поиске (22.10.2026).
        var method = typeof(TraceSetupViewModel).GetMethods(BindingFlags.NonPublic | BindingFlags.Static)
            .Single(m => m.Name == "ToHistory" && m.GetParameters().Length == 3);
        var shown = (ObjectHistoryItem)method.Invoke(null, new object?[] { root, true, null })!;
        var leg = Assert.Single(shown.Children);
        Assert.True(leg.IsFind);
        Assert.False(shown.IsFind);

        // Встречный ярлык – всё, без подсветки.
        var full = (ObjectHistoryItem)method.Invoke(null, new object?[] { root, false, null })!;
        Assert.Equal(2, full.Children.Count);
        Assert.DoesNotContain(full.Children, c => c.IsFind);
    }

    /// <summary>Сеть – «Труд», Ов, Пв по настройкам отчёта (окно «Данные»), а не по галочке «Параметров системы» (17.10.2026).</summary>
    [Fact]
    public void е_Сеть_поля_труда_по_настройкам_отчёта()
    {
        var table = Table();
        var wasShown = UserSettings.Current.ShowWorkTime;
        UserSettings.Current.ShowWorkTime = true;
        try
        {
            UiThread.Run(() =>
            {
                var shell = new MainHost.ShellStub();
                var item = new ObjectHistoryItem(table, "Стол", _t0, 2, true, true, false, string.Empty, false, 1, 10d, null, false, 0,
                    Array.Empty<ObjectHistoryItem>(), ShowWork: false, ShowSpent: true, Spent: 2d);
                var vm = new TraceHistoryViewModel(_db.Repo, new MainHost.StateStub(), new MainHost.DialogStub(), shell, table, "Стол",
                    (_, _) => item) { ShowWork = false, ShowSpent = true, ShowConsumed = false };
                Assert.True(vm.Load());
                var view = new AL.Views.TraceHistoryView { DataContext = vm };
                var window = new System.Windows.Window { Content = view, Width = 1400, Height = 800, ShowActivated = false,
                    WindowStartupLocation = System.Windows.WindowStartupLocation.Manual, Left = -3000, Top = -3000 };
                window.Show();
                try
                {
                    UiThread.DoEvents();
                    double Width(string name) => ((System.Windows.Controls.ColumnDefinition)view.FindName(name)).Width.Value;
                    Assert.Equal(0d, Width("ColWork"));
                    Assert.True(Width("ColSpent") > 0d);
                    Assert.Equal(0d, Width("ColConsumed"));
                }
                finally
                {
                    window.Close();
                }
            });
        }
        finally
        {
            UserSettings.Current.ShowWorkTime = wasShown;
        }
    }
}
