using System.Data;
using System.Globalization;

namespace AL.ViewModels;

/// <summary>
/// РЕЖИМ «ФОРМА» ОТЧЁТОВ – ПОВЁРНУТАЯ ТАБЛИЦА (общий механизм, решение пользователя, 15.10.2026; прежде – только у «Остатков и
/// оборотов», вынесено оттуда для «Трассировки»). Строками формы становятся СТОЛБЦЫ отчёта (значения заголовочных свойств, «Фаза»,
/// «Измеритель» и числа), столбцами – СТРОКИ отчёта: порядком и подписями таблицы, глубина уровня – точками в подписи. Текущий столбец
/// формы – выбранная строка отчёта; его родитель и прямые потомки подсвечиваются, как строки таблицы (<see cref="Relations"/>).
/// Построение – <see cref="Begin"/> (столбцы), затем <see cref="Add"/> по строке формы.
/// </summary>
public sealed class TransposedForm
{
    /// <summary>Таблица формы: столбцы значений заголовка, «phase», «measure», значения «v0», «v1»…</summary>
    public DataTable Table { get; } = new();

    public DataView View => Table.DefaultView;

    /// <summary>Столбцы значений: по одному на строку отчёта.</summary>
    public List<ReportFormColumn> Columns { get; } = new();

    /// <summary>Столбцы значений заголовка (свойства, вынесенные в заголовок перекрёстного отчёта); пусто – их нет.</summary>
    public List<ReportFormNameColumn> NameColumns { get; } = new();

    /// <summary>Номер пересборки столбцов – по нему окно перестраивает сетку.</summary>
    public int Version { get; private set; }

    /// <summary>Родство столбцов с текущим: 3 – сам, 1 – родитель, 2 – прямой потомок, 0 – прочие. Заменяется целиком.</summary>
    public IReadOnlyList<int> Relations { get; private set; } = Array.Empty<int>();

    private int[] _depths = Array.Empty<int>();

    /// <summary>Начать сборку: столбцы заголовка и столбцы значений (подпись и глубина строки отчёта).</summary>
    public void Begin(IEnumerable<ReportFormNameColumn> nameColumns, IReadOnlyList<(string Label, int Depth)> columns)
    {
        Table.Rows.Clear();
        Table.Columns.Clear();
        Columns.Clear();
        NameColumns.Clear();

        foreach (var n in nameColumns)
        {
            Table.Columns.Add(n.Key, typeof(string));
            NameColumns.Add(n);
        }

        Table.Columns.Add("phase", typeof(string));
        Table.Columns.Add("measure", typeof(string));

        _depths = new int[columns.Count];
        Relations = new int[columns.Count];   // прежняя подсветка к новым столбцам не относится
        for (var i = 0; i < columns.Count; i++)
        {
            var key = "v" + i.ToString(CultureInfo.InvariantCulture);
            Table.Columns.Add(key, typeof(string));

            // Подпись – без отступа: он показывает подчинение СТРОК, а здесь строки стали столбцами. Глубину не теряем: точка на
            // уровень (в развёрнутом виде подписи повторяются, и без неё соседние столбцы были бы неразличимы).
            var (label, depth) = columns[i];
            label = (label ?? string.Empty).Trim();
            _depths[i] = depth;
            Columns.Add(new ReportFormColumn(key, depth > 0 ? new string('·', depth) + " " + label : label));
        }

        Version++;
    }

    /// <summary>Строка формы: значения заголовка (по <see cref="NameColumns"/>), «Фаза», «Измеритель» и значение по номеру столбца.</summary>
    public void Add(IReadOnlyList<string> names, string phase, string measure, Func<int, string> valueOf)
    {
        var dr = Table.NewRow();
        for (var k = 0; k < NameColumns.Count; k++)
        {
            dr[NameColumns[k].Key] = k < names.Count ? names[k] : string.Empty;
        }

        dr["phase"] = phase;
        dr["measure"] = measure;
        for (var i = 0; i < Columns.Count; i++)
        {
            dr[Columns[i].Key] = valueOf(i);
        }

        Table.Rows.Add(dr);
    }

    /// <summary>
    /// Текущий столбец (номер среди <see cref="Columns"/>; -1 – нет): пересчитать родство. Один уровень в каждую сторону – как у строк
    /// таблицы: прямые потомки идут следом, пока глубина больше своей; родитель – ближайший слева уровнем выше.
    /// </summary>
    public void SetColumn(int index)
    {
        var rel = new int[Columns.Count];
        if (index >= 0 && index < rel.Length && index < _depths.Length)
        {
            rel[index] = 3;
            var depth = _depths[index];
            for (var j = index + 1; j < rel.Length && j < _depths.Length && _depths[j] > depth; j++)
            {
                if (_depths[j] == depth + 1)
                {
                    rel[j] = 2;
                }
            }

            for (var k = index - 1; k >= 0 && k < _depths.Length; k--)
            {
                if (_depths[k] < depth)
                {
                    if (_depths[k] == depth - 1)
                    {
                        rel[k] = 1;
                    }

                    break;
                }
            }
        }

        Relations = rel;
    }
}
