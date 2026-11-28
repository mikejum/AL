using System.Data;
using AL.Data;
using AL.Services;
using AL.ViewModels;
using Xunit;
using Xunit.Abstractions;

namespace AL.Tests;

/// <summary>
/// ТЕСТ 486 (ошибки пользователя, 26.10.2026): составной отчёт «Поступление: источники» – «Добавлено субъектом» (Тип (Преобразование) =
/// Создание и № ≠ «22. Получить», уровень «Название») и «Получено от поставщиков» (Отправители: Имя ≠ [пусто], уровень «Отправители: Имя»);
/// оба – «Стоимость», «Останавливать обход после забора данных». У «Я сам» показатель «Добавлено субъектом» выходил дважды, у денежного
/// объекта отчёт был пуст.
/// </summary>
[Collection("Настройки программы")]
public sealed class TracePostingSourcesTests : IDisposable
{
    private readonly TestBase _db = new();
    private readonly ITestOutputHelper _out;
    private static readonly DateTime T0 = new(2026, 5, 1, 10, 0, 0);
    private static readonly IReadOnlyList<PhaseValueData> NoValues = Array.Empty<PhaseValueData>();

    public TracePostingSourcesTests(ITestOutputHelper output)
    {
        _out = output;
        UserSettings.Current.SavedTraceReports.Clear();
        UserSettings.Current.ChosenTraceReport = null;
        TraceReportStore.Reload();
        _db.Repo.EnsureSelfSubjectObject();
    }

    public void Dispose()
    {
        UserSettings.Current.SavedTraceReports.Clear();
        UserSettings.Current.ChosenTraceReport = null;
        TraceReportStore.Reload();
        _db.Dispose();
    }

    private int CatalogRef(string name)
        => _db.Repo.FindId("Справочник объектов", "Название", name) is { } id
            ? Convert.ToInt32(id)
            : _db.Repo.InsertReturningId("Справочник объектов", new Dictionary<string, object?> { ["Название"] = name });

    private int Live(string name)
        => _db.Repo.GetObjectsInfo(_db.LiveObjectIds()).Where(i => i.Name.Trim() == name && !i.Planned).Max(i => i.Id);

    private static SavedTraceReport Part(string name, SavedTraceCondition[] conditions, SavedTraceField level) => new()
    {
        Name = name,
        Rows = new() { new SavedTraceRow { Name = "Строка 1", Conditions = conditions.ToList(), Levels = new() { level } } },
        HeapMode = 1, UseQuantity = false, UseMass = false, UseCost = true, ReportStandard = string.Empty, ShareMode = 0, ViewMode = 2, ShowTotal = true,
        HideZeros = true, HideEmptyBranches = true, StopAfterTake = true,
        DetailFields = new() { level },
        Hidden = true,
    };

    private void SaveReports()
    {
        TraceReportStore.Save(Part("Получено от поставщиков",
            new[] { new SavedTraceCondition { Section = "Отправители (приход)", Field = "Имя", Values = new() { "[пусто]" }, Negated = true } },
            new SavedTraceField { Section = "Отправители (приход)", Field = "Имя" }));
        TraceReportStore.Save(Part("Добавлено субъектом",
            new[]
            {
                new SavedTraceCondition { Section = "Операции", Field = "Тип (Преобразование)", Values = new() { "Принять" } },
                new SavedTraceCondition { Section = "Операции", Field = "№", Values = new() { "22. Получить" }, Negated = true },
            },
            new SavedTraceField { Section = "Объекты", Field = "Название" }));
        TraceReportStore.Save(new SavedTraceReport
        {
            Name = "Поступление: источники", Composite = true,
            Parts = new()
            {
                new SavedTracePart { Report = "Добавлено субъектом", Indicator = "Добавлено субъектом" },
                new SavedTracePart { Report = "Получено от поставщиков", Indicator = "Доли поставщиков в объекте" },
            },
        });
    }

    private List<string> Run(string report, int root, string rootName)
    {
        var result = new List<string>();
        UiThread.Run(() =>
        {
            var shell = new MainHost.ShellStub();
            var run = new TraceSetupViewModel(_db.Repo, new MainHost.StateStub(), new MainHost.DialogStub(), shell, root, rootName,
                TraceReportStore.Find(report));
            run.ShowCommand.Execute(null);
            if (run.ResultView is { } view)
            {
                // Второй столбец – «Стоимость» (единственный измеритель отчёта), если он показан.
                var cost = view.Table!.Columns.Cast<DataColumn>().Skip(1).FirstOrDefault(c => !c.ColumnName.StartsWith("__", StringComparison.Ordinal));
                result.AddRange(view.Cast<DataRowView>().Select(r => $"{r[0].ToString()!.Trim()}|{(cost is null ? "" : r[cost.ColumnName])}".Replace('\u00A0', ' ').Replace('\u202F', ' ')));
            }
        });
        _out.WriteLine($"{report} / {rootName}: " + string.Join("; ", result));
        return result;
    }

    [Fact]
    public void Тест486_Поступление_источники()
    {
        SaveReports();
        var me = Live("Я сам");
        _db.Repo.SetNamePrice(CatalogRef("Я сам"), 3000m, T0);

        CatalogRef("Баксы");
        _db.Repo.SetObjectCurrency("Баксы", "Доллары");
        _db.Repo.SetNamePrice(CatalogRef("Баксы"), 90m, T0);
        _db.Repo.AddObjectsWithMerge(_db.Me, null, T0.AddHours(1),
            new[] { new ObjectAddData(CatalogRef("Баксы"), T0.AddHours(1), null, null, 100m) }, NoValues, NoValues);
        var bucks = Live("Баксы");

        Run("Добавлено субъектом", me, "Я сам");
        Run("Получено от поставщиков", me, "Я сам");
        var self = Run("Поступление: источники", me, "Я сам");
        Run("Добавлено субъектом", bucks, "Баксы");
        Run("Получено от поставщиков", bucks, "Баксы");
        var money = Run("Поступление: источники", bucks, "Баксы");

        // «Я сам» – только добавлен: человек частей не имеет, «[Определить невозможно]» у него нет.
        Assert.Equal(new[] { "Добавлено субъектом|3 000,00", "Я сам|3 000,00", "Итого|3 000,00" }, self);
        // Денежный объект – стоимостью по номиналу: 100 долларов по 90.
        Assert.Equal(new[] { "Добавлено субъектом|9 000,00", "Баксы|9 000,00", "Итого|9 000,00" }, money);

        // Неизвестный состав сохраняет пометку в сети; табличный итог содержит только определимые источники.
        var t = T0.AddHours(2);
        _db.Repo.SetNamePrice(CatalogRef("Шкаф"), 500m, T0);
        _db.Repo.AddObjectsWithMerge(_db.Me, null, t,
            new[] { new ObjectAddData(CatalogRef("Шкаф"), t, 1, null, null, Traits: new ObjectTraitValues(1, 2, 2)) }, NoValues, NoValues);
        var cupboard = Run("Поступление: источники", Live("Шкаф"), "Шкаф");
        Assert.Equal(new[] { "Добавлено субъектом|500,00", "Шкаф|500,00", "Итого|500,00" }, cupboard);
    }
}
