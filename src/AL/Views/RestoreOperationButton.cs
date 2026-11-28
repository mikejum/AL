using System.Collections;
using System.Collections.Specialized;
using System.ComponentModel;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using AL.ViewModels;

namespace AL.Views;

/// <summary>Снимок данных редактора после заполнения полей при открытии.</summary>
public sealed class RestoreOperationButton : Button
{
    private readonly List<FieldState> _fields = new();
    private readonly List<RowState> _rows = new();
    private readonly HashSet<object> _visited = new(ReferenceEqualityComparer.Instance);
    private UserControl? _editor;
    private Panel? _footer;
    private INotifyPropertyChanged? _model;
    private bool _initialMix;
    private FieldState[] _mergeFields = Array.Empty<FieldState>();
    private FieldState[] _mergeOperationFields = Array.Empty<FieldState>();
    private readonly HashSet<FieldEntry> _rebuiltFields = new();
    private TemplateSaveBox? _template;
    private string? _templateName;
    private TextBox? _pending;
    private bool _captured;
    private bool _refreshQueued;
    private sealed record DraftState(FieldState[] Fields, RowState[] Rows, string? TemplateName);
    private readonly Dictionary<object, DraftState> _drafts = new(ReferenceEqualityComparer.Instance);

    public RestoreOperationButton()
    {
        IsEnabled = false;
        Loaded += OnLoaded;
        Unloaded += OnUnloaded;
        Click += OnRestore;
        DataContextChanged += (_, e) =>
        {
            if (!IsLoaded || e.NewValue is not IGiveWindow { GiveSwitch.Draft: not null }) return;
            if (_captured && e.OldValue is not null)
                _drafts[e.OldValue] = new DraftState(_fields.ToArray(), _rows.ToArray(), _templateName);
            Subscribe(false);
            _fields.Clear();
            _rows.Clear();
            _visited.Clear();
            _pending = null;
            _model = e.NewValue as INotifyPropertyChanged;
            _captured = _drafts.TryGetValue(e.NewValue, out var saved);
            if (saved is not null)
            {
                _fields.AddRange(saved.Fields);
                _rows.AddRange(saved.Rows);
                _templateName = saved.TemplateName;
                Subscribe(true);
            }
            QueueRefresh();
        };
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        if (Visibility == Visibility.Collapsed)
            return;

        for (var parent = VisualTreeHelper.GetParent(this); parent is not null; parent = VisualTreeHelper.GetParent(parent))
        {
            if (parent is UserControl editor)
            {
                _editor = editor;
                break;
            }
        }

        if (_editor is null)
            return;

        _editor.AddHandler(TextBox.TextChangedEvent, new TextChangedEventHandler(OnTextChanged), true);
        _editor.AddHandler(LostKeyboardFocusEvent, new KeyboardFocusChangedEventHandler(OnLostFocus), true);
        _footer = Parent as Panel;
        if (_footer is not null)
            _footer.PreviewKeyDown += OnFooterKeyDown;

        if (_captured)
            Subscribe(true);
        QueueRefresh();
    }

    private void OnUnloaded(object sender, RoutedEventArgs e)
    {
        _editor?.RemoveHandler(TextBox.TextChangedEvent, new TextChangedEventHandler(OnTextChanged));
        _editor?.RemoveHandler(LostKeyboardFocusEvent, new KeyboardFocusChangedEventHandler(OnLostFocus));
        if (_footer is not null)
            _footer.PreviewKeyDown -= OnFooterKeyDown;
        _footer = null;
        _pending = null;
        Subscribe(false);
        foreach (var field in _rebuiltFields)
            field.PropertyChanged -= OnFieldChanged;
        _rebuiltFields.Clear();
    }

