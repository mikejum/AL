using System.IO;
using System.Text.Json;
using AL.Services;
using Xunit;

namespace AL.Tests;

[Collection("Настройки программы")]
public sealed class TestSettingsIsolationTests
{
    [Fact]
    public void Настройки_и_формы_сохраняются_во_временной_папке_без_изменения_рабочего_профиля()
    {
        var workingDirectory = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "AL");
        var isolatedDirectory = UserSettings.DirectoryOverride;
        Assert.False(string.IsNullOrWhiteSpace(isolatedDirectory));
        var relative = Path.GetRelativePath(Path.GetTempPath(), isolatedDirectory!);
        Assert.False(Path.IsPathRooted(relative));
        Assert.DoesNotContain("..", relative.Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
        Assert.NotEqual(Path.GetFullPath(workingDirectory), Path.GetFullPath(isolatedDirectory!));
        Assert.Equal(Path.GetFullPath(isolatedDirectory!), Path.GetFullPath(UserSettings.SettingsDirectory));
        Assert.True(Directory.Exists(isolatedDirectory));

        // Только чтение рабочего профиля. Проверки изоляции выше выполняются ДО любой записи.
        var before = Snapshot(workingDirectory);
        var settings = UserSettings.Current;
        var currency = settings.MainCurrency;
        var forms = settings.SavedForms.ToList();
        var marker = "AL.Tests.Isolation." + Guid.NewGuid().ToString("N");
        try
        {
            settings.MainCurrency = marker;
            Assert.True(settings.Save());
            Assert.True(FormStore.Save(new SavedForm
            {
                Name = marker,
                Elements = new() { new FormElement { Text = marker } }
            }));

            var tag = AppInstance.Tag;
            var file = Path.Combine(isolatedDirectory!, tag.Length == 0 ? "settings.json" : $"settings-{tag}.json");
            Assert.True(File.Exists(file));
            using var json = JsonDocument.Parse(File.ReadAllText(file));
            Assert.Equal(marker, json.RootElement.GetProperty("MainCurrency").GetString());
            var form = Assert.Single(json.RootElement.GetProperty("SavedForms").EnumerateArray(),
                f => f.GetProperty("Name").GetString() == marker);
            Assert.Equal(marker, form.GetProperty("Elements")[0].GetProperty("Text").GetString());
            AssertUnchanged(before, Snapshot(workingDirectory));
        }
        finally
        {
            settings.MainCurrency = currency;
            settings.SavedForms = forms;
            FormStore.Reload();
            Assert.True(settings.Save());
        }
        AssertUnchanged(before, Snapshot(workingDirectory));
    }

    private sealed record FileSnapshot(byte[] Bytes, DateTime LastWrite);

    private static Dictionary<string, FileSnapshot> Snapshot(string directory)
        => Directory.Exists(directory)
            ? Directory.EnumerateFiles(directory, "settings*.json")
                .ToDictionary(Path.GetFileName, p => new FileSnapshot(File.ReadAllBytes(p), File.GetLastWriteTimeUtc(p)),
                    StringComparer.OrdinalIgnoreCase)!
            : new(StringComparer.OrdinalIgnoreCase);

    private static void AssertUnchanged(Dictionary<string, FileSnapshot> before, Dictionary<string, FileSnapshot> after)
    {
        Assert.Equal(before.Keys.OrderBy(k => k), after.Keys.OrderBy(k => k));
        foreach (var (name, snapshot) in before)
        {
            Assert.Equal(snapshot.Bytes, after[name].Bytes);
            Assert.Equal(snapshot.LastWrite, after[name].LastWrite);
        }
    }
}
