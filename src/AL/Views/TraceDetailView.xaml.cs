using System.Windows;
using System.Windows.Controls;

namespace AL.Views;

/// <summary>«Трассировка» → «Детализация»: находки выделенной строки итога (13.10.2026).</summary>
public partial class TraceDetailView : UserControl
{
    public TraceDetailView()
    {
        InitializeComponent();
        TraceGridLook.Attach(DetailGrid, "Трассировка: детализация");
    }

    private void OnSave(object sender, RoutedEventArgs e) => CurrentObjectsView.SaveReport(DataContext);
}
