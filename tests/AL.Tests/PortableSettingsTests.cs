using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;
using AL.Services;
using AL.Data;
using Microsoft.Extensions.Options;
using Xunit;

namespace AL.Tests;

[Collection("Настройки программы")]
public sealed class PortableSettingsTests
{
    private static void WithLocalProfile(Action<string> action)
    {
        var isolated = UserSettings.DirectoryOverride;
        Assert.False(string.IsNullOrWhiteSpace(isolated));
        var folder = Path.Combine(isolated!, "portable-safety-" + Guid.NewGuid().ToString("N"));
        Assert.StartsWith(Path.GetFullPath(isolated!) + Path.DirectorySeparatorChar, Path.GetFullPath(folder));
        Directory.CreateDirectory(folder);
        var oldBase = AppInstance.BasePath;
        var oldProgram = AppInstance.IsProgramBase;
        void Set(string path, bool program)
        {
            typeof(AppInstance).GetProperty(nameof(AppInstance.BasePath))!.SetValue(null, path);
            typeof(AppInstance).GetProperty(nameof(AppInstance.IsProgramBase))!.SetValue(null, program);
        }
        try
        {
            Set(Path.Combine(folder, "base.accdb"), true);
            UserSettings.DirectoryOverride = folder;
            Assert.Equal(folder, UserSettings.SettingsDirectory);
            action(folder);
        }
        finally
        {
            UserSettings.DirectoryOverride = isolated;
            Set(oldBase, oldProgram);
            Directory.Delete(folder, recursive: true);
        }
    }

    private static UserSettings LoadProfile() => (UserSettings)typeof(UserSettings)
        .GetMethod("Load", BindingFlags.Static | BindingFlags.NonPublic)!.Invoke(null, null)!;

    [Fact]
    public void Одновременные_сохранения_не_теряют_профиль_и_не_оставляют_временных_файлов()
        => WithLocalProfile(folder =>
        {
            var settings = LoadProfile();
            settings.SavedReports = new() { new() { Name = "Проверка сохранения", FilterSubjectLink = true } };
            var results = new bool[16];
            Parallel.For(0, results.Length, i => results[i] = settings.Save());
            Assert.All(results, result => Assert.True(result));
            var restored = Assert.Single(LoadProfile().SavedReports);
            Assert.Equal("Проверка сохранения", restored.Name);
            Assert.True(restored.FilterSubjectLink);
            Assert.Empty(Directory.GetFiles(folder, "*.tmp"));
        });

