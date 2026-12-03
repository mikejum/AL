using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;
using System.Windows.Threading;
using System.Windows.Documents;
using AL.ViewModels;
using AL.Views;
using AL.Services;
using Xunit;

namespace AL.Tests;

[Collection("Настройки программы")]
public sealed class OperationErrorFlashTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Добавление_сообщает_со_второй_попытки_и_показывает_ошибочную_запись(bool operationDate)
        => UiThread.Run(() =>
        {
            var dialog = new MainHost.DialogStub();
            var first = new List<FieldEntry> { new() { Name = "Название", Value = "Первый" } };
            var number = new FieldEntry { Name = "Масса", IsNumeric = true, Value = "ошибка" };
            var second = new List<FieldEntry> { new() { Name = "Название", Value = "Второй" }, number };
            var date = new FieldEntry { Name = "Момент операции", IsDate = true, Value = "ошибка" };
            var panel = new TabbedAddPanel(new MainHost.ShellStub(), dialog, "Добавить",
                new List<ObjectTab> { new(first, null, "Первый", isAdd: true), new(second, null, "Второй", isAdd: true) },
                () => new List<FieldEntry>(), "Название", new[] { date }, (_, _) => true);
            var method = typeof(TabbedAddPanel).GetMethod(operationDate ? "ValidateOperationFields" : "ValidateTab",
                BindingFlags.Instance | BindingFlags.NonPublic)!;
            var arguments = operationDate ? null : new object[] { second, 2 };
            var flashes = 0;
            void Requested(FieldFocus.Target target) { if (target.Flash && target.Error) flashes++; }
            FieldFocus.Requested += Requested;
            try
            {
                Assert.False((bool)method.Invoke(panel, arguments)!);
                Assert.Empty(dialog.Messages);
                Assert.Equal(1, flashes);
                if (!operationDate)
                    Assert.Contains(number, ((DataGrid)panel.FindName("RecordGrid")).Items.Cast<object>());
                Assert.False((bool)method.Invoke(panel, arguments)!);
                Assert.Single(dialog.Messages);
                Assert.Equal(2, flashes);
                Assert.Equal("ошибка", (operationDate ? date : number).Value);
                UiThread.DoEvents();
            }
            finally { FieldFocus.Requested -= Requested; FieldFocus.Done(); }
        });

    [Fact]
    public void Красная_анимация_ячейки_заканчивается_после_одного_мигания()
        => UiThread.Run(() =>
        {
            var field = new FieldEntry { Name = "Масса", Value = "-2" };
            var grid = new DataGrid { AutoGenerateColumns = false, ItemsSource = new[] { field } };
            var column = new DataGridTextColumn { Header = "Значение", Binding = new Binding(nameof(FieldEntry.Value)) };
            grid.Columns.Add(column);
            var window = new Window { Content = grid, Width = 250, Height = 150, ShowInTaskbar = false };
            try
            {
                window.Show();
                window.UpdateLayout();
                var cell = UiThread.Find<DataGridCell>(grid).First();
                typeof(FieldFocusBehavior).GetMethod("FlashLater", BindingFlags.Static | BindingFlags.NonPublic)!
                    .Invoke(null, new object[] { grid, field, column, true });
                FlushFlash();
                var brush = Assert.IsType<SolidColorBrush>(cell.Background);
                Assert.True(brush.HasAnimatedProperties);
                WaitFor(() => brush.Color.R > brush.Color.G); // Красная, а не зелёная вспышка.
                WaitFor(() => cell.ReadLocalValue(Control.BackgroundProperty) == DependencyProperty.UnsetValue, 800);
                Assert.Equal(DependencyProperty.UnsetValue, cell.ReadLocalValue(Control.BackgroundProperty));
            }
            finally { window.Close(); }
        });

    private static void Pump(int milliseconds)
    {
        var frame = new DispatcherFrame();
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(milliseconds) };
        timer.Tick += (_, _) => { timer.Stop(); frame.Continue = false; };
        timer.Start();
        Dispatcher.PushFrame(frame);
    }

    // FlashLater стоит на SystemIdle, ниже приоритета таймера Pump. Сначала выполняем
    // отложенную подсветку, затем ждём её состояния, а не случайной отметки в 180 мс.
    private static void FlushFlash()
        => Dispatcher.CurrentDispatcher.Invoke(DispatcherPriority.SystemIdle, new Action(() => { }));

    private static void WaitFor(Func<bool> condition, int timeout = 3000)
    {
        var elapsed = System.Diagnostics.Stopwatch.StartNew();
        while (!condition() && elapsed.ElapsedMilliseconds < timeout) Pump(10);
        Assert.True(condition(), $"Не наступило ожидаемое состояние подсветки за {timeout} мс.");
    }

    [Fact]
    public void Пустая_обязательная_цена_мигает_всей_строкой_включая_название_и_валюту()
        => UiThread.Run(() =>
        {
            using var db = new TestBase();
            var forceWas = UserSettings.Current.ForceCostCalculation;
            var dialog = new MainHost.DialogStub();
            var shell = new MainHost.ShellStub();
            var catalog = new ObjectsRefViewModel(Microsoft.Extensions.Options.Options.Create(db.DbOptions), db.Repo, dialog, shell);
            catalog.Load();
            var vm = new AddOperationViewModel(catalog, db.Repo,
                new MainHost.StateStub { CurrentSubjectId = db.Me }, dialog, shell) { UnitInput = true };
            var fields = vm.BuildOperationFieldsFor(null);
            fields.Single(f => f.Name == "Название").Value = "Проверка цены";
            var unit = fields.Single(f => f.Name == AddOperationViewModel.FUnit);
            unit.SelectedUnit = unit.UnitItems!.First(u => u.Unit is { IsBase: true } && u.Measure == AL.Data.Measures.Qty);
            fields.Single(f => f.Name == "Число").Value = "2";
            var price = fields.Single(f => f.Name == "Цена");
            var operations = vm.BuildOperationLevelFields();
            operations.Single(f => f.Name == LabourField.FieldName).Value = "1";
            var panel = new TabbedAddPanel(shell, dialog, "Добавить",
                new List<ObjectTab> { new(fields, null, "Запись № 1") }, () => fields,
                "Название", operations, (records, opFields) => vm.CommitObjects(records, opFields), tableView: false);
            var window = new Window { Content = panel, Width = 900, Height = 550,
                Left = -10000, Top = -10000, ShowInTaskbar = false, ShowActivated = false };
            FieldFocus.Target? requested = null;
            void Requested(FieldFocus.Target target) => requested = target;
            FieldFocus.Requested += Requested;
            try
            {
                UserSettings.Current.ForceCostCalculation = true;
                window.Show();
                UiThread.DoEvents();
                window.UpdateLayout();
                Dispatcher.CurrentDispatcher.Invoke(DispatcherPriority.SystemIdle, new Action(() => { }));
                ((Button)panel.FindName("OkButton")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Assert.True(requested!.Flash && requested.Error);
                Assert.Same(price, requested.Field);
                Assert.Empty(dialog.Messages);
                var grid = (DataGrid)panel.FindName("RecordGrid");
                grid.ScrollIntoView(price);
                window.UpdateLayout();
                // Дождаться открытия редактора и прокрутки: они могут пересоздать контейнер строки.
                Dispatcher.CurrentDispatcher.Invoke(DispatcherPriority.SystemIdle, new Action(() => { }));
                var row = (DataGridRow)grid.ItemContainerGenerator.ContainerFromItem(price);
                Assert.Contains(UiThread.Find<TextBlock>(row), t => t.Text == "Цена *");
                Assert.NotEmpty(UiThread.Find<ComboBox>(row));
                var value = grid.Columns.Last(c => !c.IsReadOnly);
                typeof(FieldFocusBehavior).GetMethod("FlashLater", BindingFlags.Static | BindingFlags.NonPublic)!
                    .Invoke(null, new object[] { grid, price, value, true });
                FlushFlash();
                var layer = AdornerLayer.GetAdornerLayer(row)!;
                var flash = Assert.Single(layer.GetAdorners(row) ?? Array.Empty<Adorner>(),
                    a => a.GetType().Name == "FlashAdorner");
                Assert.Same(row, flash.AdornedElement);
                WaitFor(() => flash.Opacity > 0);
                var fill = Assert.IsType<SolidColorBrush>(flash.GetType()
                    .GetField("_fill", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(flash));
                Assert.True(fill.Color.A > 0 && fill.Color.R > fill.Color.G);
                Assert.True(row.ActualWidth > value.ActualWidth);
                WaitFor(() => !(layer.GetAdorners(row) ?? Array.Empty<Adorner>()).Contains(flash), 800);
                Assert.DoesNotContain(layer.GetAdorners(row) ?? Array.Empty<Adorner>(),
                    a => a.GetType().Name == "FlashAdorner");
            }
            finally
            {
                FieldFocus.Requested -= Requested;
                FieldFocus.Done();
                window.Close();
                UserSettings.Current.ForceCostCalculation = forceWas;
            }
        });

    [Fact]
    public void Поле_с_орудием_мигает_заливкой_всей_строки_а_не_рамкой()
        => UiThread.Run(() =>
        {
            using var db = new TestBase();
            var field = new LabourField(toolName: "Молоток").Field;
            var grid = new DataGrid { AutoGenerateColumns = false, CanUserAddRows = false, ItemsSource = new[] { field } };
            grid.Columns.Add(new DataGridTextColumn { Header = "Орудие", Binding = new Binding(nameof(FieldEntry.LabourToolName)), Width = 240 });
            var value = new DataGridTextColumn { Header = "Работа выполнена", Binding = new Binding(nameof(FieldEntry.Value)), Width = 200 };
            grid.Columns.Add(value);
            var window = new Window { Content = grid, Width = 550, Height = 150, Left = -10000,
                Top = -10000, ShowInTaskbar = false, ShowActivated = false };
            try
            {
                window.Show();
                window.UpdateLayout();
                var row = (DataGridRow)grid.ItemContainerGenerator.ContainerFromItem(field);
                Assert.Contains(UiThread.Find<TextBlock>(row), t => t.Text == "Молоток");
                typeof(FieldFocusBehavior).GetMethod("FlashLater", BindingFlags.Static | BindingFlags.NonPublic)!
                    .Invoke(null, new object[] { grid, field, value, true });
                FlushFlash();
                var layer = AdornerLayer.GetAdornerLayer(row)!;
                var flash = Assert.Single(layer.GetAdorners(row) ?? Array.Empty<Adorner>(), a => a.GetType().Name == "FlashAdorner");
                Assert.Same(row, flash.AdornedElement);
                WaitFor(() => flash.Opacity > 0);
                var fill = Assert.IsType<SolidColorBrush>(flash.GetType().GetField("_fill", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(flash));
                Assert.True(fill.Color.A > 0 && fill.Color.R > fill.Color.G);
                Assert.True(row.ActualWidth > value.ActualWidth); // заливка охватывает и название орудия
                WaitFor(() => !(layer.GetAdorners(row) ?? Array.Empty<Adorner>()).Contains(flash), 800);
                Assert.DoesNotContain(layer.GetAdorners(row) ?? Array.Empty<Adorner>(), a => a.GetType().Name == "FlashAdorner");
            }
            finally { window.Close(); }
        });
}
