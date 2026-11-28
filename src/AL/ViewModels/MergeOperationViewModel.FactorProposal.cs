using System.Globalization;
using AL.Data;
using AL.Services;

namespace AL.ViewModels;

/// <summary>
/// ИТОГ ПО КОЭФФИЦИЕНТАМ ПЕРЕВОДА (решения пользователя, 12.10.2026; тест 244). Среди исходных есть объекты без измерителя
/// итога X, но у каждого – коэффициент в X: окно предлагает итог по коэффициентам (ValueByFactors). Поправить его значит
/// переписать коэффициент; это возможно, только если без X одно название, «Высчитывать коэффициенты автоматически»
/// включено и операция фактическая – тогда при записи вопрос «будет переписан – продолжить?». Иначе переписать нечего
/// (названий несколько – неизвестно, чей коэффициент неверен) либо нельзя: «Число» нередактируемое, в нём предложенное.
/// </summary>
public sealed partial class MergeOperationViewModel
{
    /// <summary>Подсказка запертого «Числа».</summary>
    public const string FactorLockTip =
        "Итог вычислен по коэффициентам перевода исходных объектов и не правится: переписать коэффициент здесь нельзя "
        + "(без этого измерителя несколько названий, название итога предложено Системой, снята галочка «Высчитывать коэффициенты перевода автоматически» "
        + "либо операция плановая). Коэффициенты правятся в «Коэффициентах».";

    public const string ConservedResultLockTip =
        "Итог равен сумме взятых величин исходных объектов и не редактируется.";

    /// <summary>
    /// Предложение итога в сохраняющем измерителе <paramref name="x"/> по коэффициентам и признак «переписать нельзя».
    /// null – по коэффициентам ничего не предлагается (исходных без X нет либо у кого-то нет коэффициента).
    /// </summary>
    private (double Value, bool Locked)? FactorProposal(Measure x)
    {
        if (x.IsPiece || x.IsMoney || ValueByFactors(x) is not { } value)
        {
            return null;
        }

        var others = BeforeRows.Where(r => !HasMeasure(r, x)).ToList();
        var locked = others.Select(r => r.Name.Trim()).Distinct(StringComparer.OrdinalIgnoreCase).Count() > 1
                     || others.Select(OwnOf).Distinct().Count() > 1
                     || !WritesFactors
                     || PlannedNow();
        return (value, locked);
    }

    /// <summary>Операция плановая: исходные плановые либо момент операции позже регистрации.</summary>
    private bool PlannedNow()
    {
        if (_sourcePlanned)
        {
            return true;
        }

        var reg = FieldNamed(FRegTime)?.Value;
        var op = FieldNamed(FOpTime)?.Value;
        return TryParseDate(reg, out var r) && TryParseDate(op, out var o) && o > r;
    }

    /// <summary>
    /// «Число» итога запирается, если измеритель известен у всех исходных и сохраняется либо итог по коэффициентам переписать нельзя;
    /// в нём – предложенное. Зовут пересчёт «Станет», выбор единицы и смена момента операции.
    /// </summary>
    private void ApplyFactorLock()
    {
        if (!UnitInput || _numberField is null || _unitField?.SelectedUnit is not { } chosen)
        {
            return;
        }

        // Масса и прочие сохраняющиеся измерители, известные у всех исходных, не зависят от варианта «Собрать/Сплавить».
        var conserved = Measures.Conserved.Contains(chosen.Measure) && BeforeRows.Count > 0
            && BeforeRows.All(row => HasMeasure(row, chosen.Measure));
        var locked = conserved ? ((double Value, bool Locked)?)((double)TakenTotal(chosen.Measure), true)
            : FactorProposal(chosen.Measure) is { Locked: true } p ? p : ((double Value, bool Locked)?)null;
        if (locked is { } lp && ResultField(chosen.Measure) is { } hidden)
        {
            _edited[chosen.Measure.Code] = false;
            _updating[chosen.Measure.Code] = true;
            try
            {
                hidden.Value = NumberText(lp.Value);
            }
            finally
            {
                _updating[chosen.Measure.Code] = false;
            }

            _numberEdited = false;
            SyncNumberFromHidden();
        }

        _numberField.IsReadOnly = locked is not null;
        _numberField.LockTip = conserved ? ConservedResultLockTip : locked is not null ? FactorLockTip : null;
    }

    /// <summary>
    /// Проверка при записи: итог отличается от предложенного по коэффициентам – запрет (переписать нельзя) либо вопрос
    /// о переписывании коэффициента. false – записывать нельзя (сообщение показано либо пользователь отказался).
    /// </summary>
    private bool CheckFactorProposal(Measure measure, double result, FieldEntry? measureField)
    {
        if (FactorProposal(measure) is not { } p
            || measure.Units((decimal)Math.Round(result, 4, MidpointRounding.AwayFromZero))
               == measure.Units((decimal)p.Value))
        {
            return true;
        }

        var text = p.Value.ToString("0.####", CultureInfo.CurrentCulture);
        if (p.Locked)
        {
            ActiveTab = 1;
            return Fail(ResultMeasureWords.ByFactorsMessage(measure) + text + ".", measureField);
        }

        var row = BeforeRows.First(r => !HasMeasure(r, measure));
        var factor = Factors.Kind(OwnOf(row)!, measure)!;
        var old = FactorTo(row, measure)!.Value;
        var withMeasure = (double)TakenTotal(measure);
        var count = BeforeRows.Where(r => !HasMeasure(r, measure)).Sum(TakenOwn);
        var fresh = (result - withMeasure) / count;
        if (_dialog.Confirm(factor.IsPair
                ? PairRewriteQuestion(new[] { PairRewriteLine(factor, row.Name.Trim(), ResultNameNow, old, fresh) })
                : FactorRewriteQuestion(factor, row.Name.Trim(), old, fresh)))
        {
            return true;
        }

        ActiveTab = 1;
        FieldFocus.Request(VisibleField(measureField));
        return false;
    }

