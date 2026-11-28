using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace AL.Views;

/// <summary>
/// Небольшие «вспышки»-подтверждения изменений — как красивое мигание блока «Текущий субъект».
/// Помогают пользователю заметить, что именно изменилось.
/// </summary>
internal static class FlashEffects
{
    /// <summary>
    /// Мигнуть НАЛОЖЕННОЙ рамкой (базовая Opacity = 0): рамка проявляется и гаснет несколько раз.
    /// ТОЛЩИНА НЕ МЕНЯЕТСЯ – та, что задана в разметке (решение пользователя, 26.10.2026; прежде
    /// рамка утолщалась 2→8, как ободок «Текущего субъекта»). По завершении Opacity → 0
    /// (<see cref="FillBehavior.Stop"/>). Анимация идёт на UI-потоке.
    /// </summary>
    public static void PulseBorder(Border? border, int beats = 3, int ms = 200, bool error = false)
    {
        if (border is null)
        {
            return;
        }

        var beat = new Duration(TimeSpan.FromMilliseconds(ms));
        var times = new RepeatBehavior(beats);

        border.BeginAnimation(Border.BorderBrushProperty, null);
        if (error)
        {
            var color = new ObjectAnimationUsingKeyFrames
            {
                Duration = new Duration(TimeSpan.FromMilliseconds(2d * beats * ms)),
                FillBehavior = FillBehavior.Stop
            };
            color.KeyFrames.Add(new DiscreteObjectKeyFrame(new SolidColorBrush(UiFlash.Red), KeyTime.FromTimeSpan(TimeSpan.Zero)));
            border.BeginAnimation(Border.BorderBrushProperty, color);
        }

        border.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation
        {
            To = 1,
            Duration = beat,
            AutoReverse = true,
            RepeatBehavior = times,
            FillBehavior = FillBehavior.Stop
        });
    }

    /// <summary>
    /// Ошибочное поле мигает красным, поле для подсказки — зелёным.
    /// </summary>
    public static void PulseField(Control? cell, int beats = 3, int ms = 240, bool error = false)
    {
        if (cell is null)
        {
            return;
        }

        // Шаблон ComboBox перекрывает фон ячейки и собственный Background, особенно под мышью.
        // Заливка поверх всего комбобокса остаётся заметной при любом состоянии шаблона.
        var combo = cell as ComboBox ?? FindChild<ComboBox>(cell);
        if (combo is not null)
        {
            UiFlash.Flash(combo, beats, error: error);
            return;
        }

        void Pulse(Control target)
        {
            var brush = new SolidColorBrush(Colors.Transparent);
            target.Background = brush;
            var animation = new ColorAnimation
            {
                To = error ? UiFlash.Red : UiFlash.Green,
                Duration = new Duration(TimeSpan.FromMilliseconds(ms)),
                AutoReverse = true,
                RepeatBehavior = new RepeatBehavior(beats),
                FillBehavior = FillBehavior.Stop
            };
            animation.Completed += (_, _) =>
            {
                if (ReferenceEquals(target.Background, brush))
                {
                    target.ClearValue(Control.BackgroundProperty);
                }
            };
            brush.BeginAnimation(SolidColorBrush.ColorProperty, animation);
        }

        Pulse(cell);

        // Редактор поверх ячейки (правка уже открыта) закрыл бы её фон – мигает и он.
        if (FindChild<TextBox>(cell) is { } editor)
        {
            Pulse(editor);
        }
    }

    private static T? FindChild<T>(DependencyObject root) where T : DependencyObject
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is T found)
            {
                return found;
            }

            if (FindChild<T>(child) is { } deeper)
            {
                return deeper;
            }
        }

        return null;
    }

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
