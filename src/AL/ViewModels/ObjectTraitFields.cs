using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Globalization;
using System.Linq;
using System.Runtime.CompilerServices;
using AL.Data;
using AL.Services;

namespace AL.ViewModels;

/// <summary>Пункт выпадающего словаря свойства названия: код эталона, подпись и какое это свойство.</summary>
public sealed record TraitChoice(int Value, string Text, string Kind)
{
    public bool IsUnknown => Value == ObjectTraits.Unknown;

    public bool IsPiece => Kind == ObjectTraitFields.KindFormat && Value == 1;

    public bool IsWeight => Kind == ObjectTraitFields.KindFormat && Value == 2;

    public bool IsMoney => Kind == ObjectTraitFields.KindFormat && Value == 3;

    public bool IsElementary => Kind == ObjectTraitFields.KindStructure && Value == 1;

    public bool IsComposite => Kind == ObjectTraitFields.KindStructure && Value == 2;

    public bool IsSimple => Kind == ObjectTraitFields.KindMatter && Value == 1;

    public bool IsComplex => Kind == ObjectTraitFields.KindMatter && Value == 2;

    /// <summary>Пункт словаря «Рз» (решение пользователя, 12.09.2026): зарезервировано.</summary>
    public bool IsReserveHeld => Kind == ObjectTraitFields.KindReserve && Value == 1;

    /// <summary>Пункт словаря «Рз»: свободно.</summary>
    public bool IsReserveFree => Kind == ObjectTraitFields.KindReserve && Value == 0;
}

/// <summary>
/// СВОЙСТВА НОВОГО НАЗВАНИЯ ЗАДАЁТ ПОЛЬЗОВАТЕЛЬ (решение пользователя, 11.09.2026).
///
/// Три строки формы — Фт, Сч, Вщ — с выпадающим словарём значков. Ведут себя как прочие свойства
/// названия: у существующего названия значения берутся из эталона и заперты, у нового открыты.
/// Правится только «не известен»: у существующего названия открыты ровно те свойства, которые
/// эталон ещё не знает.
///
/// Правила выбора:
/// • по умолчанию — «не известен»; после операции вопросительного знака не остаётся: Фт точка
///   записи выводит из чисел, Сч/Вщ без выбора записываются элементарным/простым;
/// • составной объект всегда сложный: выбран «составной» — Вщ «сложный» и заперт;
/// • у «Изменить» — нижняя граница: составной не становится элементарным, сложный простым
///   (понижение — через «Расплавить»), а допустимые форматы задаёт окно.
///
/// Используется в «Добавить», «Удалить» (плановое выбытие по названию), «Изменить» (ярлык
/// «Станет») и в «Справочнике объектов».
/// </summary>
public sealed class ObjectTraitFields
{
    public const string KindFormat = "TraitFormat";
    public const string KindStructure = "TraitStructure";
    public const string KindMatter = "TraitMatter";

    /// <summary>
    /// СЛОВАРЬ «Рз» (решение пользователя, 12.09.2026, п. 12 ТЗ): 1 — зарезервировано,
    /// 0 — свободно. Свойством НАЗВАНИЯ резерв не является — но показывается и правится он тем
    /// же способом, выпадающим словарём значков, и незачем заводить ради этого второй.
    /// </summary>
    public const string KindReserve = "TraitReserve";

    /// <summary>Значение словаря «Рз»: объект отложен под основание.</summary>
    public const int ReserveHeld = 1;

    /// <summary>Значение словаря «Рз»: объект свободен.</summary>
    public const int ReserveFree = 0;

    /// <summary>Пункты словаря «Рз»: сперва нынешнее состояние, затем «Свободно».</summary>
    public static IReadOnlyList<TraitChoice> ReserveChoices
        => ChoicesOf(KindReserve, new[] { ReserveHeld, ReserveFree });

    /// <summary>По строке — её набор: окна хранят лишь список полей записи.</summary>
    private static readonly ConditionalWeakTable<FieldEntry, ObjectTraitFields> Owners = new();

    /// <summary>
    /// ПУНКТЫ СЛОВАРЯ — ОДИН И ТОТ ЖЕ СПИСОК на одинаковый набор значений. Пересборка списка у
    /// выпадающего словаря сбрасывает его выбор; одинаковый набор — тот же объект, и поле словарь
    /// не пересобирает.
    /// </summary>
    private static readonly Dictionary<string, IReadOnlyList<TraitChoice>> ChoiceCache = new();

    private static readonly int[] AllFormats = { 1, 2, 3 };

    private readonly int[] _formats;
    private readonly ObjectTraitValues _floor;
    private ObjectTraitValues _etalon;
    private bool _editable = true;
    private bool _applying;

