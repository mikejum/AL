using System.Windows;
using System.Windows.Controls;
using AL.ViewModels;

namespace AL.Views;

/// <summary>
/// «Удалить», окно 2 — ручной ввод (открывается кнопкой «Удалить» при пустом выборе).
/// Пользователь вписывает название (список справочника + новое) и одно число; по «Удалить»
/// объект удаляется, а несуществующий с будущей датой — регистрируется как плановое выбытие.
/// </summary>
public partial class ManualDepartureView : UserControl
{
    public ManualDepartureView() => InitializeComponent();

    private ManualDepartureViewModel? Vm => DataContext as ManualDepartureViewModel;

    private void OnOk(object sender, RoutedEventArgs e)
    {
        var vm = Vm;
        if (vm is null)
        {
            return;
        }

        // Зафиксировать правку текущих ячеек перед чтением значений.
        ObjectGrid?.CommitEdit(DataGridEditingUnit.Row, true);
        FieldsGrid?.CommitEdit(DataGridEditingUnit.Row, true);

        // КУРСОР ОЖИДАНИЯ НА ВРЕМЯ ЗАПИСИ. Операция идёт в базу одной транзакцией и на
        // большом хозяйстве занимает заметное время; без часов окно выглядит замершим, и
        // пользователь жмёт кнопку второй раз.
        bool ok;
        using (AL.Services.UiBusy.Scope())
        {
            ok = vm.TryCommit();
        }

        if (ok)
        {
            vm.Shell.CloseModal(true);
        }
    }

    private void OnCancel(object sender, RoutedEventArgs e) => Vm?.Shell.CloseModal(false);
}
