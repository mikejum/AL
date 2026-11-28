using System.Data;
using System.Globalization;
using System.IO;
using AL.Data;
using AL.Services;
using AL.ViewModels;
using Xunit;
using Xunit.Abstractions;

namespace AL.Tests;

/// <summary>
/// ТЕСТ 195 (решения пользователя, 09.10.2026):
/// а) «Остатки и обороты» – одно поле «Трудовое время» (Труд; 10.10.2026, прежде – «Ов» и «Амортизация»): у орудий – минус,
///    у предмета – плюс, сумма воздействия – ноль;
/// б) отбор «Фт» «Кроме субъектных и денежных» (код 97) – ни людей, ни денег;
/// в) «Потребить» деньги не принимает: отбор окна и страховка в базе;
/// г) правое меню – отчёты окна выбора отделены чертой от действий.
/// </summary>
[Collection("Настройки программы")]
public sealed class AmortSpentConsumeMoneyTests : IDisposable
{
    private readonly TestBase _db = new();
    private readonly ITestOutputHelper _out;

    public AmortSpentConsumeMoneyTests(ITestOutputHelper output)
    {
        _out = output;
        _db.Repo.EnsureSelfSubjectObject();
    }

    public void Dispose() => _db.Dispose();

    private static readonly IReadOnlyList<PhaseValueData> NoValues = Array.Empty<PhaseValueData>();
    private static readonly DateTime M = new(2026, 1, 1, 10, 0, 0);

    private void Add(string name, int? qty, decimal? sum = null)
    {
        var id = _db.Repo.FindId("Справочник объектов", "Название", name) is { } f
            ? Convert.ToInt32(f)
            : _db.Repo.InsertReturningId("Справочник объектов", new Dictionary<string, object?> { ["Название"] = name });
        _db.Repo.AddObjectsWithMerge(_db.Me, null, M, new[] { new ObjectAddData(id, M, qty, null, sum) }, NoValues, NoValues);
    }

    private MergeObjectInfo One(string name)
        => _db.Repo.GetObjectsInfo(_db.LiveObjectIds()).Single(i => i.Name.Trim() == name);

    private static decimal Number(IReadOnlyDictionary<string, string> cells, string key)
        => string.IsNullOrWhiteSpace(cells[key]) ? 0m
            : decimal.Parse(cells[key].Replace(" ", string.Empty).Replace(" ", string.Empty), CultureInfo.CurrentCulture);

    [Fact]
    public void а_Труд_в_отчёте_орудия_минус_предмет_плюс()
        => UiThread.Run(() =>
        {
            Add("Молоток", 1);
            Add("Стул", 1);
            var at = M.AddHours(1);
            using (TestBase.Reserve(false))
            {
                _db.Repo.PerformWork(new WorkDoneInput(_db.Me,
                        new[] { new WorkToolInput(One("Молоток").Id, 2d), new WorkToolInput(One("Я сам").Id, 3d) },
                        new[] { One("Стул").Id }, Array.Empty<WorkPayment>(), new ExchangeSideInput(at, at, null, NoValues, NoValues, NoValues), at),
                    new[] { 5d });
            }

            var report = new BalanceReportViewModel(_db.Repo, new MainHost.ShellStub(), new MainHost.DialogStub(),
                new BalanceReportParams(new List<int>(), M.AddDays(-1), AppClock.Now.AddDays(1),   // «Я сам» заведён сейчас
                    UseQty: false, UseMass: false, UseSum: false,
                    UseOpening: true, UseTurnover: true, UseClosing: true,
                    TurnoverNet: true, ShowIncome: true, ShowExpense: true,
                    new List<CharacteristicKey> { new("Объект", "Название") },
                    FilterPlanned: CurrentObjectsViewModel.PlannedActual, TreeAllExpanded: true,
                    UseWorkTime: true));
            foreach (var r in report.Rows)
            {
                _out.WriteLine($"[{r.Label}] " + string.Join(" ", r.Cells.OrderBy(c => c.Key).Select(c => $"{c.Key}={c.Value}")));
            }

            var hammer = report.Rows.Single(r => r.Label.Trim() == "Молоток").Cells;
            var self = report.Rows.Single(r => r.Label.Trim() == "Я сам").Cells;
            var chair = report.Rows.Single(r => r.Label.Trim() == "Стул").Cells;
            Assert.Equal(-2m, Number(hammer, "close_work"));
            Assert.Equal(-3m, Number(self, "close_work"));
            Assert.Equal(5m, Number(chair, "close_work"));
            Assert.Equal(Number(hammer, "close_work"), Number(hammer, "open_work") + Number(hammer, "turn_work"));
        });

    [Fact]
    public void б_Отбор_кроме_субъектных_и_денежных()
    {
        Add("Рубли", null, 100m);
        _db.Repo.SetObjectCurrency("Рубли", "Рубли");
        Add("Хлеб", 2);

        var vm = ObjectListTestFactory.All(_db.Repo, new MainHost.StateStub { CurrentSubjectId = _db.Me },
            new MainHost.DialogStub(), new MainHost.ShellStub());
        Assert.Contains(vm.ObjectTypeChoices, c => c.Value == Measures.ExceptSubjectMoneyCode);
        vm.FilterObjectType = Measures.ExceptSubjectMoneyCode;
        vm.Activate();
        var names = vm.View!.Cast<DataRowView>().Select(r => r["Название"]?.ToString()?.Trim()).ToList();
        _out.WriteLine(string.Join(", ", names));
        Assert.Contains("Хлеб", names);
        Assert.DoesNotContain("Рубли", names);
        Assert.DoesNotContain("Я сам", names);
    }

    [Fact]
    public void в_Потребить_деньги_нельзя()
    {
        Add("Рубли", null, 100m);
        _db.Repo.SetObjectCurrency("Рубли", "Рубли");
        Add("Хлеб", 2);

        var vm = new ConsumeObjectsViewModel(_db.Repo, new MainHost.StateStub { CurrentSubjectId = _db.Me },
            new MainHost.DialogStub(), new MainHost.ShellStub());
        vm.Activate();
        var names = vm.View!.Cast<DataRowView>().Select(r => r["Название"]?.ToString()?.Trim()).ToList();
        Assert.Contains("Хлеб", names);
        Assert.DoesNotContain("Рубли", names);

        var money = One("Рубли").Id;
        var ex = Assert.Throws<InvalidOperationException>(() => _db.Repo.ConsumeObjects(_db.Me,
            new[] { new MergePartInput(money, true, null, null, null) }, M.AddHours(1), M.AddHours(1), null, NoValues, NoValues));
        Assert.Contains("Деньги потребить нельзя", ex.Message);
        Assert.Equal(100m, One("Рубли").Sum);
    }

    [Fact]
    public void г_В_правом_меню_отчёты_отделены_чертой()
    {
        // Меню строится по главному окну, которое тест не поднимает: правило закреплено исходником.
        var dir = AppContext.BaseDirectory;
        while (dir is not null && !File.Exists(Path.Combine(dir, "src", "AL", "Views", "RowDropMenu.cs")))
        {
            dir = Path.GetDirectoryName(dir);
        }

        Assert.NotNull(dir);
        var src = File.ReadAllText(Path.Combine(dir!, "src", "AL", "Views", "RowDropMenu.cs"));
        Assert.Contains("report != isReport", src);
        Assert.Contains(".Report ?? false", src);
    }
}
