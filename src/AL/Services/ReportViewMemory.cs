namespace AL.Services;

/// <summary>Отдельная память отображения каждого именованного отчёта; безымянная настройка имеет свой ключ.</summary>
public static class ReportViewMemory
{
    public const string BalanceMode = "Остатки и обороты: режим итога";
    public const string BalanceChartKind = "Остатки и обороты: вид диаграммы";
    public const string TraceChartKind = "Трассировка: вид диаграммы";
    public const string BalanceChart = "Остатки и обороты: диаграмма";
    public const string TraceMode = "Трассировка: режим итога";
    public const string TraceChart = "Трассировка: диаграмма";
    public const string TraceDetail = "Трассировка: детализация: режим";

    public static string Key(string prefix, string? reportName)
        => prefix + " · " + (string.IsNullOrWhiteSpace(reportName) ? "[без имени]" : reportName.Trim().ToUpperInvariant());

    public static void Copy(string sourceName, string newName, params string[] prefixes)
    {
        var modes = UserSettings.Current.ViewModeByReport;
        foreach (var prefix in prefixes)
            if (modes.TryGetValue(Key(prefix, sourceName), out var value))
                modes[Key(prefix, newName)] = value;
    }

    public static void Rename(string oldName, string newName, params string[] prefixes)
    {
        var modes = UserSettings.Current.ViewModeByReport;
        foreach (var prefix in prefixes)
        {
            var oldKey = Key(prefix, oldName);
            var newKey = Key(prefix, newName);
            if (oldKey != newKey && modes.TryGetValue(oldKey, out var value))
            {
                modes.Remove(oldKey);
                modes[newKey] = value;
            }
        }
    }
}
