using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using AL.Services;
using AL.ViewModels;

namespace AL.Views;

/// <summary>
/// ОБЩЕЕ ПРАВИЛО «ОШИБКА → КУРСОР НА ЗНАЧЕНИЕ» — ОКОННАЯ ПОЛОВИНА (см. FieldFocus в моделях).
///
/// Слушает просьбы моделей из главного окна и ищет названное поле ПО ВСЕМ ТАБЛИЦАМ НА ЭКРАНЕ:
/// странице, встроенному окну поверх неё, ярлыкам — в том числе ещё не показанным (их
/// содержимое живёт в логическом дереве, хоть и не в визуальном). Нашлась таблица под
/// непоказанным ярлыком — ярлык переключается, и поиск повторяется тактом позже, когда
/// разметка его построит. Затем ячейка открывается общим приёмом (EditFlow.FocusCell): текущая
/// ячейка → фокус → правка, выделение всего значения.
///
/// Окнам подключать ничего не нужно: достаточно, чтобы модель после сообщения назвала поле.
/// Окна, у которых свой путь к ячейке уже был (восстановление курсора после возврата из
/// вложенного окна), продолжают им пользоваться — правило их не трогает.
/// </summary>
public static class FieldFocusBehavior
{
    /// <summary>
    /// Приоритет отложенного поиска — ПРОСТОЙ (ApplicationIdle), ниже всех очередей окон.
    ///
    /// ⚠️ ОКНО ОПЕРАЦИИ ПЕРЕСОЗДАЁТСЯ ПОСЛЕ СООБЩЕНИЯ: сообщение показывается тем же
    /// встроенным окном, и по его закрытии страница строится заново. Новое окно при загрузке
    /// само ставит курсор — на первую строку верхней таблицы либо на помеченное поле
    /// (RestoreBeforeFocus, FocusInvalid, всё через Background). Просьба модели, исполненная
    /// раньше, перебивалась этим курсором: значение выделялось в верхней таблице, а не в
    /// «Моменте операции» (замечено пользователем). До простоя очередь окон исчерпана — наш
    /// курсор встаёт последним и остаётся. Тем же приёмом пользуется TabbedAddPanel.FocusField.
    /// </summary>
    private const DispatcherPriority Idle = DispatcherPriority.ApplicationIdle;

    /// <summary>Подключить к главному окну (один раз, из его конструктора).</summary>
    public static void Attach(Window window)
    {
        FieldFocus.Requested += target =>
            window.Dispatcher.BeginInvoke(new Action(() => Resolve(window, target, attempts: 3)), Idle);
    }

    private static void Resolve(Window window, FieldFocus.Target target, int attempts)
    {
        var found = new List<(DataGrid Grid, object Item, DataGridColumn Column)>();

        foreach (var grid in Grids(window))
        {
            if (grid.Columns.Count == 0)
            {
                continue;
            }

            if (target.Field is { } field)
            {
                // Форма «Поле/Значение»: строка — само поле; столбец значения — последний правимый.
                if (grid.Items.Contains(field))
                {
                    found.Add((grid, field, ValueColumn(grid)));
                    continue;
                }

                // Таблица: строка отдаёт поле по заголовку столбца (как видит пользователь;
                // строки сверяют по русскому имени — см. IFieldRow).
                foreach (var item in grid.Items)
                {
                    if (item is not IFieldRow row)
                    {
                        break; // строки таблицы однородны: первая не поле — и прочие тоже
                    }

                    var column = grid.Columns.FirstOrDefault(c => ReferenceEquals(row.FieldForColumn(Header(c)), field));
                    if (column is not null)
                    {
                        found.Add((grid, item, column));
                        break;
                    }
                }

                continue;
            }

            if (target.Row is { } wanted && grid.Items.Contains(wanted))
            {
                var column = target.Column is { Length: > 0 } name
                    ? grid.Columns.FirstOrDefault(c => Header(c) == name || (c.Header as string) == name
                          || Header(c) == TraitTooltipConverter.ShortOf(name))
                      ?? ValueColumn(grid)
                    : ValueColumn(grid);
                found.Add((grid, wanted, column));
            }
        }

        if (found.Count == 0)
        {
            FieldFocus.Done();
            return;
        }

        // ВИДИМАЯ ТАБЛИЦА — ПЕРВАЯ. Одно и то же поле показывают и форма, и таблица (вид
        // переключается), а живёт из них на экране одна.
        var visible = found.FirstOrDefault(f => f.Grid.IsVisible);
        if (visible.Grid is not null)
        {
            FieldFocus.Done();
            EditFlow.FocusCell(visible.Grid, visible.Item, visible.Column);
            return;
        }

        if (attempts <= 0)
        {
            FieldFocus.Done();
            return;
        }

        // Таблица под непоказанным ярлыком: переключаем ярлыки на пути к ней и пробуем ещё раз,
        // когда разметка их построит.
        var switched = false;
        foreach (var candidate in found)
        {
            if (SelectTabsAbove(candidate.Grid))
            {
                switched = true;
                break;
            }
        }

        if (!switched)
        {
            FieldFocus.Done();
            return;
        }

        window.Dispatcher.BeginInvoke(new Action(() => Resolve(window, target, attempts - 1)), Idle);
    }

