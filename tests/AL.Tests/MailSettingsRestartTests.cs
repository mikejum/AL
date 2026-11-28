using System.Diagnostics;
using System.IO;
using System.Text.Json;
using AL.Services;
using Xunit;

namespace AL.Tests;

[Collection("Настройки программы")]
public sealed class MailSettingsRestartTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Общие_папки_и_индивидуальные_настройки_сохраняются_в_новом_процессе(bool useCommon)
    {
        using var db = new TestBase();
        var dir = Directory.CreateDirectory(Path.Combine(UserSettings.SettingsDirectory, "mail-restart-" + Guid.NewGuid().ToString("N"))).FullName;
        var working = db.Repo.ExportDatabase(Path.Combine(dir, "working.accdb"));
        async Task Run(bool seed)
        {
            var start = new ProcessStartInfo(Path.Combine(AppContext.BaseDirectory, "StartupProbe", "AL.StartupProbe.exe"))
                { UseShellExecute = false, CreateNoWindow = true };
            foreach (var arg in new[] { "--base", working, "--probe-dir", dir, "--mail-settings" }) start.ArgumentList.Add(arg);
            if (seed) start.ArgumentList.Add("--seed-mail-settings");
            if (useCommon) start.ArgumentList.Add("--mail-use-common");
            using var process = Process.Start(start)!;
            try
            {
                using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(60));
                await process.WaitForExitAsync(deadline.Token);
                Assert.True(process.ExitCode == 0, $"Пробник завершился с кодом {process.ExitCode}:\n"
                    + File.ReadAllText(Path.Combine(dir, "events.jsonl")));
            }
            finally
            {
                if (!process.HasExited) { process.Kill(entireProcessTree: true); await process.WaitForExitAsync(); }
            }
        }
        await Run(seed: true);
        await Run(seed: false);
        var seeded = JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(File.ReadAllText(Path.Combine(dir, "mail-seeded.json")))!;
        var reloaded = JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(File.ReadAllText(Path.Combine(dir, "mail-reloaded.json")))!;
        Assert.NotEqual(seeded["Pid"].GetInt32(), reloaded["Pid"].GetInt32());
        foreach (var key in seeded.Keys.Where(key => key != "Pid"))
            Assert.Equal(seeded[key].GetRawText(), reloaded[key].GetRawText());
        Assert.Equal(working, reloaded["Base"].GetString());
        Assert.Equal(Path.Combine(dir, "settings"), reloaded["Profile"].GetString());
        foreach (var pair in new[] { ("CommonIncoming", "common-in"), ("CommonOutgoing", "common-out"),
                     ("Incoming", "individual-in"), ("Outgoing", "individual-out") })
            Assert.Equal(Path.Combine(dir, pair.Item2), reloaded[pair.Item1].GetString());
        Assert.Equal(!useCommon, reloaded["Individual"].GetBoolean());
        foreach (var key in new[] { "Sync", "Rename", "CreateFields" }) Assert.True(reloaded[key].GetBoolean());
        Assert.Equal(useCommon ? null : Path.Combine(dir, "individual-in"), reloaded["EffectiveIncoming"].GetString());
        Assert.Equal(useCommon ? null : Path.Combine(dir, "individual-out"), reloaded["EffectiveOutgoing"].GetString());
        Assert.DoesNotContain(File.ReadAllLines(Path.Combine(dir, "events.jsonl")), line =>
            line.Contains("\"name\":\"error\"") || line.Contains("\"name\":\"timeout\""));
    }
}
