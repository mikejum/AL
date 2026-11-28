using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;
using System.Windows.Input;
using AL.ViewModels;

namespace AL.Views;

/// <summary>
/// «Обмен», окно 3 — ручной ввод (открывается при пустом выборе объектов, указан только
/// контрагент). Пользователь вписывает названия и по одному числу — что отдаём и что получаем;
/// по «Обменяться» при будущей дате создаётся плановый обмен парами (−/+) у двух субъектов.
///
/// Курсор на ошибочное значение после сообщения ставит общий механизм (FieldFocusBehavior в
/// главном окне) по просьбе модели — окну для этого подключать ничего не нужно.
/// </summary>
public partial class ManualExchangeView : UserControl
{
    public ManualExchangeView()
    {
        InitializeComponent();
        // Сохранить вложенные LostFocus-привязки до удаления редактора ячейки.
        // При CommitEdit или прокрутке LostFocus может прийти уже после смены шаблона.
        foreach (var grid in new[] { GiveGrid, ReceiveGrid, GiveTable, ReceiveTable, GiveOpGrid, ReceiveOpGrid })
            grid.CellEditEnding += (_, e) =>
            {
                if (e.EditAction == DataGridEditAction.Commit) FlushEditors(e.EditingElement);
            };
    }

    private ManualExchangeViewModel? Vm => DataContext as ManualExchangeViewModel;

    private void OnObjectTabsLoaded(object sender, RoutedEventArgs e)
    {
        if (TemplateReplay.Pending is not null && Vm is { ShowEmptyBefore: true } vm && sender is TabControl tabs)
        {
            vm.OpenOnAfterTab();
            tabs.SetCurrentValue(TabControl.SelectedIndexProperty, vm.ObjectTabIndex);
        }
    }

    private void OnOk(object sender, RoutedEventArgs e)
    {
        var vm = Vm;
        if (vm is null)
        {
            return;
        }

        // Зафиксировать правку текущих ячеек перед чтением значений.
        // ⚠️ И ТАБЛИЦЫ ТОЖЕ: вид «Таблица» правит те же поля, и незафиксированная ячейка в нём
        // пропала бы так же, как в форме.
        CommitGrids();

        // КУРСОР ОЖИДАНИЯ НА ВРЕМЯ ЗАПИСИ. Операция идёт в базу одной транзакцией и на
        // большом хозяйстве занимает заметное время; без часов окно выглядит замершим, и
        // пользователь жмёт кнопку второй раз.
        // ШАБЛОН (решение пользователя, 22.10.2026): название занято – вопрос о перезаписи до записи; «Нет» – шаблон пропускается.
        var hasNextWindow = vm.ContinueExchange || (vm.ReceiveMenu && vm.Next != ReceiveNext.Receive);
        var template = hasNextWindow ? TemplateSaving.Pending.None : TemplateSaveBox.Begin(this);
        if (!template.CanProceed) return;

        bool ok;
        AL.Data.DbCounter.WriteStarts(GetType().Name);   // счётчик обращений к базе: ввод и запись – разными строками журнала
        using (AL.Services.UiBusy.Scope())
        {
            ok = vm.TryCommit();
        }

        if (ok)
        {
            // Снять шлюз ошибки поля до сообщения об извещении после успешной записи.
            AL.ViewModels.FieldErrorGate.Disarm();

            if (vm.DeferWrite)
            {
                vm.DeferredTemplate = template;
            }
            else
            {
                template.Complete();
            }

            // При прямой записи известить до закрытия окна, чтобы не показывать на миг
            // страницу объектов перед сообщением о записанном извещении.
            if (!vm.DeferWrite)
            {
                AL.Services.Exchange.DealFlow.SendNew();
            }

            vm.Shell.CloseModal(true);
        }
    }

    private void CommitGrids()
    {
        // Вложенный редактор шаблонной ячейки может передавать текст только по LostFocus.
        // Отправляем его до CommitEdit и до смены записи, пока привязка указывает на прежнее поле.
        FlushEditors(this);

        GiveTable?.CommitEdit(DataGridEditingUnit.Row, true);
        ReceiveTable?.CommitEdit(DataGridEditingUnit.Row, true);
        GiveGrid?.CommitEdit(DataGridEditingUnit.Row, true);
        ReceiveGrid?.CommitEdit(DataGridEditingUnit.Row, true);
        GiveOpGrid?.CommitEdit(DataGridEditingUnit.Row, true);
        ReceiveOpGrid?.CommitEdit(DataGridEditingUnit.Row, true);
    }

