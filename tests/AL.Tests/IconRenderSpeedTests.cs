using System.Data;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using AL.Data;
using AL.Services;
using AL.ViewModels;
using AL.Views;
using Xunit;

namespace AL.Tests;

/// <summary>
/// ТЕСТ 211 (в ветке choose – 207; решение пользователя, 10.10.2026; прорисовка режима «Иконки»):
/// а) смена действия в окне выбора иконки НЕ ПЕРЕСТРАИВАЕТ: вид иконок ставится кодом при настоящей смене IconSize, а не
///    триггерами стиля (те пересчитывались при всякой смене модели и сбрасывали список); смена вида по-прежнему действует;
/// б) прокрутка ПЕРЕРАБАТЫВАЕТ иконки (IconWrapPanel, Recycle): новых контейнеров не больше, чем видно разом, у каждой –
///    своя запись и верное выделение;
/// в) заливка круга – из памяти: на название одна кисть, после изменения картинок – новая;
/// г) шаблон облегчён: бледность круга и цвет названия – прямой привязкой (RowIconLookConverter) по прежним правилам;
/// д) в каждой иконке – рисунок значка «Фт» (и после прокрутки, смены модели и вида).
/// </summary>
[Collection("Настройки программы")]
public sealed class IconRenderSpeedTests : IDisposable
{
    private readonly TestBase _db = new();

    public void Dispose() => _db.Dispose();

    private void Seed(int count)
    {
        var n = DateTime.Now.AddMinutes(-30);
        var m = new DateTime(n.Year, n.Month, n.Day, n.Hour, n.Minute, 0);
        var data = new List<ObjectAddData>();
        for (var i = 0; i < count; i++)
        {
            var reference = _db.Repo.InsertReturningId("Справочник объектов",
                new Dictionary<string, object?> { ["Название"] = $"Предмет Т207 {i:000}" });
            data.Add(new ObjectAddData(reference, m, 1, null, null));
        }

        _db.Repo.AddObjectsWithMerge(_db.Me, null, m, data, Array.Empty<PhaseValueData>(), Array.Empty<PhaseValueData>());
    }

    /// <summary>Окно выбора «1. Выбрать объект» в панели главного окна, режим «Иконки».</summary>
    private static (Window Window, ActionHostViewModel Chooser, Func<ListBox> List) Show(MainHost host)
    {
        var main = host.Main;
        var chooser = ((OperationsViewModel)main.Nodes[0]).Objects;
        var other = ((SettingsViewModel)main.Nodes[2]).Children.OfType<SystemParametersViewModel>().Single();
        main.Navigate(other);
        var pane = new PageCache { DataContext = main };
        pane.SetBinding(PageCache.PageProperty, new System.Windows.Data.Binding(nameof(MainViewModel.SelectedContent)));
        var window = new Window { Content = pane, Width = 1400, Height = 800, ShowActivated = false,
            WindowStartupLocation = WindowStartupLocation.Manual, Left = -10000, Top = -10000 };
        window.Show();
        UiThread.DoEvents();
        chooser.SelectNumber(3);   // «Все объекты»
        main.Navigate(chooser);
        UiThread.DoEvents();
        var vm = (CurrentObjectsViewModel)main.SelectedContent!;
        vm.IconSize = CurrentObjectsViewModel.IconSizeNormal;
        vm.ViewModeCode = 4;
        UiThread.DoEvents();
        ListBox List() => (ListBox)UiThread.Find<CurrentObjectsView>(pane).Single(v => v.IsVisible).FindName("IconList");
        return (window, chooser, List);
    }

    private static List<ListBoxItem> Realized(ListBox list)
        => Enumerable.Range(0, VisualTreeHelper.GetChildrenCount(UiThread.Find<IconWrapPanel>(list).Single()))
            .Select(i => VisualTreeHelper.GetChild(UiThread.Find<IconWrapPanel>(list).Single(), i)).OfType<ListBoxItem>().ToList();

