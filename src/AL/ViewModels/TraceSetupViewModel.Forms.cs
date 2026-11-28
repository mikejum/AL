using System.Data;

namespace AL.ViewModels;

/// <summary>Строка итога «Трассировки» для ссылок форм: путь уровней (у «Итого» – пустой), подпись, значения по подписям столбцов.</summary>
public sealed record TraceResultLine(IReadOnlyList<string> Path, string Label, bool IsTotal, IReadOnlyDictionary<string, string> Cells);

/// <summary>
/// «ТРАССИРОВКА» В ФОРМЕ (этап 4 «Форм», 14.10.2026): отчёт строится в половине окна листа и для пересчёта ссылок – всегда уровнями
/// (<see cref="Embedded"/>), без окна «Сеть»; при пересчёте – без сообщений (<see cref="Quiet"/>), развёрнутым.
/// </summary>
public sealed partial class TraceSetupViewModel
{
    /// <summary>Отчёт живёт в форме: вывод уровнями всегда, окна «Сеть» нет.</summary>
    public bool Embedded { get; set; }

    /// <summary>Без сообщений (пересчёт ссылок): беда – исключением.</summary>
    public bool Quiet { get; set; }

    /// <summary>Построить итог в форме (без показа): true – итог на третьей странице.</summary>
    public bool RunEmbedded()
    {
        Embedded = true;
        RunMode = true;
        Show();
        return Page == ResultPage && ResultView is not null;
    }

    /// <summary>Подписи столбцов значений итога (порядок таблицы).</summary>
    public IReadOnlyList<string> ValueCaptions => _columns.Captions;

    /// <summary>Шапки числовых столбцов итога (поле, единица) – для шапки ссылки ярусами (15.10.2026).</summary>
    public IReadOnlyList<TraceColumnHead> ValueHeads
        => ResultView?.Table?.ExtendedProperties[TraceColumnHead.TableKey] as IReadOnlyList<TraceColumnHead>
           ?? System.Array.Empty<TraceColumnHead>();

    /// <summary>Подпись столбца строк (уровень) – шапка столбца подписей ссылки.</summary>
    public string LabelCaption
        => ResultView?.Table is { Columns.Count: > 0 } t ? t.Columns[0].ColumnName.TrimEnd() : string.Empty;

    /// <summary>Строка таблицы итога – в строку для ссылок (путь – с учётом провала).</summary>
    public TraceResultLine? LineOf(DataRowView? row)
    {
        if (row?.Row is not { } dr || !dr.Table.Columns.Contains("__row") || dr["__row"] is not int index)
        {
            return null;
        }

        var cells = new Dictionary<string, string>();
        for (var j = 0; j < _columns.Captions.Count && j + 1 < dr.Table.Columns.Count; j++)
        {
            cells[_columns.Captions[j]] = dr[j + 1]?.ToString() ?? string.Empty;
        }

        var label = (dr[0]?.ToString() ?? string.Empty).Trim();
        if (index < 0 || index >= _groups.Count)
        {
            return new TraceResultLine(System.Array.Empty<string>(), label, true, cells);
        }

        return new TraceResultLine(_groups[index].Key.ToList(), label, false, cells);
    }

    /// <summary>Все строки показанного итога (у развёрнутого – всех уровней).</summary>
    public List<TraceResultLine> ResultLines()
        => ResultView is null
            ? new List<TraceResultLine>()
            : ResultView.Cast<DataRowView>().Select(LineOf).OfType<TraceResultLine>().ToList();

    /// <summary>Подпись столбца таблицы итога по имени столбца данных (у двойника подписи уровня в конце пробел).</summary>
    public string? CaptionOfColumn(string? columnName)
        => columnName is null ? null : _columns.Captions.FirstOrDefault(c => c == columnName || c + " " == columnName);
}
