using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using AL.ViewModels;

namespace AL.Views;

/// <summary>
/// Встроенное окно «Актуализировать объект». Ярлыки «По расходу» (просмотр) и
/// «По приходу» (правка), под ними — уровень операции. По «ОК» выполняется
/// актуализация с учётом введённых данных (через <see cref="ActualizeOperationViewModel"/>).
/// </summary>
public partial class ActualizeOperationView : UserControl
{
    public ActualizeOperationView()
    {
        InitializeComponent();

        // ПРОСЬБА МОДЕЛИ ПОСТАВИТЬ КУРСОР В ПРАВКУ ПОСЛЕ СМЕНЫ ВИДА. Подписка по
        // Loaded/Unloaded, а не по DataContext: окно операции создаётся заново на каждый показ
        // (тот же приём, что в «Рабочем времени» и «Изменить»).
        Loaded += (_, _) =>
        {
            if (DataContext is ActualizeOperationViewModel vm)
            {
                vm.ViewModeChanged -= OnViewModeChanged;
                vm.ViewModeChanged += OnViewModeChanged;
            }
        };

        Unloaded += (_, _) =>
        {
            if (DataContext is ActualizeOperationViewModel vm)
            {
                vm.ViewModeChanged -= OnViewModeChanged;
            }
        };
    }

    /// <summary>
    /// Вид сменился — встать на первое редактируемое значение показанной таблицы и открыть
    /// правку. ОТЛОЖЕННО: только что показанная таблица к этому мигу ещё не размечена, и
    /// ставить в неё курсор некуда.
    /// </summary>
    private void OnViewModeChanged()
        => Dispatcher.BeginInvoke(
            new System.Action(() => EditFlow.FocusFirstValue(this)),
            System.Windows.Threading.DispatcherPriority.Background);
    /// <summary>
    /// В таблице объекта правятся только числа отделяемой части: название, поля
    /// справочника и значки — просмотр.
    /// </summary>
    private void OnObjectBeginningEdit(object? sender, DataGridBeginningEditEventArgs e)
    {
        if (e.Row?.Item is FieldEntry { IsReadOnly: true })
        {
            e.Cancel = true;
        }
    }


    private void OnOk(object sender, RoutedEventArgs e)
    {
        if (DataContext is not ActualizeOperationViewModel vm)
        {
            return;
        }

        // Зафиксировать незавершённые правки в таблицах перед чтением значений.
        foreach (var grid in FindVisualChildren<DataGrid>(this))
        {
            grid.CommitEdit(DataGridEditingUnit.Row, true);
        }

        // КУРСОР ОЖИДАНИЯ НА ВРЕМЯ ЗАПИСИ. Операция идёт в базу одной транзакцией и на
        // большом хозяйстве занимает заметное время; без часов окно выглядит замершим, и
        // пользователь жмёт кнопку второй раз.
        bool ok;
        using (AL.Services.UiBusy.Scope())
        {
            ok = vm.TryCommit();
        }

        if (ok)
        {
            vm.Shell.CloseModal(true);
        }
        else
        {
            EditFlow.FocusInvalid(this);
        }
    }

    private void OnCancel(object sender, RoutedEventArgs e)
    {
        if (DataContext is ActualizeOperationViewModel vm)
        {
            vm.Shell.CloseModal(false);
        }
    }

    // ==================== Клавиши на кнопках ====================
    //
    // Единая модель перехода (как во всех окнах ввода):
    //  • по редактируемым полям — Enter / Tab / стрелка вниз (вперёд) и
    //    Shift+Enter / Shift+Tab / стрелка вверх (назад) — это делает EditFlow в таблицах;
    //  • с последнего поля «вперёд» приводит на «Актуализировать»;
    //  • с кнопки «назад» (стрелка вверх, Shift+Tab, Shift+Enter) возвращает на ПОСЛЕДНЮЮ
    //    редактируемую ячейку окна (а не на заголовок вкладки, как делала штатная навигация);
    //  • между кнопками «Актуализировать» и «Назад» — стрелки влево/вправо;
    //  • Ctrl+Tab — переключение ярлыков (отдаём стандартному TabControl).
    // Остальные навигационные клавиши на кнопках гасим, чтобы фокус не уходил на заголовки
    // вкладок и не «терялся».

    private void OnOkKeyDown(object sender, KeyEventArgs e)
    {
        if ((Keyboard.Modifiers & ModifierKeys.Control) != 0)
        {
            return; // Ctrl+Tab и пр. — стандартная обработка (переключение ярлыков)
        }

        var shift = (Keyboard.Modifiers & ModifierKeys.Shift) != 0;
        switch (e.Key)
        {
            case Key.Left: // между кнопками: влево — на «Назад»
                e.Handled = true;
                BackButton.Focus();
                break;

            case Key.Up: // назад — на последнюю редактируемую ячейку
            case Key.Enter when shift:
            case Key.Tab when shift:
                e.Handled = EditFlow.FocusLastValue(this);
                break;

            case Key.Right: // правее «Актуализировать» ничего нет — держим фокус в окне
            case Key.Down:
            case Key.Tab:
                e.Handled = true;
                break;

            // Enter без Shift не трогаем — это нажатие самой кнопки «Актуализировать».
        }
    }

    private void OnBackKeyDown(object sender, KeyEventArgs e)
    {
        if ((Keyboard.Modifiers & ModifierKeys.Control) != 0)
        {
            return;
        }

        var shift = (Keyboard.Modifiers & ModifierKeys.Shift) != 0;
        switch (e.Key)
        {
            case Key.Right: // между кнопками: вправо — на «Актуализировать»
                e.Handled = true;
                OkButton.Focus();
                break;

            case Key.Up: // назад — на последнюю редактируемую ячейку
            case Key.Enter when shift:
            case Key.Tab when shift:
                e.Handled = EditFlow.FocusLastValue(this);
                break;

            case Key.Left: // левее «Назад» ничего нет — держим фокус в окне
            case Key.Down:
            case Key.Tab:
                e.Handled = true;
                break;

            // Enter без Shift не трогаем — это нажатие самой кнопки «Назад».
        }
    }

    private static IEnumerable<T> FindVisualChildren<T>(DependencyObject root) where T : DependencyObject
    {
        var count = VisualTreeHelper.GetChildrenCount(root);
        for (var i = 0; i < count; i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is T typed)
            {
                yield return typed;
            }

            foreach (var descendant in FindVisualChildren<T>(child))
            {
                yield return descendant;
            }
        }
    }
}
