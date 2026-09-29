namespace AL.Data;

/// <summary>
/// ИМЯ СВОЙСТВА ФАЗЫ В ОКНЕ И В ДЕТАЛИЗАЦИИ.
///
/// У операции две фазы, и свойства у них бывают одноимённые: «Вес» расхода и «Вес» прихода —
/// разные значения одного поля. Поэтому к имени приписывается сторона: «Вес (по расходу)».
///
/// ⚠️ КРОМЕ САМИХ «РАСХОДА» И «ДОХОДА» (решение пользователя). Поле, которое так и называется,
/// сторону уже назвало собой, и «Расход (по расходу)» — masло масляное. Приписка снимается
/// ТОЛЬКО у совпадающей пары: «Расход» в расходной фазе и «Доход» («Приход») в приходной.
/// «Расход» же, стоящий в ПРИХОДНОЙ фазе, приписку сохраняет — там она и вправду различает.
///
/// Правило одно на всю Систему: окна операций, детализация, исправление и отмена зовут его же,
/// иначе одно поле читалось бы в разных местах по-разному.
/// </summary>
public static class PhaseFieldRule
{
    /// <summary>Приписка расходной стороны.</summary>
    public const string ExpenseSuffix = " (по расходу)";

    /// <summary>Приписка приходной стороны.</summary>
    public const string IncomeSuffix = " (по приходу)";

    /// <summary>Имя поля со стороной — по общему правилу.</summary>
    public static string Named(string? name, bool isExpense)
    {
        var clean = (name ?? string.Empty).Trim();
        return SelfNamed(clean, isExpense)
            ? clean
            : clean + (isExpense ? ExpenseSuffix : IncomeSuffix);
    }

    /// <summary>
    /// Поле само называет свою сторону: «Расход» в расходной фазе, «Доход» или «Приход» — в
    /// приходной. Сравнение без учёта регистра и числа: пишут и «Расходы», и «Расход».
    /// </summary>
    private static bool SelfNamed(string name, bool isExpense)
    {
        if (name.Length == 0)
        {
            return false;
        }

        var expense = Same(name, "Расход") || Same(name, "Расходы");
        var income = Same(name, "Доход") || Same(name, "Доходы")
                     || Same(name, "Приход") || Same(name, "Приходы");

        return isExpense ? expense : income;
    }

    private static bool Same(string a, string b)
        => string.Equals(a, b, System.StringComparison.CurrentCultureIgnoreCase);
}
