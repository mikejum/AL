using AL.Services;
using AL.Data;

namespace AL.ViewModels;

/// <summary>
/// Столбец отчёта для ссылок: ключ данных, полная подпись (по ней ищется прежде ключа), короткая – подсказка; <see cref="Header"/> – шапка
/// ярусами сверху вниз, как в отчёте (вынесенное свойство, «Остаток», поле, единица).
/// </summary>
public sealed record LinkColumn(string Key, string Caption, string ShortCaption, IReadOnlyList<string> Header, bool IsText = false);

/// <summary>Строка отчёта для ссылок: путь уровней (у «Итого» пустой), подпись, значения по ключам столбцов.</summary>
public sealed record LinkLine(IReadOnlyList<string> Path, string Label, bool IsTotal, IReadOnlyDictionary<string, string> Cells);

/// <summary>Отчёт глазами ссылок – общий вид «Остатков и оборотов» и «Трассировки»; <see cref="LabelCaption"/> – шапка столбца строк.</summary>
public sealed record LinkTable(IReadOnlyList<LinkColumn> Columns, IReadOnlyList<LinkLine> Lines, string LabelCaption = "")
{
    /// <summary>Шапка – обычная строка таблицы (таблица «Формы»): своей шапки ярусами у столбцов нет.</summary>
    public bool HeaderIsLine { get; init; }
}

/// <summary>Строка таблицы «Формы» по номеру (0 – заголовочная строка) – для выделенного в режиме «Форма».</summary>
public sealed record FormLineRef(int Index);

/// <summary>
/// ВЫДЕЛЕННОЕ В ОТЧЁТЕ ПОЛОВИНЫ ОКНА (решение пользователя, 15.10.2026): вид (ячейка, блок, строки, столбцы), строки (ReportRow либо
/// TraceResultLine) и столбцы (ключи; у «Трассировки» – имена столбцов таблицы итога).
/// </summary>
public sealed record LinkPick(string Kind, IReadOnlyList<object> Rows, IReadOnlyList<string> Columns)
{
    /// <summary>Выделено в режиме «Форма» отчёта: строки – FormLineRef, столбцы – ключи таблицы «Формы».</summary>
    public bool FormView { get; init; }

    public static LinkPick Of(string kind, object? row, string? column)
        => new(kind, row is null ? Array.Empty<object>() : new[] { row }, column is null ? Array.Empty<string>() : new[] { column });
}

/// <summary>
/// ЖИВЫЕ ССЫЛКИ ФОРМ (решения пользователя, 14.10.2026): этап 3 – «Остатки и обороты», этап 4 – «Трассировка» (по объектам, которые
/// ссылка помнит). Ссылка помнит отчёт (ключ, запасной путь – имя), пути строк по уровням и столбцы; при открытии листа и при
/// выгрузке отчёт строится заново – развёрнутым, без провала (все строки всех уровней), – и значения берутся по адресу.
/// ВЫДЕЛЕНИЕ КАК В ЭКСЕЛЕ (решение пользователя, 15.10.2026): ячейка и блок – только значения, без шапки и подписей; строки – шапка и
/// строки целиком (все столбцы отчёта); столбцы – шапка и строки того же уровня под тем же родителем. Шапка – ярусами, как в отчёте.
/// Не нашлось – прочерк и пометка.
/// </summary>
public sealed class FormLinks
{
    /// <summary>Значение, которого нет (строка или столбец пропали, отчёт не строится).</summary>
    public const string Missing = "—";

    private readonly Func<SavedReport, BalanceReportViewModel?> _build;
    private readonly Func<SavedTraceReport, IReadOnlyList<int>, string, TraceSetupViewModel?>? _buildTrace;
    private readonly Dictionary<string, LinkTable?> _built = new(StringComparer.Ordinal);
    private readonly Dictionary<string, object?> _reports = new(StringComparer.Ordinal);

    /// <param name="build">Построить сохранённый отчёт «Остатков и оборотов» развёрнутым, без сообщений (SavedReportsViewModel.Build).</param>
    /// <param name="buildTrace">Построить отчёт «Трассировки» по объектам (уровнями, развёрнутым, без сообщений); null – не строится.</param>
    public FormLinks(Func<SavedReport, BalanceReportViewModel?> build,
        Func<SavedTraceReport, IReadOnlyList<int>, string, TraceSetupViewModel?>? buildTrace = null)
    {
        _build = build;
        _buildTrace = buildTrace;
    }

    /// <summary>Ключ отчёта – заводится при первой ссылке (у прежних отчётов его нет) и сохраняется в настройках.</summary>
    public static string EnsureId(SavedReport report)
    {
        if (string.IsNullOrWhiteSpace(report.Id))
        {
            report.Id = Guid.NewGuid().ToString("N");
            UserSettings.Current.Save();
        }

        return report.Id!;
    }

    /// <summary>То же у отчёта «Трассировки».</summary>
    public static string EnsureId(SavedTraceReport report)
    {
        if (string.IsNullOrWhiteSpace(report.Id))
        {
            report.Id = Guid.NewGuid().ToString("N");
            UserSettings.Current.Save();
        }

        return report.Id!;
    }

