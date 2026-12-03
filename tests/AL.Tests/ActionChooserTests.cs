using System.Windows;
using AL.Data;
using AL.ViewModels;
using AL.Views;
using Xunit;

namespace AL.Tests;

/// <summary>
/// ТЕСТ 174 (решения пользователя, 07.10.2026; в ветке choose был 173, номер занят в master): окна выбора вместо двух десятков пунктов «Действий». Меню –
/// «1. Выбрать объект» (с 09.10.2026 и «Добавить»), «2. Выбрать операцию», …, «5. Выбрать документ»; первые окна действий
/// прежние и живут в окнах выбора: переход на любое из них показывает его, подсвечено окно выбора; действие
/// выбирается списком у кнопки (номер – Alt+№), при смене переходят поиск, режим просмотра и субъект; правое
/// меню объектов – прежние действия поимённо.
/// </summary>
[Collection("Настройки программы")]
public sealed class ActionChooserTests : IDisposable
{
    private readonly TestBase _db;

    public ActionChooserTests()
    {
        _db = new TestBase();
    }

    public void Dispose() => _db.Dispose();

    private static OperationsViewModel Ops(MainHost host) => (OperationsViewModel)host.Main.Nodes[0];

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Исправление_последнего_добавления_выбирает_способ_записи(bool changeMoment)
        => UiThread.Run(() =>
    {
        MainHost.SeedObject(_db);
        using var host = new MainHost(_db);
        var state = (AL.Services.IAppState)host.Services.GetService(typeof(AL.Services.IAppState))!;
        state.CurrentSubjectId = _db.Me;
        var original = _db.LiveObjectIds().Single();
        var operation = _db.Repo.FindCreatingOperationOf(original)!.Value;
        var sample = _db.Repo.GetTemplateSample(operation)!;
        var fix = Assert.IsType<FixOperationsViewModel>(Ops(host).OperationsHost.Entries[0].Target);
        fix.FocusBlock(sample.BlockId);
        host.Shell.Answer = content =>
        {
            var panel = Assert.IsType<TabbedAddPanel>(content);
            const System.Reflection.BindingFlags flags =
                System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
            var fields = (IReadOnlyList<FieldEntry>)typeof(TabbedAddPanel).GetField("_opFields", flags)!.GetValue(panel)!;
            fields.Single(f => f.Name == "Комментарий").Value = "Исправленный комментарий";
            if (changeMoment)
            {
                fields.Single(f => f.Name == AddOperationViewModel.FTimeOp).Value =
                    sample.Registered.AddMinutes(-10).ToString("dd-MM-yyyy HH:mm");
            }

            var closedBefore = host.Shell.Closed;
            typeof(TabbedAddPanel).GetMethod("OnOk", flags)!.Invoke(panel, new object[] { panel, new RoutedEventArgs() });
            return host.Shell.Closed > closedBefore;
        };

        Assert.True(fix.RunAction(), string.Join(" | ", host.Dialog.Messages));
        Assert.Equal(changeMoment, _db.Repo.GetUndoneOperationBlocks().Contains(sample.BlockId));
        Assert.Equal(!changeMoment, _db.LiveObjectIds().Contains(original));
        if (!changeMoment)
        {
            Assert.Equal("Исправленный комментарий", _db.Repo.GetOperationCorrection(operation).Comment);
        }
    });

    [Fact]
    public void Красный_глаз_запрещает_исправление_и_отмену()
        => UiThread.Run(() =>
    {
        MainHost.SeedObject(_db);
        using var host = new MainHost(_db);
        var chooser = Ops(host).OperationsHost;
        var (fix, undo) = (chooser.Entries[0], chooser.Entries[1]);
        using var rows = new System.Data.DataTable();
        rows.Columns.Add(CurrentOperationsViewModel.UndoStatusColumn, typeof(bool));
        rows.Rows.Add(true);

        foreach (var entry in new[] { fix, undo })
        {
            host.Main.Navigate(entry.Target);
            var page = Assert.IsAssignableFrom<CurrentOperationsViewModel>(chooser.Active);
            page.SelectedRow = rows.DefaultView[0];
            Assert.False(fix.Target.IsDimmed);
            Assert.False(undo.Target.IsDimmed);
            Assert.False(page.RunAction());
        }

        Assert.Equal(new[] { "Исправить эту операцию невозможно.", "Отменить эту операцию невозможно. Она либо не подлежит отмене, либо созданные ей объекты взаимодействовали со сторонними объектами." },
            host.Dialog.Messages);
        Assert.Empty(host.Shell.Contents);
    });

    [Fact]
    public void Правое_меню_скрывает_исправление_и_отмену_для_строки_с_красным_глазом()
        => UiThread.Run(() =>
    {
        MainHost.SeedObject(_db);
        using var host = new MainHost(_db);
        const System.Reflection.BindingFlags flags =
            System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic;
        var operationData = typeof(CurrentOperationsView).GetMethod("OperationData", flags)!;
        var dropTargets = typeof(MainWindow).GetMethod("DropTargetsOf", flags)!;
        var actions = Ops(host).OperationsHost.Entries;
        using var rows = new System.Data.DataTable();
        rows.Columns.Add("ID", typeof(int));
        rows.Columns.Add("Номер операции", typeof(int));
        rows.Columns.Add(CurrentOperationsViewModel.UndoStatusColumn, typeof(bool));
        rows.Rows.Add(1, 1, false);
        rows.Rows.Add(2, 1, true);

        NavItemViewModel[] MenuFor(int index)
        {
            var data = operationData.Invoke(null, new object[] { rows.DefaultView[index] });
            var menu = (IEnumerable<(NavItemViewModel Section, NavItemViewModel Item)>)
                dropTargets.Invoke(null, new[] { host.Main, data })!;
            return menu.Select(entry => entry.Item).ToArray();
        }

        var regular = MenuFor(0);
        var marked = MenuFor(1);
        Assert.Contains(actions[0].Target, regular);
        Assert.Contains(actions[1].Target, regular);
        Assert.DoesNotContain(actions[0].Target, marked);
        Assert.DoesNotContain(actions[1].Target, marked);
        Assert.Contains(actions[2].Target, marked);
    });

