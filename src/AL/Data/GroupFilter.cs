
namespace AL.Data;

/// <summary>
/// КРИТЕРИЙ ПО ГРУППЕ (решение пользователя, 18.10.2026: «Отправитель = Чужие»): в словаре ключа с ветвями групп – «Имя» субъектов, корни
/// разделов «Отношений» (контрагенты, отправители, получатели, потребители, связанные), «Название» «Орудий» и «Предметов» – названия
/// ветвей, а не имена. Выбранная в критерии группа значит всех её субъектов (у «Орудий»/«Предметов» – и вещи): перед построением
/// отчёта («Остатки и обороты», «Трассировка») название группы заменяется именами.
/// </summary>
public static class GroupFilter
{
    /// <summary>Ключ с ветвями групп: имя субъекта (сам субъект либо сторона) или название орудия/предмета.</summary>
    public static bool IsGroupKey(string category, string field)
    {
        if (category.Contains(": ", StringComparison.Ordinal))
        {
            return false;   // путь зависимого справочника – не ключ
        }

        if (category is CharacteristicKey.ToolCategory or CharacteristicKey.TargetCategory)
        {
            return string.Equals(field, "Название", StringComparison.Ordinal);
        }

        return string.Equals(field, "Имя", StringComparison.Ordinal)
               && (string.Equals(category, "Субъект", StringComparison.Ordinal) || CharacteristicKey.IsPartyCategory(category)
                   || CharacteristicKey.LinkFieldOf(category) is not null);
    }

    /// <summary>
    /// Значения критерия с развёрнутыми группами. Название группы остаётся в списке: пустая группа не должна снимать отбор (пустой
    /// список – «отбора нет»), а совпасть с ним нечему. Не ключ либо групп в критерии нет – значения как есть.
    /// </summary>
    public static IReadOnlyList<string>? Expand(IReferenceRepository repo, string category, string field, IReadOnlyList<string>? values)
    {
        if (values is not { Count: > 0 } || !IsGroupKey(category, field))
        {
            return values;
        }

        var labor = category is CharacteristicKey.ToolCategory or CharacteristicKey.TargetCategory;
        var list = new List<string>();
        foreach (var v in values)
        {
            list.Add(v);
            var title = v.Trim();
            if (labor && string.Equals(title, SubjectSide.ThingsTitle, StringComparison.OrdinalIgnoreCase))
            {
                list.AddRange(repo.GetThingNames());
                continue;
            }

            var group = SubjectSide.GroupOf(title);
            if (group >= 0 && !(labor && group == SubjectSide.OtherTab))
            {
                list.AddRange(repo.GetSubjectNames(group));   // объект-субъект назван именем субъекта
            }
        }

        return list.Distinct(StringComparer.CurrentCulture).ToList();
    }

    /// <summary>То же для характеристики отчёта (и приклеенных к ней).</summary>
    public static CharacteristicKey Expand(IReferenceRepository repo, CharacteristicKey k) => k with
    {
        FilterValues = Expand(repo, k.Category, k.Name, k.FilterValues),
        Attached = k.Attached?.Select(a => Expand(repo, a)).ToList()
    };
}
