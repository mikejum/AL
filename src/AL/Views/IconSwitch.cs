using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;

namespace AL.Views;

/// <summary>
/// ЗНАЧОК ПО ЗНАЧЕНИЮ – СТРОИТСЯ ТОЛЬКО НУЖНЫЙ РИСУНОК (07.10.2026; замер – тест 175). Прежде шаблон значка («Фт»,
/// «Сч», «Вщ», «Пл», «Рз») строил в каждой ячейке ВСЕ варианты рисунка и прятал лишние привязкой видимости: у «Фт» –
/// семь холстов с фигурами и подсказками на ячейку. Значковые столбцы занимали три четверти времени построения строки
/// списка, и смена действия в окне выбора при двух десятках строк стоила полсекунды.
///
/// Теперь каждый вариант – свой шаблон с ключом «Префикс.значение» (<see cref="Prefix"/> плюс ключ значения:
/// число – как есть, «-1», «0»…; логическое – «True»/«False»), а этот элемент ставит шаблон по значению
/// <see cref="Value"/>. Пусто, не число или шаблона нет – ничего не рисуется (так же прятали все варианты прежние
/// преобразователи видимости). Вариант сохраняет свою привязку видимости: значки «по умолчанию» по-прежнему
/// подчиняются «Параметрам системы». Содержимое – данные ячейки (строка таблицы), привязки вариантов прежние.
/// </summary>
public sealed class IconSwitch : ContentPresenter
{
    public static readonly DependencyProperty ValueProperty = DependencyProperty.Register(
        nameof(Value), typeof(object), typeof(IconSwitch), new PropertyMetadata(null, (d, _) => ((IconSwitch)d).Pick()));

    public static readonly DependencyProperty PrefixProperty = DependencyProperty.Register(
        nameof(Prefix), typeof(string), typeof(IconSwitch), new PropertyMetadata(string.Empty, (d, _) => ((IconSwitch)d).Pick()));

    /// <summary>Пустой шаблон – ничего не рисует.</summary>
    private static readonly DataTemplate Empty = CreateEmpty();

    private static DataTemplate CreateEmpty()
    {
        var template = new DataTemplate { VisualTree = new FrameworkElementFactory(typeof(Grid)) };
        template.Seal();
        return template;
    }

    /// <summary>Шаблоны вариантов – из ресурсов приложения, один поиск на ключ.</summary>
    private static readonly Dictionary<string, DataTemplate?> Templates = new();

    public IconSwitch()
    {
        // Содержимое – данные ячейки: шаблон варианта привязан к той же строке, что и прежний общий шаблон.
        SetBinding(ContentProperty, new Binding());
    }

    public object? Value
    {
        get => GetValue(ValueProperty);
        set => SetValue(ValueProperty, value);
    }

    public string Prefix
    {
        get => (string)GetValue(PrefixProperty);
        set => SetValue(PrefixProperty, value);
    }

    private void Pick()
    {
        var key = KeyOf(Value);
        // ЗНАЧКА НЕТ – ПУСТОЙ ШАБЛОН, а не null (16.10.2026): без шаблона ContentPresenter рисует само содержимое – текст записи
        // («TraitChoice { … }»), и у свойств в «Изменить» и в пункте «Все» отбора «Ст» выходили каракули.
        var template = (key is null || Prefix.Length == 0 ? null : TemplateOf(Prefix + "." + key)) ?? Empty;
        if (!ReferenceEquals(ContentTemplate, template))
        {
            ContentTemplate = template;
        }
    }

    private static DataTemplate? TemplateOf(string key)
    {
        if (!Templates.TryGetValue(key, out var template))
        {
            template = Application.Current?.TryFindResource(key) as DataTemplate;
            Templates[key] = template;
        }

        return template;
    }

    /// <summary>Ключ значения: как его понимали прежние преобразователи (IntToVis, TrueToVis/FalseToVis, DefaultIcon).</summary>
    private static string? KeyOf(object? value)
    {
        switch (value)
        {
            case null or DBNull:
                return null;
            case bool b:
                return b ? "True" : "False";
        }

        try
        {
            return System.Convert.ToInt32(value, CultureInfo.InvariantCulture).ToString(CultureInfo.InvariantCulture);
        }
        catch
        {
            return null;
        }
    }
}
