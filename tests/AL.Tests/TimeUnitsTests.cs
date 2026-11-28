using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using AL.Data;
using AL.Services;
using AL.ViewModels;
using AL.Views;
using Xunit;
using Xunit.Abstractions;

namespace AL.Tests;

/// <summary>
/// ТЕСТ 187 (задание пользователя, 09.10.2026):
/// а) «Единицы измерения» – вкладка «Время»: час (основная) = 1, минута = 1/60, день = 24, рабочий день = 8;
/// б) «Работа выполнена» – список единиц времени в конце строки; число – в выбранной единице, в запись – часы; по умолчанию –
///    основная единица; выбор другой действует только в открытом окне;
/// в) окна объектов показывают число в единице не длиннее 4 знаков после запятой;
/// г) список «Единица измерения» и список единиц времени – остановки при обходе клавишами (пробно).
/// </summary>
[Collection("Настройки программы")]
public sealed class TimeUnitsTests : IDisposable
{
    private readonly TestBase _db = new();
    private readonly ITestOutputHelper _out;
    private readonly bool _wasShowWork = UserSettings.Current.ShowWorkTime;

    public TimeUnitsTests(ITestOutputHelper output)
    {
        _out = output;
        UserSettings.Current.ShowWorkTime = true;
        UnitShow.Init(_db.Repo);
    }

    public void Dispose()
    {
        UserSettings.Current.ShowWorkTime = _wasShowWork;
        _db.Dispose();
    }

    private List<MeasureUnit> TimeUnits() => _db.Repo.GetMeasureUnits().Where(u => u.Measure == Measures.Time).ToList();

    [Fact]
    public void а_Вкладка_Время_и_её_единицы()
    {
        var units = TimeUnits();
        Assert.Equal(new[] { "час", "минута", "день", "рабочий день" }, units.Select(u => u.Name).ToArray());
        Assert.Equal(new[] { 1d, 1d / 60d, 24d, 8d }, units.Select(u => u.Ratio).ToArray());
        Assert.True(units[0].IsBase);
        Assert.DoesNotContain(Measures.Time, Measures.All);   // у объектов времени нет
        Assert.Null(MeasureUnits.RatioError(Measures.Time, 1d / 60d, "час"));   // минута – не кратна 0,0001, и это можно

        // Соотношение – и дробью (09.10.2026); показ доли 1/n, не пишущейся десятичной дробью, – дробью.
        Assert.True(MeasureUnits.TryParseRatio("1/60", out var minute));
        Assert.Equal(1d / 60d, minute, 12);
        Assert.True(MeasureUnits.TryParseRatio("2,5/5", out var half));
        Assert.Equal(0.5d, half, 12);
        Assert.False(MeasureUnits.TryParseRatio("1/0", out _));
        // Дробью – на любом ярлыке (просьба пользователя, 09.10.2026); точность хранения проверяется как прежде.
        Assert.True(MeasureUnits.TryParseRatio("1/1000", out var gram));
        Assert.Null(MeasureUnits.RatioError(Measures.Mass, gram, "килограмм"));
        Assert.True(MeasureUnits.TryParseRatio("1/3", out var third));
        Assert.NotNull(MeasureUnits.RatioError(Measures.Mass, third, "килограмм"));
        Assert.False(MeasureUnits.TryParseRatio("1/2/3", out _));
        Assert.Equal("1/60", MeasureUnits.FormatRatio(1d / 60d));
        Assert.Equal("0,01", MeasureUnits.FormatRatio(0.01d));
        Assert.Equal("24", MeasureUnits.FormatRatio(24d));
        Assert.Equal("минута", units[1].ToString());   // список показывает название, а не запись целиком

        UiThread.Run(() =>
        {
            var panel = new MeasureUnitsPanel(_db.Repo, new MainHost.ShellStub(), new MainHost.DialogStub());
            var tabs = (TabControl)panel.FindName("MeasureTabs");
            Assert.Equal("Время", ((TabItem)tabs.Items[^1]).Header);
            Assert.IsType<DataTemplate>(Application.Current.FindResource("ObjectTypeIcon.50"));   // значок – часики
            var pick = new MeasureUnitsPanel(_db.Repo, new MainHost.ShellStub(), new MainHost.DialogStub(), pick: true);
            Assert.DoesNotContain(((TabControl)pick.FindName("MeasureTabs")).Items.OfType<TabItem>(), t => (string)t.Header == "Время");
        });
    }

