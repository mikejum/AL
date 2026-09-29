using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using AL.ViewModels;

namespace AL.Views;

/// <summary>Окно выбора субъектов для отчёта (несколько, выделением в списке).</summary>
public partial class SubjectPickView : UserControl
{
    public SubjectPickView() => InitializeComponent();

    private SubjectPickViewModel? Vm => DataContext as SubjectPickViewModel;

    /// <summary>При открытии выделить ранее выбранных субъектов.</summary>
    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        if (Vm is null)
        {
            return;
        }

        List.SelectedItems.Clear();
        foreach (var s in Vm.Subjects.Where(s => Vm.InitiallySelectedIds.Contains(s.Id)))
        {
            List.SelectedItems.Add(s);
        }
    }

    /// <summary>Кнопка «Выбрать».</summary>
    private void OnConfirm(object sender, RoutedEventArgs e) => Confirm();

    /// <summary>Двойной щелчок по строке — то же, что «Выбрать».</summary>
    private void OnDoubleClick(object sender, MouseButtonEventArgs e) => Confirm();

    /// <summary>Enter — то же, что «Выбрать».</summary>
    private void OnKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            e.Handled = true;
            Confirm();
        }
    }

    /// <summary>Множественное выделение не привязывается напрямую — читаем здесь.</summary>
    private void Confirm()
    {
        if (Vm is not null && List.SelectedItems.Count > 0)
        {
            Vm.Apply(List.SelectedItems.Cast<SubjectChoice>());
        }
    }
}
