using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using AL.Views;
using AL.Services;
using Xunit;

namespace AL.Tests;

[Collection("Настройки программы")]
public sealed class OperationColumnWidthsTests : IDisposable
{
    private readonly Dictionary<string, Dictionary<string, double>> _saved =
        UserSettings.Current.ColumnWidthsByReport;

    public OperationColumnWidthsTests() => UserSettings.Current.ColumnWidthsByReport = new();
    public void Dispose()
    {
        UserSettings.Current.ColumnWidthsByReport = _saved;
        UserSettings.Current.Save();
    }

    [Fact]
    public void Изменить_передаёт_ширины_таблиц_форм_и_низа_другому_окну()
    {
        UiThread.Run(() =>
        {
            for (var attempt = 0; attempt < 2; attempt++)
            {
                UserControl view = attempt == 0 ? new ModifyOperationView() : new DoWorkOperationView();
                var window = new Window { Content = view, Width = 1100, Height = 800,
                    ShowActivated = false, ShowInTaskbar = false, Left = -10000 };
                try
                {
                    window.Show(); UiThread.DoEvents();
                    var tabs = UiThread.Find<TabControl>(view).First();
                    tabs.SelectedIndex = 0; UiThread.DoEvents();
                    var before = (DataGrid)view.FindName("BeforeGrid");
                    var column = before.Columns.First(c => Equals(c.Header, "Название"));
                    if (attempt == 0) column.Width = 287;
                    else Assert.Equal(287, column.Width.Value);
                    var form = (DataGrid)view.FindName("BeforeFormGrid");
                    var bottom = (DataGrid)view.FindName("FieldsGrid");
                    if (attempt == 0)
                    {
                        form.Columns[0].Width = 235;
                        bottom.Columns[0].Width = 317;
                    }
                    else
                    {
                        Assert.Equal(235, form.Columns[0].Width.Value);
                        Assert.Equal(317, bottom.Columns[0].Width.Value);
                    }
                    tabs.SelectedIndex = 1; UiThread.DoEvents();
                    var after = (DataGrid)view.FindName("AfterGrid");
                    Assert.Equal(287, after.Columns.First(c => Equals(c.Header, "Название")).Width.Value);
                    Assert.Equal(235, ((DataGrid)view.FindName("AfterFormGrid")).Columns[0].Width.Value);
                }
                finally { window.Close(); }
            }
            Assert.Equal(287, UserSettings.Current.GetColumnWidth(
                "Окна выполнения:Objects", "Название"));
        });
    }

    private static DataGrid Table(string group, params string[] headers)
    {
        var grid = new DataGrid { AutoGenerateColumns = false, CanUserAddRows = false };
        OperationColumnWidths.SetGroup(grid, group);
        foreach (var header in headers)
            grid.Columns.Add(new DataGridTextColumn { Header = header, Width = 120 });
        return grid;
    }

    [Theory]
    [InlineData("Objects", "Название", "Свойство")]
    [InlineData("Fields", "Поле", "Значение")]
    [InlineData("Bottom", "Поле", "Значение")]
    public void Ширина_синхронна_в_обе_стороны_после_переключения_вкладок(string group, string first, string second)
    {
        UiThread.Run(() =>
        {
            var before = Table(group, first, second);
            var after = Table(group, second, first);
            var tabs = new TabControl();
            tabs.Items.Add(new TabItem { Header = "Было", Content = before });
            tabs.Items.Add(new TabItem { Header = "Станет", Content = after });
            var window = new Window { Content = new UserControl { Content = tabs },
                Width = 800, Height = 400, ShowActivated = false, ShowInTaskbar = false, Left = -10000 };
            try
            {
                window.Show();
                UiThread.DoEvents();
                before.Columns[0].Width = 245;
                tabs.SelectedIndex = 1;
                UiThread.DoEvents();
                Assert.Equal(245, after.Columns[1].Width.Value);
                after.Columns[1].Width = 310;
                tabs.SelectedIndex = 0;
                UiThread.DoEvents();
                Assert.Equal(310, before.Columns[0].Width.Value);
                // Перестроение столбцов свойств не теряет выбранную ширину.
                before.Columns.Clear();
                before.Columns.Add(new DataGridTextColumn { Header = first, Width = 80 });
                Assert.Equal(310, before.Columns[0].Width.Value);
            }
            finally { window.Close(); }
        });
    }

