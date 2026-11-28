using System.Collections.ObjectModel;
using System.Globalization;
using System.Windows;
using AL.Services;
using CommunityToolkit.Mvvm.ComponentModel;

namespace AL.ViewModels;

// ==================== ДИАГРАММЫ ОТЧЁТОВ (решения пользователя, 23.10.2026) ====================
//
// Диаграмма – рядом с таблицей «Остатков и оборотов» и итога «Трассировки» (вариант «Б»): ветвь и столбец берутся из текущей ячейки
// (её строка с ветвями – ветвь, строка без ветвей – её родитель), списки над диаграммой выбирают их и сами. В сохранённом отчёте ничего
// не запоминается (решение пользователя). Здесь – отбор данных и правила, без библиотеки рисования: OxyPlot живёт только в
// Views/ReportChartView.

/// <summary>Вид ячейки отчёта для диаграммы: число (пусто – ноль), «?» – не установлено, «×» – не применимо.</summary>
public enum ChartCellKind { Number, Unknown, NotApplicable }

/// <summary>Ячейка отчёта: вид, число и текст, как в таблице.</summary>
public readonly record struct ChartCell(ChartCellKind Kind, decimal Value, string Text)
{
    private static readonly CultureInfo Ru = CultureInfo.GetCultureInfo("ru-RU");

    /// <summary>
    /// Разбор текста ячейки. <paramref name="exact"/> – точное число отчёта (скрытый столбец «Остатков и оборотов»), когда оно есть:
    /// текст округлён. «~» (среднее разных значений износа) – число.
    /// </summary>
    public static ChartCell Parse(string? text, decimal? exact = null)
    {
        var t = (text ?? string.Empty).Trim();
        if (t.Length == 0)
        {
            return new ChartCell(ChartCellKind.Number, 0m, t);
        }

        if (t.Contains('?'))
        {
            return new ChartCell(ChartCellKind.Unknown, 0m, t);
        }

        if (t.Contains(FactorRule.Cross, StringComparison.Ordinal))
        {
            return new ChartCell(ChartCellKind.NotApplicable, 0m, t);
        }

        var digits = t.TrimStart('~').Replace(" ", string.Empty).Replace(" ", string.Empty).Replace(" ", string.Empty)
            .Replace("%", string.Empty).Replace('−', '-').Replace('–', '-');
        if (!decimal.TryParse(digits, NumberStyles.Number, Ru, out var v)
            && !decimal.TryParse(digits, NumberStyles.Number, CultureInfo.InvariantCulture, out v))
        {
            return exact is { } any ? new ChartCell(ChartCellKind.Number, any, t) : new ChartCell(ChartCellKind.NotApplicable, 0m, t);
        }

        // НОЛЬ В ТАБЛИЦЕ – НОЛЬ И В ДИАГРАММЕ (ошибка пользователя, 23.10.2026): точное число бывает остатком вычислений (−0,0000001 после
        // разрезания), и круговая отказывала «значения разных знаков» при одних неотрицательных числах на экране.
        return new ChartCell(ChartCellKind.Number, v == 0m ? 0m : exact ?? v, t);
    }
}

/// <summary>Числовой столбец отчёта: ключ и подпись одной строкой («←Остаток: Масса, кг»).</summary>
public sealed record ChartColumn(string Key, string Caption)
{
    public override string ToString() => Caption;
}

/// <summary>Строка отчёта: ступень дерева, подпись и ячейки по ключу столбца.</summary>
public sealed record ChartRow(int Depth, string Label, Func<string, ChartCell> Cell);

/// <summary>Ветвь, по которой строится диаграмма: строка отчёта (−1 – «Всё»), подпись, путь от корня и отступ в списке.</summary>
public sealed record ChartBranch(int Row, int Depth, string Caption, string Path)
{
    public Thickness Indent => new(8 + 14 * (Depth + 1), 3, 8, 3);

    public override string ToString() => Caption;
}

/// <summary>Вид диаграммы: круговая, кольцевая (круговая с отверстием), столбчатая, горизонтальная столбчатая (23.10.2026).</summary>
public enum ChartKind { Pie, Donut, Bars, HorizontalBars }

/// <summary>Пункт списка «Вид»: подпись и доступность (круговая и кольцевая гаснут при значениях разных знаков либо одних нулях).</summary>
public sealed partial class ChartKindChoice(string caption) : ObservableObject
{
    public string Caption { get; } = caption;

