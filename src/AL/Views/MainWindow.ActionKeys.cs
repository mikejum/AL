using System.Windows.Input;
using AL.ViewModels;

namespace AL.Views;

/// <summary>
/// ГОРЯЧИЕ КЛАВИШИ ДЕЙСТВИЙ ВНУТРИ ОКНА ВЫБОРА (решение пользователя, 07.10.2026): в «1. Объекты» и «2. Операции»
/// пункты списка кнопки пронумерованы, Ctrl+№ выбирает пункт (меняет отбор, не выполняет). Двузначные: Ctrl+1 (Ctrl+2), затем
/// вторая цифра, не отпуская Ctrl (Ctrl+2, 1 – двадцать первое). Ctrl+↓ – следующий пункт, Ctrl+↑ – предыдущий (притушенные
/// пропускаются, по кругу); в раскрываемом списке (отборы, единицы) клавиши остаются за ним.
/// CTRL И ALT ПОМЕНЯНЫ МЕСТАМИ (решение пользователя, 11.10.2026: «Ctrl удобнее»): прежде здесь был Alt, а Ctrl+№ вёл по пунктам
/// меню; теперь пункты меню – Alt+№ (MainWindow.OnWindowPreviewKeyDown). Ctrl+№ ИЗ ЛЮБОГО МЕСТА (11.10.2026) – переход в «1. Объекты»
/// на пункт с этим номером (по аналогии с Ctrl+Insert; окно незавершённого действия – с вопросом).
/// «1. ОБЪЕКТЫ» – ПУНКТЫ НОВОЙ КНОПКИ (решение пользователя, 28.10.2026): Ctrl+1…8 и Ctrl+↓/↑ – её список (ObjectMenuViewModel), прежней
/// кнопки (скрыта) – больше нет; «2. Операции» – прежний список.
/// </summary>
public partial class MainWindow
{
    private ActionHostViewModel? _actionKeyHost;
    private readonly DigitSequence _actionKeys = new();   // набор номера: первая цифра, автоповтор
    private System.Windows.Threading.DispatcherTimer? _actionKeyTimer;

    /// <summary>Нажатие Ctrl+цифра (Ctrl+↓/↑) в окне выбора действия; true – клавиша наша.</summary>
    private bool TryActionKey(KeyEventArgs e, MainViewModel vm)
    {
        if (Keyboard.Modifiers != ModifierKeys.Control)
        {
            return false;
        }

        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        if (key is Key.Up or Key.Down)
        {
            if (OperationChoiceKeys.TryRunIn(vm.Shell.IsModalActive ? ModalHost : PageHost,
                    key, Keyboard.Modifiers, e.OriginalSource as System.Windows.DependencyObject))
            {
                StopActionKeyWait();
                return true;
            }
            return TryActionStepKey(key == Key.Down ? 1 : -1, vm);
        }

        int digit;
        if (key is >= Key.D0 and <= Key.D9)
        {
            digit = key - Key.D0;
        }
        else if (key is >= Key.NumPad0 and <= Key.NumPad9)
        {
            digit = key - Key.NumPad0;   // с Ctrl ввода знака по коду нет – годится и дополнительная клавиатура
        }
        else
        {
            return false;
        }

        // Вторая цифра двузначного номера.
        if (_actionKeyHost is { } waiting)
        {
            var step = _actionKeys.Press(digit, e.IsRepeat, _ => false);
            if (step.Outcome == DigitOutcome.Jump)
            {
                StopActionKeyWait();
                if (!JumpToNumber(vm, waiting, step.Number))
                {
                    JumpToNumber(vm, waiting, step.Fallback);
                }
            }

            return true;   // автоповтор первой цифры – ждём дальше (DigitSequence)
        }

        // Автоповтор удержанной клавиши – не новое нажатие: пункт уже выбран (ошибка пользователя, 26.10.2026).
        if (e.IsRepeat)
        {
            return digit != 0;
        }

        if (digit == 0)
        {
            return false;
        }

        // В САМОМ ОКНЕ ВЫБОРА – его список («1. Объекты» либо «2. Операции»). ИЗ ЛЮБОГО ДРУГОГО МЕСТА (решение пользователя,
        // 11.10.2026, по аналогии с Ctrl+Insert) – переход в «1. Объекты» на пункт с этим номером; открыто окно незавершённого
        // действия – сперва вопрос «Операция не завершена. Выйти?».
        var inChooser = vm.SelectedContent?.Host is not null && !vm.Shell.IsModalActive;
        var host = inChooser ? vm.SelectedContent!.Host! : (vm.Nodes.Count > 0 ? (vm.Nodes[0] as OperationsViewModel)?.Objects : null);
        if (host is null)
        {
            return false;
        }

        if (!inChooser && vm.Shell.IsMenuBlocked)
        {
            // Сверху сообщение – не спрашиваем и не уходим (как у Ctrl+Insert): код, показавший его, продолжится после ответа.
            if (vm.Shell.OverlayContent is MessagePanel || e.IsRepeat)
            {
                return true;
            }

            if (!vm.Dialog.Confirm("Операция не завершена. Выйти?"))
            {
                return true;
            }

            vm.Shell.CloseAllModals();
            // Переход – отложенно: закрытие стопки окон лишь просит их циклы завершиться (см. Ctrl+Insert). Двузначного набора
            // после вопроса нет – Ctrl к этому времени обычно отпущен.
            Dispatcher.BeginInvoke(new Action(() => JumpToNumber(vm, host, digit)),
                System.Windows.Threading.DispatcherPriority.Background);
            return true;
        }

        CommitOpenEditor();

        if (_actionKeys.Press(digit, false, n => (host as ObjectChooserViewModel)?.ObjectMenu is null && host.HasNumbersFrom(n)).Outcome == DigitOutcome.Wait)
        {
            _actionKeyHost = host;
            _actionKeyTimer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(4) };
            _actionKeyTimer.Tick += (_, _) => FinishActionKeyWait();
            _actionKeyTimer.Start();
            return true;
        }

