using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using AL.Services;
using AL.ViewModels;
using AL.Views;
using Xunit;

namespace AL.Tests;

[Collection("Настройки программы")]
public sealed class ExecutionPaletteTests
{
    private const string Before = "#FFFFFDE7";
    private const string After = "#FFBDF9FC";

    [Theory]
    [InlineData(nameof(ActualizeDeleteView))]
    [InlineData(nameof(DecomposeOperationView))]
    [InlineData(nameof(DeleteOperationView))]
    [InlineData(nameof(DoWorkOperationView))]
    [InlineData(nameof(ExchangeOperationView))]
    [InlineData(nameof(ManualDepartureView))]
    [InlineData(nameof(MergeOperationView))]
    [InlineData(nameof(ModifyOperationView))]
    [InlineData(nameof(SplitOperationView))]
    [InlineData(nameof(UndoOperationView))]
    [InlineData(nameof(CorrectionDetailView))]
    public void Окна_выполнения_сохраняют_цвета_обеих_сторон(string name)
        => UiThread.Run(() =>
        {
            var view = (UserControl)Activator.CreateInstance(typeof(ModifyOperationView).Assembly.GetType("AL.Views." + name)!)!;
            var tabs = LogicalChildren<TabControl>(view).First(t => t.Items.OfType<TabItem>()
                .Any(tab => ExecutionPalette.GetSide(tab) != ExecutionSide.None));
            VerifyWindow(view, tabs, tab => tabs.Items.IndexOf(tab) == 0 ? ExecutionSide.Before : ExecutionSide.After);
        });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Общий_редактор_добавления_сохраняет_цвета_в_форме_и_таблице(bool table)
        => UiThread.Run(() =>
        {
            var view = new TabbedAddPanel(new MainHost.ShellStub(), new MainHost.DialogStub(), "Добавить",
                new() { new(new() { new() { Name = "Название", Value = "Проверка" } }, null, "Объект", isAdd: true) },
                () => new(), "Название", null, (_, _) => true, tableView: table);
            var tabs = (TabControl)view.FindName("Tabs");
            VerifyWindow(view, tabs, tab => tabs.Items.IndexOf(tab) == 0 ? ExecutionSide.Before : ExecutionSide.After);
        });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Динамические_стороны_актуализации_и_детализации_сохраняют_цвета(bool breakdown)
        => UiThread.Run(() =>
        {
            UserControl view = breakdown ? new OperationBreakdownView() : new ActualizeOperationView();
            var tabs = LogicalChildren<TabControl>(view).First();
            var sides = new[]
            {
                new { BeforeSide = true, Header = "Было", ShowsTable = true, ShowsForm = true },
                new { BeforeSide = false, Header = "Стало", ShowsTable = true, ShowsForm = true }
            };
            view.DataContext = new PaletteWindow { Sides = sides, ActiveSide = sides[0] };
            VerifyWindow(view, tabs, tab => tabs.ItemContainerGenerator.IndexFromContainer(tab) == 0
                ? ExecutionSide.Before : ExecutionSide.After);
        });

    [Theory]
    [InlineData("Получить")]
    [InlineData("Передать")]
    [InlineData("Обменять")]
    [InlineData("Взять в долг")]
    [InlineData("Дать в долг")]
    public void Ручные_операции_красят_вкладки_по_смыслу_стороны(string operation)
        => UiThread.Run(() =>
        {
            using var db = new TestBase();
            var other = db.AddSubject("Контрагент", 1);
            var vm = new ManualExchangeViewModel(db.Repo, new MainHost.StateStub { CurrentSubjectId = db.Me },
                new MainHost.DialogStub(), new MainHost.ShellStub(), other, "Контрагент",
                oneWay: operation == "Передать", receive: operation == "Получить",
                borrow: operation == "Взять в долг", lend: operation == "Дать в долг");
            var view = new ManualExchangeView { DataContext = vm };
            var tabs = LogicalChildren<TabControl>(view).First();
            VerifyWindow(view, tabs, tab =>
            {
                var index = tabs.Items.IndexOf(tab);
                return index == 0 || (index == 1 && operation is not ("Получить" or "Взять в долг"))
                    ? ExecutionSide.Before : ExecutionSide.After;
            }, afterCycle: () => vm.IsFormMode = !vm.IsFormMode);
        });

