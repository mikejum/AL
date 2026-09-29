using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using AL.Services;
using AL.ViewModels;

namespace AL.Views;

/// <summary>
/// ВИД «ТАБЛИЦА» ДЛЯ ОКОН, ГДЕ ОБЪЕКТ ОПИСАН НАБОРОМ ПОЛЕЙ («Добавить», «Актуализировать»).
///
/// В прочих окнах операций таблица строится на постоянных столбцах (Название, К, М, Н …):
/// объект там — строка с известными свойствами (см. MergePartRowViewModel). Здесь объект
/// описывают поля справочника, у каждого справочника свои, и столбцы приходится собирать по
/// самим полям: сколько полей в форме — столько столбцов в таблице, в том же порядке. Вид
/// «Таблица» — это та же форма, повёрнутая набок, и ничего сверх неё не показывает.
///
/// Ячейки берут ТЕ ЖЕ шаблоны, что и форма (FormValueSelector / FormEditSelector): значки,
/// выпадающие списки, календарь и запертые поля ведут себя одинаково в обоих видах — иначе
/// «таблица» была бы вторым, отдельно живущим окном ввода.
///
/// СТОЛБЦЫ ЗАДАЮТСЯ ПРИСОЕДИНЁННЫМ СВОЙСТВОМ, а не из code-behind: таблица живёт внутри
/// шаблона (ярлыки сторон), таких таблиц несколько, и по имени до них не дотянуться.
///
/// ⚠️ GridColumns.Uniform здесь НЕ ставится: он раздаёт ширины по виду столбца и всякий
/// DataGridTemplateColumn считает значковым (ширина по содержимому, минимум 34). Здесь
/// шаблонные столбцы ВСЕ, и правило свело бы таблицу к содержимому — числа встали бы уже
/// подписей. Ширины раздаём сами, по виду ПОЛЯ, но теми же величинами, что GridColumns.
/// </summary>
public static class FieldTable
{
    /// <summary>
    /// Образец полей, по которому строятся столбцы. Обычно это набор полей текущего объекта:
    /// он у всех объектов окна один и тот же.
    /// </summary>
    public static readonly DependencyProperty FieldsProperty =
        DependencyProperty.RegisterAttached("Fields", typeof(IEnumerable<FieldEntry>), typeof(FieldTable),
            new PropertyMetadata(null, OnFieldsChanged));

    public static IEnumerable<FieldEntry>? GetFields(DependencyObject o)
        => (IEnumerable<FieldEntry>?)o.GetValue(FieldsProperty);

    public static void SetFields(DependencyObject o, IEnumerable<FieldEntry>? v) => o.SetValue(FieldsProperty, v);

    private static void OnFieldsChanged(DependencyObject o, DependencyPropertyChangedEventArgs e)
    {
        if (o is DataGrid grid)
        {
            BuildColumns(grid, (e.NewValue as IEnumerable<FieldEntry>)?.ToList());
        }
    }

    /// <summary>Строки таблицы по наборам полей (по строке на объект).</summary>
    public static List<FieldTableRow> Rows(IEnumerable<IReadOnlyList<FieldEntry>> records)
        => records.Select(r => new FieldTableRow(r)).ToList();

