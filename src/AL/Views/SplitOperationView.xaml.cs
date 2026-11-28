using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using AL.Data;
using AL.ViewModels;
using AL.Services;

namespace AL.Views;

/// <summary>
/// Встроенное окно «Разрезать объект» с ярлыками «Было»/«Стало». По «ОК» выполняется
/// разделение (через <see cref="SplitOperationViewModel"/>). Числовые поля частей правятся
/// по LostFocus, поэтому пересчёт баланса срабатывает при уходе из ячейки.
/// </summary>
public partial class SplitOperationView : UserControl
{
    public SplitOperationView() => InitializeComponent();

    private bool _propColumnsBuilt;
    private FormFieldFocus? _partFormFocus;

    /// <summary>
    /// Достроить в таблице частей столбцы пользовательских свойств справочника (общий приём)
    /// — после «Названия», перед числами. Редактируемы (доступность даёт <see cref="FieldEntry.IsReadOnly"/>
    /// строки: у нового имени — правка, у существующего — просмотр). Одноразово на окно.
    /// </summary>
    private void OnSplitLoaded(object sender, RoutedEventArgs e)
    {
        if (DataContext is not SplitOperationViewModel vm)
        {
            return;
        }

        // Подписка ПЕРЕД проверкой «столбцы уже построены»: окно-оверлей пересоздаётся при
        // показе сообщения, и подписаться надо каждый раз. Снимаем прежнюю: иначе после
        // второго показа одно мигание шло бы дважды.
        vm.Recalculated -= OnPartsRecalculated;
        vm.Recalculated += OnPartsRecalculated;
        vm.PartCurrentChanging -= OnPartCurrentChanging;
        vm.PartCurrentChanging += OnPartCurrentChanging;
        _partFormFocus ??= new FormFieldFocus(PartsFormGrid);
        Unloaded -= OnSplitUnloaded;
        Unloaded += OnSplitUnloaded;

        if (_propColumnsBuilt)
        {
            return;
        }

        _propColumnsBuilt = true;

        var valueStyle = TryFindResource("FieldValueCell") as Style;

        // Свойства объекта справочника — столбцы после «Названия».
        InsertPropColumns(vm.CatalogPropertyColumns, "Название", "CatalogProps", valueStyle);
    }

    private void OnSplitUnloaded(object sender, RoutedEventArgs e)
    {
        if (DataContext is SplitOperationViewModel vm)
        {
            vm.Recalculated -= OnPartsRecalculated;
            vm.PartCurrentChanging -= OnPartCurrentChanging;
        }
    }

    private void OnPartCurrentChanging()
    {
        if (DataContext is not SplitOperationViewModel { PartsIsFormMode: true } vm
            || PartsFormGrid.Visibility != Visibility.Visible)
        {
            return;
        }

        var focus = _partFormFocus?.Capture();
        PartsFormGrid.CommitEdit(DataGridEditingUnit.Row, true);
        Dispatcher.BeginInvoke(new Action(() => RestorePartNavigationFocus(vm, focus)),
            System.Windows.Threading.DispatcherPriority.ApplicationIdle);
    }

    private void RestorePartNavigationFocus(SplitOperationViewModel vm, FormFieldFocusKey? focus)
    {
        if (!vm.PartsIsFormMode || PartsFormGrid.Visibility != Visibility.Visible
            || vm.PartCurrent is not { } current || PartsFormGrid.Items.Count == 0)
        {
            return;
        }

        var target = FormFieldFocusKey.Resolve(focus, current.FormFields);
        if (target is null)
        {
            return;
        }

        FormGridEditorFocus.Focus(PartsFormGrid, target);
    }