    [Fact]
    public void Картинки_внешних_баз_разделяются_внутри_собственной_папки()
        => WithLocalProfile(folder =>
        {
            Assert.Equal(Path.Combine(folder, "pics"), ObjectPictures.FolderForDatabase(AppInstance.BasePath));
            var first = ObjectPictures.FolderForDatabase(Path.Combine(folder, "external-a", "base.accdb"));
            var second = ObjectPictures.FolderForDatabase(Path.Combine(folder, "external-b", "base.accdb"));
            Assert.StartsWith(Path.Combine(folder, "profiles") + Path.DirectorySeparatorChar, first);
            Assert.StartsWith(Path.Combine(folder, "profiles") + Path.DirectorySeparatorChar, second);
            Assert.NotEqual(first, second);
        });
    [Theory]
    [InlineData("base.accdb")]
    [InlineData(@".\base.accdb")]
    [InlineData(@"data\base.accdb")]
    public void Относительная_база_вычисляется_от_exe_и_совпадает_с_путём_репозитория(string configured)
    {
        var expected = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, configured));
        using var repo = new AccessReferenceRepository(Options.Create(new DatabaseOptions { Path = configured }));
        Assert.Equal(expected, AppInstance.ResolveDatabasePath(configured));
        Assert.Equal(expected, repo.ResolvedDbPath);
    }

    [Fact]
    public void Обычный_и_альтернативный_профили_без_переопределения_остаются_в_папке_exe()
        => WithLocalProfile(_ =>
        {
            UserSettings.DirectoryOverride = null;
            Assert.Equal(AppContext.BaseDirectory, UserSettings.SettingsDirectory);
            typeof(AppInstance).GetProperty(nameof(AppInstance.IsProgramBase))!.SetValue(null, false);
            var path = (string)typeof(UserSettings).GetProperty("FilePath", BindingFlags.Static | BindingFlags.NonPublic)!.GetValue(null)!;
            Assert.Equal(Path.Combine(AppContext.BaseDirectory, "settings-" + AppInstance.Tag + ".json"), path);
        });

    [Fact]
    public void Журнал_и_запасная_папка_не_уходят_во_внешние_каталоги()
    {
        var paths = (string[])typeof(DebugLog).GetMethod("BuildPaths", BindingFlags.Static | BindingFlags.NonPublic)!.Invoke(null, null)!;
        Assert.Equal(UserSettings.SettingsDirectory, Path.GetDirectoryName(Assert.Single(paths)));
        Assert.Equal(UserSettings.SettingsDirectory, DownloadFolder.Default);
    }

    [Fact]
    public void Промежуточная_копия_экспорта_создаётся_в_собственной_папке_и_удаляется()
    {
        using var db = new TestBase();
        var folder = Path.Combine(UserSettings.SettingsDirectory, "Temp");
        Directory.CreateDirectory(folder);
        using var created = new ManualResetEventSlim();
        using var watcher = new FileSystemWatcher(folder, "al-export-*.accdb");
        watcher.Created += (_, _) => created.Set();
        watcher.EnableRaisingEvents = true;
        var target = Path.Combine(UserSettings.SettingsDirectory, "export-" + Guid.NewGuid().ToString("N") + ".accdb");
        try
        {
            db.Repo.ExportDatabase(target);
            Assert.True(created.Wait(TimeSpan.FromSeconds(5)));
            Assert.True(File.Exists(target));
            Assert.Empty(Directory.GetFiles(folder, "al-export-*.accdb"));
        }
        finally { if (File.Exists(target)) File.Delete(target); }
    }
    [Fact]
    public void Локальный_файл_перечитывает_и_заменяет_настройки_отчёты_и_формы()
        => WithLocalProfile(folder =>
        {
            var settings = new UserSettings {
                OperationDefaults = new() { ["Проверка"] = "Первый" },
                SavedReports = new() { new() { Name = "Остатки" } },
                SavedTraceReports = new() { new() { Name = "История" } },
                SavedForms = new() { new() { Name = "Форма", Elements = new() { new() { Text = "Первый" } } } }
            };
            Assert.True(settings.Save());
            var loaded = LoadProfile();
            Assert.Equal("Первый", loaded.OperationDefaults["Проверка"]);
            Assert.Equal("Остатки", Assert.Single(loaded.SavedReports).Name);
            Assert.Equal("История", Assert.Single(loaded.SavedTraceReports).Name);
            Assert.Equal("Первый", Assert.Single(Assert.Single(loaded.SavedForms).Elements).Text);
            loaded.OperationDefaults["Проверка"] = "Второй";
            loaded.SavedForms[0].Elements[0].Text = "Второй";
            Assert.True(loaded.Save());
            var repeated = LoadProfile();
            Assert.Equal("Второй", repeated.OperationDefaults["Проверка"]);
            Assert.Equal("Второй", repeated.SavedForms[0].Elements[0].Text);
            Assert.True(File.Exists(Path.Combine(folder, "settings.json")));
            Assert.False(File.Exists(Path.Combine(folder, "settings.json.tmp")));
            Assert.Empty(Directory.GetFiles(folder, "settings-*.json"));
        });

    [Fact]
    public void Повреждённый_локальный_профиль_не_перезаписывается_и_сохраняется_в_bad()
        => WithLocalProfile(folder =>
        {
            var path = Path.Combine(folder, "settings.json");
            const string broken = "{незавершённый профиль";
            File.WriteAllText(path, broken);
            var loaded = LoadProfile();
            Assert.True(loaded.LoadFailed);
            Assert.False(loaded.Save());
            Assert.Equal(broken, File.ReadAllText(path));
            Assert.Equal(broken, File.ReadAllText(path + ".bad"));
            Assert.Empty(Directory.GetFiles(folder, "*.tmp"));
        });

    [Fact]
    public void Ошибка_записи_локального_профиля_не_оставляет_временный_файл()
        => WithLocalProfile(folder =>
        {
            var path = Path.Combine(folder, "settings.json");
            Directory.CreateDirectory(path); // Имитируем недоступное назначение без изменения прав Windows.
            Assert.False(new UserSettings().Save());
            Assert.True(Directory.Exists(path));
            Assert.Empty(Directory.GetFiles(folder, "*.tmp"));
            Assert.Equal(folder, UserSettings.SettingsDirectory);
        });

    [Fact]
    public void Изоляция_тестов_перенаправляет_фактическую_запись_готовой_версии()
        => WithLocalProfile(folder =>
        {
            var isolated = Path.Combine(folder, "override");
            UserSettings.DirectoryOverride = isolated;
            Assert.True(new UserSettings().Save());
            Assert.True(File.Exists(Path.Combine(isolated, "settings.json")));
            Assert.False(File.Exists(Path.Combine(folder, "settings.json")));
        });
    [Fact]
    public void Тестовая_папка_имеет_приоритет_и_обычные_базы_сохраняют_раздельные_профили()
    {
        var directory = UserSettings.DirectoryOverride;
        Assert.False(string.IsNullOrWhiteSpace(directory));
        var oldBase = AppInstance.BasePath;
        var oldProgram = AppInstance.IsProgramBase;
        void Set(string path, bool program)
        {
            typeof(AppInstance).GetProperty(nameof(AppInstance.BasePath))!.SetValue(null, path);
            typeof(AppInstance).GetProperty(nameof(AppInstance.IsProgramBase))!.SetValue(null, program);
        }
        string FilePath() => (string)typeof(UserSettings).GetProperty("FilePath", BindingFlags.NonPublic | BindingFlags.Static)!.GetValue(null)!;
        try
        {
            Set(Path.Combine(directory!, "program", "base.accdb"), true);
            Assert.Equal(directory, UserSettings.SettingsDirectory);
            Assert.Equal(Path.Combine(directory!, "settings.json"), FilePath());
            Set(Path.Combine(directory!, "a.accdb"), false);
            var first = FilePath();
            Assert.Equal(Path.Combine(directory!, "settings-" + AppInstance.Tag + ".json"), first);
            Set(Path.Combine(directory!, "b.accdb"), false);
            Assert.NotEqual(first, FilePath());
        }
        finally { Set(oldBase, oldProgram); }
    }

    [Theory]
    [InlineData("base.accdb")]
    [InlineData(@".\base.accdb")]
    [InlineData(@"data\base.accdb")]
    public async Task Своя_папка_сохраняет_базу_настройки_отчёты_и_формы_после_перезапуска_и_копирования(string databasePath)
    {
        using var db = new TestBase();
        var root = Path.Combine(UserSettings.DirectoryOverride!, "portable-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        var source = Path.Combine(AppContext.BaseDirectory, "StartupProbe");
        var repository = new DirectoryInfo(AppContext.BaseDirectory);
        while (repository is not null && !File.Exists(Path.Combine(repository.FullName, "release", "default-reports.json"))) repository = repository.Parent;
        Assert.NotNull(repository);
        var first = Path.Combine(root, "first");
        var second = Path.Combine(root, "second");
        var moved = Path.Combine(root, "moved");
        var launcher = Path.Combine(root, "launcher");
        Directory.CreateDirectory(launcher);
        void Copy(string from, string to, bool updateBinaries = false)
        {
            Directory.CreateDirectory(to);
            foreach (var file in Directory.EnumerateFiles(from, "*", SearchOption.AllDirectories))
            {
                if (updateBinaries && Path.GetFileName(file) is "base.accdb" or "settings.json" or "appsettings.json" or "default-reports.json") continue;
                var target = Path.Combine(to, Path.GetRelativePath(from, file));
                Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                File.Copy(file, target, overwrite: updateBinaries);
            }
        }
        void Prepare(string folder)
        {
            Copy(source, folder);
            var database = AppInstance.ResolveDatabasePath(Path.Combine(folder, databasePath));
            Directory.CreateDirectory(Path.GetDirectoryName(database)!);
            db.Repo.ExportDatabase(database);
            File.Copy(Path.Combine(repository!.FullName, "release", "default-reports.json"), Path.Combine(folder, "default-reports.json"), overwrite: true);
            var path = Path.Combine(folder, "appsettings.json");
            var config = JsonNode.Parse(File.ReadAllText(path))!;
            config["Database"]!["Path"] = databasePath;
            File.WriteAllText(path, config.ToJsonString());
        }
        async Task<JsonElement> Run(string folder, bool seed)
        {
            var log = Path.Combine(root, "log-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(log);
            var start = new ProcessStartInfo(Path.Combine(folder, "AL.StartupProbe.exe")) {
                WorkingDirectory = launcher, UseShellExecute = false, CreateNoWindow = true };
            foreach (var arg in new[] { "--portable-settings", "--probe-dir", log }) start.ArgumentList.Add(arg);
            if (seed) start.ArgumentList.Add("--seed-settings");
            using var process = Process.Start(start)!;
            try
            {
                using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(75));
                await process.WaitForExitAsync(deadline.Token);
                var lines = File.ReadAllLines(Path.Combine(log, "events.jsonl"));
                Assert.True(process.ExitCode == 0, string.Join(Environment.NewLine, lines));
                var events = lines.Select(line => JsonSerializer.Deserialize<JsonElement>(line)).ToArray();
                Assert.DoesNotContain(events, e => e.GetProperty("name").GetString() is "error" or "timeout" or "unexpected-message");
                var profile = JsonSerializer.Deserialize<JsonElement>(Assert.Single(events, e => e.GetProperty("name").GetString() == "portable-profile").GetProperty("value").GetString()!);
                Assert.True(profile.GetProperty("ProgramBase").GetBoolean());
                Assert.Equal(folder, Path.TrimEndingDirectorySeparator(profile.GetProperty("Directory").GetString()!));
                Assert.True(File.Exists(Path.Combine(folder, "settings.json")));
                Assert.NotEmpty(Directory.GetFiles(folder, "dbguard-*.dat"));
                Assert.Equal(bool.FalseString, Assert.Single(events, e => e.GetProperty("name").GetString() == "portable-guard").GetProperty("value").GetString());
                var database = JsonSerializer.Deserialize<JsonElement>(Assert.Single(events, e => e.GetProperty("name").GetString() == "portable-database").GetProperty("value").GetString()!);
                Assert.Equal(Path.GetFullPath(Path.Combine(folder, databasePath)), database.GetProperty("Path").GetString());
                if (seed || folder != second)
                {
                    var item = Assert.Single(database.GetProperty("Objects").EnumerateArray(), o => o.GetProperty("Name").GetString() == "Portable object");
                    Assert.Equal(7, item.GetProperty("Quantity").GetInt32());
                }
                else Assert.DoesNotContain(database.GetProperty("Objects").EnumerateArray(), o => o.GetProperty("Name").GetString() == "Portable object");
                Assert.Empty(Directory.GetFiles(launcher, "*", SearchOption.AllDirectories));
                foreach (var property in new[] { "Pictures", "Correspondence", "Fallback", "Temporary", "TemplateFile", "TemplatePictures" })
                    Assert.StartsWith(folder + Path.DirectorySeparatorChar, profile.GetProperty(property).GetString());
                foreach (var location in profile.GetProperty("Logs").EnumerateArray())
                    Assert.StartsWith(folder + Path.DirectorySeparatorChar, location.GetString());
                Assert.Empty(Directory.GetFiles(folder, "settings-*.json"));
                return profile;
            }
            finally
            {
                if (!process.HasExited) { process.Kill(entireProcessTree: true); await process.WaitForExitAsync(); }
            }
        }
        static void Check(JsonElement profile)
        {
            Assert.Contains("Portable balance", profile.GetProperty("Balance").EnumerateArray().Select(e => e.GetString()));
            Assert.Contains("Portable trace", profile.GetProperty("Trace").EnumerateArray().Select(e => e.GetString()));
            Assert.Contains("Portable form", profile.GetProperty("Forms").EnumerateArray().Select(e => e.GetString()));
            Assert.Equal("saved", profile.GetProperty("Marker").GetString());
        }
        try
        {
            Prepare(first);
            Prepare(second);
            Check(await Run(first, true));
            Check(await Run(first, false));
            Copy(source, first, updateBinaries: true);
            Check(await Run(first, false));
            Copy(first, moved);
            Check(await Run(moved, false));
            var independent = await Run(second, false);
            Assert.DoesNotContain("Portable balance", independent.GetProperty("Balance").EnumerateArray().Select(e => e.GetString()));
            Assert.DoesNotContain("Portable trace", independent.GetProperty("Trace").EnumerateArray().Select(e => e.GetString()));
            Assert.DoesNotContain("Portable form", independent.GetProperty("Forms").EnumerateArray().Select(e => e.GetString()));
            Assert.Equal(JsonValueKind.Null, independent.GetProperty("Marker").ValueKind);
            Assert.Equal(12, independent.GetProperty("Balance").GetArrayLength());
            Assert.Equal(11, independent.GetProperty("Trace").GetArrayLength());
            Assert.Equal(0, independent.GetProperty("Forms").GetArrayLength());
        }
        finally { Directory.Delete(root, recursive: true); }
    }
}
