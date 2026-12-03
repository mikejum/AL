using System.Windows;
using System.Windows.Controls;
using AL.Data;
using AL.Services;
using AL.ViewModels;
using AL.Views;
using Xunit;

namespace AL.Tests;

[Collection("Настройки программы")]
public sealed class CurrencyTabAddTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Плюс_создаёт_валюту_и_первую_единицу_на_новом_ярлыке(bool pick)
        => UiThread.Run(() =>
        {
            using var db = new TestBase();
            var shell = new MainHost.ShellStub();
            var dialog = new MainHost.DialogStub();
            var panel = new MeasureUnitsPanel(db.Repo, shell, dialog, pick: pick, startMeasure: Measures.Sum, page: !pick);
            var window = Show(panel);
            try
            {
                var currencies = (TabControl)panel.FindName("CurrencyTabs");
                var before = currencies.Items.Count;
                shell.Answer = content =>
                {
                    var editor = Assert.IsType<TabbedAddPanel>(content);
                    var editWindow = Show(editor);
                    try
                    {
                        Assert.Equal(Lang.T("Добавить валюту"), ((TextBlock)editor.FindName("HeaderText")).Text);
                        var form = (DataGrid)editor.FindName("RecordGrid");
                        Assert.True(form.IsVisible);
                        Assert.Equal(Lang.T("Свойства"), form.Columns[0].Header);
                        Assert.Equal(Lang.T("Значение"), form.Columns[1].Header);
                        var field = Assert.Single(form.Items.OfType<FieldEntry>());
                        Assert.Equal("Валюта", field.Name);
                        field.Value = "  Тестовая валюта  ";
                        ((Button)editor.FindName("OkButton")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                        Assert.Equal(1, shell.Closed);
                        return true;
                    }
                    finally { editWindow.Close(); }
                };
                Plus(currencies).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                UiThread.DoEvents();
                Assert.Equal(before + 1, currencies.Items.Count);
                Assert.Equal("Тестовая валюта", ((TabItem)currencies.SelectedItem).Tag);
                var unit = Assert.Single(db.Repo.GetMeasureUnits().Where(u => u.Currency == "Тестовая валюта"));
                Assert.True(unit.IsBase); Assert.Equal(1d, unit.Ratio); Assert.Equal("Тестовая валюта", unit.Name);
                Assert.Contains("Тестовая валюта", db.Repo.GetCurrencyDictionary());
                var grid = (DataGrid)panel.FindName("UnitsGrid");
                Assert.Equal(unit.Id, Assert.Single(grid.Items.OfType<MeasureUnitsPanel.UnitRow>()).Unit.Id);
                Assert.Equal(unit.Id, Assert.IsType<MeasureUnitsPanel.UnitRow>(grid.SelectedItem).Unit.Id);
                panel.Refresh(); UiThread.DoEvents();
                Assert.Equal("Тестовая валюта", ((TabItem)currencies.SelectedItem).Tag);
                var measures = (TabControl)panel.FindName("MeasureTabs");
                measures.SelectedItem = measures.Items.OfType<TabItem>().Single(t => Equals(t.Tag, Measures.Mass));
                UiThread.DoEvents(); Assert.False(Plus(currencies).IsVisible);
                Assert.Empty(dialog.Messages);
            }
            finally { window.Close(); }
        });

    [Theory]
    [InlineData("cancel")]
    [InlineData("empty")]
    [InlineData("duplicate")]
    [InlineData("tooLong")]
    public void Отмена_и_ошибочный_ввод_не_создают_валюту(string scenario)
        => UiThread.Run(() =>
        {
            using var db = new TestBase();
            var shell = new MainHost.ShellStub(); var dialog = new MainHost.DialogStub();
            var panel = new MeasureUnitsPanel(db.Repo, shell, dialog, startMeasure: Measures.Sum);
            var window = Show(panel);
            try
            {
                var currencies = (TabControl)panel.FindName("CurrencyTabs");
                var selected = ((TabItem)currencies.SelectedItem).Tag;
                var before = db.Repo.GetMeasureUnits().Select(u => u.Id).OrderBy(id => id).ToArray();
                var dictionary = db.Repo.GetCurrencyDictionary().OrderBy(c => c).ToArray();
                shell.Answer = content =>
                {
                    var editor = Assert.IsType<TabbedAddPanel>(content);
                    if (scenario == "cancel") return false;
                    var editWindow = Show(editor);
                    try
                    {
                        var field = Assert.Single(((DataGrid)editor.FindName("RecordGrid")).Items.OfType<FieldEntry>());
                        field.Value = scenario == "empty" ? " " : scenario == "tooLong" ? new string('Я', MeasureUnits.NameLength + 1) : " " + selected.ToString()!.ToUpperInvariant() + " ";
                        ((Button)editor.FindName("OkButton")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                        Assert.Equal(0, shell.Closed);
                        Assert.True(field.Invalid);
                        if (scenario == "empty") Assert.Empty(dialog.Messages);
                        else Assert.NotEmpty(dialog.Messages);
                        return false;
                    }
                    finally { editWindow.Close(); }
                };
                Plus(currencies).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                UiThread.DoEvents();
                Assert.Equal(before, db.Repo.GetMeasureUnits().Select(u => u.Id).OrderBy(id => id));
                Assert.Equal(dictionary, db.Repo.GetCurrencyDictionary().OrderBy(c => c));
                Assert.Equal(selected, ((TabItem)currencies.SelectedItem).Tag);
            }
            finally { window.Close(); }
        });

    private static Button Plus(TabControl tabs)
        => (Button)tabs.Template.FindName("AddCurrencyButton", tabs);

    private static Window Show(UserControl content)
    {
        var window = new Window { Content = content, Width = 1000, Height = 750,
            Left = -10000, Top = -10000, ShowActivated = false, ShowInTaskbar = false };
        window.Show(); UiThread.DoEvents();
        return window;
    }
}