    [ObservableProperty]
    private bool _isEnabled = true;

    public override string ToString() => Caption;
}

/// <summary>Сектор (столбец) диаграммы: подпись, величина, её текст, место в палитре (−1 – «Прочие»).</summary>
public sealed record ChartSlice(string Label, double Value, string ValueText, int Slot);

/// <summary>Готовые данные диаграммы.</summary>
public sealed record ChartData(ChartKind Kind, string Title, string Subtitle, IReadOnlyList<ChartSlice> Slices, string Note);

/// <summary>Модель диаграммы отчёта: выбор ветви, столбца и вида, данные для рисования.</summary>
public sealed partial class ReportChartModel : ObservableObject
{
    /// <summary>Секторов круговой не больше восьми (палитра из восьми цветов): лишние – «Прочие».</summary>
    public const int PieMax = 8;

    /// <summary>Столбцов не больше тридцати: лишние – «Прочие».</summary>
    public const int BarMax = 30;

    public static string OtherLabel => Lang.T("Прочие");

    private static readonly CultureInfo Ru = CultureInfo.GetCultureInfo("ru-RU");

    private List<ChartRow> _rows = new();

    private bool _loading;

    public ObservableCollection<ChartBranch> Branches { get; } = new();

    public ObservableCollection<ChartColumn> Columns { get; } = new();

    /// <summary>Виды диаграммы; невозможные для нынешних данных – притушены (решение пользователя, 23.10.2026).</summary>
    public IReadOnlyList<ChartKindChoice> Kinds { get; } = new[]
    {
        new ChartKindChoice(Lang.T("Круговая")), new ChartKindChoice(Lang.T("Кольцевая")),
        new ChartKindChoice(Lang.T("Столбчатая")), new ChartKindChoice(Lang.T("Горизонтальная"))
    };

    /// <summary>Вид, выбранный пользователем: круговая, невозможная на одной ветви, возвращается на ветви, где возможна.</summary>
    private int _wantedKind;

    private bool _forcingKind;
    private string? _memoryKey;

    public void RememberAs(string key)
    {
        if (_memoryKey == key) return;
        var fallback = _memoryKey is null ? _wantedKind : 0;
        _memoryKey = key;
        _wantedKind = Math.Clamp(AL.Services.UserSettings.Current.GetViewMode(key, fallback), 0, 3);
        _forcingKind = true;
        try { KindIndex = _wantedKind; }
        finally { _forcingKind = false; }
    }

    [ObservableProperty]
    private ChartBranch? _branch;

    [ObservableProperty]
    private ChartColumn? _column;

    /// <summary>0 – круговая, 1 – кольцевая, 2 – столбчатая, 3 – горизонтальная (порядок – <see cref="ChartKind"/>).</summary>
    [ObservableProperty]
    private int _kindIndex;

    public ChartData? Data { get; private set; }

    /// <summary>Данные пересчитаны – диаграмму перерисовать.</summary>
    public event EventHandler? DataChanged;

    partial void OnBranchChanged(ChartBranch? value) => Recompute();

    partial void OnColumnChanged(ChartColumn? value) => Recompute();

    partial void OnKindIndexChanged(int value)
    {
        if (_forcingKind)
        {
            return;
        }

        if (value is < 0 or > 3 || _loading) return;
        _wantedKind = value;
        if (_memoryKey is { } key)
        {
            AL.Services.UserSettings.Current.SetViewMode(key, value);
            AL.Services.UserSettings.Current.Save();
        }
        Recompute();
    }

    /// <summary>
    /// Новые строки и столбцы отчёта (отчёт пересобран). Выбранные ветвь и столбец сохраняются, если они есть и в новом отчёте
    /// (ветвь – по пути, столбец – по ключу); иначе – «Всё» и первый столбец.
    /// </summary>
    public void Load(IEnumerable<ChartColumn> columns, IEnumerable<ChartRow> rows, int? followRow = null)
    {
        var keepPath = Branch?.Path;
        var keepColumn = Column?.Key;
        _loading = true;
        try
        {
            _rows = rows.ToList();
            Columns.Clear();
            foreach (var c in columns)
            {
                Columns.Add(c);
            }

            Branches.Clear();
            Branches.Add(new ChartBranch(-1, -1, Lang.T("Всё"), Lang.T("Всё")));
            for (var i = 0; i < _rows.Count; i++)
            {
                if (HasChildren(i))
                {
                    Branches.Add(new ChartBranch(i, _rows[i].Depth, _rows[i].Label, PathOf(i)));
                }
            }

            var selectedBranch = Branches.FirstOrDefault(b => b.Path == keepPath) ?? Branches[0];
            if (followRow is int at && at >= 0 && at < _rows.Count)
            {
                at = HasChildren(at) ? at : ParentOf(at);
                selectedBranch = Branches.FirstOrDefault(b => b.Row == at) ?? Branches[0];
            }
            Branch = selectedBranch;
            Column = Columns.FirstOrDefault(c => c.Key == keepColumn) ?? Columns.FirstOrDefault();
        }
        finally
        {
            _loading = false;
        }

        Recompute();
    }

