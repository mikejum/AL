using System.IO;
using System.Text.Json;

namespace AL.Services;

/// <summary>
/// Пользовательские настройки, сохраняемые между сеансами в файле
/// settings.json в папке программы: параметры системы, режим просмотра (Таблица/Форма)
/// по каждому отчёту и ширина столбцов таблиц. Загружается лениво при первом обращении.
/// </summary>
public sealed class UserSettings
{
    private static readonly object Gate = new();
    private static UserSettings? _current;

    /// <summary>Единственный экземпляр (лениво загружается из файла).</summary>
    public static UserSettings Current
    {
        get
        {
            lock (Gate)
            {
                return _current ??= Load();
            }
        }
    }

    // ---- Сохраняемые поля (сериализуются в JSON) ----

    /// <summary>Открытая вкладка страницы единиц измерения (столбец измерителя, включая пользовательские).</summary>
    public string MeasureUnitsTab { get; set; } = string.Empty;

    /// <summary>Открытая валюта на странице единиц номинала.</summary>
    public string MeasureUnitsCurrencyTab { get; set; } = string.Empty;

    /// <summary>Параметр системы: учитывать будущие объекты в отчётах (по умолчанию да).</summary>
    public bool IncludeFutureInReports { get; set; } = true;

    /// <summary>Показывать служебные (авто-) записи. По умолчанию — нет.</summary>
    public bool ShowServiceRecords { get; set; }

    /// <summary>
    /// ЯЗЫК ИНТЕРФЕЙСА: «ru» (по умолчанию) или «en». Переключается в левой панели над меню и
    /// запоминается между сеансами. Затрагивает ТОЛЬКО надписи программы: содержимое базы
    /// (названия объектов, поля справочников, значения) остаётся как есть — оно принадлежит
    /// пользователю, а не программе.
    /// </summary>
    public string Language { get; set; } = "ru";

    /// <summary>
    /// Параметр системы: ВЫСЧИТЫВАТЬ ЦЕНУ АВТОМАТИЧЕСКИ (по умолчанию да). Выключено —
    /// Система не назначает цен вовсе, все цены вписывает пользователь.
    /// </summary>
    public bool AutoPrice { get; set; } = true;

    /// <summary>
    /// Параметр системы: ВЫСЧИТЫВАТЬ КОЭФФИЦИЕНТЫ ПЕРЕВОДА АВТОМАТИЧЕСКИ (решение пользователя,
    /// 19.09.2026; по умолчанию да). Включено — новые «К↔М» и прочие, определённые «Собрать»,
    /// «Сплавить» и «Изменить», пишутся в справочник без вопроса; выключено — не пишутся вовсе.
    /// </summary>
    public bool AutoFactors { get; set; } = true;

    /// <summary>
    /// Параметр системы: СЧИТАТЬ КОЭФФИЦИЕНТЫ ПЕРЕВОДА в отчётах (прежде – флажок настройки
    /// «Остатков и оборотов», перенесён сюда решением пользователя, 19.09.2026). По умолчанию да.
    /// </summary>
    public bool UseFactors { get; set; } = true;

    /// <summary>
    /// Момент коэффициентов перевода: false — на текущий момент (современные), true — на конец
    /// отчётного периода (исторические). Тем же выбором считаются доли в «Вещественном составе»
    /// и «Поставщиках объекта».
    /// </summary>
    public bool FactorAtPeriodEnd { get; set; }

    /// <summary>Трудовое время показывается всегда. Старое сохранённое значение игнорируется.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public bool ShowWorkTime { get => true; set { } }


    /// <summary>
    /// ПОЛЯ «ОБЪЁМ», «ДЛИНА», «ПЛОЩАДЬ» ПОКАЗЫВАЮТСЯ ВСЕГДА, ВЕЛИЧИНА – «ЧИСЛОМ» И «ЕДИНИЦЕЙ ИЗМЕРЕНИЯ» (решения пользователя,
    /// 06.10.2026; галочки «Параметров системы» удалены при подготовке к релизу, 20.10.2026). В настройках не хранятся:
    /// переключатели остались только для тестов прежнего вида (см. MeasureDisplay, NumberUnitPreview).
    /// </summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public bool ShowVolume { get; set; } = true;

    /// <summary>См. <see cref="ShowVolume"/>.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public bool ShowLength { get; set; } = true;

    /// <summary>См. <see cref="ShowVolume"/>.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public bool ShowArea { get; set; } = true;

    /// <summary>См. <see cref="ShowVolume"/>.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public bool NumberUnitMode { get; set; } = true;

