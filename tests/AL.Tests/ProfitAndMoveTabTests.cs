using AL.Data;
using AL.ViewModels;
using Xunit;

namespace AL.Tests;

/// <summary>
/// ТЕСТ 228 (решения пользователя, 11.10.2026): а) «Остатки и обороты» – числовое поле «Прибыль/Убыток» = прирост Труда за
/// промежуток (Труд на конец минус на начало), только обороты, в остатках – крестик; своя единица времени. б) Перетаскивание на
/// ярлык места при «Принудительном расчёте трудовой стоимости» открывает окно «Переместить» – курсор на «Работе выполнена», мигание.
/// </summary>
[Collection("Настройки программы")]
public sealed class ProfitAndMoveTabTests : IDisposable
{
    private readonly TestBase _db = new();

    public void Dispose() => _db.Dispose();

    private static readonly IReadOnlyList<PhaseValueData> NoValues = Array.Empty<PhaseValueData>();

    private int CatalogRef(string name)
        => _db.Repo.FindId("Справочник объектов", "Название", name) is { } id
            ? Convert.ToInt32(id)
            : _db.Repo.InsertReturningId("Справочник объектов", new Dictionary<string, object?> { ["Название"] = name });

    private void Add(string name, DateTime at, double work)
        => _db.Repo.AddObjectsWithMerge(_db.Me, null, at, new[] { new ObjectAddData(CatalogRef(name), at, 1, null, null, work) },
            NoValues, NoValues);

    private Dictionary<string, Dictionary<string, string>> Report(DateTime from, DateTime to, MeasureUnit? unit = null)
    {
        var result = new Dictionary<string, Dictionary<string, string>>();
        UiThread.Run(() =>
        {
            var report = new BalanceReportViewModel(_db.Repo, new MainHost.ShellStub(), new MainHost.DialogStub(),
                new BalanceReportParams(new List<int>(), from, to,
                    UseQty: false, UseMass: false, UseSum: false,
                    UseOpening: true, UseTurnover: true, UseClosing: true,
                    TurnoverNet: true, ShowIncome: true, ShowExpense: true,
                    new[] { new CharacteristicKey("Объект", "Название") }, FilterPlanned: CurrentObjectsViewModel.PlannedActual,
                    UseWorkTime: true, UseProfit: true, ProfitUnit: unit));
            foreach (var r in report.Rows)
            {
                result[r.Label.Trim()] = r.Cells.ToDictionary(c => c.Key, c => c.Value.Trim());
            }
        });
        return result;
    }

    [Fact]
    public void а_Прибыль_прирост_Труда_за_период_в_остатках_крестик()
    {
        var t0 = new DateTime(2026, 1, 1, 10, 0, 0);
        Add("Стол", t0, 2d);                 // до периода: Труд 2
        Add("Шкаф", t0.AddDays(10), 3d);     // в периоде: Труд 3

        var rows = Report(t0.AddDays(5), t0.AddDays(20));
        var table = rows["Стол"];
        Assert.Equal("×", table["open_profit"]);
        Assert.Equal("×", table["close_profit"]);
        Assert.Equal(0m, decimal.Parse(table["turn_profit"] is { Length: > 0 } s ? s : "0"));   // Труд стола не менялся

        var wardrobe = rows["Шкаф"];
        Assert.Equal(3m, decimal.Parse(wardrobe["turn_profit"]));   // 3 на конец минус 0 на начало

        // В минутах – ×60.
        var minute = _db.Repo.GetMeasureUnits().Single(u => u.Measure == Measures.Time && u.Name == "минута");
        var inMinutes = Report(t0.AddDays(5), t0.AddDays(20), minute);
        Assert.Equal(180m, decimal.Parse(inMinutes["Шкаф"]["turn_profit"].Replace(" ", string.Empty).Replace(" ", string.Empty)));
    }

    [Fact]
    public void б_Перетаскивание_на_ярлык_при_принудительном_расчёте_открывает_окно()
    {
        var n = DateTime.Now.AddMinutes(-30);
        var m = new DateTime(n.Year, n.Month, n.Day, n.Hour, n.Minute, 0);
        _db.Repo.StageDefaultPlace("Склад");
        Add("Гвоздь", m, 0d);
        _db.Repo.StageDefaultPlace(null);
        var nail = _db.LiveObjectIds().Single();

        var was = AL.Services.UserSettings.Current.ForceCostCalculation;
        var wasShow = AL.Services.UserSettings.Current.ShowWorkTime;
        AL.Services.UserSettings.Current.ForceCostCalculation = true;
        AL.Services.UserSettings.Current.ShowWorkTime = true;
        FieldFocus.Target? asked = null;
        void Catch(FieldFocus.Target t) => asked = t;
        FieldFocus.Requested += Catch;
        try
        {
            using var host = new MainHost(_db);
            UiThread.Run(() =>
            {
                var main = host.Main;
                var chooser = (ObjectChooserViewModel)((OperationsViewModel)main.Nodes[0]).Objects;
                main.Navigate(chooser.Entries[0].Target);
                chooser.SelectNumber(1);
                var current = Assert.IsAssignableFrom<CurrentObjectsViewModel>(main.SelectedContent);
                current.Activate();
                current.MoveToPlace(new[] { nail }, string.Empty);
            });

            // Окно открыто, объект не перемещён (окно закрыто «Назад»), курсор – на «Работе выполнена» с миганием.
            var editor = Assert.IsType<ModifyOperationViewModel>(Assert.Single(host.Shell.Contents));
            Assert.Equal("Переместить", editor.CommitText);
            Assert.Equal("Основное", editor.AfterRows.Single().CatalogProps.First().Value);
            Assert.NotNull(asked);
            Assert.True(asked!.Flash);
            Assert.Same(editor.Labour.Field, asked.Field);
            Assert.Equal("Склад", _db.Repo.GetObjectPlaces(new[] { nail })[nail]);
        }
        finally
        {
            FieldFocus.Requested -= Catch;
            AL.Services.UserSettings.Current.ForceCostCalculation = was;
            AL.Services.UserSettings.Current.ShowWorkTime = wasShow;
        }
    }
}