    /// <summary>
    /// ДИАГРАММА СЛЕДУЕТ ЗА ТЕКУЩЕЙ ЯЧЕЙКОЙ (вариант «Б», решение пользователя): строка с ветвями – сама ветвь, строка без ветвей – её
    /// родитель (видны соседи строки), числовой столбец ячейки – столбец диаграммы; прочие столбцы его не меняют.
    /// </summary>
    public void Follow(int rowIndex, string? columnKey)
    {
        _loading = true;
        var changed = false;
        var branchFollowed = false;
        try
        {
            if (rowIndex >= 0 && rowIndex < _rows.Count)
            {
                var at = HasChildren(rowIndex) ? rowIndex : ParentOf(rowIndex);
                var branch = Branches.FirstOrDefault(b => b.Row == at) ?? Branches[0];
                if (!ReferenceEquals(branch, Branch))
                {
                    Branch = branch;
                    changed = branchFollowed = true;
                }
            }

            if (columnKey is not null && Columns.FirstOrDefault(c => c.Key == columnKey) is { } column && !ReferenceEquals(column, Column))
            {
                Column = column;
                changed = true;
            }
        }
        finally
        {
            _loading = false;
        }

        if (changed)
        {
            Recompute();
        }

        if (branchFollowed)
        {
            BranchFollowed?.Invoke(this, EventArgs.Empty);
        }
    }

    /// <summary>
    /// Ветвь сменилась вслед за строкой таблицы, а не выбором в списке – окно мигает списком «Ветвь» (решение пользователя, 25.10.2026).
    /// </summary>
    public event EventHandler? BranchFollowed;

    private bool HasChildren(int i) => i + 1 < _rows.Count && _rows[i + 1].Depth > _rows[i].Depth;

    private int ParentOf(int i)
    {
        for (var j = i - 1; j >= 0; j--)
        {
            if (_rows[j].Depth < _rows[i].Depth)
            {
                return j;
            }
        }

        return -1;
    }

    private string PathOf(int i)
    {
        var parts = new List<string>();
        for (var k = i; k >= 0; k = ParentOf(k))
        {
            parts.Add(_rows[k].Label);
        }

        parts.Add(Lang.T("Всё"));
        parts.Reverse();
        return string.Join(" / ", parts);
    }

    /// <summary>Прямые потомки ветви (−1 – верхний уровень отчёта).</summary>
    private IEnumerable<ChartRow> ChildrenOf(int row)
    {
        if (row < 0)
        {
            if (_rows.Count == 0)
            {
                yield break;
            }

            var top = _rows.Min(r => r.Depth);
            foreach (var r in _rows.Where(r => r.Depth == top))
            {
                yield return r;
            }

            yield break;
        }

        var depth = _rows[row].Depth;
        for (var j = row + 1; j < _rows.Count && _rows[j].Depth > depth; j++)
        {
            if (_rows[j].Depth == depth + 1)
            {
                yield return _rows[j];
            }
        }
    }

    private void Recompute()
    {
        if (_loading)
        {
            return;
        }

        Data = Build();
        DataChanged?.Invoke(this, EventArgs.Empty);
    }

