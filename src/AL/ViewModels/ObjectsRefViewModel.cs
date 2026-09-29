using System;
using System.Collections.Generic;
using System.Data;
using System.Linq;
using AL.Data;
using AL.Services;
using Microsoft.Extensions.Options;

namespace AL.ViewModels;

/// <summary>
/// Справочник объектов (поле «Название» уникально).
///
/// Здесь же живёт служебное поле «Цена» (см. <see cref="PriceCatalog"/>): цена задаётся прямо
/// при добавлении объекта, проверяется как денежное значение, а КАЖДОЕ заданное значение
/// пишется в журнал «Архив цен» с текущим моментом. Архив открывается кнопкой этого окна.
/// </summary>
public sealed class ObjectsRefViewModel : ReferenceTableViewModel
{
    /// <summary>
    /// Что записать в журнал после успешного сохранения (название и новая цена). СПИСОК, а не
    /// одна запись: добавление по ярлыкам заводит несколько объектов за одно сохранение, и
    /// цена каждого должна попасть в журнал.
    /// </summary>
    private readonly List<(string Name, decimal? Price, double? ToMass, double? ToQty)> _pendingPrices = new();

    public ObjectsRefViewModel(
        IOptions<DatabaseOptions> options,
        IReferenceRepository repository,
        IDialogService dialog,
        IShellHost shell)
        : base("Объекты", options.Value.Tables["Objects"], repository, dialog, shell)
    {
    }

    /// <summary>Заголовок корневого справочника в общей схеме нумерации.</summary>
    public override string HeaderText => "1. Справочник объектов";

    /// <summary>Кнопка «Архив цен»: здесь — всегда (журнал ведётся по объектам этого справочника).
    /// Само открытие — общее, в базовом классе (им пользуется и словарь валют).</summary>
    public override bool ShowPriceArchiveButton => true;

    // ==================== Свойства названия: Тип, Сч, Вщ ====================
    //
    // По правилу единства одноимённых объектов свойства принадлежат НАЗВАНИЮ, а не отдельной
    // куче: «Ящик» всюду в Системе либо составной, либо нет. Значит, их место и здесь, где
    // название заводится, — а не только в таблицах объектов. Столбцы служебные («__…»): в базе
    // их нет, они вычисляются ПО ВСЕМ объектам названия — и живым, и выбывшим — при каждом
    // чтении справочника: свойства принадлежат названию, а не текущему остатку.
    //
    // ЗНАЧЕНИЯ: измеритель — 0 штучный, 1 весовой, 2 денежный; «Сч»/«Вщ» — 0 нет, 1 да;
    // −1 ВЕЗДЕ — НЕ ОПРЕДЕЛЕНО: название в справочнике есть, а объектов под ним не заводили,
    // и определять свойства не по чему. В таком случае во всех трёх столбцах стои́т ЗНАК
    // ВОПРОСА (прежний кружок из точек за ненадобностью убран).

    /// <summary>Служебный столбец «Тип» (измеритель названия).</summary>
    public const string TraitType = "__Тип";

    /// <summary>Служебный столбец «Сч» («Составной» названия).</summary>
    public const string TraitComposite = "__Сч";

    /// <summary>Служебный столбец «Вщ» («Сложный» названия).</summary>
    public const string TraitComplex = "__Вщ";

    /// <summary>
    /// Служебный признак: свойства взяты у ЖИВОГО объекта (1) или у выбывшего (0). НЕ
    /// ПОКАЗЫВАЕТСЯ.
    ///
    /// ⚠️ ОТБОРУ «Добавить» БОЛЬШЕ НЕ СЛУЖИТ (замечено пользователем). Прежде «живых нет»
    /// приравнивалось к «свойства не определены», и название полностью разобранного составного
    /// снова показывалось в выборе — со значком составного, под отбором «элементарный и
    /// простой». Отбор выглядел неработающим, и справедливо: окно обязано показывать то, что
    /// обещает. Признак оставлен: он говорит, у живого ли объекта взяты свойства, и это может
    /// пригодиться показу.
    /// </summary>
    public const string TraitLive = "__Жив";

