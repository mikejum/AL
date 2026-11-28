using System.Data;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;
using AL.Data;
using AL.Services;
using AL.ViewModels;
using AL.Views;
using Xunit;

namespace AL.Tests;

[Collection("Настройки программы")]
public sealed class OperationBlockHighlightTests : IDisposable
{
    private readonly TestBase _db = new();
    public void Dispose() => _db.Dispose();

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Ctrl_стрелки_сохраняют_жёлтую_подсветку_блока_при_каждой_смене_действия(bool cached)
        => UiThread.Run(() =>
        {
            var name = _db.Repo.InsertReturningId("Справочник объектов",
                new Dictionary<string, object?> { ["Название"] = "Подсветка блока" });
            var now = DateTime.Now.AddMinutes(-10);
            var time = new DateTime(now.Year, now.Month, now.Day, now.Hour, now.Minute, 0);
            for (var i = 0; i < 2; i++)
                _db.Repo.AddObjectsWithMerge(_db.Me, null, time.AddMinutes(i),
                    new[] { new ObjectAddData(name, time.AddMinutes(i), 1, null, null) },
                    Array.Empty<PhaseValueData>(), Array.Empty<PhaseValueData>());
            var block = _db.Repo.LastBlockId();
            using var host = new MainHost(_db);
            var state = (IAppState)host.Services.GetService(typeof(IAppState))!;
            state.ShowServiceRecords = true;
            var chooser = ((OperationsViewModel)host.Main.Nodes[0]).OperationsHost;
            host.Main.Navigate(chooser);
            FrameworkElement pane;
            if (cached)
            {
                var cache = new PageCache { DataContext = host.Main };
                cache.SetBinding(PageCache.PageProperty, new Binding(nameof(MainViewModel.SelectedContent)));
                pane = cache;
            }
            else
            {
                var content = new ContentControl { DataContext = host.Main };
                content.SetBinding(ContentControl.ContentProperty, new Binding(nameof(MainViewModel.SelectedContent))
                    { Converter = PageContentConverter.Instance });
                pane = content;
            }
            var window = new Window { Content = pane, Width = 1400, Height = 800,
                Left = -20000, Top = -20000, ShowInTaskbar = false,
                WindowStartupLocation = WindowStartupLocation.Manual };
            window.Show();
            UiThread.DoEvents();
            try
            {
                var grid = Grid(pane);
                var row = grid.Items.OfType<DataRowView>().First(r => Convert.ToInt32(r["Блок"]) == block);
                var id = Convert.ToInt32(row["ID"]);
                grid.SelectedItem = row;
                UiThread.DoEvents();
                Check();
                foreach (var direction in new[] { 1, 1, 1, 1, -1, -1, -1, -1 })
                {
                    Assert.True(chooser.SelectStep(direction));
                    UiThread.DoEvents();
                    Check();
                }

                void Check()
                {
                    var current = Assert.IsAssignableFrom<CurrentOperationsViewModel>(host.Main.SelectedContent);
                    Assert.Equal(id, Convert.ToInt32(current.SelectedRow!["ID"]));
                    Assert.Equal(block, current.SelectedBlock);
                    var table = Grid(pane);
                    Assert.Equal(id, Convert.ToInt32(((DataRowView)table.SelectedItem)["ID"]));
                    var sibling = table.Items.OfType<DataRowView>().First(r => Convert.ToInt32(r["Блок"]) == block
                        && Convert.ToInt32(r["ID"]) != id);
                    table.ScrollIntoView(sibling);
                    table.UpdateLayout();
                    var container = Assert.IsType<DataGridRow>(table.ItemContainerGenerator.ContainerFromItem(sibling));
                    Assert.Contains(UiThread.Find<TextBlock>(container), text => text.Background is SolidColorBrush brush
                        && brush.Color == Color.FromArgb(0x77, 0xFF, 0xF1, 0x76));
                }
            }
            finally { window.Close(); }
        });

    private static DataGrid Grid(DependencyObject pane)
        => (DataGrid)UiThread.Find<CurrentOperationsView>(pane).Single(v => v.IsVisible).FindName("Grid");
}
