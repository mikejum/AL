using System.Globalization;
using AL.Data;
using AL.Services;

namespace AL.ViewModels;

/// <summary>
/// «РАСПЛАВИТЬ» И СПЛАВЛЕНИЕ ЕДИНИЦ – ИТОГ ПО КОЭФФИЦИЕНТУ ИСХОДНОГО (решения пользователя, 12.10.2026; тест 244). У исходного
/// нет измерителя итога X, но у названия есть коэффициент собственного измерителя в X: окно предлагает собственную величину
/// × коэффициент. Поправить – переписать коэффициент: вопрос «будет переписан – продолжить?»; при снятой «Высчитывать
/// коэффициенты автоматически» и в плановой операции переписать нельзя – отказ, курсор на числе. Название исходного одно,
/// случая «несколько названий» здесь нет. База проверяет то же (GuardMeltFactorTx).
/// </summary>
public sealed partial class RemeltOperationViewModel
{
    private FactorValues? _sourceFactors;
    private bool _sourceFactorsRead;

    /// <summary>Собственный измеритель исходного – по «Фт» эталона, иначе по числам.</summary>
    private Measure? SourceOwn
        => Measures.ByCodeOrNull(_repo.MeasureOfObjectName(_source.Name)) ?? _source.Amounts.FirstNonZero();

    /// <summary>Название итога, как вписано сейчас.</summary>
    private string ResultNameNow => (AfterRows.Count > 0 ? AfterRows[0].NameField.Value ?? string.Empty : string.Empty).Trim();

    /// <summary>Название по умолчанию, предложенное окном («… расплавленный»).</summary>
    private string? _defaultName;

    /// <summary>
    /// Коэффициент определяется и пишется только при пользовательском названии итога (решение пользователя, 22.10.2026): название
    /// осталось предложенным окном – как при снятой «Высчитывать коэффициенты перевода автоматически».
    /// </summary>
    private bool WritesFactors
        => UserSettings.Current.AutoFactors
           && !(_defaultName is not null && string.Equals(ResultNameNow, _defaultName.Trim(), StringComparison.CurrentCultureIgnoreCase));

    /// <summary>
    /// Вид перевода исходного в итог X (13.10.2026): коэффициент названия (М↔П, М↔О, М↔Д) либо пары «исходное → итог» (с
    /// количеством; штучный итог из штучного – К↔К). null – перевода нет.
    /// </summary>
    private static Factor? MeltKind(Measure own, Measure x) => own == x ? (own.IsPiece ? Factors.QtyQty : null) : Factors.Kind(own, x);

    /// <summary>Коэффициент исходного в X: у названия либо у пары с итогом (null – нет).</summary>
    private double? KnownMeltFactor(Measure own, Measure x, Factor kind, string? resultName = null)
    {
        if (kind.IsPair)
        {
            var result = (resultName ?? ResultNameNow).Trim();
            return result.Length > 0 ? _repo.PairFactor(_source.Name.Trim(), result, kind) : null;
        }

        if (!_sourceFactorsRead)
        {
            _sourceFactorsRead = true;
            try
            {
                _sourceFactors = _repo.FactorsOfObject(_source.ObjectId);
            }
            catch
            {
                _sourceFactors = null;
            }
        }

        return _sourceFactors?.To(own, x);
    }

    /// <summary>Поле и текст, вписанные предложением (правка пользователя предложение не перебивает).</summary>
    private (Measure Measure, string Text)? _proposed;

