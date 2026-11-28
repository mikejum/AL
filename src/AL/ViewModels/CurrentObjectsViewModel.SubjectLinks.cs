using System.Data;
using CommunityToolkit.Mvvm.ComponentModel;
using AL.Data;

namespace AL.ViewModels;

public partial class CurrentObjectsViewModel
{
    public const string LinkedStatusColumn = "СвязаноССубъектом";
    public sealed record SubjectLinkFilterChoice(bool? Value, string Text);
    public IReadOnlyList<SubjectLinkFilterChoice> SubjectLinkFilterChoices { get; } = new[]
    {
        new SubjectLinkFilterChoice(null, "Все"),
        new SubjectLinkFilterChoice(false, "Не связано"),
        new SubjectLinkFilterChoice(true, "Связано")
    };

    [ObservableProperty] private bool _showsSubjectLinkFilter;
    [ObservableProperty] private bool? _filterSubjectLink;

    partial void OnFilterSubjectLinkChanged(bool? value)
    {
        if (!_suppressReload) Load();
    }

    protected void RefreshSubjectLinkFilter()
    {
        ShowsSubjectLinkFilter = Repo.GetObjectLinkFields().Count > 0;
        if (!ShowsSubjectLinkFilter && FilterSubjectLink is not null)
        {
            var was = _suppressReload;
            _suppressReload = true;
            try { FilterSubjectLink = null; }
            finally { _suppressReload = was; }
        }
    }

    protected void AddSubjectLinkStatus(DataTable dt, IReadOnlyDictionary<int, IReadOnlyDictionary<string, int>> links)
    {
        var column = dt.Columns.Contains(LinkedStatusColumn)
            ? dt.Columns[LinkedStatusColumn]! : dt.Columns.Add(LinkedStatusColumn, typeof(bool));
        ServiceColumn.Mark(dt, LinkedStatusColumn);
        foreach (DataRow row in dt.Rows)
            row[column] = row["ID"] is not DBNull && links.TryGetValue(Convert.ToInt32(row["ID"]), out var map) && map.Count > 0;
        if (_probe is null && ShowsSubjectLinkFilter && FilterSubjectLink is bool selected)
            foreach (var row in dt.Rows.Cast<DataRow>().Where(r => (bool)r[column] != selected).ToList())
                dt.Rows.Remove(row);
    }
}
