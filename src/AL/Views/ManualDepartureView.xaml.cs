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
        // ШАБЛОН (решение пользователя, 22.10.2026): название занято – вопрос о перезаписи до записи; «Нет» – шаблон пропускается.
        var template = TemplateSaveBox.Begin(this);
        if (!template.CanProceed) return;

        bool ok;
        AL.Data.DbCounter.WriteStarts(GetType().Name);   // счётчик обращений к базе: ввод и запись – разными строками журнала
        using (AL.Services.UiBusy.Scope())
        {
            ok = vm.TryCommit();
        }

        if (ok)
        {
            template.Complete();
            vm.Shell.CloseModal(true);
        }
    }

    private void OnCancel(object sender, RoutedEventArgs e) => Vm?.Shell.CloseModal(false);

    private void OnGiveList(object sender, RoutedEventArgs e)
    {
        if (Vm is { } vm) GiveMenu.Open(OkButton, GiveArrow, vm);
    }
}