    /// <summary>
    /// Вписать в «Станет» величину по коэффициенту для итога <paramref name="resultName"/>: прежнее предложение (если его не
    /// правили) стирается, новое – в первое сохраняющее поле, где оно есть.
    /// </summary>
    private void ProposeByFactor(SplitPartRowViewModel row, string? resultName)
    {
        if (_proposed is { } was)
        {
            if (row.FieldOf(was.Measure).Value != was.Text)
            {
                return;   // число правил пользователь
            }

            row.FieldOf(was.Measure).Value = string.Empty;
            _proposed = null;
        }

        if (Measures.Conserved.Select(x => (X: x, P: MeltProposal(x, resultName))).FirstOrDefault(t => t.P is not null)
            is { P: { } p } byFactor)
        {
            var text = FmtAmount(byFactor.X, (decimal)p.Value);
            row.FieldOf(byFactor.X).Value = text;
            _proposed = (byFactor.X, text);
        }
    }

    /// <summary>Предложение итога в X по коэффициенту исходного; null – не определяется.</summary>
    private (Factor Factor, double Old, double Value)? MeltProposal(Measure x, string? resultName = null)
    {
        if (x.IsMoney || SourceOwn is not { IsMoney: false } own || MeltKind(own, x) is not { } pair
            || (own != x && _source.Amounts.Value(x) != 0m) || _source.Amounts.Value(Measures.Sum) != 0m
            || _source.Amounts.Value(own) <= 0m)
        {
            return null;
        }

        if (KnownMeltFactor(own, x, pair, resultName) is not { } factor)
        {
            return null;
        }

        var raw = (double)_source.Amounts.Value(own) * factor;
        return (pair, factor, x.IsPiece ? Math.Max(1d, Math.Round(raw, MidpointRounding.AwayFromZero)) : Math.Round(raw, 4, MidpointRounding.AwayFromZero));
    }

    /// <summary>
    /// НОВЫЙ КОЭФФИЦИЕНТ ИСХОДНОГО (этап 4; с 13.10.2026 – и пары «исходное → итог»): итог X из собственной величины Y – X ÷ Y.
    /// Условия – как у «Собрать»: не плановая операция (величина – прогноз), у исходного нет измерителя итога (кроме штучного
    /// итога из штучного – К↔К) и номинала, значение отличается от уже записанного.
    /// </summary>
    private (Factor Factor, double Value)? NewMeltFactor(Measure? own, Measure measure, double result, bool planned)
    {
        if (planned || own is not { IsMoney: false } o || MeltKind(o, measure) is not { } kind
            || (o != measure && _source.Amounts.Value(measure) != 0m) || _source.Amounts.Value(Measures.Sum) != 0m)
        {
            return null;
        }

        var ownValue = (double)_source.Amounts.Value(o);
        if (ownValue <= 0d)
        {
            return null;
        }

        var value = result / ownValue;
        var known = KnownMeltFactor(o, measure, kind);
        return known is null || Math.Abs(known.Value - value) > 1e-9 * Math.Max(1d, Math.Abs(value)) ? (kind, value) : null;
    }

    /// <summary>Итог отличается от предложенного – отказ (переписать нельзя) либо вопрос. false – не записывать.</summary>
    private bool CheckMeltProposal(Measure measure, double result, FieldEntry? field, bool planned)
    {
        if (MeltProposal(measure) is not { } p || measure.Units((decimal)result) == measure.Units((decimal)p.Value))
        {
            return true;
        }

        ActiveTab = 1;
        if (!WritesFactors || planned)
        {
            return Fail(ResultMeasureWords.ByFactorOfSourceMessage(measure)
                        + p.Value.ToString("0.####", CultureInfo.CurrentCulture) + ".", field);
        }

        var fresh = result / (double)_source.Amounts.Value(SourceOwn!);
        if (_dialog.Confirm(p.Factor.IsPair
                ? MergeOperationViewModel.PairRewriteQuestion(new[] { MergeOperationViewModel.PairRewriteLine(p.Factor, _source.Name.Trim(), ResultNameNow, p.Old, fresh) })
                : MergeOperationViewModel.FactorRewriteQuestion(p.Factor, _source.Name.Trim(), p.Old, fresh)))
        {
            return true;
        }

        FieldFocus.Request(field);
        return false;
    }
}
