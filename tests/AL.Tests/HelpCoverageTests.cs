using System.IO;
using System.Text.RegularExpressions;
using AL.Services;
using AL.ViewModels;
using Microsoft.Extensions.Options;
using Xunit;
using Xunit.Abstractions;

namespace AL.Tests;

/// <summary>
/// ТЕСТ ПОЛЬЗОВАТЕЛЯ № 66 (19.09.2026). Помощь: все ли окна охвачены главами, не стоит ли где
/// заглушка («Страница помощи … ещё не написана»).
/// а) у каждого окна есть глава — тема значка «?» находится в каталоге Помощи, и у главы есть
///    текст на обоих языках;
/// б) общие главы — норма: окна выбора объектов делят «Окно выбора в Действиях», окна операций —
///    свои главы действий, окна правки справочников — «Редактирование таблиц справочников».
///    Поэтому проверяется НАЛИЧИЕ главы у темы, а не своя глава у каждого окна.
///
/// Тема окна берётся из трёх мест, и проверяется каждое:
/// 1) пункты меню — их тему даёт модель (<c>HelpTopic</c>), значок стоит в шапке главного окна;
/// 2) встроенные окна — тема записана в разметке (<c>Topic="…"</c>) или в коде модели
///    (<c>HelpTopic =&gt; "…"</c>, <c>helpTopic: "…"</c>); здесь её читаем из исходников;
/// 3) встроенное окно перекрывает шапку главного окна вместе с её значком — значит, у него
///    должен быть СВОЙ значок; окно без значка — та же заглушка, только немая.
/// </summary>
[Collection("Настройки программы")]
public sealed class HelpCoverageTests : IDisposable
{
    private readonly TestBase _db;
    private readonly ITestOutputHelper _out;

    public HelpCoverageTests(ITestOutputHelper output)
    {
        _db = new TestBase();
        _out = output;
    }

    public void Dispose() => _db.Dispose();

    private sealed class Dialog : IDialogService
    {
        public void ShowMessage(string message, string title = "AL") { }
        public void ShowError(string message, string title = "Ошибка") { }
        public bool Confirm(string message, string title = "Подтверждение") => false;
        public string? Prompt(string message, string title = "AL", string initial = "") => null;
    }

    private sealed class Shell : IShellHost
    {
        public object? OverlayContent => null;
        public bool IsModalActive => false;
        public int ModalGeneration => 0;
        public bool IsMenuBlocked => false;
        public bool? ShowModal(object content, bool blocksMenu = true) => false;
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
        public bool AutoPrice { get; set; } = true;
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
    /// Глава по теме — либо причина, почему её нет: тема не нашлась (заглушка) или у главы
    /// пустой текст на одном из языков. null — всё в порядке.
    /// </summary>
    private static string? Problem(string? topic)
    {
        if (HelpCatalog.Find(topic) is not { } found)
        {
            return "главы нет – заглушка";
        }

        // Find отдаёт главу на языке окна; номер один на оба языка.
        var index = HelpCatalog.Articles.ToList().IndexOf(found);
        if (index < 0 || index >= HelpCatalog.Ru.Count || index >= HelpCatalogEn.Articles.Count)
        {
            return "глава вне каталога";
        }

        if (!HelpCatalog.Ru[index].Body.Any(p => !string.IsNullOrWhiteSpace(p)))
        {
            return $"у главы «{HelpCatalog.Ru[index].Title}» нет текста";
        }

        if (!HelpCatalogEn.Articles[index].Body.Any(p => !string.IsNullOrWhiteSpace(p)))
        {
            return $"у главы «{HelpCatalog.Ru[index].Title}» нет перевода";
        }

        return null;
    }

    // ================= 1) пункты меню =================

