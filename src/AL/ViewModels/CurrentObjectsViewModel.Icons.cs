using AL.Data;
using AL.Services;

namespace AL.ViewModels;

/// <summary>Кусок строки состояния режима «Иконки»: значок (поле формы) либо текст.</summary>
/// <see cref="GapAfter"/> – последний значок: за ним отступ, как между свойствами.
public sealed record IconStatusItem(FieldEntry? Icon, string? Text, bool GapAfter = false);

/// <summary>
/// РЕЖИМ «ИКОНКИ» СПИСКОВ ОБЪЕКТОВ (решение пользователя, 06.10.2026, попытка № 2; пока только «Все объекты»).
/// Под значком – название, остальное о выделенном объекте – строкой состояния под полем иконок, в порядке
/// пользователя: а) Фт, Сч, Вщ, Пл, Рз значками; б) дата – без подписи: одна – поступил, две – поступил и выбыл; в) пользовательские свойства (пустые пропускаются);
/// г) К, М, Н… вида «К=5» (в новом интерфейсе величин – «Число=5» и переключатель единиц справа); д) «Рв=8»; е) контрагент, если есть. Строится из полей формы – значки и форматы те же.
/// </summary>
public partial class CurrentObjectsViewModel
{
    private static readonly string[] IconOrder =
    {
        "Фт", ObjectTraits.Structure, ObjectTraits.Matter, ObjectPlanned.ShortName, ObjectReserve.ShortName
    };

    private IReadOnlyList<IconStatusItem> _iconStatus = Array.Empty<IconStatusItem>();

    /// <summary>Строка состояния под полем иконок (по выделенному объекту).</summary>
    public IReadOnlyList<IconStatusItem> IconStatus
    {
        get => _iconStatus;
        private set
        {
            _iconStatus = value;
            OnPropertyChanged();
        }
    }

    private FieldEntry? _iconUnit;

    /// <summary>
    /// ПЕРЕКЛЮЧАТЕЛЬ ЕДИНИЦ – справа в строке состояния (решение пользователя, 06.10.2026): то же поле «Ед.», что у формы
    /// (новый интерфейс величин; без него – null, переключателя нет). Выбор пересчитывает «Число» – строка перестраивается.
    /// </summary>
    public FieldEntry? IconUnit
    {
        get => _iconUnit;
        private set
        {
            _iconUnit = value;
            OnPropertyChanged();
        }
    }

    private string? _iconNumber;

    /// <summary>
    /// «ЧИСЛО=5» – ПРИЖАТО ВПРАВО, К ПЕРЕКЛЮЧАТЕЛЮ ЕДИНИЦ (решение пользователя, 15.10.2026; прежде – в общем ряду строки состояния).
    /// null – числа нет (прежний интерфейс величин: «К=5» и прочие – в общем ряду).
    /// </summary>
    public string? IconNumber
    {
        get => _iconNumber;
        private set
        {
            _iconNumber = value;
            OnPropertyChanged();
        }
    }

    private void RebuildIconStatus()
    {
        var fields = SelectedFields.ToList();
        IconStatus = BuildIconStatus(fields);
        var number = fields.FirstOrDefault(f => f.Name == "Число") is { } n && !string.IsNullOrWhiteSpace(n.Value) ? n.Value.Trim() : null;
        IconNumberNegative = number != null && (number.StartsWith('-') || number.StartsWith('−'));
        IconNumber = number == null ? null : Lang.T("Число") + "=" + number;
    }

    private bool _iconNumberNegative;

    /// <summary>ОТРИЦАТЕЛЬНОЕ «ЧИСЛО» – КРАСНЫМ, как в «Таблице» (решение пользователя, 27.10.2026).</summary>
    public bool IconNumberNegative
    {
        get => _iconNumberNegative;
        private set
        {
            _iconNumberNegative = value;
            OnPropertyChanged();
        }
    }

    protected override void AfterCurrentFieldsBuilt()
    {
        if (!SupportsIconMode)
        {
            return;
        }

        var unit = SelectedFields.FirstOrDefault(f => f.Name == "Ед.");
        if (unit?.ViewChosen is { } chosen)
        {
            unit.ViewChosen = label =>
            {
                chosen(label);
                RebuildIconStatus();
            };
        }

        IconUnit = unit;
        RebuildIconStatus();
        OnPropertyChanged(nameof(SelectedHasPicture));
    }

    /// <summary>
    /// «Иконки» – во ВСЕХ списках объектов: отчёты и окна выбора действий, только верхняя таблица (решение пользователя,
    /// 06.10.2026; прежде – только «Все объекты»). Нижняя таблица выбора и окна выполнения действий – без иконок.
    /// </summary>
    public override bool SupportsIconMode => true;

