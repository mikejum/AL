using System;
using System.Collections.Generic;
using System.Data;
using System.Linq;
using AL.Data;
using AL.Services;

namespace AL.ViewModels;

/// <summary>
/// Показ пользовательских СВОЙСТВ объекта справочника в ярлыке «Стало» операций и сбор
/// их значений при записи — ОБЩИЙ приём для всех окон, где операция ПОРОЖДАЕТ объект
/// (Соединить/Смешать, Разделить, Разобрать, Разложить, Изменить, Обменять).
///
/// Повторяет поведение «Добавить» (см. <see cref="ObjectCatalog"/> и
/// <c>TabbedAddPanel.AdjustCharacteristics</c>): у НОВОГО объекта (имени нет в справочнике)
/// свойства редактируемы и при записи уходят в справочник; у СУЩЕСТВУЮЩЕГО — показываются
/// из справочника только для чтения (правка свойств — из справочника объектов).
///
/// Устройство единое для формы «Поле/Значение»: свойства — обычные строки
/// <see cref="FieldEntry"/> с пометкой <see cref="Group"/>. Read-only соблюдается тем же
/// механизмом ввода (EditFlow → <see cref="FieldEntry.IsReadOnly"/>), что и у числовых полей.
/// </summary>
public sealed class ObjectCatalogFields
{
    /// <summary>Пометка строк-свойств, чтобы отличать их от прочих полей окна.</summary>
    public const string Group = "catalogProp";

    private const string CatalogObjects = "Справочник объектов";
    private const string IdColumn = "ID";
    private const string NameColumn = "Название";
    private const string CurrencyColumn = "Валюта";
    private const string PriceColumn = AL.Data.PriceCatalog.Price;

    private readonly IReferenceRepository _repo;
    private readonly IDialogService _dialog;
    private IReadOnlyList<string>? _columns;

    /// <summary>Значения столбцов справочника для выпадающих списков (см. ColumnValues).</summary>
    private Dictionary<string, IReadOnlyList<string>>? _values;

    public ObjectCatalogFields(IReferenceRepository repo, IDialogService dialog)
    {
        _repo = repo;
        _dialog = dialog;
    }