    /// <summary>Отчёт «Остатков и оборотов» ссылки: по ключу, иначе по имени.</summary>
    public static SavedReport? ReportOf(FormElement link)
    {
        var reports = UserSettings.Current.SavedReports ?? new List<SavedReport>();
        return (!string.IsNullOrWhiteSpace(link.ReportId)
                   ? reports.FirstOrDefault(r => string.Equals(r.Id, link.ReportId, StringComparison.Ordinal))
                   : null)
               ?? reports.FirstOrDefault(r => string.Equals(r.Name, link.ReportName, StringComparison.CurrentCultureIgnoreCase));
    }

    /// <summary>Отчёт «Трассировки» ссылки: по ключу, иначе по имени.</summary>
    public static SavedTraceReport? TraceReportOf(FormElement link)
    {
        var reports = UserSettings.Current.SavedTraceReports ?? new List<SavedTraceReport>();
        return (!string.IsNullOrWhiteSpace(link.ReportId)
                   ? reports.FirstOrDefault(r => string.Equals(r.Id, link.ReportId, StringComparison.Ordinal))
                   : null)
               ?? reports.FirstOrDefault(r => string.Equals(r.Name, link.ReportName, StringComparison.CurrentCultureIgnoreCase));
    }

    /// <summary>Полная подпись столбца «Остатков и оборотов»: значения заголовка, группа, поле с единицей – через « / ».</summary>
    public static string CaptionOf(ReportColumn column)
        => string.Join(" / ", new[] { column.ComboLine, column.GroupLine1, column.GroupLine2, column.FieldWithUnit(column.FieldCaption) }
            .Where(s => !string.IsNullOrWhiteSpace(s)));

    /// <summary>Короткая подпись столбца – поле с единицей и группа (подсказка).</summary>
    public static string ShortCaptionOf(ReportColumn column)
        => string.Join(" ", new[] { column.FieldWithUnit(column.FieldCaption), Bracket(column.GroupLine1) }.Where(s => s.Length > 0));

    private static string Bracket(string? s) => string.IsNullOrWhiteSpace(s) ? string.Empty : "(" + s.Trim().Trim('←', '→', ' ') + ")";

    /// <summary>
    /// Шапка столбца ярусами – те же строки, что рисует отчёт (BalanceReportView.MakeHeader): вынесенные в заголовок значения, меры
    /// («←Остаток»), сокращение поля, единица (если она есть хоть у одного столбца отчёта – строка у всех).
    /// </summary>
    public static IReadOnlyList<string> HeaderOf(ReportColumn column, bool withUnits)
    {
        var lines = new List<string>();
        if (!string.IsNullOrEmpty(column.ComboLine))
        {
            lines.AddRange(column.ComboLine.Split('\n'));
        }

        if (column.GroupLine1.Length > 0)
        {
            lines.Add(Lang.T(column.GroupLine1));
        }

        if (!string.IsNullOrEmpty(column.GroupLine2))
        {
            lines.Add(Lang.T(column.GroupLine2));
        }

        lines.Add(AL.Views.BalanceReportView.Abbrev(column.FieldCaption));
        if (withUnits)
        {
            lines.Add(column.UnitLine);
        }

        return lines;
    }

    /// <summary>Столбцы значений отчёта – числа; подпись строки («char») и приклеенные свойства ссылкой не бывают.</summary>
    public static List<ReportColumn> ValueColumns(BalanceReportViewModel report)
        => report.Columns.Where(c => c.Key != "char" && c.RightAlign).ToList();

    /// <summary>Ключ столбца подписей строк («Трассировка»; у «Остатков и оборотов» – «char»).</summary>
    public const string LabelKey = "__label";

    /// <summary>
    /// «Остатки и обороты» глазами ссылок. ВСЕ СТОЛБЦЫ ТАБЛИЦЫ (решение пользователя, 15.10.2026): и подпись строки («char», с отступом
    /// уровня), и приклеенные свойства – ячейки, как числа; их шапка – имя поля на всю высоту шапки.
    /// </summary>
    public static LinkTable TableOf(BalanceReportViewModel report)
    {
        var withUnits = report.Columns.Any(c => c.UnitLine.Length > 0);
        var columns = report.Columns.Select(c => c.Key != "char" && c.RightAlign
            ? new LinkColumn(c.Key, CaptionOf(c), ShortCaptionOf(c), HeaderOf(c, withUnits))
            : new LinkColumn(c.Key, Lang.Field(c.FieldCaption), Lang.Field(c.FieldCaption), new[] { Lang.Field(c.FieldCaption) }, true)).ToList();
        var label = report.Columns.FirstOrDefault(c => c.Key == "char")?.FieldCaption ?? string.Empty;
        return new LinkTable(columns, report.Rows.Select(r =>
        {
            var cells = new Dictionary<string, string>(r.Cells) { ["char"] = r.Label.TrimEnd() };
            return new LinkLine(r.Path, r.Label.Trim(), false, cells);
        }).ToList(), Lang.Field(label));
    }

