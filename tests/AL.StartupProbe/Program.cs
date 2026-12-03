using System.IO;
using System.Data;
using System.Reflection;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using AL.Services;
using AL.Data;
using AL.ViewModels;
using AL.Views;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace AL.StartupProbe;

/// <summary>Отдельный процесс для проверки настоящих App.OnStartup и App.Restart.</summary>
internal static class Program
{
    [STAThread]
    private static int Main(string[] args)
    {
        string Arg(string key) => args[Array.IndexOf(args, key) + 1];
        var dir = Arg("--probe-dir");
        var portable = args.Contains("--portable-settings");
        var mailSettings = args.Contains("--mail-settings");
        var startupOnly = args.Contains("--startup-only") || portable || mailSettings;
        var clearing = args.Contains("--clear");
        var restarting = File.Exists(Path.Combine(dir, "import-requested"));
        var phase = restarting ? "restarted" : "initial";
        // Каталог передаёт TestSettingsIsolation: ни один процесс не пишет рабочий профиль.
        if (!portable)
        {
            UserSettings.DirectoryOverride = Path.Combine(dir, "settings");
            Directory.CreateDirectory(UserSettings.DirectoryOverride);
        }
        if (restarting)
        {
            var pidFile = Path.Combine(dir, "child.pid");
            File.WriteAllText(pidFile + ".tmp", Environment.ProcessId.ToString());
            File.Move(pidFile + ".tmp", pidFile);
        }
        void Log(string name, string value = "") => File.AppendAllText(Path.Combine(dir, "events.jsonl"),
            JsonSerializer.Serialize(new { phase, name, value, pid = Environment.ProcessId }) + "\n");

        try
        {
            var app = new App();
            if (args.Contains("--custom-clock"))
            {
                UserSettings.Current.UseSystemTime = false;
                UserSettings.Current.CustomNow = new DateTime(2026, 1, 1);
                UserSettings.Current.Save();
            }
            app.DispatcherUnhandledException += (_, e) => Log("error", e.Exception.ToString());
            // Те же словари, что в App.xaml; явная сборка нужна, поскольку входной exe здесь — пробник.
            foreach (var name in new[] { "Theme", "Styles", "Templates" })
                app.Resources.MergedDictionaries.Add(new ResourceDictionary
                {
                    Source = new Uri($"pack://application:,,,/AL;component/Resources/{name}.xaml")
                });
            Log("constructed");
            var host = (IHost)typeof(App).GetField("_host", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(app)!;
            var shell = (ShellHost)host.Services.GetRequiredService<IShellHost>();
            var firstFrame = false;
            var portableReady = !portable && !mailSettings;
            EventManager.RegisterClassHandler(typeof(Window), FrameworkElement.LoadedEvent,
                new RoutedEventHandler((sender, _) =>
                {
                    var window = (Window)sender;
                    // Окна отрисовываются как в обычном запуске, за пределами рабочего экрана.
                    window.Left = -10000;
                    window.Top = 0;
                    window.ShowInTaskbar = false;
                    Log("window", window.GetType().Name);
                }));
            CompositionTarget.Rendering += (_, _) =>
            {
                if (startupOnly && portableReady && !firstFrame && app.MainWindow is MainWindow { IsVisible: true, Opacity: > 0 } main)
                {
                    firstFrame = true;
                    Log("startup-state", main.WindowState.ToString());
                    Log("startup-content", shell.DisplayedOverlayContent?.GetType().Name ?? "none");
                    if (shell.DisplayedOverlayContent is MessagePanel clockPanel)
                        Log("startup-message", ((TextBox)clockPanel.FindName("MessageText")).Text);
                    if (portable)
                    {
                        var repo = host.Services.GetRequiredService<IReferenceRepository>();
                        var ids = repo.Query("SELECT [ID] FROM [Объекты]", Array.Empty<object?>()).Rows.Cast<DataRow>()
                            .Select(row => Convert.ToInt32(row[0])).ToArray();
                        Log("portable-database", JsonSerializer.Serialize(new {
                            Path = repo.ResolvedDbPath,
                            Objects = repo.GetObjectsInfo(ids).Select(o => new { o.Name, o.Quantity }).ToArray()
                        }));
                    }
                    app.Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(() => app.Shutdown()));
                    return;
                }
                if (startupOnly && app.Windows.OfType<SplashWindow>().FirstOrDefault() is { IsVisible: true } splash)
                    Log("splash-state", splash.WindowState.ToString());
                if (!restarting || firstFrame || app.MainWindow is not MainWindow { IsVisible: true, Opacity: > 0 }) return;
                firstFrame = true;
                Log("first-frame", shell.DisplayedOverlayContent is MessagePanel panel
                    ? ((TextBox)panel.FindName("MessageText")).Text : "NO_MESSAGE");
            };
            ShellHost.Shown += content =>
            {
                if (startupOnly) return;
                if (content is not MessagePanel panel)
                {
                    Log("overlay", content?.GetType().Name ?? "null");
                    return;
                }
                var text = ((TextBox)panel.FindName("MessageText")).Text;
                Log("message", text);
                if (text.StartsWith("Импортировать выбранные разделы", StringComparison.Ordinal)
                    || text.StartsWith("Очистить выбранные разделы", StringComparison.Ordinal))
                {
                    app.Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, new Action(() => shell.CloseModal(true)));
                }
                else if (text.StartsWith("База импортирована из файла:", StringComparison.Ordinal) || text == "База очищена.")
                {
                    // Render выше Background: сперва проверяем первый кадр с карточкой.
                    app.Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(() =>
                    {
                        shell.CloseModal(true);
                        if (restarting) app.Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle,
                            new Action(() => app.Shutdown()));
                    }));
                }
                else
                {
                    Log("unexpected-message", text);
                    app.Dispatcher.BeginInvoke(new Action(() => app.Shutdown(2)));
                }
            };
            app.Startup += (_, _) =>
            {
                if (portable)
                {
                    // В тестовой базе вход операторов выключен, поэтому включаем проверку
                    // контрольного файла явно, как при обычном запуске с операторами.
                    Log("portable-guard", DbGuard.CheckAtStartup(host.Services.GetRequiredService<IReferenceRepository>()).ToString());
                }
                if (portable && args.Contains("--seed-settings"))
                {
                    var repo = host.Services.GetRequiredService<IReferenceRepository>();
                    var subject = Convert.ToInt32(repo.Query("SELECT TOP 1 [ID] FROM [Справочник субъектов]", Array.Empty<object?>()).Rows[0][0]);
                    var catalog = repo.InsertReturningId("Справочник объектов", new Dictionary<string, object?> { ["Название"] = "Portable object" });
                    var now = DateTime.Now.AddMinutes(-5);
                    var moment = new DateTime(now.Year, now.Month, now.Day, now.Hour, now.Minute, now.Second);
                    var priceRequest = repo.PriceRequestHandler;
                    try
                    {
                        // Для тестового объекта цена не нужна; интерактивный запрос здесь
                        // запустил бы вложенный цикл Dispatcher до окончания подготовки данных.
                        repo.PriceRequestHandler = null;
                        repo.AddObjectsWithMerge(subject, null, moment, new[] { new ObjectAddData(catalog, moment, 7, null, null) },
                            Array.Empty<PhaseValueData>(), Array.Empty<PhaseValueData>());
                    }
                    finally { repo.PriceRequestHandler = priceRequest; }
                    var settings = UserSettings.Current;
                    settings.SavedReports.Add(new SavedReport { Name = "Portable balance" });
                    settings.SavedTraceReports.Add(new SavedTraceReport { Name = "Portable trace" });
                    settings.SavedForms.Add(new SavedForm { Name = "Portable form" });
                    settings.OperationDefaults["portable-marker"] = "saved";
                    if (!settings.Save()) throw new IOException("Не сохранён переносимый профиль");
                }
                if (mailSettings)
                    MailSettingsProbe.Run(host.Services, dir, args.Contains("--seed-mail-settings"), args.Contains("--mail-use-common"));
                portableReady = true;
                if (restarting || startupOnly) return;
                app.Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, new Action(() =>
                {
                    File.WriteAllText(Path.Combine(dir, "import-requested"), "");
                    Log("import-requested");
                    var parameters = host.Services.GetRequiredService<SystemParametersViewModel>();
                    if (clearing)
                    {
                        foreach (var section in parameters.DatabaseSections) section.Clear = section.Title == "Объекты и операции";
                        parameters.ClearDatabaseCommand.Execute(null);
                    }
                    else parameters.ImportDatabaseFrom(Arg("--import"));
                }));
            };
            app.Exit += (_, _) =>
            {
                if (portable) Log("portable-profile", JsonSerializer.Serialize(new {
                    Directory = UserSettings.SettingsDirectory, ProgramBase = AppInstance.IsProgramBase,
                    Pictures = ObjectPictures.Folder, Correspondence = DownloadFolder.Root,
                    Fallback = DownloadFolder.Default + Path.DirectorySeparatorChar,
                    Temporary = Path.Combine(UserSettings.SettingsDirectory, "Temp"),
                    TemplateFile = DefaultReports.FindFile(), TemplatePictures = DefaultPictures.FindFolder(),
                    Logs = DebugLog.Locations.Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries),
                    Balance = UserSettings.Current.SavedReports.Select(r => r.Name).ToArray(),
                    Trace = UserSettings.Current.SavedTraceReports.Select(r => r.Name).ToArray(),
                    Forms = UserSettings.Current.SavedForms.Select(r => r.Name).ToArray(),
                    Marker = UserSettings.Current.OperationDefaults.GetValueOrDefault("portable-marker")
                }));
                Log("exit");
            };
            var timeout = new DispatcherTimer { Interval = TimeSpan.FromSeconds(45) };
            timeout.Tick += (_, _) => { Log("timeout"); app.Shutdown(3); };
            timeout.Start();
            return app.Run();
        }
        catch (Exception ex)
        {
            Log("error", ex.ToString());
            return 1;
        }
    }
}
