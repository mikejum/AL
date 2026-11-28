using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Threading;
using AL.ViewModels;

namespace AL.Views;

/// <summary>
/// СЛУЖЕБНЫЙ КОД ОБЩЕГО СЛОВАРЯ ОФОРМЛЕНИЯ (Resources/Styles.xaml).
///
/// Словарю нужен свой класс только потому, что в разметке есть обработчик события: календарь
/// поля-даты закрывает своё окошко сам. Прежде и разметка, и обработчик жили в App.xaml —
/// вместе с ними обработчик сюда и переехал.
/// </summary>
public partial class SharedStyles : ResourceDictionary
{
    public SharedStyles() => InitializeComponent();

    private void OnBrowseUnits(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        if (sender is not Button { DataContext: FieldEntry { IsReadOnly: false } field } button) return;
        for (DependencyObject? node = button; node is not null; node = VisualTreeHelper.GetParent(node))
        {
            if (node is not DataGrid grid) continue;
            if (!grid.CommitEdit(DataGridEditingUnit.Cell, true) || !grid.CommitEdit(DataGridEditingUnit.Row, true)) return;
            break;
        }
        UnitSelection.Show?.Invoke(field);
    }

    private void OnBrowseSubjects(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        if (sender is not Button { DataContext: FieldEntry { IsReadOnly: false, IsSubjectChoice: true } field } button) return;
        for (DependencyObject? node = button; node is not null; node = VisualTreeHelper.GetParent(node))
        {
            if (node is not DataGrid grid) continue;
            if (!grid.CommitEdit(DataGridEditingUnit.Cell, true) || !grid.CommitEdit(DataGridEditingUnit.Row, true)) return;
            break;
        }
        SubjectSelection.Show?.Invoke(field);
    }


    /// <summary>
    /// ВЫБОР В СЛОВАРЕ СВОЙСТВА НАЗВАНИЯ (шаблон «FormTraitValue») — ПРЯМО В ПОЛЕ (замечено
    /// пользователем, 11.09.2026: выбор не сохранялся). Двусторонняя привязка значения внутри строки
    /// таблицы до поля не доходила; привязка теперь только показывает, а значение ставит обработчик.
    /// </summary>
    private void OnTraitChosen(object sender, SelectionChangedEventArgs e)
    {
        // Для таблицы вокруг это не смена выбранной строки.
        e.Handled = true;

        if (sender is ComboBox
            {
                DataContext: AL.ViewModels.FieldEntry { IsTrait: true, IsReadOnly: false } field,
                SelectedItem: AL.ViewModels.TraitChoice choice
            }
            && !Equals(field.IconValue, choice.Value))
        {
            field.IconValue = choice.Value;
            AL.Services.DebugLog.Write($"свойство названия выбрано: «{field.Name}» – {choice.Text}");
        }
    }

    /// <summary>Субъект выбран в поле-ссылке (шаблон «FormIcon_LinkChoice», 10.10.2026); «(без связи)» – пусто.</summary>
    private void OnFieldSuggestionClosed(object sender, EventArgs e)
    {
        if (sender is not ComboBox { DataContext: FieldEntry { IsCounterpartyChoice: true } field,
            SelectedItem: string choice } combo)
            return;

        field.Value = choice;
        if (choice == AL.Data.CharacteristicKey.EmptyToken)
        {
            combo.SetCurrentValue(Selector.SelectedIndexProperty, -1);
            combo.SetCurrentValue(ComboBox.TextProperty, string.Empty);
        }
    }

    private void OnLinkChosen(object sender, SelectionChangedEventArgs e)
    {
        // Для таблицы вокруг это не смена выбранной строки.
        e.Handled = true;

        if (sender is ComboBox { DataContext: AL.ViewModels.FieldEntry { IsLinkChoice: true, IsReadOnly: false } field, SelectedItem: string item })
        {
            var value = item == AL.Data.SubjectLink.NoLink || item == AL.Services.Lang.T(AL.Data.SubjectLink.NoLink) ? string.Empty : item;
            if (value != field.Value)
            {
                field.Value = value;
                AL.Services.DebugLog.Write($"связь с субъектом выбрана: «{field.Name}» – {item}");
            }
        }
    }