    [Fact]
    public void Растяжение_мышью_синхронизирует_столбец_со_звездочной_шириной()
    {
        UiThread.Run(() =>
        {
            var before = Table("Fields", "Поле", "Значение");
            var after = Table("Fields", "Поле", "Значение");
            before.Columns[0].Width = new DataGridLength(1, DataGridLengthUnitType.Star);
            before.Columns[1].Width = new DataGridLength(1, DataGridLengthUnitType.Star);
            var panel = new StackPanel(); panel.Children.Add(before); panel.Children.Add(after);
            var window = new Window { Width = 800, Height = 400,
                Content = new UserControl { Content = panel }, ShowActivated = false,
                ShowInTaskbar = false, Left = -10000 };
            try
            {
                window.Show(); UiThread.DoEvents();
                var header = UiThread.Find<DataGridColumnHeader>(before)
                    .First(h => h.Column == before.Columns[0]);
                var grip = Assert.IsType<Thumb>(header.Template.FindName("PART_RightHeaderGripper", header));
                var initial = before.Columns[0].ActualWidth;
                grip.RaiseEvent(new DragStartedEventArgs(0, 0));
                grip.RaiseEvent(new DragDeltaEventArgs(-40, 0));
                UiThread.DoEvents();
                grip.RaiseEvent(new DragCompletedEventArgs(-40, 0, false));
                UiThread.DoEvents();
                Assert.True(before.Columns[0].ActualWidth < initial);
                Assert.Equal(before.Columns[0].ActualWidth, after.Columns[0].ActualWidth, 2);
            }
            finally { window.Close(); }
        });
    }

    [Fact]
    public void Одновременные_окна_синхронны_но_группы_независимы()
    {
        UiThread.Run(() =>
        {
            var before = Table("Objects", "Название");
            var after = Table("Objects", "Название");
            var form = Table("Fields", "Название");
            var other = Table("Objects", "Название");
            var bottom = Table("Bottom", "Название");
            var bottomFields = Table("Bottom", "Поле");
            var bottomPeer = Table("Bottom", "Поле");
            var panel = new StackPanel();
            panel.Children.Add(before); panel.Children.Add(after); panel.Children.Add(form);
            panel.Children.Add(new UserControl { Content = other });
            panel.Children.Add(bottom);
            panel.Children.Add(bottomFields);
            panel.Children.Add(bottomPeer);
            var window = new Window { Content = new UserControl { Content = panel },
                ShowActivated = false, ShowInTaskbar = false, Left = -10000 };
            try
            {
                window.Show(); UiThread.DoEvents();
                before.Columns[0].Width = 260;
                Assert.Equal(260, after.Columns[0].Width.Value);
                after.Columns[0].Width = 280;
                Assert.Equal(280, before.Columns[0].Width.Value);
                Assert.Equal(120, form.Columns[0].Width.Value);
                Assert.Equal(280, other.Columns[0].Width.Value);
                other.Columns[0].Width = 295;
                Assert.Equal(295, before.Columns[0].Width.Value);
                Assert.Equal(295, after.Columns[0].Width.Value);
                Assert.Equal(120, bottom.Columns[0].Width.Value);
                bottomFields.Columns[0].Width = 251;
                Assert.Equal(251, bottomPeer.Columns[0].Width.Value);
                bottomPeer.Columns[0].Width = 271;
                Assert.Equal(271, bottomFields.Columns[0].Width.Value);
            }
            finally { window.Close(); }
        });
    }
}
