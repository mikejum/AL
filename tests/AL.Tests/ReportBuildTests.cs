using System.Windows.Input;
using AL.Data;
using AL.Services;
using AL.ViewModels;
using Xunit;

namespace AL.Tests;

[Collection("Настройки программы")]
public sealed class ReportBuildTests : IDisposable
{
    private readonly TestBase _db = new();
    public void Dispose() => _db.Dispose();

    [Fact]
    public void Общая_очистка_фильтров_также_снимает_субъекта_окна_Объекты()
        => UiThread.Run(() =>
        {
            MainHost.SeedObject(_db);
            using var main = new MainHost(_db);
            var operations = (OperationsViewModel)main.Main.Nodes[0];
            var chooser = (ObjectChooserViewModel)operations.Objects;
            var menu = chooser.ObjectMenu!;
            menu.Select(menu.EntryFor(ObjectMenuKind.Add));
            typeof(ActionHostViewModel).GetMethod("SetHostSubject",
                System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!
                .Invoke(chooser, new object[] { _db.Me, "Я сам" });
            Assert.True(chooser.HasSubject);
            var current = Assert.IsAssignableFrom<CurrentObjectsViewModel>(chooser.Active);
            current.ResetFiltersCommand.Execute(null);
            Assert.False(chooser.HasSubject);
            Assert.Equal(0, chooser.HostSubjectId);
            Assert.Equal(string.Empty, chooser.SubjectName);
        });

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Одна_штука_смешанной_кучи_не_теряет_начисленный_после_её_добавления_труд(bool shares)
    {
        _db.Repo.EnsureSelfSubjectObject();
        var at = new DateTime(2026, 1, 1, 10, 0, 0);
        var name = _db.Repo.InsertReturningId("Справочник объектов",
            new Dictionary<string, object?> { ["Название"] = "Стол" });
        var none = Array.Empty<PhaseValueData>();
        _db.Repo.AddObjectsWithMerge(_db.Me, null, at,
            new[] { new ObjectAddData(name, at, 1, null, null, 1d) }, none, none);
        _db.Repo.AddObjectsWithMerge(_db.Me, null, at.AddHours(1),
            new[] { new ObjectAddData(name, at.AddHours(1), 2, null, null, 2d) }, none, none);
        var heap = _db.Repo.FindCurrentObjectsByName(_db.Me, "Стол").Single();
        Assert.Equal(3, _db.Repo.GetObjectsInfo(new[] { heap }).Single().Quantity);
        var result = _db.Repo.Trace(new TraceRequest(heap, true,
            new Dictionary<TraceRuleKey, TraceWay>(), 0,
            new[] { new AL.Data.TraceCondition("№", new[] { "34. Начислить труд" }, new CharacteristicKey("Операция", "№")) },
            shares, true, false, StopConditions: Array.Empty<AL.Data.TraceCondition>(), RootWay: TraceWay.Node));
        Assert.Equal(heap, result.Root!.ObjectId);
        Assert.Equal(1d / 3d, result.Root.Share!.Value, 6);
        Assert.NotEmpty(result.Finds.Where(n => n.IsFind));
    }

    [Fact]
    public void Страница_единиц_восстанавливает_вкладку_а_выбор_единицы_не_меняет_её()
        => UiThread.Run(() =>
        {
            var wasMeasure = UserSettings.Current.MeasureUnitsTab;
            var wasCurrency = UserSettings.Current.MeasureUnitsCurrencyTab;
            try
            {
                var first = new AL.Views.MeasureUnitsPanel(_db.Repo, new MainHost.ShellStub(),
                    new MainHost.DialogStub(), page: true);
                var tabs = (System.Windows.Controls.TabControl)first.FindName("MeasureTabs");
                tabs.SelectedItem = tabs.Items.OfType<System.Windows.Controls.TabItem>()
                    .Single(t => t.Tag == Measures.Mass);
                Assert.Equal(Measures.Mass.Column, UserSettings.Current.MeasureUnitsTab);
                var restored = new AL.Views.MeasureUnitsPanel(_db.Repo, new MainHost.ShellStub(),
                    new MainHost.DialogStub(), page: true);
                var restoredTabs = (System.Windows.Controls.TabControl)restored.FindName("MeasureTabs");
                Assert.Same(Measures.Mass, ((System.Windows.Controls.TabItem)restoredTabs.SelectedItem).Tag);
                _ = new AL.Views.MeasureUnitsPanel(_db.Repo, new MainHost.ShellStub(),
                    new MainHost.DialogStub(), pick: true, startMeasure: Measures.Qty);
                Assert.Equal(Measures.Mass.Column, UserSettings.Current.MeasureUnitsTab);
            }
            finally
            {
                UserSettings.Current.MeasureUnitsTab = wasMeasure;
                UserSettings.Current.MeasureUnitsCurrencyTab = wasCurrency;
                UserSettings.Current.Save();
            }
        });

    [Fact]
    public void Коэффициенты_и_их_момент_сохраняются_в_настройке_каждого_отчёта()
        => UiThread.Run(() =>
        {
            var previous = UserSettings.Current.LastReportSetup;
            var factors = UserSettings.Current.UseFactors;
            var moment = UserSettings.Current.FactorAtPeriodEnd;
            try
            {
                UserSettings.Current.UseFactors = false;
                UserSettings.Current.FactorAtPeriodEnd = false;
                var vm = new BalanceReportSetupViewModel(_db.Repo, new MainHost.StateStub(),
                    new MainHost.DialogStub(), new MainHost.ShellStub());
                vm.LoadFrom(new SavedReport { UseFactors = true, FactorAtPeriodEnd = true });
                Assert.True(vm.UseFactors);
                Assert.True(vm.FactorAtPeriodEnd);
                Assert.False(vm.FactorAtNow);
                vm.UseFactors = false;
                var remembered = UserSettings.Current.LastReportSetup!;
                Assert.False(remembered.UseFactors);
                Assert.True(remembered.FactorAtPeriodEnd);
                vm.UseFactors = true;
                vm.FactorAtNow = true;
                remembered = UserSettings.Current.LastReportSetup!;
                Assert.True(remembered.UseFactors);
                Assert.False(remembered.FactorAtPeriodEnd);
                vm.LoadFrom(remembered);
                Assert.True(vm.UseFactors);
                Assert.True(vm.FactorAtNow);
                Assert.False(UserSettings.Current.UseFactors);
                Assert.False(UserSettings.Current.FactorAtPeriodEnd);
            }
            finally
            {
                UserSettings.Current.LastReportSetup = previous;
                UserSettings.Current.UseFactors = factors;
                UserSettings.Current.FactorAtPeriodEnd = moment;
            }
        });

    [Fact]
    public void Счётчик_названий_доступен_при_целом_и_отключается_при_доле()
        => UiThread.Run(() =>
        {
            var vm = new TraceSetupViewModel(_db.Repo, new MainHost.StateStub(),
                new MainHost.DialogStub(), new MainHost.ShellStub(), 0, string.Empty);
            vm.CountShare = true;
            Assert.False(vm.NameCountEnabled);
            vm.CountWhole = true;
            Assert.True(vm.NameCountEnabled);
            vm.UseNameCount = true;
            vm.CountShare = true;
            Assert.False(vm.NameCountEnabled);
            Assert.False(vm.UseNameCount);
            vm.CountWhole = true;
            Assert.True(vm.NameCountEnabled);
        });

    [Fact]
    public void Отмена_запоминается_во_вложенных_расчётах_и_курсор_восстанавливается()
        => UiThread.Run(() =>
        {
            var pressed = true;
            using (ReportBuild.Scope(() => pressed))
            {
                Assert.Same(Cursors.Wait, Mouse.OverrideCursor);
                Assert.Throws<OperationCanceledException>(ReportBuild.Check);
                pressed = false;
                using (ReportBuild.Scope(() => false))
                {
                    Assert.Throws<OperationCanceledException>(ReportBuild.Check);
                }
                Assert.Same(Cursors.Wait, Mouse.OverrideCursor);
            }
            Assert.False(ReportBuild.IsActive);
            Assert.False(UiBusy.IsBusy);
            Assert.Null(Mouse.OverrideCursor);
            using (ReportBuild.Scope(() => false)) ReportBuild.Check();
            Assert.Equal("Построение отчета прервано пользователем.", BalanceReportViewModel.EscapeCancelledMessage);
        });

    [Fact]
    public void Прерванный_отчёт_остатков_не_публикуется_как_готовый()
        => UiThread.Run(() =>
        {
            using var build = ReportBuild.Scope(() => true);
            Assert.Throws<OperationCanceledException>(() => new BalanceReportViewModel(_db.Repo,
                new MainHost.ShellStub(), new MainHost.DialogStub(),
                new BalanceReportParams(new List<int>(), null, DateTime.Now,
                    UseQty: true, UseMass: false, UseSum: false,
                    UseOpening: false, UseTurnover: false, UseClosing: true,
                    TurnoverNet: true, ShowIncome: true, ShowExpense: true,
                    new[] { new CharacteristicKey("Объект", "Название") })));
        });

    [Fact]
    public void Состав_и_трассировка_проходят_иерархию_глубже_прежнего_предела()
    {
        var time = new DateTime(2026, 1, 1, 10, 0, 0);
        var none = Array.Empty<PhaseValueData>();
        int Add(string name)
        {
            var id = _db.Repo.InsertReturningId("Справочник объектов", new Dictionary<string, object?> { ["Название"] = name });
            time = time.AddMinutes(1);
            _db.Repo.AddObjectsWithMerge(_db.Me, null, time,
                new[] { new ObjectAddData(id, time, 1, null, null) }, none, none);
            return _db.Repo.FindCurrentObjectsByName(_db.Me, name).Single();
        }
        var leaf = Add("Самая глубокая часть");
        var root = leaf;
        for (var i = 0; i < 18; i++)
        {
            var part = Add("Часть " + i);
            time = time.AddMinutes(1);
            var name = "Сборка " + i;
            _db.Repo.MergeObjectParts(new[] { new MergePartInput(root, true, null, null, null),
                    new MergePartInput(part, true, null, null, null) }, time, time, name,
                new Dictionary<string, object?>(), null, none, none, none,
                mix: false, newSum: null, newQty: 1, newMass: null);
            root = _db.Repo.FindCurrentObjectsByName(_db.Me, name).Single();
        }

        var composition = _db.Repo.GetComposition(root, maxDepth: 0, singleUnit: false)!;
        var pending = new Stack<ObjectHistoryItem>();
        pending.Push(composition);
        var found = false;
        while (pending.Count > 0)
        {
            var node = pending.Pop();
            Assert.False(node.Truncated);
            found |= node.ObjectId == leaf;
            foreach (var child in node.Children) pending.Push(child);
        }
        Assert.True(found);

        var result = _db.Repo.Trace(new TraceRequest(root, false,
            new Dictionary<TraceRuleKey, TraceWay>(), 0,
            new[] { new AL.Data.TraceCondition("Название", new[] { "Самая глубокая часть" },
                new CharacteristicKey("Объект", "Название")) }, true, true, false, RootWay: TraceWay.Node));
        Assert.Contains(result.Finds, node => node.ObjectId == leaf && node.IsFind);
        Assert.DoesNotContain(result.Messages, m => m.Contains("предел глубины", StringComparison.OrdinalIgnoreCase));
    }
}
