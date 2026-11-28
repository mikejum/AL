using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using AL.Data;
using AL.ViewModels;
using AL.Views;
using Xunit;
using Xunit.Abstractions;

namespace AL.Tests;

/// <summary>
/// ТЕСТ 175 – ЗАМЕР, А НЕ ПРОВЕРКА (решение пользователя, 07.10.2026): почему строка таблицы списка объектов стоит
/// 40–45 мс (журнал переходов NavTiming: время смены действия в «2. Выбрать объект» растёт с числом строк). Окно
/// списка строится так же, как в правой панели главного окна; строки таблицы перестраиваются заново
/// (Items.Refresh + раскладка) и замеряются – как есть и с отключёнными по одному подозреваемыми: «звёздочки» чисел
/// (NumberOverflowStars), подгонка строк (RowFit), стили ячеек и строк, стили текста столбцов, ширина «по
/// содержимому», каждый столбец по отдельности. Итог – в выводе теста и в файлах %TEMP%\AL-row-cost.txt и AL-row-cost-units.txt (режим «Число + Ед.»).
/// Утверждений о скорости нет: цифры зависят от машины.
/// </summary>
[Collection("Настройки программы")]
public sealed class RowCostMeasureTests : IDisposable
{
    private const int Objects = 24;
    private const int Repeats = 15;

    private readonly TestBase _db;
    private readonly ITestOutputHelper _out;

    public RowCostMeasureTests(ITestOutputHelper output)
    {
        _db = new TestBase();
        _out = output;
    }

    public void Dispose() => _db.Dispose();

    /// <summary>Объекты разных форматов: штучные с массой, весовые – числа и значки во всех столбцах.</summary>
    private void Seed()
    {
        var n = DateTime.Now.AddMinutes(-5);
        var m = new DateTime(n.Year, n.Month, n.Day, n.Hour, n.Minute, n.Second);
        var rows = new List<ObjectAddData>();
        for (var i = 1; i <= Objects; i++)
        {
            var reference = _db.Repo.InsertReturningId("Справочник объектов",
                new Dictionary<string, object?> { ["Название"] = $"Предмет {i:00}" });
            rows.Add(i % 2 == 0
                ? new ObjectAddData(reference, m, i, 1234.5 * i, null)
                : new ObjectAddData(reference, m, null, 12.25 * i, null));
        }

        _db.Repo.AddObjectsWithMerge(_db.Me, null, m, rows,
            Array.Empty<PhaseValueData>(), Array.Empty<PhaseValueData>());
    }

    /// <summary><paramref name="numberUnit"/> – новый интерфейс величин («Число» и «Ед.» вместо столбцов измерителей; у пользователя включён всегда).</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Замер_цены_строки_таблицы_объектов(bool numberUnit)
    {
        Seed();
        var wasNumberUnit = AL.Services.UserSettings.Current.NumberUnitMode;
        AL.Services.UserSettings.Current.NumberUnitMode = numberUnit;
        try
        {
            Measure(numberUnit);
        }
        finally
        {
            AL.Services.UserSettings.Current.NumberUnitMode = wasNumberUnit;
        }
    }