    /// <summary>«Трассировка» (вывод уровнями) глазами ссылок: ключ столбца – его подпись; шапка – «Остатки», поле, единица.</summary>
    public static LinkTable TableOf(TraceSetupViewModel report)
    {
        var heads = report.ValueHeads;
        var withUnits = heads.Any(h => h.Unit.Length > 0);
        var columns = report.ValueCaptions.Select(c =>
        {
            var head = heads.FirstOrDefault(h => h.Key == c);
            IReadOnlyList<string> header = head is null
                ? new[] { c }
                : withUnits
                    ? new[] { Lang.T(TraceColumnHead.Group), AL.Views.BalanceReportView.Abbrev(head.Field), head.Unit }
                    : new[] { Lang.T(TraceColumnHead.Group), AL.Views.BalanceReportView.Abbrev(head.Field) };
            return new LinkColumn(c, c, c, header);
        }).ToList();
        columns.Insert(0, new LinkColumn(LabelKey, report.LabelCaption, report.LabelCaption, new[] { report.LabelCaption }, true));
        return new LinkTable(columns, report.ResultLines().Select(LineOf).ToList(), report.LabelCaption);
    }

    /// <summary>Путь заголовочной строки таблицы «Формы».</summary>
    public const string FormHeaderPath = "0001заголовок";

    /// <summary>Ключ столбца «Формы» по строке отчёта – её путь (номер столбца «vN» меняется с отбором и провалом).</summary>
    public static string FormRowKey(ReportRow row) => "row:" + string.Join("0001", row.Path);

    /// <summary>
    /// ТАБЛИЦА РЕЖИМА «ФОРМА» ГЛАЗАМИ ССЫЛОК (решение пользователя, 15.10.2026: «на лист должно ложиться то, что юзер видит на экране»):
    /// столбцы – значения заголовка, «Фаза», «Измеритель» и строки отчёта (ключ – путь строки); первая строка – ЗАГОЛОВОЧНАЯ (подписи
    /// столбцов формы), она выделяется и переносится, как любая; далее – по строке на столбец отчёта (путь – его полная подпись).
    /// </summary>
    public static LinkTable FormTableOf(BalanceReportViewModel report)
    {
        report.EnsureFormTable();
        var columns = new List<LinkColumn>();
        var data = new List<string>();
        foreach (var n in report.FormNameColumns)
        {
            columns.Add(new LinkColumn(n.Key, n.Caption, n.Caption, new[] { n.Caption }, true));
            data.Add(n.Key);
        }

        foreach (var (key, caption) in new[] { ("phase", Lang.T("Фаза")), ("measure", Lang.T("Измеритель")) })
        {
            columns.Add(new LinkColumn(key, caption, caption, new[] { caption }, true));
            data.Add(key);
        }

        for (var i = 0; i < report.FormColumns.Count; i++)
        {
            var fc = report.FormColumns[i];
            var key = i < report.Rows.Count ? FormRowKey(report.Rows[i]) : fc.Key;
            columns.Add(new LinkColumn(key, fc.Caption, fc.Caption, new[] { fc.Caption }));
            data.Add(fc.Key);
        }

        var lines = new List<LinkLine>
        {
            new(new[] { FormHeaderPath }, string.Empty, false, columns.ToDictionary(c => c.Key, c => c.Caption))
        };
        var reportColumns = report.Columns.Where(c => c.Key != "char").ToList();
        var rows = report.FormView.Table?.Rows;
        for (var k = 0; rows is not null && k < rows.Count; k++)
        {
            var dr = rows[k];
            var cells = new Dictionary<string, string>();
            for (var j = 0; j < columns.Count; j++)
            {
                cells[columns[j].Key] = dr.Table.Columns.Contains(data[j]) ? dr[data[j]]?.ToString() ?? string.Empty : string.Empty;
            }

            var path = k < reportColumns.Count ? CaptionOf(reportColumns[k]) : "#" + k;
            lines.Add(new LinkLine(new[] { path }, dr.Table.Columns.Contains("measure") ? dr["measure"]?.ToString() ?? string.Empty : string.Empty,
                false, cells));
        }

        return new LinkTable(columns, lines, Lang.T("Измеритель")) { HeaderIsLine = true };
    }

    /// <summary>Заголовочная строка таблицы «Формы» – на листе шапкой (полужирным, на сером).</summary>
    private static bool IsHeaderLine(LinkLine? line) => line is { Path.Count: 1 } && line.Path[0] == FormHeaderPath;

    /// <summary>Строка итога «Трассировки» – со столбцом подписи.</summary>
    private static LinkLine LineOf(TraceResultLine l)
        => new(l.Path, l.Label, l.IsTotal, new Dictionary<string, string>(l.Cells) { [LabelKey] = l.Label });

