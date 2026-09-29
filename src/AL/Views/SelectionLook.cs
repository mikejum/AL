using System.Windows;

namespace AL.Views;

/// <summary>
/// ВЫДЕЛЕНИЕ «КАК АКТИВНОЕ» ПРИ ПОТЕРЕ ФОКУСА – на время правого меню строк (решение
/// пользователя, 22.09.2026): меню забирает фокус, и выделенные строки бледнели, как у
/// неактивной таблицы. Фон и штатный текст ячейки возвращает подмена системных кистей
/// (CurrentObjectsView.AttachRowMenu), а текст со СВОИМ цветом (красные отрицательные, розовые
/// названия полей) белеет по правилу «выделено и активно» – ему нужен этот признак вторым
/// правилом. Наследуется: ставится на таблицу, ячейки видят его сами.
/// </summary>
public static class SelectionLook
{
    public static readonly DependencyProperty HoldActiveProperty =
        DependencyProperty.RegisterAttached(
            "HoldActive", typeof(bool), typeof(SelectionLook),
            new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.Inherits));

    public static bool GetHoldActive(DependencyObject o) => (bool)o.GetValue(HoldActiveProperty);

    public static void SetHoldActive(DependencyObject o, bool value) => o.SetValue(HoldActiveProperty, value);
}