    private static void Reset(MainViewModel main)
    {
        if (main.SelectedContent is CurrentObjectsViewModel vm)
        {
            vm.IconSize = CurrentObjectsViewModel.IconSizeNormal;
            vm.ViewModeCode = 0;
        }
    }

    /// <summary>В каждой построенной иконке – рисунок значка «Фт», а не имя типа строки («System.Data.DataRowView» – так выходило
    /// 10.10.2026 после упрощения значка: замечание пользователя).</summary>
    private static void AssertGlyphs(ListBox list)
    {
        foreach (var item in Realized(list))
        {
            var switches = UiThread.Find<IconSwitch>(item).ToList();
            Assert.NotEmpty(switches);
            Assert.All(switches, s => Assert.NotNull(s.ContentTemplate));
            Assert.DoesNotContain(UiThread.Find<TextBlock>(item), t => t.Text.StartsWith("System.", StringComparison.Ordinal)
                                                                      || t.Text.Contains("ObjectTypeHolder", StringComparison.Ordinal));
        }
    }

    [Fact]
    public void д_Значок_Фт_в_иконках()
    {
        Seed(150);
        using var host = new MainHost(_db);
        UiThread.Run(() =>
        {
            var (window, chooser, list) = Show(host);
            try
            {
                AssertGlyphs(list());
                UiThread.Find<IconWrapPanel>(list()).Single().PageDown();   // переработанные иконки
                UiThread.DoEvents();
                AssertGlyphs(list());
                chooser.SelectNumber(1);   // смена модели
                UiThread.DoEvents();
                AssertGlyphs(list());
                ((CurrentObjectsViewModel)host.Main.SelectedContent!).IconSize = CurrentObjectsViewModel.IconSizeSmall;
                UiThread.DoEvents();
                AssertGlyphs(list());
            }
            finally
            {
                Reset(host.Main);
                window.Close();
            }
        });
    }

    [Fact]
    public void а_Смена_действия_не_перестраивает_иконки()
    {
        Seed(40);
        using var host = new MainHost(_db);
        UiThread.Run(() =>
        {
            var (window, chooser, list) = Show(host);
            try
            {
                var before = Realized(list());
                Assert.NotEmpty(before);

                chooser.SelectNumber(1);   // «Текущие объекты» – те же записи
                UiThread.DoEvents();
                var after = Realized(list());
                Assert.Equal(before.Count, after.Count);
                Assert.All(after, c => Assert.Contains(c, before));   // те же иконки, не построенные заново

                // Смена вида по-прежнему действует: мелкие – шаблон и отступы, список – столбцами.
                var vm = (CurrentObjectsViewModel)host.Main.SelectedContent!;
                vm.IconSize = CurrentObjectsViewModel.IconSizeSmall;
                UiThread.DoEvents();
                Assert.Same(list().FindResource("IconItemSmall"), list().ItemTemplate);
                Assert.Equal("small", list().Tag);
                Assert.Equal(Orientation.Horizontal, UiThread.Find<IconWrapPanel>(list()).Single().Orientation);
                vm.IconSize = CurrentObjectsViewModel.IconSizeList;
                UiThread.DoEvents();
                Assert.Equal(Orientation.Vertical, UiThread.Find<IconWrapPanel>(list()).Single().Orientation);
                Assert.Equal(ScrollBarVisibility.Auto, ScrollViewer.GetHorizontalScrollBarVisibility(list()));
                vm.IconSize = CurrentObjectsViewModel.IconSizeNormal;
                UiThread.DoEvents();
                Assert.Same(list().FindResource("IconItemNormal"), list().ItemTemplate);
                Assert.Null(list().Tag);
                Assert.Equal(Orientation.Horizontal, UiThread.Find<IconWrapPanel>(list()).Single().Orientation);
            }
            finally
            {
                Reset(host.Main);
                window.Close();
            }
        });
    }

