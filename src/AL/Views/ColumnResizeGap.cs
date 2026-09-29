using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;

namespace AL.Views;

/// <summary>
/// ПРОМЕЖУТОК СПРАВА ПРИ СУЖЕНИИ СТОЛБЦА (тест пользователя № 43, 16.09.2026).
///
/// Когда столбцы шире окна (обычно после того, как в справочник добавили свойства), таблица
/// прокручивается по горизонтали. Прокрученная до конца, она сужение последнего столбца
/// встречала по-своему: содержимое становилось у́же, прокрутка сама сдвигалась на ту же
/// величину, и правый край оставался прижат к краю окна — все столбцы съезжали вправо, будто
/// растягивались, а промежутка не появлялось (замечено пользователем в «Разделить» и
/// «Сплавить» после добавления свойств объекта).
///
/// ЧТО ДЕЛАЕМ: пока тянут край столбца, прокрутка держится там, где была в начале. Если ширины
/// для неё не хватает, недостающее место добавляется справа — полем у строк таблицы (ширину
/// прокрутки таблица считает по строкам: прокрутка у неё логическая, поле у содержимого её не
/// меняет). Это поле и есть видимый промежуток. Живёт оно, лишь пока промежуток на экране:
/// прокрутили влево, расширили столбцы, раздвинули окно — поле убывает само, и лишней
/// прокрутки не остаётся.
///
/// ДЕЙСТВУЕТ ВО ВСЕХ ТАБЛИЦАХ ПРИЛОЖЕНИЯ: обработчики заведены на сам класс DataGrid
/// (<see cref="Register"/> при запуске). Через неявный стиль не выйдет — у большинства таблиц
/// свои стили, и неявный на них не распространяется.
/// </summary>
public static class ColumnResizeGap
{
    private static bool _registered;

    /// <summary>Завести обработчики на класс таблиц. Повторный вызов ничего не делает.</summary>
    public static void Register()
    {
        if (_registered)
        {
            return;
        }

        _registered = true;

        // Шапка отмечает события своих ручек обработанными — слушаем и обработанные.
        EventManager.RegisterClassHandler(typeof(DataGrid), Thumb.DragStartedEvent,
            new DragStartedEventHandler(OnDragStarted), true);
        EventManager.RegisterClassHandler(typeof(DataGrid), Thumb.DragDeltaEvent,
            new DragDeltaEventHandler(OnDragDelta), true);
        EventManager.RegisterClassHandler(typeof(DataGrid), Thumb.DragCompletedEvent,
            new DragCompletedEventHandler(OnDragCompleted), true);
        EventManager.RegisterClassHandler(typeof(DataGrid), ScrollViewer.ScrollChangedEvent,
            new ScrollChangedEventHandler(OnScrollChanged), true);
    }

    /// <summary>Состояние таблицы: прокрутка в начале перетаскивания и добавленное поле.</summary>
    private sealed class State
    {
        public double StartOffset = double.NaN;
        public double Pad;
    }

    private static readonly DependencyProperty StateProperty =
        DependencyProperty.RegisterAttached("State", typeof(State), typeof(ColumnResizeGap));

    private static State StateOf(DataGrid grid)
    {
        if (grid.GetValue(StateProperty) is not State state)
        {
            state = new State();
            grid.SetValue(StateProperty, state);

            // ПОЛЕ — У ВСЕХ СТРОК ОДНО. Строки таблица переиспользует при прокрутке, и повторно
            // «загруженными» они не становятся; зато всякий раз проходят подготовку (LoadingRow).
            // Прежде поле ставилось по загрузке строки, переиспользованные оставались с прежним,
            // и строки выходили разной ширины (замечено пользователем).
            var owned = state;
            grid.LoadingRow += (_, e) => ApplyPad(e.Row, owned.Pad);
        }

        return state;
    }

    /// <summary>
    /// СКОЛЬКО ПОЛЯ НУЖНО, чтобы прокрутка удержалась на <paramref name="offset"/>: прокрутка
    /// доходит до «содержимое + поле − окно», значит поле — «прокрутка + окно − содержимое».
    /// Не прокручено вовсе — поле не нужно ни при каком содержимом: прежде расчёт этого не
    /// учитывал и заводил поле и там, где столбцы помещаются в окно (строки выходили разной
    /// ширины — замечено пользователем).
    /// </summary>
    private static double Need(double offset, double content, double viewport)
        => offset <= 0.5 ? 0 : Math.Max(0, offset + viewport - content);

