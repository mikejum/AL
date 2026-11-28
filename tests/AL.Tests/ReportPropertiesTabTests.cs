using System.Windows;
using System.Windows.Controls;
using AL.Data;
using AL.Services;
using AL.ViewModels;
using AL.Views;
using Xunit;

namespace AL.Tests;

/// <summary>
/// ТЕСТ 172 (решение пользователя, 07.10.2026): «Остатки и обороты», второе окно – вкладка «Свойства» вместо пяти вкладок
/// «Объекты», «Субъекты», «Фазы (приход)», «Фазы (расход)», «Операции» (иерархия – как в «Настройке → 1. Свойства»).
/// а) ярлыки: «Свойства» первым, прочие вкладки – прежние;
/// б) дерево: корень «Свойства», ветви «Объекты», «Субъекты», «Фаза (приход)», «Фаза (расход)», «Операции»;
/// в) специфика ветвей сохранена: поле берёт категорию своего раздела (фаза прихода – приходная, операция – «Операция»);
/// г) гуляние по «Отчётной иерархии» открывает «Свойства» и выделяет поле в его разделе;
/// д) окно: одно дерево, смена раздела – та же разметка с другой моделью;
/// е) «Отношения с...» – контрагенты, отправители, получатели, потребители одной вкладкой.
/// </summary>
[Collection("Настройки программы")]
public sealed class ReportPropertiesTabTests : IDisposable
{
    private readonly TestBase _db = new();
    private readonly MainHost.DialogStub _dialog = new();

    public void Dispose() => _db.Dispose();

    private static readonly string[] Sections =
        { "Объекты", "Субъекты", "Фаза (приход)", "Фаза (расход)", "Операции", "Блоки" };

    private BalanceReportSetupViewModel Setup()
    {
        var setup = new BalanceReportSetupViewModel(_db.Repo, new MainHost.StateStub { CurrentSubjectId = _db.Me },
            _dialog, new MainHost.ShellStub());
        setup.Page = 2;
        return setup;
    }

