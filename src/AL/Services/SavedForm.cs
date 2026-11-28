using System.Collections.ObjectModel;
using AL.Data;

namespace AL.Services;

/// <summary>
/// ФОРМА (решения пользователя, 14.10.2026; пункт «5. Формы»): одностраничный лист A4, на котором произвольно расположены элементы –
/// текст (этап 1) и живые ссылки на ячейки, строки, столбцы сохранённых отчётов (этапы 3–4). Хранится в настройках программы
/// (UserSettings.SavedForms), как отчёты пользователя, на которые ссылается. Выгрузка – снимком в PDF (этап 2).
/// </summary>
public sealed class SavedForm
{
    public string Name { get; set; } = string.Empty;

    /// <summary>Порядковый номер в списке «5. Формы» (решение пользователя, 23.10.2026) – ставит FormStore при перечитывании, в настройки не пишется.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public int Number { get; set; }

    public List<FormElement> Elements { get; set; } = new();

    public SavedForm CopyAs(string name) => new() { Name = name, Elements = Elements.Select(e => e.Copy()).ToList() };
}

/// <summary>
/// ЭЛЕМЕНТ ФОРМЫ: положение и размер – в точках листа (1/96 дюйма; A4 – <see cref="FormSheet.Width"/> × <see cref="FormSheet.Height"/>),
/// оформление текста. <see cref="Kind"/> – «text» (ссылки – этапы 3–4).
/// </summary>
public sealed class FormElement
{
    public const string TextKind = "text";

    public string Kind { get; set; } = TextKind;

    public double X { get; set; }

    public double Y { get; set; }

    public double Width { get; set; } = 240;

    public double Height { get; set; } = 40;

    public string Text { get; set; } = string.Empty;

    public string FontFamily { get; set; } = FormSheet.DefaultFont;

    public double FontSize { get; set; } = 14;

    public bool Bold { get; set; }

    public bool Italic { get; set; }

    public bool Underline { get; set; }

    /// <summary>Выравнивание: «Left», «Center», «Right».</summary>
    public string Align { get; set; } = "Left";

    /// <summary>Цвет текста – «#RRGGBB».</summary>
    public string Color { get; set; } = "#000000";

    // ЖИВАЯ ССЫЛКА (этап 3, 14.10.2026): Kind – «cell» (ячейка), «row» (строка), «column» (столбец) сохранённого отчёта «Остатков и
    // оборотов»; значения пересчитываются при открытии листа и при выгрузке (FormLinks).
    public const string CellKind = "cell";
    public const string RowKind = "row";
    public const string ColumnKind = "column";

    /// <summary>Вид отчёта ссылки: null – «Остатки и обороты», «trace» – «Трассировка» (этап 4).</summary>
    public string? ReportType { get; set; }

    public const string TraceReport = "trace";

    public bool IsTrace => ReportType == TraceReport;

    /// <summary>Объекты «Трассировки» (корни обхода) и их подпись.</summary>
    public List<int>? ObjectIds { get; set; }

    public string? ObjectNames { get; set; }

    /// <summary>Ключ отчёта (SavedReport.Id, SavedTraceReport.Id); имя – запасной путь и подпись.</summary>
    public string? ReportId { get; set; }

    public string? ReportName { get; set; }

    /// <summary>Путь строки – значения уровней сверху донизу (у столбца – путь любой его строки: родитель и уровень).</summary>
    public List<string>? Path { get; set; }

    /// <summary>Подпись строки на момент переноса – показывается, если строка пропала.</summary>
    public string? RowLabel { get; set; }

    /// <summary>Столбец ячейки и столбца: ключ данных и полная подпись (по подписи ищется прежде ключа – ключи перекрёстного отчёта
    /// нумеруются по порядку значений).</summary>
    public string? ColumnKey { get; set; }

    public string? ColumnCaption { get; set; }

    // ВЫДЕЛЕНИЕ В ОТЧЁТЕ – КАК В ЭКСЕЛЕ (решение пользователя, 15.10.2026): «block» – прямоугольник ячеек (только значения, без шапки и
    // подписей); у строки – несколько строк, у столбца – несколько столбцов, у блока – и то, и другое. Списки ниже; пусто – прежние
    // одиночные Path/ColumnKey (ссылки 14.10.2026).
    public const string BlockKind = "block";

