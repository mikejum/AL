using System.Globalization;
using AL.Data;
using AL.Services;

namespace AL.ViewModels;

/// <summary>
/// «ИЗМЕНИТЬ» СО СМЕНОЙ ФОРМАТА – ВЕЛИЧИНА ПО КОЭФФИЦИЕНТУ (решения пользователя, 12.10.2026; тест 244). У прежнего названия
/// есть коэффициент собственного измерителя Y в новый X: выбор единицы формата X подставляет взятую величину × коэффициент.
/// Поправить – переписать коэффициент: вопрос «будет переписан – продолжить?»; при снятой «Высчитывать коэффициенты
/// автоматически» и в плановой операции – отказ, курсор на числе.
/// </summary>
public sealed partial class ModifyOperationViewModel
{
    /// <summary>Выбор единицы другого формата в «Станет» – величина по коэффициенту прежнего названия.</summary>
    private void AttachFactorProposal(SplitPartRowViewModel after)
    {
        if (after.UnitField is not { } unitField)
        {
            return;
        }

        unitField.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName != nameof(FieldEntry.SelectedUnit) || after.UnitMeasure is not { } x)
            {
                return;
            }

            var i = AfterRows.IndexOf(after);
            if (i < 0 || FactorProposalAt(i, x) is not { } p)
            {
                return;
            }

            after.FieldOf(x).Value = p.Value.ToString("0.####", CultureInfo.CurrentCulture);
        };
    }

    /// <summary>Предложение величины строки i в измерителе x по коэффициенту прежнего названия; null – не определяется.</summary>
    private (Factor Factor, double Old, double Value)? FactorProposalAt(int i, Measure x)
    {
        if (i >= _sourceMeasure.Count || i >= BeforeRows.Count || i >= _sourceNames.Count
            || _sourceMeasure[i] is not { IsMoney: false } own || x.IsMoney || own == x
            || Factors.Kind(own, x) is not { } pair)
        {
            return null;
        }

        // С количеством – коэффициент ПАРЫ «прежнее название → новое» (13.10.2026), иначе – прежнего названия.
        var target = i < AfterRows.Count ? (AfterRows[i].NameField.Value ?? string.Empty).Trim() : string.Empty;
        var known = pair.IsPair
            ? target.Length == 0 ? null : _repo.PairFactor(_sourceNames[i].Trim(), target, pair)
            : _repo.FactorsOfName(_sourceNames[i].Trim())?.To(own, x);
        var y = (double)BeforeRows[i].Taken.Value(own);
        if (y <= 0d || known is not { } factor)
        {
            return null;
        }

        var value = x.IsPiece ? Math.Round(y * factor) : Math.Round(y * factor, 4, MidpointRounding.AwayFromZero);
        return (pair, factor, value);
    }

    /// <summary>Величины со сменой формата, отличные от предложенных: отказ (переписать нельзя) либо вопрос. false – не записывать.</summary>
    private bool CheckFactorProposals(IReadOnlyList<ModifyObjectInput> items, bool planned)
    {
        var rewrites = new List<string>();
        for (var i = 0; i < items.Count && i < AfterRows.Count; i++)
        {
            var newMeasure = FormatMeasureOf(items[i].Amounts);
            if (newMeasure is null || FactorProposalAt(i, newMeasure) is not { } p)
            {
                continue;
            }

            var x = (double)items[i].Amounts.Value(newMeasure);
            if (newMeasure.Units((decimal)x) == newMeasure.Units((decimal)p.Value))
            {
                continue;
            }

            var field = AfterRows[i].FieldOf(newMeasure);
            if (!UserSettings.Current.AutoFactors || planned)
            {
                ActiveTab = 1;
                return Fail(ResultMeasureWords.ByFactorOfSourceMessage(newMeasure)
                            + p.Value.ToString("0.####", CultureInfo.CurrentCulture) + ".", field);
            }

            var y = (double)BeforeRows[i].Taken.Value(_sourceMeasure[i]!);
            rewrites.Add(p.Factor.IsPair
                ? MergeOperationViewModel.PairRewriteQuestion(new[] { MergeOperationViewModel.PairRewriteLine(p.Factor,
                    _sourceNames[i].Trim(), (AfterRows[i].NameField.Value ?? string.Empty).Trim(), p.Old, x / y) })
                : MergeOperationViewModel.FactorRewriteQuestion(p.Factor, _sourceNames[i].Trim(), p.Old, x / y));
        }

        if (rewrites.Count == 0)
        {
            return true;
        }

        // Несколько строк – один вопрос: «Продолжить?» в конце каждой фразы оставлен только у последней.
        var text = string.Join("\n", rewrites.Take(rewrites.Count - 1).Select(r => r.Replace("\nПродолжить?", string.Empty).Replace(" Продолжить?", string.Empty))
            .Append(rewrites[^1]));
        return _dialog.Confirm(text);
    }
}