    /// <param name="formats">Допустимые форматы, кроме «не известен» (null — все три).</param>
    /// <param name="floor">Нижняя граница Сч/Вщ («Изменить»): 2 — понижать нельзя, поле заперто.</param>
    public ObjectTraitFields(IReadOnlyCollection<int>? formats = null, ObjectTraitValues floor = default)
    {
        _formats = (formats ?? AllFormats).ToArray();
        _floor = floor;

        Format = new FieldEntry { Name = ObjectTraits.Format, IconKind = KindFormat, IconValue = ObjectTraits.Unknown };
        Structure = new FieldEntry { Name = ObjectTraits.Structure, IconKind = KindStructure, IconValue = ObjectTraits.Unknown };
        Matter = new FieldEntry { Name = ObjectTraits.Matter, IconKind = KindMatter, IconValue = ObjectTraits.Unknown };

        Owners.AddOrUpdate(Format, this);
        Owners.AddOrUpdate(Structure, this);
        Owners.AddOrUpdate(Matter, this);

        Format.PropertyChanged += (_, e) =>
        {
            if (IsUserChange(e))
            {
                Apply();
                FormatChanged?.Invoke();
            }
        };
        Structure.PropertyChanged += (_, e) =>
        {
            if (IsUserChange(e))
            {
                Apply();
            }
        };
        Matter.PropertyChanged += (_, e) =>
        {
            if (IsUserChange(e))
            {
                Apply();
            }
        };

        Apply();
    }

    public FieldEntry Format { get; }

    public FieldEntry Structure { get; }

    public FieldEntry Matter { get; }

    /// <summary>Строки формы в порядке списков объектов: Фт, Сч, Вщ.</summary>
    public IReadOnlyList<FieldEntry> All => new[] { Format, Structure, Matter };

    /// <summary>Формат сменился (выбором или по названию) — окну пора заново запереть числа.</summary>
    public event Action? FormatChanged;

    /// <summary>Набор, которому принадлежит строка из списка полей (null — свойств в списке нет).</summary>
    public static ObjectTraitFields? Of(IEnumerable<FieldEntry> fields)
    {
        foreach (var f in fields)
        {
            if (f.IsTrait && Owners.TryGetValue(f, out var owner))
            {
                return owner;
            }
        }

        return null;
    }

    /// <summary>Выбранные (или взятые из эталона) значения; 0 — не известен.</summary>
    public ObjectTraitValues Values => new(Code(Format), Code(Structure), Code(Matter));

    /// <summary>Эталон названия, по которому заперты поля.</summary>
    public ObjectTraitValues Etalon => _etalon;

    /// <summary>Внутренний измеритель выбранного формата (0 штучный, 1 весовой, 2 денежный; null — не известен).</summary>
    public int? Measure => ObjectTraits.MeasureOfFormat(Code(Format));

    /// <summary>Правка вообще разрешена (окно выбора и просмотры — нет).</summary>
    public bool Editable
    {
        get => _editable;
        set
        {
            if (_editable != value)
            {
                _editable = value;
                Apply();
            }
        }
    }

    /// <summary>
    /// ЭТАЛОН НАЗВАНИЯ: известные значения — в поля и под замок, неизвестные открыты. Значение,
    /// пришедшее от прежнего названия, выбором пользователя не было: стало неизвестным — сброс.
    /// </summary>
    public void SetEtalon(ObjectTraitValues etalon)
    {
        var formatBefore = Code(Format);
        var was = _etalon;
        _etalon = etalon;

        _applying = true;
        try
        {
            if (was.Format != ObjectTraits.Unknown && etalon.Format == ObjectTraits.Unknown)
            {
                Format.IconValue = ObjectTraits.Unknown;
            }

            if (was.Structure != ObjectTraits.Unknown && etalon.Structure == ObjectTraits.Unknown)
            {
                Structure.IconValue = ObjectTraits.Unknown;
            }

            if (was.Matter != ObjectTraits.Unknown && etalon.Matter == ObjectTraits.Unknown)
            {
                Matter.IconValue = ObjectTraits.Unknown;
            }
        }
        finally
        {
            _applying = false;
        }

        Apply();

        if (Code(Format) != formatBefore)
        {
            FormatChanged?.Invoke();
        }
    }

