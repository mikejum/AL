using System.Diagnostics;
using System.Data.OleDb;
using System.IO;
using System.Text.Json;
using AL.Services;
using Xunit;
using Xunit.Abstractions;

namespace AL.Tests;

[Collection("Настройки программы")]
public sealed class ImportRestartTests(ITestOutputHelper output)
{
    private sealed record Event(string phase, string name, string value, int pid);

    [Theory]
    [InlineData(ProcessWindowStyle.Normal)]
    [InlineData(ProcessWindowStyle.Minimized)]
    [InlineData(ProcessWindowStyle.Hidden, true)]
    public async Task Запуск_показывает_заставку_и_главное_окно_даже_с_командой_свернуть(ProcessWindowStyle style, bool customClock = false)
    {
        using var db = new TestBase();
        var dir = Directory.CreateDirectory(Path.Combine(UserSettings.SettingsDirectory, "startup-" + Guid.NewGuid().ToString("N"))).FullName;
        var working = db.Repo.ExportDatabase(Path.Combine(dir, "рабочая.accdb"));
        var start = new ProcessStartInfo(Path.Combine(AppContext.BaseDirectory, "StartupProbe", "AL.StartupProbe.exe"))
        {
            UseShellExecute = true, WindowStyle = style
        };
        foreach (var arg in new[] { "--base", working, "--probe-dir", dir, "--startup-only" }) start.ArgumentList.Add(arg);
        if (customClock) start.ArgumentList.Add("--custom-clock");
        using var process = Process.Start(start)!;
        try
        {
            using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(60));
            await process.WaitForExitAsync(deadline.Token);
            var events = File.ReadAllLines(Path.Combine(dir, "events.jsonl"))
                .Select(line => JsonSerializer.Deserialize<Event>(line)!).ToList();
            foreach (var e in events) output.WriteLine($"{e.name}: {e.value}");
            Assert.Equal(0, process.ExitCode);
            Assert.DoesNotContain(events, e => e.name is "error" or "timeout");
            Assert.Contains(events, e => e.name == "splash-state" && e.value == "Normal");
            Assert.Contains(events, e => e.name == "startup-state" && e.value != "Minimized");
            if (customClock)
                Assert.Equal("В Параметрах системы установлен произвольный текущий момент. Рекомендуется заменить его на системный.",
                    Assert.Single(events, e => e.name == "startup-message").value);
            else
                Assert.DoesNotContain(events, e => e.name == "startup-message");
        }
        finally
        {
            if (!process.HasExited) { process.Kill(entireProcessTree: true); await process.WaitForExitAsync(); }
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Импорт_и_очистка_подтверждение_перезапуск_сообщение_в_первом_кадре_без_заставки(bool clear)
    {
        using var db = new TestBase();
        const string marker = "Импортированная база";
        db.Repo.InsertReturningId("Справочник субъектов", new Dictionary<string, object?> { ["Имя"] = marker });
        // И источник, и рабочая база — отдельные временные файлы; профиль — TestSettingsIsolation.
        var dir = Directory.CreateDirectory(Path.Combine(UserSettings.SettingsDirectory, "startup-" + Guid.NewGuid().ToString("N"))).FullName;
        var imported = db.Repo.ExportDatabase(Path.Combine(dir, "источник.accdb"));
        var working = Path.Combine(dir, "рабочая.accdb");
        File.Copy(imported, working);
        if (!clear)
        using (var connection = new OleDbConnection($"Provider=Microsoft.ACE.OLEDB.12.0;Data Source={working};OLE DB Services=-4;"))
        {
            connection.Open();
            using var remove = new OleDbCommand("DELETE FROM [Справочник субъектов] WHERE [Имя] = ?", connection);
            remove.Parameters.AddWithValue("?", marker);
            Assert.Equal(1, remove.ExecuteNonQuery());
        }
        var start = new ProcessStartInfo(Path.Combine(AppContext.BaseDirectory, "StartupProbe", "AL.StartupProbe.exe"))
        {
            UseShellExecute = false, CreateNoWindow = true
        };
        foreach (var arg in new[] { "--base", working, "--probe-dir", dir, "--import", imported }) start.ArgumentList.Add(arg);
        if (clear) start.ArgumentList.Add("--clear");
        using var process = Process.Start(start)!;
        Process? child = null;
        try
        {
            using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(75));
            await process.WaitForExitAsync(deadline.Token);
            Assert.Equal(0, process.ExitCode);
            Assert.True(File.Exists(Path.Combine(dir, "import-requested")), "Приложение закрылось до начала импорта.");
            var childFile = Path.Combine(dir, "child.pid");
            using (var childStart = CancellationTokenSource.CreateLinkedTokenSource(deadline.Token))
            {
                childStart.CancelAfter(TimeSpan.FromSeconds(10));
                while (!File.Exists(childFile)) await Task.Delay(50, childStart.Token);
            }
            var childId = int.Parse(await File.ReadAllTextAsync(childFile, deadline.Token));
            try { child = Process.GetProcessById(childId); }
            catch (ArgumentException) { /* уже завершился */ }
            if (child is not null)
            {
                await child.WaitForExitAsync(deadline.Token);
                Assert.Equal(0, child.ExitCode);
            }
            var events = File.ReadAllLines(Path.Combine(dir, "events.jsonl"))
                .Select(line => JsonSerializer.Deserialize<Event>(line)!).ToList();
            Assert.DoesNotContain(events, e => e.name is "error" or "timeout" or "unexpected-message");
            var messages = events.Where(e => e.name == "message").ToList();
            Assert.Equal(2, messages.Count);
            Assert.Equal("initial", messages[0].phase);
            Assert.StartsWith(clear ? "Очистить выбранные разделы" : "Импортировать выбранные разделы", messages[0].value);
            Assert.Equal("restarted", messages[1].phase);
            if (clear)
            {
                Assert.Equal("Очистить выбранные разделы? Действие необратимо, программа после очистки будет перезагружена.", messages[0].value);
                Assert.Equal("База очищена.", messages[1].value);
            }
            else Assert.StartsWith($"База импортирована из файла: {imported}.", messages[1].value);
            Assert.NotEqual(messages[0].pid, messages[1].pid);
            Assert.True(events.FindIndex(e => e.phase == "initial" && e.name == "exit")
                < events.FindIndex(e => e.phase == "restarted" && e.name == "constructed"));
            Assert.DoesNotContain(events, e => e.phase == "restarted" && e.name == "window" && e.value == "SplashWindow");
            Assert.Equal(new[] { "MainWindow" }, events.Where(e => e.phase == "restarted" && e.name == "window").Select(e => e.value));
            Assert.Equal(messages[1].value, Assert.Single(events, e => e.name == "first-frame").value);
            Assert.Contains(events, e => e.phase == "restarted" && e.name == "exit");
            using var connection = new OleDbConnection($"Provider=Microsoft.ACE.OLEDB.12.0;Data Source={working};OLE DB Services=-4;");
            connection.Open();
            using var query = new OleDbCommand("SELECT COUNT(*) FROM [Справочник субъектов] WHERE [Имя] = ?", connection);
            query.Parameters.AddWithValue("?", marker);
            Assert.Equal(clear ? 0 : 1, Convert.ToInt32(query.ExecuteScalar()));
        }
        finally
        {
            if (!process.HasExited) { process.Kill(entireProcessTree: true); await process.WaitForExitAsync(); }
            var childFile = Path.Combine(dir, "child.pid");
            if (child is null && File.Exists(childFile))
            {
                try { child = Process.GetProcessById(int.Parse(File.ReadAllText(childFile))); }
                catch (ArgumentException) { /* процесс уже завершился */ }
            }
            if (child is not null)
            {
                if (!child.HasExited) { child.Kill(entireProcessTree: true); await child.WaitForExitAsync(); }
                child.Dispose();
            }
            var log = Path.Combine(dir, "events.jsonl");
            if (File.Exists(log))
                foreach (var line in File.ReadAllLines(log))
                {
                    var e = JsonSerializer.Deserialize<Event>(line)!;
                    output.WriteLine($"{e.phase}: {e.name}: {e.value}");
                }
        }
    }
}