    /// <summary>
    /// Параметр системы: ПРИНУДИТЕЛЬНЫЙ РАСЧЁТ ТРУДОВОЙ СТОИМОСТИ (решение пользователя, 30.09.2026; по
    /// умолчанию нет – 15.11.2026). Включено – в окнах действий строка «Работа выполнена» обязательна. Настраивается независимо от показа трудового времени.
    /// </summary>
    public bool ForceCostCalculation { get; set; } = false;

    /// <summary>
    /// Параметр системы: ВКЛЮЧИТЬ РЕЗЕРВИРОВАНИЕ (решение пользователя, 17.09.2026; по умолчанию нет – решение пользователя, 15.11.2026).
    /// Выключено — новые резервы не создаются. Уже записанные ссылки остаются видимыми
    /// и снимаются обычным порядком при выбытии половин.
    /// </summary>
    public bool ReserveEnabled { get; set; } = false;

    /// <summary>
    /// ВЫБОРКА ПО ЗАПРОСУ (решение пользователя, 09.10.2026): флажок в шапке окон списков – таблица заполняется только по кнопке
    /// «Показать» (см. ReportViewModelBase.LoadOnDemandMode). По умолчанию снят – всё как прежде.
    /// </summary>
    public bool LoadOnDemand { get; set; } = false;

    // «ЦЕНА ЕДИНИЦЫ РАБОЧЕГО ВРЕМЕНИ» СНЯТА (решение пользователя, 10.10.2026): цена часа не используется. Прежний ключ в
    // settings.json при чтении пропускается.

    // ---- Глубина деревьев ----

    /// <summary>Наименьшая допустимая глубина построения дерева.</summary>
    public const int MinTreeDepth = 1;

    /// <summary>Наибольшая допустимая глубина построения дерева.</summary>
    public const int MaxTreeDepth = 50;

    /// <summary>Глубина по умолчанию — прежнее зашитое значение.</summary>
    public const int DefaultTreeDepth = 12;

    /// <summary>
    /// Параметр системы: до какого уровня строить деревья («История объекта»,
    /// «Вложенность»). Значение из файла может быть любым, поэтому берётся через
    /// <see cref="ClampTreeDepth"/>.
    /// </summary>
    public int TreeDepth { get; set; } = DefaultTreeDepth;

    /// <summary>
    /// ГЛУБИНА ТРАССИРОВКИ ИЕРАРХИИ (решение пользователя, 14.10.2026): общий параметр системы для всех обходов истории –
    /// «Трассировка», «История», «Составные части». По умолчанию наибольшая; прежний TreeDepth (скрыт с 06.10.2026) не читается –
    /// в файлах настроек осело его умолчание 12, а обходы с тех пор шли на всю глубину.
    /// </summary>
    public int TraceDepth { get; set; } = MaxTreeDepth;

    /// <summary>Действующая глубина обходов (в пределах).</summary>
    public static int Depth => ClampTreeDepth(Current.TraceDepth);

    /// <summary>Загнать глубину в допустимые пределы.</summary>
    public static int ClampTreeDepth(int value)
        => value < MinTreeDepth ? MinTreeDepth : value > MaxTreeDepth ? MaxTreeDepth : value;

    /// <summary>Сохранённые пользователем настройки отчётов «Остатки-обороты».</summary>
    public System.Collections.Generic.List<SavedReport> SavedReports { get; set; } = new();

    /// <summary>Сохранённые отчёты «Трассировки» (решение пользователя, 13.10.2026; см. TraceReportStore).</summary>
    public System.Collections.Generic.List<SavedTraceReport> SavedTraceReports { get; set; } = new();

    /// <summary>
    /// ОТЧЁТЫ ГОТОВОЙ ВЕРСИИ, УЖЕ ПРЕДЛОЖЕННЫЕ (решение пользователя, 16.10.2026; см. DefaultReports): ключи «trace:Название». Отчёт из
    /// файла заводится один раз – удалённый пользователем больше не появляется.
    /// </summary>
    public System.Collections.Generic.List<string> DefaultReportsOffered { get; set; } = new();

    /// <summary>Картинки иконок готовой версии уже скопированы в pics при первом запуске (DefaultPictures, 23.10.2026).</summary>
    public bool DefaultPicturesInstalled { get; set; }

    /// <summary>Логин последнего входа в Систему (регистрация, 24.10.2026): окно входа предлагает его первым.</summary>
    public string LastOperatorLogin { get; set; } = string.Empty;

    /// <summary>
    /// Названия, у которых пользователь очистил иконку (ObjectPictures.Delete): похожая картинка им сама не подбирается
    /// (ObjectPictures.AdoptSimilar, решение пользователя, 24.10.2026) – иначе очищенная иконка тут же возвращалась бы.
    /// </summary>
    public System.Collections.Generic.List<string> PicturesDeclined { get; set; } = new();