    /// <summary>Единица для просмотра выбрана в форме списка объектов (шаблон «FormIcon_UnitView», 05.10.2026).</summary>
    private void OnUnitViewChosen(object sender, SelectionChangedEventArgs e)
    {
        e.Handled = true;
        if (sender is ComboBox { DataContext: AL.ViewModels.FieldEntry field, SelectedItem: string label }
            && label != AL.ViewModels.NumberUnitPreview.SeparatorItem && label != field.Value)
        {
            field.ViewChosen?.Invoke(label);
        }
    }

    /// <summary>Единица измерения выбрана в списке поля (шаблон «FormIcon_UnitPicker», 05.10.2026).</summary>
    private void OnUnitChosen(object sender, SelectionChangedEventArgs e)
    {
        // Для таблицы вокруг это не смена выбранной строки.
        e.Handled = true;

        // ЗАГОЛОВКИ ФОРМАТОВ И НЕДОСТУПНОЕ НЕ ПРОЛИСТЫВАЮТСЯ (просьба пользователя, 21.10.2026): закрытый список стрелками и колёсиком
        // идёт по всем пунктам подряд (запрет на пунктах – у элементов раскрытого списка, а у закрытого их нет) и вставал на
        // «Количество», «Масса». Попали на такой пункт – ближайшая допустимая единица в ту же сторону, нет её – прежний пункт.
        if (sender is ComboBox { SelectedItem: AL.ViewModels.UnitChoice { IsSelectable: false } } box
            && box.ItemsSource is System.Collections.Generic.IReadOnlyList<AL.ViewModels.UnitChoice> items)
        {
            var old = e.RemovedItems.Count > 0 ? e.RemovedItems[0] as AL.ViewModels.UnitChoice : null;
            var from = -1;
            for (var i = 0; i < items.Count; i++)
            {
                if (ReferenceEquals(items[i], old))
                {
                    from = i;
                }
            }

            var at = box.SelectedIndex;
            var step = at >= from ? 1 : -1;
            AL.ViewModels.UnitChoice? next = null;
            for (var i = at + step; i >= 0 && i < items.Count; i += step)
            {
                if (items[i].IsSelectable)
                {
                    next = items[i];
                    break;
                }
            }

            box.SelectedItem = next ?? old;
            return;
        }

        if (sender is ComboBox
            {
                DataContext: AL.ViewModels.FieldEntry { IsUnitPicker: true, IsReadOnly: false } field,
                SelectedItem: AL.ViewModels.UnitChoice { IsSelectable: true } choice
            } unitCombo
            && !ReferenceEquals(field.SelectedUnit, choice))
        {
            // При выборе единицы текущей уже может быть ячейка списка,
            // а правка числа ещё хранится в транзакции строки.
            for (DependencyObject? node = unitCombo; node is not null; node = VisualTreeHelper.GetParent(node))
            {
                if (node is not DataGrid grid)
                    continue;

                if (UnitColumns.GetEnabled(grid) && !grid.CommitEdit(DataGridEditingUnit.Row, true))
                {
                    unitCombo.SetCurrentValue(Selector.SelectedItemProperty, field.SelectedUnit);
                    return;
                }

                break;
            }

            field.SelectedUnit = choice;
        }
    }

    /// <summary>
    /// Дата выбрана в поле-дате (шаблон «FormValueDate»): закрываем окошко, чтобы
    /// значение показалось сразу, а не следующим действием.
    ///
    /// ОТЛОЖЕННО, и это обязательно: закрытие рвёт дерево окошка, и если сделать это
    /// здесь же, привязка не успеет записать выбранную дату — календарь будет выглядеть
    /// неработающим. Отпускаем поток, привязка отрабатывает, и только потом закрываем.
    /// </summary>
    private void OnFieldDateChanged(object sender, SelectionChangedEventArgs e)
    {
        if (sender is not DependencyObject node)
        {
            return;
        }

        Dispatcher.CurrentDispatcher.BeginInvoke(new Action(() =>
        {
            var current = node;
            while (current is not null)
            {
                if (current is Popup popup)
                {
                    popup.IsOpen = false;
                    return;
                }

                current = VisualTreeHelper.GetParent(current)
                          ?? LogicalTreeHelper.GetParent(current);
            }
        }), DispatcherPriority.Background);
    }
}
