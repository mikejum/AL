using AL.Data;
using AL.Services;
using AL.Services.Exchange;
using AL.ViewModels;
using AL.Views;
using System.Data;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using Xunit;

namespace AL.Tests;

[Collection("Настройки программы")]
public sealed class November28RequestsTests : IDisposable
{
    private readonly Dictionary<string, Dictionary<string, double>> _widths = UserSettings.Current.ColumnWidthsByReport
        .ToDictionary(p => p.Key, p => new Dictionary<string, double>(p.Value));
    private readonly Dictionary<string, int> _modes = new(UserSettings.Current.ViewModeByReport);

    public void Dispose() => UiThread.Run(() =>
    {
        UserSettings.Current.ColumnWidthsByReport = _widths;
        UserSettings.Current.ViewModeByReport = _modes;
        UserSettings.Current.Save();
    });

    [Fact]
    public void Help_contains_updated_chapters()
    {
        var objects = HelpCatalog.Ru.Single(a => a.Title == "Объекты в реальности и в Системе");
        Assert.Contains(objects.Body, p => p.Contains("новый объект может сохранить или не сохранить прежнее название"));
        var operations = HelpCatalog.Ru.Single(a => a.Title == "Операции Системы");
        Assert.DoesNotContain(operations.Body, p => p.Contains("Показывать/не показывать служебные"));
        Assert.DoesNotContain(operations.Body, p => p.Contains("скрыты по умолчанию"));
    }

    [Fact]
    public void Canceling_notice_deletion_preserves_it()
    {
        using var db = new TestBase();
        var id = db.Repo.SaveDealDocument(new DealDocument { Sender = "А", Receiver = "Я сам", Created = DateTime.Now }, true);
        var dialog = new MainHost.DialogStub { Answer = false };
        var vm = new DealListViewModel(db.Repo, new MainHost.StateStub { CurrentSubjectId = db.Me }, dialog,
            new MainHost.ShellStub(), false);
        vm.Reload();
        vm.Selected = vm.Rows.Single(r => r.Id == id);
        vm.DeleteSelected();
        Assert.Single(dialog.Questions);
        Assert.NotNull(db.Repo.GetDealDocument(id));
        Assert.Contains(vm.Rows, r => r.Id == id);
    }

    [Fact]
    public void Pending_notice_can_be_deleted_but_linked_and_outgoing_are_kept()
    {
        using var db = new TestBase();
        DealDocument Document() => new() { Sender = "Отправитель", Receiver = "Я сам", Created = DateTime.Now };
        var pending = db.Repo.SaveDealDocument(Document(), true);
        var linked = db.Repo.SaveDealDocument(Document(), true, 123);
        var outgoing = db.Repo.SaveDealDocument(Document(), false);
        var vm = new DealListViewModel(db.Repo, new MainHost.StateStub { CurrentSubjectId = db.Me },
            new MainHost.DialogStub(), new MainHost.ShellStub(), false);
        vm.Reload();
        vm.Selected = vm.Rows.Single(r => r.Id == pending);
        Assert.True(vm.CanReceive);
        vm.DeleteSelected();
        Assert.Null(db.Repo.GetDealDocument(pending));
        vm.Reload();
        Assert.DoesNotContain(vm.Rows, r => r.Id == pending);
        Assert.False(db.Repo.DeletePendingDealDocument(linked));
        Assert.False(db.Repo.DeletePendingDealDocument(outgoing));
        Assert.NotNull(db.Repo.GetDealDocument(linked));
        Assert.NotNull(db.Repo.GetDealDocument(outgoing));
        Assert.False(db.Repo.DeletePendingDealDocument(pending));
    }

    [Fact]
    public void Service_operations_are_visible_even_with_old_hidden_setting()
    {
        using var db = new TestBase();
        MainHost.SeedObject(db);
        using (var conn = new System.Data.OleDb.OleDbConnection(db.ConnectionString))
        {
            conn.Open();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = "UPDATE [Операции] SET [Создание] = 1";
            cmd.ExecuteNonQuery();
        }
        var vm = new CurrentOperationsViewModel(db.Repo,
            new MainHost.StateStub { CurrentSubjectId = db.Me, ShowServiceRecords = false },
            new MainHost.DialogStub(), new MainHost.ShellStub());
        vm.DemandLoad();
        vm.Load();
        Assert.NotEmpty(vm.View!.Cast<DataRowView>());
        vm.FilterKind = 0;
        Assert.Empty(vm.View!.Cast<DataRowView>());
        vm.FilterKind = 1;
        Assert.NotEmpty(vm.View!.Cast<DataRowView>());
    }

