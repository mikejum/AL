using AL.ViewModels;
using Xunit;

namespace AL.Tests;

/// <summary>
/// ТЕСТ 256 – ДЕРЕВО «ТРАССИРОВКИ» = ДЕРЕВО «ОСТАТКОВ И ОБОРОТОВ», КРОМЕ «ПЕРИОДОВ» (решение пользователя, 14.10.2026): те же ярлыки
/// тем же порядком, у каждого – те же ветви (в «Отношениях» – и «Орудия (труд)», «Предметы (труд)»); ключ поля «Орудий» и «Предметов» –
/// категория «Орудие»/«Предмет», как в отчёте.
/// </summary>
[Collection("Настройки программы")]
public sealed class TraceTreeParityTests : IDisposable
{
    private readonly TestBase _db = new();

    public void Dispose() => _db.Dispose();

    private static IEnumerable<string> Names(IEnumerable<ObjectHistoryNode> nodes, int depth)
        => nodes.SelectMany(n => new[] { new string(' ', depth * 2) + n.NavCaption }.Concat(Names(n.Children, depth + 1)));

    private static List<string> Shape(ReportTreeTab tab)
    {
        if (tab.Combined is { } c)
        {
            c.Load();
            return Names(c.TreeRoots, 0).ToList();
        }

        tab.Nav.Load();
        return Names(tab.Nav.TreeRoots, 0).ToList();
    }

    /// <summary>Ветви без раздела «Операции (расход)» (он есть только в «Трассировке»).</summary>
    private static List<string> WithoutDepartureOps(List<string> shape)
    {
        var start = shape.IndexOf("  Операции (расход)");
        if (start < 0)
        {
            return shape;
        }

        var end = start + 1;
        while (end < shape.Count && shape[end].StartsWith("    ", StringComparison.Ordinal))
        {
            end++;
        }

        return shape.Take(start).Concat(shape.Skip(end)).ToList();
    }

