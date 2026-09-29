using System;
using System.Windows;
using System.Windows.Media.Animation;
using System.Windows.Threading;

namespace AL.Views;

/// <summary>
/// Плавное появление таблицы после того, как посчитана разметка.
///
/// ЗАЧЕМ. Столбцы объявлены шириной «по содержимому», и настоящая ширина известна только
/// после того, как WPF измерит все ячейки. Первый проход разметки идёт с завышенными
/// ширинами, второй ставит их на место — и в числовых столбцах, где текст выровнен
/// вправо, значения успевают заметно сдвинуться и прыгнуть обратно. Таблица создаётся
/// заново при каждом входе в окно, поэтому это видно на каждом переходе.
///
/// ЧТО ДЕЛАЕМ. Прячем таблицу на этот проход и возвращаем её плавно, за долю секунды.
/// Резкое включение читается как сбой («мигнуло»), плавное — как обычное появление окна.
///
/// ЧЕГО НЕ ДЕЛАТЬ. Задавать столбцам фиксированную ширину — пробовали, стало хуже:
/// числовые столбцы стоят после текстовых, ширина которых заранее неизвестна, поэтому от
/// сдвига это не спасает, зато начинают промаргивать заголовки.
/// </summary>
internal static class GridReveal
{
    /// <summary>Скрыть элемент и плавно показать, когда разметка посчитана.</summary>
    public static void AfterLayout(UIElement? element)
    {
        if (element is null)
        {
            return;
        }

        element.Opacity = 0;

        element.Dispatcher.BeginInvoke(
            new Action(() => element.BeginAnimation(
                UIElement.OpacityProperty,
                new DoubleAnimation
                {
                    To = 1,
                    Duration = new Duration(TimeSpan.FromMilliseconds(140)),
                    FillBehavior = FillBehavior.HoldEnd
                })),
            DispatcherPriority.Loaded);
    }
}