    /// <summary>Ссылка на «Остатки и обороты» из показанного отчёта (одна строка, один столбец).</summary>
    public static FormElement? Create(SavedReport report, BalanceReportViewModel shown, string kind, ReportRow? row, string? columnKey)
        => Create(report, shown, LinkPick.Of(kind, row, columnKey));

    /// <summary>Ссылка на «Остатки и обороты» из выделенного в показанном отчёте.</summary>
    public static FormElement? Create(SavedReport report, BalanceReportViewModel shown, LinkPick pick)
    {
        var table = pick.FormView ? FormTableOf(shown) : TableOf(shown);
        var lines = pick.FormView
            ? pick.Rows.OfType<FormLineRef>().Where(r => r.Index >= 0 && r.Index < table.Lines.Count).Select(r => table.Lines[r.Index]).ToList()
            : pick.Rows.OfType<ReportRow>().Select(r => shown.Rows.IndexOf(r))
                .Where(i => i >= 0 && i < table.Lines.Count).Select(i => table.Lines[i]).ToList();
        if (Create(table, pick.Kind, lines, pick.Columns) is not { } link)
        {
            return null;
        }

        link.ReportId = EnsureId(report);
        link.ReportName = report.Name;
        link.FormView = pick.FormView;
        MakeRelative(link, report);

        return link;
    }

    /// <summary>Ссылка на «Трассировку» из показанного итога (одна строка, один столбец).</summary>
    public static FormElement? Create(SavedTraceReport report, IReadOnlyList<int> objectIds, string objectNames,
        TraceSetupViewModel shown, string kind, TraceResultLine? row, string? columnName)
        => Create(report, objectIds, objectNames, shown, LinkPick.Of(kind, row, columnName));

    /// <summary>Ссылка на «Трассировку» из выделенного в показанном итоге: объекты – те, по которым он построен.</summary>
    public static FormElement? Create(SavedTraceReport report, IReadOnlyList<int> objectIds, string objectNames,
        TraceSetupViewModel shown, LinkPick pick)
    {
        var table = TableOf(shown);
        var lines = pick.Rows.OfType<TraceResultLine>().Select(LineOf).ToList();
        var columns = pick.Columns.Select(c => shown.CaptionOfColumn(c) ?? c).ToList();
        if (Create(table, pick.Kind, lines, columns) is not { } link)
        {
            return null;
        }

        link.ReportType = FormElement.TraceReport;
        link.ReportId = EnsureId(report);
        link.ReportName = report.Name;
        link.ObjectIds = objectIds.ToList();
        link.ObjectNames = objectNames;
        return link;
    }

    private const double RowHeight = 26;

    /// <summary>
    /// Ссылка из показанного отчёта: <paramref name="kind"/> – ячейка, блок, строки (подписи строк) или столбцы (заголовки);
    /// <paramref name="lines"/> – строки (у столбцов – любая строка уровня; у «Итого» путь пуст), <paramref name="columnKeys"/> –
    /// столбцы (у строк не нужны). null – ссылку не на что сделать.
    /// </summary>
    private static FormElement? Create(LinkTable table, string kind, IReadOnlyList<LinkLine> lines, IReadOnlyList<string> columnKeys)
    {
        var columns = columnKeys.Select(k => table.Columns.FirstOrDefault(c => c.Key == k)).ToList();
        if (columns.Any(c => c is null))
        {
            return null;
        }

        var cols = columns.OfType<LinkColumn>().ToList();
        if (kind == FormElement.BlockKind && lines.Count == 1 && cols.Count == 1)
        {
            kind = FormElement.CellKind;   // блок из одной клетки – ячейка
        }

        switch (kind)
        {
            case FormElement.CellKind when lines.Count != 1 || cols.Count != 1:
            case FormElement.BlockKind when lines.Count == 0 || cols.Count == 0:
            case FormElement.RowKind when lines.Count == 0:
            case FormElement.ColumnKind when cols.Count == 0:
                return null;
        }

        // СТОЛБЦЫ – ТЕ СТРОКИ, ЧТО ПОКАЗАНЫ В ОТЧЁТЕ (решение пользователя, 15.10.2026; прежде – строки уровня первой строки, и
        // выходила одна строка «Я сам»): пути всех строк запоминаются, как у строк и блока.
        var sample = lines.FirstOrDefault();
        var link = new FormElement
        {
            Kind = kind,
            Path = sample?.Path.ToList() ?? new List<string>(),
            RowLabel = sample?.Label,
            ColumnKey = cols.FirstOrDefault()?.Key,
            ColumnCaption = cols.FirstOrDefault()?.Caption,
            FontSize = 12
        };
        if (lines.Count > 0 && kind != FormElement.CellKind)
        {
            link.Paths = lines.Select(l => l.Path.ToList()).ToList();
            link.RowLabels = lines.Select(l => l.Label).ToList();
        }

        if (kind is FormElement.ColumnKind or FormElement.BlockKind)
        {
            link.ColumnKeys = cols.Select(c => c.Key).ToList();
            link.ColumnCaptions = cols.Select(c => c.Caption).ToList();
        }

        var maxWidth = FormSheet.Width - 40;
        (link.Width, link.Height) = kind switch
        {
            FormElement.CellKind => (140d, RowHeight),
            FormElement.BlockKind => (Math.Min(maxWidth, 110d * cols.Count), RowHeight * lines.Count + 4),
            FormElement.RowKind => (Math.Min(maxWidth, 110d * table.Columns.Count), RowHeight * lines.Count + 4),
            _ => (Math.Min(maxWidth, 110d * cols.Count),
                RowHeight * ((table.HeaderIsLine ? 0 : HeaderRowsOf(cols)) + Math.Max(1, lines.Count)) + 4)
        };
        return link;
    }