    private static void VerifyWindow(UserControl view, TabControl tabs, Func<TabItem, ExecutionSide> side,
        Action? afterCycle = null)
    {
        var window = new Window { Content = view, Width = 1200, Height = 900,
            ShowActivated = false, ShowInTaskbar = false, Left = -10000, Top = -10000 };
        try
        {
            window.Show();
            for (var cycle = 0; cycle < 3; cycle++)
            {
                Pump();
                Assert.True(tabs.Items.Count >= 2);
                for (var index = 0; index < tabs.Items.Count; index++)
                {
                    var tab = tabs.Items[index] as TabItem
                        ?? (TabItem)tabs.ItemContainerGenerator.ContainerFromIndex(index);
                    if (tab.Visibility != Visibility.Visible) continue;
                    tabs.SelectedIndex = index;
                    Pump();
                    Assert.Same(tabs.Items[index], tabs.SelectedItem);
                    CheckTab(tab, side(tab));
                    var grids = UiThread.Find<DataGrid>(tabs).Where(g => g.IsVisible
                        && ExecutionPalette.GetGrid(g) != ExecutionGrid.None).ToArray();
                    foreach (var grid in grids)
                    {
                        CheckGrid(grid, side(tab));
                        // Столбцы перестраиваются при смене полей/режима отображения.
                        var probe = new DataGridTextColumn { Header = "Число" };
                        grid.Columns.Add(probe);
                        Pump();
                        CheckGrid(grid, side(tab));
                        grid.Columns.Remove(probe);
                    }
                }
                afterCycle?.Invoke();
                window.Content = null;
                Pump();
                window.Content = view;
            }
        }
        finally { window.Close(); }

        void Pump()
        {
            for (var i = 0; i < 3; i++) { UiThread.DoEvents(); window.UpdateLayout(); }
        }
    }

    public sealed class PaletteWindow
    {
        public object[] Sides { get; init; } = Array.Empty<object>();
        public object? ActiveSide { get; set; }
    }

    private static void CheckTab(TabItem tab, ExecutionSide side)
    {
        var color = side == ExecutionSide.Before ? Before : After;
        Assert.Equal(side, ExecutionPalette.GetSide(tab));
        Assert.Equal(color, tab.Background.ToString());
        var border = Assert.IsType<Border>(tab.Template.FindName("HeaderBorder", tab));
        Assert.Equal(color, border.Background.ToString());
    }

    private static void CheckGrid(DataGrid grid, ExecutionSide side)
    {
        Assert.True(side == ExecutionPalette.GetSide(grid),
            $"Ожидалась сторона {side}; сетка {grid.Name}, сторона {ExecutionPalette.GetSide(grid)}, данные {grid.DataContext}");
        var color = side == ExecutionSide.Before ? Before : After;
        var table = ExecutionPalette.GetGrid(grid) == ExecutionGrid.Table;
        foreach (var column in grid.Columns)
        {
            if (!table && column != grid.Columns[0]) continue;
            var header = new DataGridColumnHeader { Style = column.HeaderStyle ?? grid.ColumnHeaderStyle };
            ExecutionRequiredFields.SetEnabled(header, ExecutionRequiredFields.GetEnabled(grid));
            if (table && ExecutionRequiredFields.GetEnabled(grid))
            {
                // Здесь проверяем сохранность шаблона при окраске и перестроении.
                // Его текст в настоящих заголовках проверяет OperationUnitEditTests.
                Assert.Same(grid.FindResource("ExecutionRequiredHeader"), header.ContentTemplate);
            }
            Assert.Equal(color, header.Background?.ToString());
            if (!table)
            {
                var cell = new DataGridCell { Style = column.CellStyle };
                Assert.Equal(color, cell.Background?.ToString());
            }
        }
    }

    private static IEnumerable<T> LogicalChildren<T>(DependencyObject root) where T : DependencyObject
    {
        foreach (var child in LogicalTreeHelper.GetChildren(root).OfType<DependencyObject>())
        {
            if (child is T value) yield return value;
            foreach (var descendant in LogicalChildren<T>(child)) yield return descendant;
        }
    }
}
