using System.Windows;
using System.Windows.Controls;
using AL.ViewModels;
using AL.Views;
using Xunit;

namespace AL.Tests;

/// <summary>
/// ТЕСТ 171 (решения пользователя, 07.10.2026): «НАСТРОЙКА → 1. СВОЙСТВА» – одно дерево вместо четырёх окон «Свойства …».
/// а) меню: «1. Свойства», дальше «2. Коэффициенты» … «5. Параметры системы»;
/// б) дерево: корень «Свойства», под ним «Объекты», «Субъекты», «Фаза (приход)», «Фаза (расход)», «Операции» – корни
///    прежних деревьев, у каждого своя иерархия;
/// в) выбор ветви делает её раздел активным (панели и значки – его), у прочих выбор снят; на корне «Свойства» всё
///    притушено; разделы не правятся (переименовать, удалить, переместить), ветвь под ними завести можно;
/// г) «Сохранить» пишет все разделы; дерево после записи – целиком;
/// д) окно: одно дерево всех разделов, смена раздела – та же разметка с другой моделью, дерево не перестраивается;
/// е) значок «дерево» из таблицы раздела – страница «Свойства», выбран корень раздела.
/// </summary>
[Collection("Настройки программы")]
public sealed class PropertiesTreeTests : IDisposable
{
    private readonly TestBase _db = new();
    private readonly MainHost _host;

    public PropertiesTreeTests() => _host = new MainHost(_db);

    public void Dispose()
    {
        _host.Dispose();
        _db.Dispose();
    }

    private SettingsViewModel Settings => _host.Main.Nodes.OfType<SettingsViewModel>().Single();

    [Theory]
    [InlineData("properties")]
    [InlineData("balance")]
    [InlineData("trace")]
    public void Первый_уровень_жирный_вложенные_поля_обычные(string context)
        => UiThread.Run(() =>
        {
            PropertiesViewModel tree;
            if (context == "properties")
            {
                tree = Settings.Properties;
                tree.Load();
            }
            else if (context == "balance")
            {
                var setup = new BalanceReportSetupViewModel(_db.Repo, _host.Main.AppState, _host.Dialog, _host.Shell);
                setup.Page = 2;
                tree = setup.ShownTrees.First(t => t.Header == "Свойства").Combined!;
            }
            else
            {
                var setup = new TraceSetupViewModel(_db.Repo, _host.Main.AppState, _host.Dialog, _host.Shell, 0, string.Empty);
                setup.LoadTrees();
                tree = setup.LeftTabs.OfType<ReportTreeTab>().First(t => t.Header == "Свойства").Combined!;
            }
            var root = Assert.Single(tree.TreeRoots);
            foreach (var caption in new[] { "Объекты", "Субъекты", "Фаза (приход)", "Фаза (расход)", context == "properties" ? "Операции" : "Блоки" })
                Assert.Contains(root.Children, n => n.NavCaption == caption);
            var template = (DataTemplate)Application.Current.FindResource("NavRow");
            var stack = new StackPanel();
            var rows = root.Children.SelectMany(n => new[] { n }.Concat(n.Children.Take(2)))
                .Prepend(root).Select(n => (Node: n, View: (FrameworkElement)template.LoadContent())).ToList();
            foreach (var row in rows)
            {
                row.View.DataContext = row.Node;
                stack.Children.Add(row.View);
            }
            var window = new Window { Content = stack, Width = 1000, Height = 900,
                ShowActivated = false, ShowInTaskbar = false, Left = -10000, Top = -10000 };
            try
            {
                window.Show();
                UiThread.DoEvents();
                foreach (var row in rows)
                {
                    var label = Assert.Single(UiThread.Find<TextBlock>(row.View), t => t.Text == row.Node.NavCaption);
                    Assert.Equal(root.Children.Contains(row.Node) ? FontWeights.Bold : FontWeights.Normal, label.FontWeight);
                }
            }
            finally { window.Close(); }
        });

    private static readonly string[] Sections =
        { "Объекты", "Субъекты", "Фаза (приход)", "Фаза (расход)", "Операции" };

    private static ObjectHistoryNode Find(IEnumerable<ObjectHistoryNode> nodes, string name)
    {
        foreach (var n in nodes)
        {
            if (n.Name == name)
            {
                return n;
            }

            if (n.Children.Count > 0 && FindOrNull(n.Children, name) is { } found)
            {
                return found;
            }
        }

        throw new InvalidOperationException($"нет ветви «{name}»");
    }

    /// <summary>Список детей, в котором лежит узел.</summary>
    private static List<ObjectHistoryNode> FindParentChildren(IEnumerable<ObjectHistoryNode> nodes, ObjectHistoryNode node)
    {
        foreach (var n in nodes)
        {
            if (n.Children.Contains(node))
            {
                return n.Children;
            }

            if (n.Children.Count > 0 && FindParentChildren(n.Children, node) is { Count: > 0 } found)
            {
                return found;
            }
        }

        return new List<ObjectHistoryNode>();
    }

    private static ObjectHistoryNode? FindOrNull(IEnumerable<ObjectHistoryNode> nodes, string name)
    {
        try
        {
            return Find(nodes, name);
        }
        catch (InvalidOperationException)
        {
            return null;
        }
    }

