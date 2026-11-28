using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using AL.Views;
using Xunit;

namespace AL.Tests;

[Collection("Настройки программы")]
public sealed class ExecutionTabConnectionTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Таблица_красит_только_заголовки_включая_пустую_и_возврат_из_формы(bool rows)
        => UiThread.Run(() =>
        {
            var grid = new DataGrid { AutoGenerateColumns = false, CanUserAddRows = false };
            grid.Columns.Add(new DataGridTextColumn { Header = "Первый", Width = 140 });
            grid.Columns.Add(new DataGridTextColumn { Header = "Второй", Width = 140 });
            if (rows) grid.ItemsSource = new[] { new object() };
            ExecutionPalette.SetSide(grid, ExecutionSide.Before);
            ExecutionPalette.SetGrid(grid, ExecutionGrid.Table);
            var window = new Window { Content = grid, Width = 500, Height = 300,
                ShowActivated = false, ShowInTaskbar = false, Left = -10000 };
            window.Show();
            try
            {
                Check();
                ExecutionPalette.SetGrid(grid, ExecutionGrid.Form);
                UiThread.DoEvents();
                Assert.NotNull(grid.Columns[0].CellStyle);
                ExecutionPalette.SetGrid(grid, ExecutionGrid.Table);
                Check();
            }
            finally { window.Close(); }
            void Check()
            {
                UiThread.DoEvents();
                window.UpdateLayout();
                var headers = UiThread.Find<DataGridColumnHeader>(grid).Where(h => h.Column is not null).ToList();
                Assert.Equal(2, headers.Count);
                Assert.All(headers, h => Assert.Equal(ExecutionPalette.BeforeBrush.ToString(), h.Background.ToString()));
                Assert.Null(grid.Columns[0].CellStyle);
                Assert.IsNotType<DrawingBrush>(grid.Background);
            }
        });
    [Fact]
    public void Обычные_вкладки_не_теряют_свои_отступы()
        => UiThread.Run(() =>
        {
            var body = new Grid { Margin = new Thickness(0, 8, 0, 0) };
            var tabs = new TabControl { Padding = new Thickness(4) };
            tabs.Items.Add(new TabItem { Header = "Обычная вкладка", Content = body });
            var window = new Window { Content = tabs, Width = 600, Height = 400,
                ShowActivated = false, ShowInTaskbar = false, Left = -10000 };
            window.Show();
            try
            {
                UiThread.DoEvents();
                Assert.Equal(new Thickness(4), tabs.Padding);
                Assert.Equal(8, body.Margin.Top);
            }
            finally { window.Close(); }
        });
    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void Ручные_добавление_и_удаление_не_имеют_зазора_внутри_рамки(bool add, bool table)
        => UiThread.Run(() =>
        {
            UserControl view = add
                ? new TabbedAddPanel(new MainHost.ShellStub(), new MainHost.DialogStub(), "Добавить",
                    new List<ObjectTab> { new(new() { new() { Name = "Название", Value = "Проверка" } }, null, "Объект", isAdd: true) },
                    () => new(), "Название", null, (_, _) => true, tableView: table)
                : new ManualDepartureView();
            var tabs = (TabControl)view.FindName("Tabs");
            var window = new Window { Content = view, Width = 1100, Height = 800,
                ShowActivated = false, ShowInTaskbar = false, Left = -10000 };
            window.Show();
            try
            {
                foreach (TabItem tab in tabs.Items)
                {
                    tabs.SelectedItem = tab;
                    UiThread.DoEvents();
                    window.UpdateLayout();
                    var grid = UiThread.Find<DataGrid>(tabs).First(g => g.IsVisible && ExecutionPalette.GetGrid(g) != ExecutionGrid.None);
                    Assert.Equal(0, grid.Margin.Top);
                    var bottom = tab.TranslatePoint(new Point(0, tab.ActualHeight), tabs).Y;
                    var top = grid.TranslatePoint(new Point(0, 0), tabs).Y;
                    Assert.InRange(top - bottom, 0, 1);
                }
            }
            finally { window.Close(); }
        });
    [Theory]
    [InlineData(ExecutionGrid.Table)]
    [InlineData(ExecutionGrid.Form)]
    public void Стороны_примыкают_к_содержимому_при_переключении(ExecutionGrid mode)
        => UiThread.Run(() =>
        {
            var tabs = new TabControl { Padding = new Thickness(4), BorderThickness = new Thickness(0) };
            foreach (var side in new[] { ExecutionSide.Before, ExecutionSide.After })
            {
                var grid = new DataGrid { AutoGenerateColumns = false };
                grid.Columns.Add(new DataGridTextColumn { Header = mode == ExecutionGrid.Form ? "Поле" : "Название" });
                var body = new Grid { Margin = new Thickness(0, 8, 0, 0) };
                var frame = new Border { Style = (Style)Application.Current.FindResource("ExecutionTableFrame"), Child = grid };
                body.Children.Add(frame);
                var tab = new TabItem { Header = side.ToString(), Content = body };
                ExecutionPalette.SetSide(tab, side);
                ExecutionPalette.SetGrid(grid, mode);
                tabs.Items.Add(tab);
            }
            var window = new Window { Content = tabs, Width = 600, Height = 400,
                ShowActivated = false, ShowInTaskbar = false, Left = -10000 };
            window.Show();
            try
            {
                foreach (TabItem tab in tabs.Items)
                {
                    tabs.SelectedItem = tab;
                    tabs.UpdateLayout();
                    window.Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
                    var body = (Grid)tab.Content;
                    Assert.Equal(0, body.Margin.Top);
                    Assert.Equal(new Thickness(0), tabs.Padding);
                    var headerBottom = tab.TranslatePoint(new Point(0, tab.ActualHeight), tabs).Y;
                    var frame = (Border)body.Children[0];
                    Assert.Equal(new Thickness(0), frame.Padding);
                    var grid = (DataGrid)frame.Child;
                    var contentTop = grid.TranslatePoint(new Point(0, 0), tabs).Y;
                    Assert.InRange(contentTop - headerBottom, 0, frame.BorderThickness.Top);
                    var header = (Border)tab.Template.FindName("HeaderBorder", tab);
                    Assert.Equal(new Thickness(1), header.BorderThickness);
                    Assert.Null(tab.Template.FindName("Join", tab));
                    Assert.Equal(new Thickness(1), frame.BorderThickness);
                }
            }
            finally { window.Close(); }
        });
}
