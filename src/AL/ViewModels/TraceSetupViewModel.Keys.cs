using AL.Data;

namespace AL.ViewModels;

/// <summary>
/// ПОЛЕ ДЕРЕВА «ТРАССИРОВКИ» – КЛЮЧ СВОЙСТВА (категория и имя, как в «Остатках и оборотах»; 13.10.2026). Значение у узла
/// считает общий кусок с отчётом (CharacteristicFiller), поэтому ключ – тот же: категория – по разделу дерева, у поля
/// зависимого справочника – путь («Объект: Город: Страна»; у сторон сделки и связанных – от своей стороны:
/// «Отправитель: Город»). Имена полей в Системе уникальны (проверка при заведении), путь находится по имени столбца.
/// </summary>
public sealed partial class TraceSetupViewModel
{
    private List<(string Path, string Column)>? _dependentColumns;

    /// <summary>Прежние подписи сохранённых отчётов остаются действующими после переименования ветвей.</summary>
    private static string SectionName(string section) => section switch
    {
        "Фаза (по приходу)" => "Фаза (приход)",
        "Фаза (по расходу)" => "Фаза (расход)",
        "Операции (выбытие)" => DepartureOpsTab,
        "Действия" => "Блоки",
        _ => section,
    };

    /// <summary>Ключ свойства дерева; null – своё свойство «Трассировки» либо раздел не узнан.</summary>
    public CharacteristicKey? KeyOf(TraceField f)
    {
        if (f.Section == TraceFieldGroup.OwnSection)
        {
            return null;
        }

        var category = SectionName(f.Section) switch
        {
            "Объекты" or "Коэффициенты" or "Служебные" => "Объект",
            "Субъекты" => "Субъект",
            "Фаза (приход)" => CharacteristicKey.PhaseIncomeCategory,
            "Фаза (расход)" => CharacteristicKey.PhaseExpenseCategory,
            "Операции" or "Блоки" => OperationAction.Category,
            DepartureOpsTab => CharacteristicKey.DepartureOpCategory,   // 26.10.2026
            "Контрагенты" => CharacteristicKey.CounterpartyCategory,
            var s when s.StartsWith("Отправител", StringComparison.Ordinal) => CharacteristicKey.SenderCategory,
            var s when s.StartsWith("Получател", StringComparison.Ordinal) => CharacteristicKey.ReceiverCategory,
            var s when s.StartsWith("Потребител", StringComparison.Ordinal) => CharacteristicKey.ConsumerCategory,
            "Орудия (труд)" => CharacteristicKey.ToolCategory,   // 14.10.2026, как в «Остатках и оборотах»
            "Предметы (труд)" => CharacteristicKey.TargetCategory,
            var s when s.StartsWith("Связанные (", StringComparison.Ordinal) && s.EndsWith(')')
                => CharacteristicKey.LinkedCategoryOf(s["Связанные (".Length..^1].TrimEnd('*')),   // «Хозяин**»
            _ => null,
        };
        if (category is null)
        {
            return null;
        }

        // Поле зависимого справочника – путь; у сторон сделки и связанных путь субъекта начинается их стороной.
        if (DependentPath(f.Name) is { } path)
        {
            var head = path.Split(':')[0].Trim();
            var fromSubject = head == "Субъект";
            var isParty = CharacteristicKey.IsPartyCategory(category) || CharacteristicKey.IsLinkedCategory(category);   // и «Орудие»/«Предмет»
            if (isParty && fromSubject)
            {
                path = category + path["Субъект".Length..];
            }

            // Операция выбытия – путь от неё: «Операция: Склад» → «Операция (выбытие): Склад».
            if (category == CharacteristicKey.DepartureOpCategory && head == "Операция")
            {
                path = category + path["Операция".Length..];
            }

            return new CharacteristicKey(path, f.Name);
        }

        return new CharacteristicKey(category, f.Name);
    }

    /// <summary>Путь зависимого справочника, где столбец <paramref name="name"/> (не ключевой); null – не зависимое поле.</summary>
    private string? DependentPath(string name)
    {
        if (_dependentColumns is null)
        {
            _dependentColumns = new List<(string, string)>();
            try
            {
                var links = _repo.GetExtraReferences().ToList();
                foreach (var link in links)
                {
                    var path = BalanceReportSetupViewModel.PathOf(link, links, 0);
                    foreach (var column in _repo.GetColumnNames(link.TableName))
                    {
                        if (!string.Equals(column, "ID", StringComparison.OrdinalIgnoreCase)
                            && !string.Equals(column, link.Field, StringComparison.OrdinalIgnoreCase))
                        {
                            _dependentColumns.Add((path, column));
                        }
                    }
                }
            }
            catch
            {
                // реестра нет – зависимых полей нет
            }
        }

        return _dependentColumns.FirstOrDefault(d => string.Equals(d.Column, name, StringComparison.OrdinalIgnoreCase)).Path;
    }

    /// <summary>Действует ли поле в обходе: своё – по списку, поле дерева – если ключ нашёлся.</summary>
    private bool Works(TraceField f, HashSet<string> own)
        => f.Section == TraceFieldGroup.OwnSection
            ? own.Contains(f.Name)
            : KeyOf(f) is not null;

    /// <summary>Ключ уровня для построителя: своё – имя, поле дерева – ключ столбца (ColumnKey).</summary>
    private string LevelKeyOf(TraceField f)
        => KeyOf(f) is { } k ? CharacteristicKey.ColumnKey(k.Category, k.Name) : f.Name;

    /// <summary>«[Текущий субъект]» в значениях условия – имя текущего субъекта (как в «Остатках и оборотах»; 18.10.2026).</summary>
    private IReadOnlyList<string> WithCurrentSubject(IReadOnlyList<string> values)
    {
        if (!values.Contains(CharacteristicKey.CurrentSubjectToken)) return values;
        var currentName = _appState.CurrentSubjectId is int id ? _repo.GetSubjectById(id)?.Name : null;
        if (string.IsNullOrWhiteSpace(currentName)) currentName = _appState.CurrentSubjectName;
        return values.Select(v => string.Equals(v, CharacteristicKey.CurrentSubjectToken, StringComparison.Ordinal)
            ? currentName ?? v : v).ToList();
    }

    /// <summary>Условие обхода из условия окна.</summary>
    private AL.Data.TraceCondition EngineCondition(TraceCondition c)
        => KeyOf(c.Field) is { } k
            // Условие по группе («Отправитель = Чужие», 18.10.2026) – имена её субъектов (AL.Data.GroupFilter).
            ? new AL.Data.TraceCondition(c.Field.Caption, AL.Data.GroupFilter.Expand(_repo, k.Category, k.Name, WithCurrentSubject(c.Values)) ?? c.Values, k) { Group = c.Group, Negated = c.Negated }
            : new AL.Data.TraceCondition(c.Field.Name, c.Values) { Group = c.Group, Negated = c.Negated };
}
