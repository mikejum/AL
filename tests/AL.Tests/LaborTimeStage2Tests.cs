using AL.Data;
using AL.Services;
using AL.ViewModels;
using Xunit;

namespace AL.Tests;

/// <summary>
/// ТЕСТ 217 (решения пользователя, 10.10.2026; «Трудовое время», этап 2):
/// а) «Изменить» уменьшает величину – излишек уносит свою долю Труд (некомпенсируемое выбытие), остатку – прочее;
/// б) окно «Изменить» показывает это сразу: уменьшили число в «Станет» – Труд в той же доле; запись совпадает с показанным;
/// в) плановый объект орудием не бывает – страховка в базе («Выполнить работу»).
/// </summary>
[Collection("Настройки программы")]
public sealed class LaborTimeStage2Tests : IDisposable
{
    private readonly TestBase _db = new();
    private readonly bool _wasShowWork = UserSettings.Current.ShowWorkTime;
    private static readonly IReadOnlyList<PhaseValueData> NoValues = Array.Empty<PhaseValueData>();
    private static readonly DateTime M = new(2026, 1, 1, 10, 0, 0);

    public LaborTimeStage2Tests() => UserSettings.Current.ShowWorkTime = true;

    public void Dispose()
    {
        UserSettings.Current.ShowWorkTime = _wasShowWork;
        _db.Dispose();
    }

    private int Ref(string name)
        => _db.Repo.FindId("Справочник объектов", "Название", name) is { } f
            ? Convert.ToInt32(f)
            : _db.Repo.InsertReturningId("Справочник объектов", new Dictionary<string, object?> { ["Название"] = name });

    private MergeObjectInfo One(string name)
        => _db.Repo.GetObjectsInfo(_db.LiveObjectIds()).Single(i => i.Name.Trim() == name && !i.Planned);

    private void Add(string name, int qty, double work)
        => _db.Repo.AddObjectsWithMerge(_db.Me, null, M, new[] { new ObjectAddData(Ref(name), M, qty, null, null, WorkTime: work) },
            NoValues, NoValues);

    [Fact]
    public void Изменить_Пв_и_Ов_показывают_списки_времени_в_таблице_и_форме()
        => UiThread.Run(() =>
        {
            Add("Болт", 4, 8d);
            var vm = new ModifyOperationViewModel(_db.Repo,
                new MainHost.StateStub { CurrentSubjectId = _db.Me }, new MainHost.DialogStub(),
                new MainHost.ShellStub(), new[] { One("Болт").Id });
            Assert.True(vm.Load());
            var row = Assert.Single(vm.AfterRows);
            var view = new AL.Views.ModifyOperationView();
            var grid = (System.Windows.Controls.DataGrid)view.FindName("AfterGrid");
            var host = new System.Windows.Window { Width = 800, Height = 200, Left = -10000, Top = -10000,
                ShowInTaskbar = false, ShowActivated = false };
            try
            {
                host.Show();
                foreach (var field in new[] { row.ConsumedField, row.SpentField })
                {
                    var column = Assert.IsType<System.Windows.Controls.DataGridTemplateColumn>(
                        grid.Columns.Single(c => Lang.Ru(c.Header as string) == field.Name));
                    foreach (var editing in new[] { false, true })
                    foreach (var form in new[] { false, true })
                    {
                        var template = form
                            ? (System.Windows.DataTemplate)view.FindResource(editing ? "FormEditTime" : "FormValueTime")
                            : editing ? column.CellEditingTemplate : column.CellTemplate;
                        var content = (System.Windows.FrameworkElement)template.LoadContent();
                        // Как в DataGrid: контекст приходит от строки, а ContentPresenter
                        // назначает собственный DataContext уже выбранному полю.
                        var parent = new System.Windows.Controls.Grid { DataContext = form ? field : row };
                        parent.Children.Add(content);
                        host.Content = parent;
                        UiThread.DoEvents();
                        host.UpdateLayout();
                        var combos = Descendants<System.Windows.Controls.ComboBox>(content).ToList();
                        Assert.True(combos.Count == 1,
                            $"{field.Name}, форма={form}, правка={editing}, единицы={field.HasTimeUnits}, "
                            + $"содержимое={(content as System.Windows.Controls.ContentPresenter)?.Content?.GetType().Name}; "
                            + string.Join(", ", Descendants<System.Windows.FrameworkElement>(content).Select(e => e.GetType().Name)));
                        var combo = combos[0];
                        Assert.Same(field.TimeUnits, combo.ItemsSource);
                        Assert.Same(field.TimeUnit, combo.SelectedItem);
                        if (editing)
                        {
                            var editor = Assert.Single(Descendants<System.Windows.Controls.TextBox>(content));
                            editor.Text = "2";
                            editor.GetBindingExpression(System.Windows.Controls.TextBox.TextProperty)!.UpdateSource();
                            Assert.Equal("2", field.Value);
                        }
                    }
                }
            }
            finally { host.Close(); }

            static IEnumerable<T> Descendants<T>(System.Windows.DependencyObject root) where T : System.Windows.DependencyObject
            {
                if (root is T match) yield return match;
                for (var i = 0; i < System.Windows.Media.VisualTreeHelper.GetChildrenCount(root); i++)
                    foreach (var item in Descendants<T>(System.Windows.Media.VisualTreeHelper.GetChild(root, i)))
                        yield return item;
            }
        });

