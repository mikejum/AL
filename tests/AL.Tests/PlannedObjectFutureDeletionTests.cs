using AL.Data;
using AL.Services;
using AL.ViewModels;
using Xunit;

namespace AL.Tests;

[Collection("Настройки программы")]
public sealed class PlannedObjectFutureDeletionTests : IDisposable
{
    private readonly TestBase _db = new();
    private readonly bool _numberMode = UserSettings.Current.NumberUnitMode;
    private readonly bool _reserve = UserSettings.Current.ReserveEnabled;
    private readonly bool _systemTime = AppClock.UseSystemTime;
    private static readonly IReadOnlyList<PhaseValueData> No = Array.Empty<PhaseValueData>();
    private static readonly DateTime Registration = DateTime.Today.AddDays(-10);

    public PlannedObjectFutureDeletionTests()
    {
        AppClock.UseSystemTime = true;
        UserSettings.Current.NumberUnitMode = false;
        UserSettings.Current.ReserveEnabled = false;
    }

    public void Dispose()
    {
        UserSettings.Current.NumberUnitMode = _numberMode;
        UserSettings.Current.ReserveEnabled = _reserve;
        AppClock.UseSystemTime = _systemTime;
        FieldFocus.Done();
        _db.Dispose();
    }

    private int Add(string name, DateTime term)
    {
        var reference = _db.Repo.InsertReturningId("Справочник объектов", new Dictionary<string, object?> { ["Название"] = name });
        _db.Repo.AddObjectsWithMerge(_db.Me, null, Registration.AddMinutes(-1),
            new[] { new ObjectAddData(reference, term, 10, null, null) }, No, No);
        return _db.Repo.GetObjectsInfo(_db.LiveObjectIds()).Single(o => o.Name == name).Id;
    }

    private int Plan(bool negative, bool obligation, int termDays = 3)
    {
        var term = DateTime.Today.AddDays(termDays);
        if (obligation)
        {
            var other = _db.AddSubject("Контрагент");
            var items = new[] { new PlannedExchangeItem("План", 0, 10m) };
            var side = new ExchangeSideInput(Registration, term, null, No, No, No);
            _db.Repo.ExchangePlannedByNames(_db.Me, other,
                negative ? items : Array.Empty<PlannedExchangeItem>(),
                negative ? Array.Empty<PlannedExchangeItem>() : items, side, side, 12);
        }
        else if (negative)
        {
            var factual = Add("План", Registration.AddMinutes(-1));
            _db.Repo.DeleteObjectParts(new[] { new MergePartInput(factual, true, null, null, null) },
                Registration, term, null, No, No);
        }
        else Add("План", term);
        return _db.Repo.GetObjectsInfo(_db.LiveObjectIds()).Single(o => o.Planned && o.SubjectId == _db.Me).Id;
    }

    private Dictionary<string, int> Counts() => new[] { "Объекты", "Операции", "Операционные блоки", "Фаза", "Группы", "Фифо" }
        .ToDictionary(t => t, t => Convert.ToInt32(_db.Repo.Query($"SELECT COUNT(*) FROM [{t}]", Array.Empty<object?>()).Rows[0][0]));