    private static ScrollViewer? Scroller(DataGrid grid)
        => grid.Template?.FindName("DG_ScrollViewer", grid) as ScrollViewer;

    /// <summary>Ручка края столбца ИМЕННО ЭТОЙ таблицы (а не вложенной в ячейку).</summary>
    private static bool IsOwnColumnGripper(DataGrid grid, object source)
    {
        if (source is not Thumb thumb)
        {
            return false;
        }

        DependencyObject? node = thumb;
        var header = false;
        while (node is not null)
        {
            if (node is DataGridColumnHeader)
            {
                header = true;
            }
            else if (node is DataGrid owner)
            {
                return header && ReferenceEquals(owner, grid);
            }

            node = VisualTreeHelper.GetParent(node);
        }

        return false;
    }

    private static void OnDragStarted(object sender, DragStartedEventArgs e)
    {
        if (sender is DataGrid grid && IsOwnColumnGripper(grid, e.OriginalSource) && Scroller(grid) is { } sv)
        {
            StateOf(grid).StartOffset = sv.HorizontalOffset;
        }
    }

    private static void OnDragDelta(object sender, DragDeltaEventArgs e)
    {
        if (sender is not DataGrid grid || !IsOwnColumnGripper(grid, e.OriginalSource)
            || Scroller(grid) is not { } sv)
        {
            return;
        }

        var state = StateOf(grid);
        if (double.IsNaN(state.StartOffset))
        {
            return;
        }

        // Шапка уже пересчитала ширины — даём таблице разложиться и смотрим, куда ушла прокрутка.
        grid.UpdateLayout();

        var need = Need(state.StartOffset, sv.ExtentWidth - state.Pad, sv.ViewportWidth);
        if (need > state.Pad + 0.5)
        {
            SetPad(grid, state, need);
            grid.UpdateLayout();
        }

        if (Math.Abs(sv.HorizontalOffset - state.StartOffset) > 0.5)
        {
            sv.ScrollToHorizontalOffset(state.StartOffset);
            grid.UpdateLayout();
        }
    }

    private static void OnDragCompleted(object sender, DragCompletedEventArgs e)
    {
        if (sender is DataGrid grid && IsOwnColumnGripper(grid, e.OriginalSource))
        {
            StateOf(grid).StartOffset = double.NaN;
        }
    }

    /// <summary>
    /// Промежуток ушёл с экрана (прокрутили влево, расширили столбцы, раздвинули окно) — поле
    /// убывает до того, что ещё видно. Во время перетаскивания не трогаем: там им распоряжается
    /// OnDragDelta.
    /// </summary>
    private static void OnScrollChanged(object sender, ScrollChangedEventArgs e)
    {
        if (sender is not DataGrid grid || grid.GetValue(StateProperty) is not State state
            || state.Pad <= 0 || !double.IsNaN(state.StartOffset)
            || Scroller(grid) is not { } sv || !ReferenceEquals(e.OriginalSource, sv))
        {
            return;
        }

        var need = Need(sv.HorizontalOffset, sv.ExtentWidth - state.Pad, sv.ViewportWidth);
        if (need < state.Pad - 0.5)
        {
            SetPad(grid, state, need);
        }
    }

    private static void SetPad(DataGrid grid, State state, double pad)
    {
        state.Pad = Math.Max(0, pad);
        for (var i = 0; i < grid.Items.Count; i++)
        {
            if (grid.ItemContainerGenerator.ContainerFromIndex(i) is DataGridRow row)
            {
                ApplyPad(row, state.Pad);
            }
        }
    }

    private static void ApplyPad(DataGridRow row, double pad)
    {
        var m = row.Margin;
        if (Math.Abs(m.Right - pad) > 0.1)
        {
            row.Margin = new Thickness(m.Left, m.Top, pad, m.Bottom);
        }
    }
}
