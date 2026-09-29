using System.Windows;
using System.Windows.Controls;
using AL.ViewModels;

namespace AL.Views;

/// <summary>Детализация операции исправления (только чтение): детализация исправленной операции
/// сверху, свойства «Было/Стало» снизу. Записи не делает — только «Назад».</summary>
public partial class CorrectionDetailView : UserControl
{
    public CorrectionDetailView() => InitializeComponent();

    private CorrectionDetailViewModel? Vm => DataContext as CorrectionDetailViewModel;

    private void OnBack(object sender, RoutedEventArgs e) => Vm?.Shell.CloseModal(false);
}
