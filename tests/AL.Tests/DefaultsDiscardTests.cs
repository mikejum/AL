using AL.Services;
using AL.ViewModels;
using Xunit;

namespace AL.Tests;

[Collection("Настройки программы")]
public sealed class DefaultsDiscardTests : IDisposable
{
    private readonly TestBase _db = new();
    public void Dispose() => _db.Dispose();

    [Theory]
    [InlineData(false, false, false)]
    [InlineData(false, true, false)]
    [InlineData(true, false, false)]
    [InlineData(true, true, false)]
    [InlineData(false, false, true)]
    [InlineData(false, true, true)]
    [InlineData(true, false, true)]
    [InlineData(true, true, true)]
    public void Повторный_выход_не_спрашивает_после_ответа_о_сохранении(bool service, bool form, bool save)
        => UiThread.Run(() =>
        {
            using var host = new MainHost(_db);
            var settings = (SettingsViewModel)host.Main.Nodes[2];
            var defaults = settings.Defaults;
            host.Main.Navigate(defaults);
            defaults.IsFormMode = form;
            var row = (service ? defaults.ServiceRows : defaults.UserRows).First(r => !r.IsLabour);
            var key = row.Key;
            var saved = UserSettings.HasDefault(key) ? UserSettings.GetDefault(key) : null;
            try
            {
                UserSettings.SetDefault(key, "Исходное значение");
                Assert.True(defaults.Load());
                row = (service ? defaults.ServiceRows : defaults.UserRows).Single(r => r.Key == key);
                defaults.ActiveTab = service ? 1 : 0;
                defaults.Current = row;
                if (form) row.ValueField.Value = "Изменённое значение";
                else row.Value = "Изменённое значение";
                Assert.True(defaults.HasChanges);
                if (!save) row.ValueField.Invalid = true;
                host.Dialog.Answer = save;
                var questions = host.Dialog.Confirms;

                host.Main.Navigate(settings.Children.OfType<SystemParametersViewModel>().Single());
                Assert.Equal(questions + 1, host.Dialog.Confirms);
                Assert.False(defaults.HasChanges);
                var expected = save ? "Изменённое значение" : "Исходное значение";
                Assert.Equal(expected, UserSettings.GetDefault(key));
                host.Main.Navigate(defaults);
                UiThread.DoEvents();
                Assert.Same(defaults, host.Main.SelectedContent);
                var restored = (service ? defaults.ServiceRows : defaults.UserRows).Single(r => r.Key == key);
                Assert.Equal(expected, restored.Value);
                Assert.Equal(expected, restored.ValueField.Value);
                Assert.False(restored.Dirty);
                Assert.False(restored.ValueField.Invalid);
                Assert.Same(restored, defaults.Current);
                Assert.Contains(restored.ValueField, defaults.FormFields);
                host.Main.Navigate(settings.Children.OfType<SystemParametersViewModel>().Single());
                Assert.Equal(questions + 1, host.Dialog.Confirms);
            }
            finally
            {
                if (saved is null) UserSettings.ClearDefault(key);
                else UserSettings.SetDefault(key, saved);
            }
        });
}
