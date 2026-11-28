using AL.Data;

namespace AL.Services.Exchange;

/// <summary>
/// ПРАВИЛА ПРИЁМА ПРИСЛАННЫХ ОБЪЕКТОВ (решение пользователя, 25.09.2026; прежде жили в пакетном
/// обмене и пропали вместе с ним 07.09.2026). С 12.10.2026 применяются к объектам полученного извещения перед
/// оформлением получения по нему (см. <see cref="DealFlow.SamplesOf"/>):
///
/// 1) СИНОНИМЫ – сперва: присланное название и значения свойств переводятся в наши основные
///    значения, и уже затем идёт сверка;
/// 2) СВОЙСТВА НАЗВАНИЯ (Фт, Сч, Вщ) у контрагента могут расходиться с нашим эталоном – правило
///    единства одноимённых у каждой базы своё. Как поступить, решает параметр «При получении от
///    контрагента объекта с другими свойствами» (общий либо индивидуальный у контрагента):
///    • «записывать за объектом наши свойства» – объект регистрируется под тем же названием с
///      НАШИМИ свойствами; при другом измерителе величина переводится коэффициентом нашего
///      названия (любой прямой пары измерителей: К↔М, М↔П, К↔П, М↔О, К↔О,
///      М↔Д, К↔Д; деньги не переводятся), без коэффициента – отказ с объяснением;
///    • «принимать объект под другим названием» – к названию приписывается 2, 3… до первого
///      свободного либо совместимого (тёзка с теми же или неизвестными свойствами годится: туда же
///      лягут и следующие поставки), и объект регистрируется с присланными свойствами;
///    различающиеся заполненные пользовательские свойства названия также вызывают переименование;
///    окно получения запрашивает собственное число при другом измерителе (requestNumber), без автопересчёта;
/// 3) ПОЛЬЗОВАТЕЛЬСКИЕ СВОЙСТВА названия: у нового названия пишутся присланные значения, у
///    известного – только в пустые (наши значения не перезаписываются). Свойства, которого у нас
///    нет, заводится лишь при галочке «Создавать новые свойства, указанные в извещениях
///    контрагентов»; без неё оно пропускается. Значения пишет само получение (окно «Получить»), известному
///    названию пустые свойства дописывает <see cref="FillEmpty"/> после записи.
/// </summary>
public static class IncomingRules
{
    private const string Catalog = ObjectTraits.Table;
    private const string NameColumn = "Название";

    /// <summary>Правила приёма от контрагента: индивидуальные, если заданы, иначе общие.</summary>
    public static (bool Rename, bool CreateFields) RulesFor(IReferenceRepository repo, int counterpartyId)
    {
        try
        {
            if (repo.GetSubjectSettings(counterpartyId) is { Individual: true } own)
            {
                return (own.Rename, own.CreateFields);
            }
        }
        catch (Exception ex)
        {
            DebugLog.Write($"правила приёма контрагента {counterpartyId} не прочитаны: {ex.Message}");
        }

        return (UserSettings.Current.RenameConflictingObjects, UserSettings.Current.CreatePacketFields);
    }

