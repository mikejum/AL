using System.Globalization;
using AL.Data;
using AL.Services;
using AL.ViewModels;
using Xunit;

namespace AL.Tests;

/// <summary>
/// ТЕСТ 220 (решения пользователя, 10.10.2026; «Трудовое время», этап 5 – отчёты):
/// а) «Остатки и обороты», поле «Трудовое время»: трудовое воздействие – две равные стороны, сумма по всем объектам – ноль
///    (орудие минус, предмет плюс), обороты сходятся с остатками;
/// </summary>
[Collection("Настройки программы")]
public sealed class LaborTimeReportTests : IDisposable
{
    private readonly TestBase _db = new();
    private static readonly IReadOnlyList<PhaseValueData> NoValues = Array.Empty<PhaseValueData>();
    private static readonly DateTime M = new(2026, 1, 1, 10, 0, 0);

    public LaborTimeReportTests() => _db.Repo.EnsureSelfSubjectObject();

    public void Dispose() => _db.Dispose();

    private int Ref(string name)
        => _db.Repo.FindId("Справочник объектов", "Название", name) is { } f
            ? Convert.ToInt32(f)
            : _db.Repo.InsertReturningId("Справочник объектов", new Dictionary<string, object?> { ["Название"] = name });

    private MergeObjectInfo One(string name)
        => _db.Repo.GetObjectsInfo(_db.LiveObjectIds()).Single(i => i.Name.Trim() == name);

    private static decimal Number(IReadOnlyDictionary<string, string> cells, string key)
        => string.IsNullOrWhiteSpace(cells[key]) ? 0m
            : decimal.Parse(cells[key].Replace(" ", string.Empty).Replace(" ", string.Empty), CultureInfo.CurrentCulture);

    private void Work()
    {
        _db.Repo.AddObjectsWithMerge(_db.Me, null, M, new[] { new ObjectAddData(Ref("Стул"), M, 1, null, null) }, NoValues, NoValues);
        var at = AppClock.Now.AddMinutes(-1);
        _db.Repo.PerformWork(new WorkDoneInput(_db.Me, new[] { new WorkToolInput(One("Я сам").Id, 8d) },
            new[] { One("Стул").Id }, Array.Empty<WorkPayment>(), new ExchangeSideInput(at, at, null, NoValues, NoValues, NoValues), at),
            new[] { 8d });
    }

    [Fact]
    public void а_Сумма_Труд_по_объектам_ноль()
    {
        Work();
        var report = new BalanceReportViewModel(_db.Repo, new MainHost.ShellStub(), new MainHost.DialogStub(),
            new BalanceReportParams(new List<int>(), M.AddDays(-1), AppClock.Now.AddDays(1),
                UseQty: false, UseMass: false, UseSum: false,
                UseOpening: true, UseTurnover: true, UseClosing: true,
                TurnoverNet: true, ShowIncome: true, ShowExpense: true,
                new List<CharacteristicKey> { new("Объект", "Название") },
                FilterPlanned: CurrentObjectsViewModel.PlannedActual, TreeAllExpanded: true,
                UseWorkTime: true));

        var chair = report.Rows.Single(r => r.Label.Trim() == "Стул").Cells;
        var self = report.Rows.Single(r => r.Label.Trim() == "Я сам").Cells;
        Assert.Equal(8m, Number(chair, "close_work"));
        Assert.Equal(-8m, Number(self, "close_work"));
        Assert.Equal(0m, report.Rows.Where(r => r.Cells.ContainsKey("close_work") && r.Label.Trim() is "Стул" or "Я сам")
            .Sum(r => Number(r.Cells, "close_work")));
        Assert.Equal(Number(self, "close_work"), Number(self, "open_work") + Number(self, "turn_work"));
    }
}