    private void Capture()
    {
        if (_editor is TabbedAddPanel add)
        {
            CaptureRows(add.EditableRecords);
            CaptureFields(add.EditableOperationFields);
        }
        else if (_editor?.DataContext is { } model)
        {
            _model = model as INotifyPropertyChanged;
            var lists = model switch
            {
                ActualizeOperationViewModel actualize => actualize.RestoreLists,
                ModifyOperationViewModel modify => modify.RestoreLists,
                ManualExchangeViewModel exchange => exchange.RestoreLists,
                _ => Array.Empty<IList>(),
            };
            foreach (var list in lists)
                CaptureRows(list);

            CaptureNode(model);
            if (model is MergeOperationViewModel { CanSwitchMode: true } merge)
            {
                _initialMix = merge.IsMix;
                _mergeFields = _fields.Where(state => merge.Fields.Contains(state.Field)).ToArray();
                _mergeOperationFields = _fields.Where(state => merge.OperationFields.Contains(state.Field)).ToArray();
            }
        }

        _template = (Parent as Panel)?.Children.OfType<TemplateSaveBox>().FirstOrDefault();
        _templateName = _template?.TemplateName;
        _captured = true;
        Subscribe(true);
    }

    // Только поля и строки редактора. Не обходим Shell, исходные объекты, настройки и привязки навигации.
    private void CaptureNode(object node)
    {
        if (!_visited.Add(node))
            return;

        foreach (var property in node.GetType().GetProperties(BindingFlags.Instance | BindingFlags.Public))
        {
            if (property.GetIndexParameters().Length != 0)
                continue;

            var type = property.PropertyType;
            if (type == typeof(FieldEntry))
            {
                if (property.GetValue(node) is FieldEntry field)
                    CaptureFields(new[] { field });
            }
            else if (typeof(IEnumerable<FieldEntry>).IsAssignableFrom(type))
            {
                if (property.GetValue(node) is IEnumerable<FieldEntry> fields)
                    CaptureFields(fields);
            }
            else if (typeof(IEnumerable<IFieldRow>).IsAssignableFrom(type)
                || typeof(IEnumerable<ActualizeSideViewModel>).IsAssignableFrom(type))
            {
                // В «Выполнить работу» строки только для просмотра и перестраиваются вместе с орудиями.
                if (node is DoWorkOperationViewModel)
                    continue;

                var value = property.GetValue(node);
                if (value is IList rows && rows is INotifyCollectionChanged)
                    CaptureRows(rows);
                else if (value is IEnumerable items)
                    foreach (var item in items)
                        CaptureNode(item);
            }
        }
    }

    private void CaptureRows(IList rows)
    {
        if (!_visited.Add(rows))
            return;

        var state = new RowState(rows, rows.Cast<object>().ToArray());
        _rows.Add(state);
        foreach (var row in state.Initial)
        {
            if (row is IEnumerable<FieldEntry> fields)
                CaptureFields(fields);
            else if (row is IFieldRow or ObjectTab)
                CaptureNode(row);
        }
    }

    private void CaptureFields(IEnumerable<FieldEntry> fields)
    {
        foreach (var field in fields)
            if (field is not null && _visited.Add(field) && (!field.IsReadOnly || field.IsChooser))
                _fields.Add(new FieldState(field, field.Value, field.IconValue, field.SelectedUnit, field.TimeUnit, field.LabourToolSelection));
    }

    private void Subscribe(bool attach)
    {
        if (_model is { } model)
        {
            if (attach)
                model.PropertyChanged += OnFieldChanged;
            else
                model.PropertyChanged -= OnFieldChanged;
        }

        foreach (var state in _fields)
        {
            if (attach)
                state.Field.PropertyChanged += OnFieldChanged;
            else
                state.Field.PropertyChanged -= OnFieldChanged;
        }

        foreach (var state in _rows)
        {
            if (state.Rows is not INotifyCollectionChanged observable)
                continue;

            if (attach)
                observable.CollectionChanged += OnRowsChanged;
            else
                observable.CollectionChanged -= OnRowsChanged;
        }

        if (_template is { } template)
        {
            var descriptor = DependencyPropertyDescriptor.FromProperty(TemplateSaveBox.TemplateNameProperty, typeof(TemplateSaveBox));
            if (attach)
                descriptor.AddValueChanged(template, OnTemplateChanged);
            else
                descriptor.RemoveValueChanged(template, OnTemplateChanged);
        }
    }

