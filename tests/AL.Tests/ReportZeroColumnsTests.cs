using System.Data;
using AL.Data;
using AL.ViewModels;
using Xunit;

namespace AL.Tests;

[Collection("Настройки программы")]
public sealed class ReportZeroColumnsTests : IDisposable
{
    private readonly TestBase _db = new();
    private static readonly DateTime Moment = new(2026, 1, 10, 12, 0, 0);
    private static readonly IReadOnlyList<PhaseValueData> NoValues = Array.Empty<PhaseValueData>();

    public void Dispose() => _db.Dispose();

    private int AddObject()
    {
        var name = _db.Repo.InsertReturningId("Справочник объектов",
            new Dictionary<string, object?> { ["Название"] = "Кубик" });
        _db.Repo.AddObjectsWithMerge(_db.Me, null, Moment,
            new[] { new ObjectAddData(name, Moment, 3, null, null) }, NoValues, NoValues);
        return _db.Repo.GetObjectsInfo(_db.LiveObjectIds()).Single(o => o.Name.Trim() == "Кубик").Id;
    }

    private BalanceReportViewModel Balance(bool crossTab, bool hideZeroValues, bool cost = false)
        => new(_db.Repo, new MainHost.ShellStub(), new MainHost.DialogStub(),
            new BalanceReportParams(new List<int>(), new DateTime(2026, 1, 1), new DateTime(2026, 1, 31, 23, 59, 59),
                UseQty: true, UseMass: false, UseSum: false,
                UseOpening: true, UseTurnover: true, UseClosing: true,
                TurnoverNet: false, ShowIncome: true, ShowExpense: true,
                new[] { new CharacteristicKey("Объект", "Название", new[] { "Кубик" }) },
                HideZeroRows: true, HideZeroValues: hideZeroValues, UseCost: cost,
                FilterPlanned: CurrentObjectsViewModel.PlannedActual,
                ColumnHierarchy: crossTab
                    ? new[] { new CharacteristicKey(CharacteristicKey.PeriodCategory, "Месяц") }
                    : null));

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void Пустые_начало_и_расход_скрываются_поотдельности_и_возвращаются_при_снятии_галочки(
        bool crossTab, bool hideZeroValues)
    {
        AddObject();
        UiThread.Run(() =>
        {
            var report = Balance(crossTab, hideZeroValues);
            bool Has(string measure) => report.Columns.Any(c => c.Key.StartsWith(measure + "_", StringComparison.Ordinal)
                || c.Key.Contains("_" + measure + "_", StringComparison.Ordinal));
            Assert.False(Has("open"));
            Assert.False(Has("turnout"));
            Assert.True(Has("turnin"));
            Assert.True(Has("close"));
            Assert.All(report.Columns, c => Assert.True(report.View.Table!.Columns.Contains(c.Key)));

            report.ToggleHideZeroRowsCommand.Execute(null);
            Assert.True(Has("open"));
            Assert.True(Has("turnout"));
            report.ToggleHideZeroRowsCommand.Execute(null);
            Assert.False(Has("open"));
            Assert.False(Has("turnout"));
        });
    }

    [Fact]
    public void Неизвестная_стоимость_не_считается_нулём()
    {
        AddObject();
        UiThread.Run(() =>
        {
            var report = Balance(false, true, cost: true);
            Assert.Contains(report.Columns, c => c.Key == "turnin_cost");
            Assert.Contains(report.View.Cast<DataRowView>(), r => r["turnin_cost"].ToString()!.Contains('?'));
        });
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Трассировка_скрывает_нулевые_часы_и_сохраняет_неизвестную_массу_в_отчёте_и_детализации(bool hideZeros)
    {
        var id = AddObject();
        UiThread.Run(() =>
        {
            var shell = new MainHost.ShellStub();
            var trace = new TraceSetupViewModel(_db.Repo, new MainHost.StateStub { CurrentSubjectId = _db.Me },
                new MainHost.DialogStub(), shell, id, "Кубик")
            {
                HeapMode = 0, UseQuantity = true, UseMass = true,
                UseSpent = true, UseConsumed = true, HideZeros = hideZeros, UseFactors = true,
            };
            trace.Levels.Add(new TraceField("Название", false) { Section = "Объекты" });
            trace.DetailFields.Add(new TraceField("Название", false) { Section = "Объекты" });
            trace.ShowCommand.Execute(null);
            var table = trace.ResultView!.Table!;
            Assert.Equal(!hideZeros, table.Columns.Contains(TraceColumns.SpentColumn));
            Assert.Equal(!hideZeros, table.Columns.Contains(TraceColumns.ConsumedColumn));
            Assert.True(table.Columns.Contains(Measures.Qty.Short));
            Assert.True(table.Columns.Contains(Measures.Mass.Short));
            Assert.Contains(trace.ResultView.Cast<DataRowView>(), r => r[Measures.Mass.Short].ToString() == "?");

            trace.ResultSelected = trace.ResultView.Cast<DataRowView>().First(r => r[0].ToString()!.Trim() == "Кубик");
            trace.ShowDetailCommand.Execute(null);
            var detail = Assert.IsType<TraceDetailViewModel>(shell.Contents.Last());
            Assert.Equal(!hideZeros, detail.Rows.Table!.Columns.Contains(TraceColumns.SpentColumn));
            Assert.Equal(!hideZeros, detail.Rows.Table.Columns.Contains(TraceColumns.ConsumedColumn));
            Assert.True(detail.Rows.Table.Columns.Contains(Measures.Mass.Short));
        });
    }
}
