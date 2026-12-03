namespace AL.ViewModels;

/// <summary>
/// ОКНО, КОТОРОЕ УМЕЕТ ПОКАЗАТЬ И СПРЯТАТЬ РАБОЧЕЕ ВРЕМЯ НА ХОДУ (Shift+Ctrl+W).
///
/// ЗАЧЕМ. Галочка «Показывать в таблицах поле Рабочего времени» переключается с любого экрана,
/// в том числе посреди начатой операции. Столбец «Рв» в таблицах слушается сам (привязка живая),
/// а вот СТРОКИ – доля «Рв» в форме объекта и строка «Работа выполнена» в нижней таблице –
/// собираются при открытии окна, и клавиша по ним прежде не работала вовсе: человек нажимал её
/// и не видел ничего (замечено пользователем).
///
/// ПЕРЕСОБИРАТЬ ОКНО НЕ НУЖНО, И НАБРАННОЕ НЕ ТЕРЯЕТСЯ. Само поле «Рв» у строки живёт всегда,
/// рядом с количеством, массой и номиналом, — галочка решает лишь, показывать ли его. Поэтому
/// окно не строится заново: строка добавляется в список полей и убирается из него, а все прочие
/// значения остаются нетронутыми.
///
/// Зовёт эту просьбу одно место – <see cref="MainViewModel.ToggleWorkTime"/>: оно знает открытое
/// встроенное окно. Подписок на события окна не заводят: жить им до закрытия, а отписываться
/// было бы негде.
/// </summary>
public interface IWorkTimeAware
{
    /// <summary>Пересобрать строки рабочего времени под нынешнее состояние галочки.</summary>
    void RefreshWorkTime();
}

/// <summary>
/// СПРАВОЧНАЯ СТРОКА «Рв» В СПИСКЕ ПОЛЕЙ — общая мелочь для окон, где рабочее время только
/// показывается (ручное выбытие, ручная передача и обмен): строка стои́т последней и появляется
/// или исчезает вместе с галочкой показа.
/// </summary>
public static class WorkRow
{
    public static void Toggle(AL.Data.IReferenceRepository repository, System.Collections.Generic.IList<FieldEntry> fields, bool show, string value)
        => Toggle(repository, fields, show, value, value);

    public static void Toggle(AL.Data.IReferenceRepository repository, System.Collections.Generic.IList<FieldEntry> fields, bool show, string consumed, string spent)
    {
        Toggle(fields, show, consumed, spent);
        ApplyVisibility(fields, repository);
    }

    public static void Add(AL.Data.IReferenceRepository repository, System.Collections.Generic.IList<FieldEntry> fields, string value)
        => Toggle(repository, fields, true, value);

    public static void ApplyVisibility(IEnumerable<FieldEntry> fields, AL.Data.IReferenceRepository repository)
    {
        foreach (var field in fields)
            if (field.Name is AL.Data.Labor.ConsumedShort or AL.Data.Labor.SpentShort)
                field.IsHidden = repository.IsFieldHidden(AL.Data.SubjectLink.ObjectsTable, field.Name);
    }

    /// <summary>
    /// Показать строки последними либо убрать их. С 18.10.2026 – ДВЕ СТРОКИ «Пв» И «Ов» вместо «Труда» (Труд – расчётный, решение
    /// пользователя, 16.10.2026; прежде здесь оставался «Труд» – замечено пользователем в «Получить»). Значения задаёт зовущий: у окон,
    /// где величина неизвестна, это знак вопроса (см. WorkTimeRule.Unknown). Прежняя строка «Труд», если есть, убирается.
    /// </summary>
    public static void Toggle(System.Collections.Generic.IList<FieldEntry> fields, bool show, string value)
        => Toggle(fields, show, value, value);

    /// <summary>То же с разными значениями Пв и Ов.</summary>
    public static void Toggle(System.Collections.Generic.IList<FieldEntry> fields, bool show, string consumed, string spent)
    {
        Remove(fields, AL.Data.WorkTimeRule.Column);
        if (!show)
        {
            Remove(fields, AL.Data.Labor.ConsumedShort);
            Remove(fields, AL.Data.Labor.SpentShort);
            return;
        }

        if (IndexOf(fields, AL.Data.Labor.ConsumedShort) < 0)
        {
            fields.Add(new FieldEntry { Name = AL.Data.Labor.ConsumedShort, Value = consumed, IsReadOnly = true });
        }

        if (IndexOf(fields, AL.Data.Labor.SpentShort) < 0)
        {
            fields.Add(new FieldEntry { Name = AL.Data.Labor.SpentShort, Value = spent, IsReadOnly = true });
        }
    }

    /// <summary>Строки «Пв» и «Ов» для набора полей окна (открытие окна): значения – как у <see cref="Toggle(System.Collections.Generic.IList{FieldEntry}, bool, string)"/>.</summary>
    public static void Add(System.Collections.Generic.IList<FieldEntry> fields, string value) => Toggle(fields, true, value, value);

    private static int IndexOf(System.Collections.Generic.IList<FieldEntry> fields, string name)
    {
        for (var i = 0; i < fields.Count; i++)
        {
            if (string.Equals(fields[i].Name, name, System.StringComparison.OrdinalIgnoreCase))
            {
                return i;
            }
        }

        return -1;
    }

    private static void Remove(System.Collections.Generic.IList<FieldEntry> fields, string name)
    {
        if (IndexOf(fields, name) is var at and >= 0)
        {
            fields.RemoveAt(at);
        }
    }
}