    [Fact]
    public void Saved_transform_filters_keep_their_meaning()
    {
        var old = new List<string> { "Принять", "Разделить", "Изменить", "Соединить", "Отправить" };
        var balance = new SavedChar { FilterValues = new(old), Name = OperationTransform.Field };
        var trace = new SavedTraceCondition { Values = new(old), Field = OperationTransform.Field };
        Assert.Equal(OperationTransform.Values, balance.FilterValues);
        Assert.Equal(OperationTransform.Values, trace.Values);
        Assert.Equal(old, new SavedChar { Name = "Название", FilterValues = new(old) }.FilterValues);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Splitter_preserves_top_rows_on_drag_restore_and_resize(bool separateRow) => UiThread.Run(() =>
    {
        const string key = "Test November28 splitter";
        UserSettings.Current.SetViewMode(key, 2000);
        var grid = new Grid();
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        var title = new Border { Height = 70 };
        var top = new Border();
        var lower = new ScrollViewer { Height = 180, Content = new Border { Height = 500 } };
        var cell = new Border { Child = lower, Margin = new Thickness(0, 12, 0, 0) };
        var buttons = new Border { Height = 60 };
        Grid.SetRow(top, 1); Grid.SetRow(cell, 2); Grid.SetRow(buttons, 3);
        grid.Children.Add(title); grid.Children.Add(top); grid.Children.Add(cell); grid.Children.Add(buttons);
        if (separateRow)
        {
            grid.RowDefinitions.Insert(2, new RowDefinition { Height = GridLength.Auto });
            Grid.SetRow(cell, 3); Grid.SetRow(buttons, 4);
            var splitter = new HeightSplitter { Target = lower, MemoryKey = key };
            Grid.SetRow(splitter, 2);
            grid.Children.Add(splitter);
        }
        else HeightSplitter.SetKey(lower, key);
        var window = new Window { Content = grid, Width = 800, Height = 700, Left = -3000, ShowInTaskbar = false };
        window.Show();
        try
        {
            void Layout() { for (var i = 0; i < 4; i++) { UiThread.DoEvents(); window.UpdateLayout(); } }
            Layout();
            Assert.True(top.ActualHeight >= 119, $"Restored top: {top.ActualHeight}");
            var splitter = UiThread.Find<HeightSplitter>(window).Single();
            splitter.RaiseEvent(new DragDeltaEventArgs(0, -2000));
            Layout();
            Assert.True(top.ActualHeight >= 119, $"Dragged top: {top.ActualHeight}");
            window.Height = 480;
            Layout();
            Assert.True(top.ActualHeight >= 119, $"Resized top: {top.ActualHeight}");
        }
        finally { window.Close(); UserSettings.Current.ViewModeByReport.Remove(key); }
    });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Notice_last_column_can_grow_and_shrink(bool form) => UiThread.Run(() =>
    {
        using var db = new TestBase();
        db.Repo.SaveDealDocument(new DealDocument { Sender = "А", Receiver = "Я сам", Created = DateTime.Now }, true);
        var vm = new DealListViewModel(db.Repo, new MainHost.StateStub { CurrentSubjectId = db.Me },
            new MainHost.DialogStub(), new MainHost.ShellStub(), false) { IsFormMode = form };
        var window = new Window { Content = new DealListView { DataContext = vm }, Width = 1100, Height = 700,
            Left = -3000, ShowInTaskbar = false };
        window.Show();
        try
        {
            UiThread.DoEvents(); window.UpdateLayout();
            var refresh = UiThread.Find<Button>(window).Single(b => b.Name == "RefreshButton");
            var toolbar = Assert.IsType<StackPanel>(refresh.Parent);
            var delete = Assert.IsType<Button>(toolbar.Children[toolbar.Children.IndexOf(refresh) + 1]);
            Assert.Equal(Lang.T("Удалить"), delete.ToolTip);
            Assert.True(delete.TranslatePoint(new Point(), window).X > refresh.TranslatePoint(new Point(), window).X);
            var grid = UiThread.Find<DataGrid>(window).Single(g => g.IsVisible);
            var column = grid.Columns.Last();
            var header = UiThread.Find<DataGridColumnHeader>(grid).Single(h => h.Column == column);
            var grip = (Thumb)header.Template.FindName("PART_RightHeaderGripper", header);
            void Drag(double delta)
            {
                grip.RaiseEvent(new DragStartedEventArgs(0, 0));
                grip.RaiseEvent(new DragDeltaEventArgs(delta, 0));
                grip.RaiseEvent(new DragCompletedEventArgs(delta, 0, false));
                UiThread.DoEvents(); window.UpdateLayout();
            }
            Drag(120);
            var wide = column.ActualWidth;
            Drag(-80);
            Assert.InRange(wide - column.ActualWidth, 79, 81);
        }
        finally { window.Close(); }
    });

    [Fact]
    public void Transform_names_and_order_preserve_classification()
    {
        Assert.Equal(new[] { "Разделить нулевой", "Разделить без нулевого", "Изменить", "Соединить без нулевого", "Соединить с нулевым" }, OperationTransform.Values);
        Assert.Equal(OperationTransform.Create, OperationTransform.NameOf(0, 2, false));
        Assert.Equal(OperationTransform.Split, OperationTransform.NameOf(1, 2, false));
        Assert.Equal(OperationTransform.Change, OperationTransform.NameOf(1, 1, false));
        Assert.Equal(OperationTransform.Merge, OperationTransform.NameOf(2, 1, false));
        Assert.Equal(OperationTransform.Delete, OperationTransform.NameOf(2, 0, false));
    }

    [Theory]
    [InlineData(0, false)]
    [InlineData(0, true)]
    [InlineData(1, false)]
    [InlineData(1, true)]
    [InlineData(2, false)]
    [InlineData(2, true)]
    [InlineData(3, false)]
    [InlineData(4, false)]
    public void Correspondence_and_folder_last_columns_shrink(int tab, bool form) => UiThread.Run(() =>
    {
        using var db = new TestBase();
        var incoming = UserSettings.Current.IncomingFolder;
        var outgoing = UserSettings.Current.OutgoingFolder;
        UserSettings.Current.IncomingFolder = System.IO.Path.Combine(UserSettings.SettingsDirectory, "test-incoming");
        UserSettings.Current.OutgoingFolder = System.IO.Path.Combine(UserSettings.SettingsDirectory, "test-outgoing");
        var dialog = new MainHost.DialogStub();
        var shell = new MainHost.ShellStub();
        UserControl view;
        if (tab < 3)
        {
            var vm = new CorrespondenceViewModel(db.Repo, new MainHost.StateStub { CurrentSubjectId = db.Me }, dialog, shell)
                { ActiveTab = tab, IsFormMode = form };
            view = new CorrespondenceView { DataContext = vm };
        }
        else
        {
            var vm = new MailFoldersViewModel(db.Repo, dialog, shell) { ActiveTab = tab - 3 };
            view = new MailFoldersView { DataContext = vm };
        }
        var window = new Window { Content = view, Width = 1100, Height = 700, Left = -3000, ShowInTaskbar = false };
        try
        {
            window.Show();
            for (var i = 0; i < 4; i++) { UiThread.DoEvents(); window.UpdateLayout(); }
            var grids = UiThread.Find<DataGrid>(window).Where(g => g.IsVisible).ToList();
            Assert.NotEmpty(grids);
            foreach (var grid in grids)
            {
                var column = grid.Columns.Last();
                var header = UiThread.Find<DataGridColumnHeader>(grid).Single(h => h.Column == column);
                var grip = (Thumb)header.Template.FindName("PART_RightHeaderGripper", header);
                void Drag(double delta)
                {
                    grip.RaiseEvent(new DragStartedEventArgs(0, 0));
                    grip.RaiseEvent(new DragDeltaEventArgs(delta, 0));
                    grip.RaiseEvent(new DragCompletedEventArgs(delta, 0, false));
                    UiThread.DoEvents(); window.UpdateLayout();
                }
                Drag(150);
                var wide = column.ActualWidth;
                Drag(-80);
                Assert.InRange(wide - column.ActualWidth, 79, 81);
            }
        }
        finally
        {
            window.Close();
            UserSettings.Current.IncomingFolder = incoming;
            UserSettings.Current.OutgoingFolder = outgoing;
        }
    });
}
