using System;
using System.Collections.Generic;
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
    /// Определить объект справочника по названию: есть такой — используем его (при правке
    /// свойства выбранного объекта спрашиваем разрешение обновить справочник); нет —
    /// создаём новый с введёнными свойствами. Возвращает ID объекта справочника.
    /// </summary>
    /// <param name="source">Строка справочника, из которой пришли (null — объект новый).</param>
    /// <param name="value">Значение свойства по названию столбца.</param>
    public object Resolve(DataRowView? source, string name, Func<string, string> value)
    {
        // Название вводит пользователь — нормализуем, чтобы и поиск, и создание записи
        // шли по одному (нормализованному) имени.
        name = TextNorm.Normalize(name);

        if (_repo.FindId(_table, _uniqueColumn, name) is { } existingId)
        {
            if (IsEditingSelected(name, source))
            {
                UpdateIfChanged(existingId, source!, value);
            }

            return existingId;
        }

        var catalogValues = new Dictionary<string, object?>();
        foreach (var col in _valueColumns())
        {
            var v = TextNorm.Normalize(value(col));
            catalogValues[col] = v.Length == 0 ? null : v;
        }

        catalogValues[_uniqueColumn] = name;
        return _repo.InsertReturningId(_table, catalogValues);
    }

    /// <summary>Свойства выбранного объекта изменены — поправить справочник с согласия.</summary>
    private void UpdateIfChanged(object existingId, DataRowView source, Func<string, string> value)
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

        if (changed && _dialog.Confirm(
                "Вы изменили пользовательское свойство. Поправить в Справочнике объектов? "
                    + "В противном случае изменение будет проигнорировано.",
                "Изменение свойства"))
        {
            _repo.UpdateRow(_table, existingId, updates);
        }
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
