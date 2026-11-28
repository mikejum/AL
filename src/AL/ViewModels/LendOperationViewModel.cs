using AL.Data;
using AL.Services;

namespace AL.ViewModels;

/// <summary>
/// Встроенное окно операции «Одолжить» (Номер 13): передача с возвратом. Наследует всю
/// механику окна «Обменять» (два ярлыка объектов + два набора свойств), но:
///   • ОБА ярлыка объектов показывают ОДНИ И ТЕ ЖЕ выбранные объекты. «Было» — сколько
///     изъять (передать, стандартно); «Станет» — сколько необходимо ВЕРНУТЬ (величины
///     могут отличаться от переданных);
///   • нижние наборы свойств — не «Субъект»/«Контрагент», а «Передача»/«Возврат»
///     (у каждого свои даты, комментарий и свойства фаз);
///   • передача может быть фактической ИЛИ плановой, возврат — всегда плановый и ВСЕГДА
///     позже передачи.
/// Одни и те же объекты в обоих ярлыках достигаются передачей в базовый конструктор
/// одинакового списка идентификаторов как «отдаваемых», так и «получаемых».
/// </summary>
public sealed class LendOperationViewModel : ExchangeOperationViewModel
{
    private (int Id, DateTime? Moment, string[] Names)? _originalReturn;

    public LendOperationViewModel(IReferenceRepository repo, IDialogService dialog, IShellHost shell,
        int subjectId, string subjectName, int counterpartyId, string counterpartyName,
        IReadOnlyList<int> objectIds)
        : base(repo, dialog, shell, subjectId, subjectName, counterpartyId, counterpartyName,
            objectIds, objectIds, operationNumber: 13)
    {
    }

    public override string HeaderText => CorrectionOperationId.HasValue ? "2. Исправить"
        : AL.Services.Lang.T("2. Одолжить");

    public override string HelpTopic => "Одолжить";

    public override string CommitText => CorrectionOperationId.HasValue ? "Исправить" : FinalCommit ? "Выполнить" : "Одолжить";

    internal bool FillLoanCorrection(TemplateSample sample, DateTime moment, DateTime returnMoment)
    {
        var returned = sample.Operations[1];
        if (AfterRows.Count != returned.Income.Count)
        {
            return false;
        }

        FillCorrection(sample with { Operations = new[] { sample.Main }, LatestOffset = null }, moment);
        var returnTime = CounterpartyFields.First(f => f.Name == FOpTime);
        returnTime.Value = returnMoment.ToString(DateFormat, System.Globalization.CultureInfo.CurrentCulture);
        TemplateReplay.FillProperties(CounterpartyFields.Concat(TakeExpenseFields).Concat(TakeIncomeFields),
            sample, returned with { FutureOffset = null }, null, FOpTime, DateFormat);
        for (var i = 0; i < AfterRows.Count; i++)
        {
            if (!AfterRows[i].NameField.IsReadOnly)
            {
                AfterRows[i].NameField.Value = returned.Income[i].Name;
            }
        }

        _originalReturn = (returned.Id, returnTime.DateValue, AfterRows.Select(r => r.NameField.Value.Trim()).ToArray());
        return true;
    }

    /// <summary>Второе действие одалживания — «Возврат» (у обмена на этом месте «Получение»).</summary>
    /// ⚠️ ЯРЛЫК — «Получение», КАК В ОБМЕНЕ (решение пользователя: единообразие). Сама операция
    /// в журнале по-прежнему 21 «Возврат» — переименована только надпись ярлыка.
    protected override string CounterpartyFieldsBaseHeader => "Получение";

    /// <summary>
    /// ВТОРОЕ ДЕЙСТВИЕ — 21 «Возврат»: вещь ушла, обязательство вернуть возникло. Умолчания у
    /// него служебные.
    /// </summary>
    protected override int SecondActionNumber => 21;

    protected override string SecondActionComment
        => AL.Services.OperationDefaults.ForService(21, "Авто-возврат", "[Авто. Возврат одолженных объектов]");

    /// <summary>
    /// ОКНО ОТКРЫВАЕТСЯ НА «БЫЛО» (решение пользователя): там правят величину, и курсор сразу
    /// встаёт в числовое поле. Прежде открывалось «Станет» — и правку приходилось начинать с
    /// возврата на первый ярлык.
    /// </summary>
    protected override int InitialTab => 0;

