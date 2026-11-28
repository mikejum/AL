using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using AL.ViewModels;
using AL.Services;

namespace AL.Views;

/// <summary>
/// Встроенное окно «Разложить объект» (отмена плавки). Начальные объекты только для
/// просмотра; правятся лишь свойства фаз/операции. По «ОК» выполняется разложение.
/// </summary>
public partial class DecomposeOperationView : UserControl
{
    public DecomposeOperationView() => InitializeComponent();

    private bool _propColumnsBuilt;

    /// <summary>
    /// Достроить столбцы пользовательских свойств справочника (общий приём) после «Названия»:
    /// в «Было» — только просмотр, в «Стало» — редактируемы (доступность даёт
    /// <see cref="FieldEntry.IsReadOnly"/> строки). Одноразово на окно.
    /// </summary>
    private void OnDecomposeLoaded(object sender, RoutedEventArgs e)
    {
        if (_propColumnsBuilt || DataContext is not DecomposeOperationViewModel vm)
        {
            return;
        }

        _propColumnsBuilt = true;

        // Свойства объекта справочника — после «Названия».
        AddPropColumns(BeforeGrid, vm.CatalogPropertyColumns, "Название", "CatalogProps", readOnly: true);
        AddPropColumns(PartsGrid, vm.CatalogPropertyColumns, "Название", "CatalogProps", readOnly: false);
    }

    private static void AddPropColumns(DataGrid grid, IReadOnlyList<string> columns,
        string anchorHeader, string bindingRoot, bool readOnly)
    {
        if (columns.Count == 0)
        {
            return;
        }

        var anchorIndex = -1;
        for (var i = 0; i < grid.Columns.Count; i++)
        {
            var h = Lang.Ru(grid.Columns[i].Header as string);
            if (h == anchorHeader || (anchorHeader == "Номинал" && h == "Н"))
            {
                anchorIndex = i;
                break;
            }
        }

        var at = (anchorIndex < 0 ? grid.Columns.Count : anchorIndex + 1);
        var valueStyle = grid.TryFindResource("FieldValueCell") as Style;

        for (var i = 0; i < columns.Count; i++)
        {
            var column = new DataGridTextColumn
            {
                Header = Lang.Field(AL.Data.ObjectStorage.FieldCaption(columns[i])),
                Binding = new Binding($"{bindingRoot}[{i}].Value")
                {
                    Mode = readOnly ? BindingMode.OneWay : BindingMode.TwoWay,
                    UpdateSourceTrigger = UpdateSourceTrigger.LostFocus
                },
                IsReadOnly = readOnly,
                // ШИРИНУ ЗДЕСЬ НЕ ЗАДАЁМ: её поставит общее правило таблиц
                // (GridColumns.Uniform) — оно ловит и столбцы, достроенные кодом.
                ElementStyle = valueStyle
            };

            grid.Columns.Insert(at + i, column);
        }
    }

    /// <summary>При входе в правку — выделить весь текст ячейки.</summary>
    private void OnPreparingCellForEdit(object? sender, DataGridPreparingCellForEditEventArgs e)
    {
        if (e.EditingElement is TextBox tb)
        {
            tb.Focus();
            tb.SelectAll();
        }
    }

    private void OnOk(object sender, RoutedEventArgs e)
    {
        if (DataContext is not DecomposeOperationViewModel vm)
        {
            return;
        }

        PartsGrid.CommitEdit(DataGridEditingUnit.Row, true);
        PartsFormGrid.CommitEdit(DataGridEditingUnit.Row, true);
        FieldsGrid.CommitEdit(DataGridEditingUnit.Row, true);

        // Пометки прошлой неудачной попытки снимаем: иначе курсор вернулся бы на поле,
        // которое человек уже поправил.
        vm.ClearInvalid();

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
            return;
        }

        FocusInvalidRecord(vm.ShowInvalidRecord());
    }

    /// <summary>
    /// Вернуть курсор на ошибочное поле. В режиме ФОРМЫ окно сперва переключается на ту
    /// запись, где ошибка (в форме видна одна запись, и поля остальных на экране нет);
    /// таблица-форма при этом перепривязывается, поэтому курсор ставим следующим ходом —
    /// когда она перестроится.
    /// </summary>
    private void FocusInvalidRecord(bool recordSwitched)
    {
        if (!recordSwitched)
        {
            EditFlow.FocusInvalid(this);
            return;
        }

        Dispatcher.BeginInvoke(new System.Action(() => EditFlow.FocusInvalid(this)),
            System.Windows.Threading.DispatcherPriority.Background);
    }

    private void OnCancel(object sender, RoutedEventArgs e)
    {
        if (DataContext is DecomposeOperationViewModel vm)
        {
            vm.Shell.CloseModal(false);
        }
    }
}
