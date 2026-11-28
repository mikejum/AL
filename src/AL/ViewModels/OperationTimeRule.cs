using System.Globalization;
using AL.Services;

namespace AL.ViewModels;

/// <summary>
/// Общее правило времени для всех окон операций: <b>операция с объектом не раньше его
/// поступления</b>. Раньше объект не существует, позже выбытия — уже не существует
/// (операции возможны только с объектами в наличии, это проверяет репозиторий).
///
/// ПРАВИЛО НЕСТРОГОЕ, и это важно. Прежде требовалось строго «позже», и объект, созданный
/// в текущую минуту, отодвигал операцию на минуту вперёд. А время операции позже времени
/// регистрации — это признак ПЛАНОВОГО мира: обычное сплавление только что созданных
/// объектов молча давало плановый объект, да ещё и просроченный. Совпадение минут —
/// нормальный случай: поля задаются с точностью до минуты, и создать объект и тут же
/// пустить его в дело — обычная работа.
///
/// Время регистрации проверяется отдельно по регистрации приходной фазы,
/// а не по дате выполнения поступления объекта.
///
/// ПЛАНОВЫЙ ИСТОЧНИК ПОДЧИНЯЕТСЯ ТОМУ ЖЕ ПРАВИЛУ. У планового объекта «Дата создания» —
/// планируемое поступление, и операция над ним не может быть раньше: до своего срока объекта
/// нет даже в планах. Отсюда и умолчание: момент операции над плановым объектом — его срок
/// (если он ещё не наступил), а не «сейчас».
///
/// Прежде здесь стояло ОБРАТНОЕ правило — «над плановым объектом нельзя выполнить плановую
/// операцию», то есть момент операции не позже регистрации. Оно и приводило к грубой ошибке:
/// разрезав плановый объект «текущим моментом», пользователь получал ФАКТИЧЕСКИЕ части —
/// объекты, которых в действительности не существует. Операция над планом сама плановая, и
/// её результат плановый (разряд наследуется, см. репозиторий), а момент её — в будущем.
///
/// <b>Единственное исключение — «Актуализировать».</b> Актуализация как раз и есть приход
/// планового объекта: требовать «не раньше поступления» там значило бы запретить и досрочную
/// актуализацию. Поэтому окно актуализации это правило не применяет — у него свои проверки.
///
/// Собрано в одном месте, чтобы во всех окнах и умолчание, и проверка, и текст
/// сообщения были одинаковы.
/// </summary>
internal static class OperationTimeRule
{
    public const string RegistrationRefusal = "Момент регистрации выбытия объекта не может быть раньше момента регистрации его поступления (принятия к учету). Восстановите момент регистрации в Параметрах учета.";
    public const string PlannedDeletionBeforeRegistrationRefusal = "Момент удаления планового объекта не может быть раньше момента регистрации его поступления (принятия к учету).";

    public static bool ValidateRegistration(AL.Data.IReferenceRepository repo, IReadOnlyList<int> ids,
        DateTime registration, IDialogService dialog, FieldEntry? field)
        => ValidateLowerBound(registration, repo.GetLatestArrivalRegistration(ids),
            RegistrationRefusal, dialog, field);

    public static bool ValidatePlannedDeletion(AL.Data.IReferenceRepository repo, IReadOnlyList<int> ids,
        DateTime operation, IDialogService dialog, FieldEntry? field)
        => ValidateLowerBound(operation, repo.GetLatestArrivalRegistration(ids, plannedOnly: true),
            PlannedDeletionBeforeRegistrationRefusal, dialog, field);

    // В полях дата задаётся до минуты. В пределах одной минуты операция разрешена.
    private static bool ValidateLowerBound(DateTime value, DateTime? lower, string message,
        IDialogService dialog, FieldEntry? field)
        => lower is not DateTime bound || Truncate(value) >= Truncate(bound)
            || OperationInputFeedback.Fail(dialog, message, field);

    /// <summary>
    /// Время операции по умолчанию: текущий момент, если он не раньше поступления всех
    /// участвующих объектов. Иначе — само поступление: так подставленное значение не
    /// нарушает правило сразу. Это нужно для планового объекта, срок которого ещё не
    /// наступил.
    ///
    /// Объект, поступивший в ЭТУ ЖЕ минуту, время операции больше не сдвигает: правило
    /// нестрогое, и сдвиг делал операцию плановой на ровном месте.
    /// </summary>
    public static DateTime Default(DateTime now, DateTime? latestArrival, bool anySourcePlanned = false)
    {
        // ПЛАНОВЫЙ ИСТОЧНИК особого случая не требует: его «поступление» — будущий срок, и общее
        // правило само подставит именно срок. Признак оставлен ради текста сообщения (см. Validate)
        // и ради ясности вызовов.
        if (latestArrival is not DateTime arrival)
        {
            return now;
        }

        return Truncate(arrival) > Truncate(now) ? arrival : now;
    }

