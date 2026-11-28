using System.Data;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using AL.Data;
using AL.Services;
using AL.ViewModels;
using AL.Views;
using Xunit;
using Xunit.Abstractions;

namespace AL.Tests;

/// <summary>
/// ТЕСТ 193 (замечания пользователя, 09.10.2026):
/// а) «Разобрать» двух собранных весовых – «Число» части заперто сразу (прежде правилось, а после смены единицы запиралось:
///    «Число» не перенимало запирание поля измерителя при подключении единиц);
/// б) «Посмотреть извещение» (прежде «Посмотреть документ») притушена при снятой «Обмениваться извещениями с «чужими»»;
/// в) граница верхней и нижней таблиц окна выбора тянется плавно, по точкам; высота запоминается; не ниже двух записей.
/// </summary>
[Collection("Настройки программы")]
public sealed class UserRequests1009Tests : IDisposable
{
    private readonly TestBase _db = new();
    private readonly ITestOutputHelper _out;

    public UserRequests1009Tests(ITestOutputHelper output)
    {
        _out = output;
        UnitShow.Init(_db.Repo);
    }

    public void Dispose() => _db.Dispose();

    private void Add(string name, int? qty, double? mass)
    {
        var reference = _db.Repo.FindId("Справочник объектов", "Название", name) is { } id
            ? Convert.ToInt32(id)
            : _db.Repo.InsertReturningId("Справочник объектов", new Dictionary<string, object?> { ["Название"] = name });
        var n = DateTime.Now.AddMinutes(-30);
        var m = new DateTime(n.Year, n.Month, n.Day, n.Hour, n.Minute, 0);
        _db.Repo.AddObjectsWithMerge(_db.Me, null, m, new[] { new ObjectAddData(reference, m, qty, mass, null) },
            Array.Empty<PhaseValueData>(), Array.Empty<PhaseValueData>());
    }

    [Fact]
    public void а_Число_запертой_части_заперто_сразу_и_после_смены_единицы()
    {
        var row = new SplitPartRowViewModel("Песок", editable: true, Measures.All, withFlags: true);
        row.FieldOf(Measures.Mass).Value = "10";
        row.FieldOf(Measures.Mass).IsReadOnly = true;   // так «Разобрать» запирает числа части
        Assert.True(row.AttachUnits(new[] { Measures.Mass }, "Ед."));
        var number = row.UnitNumberField!;
        Assert.True(number.IsReadOnly);   // прежде – правилось

        var tonne = row.UnitField!.UnitItems!.First(i => i.Unit?.Name == "тонна");
        row.UnitField.SelectedUnit = tonne;
        Assert.True(number.IsReadOnly);
        Assert.Equal("0,01", number.Value);

        // Открытое поле – «Число» открыто (количество кучи в «Разобрать»).
        var heap = new SplitPartRowViewModel("Болт", editable: true, Measures.All, withFlags: true);
        heap.FieldOf(Measures.Qty).Value = "3";
        heap.FieldOf(Measures.Qty).IsReadOnly = false;
        Assert.True(heap.AttachUnits(new[] { Measures.Qty }, "Ед."));
        Assert.False(heap.UnitNumberField!.IsReadOnly);
    }

    private static Button DocumentButton(CurrentObjectsView view)
        => UiThread.Find<Button>(view).First(b => (b.ToolTip as string) == Lang.T("Посмотреть извещение") && b.IsVisible);

    [Fact]
    public void б_Посмотреть_извещение_притушена_без_обмена_извещениями()
    {
        Add("Болт", 5, null);
        foreach (var sync in new[] { false, true })
        {
            UiThread.Run(() =>
            {
                var vm = ObjectListTestFactory.All(_db.Repo, new MainHost.StateStub { CurrentSubjectId = _db.Me, SyncWithCounterparties = sync },
                    new MainHost.DialogStub(), new MainHost.ShellStub());
                vm.Activate();
                var view = new CurrentObjectsView { DataContext = vm };
                var window = new Window { Content = view, Width = 1200, Height = 800, ShowActivated = false,
                    WindowStartupLocation = WindowStartupLocation.Manual, Left = -10000, Top = -10000 };
                window.Show();
                UiThread.DoEvents();
                try
                {
                    vm.SelectedRow = vm.View!.Cast<DataRowView>().First();
                    UiThread.DoEvents();
                    Assert.False(DocumentButton(view).IsEnabled); // у добавленного объекта извещения нет
                }
                finally
                {
                    window.Close();
                }
            });
        }
    }