    /// <summary>
    /// А ЯРЛЫК ДЕЙСТВИЯ — СРАЗУ «ПОЛУЧЕНИЕ» (решение пользователя): сколько одолжить, человек
    /// уже решил в первом окне; здесь его дело — назвать СРОК возврата, а он в этом действии.
    /// </summary>
    protected override int InitialActionTab => 1;

    /// <summary>
    /// ВОЗВРАТ ПОВТОРЯЕТ ВЗЯТУЮ ЧАСТЬ. Одалживают и возвращают одно и то же, поэтому числа
    /// стороны «Станет» заперты — но заперты они были на ИСХОДНОЙ величине: отделив 0,3 кг из
    /// 0,5, пользователь видел в возврате прежние 0,5 (замечено пользователем). Записывалось при
    /// этом верное, но окно показывало не то, что произойдёт, — и верить ему было нельзя.
    ///
    /// Пару ищем ПО САМОМУ ОБЪЕКТУ, а не по номеру строки: стороны заполняются из одного списка
    /// и идут строка в строку, но держаться этого порядка — значит полагаться на то, что две
    /// одинаковые выборки вернут строки одинаково.
    /// </summary>
    protected override void OnRowNumbersChanged(MergePartRowViewModel row)
    {
        if (!BeforeRows.Contains(row))
        {
            return; // правили сторону возврата — там числа заперты, отзываться не на что
        }

        AfterRows.FirstOrDefault(a => a.ObjectId == row.ObjectId)?.ShowSamePartAs(row);
    }

    public override bool Load()
    {
        if (!base.Load())
        {
            return false;
        }

        // Дату возврата пользователь задаёт СОЗНАТЕЛЬНО. По умолчанию — время регистрации
        // (как передача), а не какой-то произвольный сдвиг вперёд. Записать возврат раньше
        // передачи не даст проверка в TryCommit — юзер сам переводит дату на нужную.
        var returnOp = CounterpartyFields.FirstOrDefault(f => f.Name == FOpTime);
        var returnReg = CounterpartyFields.FirstOrDefault(f => f.Name == FRegTime);
        if (returnOp is not null && returnReg is not null && !string.IsNullOrWhiteSpace(returnReg.Value))
        {
            returnOp.Value = returnReg.Value;
            // База сравнения «пользователь не правил» для возврата — новое подставленное значение.
            _counterpartyOpBaseline = returnOp.Value;
        }

        return true;
    }

