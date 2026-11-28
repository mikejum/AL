using System.Data;
using AL.Data;
using AL.Services;

namespace AL.ViewModels;

/// <summary>
/// НАЙТИ ИЛИ СОЗДАТЬ объект справочника по названию — общий приём для всех окон, где
/// операция порождает объект.
///
/// Раньше жил внутри «Добавить» и никому больше не был доступен: поэтому в «Соединить» и
/// прочих окнах новый объект в справочник не попадал. Поведение перенесено БЕЗ ИЗМЕНЕНИЙ:
/// название нормализуется, существующий объект берётся как есть, а правка свойств
/// выбранного объекта делается только с подтверждением.
/// </summary>
public sealed class ObjectCatalog
{
    private readonly IReferenceRepository _repo;
    private readonly IDialogService _dialog;
    private readonly string _table;
    private readonly string _uniqueColumn;
    private readonly Func<IReadOnlyList<string>> _valueColumns;

    /// <param name="table">Таблица справочника объектов.</param>
    /// <param name="uniqueColumn">Столбец названия (ключ поиска).</param>
    /// <param name="valueColumns">Столбцы свойств — их набор задаёт сам справочник.</param>
    public ObjectCatalog(IReferenceRepository repo, IDialogService dialog, string table,
        string uniqueColumn, Func<IReadOnlyList<string>> valueColumns)
    {
        _repo = repo;
        _dialog = dialog;
        _table = table;
        _uniqueColumn = uniqueColumn;
        _valueColumns = valueColumns;
    }

    /// <summary>
    /// ТО ЖЕ ДЛЯ МНОГИХ ЗАПИСЕЙ (ускорение, 07.10.2026) – И БЕЗ ЗАПИСИ (решение пользователя, 08.10.2026: все записи действия –
    /// одной транзакцией). Названия ищутся одним запросом; найденное – ключом записи, новое – <see cref="NewCatalogRef"/> (одно и
    /// то же новое название – одна строка плана), правка свойств выбранной строки спрашивается здесь же, в том же порядке записей,
    /// а пишется планом <see cref="CatalogNames"/> внутри транзакции действия (IReferenceRepository.AddObjectsWithMerge).
    /// </summary>
    public (IReadOnlyList<object> Refs, CatalogNames Plan) PlanMany(IReadOnlyList<(DataRowView? Source, string Name, Func<string, string> Value)> items)
    {
        var names = items.Select(i => TextNorm.Normalize(i.Name)).ToList();
        var found = _repo.FindIds(_table, _uniqueColumn, names);
        var result = new object[items.Count];
        var newRows = new List<IReadOnlyDictionary<string, object?>>();
        var newIndex = new Dictionary<string, int>(StringComparer.CurrentCultureIgnoreCase);
        var updates = new List<(object Id, IReadOnlyDictionary<string, object?> Values)>();

        for (var i = 0; i < items.Count; i++)
        {
            var (source, _, value) = items[i];
            var name = names[i];
            if (found.TryGetValue(name, out var existingId))
            {
                if (IsEditingSelected(name, source) && ChangedValues(source!, value) is { } changes)
                {
                    updates.Add((existingId, changes));
                }

                result[i] = existingId;
                continue;
            }

            if (!newIndex.ContainsKey(name))
            {
                var catalogValues = new Dictionary<string, object?>();
                foreach (var col in _valueColumns())
                {
                    var v = TextNorm.Normalize(value(col));
                    catalogValues[col] = v.Length == 0 ? null : v;
                }

                catalogValues[_uniqueColumn] = name;
                newIndex[name] = newRows.Count;
                newRows.Add(catalogValues);
            }

            result[i] = new NewCatalogRef(newIndex[name]);
        }

        return (result, new CatalogNames(newRows, updates));
    }

    /// <summary>
    /// Свойства выбранного объекта изменены и пользователь согласен их поправить – новые значения (null – не менять).
    /// Сама запись – у вызывающего (план «Добавить» пишет её в транзакции действия).
    /// </summary>
    private IReadOnlyDictionary<string, object?>? ChangedValues(DataRowView source, Func<string, string> value)
    {
        var updates = new Dictionary<string, object?>();
        var changed = false;

        foreach (var col in _valueColumns())
        {
            if (string.Equals(col, _uniqueColumn, StringComparison.OrdinalIgnoreCase))
            {
                continue; // название (ключ) не меняем
            }

            var v = value(col);
            updates[col] = v.Length == 0 ? null : v;

            var orig = source.Row.Table.Columns.Contains(col) ? source[col] : null;
            var origStr = orig is null or DBNull ? string.Empty : orig.ToString()!.Trim();
            if (!string.Equals(origStr, v, StringComparison.OrdinalIgnoreCase))
            {
                changed = true;
            }
        }

        return changed && _dialog.Confirm(
                "Вы изменили пользовательское свойство. Поправить в «Свойствах объектов»? "
                    + "В противном случае изменение будет проигнорировано.",
                "Изменение свойства")
            ? updates
            : null;
    }

    /// <summary>
    /// Правится ли сейчас именно выбранная строка справочника (её «Название» совпадает с
    /// введённым). Нужно, чтобы обновлять свойства только у выбранного объекта и не
    /// затирать данные, когда строка не выбрана.
    /// </summary>
    private bool IsEditingSelected(string name, DataRowView? row)
    {
        if (row is null || !row.Row.Table.Columns.Contains(_uniqueColumn))
        {
            return false;
        }

        var value = row[_uniqueColumn];
        return value is not (null or DBNull)
               && string.Equals(value.ToString()?.Trim(), name, StringComparison.OrdinalIgnoreCase);
    }
}
