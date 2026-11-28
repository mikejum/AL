using AL.Data;
using AL.Services;
using AL.ViewModels;
using Xunit;

namespace AL.Tests;

[Collection("Настройки программы")]
public sealed class ModifyRenameUnitTests : IDisposable
{
    private readonly TestBase _db = new();
    private readonly MeasuresShown _shown = new();
    private readonly bool _numberMode = UserSettings.Current.NumberUnitMode;
    private readonly bool _forceCost = UserSettings.Current.ForceCostCalculation;

    public ModifyRenameUnitTests()
    {
        UserSettings.Current.NumberUnitMode = true;
        UserSettings.Current.ForceCostCalculation = false;
    }

    public void Dispose()
    {
        UserSettings.Current.NumberUnitMode = _numberMode;
        UserSettings.Current.ForceCostCalculation = _forceCost;
        _shown.Dispose();
        _db.Dispose();
    }

    private int Add(string name, Measure measure, decimal amount)
    {
        var id = _db.Repo.InsertReturningId("Справочник объектов", new Dictionary<string, object?> { ["Название"] = name });
        var time = DateTime.Now.AddMinutes(-5);
        time = time.AddTicks(-(time.Ticks % TimeSpan.TicksPerMinute));
        _db.Repo.AddObjectsWithMerge(_db.Me, null, time,
            new[] { new ObjectAddData(id, time, null, null, null, Values: Amounts.Single(measure, amount)) },
            Array.Empty<PhaseValueData>(), Array.Empty<PhaseValueData>());
        return _db.Repo.GetObjectsInfo(_db.LiveObjectIds()).Single(o => o.Name == name).Id;
    }

    [Theory]
    [InlineData(0, false)]
    [InlineData(1, false)]
    [InlineData(3, false)]
    [InlineData(4, false)]
    [InlineData(5, false)]
    [InlineData(1, true)]
    public void Переименование_сохраняет_число_выбранную_единицу_и_записывает_верную_величину(int code, bool chooseUnit)
        => UiThread.Run(() =>
        {
            var measure = Measures.All.Single(m => m.Code == code);
            var preferred = _db.Repo.GetMeasureUnits().Where(u => u.Measure == measure).OrderByDescending(u => u.Ratio).First();
            var baseAmount = 12m * (decimal)preferred.Ratio;
            var id = Add("Исходный объект", measure, baseAmount);
            _db.Repo.SetNameUnit("Исходный объект", preferred.Id);
            UnitShow.Init(_db.Repo);
            var dialog = new MainHost.DialogStub();
            var vm = new ModifyOperationViewModel(_db.Repo, new MainHost.StateStub { CurrentSubjectId = _db.Me },
                dialog, new MainHost.ShellStub(), new[] { id });
            Assert.True(vm.Load(), string.Join(" | ", dialog.Messages));
            var row = Assert.Single(vm.AfterRows);
            var unit = row.UnitField!;
            Assert.Equal(preferred.Id, unit.SelectedUnit!.Unit!.Id);
            if (chooseUnit)
                unit.SelectedUnit = unit.UnitItems!.First(u => u.IsSelectable && u.Unit is { } candidate
                    && candidate.Measure == measure && candidate.Id != preferred.Id);
            var selectedId = unit.SelectedUnit!.Unit!.Id;
            var number = row.UnitNumberField!.Value;
            foreach (var name in new[] { "Новое", "Новое название", "Исходный объект", "Новое название объекта" })
            {
                row.NameField.Value = name;
                Assert.False(unit.SelectedUnit!.IsNewUnit);
                Assert.Equal(selectedId, unit.SelectedUnit.Unit!.Id);
                Assert.Equal(number, row.UnitNumberField.Value);
                Assert.Equal(measure.Format, row.Traits!.Values.Format);
                Assert.Equal(name == "Исходный объект", row.Traits.Format.IsReadOnly);
            }
            Assert.True(vm.TryCommit(), string.Join(" | ", dialog.Messages));
            var saved = _db.Repo.GetObjectsInfo(_db.LiveObjectIds()).Single(o => o.Name == "Новое название объекта");
            Assert.Equal(baseAmount, saved.Amounts[measure]);
            Assert.Equal(measure.Format, _db.Repo.GetObjectTraitsByName(saved.Name)!.Value.Format);
        });

    [Fact]
    public void Известное_название_другого_формата_меняет_единицу()
        => UiThread.Run(() =>
        {
            var id = Add("Исходный объект", Measures.Mass, 2000m);
            Add("Штучный объект", Measures.Qty, 1m);
            UnitShow.Init(_db.Repo);
            var dialog = new MainHost.DialogStub();
            var vm = new ModifyOperationViewModel(_db.Repo, new MainHost.StateStub { CurrentSubjectId = _db.Me },
                dialog, new MainHost.ShellStub(), new[] { id });
            Assert.True(vm.Load());
            var row = Assert.Single(vm.AfterRows);
            row.NameField.Value = "Штучный объект";
            Assert.Equal(Measures.Qty.Format, row.Traits!.Values.Format);
            Assert.True(row.Traits.Format.IsReadOnly);
            Assert.Equal(Measures.Qty, row.UnitField!.SelectedUnit!.Unit!.Measure);
        });
}
