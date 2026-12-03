using AL.Services;
using AL.ViewModels;
using Xunit;

namespace AL.Tests;

[Collection("Настройки программы")]
public sealed class CustomClockWarningTests
{
    private sealed class Dialog : IDialogService
    {
        public List<string> Messages { get; } = new();
        public void ShowMessage(string message, string title = "AL") => Messages.Add(message);
        public void ShowError(string message, string title = "Ошибка") => throw new InvalidOperationException(message);
        public bool Confirm(string message, string title = "Подтверждение") => true;
        public string? Prompt(string message, string title = "AL", string initial = "") => null;
    }

    [Fact]
    public void Выбор_произвольного_момента_предупреждает_и_сохраняется()
    {
        using var db = new TestBase();
        var saved = UserSettings.Current.UseSystemTime;
        var custom = UserSettings.Current.CustomNow;
        try
        {
            UserSettings.Current.UseSystemTime = true;
            var state = new AppState();
            var dialog = new Dialog();
            _ = new SystemParametersViewModel(state, db.Repo, dialog);
            Assert.Empty(dialog.Messages);
            state.UseCustomTime = true;
            Assert.Equal("Устанавливать произвольный текущий момент не рекомендуется. Это может привести к конфликтам дат в Системе.",
                Assert.Single(dialog.Messages));
            Assert.False(UserSettings.Current.UseSystemTime);
            state.UseCustomTime = true;
            state.UseSystemTime = true;
            Assert.Single(dialog.Messages);
            state.UseCustomTime = true;
            Assert.Equal(2, dialog.Messages.Count);
        }
        finally
        {
            UserSettings.Current.UseSystemTime = saved;
            UserSettings.Current.CustomNow = custom;
            UserSettings.Current.Save();
            AppClock.UseSystemTime = true;
        }
    }
}
