using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using AL.Services;
using AL.ViewModels;

namespace AL.Views;

/// <summary>
/// Встроенное окно с ярлыками «Было»/«Стало»: в «Было» правятся числа (какую часть
/// объекта взять в операцию), в «Стало» — то, чем объект станет.
/// Обслуживает «Изменить объекты» и «Разобрать» — набор правимых полей задаёт
/// view-модель через <c>IsReadOnly</c> у полей строки, разметка одна.
/// </summary>
public partial class ModifyOperationView : UserControl
{
    private readonly FormFieldFocus _beforeFormFocus;
    private readonly FormFieldFocus _afterFormFocus;
    private int _rowNavigationTab;

    public ModifyOperationView()
    {
        InitializeComponent();
        _beforeFormFocus = new FormFieldFocus(BeforeFormGrid);
        _afterFormFocus = new FormFieldFocus(AfterFormGrid);

        // Сохранение активной ячейки формы перед сменой записи.
        Loaded += (_, _) =>
        {
            if (DataContext is ModifyOperationViewModel vm)
            {
                vm.CurrentRowChanging -= OnCurrentRowChanging;
                vm.CurrentRowChanging += OnCurrentRowChanging;
            }
        };

        Unloaded += (_, _) =>
        {
            if (DataContext is ModifyOperationViewModel vm)
            {
                vm.CurrentRowChanging -= OnCurrentRowChanging;
            }
        };
    }

    /// <summary>Сохранить активную ячейку формы перед переходом к следующему объекту.</summary>
    private void OnCurrentRowChanging()
    {
        if (DataContext is not ModifyOperationViewModel { RowsIsFormMode: true } vm)
        {
            return;
        }

        _rowNavigationTab = vm.ActiveTab == 0 ? 0 : 1;
        var grid = _rowNavigationTab == 0 ? BeforeFormGrid : AfterFormGrid;
        if (grid.Visibility != Visibility.Visible)
        {
            return;
        }

        var focus = (_rowNavigationTab == 0 ? _beforeFormFocus : _afterFormFocus).Capture();
        grid.CommitEdit(DataGridEditingUnit.Row, true);

        Dispatcher.BeginInvoke(new Action(() => RestoreRowNavigationFocus(vm, focus)),
            System.Windows.Threading.DispatcherPriority.ApplicationIdle);
    }

    private void RestoreRowNavigationFocus(ModifyOperationViewModel vm, FormFieldFocusKey? focus)
    {
        if (!vm.RowsIsFormMode)
        {
            return;
        }

        var grid = _rowNavigationTab == 0 ? BeforeFormGrid : AfterFormGrid;
        var fields = _rowNavigationTab == 0 ? vm.BeforeCurrent?.FormFields : vm.AfterCurrent?.FormFields;
        if (grid.Visibility != Visibility.Visible || fields is null || grid.Items.Count == 0)
        {
            return;
        }

        var target = FormFieldFocusKey.Resolve(focus, fields);
        if (target is null)
        {
            return;
        }

        FormGridEditorFocus.Focus(grid, target);
    }

    private bool _propColumnsBuilt;

    /// <summary>
    /// Достроить в таблицах «Было»/«Стало» столбцы пользовательских свойств справочника
    /// (общий приём) — после столбца «Название», перед числами. В «Было» — только просмотр,
    /// в «Стало» — редактируемы (доступность даёт <see cref="FieldEntry.IsReadOnly"/> строки).
    /// Одноразово на экземпляр окна. Если у окна свойств нет (пусто) — ничего не меняем.
    /// </summary>
    private void OnModifyLoaded(object sender, RoutedEventArgs e)
    {
        if (_propColumnsBuilt || DataContext is not IBeforeAfterOperation vm)
        {
            return;
        }

        _propColumnsBuilt = true;

        var columns = vm.CatalogPropertyColumns;
        if (columns.Count > 0)
        {
            AddPropColumns(BeforeGrid, columns, readOnly: true);
            AddPropColumns(AfterGrid, columns, readOnly: false);
        }

    }

    /// <summary>Вставить столбцы свойств после «Названия». Привязка — по индексу свойства в строке.</summary>
    private void AddPropColumns(DataGrid grid, IReadOnlyList<string> columns, bool readOnly)
    {
        var nameIndex = -1;
        for (var i = 0; i < grid.Columns.Count; i++)
        {
            if (Lang.Ru(grid.Columns[i].Header as string) == "Название")
            {
                nameIndex = i;
                break;
            }
        }

        var at = (nameIndex < 0 ? grid.Columns.Count : nameIndex + 1);
        var valueStyle = TryFindResource("FieldValueCell") as Style;

        for (var i = 0; i < columns.Count; i++)
        {
            // Ссылка принадлежит объекту: тот же редактор, что в режиме формы,
            // со списком субъектов и кнопкой открытия окна выбора.
            if (!readOnly && grid.Items.OfType<SplitPartRowViewModel>().FirstOrDefault()
                    ?.CatalogProps.ElementAtOrDefault(i)?.IsLinkChoice == true)
            {
                var presenter = new FrameworkElementFactory(typeof(ContentPresenter));
                presenter.SetBinding(ContentPresenter.ContentProperty, new Binding($"CatalogProps[{i}]"));
                presenter.SetValue(ContentPresenter.ContentTemplateProperty,
                    (DataTemplate)FindResource("FormIcon_LinkChoice"));
                var template = new DataTemplate { VisualTree = presenter };
                grid.Columns.Insert(at + i, new DataGridTemplateColumn
                {
                    Header = Lang.Field(AL.Data.ObjectStorage.FieldCaption(columns[i])),
                    CellTemplate = template,
                    CellEditingTemplate = template
                });
                continue;
            }

            var binding = new Binding($"CatalogProps[{i}].Value")
            {
                Mode = readOnly ? BindingMode.OneWay : BindingMode.TwoWay,
                UpdateSourceTrigger = UpdateSourceTrigger.LostFocus
            };

            var column = new DataGridTextColumn
            {
                Header = Lang.Field(AL.Data.ObjectStorage.FieldCaption(columns[i])),
                Binding = binding,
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
        // Окно общее для «Изменить» и «Разобрать» — работаем через общий договор.
        if (DataContext is not IBeforeAfterOperation vm)
        {
            return;
        }

        AfterGrid.CommitEdit(DataGridEditingUnit.Row, true);
        AfterFormGrid.CommitEdit(DataGridEditingUnit.Row, true);
        FieldsGrid.CommitEdit(DataGridEditingUnit.Row, true);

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
        if (DataContext is IBeforeAfterOperation vm)
        {
            vm.Shell.CloseModal(false);
        }
    }
}