    /// <summary>
    /// СИСТЕМА ПЕРЕСЧИТАЛА ЯЧЕЙКИ — мигаем ими. Пересчёт «плавающей» части идёт по уходу из
    /// правившейся ячейки и прежде проходил незамеченным: число менялось молча (замечено
    /// пользователем).
    ///
    /// ТОЛЬКО В РЕЖИМЕ ТАБЛИЦЫ. В режиме формы на экране одна часть, и пересчитанной среди
    /// показанных полей может не быть вовсе — мигать было бы нечем.
    ///
    /// СТОЛБЕЦ ИЩЕМ ПО ПРИВЯЗКЕ, А НЕ ПО НОМЕРУ: перед числами вставляются столбцы свойств
    /// справочника (их число зависит от базы), и записанный номер указывал бы на чужой столбец.
    /// </summary>
    private void OnPartsRecalculated(IReadOnlyList<(int Part, string Field)> cells)
    {
        if (DataContext is not SplitOperationViewModel vm)
        {
            return;
        }

        foreach (var (index, field) in cells)
        {
            if (index < 0 || index >= vm.Parts.Count)
            {
                continue;
            }

            var part = vm.Parts[index];
            // Имя поля — по перечню измерителей (этап 3, 27.09.2026): «QtyField», «VolumeField» и т. д.
            // Новый интерфейс величин (05.10.2026): пересчитано «Число» части.
            var entry = field == nameof(SplitPartRowViewModel.UnitNumberField) && part.UnitNumberField is { } number
                ? number
                : part.FieldOf(SplitPartRowViewModel.MeasureOfFieldName(field) ?? Measures.Sum);

            // ФОРМА: на экране одна часть. Пересчитали не её — мигать нечем (человек увидит
            // число, когда до этой части долистает); её саму мигаем строкой формы.
            if (vm.PartsIsFormMode)
            {
                if (ReferenceEquals(part, vm.PartCurrent))
                {
                    FlashRow(PartsFormGrid, entry, ValueColumnOf(PartsFormGrid));
                }

                continue;
            }

            // ТАБЛИЦА: строку ищем ПО САМОЙ ЧАСТИ, а не по её номеру в списке. Таблицу можно
            // отсортировать щелчком по заголовку, и тогда номер в списке и номер строки на
            // экране – разные вещи: мигало бы у чужой части.
            FlashRow(PartsGrid, part, FindColumn(field));
        }
    }

    /// <summary>Мигнуть ячейкой: строка ищется по своему предмету, столбец задан.</summary>
    private static void FlashRow(DataGrid grid, object item, DataGridColumn? column)
    {
        if (column is null
            || grid.ItemContainerGenerator.ContainerFromItem(item) is not DataGridRow row)
        {
            return;
        }

        if (CellOf(column.GetCellContent(row)) is DataGridCell cell)
        {
            FlashEffects.PulseCell(cell);
        }
    }

    /// <summary>Столбец «Значение» таблицы-формы (второй; первый – имя поля).</summary>
    private static DataGridColumn? ValueColumnOf(DataGrid grid)
        => grid.Columns.Count > 1 ? grid.Columns[1] : null;

    /// <summary>Ячейка, в которой сидит содержимое столбца. Обычно она же и родитель, но
    /// разметка столбца может завести обёртку — тогда идём вверх по дереву.</summary>
    private static DataGridCell? CellOf(FrameworkElement? content)
    {
        if (content is null)
        {
            return null;
        }

        if (content.Parent is DataGridCell direct)
        {
            return direct;
        }

        System.Windows.DependencyObject? at = content;
        while (at is not null and not DataGridCell)
        {
            at = System.Windows.Media.VisualTreeHelper.GetParent(at);
        }

        return at as DataGridCell;
    }

    /// <summary>Столбец таблицы частей, привязанный к полю строки («QtyField» и т. п.).</summary>
    private DataGridColumn? FindColumn(string field)
    {
        var path = field + ".Value";
        foreach (var column in PartsGrid.Columns)
        {
            if (column is DataGridTextColumn text
                && text.Binding is Binding binding
                && binding.Path?.Path is string p
                && p.StartsWith(path, System.StringComparison.Ordinal))
            {
                return column;
            }
        }

        return null;
    }