    /// <summary>
    /// СТОЛБЦЫ ЦЕНЫ И КОЭФФИЦИЕНТОВ — ПЕРЕД ЧТЕНИЕМ. У баз, начатых до их появления, столбцов
    /// нет вовсе, и справочник молча показывал бы справочник без служебных полей (программа
    /// при запуске базу не правит — см. App.OnStartup). Спрашиваем один раз за сеанс.
    /// </summary>
    protected override void OnBeforeLoad() => Repository.EnsureFactorColumns();

    /// <summary>Дописать служебные столбцы свойств и заполнить их по объектам названия.</summary>
    protected override void OnDataLoaded(DataTable data)
    {
        foreach (var name in new[] { TraitType, TraitComposite, TraitComplex, TraitLive })
        {
            if (!data.Columns.Contains(name))
            {
                data.Columns.Add(name, typeof(int));
            }
        }

        var traits = Repository.GetCatalogObjectTraits();
        var idColumn = Table.IdColumn;
        if (!data.Columns.Contains(idColumn))
        {
            return;
        }

        foreach (DataRow row in data.Rows)
        {
            var id = row[idColumn] is null or DBNull ? 0 : Convert.ToInt32(row[idColumn]);

            // Под этим названием объектов не заводили вовсе — свойства НЕ ОПРЕДЕЛЕНЫ (−1).
            var measure = -1;
            var composite = -1;
            var complex = -1;
            var live = 0;
            if (id > 0 && traits.TryGetValue(id, out var t))
            {
                measure = t.Measure;
                composite = t.Composite;
                complex = t.Complex;
                live = t.Live ? 1 : 0;
            }

            row[TraitType] = measure;
            row[TraitComposite] = composite;
            row[TraitComplex] = complex;
            row[TraitLive] = live;
        }

        // Столбцы заполнены программно — иначе таблица считалась бы изменённой и
        // «Сохранить» ушло бы в базу с пустой правкой.
        data.AcceptChanges();
    }

    /// <summary>
    /// «УДАЛИТЬ» ЗАПИСЬ, ЗА КОТОРОЙ ОСТАЛИСЬ ОДНИ ОТМЕНЁННЫЕ ОБЪЕКТЫ (решение пользователя,
    /// 11.09.2026). Отмена объект не стирает, а снимает, и запись справочника остаётся занятой —
    /// удалить её нельзя, а свойства (формат, составность, вещественность) закреплены за
    /// названием навсегда. Опечатка при первой записи («весовой» вместо «штучный»), замеченная и
    /// отменённая, иначе заперла бы название. Запись не удаляем (на неё ссылается история
    /// отменённой операции), а сбрасываем её свойства — для пользователя это то же «удалить и
    /// завести заново».
    /// </summary>
    protected override string? ReleaseUsedRecord(DataRow row, object id)
    {
        if (!Repository.ResetObjectTraitsIfOnlyUndone(Convert.ToInt32(id)))
        {
            return null;
        }

        var name = row[Table.UniqueColumn]?.ToString() ?? string.Empty;
        return Lang.F("«{0}»: объекты с этим названием создавались только отменёнными операциями. "
            + "Запись оставлена в справочнике (на неё ссылается история), а свойства названия "
            + "сброшены – его можно использовать заново с любыми свойствами.", name);
    }

    // ==================== Правка свойств названия (решение пользователя, 11.09.2026) ====================
    //
    // Свойства названия (Фт, Сч, Вщ) задаёт пользователь, пока они не известны: в форме записи —
    // выпадающим словарём значков (запись сразу, как правка значения), в окне добавления и правки
    // записи — по «Сохранить». В списке — только значки (замечание пользователя). Известное значение
    // заперто: правится только «не известен».

    private bool _traitsEditable = true;

    /// <summary>
    /// Правятся ли свойства названия в показанном окне. Модель одна на всю программу: в самом
    /// справочнике — да, в окне выбора «Добавить» — нет (признак ставит окно).
    /// </summary>
    public bool TraitsEditable
    {
        get => _traitsEditable;
        set
        {
            if (_traitsEditable != value)
            {
                _traitsEditable = value;
                OnPropertyChanged();
                RefreshCurrentFields();
            }
        }
    }

