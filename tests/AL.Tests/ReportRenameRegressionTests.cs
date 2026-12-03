using AL.Services;
using AL.ViewModels;
using Xunit;

namespace AL.Tests;

[Collection("Настройки программы")]
public sealed class ReportRenameRegressionTests : IDisposable
{
    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public void Переименование_возвращает_активное_выделение_строке(bool trace, bool search) => UiThread.Run(() =>
    {
        UserSettings.Current.SavedReports = new() { new() { Name = "Старый" } };
        UserSettings.Current.SavedTraceReports = new() { new() { Name = "Старый" } };
        TraceReportStore.Reload();
        using var host = new MainHost(_db);
        var vm = host.Main.Reports.SavedReports;
        var traceVm = new TraceReportsViewModel(_db.Repo, host.Main.AppState, host.Dialog, host.Shell);
        if (search) { vm.SearchText = "Стар"; traceVm.SearchText = "Стар"; }
        System.Windows.Controls.UserControl view = trace
            ? new AL.Views.TraceReportsView { DataContext = traceVm }
            : new AL.Views.SavedReportsView { DataContext = vm };
        var window = new System.Windows.Window { Content = view, Width = 900, Height = 600,
            Left = -10000, Top = -10000, ShowInTaskbar = false };
        try
        {
            window.Show(); UiThread.DoEvents();
            var grid = (System.Windows.Controls.DataGrid)view.FindName("Grid");
            if (trace) traceVm.Selected = Assert.Single(traceVm.Reports);
            else vm.Selected = Assert.Single(vm.Reports);
            host.Shell.Answer = modal =>
            {
                var editor = Assert.IsType<AL.Views.TabbedAddPanel>(modal);
                Assert.Single(Assert.Single(editor.Records).Fields).Value = "Новый";
                Invoke(editor, "OnOk");
                return true;
            };
            Invoke(view, "OnEdit"); UiThread.DoEvents();
            Assert.Equal("Новый", trace ? Assert.IsType<SavedTraceReport>(grid.SelectedItem).Name : Assert.IsType<SavedReport>(grid.SelectedItem).Name);
            Assert.True(grid.IsKeyboardFocusWithin);
            Assert.True(((System.Windows.Controls.DataGridRow)grid.ItemContainerGenerator.ContainerFromItem(grid.SelectedItem)).IsSelected);
        }
        finally { window.Close(); }
        static void Invoke(System.Windows.Controls.UserControl control, string method)
            => control.GetType().GetMethod(method, System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!
                .Invoke(control, new object[] { control, new System.Windows.RoutedEventArgs() });
    });

    private readonly TestBase _db = new();
    private readonly List<SavedReport> _reports = UserSettings.Current.SavedReports;
    private readonly SavedReport? _last = UserSettings.Current.LastReportSetup;
    private readonly List<SavedTraceReport> _trace = UserSettings.Current.SavedTraceReports;

    public void Dispose()
    {
        UserSettings.Current.SavedReports = _reports;
        UserSettings.Current.LastReportSetup = _last;
        UserSettings.Current.SavedTraceReports = _trace;
        UserSettings.Current.Save();
        TraceReportStore.Reload();
        _db.Dispose();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Rename_then_save_cached_setup_keeps_one_report_and_its_position(bool saveBeforeRename)
        => UiThread.Run(() =>
        {
            var target = new SavedReport { Name = "Старый", Id = "stable-report", UseQuantity = true, UseClosing = true,
                Hierarchy = new() { new() { Category = "Объект", Name = "Название" } } };
            UserSettings.Current.SavedReports = new() { new() { Name = "Первый" }, target, new() { Name = "Последний" } };
            UserSettings.Current.LastReportSetup = null;
            using var host = new MainHost(_db);
            var setup = host.Main.Reports.Setup;
            var list = host.Main.Reports.SavedReports;
            setup.BindTo(target);
            if (saveBeforeRename) setup.SaveReportCommand.Execute(null);
            list.Reload();
            target = list.Reports.Single(r => r.Name == "Старый");
            Assert.True(list.ApplyRename(target, "Новое название"));
            setup.UseMass = true;
            setup.SaveReportCommand.Execute(null);
            list.Reload();
            Assert.Equal(new[] { "Первый", "Новое название", "Последний" }, list.Reports.Select(r => r.Name));
            Assert.Equal("stable-report", list.Reports[1].Id);
            Assert.True(list.Reports[1].UseMass);
            Assert.Equal("Новое название", setup.ReportName);
            Assert.Empty(host.Dialog.Messages);
        });

    [Fact]
    public void Rename_updates_remembered_setup_before_restart() => UiThread.Run(() =>
    {
        var target = new SavedReport { Name = "Старый", Id = "stable-report", UseQuantity = true, UseClosing = true,
            Hierarchy = new() { new() { Category = "Объект", Name = "Название" } } };
        UserSettings.Current.SavedReports = new() { target };
        UserSettings.Current.LastReportSetup = System.Text.Json.JsonSerializer.Deserialize<SavedReport>(
            System.Text.Json.JsonSerializer.Serialize(target));
        using var host = new MainHost(_db);
        Assert.True(host.Main.Reports.SavedReports.ApplyRename(target, "Новый"));
        Assert.Equal("Новый", UserSettings.Current.LastReportSetup!.Name);
        using var reopened = new MainHost(_db);
        var setup = reopened.Main.Reports.Setup;
        setup.UseMass = true;
        setup.SaveReportCommand.Execute(null);
        Assert.Single(UserSettings.Current.SavedReports);
        Assert.Equal("Новый", UserSettings.Current.SavedReports[0].Name);
    });
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Rename_preserves_dirty_state_and_explicit_save_as(bool dirty) => UiThread.Run(() =>
    {
        var target = new SavedReport { Name = "Старый", Id = "original", UseQuantity = true, UseClosing = true,
            Hierarchy = new() { new() { Category = "Объект", Name = "Название" } } };
        UserSettings.Current.SavedReports = new() { target };
        UserSettings.Current.LastReportSetup = null;
        using var host = new MainHost(_db);
        var setup = host.Main.Reports.Setup;
        setup.BindTo(target);
        if (dirty) setup.UseMass = true;
        Assert.True(host.Main.Reports.SavedReports.ApplyRename(target, "Новый"));
        host.Dialog.ConfirmAnswers.Enqueue(false);
        Assert.True(setup.PromptSaveBeforeLeave());
        Assert.Equal(dirty ? 1 : 0, host.Dialog.Confirms);
        Assert.False(setup.UseMass);
        setup.ReportName = "Копия";
        setup.SaveReportCommand.Execute(null);
        Assert.Equal(new[] { "Новый", "Копия" }, UserSettings.Current.SavedReports.Select(r => r.Name));
        Assert.NotEqual("original", UserSettings.Current.SavedReports[1].Id);
    });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Trace_rename_then_save_keeps_identity_and_order(bool composite) => UiThread.Run(() =>
    {
        var target = new SavedTraceReport { Name = "Старый", Id = "trace-id", Composite = composite,
            Parts = new() { new() { Report = "Первый", Indicator = "Показатель" } } };
        UserSettings.Current.SavedTraceReports = new() { new() { Name = "Первый" }, target, new() { Name = "Последний" } };
        TraceReportStore.Reload();
        using var host = new MainHost(_db);
        if (composite)
        {
            var setup = new TraceCompositeViewModel(_db.Repo, host.Main.AppState, host.Dialog, host.Shell, target);
            Assert.Null(TraceReportStore.Rename(target, "Новый"));
            setup.SaveReportCommand.Execute(null);
        }
        else
        {
            var setup = new TraceSetupViewModel(_db.Repo, host.Main.AppState, host.Dialog, host.Shell, 0, string.Empty, target);
            setup.Levels.Add(new TraceField("Название", false) { Section = "Объекты" });
            Assert.Null(TraceReportStore.Rename(target, "Новый"));
            setup.SaveReportCommand.Execute(null);
        }
        Assert.Equal(new[] { "Первый", "Новый", "Последний" }, UserSettings.Current.SavedTraceReports.Select(r => r.Name));
        Assert.Equal("trace-id", UserSettings.Current.SavedTraceReports[1].Id);
        Assert.Empty(host.Dialog.Messages);
    });
}