    private static int HeaderRowsOf(IEnumerable<LinkColumn> columns) => Math.Max(1, columns.Select(c => c.Header.Count).DefaultIfEmpty(1).Max());

    /// <summary>Строки того же уровня под тем же родителем (без пути – верхний уровень); «Итого» не входит.</summary>
    private static List<LinkLine> SiblingsOf(LinkTable table, IReadOnlyList<string>? path)
    {
        if (path is not { Count: > 0 })
        {
            return table.Lines.Where(l => !l.IsTotal && l.Path.Count == 1).ToList();
        }

        var parent = path.Take(path.Count - 1).ToList();
        return table.Lines.Where(l => !l.IsTotal && l.Path.Count == path.Count && l.Path.Take(parent.Count).SequenceEqual(parent)).ToList();
    }

    /// <summary>
    /// Отчёт ссылки (и диаграммы) построен заново – раз на отчёт и набор объектов за пересчёт: из одного построенного отчёта берутся и
    /// таблицы ссылок, и диаграммы листа (23.10.2026). Vm – BalanceReportViewModel либо TraceSetupViewModel; null – не строится
    /// (причина – вторым).
    /// </summary>
    private (object? Vm, string Key, string? Problem) ReportVmFor(FormElement link)
    {
        if (link.IsTrace)
        {
            if (TraceReportOf(link) is not { } trace)
            {
                return (null, string.Empty, Lang.F("Отчёт «{0}» не найден.", link.ReportName ?? string.Empty));
            }

            var ids = link.ObjectIds ?? new List<int>();
            if (ids.Count == 0 || _buildTrace is null)
            {
                return (null, string.Empty, Lang.T("У ссылки на «Трассировку» нет объектов."));
            }

            var key = "trace:" + (trace.Id ?? trace.Name) + ":" + string.Join(",", ids);
            if (!_reports.TryGetValue(key, out var vm))
            {
                try
                {
                    vm = _buildTrace(trace, ids, link.ObjectNames ?? string.Empty);
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    DebugLog.Write("форма: «Трассировка» «" + trace.Name + "» не построена: " + ex.Message);
                    vm = null;
                }

                _reports[key] = vm;
            }

            return vm is null
                ? (null, key, Lang.F("Отчёт «{0}» не строится по объектам «{1}».", trace.Name, link.ObjectNames ?? string.Empty))
                : (vm, key, null);
        }

        if (ReportOf(link) is not { } report)
        {
            return (null, string.Empty, Lang.F("Отчёт «{0}» не найден.", link.ReportName ?? string.Empty));
        }

        var balanceKey = "balance:" + (report.Id ?? report.Name);
        if (!_reports.TryGetValue(balanceKey, out var built))
        {
            try
            {
                built = _build(report);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                DebugLog.Write("форма: отчёт «" + report.Name + "» не построен: " + ex.Message);
                built = null;
            }

            _reports[balanceKey] = built;
        }

        return built is null
            ? (null, balanceKey, Lang.F("Отчёт «{0}» не строится – откройте его настройку.", report.Name))
            : (built, balanceKey, null);
    }

    /// <summary>Таблица отчёта ссылки (режим «Форма» отчёта – своя); null – не строится (причина – вторым).</summary>
    private (LinkTable? Table, string? Problem) TableFor(FormElement link)
    {
        var (vm, key, problem) = ReportVmFor(link);
        if (vm is null)
        {
            return (null, problem);
        }

        var tableKey = (link.FormView && !link.IsTrace ? "form:" : string.Empty) + key;
        if (!_built.TryGetValue(tableKey, out var table))
        {
            try
            {
                table = vm switch
                {
                    TraceSetupViewModel trace => TableOf(trace),
                    BalanceReportViewModel balance => RelativeTable(ReportOf(link), link.FormView ? FormTableOf(balance) : TableOf(balance), link.FormView),
                    _ => null
                };
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                DebugLog.Write("форма: таблица отчёта «" + link.ReportName + "» не собрана: " + ex.Message);
                table = null;
            }

            _built[tableKey] = table;
        }

        return table is null ? (null, Lang.F("Отчёт «{0}» не строится – откройте его настройку.", link.ReportName ?? string.Empty)) : (table, null);
    }

