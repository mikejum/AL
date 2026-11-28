using AL.Data;
using AL.Services;
using AL.ViewModels;
using Xunit;
using Xunit.Abstractions;

namespace AL.Tests;

/// <summary>
/// ТЕСТ 434 – «ОТСЛЕЖИВАТЬ ПО ВСЕМ НАПРАВЛЕНИЯМ ДО ВЫБРАННОГО ОБЪЕКТА» (решение пользователя, 22.10.2026): выбранный объект задаёт лишь
/// момент (появление его версии), направление – по какую сторону от момента обходить (включительно); внутри промежутка обход идёт по
/// связям во все стороны. Пример пользователя: «А» разделился на «Б» и «В»; затем «Б» изменился в «Г», «В» – в «Д».
/// а) поиск по «Д» вниз находит «Г», если «Г» возник раньше «Д», – путь Д ← В ← А → Б → Г, доля – как в направлении каждого ребра;
/// б) «Г» возник позже «Д» – не находит, пока дата-время панели «1. Объекты» раньше «Г» (25.10.2026: граница вниз – панель, а не появление «Д»);
/// в) без галочки – только предки; вверх от «В» с галочкой – только то, что не раньше «В» («А», «Б», «Г» ведут через «А» – раньше);
/// г) галочка сохраняется с отчётом, умолчание – нет.
/// </summary>
[Collection("Настройки программы")]
public sealed class TraceAllDirectionsTests : IDisposable
{
    private readonly TestBase _db = new();
    private readonly ITestOutputHelper _out;
    private static readonly DateTime T0 = new(2026, 5, 1, 10, 0, 0);
    private static readonly IReadOnlyList<PhaseValueData> NoValues = Array.Empty<PhaseValueData>();

    public TraceAllDirectionsTests(ITestOutputHelper output)
    {
        _out = output;
        AppClock.UseSystemTime = false;
        AppClock.Custom = T0.AddDays(10);
    }

    public void Dispose()
    {
        AppClock.UseSystemTime = true;
        _db.Dispose();
    }

    private int CatalogRef(string name)
        => _db.Repo.FindId("Справочник объектов", "Название", name) is { } id
            ? Convert.ToInt32(id)
            : _db.Repo.InsertReturningId("Справочник объектов", new Dictionary<string, object?> { ["Название"] = name });

    private int Live(string name)
        => _db.Repo.GetObjectsInfo(_db.LiveObjectIds()).Where(i => i.Name.Trim() == name && !i.Planned).Max(i => i.Id);

    private void Rename(string from, string to, DateTime moment)
        => _db.Repo.ModifyObjects(new[] { new ModifyObjectInput(Live(from), 2, null, null, to) }, moment, moment, null,
            NoValues, NoValues, NoValues);

    /// <summary>«А» 4 шт. → «Б» 2 и «В» 2; «Б» → «Г» и «В» → «Д» – порядком <paramref name="gFirst"/>. Ключи (А, В).</summary>
    private (int A, int B) Seed(bool gFirst)
    {
        var t1 = T0.AddHours(1);
        _db.Repo.AddObjectsWithMerge(_db.Me, null, t1,
            new[] { new ObjectAddData(CatalogRef("А"), t1, 4, null, null) }, NoValues, NoValues);
        var a = Live("А");
        var t2 = T0.AddHours(2);
        _db.Repo.SplitObjectElementary(a,
            new[] { new SplitPartInput("Б", 2, null, null), new SplitPartInput("В", 2, null, null) },
            t2, t2, null, NoValues, NoValues, NoValues, byCount: true);
        var v = Live("В");
        if (gFirst)
        {
            Rename("Б", "Г", T0.AddHours(3));
            Rename("В", "Д", T0.AddHours(4));
        }
        else
        {
            Rename("В", "Д", T0.AddHours(3));
            Rename("Б", "Г", T0.AddHours(4));
        }

        return (a, v);
    }

    private TraceResult Run(int root, bool upward, bool all, DateTime? moment = null)
        => _db.Repo.Trace(new TraceRequest(root, false, new Dictionary<TraceRuleKey, TraceWay>(), 50,
            Array.Empty<AL.Data.TraceCondition>(), true, true, false, Upward: upward, StopConditions: Array.Empty<AL.Data.TraceCondition>(),
            RootWay: TraceWay.Node, AllDirections: all, Moment: moment));   // как окно: условия забора лишь забирают, обход идёт дальше

