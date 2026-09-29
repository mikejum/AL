using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;

namespace AL.Views;

/// <summary>
/// ЦВЕТ ТЕКСТА НА ВЫДЕЛЕННОЙ (СИНЕЙ) СТРОКЕ.
///
/// В обычной таблице выделенная строка синяя, и стандартный шаблон ячейки сам красит текст
/// белым — но только пока у текста нет СВОЕГО цвета. Как только столбцу задан
/// <c>ElementStyle</c> с сеттером <c>Foreground</c> (у нас так помечаются отрицательные
/// значения красным и названия свойств розовым), белый цвет ячейки перестаёт наследоваться:
/// сеттер стиля в правилах WPF старше наследования. Получалась таблица, где левый столбец
/// на синем белый и читается, а числовые — чёрные и почти не видны.
///
/// Лечится триггером: триггер стиля старше его же сеттера, поэтому на выделенной ячейке
/// цвет снова становится белым. Условия ДВА — и «ячейка выделена», и «выделение активно»:
/// когда таблица теряет фокус, выделение бледнеет, и белый текст на нём пропал бы.
///
/// Только для таблиц со ШТАТНЫМ выделением. В окнах ввода (EditFlow без Highlight) выделение
/// прозрачное, и белый текст исчез бы на светлом фоне — этим таблицам метод не нужен. У таблиц
/// с EditFlow.Highlight выделение, наоборот, синее ВСЕГДА (в том числе без фокуса), поэтому им
/// нужен стиль с одним условием — ListFieldNameCell/PickerFieldNameCell в App.xaml.
/// </summary>
internal static class SelectedText
{
    /// <summary>Добавить в стиль текста правило «на выделенной ячейке — белым».</summary>
    internal static void WhiteOnSelection(Style style)
    {
        var trigger = new MultiDataTrigger();
        trigger.Conditions.Add(new Condition(
            new Binding("IsSelected")
            {
                RelativeSource = new RelativeSource(RelativeSourceMode.FindAncestor)
                {
                    AncestorType = typeof(DataGridCell)
                }
            },
            true));
        trigger.Conditions.Add(new Condition(
            new Binding("(Selector.IsSelectionActive)")
            {
                RelativeSource = new RelativeSource(RelativeSourceMode.FindAncestor)
                {
                    AncestorType = typeof(DataGridCell)
                }
            },
            true));

        trigger.Setters.Add(new Setter(TextBlock.ForegroundProperty, Brushes.White));
        style.Triggers.Add(trigger);

        // То же, пока открыто правое меню строк: фокус у меню, но выделение держится синим
        // (см. SelectionLook).
        var held = new MultiDataTrigger();
        held.Conditions.Add(new Condition(
            new Binding("IsSelected")
            {
                RelativeSource = new RelativeSource(RelativeSourceMode.FindAncestor)
                {
                    AncestorType = typeof(DataGridCell)
                }
            },
            true));
        held.Conditions.Add(new Condition(
            new Binding
            {
                Path = new PropertyPath(SelectionLook.HoldActiveProperty),
                RelativeSource = new RelativeSource(RelativeSourceMode.FindAncestor)
                {
                    AncestorType = typeof(DataGridCell)
                }
            },
            true));
        held.Setters.Add(new Setter(TextBlock.ForegroundProperty, Brushes.White));
        style.Triggers.Add(held);
    }
}
