using System.Data;

namespace AL.Data;

/// <summary>
/// ТРУД ОБЪЕКТА – ДВА НАКОПИТЕЛЯ И ИХ РАЗНИЦА (решения пользователя, 14.10.2026):
/// «Потребленное время» (Пв) – сколько труда объект принял (предмет труда), «Отработанное время» (Ов) – сколько отдал
/// (орудие, субъект), «Труд» = Пв − Ов (вычисляется). Правила:
///   1) Пв и Ов ПЕРЕХОДЯТ ВМЕСТЕ: часть, соединение, перенос в сделке несут обе величины в той же доле;
///   2) воздействие только НАКАПЛИВАЕТ: плюс к Труду – в Пв, минус – в Ов (<see cref="Accrue"/>);
///   3) ПРАВКА Труда («Изменить») – разницей: уменьшение в Ов, увеличение в Пв (<see cref="EditTo"/>);
///   4) объект удаляется – вместе с ним его показатели.
///
/// ЕДИНАЯ ТОЧКА ЗАПИСИ: значение этого типа передаётся в поле «Труд» вставки объекта, и точка записи раскладывает его на
/// три столбца (InsertCore). Простое число в поле «Труд» – воздействие на пустом месте (плюс – Пв, минус – Ов): так
/// разница Пв − Ов равна Труду при всякой записи.
/// </summary>
public readonly struct Labor
{
    /// <summary>Столбец «Потребленное время» таблицы «Объекты».</summary>
    public const string ConsumedColumn = "Потребленное время";

    /// <summary>Столбец «Отработанное время» таблицы «Объекты».</summary>
    public const string SpentColumn = "Отработанное время";

    /// <summary>Краткие имена – заголовки столбцов.</summary>
    public const string ConsumedShort = "Пв";

    /// <summary>См. <see cref="ConsumedShort"/>.</summary>
    public const string SpentShort = "Ов";

    /// <summary>Столбцы данных отчёта «Остатки и обороты».</summary>
    public const string ConsumedReportColumn = "__consumed";

    /// <summary>См. <see cref="ConsumedReportColumn"/>.</summary>
    public const string SpentReportColumn = "__spent";

    public Labor(double consumed, double spent)
    {
        Consumed = WorkTimeRule.Round(consumed) ?? 0d;
        Spent = WorkTimeRule.Round(spent) ?? 0d;
    }

    /// <summary>Потребленное время (Пв).</summary>
    public double Consumed { get; }

    /// <summary>Отработанное время (Ов).</summary>
    public double Spent { get; }

    /// <summary>Труд = Пв − Ов.</summary>
    public double Work => WorkTimeRule.Round(Consumed - Spent) ?? 0d;

    public static Labor Zero => default;

    /// <summary>Воздействие на пустом месте: плюс – Пв, минус – Ов.</summary>
    public static Labor Of(double work) => Zero.Accrue(work);

    /// <summary>Простое число – воздействие (см. <see cref="Of"/>).</summary>
    public static implicit operator Labor(double work) => Of(work);

    /// <summary>Воздействие: плюс к Труду – в Пв, минус – в Ов (правило 2).</summary>
    public Labor Accrue(double work)
        => work >= 0d ? new Labor(Consumed + work, Spent) : new Labor(Consumed, Spent - work);

    /// <summary>Соединение – обе величины складываются (правило 1).</summary>
    public static Labor operator +(Labor a, Labor b) => new(a.Consumed + b.Consumed, a.Spent + b.Spent);

    /// <summary>Воздействие поверх перенесённого.</summary>
    public static Labor operator +(Labor a, double work) => a.Accrue(work);

    /// <summary>Что остаётся после отделения части (обе величины вычитаются).</summary>
    public static Labor operator -(Labor a, Labor b) => new(a.Consumed - b.Consumed, a.Spent - b.Spent);

    /// <summary>Доля обеих величин.</summary>
    public Labor Times(double k) => new(Consumed * k, Spent * k);

    /// <summary>
    /// ПРАВКА ТРУДА (правило 3; решение пользователя, 14.10.2026 – прежде пропорционально): разница – воздействием:
    /// уменьшение Труда записывается в Ов, увеличение – в Пв.
    /// </summary>
    public Labor EditTo(double work)
    {
        var target = WorkTimeRule.Round(work) ?? 0d;
        return WorkTimeRule.Units(Work) == WorkTimeRule.Units(target) ? this : Accrue(target - Work);
    }

    /// <summary>
    /// ДЕЛЕНИЕ МЕЖДУ ЧАСТЯМИ по весам – тем же правилом, что Труд (<see cref="WorkTimeRule.Split"/>): Пв и Ов делятся каждое,
    /// сумма частей в точности равна целому, Труд части – их разница.
    /// </summary>
    public static Labor[] Split(Labor whole, IReadOnlyList<double> weights)
    {
        var c = WorkTimeRule.Split(whole.Consumed, weights);
        var s = WorkTimeRule.Split(whole.Spent, weights);
        var result = new Labor[weights.Count];
        for (var i = 0; i < result.Length; i++)
        {
            result[i] = new Labor(c[i], s[i]);
        }

        return result;
    }

    /// <summary>Сумма.</summary>
    public static Labor Sum(IEnumerable<Labor> items)
    {
        var total = Zero;
        foreach (var l in items)
        {
            total += l;
        }

        return total;
    }

    /// <summary>
    /// Прочитать из строки выборки (столбцы <see cref="ColumnsSql"/>). Столбцов Пв и Ов нет – по Труду, как воздействие.
    /// </summary>
    public static Labor Read(IDataRecord r)
    {
        double? Get(string name)
        {
            for (var i = 0; i < r.FieldCount; i++)
            {
                if (string.Equals(r.GetName(i), name, StringComparison.OrdinalIgnoreCase))
                {
                    return r.IsDBNull(i) ? 0d : Convert.ToDouble(r.GetValue(i));
                }
            }

            return null;
        }

        var c = Get(ConsumedColumn);
        var s = Get(SpentColumn);
        return c is null || s is null ? Of(Get(WorkTimeRule.Column) ?? 0d) : new Labor(c.Value, s.Value);
    }

    /// <summary>Столбцы выборки: Труд, Пв, Ов (с псевдонимом таблицы либо без).</summary>
    public static string ColumnsSql(string? alias = null)
    {
        var p = string.IsNullOrEmpty(alias) ? string.Empty : alias + ".";
        return $"{p}[{WorkTimeRule.Column}], {p}[{ConsumedColumn}], {p}[{SpentColumn}]";
    }

    public override string ToString() => $"Труд {Work} (Пв {Consumed}, Ов {Spent})";
}
