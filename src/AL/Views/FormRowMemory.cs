using System.Collections.Specialized;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Threading;
using AL.ViewModels;

namespace AL.Views;

/// <summary>
/// ПРИ ЛИСТАНИИ ФОРМЫ ВЫДЕЛЕНА ТА ЖЕ СТРОКА (решение пользователя, 03.10.2026): прежде новая запись
/// показывалась с выделением на первом поле, и, листая записи по одному полю («Масса», «Рв»), его
/// приходилось искать заново.
///
/// ОДИН МЕХАНИЗМ НА ВСЕ ФОРМЫ: форма – таблица, строки которой – поля записи (<see cref="FieldEntry"/>).
/// Обработчик класса у таблицы запоминает выделенное поле (имя и номер среди одноимённых), а когда
/// строки формы сменились целиком (листание подменяет список полей либо перезаполняет его), то же поле
/// выделяется в новой записи; такого нет – строка с тем же номером. Открытую правку не трогаем.
/// </summary>
public static class FormRowMemory
{
    private sealed class State
    {
        public string? Name;
        public int Ordinal;
        public int Index = -1;
        public int Column;
        public bool Pending;
    }

    private static readonly ConditionalWeakTable<DataGrid, State> States = new();

    private static bool _registered;

    /// <summary>Завести обработчики (один раз при старте приложения).</summary>
    public static void Register()
    {
        if (_registered)
        {
            return;
        }

        _registered = true;
        EventManager.RegisterClassHandler(typeof(DataGrid), FrameworkElement.LoadedEvent,
            new RoutedEventHandler((s, _) => Attach(s as DataGrid)));
        EventManager.RegisterClassHandler(typeof(DataGrid), Selector.SelectionChangedEvent,
            new SelectionChangedEventHandler(OnSelectionChanged), handledEventsToo: true);
    }

    private static void Attach(DataGrid? grid)
    {
        if (grid is null || States.TryGetValue(grid, out _))
        {
            return;
        }

        var state = States.GetOrCreateValue(grid);
        ((INotifyCollectionChanged)grid.Items).CollectionChanged += (_, e) =>
        {
            // Строки сменились целиком – листание (новый список полей) либо перезаполнение.
            if (e.Action != NotifyCollectionChangedAction.Reset || state.Name is null || state.Pending)
            {
                return;
            }

            // ДО ОТРИСОВКИ (замечание пользователя, 20.10.2026): на приоритете Loaded строка возвращалась уже после того, как была
            // показана первая, – курсор заметно прыгал вверх и обратно. DataBind выше Render; раскладку Restore делает сам.
            state.Pending = true;
            grid.Dispatcher.BeginInvoke(new Action(() => Restore(grid, state)), DispatcherPriority.DataBind);
        };
    }

    private static void OnSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        // Событие всплывает и от списков внутри ячеек – слушаем только саму таблицу.
        if (sender is not DataGrid grid || !ReferenceEquals(e.OriginalSource, grid))
        {
            return;
        }

        // ПОДКЛЮЧЕНИЕ – И ЗДЕСЬ (ошибка пользователя, 03.10.2026, тест 138): «Loaded» до таблицы формы в
        // списках объектов не доходил, механизм молча не работал. Выделение поля всегда предшествует листанию.
        Attach(grid);
        if (!States.TryGetValue(grid, out var state) || state.Pending
            || grid.SelectedItem is not FieldEntry field)
        {
            return;
        }

        state.Name = field.Name;
        state.Index = grid.SelectedIndex;
        state.Ordinal = grid.Items.Cast<object>().Take(Math.Max(0, state.Index))
            .Count(o => o is FieldEntry f && f.Name == field.Name);
        state.Column = grid.CurrentCell.Column?.DisplayIndex ?? 0;
    }

    private static void Restore(DataGrid grid, State state)
    {
        state.Pending = false;
        try
        {
            grid.UpdateLayout();
            var fields = grid.Items.Cast<object>().ToList();
            if (fields.Count == 0 || fields.Any(o => o is not FieldEntry)
                || grid.SelectedItems.Count > 1
                // Правка открыта (окно само поставило курсор в значение) – её не сбиваем.
                || Keyboard.FocusedElement is TextBox editor && grid.IsAncestorOf(editor))
            {
                return;
            }

            var sameName = fields.Where(o => ((FieldEntry)o).Name == state.Name).ToList();
            var target = sameName.Count > state.Ordinal ? sameName[state.Ordinal]
                : sameName.FirstOrDefault()
                  ?? (state.Index >= 0 && state.Index < fields.Count ? fields[state.Index] : null);
            if (target is null || ReferenceEquals(grid.SelectedItem, target))
            {
                return;
            }

            var hadFocus = grid.IsKeyboardFocusWithin;
            var index = fields.IndexOf(target);
            var column = grid.Columns.FirstOrDefault(c => c.DisplayIndex == state.Column) ?? grid.Columns.FirstOrDefault();
            if (hadFocus && column is not null)
            {
                PickerNavigation.FocusCell(grid, index, grid.Columns.IndexOf(column));
                return;
            }

            grid.SelectedItem = target;
            if (column is not null)
            {
                grid.CurrentCell = new DataGridCellInfo(target, column);
            }

            grid.ScrollIntoView(target);
        }
        catch (Exception ex)
        {
            // Показ, не данные: сбой выделения не должен ронять окно.
            System.Diagnostics.Debug.WriteLine("FormRowMemory: " + ex.Message);
        }
    }
}
