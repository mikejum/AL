using System.Windows;
using System.Windows.Controls;
using AL.ViewModels;

namespace AL.Views;

/// <summary>Окно папок корреспонденции (см. <see cref="MailFoldersViewModel"/>).</summary>
public partial class MailFoldersView : UserControl
{
    public MailFoldersView() => InitializeComponent();

    private MailFoldersViewModel? Vm => DataContext as MailFoldersViewModel;

    private void OnBack(object sender, RoutedEventArgs e) => Vm?.Shell.CloseModal(false);

    /// <summary>
    /// Выбор общей папки — тем же окном, что и всюду в Системе: правило одно, и выглядеть оно
    /// должно одинаково.
    /// </summary>
}
