using AL.Data;
using AL.Services;
using AL.ViewModels;
using System.Data;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using Xunit;

namespace AL.Tests;

[Collection("Настройки программы")]
public sealed class ExecutionDefaultsTests
{
    [Theory]
    [InlineData(1, 2)]
    [InlineData(2, 1)]
    [InlineData(0, 1)]
    public void Обмен_выбирает_форму_для_каждой_стороны_отдельно(int before, int after)
    {
        using var db = new TestBase();
        var previous = new Dictionary<string, bool>(UserSettings.Current.FormModeByReport);
        try
        {
            UserSettings.Current.SetFormMode("op:exchange:before", false);
            UserSettings.Current.SetFormMode("op:exchange:after", false);
            var vm = new ExchangeOperationViewModel(db.Repo, new MainHost.DialogStub(), new MainHost.ShellStub(),
                db.Me, "Я сам", db.Me, "Я сам", Enumerable.Range(1, before).ToArray(), Enumerable.Range(10, after).ToArray(), 12);
            Assert.Equal(before == 1, vm.BeforeIsFormMode);
            Assert.Equal(after == 1, vm.AfterIsFormMode);
            Assert.False(UserSettings.Current.GetFormMode("op:exchange:before", false));
            Assert.False(UserSettings.Current.GetFormMode("op:exchange:after", false));
        }
        finally { UserSettings.Current.FormModeByReport = previous; }
    }

    [Theory]
    [InlineData(1, false)]
    [InlineData(2, false)]
    [InlineData(2, true)]
    public void Одиночная_форма_не_перезаписывает_режим_нескольких_объектов(int count, bool saved)
    {
        using var db = new TestBase();
        var settings = UserSettings.Current;
        var previous = new Dictionary<string, bool>(settings.FormModeByReport);
        try
        {
            foreach (var key in new[] { "op:modify:rows", "op:delete:before", "op:merge:before", "op:actualize" })
                settings.SetFormMode(key, saved);
            var ids = Enumerable.Range(1, count).ToArray();
            var state = new MainHost.StateStub { CurrentSubjectId = db.Me };
            var dialog = new MainHost.DialogStub();
            var shell = new MainHost.ShellStub();
            var expected = count == 1 || saved;
            var modify = new ModifyOperationViewModel(db.Repo, state, dialog, shell, ids);
            Assert.Equal(expected, modify.RowsIsFormMode);
            Assert.Equal(expected, new DeleteOperationViewModel(db.Repo, state, dialog, shell, ids).BeforeIsFormMode);
            Assert.Equal(expected, new MergeOperationViewModel(db.Repo, state, dialog, shell, ids).BeforeIsFormMode);
            Assert.Equal(expected, new ActualizeOperationViewModel(db.Repo, state, dialog, shell, ids).IsFormMode);
            Assert.Equal(saved, settings.GetFormMode("op:modify:rows", false));
            modify.RowsIsFormMode = !expected;
            Assert.Equal(!expected, modify.RowsIsFormMode); // Начальное правило не блокирует переключатель.
        }
        finally { settings.FormModeByReport = previous; }
    }

    [Fact]
    public void Необязательства_исключают_факт_и_обязательства_в_списке_и_отчёте()
    {
        using var db = new TestBase();
        var now = AppClock.Now.Date.AddDays(-5).AddHours(12);
        foreach (var name in new[] { "Факт", "План", "Обязательство" })
        {
            var reference = db.Repo.InsertReturningId("Справочник объектов",
                new Dictionary<string, object?> { ["Название"] = name });
            db.Repo.AddObjectsWithMerge(db.Me, null, now,
                new[] { new ObjectAddData(reference, name == "Факт" ? now : now.AddDays(10), 1, null, null) },
                Array.Empty<PhaseValueData>(), Array.Empty<PhaseValueData>());
        }
        var obligation = db.Repo.GetObjectsInfo(db.LiveObjectIds()).Single(i => i.Name.Trim() == "Обязательство");
        db.Repo.UpdateRow("Объекты", obligation.Id, new Dictionary<string, object?> { ["Контрагент"] = db.Me });
        var vm = new CurrentObjectsViewModel(db.Repo, new MainHost.StateStub { CurrentSubjectId = db.Me },
            new MainHost.DialogStub(), new MainHost.ShellStub());
        vm.Activate();
        vm.FilterPlanned = CurrentObjectsViewModel.PlannedNotObligation;
        Assert.Equal(new[] { "План" }, vm.View!.Cast<DataRowView>().Select(r => r["Название"].ToString()!.Trim()));
        var report = new BalanceReportViewModel(db.Repo, new MainHost.ShellStub(), new MainHost.DialogStub(),
            new BalanceReportParams(new[] { db.Me }, now.AddDays(-1), AppClock.FarFuture,
                UseQty: true, UseMass: false, UseSum: false, UseOpening: true, UseTurnover: true, UseClosing: true,
                TurnoverNet: true, ShowIncome: true, ShowExpense: true,
                new[] { new CharacteristicKey("Объект", "Название") }, FilterPlanned: CurrentObjectsViewModel.PlannedNotObligation));
        Assert.Contains(report.Rows, r => r.Label == "План");
        Assert.DoesNotContain(report.Rows, r => r.Label is "Факт" or "Обязательство");
    }

