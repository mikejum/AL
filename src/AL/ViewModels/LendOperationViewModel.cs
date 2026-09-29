using System;
using System.Collections.Generic;
using System.Linq;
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
    public LendOperationViewModel(IReferenceRepository repo, IDialogService dialog, IShellHost shell,
        int subjectId, string subjectName, int counterpartyId, string counterpartyName,
        IReadOnlyList<int> objectIds)
        : base(repo, dialog, shell, subjectId, subjectName, counterpartyId, counterpartyName,
            objectIds, objectIds, operationNumber: 13)
    {
    }

    public override string HeaderText => AL.Services.Lang.F("2. Одолжить контрагенту «{0}»", _counterpartyName);

    public override string HelpTopic => "Одолжить";

    public override string CommitText => "Одолжить";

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
        ClearInvalidMarks();

        // «Передача» → Fields, «Возврат» → CounterpartyFields. Каждая — со своими датами.
        if (!ReadSide(Fields, GiveExpenseFields, GiveIncomeFields, OwnFieldsHeader,
                out var transferSide, _ownOpBaseline)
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
        var lent = BeforeRows
            .Select(r => new MergePartInput(r.ObjectId, r.IsWhole, r.TakenQty, r.TakenMass, r.TakenSum, r.NewName))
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

            int type;
            decimal magnitude;
            if ((src.OrigQty ?? 0) > 0)
            {
                type = 0;
                magnitude = src.IsWhole ? (src.OrigQty ?? 0) : (src.TakenQty ?? 0);
            }
            else if ((src.OrigMass ?? 0d) > 0d)
            {
                type = 1;
                magnitude = (decimal)(src.IsWhole ? (src.OrigMass ?? 0d) : (src.TakenMass ?? 0d));
            }
            else
            {
                type = 2;
                magnitude = src.IsWhole ? (src.OrigSum ?? 0m) : (src.TakenSum ?? 0m);
            }

            if (magnitude <= 0m)
            {
                // Величина берётся со стороны «Было» (см. выше) — там её и править.
                MakeCurrent(src);
                return Fail($"Укажите величину возврата объекта «{r.Name}» (больше нуля).", NumberField(src));
            }

            returned.Add(new PlannedExchangeItem(name, type, magnitude));
        }

        // Передача фактическая (обе даты «сейчас») или плановая (время операции в будущем).
        var transferPlanned = transferSide.OperationTime > transferSide.RegistrationDate;

        try
        {
            _repo.LendObjects(_subjectId, _counterpartyId, lent, returned,
                transferSide, returnSide, transferPlanned, UserSettings.Current.MainCurrency);
            return true;
        }
        catch (Exception ex)
        {
            _dialog.ShowError($"Не удалось выполнить одалживание.\n{ex.Message}");
            return false;
        }
    }
}