    /// <summary>Пути строк (строки, блок); null – одна строка <see cref="Path"/>.</summary>
    public List<List<string>>? Paths { get; set; }

    /// <summary>Подписи строк на момент переноса – к <see cref="Paths"/>.</summary>
    public List<string>? RowLabels { get; set; }

    /// <summary>Столбцы (столбцы, блок): ключи и полные подписи; null – один столбец <see cref="ColumnKey"/>.</summary>
    public List<string>? ColumnKeys { get; set; }

    public List<string>? ColumnCaptions { get; set; }

    /// <summary>
    /// ИЗ РЕЖИМА «ФОРМА» ОТЧЁТА (решение пользователя, 15.10.2026: «на лист должно ложиться то, что юзер видит на экране»): адрес – по
    /// таблице формы (FormLinks.FormTableOf): строки – столбцы отчёта и заголовочная строка, столбцы – «Фаза», «Измеритель», значения
    /// заголовка и строки отчёта.
    /// </summary>
    public bool FormView { get; set; }

    /// <summary>
    /// ШИРИНЫ СТОЛБЦОВ ТАБЛИЦЫ ССЫЛКИ (решение пользователя, 23.10.2026): доли, по одной на столбец таблицы ссылки; растягиваются мышью
    /// на листе. null либо иное число столбцов (отчёт изменился) – столбцы поровну.
    /// </summary>
    public List<double>? ColumnWidths { get; set; }

    // ДИАГРАММА (решение пользователя, 23.10.2026): живая, как ссылка, – отчёт (ReportId, ReportName, у «Трассировки» – и объекты),
    // ветвь (путь подписей, как в списке «Ветвь» диаграммы отчёта), столбец (ColumnKey, ColumnCaption) и вид; пересчитывается вместе со
    // ссылками.
    public const string ChartKind = "chart";

    /// <summary>Ветвь диаграммы – путь «Всё / … / …».</summary>
    public string? ChartBranch { get; set; }

    /// <summary>Вид: 0 – круговая, 1 – кольцевая, 2 – столбчатая, 3 – горизонтальная (ReportChartModel.KindIndex).</summary>
    public int ChartType { get; set; }

    public bool IsChart => Kind == ChartKind;

    public bool IsLink => Kind is CellKind or RowKind or ColumnKind or BlockKind or ChartKind;

    public FormElement Copy()
    {
        var copy = (FormElement)MemberwiseClone();
        copy.Path = Path is null ? null : new List<string>(Path);
        copy.Paths = Paths?.Select(p => new List<string>(p)).ToList();
        copy.RowLabels = RowLabels is null ? null : new List<string>(RowLabels);
        copy.ColumnKeys = ColumnKeys is null ? null : new List<string>(ColumnKeys);
        copy.ColumnCaptions = ColumnCaptions is null ? null : new List<string>(ColumnCaptions);
        copy.ObjectIds = ObjectIds is null ? null : new List<int>(ObjectIds);
        copy.ColumnWidths = ColumnWidths is null ? null : new List<double>(ColumnWidths);
        return copy;
    }
}

/// <summary>Лист формы: A4 книжный при 96 точках на дюйм (210 × 297 мм).</summary>
public static class FormSheet
{
    public const double Width = 793.7;

    public const double Height = 1122.5;

    public const string DefaultFont = "Segoe UI";

    /// <summary>Шрифты на выбор – типовые, есть в любой Windows.</summary>
    public static readonly IReadOnlyList<string> Fonts = new[]
    {
        "Segoe UI", "Arial", "Calibri", "Times New Roman", "Georgia", "Verdana", "Tahoma", "Courier New", "Consolas"
    };

    public static readonly IReadOnlyList<double> Sizes = new double[] { 8, 9, 10, 11, 12, 14, 16, 18, 20, 24, 28, 32, 36, 48, 72 };

