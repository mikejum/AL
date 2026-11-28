using System.Collections.Specialized;
using System.Data;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using AL.Services;

namespace AL.Views;

/// <summary>
/// КНОПКА-СПИСОК ОТЧЁТОВ «ТРАССИРОВКИ» в «1. Объекты» (решение пользователя, 13.10.2026) – рядом с кнопкой действий и по её
/// образцу (<see cref="ActionSplitButton"/>): левая часть – выбранный отчёт, нажатие строит его по объекту окна выбора (нижняя
/// таблица, иначе выделенная строка); стрелка – сохранённые отчёты (их заводят в пункте «2. Трассировка»), выбор не строит.
/// Выбранный помнится между сеансами (UserSettings.ChosenTraceReport). Отчётов нет – кнопка притушена.
/// </summary>
public sealed class TraceReportButton : StackPanel
{
    /// <summary>Нажата левая часть – построить выбранный отчёт.</summary>
    public event EventHandler<SavedTraceReport>? Run;

    /// <summary>Перенос одного объекта на кнопку/отчёт: выполнить именно этот сохранённый отчёт.</summary>
    public event Action<SavedTraceReport, IReadOnlyList<DataRowView>>? DropRun;

    private readonly Button _main;
    private readonly Button _arrow;

    public TraceReportButton()
    {
        Orientation = Orientation.Horizontal;
        VerticalAlignment = VerticalAlignment.Center;

        _main = new Button { MinWidth = 160, Padding = new Thickness(16, 7, 16, 7), VerticalAlignment = VerticalAlignment.Stretch };
        _main.Click += (_, _) =>
        {
            if (Chosen() is { } report)
            {
                Run?.Invoke(this, report);
            }
        };
        _main.AllowDrop = true;
        _main.DragOver += OnReportDragOver;
        _main.Drop += (s, e) => RunDropped(Chosen(), e);
        ToolTipService.SetShowOnDisabled(_main, true);

        _arrow = new Button
        {
            Focusable = false,
            Width = 30,
            Margin = new Thickness(-1, 0, 0, 0),
            Padding = new Thickness(0),
            VerticalAlignment = VerticalAlignment.Stretch,
            ToolTip = Lang.T("Выбрать отчёт трассировки"),
            Content = new System.Windows.Shapes.Path
            {
                Data = Geometry.Parse("M0,0 L10,0 L5,6 Z"),
                Fill = Brushes.Black,
                Width = 10,
                Height = 6,
                Stretch = Stretch.Fill,
                VerticalAlignment = VerticalAlignment.Center,
                HorizontalAlignment = HorizontalAlignment.Center
            }
        };
        _arrow.Click += (_, _) => OpenList();

        Children.Add(_main);
        Children.Add(_arrow);

        // Список общий для программы: сохранили, переименовали, удалили отчёт в «4. Трассировка» – кнопка следует сразу.
        Loaded += (_, _) =>
        {
            // Loaded приходит и повторно (раскрытый список кнопки) – подписка одна, иначе после Unloaded оставалась бы вторая.
            TraceReportStore.Loaded().CollectionChanged -= OnReportsChanged;
            TraceReportStore.Loaded().CollectionChanged += OnReportsChanged;
            Refresh();
        };
        Unloaded += (_, _) => TraceReportStore.Reports.CollectionChanged -= OnReportsChanged;
        Refresh();
    }

    private void OnReportsChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        // Кнопки на экране уже нет (Unloaded приходит не всегда – например, после раскрытого списка) – отписаться; чужой поток – не наш.
        if (!Dispatcher.CheckAccess())
        {
            return;
        }

        if (!IsLoaded)
        {
            TraceReportStore.Reports.CollectionChanged -= OnReportsChanged;
            return;
        }

        Refresh();
    }

    /// <summary>Выбранный отчёт: запомненный, иначе первый по порядку; отчётов нет – null.</summary>
    public static SavedTraceReport? Chosen()
    {
        // Скрытые отчёты (14.10.2026) в кнопке не показываются и выбранными не бывают.
        return TraceReportStore.Find(UserSettings.Current.ChosenTraceReport) is { Hidden: false } chosen
            ? chosen
            : TraceReportStore.Shown().FirstOrDefault();
    }

    private void Refresh()
    {
        var chosen = Chosen();
        _main.Content = chosen?.Name ?? Lang.T("Трассировка");
        _main.IsEnabled = _arrow.IsEnabled = chosen is not null;
        _main.ToolTip = chosen is null
            ? Lang.T("Сохранённых отчётов трассировки нет – их заводят в пункте «2. Трассировка»")
            : Lang.F("Построить отчёт трассировки «{0}» по выбранному объекту", chosen.Name);
    }

    /// <summary>Раскрыть список отчётов (возвращает меню – для проверок).</summary>
    public ContextMenu OpenList()
    {
        var menu = new ContextMenu
        {
            Style = Application.Current?.TryFindResource("PlainContextMenu") as Style,
            PlacementTarget = this,
            Placement = PlacementMode.Bottom,
            MinWidth = ActualWidth
        };
        var itemStyle = Application.Current?.TryFindResource("PlainMenuItem") as Style;
        var chosen = Chosen();
        foreach (var report in TraceReportStore.Shown())
        {
            var item = new MenuItem
            {
                Header = report.Number + ". " + report.Name,   // с номером, как список кнопки действий (21.10.2026)
                Style = itemStyle,
                FontWeight = ReferenceEquals(report, chosen) ? FontWeights.Bold : FontWeights.Normal,
            };
            var r = report;
            item.Click += (_, _) => Choose(r);
            item.AllowDrop = true;
            item.DragOver += OnReportDragOver;
            item.Drop += (s, e) => RunDropped(r, e);
            menu.Items.Add(item);
        }

        DependencyObject? parent = this;
        while (parent is not null && parent is not CurrentObjectsView)
            parent = VisualTreeHelper.GetParent(parent);
        if (parent is CurrentObjectsView objects)
            SelectionLook.HoldWhileOpen(menu, objects);

        menu.IsOpen = true;
        return menu;
    }

    private static List<DataRowView>? SingleObjectRows(DragEventArgs e)
    {
        var rows = e.Data.GetData(ChosenTableController.DragFormat) as List<DataRowView>
                   ?? e.Data.GetData(ChosenTableController.DragRemoveFormat) as List<DataRowView>;
        return rows is { Count: 1 } ? rows : null;
    }

    private void OnReportDragOver(object sender, DragEventArgs e)
    {
        e.Effects = SingleObjectRows(e) is not null ? DragDropEffects.Copy : DragDropEffects.None;
        e.Handled = true;
    }

    private void RunDropped(SavedTraceReport? report, DragEventArgs e)
    {
        e.Handled = true;
        e.Effects = DragDropEffects.None;
        if (report is not null && SingleObjectRows(e) is { } rows)
        {
            DropRun?.Invoke(report, rows);
            e.Effects = DragDropEffects.Copy;
        }
    }

    /// <summary>Выбрать отчёт (не строит).</summary>
    public void Choose(SavedTraceReport report)
    {
        UserSettings.Current.ChosenTraceReport = report.Name;
        UserSettings.Current.Save();
        Refresh();
    }

    /// <summary>Подпись левой части – для проверок.</summary>
    public string MainText => _main.Content?.ToString() ?? string.Empty;

    public bool MainEnabled => _main.IsEnabled;
}