        JumpToNumber(vm, host, digit);
        return true;
    }

    /// <summary>
    /// Пункт списка кнопки по номеру; окно выбора не на экране – переход на него (выбор пункта, уже выбранного в окне выбора,
    /// сам не переходит). Притушенный пункт – false.
    /// </summary>
    private static bool JumpToNumber(MainViewModel vm, ActionHostViewModel host, int number)
    {
        // «1. ОБЪЕКТЫ» – ПУНКТЫ НОВОЙ КНОПКИ (решение пользователя, 28.10.2026; прежняя кнопка скрыта).
        if (!((host as ObjectChooserViewModel)?.ObjectMenu is { } menu ? menu.SelectShortcutNumber(number) : host.SelectNumber(number)))
        {
            return false;
        }

        if (!ReferenceEquals(vm.SelectedContent?.Host, host) || vm.Shell.IsModalActive)
        {
            vm.Navigate(host.Active);
        }

        return true;
    }

    /// <summary>Ctrl+↓/↑ в окне выбора действия – соседний пункт списка кнопки.</summary>
    private bool TryActionStepKey(int delta, MainViewModel vm)
    {
        if (vm.SelectedContent?.Host is not { } host || vm.Shell.IsModalActive)
        {
            return false;
        }

        // Раскрываемый список под курсором (отбор, единица, дата) – клавиши его.
        for (var d = Keyboard.FocusedElement as System.Windows.DependencyObject; d is not null;
             d = d is System.Windows.Media.Visual or System.Windows.Media.Media3D.Visual3D
                 ? System.Windows.Media.VisualTreeHelper.GetParent(d)
                 : System.Windows.LogicalTreeHelper.GetParent(d))
        {
            if (d is System.Windows.Controls.ComboBox or System.Windows.Controls.DatePicker)
            {
                return false;
            }
        }

        StopActionKeyWait();
        CommitOpenEditor();
        if ((host as ObjectChooserViewModel)?.ObjectMenu is { } menu)
        {
            menu.SelectStep(delta);   // «1. Объекты» – новая кнопка (28.10.2026)
        }
        else
        {
            host.SelectStep(delta);
        }
        return true;
    }

    /// <summary>Ctrl отпустили, пока ждали вторую цифру, – это первое действие.</summary>
    private void OnActionKeyUp(KeyEventArgs e)
    {
        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        if (_actionKeyHost is not null && key is Key.LeftCtrl or Key.RightCtrl)
        {
            FinishActionKeyWait();
        }
    }

    private void FinishActionKeyWait()
    {
        var host = _actionKeyHost;
        var first = _actionKeys.Finish();
        StopActionKeyWait();
        if (host is not null && first is int number && DataContext is MainViewModel vm)
        {
            JumpToNumber(vm, host, number);
        }
    }

    private void StopActionKeyWait()
    {
        _actionKeyHost = null;
        _actionKeys.Cancel();
        _actionKeyTimer?.Stop();
        _actionKeyTimer = null;
    }
}
