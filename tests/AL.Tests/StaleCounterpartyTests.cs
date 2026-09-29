using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Data;
using System.Data.OleDb;
using AL.Services;
using AL.ViewModels;
using Xunit;

namespace AL.Tests;

/// <summary>
/// ТЕСТ 75 (найдено пользователем, 22.09.2026). Контрагента выбрали, потом базу очистили (или
/// удалили его в справочнике), а окна «Передать/Получить», «Обменять», «Одолжить» помнили прежний
/// ID. Несуществующий субъект читался «своим», и обмен шёл дорогой своего контрагента: открывалось
/// окно его объектов и требовало выбрать получаемое. Теперь перед действием окно проверяет, есть
/// ли контрагент в базе: нет – забывает его и просит выбрать заново; сброс запомненного
/// контрагента в состоянии программы (очистка базы) тоже забывается окном.
/// </summary>
public sealed class StaleCounterpartyTests : IDisposable
{
    private readonly TestBase _db;

    public StaleCounterpartyTests() => _db = new TestBase();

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
        public object? Last { get; private set; }
        public object? OverlayContent => null;
        public bool IsModalActive => false;
        public int ModalGeneration => 0;
        public bool IsMenuBlocked => false;
        public bool? ShowModal(object content, bool blocksMenu = true) { Shown++; Last = content; return false; }
        public void CloseModal(bool? result) { }
        public void CloseAllModals() { }
    }

    /// <summary>Состояние с настоящим событием: окна слушают сброс запомненного контрагента.</summary>
    private sealed class State : IAppState
    {
        public event PropertyChangedEventHandler? PropertyChanged;
        private int? _lastCounterpartyId;

        public string CurrentSubjectName { get; set; } = "Я сам";
        public int? CurrentSubjectId { get; set; }

        public int? LastCounterpartyId
        {
            get => _lastCounterpartyId;
            set
            {
                _lastCounterpartyId = value;
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(LastCounterpartyId)));
            }
        }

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

    /// <summary>Удалить субъекта прямо в базе – как это делает очистка или справочник.</summary>
    private void DeleteSubject(int id)
    {
        using var conn = new OleDbConnection($"Provider={_db.DbOptions.Provider};Data Source={_db.DbOptions.Path}");
        conn.Open();
        using var cmd = new OleDbCommand("DELETE FROM [Справочник субъектов] WHERE [ID] = ?", conn);
        cmd.Parameters.Add("?", OleDbType.Integer).Value = id;
        cmd.ExecuteNonQuery();
    }

    private (State state, Dialog dialog, Shell shell) Harness(int counterparty, string name)
    {
        var state = new State { CurrentSubjectId = _db.Me, LastCounterpartyId = counterparty, LastCounterpartyName = name };
        return (state, new Dialog(), new Shell());
    }

    [Fact]
    public void Обменять_удалённый_контрагент_забывается_и_окно_не_открывается()
    {
        var smith = _db.AddSubject("Смит");
        var (state, dialog, shell) = Harness(smith, "Смит");
        ExchangeObjectsViewModel vm = null!;
        UiThread.Run(() => vm = new ExchangeObjectsViewModel(_db.Repo, state, dialog, shell));
        Assert.Equal("Смит", vm.CounterpartyName);

        DeleteSubject(smith);

        var ran = false;
        UiThread.Run(() => ran = vm.RunSelectionAction(Array.Empty<DataRowView>()));

        Assert.False(ran);
        Assert.Contains("Выберите контрагента.", dialog.Messages);
        Assert.Equal(0, shell.Shown);           // ни окна получаемых объектов, ни ввода по названиям
        Assert.Equal(string.Empty, vm.CounterpartyName);
        Assert.Null(state.LastCounterpartyId); // и память сеанса очищена
    }

    [Fact]
    public void Обменять_живой_чужой_контрагент_ведёт_к_окну_ввода()
    {
        var smith = _db.AddSubject("Смит");
        var (state, dialog, shell) = Harness(smith, "Смит");
        ExchangeObjectsViewModel vm = null!;
        UiThread.Run(() => vm = new ExchangeObjectsViewModel(_db.Repo, state, dialog, shell));

        UiThread.Run(() => vm.RunSelectionAction(Array.Empty<DataRowView>()));

        // Проверка существования не мешает обычному пути: пустой выбор у чужого без синхронизации –
        // окно ввода по названиям.
        Assert.Equal(1, shell.Shown);
        Assert.IsType<ManualExchangeViewModel>(shell.Last);
        Assert.DoesNotContain("Выберите контрагента.", dialog.Messages);
    }

    [Fact]
    public void Передать_и_одолжить_удалённый_контрагент_тоже_забывается()
    {
        var smith = _db.AddSubject("Смит");
        var (state, dialog, shell) = Harness(smith, "Смит");
        TransferObjectsViewModel transfer = null!;
        LendObjectsViewModel lend = null!;
        UiThread.Run(() =>
        {
            transfer = new TransferObjectsViewModel(_db.Repo, state, dialog, shell);
            lend = new LendObjectsViewModel(_db.Repo, state, dialog, shell);
        });

        DeleteSubject(smith);

        UiThread.Run(() =>
        {
            Assert.False(transfer.RunSecondSelectionAction(Array.Empty<DataRowView>(), blank: true));
            Assert.False(lend.RunSelectionAction(Array.Empty<DataRowView>()));
        });

        Assert.Contains("Выберите контрагента-отправителя.", dialog.Messages);
        Assert.Contains("Выберите контрагента-заемщика.", dialog.Messages);
        Assert.Equal(0, shell.Shown);
        Assert.Equal(string.Empty, transfer.CounterpartyName);
        Assert.Equal(string.Empty, lend.CounterpartyName);
    }

    [Fact]
    public void Сброс_запомненного_контрагента_забывается_открытым_окном()
    {
        var smith = _db.AddSubject("Смит");
        var (state, dialog, shell) = Harness(smith, "Смит");
        ExchangeObjectsViewModel vm = null!;
        UiThread.Run(() => vm = new ExchangeObjectsViewModel(_db.Repo, state, dialog, shell));
        Assert.Equal("Смит", vm.CounterpartyName);

        // Очистка базы сбрасывает память сеанса (см. SystemParametersViewModel.ClearDatabase).
        state.LastCounterpartyId = null;

        Assert.Equal(string.Empty, vm.CounterpartyName);
    }
}
