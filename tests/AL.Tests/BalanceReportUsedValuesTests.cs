using AL.Data;
using AL.Services;
using AL.ViewModels;
using Xunit;

namespace AL.Tests;

/// <summary>
/// «ОСТАТКИ И ОБОРОТЫ» – ТОЛЬКО ЗНАЧЕНИЯ, ИСПОЛЬЗОВАННЫЕ СУБЪЕКТОМ (тест 106, решение пользователя,
/// 01.10.2026). При снятой галочке «Не показывать строки и столбцы с нулевыми значениями» строки
/// заводились по общему словарю характеристики – в отчёт субъекта попадали названия чужих объектов
/// и вовсе не использованные. Теперь – значения из движений субъекта отчёта за всё время: выбывшее
/// у него остаётся строкой с нулями, чужое и неиспользованное не показывается ни в каком случае.
/// </summary>
public sealed class BalanceReportUsedValuesTests : IDisposable
{
    private readonly TestBase _db;

    public BalanceReportUsedValuesTests()
    {
        _db = new TestBase();
        AppClock.UseSystemTime = true;
    }

    public void Dispose() => _db.Dispose();

    private static readonly IReadOnlyList<PhaseValueData> NoValues = Array.Empty<PhaseValueData>();

    private sealed class Dialog : IDialogService
    {
        public void ShowMessage(string message, string title = "AL") { }
        public void ShowError(string message, string title = "Ошибка") { }
        public bool Confirm(string message, string title = "Подтверждение") => true;
        public string? Prompt(string message, string title = "AL", string initial = "") => null;
    }

    private sealed class Shell : IShellHost
    {
        public object? OverlayContent => null;
        public bool IsModalActive => false;
        public int ModalGeneration => 0;
        public bool IsMenuBlocked => false;
        public bool? ShowModal(object content, bool blocksMenu = true) => true;
        public void CloseModal(bool? result) { }
        public void CloseAllModals() { }
    }

    private int CatalogRef(string name)
        => _db.Repo.FindId("Справочник объектов", "Название", name) is { } id
            ? Convert.ToInt32(id)
            : _db.Repo.InsertReturningId("Справочник объектов", new Dictionary<string, object?> { ["Название"] = name });

    private int Add(int subject, string name, DateTime moment, int qty)
    {
        _db.Repo.AddObjectsWithMerge(subject, null, moment,
            new[] { new ObjectAddData(CatalogRef(name), moment, qty, null, null) }, NoValues, NoValues);
        return _db.Repo.GetObjectsInfo(_db.LiveObjectIds()).Where(i => i.Name.Trim() == name).Max(i => i.Id);
    }

