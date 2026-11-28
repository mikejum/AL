using System.Data;
using System.Data.OleDb;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using AL.ViewModels;
using AL.Views;
using Xunit;
using Xunit.Abstractions;

namespace AL.Tests;

/// <summary>
/// ТЕСТ 188 (в ветке choose – 181) – ЗАМЕР, А НЕ ПРОВЕРКА (решение пользователя, 08.10.2026): что будет со списком объектов при 50 тысячах
/// записей. База засевается напрямую запросами (копии одного настоящего объекта, у каждого своё название), окно «Все
/// объекты» («Отчёты → 1. Выбрать объект») показывается в правой панели, как в главном окне (PageCache). Замеры – на
/// 5 000 и на 50 000 объектов: первый показ, возврат, запрос Access, поиск, режим «Иконки» (на части списка – он не
/// виртуализирован), память. Итог – в выводе теста и в %TEMP%\AL-big-list.txt.
/// ЗАПУСК ТОЛЬКО ПО ПРОСЬБЕ: засев 50 000 объектов идёт минуты – тест пропускается без переменной среды AL_MEASURE_BIG=1.
/// </summary>
[Collection("Настройки программы")]
public sealed class BigListMeasureTests : IDisposable
{
    private readonly TestBase _db;
    private readonly ITestOutputHelper _out;
    private readonly List<string> _report = new();

    public BigListMeasureTests(ITestOutputHelper output)
    {
        _db = new TestBase();
        _out = output;
    }

    public void Dispose() => _db.Dispose();

    [Fact]
    public void Замер_списка_на_50_тысячах()
    {
        if (Environment.GetEnvironmentVariable("AL_MEASURE_BIG") != "1")
        {
            return;
        }

        var wasNumberUnit = AL.Services.UserSettings.Current.NumberUnitMode;
        // У пользователя новый интерфейс величин включён всегда (UserSettings.ForceNewInterface).
        AL.Services.UserSettings.Current.NumberUnitMode = true;
        try
        {
            MainHost.SeedObject(_db);
            var seeded = 1;
            foreach (var target in new[] { 5_000, 50_000 })
            {
                var sw = Stopwatch.StartNew();
                Seed(target - seeded, seeded);
                _report.Add($"=== {target} объектов (засев {target - seeded} – {sw.Elapsed.TotalSeconds:0.0} с) ===");
                seeded = target;
                Measure(target);
            }
        }
        finally
        {
            AL.Services.UserSettings.Current.NumberUnitMode = wasNumberUnit;
            var text = string.Join(Environment.NewLine, _report);
            _out.WriteLine(text);
            File.WriteAllText(Path.Combine(Path.GetTempPath(), "AL-big-list.txt"), text);
        }
    }

    /// <summary>
    /// НАЙДЕННАЯ ПРИЧИНА (09.10.2026): плитка иконок не виртуализирована и строила элемент на каждую запись и скрытой.
    /// Теперь в режиме «Таблица» она к списку не привязана; в «Иконках» – привязана; выделенная запись при переключении
    /// режимов не теряется. Проверка обычная, без засева.
    /// </summary>
    [Fact]
    public void Скрытая_плитка_иконок_не_привязана_к_списку()
    {
        MainHost.SeedObject(_db);
        Seed(4, 1);
        using var host = new MainHost(_db);
        UiThread.Run(() =>
        {
            var main = host.Main;
            var all = ObjectListTestFactory.All(main.Reports.Objects);
            main.Navigate(all);
            all.ViewModeCode = 0;
            var pane = new PageCache { DataContext = main };
            pane.SetBinding(PageCache.PageProperty, new System.Windows.Data.Binding(nameof(MainViewModel.SelectedContent)));
            var window = new Window { Content = pane, Width = 1400, Height = 800, ShowActivated = false,
                WindowStartupLocation = WindowStartupLocation.Manual, Left = -10000, Top = -10000 };
            window.Show();
            Idle();
            try
            {
                var view = FindAll<CurrentObjectsView>((DependencyObject)pane.Child).Single();
                var icons = (ListBox)view.FindName("IconList");
                var grid = (DataGrid)view.FindName("Grid");
                Assert.Equal(5, grid.Items.Count);
                Assert.Empty(icons.Items);                 // таблица – плитка пуста

                var second = grid.Items.Cast<DataRowView>().ElementAt(1);
                all.SelectedRow = second;
                Idle();
                all.ViewModeCode = 4;
                Idle();
                Assert.Equal(5, icons.Items.Count);         // иконки – весь список
                Assert.Same(second, all.SelectedRow);
                Assert.Same(second, icons.SelectedItem);

                all.ViewModeCode = 0;
                Idle();
                Assert.Empty(icons.Items);
                Assert.Same(second, all.SelectedRow);       // выделение не стёрто отвязкой
            }
            finally
            {
                all.ViewModeCode = 0;
                window.Close();
            }
        });
    }

