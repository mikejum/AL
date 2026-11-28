using System.Windows;

namespace AL.Views;

/// <summary>
/// ПОМЕТКА «ЭТО КНОПКА ДЕЙСТВИЯ ЭКРАНА» — та, которую нажимает общая клавиша Ctrl+Enter
/// (см. <c>MainWindow.PressActionButton</c>): «Перейти», «Сохранить», «Дальше», «Выбрать».
///
/// Почему отдельная пометка, а не привычное <c>IsDefault</c>. IsDefault — это ещё и «кнопка
/// по умолчанию» для ПРОСТОГО Enter, и действует она в пределах всего окна. Страница раздела
/// никуда не девается, когда поверх неё открыто встроенное окно операции, — и её кнопка
/// оказалась бы второй кнопкой по умолчанию рядом с кнопкой записи операции. WPF, найдя две,
/// перестаёт нажимать любую и лишь переводит на неё фокус: обычный Enter в окне операции
/// перестал бы записывать. Плюс на страницах со списками Enter уже занят (фильтры, переход
/// по записи), и назначать его же на действие незачем.
///
/// Поэтому у кнопок ВСТРОЕННЫХ ОКОН остаётся IsDefault (там Enter — действительно «записать»),
/// а кнопки СТРАНИЦ помечаются этим свойством: Ctrl+Enter их находит, обычный Enter — нет.
/// </summary>
public static class ActionButton
{
    public static readonly DependencyProperty IsActionProperty =
        DependencyProperty.RegisterAttached("IsAction", typeof(bool), typeof(ActionButton),
            new PropertyMetadata(false, (target, e) =>
            {
                if (e.NewValue is true && target is FrameworkElement button && button.ToolTip is null)
                    button.SetCurrentValue(FrameworkElement.ToolTipProperty, "Ctrl+Enter");
            }));

    public static bool GetIsAction(DependencyObject o) => (bool)o.GetValue(IsActionProperty);

    public static void SetIsAction(DependencyObject o, bool value) => o.SetValue(IsActionProperty, value);
}