    /// <summary>Заголовок столбца по-русски: строки сверяют русское имя поля (см. IFieldRow).</summary>
    private static string? Header(DataGridColumn column)
    {
        var shown = column.Header as string;
        return Lang.Ru(shown) ?? shown;
    }

    /// <summary>Столбец значения: последний правимый (в форме «Поле/Значение» — «Значение»).</summary>
    private static DataGridColumn ValueColumn(DataGrid grid)
        => grid.Columns.LastOrDefault(c => !c.IsReadOnly && c.Visibility == Visibility.Visible)
           ?? grid.Columns[grid.Columns.Count - 1];

    /// <summary>Выбрать все ярлыки над таблицей, которые сейчас не выбраны. true — хоть один переключён.</summary>
    private static bool SelectTabsAbove(DependencyObject start)
    {
        var switched = false;
        for (var node = start; node is not null; node = Parent(node))
        {
            if (node is TabItem { IsSelected: false } tab)
            {
                tab.IsSelected = true;
                switched = true;
            }
        }

        return switched;
    }

    private static DependencyObject? Parent(DependencyObject node)
    {
        var parent = node is Visual or System.Windows.Media.Media3D.Visual3D
            ? VisualTreeHelper.GetParent(node)
            : null;
        return parent ?? LogicalTreeHelper.GetParent(node);
    }

    /// <summary>
    /// Все таблицы окна — по визуальному дереву и, сверх него, по логическому: содержимое
    /// невыбранных ярлыков в визуальном дереве не строится, а в логическом есть.
    /// </summary>
    private static IEnumerable<DataGrid> Grids(DependencyObject root)
    {
        var seen = new HashSet<DependencyObject>();
        var stack = new Stack<DependencyObject>();
        stack.Push(root);

        while (stack.Count > 0)
        {
            var node = stack.Pop();
            if (!seen.Add(node))
            {
                continue;
            }

            if (node is DataGrid grid)
            {
                yield return grid;
            }

            if (node is Visual or System.Windows.Media.Media3D.Visual3D)
            {
                var count = VisualTreeHelper.GetChildrenCount(node);
                for (var i = 0; i < count; i++)
                {
                    stack.Push(VisualTreeHelper.GetChild(node, i));
                }
            }

            foreach (var child in LogicalTreeHelper.GetChildren(node))
            {
                if (child is DependencyObject dependency)
                {
                    stack.Push(dependency);
                }
            }

            // Содержимое элемента-контейнера бывает и не в деревьях (ярлык до первого показа):
            // заглядываем в него прямо.
            if (node is ContentControl { Content: DependencyObject content })
            {
                stack.Push(content);
            }
        }
    }
}
