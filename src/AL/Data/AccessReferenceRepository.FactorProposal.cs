using System.Data.OleDb;
using System.Globalization;

namespace AL.Data;

/// <summary>
/// ИТОГ ПО КОЭФФИЦИЕНТАМ ПЕРЕВОДА – СТРАХОВКА БАЗЫ (решения пользователя, 12.10.2026; тест 244; окно проверяет то же –
/// MergeOperationViewModel.FactorProposal). Исходные без измерителя итога, но с коэффициентом в него, дают итог по
/// коэффициентам. Другой итог допустим, только если коэффициент этим действием переписывается (отложен окном:
/// одно название без измерителя, «Высчитывать коэффициенты автоматически», фактическая операция); иначе – отказ.
/// </summary>
public sealed partial class AccessReferenceRepository
{
    /// <param name="without">Исходные без измерителя итога: объект, ссылка справочника, исходные и взятые величины.</param>
    private void GuardFactorResultTx(OleDbConnection conn, OleDbTransaction tx, Measure cm, decimal resultValue,
        decimal withMeasure, string? resultName, IReadOnlyList<(int SourceId, int ObjRef, Amounts Orig, Amounts Taken)> without,
        bool pairsAllowed = true)
    {
        if (without.Count == 0)
        {
            return;
        }

        var expected = withMeasure;
        var resultRef = ResultRefTx(conn, tx, resultName);
        var names = new HashSet<string>(StringComparer.CurrentCultureIgnoreCase);
        var owns = new HashSet<Measure>();
        foreach (var s in without)
        {
            // Как в окне (IsConvertibleRow): измеритель известен, не денежный, пара с итогом есть, номинала рядом нет.
            if (MeasureOfObjectTx(conn, tx, s.ObjRef, s.Orig) is not { IsMoney: false } own || own == cm
                || Factors.Kind(own, cm) is null || s.Orig.Value(Measures.Sum) != 0m
                || (!pairsAllowed && Factors.Kind(own, cm)!.IsPair)   // пары – только у одноимённых исходных (22.10.2026)
                || FactorToTx(conn, tx, s.ObjRef, resultRef, own, cm) is not { } factor)
            {
                return;   // по коэффициентам итог не определяется – проверять нечего
            }

            expected += s.Taken.Value(own) * (decimal)factor;
            names.Add(ReadCatalogName(conn, tx, s.ObjRef).Trim());
            owns.Add(own);
        }

        expected = Math.Round(expected, 4, MidpointRounding.AwayFromZero);
        if (cm.Units(resultValue) == cm.Units(expected))
        {
            return;
        }

        // Коэффициент переписывается этим действием – итог задан пользователем.
        if (names.Count == 1 && owns.Count == 1 && FactorStagedFor(without.Select(s => s.SourceId), names.First()))
        {
            return;
        }

        throw new InvalidOperationException(
            $"«{cm.Field}» на выходе должна равняться величине по коэффициентам перевода исходных объектов: "
            + expected.ToString("0.####", CultureInfo.CurrentCulture) + ".");
    }

    /// <summary>
    /// «Расплавить» и сплавление единиц: итог в сохраняющем измерителе X, которого у исходного нет, а коэффициент
    /// собственного измерителя в X у названия есть – итог равен собственной величине × коэффициент, если коэффициент этим
    /// действием не переписывается.
    /// </summary>
    private void GuardMeltFactorTx(OleDbConnection conn, OleDbTransaction tx, int sourceId, int srcRef,
        Amounts source, Amounts result, string? resultName)
    {
        if (MeasureConversion.ResultMeasure(result) is not { IsPiece: false, IsMoney: false } x
            || MeasureOfObjectTx(conn, tx, srcRef, source) is not { IsMoney: false } own || own == x
            || source.Value(x) != 0m || source.Value(Measures.Sum) != 0m || source.Value(own) <= 0m
            || FactorToTx(conn, tx, srcRef, ResultRefTx(conn, tx, resultName), own, x) is not { } factor)
        {
            return;
        }

        var expected = Math.Round(source.Value(own) * (decimal)factor, 4, MidpointRounding.AwayFromZero);
        if (x.Units(result.Value(x)) == x.Units(expected)
            || FactorStagedFor(new[] { sourceId }, ReadCatalogName(conn, tx, srcRef).Trim()))
        {
            return;
        }

        throw new InvalidOperationException(
            $"«{x.Field}» на выходе должна равняться величине по коэффициенту перевода исходного объекта: "
            + expected.ToString("0.####", CultureInfo.CurrentCulture) + ".");
    }

