using AL.Data;

namespace AL.ViewModels;

/// <summary>
/// Повтор шаблона (22.10.2026): ввод по названиям («Получить», «Взять в долг», передача, обмен и одалживание без выбора, вторая половина
/// обмена с чужим). Названия и числа первой таблицы окно взяло из образца при создании (<see cref="TemplateReplay.TakeSamples"/>); здесь –
/// получаемое обмена по названиям (вторая таблица), свойства операций и фаз сторон (первая сторона – первая операция образца, вторая –
/// вторая), моменты, «Работа выполнена».
/// </summary>
public sealed partial class ManualExchangeViewModel : ITemplateTarget
{
    internal int? CorrectionOperationId { get; init; }
    public bool SavesTemplate => !CorrectionOperationId.HasValue;
    private LatestOperationEdit? _originalInputs;
    private (int FirstId, int SecondId, DateTime Moment)? _originalSecondSide;

    internal void FillCorrection(TemplateSample sample, DateTime moment)
    {
        var time = GiveOpFields.First(f => f.Name == FOpTime);
        time.Value = moment.ToString(DateFormat, System.Globalization.CultureInfo.CurrentCulture);
        ApplyTemplate(LatestOperationEdit.AtOriginalMoment(sample));
        Labour.TryRead(out var work, out _);
        _originalInputs = new LatestOperationEdit(time.DateValue, work, CorrectionInputs());
        OpenOnAfterTab();
    }

    internal void FillTwoSideCorrection(TemplateSample sample, DateTime moment, DateTime returnMoment)
    {
        var time = GiveOpFields.First(f => f.Name == FOpTime);
        time.Value = moment.ToString(DateFormat, System.Globalization.CultureInfo.CurrentCulture);
        ReceiveOpFields.First(f => f.Name == FOpTime).Value =
            returnMoment.ToString(DateFormat, System.Globalization.CultureInfo.CurrentCulture);
        ApplyTemplate(new TemplateMatch(sample with
        {
            Operations = sample.Operations.Select(op => op with { FutureOffset = null }).ToArray()
        }, Array.Empty<(TemplateSource, int)>()));
        Labour.TryRead(out var work, out _);
        _originalInputs = new LatestOperationEdit(time.DateValue, work, CorrectionInputs());
        _originalSecondSide = (sample.Main.Id, sample.Operations[1].Id,
            returnMoment.AddTicks(-(returnMoment.Ticks % TimeSpan.TicksPerMinute)));
    }

    private bool TrySaveTwoSideText(int firstId, int secondId, ExchangeSideInput first, ExchangeSideInput second, int subjectId)
    {
        try
        {
            _repo.CorrectOperations(new[]
            {
                ReadSideCorrection(firstId, first, GiveOpFields),
                ReadSideCorrection(secondId, second, ReceiveOpFields)
            }, subjectId);
            return true;
        }
        catch (Exception ex)
        {
            _dialog.ShowError($"Не удалось записать исправление. {ex.Message}");
            return false;
        }
    }

    private OperationTextCorrection ReadSideCorrection(int id, ExchangeSideInput side, IEnumerable<FieldEntry> fields)
        => LatestOperationEdit.ReadText(_repo, id, side.Comment ?? string.Empty, fields, group => group switch
        {
            "phaseExpense" => side.ExpensePhaseValues,
            "phaseIncome" => side.IncomePhaseValues,
            _ => side.OperationValues
        });

    private IEnumerable<FieldEntry> CorrectionInputs()
        => _giveRecords.Concat(_takeRecords).SelectMany(record => record);

    internal bool ReceiptInputsUnchanged(ExchangeSideInput side, double work)
        => _originalInputs?.IsTextOnly(side.OperationTime, work, CorrectionInputs()) == true;

    public void OpenOnAfterTab()
    {
        if (ShowEmptyBefore)
        {
            ObjectTabIndex = 1;
        }
    }

    public void ApplyTemplate(TemplateMatch match)
    {
        var sample = match.Sample;

        // Память кнопки относится к новой операции. При повторе действие задаёт сам шаблон.
        if (ReceiveMenu && !DeferWrite)
            Next = sample.Action == 12 ? ReceiveNext.Exchange : ReceiveNext.Receive;

        // Обмен по названиям: получаемое – во вторую таблицу.
        if (!_oneWay)
        {
            var received = sample.Received;
            for (var i = 0; i < Math.Min(received.Count, _takeRecords.Count); i++)
            {
                SetValue(_takeRecords[i], FName, received[i].Name);
                foreach (var m in Measures.All)
                {
                    SetNumber(_takeRecords[i], i, 1, m.Field, NumberText(received[i].Amounts.Abs()[m], m), received[i].Name);
                }
            }
        }

        // Вторая половина обмена с чужим (первое окно – отдаваемое) – своя операция образца: та, где получено.
        var ops = sample.Operations;
        var first = DeferWrite && ops.Count > 1 ? ops.FirstOrDefault(o => o.Income.Any(x => !x.Amounts.AnyNegative)) ?? ops[^1] : ops[0];
        var deferredExchange = DeferWrite && sample.Action == 12;
        TemplateReplay.FillProperties(GiveOpFields, sample, first, deferredExchange ? null : Labour, FOpTime, DateFormat,
            copyComment: !(_receive && sample.Action == AL.Services.OperationVerbs.Transfer));
        if (deferredExchange && sample.LabourHours > sample.GivenLabourHours)
        {
            TemplateReplay.SetHours(Labour.Field, sample.LabourHours - sample.GivenLabourHours);
        }
        if (!DeferWrite && ops.Count > 1)
        {
            TemplateReplay.FillProperties(ReceiveOpFields, sample, ops[1], null, FOpTime, DateFormat);
        }
        else if (!DeferWrite && sample.LatestOffset is { } back && back != first.FutureOffset)
        {
            // «Взять в долг» и одалживание по названиям: возврат пишет служебная операция – её срок.
            TemplateReplay.SetMoment(ReceiveOpFields, back, FOpTime, DateFormat);
        }
    }
}
