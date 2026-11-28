using System.Reflection;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using AL.Services;
using AL.ViewModels;
using AL.Views;
using Xunit;

namespace AL.Tests;

[Collection("Настройки программы")]
public sealed class ReportSetupChangeDetectionTests : IDisposable
{
    private readonly TestBase _db = new();
    private readonly SavedReport? _last = UserSettings.Current.LastReportSetup;
    private readonly List<SavedReport> _reports = new(UserSettings.Current.SavedReports);
    private readonly List<SavedTraceReport> _traces = new(UserSettings.Current.SavedTraceReports);
    private readonly Dictionary<string, int> _modes = new(UserSettings.Current.ViewModeByReport);

    public ReportSetupChangeDetectionTests() => UserSettings.Current.LastReportSetup = null;

    public void Dispose()
    {
        UserSettings.Current.LastReportSetup = _last;
        UserSettings.Current.SavedReports = _reports;
        UserSettings.Current.SavedTraceReports = _traces;
        UserSettings.Current.ViewModeByReport = _modes;
        UserSettings.Current.Save();
        _db.Dispose();
    }

    private (object Model, FrameworkElement View) Create(bool trace, MainHost host)
    {
        if (trace)
        {
            var model = new TraceSetupViewModel(_db.Repo, host.Main.AppState, host.Dialog, host.Shell, 0, string.Empty);
            return (model, new TraceSetupView { DataContext = model });
        }
        var balance = new BalanceReportSetupViewModel(_db.Repo, host.Main.AppState, host.Dialog, host.Shell);
        balance.StartUnbound();
        return (balance, new BalanceReportSetupView { DataContext = balance });
    }