    /// <summary>Свойства названия по служебным столбцам строки (−1 — не известен).</summary>
    private static ObjectTraitValues EtalonOf(DataRow? row)
    {
        try
        {
            if (row is null || !row.Table.Columns.Contains(TraitType))
            {
                return default;
            }

            static int Read(DataRow r, string c) => r[c] is null or DBNull ? -1 : Convert.ToInt32(r[c]);

            var measure = Read(row, TraitType);
            var composite = Read(row, TraitComposite);
            var complex = Read(row, TraitComplex);
            return new ObjectTraitValues(
                measure < 0 ? ObjectTraits.Unknown : measure + 1,
                composite < 0 ? ObjectTraits.Unknown : composite + 1,
                complex < 0 ? ObjectTraits.Unknown : complex + 1);
        }
        catch
        {
            return default;   // строка удалена или отсоединена — свойств не показываем
        }
    }

    /// <summary>Свойства названия — первыми строками формы и окна записи.</summary>
    protected override IEnumerable<FieldEntry> LeadingFields(DataRow? row, bool recordWindow)
    {
        var traits = new ObjectTraitFields();
        traits.SetEtalon(EtalonOf(row));
        traits.Editable = recordWindow || (TraitsEditable && CanEditRecords);

        // В ФОРМЕ ТЕКУЩЕЙ ЗАПИСИ выбор записывается сразу — как правка любого значения формы. Отложенно:
        // запись пересобирает форму, а выпадающий словарь в этот миг ещё заканчивает выбор.
        if (!recordWindow && row is not null && traits.Editable
            && row[Table.IdColumn] is not (null or DBNull))
        {
            var id = Convert.ToInt32(row[Table.IdColumn]);
            foreach (var f in traits.All)
            {
                f.PropertyChanged += (_, e) =>
                {
                    if (e.PropertyName != nameof(FieldEntry.IconValue) || traits.Values.Equals(traits.Etalon))
                    {
                        return;
                    }

                    var chosen = traits.Values;
                    System.Windows.Application.Current?.Dispatcher.BeginInvoke(
                        new Action(() => WriteTraits(id, chosen)),
                        System.Windows.Threading.DispatcherPriority.Background);
                };
            }
        }

        return traits.All;
    }

    /// <summary>Окно записи сохранено — дописать выбранные свойства названия.</summary>
    protected override void OnRecordSaved(string name, IReadOnlyList<FieldEntry> fields)
    {
        var traits = ObjectTraitFields.Of(fields);
        DebugLog.Write($"справочник: свойства названия «{name}» при сохранении – "
            + (traits is null ? "полей нет" : traits.Values.ToString()));
        if (traits is null || traits.Values.IsEmpty)
        {
            return;
        }

        if (Repository.FindId(Table.TableName, Table.UniqueColumn, TextNorm.Normalize(name)) is { } id)
        {
            WriteTraits(Convert.ToInt32(id), traits.Values);
        }
    }

    /// <summary>Записать выбранные свойства (только неизвестные) и показать их в строке названия.</summary>
    private void WriteTraits(int id, ObjectTraitValues chosen)
    {
        try
        {
            Repository.SetObjectTraitsIfUnknown(id, chosen);
        }
        catch (Exception ex)
        {
            DebugLog.Exception("запись свойств названия", ex);
            Dialog.ShowMessage(ex.Message);
        }

        UpdateTraitColumns(id);
    }

