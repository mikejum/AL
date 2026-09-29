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
/// скрыть, не переместить, ветви и синонимов нет. В справочнике фаз поля видны (закрытым
/// глазом), в окнах операций и на вкладках «Фазы» отчёта — нет: в отчёте это свои вкладки
/// «Отправители (приход)» и «Получатели (расход)» со свойствами субъектов, как «Контрагенты».
/// </summary>
public static class DealParty
{
    public const string Senders = "Отправители";

    public const string Receivers = "Получатели";

    /// <summary>Имя поля стороны: у расхода — получатели, у прихода — отправители.</summary>
    public static string Name(bool isExpense) => isExpense ? Receivers : Senders;

    public static bool IsParty(string? name)
    {
        var n = name?.Trim();
        return string.Equals(n, Senders, System.StringComparison.OrdinalIgnoreCase)
               || string.Equals(n, Receivers, System.StringComparison.OrdinalIgnoreCase);
    }

    public static bool IsParty(string? name, bool isExpense)
        => string.Equals(name?.Trim(), Name(isExpense), System.StringComparison.OrdinalIgnoreCase);
}