    private static bool Leave(object model) => model is TraceSetupViewModel trace
        ? trace.PromptSaveBeforeLeave() : ((BalanceReportSetupViewModel)model).PromptSaveBeforeLeave();
    private static void Page(object model, int value)
    {
        if (model is TraceSetupViewModel trace) trace.Page = value;
        else ((BalanceReportSetupViewModel)model).Page = value + 1;
    }
    private static string Snapshot(object model) => (string)model.GetType()
        .GetMethod("LeaveSnapshot", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(model, null)!;
    private static string Baseline(object model) => (string)model.GetType()
        .GetField("_leaveSnapshot", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(model)!;
    private static string Difference(string before, string after)
    {
        using var a = JsonDocument.Parse(before);
        using var b = JsonDocument.Parse(after);
        return string.Join("\n", a.RootElement.EnumerateObject().Where(p =>
            p.Value.GetRawText() != b.RootElement.GetProperty(p.Name).GetRawText()).Select(p =>
            $"{p.Name}: {p.Value.GetRawText()} -> {b.RootElement.GetProperty(p.Name).GetRawText()}"));
    }
    private static Window Show(FrameworkElement view)
    {
        var window = new Window { Content = view, Width = 1200, Height = 950, ShowActivated = false,
            ShowInTaskbar = false, Left = -10000, Top = -10000 };
        window.Show(); UiThread.DoEvents();
        return window;
    }

    [Theory]
    [InlineData(false, "open")]
    [InlineData(true, "open")]
    [InlineData(false, "pages")]
    [InlineData(true, "pages")]
    [InlineData(false, "tabs")]
    [InlineData(true, "tabs")]
    [InlineData(false, "touch")]
    [InlineData(true, "touch")]
    [InlineData(false, "toggle")]
    [InlineData(true, "toggle")]
    [InlineData(false, "user-measures")]
    [InlineData(true, "user-measures")]
    [InlineData(false, "unit-roundtrip")]
    [InlineData(true, "unit-roundtrip")]
    public void Действия_без_итоговой_правки_не_вызывают_вопрос_о_сохранении(bool trace, string action)
        => UiThread.Run(() =>
        {
            if (action == "user-measures")
            {
                var extra = _db.Repo.CreateExtraReference("Справочник объектов", "Название");
                _db.Repo.AddNumericColumn(extra.TableName, "Калории");
            }
            using var host = new MainHost(_db);
            host.Dialog.Answer = false;
            var (model, view) = Create(trace, host);
            var baseline = Baseline(model);
            var window = Show(view);
            try
            {
                if (action == "pages")
                    foreach (var page in trace ? new[] { 1, 2, 0 } : new[] { 1, 0 }) { Page(model, page); UiThread.DoEvents(); }
                if (action == "tabs")
                    foreach (var page in new[] { 0, 1 })
                    {
                        Page(model, page); UiThread.DoEvents();
                        foreach (var tabs in UiThread.Find<TabControl>(view).Where(t => t.IsVisible).ToList())
                        {
                            var selected = tabs.SelectedIndex;
                            for (var i = 0; i < tabs.Items.Count; i++) { tabs.SelectedIndex = i; UiThread.DoEvents(); }
                            tabs.SelectedIndex = selected;
                        }
                    }
                if (action is "touch" or "toggle")
                {
                    Page(model, 0); UiThread.DoEvents();
                    var box = UiThread.Find<CheckBox>(view).First(b =>
                        b.GetBindingExpression(ToggleButton.IsCheckedProperty)?.ParentBinding.Path.Path == "UseMass");
                    var before = box.IsChecked;
                    if (action == "touch") box.RaiseEvent(new RoutedEventArgs(ToggleButton.CheckedEvent));
                    else
                    {
                        box.SetCurrentValue(ToggleButton.IsCheckedProperty, before != true);
                        UiThread.DoEvents();
                        box.SetCurrentValue(ToggleButton.IsCheckedProperty, before);
                    }
                    UiThread.DoEvents();
                }
                if (action == "unit-roundtrip")
                {
                    var pick = model is TraceSetupViewModel t ? t.MassUnit : ((BalanceReportSetupViewModel)model).MassUnit;
                    var original = pick.Selected;
                    pick.Selected = pick.Items.First(i => i.Unit.Id != original!.Unit.Id);
                    pick.Selected = original;
                }
                var diff = Difference(baseline, Snapshot(model));
                Assert.True(Leave(model));
                Assert.True(host.Dialog.Questions.Count == 0, diff);
            }
            finally { window.Close(); }
        });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Реальная_смена_единицы_требует_сохранения(bool trace)
        => UiThread.Run(() =>
        {
            using var host = new MainHost(_db);
            host.Dialog.Answer = false;
            var (model, view) = Create(trace, host);
            var window = Show(view);
            try
            {
                var pick = model is TraceSetupViewModel t ? t.MassUnit : ((BalanceReportSetupViewModel)model).MassUnit;
                pick.Selected = pick.Items.First(i => i.Unit.Id != pick.Selected!.Unit.Id);
                Assert.True(Leave(model));
                Assert.Equal("Сохранить изменения?", Assert.Single(host.Dialog.Questions));
            }
            finally { window.Close(); }
        });

    [Fact]
    public void Повторное_открытие_остатков_не_скрывает_настоящую_правку()
        => UiThread.Run(() =>
        {
            using var host = new MainHost(_db);
            host.Dialog.Answer = false;
            var (model, view) = Create(false, host);
            var window = Show(view);
            try
            {
                var balance = (BalanceReportSetupViewModel)model;
                balance.UseMass = !balance.UseMass;
                balance.OnOpened();
                Assert.True(Leave(model));
                Assert.Equal("Сохранить изменения?", Assert.Single(host.Dialog.Questions));
            }
            finally { window.Close(); }
        });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Безымянный_отчёт_после_Да_открывает_третье_окно_с_фокусом_на_имени(bool trace)
        => UiThread.Run(() =>
        {
            using var host = new MainHost(_db);
            var (model, view) = Create(trace, host);
            var window = Show(view);
            try
            {
                if (model is TraceSetupViewModel t) t.UseMass = !t.UseMass;
                else { var balance = (BalanceReportSetupViewModel)model; balance.UseMass = !balance.UseMass; }
                Assert.False(Leave(model));
                UiThread.DoEvents();
                Assert.Equal("Сохранить изменения?", Assert.Single(host.Dialog.Questions));
                Assert.Contains(host.Dialog.Messages, m => m.Contains("Введите название"));
                Assert.Equal(trace ? TraceSetupViewModel.FindPage : 2, (int)model.GetType().GetProperty("Page")!.GetValue(model)!);
                var name = Assert.Single(UiThread.Find<ComboBox>(view), c =>
                    c.GetBindingExpression(ComboBox.TextProperty)?.ParentBinding.Path.Path == "ReportName");
                Assert.True(name.IsVisible);
                var edit = (TextBox)name.Template.FindName("PART_EditableTextBox", name);
                Assert.Same(edit, FocusManager.GetFocusedElement(window));
                Assert.Empty(trace ? ((TraceSetupViewModel)model).ReportName : ((BalanceReportSetupViewModel)model).ReportName);
            }
            finally { window.Close(); }
        });
}
