using System.Data;
using System.Windows;
using System.Windows.Controls;
using AL.Data;
using AL.ViewModels;
using AL.Views;
using Xunit;

namespace AL.Tests;

/// <summary>
/// ТЕСТ 210 (в ветке choose – 206; решение пользователя, 09.10.2026; смена действия в «1. Выбрать объект»):
/// а) список ПЕРЕЗАПОЛНЯЕТСЯ РАЗНИЦЕЙ – новые строки встают на свои места, совпавшие остаются теми же строками таблицы,
///    сброса списка (а с ним постройки всех видимых строк) нет; порядок – как у прочитанного;
/// б) «Дата выбытия» есть в данных у всех пунктов окна выбора – переход «Все объекты» ↔ «Текущие» таблицу не меняет
///    (столбцы не строятся заново); столбец «Выбыл» виден только у «Все объекты», в форме прочих его нет.
/// </summary>
[Collection("Настройки программы")]
public sealed class ChooserSwitchSpeedTests : IDisposable
{
    private readonly TestBase _db = new();

    public void Dispose() => _db.Dispose();

    private void Seed(string name, int minutesAgo)
    {
        var n = DateTime.Now.AddMinutes(-minutesAgo);
        var m = new DateTime(n.Year, n.Month, n.Day, n.Hour, n.Minute, n.Second);
        var reference = _db.Repo.InsertReturningId("Справочник объектов", new Dictionary<string, object?> { ["Название"] = name });
        _db.Repo.AddObjectsWithMerge(_db.Me, null, m, new[] { new ObjectAddData(reference, m, 1, null, null) },
            Array.Empty<PhaseValueData>(), Array.Empty<PhaseValueData>());
    }

    private static List<object> Ids(DataView view) => view.Cast<DataRowView>().Select(r => r["ID"]).ToList();

    [Fact]
    public void Обновление_полей_строки_не_показывает_промежуточный_результат_фильтра()
    {
        var shown = new DataTable();
        shown.Columns.Add("ID", typeof(int));
        shown.Columns.Add("A", typeof(int));
        shown.Columns.Add("B", typeof(int));
        shown.Rows.Add(1, 1, 1);
        shown.AcceptChanges();
        var row = shown.Rows[0];
        var view = shown.DefaultView;
        view.RowFilter = "A = B";
        var fresh = shown.Copy();
        fresh.Rows[0]["A"] = 2;
        fresh.Rows[0]["B"] = 2;
        var changes = new List<System.ComponentModel.ListChangedType>();
        view.ListChanged += (_, e) =>
        {
            changes.Add(e.ListChangedType);
            Assert.Single(view.Cast<DataRowView>());
        };

        var refill = typeof(ReportViewModelBase).GetMethod("RefillByDiff",
            System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic)!;
        Assert.True((bool)refill.Invoke(null, new object[] { shown, fresh })!);
        Assert.Equal(new[] { System.ComponentModel.ListChangedType.ItemChanged }, changes);
        Assert.Same(row, view[0].Row);
        Assert.Equal(2, row["A"]);
        Assert.Equal(2, row["B"]);
        Assert.Equal(DataRowState.Unchanged, row.RowState);
    }

    [Fact]
    public void а_Список_перезаполняется_разницей()
    {
        Seed("Первый Т206", 30);
        Seed("Третий Т206", 10);
        using var host = new MainHost(_db);
        UiThread.Run(() =>
        {
            var chooser = ((OperationsViewModel)host.Main.Nodes[0]).Objects;
            var list = (CurrentObjectsViewModel)chooser.Entries.First(e => e.Number == 1).Target!;
            host.Main.Navigate(list);
            list.Activate();
            var view = list.View!;
            var before = view.Cast<DataRowView>().ToDictionary(r => r["ID"], r => r.Row);
            Assert.Equal(2, before.Count);

            var resets = 0;
            var added = 0;
            ((System.ComponentModel.IBindingList)view).ListChanged += (_, e) =>
            {
                if (e.ListChangedType == System.ComponentModel.ListChangedType.Reset)
                {
                    resets++;
                }
                else if (e.ListChangedType == System.ComponentModel.ListChangedType.ItemAdded)
                {
                    added++;
                }
            };

            Seed("Второй Т206", 20);   // между прежними по времени
            list.Load();

            Assert.Same(view, list.View);
            Assert.Equal(0, resets);
            Assert.Equal(1, added);
            Assert.Equal(3, view.Count);
            foreach (var kept in before)
            {
                Assert.Same(kept.Value, view.Cast<DataRowView>().Single(r => Equals(r["ID"], kept.Key)).Row);   // та же строка
            }

            // Порядок – как у прочитанного заново (новая строка на своём месте, не в конце).
            var shownOrder = Ids(view);
            var fresh = new DataView(((DataTable)typeof(CurrentObjectsViewModel)
                .GetMethod("BuildData", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic
                    | System.Reflection.BindingFlags.Public, Type.EmptyTypes)!.Invoke(list, null)!));
            Assert.Equal(Ids(fresh), shownOrder);
            Assert.All(view.Cast<DataRowView>(), r => Assert.Equal(DataRowState.Unchanged, r.Row.RowState));
        });
    }

    [Fact]
    public void б_Дата_выбытия_у_всех_пунктов_видна_у_Все_объекты()
    {
        Seed("Образец Т206", 10);
        using var host = new MainHost(_db);
        UiThread.Run(() =>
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
            CurrentObjectsViewModel? shown = null;
            try
            {
                chooser.SelectNumber(1);
                main.Navigate(chooser);
                UiThread.DoEvents();
                shown = (CurrentObjectsViewModel)main.SelectedContent!;
                shown.ShowAllObjects();
                shown.ViewModeCode = 0;
                UiThread.DoEvents();
                var view = UiThread.Find<CurrentObjectsView>(pane).Single(v => v.IsVisible);
                var grid = (DataGrid)view.FindName("Grid");
                DataGridColumn Departure() => grid.Columns.Single(c => c.SortMemberPath == "Дата выбытия");
                Assert.Equal(Visibility.Visible, Departure().Visibility);
                var table = ((DataView)grid.ItemsSource).Table;
                var generated = 0;
                grid.AutoGeneratedColumns += (_, _) => generated++;

                shown.FilterPresence = CurrentObjectsViewModel.PresenceCurrent;
                UiThread.DoEvents();
                Assert.Same(table, ((DataView)grid.ItemsSource).Table);   // та же таблица
                Assert.Equal(0, generated);
                Assert.Equal(Visibility.Collapsed, Departure().Visibility);
                var current = (CurrentObjectsViewModel)main.SelectedContent!;
                current.ViewModeCode = 1;
                UiThread.DoEvents();
                Assert.DoesNotContain(current.CurrentFields, f => f.Name is "Выбыл" or "Дата выбытия");
                current.ViewModeCode = 0;
                UiThread.DoEvents();

                current.ShowAllObjects();
                UiThread.DoEvents();
                Assert.Equal(0, generated);
                Assert.Equal(Visibility.Visible, Departure().Visibility);
            }
            finally
            {
                if (main.SelectedContent is CurrentObjectsViewModel vm)
                {
                    vm.ViewModeCode = 0;
                }

                window.Close();
            }
        });
    }
}
