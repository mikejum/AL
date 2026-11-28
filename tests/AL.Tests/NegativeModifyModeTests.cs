using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using AL.Data;
using AL.Services;
using AL.ViewModels;
using AL.Views;
using Xunit;

namespace AL.Tests;

[Collection("Настройки программы")]
public sealed class NegativeModifyModeTests : IDisposable
{
    private readonly TestBase _db = new();
    private readonly IDisposable _reserve = TestBase.Reserve(false);
    private readonly bool _systemTime = AppClock.UseSystemTime;
    private readonly DateTime _custom = AppClock.Custom;
    private readonly bool _show = UserSettings.Current.ShowWorkTime;
    private readonly bool _force = UserSettings.Current.ForceCostCalculation;
    private readonly bool _numberUnit = UserSettings.Current.NumberUnitMode;
    private readonly MainHost.DialogStub _dialog = new();
    private static readonly DateTime Now = new(2026, 1, 10, 12, 0, 0);
    private static readonly DateTime Due = new(2026, 1, 20, 12, 0, 0);
    private static readonly IReadOnlyList<PhaseValueData> NoValues = Array.Empty<PhaseValueData>();

    public NegativeModifyModeTests()
    {
        AppClock.UseSystemTime = false;
        AppClock.Custom = Now;
        UserSettings.Current.ShowWorkTime = true;
        UserSettings.Current.ForceCostCalculation = true;
    }

    public void Dispose()
    {
        AppClock.Custom = _custom;
        AppClock.UseSystemTime = _systemTime;
        UserSettings.Current.ShowWorkTime = _show;
        UserSettings.Current.ForceCostCalculation = _force;
        UserSettings.Current.NumberUnitMode = _numberUnit;
        _reserve.Dispose();
        _db.Dispose();
    }

    private MergeObjectInfo Seed(bool mass)
        => Seed(mass ? Measures.Mass : Measures.Qty);

    private MergeObjectInfo Seed(Measure measure)
    {
        var start = Now.AddDays(-5);
        var name = _db.Repo.InsertReturningId("Справочник объектов",
            new Dictionary<string, object?> { ["Название"] = "Исходный" });
        if (measure.IsMoney) _db.Repo.SetObjectCurrency("Исходный", UserSettings.Current.MainCurrency);
        _db.Repo.AddObjectsWithMerge(_db.Me, null, start,
            new[] { new ObjectAddData(name, start, measure.IsPiece ? 6 : null,
                measure == Measures.Mass ? 6d : null, measure.IsMoney ? 6m : null) }, NoValues, NoValues);
        var fact = Live().Single(i => !i.Planned);
        _db.Repo.DeleteObjectParts(new[] { MergePartInput.Of(fact.Id, false,
                Amounts.Empty.With(measure, 4m)) },
            start.AddMinutes(1), Due, null, NoValues, NoValues);
        return Live().Single(i => i.Planned);
    }

    private IReadOnlyList<MergeObjectInfo> Live()
        => _db.Repo.GetObjectsInfo(_db.LiveObjectIds()).Where(i => i.Name.Trim() == "Исходный").ToList();

    private ModifyOperationViewModel Open(int id)
    {
        var vm = new ModifyOperationViewModel(_db.Repo,
            new MainHost.StateStub { CurrentSubjectId = _db.Me, ShowWorkTime = true },
            _dialog, new MainHost.ShellStub(), new[] { id }) { Unified = true };
        Assert.True(vm.Load());
        return vm;
    }

