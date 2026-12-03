using System.Globalization;
using AL.Data;
using AL.Services;

namespace AL.ViewModels;

/// <summary>
/// ПОВТОР ШАБЛОНА «ДОБАВИТЬ» (решения пользователя, 22.10.2026): исходных нет – окно добавления открывается с названиями, числами и
/// местами добавленного в образце, свойствами операции и фазы, моментом и «Работой выполнена».
/// </summary>
public sealed partial class AddOperationViewModel
{
    private TemplateSample? _templateSample;
    private (int Id, DateTime Moment)? _correction;

    internal bool? TryOpenCorrection(int operationId)
    {
        if (_repo.GetTemplateSample(operationId) is not { } sample
            || _repo.GetOperationMoments(operationId).Moment is not { } moment
            || _appState.CurrentSubjectId is not int subject
            || sample.Main.Income.Count == 0
            || sample.Main.Income.Any(item => item.SubjectId != subject))
        {
            return null;
        }

        _correction = (operationId, moment);
        try
        {
            return OpenFromTemplate(sample);
        }
        finally
        {
            _correction = null;
        }
    }

    /// <summary>Открыть окно добавления по образцу шаблона; true – объекты записаны.</summary>
    public bool OpenFromTemplate(TemplateSample sample)
    {
        var added = sample.Main.Income;
        if (added.Count == 0)
        {
            _dialog.ShowMessage(Lang.T("В операции шаблона нет добавленных объектов."));
            return false;
        }

        _templateSample = sample;
        try
        {
            return OpenAddPanel(added.Select(o => o.Name).ToList());
        }
        finally
        {
            _templateSample = null;
        }
    }

    /// <summary>Вкладки и строки уровня операции – по образцу (зовёт OpenAddPanel перед показом окна).</summary>
    private void ApplyTemplate(IReadOnlyList<AL.Views.ObjectTab> tabs, IReadOnlyList<FieldEntry> operationLevel)
    {
        if (_templateSample is not { } sample)
        {
            return;
        }

        var added = sample.Main.Income;
        for (var i = 0; i < Math.Min(tabs.Count, added.Count); i++)
        {
            var fields = tabs[i].Fields;
            var item = added[i];
            var own = item.Amounts.FirstNonZero();
            if (UnitInput)
            {
                var unit = fields.FirstOrDefault(f => f.Name == FUnit);
                var number = fields.FirstOrDefault(f => f.Name == FNumber);
                // Величина – в основной единице собственного измерителя (так она и хранится).
                if (_correction is null && own is not null && unit?.UnitItems?.FirstOrDefault(c => !c.IsHeader && !c.IsSeparator && !c.IsNewUnit
                        && c.Measure == own && c.Unit is { Ratio: 1d }) is { } choice)
                {
                    unit.SelectedUnit = choice;
                }

                if (number is not null && own is not null)
                {
                    var value = item.Amounts[own];
                    number.Value = _correction is not null && unit?.SelectedUnit?.Measure == own
                        && value is decimal amount && unit.UnitRatio > 0
                        ? (amount / (decimal)unit.UnitRatio).ToString(CultureInfo.CurrentCulture)
                        : MergePartRowViewModel.Format(own, value);
                }
            }
            else
            {
                foreach (var m in Measures.All)
                {
                    if (fields.FirstOrDefault(f => f.Name == m.Field) is { IsReadOnly: false } field)
                    {
                        field.Value = item.Amounts[m] is { } v && v != 0m ? MergePartRowViewModel.Format(m, v) : string.Empty;
                    }
                }
            }

            if (fields.FirstOrDefault(f => Links.IsPlaceField(f.Name)) is { IsReadOnly: false, IsHidden: false } place)
            {
                place.Value = string.IsNullOrEmpty(item.Place) ? _repo.MainStorageName : item.Place;
            }
        }

        var op = sample.Main;
        foreach (var f in operationLevel)
        {
            if (f.Name == OpComment)
            {
                if (!f.IsHidden || _correction is not null) f.Value = op.Comment ?? string.Empty;
            }
            else if (f.Name == FTimeOp && _correction is { } correction)
            {
                f.Value = correction.Moment.ToString(DateFormat, CultureInfo.CurrentCulture);
            }
            else if (f.Name == FTimeOp && sample.FutureOffset is { } offset)
            {
                f.Value = (AppClock.Now + offset).ToString(DateFormat, CultureInfo.CurrentCulture);
            }
            else if (_operationFields.FirstOrDefault(o => o.Name == f.Name) is { } of)
            {
                f.Value = op.OperationValues.TryGetValue(of.Id, out var v) ? v : string.Empty;
            }
            else if (_phaseFields.FirstOrDefault(p => PhaseFieldRule.Named(p.Name, false) == f.Name) is { } pf)
            {
                f.Value = op.IncomeValues.TryGetValue(pf.Id, out var v) ? v : string.Empty;
            }
        }

        if (sample.LabourHours > 0)
        {
            TemplateReplay.SetHours(Labour.Field, sample.LabourHours);
        }
    }
}