    private static ObjectHistoryNode Child(ObjectHistoryNode section, string name)
        => section.Children.First(c => string.Equals(c.Name, name, StringComparison.OrdinalIgnoreCase));

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Кнопка_не_требует_значений_и_обновляет_условие_активной_иерархии(bool columns)
        => UiThread.Run(() =>
        {
            var previous = UserSettings.Current.LastReportSetup;
            try
            {
                var setup = Setup();
                setup.Chosen.Clear();
                setup.ColumnChosen.Clear();
                setup.ColumnsActive = columns;
                var props = setup.ShownTrees[0].Combined!;
                props.Select(Child(props.TreeRoots[0].Children[0], "Название"));
                var nav = setup.ActiveTree!.Nav;
                nav.SetSelectedValues(Array.Empty<string>());
                setup.AddNotCharacteristicCommand.Execute(null);
                Assert.Empty(setup.Chosen);
                Assert.Empty(setup.ColumnChosen);

                nav.SetSelectedValues(new[] { "Гайка", "Болт" });
                setup.AddCharacteristicCommand.Execute(null);
                var target = columns ? setup.ColumnChosen : setup.Chosen;
                Assert.False(Assert.Single(target).FilterNegated);
                setup.AddNotCharacteristicCommand.Execute(null);
                var item = Assert.Single(target);
                Assert.True(item.FilterNegated);
                Assert.Equal(new[] { "Гайка", "Болт" }, item.FilterValues);
                Assert.Contains(" ≠ ", item.DisplayName);
                Assert.Empty(columns ? setup.Chosen : setup.ColumnChosen);

                nav.SetSelectedValues(Array.Empty<string>());
                setup.AddCharacteristicCommand.Execute(null);
                Assert.False(item.FilterNegated);
                Assert.Empty(item.FilterValues);
                Assert.DoesNotContain(" ≠ ", item.DisplayName);
            }
            finally { UserSettings.Current.LastReportSetup = previous; }
        });
    [Fact]
    public void Исключение_из_словаря_сохраняется_и_загружается()
        => UiThread.Run(() =>
        {
            var previous = UserSettings.Current.SavedReports.ToList();
            var previousSetup = UserSettings.Current.LastReportSetup;
            try
            {
                var setup = Setup();
                setup.Chosen.Clear();
                var props = setup.ShownTrees[0].Combined!;
                props.Select(Child(props.TreeRoots[0].Children[0], "Название"));
                setup.ActiveTree!.Nav.SetSelectedValues(new[] { "Гайка" });
                setup.AddNotCharacteristicCommand.Execute(null);
                var item = Assert.Single(setup.Chosen);
                Assert.True(item.FilterNegated);
                Assert.Contains(" ≠ ", item.DisplayName);
                setup.ColumnChosen.Add(new CharacteristicItem("Субъект", "Имя")
                    { FilterValues = new[] { "Иван" }, FilterNegated = true });
                setup.ReportName = "Проверка исключения " + Guid.NewGuid();
                setup.SaveReportCommand.Execute(null);
                var saved = UserSettings.Current.SavedReports.Single(r => r.Name == setup.ReportName);
                Assert.True(saved.Hierarchy[0].FilterNegated);
                Assert.True(saved.ColumnHierarchy[0].FilterNegated);
                var loaded = Setup();
                loaded.LoadFrom(saved);
                Assert.True(Assert.Single(loaded.Chosen).FilterNegated);
                Assert.True(Assert.Single(loaded.ColumnChosen).FilterNegated);

                // Обычная стрелка возвращает выбранному полю условие равенства.
                props.Select(Child(props.TreeRoots[0].Children[0], "Название"));
                setup.ActiveTree!.Nav.SetSelectedValues(new[] { "Гайка" });
                setup.AddCharacteristicCommand.Execute(null);
                Assert.False(item.FilterNegated);
                Assert.Contains(" = ", item.DisplayName);
            }
            finally
            {
                UserSettings.Current.SavedReports = previous;
                UserSettings.Current.LastReportSetup = previousSetup;
                UserSettings.Current.Save();
            }
        });
    [Fact]
    public void а_б_Ярлыки_и_дерево()
        => UiThread.Run(() =>
        {
            var setup = Setup();
            var headers = setup.ShownTrees.Select(t => t.Header).ToList();
            Assert.Equal("Свойства", headers[0]);
            Assert.All(new[] { "Объекты", "Субъекты", "Фазы (приход)", "Фазы (расход)", "Операции" },
                h => Assert.DoesNotContain(h, headers));
            // «Отношения с...» – второй (07.10.2026): контрагенты, отправители, получатели, потребители одним деревом.
            Assert.Equal(new[] { "Свойства", "Отношения", "Коэффициенты", "Служебные", "Периоды" }, headers);
            Assert.Same(setup.ShownTrees[0], setup.ShownTree);
            Assert.Equal("Объекты", setup.ActiveTree!.Header);   // окно открывается на объектах

            var props = setup.ShownTrees[0].Combined!;
            var top = Assert.Single(props.TreeRoots);
            Assert.Equal("Свойства", top.Name);
            Assert.Equal(Sections, top.Children.Select(c => c.Name).ToArray());
        });

    [Fact]
    public void в_Поле_берёт_категорию_своего_раздела()
        => UiThread.Run(() =>
        {
            var setup = Setup();
            var props = setup.ShownTrees[0].Combined!;
            var top = props.TreeRoots[0];
            setup.Chosen.Clear();

            // Фаза прихода: служебное «Доходы» – приходная категория (не расходная).
            props.Select(Child(top.Children[2], "Доходы"));
            Assert.Equal("Фазы (приход)", setup.ActiveTree!.Header);
            setup.AddCharacteristicCommand.Execute(null);

            // Служебный тип преобразования – категория «Операция».
            props.Select(Child(top.Children[4], OperationTransform.Field));
            Assert.Equal("Операции", setup.ActiveTree!.Header);
            setup.AddCharacteristicCommand.Execute(null);

            // Объект: «Название».
            props.Select(Child(top.Children[0], "Название"));
            setup.AddCharacteristicCommand.Execute(null);

            Assert.Empty(_dialog.Messages);
            Assert.Contains(setup.Chosen, c => c.Category == CharacteristicKey.PhaseIncomeCategory && c.Name == "Доходы");
            Assert.Contains(setup.Chosen, c => c.Category == "Операция" && c.Name == OperationTransform.Field);
            Assert.Contains(setup.Chosen, c => c.Category.StartsWith("Объект", StringComparison.Ordinal) && c.Name == "Название");

            // Корень раздела и корень «Свойства» – не поля.
            props.Select(top);
            setup.AddCharacteristicCommand.Execute(null);
            Assert.Contains("Выберите поле (лист) в дереве.", _dialog.Messages);
        });

