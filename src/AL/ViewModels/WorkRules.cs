using System.Globalization;
using AL.Data;

namespace AL.ViewModels;

/// <summary>
/// Числовые измерители объектов в строках просмотра выполненной работы.
/// </summary>
public static class WorkRowRules
{
    /// <summary>
    /// ЧИСЛА ОБЪЕКТА В СТРОКЕ ПРОСМОТРА – ПО ВСЕМ ИЗМЕРИТЕЛЯМ (этап 6 «новых измерителей», 02.10.2026): прежде строка знала
    /// только К, М, Н, и у объекта объёма, длины или площади столбцы были пусты.
    /// </summary>
    public static void FillAmounts(SplitPartRowViewModel row, Amounts amounts)
    {
        foreach (var m in Measures.All)
        {
            row.FieldOf(m).Value = amounts[m] is not { } v || v == 0m ? string.Empty
                : m.IsInteger ? decimal.ToInt64(Math.Round(v, 0, MidpointRounding.AwayFromZero)).ToString(CultureInfo.CurrentCulture)
                : m.IsMoney ? v.ToString("N2", CultureInfo.CurrentCulture)
                : Math.Round(v, 4, MidpointRounding.AwayFromZero).ToString("0.####", CultureInfo.CurrentCulture);
        }
    }

}

/// <summary>
/// РАСПРЕДЕЛЕНИЕ Рв МЕЖДУ ПРЕДМЕТАМИ (решение пользователя, 01.10.2026; с 10.10.2026 – только «Выполнить работу»): между РАЗНЫМИ
/// НАЗВАНИЯМИ – поровну; одноимённые объекты – одно название, между ними – пропорционально числовому измерителю (первый
/// ненулевой из всех шести; все нули – поровну). Остаток округления – последнему, доли сходятся с итогом.
/// </summary>
public static class AmortizationRules
{
    public static double[] Distribute(double total, IReadOnlyList<(string Name, double Measure)> items)
    {
        var shares = new double[items.Count];
        if (items.Count == 0)
        {
            return shares;
        }

        var groups = items.Select((it, i) => (it, i))
            .GroupBy(x => x.it.Name.Trim(), StringComparer.CurrentCultureIgnoreCase)
            .ToList();
        var perName = total / groups.Count;
        foreach (var g in groups)
        {
            var list = g.ToList();
            var sum = list.Sum(x => Math.Abs(x.it.Measure));
            foreach (var (it, i) in list)
            {
                shares[i] = sum > 0d ? perName * Math.Abs(it.Measure) / sum : perName / list.Count;
            }
        }

        // Округление до точности Рв, остаток – последнему.
        var done = 0d;
        for (var i = 0; i < shares.Length - 1; i++)
        {
            shares[i] = WorkTimeRule.Round(shares[i]) ?? 0d;
            done += shares[i];
        }

        shares[^1] = WorkTimeRule.Round(total - done) ?? 0d;
        return shares;
    }

    /// <summary>Вес объекта при распределении – его величина в первом ненулевом измерителе.</summary>
    public static double MeasureOf(Amounts a) => a.FirstNonZero() is { } m ? (double)a.Value(m) : 0d;
}