    [Fact]
    public void CtrlDel_находит_удаление_вне_сокращённого_меню_и_открывает_ручной_ввод()
        => UiThread.Run(() =>
    {
        using var host = new MainHost(_db);
        var chooser = Ops(host).Objects;
        var expected = Assert.Single(chooser.ExecutionActions.OfType<DeleteObjectsViewModel>()
            .Where(a => a.GetType() == typeof(DeleteObjectsViewModel)));
        Assert.DoesNotContain(chooser.Actions, a => a.GetType() == typeof(DeleteObjectsViewModel));
        var found = host.Main.FindPage<DeleteObjectsViewModel>();
        Assert.Same(expected, found);
        found!.RunManualEntry();
        Assert.IsType<ManualDepartureViewModel>(Assert.Single(host.Shell.Contents));
    });

    [Fact]
    public void а_Меню_из_четырёх_окон_выбора()
    {
        MainHost.SeedObject(_db);
        using var host = new MainHost(_db);
        UiThread.Run(() =>
        {
            var ops = Ops(host);
            Assert.Equal("I. Действия", ops.MenuTitle);
            Assert.Equal(new[] { "1. Объекты", "2. Операции", "3. Извещения" },
                ops.Children.Select(c => c.MenuTitle).ToArray());
            // После упрощения окна «Объекты» кнопка предлагает пять основных действий; остальные доступны по контексту.
            Assert.Equal(new[] { "Принять", "Соединить", "Разделить", "Изменить", "Отправить" },
                ops.Objects.Entries.Select(e => e.Text));
            Assert.Equal(5, ops.Objects.Actions.Count);
            Assert.Same(ops.Add, ops.Objects.Entries[0].Target);
            Assert.Equal(new[] { "Исправить", "Отменить", "Детализация" }, ops.OperationsHost.Entries.Select(e => e.Text).ToArray());
            Assert.All(ops.Objects.Actions, a => Assert.Same(ops.Objects, a.Host));
        });
    }

    [Fact]
    public void б_Переход_на_окно_действия_подсвечивает_окно_выбора()
    {
        MainHost.SeedObject(_db);
        using var host = new MainHost(_db);
        UiThread.Run(() =>
        {
            var main = host.Main;
            var ops = Ops(host);
            var split = ops.Objects.Actions.OfType<SplitObjectsViewModel>().First(a => a.GetType() == typeof(SplitObjectsViewModel));

            main.Navigate(split);
            Assert.Same(split, main.SelectedContent);
            Assert.Same(split, ops.Objects.Active);
            Assert.True(ops.Objects.IsSelected);
            Assert.False(split.IsSelected);
            Assert.Equal("Разделить", ops.Objects.ButtonText);

            // Пункт меню показывает выбранное в нём действие.
            main.Navigate(ops.OperationsHost);
            Assert.Same(ops.OperationsHost.Active, main.SelectedContent);
            main.Navigate(ops.Objects);
            Assert.Same(split, main.SelectedContent);
        });
    }

    [Fact]
    public void в_Смена_действия_переносит_поиск_режим_и_субъекта()
    {
        MainHost.SeedObject(_db);
        var stranger = _db.Repo.InsertReturningId("Справочник субъектов", new Dictionary<string, object?> { ["Имя"] = "Пётр" });
        using var host = new MainHost(_db);
        UiThread.Run(() =>
        {
            var main = host.Main;
            var chooser = Ops(host).Objects;
            var merge = chooser.Actions.OfType<MergeObjectsViewModel>().First(a => a.GetType() == typeof(MergeObjectsViewModel));
            var transfer = chooser.Actions.OfType<TransferObjectsViewModel>().Single();

            main.Navigate(merge);
            merge.SearchText = "Обр";
            Assert.True(chooser.SelectNumber(5));           // «Отправить»
            Assert.Same(transfer, main.SelectedContent);
            Assert.Equal("Отправить", chooser.ButtonText);
            Assert.Equal("Обр", transfer.SearchText);
            Assert.True(chooser.SubjectEnabled);

            // Субъект – один на все действия.
            transfer.AdoptSubject(stranger, "Пётр");
            Assert.Equal("Пётр", chooser.SubjectName);

            // Поле субъекта остаётся доступным в общем окне выбора.
            Assert.True(chooser.SelectNumber(2));           // «Соединить»
            Assert.Same(merge, main.SelectedContent);
            Assert.True(chooser.SubjectEnabled);
            Assert.Equal("Пётр", chooser.SubjectName);

            Assert.True(chooser.SelectNumber(5));
            Assert.Same(transfer, main.SelectedContent);
            Assert.Equal("Пётр", transfer.CounterpartyName);
        });
    }

    [Fact]
    public void г_Пустая_база_открывает_доступное_действие()
    {
        using var host = new MainHost(_db);
        UiThread.Run(() =>
        {
            var main = host.Main;
            var chooser = Ops(host).Objects;
            var merge = chooser.Actions.First(a => a.GetType() == typeof(MergeObjectsViewModel));
            Assert.True(merge.IsDimmed);
            Assert.False(chooser.IsDimmed);              // «Передать» и «Удалить» доступны всегда
            Assert.True(Ops(host).OperationsHost.IsDimmed);
            Assert.False(chooser.SelectNumber(2));

            main.Navigate(chooser);
            Assert.IsAssignableFrom<NavItemViewModel>(main.SelectedContent);
            Assert.False(main.SelectedContent!.IsDimmed);
            Assert.Same(chooser, main.SelectedContent.Host);
        });
    }

    [Fact]
    public void д_Правое_меню_объектов_прежние_действия()
    {
        MainHost.SeedObject(_db);
        using var host = new MainHost(_db);
        UiThread.Run(() =>
        {
            var main = host.Main;
            var ops = Ops(host);
            var data = new DataObject(DraggedObject.DragFormat,
                new List<DraggedObject> { new DraggedObject(1, false, false, false) });
            var targets = ((System.Collections.IEnumerable)typeof(MainWindow)
                    .GetMethod("DropTargetsOf", System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic)!
                    .Invoke(null, new object[] { main, data })!)
                .Cast<ValueTuple<NavItemViewModel, NavItemViewModel>>().ToList();

            Assert.DoesNotContain(targets, t => t.Item2 is ActionHostViewModel);
            var merge = ops.Objects.Actions.First(a => a.GetType() == typeof(MergeObjectsViewModel));
            Assert.Contains(targets, t => ReferenceEquals(t.Item2, merge) && ReferenceEquals(t.Item1, ops));
            Assert.Equal("2. Собрать в целое", merge.DropMenuTitle);
            Assert.Equal("1. Добавить (Пл.+)", ops.Add.DropMenuTitle);
        });
    }