    /// <summary>
    /// Меню собирается так же, как в программе (App.ConfigureServices), на копии эталона.
    /// Заголовки разделов («Операции», «Отчёты», «Настройка») – тоже окна: у каждого страница.
    /// </summary>
    [Fact]
    public void а_У_каждого_пункта_меню_есть_глава()
    {
        var failures = new List<string>();
        UiThread.Run(() =>
        {
            var options = Options.Create(_db.DbOptions);
            var dialog = new Dialog();
            var shell = new Shell();
            var state = new State { CurrentSubjectId = _db.Repo.GetSelfSubject()?.Id };

            var objects = new ObjectsRefViewModel(options, _db.Repo, dialog, shell);
            var subjects = new SubjectsViewModel(options, _db.Repo, dialog, state, shell);
            var reports = new ReportsViewModel(_db.Repo, state, dialog, shell);   // с 09.10.2026 – окна отчётов в «Действиях»
            var sections = new NavItemViewModel[]
            {
                new OperationsViewModel(objects, _db.Repo, state, dialog, shell, reports),
                reports,
                new SettingsViewModel(subjects, objects,
                    new SystemParametersViewModel(state, _db.Repo, dialog),
                    new PhaseFieldsViewModel(_db.Repo, dialog, shell),
                    new OperationFieldsViewModel(_db.Repo, dialog, shell),
                    new DefaultsViewModel(_db.Repo, dialog),
                    new ReferenceNavFactory(_db.Repo, dialog, shell))
            };

            void Walk(NavItemViewModel item, string path)
            {
                var here = path.Length == 0 ? item.MenuTitle : path + " → " + item.MenuTitle;
                var problem = Problem(item.HelpTopic);
                _out.WriteLine($"{here}: «{item.HelpTopic}» – {problem ?? "есть"}");
                if (problem is not null)
                {
                    failures.Add($"{here} (тема «{item.HelpTopic}»): {problem}");
                }

                foreach (var child in item.Children)
                {
                    Walk(child, here);
                }
            }

            foreach (var section in sections)
            {
                Walk(section, string.Empty);
            }

            // «Остатки и обороты» – два окна под одним пунктом: второе тоже проверяем.
            var setup = reports.Setup;   // с 12.10.2026 – своего пункта нет, второе окно «3. Остатки и обороты»
            foreach (var topic in new[] { "Остатки и обороты (второе окно)", "Остатки и обороты (третье окно)" })
            {
                if (Problem(topic) is { } p)
                {
                    failures.Add($"{setup.MenuTitle} (тема «{topic}»): {p}");
                }
            }
        });

        Assert.True(failures.Count == 0, "Без главы:\n" + string.Join("\n", failures));
    }

    // ================= 2) темы встроенных окон из исходников =================

