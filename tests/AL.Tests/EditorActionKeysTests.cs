using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using AL.Data;
using AL.Services;
using AL.ViewModels;
using AL.Views;
using Xunit;

namespace AL.Tests;

[Collection("Настройки программы")]
public sealed class EditorActionKeysTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Ins_Del_добавляют_и_удаляют_строки_составного_редактора(bool template)
    {
        using var db = new TestBase();
        UiThread.Run(() =>
        {
            var shell = new MainHost.ShellStub();
            var dialog = new MainHost.DialogStub();
            NavItemViewModel model;
            if (template)
            {
                var vm = new CompositeTemplateViewModel(db.Repo, dialog, shell, null, Array.Empty<OperationTemplate>(), _ => { });
                vm.Rows.Add(new CompositeTemplateViewModel.Step("Первый"));
                vm.Selected = vm.Rows[0];
                model = vm;
            }
            else
            {
                var vm = new TraceCompositeViewModel(db.Repo, new MainHost.StateStub(), dialog, shell, null);
                vm.Rows.Add(new TraceCompositeRow("Первый", "Первый"));
                vm.Selected = vm.Rows[0];
                model = vm;
            }
            var view = new TraceCompositeView { DataContext = model };
            var window = Show(view);
            try
            {
                Assert.True(ListActionKeys.TryRunIn(view, Key.Insert, ModifierKeys.None, window));
                var picker = Assert.Single(shell.Contents);
                if (template) Assert.IsType<TemplatesViewModel>(picker);
                else Assert.IsType<TraceReportsViewModel>(picker);
                Assert.True(ListActionKeys.TryRunIn(view, Key.Delete, ModifierKeys.None, window));
                Assert.Empty(((DataGrid)view.FindName("Grid")).Items);
                Assert.Empty(dialog.Messages);
            }
            finally { window.Close(); }
        });
    }

    [Fact]
    public void Ins_F4_Del_в_единицах_используют_кнопки_и_защищают_основную_единицу()
    {
        using var db = new TestBase();
        UiThread.Run(() =>
        {
            var shell = new MainHost.ShellStub();
            var dialog = new MainHost.DialogStub();
            var view = new MeasureUnitsPanel(db.Repo, shell, dialog, startMeasure: Measures.Mass);
            var window = Show(view);
            try
            {
                var grid = (DataGrid)view.FindName("UnitsGrid");
                var ton = grid.Items.OfType<MeasureUnitsPanel.UnitRow>().Single(r => r.Name == "тонна");
                grid.SelectedItem = ton;
                Assert.True(ListActionKeys.TryRunIn(view, Key.Insert, ModifierKeys.None, window));
                Assert.Contains(Lang.T("Добавить единицу измерения"), ((TextBlock)Assert.IsType<TabbedAddPanel>(shell.Contents.Last()).FindName("HeaderText")).Text);
                grid.SelectedItem = grid.Items.OfType<MeasureUnitsPanel.UnitRow>().Single(r => r.Unit.Id == ton.Unit.Id);
                Assert.True(ListActionKeys.TryRunIn(view, Key.F4, ModifierKeys.None, window));
                Assert.Contains(Lang.T("Изменить единицу измерения"), ((TextBlock)Assert.IsType<TabbedAddPanel>(shell.Contents.Last()).FindName("HeaderText")).Text);
                Assert.Equal(2, shell.Shown);
                grid.SelectedItem = grid.Items.OfType<MeasureUnitsPanel.UnitRow>().Single(r => r.Unit.Id == ton.Unit.Id);
                Assert.True(ListActionKeys.TryRunIn(view, Key.Delete, ModifierKeys.None, window));
                Assert.Equal(1, dialog.Confirms);
                Assert.DoesNotContain(db.Repo.GetMeasureUnits(), u => u.Id == ton.Unit.Id);

                var baseUnit = grid.Items.OfType<MeasureUnitsPanel.UnitRow>().Single(r => r.IsBase);
                grid.SelectedItem = baseUnit;
                var confirms = dialog.Confirms;
                Assert.True(ListActionKeys.TryRunIn(view, Key.Delete, ModifierKeys.None, window));
                Assert.Equal(confirms, dialog.Confirms);
                Assert.Contains(db.Repo.GetMeasureUnits(), u => u.Id == baseUnit.Unit.Id);
            }
            finally { window.Close(); }
        });
    }

    private static Window Show(FrameworkElement content)
    {
        var window = new Window { Content = content, Width = 1000, Height = 700, ShowActivated = false,
            ShowInTaskbar = false, Left = -10000, Top = -10000, WindowStartupLocation = WindowStartupLocation.Manual };
        window.Show();
        UiThread.DoEvents();
        return window;
    }
}