    /// <summary>
    /// ДИАГРАММА ЛИСТА (решение пользователя, 23.10.2026): данные – тем же правилом, что у диаграммы рядом с отчётом (ReportChartModel):
    /// ветвь – по пути, столбец – по подписи, затем по ключу, вид – как задан (невозможная круговая – столбчатой). null – не строится,
    /// причина – вторым.
    /// </summary>
    public (ChartData? Data, string? Problem) ResolveChart(FormElement link)
    {
        var (vm, _, problem) = ReportVmFor(link);
        (List<ChartColumn> Columns, List<ChartRow> Rows)? source = vm switch
        {
            BalanceReportViewModel balance => balance.ChartSource(),
            TraceSetupViewModel trace => trace.ChartSource(),
            _ => null
        };
        if (source is not { } s)
        {
            return (null, problem ?? Lang.F("Отчёт «{0}» не строится – откройте его настройку.", link.ReportName ?? string.Empty));
        }

        var model = new ReportChartModel();
        model.Load(s.Columns, s.Rows);
        var branch = model.Branches.FirstOrDefault(b => b.Path == link.ChartBranch);
        if (branch is null)
        {
            return (null, Lang.F("Ветви «{0}» в отчёте нет.", link.ChartBranch ?? string.Empty));
        }

        var column = model.Columns.FirstOrDefault(c => link.ColumnCaption is not null && c.Caption == link.ColumnCaption)
                     ?? model.Columns.FirstOrDefault(c => c.Key == link.ColumnKey);
        if (column is null)
        {
            return (null, Lang.F("Столбца «{0}» в отчёте нет.", link.ColumnCaption ?? link.ColumnKey ?? string.Empty));
        }

        model.Branch = branch;
        model.Column = column;
        model.KindIndex = link.ChartType is >= 0 and <= 3 ? link.ChartType : 0;
        return (model.Data, null);
    }

    /// <summary>Пути строк ссылки (строки, блок); у прежних ссылок – одна строка.</summary>
    private static List<(List<string> Path, string Label)> RowsOf(FormElement link)
    {
        if (link.Paths is { Count: > 0 } paths)
        {
            return paths.Select((p, i) => (p, link.RowLabels is { } labels && i < labels.Count ? labels[i] : string.Empty)).ToList();
        }

        return new List<(List<string>, string)> { (link.Path ?? new List<string>(), link.RowLabel ?? string.Empty) };
    }

    /// <summary>Столбцы ссылки (ключ, подпись); у прежних ссылок – один.</summary>
    private static List<(string? Key, string? Caption)> ColumnsOf(FormElement link)
    {
        if (link.ColumnKeys is { Count: > 0 } keys)
        {
            return keys.Select((k, i) => ((string?)k, link.ColumnCaptions is { } c && i < c.Count ? c[i] : null)).ToList();
        }

        return link.ColumnKey is null && link.ColumnCaption is null
            ? new List<(string?, string?)>()
            : new List<(string?, string?)> { (link.ColumnKey, link.ColumnCaption) };
    }

    // Путь формы следует за относительным критерием отчёта, а не за именем субъекта,
    // при котором форму впервые создали. Фиксированные имена и прочие уровни не меняются.
    private static List<string> RelativePath(SavedReport? report, IReadOnlyList<string> path)
        => path.Select((value, i) => report is not null && i < report.Hierarchy.Count
            && report.Hierarchy[i].FilterValues is { Count: 1 } filter
            && filter[0] == CharacteristicKey.CurrentSubjectToken
                ? CharacteristicKey.CurrentSubjectToken : value).ToList();

    private static string RelativeColumn(SavedReport? report, string key, bool formView)
        => formView && key.StartsWith("row:", StringComparison.Ordinal)
            ? "row:" + string.Join("0001", RelativePath(report, key[4..].Split("0001", StringSplitOptions.None))) : key;

    private static LinkTable RelativeTable(SavedReport? report, LinkTable built, bool formView)
    {
        if (report is not null)
        {
            string Key(string key) => RelativeColumn(report, key, formView);
            built = built with
            {
                Columns = built.Columns.Select(c => c with { Key = Key(c.Key) }).ToList(),
                Lines = built.Lines.Select(l => l with
                {
                    Path = formView ? l.Path : RelativePath(report, l.Path),
                    Cells = l.Cells.ToDictionary(c => Key(c.Key), c => c.Value)
                }).ToList()
            };
        }
        return built;
    }

    private static void MakeRelative(FormElement link, SavedReport report)
    {
        if (link.FormView)
        {
            if (link.ColumnKey is { } key) link.ColumnKey = RelativeColumn(report, key, true);
            if (link.ColumnKeys is { } keys) link.ColumnKeys = keys.Select(k => RelativeColumn(report, k, true)).ToList();
        }
        else
        {
            if (link.Path is { } path) link.Path = RelativePath(report, path);
            if (link.Paths is { } paths) link.Paths = paths.Select(p => RelativePath(report, p)).ToList();
        }
    }