    [Fact]
    public void а_Меню_один_пункт_Свойства()
        => UiThread.Run(() =>
        {
            var menu = Settings.Children.Select(c => c.MenuTitle).ToList();
            Assert.Equal(new[] { "1. Свойства", "2. Единицы измерения", "3. Параметры системы" },
                menu);
            Assert.Same(Settings.Properties, Settings.Children[0]);
            Assert.NotNull(HelpCatalog.Find(Settings.Properties.HelpTopic));
        });

    [Fact]
    public void Участники_фаз_показаны_обычными_полями()
        => UiThread.Run(() =>
        {
            var props = Settings.Properties;
            _host.Main.Navigate(props);
            foreach (var name in new[] { AL.Data.DealParty.Senders, AL.Data.DealParty.Receivers, AL.Data.DealParty.Consumers })
            {
                var field = Find(props.TreeRoots, name);
                Assert.False(field.NavHidden);
                Assert.True(field.NavShowOpenEye);
            }
        });

    [Fact]
    public void б_в_Дерево_разделов_и_выбор()
        => UiThread.Run(() =>
        {
            var props = Settings.Properties;
            _host.Main.Navigate(props);
            Assert.Same(props, _host.Main.SelectedContent);

            var top = Assert.Single(props.TreeRoots);
            Assert.Equal("Свойства", top.Name);
            Assert.Equal(Sections, top.Children.Select(c => c.Name).ToArray());
            Assert.Contains(top.Children[0].Children, c => c.Name == "Название");          // иерархия объектов
            Assert.Contains(top.Children[1].Children, c => c.Name == "Имя");               // иерархия субъектов
            Assert.Contains(top.Children[4].Children, c => c.Name == "Комментарий");       // иерархия операций

            // «ХАРАКТЕР ИСПОЛЬЗОВАНИЯ» (тест 212, 10.10.2026) – сразу под «Типом (разделом баланса)», словарь – готовый.
            var usage = Find(top.Children[0].Children, AL.Data.ObjectUsage.Field);
            var siblings = top.Children[0].Children.Contains(usage)
                ? top.Children[0].Children
                : FindParentChildren(top.Children[0].Children, usage);
            Assert.Equal(AL.Data.ObjectKind.Field, siblings[siblings.IndexOf(usage) - 1].Name);
            props.Select(usage);
            Assert.Equal(AL.Data.ObjectUsage.Values, Settings.ObjectsNav.NodeValues.ToArray());

            // Выбор ветви субъектов – раздел субъектов активен, у объектов выбор снят.
            props.Select(Find(top.Children[1].Children, "Имя"));
            Assert.Same(Settings.SubjectsNav, props.Active);
            Assert.Null(Settings.ObjectsNav.Selected);
            Assert.Equal("Имя", props.Active.Selected!.Name);
            // Тест 355 (решение пользователя, 18.10.2026): в словаре «Имени» – названия ветвей групп, имена – в словаре ветви.
            Assert.Equal(new[] { "Свои", "Чужие", "Работники" }, props.Active.NodeValues.ToArray());

            // Корень «Свойства» – всё притушено, переходить некуда.
            props.Select(top);
            Assert.True(props.TopSelected);
            Assert.All(props.Sections, s => Assert.Null(s.Selected));
            var a = props.Active;
            Assert.False(a.CanAddHere);
            Assert.False(a.CanEditHere);
            Assert.False(a.CanDeleteHere);
            Assert.False(a.CanMoveUp);
            Assert.False(a.CanMoveDown);
            Assert.False(a.CanEditSelectedField);
            Assert.False(a.CanNavigateSelected);

            // Раздел – корень прежнего дерева: не правится и не перемещается, ветвь под ним завести можно.
            foreach (var (section, i) in top.Children.Select((s, i) => (s, i)).ToList())
            {
                props.Select(section);
                Assert.Same(props.Sections[i], props.Active);
                Assert.False(props.Active.CanEditHere, Sections[i]);
                Assert.False(props.Active.CanDeleteHere, Sections[i]);
                Assert.False(props.Active.CanMoveUp, Sections[i]);
                Assert.True(props.Active.CanAddBranch, Sections[i]);
            }
        });

    /// <summary>е) значок «дерево» из таблицы раздела и «Текущий субъект» ведут на страницу «Свойства» с корнем раздела.</summary>
    [Fact]
    public void е_Значок_дерево_ведёт_на_страницу_Свойства()
        => UiThread.Run(() =>
        {
            var props = Settings.Properties;
            _host.Main.Navigate(Settings.PriceObjects);
            Assert.NotSame(props, _host.Main.SelectedContent);

            props.Sections[4].ShowFromTable();
            Assert.Same(props, _host.Main.SelectedContent);
            Assert.Same(props.Sections[4], props.Active);
            Assert.Equal("Операции", props.Active.Selected!.Name);
        });