    private static void FlushEditors(DependencyObject root)
    {
        var pending = new List<BindingExpression>();
        CollectEditors(root, pending);
        foreach (var binding in pending)
            if (binding.DataItem is FieldEntry { IsReadOnly: false }) binding.UpdateSource();
    }
    private static void CollectEditors(DependencyObject parent, List<BindingExpression> pending)
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
        {
            var child = VisualTreeHelper.GetChild(parent, i);
            CollectEditors(child, pending);
            if (child is not FrameworkElement { IsVisible: true, DataContext: FieldEntry { IsReadOnly: false } }) continue;
            var binding = child switch
            {
                TextBox text => text.GetBindingExpression(TextBox.TextProperty),
                ComboBox { IsEditable: true } combo => combo.GetBindingExpression(ComboBox.TextProperty),
                _ => null
            };
            if (binding?.ParentBinding.Path?.Path is "Value" or "DisplayValue" or "TimeValue") pending.Add(binding);
        }
    }

    private void OnCancel(object sender, RoutedEventArgs e)
    {
        CommitGrids();

        Vm?.Shell.CloseModal(false);
    }

    /// <summary>Список кнопки получения из «Добавить» (27.10.2026): выбор меняет надпись и действие, не выполняет.</summary>
    private void OnNextList(object sender, RoutedEventArgs e)
    {
        if (Vm is not { } vm)
        {
            return;
        }

        EditFlow.CommitAllEdits(this);
        var menu = new ContextMenu
        {
            Style = Application.Current?.TryFindResource("PlainContextMenu") as Style,
            PlacementTarget = OkButton,
            Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom,
            MinWidth = OkButton.ActualWidth + NextArrow.ActualWidth
        };
        var itemStyle = Application.Current?.TryFindResource("PlainMenuItem") as Style;
        foreach (var (kind, text) in vm.ActionChoices)
        {
            var item = new MenuItem
            {
                Header = AL.Services.Lang.T(text),
                Style = itemStyle,
                FontWeight = kind == vm.Next ? FontWeights.Bold : FontWeights.Normal
            };
            var k = kind;
            item.Click += (_, _) => vm.Next = k;
            menu.Items.Add(item);
        }

        menu.IsOpen = true;
    }

    /// <summary>«+» – счётчик записей мигает (решение пользователя, 09.10.2026; образец – счётчик записей «Добавить»).</summary>
    private void OnAddRecordBlink(object sender, RoutedEventArgs e)
    {
        CommitGrids();
        if (TryFindResource("ObjectCountBlink") is System.Windows.Media.Animation.Storyboard blink)
        {
            blink.Begin(RecordCountBorder);
        }
    }

    private void OnRecordNavigation(object sender, RoutedEventArgs e) => CommitGrids();

    /// <summary>Поле под курсором формы — модели, чтобы при листании курсор шёл за записью.</summary>
    private void OnFormCellChanged(object? sender, EventArgs e)
    {
        if (Vm is { } vm && sender is DataGrid grid)
        {
            vm.FocusedFieldName = grid.CurrentCell.Item is FieldEntry { IsReadOnly: false } f ? f.Name : null;
        }
    }

    /// <summary>
    /// Ins — добавить объект, как плюсик (решение пользователя; в «Добавить» так же). Ловится
    /// туннелем на всём окне, поэтому работает и из ячейки таблицы; в правке ячейки Ins ничего
    /// осмысленного не делает, так что перехват безопасен. Автоповтор пропускаем.
    /// </summary>
    private void OnPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (TryAddRecord(e.Key, Keyboard.Modifiers, e.IsRepeat)) e.Handled = true;
    }

    // Один обработчик для клавиатурного события и проверки с явно заданными модификаторами.
    // Автотест не должен зависеть от клавиш, нажатых пользователем в другом приложении.
    public bool TryAddRecord(Key key, ModifierKeys modifiers, bool repeat = false)
    {
        if (key != Key.Insert || modifiers != ModifierKeys.None || repeat || Vm is not { } vm)
        {
            return false;
        }

        if (!vm.AddRecordCommand.CanExecute(null))
        {
            return false;
        }

        // Цена правится с LostFocus: сохранить редактор до смены набора полей формы.
        CommitGrids();
        vm.AddRecordCommand.Execute(null);
        return true;
    }
}
