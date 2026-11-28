namespace AL.Data;

/// <summary>
/// СТОРОНЫ СДЕЛКИ — служебные поля фазы «Отправители» (у прихода) и «Получатели» (у расхода)
/// (решение пользователя, 08.09.2026). Значение — КЛЮЧ СУБЪЕКТА (ID справочника субъектов), а
/// не имя: отправитель — от кого объект получен, получатель — кому передан.
///
/// ЗАПОЛНЯЮТСЯ САМИ, и только ПО ФАКТУ: при фактической передаче, получении, обмене и
/// одалживании (в том числе возврате), а у плановых — при актуализации обязательств. В прочих
/// операциях пусты.
///
/// ЗАМОК ПОЛНЫЙ, как у «Действия» (см. OperationAction): не переименовать, не удалить, не
/// скрыть, не переместить, ветви и синонимов нет. В справочнике фаз поля видны как обычные. В окне выполнения соответствующий
/// участник редактируется в свойствах фазы; в отчёте это свои вкладки
/// «Отправители (приход)» и «Получатели (расход)» со свойствами субъектов, как «Контрагенты».
/// </summary>
public static class DealParty
{
    public const string Senders = "Отправители";

    public const string Receivers = "Получатели";

    /// <summary>
    /// ПОТРЕБИТЕЛИ (решение пользователя, 05.10.2026; «17. Потребить»): служебное поле РАСХОДНОЙ фазы, по
    /// аналогии с «Получателями» – ключ субъекта, потребившего объект (свой либо работник). Замок тот же,
    /// полный; в окне потребления редактируется как «Потребитель», в отчёте – своя вкладка «Потребители (расход)».
    /// </summary>
    public const string Consumers = "Потребители";

    /// <summary>Имя поля стороны: у расхода — получатели, у прихода — отправители.</summary>
    public static string Name(bool isExpense) => isExpense ? Receivers : Senders;

    /// <summary>Служебное поле фазы со ссылкой на субъекта: отправители, получатели, потребители.</summary>
    public static bool IsParty(string? name)
    {
        var n = name?.Trim();
        return string.Equals(n, Senders, System.StringComparison.OrdinalIgnoreCase)
               || string.Equals(n, Receivers, System.StringComparison.OrdinalIgnoreCase)
               || IsConsumer(n);
    }

    /// <summary>Поле «Потребители» (расходная фаза).</summary>
    public static bool IsConsumer(string? name)
        => string.Equals(name?.Trim(), Consumers, System.StringComparison.OrdinalIgnoreCase);

    public static bool IsParty(string? name, bool isExpense)
        => string.Equals(name?.Trim(), Name(isExpense), System.StringComparison.OrdinalIgnoreCase);
}