    /// <summary>
    /// Принять присланные объекты: вернуть их такими, какими они встанут в наш учёт (название,
    /// измеритель, свойства), и подготовить справочник (названия, свойства). Сбой перевода
    /// измерителя – <see cref="InvalidOperationException"/> с объяснением. <paramref name="requestNumber"/> = true –
    /// другой измеритель оставляется в исходных данных: окно попросит число в нашем измерителе.
    /// <paramref name="writeRecords"/> = false – записи
    /// справочника не пишутся (их запишет окно получения), заводятся лишь недостающие свойства.
    /// </summary>
    public static List<PlannedExchangeItem> Apply(IReferenceRepository repo, IEnumerable<DealItem> items,
        bool rename, bool createFields, bool writeRecords = true, bool requestNumber = false)
    {
        var columns = new HashSet<string>(UserColumns(repo), StringComparer.OrdinalIgnoreCase);
        // Также учитываем уже подобранные названия этого извещения: записи появятся
        // только после подтверждения окна, но разные сорта уже нельзя смешивать.
        var states = new Dictionary<string, IncomingState>(StringComparer.OrdinalIgnoreCase);
        IncomingState StateOf(string name)
        {
            if (states.TryGetValue(name, out var cached)) return cached;
            var values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            var traits = repo.GetObjectTraitsByName(name);
            if (traits is not null && columns.Count > 0)
            {
                var table = repo.Query($"SELECT * FROM [{Catalog}] WHERE [{NameColumn}] = ?", new object?[] { name });
                if (table.Rows.Count > 0)
                    foreach (var column in columns)
                        if (table.Columns.Contains(column) && table.Rows[0][column] is not System.DBNull)
                            values[column] = Resolve(column, TextNorm.Normalize(table.Rows[0][column]?.ToString()));
            }
            return states[name] = new IncomingState(traits, values);
        }
        var result = new List<PlannedExchangeItem>();
        foreach (var source in items)
        {
            var name = Resolve(NameColumn, TextNorm.Normalize(source.Name));
            var fields = source.Fields
                .Select(f => (Name: TextNorm.Normalize(f.Name), Value: Resolve(TextNorm.Normalize(f.Name), TextNorm.Normalize(f.Value))))
                .Where(f => f.Name.Length > 0 && f.Value.Length > 0 && IsUserColumnName(f.Name))
                .ToList();

            var item = DealFlow.ToItem(source) with { Name = name };
            var state = StateOf(name);
            var ours = state.Traits;

            // ФОРМАТ ОТПРАВИТЕЛЯ – из «фт» документа (абстрактный по числам не виден, 04.10.2026); нет его
            // (документ прежней версии) – по числам, причём количество у нашего абстрактного названия
            // считается абстрактным: прежняя программа его иначе передать не могла.
            var theirFormat = source.Format != ObjectTraits.Unknown
                ? source.Format
                : item.TypeField == Measures.Qty.Code && ours is { } o && ObjectTraits.IsAbstract(o.Format)
                    ? ObjectTraits.AbstractFormat
                    : ObjectTraits.FormatOfMeasure(item.TypeField);
            var theirs = new ObjectTraitValues(theirFormat, source.Structure, source.Matter);

            string target = name;
            var traits = theirs;
            if (ours is { } known && (Conflicts(known, theirs) || PropertyConflicts(state, fields)))
            {
                if (rename)
                {
                    target = FreeName(name, theirs, fields, StateOf);
                    DebugLog.Write($"приём: «{name}» с другими свойствами принят как «{target}»");
                }
                else
                {
                    // Абстрактный в другой формат не переводится и другой в абстрактный – тоже (04.10.2026).
                    if (ObjectTraits.IsAbstract(known.Format) != ObjectTraits.IsAbstract(theirs.Format))
                    {
                        throw new InvalidOperationException(Lang.F(
                            "«{0}»: в извещении это {1} объект, а у вас – {2}; абстрактный объект в другой формат не переводится. Примите объект под другим названием («Параметры системы» либо индивидуальные настройки контрагента).",
                            name, Lang.T(ObjectTraits.FormatWord(theirs.Format)), Lang.T(ObjectTraits.FormatWord(known.Format))));
                    }

                    // В окне получения другой измеритель требует собственного числа.
                    // Сохраняем исходное поле: SetNumber заметит, что оно заперто нашим
                    // эталоном, оставит «Число» пустым и направит туда пользователя.
                    if (!requestNumber) item = Convert(repo, item, known);
                    traits = known; // наши свойства – из эталона
                    DebugLog.Write($"приём: «{name}» записан с нашими свойствами");
                }
            }

            EnsureColumns(repo, columns, fields, createFields);
            if (writeRecords)
            {
                WriteRecord(repo, target, fields.Where(f => columns.Contains(f.Name)).ToList());
            }
            result.Add(item with { Name = target, Traits = traits });
            var accepted = StateOf(target);
            foreach (var (field, value) in fields.Where(f => columns.Contains(f.Name)))
                if (!accepted.Values.TryGetValue(field, out var previous) || previous.Length == 0)
                    accepted.Values[field] = value;
            var previousTraits = accepted.Traits ?? default;
            states[target] = accepted with { Traits = new ObjectTraitValues(
                previousTraits.Format == ObjectTraits.Unknown ? traits.Format : previousTraits.Format,
                previousTraits.Structure == ObjectTraits.Unknown ? traits.Structure : previousTraits.Structure,
                previousTraits.Matter == ObjectTraits.Unknown ? traits.Matter : previousTraits.Matter) };
        }

        return result;
    }

    /// <summary>Расходятся ли свойства: хоть одно известно у обоих и отличается.</summary>
    public static bool Conflicts(ObjectTraitValues ours, ObjectTraitValues theirs)
    {
        static bool Differ(int a, int b) => a != ObjectTraits.Unknown && b != ObjectTraits.Unknown && a != b;
        return Differ(ours.Format, theirs.Format) || Differ(ours.Structure, theirs.Structure)
               || Differ(ours.Matter, theirs.Matter);
    }

