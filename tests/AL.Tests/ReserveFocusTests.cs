using System.Data;
using AL.Data;
using AL.Services;
using AL.ViewModels;
using Xunit;

namespace AL.Tests;

/// <summary>
/// ПЕРЕХОД «ПОСМОТРЕТЬ РЕЗЕРВ» ВЫДЕЛЯЕТ СТРОКУ (решение пользователя, 12.09.2026, п. 15 ТЗ).
///
/// Дважды не работало по одной причине: окно, куда переходят, перечитывает список — при
/// открытии, при смене отбора, — и всякое чтение снимает выделение. Поэтому просьба о переходе
/// живёт до тех пор, пока строка не показана, а выделяется она В КОНЦЕ КАЖДОЙ ЗАГРУЗКИ.
/// Здесь это и проверяется: перечитывание списка выделение не теряет.
/// </summary>
[Collection("Настройки программы")]
public sealed class ReserveFocusTests : IDisposable
{
    private readonly TestBase _db;
    private readonly DateTime _t0 = new(2026, 1, 1, 10, 0, 0);
    private int _step;

    private readonly bool _wasReserve = AL.Services.UserSettings.Current.ReserveEnabled;

    public ReserveFocusTests()
    {
        _db = new TestBase();
        AL.Services.UserSettings.Current.ReserveEnabled = true;   // резервирование — по параметру системы
    }

    public void Dispose()
    {
        AL.Services.UserSettings.Current.ReserveEnabled = _wasReserve;
        _db.Dispose();
    }

    private DateTime Moment() => _t0.AddMinutes(++_step);

    private static readonly IReadOnlyList<PhaseValueData> NoValues = Array.Empty<PhaseValueData>();

    private sealed class SilentDialog : IDialogService
    {
        public void ShowMessage(string message, string title = "AL") { }

        public void ShowError(string message, string title = "Ошибка") { }

        public bool Confirm(string message, string title = "Подтверждение") => true;

        public string? Prompt(string message, string title = "AL", string initial = "") => null;
    }

    /// <summary>Состояние программы для окна: всё по умолчанию, время — системное.</summary>
    private sealed class TestState : IAppState
    {
        public event System.ComponentModel.PropertyChangedEventHandler? PropertyChanged;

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

    private int CatalogRef(string name)
        => _db.Repo.FindId("Справочник объектов", "Название", name) is { } id
            ? Convert.ToInt32(id)
            : _db.Repo.InsertReturningId("Справочник объектов",
                new Dictionary<string, object?> { ["Название"] = name });

    private int Add(string name, int qty)
    {
        var moment = Moment();
        _db.Repo.AddObjectsWithMerge(_db.Me, null, moment,
            new[] { new ObjectAddData(CatalogRef(name), moment, qty, null, null) }, NoValues, NoValues);
        return _db.Repo.FindCurrentObjectsByName(_db.Me, name).Max();
    }

    private static int IdOf(DataRowView? row)
        => row is null ? 0 : Convert.ToInt32(row["ID"]);

    [Fact]
    public void Переход_в_общие_Объекты_снимает_отборы_и_сохраняет_плановую_строку_при_первом_показе()
    {
        var state = new TestState { CurrentSubjectId = _db.Me };
        var at = Moment();
        _db.Repo.AddObjectsWithMerge(_db.Me, null, at,
            new[] { new ObjectAddData(CatalogRef("Плановый резерв"), AppClock.FarFuture, 1, null, null) }, NoValues, NoValues);
        var id = _db.Repo.GetObjectsInfo(_db.LiveObjectIds()).Single(o => o.Name.Trim() == "Плановый резерв").Id;
        var window = new CurrentObjectsViewModel(_db.Repo, state, new SilentDialog());
        window.SearchText = "несовпадающий поиск";
        Assert.True(window.ShowAllObjects(id));
        Assert.Equal(string.Empty, window.SearchText);
        Assert.Equal(CurrentObjectsViewModel.PresenceAll, window.FilterPresence);
        Assert.Null(window.FilterPlanned);
        Assert.Equal(id, IdOf(window.SelectedRow));
        window.Activate();
        Assert.Equal(AppClock.FarFuture.Date, window.FilterDate);
        Assert.Equal(id, IdOf(window.SelectedRow));
    }

    [Fact]
    public void Переход_выделяет_строку_в_окне_которое_ещё_не_открывали()
    {
        var state = new TestState { CurrentSubjectId = _db.Me };
        Add("Кирпич", 10);
        var board = Add("Доска", 3);

        // Окно НЕ открывали: именно так и бывает при переходе «Посмотреть резерв» — страница
        // меню есть, а окна ещё нет (замечено пользователем: «в других окнах не выделяет»).
        var window = ObjectListTestFactory.All(_db.Repo, state, new SilentDialog());

        Assert.True(window.RequestFocus(board));
        Assert.Equal(board, IdOf(window.SelectedRow as DataRowView));

        // Теперь окно открывается — выделение обязано устоять.
        window.Activate();
        Assert.Equal(board, IdOf(window.SelectedRow as DataRowView));
    }

    [Fact]
    public void Переход_выделяет_строку_и_перечитывание_её_не_теряет()
    {
        var state = new TestState { CurrentSubjectId = _db.Me };
        var brick = Add("Кирпич", 10);
        var board = Add("Доска", 3);

        var window = ObjectListTestFactory.All(_db.Repo, state, new SilentDialog());
        window.Activate();

        // Просим выделить «Доску» — как это делает переход «Посмотреть резерв».
        Assert.True(window.RequestFocus(board));
        Assert.Equal(board, IdOf(window.SelectedRow as DataRowView));

        // ОКНО ПЕРЕЧИТЫВАЕТ СПИСОК (так делает и открытие окна, и смена отбора) — выделение
        // должно остаться: ради него переход и затевался.
        window.Load();
        Assert.Equal(board, IdOf(window.SelectedRow as DataRowView));

        window.Activate();
        Assert.Equal(board, IdOf(window.SelectedRow as DataRowView));

        // Таблица показала строку и поставила на неё фокус — просьба погасла, и следующее
        // чтение выделение не навязывает.
        window.FocusShown();
        window.SelectedRow = window.View!.Cast<DataRowView>().First(r => IdOf(r) == brick);
        window.Load();
        Assert.NotEqual(board, IdOf(window.SelectedRow as DataRowView));
    }
}