    /// <summary>Вставить столбцы значений (по индексу в строке) после столбца-якоря.</summary>
    private void InsertPropColumns(IReadOnlyList<string> columns, string anchorHeader, string bindingRoot, Style? valueStyle)
    {
        if (columns.Count == 0)
        {
            return;
        }

        var anchorIndex = -1;
        for (var i = 0; i < PartsGrid.Columns.Count; i++)
        {
            if (Lang.Ru(PartsGrid.Columns[i].Header as string) == anchorHeader
                || (anchorHeader == "Номинал" && Lang.Ru(PartsGrid.Columns[i].Header as string) == "Н"))
            {
                anchorIndex = i;
                break;
            }
        }

        var at = (anchorIndex < 0 ? PartsGrid.Columns.Count : anchorIndex + 1);

        for (var i = 0; i < columns.Count; i++)
        {
            var column = new DataGridTextColumn
            {
                Header = Lang.Field(AL.Data.ObjectStorage.FieldCaption(columns[i])),
                Binding = new Binding($"{bindingRoot}[{i}].Value")
                {
                    Mode = BindingMode.TwoWay,
                    UpdateSourceTrigger = UpdateSourceTrigger.LostFocus
                },
                Width = DataGridLength.Auto,
                MinWidth = 80,
                ElementStyle = valueStyle
            };

            PartsGrid.Columns.Insert(at + i, column);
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

    /// <summary>
    /// Кнопка «+»: добавить часть и СРАЗУ навести на неё фокус в режиме правки названия
    /// (в таблице — открыть ячейку «Название» на редактирование; в форме — новая часть
    /// становится текущей, поле названия получает фокус). Единый приём для добавления строк.
    /// </summary>
    private void OnAddPart(object sender, RoutedEventArgs e)
    {
        if (DataContext is not SplitOperationViewModel vm)
        {
            return;
        }

        if (vm.AddPartCommand.CanExecute(null))
        {
            vm.AddPartCommand.Execute(null);
            // Счётчик частей мигает (решение пользователя, 09.10.2026; образец – счётчик записей «Добавить»).
            if (TryFindResource("ObjectCountBlink") is System.Windows.Media.Animation.Storyboard blink)
            {
                blink.Begin(PartCountBorder);
            }
        }

        // Разметка перестраивается после добавления — фокус ставим следующим тактом.
        Dispatcher.BeginInvoke(new System.Action(() =>
        {
            if (vm.Parts.Count == 0)
            {
                return;
            }

            var last = vm.Parts[vm.Parts.Count - 1];

            if (vm.PartsIsTableMode)
            {
                var nameCol = FindColumn(PartsGrid, "Название");
                if (nameCol is null)
                {
                    return;
                }

                PartsGrid.SelectedItem = last;
                PartsGrid.ScrollIntoView(last);
                PartsGrid.CurrentCell = new DataGridCellInfo(last, nameCol);
                PartsGrid.BeginEdit();
            }
            else
            {
                // Форма показывает текущую часть (её только что выставил AddPart). Ставим
                // фокус на первую редактируемую ячейку значения.
                PartsFormGrid.Focus();
            }
        }), System.Windows.Threading.DispatcherPriority.Background);
    }

    /// <summary>Найти столбец таблицы по заголовку.</summary>
    private static DataGridColumn? FindColumn(DataGrid grid, string header)
    {
        foreach (var col in grid.Columns)
        {
            if (Lang.Ru(col.Header as string) == header)
            {
                return col;
            }
        }

        return null;
    }

    /// <summary>
    /// ДО потери фокуса ячейки (нажатие мышью на кнопку тунеллирует Preview раньше, чем
    /// уходит фокус) включаем режим сохранения: тогда откат неверного значения по
    /// LostFocus-привязке не срабатывает — значение остаётся и помечается ошибочным.
    /// </summary>
    private void OnOkPreview(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        if (DataContext is SplitOperationViewModel vm)
        {
            vm.BeginSaveCommit();
        }
    }

    private void OnOk(object sender, RoutedEventArgs e)
    {
        if (DataContext is not SplitOperationViewModel vm)
        {
            return;
        }

        // Режим сохранения (неоткатываемый ввод) уже включён в OnOkPreview — до потери
        // фокуса ячейки. Здесь лишь подстраховываемся (идемпотентно) на случай клавиатуры.
        vm.BeginSaveCommit();
        PartsGrid.CommitEdit(DataGridEditingUnit.Row, true);
        PartsFormGrid.CommitEdit(DataGridEditingUnit.Row, true);
        FieldsGrid.CommitEdit(DataGridEditingUnit.Row, true);

        if (vm.FinishSaveCommit())
        {
            // Неверный ввод — не сохраняем (сообщение показано); курсор на ошибочную ячейку
            // вернёт общий механизм при перезагрузке окна, плюс попытка на текущем окне.
            //
            // В РЕЖИМЕ ФОРМЫ СНАЧАЛА ПОКАЗЫВАЕМ САМУ ЗАПИСЬ: там на экране одна часть, и поля
            // остальных общему механизму просто не видны. Таблица-форма при этом
            // перепривязывается — курсор ставим следующим ходом, когда она перестроится.
            if (vm.ShowInvalidRecord())
            {
                Dispatcher.BeginInvoke(new System.Action(() => EditFlow.FocusInvalid(this)),
                    System.Windows.Threading.DispatcherPriority.Background);
            }
            else
            {
                EditFlow.FocusInvalid(this);
            }

            return;
        }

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
        else
        {
            // Общий механизм: вернуть курсор на ошибочное значение и выделить его.
            EditFlow.FocusInvalid(this);
        }
    }

    private void OnCancel(object sender, RoutedEventArgs e)
    {
        if (DataContext is SplitOperationViewModel vm)
        {
            vm.Shell.CloseModal(false);
        }
    }
}