    private sealed record IncomingState(ObjectTraitValues? Traits, Dictionary<string, string> Values);

    private static bool PropertyConflicts(IncomingState state, IReadOnlyList<(string Name, string Value)> fields)
        => fields.Any(f => state.Values.TryGetValue(f.Name, out var value) && value.Length > 0
            && !string.Equals(value, f.Value, StringComparison.OrdinalIgnoreCase));

    /// <summary>«Название 2», «Название 3»… – первое свободное либо с совместимыми свойствами.</summary>
    private static string FreeName(string name, ObjectTraitValues theirs,
        IReadOnlyList<(string Name, string Value)> fields, Func<string, IncomingState> stateOf)
    {
        for (var n = 2; n < 10000; n++)
        {
            var candidate = $"{name} {n}";
            var state = stateOf(candidate);
            if ((state.Traits is not { } other || !Conflicts(other, theirs)) && !PropertyConflicts(state, fields))
            {
                return candidate;
            }
        }

        return $"{name} {Guid.NewGuid():N}";
    }

    /// <summary>
    /// ВЕЛИЧИНА – В НАШ ИЗМЕРИТЕЛЬ: любым ПРЯМЫМ коэффициентом нашего названия (этап 4 «новых
    /// измерителей»: К↔М, М↔П, К↔П, М↔О, К↔О, М↔Д, К↔Д). Значение коэффициента – от нашего
    /// измерителя (сколько единиц присланного на единицу нашего), поэтому наша величина =
    /// присланная ÷ коэффициент: у штучного «К↔М» – масса одной штуки, у весового – штук в единице
    /// массы. Деньги ни во что не переводятся; пары нет (объём ↔ длина) либо коэффициент не задан –
    /// отказ: число выдумывать нельзя.
    /// </summary>
    private static PlannedExchangeItem Convert(IReferenceRepository repo, PlannedExchangeItem item, ObjectTraitValues ours)
    {
        var target = ObjectTraits.MeasureOfFormat(ours.Format);
        if (target is null || target == item.TypeField)
        {
            return item;
        }

        var theirs = Measures.ByCode(item.TypeField);
        var mine = Measures.ByCode(target.Value);
        if (theirs.IsMoney || mine.IsMoney)
        {
            throw new InvalidOperationException(Lang.F(
                "«{0}»: в извещении это {1} объект, а у вас – {2}; денежный объект в другой измеритель не переводится. Примите объект под другим названием («Параметры системы» либо индивидуальные настройки контрагента).",
                item.Name, Lang.T(theirs.Word), Lang.T(mine.Word)));
        }

        // С КОЛИЧЕСТВОМ ПЕРЕВОДА У НАЗВАНИЯ НЕТ (решение пользователя, 13.10.2026): коэффициент такого перевода принадлежит паре
        // «исходный → итоговый» (из 1 кг муки – 20 пирожков или 1 торт), а здесь превращения нет – только отказ.
        if (Factors.PairBetween(mine, theirs) is not null)
        {
            throw new InvalidOperationException(Lang.F(
                "«{0}»: в извещении это {1} объект, а у вас – {2}; количество в другой измеритель однозначно не переводится. Примите объект под другим названием («Параметры системы» либо индивидуальные настройки контрагента).",
                item.Name, Lang.T(theirs.Word), Lang.T(mine.Word)));
        }

        if (Factors.Between(mine, theirs) is not { } pair)
        {
            // Объём, длина и площадь между собой не переводятся (решение пользователя).
            throw new InvalidOperationException(Lang.F(
                "«{0}»: в извещении это {1} объект, а у вас – {2}; перевод между этими измерителями не предусмотрен. Примите объект под другим названием («Параметры системы» либо индивидуальные настройки контрагента).",
                item.Name, Lang.T(theirs.Word), Lang.T(mine.Word)));
        }

        if (repo.FactorsOfName(item.Name)?.To(mine, theirs) is > 0d and var per)
        {
            // Штук – целое число и не меньше одной; прочее – до хранимой точности измерителя.
            var value = mine.Round(item.Magnitude / (decimal)per);
            if (value >= mine.Epsilon)
            {
                DebugLog.Write($"приём: «{item.Name}» {item.Magnitude} ({theirs.Field}) → {value} ({mine.Field}) по {pair.Column} {per}");
                return item with { TypeField = mine.Code, Magnitude = value };
            }
        }

        throw new InvalidOperationException(Lang.F(
            "«{0}» прислан как {1} объект, а у вас он {2}. Чтобы перевести величину, укажите у него в «Свойствах объектов» коэффициент «{3}» (сколько единиц поля «{4}» приходится на единицу поля «{5}») и оформите получение снова.",
            item.Name, Lang.T(theirs.Word), Lang.T(mine.Word), pair.Column, Lang.T(theirs.Field), Lang.T(mine.Field)));
    }