    /// <summary>
    /// Эталон по названию (одним обращением к базе). Название валюты — денежное, элементарное и
    /// простое, даже если объектов под ним ещё не было: деньги не собирают и не сплавляют.
    /// </summary>
    public void SetEtalonForName(IReferenceRepository repo, string? name, IReadOnlyCollection<string>? currencyNames)
    {
        var normalized = TextNorm.Normalize(name ?? string.Empty);
        ObjectTraitValues etalon = default;
        if (normalized.Length > 0)
        {
            try
            {
                etalon = repo.GetObjectTraitsByName(normalized) ?? default;
            }
            catch
            {
                // не прочиталось — свойства открыты, а запись сверит их с эталоном сама
                etalon = default;
            }

            if (ObjectNumericRule.IsCurrencyName(currencyNames, normalized))
            {
                etalon = new ObjectTraitValues(
                    etalon.Format != ObjectTraits.Unknown ? etalon.Format : 3,
                    etalon.Structure != ObjectTraits.Unknown ? etalon.Structure : 1,
                    etalon.Matter != ObjectTraits.Unknown ? etalon.Matter : 1);
            }
        }

        SetEtalon(etalon);
    }

    /// <summary>Подпись значения (для словаря и сообщений).</summary>
    public static string TextOf(string kind, int value) => kind == KindReserve
        // У РЕЗЕРВА НОЛЬ — ЭТО «СВОБОДНО», а не «не известен»: значений у поля всего два.
        ? (value == ReserveHeld ? "Зарезервировано" : "Свободно")
        : value == ObjectTraits.Unknown
        ? "Не известен"
        : kind switch
        {
            KindFormat => value switch { 1 => "Штучный", 2 => "Весовой", _ => "Денежный" },
            KindStructure => value == 2 ? "Составной" : "Элементарный",
            _ => value == 2 ? "Сложный" : "Простой"
        };

    /// <summary>Полный словарь свойства — для ячеек «Справочника объектов».</summary>
    public static IReadOnlyList<TraitChoice> FullChoices(string kind)
        => ChoicesOf(kind, kind == KindFormat ? new[] { 0, 1, 2, 3 } : new[] { 0, 1, 2 });

    private bool IsUserChange(PropertyChangedEventArgs e)
        => e.PropertyName == nameof(FieldEntry.IconValue) && !_applying;

    private void Apply()
    {
        _applying = true;
        try
        {
            ApplyOne(Format, _etalon.Format, new[] { 0 }.Concat(_formats).ToList(), forced: null);

            // Сч: у «Изменить» составной не понижается; эталон знает «простой» — составным (а он
            // всегда сложный) название быть не может.
            var structures = new List<int> { 0 };
            if (_floor.Structure < 2)
            {
                structures.Add(1);
            }

            if (_etalon.Matter != 1)
            {
                structures.Add(2);
            }

            // «СОСТАВНОЙ» И «СЛОЖНЫЙ» НЕ РЕДАКТИРУЮТСЯ (решение пользователя, 14.09.2026): нижняя
            // граница «Изменить» — не только запрет понижения, но и замок. Прежде у составного
            // оставался словарь «не известен / составной», и выбор «не известен» выглядел
            // понижением. Элементарный повышается до составного, обратно — нет.
            ApplyOne(Structure, _etalon.Structure, structures, forced: _floor.Structure == 2 ? 2 : null);

            // Вщ: составной объект всегда сложный; сложный по нижней границе — заперт.
            var matters = new List<int> { 0 };
            if (_floor.Matter < 2)
            {
                matters.Add(1);
            }

            matters.Add(2);
            ApplyOne(Matter, _etalon.Matter, matters,
                forced: Code(Structure) == 2 || _floor.Matter == 2 ? 2 : null);
        }
        finally
        {
            _applying = false;
        }
    }

    private void ApplyOne(FieldEntry field, int known, IReadOnlyList<int> allowed, int? forced)
    {
        var locked = !_editable || known != ObjectTraits.Unknown || forced is not null;
        if (known != ObjectTraits.Unknown)
        {
            field.IconValue = known;
        }
        else if (forced is int value)
        {
            field.IconValue = value;
        }

        // ЗАПЕРТОМУ — ПОЛНЫЙ СЛОВАРЬ: значение, которого нет среди пунктов, словарь стёр бы.
        var full = field.IconKind == KindFormat ? new[] { 0, 1, 2, 3 } : new[] { 0, 1, 2 };
        field.TraitChoices = ChoicesOf(field.IconKind!, locked ? full : allowed);

        if (!locked && !allowed.Contains(Code(field)))
        {
            field.IconValue = ObjectTraits.Unknown;
        }

        field.IsReadOnly = locked;
    }

    private static IReadOnlyList<TraitChoice> ChoicesOf(string kind, IReadOnlyList<int> values)
    {
        var key = kind + ":" + string.Join(",", values);
        lock (ChoiceCache)
        {
            if (!ChoiceCache.TryGetValue(key, out var list))
            {
                list = values.Select(v => new TraitChoice(v, TextOf(kind, v), kind)).ToList();
                ChoiceCache[key] = list;
            }

            return list;
        }
    }

    private static int Code(FieldEntry field)
        => field.IconValue is null ? ObjectTraits.Unknown : Convert.ToInt32(field.IconValue, CultureInfo.InvariantCulture);
}