    [Theory]
    [InlineData(true, false, true)]
    [InlineData(true, true, true)]
    [InlineData(false, false, true)]
    [InlineData(false, true, true)]
    [InlineData(false, false, false)]
    [InlineData(false, true, false)]
    public void Ошибка_знака_сначала_мигает_затем_сообщает(bool negative, bool mass, bool before)
    {
        int id;
        if (negative) id = Seed(mass).Id;
        else
        {
            var name = _db.Repo.InsertReturningId("Справочник объектов",
                new Dictionary<string, object?> { ["Название"] = "Исходный" });
            _db.Repo.AddObjectsWithMerge(_db.Me, null, Now.AddDays(-5),
                new[] { new ObjectAddData(name, Due, mass ? null : 4, mass ? 4d : null, null) }, NoValues, NoValues);
            id = Assert.Single(Live()).Id;
        }
        UiThread.Run(() =>
        {
            var vm = Open(id);
            Time(vm, Now);
            var measure = mass ? Measures.Mass : Measures.Qty;
            var field = before ? vm.BeforeRows[0].FieldOf(measure) : vm.AfterRows[0].FieldOf(measure);
            var original = field.Value;
            var count = _dialog.Messages.Count;
            var flashes = 0;
            void Requested(FieldFocus.Target target) { if (target.Flash && target.Error) flashes++; }
            FieldFocus.Requested += Requested;
            try
            {
                field.Value = negative ? "2" : "-2";
                Assert.False(vm.TryCommit());
                Assert.Equal(count, _dialog.Messages.Count);
                UiThread.DoEvents();
                Assert.Equal(negative ? "2" : "-2", field.Value);
                Assert.Equal(count, _dialog.Messages.Count);
                Assert.Equal(1, flashes);
                field.Value = negative ? "0" : "-2";
                Assert.False(vm.TryCommit());
                UiThread.DoEvents();
                Assert.Equal(negative ? "0" : "-2", field.Value);
                Assert.Equal(negative ? "Число должно быть отрицательным." : "Число должно быть положительным.",
                    _dialog.Messages.Last());
                Assert.Equal(2, flashes);
                // Корректная правка начинает новую последовательность попыток.
                field.Value = negative ? "-3" : "3";
                var afterValid = _dialog.Messages.Count;
                field.Value = negative ? "0" : "-1";
                UiThread.DoEvents();
                Assert.Equal(afterValid, _dialog.Messages.Count);
            }
            finally { FieldFocus.Requested -= Requested; FieldFocus.Done(); }
        });
    }

    [Fact]
    public void Пустое_число_даёт_короткое_сообщение()
        => Assert.Equal("Укажите число больше нуля.",
            ObjectNumericRule.Validate(Measures.All.Select(_ => (string?)"0").ToArray(), "(запись 1)"));

    private sealed class MessageShell : IShellHost
    {
        public List<string> Events { get; } = new();
        public object? OverlayContent { get; } = new object();
        public bool IsModalActive => true;
        public int ModalGeneration => 0;
        public bool IsMenuBlocked => false;
        public bool? ShowModal(object content, bool blocksMenu = true)
        {
            if (content is MessagePanel) Events.Add("message");
            return true;
        }
        public void CloseModal(bool? result) { }
        public void CloseAllModals() { }
    }

    [Theory]
    [InlineData(true, "2")]
    [InlineData(true, "0")]
    [InlineData(false, "8")]
    [InlineData(false, "ошибка")]
    public void Настоящий_диалог_сообщает_уже_со_второй_попытки_без_отката(bool negative, string invalid)
    {
        int id;
        if (negative) id = Seed(true).Id;
        else
        {
            var name = _db.Repo.InsertReturningId("Справочник объектов",
                new Dictionary<string, object?> { ["Название"] = "Исходный" });
            _db.Repo.AddObjectsWithMerge(_db.Me, null, Now.AddDays(-5),
                new[] { new ObjectAddData(name, Due, null, 2d, null) }, NoValues, NoValues);
            id = Assert.Single(Live()).Id;
        }
        UiThread.Run(() =>
        {
            var shell = new MessageShell();
            var dialog = new DialogService(shell);
            var vm = new ModifyOperationViewModel(_db.Repo,
                new MainHost.StateStub { CurrentSubjectId = _db.Me }, dialog, shell, new[] { id }) { Unified = true };
            Assert.True(vm.Load());
            if (negative) Time(vm, Now);
            var field = vm.BeforeRows[0].MassField;
            void Requested(FieldFocus.Target target)
            {
                if (target.Flash && target.Error) shell.Events.Add("flash");
            }
            void Held(string message) => shell.Events.Add("held");
            FieldFocus.Requested += Requested;
            FieldErrorGate.Held += Held;
            FieldErrorGate.Reset();
            try
            {
                FieldErrorGate.Arm();
                field.Value = invalid;
                Assert.False(vm.TryCommit());
                UiThread.DoEvents();
                Assert.Equal(new[] { "flash" }, shell.Events);
                Assert.Equal(invalid, field.Value);
                FieldErrorGate.Arm();
                Assert.False(vm.TryCommit());
                UiThread.DoEvents();
                Assert.Equal(new[] { "flash", "message", "flash" }, shell.Events);
                Assert.Equal(invalid, field.Value);
            }
            finally
            {
                FieldFocus.Requested -= Requested;
                FieldErrorGate.Held -= Held;
                FieldErrorGate.Reset();
                FieldFocus.Done();
            }
        });
    }

