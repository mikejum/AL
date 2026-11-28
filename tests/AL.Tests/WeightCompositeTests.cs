using System.Globalization;
using AL.Data;
using AL.ViewModels;
using Xunit;

namespace AL.Tests;

[Collection("Настройки программы")]
public sealed class WeightCompositeTests : IDisposable
{
    private readonly TestBase _db = new();
    private static readonly IReadOnlyList<PhaseValueData> NoValues = Array.Empty<PhaseValueData>();
    public void Dispose() => _db.Dispose();

    private int Add(string name, double mass)
    {
        var reference = _db.Repo.InsertReturningId("Справочник объектов", new Dictionary<string, object?> { ["Название"] = name });
        var moment = new DateTime(DateTime.Now.AddMinutes(-10).Ticks / TimeSpan.TicksPerSecond * TimeSpan.TicksPerSecond);
        _db.Repo.AddObjectsWithMerge(_db.Me, null, moment,
            new[] { new ObjectAddData(reference, moment, null, mass, null) }, NoValues, NoValues);
        return _db.Repo.GetObjectsInfo(_db.LiveObjectIds()).Single(info => info.Name.Trim() == name).Id;
    }

    private MergeOperationViewModel Assembly(params int[] ids)
    {
        var window = new MergeOperationViewModel(_db.Repo, new MainHost.StateStub { CurrentSubjectId = _db.Me },
            new MainHost.DialogStub(), new MainHost.ShellStub(), ids, mix: false) { UnitInput = true };
        Assert.True(window.Load());
        return window;
    }

    private static FieldEntry Number(MergeOperationViewModel window) => window.Fields.Single(f => f.Name == MergeOperationViewModel.FNumber);
    private static FieldEntry Unit(MergeOperationViewModel window) => window.Fields.Single(f => f.Name == MergeOperationViewModel.FUnit);
    private static decimal ReadNumber(MergeOperationViewModel window) => decimal.Parse(Number(window).Value!, CultureInfo.GetCultureInfo("ru-RU"));

    [Fact]
    public void Масса_при_сборке_предлагается_суммой_и_не_редактируется_в_любой_единице()
    {
        var first = Add("Песок", 2);
        var second = Add("Цемент", 3);
        var window = Assembly(first, second);
        var unit = Unit(window);
        Assert.Equal(Measures.Qty, unit.SelectedUnit!.Measure);
        Assert.Equal(1m, ReadNumber(window));
        Assert.False(Number(window).IsReadOnly);
        Number(window).Value = "9"; // смена измерителя должна заменить и ранее правленное число

        unit.SelectedUnit = unit.UnitItems!.Single(choice => choice.Measure == Measures.Mass && choice.Unit?.IsBase == true);
        Assert.Equal(5m, ReadNumber(window));
        Assert.True(Number(window).IsReadOnly);
        var other = unit.UnitItems.First(choice => choice.Measure == Measures.Mass && choice.Unit is { Ratio: > 1 });
        unit.SelectedUnit = other;
        Assert.Equal(5m / (decimal)other.Unit!.Ratio, ReadNumber(window));
        Assert.True(Number(window).IsReadOnly);

        unit.SelectedUnit = unit.UnitItems.Single(choice => choice.Measure == Measures.Qty && choice.Unit?.IsBase == true);
        Assert.Equal(1m, ReadNumber(window));
        Assert.False(Number(window).IsReadOnly);
    }

    [Fact]
    public void Составной_весовой_объект_расплавляется_через_Изменить()
    {
        var window = Assembly(Add("Песок", 2), Add("Цемент", 3));
        Unit(window).SelectedUnit = Unit(window).UnitItems!.Single(choice => choice.Measure == Measures.Mass && choice.Unit?.IsBase == true);
        window.Fields.Single(f => f.Name == MergeOperationViewModel.FName).Value = "Составной весовой";
        Assert.True(window.TryCommit());
        var assembled = _db.Repo.GetObjectsInfo(_db.LiveObjectIds()).Single(info => info.Name.Trim() == "Составной весовой");
        Assert.True(assembled.Composite);
        Assert.Equal(5m, assembled.Amounts.Value(Measures.Mass));

        var dialog = new MainHost.DialogStub();
        var modify = new ModifyOperationViewModel(_db.Repo, new MainHost.StateStub { CurrentSubjectId = _db.Me },
            dialog, new MainHost.ShellStub(), new[] { assembled.Id }) { Unified = true };
        Assert.True(modify.Load(), string.Join(" | ", dialog.Messages));
        var result = Assert.Single(modify.AfterRows);
        Assert.False(result.Traits!.Structure.IsReadOnly);
        result.Traits.Structure.IconValue = 1;
        Assert.True(modify.IsMelt);
        result.NameField.Value = "Расплавленный весовой";
        Assert.True(modify.TryCommit(), string.Join(" | ", dialog.Messages));
        var melted = _db.Repo.GetObjectsInfo(_db.LiveObjectIds()).Single(info => info.Name.Trim() == "Расплавленный весовой");
        Assert.False(melted.Composite);
        Assert.Equal(5m, melted.Amounts.Value(Measures.Mass));
        Assert.DoesNotContain(_db.Repo.GetObjectsInfo(_db.LiveObjectIds()), info => info.Id == assembled.Id);
    }
}