    [Fact]
    public void Общий_шаблон_фильтров_показывает_новые_значки_и_красный_текст()
        => UiThread.Run(() =>
        {
            var template = (DataTemplate)Application.Current.FindResource("PlannedFilterIcon");
            foreach (var code in new[] { 1, 3, 7 })
            {
                var content = new ContentControl { ContentTemplate = template,
                    Content = new CurrentObjectsViewModel.PlannedChoice(code, "Проверка") };
                var window = new Window { Content = content, Left = -10000, Top = -10000,
                    WindowStartupLocation = WindowStartupLocation.Manual, ShowActivated = false };
                window.Show();
                UiThread.DoEvents();
                try
                {
                    if (code == 1)
                    {
                        Assert.Equal(2, UiThread.Find<Ellipse>(content).Count(e => e.IsVisible));
                        Assert.Equal("#FFD32F2F", Assert.Single(UiThread.Find<Line>(content).Where(l => l.IsVisible)).Stroke.ToString());
                    }
                    else if (code == 3)
                    {
                        Assert.Single(UiThread.Find<Ellipse>(content).Where(e => e.IsVisible));
                        Assert.Contains(UiThread.Find<TextBlock>(content), t => t.IsVisible && t.Text == "?");
                        Assert.DoesNotContain(UiThread.Find<Line>(content), l => l.IsVisible);
                    }
                    else
                        Assert.Equal(Colors.Red, ((SolidColorBrush)UiThread.Find<TextBlock>(content).Single(t => t.Text == "Проверка").Foreground).Color);
                }
                finally { window.Close(); }
            }
        });

    [Theory]
    [InlineData(-2)]
    [InlineData(2)]
    public void План_открывается_на_своём_сроке_и_обновляет_заголовок(int days)
    {
        using var db = new TestBase();
        var now = AppClock.Now;
        var due = new DateTime(now.Year, now.Month, now.Day, 12, 0, 0).AddDays(days);
        var name = db.Repo.InsertReturningId("Справочник объектов",
            new Dictionary<string, object?> { ["Название"] = "Проверка срока" });
        db.Repo.AddObjectsWithMerge(db.Me, null, due.AddDays(-5),
            new[] { new ObjectAddData(name, due, 3, null, null) },
            Array.Empty<PhaseValueData>(), Array.Empty<PhaseValueData>());
        var id = db.LiveObjectIds().Single();
        var vm = new ModifyOperationViewModel(db.Repo,
            new MainHost.StateStub { CurrentSubjectId = db.Me },
            new MainHost.DialogStub(), new MainHost.ShellStub(), new[] { id }) { Unified = true };
        Assert.True(vm.Load());
        var field = vm.Fields.Single(f => f.Name == ModifyOperationViewModel.FOpTime);
        Assert.Equal(due.ToString(ModifyOperationViewModel.DateFormat), field.Value);
        var notifications = new List<string?>();
        vm.PropertyChanged += (_, e) => notifications.Add(e.PropertyName);
        field.Value = now.AddDays(3).ToString(ModifyOperationViewModel.DateFormat);
        Assert.Equal("2. Изменить объекты", vm.HeaderText);
        field.Value = now.AddMinutes(-1).ToString(ModifyOperationViewModel.DateFormat);
        Assert.Equal("2. Актуализировать объекты", vm.HeaderText);
        Assert.Contains(nameof(vm.HeaderText), notifications);
    }

    [Theory]
    [InlineData(CurrentObjectsViewModel.PlannedObligation)]
    [InlineData(CurrentObjectsViewModel.PlannedNotObligation)]
    public void Подвиды_плана_устанавливают_будущий_момент(int criterion)
    {
        using var db = new TestBase();
        using var host = new MainHost(db);
        UiThread.Run(() =>
        {
            var vm = ((OperationsViewModel)host.Main.Nodes[0]).Add;
            vm.Activate();
            vm.FilterPlanned = CurrentObjectsViewModel.PlannedActual;
            vm.FilterPlanned = criterion;
            Assert.Equal(AppClock.FarFuture.Date, vm.FilterDate);
            Assert.Equal("00:00", vm.FilterTime);
            vm.Activate();
            Assert.Equal(AppClock.FarFuture.Date, vm.FilterDate);
        });
    }
}