    /// <summary>Служебные столбцы свойств у строки названия — заново из эталона.</summary>
    private void UpdateTraitColumns(int id)
    {
        if (Data is not { } data || !data.Columns.Contains(TraitType) || !data.Columns.Contains(Table.IdColumn))
        {
            return;
        }

        ObjectTraitValues etalon;
        try
        {
            etalon = Repository.GetObjectTraits(id);
        }
        catch
        {
            return;
        }

        foreach (DataRow row in data.Rows)
        {
            if (row.RowState is DataRowState.Deleted or DataRowState.Detached
                || row[Table.IdColumn] is null or DBNull || Convert.ToInt32(row[Table.IdColumn]) != id)
            {
                continue;
            }

            // У валюты свойства от метки допсправочника (см. OnDataLoaded): эталон их лишь уточняет.
            if (etalon.Format != ObjectTraits.Unknown)
            {
                row[TraitType] = etalon.Format - 1;
            }

            if (etalon.Structure != ObjectTraits.Unknown)
            {
                row[TraitComposite] = etalon.Structure == 2 ? 1 : 0;
            }

            if (etalon.Matter != ObjectTraits.Unknown)
            {
                row[TraitComplex] = etalon.Matter == 2 ? 1 : 0;
            }

            // Служебные столбцы в базу не уходят: без этого таблица считалась бы несохранённой.
            if (row.RowState == DataRowState.Modified)
            {
                row.AcceptChanges();
            }

            break;
        }

        // СПИСОК ПЕРЕРИСОВЫВАЕМ: значки привязаны к столбцам строки по имени, и о правке
        // служебного столбца таблица сама может не узнать — остался бы знак вопроса.
        if (View is not null)
        {
            System.Windows.Data.CollectionViewSource.GetDefaultView(View)?.Refresh();
        }

        RefreshCurrentFields();
    }

    /// <summary>Цена — денежное значение, коэффициенты — положительные множители.</summary>
    protected override string? ValidateFieldValue(string column, string text)
        => PriceRule.Validate(column, text) ?? FactorRule.Validate(column, text);

    /// <summary>Цена и коэффициенты пишутся числами (денежный и дробные столбцы), а не текстом.</summary>
    protected override object ConvertFieldValue(string column, string? text)
    {
        if (string.Equals(column, PriceCatalog.Price, StringComparison.OrdinalIgnoreCase))
        {
            return PriceRule.ToValue(text);
        }

        if (PriceCatalog.IsFactor(column))
        {
            return FactorRule.ToValue(text);
        }

        return base.ConvertFieldValue(column, text);
    }

    /// <summary>
    /// КОЭФФИЦИЕНТ, БЕССМЫСЛЕННЫЙ ДЛЯ ЭТОГО ОБЪЕКТА, НЕДОСТУПЕН (решение пользователя). Оба
    /// считают от собственного измерителя названия: «К→М» даёт массу, «М→К» — количество (см.
    /// PriceCatalog). Значит, у ШТУЧНОГО не нужен «М→К» (он дал бы количество из количества),
    /// у ВЕСОВОГО — «К→М», а у ДЕНЕЖНОГО нужны оба: из номинала не выводится ни то ни другое.
    ///
    /// Измеритель названия Система знает по эталону — «Фт» справочника (служебный столбец «__Тип»).
    /// Объектов под названием ещё не заводили (или запись только заводится) — измеритель НЕ
    /// ОПРЕДЕЛЁН, и доступны оба поля: запрещать, не зная за что, нельзя.
    /// </summary>
    protected override bool IsCellReadOnly(string column, DataRow? row, bool inserting)
    {
        if (!PriceCatalog.IsFactor(column) || row is null || !row.Table.Columns.Contains(TraitType))
        {
            return base.IsCellReadOnly(column, row, inserting);
        }

        return FactorImpossible(row, column);
    }

    /// <summary>
    /// Коэффициент невозможен для этой записи (см. выше): у штучного – «М→К», у весового – «К→М».
    /// Денежный и не определённый – оба возможны. Таблица показывает на месте невозможного
    /// крестик (решение пользователя, 25.09.2026; см. ReferenceTableView).
    /// </summary>
    public static bool FactorImpossible(DataRow? row, string? column)
    {
        if (row is null || !PriceCatalog.IsFactor(column) || !row.Table.Columns.Contains(TraitType))
        {
            return false;
        }

        return FactorImpossible(row[TraitType] is null or DBNull ? -1 : Convert.ToInt32(row[TraitType]), column);
    }