    /// <summary>Формы – листы с текстом и ссылками на отчёты (решение пользователя, 14.10.2026; см. FormStore).</summary>
    public System.Collections.Generic.List<SavedForm> SavedForms { get; set; } = new();

    /// <summary>Отчёт «Трассировки», выбранный в кнопке-списке «1. Объекты».</summary>
    public string? ChosenTraceReport { get; set; }

    /// <summary>
    /// Параметр системы: основная валюта. Значение берётся из словаря обязательного поля
    /// «Валюта» справочника объектов (или вводится вручную — тогда добавляется в словарь).
    /// ПО УМОЛЧАНИЮ — «Рубли» (решение пользователя, Помощь: «указать основную валюту (по
    /// умолчанию – рубли)»): новая и очищенная база начинает с рублей, а не с пустоты.
    /// </summary>
    public string MainCurrency { get; set; } = DefaultMainCurrency;

    /// <summary>Основная валюта новой базы (в написании словаря — с заглавной, см. TextNorm).</summary>
    public const string DefaultMainCurrency = "Рубли";

    /// <summary>
    /// ОСНОВНАЯ ВАЛЮТА НЕ БЫВАЕТ ПУСТОЙ (решение пользователя, 06.10.2026): поле теперь только выбирает из словаря, и стёртое
    /// прежде значение вернуть было бы нечем – пустое становится «Рубли». true – значение поставлено.
    /// </summary>
    public bool EnsureMainCurrency()
    {
        if (!string.IsNullOrWhiteSpace(MainCurrency))
        {
            return false;
        }

        MainCurrency = DefaultMainCurrency;
        Save();
        return true;
    }

    /// <summary>
    /// Параметр системы: брать текущую дату-время с часов компьютера (по умолчанию да).
    /// Иначе используется <see cref="CustomNow"/>.
    /// </summary>
    public bool UseSystemTime { get; set; } = true;

    /// <summary>Произвольная дата-время (когда системные часы отключены).</summary>
    public DateTime? CustomNow { get; set; }

    /// <summary>
    /// ТЕКУЩИЙ СУБЪЕКТ ПРОШЛОГО СЕАНСА (ID записи справочника субъектов). При запуске программа
    /// возвращается к нему, а не к первой записи: работают обычно за одного субъекта, и
    /// переключаться заново при каждом запуске незачем. Записи может уже не быть (субъекта
    /// удалили, базу очистили) — тогда берётся сам пользователь (первая запись).
    /// Имя не храним: его можно сменить, и ключом оно быть не может.
    /// </summary>
    public int? CurrentSubjectId { get; set; }

    /// <summary>
    /// ОТКРЫТЫЙ ЯРЛЫК СПРАВОЧНИКА СУБЪЕКТОВ ПРОШЛОГО СЕАНСА: 0 — «Свои», 1 — «Чужие»
    /// (см. <see cref="AL.Data.SubjectSide"/>). Работают обычно с одной половиной справочника,
    /// и возвращать её каждый раз вручную незачем. Значение из файла загоняется в пределы
    /// (<c>SubjectSide.Clamp</c>): в настройках может оказаться что угодно.
    /// </summary>
    public int SubjectsTab { get; set; }

    /// <summary>
    /// Ярлык, открытый в окне ВЫБОРА КОНТРАГЕНТА: 0 — «Свои», 1 — «Чужие». Помнится отдельно
    /// от ярлыка самого справочника: там правят записи, здесь выбирают участника операции, и
    /// половина обычно нужна другая.
    /// </summary>
    public int CounterpartyTab { get; set; }

    /// <summary>
    /// ПАПКА ИСХОДЯЩЕЙ КОРРЕСПОНДЕНЦИИ — куда программа кладёт наши накладные и ответы.
    /// Пусто — обычное место «Загрузок» (см. <see cref="AL.Services.DownloadFolder"/>).
    /// </summary>
    public string OutgoingFolder { get; set; } = string.Empty;

    /// <summary>
    /// ПАПКА ВХОДЯЩЕЙ КОРРЕСПОНДЕНЦИИ — с неё начинается окно выбора файла при загрузке.
    /// Держать входящее и исходящее в одной куче неудобно: файлов много, и свои с чужими
    /// путаются.
    /// </summary>
    public string IncomingFolder { get; set; } = string.Empty;

