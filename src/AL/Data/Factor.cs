using System.Data;
using System.Data.OleDb;

namespace AL.Data;

/// <summary>
/// КОЭФФИЦИЕНТ ПЕРЕВОДА МЕЖДУ ДВУМЯ ИЗМЕРИТЕЛЯМИ (этап 4 «новых измерителей», решения пользователя,
/// 26.09.2026). С 13.10.2026 коэффициенты с количеством – у ПАРЫ названий (<see cref="Factor.IsPair"/>, <see cref="PairFactors"/>),
/// у названия остались М↔П, М↔О, М↔Д. Прежние два обратных поля «К→М» и «М→К» слиты в одно «К↔М»; добавлены пары с
/// объёмом, длиной и площадью. Объём, длина и площадь МЕЖДУ СОБОЙ не переводятся – пар таких нет;
/// денежный объект не переводится ни во что.
///
/// ЗНАЧЕНИЕ – ВСЕГДА ОТ СОБСТВЕННОГО ИЗМЕРИТЕЛЯ НАЗВАНИЯ: сколько единиц ДРУГОГО измерителя пары
/// приходится на единицу своего. У штучного «К↔М» – масса одной штуки, у весового «К↔М» – штук в
/// единице массы; у объёмного «М↔О» – масса единицы объёма, у весового «М↔О» – объём единицы массы.
/// Оттого одно поле и заменяет два обратных: какое из направлений в нём записано, говорит формат.
/// </summary>
public sealed class Factor
{
    internal Factor(int index, Measure a, Measure b, bool pair = false)
    {
        Index = index;
        A = a;
        B = b;
        IsPair = pair;
        Column = $"{a.Short}↔{b.Short}";
    }

    /// <summary>Порядковый номер в перечне (у коэффициента названия – место в <see cref="FactorValues"/>, у пары – в
    /// <see cref="Factors.Pairs"/>).</summary>
    public int Index { get; }

    /// <summary>
    /// КОЭФФИЦИЕНТ ПАРЫ НАЗВАНИЙ (решение пользователя, 13.10.2026): с количеством перевод неоднозначен – из 1 кг муки выходит
    /// 20 пирожков, 4 батона или 1 торт. Такой коэффициент принадлежит паре «исходное → итоговое» (<see cref="PairFactors"/>), а
    /// не названию; в «Справочнике объектов» и «Архиве цен» его столбца нет.
    /// </summary>
    public bool IsPair { get; }

    public Measure A { get; }

    public Measure B { get; }

    /// <summary>Имя столбца в «Справочнике объектов» и «Архиве цен», оно же сокращение: «К↔М».</summary>
    public string Column { get; }

    /// <summary>Полное название для подсказки: «Количество ↔ Масса».</summary>
    public string Title => $"{A.Field} ↔ {B.Field}";

    /// <summary>Входит ли измеритель в пару.</summary>
    public bool Involves(Measure m) => m == A || m == B;

    public override string ToString() => Column;
}

/// <summary>Перечень коэффициентов и общие правила.</summary>
public static class Factors
{
    // КОЭФФИЦИЕНТЫ НАЗВАНИЯ («Основные», решение пользователя, 13.10.2026): плотность, вес погонного и квадратного метра –
    // свойство самого вещества, перевод однозначен.
    public static readonly Factor MassArea = new(0, Measures.Mass, Measures.Area);
    public static readonly Factor MassVolume = new(1, Measures.Mass, Measures.Volume);
    public static readonly Factor MassLength = new(2, Measures.Mass, Measures.Length);

    // КОЭФФИЦИЕНТЫ ПАРЫ «ИСХОДНОЕ → ИТОГОВОЕ» (решение пользователя, 13.10.2026): с количеством перевод зависит от того, ЧТО
    // получается, – см. PairFactors. «К↔К» – штучный в другой штучный (пирог → куски, ножки → стол).
    public static readonly Factor QtyMass = new(0, Measures.Qty, Measures.Mass, pair: true);
    public static readonly Factor QtyArea = new(1, Measures.Qty, Measures.Area, pair: true);
    public static readonly Factor QtyVolume = new(2, Measures.Qty, Measures.Volume, pair: true);
    public static readonly Factor QtyLength = new(3, Measures.Qty, Measures.Length, pair: true);
    public static readonly Factor QtyQty = new(4, Measures.Qty, Measures.Qty, pair: true);