    private void Measure(bool numberUnit)
    {
        using var host = new MainHost(_db);
        var report = new List<string> { numberUnit ? "РЕЖИМ «Число + Ед.»" : "РЕЖИМ прежних столбцов измерителей" };
        UiThread.Run(() =>
        {
            var main = host.Main;
            var chooser = ((OperationsViewModel)main.Nodes[0]).Objects;
            main.Navigate(chooser.Actions.First(a => a.GetType() == typeof(MergeObjectsViewModel)));

            // Как правая панель главного окна (MainWindow.xaml, PageHost).
            var pane = new ContentControl { DataContext = main };
            pane.SetBinding(ContentControl.ContentProperty,
                new System.Windows.Data.Binding(nameof(MainViewModel.SelectedContent)) { Converter = PageContentConverter.Instance });
            var window = new Window { Content = pane, Width = 1600, Height = 1100, ShowActivated = false,
                WindowStartupLocation = WindowStartupLocation.Manual, Left = -10000, Top = -10000 };
            window.Show();
            UiThread.DoEvents();
            try
            {
                var view = FindAll<CurrentObjectsView>(pane).Single();
                var grid = (DataGrid)view.FindName("Grid");
                var built = 0;
                grid.LoadingRow += (_, _) => built++;

                (double Ms, int Rows) Rebuild()
                {
                    var times = new List<double>();
                    var rows = 0;
                    for (var i = 0; i < Repeats; i++)
                    {
                        built = 0;
                        var sw = Stopwatch.StartNew();
                        grid.Items.Refresh();
                        grid.UpdateLayout();
                        UiThread.DoEvents();
                        times.Add(sw.Elapsed.TotalMilliseconds);
                        rows = built;
                    }

                    // Минимум, а не среднее: посторонние задержки (сборка мусора, прочие окна) только прибавляют.
                    times.Sort();
                    return (times[0], rows);
                }

                string Line(string what, (double Ms, int Rows) r, double? baseMs = null)
                    => $"{what,-48} {r.Ms,8:0.0} мс, строк {r.Rows,3}, на строку {(r.Rows == 0 ? 0 : r.Ms / r.Rows),6:0.00} мс"
                       + (baseMs is { } b ? $", выигрыш {b - r.Ms,7:0.0} мс" : string.Empty);

                Rebuild();   // прогрев: первые шаблоны и стили
                var baseline = Rebuild();
                report.Add($"Строк в списке {grid.Items.Count}, столбцов видно {grid.Columns.Count(c => c.Visibility == Visibility.Visible)} из {grid.Columns.Count}");
                report.Add(Line("как есть", baseline));

                // Сколько элементов в одной строке – сложность дерева.
                if (grid.ItemContainerGenerator.ContainerFromIndex(0) is DataGridRow first)
                {
                    var cells = FindAll<DataGridCell>(first).Count;
                    var elements = CountVisuals(first);
                    report.Add($"Элементов в строке {elements}, ячеек {cells}, на ячейку {(cells == 0 ? 0 : (double)elements / cells):0.0}");
                }

                // Смена действия (как в программе) – для сравнения с журналом.
                {
                    var times = new List<double>();
                    for (var i = 0; i < Repeats; i++)
                    {
                        var sw = Stopwatch.StartNew();
                        chooser.SelectNumber(i % 2 == 0 ? 10 : 4);
                        UiThread.DoEvents();
                        times.Add(sw.Elapsed.TotalMilliseconds);
                    }

                    chooser.SelectNumber(4);
                    UiThread.DoEvents();
                    times.Sort();
                    report.Add($"{"смена действия (Изменить ↔ Собрать)",-48} {times[times.Count / 2],8:0.0} мс");
                }

                baseline = Rebuild();
                report.Add(Line("как есть (повтор)", baseline));

                // 1. Звёздочки чисел.
                NumberOverflowStars.Suspended = true;
                try
                {
                    report.Add(Line("без «звёздочек» чисел", Rebuild(), baseline.Ms));
                }
                finally
                {
                    NumberOverflowStars.Suspended = false;
                }

                // 2. Подгонка строк.
                var rowFit = RowFit.GetEnabled(grid);
                RowFit.SetEnabled(grid, false);
                report.Add(Line("без RowFit", Rebuild(), baseline.Ms));
                RowFit.SetEnabled(grid, rowFit);

                // 3. Стиль ячеек и строк таблицы.
                var cellStyle = grid.CellStyle;
                grid.CellStyle = null;
                report.Add(Line("без стиля ячеек (CellStyle)", Rebuild(), baseline.Ms));
                grid.CellStyle = cellStyle;

                var rowStyle = grid.RowStyle;
                grid.RowStyle = null;
                report.Add(Line("без стиля строк (RowStyle)", Rebuild(), baseline.Ms));
                grid.RowStyle = rowStyle;

                // 4. Стили текста и ячеек столбцов.
                var columnStyles = grid.Columns.Select(c => (c, c.CellStyle, (c as DataGridBoundColumn)?.ElementStyle)).ToList();
                foreach (var (c, _, _) in columnStyles)
                {
                    c.CellStyle = null;
                    if (c is DataGridBoundColumn bound)
                    {
                        bound.ElementStyle = null;
                    }
                }

                report.Add(Line("без стилей столбцов (CellStyle, ElementStyle)", Rebuild(), baseline.Ms));
                foreach (var (c, cs, es) in columnStyles)
                {
                    c.CellStyle = cs;
                    if (c is DataGridBoundColumn bound)
                    {
                        bound.ElementStyle = es;
                    }
                }

                // 5. Ширина «по содержимому» – закрепить нынешнюю.
                var widths = grid.Columns.Select(c => (c, c.Width)).ToList();
                foreach (var (c, _) in widths)
                {
                    c.Width = new DataGridLength(Math.Max(c.ActualWidth, 20));
                }

                report.Add(Line("ширины столбцов закреплены (без «по содержимому»)", Rebuild(), baseline.Ms));
                foreach (var (c, w) in widths)
                {
                    c.Width = w;
                }

                // 6. Каждый видимый столбец по отдельности: убрать и вернуть на место.
                report.Add("Столбцы по одному (убран столбец):");
                foreach (var column in grid.Columns.Where(c => c.Visibility == Visibility.Visible).ToList())
                {
                    var index = grid.Columns.IndexOf(column);
                    var name = column.SortMemberPath is { Length: > 0 } p ? p : column.Header?.ToString() ?? "?";
                    var kind = column.GetType().Name;
                    grid.Columns.Remove(column);
                    var r = Rebuild();
                    grid.Columns.Insert(index, column);
                    report.Add("  " + Line($"{name} ({kind})", r, baseline.Ms));
                }

                // 7. Все столбцы-шаблоны (значки) разом.
                var templated = grid.Columns.Where(c => c is DataGridTemplateColumn && c.Visibility == Visibility.Visible)
                    .Select(c => (c, grid.Columns.IndexOf(c))).ToList();
                foreach (var (c, _) in templated)
                {
                    grid.Columns.Remove(c);
                }

                report.Add(Line($"без всех столбцов-шаблонов ({templated.Count})", Rebuild(), baseline.Ms));
                foreach (var (c, i) in templated.OrderBy(t => t.Item2))
                {
                    grid.Columns.Insert(i, c);
                }

                report.Add(Line("как есть (в конце)", Rebuild()));
            }
            finally
            {
                window.Close();
            }
        });

        foreach (var line in report)
        {
            _out.WriteLine(line);
        }

        File.WriteAllLines(Path.Combine(Path.GetTempPath(), numberUnit ? "AL-row-cost-units.txt" : "AL-row-cost.txt"), report, new System.Text.UTF8Encoding(true));
        Assert.NotEmpty(report);
    }