    /// <summary>Корень исходников — папка с AL.sln выше папки тестов.</summary>
    private static string SourceRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "AL.sln")))
        {
            dir = dir.Parent;
        }

        Assert.True(dir is not null, "не найдена папка с AL.sln");
        return Path.Combine(dir!.FullName, "src", "AL");
    }

    private static IEnumerable<string> SourceFiles(string pattern)
        => Directory.EnumerateFiles(SourceRoot(), pattern, SearchOption.AllDirectories)
            .Where(f => !f.Contains(Path.DirectorySeparatorChar + "obj" + Path.DirectorySeparatorChar)
                        && !f.Contains(Path.DirectorySeparatorChar + "bin" + Path.DirectorySeparatorChar));

    private static string Rel(string file) => Path.GetRelativePath(SourceRoot(), file);

    /// <summary>
    /// Все темы Помощи, записанные в исходниках готовыми строками:
    /// • разметка: <c>Topic="…"</c> (кроме привязок <c>{Binding …}</c>);
    /// • код: <c>HelpTopic =&gt; …;</c> и <c>HelpTopic = …;</c> — все строки выражения до «;»;
    /// • окна ввода по вкладкам: <c>helpTopic: "…"</c> и умолчание <c>string helpTopic = "…"</c>.
    /// </summary>
    private static List<(string Topic, string Where)> WrittenTopics()
    {
        var topics = new List<(string, string)>();

        foreach (var file in SourceFiles("*.xaml"))
        {
            foreach (Match m in Regex.Matches(File.ReadAllText(file), "Topic=\"([^\"{][^\"]*)\""))
            {
                topics.Add((m.Groups[1].Value, Rel(file)));
            }
        }

        var literal = new Regex("\"((?:[^\"\\\\]|\\\\.)*)\"");
        foreach (var file in SourceFiles("*.cs"))
        {
            if (Path.GetFileName(file).StartsWith("HelpCatalog", StringComparison.Ordinal))
            {
                continue;   // сам каталог: там темы — ключи глав и синонимы
            }

            var text = File.ReadAllText(file);

            foreach (Match m in Regex.Matches(text, @"\bHelpTopic\s*(=>|=(?!=)|\{\s*get;\s*set;\s*\}\s*=)([^;]*);"))
            {
                foreach (Match s in literal.Matches(m.Groups[2].Value))
                {
                    topics.Add((s.Groups[1].Value, Rel(file)));
                }
            }

            foreach (Match m in Regex.Matches(text, "\\bhelpTopic\\s*(?::|=)\\s*\"([^\"]*)\""))
            {
                topics.Add((m.Groups[1].Value, Rel(file)));
            }
        }

        return topics;
    }

    [Fact]
    public void б_У_каждой_темы_встроенного_окна_есть_глава()
    {
        var topics = WrittenTopics();
        Assert.NotEmpty(topics);

        var failures = new List<string>();
        foreach (var (topic, where) in topics.Distinct())
        {
            var problem = Problem(topic);
            _out.WriteLine($"{where}: «{topic}» – {problem ?? "есть"}");
            if (problem is not null)
            {
                failures.Add($"{where}: «{topic}» – {problem}");
            }
        }

        // Первое окно операции, встроенное поверх (второе окно обмена): заголовок и есть тема.
        foreach (var header in new[] { "2. Выбрать объекты для получения" })
        {
            if (Problem(header) is { } p)
            {
                failures.Add($"встроенный список выбора «{header}»: {p}");
            }
        }

        Assert.True(failures.Count == 0, "Без главы:\n" + string.Join("\n", failures));
    }

    // ================= 3) значок «?» у встроенных окон =================

    /// <summary>
    /// ОКНА БЕЗ СВОЕГО ЗНАЧКА — ТОЛЬКО ЭТИ: страницы меню (значок у них в шапке главного окна,
    /// тема — пункт меню, проверена выше) и сама Помощь с окном сообщения.
    /// </summary>
    private static readonly Dictionary<string, string> WithoutOwnIcon = new(StringComparer.OrdinalIgnoreCase)
    {
        ["OperationsView"] = "страница раздела меню «Операции»",
        ["ReportsView"] = "страница раздела меню «Отчёты»",
        ["SettingsView"] = "страница раздела меню «Настройка»",
        ["CurrentOperationsView"] = "страницы меню «Текущие операции», «16. Исправить», «17. Отменить»",
        // «Корреспонденция» с 19.09.2026 – встроенное окно «18. Одобрить/Отклонить»: значок у неё свой.
        ["DealListView"] = "страница меню «18. Одобрить/Отклонить»",
        ["BalanceReportSetupView"] = "страница меню «Остатки и обороты»",
        ["SavedReportsView"] = "страница меню «Отчёты пользователя»",
        ["FormsView"] = "страница меню «5. Формы» (14.10.2026)",
        ["DefaultsView"] = "страница меню «Умолчания»",
        ["SystemParametersView"] = "страница меню «Параметры системы»",
        ["ReportTreeView"] = "часть окна «Остатки и обороты»",
        ["FieldsPanel"] = "часть окна справочника",
        ["CorrectOperationView"] = "значок «Исправить» находится в общем редакторе TabbedAddPanel; проверяется TextCorrectionEditorTests",
        ["PairFactorsPanel"] = "ярлык пар окон «Коэффициенты» и «Архив цен» (13.10.2026) – значок у окна",
        ["ReportChartView"] = "диаграмма – часть окна «Остатков и оборотов» и итога «Трассировки» (23.10.2026) – значок у окна",
        ["HelpView"] = "сама Помощь",
        ["HelpLandingView"] = "сама Помощь",
        ["DbJournalPanel"] = "журнал контроля базы (Ctrl+Alt+F) – недокументированная возможность, Помощи нет (решение пользователя, 24.10.2026)",
        ["MessagePanel"] = "сообщение системы"
    };

    [Fact]
    public void в_У_каждого_встроенного_окна_свой_значок_помощи()
    {
        var failures = new List<string>();
        foreach (var file in SourceFiles("*.xaml").Where(f => Rel(f).StartsWith("Views", StringComparison.OrdinalIgnoreCase)))
        {
            var name = Path.GetFileNameWithoutExtension(file);
            if (!name.EndsWith("View", StringComparison.Ordinal) && !name.EndsWith("Panel", StringComparison.Ordinal))
            {
                continue;   // элементы (кнопки, поля даты) – не окна
            }

            var hasIcon = File.ReadAllText(file).Contains("HelpButton", StringComparison.Ordinal);
            var excused = WithoutOwnIcon.TryGetValue(name, out var why);
            _out.WriteLine($"{name}: {(hasIcon ? "значок есть" : excused ? "без значка – " + why : "ЗНАЧКА НЕТ")}");
            if (!hasIcon && !excused)
            {
                failures.Add(name);
            }
        }

        Assert.True(failures.Count == 0, "Встроенные окна без значка помощи: " + string.Join(", ", failures));
    }
}
