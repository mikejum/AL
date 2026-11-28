using AL.Services;
using AL.ViewModels;
using Xunit;

namespace AL.Tests;

/// <summary>
/// (ИСТОРИЯ) «ЦЕНА РАБОЧЕГО ВРЕМЕНИ ЗА ЕДИНИЦУ» — БЫЛА В «ПАРАМЕТРАХ СИСТЕМЫ», снята 10.10.2026 (решение пользователя, 30.09.2026;
/// с 16.09.2026 была в первом окне «Остатков и оборотов», теперь – обратно: ею пользуется и
/// «Выплатить зарплату»). Хранится по-прежнему одна на все отчёты — прежнее значение не теряется;
/// неверное значение не записывается, поле возвращается к прежнему.
/// </summary>
[Collection("Настройки программы")]
public sealed class WorkTimePriceSettingTests : IDisposable
{
    private readonly TestBase _db = new();

    public void Dispose()
    {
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
        public int TreeDepth { get; set; } = 10;
        public bool UseSystemTime { get; set; } = true;
        public bool UseCustomTime { get; set; }
        public DateTime CustomNow { get; set; }
        public string CustomNowText { get; set; } = string.Empty;
    }

    /// <summary>
    /// Цены часа нет; отчёты считают
    /// Рв, Ов и амортизацию во времени. Поля нет ни в «Параметрах системы», ни в настройке отчёта.
    /// </summary>
    [Fact]
    public void Общей_цены_труда_нет()
    {
        Assert.Null(typeof(SystemParametersViewModel).GetProperty("WorkTimePrice"));
        Assert.Null(typeof(UserSettings).GetProperty("WorkTimePrice"));
        // Зарплата снова представлена отдельным действием; начисление амортизации остаётся удалённым.
        Assert.NotNull(typeof(SystemParametersViewModel).Assembly.GetType("AL.ViewModels.SalaryOperationViewModel"));
        Assert.Null(typeof(SystemParametersViewModel).Assembly.GetType("AL.ViewModels.AmortizationOperationViewModel"));
        Assert.Null(typeof(BalanceReportSetupViewModel).GetProperty("WorkTimePrice"));
        Assert.Null(typeof(DoWorkOperationViewModel).GetMethod("Calculate"));
    }
}