    /// <summary>То же по измерителю названия (0 штучный, 1 весовой, 2 денежный, −1 не определён).</summary>
    public static bool FactorImpossible(int measure, string? column) => measure switch
    {
        0 => string.Equals(column, PriceCatalog.ToQty, StringComparison.OrdinalIgnoreCase),
        1 => string.Equals(column, PriceCatalog.ToMass, StringComparison.OrdinalIgnoreCase),
        _ => false      // денежный (2) — оба; не определён (−1) — не запрещаем
    };

    /// <summary>
    /// Цену задали или изменили — запомним, чтобы после успешной записи занести её в журнал.
    /// Пишем КАЖДОЕ заданное значение (в журнале лежит и действующая цена тоже), но только при
    /// изменении: сохранение записи, где цену не трогали, историю не пополняет.
    /// </summary>
    protected override void OnBeforeRowSave(DataRow row, bool inserting)
    {
        // Правка одной записи: список пуст. Добавление по ярлыкам: строки идут одна за другой,
        // и накопленное сбрасывается уже после записи (в OnAfterRowSave).
        if (!inserting)
        {
            _pendingPrices.Clear();
        }

        if (!row.Table.Columns.Contains(PriceCatalog.Price))
        {
            return; // столбца ещё нет (миграция не прошла) — тогда и писать нечего
        }

        double? Factor(string column, DataRowVersion version)
            => row.Table.Columns.Contains(column) ? FactorRule.ToDouble(row[column, version]) : null;

        var now = PriceRule.ToDecimal(row[PriceCatalog.Price, DataRowVersion.Current]);
        var nowToMass = Factor(PriceCatalog.ToMass, DataRowVersion.Current);
        var nowToQty = Factor(PriceCatalog.ToQty, DataRowVersion.Current);

        // При ДОБАВЛЕНИИ объекта ни цена, ни коэффициенты могут быть не заданы — записывать в
        // журнал нечего. При ПРАВКЕ пустое значение означает «стёрли», и это тоже событие: без
        // записи в журнал отчёт продолжал бы считать по прежнему (см. LoadPriceContext).
        if (inserting && now is null && nowToMass is null && nowToQty is null)
        {
            return;
        }

        if (!inserting)
        {
            if (row.RowState != DataRowState.Modified || !row.HasVersion(DataRowVersion.Original))
            {
                return;
            }

            // ⚠️ ИСТОРИЯ У ТРЁХ ЗНАЧЕНИЙ ОБЩАЯ (решение пользователя): строка журнала хранит все
            // три, а пишется при изменении ЛЮБОГО. Поэтому и сравниваем все три: правка одного
            // коэффициента — такое же событие, как правка цены.
            var was = PriceRule.ToDecimal(row[PriceCatalog.Price, DataRowVersion.Original]);
            var wasToMass = Factor(PriceCatalog.ToMass, DataRowVersion.Original);
            var wasToQty = Factor(PriceCatalog.ToQty, DataRowVersion.Original);
            if (was == now && wasToMass == nowToMass && wasToQty == nowToQty)
            {
                return; // правили не их — история не пополняется
            }
        }

        var nameObj = row[Table.UniqueColumn, DataRowVersion.Current];
        var name = nameObj is null or DBNull ? string.Empty : nameObj.ToString() ?? string.Empty;
        _pendingPrices.Add((name.Trim(), now, nowToMass, nowToQty));
    }

    /// <summary>Запись не состоялась — отложенные цены забываем, в журнал они не попадут.</summary>
    protected override void OnRowSaveFailed() => _pendingPrices.Clear();

    /// <summary>Запись прошла — заносим цену в журнал (момент ставит репозиторий, текущий).</summary>
    protected override void OnAfterRowSave(bool inserting)
    {
        if (_pendingPrices.Count == 0)
        {
            return;
        }

        var pending = _pendingPrices.ToList();
        _pendingPrices.Clear();

        foreach (var p in pending)
        {
            if (p.Name.Length == 0)
            {
                continue;
            }

            try
            {
                Repository.ArchivePrice(p.Name, p.Price, p.ToMass, p.ToQty, moment: null);
            }
            catch (Exception ex)
            {
                Dialog.ShowError($"Записано, но занести в архив не удалось.\n{ex.Message}");
                return; // остальные не пробуем: причина у них будет та же
            }
        }
    }
}