    /// <summary>
    /// ЧТО ДЕЛАТЬ С ПРИСЛАННЫМ ОБЪЕКТОМ, У КОТОРОГО СВОЙСТВА РАСХОДЯТСЯ С НАШИМИ (у названия,
    /// которое в базе уже есть): false — записать за ним НАШИ свойства (по умолчанию),
    /// true — принять его под ДРУГИМ, свободным названием.
    ///
    /// Правило единства одноимённых объектов — наше, и у контрагента оно своё: у него «Морковь»
    /// может быть весовой, у нас штучной. Отказывать в приёме из-за этого нельзя — накладная
    /// уже отправлена, и её надо принять.
    /// </summary>
    public bool RenameConflictingObjects { get; set; }

    /// <summary>
    /// СОЗДАВАТЬ ЛИ СВОЙСТВА, УКАЗАННЫЕ В НАКЛАДНЫХ КОНТРАГЕНТОВ (по умолчанию НЕТ).
    /// Состав свойств — дело хозяина базы, и чужая накладная не должна молча заводить у него
    /// новые поля. Выключено — записываются только те свойства, которые в Системе уже есть.
    /// </summary>
    public bool CreatePacketFields { get; set; }

    /// <summary>
    /// СИНХРОНИЗИРОВАТЬ ЛИ УЧЁТ С КОНТРАГЕНТАМИ (по умолчанию НЕТ — решение пользователя).
    ///
    /// Включено — работа с чужим субъектом идёт через извещения: вещь не уходит, пока он не
    /// ответил, у него в базе появляется своя половина записи, и обе базы сходятся.
    ///
    /// Выключено — учёт ведётся ТОЛЬКО У СЕБЯ. Операции те же и номера у них те же, но пишется
    /// одна наша половина: у передачи расход, у получения приход. Чужой базы нет, и заводить
    /// в ней нечего; переписки тоже нет — вещь уходит сразу.
    ///
    /// Общая настройка; у отдельного контрагента может быть своя (см. SubjectSettings.Sync).
    /// </summary>
    public bool SyncWithCounterparties { get; set; }

    /// <summary>
    /// ЗАГРУЖАТЬ ВХОДЯЩУЮ КОРРЕСПОНДЕНЦИЮ САМОЙ (по умолчанию ДА, решение пользователя):
    /// при входе в «Принять решение» всё лежащее во входящих папках принимается без кнопки.
    /// Включено — «Загрузить в Систему» в «Корреспонденции» притушена.
    /// </summary>
    public bool AutoLoadMail { get; set; } = true;

    /// <summary>
    /// ЧТО ЕЩЁ УДАЛЯЕТ «ОЧИСТИТЬ БАЗУ» (решение пользователя, 16.10.2026; по умолчанию – нет): отчёты «Остатков и оборотов», отчёты
    /// «Трассировки», «Формы». Прежде очистка всегда удаляла отчёты «Остатков и оборотов» и «Трассировки» (кроме трёх), формы – никогда.
    /// </summary>
    public bool ClearDeletesBalanceReports { get; set; }

    public bool ClearDeletesTraceReports { get; set; }

    public bool ClearDeletesForms { get; set; }

    /// <summary>Удалять картинки иконок (папка pics рядом с базой) при очистке базы (решение пользователя, 17.10.2026; по умолчанию – нет).</summary>
    public bool ClearDeletesPictures { get; set; }

    public Dictionary<string, bool> DatabaseSectionChoices { get; set; } = new();

    /// <summary>
    /// МЕТОД ВЫБЫТИЯ МНОЖЕСТВЕННЫХ ОБЪЕКТОВ (решение пользователя, 08.09.2026): какие партии кучи
    /// берутся при изъятии части — ФИФО (раньше поступившие, по умолчанию) либо ЛИФО (см. Lots).
    /// </summary>
    public string WriteOffMethod { get; set; } = AL.Data.Lots.Fifo;

    /// <summary>
    /// ВЕЩЕСТВЕННЫЙ СОСТАВ И СОСТАВНЫЕ ЧАСТИ У МНОЖЕСТВЕННОГО ОБЪЕКТА (решение пользователя,
    /// 10.09.2026): false — считать для кучи ЦЕЛИКОМ (по умолчанию), true — для ОДНОЙ штуки,
    /// выбранной методом выбытия (см. WriteOffMethod). «Историю объекта» не затрагивает: там
    /// показываются события как есть.
    /// </summary>
    public bool CompositionForSingleUnit { get; set; }

    /// <summary>
    /// НАСТРОЙКА ОТЧЁТА «ОСТАТКИ-ОБОРОТЫ» ПРОШЛОГО СЕАНСА. Хранится той же записью, что и
    /// сохранённые отчёты (только без имени): период, числовые поля, отборы, иерархия со всеми
    /// критериями и склейками. При запуске окно настройки восстанавливает её поверх умолчаний —
    /// работают обычно с одним и тем же отчётом, и собирать его заново при каждом запуске незачем.
    /// </summary>
    public SavedReport? LastReportSetup { get; set; }