    /// <summary>
    /// ТЕСТ 189 (в ветке – 182) – ВИРТУАЛИЗИРОВАННАЯ ПЛИТКА ИКОНОК (решение пользователя, 09.10.2026; IconWrapPanel): на 300 объектах строятся
    /// только видимые иконки (и строка про запас) во всех трёх видах; Home/End и стрелки ведут к иконке и выделяют её (и
    /// непостроенную), прокрутка к иконке её строит; «Список» – столбцами (сосед справа – через столбец), прочие – строками.
    /// </summary>
    [Fact]
    public void Тест189_виртуализированная_плитка_иконок()
    {
        MainHost.SeedObject(_db);
        Seed(299, 1);
        using var host = new MainHost(_db);
        UiThread.Run(() =>
        {
            var main = host.Main;
            var all = ObjectListTestFactory.All(main.Reports.Objects);
            main.Navigate(all);
            all.IconSize = 0;
            all.ViewModeCode = 4;
            var pane = new PageCache { DataContext = main };
            pane.SetBinding(PageCache.PageProperty, new System.Windows.Data.Binding(nameof(MainViewModel.SelectedContent)));
            var window = new Window { Content = pane, Width = 1400, Height = 800, ShowActivated = true,
                WindowStartupLocation = WindowStartupLocation.Manual, Left = -10000, Top = -10000 };
            window.Show();
            Idle();
            try
            {
                var view = FindAll<CurrentObjectsView>((DependencyObject)pane.Child).Single();
                var list = (ListBox)view.FindName("IconList");
                Assert.Equal(300, list.Items.Count);

                void Press(Key key)
                {
                    var source = PresentationSource.FromVisual(list)!;
                    var focused = (UIElement?)Keyboard.FocusedElement ?? list;
                    focused.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, source, 0, key) { RoutedEvent = Keyboard.PreviewKeyDownEvent });
                    Idle();
                }

                foreach (var size in new[] { 0, 1, 2 })
                {
                    all.IconSize = size;
                    Idle();
                    var panel = FindAll<IconWrapPanel>(list).Single();
                    Assert.Equal(size == 2 ? Orientation.Vertical : Orientation.Horizontal, panel.Orientation);
                    Assert.InRange(panel.RealizedCount, 1, 150);   // не все 300

                    // Home – первая, End – последняя (непостроенная) – выделена, построена, с фокусом.
                    // Прокрутка списка после смены вида сохраняется (её держит ScrollViewer) – фокус на любую построенную иконку.
                    var shown = Enumerable.Range(0, 300).First(i => list.ItemContainerGenerator.ContainerFromIndex(i) is not null);
                    ((ListBoxItem)list.ItemContainerGenerator.ContainerFromIndex(shown)).Focus();
                    Press(Key.Home);
                    Assert.Same(list.Items[0], list.SelectedItem);
                    Assert.True(list.ItemContainerGenerator.ContainerFromIndex(0) is not null, $"вид {size}: после Home смещение {panel.HorizontalOffset}/{panel.VerticalOffset}, построено {panel.RealizedCount}");
                    Press(Key.End);
                    Assert.Same(list.Items[299], list.SelectedItem);
                    Assert.True(list.ItemContainerGenerator.ContainerFromIndex(299) is not null,
                        $"вид {size}: после End смещение {panel.HorizontalOffset}/{panel.VerticalOffset}, протяжённость {panel.ExtentWidth}x{panel.ExtentHeight}, " +
                        $"окно {panel.ViewportWidth}x{panel.ViewportHeight}, построено {panel.RealizedCount}, фокус {Keyboard.FocusedElement}");
                    Assert.InRange(panel.RealizedCount, 1, 150);
                    Press(Key.Home);
                    Assert.Same(list.Items[0], list.SelectedItem);

                    // Соседи: вдоль строки (у «Списка» – вдоль столбца) – следующая, поперёк – через строку (столбец).
                    Press(size == 2 ? Key.Down : Key.Right);
                    Assert.Same(list.Items[1], list.SelectedItem);
                    Press(size == 2 ? Key.Right : Key.Down);
                    Assert.True(list.SelectedIndex > 2, $"вид {size}: {list.SelectedIndex}");

                    // Прокрутка к иконке строит её.
                    list.ScrollIntoView(list.Items[150]);
                    Idle();
                    Assert.NotNull(list.ItemContainerGenerator.ContainerFromIndex(150));
                }
            }
            finally
            {
                all.ViewModeCode = 0;
                all.IconSize = 0;
                window.Close();
            }
        });
    }

    /// <summary>
    /// ПОИСК КВАДРАТИЧНОЙ РАБОТЫ (решение пользователя, 09.10.2026): на 3 000 объектов – уход из «Все объекты» и возврат в
    /// запомненное окно, с отвязанными по одному подозреваемыми (элементы окна, связанные со списком). Итог – в выводе и в
    /// %TEMP%\AL-big-list-suspects.txt.
    /// </summary>
    [Fact]
    public void Поиск_квадратичной_работы_на_3_тысячах()
    {
        if (Environment.GetEnvironmentVariable("AL_MEASURE_BIG") != "1")
        {
            return;
        }

        var wasNumberUnit = AL.Services.UserSettings.Current.NumberUnitMode;
        AL.Services.UserSettings.Current.NumberUnitMode = true;
        try
        {
            MainHost.SeedObject(_db);
            Seed(2_999, 1);
            using var host = new MainHost(_db);
            UiThread.Run(() =>
            {
                var main = host.Main;
                var add = main.Reports.Setup;
                var all = ObjectListTestFactory.All(main.Reports.Objects);
                main.Navigate(add);
                var pane = new PageCache { DataContext = main };
                pane.SetBinding(PageCache.PageProperty, new System.Windows.Data.Binding(nameof(MainViewModel.SelectedContent)));
                var window = new Window { Content = pane, Width = 1600, Height = 1000, ShowActivated = false,
                    WindowStartupLocation = WindowStartupLocation.Manual, Left = -10000, Top = -10000 };
                window.Show();
                Idle();
                try
                {
                    double Timed(Action action)
                    {
                        var sw = Stopwatch.StartNew();
                        action();
                        Idle();
                        return sw.Elapsed.TotalMilliseconds;
                    }

                    var first = Timed(() => main.Navigate(all));
                    _report.Add($"Первый показ: {first:0} мс");
                    _report.Add($"  {LastBreakdown()}");
                    var view = FindAll<CurrentObjectsView>((DependencyObject)pane.Child).Single();

                    // Отвязать свойство элемента окна (вернуть – по завершении опыта).
                    var undo = new List<Action>();
                    void Unbind(string element, DependencyProperty property)
                    {
                        var target = (FrameworkElement)view.FindName(element);
                        var binding = System.Windows.Data.BindingOperations.GetBindingBase(target, property);
                        System.Windows.Data.BindingOperations.ClearBinding(target, property);
                        if (binding is not null)
                        {
                            undo.Add(() => target.SetBinding(property, binding));
                        }
                    }

                    var cases = new (string Name, Action Apply)[]
                    {
                        ("как есть", () => { }),
                        ("без иконок (IconList)", () =>
                        {
                            Unbind("IconList", ItemsControl.ItemsSourceProperty);
                            Unbind("IconList", System.Windows.Controls.Primitives.Selector.SelectedItemProperty);
                        }),
                        ("без таблицы (Grid)", () =>
                        {
                            Unbind("Grid", ItemsControl.ItemsSourceProperty);
                            Unbind("Grid", System.Windows.Controls.Primitives.Selector.SelectedItemProperty);
                        }),
                        ("без иконок и таблицы", () =>
                        {
                            Unbind("IconList", ItemsControl.ItemsSourceProperty);
                            Unbind("IconList", System.Windows.Controls.Primitives.Selector.SelectedItemProperty);
                            Unbind("Grid", ItemsControl.ItemsSourceProperty);
                            Unbind("Grid", System.Windows.Controls.Primitives.Selector.SelectedItemProperty);
                        }),
                    };

                    foreach (var (name, apply) in cases)
                    {
                        var leave = Timed(() => main.Navigate(add));
                        apply();
                        var back = Timed(() => main.Navigate(all));
                        _report.Add($"{name,-24} уход {leave,8:0} мс, возврат {back,8:0} мс");
                        _report.Add($"  {LastBreakdown()}");
                        undo.ForEach(a => a());
                        undo.Clear();
                    }
                }
                finally
                {
                    window.Close();
                }
            });
        }
        finally
        {
            AL.Services.UserSettings.Current.NumberUnitMode = wasNumberUnit;
            var text = string.Join(Environment.NewLine, _report);
            _out.WriteLine(text);
            File.WriteAllText(Path.Combine(Path.GetTempPath(), "AL-big-list-suspects.txt"), text);
        }
    }

    /// <summary>Копии первого объекта – каждая под своим названием; числа разные, у половины – масса.</summary>
    private void Seed(int count, int from)
    {
        using var conn = new OleDbConnection(_db.ConnectionString);
        conn.Open();
        var template = new DataTable();
        using (var read = new OleDbDataAdapter("SELECT TOP 1 * FROM [Объекты] ORDER BY [ID]", conn))
        {
            read.Fill(template);
        }

        var cols = template.Columns.Cast<DataColumn>().Select(c => c.ColumnName).Where(c => c != "ID").ToList();
        using var tx = conn.BeginTransaction();
        using var name = new OleDbCommand("INSERT INTO [Справочник объектов] ([Название]) VALUES (?)", conn, tx);
        var nameParam = name.Parameters.Add("p", OleDbType.VarWChar, 255);
        using var identity = new OleDbCommand("SELECT @@IDENTITY", conn, tx);
        using var insert = new OleDbCommand(
            $"INSERT INTO [Объекты] ({string.Join(", ", cols.Select(c => $"[{c}]"))}) VALUES ({string.Join(", ", cols.Select(_ => "?"))})",
            conn, tx);
        var row = template.Rows[0];
        var ps = cols.ToDictionary(c => c, c =>
        {
            var p = insert.Parameters.AddWithValue(c, row[c]);
            if (row[c] is DBNull)
            {
                p.OleDbType = template.Columns[c]!.DataType == typeof(string) ? OleDbType.VarWChar
                    : template.Columns[c]!.DataType == typeof(DateTime) ? OleDbType.Date
                    : template.Columns[c]!.DataType == typeof(bool) ? OleDbType.Boolean
                    : OleDbType.Double;
            }

            return p;
        });

        for (var i = from + 1; i <= from + count; i++)
        {
            nameParam.Value = $"Предмет {i:00000}";
            name.ExecuteNonQuery();
            var reference = Convert.ToInt32(identity.ExecuteScalar());
            ps["Объект"].Value = reference;
            if (ps.TryGetValue("Количество", out var qty))
            {
                qty.Value = i % 9 + 1;
            }

            insert.ExecuteNonQuery();
        }

        tx.Commit();
    }

    private void Measure(int count)
    {
        using var host = new MainHost(_db);
        UiThread.Run(() =>
        {
            var main = host.Main;
            var reports = main.Reports;
            var all = ObjectListTestFactory.All(reports.Objects);
            main.Navigate(main.Reports.Setup);   // другая страница («Добавить» с 09.10.2026 – действие окна выбора)

            var pane = new PageCache { DataContext = main };
            pane.SetBinding(PageCache.PageProperty, new System.Windows.Data.Binding(nameof(MainViewModel.SelectedContent)));
            var window = new Window { Content = pane, Width = 1600, Height = 1000, ShowActivated = false,
                WindowStartupLocation = WindowStartupLocation.Manual, Left = -10000, Top = -10000 };
            window.Show();
            Idle();

            double listQueryMs = 0;
            AL.Data.DbCounter.QueryObserver = (sql, ms) =>
            {
                if (sql.StartsWith("SELECT o.[ID]", StringComparison.Ordinal))
                {
                    listQueryMs += ms;
                }
            };
            try
            {
                long Memory() => GC.GetTotalMemory(true) / (1024 * 1024);
                var memBefore = Memory();

                double Timed(Action action)
                {
                    listQueryMs = 0;
                    var sw = Stopwatch.StartNew();
                    action();
                    Idle();
                    return sw.Elapsed.TotalMilliseconds;
                }

                var first = Timed(() => main.Navigate(all));
                var view = pane.Child is ContentPresenter cp ? FindAll<CurrentObjectsView>(cp).Single() : throw new InvalidOperationException();
                var grid = (DataGrid)view.FindName("Grid");
                _report.Add($"Первый показ «Все объекты»: {first:0} мс (запрос Access {listQueryMs:0} мс); строк в списке {grid.Items.Count}");
                _report.Add($"  {LastBreakdown()}");
                _report.Add($"Память после показа: +{Memory() - memBefore} МБ");

                // Возврат – трижды, лучший: цифры между прогонами скачут на 20–30 % (сборка мусора, прочие процессы).
                var backs = new List<(double Ms, string Breakdown)>();
                for (var i = 0; i < 3; i++)
                {
                    Timed(() => main.Navigate(main.Reports.Setup));
                    backs.Add((Timed(() => main.Navigate(all)), LastBreakdown()));
                }

                var best = backs.OrderBy(b => b.Ms).First();
                _report.Add($"Возврат (окно запомнено), лучший из 3: {best.Ms:0} мс (все: {string.Join(", ", backs.Select(b => b.Ms.ToString("0")))})");
                _report.Add($"  {best.Breakdown}");

                var search = Timed(() => all.SearchText = "Предмет 0001");
                _report.Add($"Поиск «Предмет 0001»: {search:0} мс, найдено {grid.Items.Count}");
                var searchOff = Timed(() => all.SearchText = string.Empty);
                _report.Add($"Сброс поиска: {searchOff:0} мс");

                // Иконки не виртуализированы – на части списка (поиск), затем перевод на строку.
                // Иконки – виртуализированная плитка (IconWrapPanel, 09.10.2026): весь список, три вида и прокрутка в конец.
                var iconList = (ListBox)view.FindName("IconList");
                foreach (var size in new[] { 0, 1, 2 })
                {
                    all.IconSize = size;
                    var icons = Timed(() => all.ViewModeCode = 4);
                    var panel = FindAll<IconWrapPanel>(iconList).Single();
                    var end = Timed(() => iconList.ScrollIntoView(iconList.Items[iconList.Items.Count - 1]));
                    _report.Add($"Иконки (вид {size}) на {iconList.Items.Count} записях: показ {icons:0} мс, прокрутка в конец {end:0} мс, " +
                        $"построено {panel.RealizedCount}");
                    Timed(() => all.ViewModeCode = 0);
                }

                all.IconSize = 0;

                Timed(() => all.SearchText = string.Empty);
            }
            finally
            {
                AL.Data.DbCounter.QueryObserver = null;
                window.Close();
            }
        });
    }

    /// <summary>Прокачать очередь до простоя – как «всего» в журнале переходов.</summary>
    private static void Idle()
    {
        UiThread.DoEvents();
        Dispatcher.CurrentDispatcher.Invoke(DispatcherPriority.SystemIdle, new Action(() => { }));
        UiThread.DoEvents();
        Dispatcher.CurrentDispatcher.Invoke(DispatcherPriority.SystemIdle, new Action(() => { }));
    }

    /// <summary>Последняя «разбивка» перехода из журнала рядом с тестом (пишет NavTiming).</summary>
    private static string LastBreakdown()
    {
        try
        {
            var path = Path.Combine(AppContext.BaseDirectory, "AL.log");
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            using var reader = new StreamReader(stream);
            var lines = reader.ReadToEnd().Split('\n');
            var line = lines.LastOrDefault(l => l.Contains("разбивка:")) ?? "(разбивки нет)";
            return line.Trim();
        }
        catch (Exception ex)
        {
            return "(журнал не прочитан: " + ex.Message + ")";
        }
    }

    private static List<T> FindAll<T>(DependencyObject root) where T : DependencyObject
    {
        var found = new List<T>();
        var n = System.Windows.Media.VisualTreeHelper.GetChildrenCount(root);
        for (var i = 0; i < n; i++)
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
}