    [Fact]
    public void Ярлыки_и_ветви_как_в_Остатках_и_оборотах()
        => UiThread.Run(() =>
        {
            var balance = new BalanceReportSetupViewModel(_db.Repo, new MainHost.StateStub { CurrentSubjectId = _db.Me },
                new MainHost.DialogStub(), new MainHost.ShellStub());
            balance.Page = 2;
            var trace = new TraceSetupViewModel(_db.Repo, new MainHost.StateStub(), new MainHost.DialogStub(), new MainHost.ShellStub(), 0, string.Empty);
            trace.LoadTrees();
            foreach (var tab in balance.ShownTrees.Concat(trace.LeftTabs.OfType<ReportTreeTab>())
                         .Where(t => t.Header is "Коэффициенты" or "Служебные" or "Периоды"))
                Assert.Equal(tab.Header, tab.Nav.Roots.Single().Name);

            var reportTabs = balance.ShownTrees.Where(t => t.Header != "Периоды").ToList();
            var traceTabs = trace.LeftTabs.OfType<ReportTreeTab>().ToList();
            Assert.Equal(reportTabs.Select(t => t.Header), traceTabs.Select(t => t.Header));
            for (var i = 0; i < reportTabs.Count; i++)
            {
                Assert.Equal(Shape(reportTabs[i]), WithoutDepartureOps(Shape(traceTabs[i])));
            }

            // ТЕСТ 493 (решение пользователя, 26.10.2026): «Операции (расход)» – только в «Трассировке»; в «Остатках и оборотах» они дублировали
            // бы «Операции» (у строки выбытия там и так операция выбытия).
            Assert.Contains("  Операции (расход)", Shape(traceTabs.Single(t => t.Header == "Отношения")));
            Assert.DoesNotContain("  Операции (расход)", Shape(reportTabs.Single(t => t.Header == "Отношения")));

            // ТЕСТ 268: под «Операциями» – сперва «№», затем «Действие» (решение пользователя, 15.10.2026; то же дерево – и в «Свойствах»).
            foreach (var shape in new[] { Shape(reportTabs[0]), Shape(traceTabs[0]) })
            {
                var ops = shape.FindIndex(s => s.Trim() == "Операции");
                Assert.True(ops >= 0);
                Assert.Equal(new[] { "№", "Преобразование", "Кем выполнено" }, shape.Skip(ops + 1).Take(3).Select(s => s.Trim()));   // тест 287: «Тип» – после «Действия» (15.10.2026)
            }

            foreach (var shape in new[] { Shape(reportTabs[0]), Shape(traceTabs[0]) })
            {
                var actions = shape.IndexOf("  Блоки");
                Assert.True(actions >= 0);
                Assert.Equal("    Действие", shape[actions + 1]);
            }
            var actionTree = balance.Trees.Single(t => t.Header == "Блоки").Nav;
            actionTree.Load();
            actionTree.Selected = actionTree.Roots.Single().Children.Single();
            Assert.Equal(AL.Data.OperationAction.Values, actionTree.NodeValues);
            var list = new System.Windows.Controls.ListBox
            {
                DataContext = actionTree, ItemsSource = actionTree.NodeValues,
                ItemTemplate = (System.Windows.DataTemplate)System.Windows.Application.Current.FindResource("ReportDictionaryValue")
            };
            var window = new System.Windows.Window { Content = list, Width = 600, Height = 900,
                ShowInTaskbar = false, ShowActivated = false, Left = -10000, Top = -10000 };
            window.Show();
            try
            {
                UiThread.DoEvents(); window.UpdateLayout();
                var captions = UiThread.Find<System.Windows.Controls.TextBlock>(list).Select(t => t.Text).ToList();
                Assert.Contains("6. Сплавить/Смешать", captions);
                Assert.Contains("7. Расплавить", captions);
                Assert.Contains("— Не определено", captions);
                list.SelectedItem = "Расплавить";
                Assert.Equal("Расплавить", list.SelectedItem);
            }
            finally { window.Close(); }
            Assert.Equal(new AL.Data.CharacteristicKey("Операция", "Действие"),
                trace.KeyOf(new TraceField("Действие", false) { Section = "Действия" }));
            balance.ActiveTree = balance.Trees.Single(t => t.Header == "Блоки");
            balance.ApplyPick("Действие", new[] { "Расплавить" });
            Assert.Contains(balance.Chosen, c => c.Category == "Операция" && c.Name == "Действие");
            Assert.Contains(balance.Available, c => c.Category == "Операция" && c.Name == "Действие");
            Assert.Equal(new AL.Data.CharacteristicKey("Операция", "Действие"),
                trace.KeyOf(new TraceField("Действие", false) { Section = "Блоки" }));

            var relations = Shape(traceTabs.Single(t => t.Header == "Отношения"));
            Assert.Contains("  Орудия (труд)", relations);
            Assert.Contains("  Предметы (труд)", relations);
            Assert.Equal(AL.Data.CharacteristicKey.ToolCategory,
                trace.KeyOf(new TraceField("Название", false) { Section = "Орудия (труд)" })!.Category);
            Assert.Equal(AL.Data.CharacteristicKey.TargetCategory,
                trace.KeyOf(new TraceField("Имя", false) { Section = "Предметы (труд)" })!.Category);
            // ТЕСТ 376 (решение пользователя, 19.10.2026): «Орудия (труд)», «Предметы (труд)», «Связанные (поле**)».
            Assert.Equal(AL.Data.CharacteristicKey.LinkedCategoryOf("Хозяин"),
                trace.KeyOf(new TraceField("Имя", false) { Section = "Связанные (Хозяин**)" })!.Category);
            Assert.Equal(AL.Data.CharacteristicKey.LinkedCategoryOf("Хозяин"),
                trace.KeyOf(new TraceField("Имя", false) { Section = "Связанные (Хозяин)" })!.Category);
        });
}
