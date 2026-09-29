using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Threading;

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
