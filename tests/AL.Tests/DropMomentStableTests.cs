using System.ComponentModel;
using System.Data;
using AL.Data;
using AL.Services;
using AL.ViewModels;
using Xunit;
using Xunit.Abstractions;

namespace AL.Tests;

/// <summary>
/// ТЕСТ 74 (найдено пользователем, 22.09.2026). ПРИГОДНОСТЬ ОБЪЕКТА ДЛЯ ОПЕРАЦИИ НЕ ЗАВИСИТ ОТ
/// ТОГО, ЗАХОДИЛИ ЛИ НА ЭТОТ ПУНКТ МЕНЮ. Приём объекта (<c>AcceptsRow</c> – и зелёный ободок при
/// перетаскивании, и состав правого меню строк) сверял момент с ТЕКУЩИМ отбором окна-цели, а тот у
/// каждого окна свой: при открытии окно сдвигает отбор на «сейчас». Объект, созданный позже
/// последнего захода, непосещённые окна принимали, а посещённые – нет; пройдёшь по меню – набор
/// доступных пунктов менялся. Сверяться надо с УМОЛЧАНИЕМ окна: оно постоянно.
/// </summary>
public sealed class DropMomentStableTests : IDisposable
{
    private readonly TestBase _db;
    private readonly ITestOutputHelper _out;

    public DropMomentStableTests(ITestOutputHelper output)
    {
        _db = new TestBase();
        _out = output;
        AppClock.UseSystemTime = true;
    }

    public void Dispose() => _db.Dispose();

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

    private sealed class State : IAppState
    {
        public event PropertyChangedEventHandler? PropertyChanged { add { } remove { } }
        public string CurrentSubjectName { get; set; } = "Я сам";
        public int? CurrentSubjectId { get; set; }
        public int? LastCounterpartyId { get; set; }
        public string LastCounterpartyName { get; set; } = string.Empty;
        public bool IncludeFutureInReports { get; set; }
        public bool ShowServiceRecords { get; set; }
        public bool AutoPrice { get; set; }
        public bool SyncWithCounterparties { get; set; }
        public bool AutoLoadMail { get; set; }
        public string WriteOffMethod { get; set; } = "ФИФО";
        public bool CompositionForSingleUnit { get; set; }
        public bool CreatePacketFields { get; set; }
        public bool RenameConflictingObjects { get; set; }
        public bool ShowWorkTime { get; set; }
        public int TreeDepth { get; set; } = 10;
        public bool UseSystemTime { get; set; } = true;
        public bool UseCustomTime { get; set; }
        public DateTime CustomNow { get; set; }
        public string CustomNowText { get; set; } = string.Empty;
    }

    private readonly Dialog _dialog = new();
    private readonly Shell _shell = new();
    private IAppState NewState() => new State { CurrentSubjectId = _db.Me };

    private int CatalogRef(string name)
        => _db.Repo.FindId("Справочник объектов", "Название", name) is { } id
            ? Convert.ToInt32(id)
            : _db.Repo.InsertReturningId("Справочник объектов", new Dictionary<string, object?> { ["Название"] = name });

    /// <summary>Момент без долей секунды: Access хранит время до секунды.</summary>
    private static DateTime Now() { var n = DateTime.Now; return new DateTime(n.Year, n.Month, n.Day, n.Hour, n.Minute, n.Second); }

    /// <summary>Добавить объект «сейчас» (момент операции – системное время).</summary>
    private void Add(string name, int qty)
        => _db.Repo.AddObjectsWithMerge(_db.Me, null, Now(),
            new[] { new ObjectAddData(CatalogRef(name), Now(), qty, (double?)null, (decimal?)null) }, NoValues, NoValues);

    /// <summary>Строка объекта из «Все объекты» – ровно та, что тащат и по которой строится меню.</summary>
    private DataRowView RowOf(string name)
    {
        var all = ObjectListTestFactory.All(_db.Repo, NewState(), _dialog, _shell);
        all.Activate();
        Assert.NotNull(all.View);
        return all.View!.Cast<DataRowView>()
            .First(r => (r["Название"]?.ToString() ?? string.Empty).Trim() == name);
    }

    [Fact]
    public void Объект_созданный_после_захода_в_окно_принимается_так_же()
    {
        // Окно «Собрать» открывали ЧАСОМ РАНЬШЕ: заход выставил отбор на тот миг, и с тех пор он
        // не двигался (так и бывает при хождении по меню).
        var merge = new MergeObjectsViewModel(_db.Repo, NewState(), _dialog, _shell);
        merge.Activate();
        var hourAgo = Now().AddHours(-1);
        merge.FilterDate = hourAgo.Date;
        merge.FilterTime = hourAgo.ToString("HH:mm");

        // Окна «Удалить» не открывали вовсе.
        var delete = new DeleteObjectsViewModel(_db.Repo, NewState(), _dialog, _shell);

        Add("Болт", 5);
        var row = RowOf("Болт");

        _out.WriteLine($"«Собрать» (заходили): {merge.AcceptsRow(row)}, «Удалить» (не заходили): {delete.AcceptsRow(row)}");

        Assert.True(delete.AcceptsRow(row), "«Удалить» не принимает только что созданный объект");
        Assert.True(merge.AcceptsRow(row),
            "«Собрать» не принимает объект, созданный после захода в окно: приём зависит от отбора окна");

        // Повторный заход (он вернёт отбор к «сейчас») ничего не меняет – ответ один и тот же.
        merge.Activate();
        Assert.True(merge.AcceptsRow(row));
    }

    [Fact]
    public void Плановый_объект_принимают_только_окна_со_своим_умолчанием()
    {
        _db.Repo.AddObjectsWithMerge(_db.Me, null, Now(),
            new[] { new ObjectAddData(CatalogRef("Гвоздь"), Now().AddDays(10), 4, (double?)null, (decimal?)null) },
            NoValues, NoValues);

        var row = RowOf("Гвоздь");

        // «Изменить» работает и с плановыми (умолчание отбора – 3000 год) – принимает всегда,
        // хоть до захода в окно, хоть после.
        var modify = new ModifyObjectsViewModel(_db.Repo, NewState(), _dialog, _shell);
        Assert.True(modify.AcceptsRow(row));
        modify.Activate();
        Assert.True(modify.AcceptsRow(row));

        // План можно удалить до срока, и проверка броска совпадает с видимостью в окне.
        var delete = new DeleteObjectsViewModel(_db.Repo, NewState(), _dialog, _shell);
        Assert.True(delete.AcceptsRow(row));
        Assert.True(delete.ShowsObjects(new[] { Convert.ToInt32(row["ID"]) }));
        delete.Activate();
        Assert.True(delete.AcceptsRow(row));
        Assert.Contains(delete.View!.Cast<DataRowView>(), r => Convert.ToInt32(r["ID"]) == Convert.ToInt32(row["ID"]));

        // «Собрать» открывается на текущем моменте – планового объекта в его списке нет, и
        // перетаскивание его не принимает (ни до захода, ни после).
        var merge = new MergeObjectsViewModel(_db.Repo, NewState(), _dialog, _shell);
        Assert.False(merge.AcceptsRow(row));
        merge.Activate();
        Assert.False(merge.AcceptsRow(row));
    }
}