    /// <summary>Завести недостающие свойства (только при галочке «Создавать новые свойства…»).</summary>
    private static void EnsureColumns(IReferenceRepository repo, HashSet<string> columns,
        IEnumerable<(string Name, string Value)> fields, bool createFields)
    {
        foreach (var (field, _) in fields)
        {
            if (columns.Contains(field))
            {
                continue;
            }

            if (!createFields)
            {
                DebugLog.Write($"приём: свойство «{field}» у нас не заведено и не создаётся (галочка снята)");
                continue;
            }

            // Имя, занятое полем другого справочника, не годится: одноимённые поля не допускаются.
            if (repo.CharacteristicNameExists(field))
            {
                DebugLog.Write($"приём: свойство «{field}» не создано – имя занято в другом справочнике");
                continue;
            }

            try
            {
                repo.AddTextColumn(new ReferenceTableOptions { TableName = Catalog }, field);
                columns.Add(field);
                DebugLog.Write($"приём: создано свойство «{field}» в «Справочнике объектов»");
            }
            catch (Exception ex)
            {
                DebugLog.Write($"приём: свойство «{field}» не создано: {ex.Message}");
            }
        }
    }

    /// <summary>
    /// Запись названия: новое – заводится с присланными значениями; известное – значения
    /// дописываются только в пустые свойства (наши не перезаписываются).
    /// </summary>
    private static void WriteRecord(IReferenceRepository repo, string name, IReadOnlyList<(string Name, string Value)> fields)
    {
        var id = repo.FindId(Catalog, NameColumn, name);
        if (id is null)
        {
            var values = fields.ToDictionary(f => f.Name, f => (object?)f.Value, StringComparer.OrdinalIgnoreCase);
            values[NameColumn] = name;
            repo.InsertReturningId(Catalog, values);
            return;
        }

        foreach (var (field, value) in fields)
        {
            if (repo.FillCatalogValueIfEmpty(System.Convert.ToInt32(id), field, value))
            {
                DebugLog.Write($"приём: у «{name}» заполнено свойство «{field}»");
            }
        }
    }

    /// <summary>
    /// ИЗВЕСТНОМУ НАЗВАНИЮ – ПРИСЛАННЫЕ ЗНАЧЕНИЯ В ПУСТЫЕ СВОЙСТВА (правило 3, после записи получения по извещению):
    /// окно у известного названия свойства запирает, и записать их могло только это. Наши значения не перезаписываются.
    /// </summary>
    public static void FillEmpty(IReferenceRepository repo, string name, IReadOnlyDictionary<string, string>? values)
    {
        if (values is null || values.Count == 0 || repo.FindId(Catalog, NameColumn, name) is not { } id)
        {
            return;
        }

        var columns = new HashSet<string>(UserColumns(repo), StringComparer.OrdinalIgnoreCase);
        foreach (var (field, value) in values)
        {
            var f = TextNorm.Normalize(field);
            if (!columns.Contains(f))
            {
                continue;
            }

            if (repo.FillCatalogValueIfEmpty(System.Convert.ToInt32(id), f, Resolve(f, TextNorm.Normalize(value))))
            {
                DebugLog.Write($"приём: у «{name}» заполнено свойство «{f}»");
            }
        }
    }

    /// <summary>Пользовательские свойства справочника объектов (без названия, цены, коэффициентов, Фт/Сч/Вщ).</summary>
    private static IEnumerable<string> UserColumns(IReferenceRepository repo)
        => repo.GetColumnNames(Catalog).Where(IsUserColumnName);

    private static bool IsUserColumnName(string name)
        => !string.Equals(name, "ID", StringComparison.OrdinalIgnoreCase)
           && !string.Equals(name, NameColumn, StringComparison.OrdinalIgnoreCase)
           && !ObjectTraits.IsHiddenColumn(name)
           && !PriceCatalog.IsHiddenInOperations(name)
           && name.IndexOfAny(new[] { '[', ']', '.', '!', '`' }) < 0;

    /// <summary>Синоним → основное значение (синонимы ведутся по имени поля).</summary>
    private static string Resolve(string field, string value)
    {
        if (SynonymBook.TryResolve(field, value, out var main) && !string.IsNullOrWhiteSpace(main))
        {
            DebugLog.Write($"синоним в присланном: поле «{field}» «{value}» → «{main}»");
            return main.Trim();
        }

        return value;
    }
}
