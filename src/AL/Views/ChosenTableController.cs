using System;
using System.Collections.Generic;
using System.Data;
using System.Linq;
using System.Windows.Controls;

namespace AL.Views;

/// <summary>
/// Управляет нижней таблицей «выбранных» строк, структура которой повторяет верхнюю.
/// Пользователь ищет строки в верхней таблице и копирует их в нижнюю (кнопкой или
/// двойным щелчком), может убрать ошибочные. «Выбранные» объекты — это строки этой
/// нижней таблицы, а не выделение в верхней.
/// </summary>
internal sealed class ChosenTableController
{
    /// <summary>Формат данных при перетаскивании строк В таблицу «выбор» (сверху вниз).</summary>
    public const string DragFormat = "AL.ChosenRows";

    /// <summary>Формат при перетаскивании ИЗ таблицы «выбор» обратно в верхнюю (удаление).</summary>
    public const string DragRemoveFormat = "AL.ChosenRemove";

    private DataTable? _chosen;
    private string _idColumn = "ID";

    /// <summary>Содержимое выбора изменилось: строки добавлены, убраны или очищены.
    /// Окна операций по этому событию «мигают» нижней таблицей — видно, что состав менялся.</summary>
    public event Action? Changed;

    /// <summary>Схема нижней таблицы уже создана (источник привязан).</summary>
    public bool HasSchema => _chosen is not null;

    /// <summary>Число выбранных строк.</summary>
    public int Count => _chosen?.Rows
        .Cast<DataRow>()
        .Count(r => r.RowState is not (DataRowState.Deleted or DataRowState.Detached)) ?? 0;

    /// <summary>
    /// Пересоздать нижнюю таблицу по схеме источника (при первой загрузке или смене
    /// набора данных). Прежний выбор сбрасывается. Возвращает представление для привязки.
    /// </summary>
    public DataView Bind(DataTable source, string idColumn)
    {
        _idColumn = idColumn;
        _chosen = source.Clone(); // только схема, без строк
        return _chosen.DefaultView;
    }

    /// <summary>Очистить выбор (например, после успешной операции).</summary>
    public void Clear()
    {
        if (_chosen is null || _chosen.Rows.Count == 0)
        {
            return;
        }

        _chosen.Rows.Clear();
        Changed?.Invoke();
    }

    /// <summary>Скопировать строки из верхней таблицы в выбор (без дублей по ключу).</summary>
    public void Add(IEnumerable<DataRowView> rows)
    {
        if (_chosen is null)
        {
            return;
        }

        var changed = false;
        foreach (var rv in rows.ToList())
        {
            DataRow src;
            try { src = rv.Row; } catch { continue; }

            if (src.RowState is DataRowState.Detached or DataRowState.Deleted ||
                !src.Table.Columns.Contains(_idColumn))
            {
                continue;
            }

            var id = src[_idColumn];
            if (id is null or DBNull || Contains(id))
            {
                continue;
            }

            _chosen.ImportRow(src);
            changed = true;
        }

        if (changed)
        {
            Changed?.Invoke();
        }
    }

    /// <summary>Убрать выбранные строки из нижней таблицы.</summary>
    public void Remove(IEnumerable<DataRowView> rows)
    {
        if (_chosen is null)
        {
            return;
        }

        var changed = false;
        foreach (var rv in rows.ToList())
        {
            DataRow row;
            try { row = rv.Row; } catch { continue; }

            if (row.RowState is DataRowState.Detached or DataRowState.Deleted)
            {
                continue;
            }

            try { _chosen.Rows.Remove(row); changed = true; } catch { /* строка уже удалена */ }
        }

        if (changed)
        {
            Changed?.Invoke();
        }
    }

    /// <summary>Все выбранные строки (как DataRowView) в порядке добавления.</summary>
    public List<DataRowView> Rows()
    {
        var list = new List<DataRowView>();
        if (_chosen is null)
        {
            return list;
        }

        foreach (DataRowView rv in _chosen.DefaultView)
        {
            list.Add(rv);
        }

        return list;
    }

    private bool Contains(object id)
    {
        if (_chosen is null)
        {
            return false;
        }

        var target = Convert.ToInt32(id);
        foreach (DataRow r in _chosen.Rows)
        {
            if (r.RowState is DataRowState.Deleted or DataRowState.Detached)
            {
                continue;
            }

            var v = r[_idColumn];
            if (v is not (null or DBNull) && Convert.ToInt32(v) == target)
            {
                return true;
            }
        }

        return false;
    }
}
