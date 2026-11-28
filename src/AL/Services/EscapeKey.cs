using System.Runtime.InteropServices;
using System.Windows;

namespace AL.Services;

/// <summary>
/// НАЖАТ ЛИ ESCAPE – ПРЯМО СЕЙЧАС, без очереди сообщений (решение пользователя, 10.10.2026: затянувшийся подсчёт себестоимости в
/// «Остатках и оборотах» прерывается Escape). Долгая работа идёт в потоке окна, и события клавиатуры до неё не доходят; состояние
/// клавиши спрашивается у Windows (GetAsyncKeyState). Нажатие в другой программе не в счёт – только когда окно Системы активно.
/// </summary>
public static class EscapeKey
{
    private const int VkEscape = 0x1B;

    [DllImport("user32.dll")]
    private static extern short GetAsyncKeyState(int key);

    public static bool IsDown()
    {
        if ((GetAsyncKeyState(VkEscape) & 0x8000) == 0)
        {
            return false;
        }

        return Application.Current?.Windows.OfType<Window>().Any(w => w.IsActive) ?? true;
    }

    /// <summary>Учитывает также короткое нажатие во время запроса к БД, даже если клавишу уже отпустили.</summary>
    public static bool WasPressed()
        => (GetAsyncKeyState(VkEscape) & 0x8001) != 0
            && (Application.Current?.Windows.OfType<Window>().Any(w => w.IsActive) ?? true);

    /// <summary>Не переносить на новое построение нажатие Esc из предыдущего окна.</summary>
    public static void DiscardPreviousPress() => GetAsyncKeyState(VkEscape);
}
