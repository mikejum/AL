using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using AL.Services;
using AL.ViewModels;
using AL.Views;
using Xunit;
using Xunit.Abstractions;

namespace AL.Tests;

/// <summary>
/// ТЕСТ 202 (в ветке – 194; решение пользователя, 09.10.2026): «Умолчания» открывались ~1 с – при каждом заходе строки таблицы строились заново
/// (~25 мс на строку), хотя база – 13 мс. а) строки заменяются, только если изменились (поля «Свойств», сохранённые умолчания);
/// б) при построении окна заранее (PageCache.Prebuild) строки наполняются и таблица строит их тогда же; первый заход – те же
/// строки таблицы, без перестройки. в) окно при уходе не снимается, а прячется (StaysAttached), строки при возврате
/// перечитываются после показа.
/// </summary>
[Collection("Настройки программы")]
public sealed class DefaultsRowsKeptTests : IDisposable
{
    private readonly TestBase _db = new();
    private readonly ITestOutputHelper _out;

    public DefaultsRowsKeptTests(ITestOutputHelper output) => _out = output;

    public void Dispose() => _db.Dispose();

    private sealed class Dialog : IDialogService
    {
        public void ShowMessage(string message, string title = "AL") { }
        public void ShowError(string message, string title = "Ошибка") { }
        public bool Confirm(string message, string title = "Подтверждение") => true;
        public string? Prompt(string message, string title = "AL", string initial = "") => null;
    }

    private static void TableMode(DefaultsViewModel vm)
        => typeof(DefaultsViewModel).GetField("_isFormMode", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!
            .SetValue(vm, false);

    [Fact]
    public void а_Строки_заменяются_только_при_изменении()
    {
        var vm = new DefaultsViewModel(_db.Repo, new Dialog());
        Assert.True(vm.Load());
        var first = vm.UserRows[0];
        var service = vm.ServiceRows[0];

        Assert.True(vm.Load());
        Assert.Same(first, vm.UserRows[0]);       // ничего не изменилось – те же строки
        Assert.Same(service, vm.ServiceRows[0]);

        // Несохранённая правка – при перечитывании отбрасывается (как прежде).
        vm.UserRows[0].Value = "правка";
        Assert.True(vm.Load());
        Assert.NotSame(first, vm.UserRows[0]);
        Assert.NotEqual("правка", vm.UserRows[0].Value);

        // Сохранённое умолчание изменилось – строки перечитаны с новым значением.
        var key = vm.UserRows[1].Key;
        var was = UserSettings.HasDefault(key) ? UserSettings.GetDefault(key) : null;
        try
        {
            UserSettings.SetDefault(key, "Новое умолчание");
            var before = vm.UserRows[1];
            Assert.True(vm.Load());
            Assert.NotSame(before, vm.UserRows[1]);
            Assert.Equal("Новое умолчание", vm.UserRows[1].Value);
        }
        finally
        {
            if (was is null)
            {
                UserSettings.ClearDefault(key);
            }
            else
            {
                UserSettings.SetDefault(key, was);
            }
        }
    }

    [Fact]
    public void б_Строки_таблицы_строятся_заранее_и_не_перестраиваются()
    {
        MainHost.SeedObject(_db);
        using var host = new MainHost(_db);
        UiThread.Run(() =>
        {
            var main = host.Main;
            var settings = (SettingsViewModel)main.Nodes[2];
            var defaults = settings.Defaults;
            TableMode(defaults);
            main.Navigate(settings.Children.OfType<SystemParametersViewModel>().Single());

            var pane = new PageCache { DataContext = main };
            pane.SetBinding(PageCache.PageProperty, new System.Windows.Data.Binding(nameof(MainViewModel.SelectedContent)));
            var window = new Window { Content = pane, Width = 1400, Height = 800, ShowActivated = false,
                WindowStartupLocation = WindowStartupLocation.Manual, Left = -10000, Top = -10000 };
            window.Show();
            UiThread.DoEvents();
            try
            {
                var sw = Stopwatch.StartNew();
                pane.Prebuild(new NavItemViewModel[] { defaults }, TimeSpan.FromMilliseconds(1));
                for (var i = 0; i < 200 && !pane.PrebuildDone; i++)
                {
                    System.Threading.Thread.Sleep(5);
                    System.Windows.Threading.Dispatcher.CurrentDispatcher.Invoke(System.Windows.Threading.DispatcherPriority.SystemIdle, new Action(() => { }));
                }

                UiThread.DoEvents();
                _out.WriteLine($"построение заранее: {sw.ElapsedMilliseconds} мс");
                Assert.True(pane.PrebuildDone);
                Assert.NotEmpty(defaults.UserRows);

                var kept = (System.Collections.IDictionary)typeof(PageCache).GetField("_kept",
                    System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.GetValue(pane)!;
                var view = (DefaultsView)System.Windows.Media.VisualTreeHelper.GetChild((ContentPresenter)kept[defaults]!, 0);
                var grid = (DataGrid)view.FindName("UserGrid");
                var rows = UiThread.Find<DataGridRow>(grid).ToList();
                Assert.NotEmpty(rows);   // строки построены заранее

                sw.Restart();
                main.Navigate(defaults);
                UiThread.DoEvents();
                _out.WriteLine($"первый заход: {sw.ElapsedMilliseconds} мс");
                Assert.Same(view, UiThread.Find<DefaultsView>(pane).Single());
                Assert.Same(rows[0], UiThread.Find<DataGridRow>(grid).First());   // те же строки – не перестраивались

                main.Navigate(settings.Children.OfType<SystemParametersViewModel>().Single());
                UiThread.DoEvents();
                // Окно остаётся на экране спрятанным (StaysAttached): не снято – возврат без подключения и раскладки заново.
                var presenter = (ContentPresenter)kept[defaults]!;
                Assert.Equal(Visibility.Collapsed, presenter.Visibility);
                Assert.True(view.IsLoaded);
                sw.Restart();
                main.Navigate(defaults);
                UiThread.DoEvents();
                _out.WriteLine($"повторный заход: {sw.ElapsedMilliseconds} мс");
                Assert.Same(rows[0], UiThread.Find<DataGridRow>(grid).First());
            }
            finally
            {
                window.Close();
            }
        });
    }
}