    public override bool TryCommit()
    {
        using var tool = Labour.UseTool();
        ClearInvalidMarks();

        // «Передача» → Fields, «Возврат» → CounterpartyFields. Каждая — со своими датами.
        // «Дать в долг» новой кнопки (27.10.2026): передача оформлена окном передачи – её свойства готовы, читается только возврат.
        ExchangeSideInput transferSide = PresetOwnSide!;
        if ((PresetOwnSide is null && !ReadSide(Fields, GiveExpenseFields, GiveIncomeFields, OwnFieldsHeader,
                out transferSide, _ownOpBaseline))
            || !ReadSide(CounterpartyFields, TakeExpenseFields, TakeIncomeFields, CounterpartyFieldsHeader,
                out var returnSide, _counterpartyOpBaseline))
        {
            return false;
        }

        // Возврат всегда позже передачи. Двигать — срок возврата: он на ярлыке «Получение»,
        // туда и курсор (общее правило «ошибка → курсор на значение», см. FieldFocus).
        if (returnSide.OperationTime <= transferSide.OperationTime)
        {
            ShowActionOf(CounterpartyFields);
            return Fail("Получение должно состояться позже передачи.", Field(CounterpartyFields, FOpTime));
        }

        if (!ValidateSide(BeforeRows, "передаваемого") || !ValidateSide(AfterRows, "возвращаемого"))
        {
            return false;
        }

        // «Работа выполнена» – на полученное обязательство вернуть (решение пользователя, 04.10.2026).
        if (!TryReadLabour(out var addedWork))
        {
            return false;
        }

        // Название, если его правили, не должно оказаться пустым.
        foreach (var r in BeforeRows.Concat(AfterRows))
        {
            var nameError = r.ValidateName();
            if (nameError is not null)
            {
                MakeCurrent(r);
                return Fail(nameError, r.NameField);
            }
        }

        // Передаваемые части — как в передаче (изъятие части объекта стандартно).
        // Части — по величинам всех измерителей (К, М, Н, О, Д, П; этап 3 «новых измерителей»).
        var lent = BeforeRows
            .Select(r => MergePartInput.Of(r.ObjectId, r.IsWhole, r.Taken, r.NewName))
            .ToList();

        // Возврат задаётся НАЗВАНИЯМИ и величинами: тип поля определяется типом объекта,
        // величина — тем, что указано в «Станет» (целиком → исходное; часть → взятое).
        var returned = new List<PlannedExchangeItem>();
        for (var i = 0; i < AfterRows.Count; i++)
        {
            var r = AfterRows[i];

            // СКОЛЬКО ВЕРНЁТСЯ — БЕРЁМ СО СТОРОНЫ «БЫЛО». Числа возврата не правятся вовсе
            // (сторона «Станет» заперта: одалживают и возвращают одно и то же), а часть
            // отделяют на стороне «Было» — там же, где и во всех прочих операциях. Читать
            // величину из запертой строки нельзя: она никогда не «правлена», и возврат всегда
            // выходил бы на ВЕСЬ объект — одолжив 3 кг из десяти, пользователь получал бы
            // обещание вернуть десять.
            //
            // ПАРУ ИЩЕМ ПО САМОМУ ОБЪЕКТУ, а не по номеру строки. Стороны и правда заполняются
            // из одного списка и идут строка в строку, но держаться этого порядка — значит
            // полагаться на то, что две одинаковые выборки вернут строки в одном порядке.
            // Ошибись он однажды — возврат ушёл бы не по тому объекту, и заметить это было бы
            // почти невозможно. По номеру строки — только запасной путь.
            var src = BeforeRows.FirstOrDefault(b => b.ObjectId == r.ObjectId)
                      ?? (i < BeforeRows.Count ? BeforeRows[i] : r);

            // Название — со стороны «Станет»: его там как раз и правят (объект может
            // вернуться под другим именем).
            var name = string.IsNullOrWhiteSpace(r.NewName) ? r.Name : r.NewName!.Trim();

            // Измеритель — первый показатель больше нуля в порядке перечня (К, М, Н, О, Д, П);
            // пусто — номинал (как прежде).
            var measure = Measures.All.FirstOrDefault(m => src.Orig.Value(m) > 0m) ?? Measures.Sum;
            var type = measure.Code;
            var magnitude = src.IsWhole ? src.Orig.Value(measure) : src.Taken.Value(measure);

            if (magnitude <= 0m)
            {
                // Величина берётся со стороны «Было» (см. выше) — там её и править.
                MakeCurrent(src);
                return Fail(NumericField.GreaterThanZeroMessage, NumberField(src));
            }

            returned.Add(new PlannedExchangeItem(name, type, magnitude));
        }

        // Передача фактическая (обе даты «сейчас») или плановая (время операции в будущем).
        var transferPlanned = transferSide.OperationTime > transferSide.RegistrationDate;

        try
        {
            if (!Labour.ToolChanged && CorrectionOperationId is int original && _originalReturn is { } initial
                && initial.Moment == returnSide.OperationTime
                && initial.Names.SequenceEqual(AfterRows.Select(r => r.NameField.Value.Trim()))
                && TransferInputsUnchanged(transferSide, addedWork, lent))
            {
                _repo.CorrectOperations(new[]
                {
                    ReadCorrection(original, transferSide, Fields.Concat(GiveExpenseFields).Concat(GiveIncomeFields)),
                    ReadCorrection(initial.Id, returnSide, CounterpartyFields.Concat(TakeExpenseFields).Concat(TakeIncomeFields))
                }, _subjectId);
                return true;
            }

            StageReceivedWork(addedWork);   // пишется в транзакции сделки (08.10.2026)
            _repo.LendObjects(_subjectId, _counterpartyId, lent, returned,
                transferSide, returnSide, transferPlanned, UserSettings.Current.MainCurrency, CorrectionOperationId,
                PresetGivenWork, PresetGivenToolId);
            return true;
        }
        catch (Exception ex)
        {
            _dialog.ShowError($"Не удалось выполнить одалживание. {ex.Message}");
            return false;
        }
        finally
        {
            // Отложенное (названия, Рв на полученное) – только этой попытке записи (решение пользователя, 08.10.2026: всё действие – одной транзакцией).
            _repo.DiscardStaged();
        }
    }

    private OperationTextCorrection ReadCorrection(int id, ExchangeSideInput side, IEnumerable<FieldEntry> fields)
        => LatestOperationEdit.ReadText(_repo, id, side.Comment ?? string.Empty, fields, group => group switch
        {
            "phaseExpense" => side.ExpensePhaseValues,
            "phaseIncome" => side.IncomePhaseValues,
            _ => side.OperationValues
        });
}