    [Fact]
    public void г_Гуляние_по_иерархии_открывает_раздел()
        => UiThread.Run(() =>
        {
            var setup = Setup();
            var props = setup.ShownTrees[0].Combined!;
            setup.Chosen.Clear();
            props.Select(Child(props.TreeRoots[0].Children[1], "Имя"));
            setup.AddCharacteristicCommand.Execute(null);
            var subject = setup.Chosen.Single(c => c.Category == "Субъект" && c.Name == "Имя");

            // Ушли на другую вкладку и в другой раздел – гуляние возвращает в «Свойства», раздел «Субъекты».
            props.Select(Child(props.TreeRoots[0].Children[0], "Название"));
            setup.ShownTree = setup.ShownTrees.Single(t => t.Header == "Периоды");
            setup.ChosenSelected = null;
            setup.ChosenSelected = subject;
            Assert.Same(setup.ShownTrees[0], setup.ShownTree);
            Assert.Equal("Субъекты", setup.ActiveTree!.Header);
            Assert.Equal("Имя", props.Active.Selected!.Name);
            Assert.All(props.Sections.Where(s => !ReferenceEquals(s, props.Active)), s => Assert.Null(s.Selected));
        });

    [Fact]
    public void д_Окно_одно_дерево()
        => UiThread.Run(() =>
        {
            var setup = Setup();
            var props = setup.ShownTrees[0].Combined!;
            var view = new ReportTreeView { DataContext = setup.ShownTrees[0].Nav };
            var window = new Window { Content = view, Width = 900, Height = 600, ShowActivated = false,
                WindowStartupLocation = WindowStartupLocation.Manual, Left = -10000, Top = -10000 };
            window.Show();
            UiThread.DoEvents();
            try
            {
                var tree = (TreeView)view.FindName("Tree");
                Assert.Same(props.TreeRoots, tree.ItemsSource);

                // Привязка вкладки следует за разделом: Nav – модель активного раздела.
                var navs = new List<ReferenceNavViewModel>();
                setup.ShownTrees[0].PropertyChanged += (_, e) =>
                {
                    if (e.PropertyName == nameof(ReportTreeTab.Nav))
                    {
                        navs.Add(setup.ShownTrees[0].Nav);
                    }
                };
                props.Select(Child(props.TreeRoots[0].Children[4], OperationTransform.Field));
                Assert.Same(props.Sections[4], Assert.Single(navs));
            }
            finally
            {
                window.Close();
            }
        });

