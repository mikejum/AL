using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using AL.ViewModels;
using AL.Views;
using Xunit;
using Xunit.Abstractions;

namespace AL.Tests;

[Collection("Настройки программы")]
public sealed class OperationChoiceKeysTests
{
    private readonly ITestOutputHelper _output;
    public OperationChoiceKeysTests(ITestOutputHelper output) => _output = output;
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Ручное_получение_и_передача_меняют_действие_сохраняя_введённое(bool receive)
        => UiThread.Run(() =>
        {
            using var db = new TestBase();
            using var choice = new TestViewMode(receive ? "Execution.ReceiveChoice" : "Execution.TransferChoice", 0);
            var other = db.AddSubject("Пётр");
            var vm = new ManualExchangeViewModel(db.Repo, new MainHost.StateStub { CurrentSubjectId = db.Me },
                new MainHost.DialogStub(), new MainHost.ShellStub(), other, "Пётр", oneWay: !receive, receive: receive)
                { ReceiveMenu = receive, TransferMenu = !receive };
            var name = vm.GiveFields.Single(f => f.Name == "Название");
            name.Value = "Карандаш";
            var scope = new ManualExchangeView { DataContext = vm };
            var window = Show(scope);
            try
            {
                var table = (DataGrid)scope.FindName("GiveTable");
                var columns = table.Columns.ToArray();
                Step(scope, Key.Down);
                Assert.Equal(ReceiveNext.Exchange, vm.Next);
                Assert.Equal("Обменять", vm.CommitText);
                Step(scope, Key.Up);
                Assert.Equal(ReceiveNext.Receive, vm.Next);
                Assert.Equal(receive ? "Получить" : "Передать", vm.CommitText);
                Assert.Equal("Карандаш", name.Value);
                Assert.Equal(columns, table.Columns);
                Assert.Empty(db.LiveObjectIds());
                var queries = AL.Data.DbCounter.QueriesOnThisThread;
                var timer = System.Diagnostics.Stopwatch.StartNew();
                for (var i = 0; i < 20; i++)
                {
                    Step(scope, i % 2 == 0 ? Key.Down : Key.Up);
                    window.UpdateLayout();
                    UiThread.DoEvents();
                }
                _output.WriteLine($"receive={receive}: {timer.Elapsed.TotalMilliseconds / 20:F2} ms/step; queries={AL.Data.DbCounter.QueriesOnThisThread - queries}");
            }
            finally { window.Close(); }
        });

    [Fact]
    public void Переключение_фиксирует_открытую_правку_без_обхода_содержимого_таблиц()
        => UiThread.Run(() =>
        {
            var field = new FieldEntry { Name = "Метка", Value = "до" };
            var grid = new DataGrid { AutoGenerateColumns = false, CanUserAddRows = false,
                ItemsSource = new[] { field } };
            var column = new DataGridTextColumn { Binding = new System.Windows.Data.Binding(nameof(FieldEntry.Value))
                { Mode = System.Windows.Data.BindingMode.TwoWay,
                    UpdateSourceTrigger = System.Windows.Data.UpdateSourceTrigger.LostFocus } };
            grid.Columns.Add(column);
            EditFlow.SetAutoFocus(grid, false);
            EditFlow.SetMarkOnly(grid, true);
            EditFlow.SetEnabled(grid, true);
            var body = new CountingPanel();
            body.Children.Add(grid);
            var scope = new GivePanel { Content = body };
            var window = Show(scope);
            try
            {
                grid.CurrentCell = new DataGridCellInfo(field, column);
                Assert.True(grid.BeginEdit());
                var editor = Assert.IsType<TextBox>(column.GetCellContent(field));
                editor.Text = "после";
                Assert.Equal("до", field.Value);
                scope.Choosing = () => Assert.Equal("после", field.Value);
                Step(scope, Key.Down);
                scope.Choosing = null;

                // Повторные нажатия без правки не должны даже перечислять содержимое окна.
                body.Reads = 0;
                Step(scope, Key.Up);
                Assert.Equal(0, body.Reads);
                Assert.Equal("после", field.Value);
            }
            finally { window.Close(); }
        });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Выбор_идёт_по_кругу_в_обе_стороны_из_модели_и_из_панели(bool panel)
        => UiThread.Run(() =>
        {
            var give = new GivePanel();
            var scope = panel ? give : new UserControl { DataContext = give };
            var window = Show(scope);
            try
            {
                Step(scope, Key.Up);
                Assert.Equal(GiveKind.Consume, give.GiveSwitch!.Chosen);
                Step(scope, Key.Down);
                Assert.Equal(GiveKind.Transfer, give.GiveSwitch.Chosen);
                Step(scope, Key.Down);
                Assert.Equal(GiveKind.Exchange, give.GiveSwitch.Chosen);
                Assert.Equal(3, give.Choices);
            }
            finally { window.Close(); }
        });