    [Fact]
    public void е_Окно_выбора_кнопка_со_списком_и_строка_субъекта()
    {
        MainHost.SeedObject(_db);
        using var host = new MainHost(_db);
        UiThread.Run(() =>
        {
            var main = host.Main;
            var chooser = Ops(host).Objects;
            var merge = chooser.Actions.First(a => a.GetType() == typeof(MergeObjectsViewModel));
            var transfer = chooser.Actions.OfType<TransferObjectsViewModel>().Single();
            main.Navigate(merge);

            var view = new CurrentObjectsView { DataContext = main.SelectedContent };
            var window = new Window { Content = view, Width = 1400, Height = 800, ShowActivated = false,
                WindowStartupLocation = WindowStartupLocation.Manual, Left = -10000, Top = -10000 };
            window.Show();
            UiThread.DoEvents();
            try
            {
                var split = FindAll<ActionSplitButton>(view).Single();
                // С 28.10.2026 прежняя кнопка действий СКРЫТА (решение пользователя; тест 513): её заменяет новая кнопка-список.
                Assert.False(split.IsVisible);
                Assert.Same(chooser, split.Host);
                // Прежних кнопок окна действия нет.
                Assert.DoesNotContain(FindAll<System.Windows.Controls.Button>(view),
                    b => b.IsVisible && Equals(b.Content, "Выбрать для сборки"));
                Assert.Single(FindAll<ObjectMenuButton>(view), b => b.IsVisible);
                // Строка поиска – одна, наверху.
                Assert.Single(FindAll<System.Windows.Controls.TextBox>(view),
                    t => t.IsVisible && t.Style == (Style)Application.Current.FindResource("SearchBox"));

                // Раскладка (07.10.2026): наверху дата-время и «Субъект:», ниже отборы и поиск; растягиваются поле субъекта и
                // поиск – обе строки во всю ширину.
                var search = FindAll<System.Windows.Controls.TextBox>(view)
                    .Single(t => t.IsVisible && t.Style == (Style)Application.Current.FindResource("SearchBox"));
                // Текст субъекта теперь задаётся стилем: сам редактор имеет постоянное имя.
                var subjectBox = Assert.IsType<System.Windows.Controls.TextBox>(view.FindName("HostSubjectBox"));
                Assert.True(subjectBox.IsVisible);
                Assert.True(subjectBox.TranslatePoint(new Point(), view).Y < search.TranslatePoint(new Point(), view).Y);
                // С 27.10.2026 правее «Субъекта:» – «Орудие:» (тест 506): сужение строки они делят между собой.
                var toolBox = (System.Windows.Controls.TextBox)view.FindName("HostToolBox");
                var (searchWas, subjectWas, toolWas) = (search.ActualWidth, subjectBox.ActualWidth, toolBox.ActualWidth);
                window.Width -= 300;   // сужаем: шире экрана окно не растёт
                UiThread.DoEvents();
                Assert.InRange(searchWas - search.ActualWidth, 250, 350);
                Assert.InRange(subjectWas - subjectBox.ActualWidth + toolWas - toolBox.ActualWidth, 250, 350);
                Assert.True(toolBox.TranslatePoint(new Point(), view).X > subjectBox.TranslatePoint(new Point(), view).X);

                // Орудие не по умолчанию – жёлтый фон и крестик, как у «Субъекта:» (тест 508; решение пользователя, 27.10.2026).
                var objects = (ObjectChooserViewModel)chooser;
                var reset = (System.Windows.Controls.Button)view.FindName("ResetHostToolButton");
                Assert.False(reset.IsVisible);
                objects.SetTool(_db.LiveObjectIds()[0], "Образец");
                UiThread.DoEvents();
                Assert.True(reset.IsVisible);
                Assert.Equal("#FFFFF4CE", toolBox.Background.ToString());
                objects.ResetTool();
                UiThread.DoEvents();
                Assert.False(reset.IsVisible);
                Assert.NotEqual("#FFFFF4CE", toolBox.Background.ToString());

                // Смена действия – выделение сохраняется, нижняя таблица очищается (решение пользователя, 18.10.2026; прежде переносилась).
                var grid = (System.Windows.Controls.DataGrid)view.FindName("Grid");
                var row = grid.Items.Cast<System.Data.DataRowView>().First();
                grid.SelectedItem = row;
                var chosenField = typeof(CurrentObjectsView).GetField("_chosen",
                    System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!;
                var chosen = chosenField.GetValue(view)!;
                chosen.GetType().GetMethod("Add")!.Invoke(chosen, new object[] { new[] { row } });
                int ChosenCount() => (int)chosen.GetType().GetProperty("Count")!.GetValue(chosen)!;
                Assert.Equal(1, ChosenCount());
                var id = row["ID"];

                Assert.True(chooser.SelectNumber(5)); // «Отправить»
                view.DataContext = main.SelectedContent;
                UiThread.DoEvents();
                Assert.Same(transfer, view.DataContext);
                Assert.Contains(FindAll<System.Windows.Controls.Button>(split), b => Equals(b.Content, "Отправить"));   // кнопка скрыта (28.10.2026)
                Assert.Equal(0, ChosenCount());
                Assert.Equal(id, ((System.Data.DataRowView)grid.SelectedItem)["ID"]);

                // Ещё раз – и назад: перенос выделения не одноразовый; запомненный выбор «Передать» (KeepChosen) не возвращается.
                chosen.GetType().GetMethod("Add")!.Invoke(chosen, new object[] { new[] { (System.Data.DataRowView)grid.SelectedItem } });
                Assert.True(chooser.SelectNumber(2)); // «Соединить»
                view.DataContext = main.SelectedContent;
                UiThread.DoEvents();
                Assert.Equal(0, ChosenCount());
                Assert.Equal(id, ((System.Data.DataRowView)grid.SelectedItem)["ID"]);

                // Две таблицы у всех действий (07.10.2026): и у «Разрезать» (один объект) нижняя таблица есть.
                var itemsBefore = grid.ItemsSource;
                var regenerated = 0;
                grid.AutoGeneratedColumns += (_, _) => regenerated++;
                var sourceChanges = 0;
                System.ComponentModel.DependencyPropertyDescriptor
                    .FromProperty(System.Windows.Controls.ItemsControl.ItemsSourceProperty, typeof(System.Windows.Controls.DataGrid))
                    .AddValueChanged(grid, (_, _) => sourceChanges++);
                Assert.True(chooser.SelectNumber(3)); // «Разделить»
                view.DataContext = main.SelectedContent;
                UiThread.DoEvents();
                var split2 = (CurrentObjectsViewModel)view.DataContext;
                Assert.True(split2.UsesChosen);
                Assert.Equal(1, split2.ChosenLimit);
                Assert.True(((System.Windows.Controls.DataGrid)view.FindName("ChosenGrid")).IsVisible);
                // Смена действия – как смена отбора: та же таблица, столбцы не пересобираются (не «смаргивает»).
                Assert.Same(itemsBefore, grid.ItemsSource);
                Assert.Equal(0, sourceChanges);   // и мгновения без таблицы не было (прежде – пустая сетка до перечитывания)
                Assert.Equal(0, regenerated);
                Assert.Equal(0, ChosenCount());
            }
            finally
            {
                window.Close();
            }
        });
    }

    [Fact]
    public void ж_Правая_панель_переиспользует_разметку_при_смене_действия()
    {
        MainHost.SeedObject(_db);
        using var host = new MainHost(_db);
        UiThread.Run(() =>
        {
            var main = host.Main;
            var chooser = Ops(host).Objects;
            main.Navigate(chooser.Actions.First(a => a.GetType() == typeof(MergeObjectsViewModel)));

            // Как правая панель главного окна (MainWindow.xaml, PageHost): содержимое – SelectedContent через PageContentConverter.
            var pane = new System.Windows.Controls.ContentControl { DataContext = main };
            pane.SetBinding(System.Windows.Controls.ContentControl.ContentProperty,
                new System.Windows.Data.Binding(nameof(MainViewModel.SelectedContent)) { Converter = PageContentConverter.Instance });
            var window = new Window { Content = pane, Width = 1400, Height = 800, ShowActivated = false,
                WindowStartupLocation = WindowStartupLocation.Manual, Left = -10000, Top = -10000 };
            window.Show();
            UiThread.DoEvents();
            try
            {
                var before = FindAll<CurrentObjectsView>(pane).Single();
                var grid = (System.Windows.Controls.DataGrid)before.FindName("Grid");
                var regenerated = 0;
                grid.AutoGeneratedColumns += (_, _) => regenerated++;
                var opacityDips = 0;
                System.ComponentModel.DependencyPropertyDescriptor
                    .FromProperty(UIElement.OpacityProperty, typeof(System.Windows.Controls.DataGrid))
                    .AddValueChanged(grid, (_, _) => { if (grid.Opacity < 1) opacityDips++; });

                var log = new List<string>();
                // «8. Актуализировать» без плановых объектов притушен – его нет.
                foreach (var number in Enumerable.Range(1, chooser.Entries.Count))   // с 09.10.2026 в начале списка – три отчёта-списка и «Добавить» (0)
                {
                    Assert.True(chooser.SelectNumber(number), number.ToString());
                    UiThread.DoEvents();
                    log.Add($"{number}: {regenerated} [{string.Join(",", ((System.Data.DataView)grid.ItemsSource).Table!.Columns.Cast<System.Data.DataColumn>().Select(c => c.ColumnName))}]");
                    Assert.Same(before, FindAll<CurrentObjectsView>(pane).Single());
                }

                Assert.True(regenerated == 0, string.Join(" | ", log));
                Assert.Equal(0, regenerated);
                Assert.Equal(0, opacityDips);
            }
            finally
            {
                window.Close();
            }
        });
    }

    /// <summary>
    /// Новое меню группирует действия; проверяем сохранность выбранных строк при сборе списка.
    /// </summary>
    [Fact]
    public void ж2_Число_строк_нижней_таблицы_проверяет_кнопка()
    {
        foreach (var name in new[] { "Стол", "Стул" })
        {
            var n = DateTime.Now.AddMinutes(-5);
            var m = new DateTime(n.Year, n.Month, n.Day, n.Hour, n.Minute, n.Second);
            var reference = _db.Repo.InsertReturningId("Справочник объектов", new Dictionary<string, object?> { ["Название"] = name });
            _db.Repo.AddObjectsWithMerge(_db.Me, null, m, new[] { new AL.Data.ObjectAddData(reference, m, 1, null, null) },
                Array.Empty<AL.Data.PhaseValueData>(), Array.Empty<AL.Data.PhaseValueData>());
        }

        using var host = new MainHost(_db);
        UiThread.Run(() =>
        {
            var main = host.Main;
            var chooser = Ops(host).Objects;
            var split = chooser.ExecutionActions.OfType<SplitObjectsViewModel>().Single(a => a.GetType() == typeof(SplitObjectsViewModel));
            main.Navigate(split);
            var view = new CurrentObjectsView { DataContext = main.SelectedContent };
            var window = new Window { Content = view, Width = 1400, Height = 800, ShowActivated = false,
                WindowStartupLocation = WindowStartupLocation.Manual, Left = -10000, Top = -10000 };
            window.Show();
            UiThread.DoEvents();
            try
            {
                var vm = (CurrentObjectsViewModel)view.DataContext;
                vm.ViewModeCode = 0;
                UiThread.DoEvents();
                Assert.Equal(1, vm.ChosenLimit);
                Assert.Equal(0, vm.AddLimit);
                var grid = (System.Windows.Controls.DataGrid)view.FindName("Grid");
                var add = (System.Windows.Controls.Button)view.FindName("AddToChosenBtn");
                var chosen = typeof(CurrentObjectsView).GetField("_chosen",
                    System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.GetValue(view)!;
                int ChosenCount() => (int)chosen.GetType().GetProperty("Count")!.GetValue(chosen)!;

                foreach (var row in grid.Items.Cast<System.Data.DataRowView>().ToList())
                {
                    grid.SelectedItem = row;
                    UiThread.DoEvents();
                    Assert.True(add.IsEnabled);
                    add.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
                    UiThread.DoEvents();
                }

                Assert.Equal(2, ChosenCount());   // при добавлении – без отказа
                Assert.Empty(host.Dialog.Messages);

                // Строки остаются выбранными до нажатия соответствующей кнопки нового меню.
                Assert.Equal(2, ChosenCount());
                Assert.Equal(new[] { "Разделить", "Изменить", "Соединить" },
                    ((ObjectChooserViewModel)chooser).ObjectMenu!.Entries.Select(e => e.Text));
            }
            finally
            {
                window.Close();
            }
        });
    }

    /// <summary>
    /// ТЕСТ 418 (ошибка пользователя, 21.10.2026): запись окном Ctrl+Insert / Ctrl+Delete, открытым поверх «1. Объекты», возвращает окно
    /// выбора на «Текущие объекты», как всякое действие (MainViewModel.AfterManualEntry); поверх другой страницы – страница прежняя.
    /// </summary>
    [Fact]
    public void Тест418_после_CtrlInsert_Текущие_объекты()
    {
        MainHost.SeedObject(_db);
        using var host = new MainHost(_db);
        UiThread.Run(() =>
        {
            var main = host.Main;
            var chooser = Ops(host).Objects;
            main.Navigate(chooser.Entries[0].Target);
            Assert.True(chooser.SelectNumber(5));                               // «Отправить»
            Assert.NotSame(chooser.Entries[0], chooser.ActiveEntry);
            var add = main.FindPage<AddObjectsViewModel>()!;
            main.AfterManualEntry(add);
            Assert.Same(chooser.Entries[0], chooser.ActiveEntry);
            Assert.Same(chooser.Entries[0].Target, main.SelectedContent);

            var operations = Ops(host).OperationsHost;
            main.Navigate(operations);
            var page = main.SelectedContent;
            main.AfterManualEntry(add);
            Assert.Same(page, main.SelectedContent);
        });
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Ручной_ввод_по_горячей_клавише_обновляет_операции(bool adding)
    {
        MainHost.SeedObject(_db);
        using var host = new MainHost(_db);
        UiThread.Run(() =>
        {
            var main = host.Main;
            main.Navigate(Ops(host).OperationsHost);
            var operations = Assert.IsAssignableFrom<CurrentOperationsViewModel>(main.SelectedContent);
            // Ручной момент сохраняется; автоматическое «сейчас» проверяет OperationsAfterActionTests.
            operations.Activate(); // как при показе CurrentOperationsView
            operations.FilterDate = DateTime.Today.AddDays(1);
            operations.FilterTime = "23:59";
            operations.DemandLoad();
            operations.Load();
            var previous = Assert.Single(operations.View!.Cast<System.Data.DataRowView>());
            var filterDate = operations.FilterDate;
            var menu = main.FindPage<ObjectChooserViewModel>()!.ObjectMenu!;
            host.Shell.Answer = content =>
            {
                if (content is ManualDepartureViewModel editor)
                {
                    Assert.False(adding);
                    editor.ObjectFields.Single(f => f.Name == "Название").Value = "Образец";
                    editor.ObjectFields.Single(f => f.Name == Measures.Qty.Field).Value = "1";
                    return editor.TryCommit();
                }

                Assert.True(adding);
                var panel = Assert.IsType<TabbedAddPanel>(content);
                const System.Reflection.BindingFlags flags =
                    System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
                var records = (List<ObjectTab>)typeof(TabbedAddPanel).GetField("_records", flags)!.GetValue(panel)!;
                var fields = Assert.Single(records).Fields;
                fields.Single(f => f.Name == "Название").Value = "Образец";
                fields.Single(f => f.Name == Measures.Qty.Field).Value = "1";
                var closed = host.Shell.Closed;
                typeof(TabbedAddPanel).GetMethod("OnOk", flags)!.Invoke(panel, new object[] { panel, new RoutedEventArgs() });
                return host.Shell.Closed > closed;
            };

            var kind = adding ? ObjectMenuKind.Add : ObjectMenuKind.Delete;
            Assert.True(menu.Run(null, Array.Empty<System.Data.DataRowView>(), blank: true, menu.EntryFor(kind)),
                string.Join(" | ", host.Dialog.Messages));

            Assert.Same(previous, Assert.Single(operations.View.Cast<System.Data.DataRowView>()));
            CurrentObjectsViewModel action = adding ? main.FindPage<AddObjectsViewModel>()! : main.FindPage<DeleteObjectsViewModel>()!;
            main.AfterManualEntry(action);

            Assert.Same(operations, main.SelectedContent);
            Assert.Equal(filterDate, operations.FilterDate);
            // Служебные операции также видны: повторное добавление создаёт автосоединение (20).
            Assert.Equal(adding ? new[] { 1, 1, 20 } : new[] { 1, 14 },
                operations.View.Cast<System.Data.DataRowView>()
                    .Select(r => Convert.ToInt32(r["Номер операции"])).OrderBy(n => n));
            Assert.Equal(adding ? 20 : 14, Convert.ToInt32(operations.View[0]["Номер операции"]));
        });
    }

    /// <summary>
    /// ТЕСТ 419 (решение пользователя, 21.10.2026: «по правому меню открывается вдвое дольше, чем кнопкой»): правое меню на действие
    /// того же окна выбора открывает второе окно сразу по строкам пробы, без перехода и перестройки списка
    /// (CurrentObjectsView.RunFromMenu). «Назад» – false (зовущий идёт прежним путём, без повторного запуска), выполнено – true, окно
    /// выбора на «Текущих объектах».
    /// </summary>
    [Fact]
    public void Тест419_правое_меню_второе_окно_сразу()
    {
        var n0 = DateTime.Now.AddMinutes(-5);
        var m = new DateTime(n0.Year, n0.Month, n0.Day, n0.Hour, n0.Minute, n0.Second);
        for (var i = 0; i < 300; i++)
        {
            var reference = _db.Repo.InsertReturningId("Справочник объектов", new Dictionary<string, object?> { ["Название"] = "Объект " + i });
            _db.Repo.AddObjectsWithMerge(_db.Me, null, m, new[] { new AL.Data.ObjectAddData(reference, m, 1, null, null) },
                Array.Empty<AL.Data.PhaseValueData>(), Array.Empty<AL.Data.PhaseValueData>());
        }

        using var host = new MainHost(_db);
        UiThread.Run(() =>
        {
            var main = host.Main;
            var chooser = Ops(host).Objects;
            main.Navigate(chooser.Entries[0].Target);
            var pane = new System.Windows.Controls.ContentControl { DataContext = main };
            pane.SetBinding(System.Windows.Controls.ContentControl.ContentProperty,
                new System.Windows.Data.Binding(nameof(MainViewModel.SelectedContent)) { Converter = PageContentConverter.Instance });
            var window = new Window { Content = pane, Width = 1400, Height = 800, ShowActivated = false,
                WindowStartupLocation = WindowStartupLocation.Manual, Left = -10000, Top = -10000 };
            window.Show();
            UiThread.DoEvents();
            try
            {
                var current = (CurrentObjectsViewModel)main.SelectedContent!;
                var view = FindAll<CurrentObjectsView>(pane).Single();
                var modify = (CurrentObjectsViewModel)chooser.Actions.First(a => a.GetType() == typeof(ModifyObjectsViewModel));
                var id = Convert.ToInt32(current.View![5]["ID"]);
                var dataBefore = current.View!.Table;
                var opened = new List<object>();
                host.Shell.Answer = c => { opened.Add(c); return false; };

                var sw = System.Diagnostics.Stopwatch.StartNew();
                Assert.False(view.RunFromMenu(modify, new[] { id }));      // «Назад» во втором окне
                var elapsed = sw.ElapsedMilliseconds;
                Assert.IsType<ModifyOperationViewModel>(Assert.Single(opened));
                Assert.Same(current, main.SelectedContent);                // перехода не было
                Assert.Same(dataBefore, current.View!.Table);              // список показанного не подменён
                Assert.Equal(300, current.View!.Count);
                System.IO.File.WriteAllText(System.IO.Path.Combine(System.IO.Path.GetTempPath(), "probe-menu.txt"), $"прямой путь до окна и назад: {elapsed} мс");

                host.Shell.Answer = c => { opened.Add(c); return true; };
                main.Navigate(chooser.ExecutionActions.First(a => a.GetType() == typeof(DeleteObjectsViewModel)));
                UiThread.DoEvents();
                var deleting = (CurrentObjectsViewModel)main.SelectedContent!;
                view = FindAll<CurrentObjectsView>(pane).Single();
                id = Convert.ToInt32(deleting.View![5]["ID"]);
                Assert.True(view.RunFromMenu(modify, new[] { id }));
                for (var i = 0; i < 5; i++) UiThread.DoEvents();
                Assert.Same(chooser.Entries[0], chooser.ActiveEntry);
            }
            finally
            {
                window.Close();
            }
        });
    }

    private static List<T> FindAll<T>(DependencyObject root) where T : DependencyObject
    {
        var found = new List<T>();
        var count = System.Windows.Media.VisualTreeHelper.GetChildrenCount(root);
        for (var i = 0; i < count; i++)
        {
            var child = System.Windows.Media.VisualTreeHelper.GetChild(root, i);
            if (child is T t)
            {
                found.Add(t);
            }

            found.AddRange(FindAll<T>(child));
        }

        return found;
    }

    /// <summary>
    /// ТЕСТ 300 (решение пользователя, 15.10.2026): «1. Объекты» – после выполнения действия или отчёта окно выбора возвращается на
    /// «1. Текущие объекты» (ActionHostViewModel.ReturnToFirst; вызов – CurrentObjectsView.RunWatched после успешного действия и после
    /// показа отчёта «Трассировки» с кнопки-списка; главное окно в тестах не строится – вызов закреплён исходником).
    /// </summary>
    [Fact]
    public void Тест300_после_действия_Текущие_объекты()
    {
        MainHost.SeedObject(_db);
        using var host = new MainHost(_db);
        UiThread.Run(() =>
        {
            var main = host.Main;
            var chooser = Ops(host).Objects;
            main.Navigate(chooser.Entries[0].Target);
            Assert.True(chooser.SelectNumber(2));                               // «Соединить»
            Assert.IsType<MergeObjectsViewModel>(main.SelectedContent);
            chooser.ReturnToFirst();
            Assert.Same(chooser.Entries[0], chooser.ActiveEntry);
            Assert.Same(chooser.Entries[0].Target, main.SelectedContent);

            var dir = System.AppContext.BaseDirectory;
            while (dir is not null && !System.IO.File.Exists(System.IO.Path.Combine(dir, "src", "AL", "AL.csproj")))
            {
                dir = System.IO.Path.GetDirectoryName(dir);
            }

            var code = System.IO.File.ReadAllText(System.IO.Path.Combine(dir!, "src", "AL", "Views", "CurrentObjectsView.xaml.cs"));
            // Успешное действие – переход СРАЗУ, без отрисовки списка действия (тест 393, «смаргивание», 19.10.2026).
            Assert.Matches(@"if \(ran\)\s*\{[^}]*?ReturnToCurrentObjects\(now: true\);", code);   // перед ним – просьба о курсоре (21.10.2026)
            Assert.Matches(@"if \(shown\)\s*\{\s*ReturnToCurrentObjects\(\);", code);        // показанный отчёт «Трассировки»
            Assert.Contains("Host: ObjectChooserViewModel host", code);                    // только «1. Объекты»
            // Тест 350 (решение пользователя, 18.10.2026): после действия и закрытого отчёта нижняя таблица очищается.
            Assert.Matches(@"ObjectChooserViewModel host \} vm\)\s*\{\s*//[^\n]*\n\s*ClearChosenFully\(vm\);", code);
        });
    }

    /// <summary>
    /// Тест 308 проверяет умолчания отбора «Ст» у моделей действий, которые теперь
    /// используются отдельно от сокращённого списка «1. Объекты».
    /// </summary>
    [Fact]
    public void Тест308_Ст_по_умолчанию_у_моделей_работы_и_потребления()
    {
        MainHost.SeedObject(_db);
        using var host = new MainHost(_db);
        UiThread.Run(() =>
        {
            var ops = Ops(host);
            var work = ops.Objects.ExecutionActions.OfType<WorkToolsViewModel>().Single();
            var consume = ops.Objects.ExecutionActions.OfType<ConsumeObjectsViewModel>().Single();
            Assert.DoesNotContain(work, ops.Objects.Actions);
            Assert.DoesNotContain(consume, ops.Objects.Actions);

            work.ApplyDefaultArticle();
            Assert.Null(work.FilterArticle);                            // умолчания нет (18.10.2026)
            Assert.True(work.ArticleFilterEnabled);
            work.FilterArticle = null;                                  // не заперт
            Assert.Null(work.FilterArticle);
            work.FilterArticle = AL.Data.ObjectArticle.Tools;
            work.ResetFiltersCommand.Execute(null);
            Assert.Null(work.FilterArticle);                            // сброс – «Все» (замечание пользователя)

            consume.ApplyDefaultArticle();
            Assert.Equal(AL.Data.ObjectArticle.LabourOrConsumptionSubjects, consume.FilterArticle);
            consume.FilterArticle = AL.Data.ObjectArticle.Stocks;
            Assert.Equal(AL.Data.ObjectArticle.Stocks, consume.FilterArticle);
            consume.ApplyDefaultArticle();
            Assert.Equal(AL.Data.ObjectArticle.LabourOrConsumptionSubjects, consume.FilterArticle);
        });
    }
    [Fact]
    public void Смена_действия_операций_сохраняет_выбранную_запись()
        => UiThread.Run(() =>
        {
            MainHost.SeedObject(_db);
            using var host = new MainHost(_db);
            var chooser = Ops(host).OperationsHost;
            host.Main.Navigate(chooser);
            var current = Assert.IsAssignableFrom<CurrentOperationsViewModel>(host.Main.SelectedContent);
            current.Activate();
            current.DemandLoad();
            current.Load();
            var row = Assert.Single(current.View!.Cast<System.Data.DataRowView>());
            current.SelectedRow = row;
            var id = Convert.ToInt32(row["ID"]);
            var next = chooser.Entries.First(e => !ReferenceEquals(e.Target, current) && !e.Target.IsDimmed);
            Assert.True(chooser.Select(next));
            var target = Assert.IsAssignableFrom<CurrentOperationsViewModel>(host.Main.SelectedContent);
            target.Activate();
            target.DemandLoad();
            target.Load();
            Assert.NotNull(target.SelectedRow);
            Assert.Equal(id, Convert.ToInt32(target.SelectedRow["ID"]));
        });    [Fact]
    public void Меню_действий_операций_сохраняет_синее_выделение_средней_записи()
    {
        var now = DateTime.Now.AddMinutes(-10);
        var time = new DateTime(now.Year, now.Month, now.Day, now.Hour, now.Minute, now.Second);
        for (var i = 0; i < 3; i++)
        {
            var reference = _db.Repo.InsertReturningId("Справочник объектов",
                new Dictionary<string, object?> { ["Название"] = "Проверка выбора " + i });
            _db.Repo.AddObjectsWithMerge(_db.Me, null, time.AddMinutes(i),
                new[] { new ObjectAddData(reference, time.AddMinutes(i), 1, null, null) },
                Array.Empty<PhaseValueData>(), Array.Empty<PhaseValueData>());
        }
        using var host = new MainHost(_db);
        UiThread.Run(() =>
        {
            var chooser = Ops(host).OperationsHost;
            host.Main.Navigate(chooser);
            var pane = new System.Windows.Controls.ContentControl { DataContext = host.Main };
            pane.SetBinding(System.Windows.Controls.ContentControl.ContentProperty,
                new System.Windows.Data.Binding(nameof(MainViewModel.SelectedContent)) { Converter = PageContentConverter.Instance });
            var window = new Window { Content = pane, Width = 1400, Height = 800,
                WindowStartupLocation = WindowStartupLocation.Manual, Left = -10000, Top = -10000 };
            window.Show();
            UiThread.DoEvents();
            System.Windows.Controls.ContextMenu? openedMenu = null;
            try
            {
                var view = FindAll<CurrentOperationsView>(pane).Single();
                var grid = (System.Windows.Controls.DataGrid)view.FindName("Grid");
                Assert.True(grid.Items.Count >= 3);
                var row = (System.Data.DataRowView)grid.Items[1];
                var id = Convert.ToInt32(row["ID"]);
                grid.SelectedItem = row;
                // Меню проверяем после активации окна и фокуса в видимой ячейке:
                // Show и отложенный FocusCurrentCell не гарантируют это после других WPF-окон.
                window.Activate();
                var columnIndex = grid.Columns.IndexOf(grid.Columns.First(c => c.Visibility == Visibility.Visible));
                PickerNavigation.FocusCell(grid, 1, columnIndex);
                UiThread.DoEvents();
                Assert.True(grid.IsKeyboardFocusWithin, "Перед открытием меню фокус должен быть в таблице операций");
                AssertBlue(grid);
                var button = FindAll<ActionSplitButton>(view).Single();
                var menu = openedMenu = button.OpenList()!;
                // Проверяем выделение, а не захват мыши рабочего стола: другое окно
                // может забрать активацию у вынесенного за экран тестового окна.
                // Закрытие меню ниже выполняем явно, после проверки его содержимого.
                menu.StaysOpen = true;
                UiThread.DoEvents();
                Assert.True(menu.IsOpen);
                Assert.Equal(id, Convert.ToInt32(((System.Data.DataRowView)grid.SelectedItem)["ID"]));
                AssertBlue(grid);
                var index = chooser.Entries.ToList().FindIndex(e => !ReferenceEquals(e.Target, chooser.Active) && !e.Target.IsDimmed);
                var item = menu.Items.OfType<System.Windows.Controls.MenuItem>().ElementAt(index);
                item.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.MenuItem.ClickEvent));
                menu.IsOpen = false;
                for (var i = 0; i < 5; i++) UiThread.DoEvents();
                view = FindAll<CurrentOperationsView>(pane).Single();
                grid = (System.Windows.Controls.DataGrid)view.FindName("Grid");
                Assert.Equal(id, Convert.ToInt32(((System.Data.DataRowView)grid.SelectedItem)["ID"]));
                Assert.True(grid.IsKeyboardFocusWithin);
                AssertBlue(grid);
            }
            finally
            {
                if (openedMenu is not null) openedMenu.IsOpen = false;
                window.Close();
            }
        });

        static void AssertBlue(System.Windows.Controls.DataGrid grid)
        {
            grid.UpdateLayout();
            var row = Assert.IsType<System.Windows.Controls.DataGridRow>(grid.ItemContainerGenerator.ContainerFromItem(grid.SelectedItem));
            var cell = FindAll<System.Windows.Controls.DataGridCell>(row).First(c => c.IsSelected && c.IsVisible);
            var brush = Assert.IsType<System.Windows.Media.SolidColorBrush>(cell.Background);
            Assert.Equal(SystemColors.HighlightColor, brush.Color);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Меню_действий_объектов_сохраняет_синее_выделение_средней_записи(bool trace)
    {
        var now = DateTime.Now.AddMinutes(-10);
        var time = new DateTime(now.Year, now.Month, now.Day, now.Hour, now.Minute, now.Second);
        for (var i = 0; i < 3; i++)
        {
            var reference = _db.Repo.InsertReturningId("Справочник объектов",
                new Dictionary<string, object?> { ["Название"] = "Проверка выбора " + i });
            _db.Repo.AddObjectsWithMerge(_db.Me, null, time.AddMinutes(i),
                new[] { new ObjectAddData(reference, time.AddMinutes(i), 1, null, null) },
                Array.Empty<PhaseValueData>(), Array.Empty<PhaseValueData>());
        }
        using var host = new MainHost(_db);
        UiThread.Run(() =>
        {
            var reports = AL.Services.UserSettings.Current.SavedTraceReports;
            var chosenReport = AL.Services.UserSettings.Current.ChosenTraceReport;
            var chooser = Ops(host).Objects;
            host.Main.Navigate(chooser.Entries[0].Target);
            var current = Assert.IsAssignableFrom<CurrentObjectsViewModel>(host.Main.SelectedContent);
            current.IsFormMode = false;
            current.IsIconMode = false;
            var pane = new System.Windows.Controls.ContentControl { DataContext = host.Main };
            pane.SetBinding(System.Windows.Controls.ContentControl.ContentProperty,
                new System.Windows.Data.Binding(nameof(MainViewModel.SelectedContent)) { Converter = PageContentConverter.Instance });
            var window = new Window { Content = pane, Width = 1400, Height = 800,
                WindowStartupLocation = WindowStartupLocation.Manual, Left = -10000, Top = -10000 };
            window.Show();
            current.IsFormMode = false;
            current.IsIconMode = false;
            UiThread.DoEvents();
            System.Windows.Controls.ContextMenu? openedMenu = null;
            try
            {
                AL.Services.UserSettings.Current.SavedTraceReports = new()
                {
                    new AL.Services.SavedTraceReport { Name = "Проверка выделения" }
                };
                AL.Services.UserSettings.Current.ChosenTraceReport = "Проверка выделения";
                AL.Services.TraceReportStore.Reload();
                var view = FindAll<CurrentObjectsView>(pane).Single();
                var grid = (System.Windows.Controls.DataGrid)view.FindName("Grid");
                Assert.True(grid.IsVisible, "Таблица объектов должна быть видна");
                Assert.True(grid.Items.Count >= 3);
                var row = (System.Data.DataRowView)grid.Items[1];
                var id = Convert.ToInt32(row["ID"]);
                grid.SelectedItem = row;
                window.Activate();
                var columnIndex = grid.Columns.IndexOf(grid.Columns.First(c => c.Visibility == Visibility.Visible));
                PickerNavigation.FocusCell(grid, 1, columnIndex);
                UiThread.DoEvents();
                AssertBlue(grid);
                var menu = openedMenu = trace ? FindAll<TraceReportButton>(view).Single().OpenList()
                    : FindAll<ObjectMenuButton>(view).Single().OpenList()!;
                // Открытым меню управляет тест; посторонний ввод рабочего стола
                // не должен закрыть его до проверки активного цвета выделения.
                menu.StaysOpen = true;
                UiThread.DoEvents();
                Assert.True(menu.IsOpen);
                Assert.Equal(id, Convert.ToInt32(((System.Data.DataRowView)grid.SelectedItem)["ID"]));
                AssertBlue(grid);
                menu.IsOpen = false;
                for (var i = 0; i < 5; i++) UiThread.DoEvents();
                view = FindAll<CurrentObjectsView>(pane).Single();
                grid = (System.Windows.Controls.DataGrid)view.FindName("Grid");
                Assert.Equal(id, Convert.ToInt32(((System.Data.DataRowView)grid.SelectedItem)["ID"]));
                Assert.True(grid.IsKeyboardFocusWithin);
                AssertBlue(grid);
            }
            finally
            {
                if (openedMenu is not null) openedMenu.IsOpen = false;
                window.Close();
                AL.Services.UserSettings.Current.SavedTraceReports = reports;
                AL.Services.UserSettings.Current.ChosenTraceReport = chosenReport;
                AL.Services.TraceReportStore.Reload();
            }
        });

        static void AssertBlue(System.Windows.Controls.DataGrid grid)
        {
            grid.UpdateLayout();
            var row = Assert.IsType<System.Windows.Controls.DataGridRow>(grid.ItemContainerGenerator.ContainerFromItem(grid.SelectedItem));
            var cell = FindAll<System.Windows.Controls.DataGridCell>(row).First(c => c.IsSelected && c.IsVisible);
            var brush = Assert.IsType<System.Windows.Media.SolidColorBrush>(cell.Background);
            Assert.Equal(SystemColors.HighlightColor, brush.Color);
        }
    }}