    [Fact]
    public void Строки_только_по_значениям_субъекта()
    {
        var other = _db.AddSubject("Иван", own: true);
        Add(_db.Me, "Болт", new DateTime(2025, 2, 1), 5);
        var nut = Add(_db.Me, "Гайка", new DateTime(2025, 2, 2), 3);
        // Гайка выбыла у субъекта – использована, строка с нулями остаётся.
        _db.Repo.DeleteObjectParts(new[] { new MergePartInput(nut, true, null, null, null) },
            new DateTime(2025, 2, 3), new DateTime(2025, 2, 3), null, NoValues, NoValues);
        Add(other, "Шайба", new DateTime(2025, 2, 4), 7);   // чужое
        CatalogRef("Шуруп");                                   // ни у кого

        var report = new BalanceReportViewModel(_db.Repo, new Shell(), new Dialog(),
            new BalanceReportParams(new List<int>(), new DateTime(2025, 1, 1), new DateTime(2025, 12, 31),
                UseQty: true, UseMass: false, UseSum: false,
                UseOpening: true, UseTurnover: true, UseClosing: true,
                TurnoverNet: false, ShowIncome: true, ShowExpense: true,
                new List<CharacteristicKey>
                {
                    new("Субъект", "Имя", new List<string> { "Я сам" }),
                    new("Объект", "Название")
                },
                HideZeroRows: false,
                FilterPlanned: CurrentObjectsViewModel.PlannedActual,
                TreeAllExpanded: true));

        var labels = report.Rows.Select(r => r.Label.Trim()).ToList();
        Assert.Contains("Я сам", labels);
        Assert.Contains("Болт", labels);
        Assert.Contains("Гайка", labels);
        Assert.DoesNotContain("Шайба", labels);
        Assert.DoesNotContain("Шуруп", labels);
        Assert.DoesNotContain("Иван", labels);
    }
    [Fact]
    public void Исключённые_значения_не_попадают_в_отчёт()
    {
        var other = _db.AddSubject("Иван", own: true);
        Add(_db.Me, "Болт", new DateTime(2025, 2, 1), 5);
        var nut = Add(_db.Me, "Гайка", new DateTime(2025, 2, 2), 3);
        // Гайка выбыла у субъекта – использована, строка с нулями остаётся.
        _db.Repo.DeleteObjectParts(new[] { new MergePartInput(nut, true, null, null, null) },
            new DateTime(2025, 2, 3), new DateTime(2025, 2, 3), null, NoValues, NoValues);
        Add(other, "Шайба", new DateTime(2025, 2, 4), 7);   // чужое
        CatalogRef("Шуруп");                                   // ни у кого

        var report = new BalanceReportViewModel(_db.Repo, new Shell(), new Dialog(),
            new BalanceReportParams(new List<int>(), new DateTime(2025, 1, 1), new DateTime(2025, 12, 31),
                UseQty: true, UseMass: false, UseSum: false,
                UseOpening: true, UseTurnover: true, UseClosing: true,
                TurnoverNet: false, ShowIncome: true, ShowExpense: true,
                new List<CharacteristicKey>
                {
                    new("Субъект", "Имя", new List<string> { "Я сам" }),
                    new("Объект", "Название", new[] { "Гайка" }, FilterNegated: true)
                },
                HideZeroRows: false,
                FilterPlanned: CurrentObjectsViewModel.PlannedActual,
                TreeAllExpanded: true));

        var labels = report.Rows.Select(r => r.Label.Trim()).ToList();
        Assert.Contains("Я сам", labels);
        Assert.Contains("Болт", labels);
        Assert.DoesNotContain("Гайка", labels);
        Assert.DoesNotContain("Шайба", labels);
        Assert.DoesNotContain("Шуруп", labels);
        Assert.DoesNotContain("Иван", labels);
    }
    // Неравенство должно менять расчёт, включая итоги перекрёстного отчёта.
    [Theory]
    [InlineData(false, false, false, 3)]
    [InlineData(false, true, false, 12)]
    [InlineData(true, false, false, 3)]
    [InlineData(true, true, false, 12)]
    [InlineData(false, false, true, 8)]
    [InlineData(false, true, true, 7)]
    [InlineData(true, false, true, 8)]
    [InlineData(true, true, true, 7)]
    public void Условие_в_строках_и_столбцах_меняет_остаток_и_оборот(
        bool columns, bool negated, bool multiple, int expected)
    {
        var moment = new DateTime(2025, 2, 1);
        Add(_db.Me, "Гайка", moment, 3);
        Add(_db.Me, "Болт", moment, 5);
        Add(_db.Me, "Шайба", moment, 7);
        var filter = new CharacteristicKey("Объект", "Название",
            multiple ? new[] { "Гайка", "Болт" } : new[] { "Гайка" },
            FilterNegated: negated);
        var rows = new List<CharacteristicKey> {
            new("Субъект", "Имя", new[] { "Я сам" }) };
        if (!columns) rows.Add(filter);
        var report = new BalanceReportViewModel(_db.Repo, new Shell(), new Dialog(),
            new BalanceReportParams(new List<int>(), moment.AddDays(-1), moment.AddDays(1),
                UseQty: true, UseMass: false, UseSum: false,
                UseOpening: true, UseTurnover: true, UseClosing: true,
                TurnoverNet: false, ShowIncome: true, ShowExpense: true, rows,
                HideZeroRows: false,
                FilterPlanned: CurrentObjectsViewModel.PlannedActual,
                TreeAllExpanded: true,
                ColumnHierarchy: columns ? new[] { filter } : null));
        var subject = report.Rows.Single(r => r.Label.Trim() == "Я сам");
        foreach (var suffix in new[] { "close_qty", "turnin_qty" })
        {
            var total = subject.Cells.Where(c => c.Key.EndsWith(suffix, StringComparison.Ordinal))
                .Sum(c => decimal.TryParse(c.Value.Replace(" ", "").Replace("\u00a0", ""),
                    System.Globalization.NumberStyles.Number,
                    System.Globalization.CultureInfo.CurrentCulture, out var n) ? n : 0m);
            Assert.Equal((decimal)expected, total);
        }
    }
}
