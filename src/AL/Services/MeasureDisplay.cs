using System.Data;
using AL.Data;

namespace AL.Services;

/// <summary>
/// ПОКАЗ ЧИСЛОВЫХ ПОЛЕЙ «ОБЪЁМ», «ДЛИНА», «ПЛОЩАДЬ» (этап 5 «новых измерителей», решения
/// пользователя 02.10.2026). К, М, Н видны всегда, флажков у них нет. О, Д, П можно скрыть
/// в «Параметрах системы» (по умолчанию скрыты), но поле видно ВСЕГДА, когда оно есть у
/// показанных объектов: в списке – хотя бы у одного объекта списка, в окне операции – хотя бы
/// у одного участника. Иначе пользователь, скрывший формат после того, как завёл такие
/// объекты, их величины бы не увидел.
///
/// Скрытый формат убирается и из словаря «Фт» (новое название такого формата не получит).
/// Отчёт «Остатки и обороты», «Свойства объектов» (столбцы и коэффициенты) и отборы панели от
/// флажков НЕ зависят (решение пользователя).
/// </summary>
public static class MeasureDisplay
{
    /// <summary>Измерители, которые можно скрыть: объём, длина, площадь.</summary>
    public static readonly IReadOnlyList<Measure> Hideable = new[] { Measures.Volume, Measures.Length, Measures.Area };

    /// <summary>Можно ли скрыть измеритель (К, М, Н – нельзя).</summary>
    public static bool IsHideable(Measure m) => Hideable.Contains(m);

    /// <summary>
    /// ПОКАЗ ПЕРЕКЛЮЧЁН (флажок «Параметров системы» либо Ctrl+D/O/P из любого окна; решение
    /// пользователя, 03.10.2026): открытые окна действий пересчитывают свои столбцы (ShownMeasures).
    /// </summary>
    public static event System.Action? Changed;

    /// <summary>Оповестить открытые окна о смене показа (зовёт AppState после записи настройки).</summary>
    public static void NotifyChanged() => Changed?.Invoke();

    /// <summary>Включён ли показ измерителя в «Параметрах системы» (К, М, Н – всегда).</summary>
    public static bool IsOn(Measure m)
    {
        var s = UserSettings.Current;
        return m == Measures.Volume ? s.ShowVolume
            : m == Measures.Length ? s.ShowLength
            : m != Measures.Area || s.ShowArea;
    }

    /// <summary>Показывать ли измеритель при этих участниках: включён либо есть у кого-то из них.</summary>
    public static bool IsShown(Measure m, IEnumerable<Amounts>? participants)
        => IsOn(m) || (participants?.Any(a => a.Value(m) != 0m) ?? false);

    /// <summary>Показываемые измерители при этих участниках – в порядке перечня.</summary>
    public static IReadOnlyList<Measure> Shown(IEnumerable<Amounts>? participants)
    {
        var list = participants?.ToList();
        return Measures.All.Where(m => IsShown(m, list)).ToList();
    }

    /// <summary>
    /// ОКНА ВВОДА ПО НАЗВАНИЮ («Добавить», ввод по названиям, ручное выбытие): участника ещё нет –
    /// объект назовут потом. Скрытый измеритель показывается, если в «Свойствах объектов» есть
    /// названия его формата: такое название можно выбрать, и величину вписать будет некуда.
    /// Новое название скрытого формата не получит – его нет в словаре «Фт».
    /// </summary>
    public static IReadOnlyList<Measure> ShownForCatalog(IReferenceRepository repo)
    {
        var used = new HashSet<int>();
        if (Hideable.Any(m => !IsOn(m)))
        {
            try
            {
                var dt = repo.Query($"SELECT DISTINCT [{ObjectTraits.Format}] FROM [{ObjectTraits.Table}]",
                    System.Array.Empty<object?>());
                foreach (DataRow r in dt.Rows)
                {
                    if (r[0] is not (null or System.DBNull))
                    {
                        used.Add(System.Convert.ToInt32(r[0]));
                    }
                }
            }
            catch (System.Exception ex)
            {
                // Не прочитали – показываем все: лишнее поле лучше, чем невозможный ввод.
                DebugLog.Write($"форматы названий не прочитаны: {ex.Message}");
                return Measures.All;
            }
        }

        return Measures.All.Where(m => IsOn(m) || used.Contains(m.Format)).ToList();
    }

    /// <summary>
    /// Форматы «Фт», доступные для выбора (кроме «не известен»): форматы показываемых
    /// измерителей. <paramref name="formats"/> – допустимые по смыслу (null – все).
    /// </summary>
    public static int[] SelectableFormats(IEnumerable<int>? formats, IEnumerable<Amounts>? participants = null)
    {
        var list = participants?.ToList();
        var shown = Measures.All.Where(m => IsShown(m, list)).Select(m => m.Format).ToHashSet();
        // Абстрактный – в поле «Количество» (видно всегда): показан вместе со штучным (04.10.2026).
        if (shown.Contains(Measures.Qty.Format))
        {
            shown.Add(ObjectTraits.AbstractFormat);
        }

        return (formats ?? ObjectTraits.ChoosableFormats).Where(shown.Contains).ToArray();
    }

    /// <summary>
    /// СПИСОК ОБЪЕКТОВ: скрытые столбцы О, Д, П, у которых в списке нет ни одной величины,
    /// помечаются служебными (см. <see cref="ServiceColumn"/>) – таблица их не выводит, форма
    /// и выгрузка пропускают. Данные остаются: по ним работают правила окна.
    /// </summary>
    public static void MarkHiddenColumns(DataTable? table)
    {
        if (table is null)
        {
            return;
        }

        foreach (var m in Hideable)
        {
            if (IsOn(m) || !table.Columns.Contains(m.Column))
            {
                continue;
            }

            var used = table.Rows.Cast<DataRow>()
                .Any(r => r.RowState != DataRowState.Deleted && m.Read(r) is { } v && v != 0m);
            if (!used)
            {
                ServiceColumn.Mark(table, m.Column);
            }
        }
    }
}
