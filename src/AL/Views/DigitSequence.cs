namespace AL.Views;

/// <summary>Что делать с нажатой цифрой горячей клавиши Ctrl+№ (см. <see cref="DigitSequence"/>).</summary>
public enum DigitOutcome
{
    /// <summary>Не наша клавиша (ноль без первой цифры).</summary>
    NotOurs,

    /// <summary>Наша, но ничего не делать (автоповтор удерживаемой клавиши).</summary>
    Ignore,

    /// <summary>Ждать вторую цифру двузначного номера.</summary>
    Wait,

    /// <summary>Перейти на <see cref="DigitStep.Number"/>; нет такого пункта – на <see cref="DigitStep.Fallback"/>.</summary>
    Jump
}

public readonly record struct DigitStep(DigitOutcome Outcome, int Number = 0, int Fallback = 0);

/// <summary>
/// НАБОР НОМЕРА ПУНКТА ЦИФРАМИ (Ctrl+№ окна выбора, MainWindow.ActionKeys): одна цифра – пункт, у единицы и двойки, если пунктов
/// больше девяти (девятнадцати), – ожидание второй цифры. АВТОПОВТОР НЕ ЦИФРА (ошибка пользователя, 26.10.2026: «горячие клавиши
/// начали барахлить»): клавиша, удержанная дольше полсекунды, повторяет нажатие, и Ctrl+1 становился «11», затем снова «1» –
/// переход на чужой пункт и обратно; у Ctrl+2 – «22». Повтор теперь пропускается.
/// </summary>
public sealed class DigitSequence
{
    private int? _first;

    /// <summary>Ждём вторую цифру.</summary>
    public bool Waiting => _first is not null;

    /// <summary>Нажата цифра. <paramref name="hasTwoDigit"/> – есть ли пункты с этой первой цифрой (10…19, 20…29).</summary>
    public DigitStep Press(int digit, bool isRepeat, Func<int, bool> hasTwoDigit)
    {
        if (isRepeat)
        {
            return new DigitStep(DigitOutcome.Ignore);
        }

        if (_first is int first)
        {
            _first = null;
            return new DigitStep(DigitOutcome.Jump, first * 10 + digit, first);
        }

        if (digit == 0)
        {
            return new DigitStep(DigitOutcome.NotOurs);
        }

        if (hasTwoDigit(digit))
        {
            _first = digit;
            return new DigitStep(DigitOutcome.Wait);
        }

        return new DigitStep(DigitOutcome.Jump, digit, digit);
    }

    /// <summary>Ctrl отпущен либо время вышло: набранная первая цифра – пункт (null – ничего не ждали).</summary>
    public int? Finish()
    {
        var first = _first;
        _first = null;
        return first;
    }

    public void Cancel() => _first = null;
}