    [Theory]
    [InlineData(false, false, false)]
    [InlineData(false, false, true)]
    [InlineData(true, false, false)]
    [InlineData(true, false, true)]
    [InlineData(false, true, false)]
    [InlineData(true, true, false)]
    public void Удаление_плана_не_раньше_регистрации_плана(bool negative, bool obligation, bool partial)
        => UiThread.Run(() =>
        {
            var id = Plan(negative, obligation);
            var dialog = new MainHost.DialogStub();
            var vm = new DeleteOperationViewModel(_db.Repo, new MainHost.StateStub { CurrentSubjectId = _db.Me },
                dialog, new MainHost.ShellStub(), new[] { id });
            Assert.True(vm.Load());
            if (partial) Assert.Single(vm.BeforeRows).QtyField.Value = negative ? "-4" : "4";
            var operation = vm.Fields.Single(f => f.Name == DeleteOperationViewModel.FOpTime);
            operation.Value = Registration.AddDays(-1).ToString(DeleteOperationViewModel.DateFormat);
            var counts = Counts();
            Assert.False(vm.TryCommit());
            Assert.True(operation.Invalid);
            Assert.Empty(dialog.Messages);
            Assert.False(vm.TryCommit());
            Assert.Equal("Момент удаления планового объекта не может быть раньше момента регистрации его поступления (принятия к учету).",
                Assert.Single(dialog.Messages));
            Assert.Equal(counts, Counts());
            operation.Value = _db.Repo.GetLatestArrivalRegistration(new[] { id })!.Value.ToString(DeleteOperationViewModel.DateFormat);
            // Отказ от плана разрешён в минуту его регистрации.
            Assert.True(vm.TryCommit(), string.Join(" | ", dialog.Messages));
        });

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void Регистрация_выбытия_не_раньше_регистрации_поступления(bool planned, bool negative)
        => UiThread.Run(() =>
        {
            var id = planned ? Plan(negative, false) : Add("Факт", Registration.AddDays(-2));
            var dialog = new MainHost.DialogStub();
            var vm = new DeleteOperationViewModel(_db.Repo, new MainHost.StateStub { CurrentSubjectId = _db.Me },
                dialog, new MainHost.ShellStub(), new[] { id });
            Assert.True(vm.Load());
            var registration = vm.Fields.Single(f => f.Name == DeleteOperationViewModel.FRegTime);
            var operation = vm.Fields.Single(f => f.Name == DeleteOperationViewModel.FOpTime);
            registration.Value = Registration.AddDays(-1).ToString(DeleteOperationViewModel.DateFormat);
            operation.Value = registration.Value;
            var counts = Counts();
            Assert.False(vm.TryCommit());
            Assert.True(registration.Invalid);
            Assert.Empty(dialog.Messages);
            Assert.False(vm.TryCommit());
            Assert.Equal("Момент регистрации выбытия объекта не может быть раньше момента регистрации его поступления (принятия к учету). Восстановите момент регистрации в Параметрах учета.",
                Assert.Single(dialog.Messages));
            Assert.Equal(counts, Counts());
            registration.Value = _db.Repo.GetLatestArrivalRegistration(new[] { id })!.Value.ToString(DeleteOperationViewModel.DateFormat);
            operation.Value = registration.Value;
            Assert.True(vm.TryCommit(), string.Join(" | ", dialog.Messages));
            Assert.False(_db.Repo.GetObjectsInfo(new[] { id })[0].Available);
        });

    [Theory]
    [InlineData(-1)]
    [InlineData(0)]
    public void Актуализация_отрицательного_плана_проверяет_регистрацию(int minutes)
        => UiThread.Run(() =>
        {
            var id = Plan(true, false);
            var custom = AppClock.Custom;
            try
            {
                AppClock.UseSystemTime = false;
                AppClock.Custom = Registration.AddMinutes(minutes);
                var dialog = new MainHost.DialogStub();
                var vm = ActualizeDeleteViewModel.TryCreate(_db.Repo, dialog, new MainHost.ShellStub(), id);
                Assert.NotNull(vm);
                var field = vm.Fields.Single(f => f.Name == "Момент регистрации");
                field.Value = AppClock.Custom.ToString(AppClock.Format);
                vm.Fields.Single(f => f.Name == "Момент операции").Value = field.Value;
                var counts = Counts();
                if (minutes == 0)
                {
                    Assert.True(vm.TryCommit(), string.Join(" | ", dialog.Messages));
                    Assert.DoesNotContain(id, _db.LiveObjectIds());
                    return;
                }
                Assert.False(vm.TryCommit());
                Assert.True(field.Invalid);
                Assert.Empty(dialog.Messages);
                Assert.False(vm.TryCommit());
                Assert.Equal("Момент регистрации выбытия объекта не может быть раньше момента регистрации его поступления (принятия к учету). Восстановите момент регистрации в Параметрах учета.",
                    Assert.Single(dialog.Messages));
                Assert.Equal(counts, Counts());
            }
            finally
            {
                AppClock.Custom = custom;
                AppClock.UseSystemTime = true;
            }
        });

