using System;
using System.Collections.Generic;
using System.ComponentModel;
using AL.Data;
using AL.Services;
using AL.ViewModels;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace AL.Tests;

/// <summary>
/// ГЛАВНАЯ МОДЕЛЬ ПРОГРАММЫ ДЛЯ ТЕСТОВ: та же сборка служб, что в <c>App.ConfigureServices</c>,
/// на базе теста и с заглушками оболочки (окна не открываются, вопросы считаются). Общая для
/// тестов, которым нужна вся программа целиком (меню, «AL», память меню, напоминания).
/// </summary>
internal sealed class MainHost : IDisposable
{
    public ServiceProvider Services { get; }
    public DialogStub Dialog { get; } = new();
    public ShellStub Shell { get; } = new();

    public MainHost(TestBase db)
    {
        var services = new ServiceCollection();
        services.AddSingleton(Options.Create(db.DbOptions));
        services.AddSingleton<IReferenceRepository>(db.Repo);
        services.AddSingleton<IAppState, StateStub>();
        services.AddSingleton<IShellHost>(Shell);
        services.AddSingleton<IDialogService>(Dialog);
        services.AddSingleton<SubjectsViewModel>();
        services.AddSingleton<ObjectsRefViewModel>();
        services.AddSingleton<SystemParametersViewModel>();
        services.AddSingleton<PhaseFieldsViewModel>();
        services.AddSingleton<OperationFieldsViewModel>();
        services.AddSingleton<DefaultsViewModel>();
        services.AddSingleton<ReferenceNavFactory>();
        services.AddSingleton<OperationsViewModel>();
        services.AddSingleton<ReportsViewModel>();
        services.AddSingleton<SettingsViewModel>();
        services.AddSingleton<MainViewModel>();
        Services = services.BuildServiceProvider();
    }

    public MainViewModel Main => Services.GetRequiredService<MainViewModel>();

    /// <summary>
    /// ОДИН ОБЪЕКТ В БАЗЕ – без него пункты меню, кроме «Добавить», «Удалить» и «Настройки», притушены
    /// и не открываются (решение пользователя, 26.09.2026). Для тестов, которым нужно меню целиком;
    /// вызывать ДО первого обращения к <see cref="Main"/>.
    /// </summary>
    public static void SeedObject(TestBase db)
    {
        var n = DateTime.Now.AddMinutes(-5);
        var m = new DateTime(n.Year, n.Month, n.Day, n.Hour, n.Minute, n.Second);
        var reference = db.Repo.InsertReturningId("Справочник объектов", new Dictionary<string, object?> { ["Название"] = "Образец" });
        db.Repo.AddObjectsWithMerge(db.Me, null, m, new[] { new ObjectAddData(reference, m, 1, null, null) },
            Array.Empty<PhaseValueData>(), Array.Empty<PhaseValueData>());
    }

    public void Dispose() => Services.Dispose();

    public sealed class DialogStub : IDialogService
    {
        public List<string> Messages { get; } = new();
        public int Confirms { get; private set; }
        public void ShowMessage(string message, string title = "AL") => Messages.Add(message);
        public void ShowError(string message, string title = "Ошибка") => Messages.Add(message);
        public bool Confirm(string message, string title = "Подтверждение") { Confirms++; return true; }
        public string? Prompt(string message, string title = "AL", string initial = "") => null;
    }

    /// <summary>Встроенное окно «открывается» и сразу закрывается отказом; показы считаются.</summary>
    public sealed class ShellStub : IShellHost
    {
        public int Shown { get; private set; }
        public object? OverlayContent => null;
        public bool IsModalActive => false;
        public int ModalGeneration => 0;
        public bool IsMenuBlocked { get; set; }
        public bool? ShowModal(object content, bool blocksMenu = true) { Shown++; return false; }
        public void CloseModal(bool? result) { }
        public void CloseAllModals() { }
    }

    public sealed class StateStub : IAppState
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
}
