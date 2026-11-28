using AL.Services;

namespace AL.Tests;

/// <summary>Явный начальный выбор теста с восстановлением памяти предыдущего сценария.</summary>
internal sealed class TestViewMode : IDisposable
{
    private readonly string _key;
    private readonly int? _previous;

    public TestViewMode(string key, int value)
    {
        _key = key;
        _previous = UserSettings.Current.ViewModeByReport.TryGetValue(key, out var previous) ? previous : null;
        UserSettings.Current.SetViewMode(key, value);
    }

    public void Dispose()
    {
        if (_previous is int value) UserSettings.Current.SetViewMode(_key, value);
        else UserSettings.Current.ViewModeByReport.Remove(_key);
        UserSettings.Current.Save(); // Только профиль TestSettingsIsolation.
    }
}
