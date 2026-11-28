using System.Data;
using AL.Services;

namespace AL.ViewModels;

/// <summary>
/// ДИАГРАММА РЯДОМ С ИТОГОМ (решения пользователя, 23.10.2026; ReportChart.cs) – как в «Остатках и оборотах»: строки дерева итога и его
/// числовые столбцы – в модель диаграммы при каждом новом итоге; «Итого» в диаграмму не входит. Показ помнится между сеансами
/// отдельно для каждого отчёта «Трассировки».
/// </summary>
public partial class TraceSetupViewModel
{
    public const string ChartShownKey = ReportViewMemory.TraceChart;
    private string ReportChartShownKey => ReportViewMemory.Key(ChartShownKey, ReportName);

    public ReportChartModel Chart { get; } = new();

    /// <summary>Строка таблицы итога → её номер в модели диаграммы.</summary>
    private readonly Dictionary<DataRow, int> _chartRows = new();

    /// <summary>Диаграмма показана (кнопка внизу окна итога).</summary>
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

    /// <summary>Диаграмма следует за текущей ячейкой: строка – выбранная, столбец – ячейки (не числовой – не меняет).</summary>
    public void FollowChart(string? columnKey)
    {
        if (ChartShown)
        {
            Chart.Follow(ResultSelected?.Row is { } r && _chartRows.TryGetValue(r, out var i) ? i : -1, columnKey);
        }
    }

    private void ReloadChart()
    {
        _chartRows.Clear();
        if (ChartShown && ChartSource(_chartRows) is { } source)
        {
            Chart.RememberAs(ReportViewMemory.Key(ReportViewMemory.TraceChartKind, ReportName));
            Chart.Load(source.Columns, source.Rows, ResultSelected?.Row is { } row && _chartRows.TryGetValue(row, out var index) ? index : null);
        }
    }

    /// <summary>Числовые столбцы и строки итога для диаграммы – и для диаграммы на листе «Формы» (23.10.2026); null – итога нет.</summary>
    public (List<ChartColumn> Columns, List<ChartRow> Rows)? ChartSource(Dictionary<DataRow, int>? index = null)
    {
        if (ResultView?.Table is not { } table || table.Columns.Count == 0)
        {
            return null;
        }

        var heads = table.ExtendedProperties[TraceColumnHead.TableKey] as IReadOnlyList<TraceColumnHead> ?? Array.Empty<TraceColumnHead>();
        var columns = heads.Where(h => table.Columns.Contains(h.Key))
            .GroupBy(h => h.Key).Select(g => g.First())
            .Select(h => new ChartColumn(h.Key,
                $"{Lang.T(TraceColumnHead.Group)}: {h.Field}" + (h.Unit.Length > 0 ? ", " + h.Unit : string.Empty)))
            .ToList();
        var label = table.Columns[0].ColumnName;
        var rows = new List<ChartRow>();
        foreach (DataRow dr in table.Rows)
        {
            if (table.Columns.Contains("__total") && dr["__total"] is int total && total == 1)
            {
                continue;
            }

            if (index is not null)
            {
                index[dr] = rows.Count;
            }

            var row = dr;
            rows.Add(new ChartRow(dr["__depth"] is int d ? d : 0, (dr[label]?.ToString() ?? string.Empty).Trim(' ', ' '),
                key => ChartCell.Parse(row[key]?.ToString())));
        }

        return (columns, rows);
    }
}
