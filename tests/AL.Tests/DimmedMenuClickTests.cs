using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using AL.Services;
using AL.ViewModels;
using AL.Views;
using Xunit;

namespace AL.Tests;

[Collection("Настройки программы")]
public sealed class DimmedMenuClickTests
{
    [Fact]
    public void Притушенная_строка_распознаётся_по_всей_ширине_вместо_родителя()
        => UiThread.Run(() =>
        {
            using var db = new TestBase();
            using var host = new MainHost(db);
            var main = host.Main;
            main.AppState.SyncWithCounterparties = false;
            main.RefreshAvailability();
            var actions = main.Nodes[0];
            actions.IsExpanded = true;
            var deals = actions.Children.OfType<DealListViewModel>().Single();
            var settings = UserSettings.Current;
            var saved = (settings.MenuWidth, settings.WindowWidth, settings.WindowHeight,
                settings.WindowLeft, settings.WindowTop, settings.WindowMaximized, settings.Menu);
            var gate = MainWindow.StartupGate;
            MainWindow.StartupGate = () => false;
            var window = new MainWindow(main) { Width = 1000, Height = 750,
                Left = -10000, Top = -10000, ShowActivated = false, ShowInTaskbar = false };
            try
            {
                window.Show();
                UiThread.DoEvents();
                window.UpdateLayout();
                var menu = (TreeView)window.FindName("Menu");
                var parent = (TreeViewItem)menu.ItemContainerGenerator.ContainerFromItem(actions);
                var item = (TreeViewItem)parent.ItemContainerGenerator.ContainerFromItem(deals);
                Assert.False(item.IsEnabled);
                var border = (Border)item.Template.FindName("Bd", item);
                var test = typeof(MainWindow).GetMethod("IsDimmedMenuHit", BindingFlags.NonPublic | BindingFlags.Instance)!;
                foreach (var x in new[] { 4.0, border.ActualWidth / 2, border.ActualWidth - 4 })
                {
                    var point = border.TranslatePoint(new Point(x, border.ActualHeight / 2), menu);
                    // Обычная проверка WPF пропускает отключённую строку — источник ошибки.
                    var input = menu.InputHitTest(point) as DependencyObject;
                    while (input is not null && input is not TreeViewItem) input = VisualTreeHelper.GetParent(input);
                    Assert.Same(parent, input);
                    Assert.True((bool)test.Invoke(window, new object[] { point })!);
                }
                var parentBorder = (Border)parent.Template.FindName("Bd", parent);
                var parentPoint = parentBorder.TranslatePoint(new Point(30, parentBorder.ActualHeight / 2), menu);
                Assert.False((bool)test.Invoke(window, new object[] { parentPoint })!);
                main.AppState.SyncWithCounterparties = true;
                main.RefreshAvailability();
                UiThread.DoEvents();
                Assert.True(item.IsEnabled);
                var enabledPoint = border.TranslatePoint(new Point(30, border.ActualHeight / 2), menu);
                Assert.False((bool)test.Invoke(window, new object[] { enabledPoint })!);
            }
            finally
            {
                window.Close();
                MainWindow.StartupGate = gate;
                (settings.MenuWidth, settings.WindowWidth, settings.WindowHeight,
                    settings.WindowLeft, settings.WindowTop, settings.WindowMaximized, settings.Menu) = saved;
                settings.Save();
            }
        });
}
