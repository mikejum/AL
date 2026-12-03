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
    /// <summary>Множитель ширины по умолчанию у столбца с комбобоксом в ячейке (решение пользователя, 15.10.2026).</summary>
    public const double ComboWidthFactor = 1.5;

    private static void BuildColumns(DataGrid grid, IReadOnlyList<FieldEntry>? sample)
    {
        if (sample is null || sample.Count == 0)
        {
            grid.Columns.Clear();
            return;
        }

        if (SameColumns(grid, sample))
        {
            for (var i = 0; i < sample.Count; i++)
            {
                BindActionCaption(grid.Columns[i], sample[i]);
                grid.Columns[i].Visibility = sample[i].IsHidden ? Visibility.Collapsed : Visibility.Visible;
            }
            return;
        }

        grid.Columns.Clear();

        // ПОДСКАЗКА ЯРЛЫКА ОКНА НЕ ПРОСАЧИВАЕТСЯ В ТАБЛИЦУ (замечание пользователя, 04.10.2026): у ячейки без своей
        // подсказки поиск шёл вверх до ярлыка «Было»/«Станет» – на всякой ячейке всплывало «Переключение ярлыков».
        // Невидимая подсказка самой таблицы останавливает поиск; у ячеек со своей подсказкой она не мешает.
        if (grid.ToolTip is null)
        {
            grid.ToolTip = new ToolTip { Visibility = Visibility.Collapsed };
        }

        // Столбцы не растягиваются под окно — не поместились, значит прокрутка (как у GridColumns).
        ScrollViewer.SetHorizontalScrollBarVisibility(grid, ScrollBarVisibility.Auto);
        // Разрешение растягивать столбцы принадлежит окну; при пересборке его не переключаем.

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
                Visibility = field.IsHidden ? Visibility.Collapsed : Visibility.Visible,
                // ЗАГОЛОВОК — ПЕРЕВЕДЁННОЕ ИМЯ ПОЛЯ, как в шапке формы. Обратно в русское
                // общий механизм ввода переводит сам (EditFlow.FieldOf → Lang.Ru), и по нему
                // же строка находит своё поле (FieldTableRow.FieldForColumn).
                Header = Lang.Field(AL.Data.ObjectStorage.FieldCaption(TraitTooltipConverter.ShortOf(field.Name))),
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
            BindActionCaption(column, field);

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

            // КОМБОБОКС В ЯЧЕЙКЕ – ШИРИНА ПО УМОЛЧАНИЮ ×1,5 (решение пользователя, 15.10.2026): число и список единиц, словарь, выбор в
            // ячейке – обычной ширины им тесно. Без комбобокса – обычная; значковые столбцы – по содержимому.
            if (!icon && field.HasComboBox && column.Width.IsAbsolute)
            {
                column.Width = new DataGridLength(column.Width.Value * ComboWidthFactor);
            }

            grid.Columns.Add(column);
        }
    }

    /// <summary>Столбцы уже стоя́т ровно по этому образцу (те же имена в том же порядке)?</summary>
    private static void BindActionCaption(DataGridColumn column, FieldEntry field)
    {
        if (field.FieldGroup == ActionPriceFields.Group)
            BindingOperations.SetBinding(column, DataGridColumn.HeaderProperty,
                new Binding(nameof(FieldEntry.Name)) { Source = field, Converter = new LocFieldConverter() });
    }

    private static bool SameColumns(DataGrid grid, IReadOnlyList<FieldEntry> sample)
    {
        if (grid.Columns.Count != sample.Count)
        {
            return false;
        }

        for (var i = 0; i < sample.Count; i++)
        {
            if (!string.Equals(grid.Columns[i].Header as string, Lang.Field(AL.Data.ObjectStorage.FieldCaption(TraitTooltipConverter.ShortOf(sample[i].Name))),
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

    private static DataGridCell? FindCell(DependencyObject? d)
    {
        while (d is not null and not DataGridCell)
        {
            d = System.Windows.Media.VisualTreeHelper.GetParent(d);
        }

        return d as DataGridCell;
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

        // ПОДСКАЗКА С ЕДИНИЦЕЙ – У САМОЙ ЯЧЕЙКИ (замечание пользователя, 04.10.2026): у ячейки «Единица измерения» –
        // выбранная единица, и над краями ячейки, и при переходе клавиатурой. Привязка – через строку: ячейки переиспользуются.
        presenter.AddHandler(FrameworkElement.LoadedEvent, new RoutedEventHandler((sender, _) =>
        {
            if (FindCell(sender as DependencyObject) is { } cell
                && BindingOperations.GetBindingExpression(cell, FrameworkElement.ToolTipProperty) is null)
            {
                cell.SetBinding(FrameworkElement.ToolTipProperty, new Binding($"[{index}].{nameof(FieldEntry.UnitTip)}"));
            }
        }));

        var template = new DataTemplate { VisualTree = presenter };
        template.Seal();
        return template;
    }
}
