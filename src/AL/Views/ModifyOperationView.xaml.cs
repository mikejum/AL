using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media.Animation;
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
    public ModifyOperationView()
    {
        InitializeComponent();

        // Заголовок мигает при переключении «Изменить» ↔ «Создать плановые объекты
        // по образцу»: смена одного слова в длинной строке иначе проходит мимо взгляда.
        DataContextChanged += (_, e) =>
        {
            if (e.NewValue is ModifyOperationViewModel vm)
            {
                vm.HeaderChanged += BlinkHeader;
            }
        };

        // ПРОСЬБА МОДЕЛИ ВЕРНУТЬ КУРСОР НА ОШИБОЧНОЕ ЗНАЧЕНИЕ. Подписка по Loaded/Unloaded, а
        // не по DataContext: окно операции создаётся заново на каждый показ, а отписка по
        // смене контекста не случилась бы никогда (тот же приём, что в «Рабочем времени»).
        Loaded += (_, _) =>
        {
            if (DataContext is ModifyOperationViewModel vm)
            {
                vm.FocusInvalidRequested -= OnFocusInvalidRequested;
                vm.FocusInvalidRequested += OnFocusInvalidRequested;
            }
        };

        Unloaded += (_, _) =>
        {
            if (DataContext is ModifyOperationViewModel vm)
            {
                vm.FocusInvalidRequested -= OnFocusInvalidRequested;
            }
        };
    }

    /// <summary>
    /// Встать на помеченное ошибочным поле и выделить значение: ошибку показали в одном месте,
    /// и править её надо там же.
    /// </summary>
    private void OnFocusInvalidRequested() => EditFlow.FocusInvalid(this);

    private void BlinkHeader()
    {
        HeaderBlock?.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation
        {
            From = 0.15,
            To = 1,
            Duration = new Duration(System.TimeSpan.FromMilliseconds(180)),
            AutoReverse = true,
            RepeatBehavior = new RepeatBehavior(2),
            FillBehavior = FillBehavior.Stop
        });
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

        // Столбец «КОНТРАГЕНТ» — только в «Изменить» И ТОЛЬКО КОГДА СРЕДИ ОБЪЕКТОВ ЕСТЬ
        // ОБЯЗАТЕЛЬСТВО. Разметка окна общая: её делят «Изменить», «Разобрать» и «Расплавить»;
        // а у фактических объектов и плановых без контрагента поле пустое и запертое —
        // показывать такой столбец незачем.
        if (DataContext is not ModifyOperationViewModel { HasObligation: true })
        {
            HideCounterpartyColumn(BeforeGrid);
            HideCounterpartyColumn(AfterGrid);
        }
    }

    private static void HideCounterpartyColumn(DataGrid grid)
    {
        foreach (var c in grid.Columns)
        {
            if (Lang.Ru(c.Header as string) == "Контрагент")
            {
                c.Visibility = Visibility.Collapsed;
                return;
            }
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
            var binding = new Binding($"CatalogProps[{i}].Value")
            {
                Mode = readOnly ? BindingMode.OneWay : BindingMode.TwoWay,
                UpdateSourceTrigger = UpdateSourceTrigger.LostFocus
            };

            var column = new DataGridTextColumn
            {
                Header = columns[i],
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
        bool ok;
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
