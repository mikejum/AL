using System.Windows;
using System.Windows.Controls;
using AL.ViewModels;

namespace AL.Views;

/// <summary>
/// Окно «Актуализировать плановое удаление» (окно 2). Два ярлыка «Было»/«Станет».
/// «Было» показывает два объекта: плановое удаление (числа правятся — какую часть
/// списать) и фактический тёзка (только просмотр — правка запрещена по строке).
/// </summary>
public partial class ActualizeDeleteView : UserControl
{
    public ActualizeDeleteView()
    {
        InitializeComponent();

        // ПРОСЬБА МОДЕЛИ ПОСТАВИТЬ КУРСОР В ПРАВКУ ПОСЛЕ СМЕНЫ ВИДА. Подписка по
        // Loaded/Unloaded, а не по DataContext: окно операции создаётся заново на каждый показ
        // (тот же приём, что в «Рабочем времени» и «Изменить»).
        Loaded += (_, _) =>
        {
            if (DataContext is ActualizeDeleteViewModel vm)
            {
                vm.ViewModeChanged -= OnViewModeChanged;
                vm.ViewModeChanged += OnViewModeChanged;
                CatalogPropColumns.Insert(BeforeGrid, vm.CatalogPropertyColumns);   // место хранения – столбцом (21.10.2026)
            }
        };

        Unloaded += (_, _) =>
        {
            if (DataContext is ActualizeDeleteViewModel vm)
            {
                vm.ViewModeChanged -= OnViewModeChanged;
            }
        };
    }

    /// <summary>
    /// Вид сменился — встать на первое редактируемое значение показанной таблицы и открыть
    /// правку. ОТЛОЖЕННО: только что показанная таблица к этому мигу ещё не размечена, и
    /// ставить в неё курсор некуда.
    /// </summary>
    private void OnViewModeChanged()
        => Dispatcher.BeginInvoke(
            new System.Action(() => EditFlow.FocusFirstValue(this)),
            System.Windows.Threading.DispatcherPriority.Background);

    private ActualizeDeleteViewModel? Vm => DataContext as ActualizeDeleteViewModel;

    // Зелёная обводка редактируемой ячейки и запрет правки нередактируемых — общий механизм
    // EditFlow (views:EditFlow.Enabled), как в остальных окнах операций. Строки реализуют
    // IFieldRow, и только тип-ячейка строки расхода помечена редактируемой.

    private void OnOk(object sender, RoutedEventArgs e)
    {
        var vm = Vm;
        if (vm is null)
        {
            return;
        }

        // Зафиксировать правку текущих ячеек (число расхода и нижняя таблица) перед чтением.
        BeforeGrid?.CommitEdit(DataGridEditingUnit.Row, true);
        FieldsGrid?.CommitEdit(DataGridEditingUnit.Row, true);

        // КУРСОР ОЖИДАНИЯ НА ВРЕМЯ ЗАПИСИ. Операция идёт в базу одной транзакцией и на
        // большом хозяйстве занимает заметное время; без часов окно выглядит замершим, и
        // пользователь жмёт кнопку второй раз.
        bool ok;
        AL.Data.DbCounter.WriteStarts(GetType().Name);   // счётчик обращений к базе: ввод и запись – разными строками журнала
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