    // ==================== Вид иконок (решение пользователя, 07.10.2026; во всех списках объектов с иконками) ====================

    /// <summary>Вид иконок по образцу Проводника: крупные (круг, название под ним), мелкие (кружок, название справа,
    /// строками), список (то же столбцами, прокрутка вбок).</summary>
    public const int IconSizeNormal = 0, IconSizeSmall = 1, IconSizeList = 2;

    /// <summary>Есть ли у окна выбор вида иконок: у всех списков с иконками (решение пользователя, 07.10.2026; прежде – только
    /// «Все объекты»). Память вида – своя у каждого окна.</summary>
    public virtual bool SupportsIconSizes => SupportsIconMode;

    /// <summary>Пункты выбора – по номеру вида. Один набор на все окна: разметка списков переиспользуется с другой моделью – выбор не
    /// сбрасывается сменой ItemsSource.</summary>
    public IReadOnlyList<string> IconSizeChoices => IconSizeNames;

    /// <summary>Пункты вида иконок – общие с окном выбора «Добавить».</summary>
    public static IReadOnlyList<string> IconSizeNames { get; } = new[] { "Крупные", "Мелкие", "Список" };

    private int? _iconSize;

    /// <summary>Выбранный вид иконок – запоминается между сеансами по ключу окна.</summary>
    public int IconSize
    {
        get => _iconSize ??= SupportsIconSizes ? Math.Clamp(UserSettings.Current.GetViewMode(SettingsKey + ": вид иконок", IconSizeNormal), 0, 2) : IconSizeNormal;
        set
        {
            // −1 – список выбора на миг остался без пунктов (смена модели у разметки): это не выбор пользователя; у окна без выбора вида – тоже нечего помнить.
            if (value < 0 || !SupportsIconSizes)
            {
                return;
            }

            value = Math.Clamp(value, 0, 2);
            if (_iconSize == value)
            {
                return;
            }

            _iconSize = value;
            UserSettings.Current.SetViewMode(SettingsKey + ": вид иконок", value);
            UserSettings.Current.Save(); // на диск сразу, как режим просмотра: иначе после перезапуска вид забывался
            OnPropertyChanged();
        }
    }

    // ==================== Картинки объектов (решения пользователя, 06.10.2026) ====================

    /// <summary>Обработчик смены картинок – держится здесь: служба помнит его слабой ссылкой (ObjectPictures.Listen).</summary>
    private readonly Action _picturesListener;

    /// <summary>Номер изменения картинок – по нему плитка перечитывает свои круги (ObjectPictures.Version).</summary>
    public int PictureVersion => ObjectPictures.Version;

    /// <summary>Картинки сменились (записана, удалена, переехала) – плитке и значкам пора перечитать.</summary>
    protected void OnPicturesChanged()
    {
        OnPropertyChanged(nameof(PictureVersion));
        OnPropertyChanged(nameof(SelectedHasPicture));
    }

    /// <summary>Название выделенного объекта (им зовётся файл картинки).</summary>
    public string? SelectedObjectName
    {
        get
        {
            try
            {
                return SelectedRow is { } row && row.Row.Table.Columns.Contains("Название")
                    ? (row["Название"] as string)?.Trim()
                    : null;
            }
            catch
            {
                return null;
            }
        }
    }

    public bool SelectedHasPicture => ObjectPictures.Exists(SelectedObjectName);

    /// <summary>
    /// Картинка для выделенного объекта: окно «Картинка объекта» (масштаб и фокус), «Сохранить» – файл в pics.
    /// Прежняя картинка заменяется без вопроса: человек сам выбрал новую. Логика – общая (ObjectPictureCommands, 07.10.2026).
    /// </summary>
    public bool EditPicture(System.Windows.Media.Imaging.BitmapSource source)
        => ObjectPictureCommands.Edit(SelectedObjectName, source, _jumpShell, Dialog);

    /// <summary>Картинка из файла (выбор либо перетаскивание из Проводника) – в окно масштаба и фокуса.</summary>
    public bool EditPictureFromFile(string path)
        => ObjectPictureCommands.EditFromFile(SelectedObjectName, path, _jumpShell, Dialog);

    /// <summary>Картинка из буфера обмена (из сети, из другой программы); null – в буфере её нет.</summary>
    public bool EditPictureFromClipboard(System.Windows.Media.Imaging.BitmapSource? source)
        => ObjectPictureCommands.EditFromClipboard(SelectedObjectName, source, _jumpShell, Dialog);