    /// <summary>
    /// е) «ОТНОШЕНИЯ» (решение пользователя, 07.10.2026): одно дерево – отправители, получатели, потребители, орудия, предметы; поле берёт
    /// категорию своей ветви. Ветвь раздела и есть «Имя» (словарь имён).
    /// ТЕСТ 374 (решение пользователя, 19.10.2026): «КОНТРАГЕНТЫ» – НЕ В «ОТНОШЕНИЯХ», А В «СВОЙСТВАХ», в «Объектах» сразу под «Статьёй
    /// баланса»; категория прежняя («Контрагент»), «Своих» нет, гуляние по иерархии открывает «Свойства».
    /// </summary>
    [Fact]
    public void е_Отношения_с_субъектами()
        => UiThread.Run(() =>
        {
            var setup = Setup();
            var relations = setup.ShownTrees.Single(t => t.Header == "Отношения");
            var combined = relations.Combined!;
            var top = Assert.Single(combined.TreeRoots);
            Assert.Equal("Отношения", top.Name);
            Assert.Equal(new[] { "Отправители (приход)", "Получатели (расход)", "Потребители (расход)", "Орудия (труд)", "Предметы (труд)" },
                top.Children.Select(c => c.NavCaption).ToArray());

            // «Орудия (труд)», «Предметы (труд)» – объекты: ветвь раздела – «Название», под ней ветви «Свои», «Работники», «Вещи» (тест 355).
            foreach (var i in new[] { 3, 4 })
            {
                Assert.Equal("Название", top.Children[i].Name);
                Assert.Equal(new[] { "Типаж" }, top.Children[i].Children.Select(c => c.Name).ToArray());   // только «Типаж», ветвей групп нет (19.10.2026)
            }

            Assert.All(top.Children.Where((_, i) => i < 3), s =>
            {
                Assert.Equal("Имя", s.Name);
                Assert.NotEqual(0, s.NavKind);
                Assert.DoesNotContain(s.Children, c => c.Name == "Имя");
            });
            // Подсказки разделов – кто этот субъект (решение пользователя, 07.10.2026); орудия и предметы – партнёры по акту (19.10.2026).
            Assert.Equal(new[]
                {
                    "Субъект, от которого получено (обороты)",
                    "Субъект, которому передано (обороты)", "Субъект, который потребил (обороты)",
                    "Орудие, которым обработан объект (акт «Начислить труд»)", "Предмет, обработанный объектом (акт «Начислить труд»)"
                },
                top.Children.Select(c => c.NavTip).ToArray());
            Assert.DoesNotContain(top.Children[0].Children, c => c.Name == SubjectSide.OwnTitle);   // ветвей групп нет – «Типаж» (19.10.2026)
            combined.Select(top.Children[0]);
            Assert.Contains("Я сам", combined.Active.NodeValues);   // в корне – имена, группы – в «Типаже» (тест 388, 19.10.2026)
            combined.Select(top.Children[0].Children.Single(c => c.Name == SubjectSide.KindTitle));
            Assert.Contains(SubjectSide.OwnTitle, combined.Active.NodeValues);

            // «Контрагенты» – в «Свойствах», в «Объектах» сразу за «Статьёй баланса»; «Своих» нет (12.10.2026).
            var properties = setup.ShownTrees.Single(t => t.Header == "Свойства");
            var props = properties.Combined!;
            var objects = Assert.Single(props.TreeRoots).Children.Single(c => c.NavCaption == "Объекты");
            var names = objects.Children.Select(c => c.NavCaption).ToList();
            var cp = objects.Children.Single(c => c.NavCaption == "Контрагенты");
            Assert.DoesNotContain(Operators.Field, names);
            Assert.Equal(names.IndexOf(ObjectUsage.Field) + 1, names.IndexOf("Контрагенты"));
            Assert.DoesNotContain(Assert.Single(props.TreeRoots).Children, c => c.NavCaption == "Контрагенты");   // не разделом верхнего уровня
            Assert.Equal("Имя", cp.Name);
            Assert.Equal("Субъект по обязательству (остатки)", cp.NavTip);
            Assert.DoesNotContain(cp.Children, c => c.Name == SubjectSide.OwnTitle);
            props.Select(cp);
            Assert.DoesNotContain(SubjectSide.OwnTitle, props.Active.NodeValues);   // в словаре корня – названия ветвей (18.10.2026)

            setup.Chosen.Clear();
            setup.ShownTree = properties;
            props.Select(cp);
            Assert.Same(properties, setup.ShownTree);
            setup.AddCharacteristicCommand.Execute(null);
            Assert.Contains(setup.Chosen, c => c.Category == CharacteristicKey.CounterpartyCategory && c.Name == "Имя");
            var expected = new[] { CharacteristicKey.SenderCategory, CharacteristicKey.ReceiverCategory, CharacteristicKey.ConsumerCategory };
            for (var i = 0; i < expected.Length; i++)
            {
                setup.ShownTree = relations;
                combined.Select(top.Children[i]);
                Assert.Same(relations, setup.ShownTree);
                setup.AddCharacteristicCommand.Execute(null);
                Assert.Contains(setup.Chosen, c => c.Category == expected[i] && c.Name == "Имя");
            }

            Assert.Empty(_dialog.Messages);

            // Гуляние по иерархии: уровень контрагента открывает «Свойства», ветвь контрагентов.
            setup.ShownTree = relations;
            setup.ChosenSelected = setup.Chosen.First(c => c.Category == CharacteristicKey.CounterpartyCategory);
            Assert.Same(properties, setup.ShownTree);
            Assert.Equal("Имя", props.Active.Selected!.Name);
            Assert.Same(cp, props.Active.Selected);
        });
}