    /// <summary>Коэффициенты названия – столбцы «Справочника объектов» и «Архива цен»: М↔П, М↔О, М↔Д.</summary>
    public static readonly IReadOnlyList<Factor> All = new[] { MassArea, MassVolume, MassLength };

    /// <summary>Коэффициенты пар – ярлыки «Коэффициентов» после «Основных», в порядке задания: К↔М, К↔П, К↔О, К↔Д, К↔К.</summary>
    public static readonly IReadOnlyList<Factor> Pairs = new[] { QtyMass, QtyArea, QtyVolume, QtyLength, QtyQty };

    public static int Count => All.Count;

    /// <summary>Коэффициент названия по имени столбца (пары сюда не входят: столбцов у них нет).</summary>
    public static Factor? ByColumn(string? name)
        => name is null ? null : All.FirstOrDefault(f => string.Equals(f.Column, name.Trim(), StringComparison.OrdinalIgnoreCase));

    /// <summary>Коэффициент названия либо пары по сокращению («К↔М») – для подсказок.</summary>
    public static Factor? ByShort(string? name)
        => name is null ? null : All.Concat(Pairs).FirstOrDefault(f => string.Equals(f.Column, name.Trim(), StringComparison.OrdinalIgnoreCase));

    /// <summary>Имя ли это столбца коэффициента названия.</summary>
    public static bool IsFactor(string? name) => ByColumn(name) is not null;

    /// <summary>Прямой коэффициент НАЗВАНИЯ между двумя измерителями (null – такого перевода у названия нет).</summary>
    public static Factor? Between(Measure a, Measure b)
        => a == b ? null : All.FirstOrDefault(f => f.Involves(a) && f.Involves(b));

    /// <summary>
    /// Коэффициент ПАРЫ между измерителями исходного и итогового: один из них – количество (оба – «К↔К»), денег нет.
    /// </summary>
    public static Factor? PairBetween(Measure from, Measure to)
        => from.IsMoney || to.IsMoney || (!from.IsPiece && !to.IsPiece)
            ? null
            : from == to ? QtyQty : Pairs.FirstOrDefault(f => f != QtyQty && f.Involves(from) && f.Involves(to));

    /// <summary>Коэффициент перевода из измерителя исходного в измеритель итога: названия либо пары (null – перевода нет).</summary>
    public static Factor? Kind(Measure from, Measure to) => Between(from, to) ?? PairBetween(from, to);

    /// <summary>Можно ли перевести величину одного измерителя в другой (тот же – можно; деньги – нет; через пару – можно).</summary>
    public static bool Convertible(Measure from, Measure to)
        => from == to || (!from.IsMoney && !to.IsMoney && Kind(from, to) is not null);

    /// <summary>Коэффициенты, осмысленные у названия с таким измерителем (у денежного – ни одного).</summary>
    public static IReadOnlyList<Factor> Of(Measure own)
        => own.IsMoney ? Array.Empty<Factor>() : All.Where(f => f.Involves(own)).ToList();

    /// <summary>
    /// Применим ли коэффициент к названию: измеритель не известен – любой (название заведено заранее);
    /// денежный – никакой; иначе – только пары со своим измерителем.
    /// </summary>
    public static bool Applicable(Factor factor, Measure? own)
        => own is null || (!own.IsMoney && factor.Involves(own));

    /// <summary>Столбцы через запятую: <c>c.[К↔М], c.[М↔П], …</c>.</summary>
    public static string ColumnsSql(string? alias = null)
        => string.Join(", ", All.Select(f => alias is null ? $"[{f.Column}]" : $"{alias}.[{f.Column}]"));

