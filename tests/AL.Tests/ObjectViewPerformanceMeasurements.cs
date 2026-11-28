using System.Data;
using System.Diagnostics;
using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using AL.Data;
using AL.Services;
using AL.ViewModels;
using AL.Views;
using Xunit;
using Xunit.Abstractions;

namespace AL.Tests;

[Collection("Настройки программы")]
public sealed class ObjectViewPerformanceMeasurements
{
    private readonly ITestOutputHelper _output;
    public ObjectViewPerformanceMeasurements(ITestOutputHelper output) => _output = output;

    [Fact]
    public void Measure()
    {
        // Explicit opt-in: normal test runs do not execute timing-sensitive measurements.
        var output = Environment.GetEnvironmentVariable("AL_PERF_OUTPUT");
        if (string.IsNullOrEmpty(output)) return;
        void Stage(string text) => File.AppendAllText(output + ".progress", DateTime.UtcNow.ToString("O") + " " + text + Environment.NewLine);
        Stage("before TestBase");
        using var db = new TestBase();
        Stage("after TestBase");
        using var services = new MainHost(db);
        var results = new List<object>();
        var columnsOnly = Environment.GetEnvironmentVariable("AL_PERF_COLUMNS_ONLY") == "1";
        Stage("before UiThread");
        UiThread.Run(() =>
        {
            Stage("inside UiThread");
            var state = (IAppState)services.Services.GetService(typeof(IAppState))!;
            var vm = new Probe(db.Repo, state, services.Dialog, services.Shell);
            var host = new ObjectChooserViewModel(new[] { new ActionEntry(1, "Принять", vm) });
            host.Configure(db.Repo, state, services.Dialog, services.Shell);
            vm.Seed();
            vm.ViewModeCode = 0;
            var view = new CurrentObjectsView { DataContext = vm };
            var window = new Window { Content = view, Width = 1400, Height = 900, ShowActivated = false,
                WindowStartupLocation = WindowStartupLocation.Manual, Left = -10000, Top = -10000 };
            Stage("before Show");
            window.Show();
            Stage("after Show");
            Pump();
            try
            {
                Stage("window ready");
                vm.ViewModeCode = 0;
                Pump();
                Assert.True(vm.IsTableMode);
                var grid = (DataGrid)view.FindName("Grid");
                Assert.True(grid.IsVisible);
                var icons = (ListBox)view.FindName("IconList");
                grid.SelectedItem = vm.View![0];
                Pump();
                if (!columnsOnly)
                {
                int action = 1;
                Measure("actions_table", 35, () => host.ObjectMenu!.Select(host.ObjectMenu.Entries[action++ % host.ObjectMenu.Entries.Count]));
                int row = 0;
                Measure("selection_table", 60, () => grid.SelectedItem = vm.View![(++row * 7) % 50]);
                vm.ViewModeCode = 4;
                Pump();
                row = 0;
                Measure("selection_icons", 60, () => icons.SelectedItem = vm.View![(++row * 7) % 30]);
                vm.ViewModeCode = 1;
                Pump();
                row = 0;
                Measure("selection_form", 30, () => vm.SelectedRow = vm.View![(++row * 7) % 50]);
                }
                vm.ViewModeCode = 0;
                Pump();
                foreach (var enabled in new[] { false, true, false, true })
                {
                    grid.EnableColumnVirtualization = enabled;
                    grid.ScrollIntoView(vm.View![0], grid.Columns[0]);
                    Pump();
                    grid.UpdateLayout();
                    var cellCount = UiThread.Find<DataGridCell>(grid).Count();
                    results.Add(new { name = "column_cells", enabled, cells = cellCount, columns = grid.Columns.Count,
                        rows = UiThread.Find<DataGridRow>(grid).Count(), actual = grid.EnableColumnVirtualization });
                    int scroll = 0;
                    Measure((columnsOnly ? "scroll_vertical_" : "scroll_columns_") + enabled, columnsOnly ? 30 : 45, () =>
                    {
                        scroll++;
                        grid.ScrollIntoView(vm.View![(scroll * 43) % 3000], grid.Columns[columnsOnly ? 0 : (scroll * 7) % grid.Columns.Count]);
                    });
                    grid.ScrollIntoView(vm.View![0], grid.Columns[0]);
                    Pump();
                    var widths = grid.Columns.Select(c => c.ActualWidth).ToArray();
                    Assert.All(widths, w => Assert.True(double.IsFinite(w) && w > 0));
                    results.Add(new { name = "column_widths", enabled, widths });
                    Assert.Equal(3000, vm.View!.Count);
                    Assert.Same(vm.View, grid.ItemsSource);
                }
                if (columnsOnly)
                {
                    grid.EnableColumnVirtualization = true;
                    grid.SelectedItem = vm.View![0];
                    ((Button)view.FindName("AddToChosenBtn")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    Pump();
                    var lower = (DataGrid)view.FindName("ChosenGrid");
                    Assert.NotEmpty(lower.Items);
                    var column = grid.Columns.First(c => c.SortMemberPath == "Название");
                    column.Width = new DataGridLength(220);
                    Pump();
                    var lowerColumn = lower.Columns.Single(c => c.SortMemberPath == "Название");
                    Assert.True(Math.Abs(column.ActualWidth - lowerColumn.ActualWidth) < 2,
                        $"Widths diverged: {column.ActualWidth} / {lowerColumn.ActualWidth}");
                    grid.ScrollIntoView(vm.View[2999], grid.Columns.Last());
                    Pump();
                    Assert.Equal(1, ((DataRowView)grid.SelectedItem)["ID"]);
                    Assert.Single(lower.Items);
                    results.Add(new { name = "column_behavior", widthsSynchronized = true, selectionPreserved = true,
                        chosenRows = lower.Items.Count });
                }
                Assert.Empty(services.Dialog.Messages);
            }
            finally { window.Close(); }

            void Pump()
            {
                var frame = new DispatcherFrame();
                bool timeout = false;
                var timer = new DispatcherTimer(DispatcherPriority.Send) { Interval = TimeSpan.FromSeconds(5) };
                timer.Tick += (_, _) => { timeout = true; frame.Continue = false; };
                Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.ContextIdle, new Action(() => frame.Continue = false));
                timer.Start();
                Dispatcher.PushFrame(frame);
                timer.Stop();
                Assert.False(timeout, "WPF did not reach idle within 5 seconds");
            }

            void Measure(string name, int count, Action run)
            {
                Stage("start " + name);
                for (var i = 0; i < 5; i++) { run(); Pump(); }
                var loads = vm.Reads;
                var fields = vm.FieldsBuilt;
                var times = new List<double>();
                for (var i = 0; i < count; i++)
                {
                    var watch = Stopwatch.StartNew();
                    run();
                    Pump();
                    watch.Stop();
                    times.Add(watch.Elapsed.TotalMilliseconds);
                }
                Stage("end " + name);
                times.Sort();
                results.Add(new { name, count, mode = vm.ViewModeCode, medianMs = times[count / 2], meanMs = times.Average(),
                    p95Ms = times[(int)Math.Floor((count - 1) * .95)], loads = vm.Reads - loads,
                    fields = vm.FieldsBuilt - fields });
                File.WriteAllText(output, JsonSerializer.Serialize(results, new JsonSerializerOptions { WriteIndented = true }));
            }
        });
        var json = JsonSerializer.Serialize(results, new JsonSerializerOptions { WriteIndented = true });
        File.WriteAllText(output, json);
        _output.WriteLine(json);
    }

    private sealed class Probe : CurrentObjectsViewModel
    {
        private readonly DataTable _source = new();
        public int Reads { get; private set; }
        public int FieldsBuilt { get; private set; }
        public override string Title => "Замер объектов: 3000×32";
        public Probe(IReferenceRepository repo, IAppState state, IDialogService dialog, IShellHost shell)
            : base(repo, state, dialog, shell) { }
        public void Seed()
        {
            _source.Columns.Add("ID", typeof(int));
            _source.Columns.Add("Название", typeof(string));
            for (var c = 0; c < 30; c++) _source.Columns.Add("Свойство " + c, typeof(string));
            for (var r = 0; r < 3000; r++)
            {
                var values = new object[32]; values[0] = r + 1; values[1] = "Объект " + r.ToString("D5");
                for (var c = 2; c < 32; c++) values[c] = "Значение " + c + "/" + (r % 19);
                _source.Rows.Add(values);
            }
            _source.AcceptChanges(); Data = _source.Copy(); View = Data.DefaultView; SelectedRow = View[0];
        }
        protected override DataTable? BuildData() { Reads++; return _source.Copy(); }
        protected override void AfterCurrentFieldsBuilt() { FieldsBuilt++; base.AfterCurrentFieldsBuilt(); }
    }
}