    /// <summary>Размер и состояние главного окна и ширина левого меню (между сеансами).</summary>
    public double? WindowWidth { get; set; }
    public double? WindowHeight { get; set; }
    public double? MenuWidth { get; set; }
    public bool WindowMaximized { get; set; }

    /// <summary>Положение окна (левый верхний угол); применяется, если угол виден на экранах.</summary>
    public double? WindowLeft { get; set; }
    public double? WindowTop { get; set; }

    /// <summary>
    /// Открытый пункт, раскрытые ветви и прокрутка левого меню прошлого сеанса (решение
    /// пользователя, 23.09.2026; см. <see cref="MenuMemory"/>).
    /// </summary>
    public MenuMemory? Menu { get; set; }

    /// <summary>Режим «Форма» по каждому отчёту (ключ — название отчёта).</summary>
    public Dictionary<string, bool> FormModeByReport { get; set; } = new();

    /// <summary>Ширина столбцов: отчёт → (столбец → ширина в пикселях).</summary>
    public Dictionary<string, Dictionary<string, double>> ColumnWidthsByReport { get; set; } = new();

    // ---- Доступ ----

    public bool GetFormMode(string report, bool fallback)
        => !string.IsNullOrEmpty(report) && FormModeByReport.TryGetValue(report, out var v) ? v : fallback;

    /// <summary>
    /// РЕЖИМ ПРОСМОТРА С НЕСКОЛЬКИМИ ВИДАМИ (таблица/форма/дерево/сеть) — номером, по ключу окна.
    /// Двухпозиционный <see cref="FormModeByReport"/> для «Истории объекта» не годится: видов
    /// четыре. Запоминается в общем порядке (решение пользователя, 07.09.2026).
    /// </summary>
    public Dictionary<string, int> ViewModeByReport { get; set; } = new();

    public int GetViewMode(string report, int fallback)
        => !string.IsNullOrEmpty(report) && ViewModeByReport.TryGetValue(report, out var v) ? v : fallback;

    public void SetViewMode(string report, int value)
    {
        if (!string.IsNullOrEmpty(report))
        {
            ViewModeByReport[report] = value;
        }
    }

    public void SetFormMode(string report, bool value)
    {
        if (string.IsNullOrEmpty(report))
        {
            return;
        }

        FormModeByReport[report] = value;
    }

    public double? GetColumnWidth(string report, string column)
    {
        if (string.IsNullOrEmpty(report) || string.IsNullOrEmpty(column))
        {
            return null;
        }

        return ColumnWidthsByReport.TryGetValue(report, out var map) && map.TryGetValue(column, out var w)
            ? w
            : null;
    }

    public void SetColumnWidth(string report, string column, double width)
    {
        if (string.IsNullOrEmpty(report) || string.IsNullOrEmpty(column) || width <= 0)
        {
            return;
        }

        if (!ColumnWidthsByReport.TryGetValue(report, out var map))
        {
            map = new Dictionary<string, double>();
            ColumnWidthsByReport[report] = map;
        }

        map[column] = width;
    }

    // ---- Хранилище ----

    /// <summary>
    /// ПАПКА НАСТРОЕК ДЛЯ ТЕСТОВ (05.10.2026): тесты, менявшие основную валюту и прочее, сохраняли настоящий
    /// settings.json пользователя (так в нём оказался «RUB»). Задано – файл настроек живёт здесь, а не в
    /// папке exe. Ставит его сборка тестов при загрузке, до первого обращения к <see cref="Current"/>.
    /// </summary>
    public static string? DirectoryOverride { get; set; }

    /// <summary>Все версии хранят профиль внутри папки exe; тестовая папка имеет приоритет.</summary>
    public static string SettingsDirectory => DirectoryOverride ?? AppContext.BaseDirectory;

    private static string FilePath
    {
        get
        {
            // Перенос всей папки готовой версии переносит настройки, отчёты и формы.
            // Старый профиль AppData автоматически не подхватывается.
            var tag = AppInstance.IsProgramBase ? string.Empty : AppInstance.Tag;
            return Path.Combine(SettingsDirectory, tag.Length == 0 ? "settings.json" : $"settings-{tag}.json");
        }
    }

