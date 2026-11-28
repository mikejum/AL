using AL.Services;

namespace AL.ViewModels;

/// <summary>
/// ДИАГРАММА РЯДОМ С ТАБЛИЦЕЙ (решения пользователя, 23.10.2026; ReportChart.cs): строки и числовые столбцы отчёта – в модель диаграммы
/// после каждой пересборки. Показ диаграммы помнится между сеансами отдельно для каждого отчёта.
/// </summary>
public sealed partial class BalanceReportViewModel
{
    public const string ChartShownKey = ReportViewMemory.BalanceChart;
    private string ReportChartShownKey => ReportViewMemory.Key(ChartShownKey, _reportName);

    public ReportChartModel Chart { get; } = new();

    /// <summary>Диаграмма показана (кнопка внизу окна).</summary>
    public bool ChartShown
    {
        get => UserSettings.Current.GetViewMode(ReportChartShownKey, UserSettings.Current.GetViewMode(ChartShownKey, 0)) == 1;
        set
        {
            if (value == ChartShown)
            {
                return;
            }

            UserSettings.Current.SetViewMode(ReportChartShownKey, value ? 1 : 0);
            UserSettings.Current.Save();
            OnPropertyChanged();
            if (value)
            {
                ReloadChart();
                FollowChart(null);
            }
        }
    }

    /// <summary>Диаграмма следует за текущей ячейкой: строка – выбранная, столбец – ключ столбца ячейки (не числовой – не меняет).</summary>
    public void FollowChart(string? columnKey)
    {
        if (ChartShown)
        {
            Chart.Follow(Selected?.Index ?? -1, columnKey);
        }
    }

    private void ReloadChart()
    {
        if (!ChartShown)
        {
            return;
        }

        var (columns, rows) = ChartSource();
        Chart.RememberAs(ReportViewMemory.Key(ReportViewMemory.BalanceChartKind, _reportName));
        Chart.Load(columns, rows, Selected?.Index);
    }

    /// <summary>Числовые столбцы и строки отчёта для диаграммы – и для диаграммы на листе «Формы» (23.10.2026), независимо от её показа.</summary>
    public (List<ChartColumn> Columns, List<ChartRow> Rows) ChartSource()
    {
        var columns = Columns
            .Where(c => c.RightAlign && _display.Columns.Contains(c.Key + SortSuffix))
            .Select(c => new ChartColumn(c.Key, ChartCaption(c)))
            .ToList();
        var rows = new List<ChartRow>();
        for (var i = 0; i < _allRows.Count && i < _display.Rows.Count; i++)
        {
            var dr = _display.Rows[i];
            rows.Add(new ChartRow(i < _rowIndent.Count ? _rowIndent[i] : 0, _allRows[i].Label.Trim(' ', ' '),
                key => ChartCell.Parse(Cell(dr, key), dr[key + SortSuffix] is decimal n ? n : null)));
        }

        return (columns, rows);
    }

    /// <summary>Подпись столбца одной строкой: [комбинация · ] измеритель: поле, единица.</summary>
    private static string ChartCaption(ReportColumn c)
    {
        var measure = string.IsNullOrEmpty(c.GroupLine2) ? c.GroupLine1 : $"{c.GroupLine1} {c.GroupLine2}";
        var field = c.UnitLine.Length > 0 ? $"{c.FieldCaption}, {c.UnitLine}" : c.FieldCaption;
        var combo = c.ComboLine.Length > 0 ? c.ComboLine.Replace("\n", " / ", StringComparison.Ordinal) + " · " : string.Empty;
        return $"{combo}{measure}: {field}";
    }
}
