using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Media3D;
using AL.ViewModels;

namespace AL.Views;

/// <summary>Ctrl+↑/↓ выбирает соседний вариант кнопки выполнения, без записи операции.</summary>
public static class OperationChoiceKeys
{
    public static bool TryRunIn(DependencyObject host, Key key, ModifierKeys modifiers,
        DependencyObject? source = null)
    {
        if (modifiers != ModifierKeys.Control || key is not (Key.Up or Key.Down)) return false;
        // В полях со своим списком оставляем клавиши самому полю, как в «Объектах».
        for (var node = source; node is not null; node = node is Visual or Visual3D
                 ? VisualTreeHelper.GetParent(node) : LogicalTreeHelper.GetParent(node))
            if (node is ComboBox or DatePicker or ContextMenu) return false;

        return FindAndStep(host, key == Key.Down ? 1 : -1);
    }

    private static bool FindAndStep(DependencyObject node, int delta)
    {
        if (node is UIElement { IsVisible: false }) return false;
        if (node is FrameworkElement element)
        {
            var target = element is IGiveWindow ? element : element.DataContext;
            Action? choose = target switch
            {
                IGiveWindow { GiveSwitch: { Choices.Count: > 1 } sw } give
                    => () => give.ChooseGive(Next(sw.Choices, sw.Chosen, delta)),
                IDivideWindow { Switch: { Choices.Count: > 1 } sw } divide
                    => () => divide.ChooseDivide(Next(sw.Choices, sw.Chosen, delta)),
                ManualExchangeViewModel { ShowsReceiveMenu: true } manual
                    => () => manual.Next = Next(manual.ActionChoices.Select(c => c.Kind).ToArray(), manual.Next, delta),
                MergeOperationViewModel { CanSwitchMode: true } merge
                    => () => merge.SwitchMode(Next(MergeOperationViewModel.ModeChoices.Select(c => c.Mix).ToArray(), merge.IsMix, delta)),
                _ => null
            };
            if (choose is not null)
            {
                // Выбор может закрыть окно. Сохраняем текущую правку до передачи управления модели.
                EditFlow.CommitChoiceEdits(element);
                choose();
                return true;
            }
        }
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(node); i++)
            if (FindAndStep(VisualTreeHelper.GetChild(node, i), delta)) return true;
        return false;
    }

    private static T Next<T>(IReadOnlyList<T> choices, T current, int delta)
    {
        var index = 0;
        for (var i = 0; i < choices.Count; i++)
            if (EqualityComparer<T>.Default.Equals(choices[i], current)) { index = i; break; }
        return choices[(index + delta + choices.Count) % choices.Count];
    }
}