    private static UserSettings Load()
    {
        try
        {
            var path = FilePath;
            if (File.Exists(path))
            {
                var json = File.ReadAllText(path);
                var loaded = JsonSerializer.Deserialize<UserSettings>(json);
                if (loaded is not null)
                {
                    return loaded;
                }

                // Файл есть, а разобрался в «ничто» (текст «null», пустышка) — это тоже
                // непрочитанный файл: писать поверх нельзя.
                if (json.Trim().Length > 0)
                {
                    TryKeepBadFile();
                    return new UserSettings { _loadFailed = true };
                }
            }
        }
        catch (Exception ex)
        {
            DebugLog.Write($"Не удалось прочитать настройки: {ex.GetType().Name}: {ex.Message}");
            // ПОВРЕЖДЁННЫЙ ИЛИ НЕДОСТУПНЫЙ ФАЙЛ. Умолчаниями пользоваться можно, а вот ПИСАТЬ
            // поверх нельзя: в файле лежат сохранённые отчёты и умолчания операций, и запись
            // при выходе стёрла бы их окончательно. Помечаем — и до конца сеанса не сохраняем.
            var broken = new UserSettings { _loadFailed = true };
            TryKeepBadFile();
            return broken;
        }

        return new UserSettings();
    }

    /// <summary>
    /// Файл настроек не прочитался. Пока это так, сохранение запрещено: незачем менять обрывок
    /// на пустоту. Признак живёт до конца сеанса — файл читается один раз.
    /// </summary>
    private bool _loadFailed;

    /// <summary>Настройки не прочитались (для сообщений и для запрета записи).</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public bool LoadFailed => _loadFailed;

    /// <summary>
    /// Отложить непрочитанный файл в сторону (settings.json.bad) — так его можно поправить
    /// руками. Не вышло отложить — ничего страшного: запись всё равно запрещена.
    /// </summary>
    private static void TryKeepBadFile()
    {
        try
        {
            var path = FilePath;
            if (!File.Exists(path))
            {
                return;
            }

            var bad = path + ".bad";
            File.Copy(path, bad, overwrite: true);
        }
        catch
        {
            // не удалось — молчим
        }
    }

    /// <summary>
    /// УМОЛЧАНИЯ для свойств операций: ключ → значение. Ключ у операций пользователя —
    /// «номер|свойство», у служебных — «Sномер|случай»: под одним номером служебных
    /// случаев несколько, и умолчания у них разные.
    ///
    /// Хранятся здесь, а не в базе: это предпочтения пользователя, а не данные учёта.
    /// </summary>
    public Dictionary<string, string> OperationDefaults { get; set; } = new();

    /// <summary>
    /// ПОКАЗ «Рв» ПЕРЕКЛЮЧИЛИ — галочкой в «Параметрах системы» или с любого экрана
    /// (Ctrl+Shift+W). Таблицы следят за настройкой привязкой и меняются сами, а вот шапка
    /// ДЕРЕВА («История объекта», «Вложенность») прячет столбец НУЛЕВОЙ ШИРИНОЙ из кода —
    /// у столбца сетки видимости нет; и строки формы собираются один раз при чтении. Им и
    /// нужна эта весть: без неё окно, открытое до переключения, показывало бы прежнее.
    /// </summary>
    public static event Action? WorkTimeShownChanged;

    /// <summary>Разослать весть о переключении показа «Рв».</summary>
    public static void NotifyWorkTimeShown() => WorkTimeShownChanged?.Invoke();

    /// <summary>Умолчание для свойства (пусто, если не задано).</summary>
    public static string GetDefault(string key)
        => Current.OperationDefaults.TryGetValue(key, out var v) ? v : string.Empty;

    /// <summary>Умолчание задано (пусть даже пустым) — не то же, что «не задано».</summary>
    public static bool HasDefault(string key) => Current.OperationDefaults.ContainsKey(key);

    /// <summary>
    /// СНЯТЬ умолчание совсем — не «сделать пустым». Разница существенна: пустое умолчание
    /// означает «писать пустой комментарий» (пользователь стёр текст нарочно), а снятое —
    /// «не задано», и подставится заводской текст.
    /// </summary>
    public static void ClearDefault(string key)
    {
        lock (Gate)
        {
            if (Current.OperationDefaults.Remove(key))
            {
                Current.Save();
            }
        }
    }

    /// <summary>
    /// Задать умолчание. ПУСТОЕ ЗНАЧЕНИЕ ХРАНИТСЯ, а не убирает запись: у служебных
    /// операций пустое умолчание означает «писать пустой комментарий», и отличить его от
    /// «не задано» иначе нельзя.
    /// </summary>
    public static void SetDefault(string key, string? value)
    {
        lock (Gate)
        {
            Current.OperationDefaults[key] = (value ?? string.Empty).Trim();
            Current.Save();
        }
    }

