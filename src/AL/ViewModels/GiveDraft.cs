using System.Collections.ObjectModel;
using AL.Data;

namespace AL.ViewModels;

/// <summary>Черновик одной цепочки передачи/зарплаты/потребления. В базу и настройки не записывается.</summary>
internal sealed class GiveDraft
{
    private readonly Dictionary<Type, object> _editors = new();
    private readonly Dictionary<object, Dictionary<FieldEntry, ValueState>> _baselines = new();
    private readonly Dictionary<FieldKey, ValueState> _changes = new();
    private HashSet<int>? _rowIds;
    private bool? _beforeIsForm;

    public T? Find<T>() where T : class => _editors.GetValueOrDefault(typeof(T)) as T;

    public void Prepare(object editor)
    {
        _editors[editor.GetType()] = editor;
        if (_beforeIsForm is bool form)
        {
            if (editor is DeleteOperationViewModel delete) delete.BeforeIsFormMode = form;
            else if (editor is ExchangeOperationViewModel exchange) exchange.BeforeIsFormMode = form;
        }
        var rows = Rows(editor);
        if (_rowIds is not null)
            foreach (var row in rows.Where(r => !_rowIds.Contains(r.ObjectId)).ToArray()) rows.Remove(row);

        // Сначала даты и свойства операции: они задают режим и доступность полей объектов.
        foreach (var (key, field) in Fields(editor).ToArray())
            if (!field.IsReadOnly && _changes.TryGetValue(key, out var value)) value.Apply(field, Negative(editor, key));
        Refresh(editor);
        _baselines[editor] = Fields(editor).GroupBy(f => f.Field)
            .ToDictionary(g => g.Key, g => ValueState.Of(g.Key, Negative(editor, g.First().Key)));
    }

    public void Capture(object editor)
    {
        if (!_baselines.TryGetValue(editor, out var baseline)) return;
        _beforeIsForm = editor is DeleteOperationViewModel delete ? delete.BeforeIsFormMode
            : ((ExchangeOperationViewModel)editor).BeforeIsFormMode;
        // Закрытая форма могла оставить стандартное представление коллекции в режиме
        // редактирования. Следующее окно использует те же поля и должно получить его завершённым.
        FinishEdit(editor is DeleteOperationViewModel d ? d.Fields : ((ExchangeOperationViewModel)editor).Fields);
        FinishEdit(Rows(editor));
        foreach (var row in Rows(editor)) FinishEdit(row.FormFields);
        foreach (var (key, field) in Fields(editor))
        {
            if (field.IsReadOnly) continue;
            var value = ValueState.Of(field, Negative(editor, key));
            if (!baseline.TryGetValue(field, out var initial) || value != initial) _changes[key] = value;
        }
        _rowIds = Rows(editor).Select(r => r.ObjectId).ToHashSet();
    }

    private static void FinishEdit(System.Collections.IEnumerable fields)
    {
        if (System.Windows.Data.CollectionViewSource.GetDefaultView(fields) is not System.ComponentModel.IEditableCollectionView view) return;
        if (view.IsEditingItem) view.CommitEdit();
        if (view.IsAddingNew) view.CommitNew();
    }

    private static ObservableCollection<MergePartRowViewModel> Rows(object editor) => editor switch
    {
        DeleteOperationViewModel d => d.BeforeRows,
        ExchangeOperationViewModel e => e.BeforeRows,
        _ => throw new ArgumentException("Неизвестное окно передачи.", nameof(editor))
    };

    private static IEnumerable<(FieldKey Key, FieldEntry Field)> Fields(object editor)
    {
        var (fields, labour) = editor switch
        {
            DeleteOperationViewModel d => (d.Fields, d.Labour.Field),
            ExchangeOperationViewModel e => (e.Fields, e.Labour.Field),
            _ => throw new ArgumentException("Неизвестное окно передачи.", nameof(editor))
        };
        foreach (var field in fields.Append(labour).Distinct()) yield return (Key(0, field), field);
        foreach (var row in Rows(editor))
        foreach (var field in row.FormFields) yield return (Key(row.ObjectId, field), field);
    }

    private readonly record struct FieldKey(int ObjectId, string? Group, int? SourceId, string Name);
    private static FieldKey Key(int objectId, FieldEntry field)
        => new(objectId, field.FieldGroup, field.SourceFieldId, field.SourceFieldId is null ? field.Name : string.Empty);

    private static bool Negative(object editor, FieldKey key)
        => key.ObjectId != 0 && Measures.All.Any(m => m.Field == key.Name)
            && Rows(editor).FirstOrDefault(r => r.ObjectId == key.ObjectId)?.ShowNegativeSign == true;

    private sealed record ValueState(string Value, object? Icon, UnitChoice? Unit, MeasureUnit? TimeUnit,
        FieldEntry.LabourToolState? Tool, bool NegativeDisplay)
    {
        public static ValueState Of(FieldEntry field, bool negative)
            => new(field.Value, field.IconValue, field.SelectedUnit, field.TimeUnit, field.LabourToolSelection, negative);

        public void Apply(FieldEntry field, bool negative)
        {
            field.RestoreLabourTool(Tool);
            field.TimeUnit = TimeUnit;
            field.SelectedUnit = Unit;
            field.IconValue = Icon;
            // В плановом потреблении величина показывается с минусом, в передаче/зарплате — с плюсом.
            field.Value = negative != NegativeDisplay && decimal.TryParse(Value, out var number)
                ? (negative ? -Math.Abs(number) : Math.Abs(number)).ToString(System.Globalization.CultureInfo.CurrentCulture)
                : Value;
        }
    }

    private static void Refresh(object editor)
    {
        if (editor is DeleteOperationViewModel d) d.RefreshRestoredRows();
        else if (editor is ExchangeOperationViewModel e) e.RefreshRestoredRows();
    }
}
