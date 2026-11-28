using System.Windows;
using System.Windows.Controls;
using AL.ViewModels;
using AL.Views;
using Xunit;

namespace AL.Tests;

/// <summary>
/// ТЕСТ 205 (в ветке – 197; просьба пользователя, 09.10.2026): «1. Выбрать объект» при уходе прячется, а не снимается с экрана.
/// а) заход с теми же строками строки таблицы не строит (не перезаполняет таблицу, не применяет отбор заново, не сбрасывает
/// выделение); б) в режиме «Иконки» спрятанное окно привязку плитки не снимает – прежде снятая и поставленная заново, она
/// строила плитку при каждом заходе (~200–250 мс).
/// </summary>
[Collection("Настройки программы")]
public sealed class ObjectChooserHiddenTests : IDisposable
{
    private readonly TestBase _db = new();

    public void Dispose() => _db.Dispose();

    [Fact]
    public void Выбрать_объект_прячется_и_не_перестраивается()
    {
        MainHost.SeedObject(_db);
        using var host = new MainHost(_db);
        UiThread.Run(() =>
        {
            var main = host.Main;
            var ops = (OperationsViewModel)main.Nodes[0];
            var chooser = ops.Objects;
            Assert.True(chooser.KeepsView && chooser.StaysAttached);
            var settings = (SettingsViewModel)main.Nodes[2];
            var other = settings.Children.OfType<SystemParametersViewModel>().Single();

            main.Navigate(other);
            var pane = new PageCache { DataContext = main };
            pane.SetBinding(PageCache.PageProperty, new System.Windows.Data.Binding(nameof(MainViewModel.SelectedContent)));
            var window = new Window { Content = pane, Width = 1400, Height = 800, ShowActivated = false,
                WindowStartupLocation = WindowStartupLocation.Manual, Left = -10000, Top = -10000 };
            window.Show();
            UiThread.DoEvents();
            CurrentObjectsViewModel? vm = null;
            try
            {
                main.Navigate(chooser);
                UiThread.DoEvents();
                vm = (CurrentObjectsViewModel)main.SelectedContent!;
                vm.ViewModeCode = 0;
                UiThread.DoEvents();
                var view = UiThread.Find<CurrentObjectsView>(pane).Single(v => v.IsVisible);
                var grid = (DataGrid)view.FindName("Grid");
                Assert.True(grid.Items.Count > 0);
                var rows = 0;
                grid.LoadingRow += (_, _) => rows++;

                // а) таблица
                main.Navigate(other);
                UiThread.DoEvents();
                Assert.False(view.IsVisible);
                main.Navigate(chooser);
                UiThread.DoEvents();
                Assert.Same(view, UiThread.Find<CurrentObjectsView>(pane).Single(v => v.IsVisible));
                Assert.Equal(0, rows);

                // б) иконки
                vm.ViewModeCode = 4;
                UiThread.DoEvents();
                var icons = (ListBox)view.FindName("IconList");
                Assert.True(icons.IsVisible);
                Assert.NotNull(icons.ItemsSource);
                main.Navigate(other);
                UiThread.DoEvents();
                Assert.False(icons.IsVisible);
                Assert.NotNull(icons.ItemsSource);   // спрятано окно – привязка плитки остаётся
                main.Navigate(chooser);
                UiThread.DoEvents();
                Assert.True(icons.IsVisible);
                Assert.NotNull(icons.ItemsSource);

                // Иконки сняты переключением режима – привязка снимается, как прежде.
                vm.ViewModeCode = 0;
                UiThread.DoEvents();
                Assert.Null(icons.ItemsSource);
            }
            finally
            {
                if (vm is not null)
                {
                    vm.ViewModeCode = 0;
                }

                window.Close();
            }
        });
    }
}
