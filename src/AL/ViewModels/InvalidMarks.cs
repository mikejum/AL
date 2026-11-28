
namespace AL.ViewModels;

/// <summary>
/// СНЯТЬ ПОМЕТКИ «НЕВЕРНО» ПЕРЕД НОВОЙ ПРОВЕРКОЙ (решение пользователя).
///
/// Пометку <see cref="FieldEntry.Invalid"/> снимает только правка самого поля. Исправив ОДНО
/// поле и нажав кнопку снова, человек получал отказ уже по другому — а старая пометка на
/// первом оставалась, и курсор после нового сообщения возвращался на неё (EditFlow.FocusInvalid
/// берёт первое помеченное). Поэтому каждая проверка начинается с чистого листа: снимает все
/// пометки окна и ставит заново только те, что заслужены сейчас.
/// </summary>
public static class InvalidMarks
{
    /// <summary>
    /// Заголовки столбцов, за которыми у строк-объектов стоят поля (см. IFieldRow.FieldForColumn).
    /// Измерители – по перечню (этап 6 «новых измерителей», 02.10.2026): пометка на объёме, длине
    /// или площади прежде не снималась, и курсор после нового отказа возвращался на неё.
    /// </summary>
    private static readonly string[] RowHeaders = new[] { "Название" }
        .Concat(AL.Data.Measures.All.Select(m => m.Field))
        .Concat(new[] { AL.Data.WorkTimeRule.Column, "Контрагент" })
        .ToArray();

    /// <summary>Снять пометки со всех полей наборов (пустые наборы допустимы).</summary>
    public static void Clear(params IEnumerable<FieldEntry>?[] sets)
    {
        foreach (var set in sets)
        {
            if (set is null)
            {
                continue;
            }

            foreach (var field in set)
            {
                if (field is not null)
                {
                    field.Invalid = false;
                }
            }
        }
    }

    /// <summary>Снять пометки с полей строк-объектов (по всем известным столбцам).</summary>
    public static void ClearRows<TRow>(IEnumerable<TRow>? rows) where TRow : IFieldRow
    {
        if (rows is null)
        {
            return;
        }

        foreach (var row in rows)
        {
            foreach (var header in RowHeaders)
            {
                var field = row.FieldForColumn(header);
                if (field is not null)
                {
                    field.Invalid = false;
                }
            }
        }
    }
}