    /// <summary>Строка по пути (пустой путь – «Итого»).</summary>
    private static LinkLine? LineOf(LinkTable built, IReadOnlyList<string> path)
        => path.Count == 0
            ? built.Lines.FirstOrDefault(l => l.IsTotal)
            : built.Lines.FirstOrDefault(l => !l.IsTotal && l.Path.SequenceEqual(path));

    /// <summary>
    /// ПЕРЕСЧЁТ: таблица ссылки и пометка беды (null – всё нашлось). Ячейка – одна клетка; блок – значения без шапки; строки – шапка
    /// (столбец строк и все столбцы отчёта) и строки; столбцы – шапка (столбец строк и столбцы ссылки) и строки уровня.
    /// </summary>
    public (LinkGrid Grid, string? Problem) Resolve(FormElement link)
    {
        var (built, problem) = TableFor(link);
        if (built is null)
        {
            return (LinkGrid.Single(Missing), problem);
        }

        var report = link.IsTrace ? null : ReportOf(link);
        var refs = ColumnsOf(link).Select(r => (Key: r.Key is null ? null : RelativeColumn(report, r.Key, link.FormView), r.Caption)).ToList();
        var columns = refs.Select(r => built.Columns.FirstOrDefault(c => r.Caption is not null && c.Caption == r.Caption)
                                       ?? built.Columns.FirstOrDefault(c => c.Key == r.Key)).ToList();
        var missingColumn = refs.Where((r, i) => columns[i] is null).Select(r => r.Caption ?? r.Key ?? string.Empty).FirstOrDefault();
        var rows = RowsOf(link).Select(r => (r.Path, r.Label, Line: LineOf(built, link.FormView ? r.Path : RelativePath(report, r.Path)))).ToList();
        var missingRow = rows.Where(r => r.Line is null).Select(r => r.Label).FirstOrDefault();
        string? RowProblem() => missingRow is null ? null : Lang.F("Строки «{0}» в отчёте нет.", missingRow);
        string? ColumnProblem() => missingColumn is null ? null : Lang.F("Столбца «{0}» в отчёте нет.", missingColumn);

        var grid = new LinkGrid();
        switch (link.Kind)
        {
            case FormElement.CellKind:
            {
                var column = columns.FirstOrDefault();
                var line = rows.FirstOrDefault().Line;
                if (column is null)
                {
                    return (LinkGrid.Single(Missing), ColumnProblem() ?? Lang.T("Столбца в отчёте нет."));
                }

                return line is null
                    ? (LinkGrid.Single(Missing), RowProblem())
                    : (LinkGrid.Single(ValueOf(line, column.Key)), null);
            }

            case FormElement.BlockKind:
                for (var i = 0; i < rows.Count; i++)
                {
                    for (var j = 0; j < columns.Count; j++)
                    {
                        var text = rows[i].Line is { } line && columns[j] is { } column ? ValueOf(line, column.Key) : Missing;
                        grid.Add(new LinkGridCell(i, j, text, IsHeader: IsHeaderLine(rows[i].Line), IsLabel: columns[j]?.IsText == true));
                    }
                }

                return (grid, ColumnProblem() ?? RowProblem());

            case FormElement.RowKind:
            {
                // СТРОКИ – БЕЗ ШАПКИ (решение пользователя, 15.10.2026): все столбцы отчёта, от подписи до последнего числа. Нужна шапка –
                // выделяют столбцы (шапка с ними), отобрав строку поиском отчёта.
                for (var i = 0; i < rows.Count; i++)
                {
                    var line = rows[i].Line;
                    for (var j = 0; j < built.Columns.Count; j++)
                    {
                        var column = built.Columns[j];
                        var text = line is null ? (column.IsText && j == 0 ? rows[i].Label : Missing) : ValueOf(line, column.Key);
                        grid.Add(new LinkGridCell(i, j, text, IsHeader: IsHeaderLine(line), IsLabel: column.IsText));
                    }
                }

                return (grid, RowProblem());
            }

            default:
            {
                // Пропавший столбец – прочерками под прежней подписью.
                var shown = columns.Select((c, i) => c ?? new LinkColumn(refs[i].Key ?? string.Empty, refs[i].Caption ?? string.Empty,
                    refs[i].Caption ?? string.Empty, new[] { refs[i].Caption ?? string.Empty })).ToList();
                if (link.Paths is not { Count: > 0 })
                {
                    // Прежняя ссылка на столбец (14.10.2026): строки уровня под родителем, со столбцом подписей.
                    AddHeader(grid, built.LabelCaption, shown);
                    var top = grid.HeaderRows;
                    var siblings = SiblingsOf(built, link.Path is null || link.FormView ? link.Path : RelativePath(report, link.Path));
                    for (var i = 0; i < siblings.Count; i++)
                    {
                        grid.Add(new LinkGridCell(top + i, 0, siblings[i].Label, IsLabel: true));
                        for (var j = 0; j < shown.Count; j++)
                        {
                            grid.Add(new LinkGridCell(top + i, j + 1, columns[j] is null ? Missing : ValueOf(siblings[i], shown[j].Key)));
                        }
                    }

                    return (grid, ColumnProblem() ?? (siblings.Count == 0 ? Lang.T("Строк этого уровня в отчёте нет.") : null));
                }

                // СТОЛБЦЫ – ШАПКА И ПОКАЗАННЫЕ СТРОКИ (решение пользователя, 15.10.2026), как выделены: подписи – только если
                // выделен и столбец подписей.
                if (!built.HeaderIsLine)
                {
                    AddHeader(grid, null, shown);
                }

                var first = grid.HeaderRows;
                for (var i = 0; i < rows.Count; i++)
                {
                    for (var j = 0; j < shown.Count; j++)
                    {
                        var text = rows[i].Line is { } line && columns[j] is not null ? ValueOf(line, shown[j].Key) : Missing;
                        grid.Add(new LinkGridCell(first + i, j, text, IsHeader: IsHeaderLine(rows[i].Line), IsLabel: shown[j].IsText));
                    }
                }

                return (grid, ColumnProblem() ?? RowProblem());
            }
        }
    }