    /// <summary>
    /// «Изменить» со сменой формата own → target: у прежнего названия коэффициент есть – новая величина равна взятой ×
    /// коэффициент, если коэффициент этим действием не переписывается.
    /// </summary>
    private void GuardModifyFactorTx(OleDbConnection conn, OleDbTransaction tx, int sourceId, int srcRef,
        Measure own, Measure target, decimal taken, decimal result, string? resultName)
    {
        if (Factors.Kind(own, target) is null || taken <= 0m
            || FactorToTx(conn, tx, srcRef, ResultRefTx(conn, tx, resultName), own, target) is not { } factor)
        {
            return;
        }

        var raw = taken * (decimal)factor;
        var expected = target.IsPiece ? Math.Round(raw) : Math.Round(raw, 4, MidpointRounding.AwayFromZero);
        if (target.Units(result) == target.Units(expected)
            || FactorStagedFor(new[] { sourceId }, ReadCatalogName(conn, tx, srcRef).Trim()))
        {
            return;
        }

        throw new InvalidOperationException(
            $"«{target.Field}» после изменения должна равняться величине по коэффициенту перевода исходного объекта: "
            + expected.ToString("0.####", CultureInfo.CurrentCulture) + ".");
    }

    /// <summary>Коэффициенты записи справочника (текущие).</summary>
    private static FactorValues CatalogFactorsTx(OleDbConnection conn, OleDbTransaction tx, int objRef)
    {
        using var cmd = new OleDbCommand(
            $"SELECT {Factors.ColumnsSql()} FROM {Q(PriceCatalog.OwnerTable)} WHERE [ID] = ?", conn, tx);
        cmd.Parameters.Add("?", OleDbType.Integer).Value = objRef;
        using var r = cmd.ExecuteReader();
        return r.Read() ? FactorValues.Read(r) : FactorValues.Empty;
    }

    /// <summary>Ключ итогового названия (null – названия ещё нет: пар у него быть не может).</summary>
    private int? ResultRefTx(OleDbConnection conn, OleDbTransaction tx, string? resultName)
        => string.IsNullOrWhiteSpace(resultName) ? null : FindCatalogRefByName(conn, tx, TextNorm.Normalize(resultName));

    /// <summary>
    /// Перевод собственной величины исходного в измеритель итога: коэффициент названия (М↔П, М↔О, М↔Д) либо пары «исходный →
    /// итоговый» (с количеством, 13.10.2026). null – перевода нет.
    /// </summary>
    private static double? FactorToTx(OleDbConnection conn, OleDbTransaction tx, int srcRef, int? resultRef, Measure own, Measure x)
        => Factors.Between(own, x) is not null
            ? CatalogFactorsTx(conn, tx, srcRef).To(own, x)
            : Factors.PairBetween(own, x) is { } kind && resultRef is int r ? PairFactorTx(conn, tx, srcRef, r, kind) : null;

    /// <summary>Отложен ли коэффициент для одного из объектов либо для названия.</summary>
    private bool FactorStagedFor(IEnumerable<int> objectIds, string name)
    {
        var ids = objectIds.ToHashSet();
        lock (_stagedFactors)
        {
            return _stagedFactors.Any(s => s.ObjectId is int id && ids.Contains(id)
                                           || s.Name is { } n && string.Equals(n.Trim(), name, StringComparison.CurrentCultureIgnoreCase));
        }
    }
}