    [Fact]
    public void Смена_единицы_Пв_Ов_обновляет_только_показ_без_пересоздания_списка()
        => UiThread.Run(() =>
    {
        Add("Болт", 4, 8d);
        var vm = new ModifyOperationViewModel(_db.Repo, new MainHost.StateStub { CurrentSubjectId = _db.Me },
            new MainHost.DialogStub(), new MainHost.ShellStub(), new[] { One("Болт").Id });
        Assert.True(vm.Load());
        var row = Assert.Single(vm.AfterRows);
        var view = new AL.Views.ModifyOperationView();
        var host = new System.Windows.Window { Width = 600, Height = 200, Left = -10000, Top = -10000,
            ShowInTaskbar = false, ShowActivated = false };
        try
        {
            foreach (var field in new[] { row.ConsumedField, row.SpentField })
            {
                field.Value = "2";
                var grid = new System.Windows.Controls.DataGrid { AutoGenerateColumns = false, ItemsSource = new[] { field } };
                grid.Columns.Add(new System.Windows.Controls.DataGridTemplateColumn { Header = field.Name,
                    CellTemplate = (System.Windows.DataTemplate)view.FindResource("FormValueTime"),
                    CellEditingTemplate = (System.Windows.DataTemplate)view.FindResource("FormEditTime") });
                host.Content = grid;
                host.Show();
                UiThread.DoEvents();
                var combo = All<System.Windows.Controls.ComboBox>(grid).Single();
                var valueChanges = 0;
                System.ComponentModel.PropertyChangedEventHandler onChange = (_, e) => { if (e.PropertyName == nameof(FieldEntry.Value)) valueChanges++; };
                field.PropertyChanged += onChange;
                var minutes = field.TimeUnits!.Single(u => u.Name == "минута");
                combo.SelectedItem = minutes;
                Assert.Same(minutes, field.TimeUnit); // До следующего прохода Dispatcher.
                Assert.Equal("120", field.TimeValue);
                Assert.Equal("2", field.Value);
                Assert.Equal(0, valueChanges);
                field.PropertyChanged -= onChange;
                var args = new System.Windows.Input.MouseButtonEventArgs(System.Windows.Input.Mouse.PrimaryDevice, 0,
                    System.Windows.Input.MouseButton.Left) { RoutedEvent = System.Windows.Input.Mouse.MouseUpEvent, Source = combo };
                typeof(AL.Views.EditFlow).GetMethod("OnMouseUp", System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic)!
                    .Invoke(null, new object[] { grid, args });
                UiThread.DoEvents();
                Assert.Same(combo, All<System.Windows.Controls.ComboBox>(grid).Single());
                Assert.False(All<System.Windows.Controls.DataGridCell>(grid).Single().IsEditing);
                Assert.Contains(All<System.Windows.Controls.TextBlock>(grid), text => text.Text == "120");
            }
        }
        finally { host.Close(); }
        static IEnumerable<T> All<T>(System.Windows.DependencyObject parent) where T : System.Windows.DependencyObject
        {
            if (parent is T value) yield return value;
            for (var i = 0; i < System.Windows.Media.VisualTreeHelper.GetChildrenCount(parent); i++)
                foreach (var child in All<T>(System.Windows.Media.VisualTreeHelper.GetChild(parent, i))) yield return child;
        }
    });

