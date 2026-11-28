
using AL.Services;

namespace AL.ViewModels;

/// <summary>
/// ОШИБКА ПОЛЯ В ОКНЕ ДЕЙСТВИЯ – СНАЧАЛА БЕЗ СООБЩЕНИЯ (решение пользователя, 07.10.2026). Первая попытка выполнить действие
/// с ошибкой в поле: сообщения нет, ошибочное поле мигает красным, курсор встаёт в него с выделенным значением. Вторая
/// попытка с той же ошибкой – сообщение, как прежде.
///
/// Как устроено: нажатие кнопки подтверждения окна действия (<c>EditFlow.OkButton</c>) ВЗВОДИТ шлюз до ближайшего
/// простоя (<see cref="Arm"/>). Сообщение, показанное в это время (<c>DialogService.ShowMessage</c>), шлюз придерживает
/// (<see cref="Hold"/>), если такое же не придерживал в прошлый раз, и сообщает окну (<see cref="Held"/>): окно ищет
/// ошибочное поле – по просьбе модели (<see cref="FieldFocus"/>) либо по пометке <see cref="FieldEntry.Invalid"/> – и
/// мигает им; указать не на что – показывает придержанное сообщение само (<see cref="ShowHeld"/>), чтобы оно не пропало.
/// Для явно известного поля вне редактора тот же порядок обеспечивает <see cref="ReportForField"/>.
/// </summary>
public static class FieldErrorGate
{
    private static bool _armed;
    public static bool IsArmed => _armed;
    private static string? _lastHeld;
    private static WeakReference? _lastWindow;

    /// <summary>Придержано сообщение: окну – найти ошибочное поле и мигнуть им (иначе показать сообщение).</summary>
    public static event Action<string>? Held;
    public static event Action? Reported;
    public static void AfterMessage() { Disarm(); Reported?.Invoke(); }

    /// <summary>Чем показать сообщение, если указать на поле не удалось (ставит служба сообщений).</summary>
    public static Action<string>? ShowHeld { get; set; }

    /// <summary>Нажата кнопка подтверждения окна действия.</summary>
    public static void Arm() => _armed = true;

    /// <summary>Попытка кончилась (ближайший простой интерфейса).</summary>
    public static void Disarm() => _armed = false;

    /// <summary>
    /// Придержать ли сообщение: true – не показывать (первая попытка с этой ошибкой; окно мигнёт полем), false – показать
    /// (шлюз не взведён либо та же ошибка уже была придержана – это вторая попытка).
    /// </summary>
    /// <param name="window">Окно, где идёт попытка (встроенное окно оболочки): в другом окне та же ошибка – снова первая.</param>
    public static bool Hold(string message, object? window)
        => HoldCore(message, window, null);

    /// <summary>Явно указанное поле: сначала вспышка, при повторе сообщение и новая вспышка.</summary>
    public static void ReportForField(IDialogService dialog, string message, object field, Action flash)
    {
        Arm();
        try
        {
            if (HoldCore(message, field, _ => flash())) return;
            Disarm();
            dialog.ShowMessage(message);
            flash();
        }
        finally { Disarm(); }
    }

    private static bool HoldCore(string message, object? window, Action<string>? explicitTarget)
    {
        if (!_armed)
        {
            return false;
        }

        if (string.Equals(_lastHeld, message, StringComparison.Ordinal) && ReferenceEquals(_lastWindow?.Target, window))
        {
            return false;   // вторая (и дальнейшие) попытка с той же ошибкой – сообщение
        }

        _lastHeld = message;
        _lastWindow = window is null ? null : new WeakReference(window);
        _armed = false;   // одна ошибка на попытку: следующие сообщения этой попытки – как обычно
        var held = explicitTarget ?? Held;
        if (held is null)
        {
            _lastHeld = null;
            return false;   // окна нет (тесты, служебные пути) – показываем
        }

        held.Invoke(message);
        return true;
    }

    /// <summary>Поле указать не удалось: показать придержанное сразу (следующие попытки – тоже с сообщением).</summary>
    public static void Release(string message) => ShowHeld?.Invoke(message);

    /// <summary>Забыть придержанное (тесты).</summary>
    public static void Reset()
    {
        _armed = false;
        _lastHeld = null;
        _lastWindow = null;
    }
}