    private void OnFieldChanged(object? sender, PropertyChangedEventArgs e) => QueueRefresh();
    private void OnRowsChanged(object? sender, NotifyCollectionChangedEventArgs e) => QueueRefresh();
    private void OnTemplateChanged(object? sender, EventArgs e) => QueueRefresh();

    private void OnTextChanged(object sender, TextChangedEventArgs e)
    {
        if (e.OriginalSource is TextBox { IsKeyboardFocusWithin: true } box)
        {
            _pending = box;
            QueueRefresh();
        }
    }

    private void OnLostFocus(object sender, KeyboardFocusChangedEventArgs e) => QueueRefresh();

    private void OnFooterKeyDown(object sender, KeyEventArgs e)
    {
        if (!IsEnabled || _footer is null)
            return;

        var index = _footer.Children.IndexOf(this);
        if (index <= 0 || _footer.Children[index - 1] is not Button back)
            return;

        if (back.IsKeyboardFocusWithin && Keyboard.Modifiers == ModifierKeys.None && e.Key is Key.Right or Key.Tab)
            e.Handled = Focus();
        else if (IsKeyboardFocusWithin && ((Keyboard.Modifiers == ModifierKeys.None && e.Key == Key.Left)
            || (Keyboard.Modifiers == ModifierKeys.Shift && e.Key == Key.Tab)))
            e.Handled = back.Focus();
    }

