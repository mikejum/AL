using System.Windows;
using System.Windows.Controls;
using AL.ViewModels;

namespace AL.Views;

/// <summary>Окно «Выполнить работу» (08.10.2026): «Орудия» → «Предметы»; разметка – по образцу «Выплаты зарплаты».</summary>
public partial class DoWorkOperationView : UserControl
{
    public DoWorkOperationView()
    {
        InitializeComponent();

        // ОРУДИЯ И ПРЕДМЕТЫ – РАЗНЫМИ БЛЕДНЫМИ ЦВЕТАМИ (решение пользователя, 18.10.2026): и в таблицах «Было»/«Станет», и в форме
        // (по текущему объекту). Фон – самой строке, напрямую: стили механизма ввода фона ячеек не задают (выделение прозрачное), так что
        // текст и зелёная обводка правимых ячеек остаются видны.
        BeforeGrid.LoadingRow += (_, e) => Paint(e.Row, e.Row.Item);
        AfterGrid.LoadingRow += (_, e) => Paint(e.Row, e.Row.Item);
        BeforeFormGrid.LoadingRow += (_, e) => Paint(e.Row, (DataContext as DoWorkOperationViewModel)?.Browse.Before.Current);
        AfterFormGrid.LoadingRow += (_, e) => Paint(e.Row, (DataContext as DoWorkOperationViewModel)?.Browse.After.Current);

        // Свойства объекта (место хранения – первым) – столбцами и в таблицах, как в прочих окнах действий (21.10.2026; прежде – только в форме).
        Loaded += (_, _) =>
        {
            if (DataContext is DoWorkOperationViewModel vm)
            {
                CatalogPropColumns.Insert(BeforeGrid, vm.CatalogPropertyColumns);
                CatalogPropColumns.Insert(AfterGrid, vm.CatalogPropertyColumns);
            }
        };
    }

    /// <summary>Бледно-голубой – орудие, бледно-персиковый – предмет (цвета подобраны так, чтобы не спорить с зелёной обводкой).</summary>
    public static readonly System.Windows.Media.Brush ToolBrush = Frozen("#E6F0FB"), TargetBrush = Frozen("#FDEEE2");

    private static System.Windows.Media.Brush Frozen(string color)
    {
        var b = (System.Windows.Media.Brush)new System.Windows.Media.BrushConverter().ConvertFromString(color)!;
        b.Freeze();
        return b;
    }

    private void Paint(DataGridRow row, object? item)
    {
        if ((DataContext as DoWorkOperationViewModel)?.IsToolRow(item) is { } tool)
        {
            row.Background = tool ? ToolBrush : TargetBrush;
        }
        else
        {
            row.ClearValue(BackgroundProperty);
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
        if (DataContext is not IBeforeAfterOperation vm)
        {
            return;
        }

        // Правка доводится до конца ПЕРЕД записью – иначе набранное не успело бы в привязку.
        BeforeGrid.CommitEdit(DataGridEditingUnit.Row, true);
        BeforeFormGrid.CommitEdit(DataGridEditingUnit.Row, true);
        FieldsGrid.CommitEdit(DataGridEditingUnit.Row, true);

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
