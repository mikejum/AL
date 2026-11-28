using AL.Data;
using Xunit;

namespace AL.Tests;

/// <summary>
/// ТЕСТ 127 (решение пользователя, 02.10.2026). «Рз» в отчётной иерархии – те же значения, что у
/// отбора «Рз»: «Свободно», «Зарезервировано обязательством», «Зарезервировано необязательством»
/// (прежде только «Свободно» и «Зарезервировано»). Значение строки – по виду основания резерва
/// (у вещи – по её второй половине, у основания – по нему самому). Прежний отбор сохранённого
/// отчёта по «Зарезервировано» означает оба вида. С 07.10.2026 «Зарезервировано» есть и в словаре (решение пользователя):
/// выбранное допкритерием, оно отбирает оба вида и висячую ссылку.
/// </summary>
[Collection("Настройки программы")]
public sealed class ReserveHierarchyValuesTests : IDisposable
{
    private readonly TestBase _db;
    private readonly DateTime _t0 = new(2026, 1, 1, 10, 0, 0);
    private int _step;
    private readonly bool _wasReserve = AL.Services.UserSettings.Current.ReserveEnabled;

    public ReserveHierarchyValuesTests()
    {
        _db = new TestBase();
        AL.Services.UserSettings.Current.ReserveEnabled = true;
    }

    public void Dispose()
    {
        AL.Services.UserSettings.Current.ReserveEnabled = _wasReserve;
        _db.Dispose();
    }

    private DateTime Moment() => _t0.AddMinutes(++_step);

    private static readonly IReadOnlyList<PhaseValueData> NoValues = Array.Empty<PhaseValueData>();

    private int CatalogRef(string name)
        => _db.Repo.FindId("Справочник объектов", "Название", name) is { } id
            ? Convert.ToInt32(id)
            : _db.Repo.InsertReturningId("Справочник объектов", new Dictionary<string, object?> { ["Название"] = name });

    private int Add(string name, int qty)
    {
        var moment = Moment();
        _db.Repo.AddObjectsWithMerge(_db.Me, null, moment,
            new[] { new ObjectAddData(CatalogRef(name), moment, qty, null, null) }, NoValues, NoValues);
        return _db.Repo.FindCurrentObjectsByName(_db.Me, name).Max();
    }

    [Fact]
    public void Рз_в_иерархии_по_виду_основания()
    {
        // С 07.10.2026 в словаре и «Зарезервировано» (любым основанием) – последним, как в отборе «Рз».
        Assert.Equal(new[] { ObjectReserve.FreeWord, ObjectReserve.ObligationWord, ObjectReserve.NonObligationWord, ObjectReserve.HeldWord },
            ObjectReserve.Values);

        var mate = _db.AddSubject("Иван", own: true);
        var brick = Add("Кирпич", 10);
        var board = Add("Доска", 5);
        Add("Гвоздь", 7);

        var side = new ExchangeSideInput(Moment(), _t0.AddDays(5), null, NoValues, NoValues, NoValues);
        _db.Repo.ExchangePlanned(_db.Me, mate, new[] { new MergePartInput(brick, true, null, null, null) },
            Array.Empty<MergePartInput>(), side, side, operationNumber: 11);
        _db.Repo.DeleteObjectParts(new[] { new MergePartInput(board, true, null, null, null) },
            Moment(), _t0.AddDays(7), null, NoValues, NoValues);

        var byName = new CharacteristicKey("Объект", "Название");
        var reserve = new CharacteristicKey("Объект", ObjectReserve.ShortName);
        var data = _db.Repo.GetBalanceData(new[] { _db.Me }, _t0.AddDays(30), new[] { byName, reserve }, planned: null);
        var pairs = data.Rows.Cast<System.Data.DataRow>()
            .Select(r => (Name: r[CharacteristicKey.ColumnKey("Объект", "Название")]?.ToString(),
                Rz: r[CharacteristicKey.ColumnKey("Объект", ObjectReserve.ShortName)]?.ToString()))
            .Distinct().OrderBy(p => p.Name).ThenBy(p => p.Rz).ToList();

        Assert.Contains(("Гвоздь", ObjectReserve.FreeWord), pairs);
        Assert.Contains(("Кирпич", ObjectReserve.ObligationWord), pairs);
        Assert.Contains(("Доска", ObjectReserve.NonObligationWord), pairs);
        Assert.DoesNotContain(pairs, p => p.Rz == ObjectReserve.HeldWord);
    }

    [Fact]
    public void Прежний_отбор_Зарезервировано_означает_оба_вида()
        => UiThread.Run(() =>
        {
            var p = new AL.ViewModels.BalanceReportParams(new List<int>(), null, _t0,
                UseQty: true, UseMass: false, UseSum: false,
                UseOpening: false, UseTurnover: false, UseClosing: true,
                TurnoverNet: true, ShowIncome: true, ShowExpense: true,
                new[] { new CharacteristicKey("Объект", ObjectReserve.ShortName, new[] { ObjectReserve.HeldWord }) });
            var vm = new AL.ViewModels.BalanceReportViewModel(_db.Repo, new NoShell(), new NoDialog(), p);
            var values = vm.Params.Hierarchy[0].FilterValues!;
            Assert.Contains(ObjectReserve.ObligationWord, values);
            Assert.Contains(ObjectReserve.NonObligationWord, values);
            Assert.Contains(ObjectReserve.HeldWord, values);   // им же зовётся висячая ссылка (07.10.2026)
        });

    private sealed class NoDialog : AL.Services.IDialogService
    {
        public void ShowMessage(string message, string title = "AL") { }
        public void ShowError(string message, string title = "Ошибка") { }
        public bool Confirm(string message, string title = "Подтверждение") => true;
        public string? Prompt(string message, string title = "AL", string initial = "") => null;
    }

    private sealed class NoShell : AL.Services.IShellHost
    {
        public object? OverlayContent => null;
        public bool IsModalActive => false;
        public int ModalGeneration => 0;
        public bool IsMenuBlocked => false;
        public bool? ShowModal(object content, bool blocksMenu = true) => true;
        public void CloseModal(bool? result) { }
        public void CloseAllModals() { }
    }
}
