using System.Windows;
using System.Windows.Controls;
using AL.ViewModels;

namespace AL.Views;

/// <summary>Детализация операции исправления (только чтение): детализация исправленной операции
/// сверху, свойства «Было/Стало» снизу. Записи не делает — только «Назад».</summary>
public partial class CorrectionDetailView : UserControl
{
    public CorrectionDetailView()
    {
        InitializeComponent();

        // Стрелки ← → листают операции списка, и без фокуса в окне (решения пользователя, 20.10.2026).
        OperationPaging.Attach(this, () => Vm is { } vm
            ? new OperationPaging.State(vm.PrevOperationCommand, vm.CanGoPrev, vm.NextOperationCommand, vm.CanGoNext)
            : null);
    }

    private CorrectionDetailViewModel? Vm => DataContext as CorrectionDetailViewModel;

    private void OnBack(object sender, RoutedEventArgs e) => Vm?.Shell.CloseModal(false);
}
