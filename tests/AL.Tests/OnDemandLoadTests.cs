using System.Data;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Threading;
using AL.Services;
using AL.ViewModels;
using AL.Views;
using Xunit;

namespace AL.Tests;

/// <summary>
/// ТЕСТ 190 (в ветке choose – 183) – фильтрация по требованию: флажок в параметрах, «Показать» в объектах. Флажок снят – всё как
/// прежде. Поставлен – таблица пуста при открытии и при включении флажка; смена действия, строка поиска и отборы её не меняют;
/// заполняется по «Показать»; уход на другой пункт снова очищает; переход с целью («Посмотреть резерв» – RequestFocus) читает сам;
/// состояние флажка – в настройках.
/// </summary>
[Collection("Настройки программы")]
public sealed class OnDemandLoadTests : IDisposable
{
    private readonly TestBase _db;

    public OnDemandLoadTests()
    {
        _db = new TestBase();
    }

    public void Dispose() => _db.Dispose();

    private void Seed(params string[] names)
    {
        var n = DateTime.Now.AddMinutes(-5);
        var m = new DateTime(n.Year, n.Month, n.Day, n.Hour, n.Minute, n.Second);
        foreach (var name in names)
        {
            var reference = _db.Repo.InsertReturningId("Справочник объектов", new Dictionary<string, object?> { ["Название"] = name });
            _db.Repo.AddObjectsWithMerge(_db.Me, null, m, new[] { new AL.Data.ObjectAddData(reference, m, 1, null, null) },
                Array.Empty<AL.Data.PhaseValueData>(), Array.Empty<AL.Data.PhaseValueData>());
        }
    }

    private static void Idle()
    {
        UiThread.DoEvents();
        Dispatcher.CurrentDispatcher.Invoke(DispatcherPriority.SystemIdle, new Action(() => { }));
        UiThread.DoEvents();
    }

    [Fact]
    public void Операции_используют_режим_из_параметров_без_местного_флажка()
    {
        Seed("Стол");
        var was = UserSettings.Current.LoadOnDemand;
        UserSettings.Current.LoadOnDemand = false;
        try
        {
            using var host = new MainHost(_db);
            UiThread.Run(() =>
            {
                var main = host.Main;
                var vm = main.Reports.Operations;
                main.Navigate(vm);
                var view = new CurrentOperationsView { DataContext = vm };
                var window = new Window { Content = view, DataContext = main, Width = 1400, Height = 800,
                    ShowActivated = false, ShowInTaskbar = false, Left = -10000, Top = -10000 };
                window.Show();
                try
                {
                    Idle();
                    var show = Assert.Single(UiThread.Find<Button>(view), b => ReferenceEquals(b.Command, main.ShowOnDemandCommand));
                    Assert.Equal(Visibility.Collapsed, show.Visibility);
                    Assert.DoesNotContain(UiThread.Find<CheckBox>(view), b => b.ToolTip?.ToString() == Lang.T("Выборка по запросу"));
                    main.OnDemandLoad = true;
                    Idle();
                    Assert.True(show.IsVisible);
                    Assert.Equal(0, vm.View?.Count ?? 0);
                    vm.FilterAction = 7;
                    main.ShowOnDemandCommand.Execute(null);
                    Idle();
                    Assert.Equal(0, vm.View?.Count ?? 0);
                    vm.FilterAction = 1;
                    Assert.Equal(0, vm.View?.Count ?? 0);
                    main.ShowOnDemandCommand.Execute(null);
                    Idle();
                    Assert.True(vm.View?.Count > 0);
                    main.OnDemandLoad = false;
                    Idle();
                    Assert.Equal(Visibility.Collapsed, show.Visibility);
                    vm.FilterAction = 7;
                    Assert.Equal(0, vm.View?.Count ?? 0);
                }
                finally { window.Close(); }
            });
        }
        finally { UserSettings.Current.LoadOnDemand = was; }
    }