    [Theory]
    [InlineData(false, false, false, 3)]
    [InlineData(false, false, true, 3)]
    [InlineData(true, false, false, 3)]
    [InlineData(true, false, true, 3)]
    [InlineData(false, true, false, 3)]
    [InlineData(false, true, true, 3)]
    [InlineData(true, true, false, 3)]
    [InlineData(true, true, true, 3)]
    [InlineData(false, false, false, -1)]
    [InlineData(true, false, false, -1)]
    public void Будущая_дата_отказ_подсветка_затем_сообщение_текущая_дата_допустима(
        bool negative, bool obligation, bool partial, int termDays)
        => UiThread.Run(() =>
        {
            var id = Plan(negative, obligation, termDays);
            var dialog = new MainHost.DialogStub();
            var vm = new DeleteOperationViewModel(_db.Repo, new MainHost.StateStub { CurrentSubjectId = _db.Me },
                dialog, new MainHost.ShellStub(), new[] { id });
            Assert.True(vm.Load());
            var row = Assert.Single(vm.BeforeRows);
            if (partial) row.QtyField.Value = negative ? "-4" : "4";
            var operation = vm.Fields.Single(f => f.Name == DeleteOperationViewModel.FOpTime);
            var registration = vm.Fields.Single(f => f.Name == DeleteOperationViewModel.FRegTime);
            operation.Value = DateTime.Today.AddDays(5).ToString(DeleteOperationViewModel.DateFormat);
            var counts = Counts();
            var live = _db.LiveObjectIds().OrderBy(i => i).ToArray();
            var focus = new List<FieldFocus.Target>();
            void Requested(FieldFocus.Target target) => focus.Add(target);
            FieldFocus.Requested += Requested;
            try
            {
                Assert.False(vm.TryCommit());
                Assert.Empty(dialog.Messages);
                Assert.True(operation.Invalid);
                Assert.Same(operation, Assert.Single(focus).Field);
                Assert.True(focus[0].Flash && focus[0].Error);
                Assert.False(vm.TryCommit());
                Assert.Equal(ObjectPlanned.FutureDeletionRefusal, Assert.Single(dialog.Messages));
                Assert.Equal(2, focus.Count);
                Assert.Same(operation, focus[1].Field);
                Assert.True(focus[1].Flash && focus[1].Error);
                Assert.Equal(counts, Counts());
                Assert.Equal(live, _db.LiveObjectIds().OrderBy(i => i));
                Assert.True(_db.Repo.GetObjectsInfo(new[] { id })[0].Available);
                operation.Value = registration.Value;
                Assert.True(vm.TryCommit(), string.Join(" | ", dialog.Messages));
                Assert.False(_db.Repo.GetObjectsInfo(new[] { id })[0].Available);
            }
            finally { FieldFocus.Requested -= Requested; }
        });

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public void Репозиторий_отклоняет_будущее_удаление_плана_без_частичной_записи(bool partial, bool mixed)
    {
        var id = Plan(false, false);
        var parts = new List<MergePartInput> { new(id, !partial, partial ? 4 : null, null, null) };
        if (mixed) parts.Insert(0, new MergePartInput(Add("Факт", Registration), true, null, null, null));
        var counts = Counts();
        var live = _db.LiveObjectIds().OrderBy(i => i).ToArray();
        var error = Assert.Throws<InvalidOperationException>(() => _db.Repo.DeleteObjectParts(parts,
            DateTime.Today, DateTime.Today.AddDays(5), null, No, No));
        Assert.Contains(ObjectPlanned.FutureDeletionRefusal, error.Message);
        Assert.Equal(counts, Counts());
        Assert.Equal(live, _db.LiveObjectIds().OrderBy(i => i));
    }
}
