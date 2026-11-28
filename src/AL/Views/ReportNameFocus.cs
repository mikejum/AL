using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;

namespace AL.Views;

internal static class ReportNameFocus
{
    internal static void Request(ComboBox box)
        => box.Dispatcher.BeginInvoke(DispatcherPriority.ContextIdle, new Action(() =>
        {
            // Сначала показать страницу и закончить возврат фокуса из окна сообщения.
            if (!box.IsVisible) return;
            box.ApplyTemplate();
            if (box.Template.FindName("PART_EditableTextBox", box) is not TextBox text) return;
            FocusManager.SetFocusedElement(FocusManager.GetFocusScope(box), text);
            text.Focus();
            Keyboard.Focus(text);
            text.SelectAll();
        }));
}