    [Fact]
    public void б_Работа_выполнена_в_выбранной_единице_и_умолчание_основная()
    {
        var units = TimeUnits();
        var labour = new LabourField();
        Assert.True(labour.Field.HasTimeUnits);
        Assert.Equal("час", labour.Field.TimeUnit!.Name);   // по умолчанию – основная

        labour.Field.Value = "30";
        Assert.Equal(30d, labour.Current, 4);

        var changed = 0;
        labour.Changed += () => changed++;
        labour.Field.TimeUnit = labour.Field.TimeUnits!.Single(u => u.Name == "минута");
        Assert.Equal(1, changed);
        Assert.Equal(0.5d, labour.Current, 4);
        Assert.True(labour.TryRead(out var added, out _));
        Assert.Equal(0.5d, added, 4);

        // Выбор действует только в этом окне; следующее начинает с основной единицы.
        Assert.Equal("час", new LabourField().Field.TimeUnit!.Name);

        labour.Field.TimeUnit = labour.Field.TimeUnits!.Single(u => u.Name == "рабочий день");
        Assert.Equal(240d, labour.Current, 4);
        labour.Field.Value = "1";
        labour.Field.TimeUnit = labour.Field.TimeUnits!.Single(u => u.Name == "минута");
        Assert.Equal(0.0167d, labour.Current, 4);   // Рв – с точностью до 0,0001 часа
    }

    [Fact]
    public void в_Число_в_окнах_объектов_не_длиннее_4_знаков()
    {
        var third = _db.Repo.AddMeasureUnit(Measures.Mass, string.Empty, "три килограмма", 3d);
        _db.Repo.InsertReturningId("Справочник объектов", new Dictionary<string, object?> { ["Название"] = "Песок" });
        _db.Repo.SetNameUnit("Песок", third);
        UnitShow.Invalidate();
        UnitShow.Refresh();
        var text = UnitShow.Number("Песок", Amounts.Empty.With(Measures.Mass, 1m));
        _out.WriteLine(text);
        Assert.Equal((1m / 3m).ToString("0.####"), text);
        Assert.Equal("1", UnitShow.Number("Без сохранённой единицы", Amounts.Empty.With(Measures.Mass, 1m)));
    }

    [Fact]
    public void д_Основная_выделена_цветом_без_столбца_галочек()
        => UiThread.Run(() =>
        {
            var panel = new MeasureUnitsPanel(_db.Repo, new MainHost.ShellStub(), new MainHost.DialogStub(), startMeasure: Measures.Time);
            var window = new Window { Content = panel, Width = 1000, Height = 700, ShowActivated = false,
                ShowInTaskbar = false, Left = -10000, Top = -10000 };
            try
            {
                window.Show();
                UiThread.DoEvents();
                var grid = (DataGrid)panel.FindName("UnitsGrid");
                Assert.Equal(3, grid.Columns.Count);
                Assert.Equal("Фт", grid.Columns[0].Header);
                Assert.Null(panel.FindName("MakeCurrentButton"));
                var row = UiThread.Find<DataGridRow>(grid).Single(r => ((MeasureUnitsPanel.UnitRow)r.Item).Name == "час");
                Assert.Equal("#FFC71585", ((System.Windows.Media.SolidColorBrush)row.Foreground).Color.ToString());
                Assert.All(UiThread.Find<System.Windows.Shapes.Path>(grid), p =>
                    Assert.DoesNotContain((p.Stroke as System.Windows.Media.SolidColorBrush)?.Color.ToString(), new[] { "#FF2ECC40", "#FFE6B800" }));
            }
            finally { window.Close(); }
        });

