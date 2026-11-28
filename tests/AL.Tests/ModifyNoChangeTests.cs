using AL.Data;
using AL.Services;
using AL.ViewModels;
using Xunit;

namespace AL.Tests;

[Collection("Настройки программы")]
public sealed class ModifyNoChangeTests : IDisposable
{
    private readonly TestBase _db = new();
    private readonly MeasuresShown _shown = new();
    private readonly bool _numberMode = UserSettings.Current.NumberUnitMode;
    private readonly bool _showWork = UserSettings.Current.ShowWorkTime;
    private readonly bool _forceCost = UserSettings.Current.ForceCostCalculation;
    private readonly int? _tool = LabourTool.ObjectId;
    private readonly bool _systemTime = AppClock.UseSystemTime;
    private readonly MainHost.DialogStub _dialog = new();

    public ModifyNoChangeTests()
    {
        UserSettings.Current.ShowWorkTime = true;
        UserSettings.Current.ForceCostCalculation = false;
        LabourTool.ObjectId = null;
        AppClock.UseSystemTime = true;
    }

    public void Dispose()
    {
        UserSettings.Current.NumberUnitMode = _numberMode;
        UserSettings.Current.ShowWorkTime = _showWork;
        UserSettings.Current.ForceCostCalculation = _forceCost;
        LabourTool.ObjectId = _tool;
        AppClock.UseSystemTime = _systemTime;
        _shown.Dispose();
        _db.Dispose();
    }

    private (int Id, ModifyOperationViewModel Window) Open(int code, bool unitMode)
    {
        UserSettings.Current.NumberUnitMode = unitMode;
        var measure = Measures.All.Single(m => m.Code == code);
        var name = measure.IsMoney ? "Рубли" : "Исходный объект";
        var catalog = Convert.ToInt32(_db.Repo.FindId("Справочник объектов", "Название", name)
            ?? _db.Repo.InsertReturningId("Справочник объектов", new Dictionary<string, object?> { ["Название"] = name }));
        var time = DateTime.Now.AddMinutes(-5);
        time = time.AddTicks(-(time.Ticks % TimeSpan.TicksPerMinute));
        _db.Repo.AddObjectsWithMerge(_db.Me, null, time,
            new[] { new ObjectAddData(catalog, time, null, null, null, WorkTime: 6d, Values: Amounts.Single(measure, 10m)) },
            Array.Empty<PhaseValueData>(), Array.Empty<PhaseValueData>());
        UnitShow.Init(_db.Repo);
        var id = _db.Repo.GetObjectsInfo(_db.LiveObjectIds()).Single(o => o.Name == name).Id;
        var window = new ModifyOperationViewModel(_db.Repo, new MainHost.StateStub { CurrentSubjectId = _db.Me },
            _dialog, new MainHost.ShellStub(), new[] { id }) { Unified = true };
        Assert.True(window.Load(), string.Join(" | ", _dialog.Messages));
        return (id, window);
    }

    private Dictionary<string, int> Counts() => new[] { "Объекты", "Операции", "Операционные блоки", "Фифо" }
        .ToDictionary(table => table, table => Convert.ToInt32(_db.Repo.Query($"SELECT COUNT(*) FROM [{table}]", Array.Empty<object?>()).Rows[0][0]));

    [Theory]
    [InlineData(0, false, true)]
    [InlineData(0, true, true)]
    [InlineData(1, false, true)]
    [InlineData(1, true, true)]
    [InlineData(2, false, true)]
    [InlineData(2, true, true)]
    [InlineData(3, false, true)]
    [InlineData(3, true, true)]
    [InlineData(4, false, true)]
    [InlineData(4, true, true)]
    [InlineData(5, false, true)]
    [InlineData(5, true, true)]
    [InlineData(0, false, false)]
    [InlineData(0, true, false)]
    public void Без_правки_Станет_запись_запрещена_в_том_числе_для_изъятой_части(int code, bool unitMode, bool partial)
        => UiThread.Run(() =>
        {
            var (id, window) = Open(code, unitMode);
            var measure = Measures.All.Single(m => m.Code == code);
            var before = Assert.Single(window.BeforeRows);
            var after = Assert.Single(window.AfterRows);
            if (partial) before.FieldOf(measure).Value = "4";
            Assert.Equal(!partial, before.IsWhole);
            Assert.Equal(before.FieldOf(measure).Value, after.FieldOf(measure).Value);
            Assert.Equal(before.ConsumedField.Value, after.ConsumedField.Value);
            Assert.Equal(before.SpentField.Value, after.SpentField.Value);
            var counts = Counts();
            var ids = _db.LiveObjectIds().OrderBy(i => i).ToArray();
            Assert.False(window.TryCommit());
            Assert.Equal("Свойства объекта не изменены: изменять нечего.", Assert.Single(_dialog.Messages));
            var afterCounts = Counts();
            foreach (var pair in counts) Assert.Equal(pair.Value, afterCounts[pair.Key]);
            Assert.Equal(ids, _db.LiveObjectIds().OrderBy(i => i));
            var source = Assert.Single(_db.Repo.GetObjectsInfo(new[] { id }));
            Assert.Equal(10m, source.Amounts[measure]);
            Assert.Equal(6d, source.Labor.Consumed, 4);
        });

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public void Правка_величины_или_добавление_работы_к_изъятой_части_разрешены(bool unitMode, bool work)
        => UiThread.Run(() =>
        {
            _db.Repo.EnsureSelfSubjectObject();
            var (_, window) = Open(Measures.Qty.Code, unitMode);
            window.BeforeRows.Single().FieldOf(Measures.Qty).Value = "4";
            if (work) TemplateReplay.SetHours(window.Labour.Field, 1d);
            else window.AfterRows.Single().QtyField.Value = "3";
            Assert.True(window.TryCommit(), string.Join(" | ", _dialog.Messages));
            var block = _db.Repo.Query("SELECT TOP 1 [Действие] FROM [Операционные блоки] ORDER BY [ID] DESC", Array.Empty<object?>());
            Assert.Equal(9, Convert.ToInt32(block.Rows[0][0])); // «Изменить», а не работа над целым объектом
            var stock = _db.Repo.GetObjectsInfo(_db.LiveObjectIds()).Where(o => o.Name == "Исходный объект").ToList();
            Assert.Equal(work ? 10m : 9m, stock.Sum(o => o.Amounts.Value(Measures.Qty)));
            if (work) Assert.Equal(7d, stock.Sum(o => o.Labor.Consumed), 4);
        });
}
