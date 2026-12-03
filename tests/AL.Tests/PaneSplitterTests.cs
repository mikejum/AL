using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using AL.Services;
using AL.ViewModels;
using AL.Views;
using Xunit;

namespace AL.Tests;

[Collection("Настройки программы")]
public sealed class PaneSplitterTests
{
    [Fact]
    public void Меню_не_выталкивает_рабочее_поле_при_перетаскивании_и_уменьшении_окна()
        => UiThread.Run(() =>
        {
            using var db = new TestBase();
            using var host = new MainHost(db);
            var settings = UserSettings.Current;
            var saved = (settings.MenuWidth, settings.WindowWidth, settings.WindowHeight,
                settings.WindowLeft, settings.WindowTop, settings.WindowMaximized, settings.Menu);
            settings.MenuWidth = 5000; // Повреждённая/сохранённая на большом экране ширина.
            var gate = MainWindow.StartupGate;
            MainWindow.StartupGate = () => false;
            var window = new MainWindow(host.Main) { WindowState = WindowState.Normal,
                Width = 1000, Height = 700, Left = -10000, Top = -10000,
                ShowActivated = false, ShowInTaskbar = false };
            try
            {
                window.Show(); Pump(window);
                var grid = (Grid)window.FindName("ShellLayout");
                var splitter = (GridSplitter)window.FindName("MenuSplitter");
                Check();
                Drag(splitter, -10000); Pump(window);
                Assert.InRange(grid.ColumnDefinitions[0].ActualWidth, 169, 171);
                Drag(splitter, 10000); Pump(window); Check();
                Assert.InRange(grid.ColumnDefinitions[2].ActualWidth, 319, 321);
                window.Width = 640; Pump(window); Check();
                window.Width = 1200; Pump(window);
                Drag(splitter, 10000); Pump(window); Check();
                window.Width = 700; Pump(window); Check();

                void Check()
                {
                    var right = (FrameworkElement)window.FindName("RightPane");
                    Assert.True(right.ActualWidth >= 319, $"Рабочее поле: {right.ActualWidth}");
                    var edge = right.TranslatePoint(new Point(right.ActualWidth, 0), window).X;
                    Assert.True(edge <= window.ActualWidth + 1, $"Правая граница {edge}, окно {window.ActualWidth}");
                }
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

    [Theory]
    [InlineData(false, 700)]
    [InlineData(false, 800)]
    [InlineData(false, 1000)]
    [InlineData(true, 700)]
    [InlineData(true, 800)]
    [InlineData(true, 1000)]
    public void Ручка_деревьев_доступна_снизу_меняет_ширины_и_сохраняет_их(bool trace, int height)
        => UiThread.Run(() =>
        {
            using var db = new TestBase();
            using var host = new MainHost(db);
            var settings = UserSettings.Current;
            var widths = settings.ColumnWidthsByReport.ToDictionary(p => p.Key, p => new Dictionary<string, double>(p.Value));
            var state = new MainHost.StateStub { CurrentSubjectId = db.Me };
            object vm = trace
                ? new TraceSetupViewModel(db.Repo, state, host.Dialog, host.Shell, 0, string.Empty) { Page = TraceSetupViewModel.FindPage }
                : new BalanceReportSetupViewModel(db.Repo, state, host.Dialog, host.Shell) { Page = 2 };
            UserControl CreateView()
            {
                if (vm is BalanceReportSetupViewModel balance) balance.KeepPageOnOpen = true;
                return trace ? new TraceSetupView { DataContext = vm } : new BalanceReportSetupView { DataContext = vm };
            }
            var window = new Window { Content = CreateView(), Width = 1100, Height = height,
                Left = -10000, Top = -10000, ShowActivated = false, ShowInTaskbar = false };
            try
            {
                window.Show(); Pump(window);
                var view = (UserControl)window.Content;
                var splitter = (GridSplitter)view.FindName("TreePanelSplitter");
                var grid = (Grid)splitter.Parent;
                Assert.True(splitter.IsVisible);
                var grip = Assert.Single(UiThread.Find<System.Windows.Shapes.Rectangle>(splitter));
                Assert.Equal(3, grip.ActualWidth);
                Assert.Equal(60, grip.ActualHeight);
                CheckHit(grip, new Point(1.5, 30));
                // Широкая прозрачная полоса работает и вдали от видимой чёрточки.
                Assert.True(splitter.ActualWidth > 30);
                CheckHit(splitter, new Point(2, 10));
                CheckHit(splitter, new Point(splitter.ActualWidth - 2, splitter.ActualHeight - 30));
                if (!trace)
                {
                    var buttons = (StackPanel)view.FindName("TreePanelButtons");
                    var gripTop = grip.TranslatePoint(new Point(), grid).Y;
                    foreach (var button in buttons.Children.OfType<Button>())
                    {
                        var bottom = button.TranslatePoint(new Point(0, button.ActualHeight), grid).Y;
                        Assert.True(bottom + 4 <= gripTop, $"Кнопка {bottom} пересекает ручку {gripTop}");
                        if (button.IsEnabled)
                        {
                            var hit = window.InputHitTest(button.TranslatePoint(new Point(button.ActualWidth / 2, button.ActualHeight / 2), window)) as DependencyObject;
                            while (hit is not null && hit != button) hit = VisualTreeHelper.GetParent(hit);
                            Assert.Same(button, hit);
                        }
                    }
                }
                var panelHeight = grid.RowDefinitions.Count > 0 ? grid.RowDefinitions[0].ActualHeight : grid.ActualHeight;
                Assert.InRange(splitter.TranslatePoint(new Point(0, splitter.ActualHeight), grid).Y, panelHeight - 1, panelHeight + 1);
                var left = grid.ColumnDefinitions[0];
                var right = grid.ColumnDefinitions[2];
                var before = left.ActualWidth;
                Drag(splitter, 60); Pump(window);
                Assert.True(left.ActualWidth > before + 40);
                Drag(splitter, -30); Pump(window);
                Assert.True(left.ActualWidth < before + 40);
                var ratio = left.ActualWidth / right.ActualWidth;
                window.Content = null;
                view.DataContext = null;
                Pump(window);
                window.Content = CreateView(); Pump(window);
                var reopened = (Grid)((GridSplitter)((UserControl)window.Content).FindName("TreePanelSplitter")).Parent;
                Assert.InRange(reopened.ColumnDefinitions[0].ActualWidth / reopened.ColumnDefinitions[2].ActualWidth, ratio - 0.01, ratio + 0.01);

                void CheckHit(FrameworkElement target, Point point)
                {
                    var hit = window.InputHitTest(target.TranslatePoint(point, window)) as DependencyObject;
                    while (hit is not null && hit != splitter) hit = VisualTreeHelper.GetParent(hit);
                    Assert.Same(splitter, hit);
                }
            }
            finally
            {
                window.Close();
                settings.ColumnWidthsByReport = widths;
                settings.Save();
            }
        });

    private static void Pump(Window window) { UiThread.DoEvents(); window.UpdateLayout(); UiThread.DoEvents(); }

    private static void Drag(GridSplitter splitter, double dx)
    {
        splitter.RaiseEvent(new DragStartedEventArgs(0, 0) { RoutedEvent = Thumb.DragStartedEvent });
        splitter.RaiseEvent(new DragDeltaEventArgs(dx, 0) { RoutedEvent = Thumb.DragDeltaEvent });
        splitter.UpdateLayout();
        splitter.RaiseEvent(new DragCompletedEventArgs(dx, 0, false) { RoutedEvent = Thumb.DragCompletedEvent });
    }
}