    /// <summary>Дублировать картинку названия <paramref name="from"/> для выделенного объекта.</summary>
    public bool DuplicatePicture(string from) => ObjectPictureCommands.Duplicate(from, SelectedObjectName, Dialog);

    /// <summary>Очистить иконку: картинка удаляется из папки pics (с вопросом).</summary>
    public bool ClearPicture() => ObjectPictureCommands.Clear(SelectedObjectName, Dialog);

    private IReadOnlyList<IconStatusItem> BuildIconStatus(List<FieldEntry> fields)
    {
        var items = new List<IconStatusItem>();
        if (fields.Count == 0)
        {
            return items;
        }

        // а) значки – в порядке Фт, Сч, Вщ, Пл, Рз.
        foreach (var name in IconOrder)
        {
            if (fields.FirstOrDefault(f => f.Name == name && !string.IsNullOrEmpty(f.IconKind)) is { } icon)
            {
                items.Add(new IconStatusItem(icon, null));
            }
        }

        if (items.Count > 0)
        {
            items[^1] = items[^1] with { GapAfter = true };
        }

        static bool Filled(FieldEntry f) => !string.IsNullOrWhiteSpace(f.Value);

        // б) дата БЕЗ ПОДПИСИ (решение пользователя, 06.10.2026): одна – поступил (у планового – срок), две – поступил и выбыл.
        foreach (var name in new[] { "Поступил", "Выбыл" })
        {
            if (fields.FirstOrDefault(f => f.Name == name && Filled(f)) is { } date)
            {
                items.Add(new IconStatusItem(null, date.Value));
            }
        }

        static bool IsLaborField(FieldEntry f) => f.Name is Labor.ConsumedColumn or Labor.SpentColumn or Labor.ConsumedShort or Labor.SpentShort;

        static bool IsMeasure(FieldEntry f) => Measures.ByShortOrField(f.Name) is not null
            || f.Name is "Число" or "Ед.";

        // в) пользовательские свойства – всё прочее текстовое, кроме названия (оно под значком).
        foreach (var f in fields)
        {
            if (!string.IsNullOrEmpty(f.IconKind) && f.IconKind != "UnitView"
                || f.Name is "Название" or "Поступил" or "Выбыл" or "Контрагент" or WorkTimeRule.Column
                || IsLaborField(f)   // Пв и Ов – ниже сокращённо, «Пв=5» (решение пользователя, 15.10.2026)
                || IsMeasure(f) || !Filled(f) || f.Value == FactorRule.Cross)
            {
                continue;
            }

            items.Add(new IconStatusItem(null, f.Name + ": " + f.Value));
        }

        // г) величины: «К=5»; в новом интерфейсе величин «Число=5» – справа, у переключателя единиц (IconNumber, 15.10.2026).
        if (!fields.Any(f => f.Name == "Число"))
        {
            foreach (var m in Measures.All)
            {
                if (fields.FirstOrDefault(f => Measures.ByShortOrField(f.Name) == m && Filled(f)) is { } amount)
                {
                    items.Add(new IconStatusItem(null, Lang.T(m.Short) + "=" + amount.Value));
                }
            }
        }

        // д) Труда нет – расчётная величина, в таблицах объектов не выводится (решение пользователя, 16.10.2026).

        // Пв и Ов – накопители Труда (решение пользователя, 14.10.2026).
        foreach (var (col, abbr) in new[] { (Labor.ConsumedColumn, Labor.ConsumedShort), (Labor.SpentColumn, Labor.SpentShort) })
        {
            // MapFormField уже исключил скрытые Ов/Пв из fields. Повторный запрос здесь
            // открывал ещё два соединения после завершения ReadMemo загрузки списка,
            // даже когда этих полей вообще не было среди отображаемых.
            if (fields.FirstOrDefault(f => (f.Name == col || f.Name == abbr) && Filled(f)) is { } part)
            {
                items.Add(new IconStatusItem(null, Lang.T(abbr) + "=" + part.Value));
            }
        }


        // е) контрагент.
        if (fields.FirstOrDefault(f => f.Name == "Контрагент" && Filled(f)) is { } counterparty)
        {
            items.Add(new IconStatusItem(null, Lang.T("Контрагент") + ": " + counterparty.Value));
        }

        return items;
    }

    public bool IsLaborFieldHidden(string name)
    {
        var shortName = name switch
        {
            Labor.ConsumedColumn or Labor.ConsumedShort => Labor.ConsumedShort,
            Labor.SpentColumn or Labor.SpentShort => Labor.SpentShort,
            _ => null
        };
        return shortName is not null && Repo.IsFieldHidden(SubjectLink.ObjectsTable, shortName);
    }
}