    /// <summary>То же, но сразу строкой в принятом формате.</summary>
    public static string DefaultText(DateTime now, DateTime? latestArrival, string format,
        bool anySourcePlanned = false)
        => Default(now, latestArrival, anySourcePlanned).ToString(format, CultureInfo.CurrentCulture);

    /// <summary>
    /// Проверить время операции. Возвращает false и показывает сообщение при нарушении.
    ///
    /// Правило одно для обоих случаев — «операция не раньше поступления»; у планового источника
    /// поступление это его СРОК, и текст сообщения отличается (объекта нет даже в планах).
    /// <paramref name="registrationTime"/> здесь больше не участвует: момент операции позже
    /// регистрации — это и есть плановый мир, и над плановым объектом он законен.
    /// Сравнение — до минуты.
    /// </summary>
    public static bool Validate(DateTime operationTime, DateTime? latestArrival,
        string format, IDialogService dialog,
        bool anySourcePlanned = false, DateTime? registrationTime = null,
        FieldEntry? operationTimeField = null)
    {
        _ = registrationTime;   // оставлен ради прежних вызовов: правило его больше не смотрит

        if (latestArrival is not DateTime arrival || Truncate(operationTime) >= Truncate(arrival))
        {
            return true;
        }

        // Ошибка во «Времени операции» — курсор вернётся туда (нижняя таблица), а не на
        // первое значение верхней таблицы (общий механизм EditFlow.FocusInvalid).
        if (operationTimeField is not null)
        {
            operationTimeField.Invalid = true;
        }

        var when = arrival.ToString(format, CultureInfo.CurrentCulture);
        return OperationInputFeedback.Fail(dialog, anySourcePlanned
            ? $"Момент операции не может быть раньше планируемого поступления объекта ({when}): "
                + "до этого момента объекта нет даже в планах."
            : $"Момент операции не может быть раньше поступления объекта ({when}): "
                + "объект до своего поступления отсутствует.", operationTimeField);
    }

    /// <summary>
    /// ПЛАНОВАЯ ОПЕРАЦИЯ НАД ФАКТИЧЕСКИМИ ОБЪЕКТАМИ НЕ ДОПУСКАЕТСЯ (решение пользователя, 15.09.2026)
    /// — в «Собрать», «Сплавить», «Разрезать», «Разделить», «Разобрать», «Расплавить», «Разложить».
    /// Эти операции будущим сроком списывали фактические объекты СРАЗУ, а результат выходил лишь
    /// плановым: вещи пропадали из наличия до срока. Правило «ДВА МИРА» (факт не трогается, операция
    /// идёт над плановыми копиями) у них не реализовано, и будущий срок над фактом запрещён вовсе.
    /// Над плановыми объектами плановая операция законна — разряд наследуется.
    /// Возвращает false, показав сообщение и поставив курсор в «Момент операции».
    /// </summary>
    public static bool ValidateNotPlannedOverFact(DateTime operationTime, DateTime registrationTime,
        bool anySourceFact, IDialogService dialog, FieldEntry? operationTimeField)
    {
        if (!anySourceFact || operationTime <= registrationTime)
        {
            return true;
        }

        if (operationTimeField is not null)
        {
            operationTimeField.Invalid = true;
        }

        return OperationInputFeedback.Fail(dialog,
            "Плановая операция над фактическими объектами не допускается: укажите момент операции "
                + "не позже момента регистрации.",
            operationTimeField);
    }

    /// <summary>Отклонить будущий момент сразу при завершённом вводе даты или выборе в календаре.</summary>
    public static void RejectPlannedOnChange(FieldEntry field, Func<DateTime> registrationTime,
        Func<bool> anySourceFact, IDialogService dialog, string format)
    {
        field.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName != nameof(FieldEntry.Value)
                || !DateTime.TryParseExact(field.Value.Trim(), format, CultureInfo.CurrentCulture,
                    DateTimeStyles.None, out var moment)) return;
            var registration = registrationTime();
            if (!anySourceFact() || moment <= registration)
            {
                OperationInputFeedback.ClearWarning(field);
                return;
            }
            ValidateNotPlannedOverFact(moment, registration, true, dialog, field);
        };
    }

    private static DateTime Truncate(DateTime value)
        => value.AddTicks(-(value.Ticks % TimeSpan.TicksPerMinute));
}