    [Fact]
    public void б_Прокрутка_перерабатывает_иконки()
    {
        Seed(250);
        using var host = new MainHost(_db);
        UiThread.Run(() =>
        {
            var (window, _, list) = Show(host);
            try
            {
                var box = list();
                var panel = UiThread.Find<IconWrapPanel>(box).Single();
                box.SelectedItem = box.Items[3];
                UiThread.DoEvents();
                var seen = new HashSet<ListBoxItem>(Realized(box));
                var most = seen.Count;
                for (var i = 0; i < 20; i++)
                {
                    panel.PageDown();
                    UiThread.DoEvents();
                    var now = Realized(box);
                    most = Math.Max(most, now.Count);
                    seen.UnionWith(now);
                    foreach (var c in now)
                    {
                        var index = box.ItemContainerGenerator.IndexFromContainer(c);
                        Assert.True(index >= 0);
                        Assert.Same(box.Items[index], c.DataContext);                 // своя запись
                        Assert.Equal(box.SelectedItems.Contains(c.DataContext), c.IsSelected);   // выделение – по записи
                    }
                }

                Assert.True(panel.VerticalOffset > 0, "прокрутка не сдвинулась");
                // Без переработки на 250 записях построилось бы ~все; с ней – видимые и строка-другая про запас.
                Assert.True(seen.Count <= most + 20, $"контейнеров {seen.Count}, разом видно не больше {most}");
            }
            finally
            {
                Reset(host.Main);
                window.Close();
            }
        });
    }

    [Fact]
    public void г_Вид_иконки_прямой_привязкой()
    {
        var table = new DataTable();
        table.Columns.Add("Дата выбытия", typeof(DateTime));
        var amount = Measures.All.First().Column;
        table.Columns.Add(amount, typeof(double));
        DataRowView Row(bool departed, double value)
        {
            var row = table.NewRow();
            row["Дата выбытия"] = departed ? DateTime.Now : DBNull.Value;
            row[amount] = value;
            table.Rows.Add(row);
            return table.DefaultView[table.Rows.Count - 1];
        }

        var look = new RowIconLookConverter();
        object Opacity(DataRowView r) => look.Convert(r, typeof(double), "opacity", CultureInfo.InvariantCulture);
        Color Fore(DataRowView r) => ((SolidColorBrush)look.Convert(r, typeof(Brush), "foreground", CultureInfo.InvariantCulture)).Color;

        var plain = Row(false, 5);
        Assert.Equal(1.0, Opacity(plain));
        Assert.Equal(Colors.Black, Fore(plain));

        var departed = Row(true, 5);
        Assert.Equal(0.45, Opacity(departed));
        Assert.Equal(Color.FromRgb(0x70, 0x70, 0x70), Fore(departed));

        var negative = Row(false, -2);
        Assert.Equal(1.0, Opacity(negative));
        Assert.Equal(Color.FromRgb(0xC6, 0x28, 0x28), Fore(negative));

        var both = Row(true, -2);   // у выбывшего отрицательного – красное, круг бледный
        Assert.Equal(0.45, Opacity(both));
        Assert.Equal(Color.FromRgb(0xC6, 0x28, 0x28), Fore(both));
    }

