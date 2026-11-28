using System.Windows;
using System.Windows.Threading;
using System.Windows.Controls;
using AL.ViewModels;

namespace AL.Views;

/// <summary>Список документов сделок: «7. Извещения» и «Архив документов» (см. DealListViewModel).</summary>
public partial class DealListView : UserControl
{
    public DealListView() => InitializeComponent();

    private DealListViewModel? Vm => DataContext as DealListViewModel;

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        if (Vm is not { } vm)
        {
            return;
        }

        vm.Reload();

        // АВТОПРИЁМ ПОЧТЫ — ПОСЛЕ ОТРИСОВКИ, а не внутри Loaded: приём показывает сообщения
        // окном поверх страницы (вложенный цикл сообщений), и открытое из Loaded оно вешало
        // программу (замечено пользователем). Отложенный вызов ждёт, пока страница
        // отрисуется, — как щелчок по кнопке.
        Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(() =>
        {
            if (IsLoaded && ReferenceEquals(Vm, vm))
            {
                vm.AutoLoadMailIfEnabled();
            }
        }));
    }

    private void OnGridLoaded(object sender, RoutedEventArgs e)
    {
        if (sender is DataGrid grid && grid.Tag is string kind && kind.Length > 0 && Vm is { } vm)
        {
            GridStatePersistence.Track(grid, "Принять решение – " + kind);
        }
    }

    private void OnRefresh(object sender, RoutedEventArgs e)
    {
        Vm?.Reload();
        UiFlash.Ok(RefreshButton);
    }

    private void OnReceive(object sender, RoutedEventArgs e) => Vm?.Receive();

    private void OnDelete(object sender, RoutedEventArgs e) => Vm?.DeleteSelected();



    private void OnCorrespondence(object sender, RoutedEventArgs e) => Vm?.OpenCorrespondence();


}