    [Fact]
    public void г_Сохранить_пишет_все_разделы()
        => UiThread.Run(() =>
        {
            var props = Settings.Properties;
            _host.Main.Navigate(props);

            // Новая ветвь в «Объектах» и в «Операциях», затем одно «Сохранить».
            foreach (var (index, name) in new[] { (0, "Сорт Т171"), (4, "Цех Т171") })
            {
                props.Select(props.TreeRoots[0].Children[index]);
                props.Active.AddBranchCommand.Execute(null);
                Assert.True(props.Active.IsEditingName);
                props.Active.Selected!.EditingName = name;
                props.Active.CommitEditByKeyboard();
            }

            Assert.True(props.CanSaveAll);
            Assert.True(props.Active.CanSaveShown);
            props.SaveAll();
            Assert.False(props.CanSaveAll);

            Assert.Contains("Сорт Т171", _db.Repo.GetColumnNames("Справочник объектов"));
            Assert.Contains(_db.Repo.GetOperationFields(includeHidden: true), f => f.Name == "Цех Т171");

            var top = Assert.Single(props.TreeRoots);
            Assert.Equal(Sections, top.Children.Select(c => c.Name).ToArray());
            Assert.Contains(top.Children[0].Children, c => c.Name == "Сорт Т171");
        });

    [Fact]
    public void д_Окно_одно_дерево_разметка_переиспользуется()
        => UiThread.Run(() =>
        {
            var props = Settings.Properties;
            _host.Main.Navigate(props);
            var host = new ContentControl { Content = props };
            var window = new Window { Content = host, Width = 1300, Height = 800, ShowActivated = false,
                WindowStartupLocation = WindowStartupLocation.Manual, Left = -10000, Top = -10000 };
            window.Show();
            UiThread.DoEvents();
            try
            {
                var view = UiThread.Find<ReferenceNavView>(window).Single();
                var tree = (TreeView)view.FindName("NavTree");
                Assert.Same(props.TreeRoots, tree.ItemsSource);
                Assert.Same(props.Active, view.DataContext);

                // Ветвь другого раздела – та же разметка, модель другая, дерево прежнее.
                props.Select(Find(props.TreeRoots[0].Children[3].Children, props.TreeRoots[0].Children[3].Children[0].Name));
                UiThread.DoEvents();
                Assert.Same(view, UiThread.Find<ReferenceNavView>(window).Single());
                Assert.Same(props.Sections[3], view.DataContext);
                Assert.Same(props.TreeRoots, tree.ItemsSource);
            }
            finally
            {
                window.Close();
            }
        });

    /// <summary>
    /// ТЕСТ 375 (решение пользователя, 19.10.2026): ВЕТВИ «КОНТРАГЕНТ» В «ОБЪЕКТАХ» НЕТ – вместо неё раздел «Контрагенты» (копия дерева
    /// субъектов: «Свои», «Чужие», «Работники») сразу под «Статьёй баланса»; только просмотр – ветвей не заводят, не правят, не двигают.
    /// </summary>
    [Fact]
    public void Тест375_Контрагенты_под_Статьёй_баланса_только_просмотр()
        => UiThread.Run(() =>
        {
            var props = Settings.Properties;
            _host.Main.Navigate(props);
            var top = Assert.Single(props.TreeRoots);
            Assert.Equal(Sections, top.Children.Select(c => c.Name).ToArray());   // не разделом верхнего уровня
            var objects = top.Children[0].Children;
            Assert.DoesNotContain(objects, c => c.Name == "Контрагент");
            var cp = objects.Single(c => c.NavCaption == "Контрагенты");
            Assert.DoesNotContain(objects, c => c.Name == AL.Data.Operators.Field);
            Assert.Equal(new[] { AL.Data.ObjectUsage.Field, AL.Data.Labor.SpentShort, AL.Data.Labor.ConsumedShort },
                objects.Skip(objects.IndexOf(cp) - 3).Take(3).Select(c => c.Name).ToArray());
            Assert.Equal("Имя", cp.Name);
            Assert.Equal(new[] { AL.Data.SubjectSide.OwnTitle, AL.Data.SubjectSide.OtherTitle, AL.Data.SubjectSide.WorkerTitle },
                cp.Children.Take(3).Select(c => c.Name).ToArray());

            props.Select(cp);
            var nav = props.Active;
            Assert.NotSame(Settings.ObjectsNav, nav);
            Assert.NotSame(Settings.SubjectsNav, nav);
            Assert.True(nav.ReadOnlyTree);
            Assert.Contains(AL.Data.SubjectSide.OwnTitle, nav.NodeValues);
            foreach (var node in new[] { cp }.Concat(cp.Children))
            {
                props.Select(node);
                Assert.False(nav.CanAddBranch, node.Name);
                Assert.False(nav.CanAddHere, node.Name);
                Assert.False(nav.CanEditHere, node.Name);
                Assert.False(nav.CanDeleteHere, node.Name);
                Assert.False(nav.CanMoveUp, node.Name);
                Assert.False(nav.CanMoveDown, node.Name);
            }

            // Перечитывание (заход на страницу) – раздел на месте, без повтора.
            props.Load();
            Assert.Single(Assert.Single(props.TreeRoots).Children[0].Children, c => c.NavCaption == "Контрагенты");
        });
}