    /// <summary>
    /// Пересобрать столбцы по образцу полей одного объекта. Набор полей ТОТ ЖЕ — не трогаем:
    /// образец меняется на каждом шаге навигации (это поля текущего объекта), а столбцы у
    /// всех объектов одни и те же, и пересборка сбрасывала бы ширины, заданные пользователем.
    /// </summary>
    private static void BuildColumns(DataGrid grid, IReadOnlyList<FieldEntry>? sample)
    {
        if (sample is null || sample.Count == 0)
        {
            grid.Columns.Clear();
            return;
        }

        if (SameColumns(grid, sample))
        {
            return;
        }

        grid.Columns.Clear();

        // Столбцы не растягиваются под окно — не поместились, значит прокрутка (как у GridColumns).
        ScrollViewer.SetHorizontalScrollBarVisibility(grid, ScrollBarVisibility.Auto);
        grid.CanUserResizeColumns = true;

        // ЗАГОЛОВКИ – МАЛИНОВЫЕ, как в таблицах «Станет» прочих действий (решение пользователя,
        // 25.09.2026): прежде столбцы брали чёрную шапку формы (GridEditorHeader) у таблицы. Подсказку
        // к «Фт», «Сч», «Вщ», «Пл», «Рз» даёт сам стиль шапки.
        var header = grid.TryFindResource("GridHeader") as Style;
        var view = grid.TryFindResource("FormValueSelector") as DataTemplateSelector;
        var edit = grid.TryFindResource("FormEditSelector") as DataTemplateSelector;
        var firstText = FirstText(sample);

        for (var i = 0; i < sample.Count; i++)
        {
            var field = sample[i];
            var icon = !string.IsNullOrEmpty(field.IconKind);

            var column = new DataGridTemplateColumn
            {
                // ЗАГОЛОВОК — ПЕРЕВЕДЁННОЕ ИМЯ ПОЛЯ, как в шапке формы. Обратно в русское
                // общий механизм ввода переводит сам (EditFlow.FieldOf → Lang.Ru), и по нему
                // же строка находит своё поле (FieldTableRow.FieldForColumn).
                Header = Lang.Field(TraitTooltipConverter.ShortOf(field.Name)),
                // Свойство названия — тот же выпадающий словарь, что в форме: это окно ввода, а не
                // список (решение пользователя, 11.09.2026).
                CellTemplate = Cell(i, view),
                CellEditingTemplate = Cell(i, edit),
                // Значок не правится никогда — столбец запираем целиком: иначе на нём
                // открывался бы пустой редактор. Свойство названия (Фт, Сч, Вщ) правится своим
                // выпадающим словарём прямо в ячейке — ему правка ячейки тоже не нужна.
                IsReadOnly = icon,
                HeaderStyle = header
            };

            // ОБЩЕЕ ПРАВИЛО ШИРИН, БЕЗ РАСТЯЖЕНИЯ (решение пользователя, 16.09.2026, по тесту № 43):
            // у каждого столбца своя ширина по умолчанию, лишнее место остаётся справа, при
            // нехватке — горизонтальная прокрутка; ужать можно любой столбец до общего минимума.
            // Прежде «Название» тянулось на всю ширину, а у чисел и прочих полей стоял высокий
            // минимум (90–110): последний столбец не сужался вовсе, а если бы сужался —
            // растягивалось бы «Название», и промежутка справа не образовалось бы.
            column.MinWidth = GridColumns.MinAny;
            if (icon)
            {
                column.Width = DataGridLength.Auto;
            }
            else if (field.IsNumeric)
            {
                column.Width = new DataGridLength(GridColumns.DefaultNumber);
            }
            else
            {
                // ПЕРВОЕ текстовое поле — название объекта: ему ширина побольше, как «Названию»
                // в таблицах прочих окон.
                column.Width = new DataGridLength(i == firstText ? GridColumns.DefaultFirstText : GridColumns.DefaultText);
            }

            grid.Columns.Add(column);
        }
    }

    /// <summary>Столбцы уже стоя́т ровно по этому образцу (те же имена в том же порядке)?</summary>
    private static bool SameColumns(DataGrid grid, IReadOnlyList<FieldEntry> sample)
    {
        if (grid.Columns.Count != sample.Count)
        {
            return false;
        }

        for (var i = 0; i < sample.Count; i++)
        {
            if (!string.Equals(grid.Columns[i].Header as string, Lang.Field(TraitTooltipConverter.ShortOf(sample[i].Name)),
                    StringComparison.Ordinal))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>Номер первого НЕзначкового и НЕчислового поля: оно и есть название объекта.</summary>
    private static int FirstText(IReadOnlyList<FieldEntry> sample)
    {
        for (var i = 0; i < sample.Count; i++)
        {
            if (string.IsNullOrEmpty(sample[i].IconKind) && !sample[i].IsNumeric)
            {
                return i;
            }
        }

        return -1;
    }

    /// <summary>
    /// Шаблон ячейки: содержимым ячейки становится САМО ПОЛЕ (строка отдаёт его по номеру
    /// столбца), а вид ему выбирает общий селектор формы. Через ContentPresenter, потому что
    /// данные ячейки таблицы — вся строка, а шаблонам формы нужно одно поле.
    /// </summary>
    private static DataTemplate Cell(int index, DataTemplateSelector? selector)
    {
        var presenter = new FrameworkElementFactory(typeof(ContentPresenter));
        presenter.SetBinding(ContentPresenter.ContentProperty, new Binding($"[{index}]"));
        presenter.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
        if (selector is not null)
        {
            presenter.SetValue(ContentPresenter.ContentTemplateSelectorProperty, selector);
        }

        var template = new DataTemplate { VisualTree = presenter };
        template.Seal();
        return template;
    }
}
