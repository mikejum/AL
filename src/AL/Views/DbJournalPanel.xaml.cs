using System.Windows;
using System.Windows.Controls;
using AL.Services;

namespace AL.Views;

/// <summary>Журнал контроля базы (DbGuard): «Время», «Сообщение», «Примечание»; новые записи сверху.</summary>
public partial class DbJournalPanel : UserControl
{
    private readonly IShellHost _shell;

    public DbJournalPanel(IShellHost shell, string dbPath)
    {
        InitializeComponent();
        _shell = shell;
        var entries = DbGuard.Journal(dbPath);
        JournalGrid.ItemsSource = entries;
        EmptyText.Visibility = entries.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void OnBack(object sender, RoutedEventArgs e) => _shell.CloseModal(false);
}
