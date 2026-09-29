using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media.Animation;

namespace AL.Views;

/// <summary>
/// Небольшие «вспышки»-подтверждения изменений — как красивое мигание блока «Текущий субъект».
/// Помогают пользователю заметить, что именно изменилось.
/// </summary>
internal static class FlashEffects
{
    /// <summary>
    /// Мигнуть НАЛОЖЕННОЙ рамкой (базовая Opacity = 0): рамка проявляется и УТОЛЩАЕТСЯ 2→8,
    /// несколько раз — как ободок блока «Текущий субъект» (тонкие 2px были почти незаметны).
    /// По завершении свойства отпускаются (<see cref="FillBehavior.Stop"/>): Opacity → 0,
    /// толщина → базовая. Анимация идёт на UI-потоке.
    /// </summary>
    public static void PulseBorder(Border? border, int beats = 3, int ms = 200)
    {
        if (border is null)
        {
            return;
        }

        var beat = new Duration(TimeSpan.FromMilliseconds(ms));
        var times = new RepeatBehavior(beats);

        border.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation
        {
            To = 1,
            Duration = beat,
            AutoReverse = true,
            RepeatBehavior = times,
            FillBehavior = FillBehavior.Stop
        });

        border.BeginAnimation(Border.BorderThicknessProperty, new ThicknessAnimation
        {
            From = new Thickness(2),
            To = new Thickness(8),
            Duration = beat,
            AutoReverse = true,
            RepeatBehavior = times,
            FillBehavior = FillBehavior.Stop
        });
    }

    /// <summary>
    /// Мигнуть ПОДСВЕТКОЙ (заливкой) наложенного слоя: базовая Opacity = 0, коротко
    /// проявляется несколько раз. Толщину/рамку не трогает — только прозрачность, поэтому
    /// годится для зелёного фона-подсветки за счётчиком (вариант «подсветка»). По завершении
    /// свойство отпускается (<see cref="FillBehavior.Stop"/>): Opacity → 0.
    /// </summary>
    public static void PulseHighlight(Border? border, int beats = 3, int ms = 320)
    {
        if (border is null)
        {
            return;
        }

        border.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation
        {
            To = 1,
            Duration = new Duration(TimeSpan.FromMilliseconds(ms)),
            AutoReverse = true,
            RepeatBehavior = new RepeatBehavior(beats),
            FillBehavior = FillBehavior.Stop
        });
    }

    /// <summary>
    /// Мигнуть ЯЧЕЙКОЙ ТАБЛИЦЫ: заливка коротко наливается янтарным и гаснет. Так показывается
    /// значение, которое ПЕРЕСЧИТАЛА САМА СИСТЕМА, — иначе оно меняется молча и человек не
    /// видит, что именно ушло в базу.
    ///
    /// ЗАЛИВКА СТАВИТСЯ МЕСТНЫМ ЗНАЧЕНИЕМ И СНИМАЕТСЯ ПОСЛЕ МИГАНИЯ. Иначе местное значение
    /// перебило бы стандартную подсветку выделения (у ячейки она задаётся переключателями
    /// оформления, а те слабее местного значения), и строка перестала бы синеть навсегда.
    /// Пока мигание идёт, оно выделение и должно перебивать — на то оно и мигание.
    /// </summary>
    public static void PulseCell(Control? cell, int beats = 3, int ms = 240)
    {
        if (cell is null)
        {
            return;
        }

        var brush = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Colors.Transparent);
        cell.Background = brush;

        var animation = new System.Windows.Media.Animation.ColorAnimation
        {
            To = System.Windows.Media.Color.FromRgb(0xFF, 0xD8, 0x6B),
            Duration = new Duration(TimeSpan.FromMilliseconds(ms)),
            AutoReverse = true,
            RepeatBehavior = new RepeatBehavior(beats),
            FillBehavior = FillBehavior.Stop
        };

        // Снимаем ИМЕННО СВОЮ заливку: за время мигания ячейку могли мигнуть заново, и чужую
        // трогать нельзя — иначе новое мигание осталось бы без заливки, на пустом месте.
        animation.Completed += (_, _) =>
        {
            if (ReferenceEquals(cell.Background, brush))
            {
                cell.ClearValue(Control.BackgroundProperty);
            }
        };

        brush.BeginAnimation(System.Windows.Media.SolidColorBrush.ColorProperty, animation);
    }
}
