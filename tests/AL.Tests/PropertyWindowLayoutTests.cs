using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using AL.ViewModels;
using AL.Views;
using Xunit;

namespace AL.Tests;

[Collection("Настройки программы")]
public sealed class PropertyWindowLayoutTests : IDisposable
{
    private readonly TestBase _db = new();
    public void Dispose() => _db.Dispose();

    private static Window Show(FrameworkElement view)
    {
        var window = new Window { Content = view, Width = 1200, Height = 800,
            WindowStartupLocation = WindowStartupLocation.Manual, Left = -10000, Top = -10000 };
        window.Show();
        UiThread.DoEvents();
        return window;
    }

    [Fact]
    public void Корреспонденция_кнопка_загрузки_остаётся_справа_при_сужении()
        => UiThread.Run(() =>
        {
            var view = new CorrespondenceView();
            var window = Show(view);
            try
            {
                var button = UiThread.Find<Button>(view).Single(b => b.Content?.ToString() == "Загрузить в Систему");
                var panel = Assert.IsType<DockPanel>(VisualTreeHelper.GetParent(button));
                var width = button.ActualWidth;
                foreach (var size in new[] { 1200d, 650d, 420d })
                {
                    window.Width = size;
                    UiThread.DoEvents();
                    window.UpdateLayout();
                    var left = button.TransformToAncestor(panel).Transform(new Point()).X;
                    Assert.InRange(Math.Abs(left + button.ActualWidth - panel.ActualWidth), 0, 1);
                    Assert.InRange(Math.Abs(button.ActualWidth - width), 0, 1);
                    Assert.True(left >= 0);
                    Assert.True(button.IsVisible);
                    Assert.True(Panel.GetZIndex(button) > Panel.GetZIndex(panel.Children.OfType<StackPanel>().First()));
                }
            }
            finally { window.Close(); }
        });

    [Fact]
    public void Цены_и_коэффициенты_смена_режима_сохраняет_синее_выделение()
        => UiThread.Run(() =>
        {
            foreach (var name in new[] { "Первый", "Второй", "Третий" })
                _db.Repo.InsertReturningId("Справочник объектов", new Dictionary<string, object?> { ["Название"] = name });
            var dialog = new MainHost.DialogStub();
            var shell = new MainHost.ShellStub();
            var vm = new ObjectsRefViewModel(Microsoft.Extensions.Options.Options.Create(_db.DbOptions), _db.Repo, dialog, shell).CreatePriceView();
            vm.Load();
            var view = new ReferenceTableView { DataContext = vm };
            var window = Show(view);
            try
            {
                vm.IsFormMode = false;
                UiThread.DoEvents();
                var grid = (DataGrid)view.FindName("Grid");
                Assert.True(grid.Items.Count >= 3);
                grid.SelectedIndex = 1;
                var id = vm.SelectedRow!["ID"];
                vm.IsFormMode = true;
                UiThread.DoEvents();
                var form = (DataGrid)view.FindName("FormGrid");
                Assert.True(form.IsKeyboardFocusWithin);
                AssertBlue(form);
                Assert.Equal(id, vm.SelectedRow!["ID"]);
                vm.IsFormMode = false;
                UiThread.DoEvents();
                Assert.Equal(id, vm.SelectedRow!["ID"]);
                Assert.True(grid.IsKeyboardFocusWithin);
                AssertBlue(grid);
            }
            finally { window.Close(); }
        });

    [Fact]
    public void Умолчания_форма_показывает_белый_текст_на_синем()
        => UiThread.Run(() =>
        {
            var vm = new DefaultsViewModel(_db.Repo, new MainHost.DialogStub());
            Assert.True(vm.Load());
            var view = new DefaultsView { DataContext = vm };
            var window = Show(view);
            try
            {
                vm.ActiveTab = 0;
                vm.IsFormMode = true;
                UiThread.DoEvents();
                var grid = UiThread.Find<DataGrid>(view).Single(g => g.IsVisible && g.Items.OfType<FieldEntry>().Any());
                var index = grid.Items.Cast<FieldEntry>().ToList().FindIndex(f => f.Name == "Операция");
                Assert.True(index >= 0);
                grid.SelectedIndex = index;
                PickerNavigation.FocusCell(grid, index, 1);
                UiThread.DoEvents();
                AssertBlue(grid);
                var row = (DataGridRow)grid.ItemContainerGenerator.ContainerFromIndex(index);
                var cell = UiThread.Find<DataGridCell>(row).Single(c => c.Column.DisplayIndex == 1);
                var text = UiThread.Find<TextBlock>(cell).Single(t => !string.IsNullOrEmpty(t.Text));
                Assert.Equal(Colors.White, Assert.IsType<SolidColorBrush>(text.Foreground).Color);
            }
            finally { window.Close(); }
        });

    private static void AssertBlue(DataGrid grid)
    {
        grid.UpdateLayout();
        var row = Assert.IsType<DataGridRow>(grid.ItemContainerGenerator.ContainerFromItem(grid.SelectedItem));
        var cell = UiThread.Find<DataGridCell>(row).First(c => c.IsSelected && c.IsVisible);
        Assert.Equal(SystemColors.HighlightColor, Assert.IsType<SolidColorBrush>(cell.Background).Color);
    }
}
