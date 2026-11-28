using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using AL.Services;

namespace AL.Views;

/// <summary>
/// СТОЛБЦЫ СВОЙСТВ ОБЪЕКТА В ТАБЛИЦАХ ОКОН ДЕЙСТВИЙ (место хранения – первым; решение пользователя, 21.10.2026): в «Выполнить работу» и
/// «Удалить»/«Потребить» свойства были только в форме, у прочих окон («Собрать», «Изменить», «Разрезать», сделки…) столбцы достраивает их
/// разметка. Столбцы – после «Названия» (у «Удалить» – «Объект»), только просмотр, привязка – по номеру свойства строки (CatalogProps[i]).
/// Достраиваются раз на таблицу.
/// </summary>
public static class CatalogPropColumns
{
    private static readonly DependencyProperty BuiltProperty =
        DependencyProperty.RegisterAttached("Built", typeof(bool), typeof(CatalogPropColumns));

    public static void Insert(DataGrid grid, IReadOnlyList<string> columns)
    {
        if (columns.Count == 0 || (bool)grid.GetValue(BuiltProperty))
        {
            return;
        }

        grid.SetValue(BuiltProperty, true);
        var anchor = -1;
        for (var i = 0; i < grid.Columns.Count; i++)
        {
            if (Lang.Ru(grid.Columns[i].Header as string) is "Название" or "Объект")
            {
                anchor = i;
                break;
            }
        }

        var at = anchor < 0 ? grid.Columns.Count : anchor + 1;
        var valueStyle = grid.TryFindResource("FieldValueCell") as Style;
        for (var i = 0; i < columns.Count; i++)
        {
            grid.Columns.Insert(at + i, new DataGridTextColumn
            {
                Header = Lang.Field(AL.Data.ObjectStorage.FieldCaption(columns[i])),
                Binding = new Binding($"CatalogProps[{i}].Value") { Mode = BindingMode.OneWay },
                IsReadOnly = true,
                // Ширину ставит общее правило таблиц (GridColumns.Uniform) – оно ловит и столбцы, достроенные кодом.
                ElementStyle = valueStyle,
            });
        }
    }
}
