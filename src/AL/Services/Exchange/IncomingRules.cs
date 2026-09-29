using System;
using System.Collections.Generic;
using System.Linq;
using AL.Data;

namespace AL.Services.Exchange;

/// <summary>
/// ПРАВИЛА ПРИЁМА ПРИСЛАННЫХ ОБЪЕКТОВ (решение пользователя, 25.09.2026; прежде жили в пакетном
/// обмене и пропали вместе с ним 07.09.2026). Применяются к получаемой стороне сделки перед её
/// исполнением (см. <see cref="DealFlow.Execute"/>):
///
/// 1) СИНОНИМЫ – сперва: присланное название и значения свойств переводятся в наши основные
///    значения, и уже затем идёт сверка;
/// 2) СВОЙСТВА НАЗВАНИЯ (Фт, Сч, Вщ) у контрагента могут расходиться с нашим эталоном – правило
///    единства одноимённых у каждой базы своё. Как поступить, решает параметр «При получении от
///    контрагента объекта с другими свойствами» (общий либо индивидуальный у контрагента):
///    • «записывать за объектом наши свойства» – объект регистрируется под тем же названием с
///      НАШИМИ свойствами; при другом измерителе величина переводится коэффициентом нашего
///      названия (штучный ↔ весовой), без коэффициента – отказ с объяснением;
///    • «принимать объект под другим названием» – к названию приписывается 2, 3… до первого
///      свободного либо совместимого (тёзка с теми же или неизвестными свойствами годится: туда же
///      лягут и следующие поставки), и объект регистрируется с присланными свойствами;
/// 3) ПОЛЬЗОВАТЕЛЬСКИЕ СВОЙСТВА названия: у нового названия пишутся присланные значения, у
///    известного – только в пустые (наши значения не перезаписываются). Свойства, которого у нас
///    нет, заводится лишь при галочке «Создавать новые свойства, указанные в документах
///    контрагентов»; без неё оно пропускается.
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
    /// измерителя – <see cref="InvalidOperationException"/> с объяснением (сделка не исполняется).
    /// </summary>
    public static List<PlannedExchangeItem> Apply(IReferenceRepository repo, IEnumerable<DealItem> items,
        bool rename, bool createFields)
    {
        var columns = new HashSet<string>(UserColumns(repo), StringComparer.OrdinalIgnoreCase);
        var result = new List<PlannedExchangeItem>();
        foreach (var source in items)
        {
            var name = Resolve(NameColumn, TextNorm.Normalize(source.Name));
            var fields = source.Fields
                .Select(f => (Name: TextNorm.Normalize(f.Name), Value: Resolve(TextNorm.Normalize(f.Name), TextNorm.Normalize(f.Value))))
                .Where(f => f.Name.Length > 0 && f.Value.Length > 0 && IsUserColumnName(f.Name))
                .ToList();

            var item = DealFlow.ToItem(source) with { Name = name };
            var theirs = new ObjectTraitValues(ObjectTraits.FormatOfMeasure(item.TypeField), source.Structure, source.Matter);
            var ours = repo.GetObjectTraitsByName(name);

            string target = name;
            var traits = theirs;
            if (ours is { } known && Conflicts(known, theirs))
            {
                if (rename)
                {
                    target = FreeName(repo, name, theirs);
                    DebugLog.Write($"приём: «{name}» с другими свойствами принят как «{target}»");
                }
                else
                {
                    item = Convert(repo, item, known);
                    traits = known; // наши свойства – из эталона
                    DebugLog.Write($"приём: «{name}» записан с нашими свойствами");
                }
            }

            EnsureColumns(repo, columns, fields, createFields);
            WriteRecord(repo, target, fields.Where(f => columns.Contains(f.Name)).ToList());
            result.Add(item with { Name = target, Traits = traits });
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

    /// <summary>«Название 2», «Название 3»… – первое свободное либо с совместимыми свойствами.</summary>
    private static string FreeName(IReferenceRepository repo, string name, ObjectTraitValues theirs)
    {
        for (var n = 2; n < 10000; n++)
        {
            var candidate = $"{name} {n}";
            if (repo.GetObjectTraitsByName(candidate) is not { } other || !Conflicts(other, theirs))
            {
                return candidate;
            }
        }

        return $"{name} {Guid.NewGuid():N}";
    }

    /// <summary>
    /// ВЕЛИЧИНА – В НАШ ИЗМЕРИТЕЛЬ. Штучный ↔ весовой – коэффициентом нашего названия
    /// (у штучного – «К→М», масса одной штуки; у весового – «М→К», штук в единице массы).
    /// Деньги ни во что не переводятся. Коэффициента нет – отказ: число выдумывать нельзя.
    /// </summary>
    private static PlannedExchangeItem Convert(IReferenceRepository repo, PlannedExchangeItem item, ObjectTraitValues ours)
    {
        var target = ObjectTraits.MeasureOfFormat(ours.Format);
        if (target is null || target == item.TypeField)
        {
            return item;
        }

        var factors = repo.FactorsOfName(item.Name);
        if (item.TypeField == 1 && target == 0)
        {
            // Пришла масса, у нас штучный: штук = масса / масса одной штуки.
            if (factors?.ToMass is > 0d and var perPiece)
            {
                var qty = Math.Round(item.Magnitude / (decimal)perPiece, MidpointRounding.AwayFromZero);
                if (qty >= 1m)
                {
                    DebugLog.Write($"приём: «{item.Name}» {item.Magnitude} (масса) → {qty} шт. по К→М {perPiece}");
                    return item with { TypeField = 0, Magnitude = qty };
                }
            }

            throw new InvalidOperationException(Lang.F(
                "«{0}» прислан весовым, а у вас он штучный. Чтобы перевести массу в штуки, укажите у него в «Справочнике объектов» коэффициент «К→М» (масса одной штуки) и исполните документ снова.",
                item.Name));
        }

        if (item.TypeField == 0 && target == 1)
        {
            // Пришли штуки, у нас весовой: масса = штук / штук в единице массы.
            if (factors?.ToQty is > 0d and var perMass)
            {
                var mass = Math.Round(item.Magnitude / (decimal)perMass, 3, MidpointRounding.AwayFromZero);
                if (mass > 0m)
                {
                    DebugLog.Write($"приём: «{item.Name}» {item.Magnitude} шт. → {mass} (масса) по М→К {perMass}");
                    return item with { TypeField = 1, Magnitude = mass };
                }
            }

            throw new InvalidOperationException(Lang.F(
                "«{0}» прислан штучным, а у вас он весовой. Чтобы перевести штуки в массу, укажите у него в «Справочнике объектов» коэффициент «М→К» (количество в единице массы) и исполните документ снова.",
                item.Name));
        }

        throw new InvalidOperationException(Lang.F(
            "«{0}»: в документе это {1} объект, а у вас – {2}; денежный объект в другой измеритель не переводится. Примите объект под другим названием («Параметры системы» либо индивидуальные настройки контрагента).",
            item.Name, ObjectTraits.FormatWord(ObjectTraits.FormatOfMeasure(item.TypeField)), ObjectTraits.FormatWord(ours.Format)));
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

    /// <summary>Пользовательские свойства справочника объектов (без названия, цены, коэффициентов, Фт/Сч/Вщ).</summary>
    private static IEnumerable<string> UserColumns(IReferenceRepository repo)
        => repo.GetColumnNames(Catalog).Where(IsUserColumnName);

    private static bool IsUserColumnName(string name)
        => !string.Equals(name, "ID", StringComparison.OrdinalIgnoreCase)
           && !string.Equals(name, NameColumn, StringComparison.OrdinalIgnoreCase)
           && !ObjectTraits.IsTrait(name)
           && !PriceCatalog.IsService(name)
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