    [Fact]
    public void Изменить_Пв_и_Ов_в_единицах_времени_сохраняет_часы()
        => UiThread.Run(() =>
        {
            Add("Болт", 4, 8d);
            var dialog = new MainHost.DialogStub();
            ModifyOperationViewModel Open()
            {
                var vm = new ModifyOperationViewModel(_db.Repo,
                    new MainHost.StateStub { CurrentSubjectId = _db.Me }, dialog,
                    new MainHost.ShellStub(), new[] { One("Болт").Id });
                Assert.True(vm.Load(), string.Join(" | ", dialog.Messages));
                return vm;
            }

            var window = Open();
            var row = Assert.Single(window.AfterRows);
            Assert.True(row.ConsumedField.HasTimeUnits);
            Assert.True(row.SpentField.HasTimeUnits);
            Assert.All(row.ConsumedField.TimeUnits!, u => Assert.Equal(Measures.Time, u.Measure));
            Assert.True(row.ConsumedField.TimeUnit!.IsBase);
            Assert.True(row.SpentField.TimeUnit!.IsBase);

            var unchanged = row.LaborText;
            row.ConsumedField.TimeUnit = row.ConsumedField.TimeUnits!.Single(u => u.Name == "минута");
            row.SpentField.TimeUnit = row.SpentField.TimeUnits!.Single(u => u.Name == "минута");
            Assert.Equal("480", row.ConsumedField.TimeValue);
            Assert.Equal(unchanged, row.LaborText); // смена единицы сама по себе накопители не меняет

            row.ConsumedField.TimeValue = "90";
            row.SpentField.TimeValue = "30";
            Assert.Equal(new Labor(1.5d, 0.5d), row.CurrentLabor);
            Assert.Equal(1d, WorkTimeRule.Parse(row.WorkField.Value));
            Assert.True(window.TryCommit(), string.Join(" | ", dialog.Messages));
            Assert.Equal(new Labor(1.5d, 0.5d), One("Болт").Labor);

            var reopened = Assert.Single(Open().AfterRows);
            Assert.True(reopened.ConsumedField.TimeUnit!.IsBase);
            Assert.True(reopened.SpentField.TimeUnit!.IsBase);
            Assert.Equal(new Labor(1.5d, 0.5d), reopened.CurrentLabor);
            reopened.ConsumedField.TimeUnit = reopened.ConsumedField.TimeUnits!.Single(u => u.Name == "минута");
            reopened.ConsumedField.TimeValue = "1";
            Assert.Equal("1", reopened.ConsumedField.TimeValue);
            Assert.Equal(0.0167d, reopened.CurrentLabor!.Value.Consumed, 4);
        });

    [Fact]
    public void а_Уменьшение_количества_излишек_уносит_долю_Труд()
    {
        Add("Болт", 4, 8d);
        var at = M.AddHours(1);
        _db.Repo.ModifyObjects(new[] { new ModifyObjectInput(One("Болт").Id, 3, null, null, Name: "Болт") },
            at, at, null, NoValues, NoValues, NoValues);

        var bolt = One("Болт");
        Assert.Equal(3, bolt.Amounts.Qty);
        Assert.Equal(6d, bolt.WorkTime ?? 0d, 4);
    }

    [Fact]
    public void б_Окно_Изменить_показывает_долю_и_пишет_её()
    {
        Add("Болт", 4, 8d);
        var w = new ModifyOperationViewModel(_db.Repo, new MainHost.StateStub { CurrentSubjectId = _db.Me },
            new MainHost.DialogStub(), new MainHost.ShellStub(), new[] { One("Болт").Id });
        Assert.True(w.Load());
        var after = w.AfterRows[0];
        Assert.Equal(8d, WorkTimeRule.Parse(after.WorkField.Value));

        after.FieldOf(Measures.Qty).Value = "3";
        Assert.Equal(6d, WorkTimeRule.Parse(after.WorkField.Value));

        after.FieldOf(Measures.Qty).Value = "5";   // увеличение – добавка без труда
        Assert.Equal(8d, WorkTimeRule.Parse(after.WorkField.Value));

        after.FieldOf(Measures.Qty).Value = "2";
        Assert.True(w.TryCommit());
        var bolt = One("Болт");
        Assert.Equal(2, bolt.Amounts.Qty);
        Assert.Equal(4d, bolt.WorkTime ?? 0d, 4);
    }

    [Fact]
    public void в_Плановый_объект_не_орудие()
    {
        Add("Стул", 1, 0d);
        _db.Repo.AddObjectsWithMerge(_db.Me, null, M,
            new[] { new ObjectAddData(Ref("Молоток"), M.AddDays(10), 1, null, null) }, NoValues, NoValues);
        var hammer = _db.Repo.GetObjectsInfo(_db.LiveObjectIds()).Single(i => i.Name.Trim() == "Молоток");
        Assert.True(hammer.Planned);

        var at = M.AddHours(1);
        var ex = Assert.ThrowsAny<Exception>(() => _db.Repo.PerformWork(new WorkDoneInput(_db.Me,
                new[] { new WorkToolInput(hammer.Id, 2d) }, new[] { One("Стул").Id }, Array.Empty<WorkPayment>(),
                new ExchangeSideInput(at, at, null, NoValues, NoValues, NoValues), at),
            new[] { 2d }));
        Assert.Contains("Плановый объект не может быть орудием", ex.Message);
        Assert.Equal(0d, One("Стул").WorkTime ?? 0d);
    }
}