    /// <summary>
    /// ЗНАЧКИ ПО ВАРИАНТАМ (07.10.2026): у каждого значкового шаблона ячейки вариант каждого значения находится и
    /// строится (ресурсы проверяются только при показе – сборка их не видит), IconSwitch строит ровно один рисунок –
    /// нужный, а при пустом значении – ничего.
    /// </summary>
    [Fact]
    public void Значки_строят_только_нужный_вариант()
        => UiThread.Run(() =>
        {
            var variants = new Dictionary<string, string[]>
            {
                ["ObjectTypeIconCell"] = new[] { "0", "1", "2", "3", "4", "5", "6" },
                ["ObjectTypeIcon"] = new[] { "0", "1", "2", "3", "4", "5", "6" },
                ["CatalogTypeIconCell"] = new[] { "-1", "0", "1", "2", "3", "4", "5", "6" },
                ["CatalogCompositeIconCell"] = new[] { "-1", "0", "1" },
                ["CatalogComplexIconCell"] = new[] { "-1", "0", "1" },
                ["CompositeIconCell"] = new[] { "False", "True" },
                ["ComplexIconCell"] = new[] { "False", "True" },
                ["FutureIconCell"] = new[] { "0", "1", "2", "3", "4" },
                ["ReserveIconCell"] = new[] { "False", "True" },
            };
            foreach (var (prefix, codes) in variants)
            {
                Assert.IsType<DataTemplate>(Application.Current.FindResource(prefix)).LoadContent();
                foreach (var code in codes)
                {
                    var template = Application.Current.TryFindResource($"{prefix}.{code}") as DataTemplate;
                    Assert.True(template is not null, $"нет варианта {prefix}.{code}");
                    Assert.NotNull(template!.LoadContent());
                }
            }

            var table = new System.Data.DataTable();
            table.Columns.Add("ТипОбъекта", typeof(int));
            table.Rows.Add(1);
            table.Rows.Add(DBNull.Value);
            // Как в списках: столбец-шаблон таблицы, данные ячейки – строка.
            var grid = new DataGrid { AutoGenerateColumns = false, ItemsSource = table.DefaultView, IsReadOnly = true };
            grid.Columns.Add(new DataGridTemplateColumn { CellTemplate = (DataTemplate)Application.Current.FindResource("ObjectTypeIconCell") });
            var window = new Window { Content = grid, Width = 200, Height = 200, ShowActivated = false,
                WindowStartupLocation = WindowStartupLocation.Manual, Left = -10000, Top = -10000 };
            window.Show();
            UiThread.DoEvents();
            try
            {
                var rows = Enumerable.Range(0, 2).Select(i => (DataGridRow)grid.ItemContainerGenerator.ContainerFromIndex(i)).ToList();
                var weight = FindAll<IconSwitch>(rows[0]).Single();
                var canvases = FindAll<Canvas>(rows[0]);
                Assert.True(canvases.Count == 1,
                    $"значение {weight.Value ?? "null"}, шаблон {(weight.ContentTemplate is null ? "нет" : "есть")}, рисунков {canvases.Count}");
                Assert.Equal("Весовой объект", canvases[0].ToolTip);
                Assert.Equal(Visibility.Visible, canvases[0].Visibility);
                Assert.Empty(FindAll<Canvas>(rows[1]));
            }
            finally
            {
                window.Close();
            }
        });

