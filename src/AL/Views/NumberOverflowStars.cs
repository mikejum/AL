using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;

namespace AL.Views;

/// <summary>
/// ЧИСЛО НЕ ВЛЕЗАЕТ В СТОЛБЕЦ – ЗВЁЗДОЧКИ (решение пользователя, 02.10.2026; как «#####» в электронных
/// таблицах). Обрезанное число читается неверно («12 345» превращается в «12 3»), а звёздочки честно
/// говорят: «раздвиньте столбец». Раздвинули – число вернулось.
///
/// ОДИН МЕХАНИЗМ НА ВСЕ ТАБЛИЦЫ: обработчики класса у ячейки таблицы (DataGridCell) и у текста ячейки
/// (TextBlock – содержимое текстового столбца) – размеры поменялись, сверяем ширину. Подменяется ТОЛЬКО
/// ПОКАЗ: текст ставится SetCurrentValue, привязка остаётся, и новое значение из данных её перекрывает.
/// Привязки, пишущие обратно в данные (TwoWay), не трогаются – звёздочки не должны попасть в базу. Правка
/// ячейки идёт в поле ввода со своим текстом – там всегда настоящее число.
/// Текст (не число) режется, как прежде; «?», «×» и пустое не трогаются.
/// </summary>
public static class NumberOverflowStars
{
    private static readonly Regex Number = new(@"^[-+−]?[\d\s  .,']*\d[\d\s  .,']*\s?%?$",
        RegexOptions.Compiled);

    private sealed class State
    {
        public string Full = string.Empty;
        public string Stars = string.Empty;
    }

    private static readonly ConditionalWeakTable<TextBlock, State> States = new();

    private static bool _registered;

    /// <summary>Выключить на время замера (тест 175: цена ячейки таблицы списка); обработчики класса не снимаются.</summary>
    public static bool Suspended { get; set; }

    /// <summary>Завести обработчики (один раз при старте приложения).</summary>
    public static void Register()
    {
        if (_registered)
        {
            return;
        }

        _registered = true;
        EventManager.RegisterClassHandler(typeof(DataGridCell), FrameworkElement.SizeChangedEvent,
            new SizeChangedEventHandler((s, _) => Update(s as DataGridCell)), handledEventsToo: true);
        EventManager.RegisterClassHandler(typeof(TextBlock), FrameworkElement.SizeChangedEvent,
            new SizeChangedEventHandler((s, _) => Update(CellOf(s as TextBlock))), handledEventsToo: true);
    }

    private static DataGridCell? CellOf(TextBlock? tb)
        => tb?.Parent as DataGridCell
           ?? (tb is null ? null : VisualTreeHelper.GetParent(tb) is ContentPresenter { TemplatedParent: DataGridCell c } ? c : null);

    /// <summary>Сверить ширину текста ячейки с шириной ячейки; не влезает число – звёздочки.</summary>
    public static void Update(DataGridCell? cell)
    {
        if (Suspended)
        {
            return;
        }

        try
        {
            if (cell?.Content is not TextBlock tb || cell.IsEditing)
            {
                return;
            }

            // Привязка, пишущая в данные, – не наша забота: подменённый текст ушёл бы в источник.
            if (BindingOperations.GetBindingExpression(tb, TextBlock.TextProperty)?.ParentBinding.Mode
                is BindingMode.TwoWay or BindingMode.OneWayToSource)
            {
                return;
            }

            var state = States.GetOrCreateValue(tb);
            var text = tb.Text ?? string.Empty;
            if (text != state.Stars || state.Stars.Length == 0)
            {
                state.Full = text;   // текст поменяли данные – он и есть настоящий
            }

            var full = state.Full;
            if (full.Length == 0 || !Number.IsMatch(full.Trim()))
            {
                if (state.Stars.Length > 0 && text == state.Stars)
                {
                    tb.SetCurrentValue(TextBlock.TextProperty, full);
                }

                state.Stars = string.Empty;
                return;
            }

            // МЕСТО, ОТВЕДЁННОЕ ТЕКСТУ ЯЧЕЙКОЙ (её шаблон и отступы уже учтены), – не ширина самого текста:
            // прижатый вправо текст длиннее места раскладывается в полную длину и лишь обрезается.
            var slot = System.Windows.Controls.Primitives.LayoutInformation.GetLayoutSlot(tb).Width;
            var available = (slot > 0 ? slot : cell.ActualWidth) - tb.Margin.Left - tb.Margin.Right
                            - tb.Padding.Left - tb.Padding.Right;
            if (available <= 0)
            {
                return;
            }

            if (Width(tb, full) <= available + 0.5)
            {
                if (text != full)
                {
                    state.Stars = string.Empty;
                    tb.SetCurrentValue(TextBlock.TextProperty, full);
                }

                return;
            }

            var star = Math.Max(1d, Width(tb, "*"));
            var stars = new string('*', Math.Max(1, (int)Math.Floor(available / star)));
            if (text != stars)
            {
                state.Stars = stars;
                tb.SetCurrentValue(TextBlock.TextProperty, stars);
            }
        }
        catch
        {
            // Показ – не повод уронить окно: в худшем случае число останется обрезанным.
        }
    }

    private static double Width(TextBlock tb, string text)
        => new FormattedText(text, CultureInfo.CurrentCulture, tb.FlowDirection,
                new Typeface(tb.FontFamily, tb.FontStyle, tb.FontWeight, tb.FontStretch),
                tb.FontSize, Brushes.Black, VisualTreeHelper.GetDpi(tb).PixelsPerDip)
            .WidthIncludingTrailingWhitespace;
}