    /// <summary>
    /// Пользовательские столбцы справочника объектов (без ID и «Названия»), в порядке
    /// справочника. Считываются один раз и запоминаются.
    /// </summary>
    public IReadOnlyList<string> PropertyColumns()
    {
        if (_columns is not null)
        {
            return _columns;
        }

        var list = new List<string>();
        try
        {
            // Скрытые свойства в операциях не показываем (устаревшие поля справочника).
            var hidden = _repo.GetHiddenFieldNames();

            // TOP 1 — нужна только схема (столбцы), не данные; пустой справочник тоже
            // вернёт таблицу со столбцами.
            var table = _repo.Query($"SELECT TOP 1 * FROM [{CatalogObjects}]", Array.Empty<object?>());
            foreach (DataColumn col in table.Columns)
            {
                if (string.Equals(col.ColumnName, IdColumn, StringComparison.OrdinalIgnoreCase)
                    || string.Equals(col.ColumnName, NameColumn, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                // Служебные свойства объекта в операциях не показываются: «Валюта» — второй
                // уровень (через допсправочник), «Цена» и коэффициенты перевода — поля
                // справочника объектов, которыми операция не распоряжается (задаются и правятся
                // только в самом справочнике).
                if (string.Equals(col.ColumnName, CurrencyColumn, StringComparison.OrdinalIgnoreCase)
                    || AL.Data.PriceCatalog.IsService(col.ColumnName))
                {
                    continue;
                }

                // СВОЙСТВА НАЗВАНИЯ «Фт», «Сч», «Вщ» — служебная запись Системы (эталон), а не поля
                // пользователя (решение пользователя, 11.09.2026): в окнах они показываются значками
                // в своих столбцах, а текстом — нигде; вводить их руками нельзя.
                if (AL.Data.ObjectTraits.IsTrait(col.ColumnName))
                {
                    continue;
                }

                if (hidden.Contains(col.ColumnName))
                {
                    continue; // поле скрыто пользователем — из операций убираем
                }

                list.Add(col.ColumnName);
            }

            // Порядок полей задаётся деревом структуры (реестр «Порядок полей»), а НЕ
            // физическим порядком столбцов Access (его дерево не меняет). Без этого
            // перестановка полей в дереве не доходила до операций. Поля вне реестра —
            // в хвост, в порядке схемы.
            var order = _repo.GetFieldOrder(CatalogObjects);
            if (order.Count > 0)
            {
                list = list
                    .Select((n, i) => (n, i))
                    .OrderBy(x => order.TryGetValue(x.n, out var o) ? o : 1000 + x.i)
                    .Select(x => x.n)
                    .ToList();
            }
        }
        catch
        {
            // не удалось прочитать схему — свойств не показываем (окно работает как раньше)
        }

        _columns = list;
        return list;
    }

    /// <summary>
    /// Собрать строки-свойства для «Стало» по текущему названию. Пусто, если у справочника
    /// нет пользовательских столбцов (тогда окно ведёт себя как прежде).
    /// </summary>
    public List<FieldEntry> BuildFields(string? name)
    {
        // ВЫПАДАЮЩИЙ СЛОВАРЬ У КАЖДОГО СВОЙСТВА (замечено пользователем на «Получить»): в
        // «Добавить» свойства объекта давно предлагают уже введённые значения, а в окнах,
        // которые порождают объект, поле было голым — одно и то же свойство приходилось
        // набирать руками. Значения — различные из того же столбца справочника.
        // У СУЩЕСТВУЮЩЕГО названия свойства запираются (см. Adjust), и форма показывает их
        // обычным текстом — список там не мешает.
        var fields = PropertyColumns()
            .Select(c => new FieldEntry { Name = c, FieldGroup = Group, Suggestions = ColumnValues(c) })
            .ToList();
        Adjust(name, fields, showMessage: false);
        return fields;
    }

    /// <summary>
    /// Различные значения столбца справочника — для выпадающего списка. Запоминаются на
    /// время жизни окна: список полей собирается заново для каждого объекта, а запрос по
    /// столбцу один и тот же.
    /// </summary>
    private IReadOnlyList<string> ColumnValues(string column)
    {
        _values ??= new Dictionary<string, IReadOnlyList<string>>(StringComparer.OrdinalIgnoreCase);
        if (!_values.TryGetValue(column, out var values))
        {
            try { values = _repo.GetDistinctColumnValues(CatalogObjects, column); }
            catch { values = Array.Empty<string>(); }

            _values[column] = values;
        }

        return values;
    }

    /// <summary>
    /// Значения свойств существующего объекта справочника по названию; null — объекта в
    /// справочнике нет.
    /// </summary>
    public IReadOnlyDictionary<string, string>? Lookup(string? name)
    {
        var normalized = TextNorm.Normalize(name ?? string.Empty);
        if (normalized.Length == 0)
        {
            return null;
        }

        if (_repo.FindId(CatalogObjects, NameColumn, normalized) is not { } id)
        {
            return null;
        }

        var cols = PropertyColumns();
        var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (cols.Count == 0)
        {
            return result;
        }

        try
        {
            var colList = string.Join(", ", cols.Select(c => "[" + c + "]"));
            var table = _repo.Query(
                $"SELECT {colList} FROM [{CatalogObjects}] WHERE [{IdColumn}] = ?",
                new object?[] { id });
            if (table.Rows.Count > 0)
            {
                var row = table.Rows[0];
                foreach (var c in cols)
                {
                    result[c] = row.Table.Columns.Contains(c) && row[c] is not (null or DBNull)
                        ? row[c].ToString()!.Trim()
                        : string.Empty;
                }
            }
        }
        catch
        {
            // не прочитали — вернём пустые значения (объект всё же существует)
        }

        return result;
    }

    /// <summary>Сообщение о восстановлении свойств существующего объекта.</summary>
    public const string RestoreMessage =
        "Свойства существующих объектов доступны для редактирования лишь из Справочника. " +
        "Первоначальные значения восстановлены.";

    /// <summary>
    /// Привести свойства к состоянию по «Названию» — БЕЗ диалога. Существующий объект —
    /// read-only со значениями из справочника; новый — редактируемы. Возвращает true, если
    /// у существующего объекта были затёрты введённые пользователем значения (тогда стоит
    /// показать <see cref="RestoreMessage"/>).
    ///
    /// Синхронный, чтобы доступность ячеек в ТАБЛИЦЕ обновлялась сразу (механизм ввода
    /// читает <see cref="FieldEntry.IsReadOnly"/> в момент входа в правку). Диалог же
    /// пересоздаёт окно-оверлей, поэтому его показывают отдельно и отложенно.
    /// </summary>
    public bool AdjustCore(string? name, IReadOnlyList<FieldEntry> fields)
    {
        if (fields.Count == 0)
        {
            return false;
        }

        var catalog = Lookup(name);
        if (catalog is not null)
        {
            var edited = false;
            foreach (var f in fields)
            {
                var catalogValue = catalog.TryGetValue(f.Name, out var v) ? v : string.Empty;
                if (!string.Equals((f.Value ?? string.Empty).Trim(), catalogValue,
                        StringComparison.OrdinalIgnoreCase))
                {
                    edited = true;
                }

                f.Value = catalogValue;
                f.IsReadOnly = true;
            }

            return edited;
        }

        // Нового объекта в справочнике нет — свойства можно вводить.
        //
        // НОВОЕ НАЗВАНИЕ ОЧИЩАЕТ СВОЙСТВА ИЗВЕСТНОГО (решение пользователя, 23.09.2026; тест 81,
        // CatalogPropsOnRenameTests). Запертые значения принадлежат ПРЕЖНЕМУ названию (в «Станет»
        // окна «Изменить» — исходному объекту): оставь их, и они молча ушли бы в справочник под
        // новым названием. Очищаем только при переходе «известное → новое» (поля были заперты);
        // правка нового названия дальше (новое → новое) введённых пользователем значений не трогает.
        var fromCatalog = fields.Any(f => f.IsReadOnly);
        foreach (var f in fields)
        {
            if (fromCatalog)
            {
                f.Value = string.Empty;
            }

            f.IsReadOnly = false;
        }

        return false;
    }

    /// <summary>
    /// Как <see cref="AdjustCore"/>, но сразу показывает сообщение о восстановлении (для окон
    /// без оверлейной пересборки — напр. форменного «Соединить»).
    /// </summary>
    public void Adjust(string? name, IReadOnlyList<FieldEntry> fields, bool showMessage)
    {
        var edited = AdjustCore(name, fields);
        if (showMessage && edited)
        {
            _dialog.ShowMessage(RestoreMessage);
        }
    }

    /// <summary>
    /// Строки-свойства «Было» (исходные объекты) — ТОЛЬКО ПРОСМОТР, со значениями из
    /// справочника по названию объекта. Исходный объект в справочнике всегда есть.
    /// </summary>
    public List<FieldEntry> BuildReadOnlyFields(string? name)
    {
        var lookup = Lookup(name);
        return PropertyColumns().Select(c => new FieldEntry
        {
            Name = c,
            FieldGroup = Group,
            Value = lookup is not null && lookup.TryGetValue(c, out var v) ? v : string.Empty,
            IsReadOnly = true
        }).ToList();
    }

    /// <summary>
    /// Завести объект справочника, если его ещё нет: новое имя → запись создаётся со
    /// свойствами из строк-свойств; существующее — ничего не делаем (свойства правятся
    /// только из справочника). Путь записи тот же, что у «Добавить»
    /// (<see cref="IReferenceRepository.InsertReturningId"/>), — он проверен.
    /// Вызывать ДО записи операции: репозиторий затем найдёт запись по имени.
    ///
    /// ВОЗВРАЩАЕТ ЗАВЕДЁННОЕ ИМЯ (иначе null) — это нужно ЦЕНЕ. Система назначает цену
    /// только названию, которого в справочнике до операции не было; но запись заводится
    /// ЗДЕСЬ, отдельным соединением и до транзакции, и внутри операции название выглядит уже
    /// существующим. Поэтому окно операции передаёт заведённые им имена в репозиторий.
    /// </summary>
    public string? EnsureRecord(string? name, IEnumerable<FieldEntry> propertyFields)
    {
        var normalized = TextNorm.Normalize(name ?? string.Empty);
        if (normalized.Length == 0)
        {
            return null;
        }

        if (_repo.FindId(CatalogObjects, NameColumn, normalized) is not null)
        {
            // Объект уже есть — свойства из справочника, не перезаписываем. Но если завело
            // его это же окно (первая попытка операции не удалась: транзакция откатилась, а
            // запись справочника осталась — она вне транзакции), название по-прежнему НАШЕ,
            // и цену на второй попытке терять не за что.
            return _created.Contains(normalized) ? normalized : null;
        }

        var values = CollectValues(propertyFields);
        values[NameColumn] = normalized;
        _repo.InsertReturningId(CatalogObjects, values);
        _created.Add(normalized);
        return normalized;
    }

    /// <summary>
    /// Названия, заведённые ЭТИМ ОКНОМ (см. <see cref="EnsureRecord"/>). Живут, пока живёт
    /// окно операции: попыток записи может быть несколько, а завелось название один раз.
    /// </summary>
    private readonly HashSet<string> _created = new(StringComparer.CurrentCultureIgnoreCase);

    /// <summary>
    /// Собрать значения свойств для записи объекта справочника (пустое → null). Годится
    /// как <c>newCatalogValues</c> для репозитория: у нового объекта они пишутся в
    /// справочник, у существующего репозиторий их игнорирует (берёт запись как есть).
    /// </summary>
    public Dictionary<string, object?> CollectValues(IEnumerable<FieldEntry> fields)
    {
        var values = new Dictionary<string, object?>();
        foreach (var f in fields)
        {
            if (f.FieldGroup != Group)
            {
                continue;
            }

            var v = TextNorm.Normalize(f.Value);
            values[f.Name] = v.Length == 0 ? null : v;
        }

        return values;
    }
}