    [Fact]
    public void Таблица_заполняется_только_по_Показать()
    {
        Seed("Стол", "Стул", "Шкаф");
        var was = UserSettings.Current.LoadOnDemand;
        UserSettings.Current.LoadOnDemand = false;
        using var host = new MainHost(_db);
        UiThread.Run(() =>
        {
            var main = host.Main;
            var add = ((OperationsViewModel)main.Nodes[0]).Add;     // «Добавить» – действие того же окна выбора (09.10.2026)
            var setup = main.Reports.Setup;                       // другой пункт меню («Остатки и обороты»)
            var parameters = main.Nodes.OfType<SettingsViewModel>().Single().SystemParameters;
            var chooser = main.Reports.Objects;
            var all = ObjectListTestFactory.All(chooser);
            var current = chooser.Actions.OfType<ModifyObjectsViewModel>().Single();
            main.Navigate(all);
            var pane = new PageCache { DataContext = main };
            pane.SetBinding(PageCache.PageProperty, new System.Windows.Data.Binding(nameof(MainViewModel.SelectedContent)));
            var window = new Window { Content = pane, DataContext = main, Width = 1400, Height = 800, ShowActivated = false,
                WindowStartupLocation = WindowStartupLocation.Manual, Left = -10000, Top = -10000 };
            window.Show();
            Idle();
            try
            {
                int Rows() => (main.SelectedContent as ReportViewModelBase)?.View?.Count ?? 0;

                // Флажок снят – как прежде: список читается сам, поиск фильтрует сразу.
                Assert.True(all.SupportsOnDemand);
                Assert.True(add.SupportsOnDemand);   // и «Добавить (Пл.+)» (09.10.2026)
                var show = Assert.Single(UiThread.Find<Button>(window),
                    button => ReferenceEquals(button.Command, main.ShowOnDemandCommand));
                Assert.Equal(Visibility.Collapsed, show.Visibility);
                var tool = Assert.Single(UiThread.Find<TextBox>(window), box => box.Name == "HostToolBox");
                var fullWidth = tool.ActualWidth;
                Assert.Equal(3, Rows());
                all.SearchText = "Стол";
                Idle();
                Assert.Equal(1, Rows());
                all.SearchText = string.Empty;
                Idle();

                main.Navigate(parameters);
                Idle();
                var onDemand = Assert.Single(UiThread.Find<CheckBox>(window), box => box.Name == "OnDemandFilterCheckBox");
                Assert.Contains(UiThread.Find<TextBlock>(onDemand),
                    text => text.IsVisible && text.ActualWidth > 0 && text.Text == Lang.T("Режим фильтрации по требованию"));
                Assert.False(onDemand.IsChecked);
                onDemand.SetCurrentValue(ToggleButton.IsCheckedProperty, true);
                Idle();
                main.Navigate(all);
                Idle();
                Assert.True(show.IsVisible);
                Assert.True(tool.ActualWidth < fullWidth);
                Assert.True(UserSettings.Current.LoadOnDemand);
                Assert.Equal(0, Rows());

                // Поиск, смена действия – ничего.
                all.SearchText = "Стол";
                Idle();
                Assert.Equal(0, Rows());
                main.Navigate(current);
                Idle();
                Assert.Equal(0, Rows());

                // «Показать» – по нынешним отборам и поиску.
                main.ShowOnDemandCommand.Execute(null);
                Idle();
                Assert.Same(current, main.SelectedContent);
                string Shown() => ((ReportViewModelBase)main.SelectedContent!).View!.Cast<DataRowView>().Single()["Название"].ToString()!.Trim();
                Assert.Equal("Стол", Shown());   // строка поиска перешла со сменой действия (окно выбора)
                ((ReportViewModelBase)main.SelectedContent!).SearchText = "Стул";
                Idle();
                Assert.Equal("Стол", Shown());   // поиск без «Показать» – ничего
                main.ShowOnDemandCommand.Execute(null);
                Idle();
                Assert.Equal("Стул", Shown());

                // Уход на другой пункт – пусто при возврате.
                main.Navigate(setup);
                Idle();
                main.Navigate(current);
                Idle();
                Assert.Equal(0, Rows());

                // Переход с целью читает сам.
                var id = Convert.ToInt32(_db.LiveObjectIds().First());
                ((ReportViewModelBase)main.SelectedContent!).SearchText = string.Empty;
                Assert.True(((CurrentObjectsViewModel)main.SelectedContent!).RequestFocus(id));
                Idle();
                Assert.Equal(3, Rows());
                main.Navigate(setup);
                Idle();

                // Сняли флажок на очищенной таблице – она сразу заполняется по установленным отборам (09.10.2026).
                main.Navigate(current);
                Idle();
                Assert.Equal(0, Rows());
                main.OnDemandLoad = false;
                Idle();
                Assert.Equal(3, Rows());

                // Сняли – всё как прежде.
                main.Navigate(setup);
                Idle();
                all.SearchText = string.Empty;   // осталось «Стол» с начала теста
                main.Navigate(all);
                Idle();
                Assert.Equal(3, Rows());
                Assert.False(UserSettings.Current.LoadOnDemand);
            }
            finally
            {
                UserSettings.Current.LoadOnDemand = was;
                window.Close();
            }
        });
    }
}
