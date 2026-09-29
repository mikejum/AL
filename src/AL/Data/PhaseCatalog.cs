namespace AL.Data;

/// <summary>
/// СЛУЖЕБНЫЕ ПОЛЯ ФАЗ — «Доходы» у прихода и «Расходы» у расхода.
///
/// Фазы делятся на две стороны (приход и расход), и свойства у них свои у каждой: строка
/// таблицы «Поля фазы» хранит название поля и сторону (столбец «Расходы»). Служебных полей
/// по одному на сторону, и заводятся они на ходу — базам, где их ещё нет
/// (см. EnsurePhaseServiceFields).
///
/// Заперты они НЕ так, как «Цена» справочника объектов: удалять и переименовывать нельзя
/// (на них держится смысл стороны), а вот заводить зависимую ветвь, скрывать из вида и
/// перемещать — можно (решение пользователя). Оттого и отдельный признак: правила у него
/// свои, и переиспользовать замок «Цены» было бы неверно.
/// </summary>
public static class PhaseCatalog
{
    /// <summary>Таблица свойств фаз (обе стороны в ней, различаются столбцом «Расходы»).</summary>
    public const string OwnerTable = "Поля фазы";

    /// <summary>Служебное поле ПРИХОДНОЙ стороны.</summary>
    public const string Income = "Доходы";

    /// <summary>Служебное поле РАСХОДНОЙ стороны.</summary>
    public const string Expense = "Расходы";

    /// <summary>Служебное поле нужной стороны: расход — «Расходы», приход — «Доходы».</summary>
    public static string ServiceName(bool isExpense) => isExpense ? Expense : Income;

    /// <summary>Служебное ли это поле фазы на указанной стороне.</summary>
    public static bool IsService(string? name, bool isExpense)
        => string.Equals(name?.Trim(), ServiceName(isExpense), System.StringComparison.OrdinalIgnoreCase);
}