    /// <summary>
    /// Убрать умолчания, привязанные к данным. При очистке базы исчезают свойства фаз и
    /// операций, а с ними теряют смысл и умолчания по ним. Остаются:
    /// — пользовательские по «Комментарию» (это свойство есть у любой операции всегда) — но
    ///   САМА ЗАПИСЬ сохраняется, а ТЕКСТ очищается: после очистки базы старый комментарий
    ///   пользовательской операции подставляться не должен.
    ///
    /// СЛУЖЕБНЫЕ УМОЛЧАНИЯ ВЫБРАСЫВАЮТСЯ ВМЕСТЕ С ПРОЧИМИ. Прежде они переживали очистку
    /// вместе с правкой пользователя, и «чистая база» получала его формулировки, а не
    /// первоначальные. Очистка возвращает Систему к исходному виду — значит и служебные
    /// тексты должны стать теми, что заданы в коде (решение пользователя). Записи не
    /// остаётся вовсе: и запись операции (ForService), и экран «Умолчания» читают
    /// незаданное умолчание как ВСТРОЕННЫЙ текст (ServiceFallback) — то есть первоначальный.
    /// Пустую строку сюда класть нельзя: пустое умолчание значит «писать пустой комментарий»,
    /// и служебные записи остались бы без пояснений вовсе.
    /// </summary>
    public static void ForgetDataBoundDefaults()
    {
        lock (Gate)
        {
            var keep = new Dictionary<string, string>();
            foreach (var pair in Current.OperationDefaults)
            {
                if (pair.Key.StartsWith("S", StringComparison.Ordinal))
                {
                    // Служебное умолчание — прочь: вернётся встроенный текст.
                }
                else if (pair.Key.EndsWith("|Комментарий", StringComparison.Ordinal))
                {
                    // Комментарий пользовательской операции: запись оставляем, значение чистим.
                    keep[pair.Key] = string.Empty;
                }

                // Прочие умолчания (свойства фаз/операций) привязаны к данным — выбрасываем.
                // Заводские тексты для них лежат в сборке (OperationDefaults.UserFields):
                // незаданное умолчание берётся оттуда, и заново набирать их не придётся.
            }

            Current.OperationDefaults = keep;
            Current.Save();
        }
    }

    /// <summary>
    /// ДЕНЕЖНЫЙ ОБЪЕКТ ПЕРЕИМЕНОВАЛИ — эталон стоимости зовётся по имени, значит имя надо
    /// поправить всюду, где оно записано: в сохранённых отчётах пользователя (здесь) и в
    /// открытой настройке отчёта (по событию ниже). Иначе отчёт, настроенный на «Доллар»,
    /// после переименования в «Доллар США» молча стал бы считаться в основной валюте — числа
    /// изменились бы в разы, а причина осталась бы в другом окне, в другой день.
    ///
    /// Ровно так же Система ведёт себя с ценами: переименование доводится до «Архива цен»
    /// (RenamePriceOwner), чтобы история осталась при объекте.
    /// </summary>
    public static void RenameReportStandard(string? oldName, string? newName)
    {
        var oldV = (oldName ?? string.Empty).Trim();
        var newV = (newName ?? string.Empty).Trim();
        if (oldV.Length == 0 || newV.Length == 0
            || string.Equals(oldV, newV, StringComparison.CurrentCulture))
        {
            return;
        }

        var changed = false;
        foreach (var report in Current.SavedReports)
        {
            if (string.Equals((report.ReportStandard ?? string.Empty).Trim(), oldV,
                    StringComparison.CurrentCultureIgnoreCase))
            {
                report.ReportStandard = newV;
                changed = true;
            }
        }

        if (changed)
        {
            Current.Save();
        }

        // Оповещаем ВСЕГДА, даже когда сохранённых отчётов нет: открытая настройка отчёта
        // держит свой выбор эталона отдельно от них.
        ReportStandardRenamed?.Invoke(oldV, newV);
    }

