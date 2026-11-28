using System.ComponentModel;
using AL.Services;
using AL.ViewModels;
using Xunit;

namespace AL.Tests;

/// <summary>
/// ТЕСТ 348. ПРАВОЕ МЕНЮ НА «ПЕРЕДАТЬ», «ОБМЕНЯТЬ», «ДАТЬ В ДОЛГ» ПРИ ВЫБРАННОМ СУБЪЕКТЕ – СРАЗУ ВТОРОЕ ОКНО (ошибка
/// пользователя, 18.10.2026): объект ложился в нижнюю таблицу выбора, хотя дополнительного выбора не требовалось.
/// Путь броска (CurrentObjectsView.TryFillChosen) открывает второе окно, когда окно говорит AutoRunAfterChosen; у сделок
/// оно было ложным всегда. Субъект не выбран – объекты по-прежнему ждут в нижней таблице.
/// </summary>
public sealed class MenuDropDirectTests : IDisposable
{
    private readonly TestBase _db;

    public MenuDropDirectTests()
    {
        _db = new TestBase();
        AppClock.UseSystemTime = true;
    }

    public void Dispose() => _db.Dispose();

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

    private ExchangeObjectsViewModel Window(string name)
    {
        var state = new State { CurrentSubjectId = _db.Me };
        return name switch
        {
            "Передать" => new TransferObjectsViewModel(_db.Repo, state, new Dialog(), new Shell()),
            "Обменять" => new ExchangeObjectsViewModel(_db.Repo, state, new Dialog(), new Shell()),
            _ => new LendObjectsViewModel(_db.Repo, state, new Dialog(), new Shell()),
        };
    }

    [Theory]
    [InlineData("Передать")]
    [InlineData("Обменять")]
    [InlineData("Дать в долг")]
    public void Тест348_субъект_выбран_второе_окно_сразу(string name)
    {
        var vm = Window(name);
        Assert.False(vm.AutoRunAfterChosen);   // субъекта нет – объекты ждут в нижней таблице

        vm.AdoptSubject(_db.Me + 1000, "Кто-то");
        Assert.True(vm.AutoRunAfterChosen);
    }
}
