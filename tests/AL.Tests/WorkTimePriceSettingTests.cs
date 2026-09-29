using System;
using System.Collections.Generic;
using System.Linq;
using AL.Services;
using AL.ViewModels;
using Xunit;

namespace AL.Tests;

/// <summary>
/// «ЦЕНА РАБОЧЕГО ВРЕМЕНИ ЗА ЕДИНИЦУ» — В ПЕРВОМ ОКНЕ «ОСТАТКОВ И ОБОРОТОВ» (решение пользователя,
/// 16.09.2026): перенесена из «Параметров системы» под «Вычислять стоимость с учётом потраченного
/// рабочего времени». Хранится по-прежнему одна на все отчёты — прежнее значение не теряется;
/// неверное значение не записывается, поле возвращается к прежнему.
/// </summary>
[Collection("Настройки программы")]
public sealed class WorkTimePriceSettingTests : IDisposable
{
    private readonly TestBase _db = new();
    private readonly decimal? _saved = UserSettings.Current.WorkTimePrice;

    public void Dispose()
    {
        UserSettings.Current.WorkTimePrice = _saved;
        UserSettings.Current.Save();
        _db.Dispose();
    }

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
        public event System.ComponentModel.PropertyChangedEventHandler? PropertyChanged { add { } remove { } }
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

    [Fact]
    public void Цена_труда_задаётся_в_настройке_отчёта()
    {
        var dialog = new Dialog();
        UiThread.Run(() =>
        {
            UserSettings.Current.WorkTimePrice = 150m;
            var setup = new BalanceReportSetupViewModel(_db.Repo, new State { CurrentSubjectId = _db.Me }, dialog, new Shell());

            // Прежнее значение на месте — оно и показывается.
            Assert.Equal(PriceRule.Text(150m), setup.WorkTimePrice);

            // Новое значение записывается в общие настройки.
            setup.WorkTimePrice = "200,5";
            Assert.Equal(200.5m, UserSettings.Current.WorkTimePrice);
            Assert.Empty(dialog.Messages);

            // Неверное не записывается: сообщение, и значение прежнее.
            setup.WorkTimePrice = "двести";
            Assert.NotEmpty(dialog.Messages);
            Assert.Equal(200.5m, UserSettings.Current.WorkTimePrice);
            Assert.Equal(PriceRule.Text(200.5m), setup.WorkTimePrice);

            // Пусто — цена не задана.
            setup.WorkTimePrice = "";
            Assert.Null(UserSettings.Current.WorkTimePrice);
        });

        // В «Параметрах системы» поля больше нет.
        Assert.Null(typeof(SystemParametersViewModel).GetProperty("WorkTimePrice"));
    }
}