    /// <summary>Граница – по точкам (решение пользователя, 09.10.2026): плавная, без подгонки под строки; высота запоминается; не ниже двух записей.</summary>
    [Fact]
    public void г_Граница_по_точкам_плавно_и_запоминается()
    {
        Add("Болт", 5, null);
        const string key = "Окно выбора: высота нижней таблицы";
        var was = UserSettings.Current.GetViewMode(key, 0);
        UserSettings.Current.SetViewMode(key, 0);
        try
        {
            UiThread.Run(() =>
            {
                var vm = new MergeObjectsViewModel(_db.Repo, new MainHost.StateStub { CurrentSubjectId = _db.Me },
                    new MainHost.DialogStub(), new MainHost.ShellStub());
                vm.Activate();
                var view = new CurrentObjectsView { DataContext = vm };
                var window = new Window { Content = view, Width = 1200, Height = 900, ShowActivated = false,
                    WindowStartupLocation = WindowStartupLocation.Manual, Left = -10000, Top = -10000 };
                window.Show();
                UiThread.DoEvents();
                try
                {
                    var chosen = (DataGrid)view.FindName("ChosenGrid");
                    var thumb = (Thumb)view.FindName("ChosenSplitter");
                    var top = (DataGrid)view.FindName("Grid");
                    var before = chosen.ActualHeight;

                    thumb.RaiseEvent(new DragStartedEventArgs(0, 0) { RoutedEvent = Thumb.DragStartedEvent });
                    thumb.RaiseEvent(new DragDeltaEventArgs(0, -37) { RoutedEvent = Thumb.DragDeltaEvent });   // не кратно строке
                    thumb.RaiseEvent(new DragCompletedEventArgs(0, -37, false) { RoutedEvent = Thumb.DragCompletedEvent });
                    UiThread.DoEvents();
                    _out.WriteLine($"{before} → {chosen.ActualHeight}");
                    Assert.Equal(before + 37, chosen.ActualHeight, 0);
                    Assert.Equal(0, WholeRows.GetCount(chosen));            // подгонки по строкам нет
                    Assert.True(double.IsPositiveInfinity(top.MaxHeight));  // и у верхней
                    Assert.Equal((int)Math.Round(before + 37), UserSettings.Current.GetViewMode(key, 0));

                    var again = new CurrentObjectsView();
                    Assert.Equal(Math.Round(before + 37), ((DataGrid)again.FindName("ChosenGrid")).Height, 0);

                    // Вниз до упора – ровно две записи: заголовок и две строки (прежде с запасом – почти три).
                    thumb.RaiseEvent(new DragStartedEventArgs(0, 0) { RoutedEvent = Thumb.DragStartedEvent });
                    thumb.RaiseEvent(new DragDeltaEventArgs(0, 1000) { RoutedEvent = Thumb.DragDeltaEvent });
                    thumb.RaiseEvent(new DragCompletedEventArgs(0, 1000, false) { RoutedEvent = Thumb.DragCompletedEvent });
                    UiThread.DoEvents();
                    var header = UiThread.Find<DataGridColumnHeadersPresenter>(chosen).First().ActualHeight;
                    _out.WriteLine($"заголовок {header}, наименьшая {chosen.ActualHeight}");
                    Assert.Equal(header + 2 * chosen.RowHeight + chosen.BorderThickness.Top + chosen.BorderThickness.Bottom, chosen.ActualHeight, 1);
                }
                finally
                {
                    window.Close();
                }
            });
        }
        finally
        {
            UserSettings.Current.SetViewMode(key, was);
        }
    }
    [Fact]
    public void Граница_восстанавливается_у_заранее_созданного_и_повторно_показанного_окна()
    {
        const string key = "Окно выбора: высота нижней таблицы";
        var before = UserSettings.Current.GetViewMode(key, 0);
        try
        {
            UiThread.Run(() =>
            {
                UserSettings.Current.SetViewMode(key, 160);
                var vm = new MergeObjectsViewModel(_db.Repo, new MainHost.StateStub { CurrentSubjectId = _db.Me },
                    new MainHost.DialogStub(), new MainHost.ShellStub());
                vm.Activate();
                var cached = new CurrentObjectsView { DataContext = vm };
                // Другая страница поменяла общую высоту после предварительного построения этой.
                UserSettings.Current.SetViewMode(key, 245);
                var window = new Window { Content = cached, Width = 1200, Height = 900,
                    ShowActivated = false, ShowInTaskbar = false, Left = -10000, Top = -10000 };
                try
                {
                    window.Show();
                    UiThread.DoEvents();
                    var lower = (DataGrid)cached.FindName("ChosenGrid");
                    Assert.Equal(245, lower.ActualHeight, 0);
                    window.Content = null;
                    UiThread.DoEvents();
                    UserSettings.Current.SetViewMode(key, 310);
                    window.Content = cached;
                    UiThread.DoEvents();
                    Assert.Equal(310, lower.ActualHeight, 0);
                    UserSettings.Current.SetViewMode(key, 275);
                    cached.OnShownAgain();
                    UiThread.DoEvents();
                    Assert.Equal(275, lower.ActualHeight, 0);
                }
                finally { window.Close(); }
            });
        }
        finally
        {
            UserSettings.Current.SetViewMode(key, before);
            UserSettings.Current.Save();
        }
    }
}
