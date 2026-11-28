using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using AL.ViewModels;

namespace AL.Views;

/// <summary>
/// Tracks the last editable field in a form DataGrid. CurrentCell may be stale while an
/// editor (especially an editable ComboBox) owns keyboard focus, so navigation uses the
/// field that actually received focus rather than sampling the grid after a button click.
/// </summary>
internal sealed class FormFieldFocus
{
    private readonly DataGrid _grid;
    private FormFieldFocusKey? _last;

    public FormFieldFocus(DataGrid grid)
    {
        _grid = grid;
        _grid.CurrentCellChanged += OnCurrentCellChanged;
        _grid.AddHandler(Keyboard.PreviewGotKeyboardFocusEvent,
            new KeyboardFocusChangedEventHandler(OnPreviewGotKeyboardFocus), true);
    }

    public FormFieldFocusKey? Capture()
    {
        if (Keyboard.FocusedElement is DependencyObject focused)
        {
            // Пока фокус внутри таблицы, доверяем реальному элементу ввода. Если
            // навигационную кнопку уже нажали, сохраняем последнее поле из событий
            // фокуса; CurrentCell в этот момент может быть устаревшей.
            if (IsWithinGrid(focused))
            {
                RememberFrom(focused);
            }
        }

        if (_last is null && _grid.CurrentCell.Item is FieldEntry current)
        {
            Remember(current);
        }

        return _last;
    }

    private bool IsWithinGrid(DependencyObject node)
    {
        for (var current = node; current is not null; current = ParentOf(current))
        {
            if (ReferenceEquals(current, _grid))
            {
                return true;
            }
        }

        return false;
    }

    private void OnCurrentCellChanged(object? sender, EventArgs e)
    {
        if (_grid.CurrentCell.Item is FieldEntry field)
        {
            Remember(field);
        }
    }

    private void OnPreviewGotKeyboardFocus(object sender, KeyboardFocusChangedEventArgs e)
    {
        if (e.NewFocus is DependencyObject focused)
        {
            RememberFrom(focused);
        }
    }

    private void RememberFrom(DependencyObject node)
    {
        for (var current = node; current is not null && !ReferenceEquals(current, _grid); current = ParentOf(current))
        {
            if (current is FrameworkElement { DataContext: FieldEntry field })
            {
                Remember(field);
                return;
            }
        }
    }

    private void Remember(FieldEntry field)
    {
        if (field.IsReadOnly)
        {
            return;
        }

        var index = _grid.Items.IndexOf(field);
        if (index >= 0)
        {
            _last = new FormFieldFocusKey(field.Name, index);
        }
    }

    private static DependencyObject? ParentOf(DependencyObject node)
    {
        try
        {
            var parent = VisualTreeHelper.GetParent(node);
            if (parent is not null)
            {
                return parent;
            }
        }
        catch (InvalidOperationException)
        {
            // Content elements are not in the visual tree; try the logical parent below.
        }

        return LogicalTreeHelper.GetParent(node);
    }
}

internal readonly record struct FormFieldFocusKey(string Name, int Index)
{
    public static FieldEntry? Resolve(FormFieldFocusKey? key, IReadOnlyList<FieldEntry> fields)
    {
        if (key is { } saved)
        {
            var same = fields.FirstOrDefault(f => string.Equals(f.Name, saved.Name, StringComparison.OrdinalIgnoreCase)
                                                   && !f.IsReadOnly);
            if (same is not null)
            {
                return same;
            }

            if (saved.Index >= 0 && saved.Index < fields.Count && !fields[saved.Index].IsReadOnly)
            {
                return fields[saved.Index];
            }
        }

        return fields.FirstOrDefault(f => !f.IsReadOnly);
    }
}

internal static class FormGridEditorFocus
{
    /// <summary>Open the corresponding value editor and give keyboard focus to its real editor control.</summary>
    public static void Focus(DataGrid grid, FieldEntry field)
    {
        if (grid.Columns.Count == 0 || !grid.Items.Contains(field))
        {
            return;
        }

        var valueColumn = grid.Columns.Count > 1 ? grid.Columns[1] : grid.Columns[0];
        grid.SelectedItem = field;
        grid.CurrentCell = new DataGridCellInfo(field, valueColumn);
        grid.ScrollIntoView(field, valueColumn);
        grid.Focus();
        grid.BeginEdit();

        grid.Dispatcher.BeginInvoke(new Action(() => FocusEditor(grid, field, valueColumn)),
            System.Windows.Threading.DispatcherPriority.ApplicationIdle);
    }

    private static void FocusEditor(DataGrid grid, FieldEntry field, DataGridColumn column)
    {
        if (grid.ItemContainerGenerator.ContainerFromItem(field) is not DataGridRow row
            || column.GetCellContent(row) is not DependencyObject content)
        {
            return;
        }

        var editor = FindVisual<ComboBox>(content);
        if (editor is not null)
        {
            editor.Focus();
            if (editor.IsEditable)
            {
                var text = editor.Template?.FindName("PART_EditableTextBox", editor) as TextBox
                           ?? FindVisual<TextBox>(editor);
                if (text is not null)
                {
                    text.Focus();
                    Keyboard.Focus(text);
                    text.SelectAll();
                }
                else
                {
                    Keyboard.Focus(editor);
                }
            }
            else
            {
                Keyboard.Focus(editor);
            }

            return;
        }

        if (FindVisual<TextBox>(content) is { } box)
        {
            box.Focus();
            Keyboard.Focus(box);
            box.SelectAll();
        }
    }

    private static T? FindVisual<T>(DependencyObject root) where T : DependencyObject
    {
        if (root is T match)
        {
            return match;
        }

        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            if (FindVisual<T>(VisualTreeHelper.GetChild(root, i)) is { } found)
            {
                return found;
            }
        }

        return null;
    }
}