    private ChartData? Build()
    {
        if (Branch is not { } branch || Column is not { } column)
        {
            return null;
        }

        var cells = ChildrenOf(branch.Row).Select(r => (r.Label, Cell: r.Cell(column.Key))).ToList();
        var unknown = cells.Count(c => c.Cell.Kind == ChartCellKind.Unknown);
        var na = cells.Count(c => c.Cell.Kind == ChartCellKind.NotApplicable);
        var numbers = cells.Where(c => c.Cell.Kind == ChartCellKind.Number).ToList();
        var notes = new List<string>();
        if (unknown > 0)
        {
            notes.Add(Lang.T("не учтено значений «?»") + ": " + unknown);
        }

        if (na > 0)
        {
            notes.Add(Lang.T("не применимо («×»)") + ": " + na);
        }

        // КРУГОВАЯ – ТОЛЬКО ПРИ ЗНАЧЕНИЯХ ОДНОГО ЗНАКА (не нули): доли целого с минусами смысла не имеют.
        var nonZero = numbers.Where(n => n.Cell.Value != 0m).ToList();
        var pieOk = nonZero.Count > 0 && (nonZero.All(n => n.Cell.Value > 0m) || nonZero.All(n => n.Cell.Value < 0m));
        // НЕВОЗМОЖНЫЕ ВИДЫ ПРИТУШЕНЫ (решение пользователя, 23.10.2026; прежде – пояснение под диаграммой): выбранная круговая или кольцевая
        // на такой ветви показывается столбчатой, список стоит на ней; на ветви, где снова возможна, – возвращается.
        var roundOk = pieOk || numbers.Count == 0;
        Kinds[0].IsEnabled = Kinds[1].IsEnabled = roundOk;
        var kind = _wantedKind is >= 0 and <= 3 ? (ChartKind)_wantedKind : ChartKind.Pie;
        if (IsRound(kind) && !roundOk)
        {
            kind = ChartKind.Bars;
        }

        if ((int)kind != KindIndex)
        {
            _forcingKind = true;
            try
            {
                KindIndex = (int)kind;
            }
            finally
            {
                _forcingKind = false;
            }
        }

        var source = IsRound(kind) ? nonZero : numbers;
        var limit = IsRound(kind) ? PieMax : BarMax;
        var slices = new List<ChartSlice>();
        if (source.Count <= limit)
        {
            for (var k = 0; k < source.Count; k++)
            {
                slices.Add(Slice(source[k].Label, source[k].Cell, kind, k));
            }
        }
        else
        {
            // Крупнейшие по модулю – своими долями (в порядке отчёта), прочие – одной долей «Прочие».
            var kept = source.Select((s, k) => (s, k)).OrderByDescending(x => Math.Abs(x.s.Cell.Value)).Take(limit - 1)
                .OrderBy(x => x.k).Select(x => x.s).ToList();
            var rest = source.Except(kept).ToList();
            for (var k = 0; k < kept.Count; k++)
            {
                slices.Add(Slice(kept[k].Label, kept[k].Cell, kind, k));
            }

            var sum = rest.Sum(r => r.Cell.Value);
            slices.Add(new ChartSlice(OtherLabel, IsRound(kind) ? (double)Math.Abs(sum) : (double)sum,
                sum.ToString("#,##0.####", Ru), -1));
            // Слово полностью, с окончанием по числу: сокращение «знач.» и точка конца пояснения давали «знач..» (замечание
            // пользователя, 23.10.2026).
            notes.Add(OtherLabel + " – " + rest.Count + " " + ValuesWord(rest.Count));
        }

        if (numbers.Count == 0)
        {
            notes.Insert(0, Lang.T("нет числовых значений"));
        }

        var note = string.Join("; ", notes);
        if (note.Length > 0)
        {
            note = char.ToUpper(note[0], CultureInfo.CurrentCulture) + note[1..] + ".";
        }

        return new ChartData(kind, column.Caption, branch.Path, slices, note);
    }

    /// <summary>«значение», «значения», «значений» – по числу (1, 2–4, 5–20…); по-английски – «value»/«values».</summary>
    public static string ValuesWord(int n)
    {
        var tens = n % 100;
        var ones = n % 10;
        var word = tens is >= 11 and <= 14 ? "значений" : ones == 1 ? "значение" : ones is >= 2 and <= 4 ? "значения" : "значений";
        return Lang.T(word);
    }

    /// <summary>Круговая и кольцевая – доли целого: значения одного знака, не больше восьми долей.</summary>
    public static bool IsRound(ChartKind kind) => kind is ChartKind.Pie or ChartKind.Donut;

    private static ChartSlice Slice(string label, ChartCell cell, ChartKind kind, int slot)
        => new(label, IsRound(kind) ? (double)Math.Abs(cell.Value) : (double)cell.Value,
            cell.Text.Length > 0 ? cell.Text : cell.Value.ToString("#,##0.####", Ru), slot);
}
