using System.Windows.Controls;
using AL.ViewModels;

namespace AL.Views;

/// <summary>
/// Встроенное окно «Расшифровка по операции». Показывается через IShellHost
/// поверх «Текущих операций»; «Назад» закрывает окно.
/// </summary>
public partial class OperationBreakdownView : UserControl
{
    public OperationBreakdownView()
    {
        InitializeComponent();

        // ПОКАЗ «Рв» МОГУТ ПЕРЕКЛЮЧИТЬ ПРИ ОТКРЫТОМ ОКНЕ (Ctrl+Shift+W). Окно встроенное, и
        // до его модели со стороны меню не дотянуться — она лежит полем внутри окна-хозяина
        // («Исправить», «Отменить», «Детализация исправления»). Поэтому слушаем весть сами.
        // СНАЧАЛА ОТПИСКА: Loaded приходит и после возврата окна на экран, а Unloaded между
        // ними может и не быть — иначе подписка удвоилась бы.
        Loaded += (_, _) =>
        {
            AL.Services.UserSettings.WorkTimeShownChanged -= OnWorkTimeShownChanged;
            AL.Services.UserSettings.WorkTimeShownChanged += OnWorkTimeShownChanged;
        };

        Unloaded += (_, _) =>
            AL.Services.UserSettings.WorkTimeShownChanged -= OnWorkTimeShownChanged;

        // Стрелки ← → листают операции списка, и без фокуса в окне (решения пользователя, 20.10.2026) – только отдельным окном:
        // встроенное листает хозяин.
        OperationPaging.Attach(this, () => DataContext is OperationBreakdownViewModel { ShowBack: true } vm
            ? new OperationPaging.State(vm.PrevOperationCommand, vm.CanGoPrev, vm.NextOperationCommand, vm.CanGoNext)
            : null);
    }

    private void OnWorkTimeShownChanged()
        => (DataContext as OperationBreakdownViewModel)?.RefreshWorkTimeColumn();
}