    [Fact]
    public void Разделение_вызывает_тот_же_переход_что_список()
        => UiThread.Run(() =>
        {
            var divide = new DivideModel();
            var scope = new UserControl { DataContext = divide };
            var window = Show(scope);
            try
            {
                Step(scope, Key.Down);
                Assert.Equal(DivideKind.Decompose, divide.Switch.SwitchTo);
                Step(scope, Key.Down);
                Assert.Equal(DivideKind.Cut, divide.Switch.Chosen);
                Step(scope, Key.Down);
                Assert.Equal(DivideKind.Disassemble, divide.Switch.Chosen);
            }
            finally { window.Close(); }
        });

    [Fact]
    public void Поля_со_списками_скрытые_окна_и_другие_модификаторы_не_переключают_действие()
        => UiThread.Run(() =>
        {
            var give = new GivePanel();
            var scope = new StackPanel();
            scope.Children.Add(give);
            var combo = new ComboBox { IsEditable = true };
            var date = new DatePicker();
            scope.Children.Add(combo);
            scope.Children.Add(date);
            var window = Show(scope);
            try
            {
                combo.ApplyTemplate();
                var editor = combo.Template.FindName("PART_EditableTextBox", combo) as DependencyObject;
                Assert.NotNull(editor);
                foreach (var source in new DependencyObject[] { combo, editor!, date, new ContextMenu() })
                    Assert.False(OperationChoiceKeys.TryRunIn(scope, Key.Down, ModifierKeys.Control, source));
                foreach (var modifiers in new[] { ModifierKeys.None, ModifierKeys.Control | ModifierKeys.Shift, ModifierKeys.Alt })
                    Assert.False(OperationChoiceKeys.TryRunIn(scope, Key.Down, modifiers));
                Assert.False(OperationChoiceKeys.TryRunIn(scope, Key.Enter, ModifierKeys.Control));
                give.Visibility = Visibility.Collapsed;
                Assert.False(OperationChoiceKeys.TryRunIn(scope, Key.Down, ModifierKeys.Control));
                give.Visibility = Visibility.Visible;
                give.GiveSwitch = null;
                Assert.False(OperationChoiceKeys.TryRunIn(scope, Key.Down, ModifierKeys.Control));
                Assert.Equal(0, give.Choices);
            }
            finally { window.Close(); }
        });

    private static void Step(DependencyObject scope, Key key)
        => Assert.True(OperationChoiceKeys.TryRunIn(scope, key, ModifierKeys.Control));

    private static Window Show(UIElement content)
    {
        var window = new Window { Content = content, Width = 400, Height = 300,
            Left = -20000, Top = -20000, ShowInTaskbar = false, WindowStartupLocation = WindowStartupLocation.Manual };
        window.Show();
        window.UpdateLayout();
        return window;
    }

    private sealed class GivePanel : UserControl, IGiveWindow
    {
        public GiveSwitch? GiveSwitch { get; set; } = new(GiveKind.Transfer,
            new[] { GiveKind.Transfer, GiveKind.Exchange, GiveKind.Consume });
        public int Choices { get; private set; }
        public Action? Choosing { get; set; }
        public void ChooseGive(GiveKind kind) { Choosing?.Invoke(); Choices++; GiveSwitch!.Choose(kind); }
    }

    private sealed class CountingPanel : StackPanel
    {
        public int Reads { get; set; }
        protected override int VisualChildrenCount { get { Reads++; return base.VisualChildrenCount; } }
    }

    private sealed class DivideModel : IDivideWindow
    {
        public DivideSwitch Switch { get; } = new(DivideKind.Disassemble,
            new[] { DivideKind.Disassemble, DivideKind.Decompose, DivideKind.Cut });
        public void ChooseDivide(DivideKind kind) => Switch.Choose(kind);
    }
}
