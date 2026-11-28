using System.Collections.Specialized;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Threading;
using AL.Services;

namespace AL.Views;

/// <summary>Общие сохранённые ширины столбцов всех окон выполнения, раздельно по группам.</summary>
public static class OperationColumnWidths
{
    public static readonly DependencyProperty GroupProperty = DependencyProperty.RegisterAttached(
        "Group", typeof(string), typeof(OperationColumnWidths), new PropertyMetadata(null, Changed));
    public static void SetGroup(DependencyObject target, string value) => target.SetValue(GroupProperty, value);
    public static string GetGroup(DependencyObject target) => (string)target.GetValue(GroupProperty);

    private static readonly Scope Shared = new();
    private static readonly ConditionalWeakTable<DataGrid, Tracker> Trackers = new();
    private static readonly DependencyPropertyDescriptor Width = DependencyPropertyDescriptor.FromProperty(
        DataGridColumn.WidthProperty, typeof(DataGridColumn));

    private static void Changed(DependencyObject target, DependencyPropertyChangedEventArgs e)
    {
        if (target is not DataGrid grid || Trackers.TryGetValue(grid, out _)) return;
        var tracker = new Tracker(grid);
        Trackers.Add(grid, tracker);
        grid.Loaded += (_, _) => tracker.Schedule();
        grid.Unloaded += (_, _) => tracker.Detach();
        grid.AddHandler(Thumb.DragCompletedEvent, new DragCompletedEventHandler(tracker.DragCompleted), true);
        if (grid.IsLoaded) tracker.Schedule();
    }

    private sealed class Scope
    {
        public const string SettingsKey = "Окна выполнения";
        public readonly List<Tracker> Active = new();
        public bool Updating;
    }

    private sealed class Tracker(DataGrid grid)
    {
        private Scope? _scope;
        private readonly List<DataGridColumn> _columns = new();

        public void Schedule() => grid.Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(Attach));

        public void DragCompleted(object sender, DragCompletedEventArgs e)
        {
            // WPF при растяжении Star-столбца сохраняет единицу Star. Фиксируем
            // выбранные мышью размеры, но не автоматический пересчёт при раскладке.
            DependencyObject? source = e.OriginalSource as DependencyObject;
            while (source is not null && source != grid && source is not DataGridColumnHeader)
                source = VisualTreeHelper.GetParent(source);
            if (source is not DataGridColumnHeader || e.Canceled) return;
            foreach (var column in _columns)
                if (!column.Width.IsAbsolute && column.ActualWidth > 0)
                    column.Width = new DataGridLength(column.ActualWidth);
        }

        private (string, string) Key(DataGridColumn column)
        {
            var group = GetGroup(grid);
            var header = Lang.Ru(column.Header?.ToString()) ?? "";
            return (group, header);
        }

        private void Attach()
        {
            if (!grid.IsLoaded || _scope is not null) return;
            _scope = Shared;
            _scope.Active.Add(this);
            grid.Columns.CollectionChanged += ColumnsChanged;
            Refresh();
        }

        public void Detach()
        {
            grid.Columns.CollectionChanged -= ColumnsChanged;
            foreach (var column in _columns) Width.RemoveValueChanged(column, Resized);
            _columns.Clear();
            _scope?.Active.Remove(this);
            _scope = null;
        }

        private void ColumnsChanged(object? sender, NotifyCollectionChangedEventArgs e) => Refresh();

        private void Refresh()
        {
            foreach (var column in _columns) Width.RemoveValueChanged(column, Resized);
            _columns.Clear();
            foreach (var column in grid.Columns)
            {
                var key = Key(column);
                if (UserSettings.Current.GetColumnWidth(Scope.SettingsKey + ":" + key.Item1,
                    key.Item2) is double saved && saved > 0 && double.IsFinite(saved))
                {
                    var value = new DataGridLength(Math.Clamp(saved, column.MinWidth, column.MaxWidth));
                    column.Width = value;
                }
                _columns.Add(column);
                Width.AddValueChanged(column, Resized);
            }
        }

        private void Resized(object? sender, EventArgs e)
        {
            if (_scope is not { Updating: false } scope || sender is not DataGridColumn column
                || !column.Width.IsAbsolute) return;
            var key = Key(column);
            if (string.IsNullOrEmpty(key.Item2)) return;
            UserSettings.Current.SetColumnWidth(Scope.SettingsKey + ":" + key.Item1,
                key.Item2, column.Width.Value);
            UserSettings.Current.Save();
            scope.Updating = true;
            try
            {
                foreach (var tracker in scope.Active)
                    foreach (var peer in tracker._columns)
                        if (peer != column && tracker.Key(peer) == key) peer.Width = column.Width;
            }
            finally { scope.Updating = false; }
        }
    }
}