    private IReadOnlyList<string> Names(TraceResult r)
        => r.Visited.Select(v => _db.Repo.GetObjectsInfo(new[] { v.ObjectId }).Single().Name.Trim() + "|" + (v.Share?.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture) ?? "?"))
            .ToList();

    [Fact]
    public void а_Г_раньше_Д_находится()
    {
        Seed(gFirst: true);
        var d = Live("Д");
        var names = Names(Run(d, upward: false, all: true));
        _out.WriteLine(string.Join("; ", names));
        Assert.Contains("Г|0.5", names);   // Д ← В ← А (½) → Б → Г
        Assert.Contains("А|0.5", names);

        // в) без галочки – только предки.
        var plain = Names(Run(d, upward: false, all: false));
        Assert.DoesNotContain(plain, n => n.StartsWith("Г|") || n.StartsWith("Б|"));
    }

    [Fact]
    public void б_Г_позже_Д_не_находится()
    {
        Seed(gFirst: false);
        // Граница вниз – дата-время панели «1. Объекты» (решение пользователя, 25.10.2026): на 13:30 «Д» уже есть, «Г» (14:00) – ещё нет.
        var names = Names(Run(Live("Д"), upward: false, all: true, moment: T0.AddHours(3.5)));
        _out.WriteLine(string.Join("; ", names));
        Assert.Contains(names, n => n.StartsWith("Б|"));   // «Б» возник при разделении – раньше «Д»
        Assert.DoesNotContain(names, n => n.StartsWith("Г|"));

        // Панель на текущем моменте – «Г» уже в прошлом и находится (прежде граница – появление «Д», и «Г» не находился никогда).
        Assert.Contains(Names(Run(Live("Д"), upward: false, all: true)), n => n.StartsWith("Г|"));
    }

    [Fact]
    public void в_Вверх_от_В_только_после_момента()
    {
        var (_, v) = Seed(gFirst: true);
        var names = Names(Run(v, upward: true, all: true));
        _out.WriteLine(string.Join("; ", names));
        Assert.Contains(names, n => n.StartsWith("Д|"));
        Assert.DoesNotContain(names, n => n.StartsWith("А|") || n.StartsWith("Г|"));
    }

    // ТЕСТ 436 (замечания пользователя, 22.10.2026): «Сеть» отчёта – строки в порядке хронологии (а не обхода), числа выбранных измерителей
    // («К») видны и в новом интерфейсе величин.
    [Fact]
    public void д_Сеть_по_хронологии_и_количество()
    {
        Seed(gFirst: true);
        var d = Live("Д");
        UiThread.Run(() =>
        {
            var shell = new MainHost.ShellStub();
            var vm = new TraceSetupViewModel(_db.Repo, new MainHost.StateStub(), new MainHost.DialogStub(), shell, d, "Д");
            vm.AllDirections = true;
            vm.StopAfterTake = false;
            vm.UseQuantity = true;
            vm.Levels.Add(new TraceField("Название", false) { Section = "Объекты" });
            vm.ShowCommand.Execute(null);
            vm.ResultMode = 3;
            var net = Assert.IsType<TraceHistoryViewModel>(shell.Contents.Last());
            var rows = net.ActiveSide.NetRows.ToList();
            _out.WriteLine(string.Join("; ", rows.Select(n => $"{n.Name?.Trim()} {n.EditDate:HH:mm}")));
            Assert.Equal(new[] { "Д", "Г", "В", "Б", "А" }.OrderBy(x => x), rows.Select(n => n.Name!.Trim()).OrderBy(x => x));
            Assert.Equal("Д", rows[0].Name!.Trim());
            for (var i = 1; i < rows.Count; i++)
            {
                Assert.True(rows[i].EditDate <= rows[i - 1].EditDate, "не по хронологии: " + rows[i].Name);
            }

            var view = new AL.Views.TraceHistoryView { DataContext = net };
            var window = new System.Windows.Window { Content = view, Width = 1400, Height = 800, ShowActivated = false,
                WindowStartupLocation = System.Windows.WindowStartupLocation.Manual, Left = -3000, Top = -3000 };
            window.Show();
            try
            {
                for (var i = 0; i < 3; i++) { UiThread.DoEvents(); window.UpdateLayout(); }
                var quantities = Visuals(view).OfType<System.Windows.Controls.TextBlock>()
                    .Where(t => System.Windows.Data.BindingOperations.GetBinding(t, System.Windows.Controls.TextBlock.TextProperty)?.Path?.Path == "QuantityText")
                    .ToList();
                Assert.NotEmpty(quantities);
                // Видна ячейка «К» у каждой строки сети (число – в доле одной штуки кучи, по умолчанию).
                Assert.Equal(rows.Count, quantities.Count(t => t.IsVisible && t.Text.Trim().Length > 0));
            }
            finally
            {
                window.Close();
            }
        });
    }

    private static IEnumerable<System.Windows.DependencyObject> Visuals(System.Windows.DependencyObject root)
    {
        for (var i = 0; i < System.Windows.Media.VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = System.Windows.Media.VisualTreeHelper.GetChild(root, i);
            yield return child;
            foreach (var inner in Visuals(child))
            {
                yield return inner;
            }
        }
    }

    [Fact]
    public void г_Галочка_сохраняется()
    {
        var (a, _) = Seed(gFirst: true);
        UiThread.Run(() =>
        {
            var shell = new MainHost.ShellStub();
            var vm = new TraceSetupViewModel(_db.Repo, new MainHost.StateStub(), new MainHost.DialogStub(), shell, a, "А");
            Assert.False(vm.AllDirections);
            vm.AllDirections = true;
            var saved = vm.BuildSaved("Все направления");
            Assert.True(saved.AllDirections);
            var other = new TraceSetupViewModel(_db.Repo, new MainHost.StateStub(), new MainHost.DialogStub(), shell, a, "А");
            other.LoadFrom(saved);
            Assert.True(other.AllDirections);
        });
    }
}
