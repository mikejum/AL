using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Data;
using System.Linq;
using AL.Data;
using AL.Services;
using AL.ViewModels;
using Xunit;

namespace AL.Tests;

/// <summary>
/// ТЕСТ 72 (решение пользователя, 22.09.2026). При расчётах со «своими» контрагентами
/// актуализируются только ОТРИЦАТЕЛЬНЫЕ объекты: отдающая сторона гасит и свою обязанность, и
/// ожидание получателя одной операцией. Положительный объект со «своим» контрагентом первое окно
/// «Актуализировать» не пропускает – сообщение и отказ. С «чужим» контрагентом и без контрагента
/// положительный актуализируется как прежде.
/// </summary>
public sealed class ActualizeOwnCounterpartyTests : IDisposable
{
    private const string Refusal = "При расчётах со «своими» контрагентами разрешено актуализировать "
                                   + "только отрицательные объекты. Сделайте текущим «своего» контрагента и "
                                   + "выполните действие оттуда.";

    private readonly TestBase _db;
    private readonly DateTime _t0 = new(2026, 1, 1, 10, 0, 0);
    private int _step;

    public ActualizeOwnCounterpartyTests() => _db = new TestBase();

    public void Dispose() => _db.Dispose();

    private DateTime Moment() => _t0.AddMinutes(++_step);

    private static readonly IReadOnlyList<PhaseValueData> NoValues = Array.Empty<PhaseValueData>();

    private sealed class Dialog : IDialogService
    {
        public List<string> Messages { get; } = new();
        public void ShowMessage(string message, string title = "AL") => Messages.Add(message);
        public void ShowError(string message, string title = "Ошибка") => Messages.Add(message);
        public bool Confirm(string message, string title = "Подтверждение") => true;
        public string? Prompt(string message, string title = "AL", string initial = "") => null;
    }

    /// <summary>Второе окно «открывается» и сразу закрывается отказом: запись не нужна.</summary>
    private sealed class Shell : IShellHost
    {
        public int Shown { get; private set; }
        public object? OverlayContent => null;
        public bool IsModalActive => false;
        public int ModalGeneration => 0;
        public bool IsMenuBlocked => false;
        public bool? ShowModal(object content, bool blocksMenu = true) { Shown++; return false; }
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
        public bool ShowElementaryIcon { get; set; }
        public bool ShowSimpleIcon { get; set; }
        public bool ShowNonPlannedIcon { get; set; }
        public bool ShowUserTypeIcon { get; set; }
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

    private int? Find(int subject, string name)
        => _db.Repo.FindCurrentObjectByCatalog(subject, CatalogRef(name), allowNegative: true);

    /// <summary>Обязательство: <paramref name="counterparty"/> должен передать нам <paramref name="qty"/>.</summary>
    private void Obligation(string name, int qty, int counterparty)
    {
        var side = new ExchangeSideInput(Moment(), _t0.AddDays(10), null, NoValues, NoValues, NoValues);
        _db.Repo.ExchangePlannedByNames(_db.Me, counterparty, Array.Empty<PlannedExchangeItem>(),
            new[] { new PlannedExchangeItem(name, 0, qty) }, side, side, operationNumber: 12);
    }

    /// <summary>Строка списка, как её отдаёт первое окно: ключ и числа объекта.</summary>
    private DataRowView Row(int id)
    {
        var info = _db.Repo.GetObjectsInfo(new[] { id })[0];
        var table = new DataTable();
        table.Columns.Add("ID", typeof(int));
        table.Columns.Add("Количество", typeof(int));
        table.Rows.Add(id, (object?)info.Quantity ?? DBNull.Value);
        return table.DefaultView[0];
    }

    private (bool ran, Dialog dialog, Shell shell) Actualize(int subject, int objectId)
    {
        var dialog = new Dialog();
        var shell = new Shell();
        var row = Row(objectId);
        var ran = false;

        // Окно ставит песочные часы – ему нужен поток интерфейса.
        UiThread.Run(() =>
        {
            var vm = new ActualizeObjectsViewModel(_db.Repo, new State { CurrentSubjectId = subject }, dialog, shell);
            ran = vm.RunSelectionAction(new[] { row });
        });

        return (ran, dialog, shell);
    }

    [Fact]
    public void Положительный_со_своим_контрагентом_не_актуализируется()
    {
        var petrov = _db.AddSubject("Петров", own: true);
        Obligation("Сахар", 10, petrov);
        var ours = Find(_db.Me, "Сахар")!.Value;
        Assert.Equal(10, _db.Repo.GetObjectsInfo(new[] { ours })[0].Quantity);

        var (ran, dialog, shell) = Actualize(_db.Me, ours);

        Assert.False(ran);
        Assert.Contains(Refusal, dialog.Messages);
        Assert.Equal(0, shell.Shown);
    }

    [Fact]
    public void Отрицательный_у_своего_контрагента_актуализируется()
    {
        var petrov = _db.AddSubject("Петров", own: true);
        Obligation("Сахар", 10, petrov);
        var theirs = Find(petrov, "Сахар")!.Value;
        Assert.Equal(-10, _db.Repo.GetObjectsInfo(new[] { theirs })[0].Quantity);

        var (_, dialog, shell) = Actualize(petrov, theirs);

        Assert.DoesNotContain(Refusal, dialog.Messages);
        Assert.Equal(1, shell.Shown);
    }

    [Fact]
    public void Положительный_с_чужим_контрагентом_актуализируется()
    {
        var smith = _db.AddSubject("Смит");
        Obligation("Сахар", 10, smith);
        var ours = Find(_db.Me, "Сахар")!.Value;

        var (_, dialog, shell) = Actualize(_db.Me, ours);

        Assert.DoesNotContain(Refusal, dialog.Messages);
        Assert.Equal(1, shell.Shown);
    }
}