    [Theory]
    [InlineData(CurrentObjectsViewModel.IconSizeNormal)]
    [InlineData(CurrentObjectsViewModel.IconSizeSmall)]
    [InlineData(CurrentObjectsViewModel.IconSizeList)]
    public void Поиск_сохраняет_строку_и_навигацию_после_сортировки(int size)
    {
        Seed(40);
        using var host = new MainHost(_db);
        UiThread.Run(() =>
        {
            var (window, _, list) = Show(host);
            var vm = (CurrentObjectsViewModel)host.Main.SelectedContent!;
            try
            {
                vm.IconSize = size;
                vm.View!.Sort = "Название DESC";
                UiThread.DoEvents();
                var control = UiThread.Find<CurrentObjectsView>(window).Single(v => v.IsVisible);
                var table = (DataGrid)control.FindName("Grid");
                var source = table.ItemsSource;
                var columns = table.Columns.ToArray();
                var generated = 0;
                var publishedFields = 0;
                table.AutoGeneratedColumns += (_, _) => generated++;
                vm.CurrentFields.CollectionChanged += (_, _) => publishedFields++;
                var selected = vm.View.Cast<DataRowView>().Single(r => Equals(r["Название"], "Предмет Т207 035"));
                list().SelectedItem = selected;
                vm.SearchText = "Т207 03";
                UiThread.DoEvents();
                Assert.Equal(10, list().Items.Count);
                Assert.Same(selected, vm.SelectedRow);
                Assert.Equal("5 / 10", vm.RecordPosition);
                vm.NextRecordCommand.Execute(null);
                Assert.Equal("Предмет Т207 034", vm.SelectedRow!["Название"]);
                UiThread.DoEvents();
                Assert.False(table.IsVisible);
                Assert.Same(source, table.ItemsSource);
                Assert.Equal(columns, table.Columns.ToArray());
                Assert.Equal(0, generated);
                Assert.Equal(0, publishedFields);
                vm.ViewModeCode = 0;
                UiThread.DoEvents();
                var grid = UiThread.Find<CurrentObjectsView>(window).Single(v => v.IsVisible);
                Assert.Same(vm.SelectedRow, ((DataGrid)grid.FindName("Grid")).SelectedItem);
                vm.ViewModeCode = 4;
                vm.SearchText = "Нет такого предмета Т207";
                UiThread.DoEvents();
                Assert.Empty(list().Items.Cast<object>());
                Assert.Null(vm.SelectedRow);
                vm.SearchText = string.Empty;
                UiThread.DoEvents();
                Assert.Equal(40, list().Items.Count);
                AssertGlyphs(list());
            }
            finally
            {
                vm.SearchText = string.Empty;
                vm.View!.Sort = string.Empty;
                Reset(host.Main);
                window.Close();
            }
        });
    }

    [Fact]
    public void в_Заливка_круга_из_памяти()
    {
        UiThread.Run(() =>
        {
            ObjectPictures.Init(_db.Repo.ResolvedDbPath);
            var converter = new ObjectPictureConverter();
            object Fill(string name) => converter.Convert(new object[] { name, ObjectPictures.Version }, typeof(Brush), "brush", CultureInfo.InvariantCulture);
            object Icon(string name) => converter.Convert(new object[] { name, ObjectPictures.Version }, typeof(Visibility), "icon", CultureInfo.InvariantCulture);

            var plain = Fill("Без картинки Т207");
            Assert.IsNotType<ImageBrush>(plain);
            Assert.Equal(Visibility.Visible, Icon("Без картинки Т207"));

            var bitmap = BitmapSource.Create(4, 4, 96, 96, PixelFormats.Bgra32, null, new byte[4 * 4 * 4], 4 * 4);
            ObjectPictures.Save("С картинкой Т207", bitmap);
            var first = Fill("С картинкой Т207");
            Assert.IsType<ImageBrush>(first);
            Assert.Same(first, Fill(" С картинкой Т207 "));   // одна кисть на название
            Assert.Equal(Visibility.Collapsed, Icon("С картинкой Т207"));

            // Изменение картинок сбрасывает память: прежде пустое название получает картинку.
            ObjectPictures.Save("Без картинки Т207", bitmap);
            Assert.IsType<ImageBrush>(Fill("Без картинки Т207"));
            ObjectPictures.Delete("Без картинки Т207");
            ObjectPictures.Delete("С картинкой Т207");
            Assert.IsNotType<ImageBrush>(Fill("С картинкой Т207"));
        });
    }
}