    /// <summary>Знаки «?» по числу коэффициентов – для VALUES.</summary>
    public static string PlaceholdersSql() => string.Join(", ", All.Select(_ => "?"));

    /// <summary>Присваивания для UPDATE: <c>[К↔М] = ?, [М↔П] = ?, …</c>.</summary>
    public static string AssignmentsSql() => string.Join(", ", All.Select(f => $"[{f.Column}] = ?"));
}

/// <summary>
/// ЗНАЧЕНИЯ КОЭФФИЦИЕНТОВ ОДНОГО НАЗВАНИЯ (null – не задан). Неизменяемая величина: правка даёт копию.
/// </summary>
public readonly struct FactorValues
{
    private readonly double?[]? _v;

    private FactorValues(double?[] v) => _v = v;

    public static FactorValues Empty => default;

    /// <summary>Значение коэффициента названия; у пары его здесь нет – null.</summary>
    public double? this[Factor f] => f.IsPair || _v is null || f.Index >= _v.Length ? null : _v[f.Index];

    /// <summary>Копия с одним изменённым коэффициентом.</summary>
    public FactorValues With(Factor f, double? value)
    {
        if (f.IsPair)
        {
            throw new ArgumentException($"Коэффициент {f.Column} принадлежит паре названий, а не названию.", nameof(f));
        }

        var v = new double?[Factors.Count];
        if (_v is not null)
        {
            Array.Copy(_v, v, Math.Min(_v.Length, v.Length));
        }

        v[f.Index] = value;
        return new FactorValues(v);
    }

    /// <summary>Не задан ни один.</summary>
    public bool IsEmpty { get { var self = this; return Factors.All.All(f => self[f] is null); } }

    /// <summary>
    /// Множитель перевода из собственного измерителя названия в другой: единиц <paramref name="target"/>
    /// на единицу <paramref name="own"/>; null – пары нет либо коэффициент не задан.
    /// </summary>
    public double? To(Measure own, Measure target)
        => own.IsMoney || target.IsMoney ? null : Factors.Between(own, target) is { } f ? this[f] : null;

    /// <summary>Оставить только применимые к названию с таким измерителем (см. <see cref="Factors.Applicable"/>).</summary>
    public FactorValues OnlyApplicable(Measure? own)
    {
        var self = this;
        return Factors.All.Aggregate(Empty, (acc, f) => acc.With(f, Factors.Applicable(f, own) ? self[f] : null));
    }

    /// <summary>Из читателя – по именам столбцов; столбца нет в наборе – коэффициент пуст.</summary>
    public static FactorValues Read(IDataRecord r)
    {
        var v = new double?[Factors.Count];
        var present = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        for (var i = 0; i < r.FieldCount; i++)
        {
            present.Add(r.GetName(i));
        }

        foreach (var f in Factors.All)
        {
            if (present.Contains(f.Column) && r[f.Column] is { } x and not DBNull)
            {
                v[f.Index] = Convert.ToDouble(x);
            }
        }

        return new FactorValues(v);
    }

    /// <summary>Из строки таблицы данных – по именам столбцов.</summary>
    public static FactorValues Read(DataRow row, DataRowVersion version = DataRowVersion.Default)
    {
        var v = new double?[Factors.Count];
        foreach (var f in Factors.All)
        {
            if (row.Table.Columns.Contains(f.Column) && row[f.Column, version] is { } x and not DBNull)
            {
                v[f.Index] = Convert.ToDouble(x);
            }
        }

        return new FactorValues(v);
    }

    /// <summary>Добавить параметры всех коэффициентов по порядку перечня (к <see cref="Factors.ColumnsSql"/>).</summary>
    public void AddParameters(OleDbCommand cmd)
    {
        foreach (var f in Factors.All)
        {
            cmd.Parameters.Add("?", OleDbType.Double).Value = this[f] is { } x ? x : DBNull.Value;
        }
    }

    /// <summary>Совпадают ли все значения.</summary>
    public bool SameAs(FactorValues other)
    {
        var self = this;
        return Factors.All.All(f => Nullable.Equals(self[f], other[f]));
    }
}
