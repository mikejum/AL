using AL.Views;

namespace AL.Services;

/// <summary>
/// ВОПРОС ПЕРЕД ОКНОМ ОПЕРАЦИИ – ПОСЛЕ ВСЕХ ПРОВЕРОК (решение пользователя, 20.10.2026): прежде вопрос о зарезервированном объекте
/// задавался до проверок, и пользователь решал, выполнять ли операцию, а потом выяснялось, что она невозможна. Проверки живут в первых
/// окнах действий и в Load вторых (их десятки), а открывается второе окно всегда через <see cref="ShellHost.ShowModal"/>: там вопрос и
/// задаётся – при первом показе окна, кроме сообщений об отказе и вопросов (<see cref="MessagePanel"/>) и выбора субъекта
/// (<see cref="SubjectPickPanel"/>). «Нет» – окно не показывается, операция не начинается. Ни одного окна не открылось (отказ) –
/// вопроса не было.
/// </summary>
public static class OperationGate
{
    [ThreadStatic] private static Func<bool>? _pending;

    /// <summary>Отложить вопрос до первого окна операции; снимается по Dispose (действие закончилось).</summary>
    public static IDisposable Arm(Func<bool> ask)
    {
        _pending = ask;
        return new Disarm();
    }

    /// <summary>Перед показом окна: отложенный вопрос задаётся один раз; false – окно не показывать.</summary>
    public static bool PassBefore(object content)
    {
        if (_pending is not { } ask || content is MessagePanel or SubjectPickPanel)
        {
            return true;
        }

        _pending = null;
        return ask();
    }

    private sealed class Disarm : IDisposable
    {
        public void Dispose() => _pending = null;
    }
}