    /// <summary>
    /// ШАПКА ЯРУСАМИ – КАК В ОТЧЁТЕ (решение пользователя, 15.10.2026): столбец строк – подпись на всю высоту шапки; у числовых
    /// столбцов ярусы прижаты к низу (поле и единица на одной высоте), у короткой шапки верхний ярус растянут вверх; одинаковые соседние
    /// подписи яруса объединяются, если одинаковы и все ярусы над ними (иначе «К» под разными мерами слилось бы).
    /// </summary>
    private static void AddHeader(LinkGrid grid, string? labelCaption, IReadOnlyList<LinkColumn> columns)
    {
        var height = HeaderRowsOf(columns);
        grid.HeaderRows = height;
        var offset = labelCaption is null ? 0 : 1;
        if (labelCaption is not null)
        {
            grid.Add(new LinkGridCell(0, 0, labelCaption, RowSpan: height, IsHeader: true));
        }

        // Ярус r столбца j: (текст, высота, ключ «всё выше и сам ярус»).
        var placed = columns.Select(c =>
        {
            var lines = c.Header.Count == 0 ? new[] { c.Caption } : c.Header.ToArray();
            var pad = height - lines.Length;
            var map = new Dictionary<int, (string Text, int Span, string Key)>();
            var key = string.Empty;
            for (var k = 0; k < lines.Length; k++)
            {
                key += "\u0001" + lines[k];
                map[k == 0 ? 0 : pad + k] = (lines[k], k == 0 ? pad + 1 : 1, key);
            }

            return map;
        }).ToList();

        for (var r = 0; r < height; r++)
        {
            var j = 0;
            while (j < columns.Count)
            {
                if (!placed[j].TryGetValue(r, out var cell))
                {
                    j++;
                    continue;
                }

                var span = 1;
                while (cell.Text.Length > 0 && j + span < columns.Count
                       && placed[j + span].TryGetValue(r, out var next)
                       && next.Key == cell.Key && next.Span == cell.Span)
                {
                    span++;
                }

                grid.Add(new LinkGridCell(r, j + offset, cell.Text, RowSpan: cell.Span, ColSpan: span, IsHeader: true));
                j += span;
            }
        }
    }

    private static string ValueOf(LinkLine row, string key)
        => row.Cells.TryGetValue(key, out var v) ? v : string.Empty;

    /// <summary>Подпись источника ссылки – подсказка блока на листе.</summary>
    public static string SourceOf(FormElement link)
    {
        var what = link.Kind switch
        {
            FormElement.CellKind => Lang.T("Ячейка"),
            FormElement.BlockKind => Lang.T("Блок"),
            FormElement.RowKind => link.Paths is { Count: > 1 } ? Lang.T("Строки") : Lang.T("Строка"),
            _ => link.ColumnKeys is { Count: > 1 } ? Lang.T("Столбцы") : Lang.T("Столбец")
        };
        var parts = new List<string> { what + ": «" + (link.ReportName ?? string.Empty) + "»" };
        if (link.IsTrace && !string.IsNullOrWhiteSpace(link.ObjectNames))
        {
            parts.Add(Lang.T("объекты") + ": " + link.ObjectNames);
        }

        if (link.IsChart)
        {
            parts[0] = Lang.T("Диаграмма") + ": «" + (link.ReportName ?? string.Empty) + "»";
            parts.Add(link.ChartBranch ?? string.Empty);
            parts.Add(link.ColumnCaption ?? link.ColumnKey ?? string.Empty);
            return string.Join("; ", parts.Where(p => p.Length > 0));
        }

        if (link.Kind != FormElement.ColumnKind)
        {
            parts.Add(string.Join(", ", RowsOf(link).Select(r => r.Path.Count > 0 ? string.Join(" → ", r.Path) : r.Label)));
        }

        if (link.Kind != FormElement.RowKind)
        {
            parts.Add(string.Join(", ", ColumnsOf(link).Select(c => c.Caption ?? c.Key ?? string.Empty)));
        }

        return string.Join("; ", parts.Where(p => p.Length > 0));
    }
}