    private static void Key(Key key)
    {
        var target = (UIElement)Keyboard.FocusedElement!;
        target.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(target)!, 0, key)
            { RoutedEvent = UIElement.PreviewKeyDownEvent });
        Settle();
    }

    /// <summary>Механизм ввода переходит в несколько тактов (до простоя) – прокачать их все.</summary>
    private static void Settle()
    {
        for (var i = 0; i < 6; i++)
        {
            var frame = new System.Windows.Threading.DispatcherFrame();
            System.Windows.Threading.Dispatcher.CurrentDispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.SystemIdle,
                new Action(() => frame.Continue = false));
            System.Windows.Threading.Dispatcher.PushFrame(frame);
            System.Threading.Thread.Sleep(10);
        }

        // В самодельной таблице теста редактор ячейки к PreparingCellForEdit ещё не построен (ContentPresenter без
        // содержимого), и курсор в него ставит не механизм ввода, а мы – как сделала бы разметка окна.
        if (Keyboard.FocusedElement is DataGrid grid
            && UiThread.Find<DataGridCell>(grid).FirstOrDefault(c => c.IsEditing) is { } cell
            && UiThread.Find<TextBox>(cell).FirstOrDefault() is { } box)
        {
            box.Focus();
        }
    }

    private static string Focused()
    {
        var f = Keyboard.FocusedElement as DependencyObject;
        for (var d = f; d is not null; d = System.Windows.Media.VisualTreeHelper.GetParent(d))
        {
            if (d is ComboBox c)
            {
                return "список:" + ((c.DataContext as FieldEntry)?.Name ?? "?");
            }

            if (d is TextBox t)
            {
                return "ввод:" + ((t.DataContext as FieldEntry)?.Name ?? "?");
            }
        }

        return f?.GetType().Name ?? "нет";
    }

    [Fact]
    public void г_Списки_единиц_с_клавиатуры()
    {
        UiThread.Run(() =>
        {
            var units = _db.Repo.GetMeasureUnits();
            var picker = new FieldEntry
            {
                Name = "Единица измерения",
                IconKind = UnitPicker.Kind,
                UnitItems = UnitPicker.OfMeasure(Measures.Mass, units, null)
            };
            picker.SelectedUnit = picker.UnitItems!.First();
            var labour = new LabourField();
            var fields = new List<FieldEntry>
            {
                new() { Name = "Число", Value = "5" },
                picker,
                new() { Name = "Комментарий", Value = string.Empty },
                labour.Field
            };

            var ok = new Button { Content = "ОК" };
            var grid = new DataGrid
            {
                AutoGenerateColumns = false, CanUserAddRows = false, ItemsSource = fields, Height = 300
            };
            grid.Columns.Add(new DataGridTextColumn { Header = "Поле", Binding = new System.Windows.Data.Binding("Name"), IsReadOnly = true });
            grid.Columns.Add(new DataGridTemplateColumn
            {
                Header = "Значение", Width = new DataGridLength(1, DataGridLengthUnitType.Star),
                CellTemplateSelector = (DataTemplateSelector)Application.Current.FindResource("FormValueSelector"),
                CellEditingTemplateSelector = (DataTemplateSelector)Application.Current.FindResource("FormEditSelector")
            });
            EditFlow.SetEnabled(grid, true);
            EditFlow.SetOkButton(grid, ok);
            var panel = new StackPanel();
            panel.Children.Add(grid);
            panel.Children.Add(ok);
            var window = new Window { Content = panel, Width = 800, Height = 500, Topmost = true, WindowStartupLocation = WindowStartupLocation.Manual, Left = 0, Top = 0 };   // поверх прочих: в длинном прогоне клавиатура иначе уходила другому окну
            window.Show();
            window.Activate();
            UiThread.DoEvents();
            try
            {
                Assert.True(EditFlow.FocusFirstValue(grid));
                Settle();
                Assert.Equal("ввод:Число", Focused());

                Key(System.Windows.Input.Key.Enter);
                Assert.Equal("список:Единица измерения", Focused());   // прежде – пропускался

                // Пробел раскрывает список (в невидимом для мыши окне теста он может тут же закрыться – ловим само раскрытие).
                var combo = (ComboBox)UiThread.Find<ComboBox>(grid).First(c => c.DataContext == picker);
                var opened = false;
                combo.DropDownOpened += (_, _) => opened = true;
                Key(System.Windows.Input.Key.Space);
                Assert.True(opened);
                combo.IsDropDownOpen = false;
                Settle();
                combo.Focus();
                Settle();

                Key(System.Windows.Input.Key.Enter);
                Assert.Equal("ввод:Комментарий", Focused());
                Key(System.Windows.Input.Key.Up);
                Assert.Equal("список:Единица измерения", Focused());   // и назад
                Key(System.Windows.Input.Key.Down);
                Key(System.Windows.Input.Key.Enter);
                Assert.Equal("ввод:Работа выполнена", Focused());
                Key(System.Windows.Input.Key.Enter);
                Assert.Equal("список:Работа выполнена", Focused());   // единица времени – после числа
                Key(System.Windows.Input.Key.Up);
                Assert.Equal("ввод:Работа выполнена", Focused());
                Key(System.Windows.Input.Key.Enter);
                Key(System.Windows.Input.Key.Enter);
                Assert.True(ok.IsKeyboardFocused, Focused());
            }
            finally
            {
                window.Close();
            }
        });
    }

    /// <summary>
    /// ТЕСТ 284 (решение пользователя, 15.10.2026): список ссылки на субъекта обходится клавишами ТЕМ ЖЕ МЕХАНИЗМОМ, что «Единица
    /// измерения» (FieldEntry.IsKeyChooser): Enter встаёт на список, пробел раскрывает, Enter ведёт дальше, ↑ – назад.
    /// </summary>
    [Fact]
    public void д_Тест284_ссылка_на_субъекта_с_клавиатуры()
    {
        UiThread.Run(() =>
        {
            var link = new FieldEntry
            {
                Name = "Хозяин",
                IconKind = FieldEntry.LinkChoiceKind,
                Suggestions = new[] { "(без связи)", "Иван" },
                Value = "(без связи)"
            };
            Assert.True(link.IsKeyChooser);
            var fields = new List<FieldEntry>
            {
                new() { Name = "Число", Value = "5" },
                link,
                new() { Name = "Комментарий", Value = string.Empty }
            };

            var ok = new Button { Content = "ОК" };
            var grid = new DataGrid
            {
                AutoGenerateColumns = false, CanUserAddRows = false, ItemsSource = fields, Height = 300
            };
            grid.Columns.Add(new DataGridTextColumn { Header = "Поле", Binding = new System.Windows.Data.Binding("Name"), IsReadOnly = true });
            grid.Columns.Add(new DataGridTemplateColumn
            {
                Header = "Значение", Width = new DataGridLength(1, DataGridLengthUnitType.Star),
                CellTemplateSelector = (DataTemplateSelector)Application.Current.FindResource("FormValueSelector"),
                CellEditingTemplateSelector = (DataTemplateSelector)Application.Current.FindResource("FormEditSelector")
            });
            EditFlow.SetEnabled(grid, true);
            EditFlow.SetOkButton(grid, ok);
            var panel = new StackPanel();
            panel.Children.Add(grid);
            panel.Children.Add(ok);
            var window = new Window { Content = panel, Width = 800, Height = 500, Topmost = true, WindowStartupLocation = WindowStartupLocation.Manual, Left = 0, Top = 0 };
            window.Show();
            window.Activate();
            UiThread.DoEvents();
            try
            {
                Assert.True(EditFlow.FocusFirstValue(grid));
                Settle();
                Assert.Equal("ввод:Число", Focused());

                Key(System.Windows.Input.Key.Enter);
                Assert.Equal("список:Хозяин", Focused());   // прежде – пропускался

                var combo = (ComboBox)UiThread.Find<ComboBox>(grid).First(c => c.DataContext == link);
                var opened = false;
                combo.DropDownOpened += (_, _) => opened = true;
                Key(System.Windows.Input.Key.Space);
                Assert.True(opened);
                combo.IsDropDownOpen = false;
                Settle();
                combo.Focus();
                Settle();

                Key(System.Windows.Input.Key.Enter);
                Assert.Equal("ввод:Комментарий", Focused());
                Key(System.Windows.Input.Key.Up);
                Assert.Equal("список:Хозяин", Focused());
            }
            finally
            {
                window.Close();
            }
        });
    }
}
