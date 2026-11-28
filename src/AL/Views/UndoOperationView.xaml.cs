using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using AL.ViewModels;

namespace AL.Views;

/// <summary>Окно операции «Отменить»: детализация справочно, свойства отмены — на правку.</summary>
public partial class UndoOperationView : UserControl
{
    public UndoOperationView() => InitializeComponent();

    private UndoOperationViewModel? Vm => DataContext as UndoOperationViewModel;

    /// <summary>
    /// При открытии курсор — в первое РЕДАКТИРУЕМОЕ поле третьей таблицы («Операция отмены»);
    /// вторая таблица (Было/Станет) справочная, там правки нет.
    /// </summary>
    private void OnUndoLoaded(object sender, RoutedEventArgs e)
    {
        // Высота нижних ярлыков, посчитанная до пересборки представления (см. ниже).
        _lowerNeed = Vm?.LowerTabsHeight ?? 0d;
        ApplyLowerTabsHeight();

        Dispatcher.BeginInvoke(new Action(() =>
        {
            // Окно могли уже закрыть («Назад») до отложенного вызова. А после сообщения об
            // ошибке курсор ставит общий механизм (FieldFocus) — своим здесь лишь помешали бы.
            if (!CorrectionGrid.IsLoaded || CorrectionGrid.Items.Count == 0 || FieldFocus.Pending)
            {
                return;
            }

            var valueColumn = CorrectionGrid.Columns.Count > 1
                ? CorrectionGrid.Columns[1]
                : CorrectionGrid.Columns[0];

            // Курсор — на первое РЕДАКТИРУЕМОЕ поле (первые строки — даты, только чтение).
            var first = CorrectionGrid.Items.OfType<FieldEntry>().FirstOrDefault(f => !f.IsReadOnly)
                        ?? CorrectionGrid.Items[0];

            CorrectionGrid.SelectedItem = first;
            CorrectionGrid.CurrentCell = new DataGridCellInfo(first, valueColumn);
            CorrectionGrid.ScrollIntoView(first);
            CorrectionGrid.Focus();
            CorrectionGrid.BeginEdit();
        }), DispatcherPriority.Background);
    }

    /// <summary>Расчётная высота нижних ярлыков — наибольшая из увиденных (см. ниже).</summary>
    private double _lowerNeed;

    /// <summary>
    /// ВЫСОТА НИЖНИХ ЯРЛЫКОВ — ПО НАИБОЛЬШЕМУ ИЗ ДВУХ, РАСЧЁТНАЯ (требование пользователя).
    ///
    /// На ярлыке «Было» строки есть, на «Станет» их не бывает вовсе. Пока высота бралась по
    /// содержимому, таблица дёргалась при каждом переключении; постоянная же высота отнимала
    /// место у детализации, когда строк мало.
    ///
    /// Считаем так: запоминаем НАИБОЛЬШУЮ высоту, которую ярлыки когда-либо набирали по своему
    /// содержимому, и держим её снизу (MinHeight). Побеждает, разумеется, «Было»: «Станет» в
    /// этом окне пуст всегда (AfterFields только очищается). Пустой ярлык получает ту же
    /// высоту, а таблица внутри натянута донизу (VerticalAlignment=Stretch).
    ///
    /// ЯРЛЫК НЕ ВЫБИРАЕМ: мерить только первый нельзя. Окно-оверлей ПЕРЕСОЗДАЁТСЯ при показе
    /// любого сообщения и помощи, а номер ярлыка живёт во view-модели и переживает пересборку:
    /// вернувшись на «Станет», представление получило бы нулевую высоту и больше её не набрало.
    /// Раз берётся наибольшее, лишним замер пустого ярлыка не будет.
    ///
    /// РАСЧЁТ ЖИВЁТ ВО VIEW-МОДЕЛИ (LowerTabsHeight) — по той же причине: пересборка
    /// представления не должна стоить пользователю скачка высоты.
    ///
    /// Присваивание MinHeight вызывает новый проход раскладки и это же событие ещё раз, но
    /// назначенная высота никогда не больше уже запомненной, поэтому счёт сходится и не растёт.
    /// </summary>
    private void OnLowerTabsSizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (LowerTabs is null)
        {
            return;
        }

        var seen = LowerTabs.ActualHeight;
        if (seen > _lowerNeed + 0.5)
        {
            _lowerNeed = seen;
            if (Vm is { } vm)
            {
                vm.LowerTabsHeight = _lowerNeed;
            }
        }

        ApplyLowerTabsHeight();
    }

    /// <summary>
    /// Ставит запомненную высоту, не выходя за пределы: заданный в разметке (MaxHeight) и долю
    /// окна. Доля нужна на невысоком окне: ярлыки стоят в DockPanel снизу и меряются раньше
    /// детализации, поэтому без этого предела съели бы её место целиком.
    /// </summary>
    private void ApplyLowerTabsHeight()
    {
        if (LowerTabs is null || !double.IsNaN(LowerTabs.Height) || _lowerNeed <= 0 || ActualHeight <= 0)
        {
            return;
        }

        var want = Math.Min(_lowerNeed, Math.Min(LowerTabs.MaxHeight, ActualHeight * 0.45));
        if (Math.Abs(LowerTabs.MinHeight - want) > 0.5)
        {
            LowerTabs.MinHeight = want;
        }
    }

    /// <summary>Окно изменило высоту — пересчитываем долю (см. ApplyLowerTabsHeight).</summary>
    private void OnUndoSizeChanged(object sender, SizeChangedEventArgs e) => ApplyLowerTabsHeight();

    private void OnOk(object sender, RoutedEventArgs e)
    {
        var vm = Vm;
        if (vm is null)
        {
            return;
        }

        // Зафиксировать правку ячейки, если курсор остался в ней.
        CorrectionGrid?.CommitEdit(DataGridEditingUnit.Row, true);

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
        else
        {
            EditFlow.FocusInvalid(this);
        }
    }

    private void OnCancel(object sender, RoutedEventArgs e)
    {
        // Снять правку ДО закрытия: иначе таблица, оставшаяся в правке, роняет
        // «диспетчер приостановлён» при разборе окна. Отмена — не фиксируем.
        try
        {
            CorrectionGrid?.CancelEdit(DataGridEditingUnit.Row);
        }
        catch (InvalidOperationException)
        {
            // Уже в процессе закрытия — не мешаем.
        }

        Vm?.Shell.CloseModal(false);
    }
}
