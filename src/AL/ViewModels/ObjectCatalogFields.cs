using System.Data;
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

    private readonly IReferenceRepository _repo;
    private readonly IDialogService _dialog;
    private IReadOnlyList<string>? _columns;

    /// <summary>Значения столбцов справочника для выпадающих списков (см. ColumnValues).</summary>
    private Dictionary<string, IReadOnlyList<string>>? _values;

    /// <param name="withPlace">Строка «Место хранения» (11.10.2026): во всех окнах, порождающих объект, кроме «Изменить» –
    /// там место меняет только «Переместить» (решение пользователя).</param>
    public ObjectCatalogFields(IReferenceRepository repo, IDialogService dialog, bool withPlace = true)
    {
        _repo = repo;
        _dialog = dialog;
        _withPlace = withPlace;
    }

    // ==================== МЕСТО ХРАНЕНИЯ (задание пользователя, 11.10.2026; см. AL.Data.ObjectStorage) ====================
    //
    // Поле самого объекта (столбец «Объектов»), а не названия: первой строкой свойств; в «Было» – место исходного (просмотр), в
    // «Станет» – выбор из мест базы либо новое (новое место – новый ярлык «1. Объекты»); по умолчанию – открытый ярлык. Выбор
    // откладывается по названию итогового объекта (IReferenceRepository.StagePlace) и пишется транзакцией действия.

    private readonly bool _withPlace;
    private string? _placeColumn;

    /// <summary>Имя строки места (действующее имя поля); null – окно без места.</summary>
    public string? PlaceColumn => _withPlace ? _placeColumn ??= SafeStorageColumn() : null;

    private string SafeStorageColumn()
    {
        try { return _repo.StorageColumn; }
        catch { return ObjectStorage.DefaultColumn; }
    }

    /// <summary>Строка – место хранения.</summary>
    public bool IsPlaceField(string? column)
        => column is not null && PlaceColumn is { } p && string.Equals(column, p, StringComparison.OrdinalIgnoreCase);

    /// <summary>Свойство названия (не ссылка и не место – они у объекта).</summary>
    private bool IsNameProperty(string? column) => !IsLinkField(column) && !IsPlaceField(column);

    /// <summary>Места для выбора: основное, затем места базы.</summary>
    private IReadOnlyList<string> PlaceChoices()
    {
        try
        {
            return new[] { _repo.MainStorageName }.Concat(_repo.GetStoragePlaces()).ToList();
        }
        catch
        {
            return Array.Empty<string>();
        }
    }

    /// <summary>Показ места: пусто – имя основного ярлыка.</summary>
    private string PlaceCaption(string? place)
    {
        var v = ObjectStorage.Norm(place);
        if (v.Length > 0)
        {
            return v;
        }

        try { return _repo.MainStorageName; }
        catch { return ObjectStorage.DefaultMainTab; }
    }

    /// <summary>Строка места «Станет»: по умолчанию – открытый ярлык «1. Объекты».</summary>
    private FieldEntry NewPlaceField()
    {
        // Поле самого объекта (IsObjectLevel): панель «Добавить» не стирает и не запирает его по названию (11.10.2026).
        var field = new FieldEntry
        {
            Name = PlaceColumn!, FieldGroup = Group, Suggestions = PlaceChoices(), Value = DefaultPlace(), IsObjectLevel = true,
            IsHidden = _repo.IsFieldHidden(ObjectStorage.Table, PlaceColumn!)
        };
        _placeFields.Add(field);
        field.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(FieldEntry.Value) && !_settingDefault)
            {
                _touchedPlaces.Add(field);   // правка пользователя – умолчание больше не подставляется
                _lastExplicitPlace = ObjectStorage.Norm(field.Value); // новые вкладки наследуют последнее выбранное место
            }
        };
        return field;
    }

    // УМОЛЧАНИЕ МЕСТА «СТАНЕТ» (решение пользователя, 11.10.2026): исходные объекты из ОДНОГО места – это место; из разных или без
    // исходных – открытый ярлык «1. Объекты». Исходные окно называет строками «Было» (BuildReadOnlyFields) либо UseSourcePlaces.
    private readonly HashSet<string> _sourcePlaces = new(StringComparer.CurrentCultureIgnoreCase);
    private readonly List<FieldEntry> _placeFields = new();
    private readonly HashSet<FieldEntry> _touchedPlaces = new();
    private string? _lastExplicitPlace;
    private bool _settingDefault;

    private string DefaultPlace() => PlaceCaption(_lastExplicitPlace
        ?? (_sourcePlaces.Count == 1 ? _sourcePlaces.First() : _repo.CurrentPlace));

    /// <summary>Места исходных объектов операции – для умолчания строки места «Станет».</summary>
    public void UseSourcePlaces(IEnumerable<int> objectIds)
    {
        if (PlaceColumn is null)
        {
            return;
        }

        try
        {
            foreach (var p in _repo.GetObjectPlaces(objectIds.ToList()).Values)
            {
                NoteSourcePlace(p);
            }
        }
        catch
        {
            // мест не прочитали – умолчание по ярлыку
        }
    }

    private void NoteSourcePlace(string? place)
    {
        _sourcePlaces.Add(ObjectStorage.Norm(place));
        var value = DefaultPlace();
        _settingDefault = true;
        try
        {
            foreach (var f in _placeFields.Where(f => !_touchedPlaces.Contains(f)))
            {
                f.Value = value;
            }
        }
        finally
        {
            _settingDefault = false;
        }
    }

    /// <summary>Отложить выбранное место итоговым объектам названия (имя основного – пусто).</summary>
    private void StagePlace(string name, IEnumerable<FieldEntry> fields)
    {
        foreach (var f in fields.Where(f => f.FieldGroup == Group && IsPlaceField(f.Name)))
        {
            var v = ObjectStorage.Norm(f.Value);
            if (v.Length == 0)
            {
                continue;   // пусто – по правилам наследования
            }

            _repo.StagePlace(name, ObjectStorage.Same(v, PlaceCaption(null)) ? string.Empty : v);
        }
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

                // Служебные свойства объекта в операциях не показываются: «Валюта», «Цена» и
                // коэффициенты перевода — поля справочника объектов, которыми операция не
                // распоряжается (задаются и правятся только в самом справочнике; «Валюта» – его
                // столбец с 05.10.2026).
                if (AL.Data.PriceCatalog.IsHiddenInOperations(col.ColumnName))
                {
                    continue;
                }

                // СВОЙСТВА НАЗВАНИЯ «Фт», «Сч», «Вщ» — служебная запись Системы (эталон), а не поля
                // пользователя (решение пользователя, 11.09.2026): в окнах они показываются значками
                // в своих столбцах, а текстом — нигде; вводить их руками нельзя.
                if (AL.Data.ObjectTraits.IsHiddenColumn(col.ColumnName))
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

        // МЕСТО ХРАНЕНИЯ – первой строкой (11.10.2026).
        if (PlaceColumn is { } placeColumn)
        {
            list.Insert(0, placeColumn);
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
            .Select(c => IsPlaceField(c) ? NewPlaceField() : new FieldEntry
            {
                Name = c, FieldGroup = Group, Suggestions = IsLinkField(c) ? SubjectChoices() : ColumnValues(c),
                IconKind = IsLinkField(c) ? FieldEntry.LinkChoiceKind : null   // ссылка – только выбор из списка (10.10.2026)
            })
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

        var cols = PropertyColumns().Where(IsNameProperty).ToList();   // и место – у объекта (11.10.2026)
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

        // У ОБЪЕКТА-СУБЪЕКТА ПОЛЬЗОВАТЕЛЬСКИХ СВОЙСТВ НЕТ – крестик (решение пользователя, 09.10.2026), как в «Свойствах объектов».
        if (AL.Services.AbstractNames.IsSubject(normalized))
        {
            foreach (var c in cols)
            {
                result[c] = FactorRule.Cross;
            }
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
                if (!IsNameProperty(f.Name))
                {
                    continue;   // ссылка и место – у объекта: от названия не зависят и не запираются (10.10, 11.10.2026)
                }

                var catalogValue = catalog.TryGetValue(f.Name, out var v) ? v : string.Empty;
                if (catalogValue != FactorRule.Cross
                    && !string.Equals((f.Value ?? string.Empty).Trim(), catalogValue,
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
        var fromCatalog = fields.Any(f => f.IsReadOnly && IsNameProperty(f.Name));
        foreach (var f in fields)
        {
            if (!IsNameProperty(f.Name))
            {
                continue;
            }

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
    public List<FieldEntry> BuildReadOnlyFields(string? name, int? objectId = null)
    {
        var lookup = Lookup(name);
        var links = objectId is int id ? LinksOf(id) : null;
        string? place = null;
        if (PlaceColumn is not null && objectId is int pid)
        {
            try { place = _repo.GetObjectPlaces(new[] { pid }).TryGetValue(pid, out var pl) ? pl : null; }
            catch { place = null; }

            NoteSourcePlace(place);   // исходный объект – умолчание места «Станет»
        }

        return PropertyColumns().Select(c => new FieldEntry
        {
            Name = c,
            IsHidden = IsPlaceField(c) && _repo.IsFieldHidden(ObjectStorage.Table, c),
            FieldGroup = Group,
            // Ссылка – связь самого объекта (10.10.2026); прочие свойства – по названию.
            IconKind = IsLinkField(c) ? FieldEntry.LinkChoiceKind : null,
            Value = IsLinkField(c)
                ? (links is not null && links.TryGetValue(c, out var s) ? SubjectName(s) : string.Empty)
                : IsPlaceField(c) ? (objectId is null ? string.Empty : PlaceCaption(place))   // место – у объекта (11.10.2026)
                : lookup is not null && lookup.TryGetValue(c, out var v) ? v : string.Empty,
            IsReadOnly = true
        }).ToList();
    }

    /// <summary>
    /// Строка «Место хранения» исходного объекта – только просмотр (окна, собирающие «Было» сами, без BuildReadOnlyFields: «Разрезать/
    /// Разделить»; 21.10.2026). null – окно без места либо место не прочиталось.
    /// </summary>
    public FieldEntry? SourcePlaceField(int objectId)
    {
        if (PlaceColumn is null)
        {
            return null;
        }

        try
        {
            var place = _repo.GetObjectPlaces(new[] { objectId }).TryGetValue(objectId, out var p) ? p : null;
            return new FieldEntry { Name = PlaceColumn, FieldGroup = Group, Value = PlaceCaption(place), IsReadOnly = true, IsObjectLevel = true,
                IsHidden = _repo.IsFieldHidden(ObjectStorage.Table, PlaceColumn) };
        }
        catch
        {
            return null;
        }
    }

    // ==================== Ссылки на субъектов (решения пользователя, 10.10.2026; см. AL.Data.SubjectLink) ====================

    private IReadOnlySet<string>? _linkFields;
    private IReadOnlyDictionary<int, string>? _subjects;

    /// <summary>Значение поля-ссылки, показанное окном вначале (у «Изменить» – связь исходного): неизменённое не откладывается.</summary>
    private readonly Dictionary<FieldEntry, string> _presets = new();

    /// <summary>Ссылочное поле верхнего уровня: значение – субъект, у объекта (не у названия).</summary>
    public bool IsLinkField(string? column)
    {
        if (column is null)
        {
            return false;
        }

        if (_linkFields is null)
        {
            try { _linkFields = _repo.GetObjectLinkFields().ToHashSet(StringComparer.OrdinalIgnoreCase); }
            catch { _linkFields = new HashSet<string>(); }
        }

        return _linkFields.Contains(column);
    }

    private IReadOnlyDictionary<int, string> Subjects()
    {
        if (_subjects is null)
        {
            try { _subjects = _repo.GetSubjectNameMap(); }
            catch { _subjects = new Dictionary<int, string>(); }
        }

        return _subjects;
    }

    /// <summary>Список выбора поля-ссылки: «(без связи)», затем имена всех субъектов (свои, чужие, работники) по алфавиту.</summary>
    private IReadOnlyList<string> SubjectChoices()
        => new[] { AL.Services.Lang.T(SubjectLink.NoLink) }.Concat(SubjectNames()).ToList();

    private IEnumerable<string> SubjectNames()
        => Subjects().Values.Where(n => n.Length > 0).Distinct(StringComparer.CurrentCultureIgnoreCase)
            .OrderBy(n => n, StringComparer.CurrentCulture).ToList();

    private string SubjectName(int id) => Subjects().TryGetValue(id, out var n) ? n : string.Empty;

    private int? SubjectIdOf(string text)
    {
        // Субъект мог быть создан или переименован в окне выбора поверх открытой формы.
        _subjects = null;
        foreach (var (id, name) in Subjects())
        {
            if (string.Equals(name, text, StringComparison.CurrentCultureIgnoreCase))
            {
                return id;
            }
        }

        return null;
    }

    /// <summary>Связи объекта: поле → субъект.</summary>
    private IReadOnlyDictionary<string, int>? LinksOf(int objectId)
    {
        if (PropertyColumns().All(c => !IsLinkField(c)))
        {
            return null;
        }

        try
        {
            return _repo.GetSubjectLinks(new[] { objectId }).TryGetValue(objectId, out var map) ? map : null;
        }
        catch
        {
            return null;
        }
    }

    /// <summary>
    /// «ИЗМЕНИТЬ» (решение пользователя, 10.10.2026: «можно установить связь с другим субъектом»): строка «Станет» показывает
    /// нынешнюю связь исходного объекта. Не тронутая – не откладывается: при записи спросят о переносе, как во всяком действии;
    /// изменённая (и стёртая) – явный выбор, без вопроса.
    /// </summary>
    public void PresetLinks(IEnumerable<FieldEntry> fields, int objectId)
    {
        var links = LinksOf(objectId);
        foreach (var f in fields.Where(f => f.FieldGroup == Group && IsLinkField(f.Name)))
        {
            f.Value = links is not null && links.TryGetValue(f.Name, out var s) ? SubjectName(s) : string.Empty;
            _presets[f] = f.Value;
        }
    }

    /// <summary>Только поля-ссылки (у «Добавить» прочие свойства идут из таблицы справочника).</summary>
    public List<FieldEntry> BuildLinkFields()
        => PropertyColumns().Where(c => IsLinkField(c) || IsPlaceField(c))   // и место хранения (11.10.2026)
            .Select(c => IsPlaceField(c) ? NewPlaceField()
                : new FieldEntry { Name = c, FieldGroup = Group, Suggestions = SubjectChoices(), IconKind = FieldEntry.LinkChoiceKind })
            .ToList();

    /// <summary>Отложить выбор субъекта объектам записи «Добавить» (см. <see cref="StageLinks"/>).</summary>
    public void StageRecordLinks(string name, IEnumerable<FieldEntry> fields)
    {
        var n = TextNorm.Normalize(name ?? string.Empty);
        if (n.Length > 0)
        {
            StageLinks(n, fields);
        }
    }

    /// <summary>
    /// Отложить выбор субъекта итоговым объектам названия (пишется транзакцией действия). Пустое и не изменённое против показанного
    /// вначале – не откладывается (тогда связь переносится по правилам переноса). Неизвестное имя – отказ.
    /// </summary>
    private void StageLinks(string name, IEnumerable<FieldEntry> fields)
    {
        StagePlace(name, fields);   // место хранения – тем же путём (11.10.2026)
        foreach (var f in fields.Where(f => f.FieldGroup == Group && IsLinkField(f.Name)))
        {
            var text = TextNorm.Normalize(f.Value);
            var preset = _presets.TryGetValue(f, out var p) ? TextNorm.Normalize(p) : string.Empty;
            if (string.Equals(text, preset, StringComparison.CurrentCultureIgnoreCase))
            {
                continue;
            }

            int? subject = null;
            if (text.Length > 0)
            {
                subject = SubjectIdOf(text) ?? throw new InvalidOperationException(SubjectLink.UnknownSubject(text));
            }

            _repo.StageObjectLink(name, f.Name, subject);
        }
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

        // Выбор субъекта поля-ссылки – и у известного названия: связь принадлежит объекту (10.10.2026).
        var fieldList = propertyFields.ToList();
        StageLinks(normalized, fieldList);
        propertyFields = fieldList;

        if (_repo.FindId(CatalogObjects, NameColumn, normalized) is not null)
        {
            // Объект уже есть — свойства из справочника, не перезаписываем. Но если завело
            // его это же окно (первая попытка операции не удалась: транзакция откатилась, а
            // запись справочника осталась — она вне транзакции), название по-прежнему НАШЕ,
            // и цену на второй попытке терять не за что.
            return _created.Contains(normalized) ? normalized : null;
        }

        // НЕ ПИШЕМ, А ОТКЛАДЫВАЕМ (решение пользователя, 08.10.2026: все записи действия – одной транзакцией): название с
        // его свойствами заведётся первым шагом транзакции самого действия (IReferenceRepository.StageCatalogRecord), отказ
        // операции его не оставит. Окно сбрасывает отложенное после попытки записи (DiscardStaged).
        var values = CollectValues(propertyFields);
        _repo.StageCatalogRecord(normalized, values);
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
            if (f.FieldGroup != Group || !IsNameProperty(f.Name))
            {
                continue;   // ссылка и место – не значения справочника, а объекта (StageLinks)
            }

            var v = TextNorm.Normalize(f.Value);
            values[f.Name] = v.Length == 0 || v == FactorRule.Cross ? null : v;   // крестик – значения нет
        }

        return values;
    }
}