    internal void QueueRefresh()
    {
        if (_refreshQueued)
            return;

        _refreshQueued = true;
        Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(() =>
        {
            _refreshQueued = false;
            if (!IsLoaded)
                return;

            if (!_captured)
                Capture();

            IsEnabled = HasFieldChanges() || _rows.Any(state => state.Changed)
                || _template?.TemplateName != _templateName
                || (_pending is { IsKeyboardFocusWithin: true } box
                    && box.GetBindingExpression(TextBox.TextProperty) is
                        { ResolvedSource: FieldEntry field, ResolvedSourcePropertyName: nameof(FieldEntry.Value) or nameof(FieldEntry.DisplayValue) } binding
                    && box.Text != (binding.ResolvedSourcePropertyName == nameof(FieldEntry.DisplayValue) ? field.DisplayValue : field.Value));
        }));
    }

    private bool HasFieldChanges()
    {
        if (_model is not MergeOperationViewModel { CanSwitchMode: true } merge)
            return _fields.Any(state => state.Changed);

        var rebuilt = merge.Fields.Concat(merge.OperationFields)
            .Where(field => field is not null && !_fields.Any(state => ReferenceEquals(state.Field, field)))
            .ToHashSet();
        foreach (var field in _rebuiltFields.Except(rebuilt))
            field.PropertyChanged -= OnFieldChanged;
        foreach (var field in rebuilt.Except(_rebuiltFields))
            field.PropertyChanged += OnFieldChanged;
        _rebuiltFields.Clear();
        _rebuiltFields.UnionWith(rebuilt);

        return merge.IsMix != _initialMix
            || _fields.Any(state => !_mergeFields.Contains(state) && !_mergeOperationFields.Contains(state) && state.Changed)
            || _mergeFields.Any(state => state.DiffersFrom(FindField(state, merge.Fields)))
            || _mergeOperationFields.Any(state => state.DiffersFrom(FindField(state, merge.OperationFields)));
    }

    private bool MergeFieldsRebuilt() =>
        _model is MergeOperationViewModel { CanSwitchMode: true } merge
        && (merge.IsMix != _initialMix || _mergeFields.Any(state => !merge.Fields.Contains(state.Field))
            || _mergeOperationFields.Any(state => !merge.OperationFields.Contains(state.Field)));

    private void OnRestore(object sender, RoutedEventArgs e)
    {
        _pending?.GetBindingExpression(TextBox.TextProperty)?.UpdateTarget();
        _pending = null;

        var rowsChanged = _rows.Any(state => state.Changed);
        if (rowsChanged)
        {
            foreach (var state in _rows)
                state.Restore();
        }

        if (_model is MergeOperationViewModel merge && MergeFieldsRebuilt())
        {
            if (!merge.RestoreMode(_initialMix))
                return;

            Subscribe(false);
            RebindFields(_mergeFields, merge.Fields);
            RebindFields(_mergeOperationFields, merge.OperationFields);
            Subscribe(true);
        }

        foreach (var state in _fields)
            state.Restore();

        if (_template is { } template)
            template.SetCurrentValue(TemplateSaveBox.TemplateNameProperty, _templateName);

        if (rowsChanged)
        {
            switch (_model)
            {
                case ActualizeOperationViewModel actualize: actualize.RefreshRestoredRows(); break;
                case ModifyOperationViewModel modify: modify.RefreshRestoredRows(); break;
                case ManualExchangeViewModel exchange: exchange.RefreshRestoredRows(); break;
                case MergeOperationViewModel mergeEditor: mergeEditor.RefreshRestoredRows(); break;
                case ExchangeOperationViewModel exchangeEditor: exchangeEditor.RefreshRestoredRows(); break;
                case DeleteOperationViewModel delete: delete.RefreshRestoredRows(); break;
                case SplitOperationViewModel split: split.RefreshRestoredRows(); break;
            }

            if (_editor is TabbedAddPanel add)
                add.RefreshRestoredRecords();
        }

        IsEnabled = false;
        QueueRefresh();
    }

    private void RebindFields(FieldState[] saved, IEnumerable<FieldEntry> current)
    {
        for (var i = 0; i < saved.Length; i++)
        {
            var state = saved[i];
            var field = FindField(state, current);
            if (field is null || ReferenceEquals(field, state.Field))
                continue;

            var replacement = state with { Field = field };
            _fields[_fields.IndexOf(state)] = replacement;
            saved[i] = replacement;
        }
    }

    private static FieldEntry? FindField(FieldState state, IEnumerable<FieldEntry> current) =>
        current.FirstOrDefault(candidate => ReferenceEquals(candidate, state.Field))
        ?? current.FirstOrDefault(candidate => candidate?.Name == state.Field.Name);

    private sealed record FieldState(FieldEntry Field, string Value, object? IconValue, UnitChoice? Unit,
        AL.Data.MeasureUnit? TimeUnit, FieldEntry.LabourToolState? LabourTool)
    {
        public bool Changed => DiffersFrom(Field);

        public bool DiffersFrom(FieldEntry? field) => field is null || field.Value != Value || !Equals(field.IconValue, IconValue)
            || !Equals(field.SelectedUnit?.Path, Unit?.Path) || !Equals(field.TimeUnit, TimeUnit)
            || field.LabourToolSelection != LabourTool;

        public void Restore()
        {
            Field.RestoreLabourTool(LabourTool);
            Field.TimeUnit = TimeUnit;
            Field.SelectedUnit = Unit;
            Field.IconValue = IconValue;
            Field.Value = Value;
            Field.Invalid = false;
        }
    }

    private sealed record RowState(IList Rows, object[] Initial)
    {
        public bool Changed => !Rows.Cast<object>().SequenceEqual(Initial);

        public void Restore()
        {
            for (var i = 0; i < Initial.Length; i++)
            {
                if (i < Rows.Count && Equals(Rows[i], Initial[i]))
                    continue;

                var existing = Rows.IndexOf(Initial[i]);
                if (existing >= 0)
                    Rows.RemoveAt(existing);

                Rows.Insert(i, Initial[i]);
            }

            while (Rows.Count > Initial.Length)
                Rows.RemoveAt(Rows.Count - 1);
        }
    }
}
