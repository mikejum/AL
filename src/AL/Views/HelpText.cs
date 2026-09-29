using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;

namespace AL.Views;

/// <summary>
/// Присоединяемое свойство для вывода текста Помощи с сохранением полужирного начертания.
///
/// В каталоге Помощи (<see cref="AL.ViewModels.HelpCatalog"/>) важные места помечены
/// управляющими символами: \u0001 — начало жирного фрагмента, \u0002 — конец. Обычный
/// TextBlock.Text вывел бы эти символы буквально и не дал бы жирного шрифта, поэтому здесь
/// мы разбираем строку на <see cref="Run"/>-фрагменты и переключаем FontWeight.
///
/// Использование в XAML:
///   &lt;TextBlock views:HelpText.Markup="{Binding}" TextWrapping="Wrap" ... /&gt;
/// </summary>
public static class HelpText
{
    private const char BoldOn = '\u0001';
    private const char BoldOff = '\u0002';

    public static readonly DependencyProperty MarkupProperty =
        DependencyProperty.RegisterAttached(
            "Markup",
            typeof(string),
            typeof(HelpText),
            new PropertyMetadata(null, OnMarkupChanged));

    public static string? GetMarkup(DependencyObject obj) => (string?)obj.GetValue(MarkupProperty);

    public static void SetMarkup(DependencyObject obj, string? value) => obj.SetValue(MarkupProperty, value);

    private static void OnMarkupChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not TextBlock tb) return;

        tb.Inlines.Clear();
        var text = e.NewValue as string;
        if (string.IsNullOrEmpty(text)) return;

        // Если разметки нет — быстрый путь: одна строка.
        if (text.IndexOf(BoldOn) < 0 && text.IndexOf(BoldOff) < 0)
        {
            tb.Inlines.Add(new Run(text));
            return;
        }

        var buffer = new System.Text.StringBuilder();
        var bold = false;

        void Flush()
        {
            if (buffer.Length == 0) return;
            var run = new Run(buffer.ToString());
            if (bold) run.FontWeight = FontWeights.Bold;
            tb.Inlines.Add(run);
            buffer.Clear();
        }

        foreach (var ch in text)
        {
            if (ch == BoldOn)
            {
                Flush();
                bold = true;
            }
            else if (ch == BoldOff)
            {
                Flush();
                bold = false;
            }
            else
            {
                buffer.Append(ch);
            }
        }
        Flush();
    }
}