    /// <summary>Цвета текста на выбор (название – подсказка).</summary>
    public static readonly IReadOnlyList<(string Code, string Name)> Colors = new[]
    {
        ("#000000", "Чёрный"), ("#555555", "Серый"), ("#C71585", "Малиновый"), ("#C62828", "Красный"),
        ("#E65100", "Оранжевый"), ("#2E7D32", "Зелёный"), ("#1565C0", "Синий"), ("#6A1B9A", "Фиолетовый")
    };
}

/// <summary>
/// ФОРМЫ ПРОГРАММЫ – общий список (по образцу TraceReportStore): по названию, в настройках. Запись, переименование, удаление видны
/// сразу.
/// </summary>
public static class FormStore
{
    public static ObservableCollection<SavedForm> Forms { get; } = new();

    /// <summary>Перечитать из настроек – ПОРЯДКОМ ПОЛЬЗОВАТЕЛЯ (решение пользователя, 23.10.2026; прежде по названию), номер – Number.</summary>
    public static void Reload()
    {
        var list = UserSettings.Current.SavedForms ?? new List<SavedForm>();
        var sorted = list.Where(f => !string.IsNullOrWhiteSpace(f.Name)).ToList();
        for (var i = 0; i < sorted.Count; i++)
        {
            sorted[i].Number = i + 1;
        }

        Forms.Clear();
        foreach (var f in sorted)
        {
            Forms.Add(f);
        }
    }

    public static SavedForm? Find(string? name)
        => (UserSettings.Current.SavedForms ?? new List<SavedForm>())
            .FirstOrDefault(f => string.Equals(f.Name, name?.Trim(), StringComparison.CurrentCultureIgnoreCase));

    /// <summary>Записать (форма с тем же названием заменяется). false – файл настроек недоступен.</summary>
    public static bool Save(SavedForm form)
    {
        var list = UserSettings.Current.SavedForms ??= new List<SavedForm>();
        // Та же форма – на своём месте (порядок пользователя, 23.10.2026), новая – в конец.
        UserOrder.Replace(list, form, f => string.Equals(f.Name, form.Name, StringComparison.CurrentCultureIgnoreCase));
        var ok = UserSettings.Current.Save();
        Reload();
        return ok;
    }

    /// <summary>«Выше»/«Ниже» (решение пользователя, 23.10.2026): на <paramref name="delta"/> мест; false – некуда либо файл настроек недоступен.</summary>
    public static bool Move(SavedForm form, int delta)
    {
        var ok = UserOrder.Move(UserSettings.Current.SavedForms, form, delta) && UserSettings.Current.Save();
        Reload();
        return ok;
    }

    /// <summary>Перетаскивание (решение пользователя, 23.10.2026): форма встаёт на место <paramref name="target"/>.</summary>
    public static bool MoveTo(SavedForm form, SavedForm target)
    {
        var ok = UserOrder.MoveTo(UserSettings.Current.SavedForms, form, target) && UserSettings.Current.Save();
        Reload();
        return ok;
    }

    /// <summary>«Очистить базу» с галочкой «Удалять «Формы»» – все формы (решение пользователя, 16.10.2026).</summary>
    public static void DeleteAll()
    {
        UserSettings.Current.SavedForms?.Clear();
        Reload();
    }

    public static bool Remove(SavedForm form)
    {
        UserSettings.Current.SavedForms?.Remove(form);
        var ok = UserSettings.Current.Save();
        Reload();
        return ok;
    }

    /// <summary>Проверить название новой формы; null – годно, иначе причина отказа.</summary>
    public static string? NameError(string name, SavedForm? except = null)
    {
        if (name.Length == 0)
        {
            return Lang.T("Название не может быть пустым.");
        }

        return (UserSettings.Current.SavedForms ?? new List<SavedForm>())
            .Any(f => !ReferenceEquals(f, except) && string.Equals(f.Name, name, StringComparison.CurrentCultureIgnoreCase))
            ? Lang.F("Форма «{0}» уже есть.", name)
            : null;
    }

    /// <summary>Переименовать; null – удалось, иначе причина отказа.</summary>
    public static string? Rename(SavedForm form, string? newName)
    {
        var name = TextNorm.Normalize(newName ?? string.Empty);
        if (NameError(name, form) is { } error)
        {
            return error;
        }

        form.Name = name;
        UserSettings.Current.Save();
        Reload();
        return null;
    }
}