    [Fact]
    public void Отдельная_актуализация_расхода_использует_тот_же_порядок_ошибок()
    {
        var plan = Seed(true);
        UiThread.Run(() =>
        {
            var vm = Assert.IsType<ActualizeDeleteViewModel>(ActualizeDeleteViewModel.TryCreate(
                _db.Repo, _dialog, new MainHost.ShellStub(), plan.Id));
            var field = vm.BeforeRows[0].TypeField(Measures.Mass.Code)!;
            var original = field.Value;
            var count = _dialog.Messages.Count;
            field.Value = "2";
            Assert.False(vm.TryCommit());
            Assert.Equal("2", field.Value);
            Assert.Equal(count, _dialog.Messages.Count);
            field.Value = "0";
            Assert.False(vm.TryCommit());
            Assert.Equal("0", field.Value);
            Assert.Equal("Число должно быть отрицательным.", _dialog.Messages.Last());
        });
    }

    private static void Time(ModifyOperationViewModel vm, DateTime time)
        => vm.Fields.Single(f => f.Name == ModifyOperationViewModel.FOpTime).Value
            = time.ToString(ModifyOperationViewModel.DateFormat, CultureInfo.CurrentCulture);

    private static void AssertShownAmount(SplitPartRowViewModel row, Measure measure, decimal amount)
    {
        Assert.Equal(measure, row.UnitMeasure);
        var number = Assert.IsType<FieldEntry>(row.UnitNumberField);
        Assert.False(string.IsNullOrWhiteSpace(number.Value));
        var ratio = (decimal)(row.UnitField?.SelectedUnit?.Unit?.Ratio ?? 1d);
        Assert.Equal(amount / ratio, decimal.Parse(number.Value, CultureInfo.CurrentCulture));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    public void Число_Станет_заполнено_и_следует_за_изъятой_частью_в_своей_единице(int format)
    {
        var measure = format == 0 ? Measures.Qty : format == 1 ? Measures.Mass : Measures.Sum;
        var plan = Seed(measure);
        UiThread.Run(() =>
        {
            AL.Services.UserSettings.Current.NumberUnitMode = true;
            var vm = Open(plan.Id);
            AssertShownAmount(vm.AfterRows[0], measure, -4m);
            Time(vm, Now);
            AssertShownAmount(vm.AfterRows[0], measure, -4m);
            vm.BeforeRows[0].FieldOf(measure).Value = "-2";
            AssertShownAmount(vm.AfterRows[0], measure, -2m);
            AssertLocks(vm, measure, actualize: true);
            Time(vm, Due);
            AssertShownAmount(vm.AfterRows[0], measure, -4m);
            AssertLocks(vm, measure, actualize: false);
        });
    }

    private static void AssertLocks(ModifyOperationViewModel vm, Measure measure, bool actualize)
    {
        foreach (var m in Measures.All)
        {
            Assert.Equal(!actualize || m != measure, vm.BeforeRows[0].FieldOf(m).IsReadOnly);
            Assert.Equal(actualize || m != measure, vm.AfterRows[0].FieldOf(m).IsReadOnly);
        }
        if (vm.BeforeRows[0].UnitNumberField is { } before) Assert.Equal(!actualize, before.IsReadOnly);
        if (vm.AfterRows[0].UnitNumberField is { } after) Assert.Equal(actualize, after.IsReadOnly);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Просрочка_при_открытии_включает_актуализацию_будущая_дата_возвращает_изменение(bool overdue)
    {
        var plan = Seed(false);
        if (overdue) AppClock.Custom = Due.AddDays(1);
        UiThread.Run(() =>
        {
            var vm = Open(plan.Id);
            Assert.Equal(overdue, vm.IsActualize);
            Assert.Equal(overdue ? "2. Актуализировать объекты" : "2. Изменить объекты", vm.HeaderText);
            Assert.Equal(Due.ToString(ModifyOperationViewModel.DateFormat, CultureInfo.CurrentCulture),
                vm.Fields.Single(f => f.Name == ModifyOperationViewModel.FOpTime).Value);
            AssertLocks(vm, Measures.Qty, actualize: overdue);
            Time(vm, AppClock.Now.AddDays(2));
            Assert.False(vm.IsActualize);
            Assert.Contains("Изменить", vm.HeaderText);
            AssertLocks(vm, Measures.Qty, actualize: false);
            Time(vm, AppClock.Now);
            Assert.True(vm.IsActualize);
            Assert.Contains(vm.Labour.Field, vm.Fields);
            AssertLocks(vm, Measures.Qty, actualize: true);
        });
    }

    [Fact]
    public void У_отрицательной_актуализации_Станет_пустая_таблица_в_обоих_режимах()
    {
        var plan = Seed(false);
        UiThread.Run(() =>
        {
            var vm = Open(plan.Id);
            var formMode = vm.RowsIsFormMode;
            var view = new ModifyOperationView { DataContext = vm };
            var window = new Window { Content = view, Width = 1100, Height = 800,
                ShowActivated = false, ShowInTaskbar = false, Left = -10000, Top = -10000 };
            try
            {
                window.Show();
                foreach (var form in new[] { false, true })
                {
                    vm.RowsIsFormMode = form;
                    Time(vm, Now);
                    vm.ActiveTab = 1;
                    UiThread.DoEvents();
                    Assert.False(vm.AfterShowsTable);
                    Assert.False(vm.AfterShowsForm);
                    Assert.False(vm.AfterHasNav);
                    var empty = Assert.IsType<DataGrid>(view.FindName("EmptyAfterGrid"));
                    Assert.Equal(Visibility.Visible, empty.Visibility);
                    Assert.Empty(empty.Items);
                    Assert.Equal(new[] { "Поле", "Значение" }, empty.Columns.Select(c => c.Header));
                    Assert.Equal(Visibility.Collapsed, ((DataGrid)view.FindName("AfterGrid")).Visibility);
                    Assert.Equal(Visibility.Collapsed, ((DataGrid)view.FindName("AfterFormGrid")).Visibility);
                    if (form)
                    {
                        vm.ActiveTab = 0;
                        UiThread.DoEvents();
                        var beforeForm = (DataGrid)view.FindName("BeforeFormGrid");
                        beforeForm.Columns[0].Width = 235;
                        vm.ActiveTab = 1;
                        UiThread.DoEvents();
                        Assert.Equal(235, empty.Columns[0].Width.Value);
                        empty.Columns[0].Width = 275;
                        vm.ActiveTab = 0;
                        UiThread.DoEvents();
                        Assert.Equal(275, beforeForm.Columns[0].Width.Value);
                        vm.ActiveTab = 1;
                    }
                    Time(vm, Due);
                    UiThread.DoEvents();
                    Assert.Equal(!form, vm.AfterShowsTable);
                    Assert.Equal(form, vm.AfterShowsForm);
                    Assert.True(vm.AfterHasNav);
                    Assert.Equal(Visibility.Collapsed, empty.Visibility);
                }
                Time(vm, Now);
                vm.Labour.Field.Value = "0";
                Assert.True(vm.TryCommit(), string.Join(" | ", _dialog.Messages));
                Assert.DoesNotContain(Live(), i => i.Planned);
                Assert.Equal(2, Assert.Single(Live()).Quantity);
            }
            finally
            {
                vm.RowsIsFormMode = formMode;
                window.Close();
            }
        });
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Положительная_актуализация_показывает_фактический_значок_Станет(bool overdue)
    {
        var name = _db.Repo.InsertReturningId("Справочник объектов",
            new Dictionary<string, object?> { ["Название"] = "Исходный" });
        _db.Repo.AddObjectsWithMerge(_db.Me, null, Now.AddDays(-5),
            new[] { new ObjectAddData(name, Due, 4, null, null) }, NoValues, NoValues);
        var plan = Assert.Single(Live());
        Assert.True(plan.Planned);
        if (overdue) AppClock.Custom = Due.AddDays(1);
        UiThread.Run(() =>
        {
            var vm = Open(plan.Id);
            var before = Assert.Single(vm.BeforeRows);
            var after = Assert.Single(vm.AfterRows);
            var statusChanges = 0;
            after.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName == nameof(SplitPartRowViewModel.PlannedStatus)) statusChanges++;
            };
            Assert.NotEqual(0, before.PlannedStatus);
            Assert.Equal(overdue ? 0 : before.PlannedStatus, after.PlannedStatus);
            Time(vm, AppClock.Now);
            Assert.True(vm.IsActualize);
            Assert.Equal(0, after.PlannedStatus);
            Assert.Equal(0, after.PlannedField!.IconValue);
            Assert.True(vm.AfterHasNav);
            Time(vm, AppClock.Now.AddDays(2));
            Assert.False(vm.IsActualize);
            Assert.NotEqual(0, after.PlannedStatus);
            Assert.Equal(after.PlannedStatus, after.PlannedField.IconValue);
            var beforeActualize = statusChanges;
            Time(vm, AppClock.Now);
            Assert.Equal(0, after.PlannedStatus);
            Assert.Equal(beforeActualize + 1, statusChanges);
            vm.Labour.Field.Value = "0";
            Assert.True(vm.TryCommit(), string.Join(" | ", _dialog.Messages));
            Assert.False(Assert.Single(Live()).Planned);
        });
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Смена_режима_переключает_числа_и_сохраняет_правку_величины(bool mass)
    {
        var plan = Seed(mass);
        var measure = mass ? Measures.Mass : Measures.Qty;
        UiThread.Run(() =>
        {
            var vm = Open(plan.Id);
            vm.AfterRows[0].FieldOf(measure).Value = "-7";
            Time(vm, Now);
            AssertLocks(vm, measure, actualize: true);
            Assert.Equal("-4", vm.AfterRows[0].FieldOf(measure).Value);
            vm.BeforeRows[0].FieldOf(measure).Value = "-2";
            Assert.Equal("-2", vm.AfterRows[0].FieldOf(measure).Value);
            Assert.Equal(2m, vm.BeforeRows[0].CancelMagnitude);
            Time(vm, Due);
            Assert.False(vm.IsActualize);
            AssertLocks(vm, measure, actualize: false);
            Assert.Equal("-4", vm.BeforeRows[0].FieldOf(measure).Value);
            Assert.Equal("-7", vm.AfterRows[0].FieldOf(measure).Value);
            Assert.DoesNotContain(vm.Labour.Field, vm.Fields);
            Assert.True(vm.TryCommit());
            Assert.Equal(-7m, Live().Single(i => i.Planned).Amounts.Value(measure));
            Assert.Equal(6m, Live().Single(i => !i.Planned).Amounts.Value(measure));
        });
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Частичная_актуализация_начисляет_работу_до_списания_фактической_части(bool mass)
    {
        var plan = Seed(mass);
        var measure = mass ? Measures.Mass : Measures.Qty;
        UiThread.Run(() =>
        {
            var vm = Open(plan.Id);
            Time(vm, Now);
            vm.BeforeRows[0].FieldOf(measure).Value = "-2";
            Assert.Contains(vm.Labour.Field, vm.Fields);
            vm.Labour.Field.Value = string.Empty;
            Assert.False(vm.TryCommit());
            Assert.Contains(_dialog.Messages, m => m.Contains("Работа выполнена", StringComparison.Ordinal));
            vm.Labour.Field.Value = (1.5d / (vm.Labour.Field.TimeUnit?.Ratio ?? 1d)).ToString(CultureInfo.InvariantCulture);
            Assert.True(vm.TryCommit());
            Assert.Equal(4m, Live().Single(i => !i.Planned).Amounts.Value(measure));
            var remainder = Live().Single(i => i.Planned);
            Assert.Equal(-2m, remainder.Amounts.Value(measure));
            Assert.Equal(Due, remainder.ArrivalDate);

            var operation = Convert.ToInt32(_db.Repo.Query(
                "SELECT MAX([ID]) FROM [Операции] WHERE [Номер операции] = 10", Array.Empty<object?>()).Rows[0][0]);
            var expense = _db.Repo.Query(
                "SELECT o.[ID], o.[Потребленное время], o.[Дата выбытия] FROM ([Объекты] AS o "
                + "INNER JOIN [Группы] AS g ON g.[Объект] = o.[ID]) INNER JOIN [Фаза] AS f ON g.[Фаза] = f.[ID] "
                + "WHERE f.[Операция] = ? AND f.[Расход] = True AND o.[Плановый] = False", new object?[] { operation });
            var departed = Assert.Single(expense.Rows.Cast<System.Data.DataRow>());
            Assert.Equal(1.5d, Convert.ToDouble(departed["Потребленное время"]), 4);
            Assert.Equal(Now, Convert.ToDateTime(departed["Дата выбытия"]));
            var accrued = _db.Repo.GetObjectLinks(Convert.ToInt32(departed["ID"]));
            Assert.Equal(OperationLabor.Operation, accrued.OperationNumber);
            Assert.True(accrued.OperationId < operation);
        });
    }
}