    /// <summary>
    /// СУБЪЕКТА ПЕРЕИМЕНОВАЛИ — в сохранённых отчётах он записан ИМЕНЕМ (в критерии уровня
    /// «Субъект: Имя», в подписи списка отчётов и в сохранённом пути провала), и старое имя
    /// после переименования не совпадёт ни с одной строкой: отчёт открылся бы ПУСТЫМ, ничего
    /// не сказав. Правим имя всюду, где оно записано.
    ///
    /// Это относится и к САМОМУ ПОЛЬЗОВАТЕЛЮ (первому субъекту): его имя тоже переименовываемо.
    ///
    /// Критерии уровня правим только у характеристик субъектов – «Субъект» и «Контрагент»
    /// (оба берут имена из справочника субъектов). В сохранённом ПУТИ категории нет, есть лишь
    /// ПОДПИСЬ уровня: у контрагента она с приставкой («Контрагент: Имя»), у своего субъекта —
    /// просто имя поля. Поэтому сверяем оба вида подписи и само значение: совпадение с
    /// одноимённым полем фазы или операции возможно лишь при том же значении, и цена ошибки —
    /// сбитый уровень провала, а не числа отчёта.
    /// </summary>
    public static void RenameSubjectInReports(string? oldName, string? newName)
    {
        var oldV = (oldName ?? string.Empty).Trim();
        var newV = (newName ?? string.Empty).Trim();
        if (oldV.Length == 0 || newV.Length == 0
            || string.Equals(oldV, newV, StringComparison.CurrentCulture))
        {
            return;
        }

        bool Same(string? v) => string.Equals((v ?? string.Empty).Trim(), oldV,
            StringComparison.CurrentCultureIgnoreCase);

        bool IsSubjectChar(SavedChar c)
            => string.Equals(c.Name, "Имя", StringComparison.OrdinalIgnoreCase)
               && (string.Equals(c.Category, "Субъект", StringComparison.OrdinalIgnoreCase)
                   || string.Equals(c.Category, "Контрагент", StringComparison.OrdinalIgnoreCase));

        var changed = false;
        foreach (var report in Current.SavedReports)
        {
            // Списки в файле настроек могут оказаться пустыми ссылками (правленый вручную
            // settings.json): пустой список подставляем на месте, чтобы не свалиться.
            var names = report.SubjectNames ?? new List<string>();
            for (var i = 0; i < names.Count; i++)
            {
                if (Same(names[i]))
                {
                    names[i] = newV;
                    changed = true;
                }
            }

            var chars = (report.Hierarchy ?? new List<SavedChar>())
                .Concat(report.ColumnHierarchy ?? new List<SavedChar>());
            foreach (var c in chars)
            {
                if (c is null || !IsSubjectChar(c) || c.FilterValues is null)
                {
                    continue;
                }

                for (var i = 0; i < c.FilterValues.Count; i++)
                {
                    if (Same(c.FilterValues[i]))
                    {
                        c.FilterValues[i] = newV;
                        changed = true;
                    }
                }
            }
        }

        if (changed)
        {
            Current.Save();
        }
    }

    /// <summary>
    /// Эталон переименован (старое имя, новое). Подписана настройка «Остатков и оборотов»:
    /// она живёт от старта программы, и её выбор надо поправить на месте. Отписка не нужна —
    /// подписчик единственный и живёт столько же, сколько программа.
    /// </summary>
    public static event Action<string, string>? ReportStandardRenamed;

    /// <summary>Записать настройки. Возвращает false, если запись не состоялась.</summary>
    public bool Save()
    {
        lock (Gate) return SaveCore();
    }

    private bool SaveCore()
    {
        // ФАЙЛ НЕ ПРОЧИТАЛСЯ — НЕ ПИШЕМ. Иначе выход из программы затирал бы обрывок пустыми
        // умолчаниями, и сохранённые отчёты пропадали бы окончательно.
        if (_loadFailed)
        {
            return false;
        }

        // ИМЯ ВРЕМЕННОГО ФАЙЛА СЧИТАЕТСЯ ВНУТРИ try. Путь берётся из профиля пользователя, и на
        // изувеченном профиле это само по себе бросает исключение; снаружи оно улетело бы из
        // Save() наружу — а зовут её при выходе из программы и при уходе с окна настройки, где
        // ловить её некому.
        var temp = string.Empty;
        var path = string.Empty;
        try
        {
            path = FilePath;
            temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            var dir = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(dir))
            {
                Directory.CreateDirectory(dir);
            }

            var json = JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true });

            // ЗАПИСЬ ЧЕРЕЗ ВРЕМЕННЫЙ ФАЙЛ. Прямая запись поверх оставляет обрывок, если её
            // прервать (выключили питание, убили программу): файл настроек короткий, но
            // сохранённые отчёты в нём — работа, которую никто не восстановит.
            File.WriteAllText(temp, json);

            if (File.Exists(path))
            {
                File.Replace(temp, path, null);
            }
            else
            {
                File.Move(temp, path);
            }

            return true;
        }
        catch (Exception ex)
        {
            DebugLog.Write($"Не удалось сохранить настройки «{path}»: {ex.GetType().Name}: {ex.Message}");
            // Недоступный диск и т.п. Временный файл за собой убираем: иначе он остался бы
            // лежать рядом с настройками навсегда.
            try
            {
                if (temp.Length > 0 && File.Exists(temp))
                {
                    File.Delete(temp);
                }
            }
            catch
            {
                // и это не вышло — молчим
            }

            return false;
        }
    }
}

// Прежний BalanceReportSettings убран: настройка отчёта запоминается целиком, записью
// SavedReport (см. LastReportSetup), а этот обрубок не читался и не писался никем.