    /// <summary>«Ед.» в списках (07.10.2026): списка в ячейках нет, пока ячейку не нажали; нажали – список появился.</summary>
    [Fact]
    public void Ед_список_появляется_по_нажатию()
    {
        Seed();
        var wasNumberUnit = AL.Services.UserSettings.Current.NumberUnitMode;
        AL.Services.UserSettings.Current.NumberUnitMode = true;
        try
        {
            using var host = new MainHost(_db);
            UiThread.Run(() =>
            {
                var main = host.Main;
                var chooser = ((OperationsViewModel)main.Nodes[0]).Objects;
                main.Navigate(chooser.Actions.First(a => a.GetType() == typeof(MergeObjectsViewModel)));
                var pane = new ContentControl { DataContext = main };
                pane.SetBinding(ContentControl.ContentProperty,
                    new System.Windows.Data.Binding(nameof(MainViewModel.SelectedContent)) { Converter = PageContentConverter.Instance });
                var window = new Window { Content = pane, Width = 1400, Height = 900, ShowActivated = false,
                    WindowStartupLocation = WindowStartupLocation.Manual, Left = -10000, Top = -10000 };
                window.Show();
                UiThread.DoEvents();
                try
                {
                    var grid = (DataGrid)FindAll<CurrentObjectsView>(pane).Single().FindName("Grid");
                    var cells = FindAll<LazyUnitCell>(grid);
                    Assert.NotEmpty(cells);
                    Assert.Empty(FindAll<ComboBox>(grid));
                    var choosable = cells.First(c => c.IsHitTestVisible);
                    Assert.False(string.IsNullOrEmpty(FindAll<TextBlock>(choosable).First().Text));

                    choosable.RaiseEvent(new System.Windows.Input.MouseButtonEventArgs(System.Windows.Input.Mouse.PrimaryDevice, 0,
                        System.Windows.Input.MouseButton.Left) { RoutedEvent = UIElement.PreviewMouseLeftButtonDownEvent });
                    UiThread.DoEvents();
                    var combo = Assert.Single(FindAll<ComboBox>(grid));
                    Assert.True(combo.Items.Count > 1);
                    combo.IsDropDownOpen = false;

                    // ВЫБОР ЕДИНИЦЫ МЕНЯЕТ «ЧИСЛО» (ошибка пользователя, 08.10.2026): и в данных строки, и на экране.
                    var row = (System.Data.DataRowView)combo.DataContext;
                    var before = row[NumberUnitPreview.NumberColumn];
                    var other = combo.Items.OfType<string>()
                        .First(i => i != NumberUnitPreview.SeparatorItem && i != (string)row[NumberUnitPreview.UnitColumn]
                                    && ((NumberUnitPreview.UnitChoices)row[NumberUnitPreview.ChoicesColumn]).Values.ContainsKey(i));
                    combo.SelectedItem = other;
                    UiThread.DoEvents();
                    Assert.Equal(other, row[NumberUnitPreview.UnitColumn]);
                    Assert.NotEqual(before, row[NumberUnitPreview.NumberColumn]);
                    var rowElement = (DataGridRow)grid.ItemContainerGenerator.ContainerFromItem(row);
                    var numberText = FindAll<TextBlock>(rowElement).Select(t => t.Text).ToList();
                    var shown = Convert.ToDecimal(row[NumberUnitPreview.NumberColumn]);
                    static string Plain(string s) => new string(s.Where(c => !char.IsWhiteSpace(c)).ToArray()).Replace(",", ".");
                    Assert.True(numberText.Any(t => Plain(t) == shown.ToString("0.####", System.Globalization.CultureInfo.InvariantCulture)),
                        $"число {shown} (было {before}); в строке: " + string.Join(" | ", numberText));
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
        }
    }

    private static int CountVisuals(DependencyObject root)
    {
        var count = 1;
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            count += CountVisuals(VisualTreeHelper.GetChild(root, i));
        }

        return count;
    }

    private static List<T> FindAll<T>(DependencyObject root) where T : DependencyObject
    {
        var found = new List<T>();
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is T t)
            {
                found.Add(t);
            }

            found.AddRange(FindAll<T>(child));
        }

        return found;
    }
}
