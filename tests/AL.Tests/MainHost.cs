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
        /// <summary>Ответ на вопросы (по умолчанию «Да») и их тексты.</summary>
        public bool Answer { get; set; } = true;
        public Queue<bool> ConfirmAnswers { get; } = new();
        public List<string> Questions { get; } = new();
        public bool Confirm(string message, string title = "Подтверждение")
        {
            Confirms++;
            Questions.Add(message);
            return ConfirmAnswers.TryDequeue(out var answer) ? answer : Answer;
        }
        /// <summary>Ответы окна ввода строки по очереди; кончились – «Назад» (null).</summary>
        public Queue<string?> PromptAnswers { get; } = new();

        public string? Prompt(string message, string title = "AL", string initial = "")
            => PromptAnswers.Count > 0 ? PromptAnswers.Dequeue() : null;
    }

    /// <summary>Встроенное окно «открывается» и сразу закрывается отказом; показы считаются.</summary>
    public sealed class ShellStub : IShellHost
    {
        public int Shown { get; private set; }
        /// <summary>Окно, «открытое» тестом поверх страницы (по умолчанию нет); CloseModal его снимает.</summary>
        public object? Overlay { get; set; }
        public int Closed { get; private set; }
        public int ClosedAll { get; private set; }
        public object? OverlayContent => Overlay;
        public bool IsModalActive => Overlay is not null;
        public int ModalGeneration => 0;
        public bool IsMenuBlocked { get; set; }
        public List<object> Contents { get; } = new();
        /// <summary>Окна, открытые с блокировкой меню (переход по меню их не закрыл бы).</summary>
        public List<object> MenuBlocking { get; } = new();
        /// <summary>Ответ окну (по умолчанию «Назад»): тест «записывает» действие, отвечая true.</summary>
        public Func<object, bool?>? Answer { get; set; }
        public bool? ShowModal(object content, bool blocksMenu = true)
        {
            if (!AL.Services.OperationGate.PassBefore(content)) return false;   // как ShellHost: вопрос действия – перед окном операции
            AL.ViewModels.TemplateReplay.PassBefore(content);   // как ShellHost: окно заполняется образцом шаблона
            Shown++;
            Contents.Add(content);
            if (blocksMenu) MenuBlocking.Add(content);
            return Answer?.Invoke(content) ?? false;
        }
        public void CloseModal(bool? result) { Closed++; Overlay = null; }
        public void CloseAllModals() { ClosedAll++; }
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
        public int TreeDepth { get; set; } = 10;
        public bool UseSystemTime { get; set; } = true;
        public bool UseCustomTime { get; set; }
        public DateTime CustomNow { get; set; }
        public string CustomNowText { get; set; } = string.Empty;
    }
}
