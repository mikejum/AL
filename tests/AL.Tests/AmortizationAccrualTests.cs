using System.Data.OleDb;
using AL.Data;
using AL.Services;
using AL.ViewModels;
using Xunit;
using Xunit.Abstractions;

namespace AL.Tests;

/// <summary>
/// АМОРТИЗАЦИЯ ОРУДИЯ ЗА ПЕРИОД (тест 109, решения пользователя, 01.10.2026): счёт (ComputeAmortization) и распределение
/// Рв между предметами (AmortizationRules) – ими пользуется «Выполнить работу». Окна «Начислить амортизацию» удалены (решение
/// пользователя, 10.10.2026) вместе с их тестами.
/// </summary>
[Collection("Настройки программы")]
public sealed class AmortizationAccrualTests : IDisposable
{
    private readonly TestBase _db;
    private readonly ITestOutputHelper _out;
    private readonly bool _wasReserve = UserSettings.Current.ReserveEnabled;
    private readonly bool _wasAutoPrice = UserSettings.Current.AutoPrice;
    private readonly string _wasCurrency = UserSettings.Current.MainCurrency;

    public AmortizationAccrualTests(ITestOutputHelper output)
    {
        _db = new TestBase();
        _out = output;
        AppClock.UseSystemTime = true;
        UserSettings.Current.ReserveEnabled = true;
        UserSettings.Current.AutoPrice = false;
        UserSettings.Current.MainCurrency = "Рубли";
    }

    public void Dispose()
    {
        UserSettings.Current.ReserveEnabled = _wasReserve;
        UserSettings.Current.AutoPrice = _wasAutoPrice;
        UserSettings.Current.MainCurrency = _wasCurrency;
        _db.Dispose();
    }

    private static readonly IReadOnlyList<PhaseValueData> NoValues = Array.Empty<PhaseValueData>();

    private sealed class Dialog : IDialogService
    {
        public List<string> Messages { get; } = new();
        public void ShowMessage(string message, string title = "AL") => Messages.Add(message);
        public void ShowError(string message, string title = "Ошибка") => Messages.Add(message);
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

    private void SetPrice(string name, decimal price, DateTime moment)
    {
        using (var conn = new OleDbConnection(_db.ConnectionString))
        {
            conn.Open();
            using var cmd = new OleDbCommand(
                $"UPDATE [{PriceCatalog.OwnerTable}] SET [{PriceCatalog.Price}] = ? WHERE [ID] = ?", conn);
            cmd.Parameters.Add("?", OleDbType.Currency).Value = price;
            cmd.Parameters.Add("?", OleDbType.Integer).Value = CatalogRef(name);
            cmd.ExecuteNonQuery();
        }

        _db.Repo.ArchivePrice(name, price, FactorValues.Empty, moment);
    }

    private int Add(string name, DateTime moment, int qty)
    {
        _db.Repo.AddObjectsWithMerge(_db.Me, null, moment,
            new[] { new ObjectAddData(CatalogRef(name), moment, qty, null, null) }, NoValues, NoValues);
        return _db.Repo.GetObjectsInfo(_db.LiveObjectIds()).Where(i => i.Name.Trim() == name && !i.Planned).Max(i => i.Id);
    }

    private void DeleteLater(int id, int? qty, DateTime registered, DateTime term)
        => _db.Repo.DeleteObjectParts(new[] { new MergePartInput(id, qty is null, qty, null, null) },
            registered, term, null, NoValues, NoValues);

    private List<MergeObjectInfo> Live(string name)
        => _db.Repo.GetObjectsInfo(_db.LiveObjectIds()).Where(i => i.Name.Trim() == name && !i.Planned).ToList();

    private static readonly DateTime Arrival = new(2025, 1, 1);
    private static readonly DateTime Due = new(2026, 1, 1);
    private static readonly DateTime From = new(2025, 3, 1);
    private static readonly DateTime To = new(2025, 3, 31, 23, 59, 0);

    private static double W(DateTime at) => (at - Arrival).TotalSeconds / (Due - Arrival).TotalSeconds;

    [Fact]
    public void Распределение_по_названиям_и_измерителю()
    {
        var shares = AmortizationRules.Distribute(12d, new List<(string, double)>
        {
            ("Стол", 1), ("Стул", 1), ("Стул", 3), ("Доска", 0)
        });
        Assert.Equal(new[] { 4d, 1d, 3d, 4d }, shares);
    }
}
