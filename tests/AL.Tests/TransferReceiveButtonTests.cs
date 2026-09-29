using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Data;
using AL.Services;
using AL.ViewModels;
using Xunit;

namespace AL.Tests;

/// <summary>
/// ТЕСТ 73 (решение пользователя, 22.09.2026). «Передать/Получить»: кнопка «Выбрать для получения»
/// горит ВСЕГДА – притушенная без объяснения сбивала с толку. Контрагент не «чужой» – сообщение
/// при нажатии, окно получения не открывается.
/// </summary>
public sealed class TransferReceiveButtonTests : IDisposable
{
    private const string Refusal = "Получить объекты можно только от «чужого» контрагента. Для получения "
                                   + "от «своего» сделайте его текущим и передайте объекты.";

    private const string LendRefusal = "Взять объекты в долг можно только у «чужого» контрагента. Чтобы взять "
                                       + "в долг у «своего», сделайте его текущим и одолжите объекты.";

    private readonly TestBase _db;

    public TransferReceiveButtonTests() => _db = new TestBase();

    public void Dispose() => _db.Dispose();

    private sealed class Dialog : IDialogService
    {
        public List<string> Messages { get; } = new();
        public void ShowMessage(string message, string title = "AL") => Messages.Add(message);
        public void ShowError(string message, string title = "Ошибка") => Messages.Add(message);
        public bool Confirm(string message, string title = "Подтверждение") => true;
        public string? Prompt(string message, string title = "AL", string initial = "") => null;
    }

    /// <summary>Окно «открывается» и сразу закрывается отказом: запись не нужна.</summary>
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

    private (bool enabled, bool ran, Dialog dialog, Shell shell) Receive(int counterparty, string name, bool lend = false)
    {
        var dialog = new Dialog();
        var shell = new Shell();
        bool enabled = false, ran = false;

        UiThread.Run(() =>
        {
            var state = new State { CurrentSubjectId = _db.Me, LastCounterpartyId = counterparty, LastCounterpartyName = name };
            CurrentObjectsViewModel vm = lend
                ? new LendObjectsViewModel(_db.Repo, state, dialog, shell)
                : new TransferObjectsViewModel(_db.Repo, state, dialog, shell);
            enabled = vm.SecondActionEnabled;
            ran = vm.RunSecondSelectionAction(Array.Empty<DataRowView>(), blank: true);
        });

        return (enabled, ran, dialog, shell);
    }

    [Fact]
    public void Кнопка_горит_и_у_своего_контрагента_но_получение_отвергается()
    {
        var petrov = _db.AddSubject("Петров", own: true);

        var (enabled, ran, dialog, shell) = Receive(petrov, "Петров");

        Assert.True(enabled);
        Assert.False(ran);
        Assert.Contains(Refusal, dialog.Messages);
        Assert.Equal(0, shell.Shown);
    }

    [Fact]
    public void У_чужого_контрагента_окно_получения_открывается()
    {
        var smith = _db.AddSubject("Смит");

        var (enabled, _, dialog, shell) = Receive(smith, "Смит");

        Assert.True(enabled);
        Assert.DoesNotContain(Refusal, dialog.Messages);
        Assert.Equal(1, shell.Shown);
    }

    [Fact]
    public void Одолжить_кнопка_горит_и_у_своего_но_взять_в_долг_нельзя()
    {
        var petrov = _db.AddSubject("Петров", own: true);

        var (enabled, ran, dialog, shell) = Receive(petrov, "Петров", lend: true);

        Assert.True(enabled);
        Assert.False(ran);
        Assert.Contains(LendRefusal, dialog.Messages);
        Assert.Equal(0, shell.Shown);
    }

    [Fact]
    public void Без_контрагента_просьба_выбрать_отправителя()
    {
        var (enabled, ran, dialog, _) = Receive(0, string.Empty);

        Assert.True(enabled);
        Assert.False(ran);
        Assert.Contains("Выберите контрагента-отправителя.", dialog.Messages);
    }
}