    /// <summary>Вопрос величины исходных (SourceAmountRequest); тесты подменяют, окно показывает форму.</summary>
    public Func<IReadOnlyList<SourceAmountItem>, Measure, double, IReadOnlyList<double>?>? AskSourceAmounts { get; set; }

    /// <summary>
    /// КОЭФФИЦИЕНТЫ ПРИ НЕСКОЛЬКИХ НАЗВАНИЯХ БЕЗ ИЗМЕРИТЕЛЯ ИТОГА (решения пользователя, 12.10.2026; тест 246). Одно название
    /// без X – коэффициент считает NewFactor. Названий два и больше, у части нет коэффициента: одно такое – его коэффициент
    /// = (итог − сумма с X − сумма по известным коэффициентам) ÷ взятое; несколько – окно спрашивает величину X взятого у
    /// каждого (SourceAmountRequest). Пишутся без вопроса (коэффициенты новые). Плановая операция и снятая «Высчитывать
    /// коэффициенты автоматически» – ничего (доля в отчётах «?»). false – записывать нельзя (отказ либо «Назад»).
    /// </summary>
    private bool SeveralNameFactors(Measure x, double result, double withMeasure, bool planned, FieldEntry? field,
        List<(int ObjectId, string Name, Factor Factor, double Value)> staged)
    {
        if (planned || !WritesFactors || x.IsPiece || x.IsMoney)
        {
            return true;
        }

        var others = BeforeRows.Where(r => !HasMeasure(r, x)).ToList();
        if (others.Count == 0 || others.Any(r => !IsConvertibleRow(r, x)))
        {
            return true;
        }

        var groups = others.GroupBy(r => r.Name.Trim(), StringComparer.OrdinalIgnoreCase).ToList();
        var unknown = groups.Where(g => g.Any(r => FactorTo(r, x) is null)).ToList();
        // Названий здесь несколько – коэффициент пары не пишется (только у одноимённых, 22.10.2026): спрашивать нечего.
        if (groups.Count < 2 || unknown.Count == 0 || unknown.Any(g => Factors.Kind(OwnOf(g.First())!, x)?.IsPair == true))
        {
            return true;
        }

        var known = groups.Except(unknown).Sum(g => g.Sum(r => TakenOwn(r) * FactorTo(r, x)!.Value));
        var rest = result - withMeasure - known;
        if (rest <= 1e-9)
        {
            ActiveTab = 1;
            return Fail(NumericField.InsufficientResultMessage, field);
        }

        var items = unknown.Select(g => new SourceAmountItem(g.Key, OwnOf(g.First())!, g.Sum(TakenOwn))).ToList();
        IReadOnlyList<double>? amounts;
        if (items.Count == 1)
        {
            amounts = new[] { rest };
        }
        else
        {
            amounts = (AskSourceAmounts ?? ((i, m, r) => SourceAmountRequest.Ask(_shell, _dialog, i, m, r)))(items, x, rest);
            if (amounts is null)
            {
                ActiveTab = 1;
                FieldFocus.Request(VisibleField(field));
                return false;
            }
        }

        for (var i = 0; i < items.Count; i++)
        {
            var first = unknown[i].First();
            staged.Add((first.ObjectId, first.Name.Trim(), Factors.Kind(items[i].Own, x)!, amounts[i] / items[i].Taken));
        }

        return true;
    }

    /// <summary>
    /// Отложить вычисленный коэффициент (13.10.2026): у названия – по объекту исходного, у пары – «исходное → итог» (итог –
    /// название, которое пишет операция).
    /// </summary>
    private void StageFactor(int objectId, string sourceName, string resultName, Factor factor, double value)
    {
        if (factor.IsPair)
        {
            if (SameNameSources)   // пары – только у одноимённых исходных (решение пользователя, 22.10.2026)
            {
                _repo.StagePairFactor(objectId, sourceName, resultName, factor, value);
            }
        }
        else
        {
            _repo.StageObjectFactor(objectId, factor, value);
        }
    }

    /// <summary>Строка вопроса о переписывании пары: «К↔К «Ножка» → «Стол»: 0,25 → 0,3333».</summary>
    public static string PairRewriteLine(Factor kind, string source, string result, double old, double fresh)
        => $"{kind.Column} «{source}» → «{result}»: {old.ToString("0.####", CultureInfo.CurrentCulture)} → "
           + fresh.ToString("0.####", CultureInfo.CurrentCulture);

    /// <summary>Вопрос о переписывании коэффициентов пар – общий окнам «Собрать/Сплавить», «Расплавить», «Изменить».</summary>
    public static string PairRewriteQuestion(IReadOnlyList<string> lines)
        => (lines.Count == 1 ? "Коэффициент перевода пары будет переписан:\n" : "Коэффициенты перевода пар будут переписаны:\n")
           + string.Join("\n", lines) + "\nПродолжить?";

    /// <summary>Вопрос о переписывании коэффициента – общий окнам «Собрать/Сплавить», «Расплавить», «Изменить».</summary>
    public static string FactorRewriteQuestion(Factor factor, string name, double old, double fresh)
        => $"Коэффициент перевода {factor.Column} названия «{name}» будет переписан: "
           + $"{old.ToString("0.####", CultureInfo.CurrentCulture)} → {fresh.ToString("0.####", CultureInfo.CurrentCulture)}. Продолжить?";
}
