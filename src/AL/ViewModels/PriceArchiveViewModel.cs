using System.Data;
using System.Globalization;
using AL.Data;
using AL.Services;

namespace AL.ViewModels;

/// <summary>
/// АРХИВ ЦЕН — журнал всех заданных цен объектов (см. <see cref="PriceCatalog"/>).
/// Открывается кнопкой из корневой таблицы справочника объектов.
///
/// Окно обычное, справочниковое; отличий три:
/// 1. одно название встречается многократно — это история, поэтому проверка ключа на дубли снята;
/// 2. «Зарегистрировано» пользователь не указывает: программа ставит текущий момент при
///    записи (в том числе при добавлении записи прямо здесь);
/// 3. «Цена» — денежное значение: проверяется как число, не отрицательное, пишется decimal.
///
/// Справочник объектов архив НЕ пополняет: в нём есть записи и по уже удалённым объектам, и
/// правка истории не должна их воскрешать.
/// </summary>
public sealed class PriceArchiveViewModel : ReferenceTableViewModel
{
    private PriceArchiveViewModel(IReferenceRepository repository, IDialogService dialog, IShellHost shell)
        : base(PriceCatalog.ArchiveTitle, PriceCatalog.ArchiveOptions, repository, dialog, shell)
    {
    }

    public override bool StretchSearch => true;   // строка поиска – до значков правки (решение пользователя, 15.10.2026)

    /// <summary>Окно архива поверх таблицы справочника. <paramref name="level"/> — номер в стопке.</summary>
    public static PriceArchiveViewModel Create(IReferenceRepository repository,
        IDialogService dialog, IShellHost shell, int level)
        => new(repository, dialog, shell)
        {
            ShowBackButton = true,
            WindowLevel = level,
            IsExtraReference = true,
            // Структура журнала служебная и постоянная: кнопки «Поля» и «Дерево» ни к чему.
            StructureViaTree = true
        };

    private IReadOnlyList<PairFactorsViewModel>? _pairTabs;

    /// <summary>Журнал коэффициентов пар – ярлыками после «Основных» (решение пользователя, 13.10.2026: архив повторяет устройство
    /// «Коэффициентов»).</summary>
    public override IReadOnlyList<PairFactorsViewModel> PairTabs
        => _pairTabs ??= Factors.Pairs.Select(k => new PairFactorsViewModel(Repository, Dialog, Shell, k, archive: true)).ToList();

    /// <summary>Значок строки — ЦЕННИК (вместо общих трёх точек допсправочника).</summary>
    public override string? TypeIconKey => "PriceTagIcon";

    public override string AddTitle => "Добавить запись в архив цен";

    public override string EditTitle => "Изменить запись архива цен";

    protected override string NounEnglish => "a record";

    protected override string NounPluralEnglish => "records";

    protected override string NounAccusative => "запись";

    protected override string NounGenitive => "записи";

    protected override string NounPluralGenitive => "записей";

    /// <summary>Столбцы коэффициентов — перед чтением (см. ObjectsRefViewModel.OnBeforeLoad).</summary>
    protected override void OnBeforeLoad() => Repository.EnsureFactorColumns();

    /// <summary>История: одно название встречается столько раз, сколько раз задавалась цена.</summary>
    protected override bool EnforceUniqueKey => false;

    /// <summary>
    /// ИЗМЕРИТЕЛЬ НАЗВАНИЯ – СЛУЖЕБНЫМ СТОЛБЦОМ, как в корневой таблице справочника (решение
    /// пользователя, 25.09.2026): по нему невозможный коэффициент показывается крестиком и заперт
    /// (ObjectsRefViewModel.FactorImpossible). Архив хранит название текстом – измеритель берётся
    /// у записи справочника с тем же названием; нет такой – не определён (оба коэффициента открыты).
    /// </summary>
    private void MarkMeasures(DataTable data)
    {
        var column = ObjectsRefViewModel.TraitType;
        if (!data.Columns.Contains(column))
        {
            data.Columns.Add(column, typeof(int));
        }

        // В выгрузку в файл служебный столбец не идёт.
        ServiceColumn.Mark(data, column);

        var traits = Repository.GetCatalogObjectTraits();
        var idByName = new Dictionary<string, int>(StringComparer.CurrentCultureIgnoreCase);
        foreach (DataRow r in Repository.Query("SELECT [ID], [Название] FROM [Справочник объектов]", Array.Empty<object?>()).Rows)
        {
            if (r[1]?.ToString()?.Trim() is { Length: > 0 } n && r[0] is not (null or DBNull))
            {
                idByName[n] = Convert.ToInt32(r[0]);
            }
        }

        var nameColumn = Table.UniqueColumn;
        foreach (DataRow row in data.Rows)
        {
            var name = data.Columns.Contains(nameColumn) ? row[nameColumn]?.ToString()?.Trim() : null;
            row[column] = name is { Length: > 0 } && idByName.TryGetValue(name, out var id)
                          && traits.TryGetValue(id, out var t) ? t.Measure : -1;
        }
    }

    /// <summary>Невозможный коэффициент заперт – как в корневой таблице справочника.</summary>
    protected override bool IsCellReadOnly(string column, DataRow? row, bool inserting)
        => ObjectsRefViewModel.FactorImpossible(row, column) || base.IsCellReadOnly(column, row, inserting);

    /// <summary>Момент записи пользователь не задаёт — его ставит программа (текущий момент).</summary>
    protected override bool IsColumnReadOnly(string column, bool inserting)
        => string.Equals(column, PriceCatalog.Moment, StringComparison.OrdinalIgnoreCase);

    /// <summary>Ключевое поле — название объекта: подставляем список из справочника объектов.</summary>
    protected override System.Collections.Generic.IReadOnlyList<string>? KeyColumnSuggestions()
    {
        if (_namesLoaded)
        {
            return _names;
        }

        _namesLoaded = true;
        try
        {
            _names = Repository.GetObjectCatalogNames();
        }
        catch
        {
            _names = null;
        }

        return _names;
    }

    private System.Collections.Generic.IReadOnlyList<string>? _names;
    private bool _namesLoaded;

    /// <summary>Архив справочник объектов не пополняет (см. описание класса).</summary>
    protected override void SyncKeyToParent(string? value)
    {
    }

    protected override string? ValidateFieldValueCore(string column, string text)
        => PriceRule.Validate(column, text) ?? FactorRule.Validate(column, text);

    protected override object ConvertFieldValue(string column, string? text)
    {
        if (string.Equals(column, PriceCatalog.Price, StringComparison.OrdinalIgnoreCase))
        {
            return PriceRule.ToValue(text);
        }

        // Коэффициенты лежат в журнале рядом с ценой и правятся здесь же (см. PriceCatalog).
        if (PriceCatalog.IsFactor(column))
        {
            return FactorRule.ToValue(text);
        }

        return base.ConvertFieldValue(column, text);
    }

    /// <summary>
    /// Момент НОВОЙ записи журнала — текущий, с точностью до минуты. При правке существующей
    /// записи момент НЕ меняется: это история, и её хронологию правка цены сдвигать не должна
    /// (иначе исправление опечатки в давней записи перебросило бы её в сегодня).
    /// </summary>
    protected override void OnBeforeRowSave(DataRow row, bool inserting)
    {
        // ЗАПИСЬ ПОЛЬЗОВАТЕЛЯ — БЕЗ ССЫЛКИ НА БЛОК (решение пользователя, 13.09.2026): и новая, и
        // правленная автоматическая — правка делает её записью пользователя.
        if (row.Table.Columns.Contains(PriceCatalog.Block))
        {
            row[PriceCatalog.Block] = DBNull.Value;
        }

        if (!inserting)
        {
            return;
        }

        // КТО ВПИСАЛ СТРОКУ (регистрация, 24.10.2026); правка прежней строки оператора не меняет.
        if (row.Table.Columns.Contains(Operators.Column))
        {
            row[Operators.Column] = Operators.CurrentValue;
        }

        var now = AppClock.Now;
        row[PriceCatalog.Moment] = now.AddTicks(-(now.Ticks % TimeSpan.TicksPerMinute));
    }

    // ==================== Переходы «Архив цен» ↔ «Операции» (решение пользователя, 13.09.2026) ====================

    /// <summary>Значок перехода к операции — только в этом окне (см. ReferenceTableViewModel).</summary>
    public override bool ShowOperationsLink => true;

    /// <summary>Строки, которые окно выделит при показе (переход из «Операций»); пусто — не выделять.</summary>
    public IReadOnlyList<int> PendingSelectIds { get; private set; } = Array.Empty<int>();

    /// <summary>Окно выделило строки — просьба погасла.</summary>
    public void SelectionShown() => PendingSelectIds = Array.Empty<int>();

    protected override void OnAfterLoad()
    {
        base.OnAfterLoad();
        if (PendingSelectIds.Count > 0 && View is not null)
        {
            var wanted = new HashSet<int>(PendingSelectIds);
            SelectedRow = View.Cast<DataRowView>().FirstOrDefault(r => wanted.Contains(Convert.ToInt32(r["ID"]))) ?? SelectedRow;
        }
    }

    /// <summary>Блок, записавший выделенную строку (null — строки нет либо её вписал пользователь).</summary>
    public int? SelectedBlock
        => SelectedRow is { } row && row.Row.Table.Columns.Contains(PriceCatalog.Block)
           && row[PriceCatalog.Block] is not (null or DBNull)
            ? Convert.ToInt32(row[PriceCatalog.Block])
            : null;

    /// <summary>
    /// К ОПЕРАЦИИ, ЗАПИСАВШЕЙ СТРОКУ: страница «Операции» на пользовательской операции её блока.
    /// Строку вписал пользователь — операции у неё нет, говорим об этом.
    /// </summary>
    public void OpenOperations()
    {
        if (SelectedRow is null)
        {
            Dialog.ShowMessage("Выберите запись.");
            return;
        }

        if (SelectedBlock is not int block)
        {
            Dialog.ShowMessage("Запись внесена пользователем – операции, записавшей её, нет.");
            return;
        }

        var main = System.Windows.Application.Current?.MainWindow?.DataContext as MainViewModel;
        var operations = main?.FindPage<CurrentOperationsViewModel>();
        if (main is null || operations is null)
        {
            Dialog.ShowMessage("Страница «Операции» не найдена.");
            return;
        }

        // Переход по меню сам закрывает окно архива (см. MainViewModel.Navigate).
        main.Navigate(operations);
        operations.FocusBlock(block);
    }

    /// <summary>Ссылка на блок — служебная: в таблице, форме и окне записи её не показываем.</summary>
    public override bool IsHiddenColumn(string? name)
        => string.Equals(name, PriceCatalog.Block, StringComparison.OrdinalIgnoreCase)
           || string.Equals(name, Operators.Column, StringComparison.OrdinalIgnoreCase)   // оператор строки (24.10.2026) – тоже служебный
           || base.IsHiddenColumn(name);

    /// <summary>И в выгрузку в файл ссылка не идёт.</summary>
    protected override void OnDataLoaded(DataTable data)
    {
        base.OnDataLoaded(data);
        MarkMeasures(data);
        if (data.Columns.Contains(PriceCatalog.Block))
        {
            ServiceColumn.Mark(data, PriceCatalog.Block);
        }

        if (data.Columns.Contains(Operators.Column))
        {
            ServiceColumn.Mark(data, Operators.Column);
        }
    }
}

/// <summary>
/// Правило цены — одно на справочник объектов и на архив: цена задаётся в обоих местах, и
/// проверка с преобразованием должны совпадать до буквы.
/// </summary>
public static class PriceRule
{
    /// <summary>Проверить введённое значение. null — всё в порядке, иначе текст сообщения.</summary>
    public static string? Validate(string column, string? text)
    {
        if (!string.Equals(column, PriceCatalog.Price, StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        var t = (text ?? string.Empty).Trim();
        if (t.Length == 0)
        {
            return null; // пустая цена допускается — значение просто не задано
        }

        if (!TryParse(t, out var value))
        {
            return "Цена – число, не более чем с четырьмя знаками после запятой.";
        }

        if (value < 0m)
        {
            return "Цена не может быть отрицательной.";
        }

        // ЧЕТЫРЕ ЗНАКА, а не два (решение пользователя). После пересчёта цен при смене
        // основной валюты цена вида 0,0040 — обычное дело: два знака превращали её в 0,00,
        // то есть в объявленное «ничего не стоит».
        return decimal.Round(value, 4) != value
            ? "У цены не больше четырёх знаков после запятой."
            : null;
    }

    /// <summary>Введённый текст → значение для строки таблицы (пусто/мусор → NULL).</summary>
    public static object ToValue(string? text)
    {
        var t = (text ?? string.Empty).Trim();
        return t.Length > 0 && TryParse(t, out var value) ? value : DBNull.Value;
    }

    /// <summary>
    /// Число → текст поля ввода. Пусто, когда значения нет: «0» и «не задано» — разные вещи
    /// (нулевая цена значит «ничего не стоит», пустая — «неизвестно»).
    /// </summary>
    public static string Text(decimal? value)
        => value is null ? string.Empty : value.Value.ToString("0.####", CultureInfo.CurrentCulture);

    /// <summary>Значение ячейки как число (для сравнения «цена изменилась»).</summary>
    public static decimal? ToDecimal(object? v)
        => v is null or DBNull ? null : Convert.ToDecimal(v, CultureInfo.CurrentCulture);

    /// <summary>
    /// Разбор числа — тот же, что во всех числовых полях программы (ObjectNumericRule): запятая
    /// приводится к точке и читается ИНВАРИАНТНОЙ культурой. Своя культура здесь опасна: там,
    /// где разделитель дробной части — точка, «120,50» прочиталось бы как разделитель тысяч.
    /// </summary>
    public static bool TryParse(string? text, out decimal value)
        => decimal.TryParse((text ?? string.Empty).Trim().Replace(',', '.'),
            NumberStyles.AllowDecimalPoint | NumberStyles.AllowLeadingSign,
            CultureInfo.InvariantCulture, out value);
}

/// <summary>
/// ПРАВИЛО КОЭФФИЦИЕНТА ПЕРЕВОДА — одно на справочник объектов и на архив, как и правило цены
/// (см. <see cref="PriceRule"/>): коэффициенты задаются в обоих местах, и проверка с
/// преобразованием должны совпадать до буквы.
///
/// Коэффициент — множитель, а не деньги: он ПОЛОЖИТЕЛЕН (ноль означал бы, что вещь ничего не
/// весит и ни во что не переводится, — такого не бывает; пусто значит «не задан») и хранится с
/// точностью до четырёх знаков, как масса.
/// </summary>
public static class FactorRule
{
    /// <summary>Знаков после запятой — как у массы: она и есть, что этим коэффициентом считают.</summary>
    public const int Decimals = 4;

    /// <summary>
    /// Крестик невозможного коэффициента (решение пользователя, 25.09.2026): таблица, форма записи и
    /// окно записи показывают его на месте значения. Запертое поле с крестиком проходит проверку и
    /// пишется пустым – значения у такого коэффициента нет.
    /// </summary>
    public const string Cross = "×";

    /// <summary>Проверить введённое значение. null — всё в порядке, иначе текст сообщения.</summary>
    public static string? Validate(string column, string? text)
    {
        if (!AL.Data.PriceCatalog.IsFactor(column))
        {
            return null;
        }

        var t = (text ?? string.Empty).Trim();
        if (t.Length == 0 || t == Cross)
        {
            return null; // пусто — коэффициент не задан, переводить Система не будет; крестик — невозможен
        }

        return Check(t);
    }

    /// <summary>
    /// ПРОВЕРКА ВВЕДЁННОГО КОЭФФИЦИЕНТА (непустого): десятичная дробь – не более четырёх знаков после запятой; ДРОБЬ «a/b» –
    /// числитель и знаменатель числа, знаменатель не ноль (решение пользователя, 13.10.2026: «1/3 – одна треть»). Больше нуля.
    /// </summary>
    public static string? Check(string text)
    {
        if (!TryParse(text, out var value, out var fraction))
        {
            return "Коэффициент – число (не более чем с четырьмя знаками после запятой) либо дробь вида 1/3.";
        }

        if (!(value > 0d) || double.IsInfinity(value))
        {
            return "Коэффициент должен быть больше нуля.";
        }

        return !fraction && Math.Abs(Math.Round(value, Decimals) - value) > 1e-12
            ? "У коэффициента не больше четырёх знаков после запятой; одну треть и подобные запишите дробью: 1/3."
            : null;
    }

    /// <summary>
    /// Разбор: «0,25», «0.25», «1/3», «2,5/7» (пробелы – разделители тысяч – убираются). Дробь хранится ТОЧНЫМ ЧАСТНЫМ, без
    /// округления до четырёх знаков: иначе 1/3 давала бы обратное 3,0003 (13.10.2026).
    /// </summary>
    public static bool TryParse(string? text, out double value, out bool fraction)
    {
        var s = (text ?? string.Empty).Replace(" ", string.Empty).Replace(" ", string.Empty).Replace(" ", string.Empty).Trim();
        fraction = s.Contains('/');
        if (!fraction)
        {
            var ok = PriceRule.TryParse(s, out var d);
            value = ok ? (double)d : 0d;
            return ok;
        }

        value = 0d;
        var parts = s.Split('/');
        if (parts.Length != 2 || !PriceRule.TryParse(parts[0], out var top) || !PriceRule.TryParse(parts[1], out var bottom)
            || bottom == 0m)
        {
            return false;
        }

        value = (double)top / (double)bottom;
        return true;
    }

    /// <summary>Введённый текст → значение для строки таблицы (пусто/мусор → NULL).</summary>
    public static object ToValue(string? text)
    {
        var t = (text ?? string.Empty).Trim();
        return t.Length > 0 && TryParse(t, out var value, out _) ? value : (object)DBNull.Value;
    }

    /// <summary>
    /// ПОКАЗ КОЭФФИЦИЕНТА (таблица, форма, поле правки): десятичный до четырёх знаков – как есть; не записываемый четырьмя знаками
    /// и равный дроби p/q (q до 1000) – дробью («1/3», «2/7»), как соотношение единиц (MeasureUnits.FormatRatio). Иначе правка
    /// без изменений превращала бы 1/3 в 0,3333.
    /// </summary>
    public static string Format(double value)
    {
        var culture = CultureInfo.CurrentCulture;
        if (Math.Abs(Math.Round(value, Decimals) - value) <= 1e-12 || !(value > 0d) || double.IsInfinity(value))
        {
            return value.ToString("0.####", culture);
        }

        for (var q = 2; q <= 1000; q++)
        {
            var p = Math.Round(value * q);
            if (p >= 1 && Math.Abs(p / q - value) <= 1e-12 * Math.Max(1d, value))
            {
                return p.ToString("0", culture) + "/" + q.ToString(culture);
            }
        }

        return value.ToString("0.####", culture);
    }

    /// <summary>Значение ячейки как число (для сравнения «коэффициент изменился»).</summary>
    public static double? ToDouble(object? v)
        => v is null or DBNull ? null : Convert.ToDouble(v, CultureInfo.CurrentCulture);

    /// <summary>
    /// Число → текст поля ввода. Пусто, когда значения нет: «не задан» и «ноль» здесь даже не
    /// различаются — нуля у коэффициента не бывает вовсе.
    /// </summary>
    public static string Text(double? value)
        => value is null ? string.Empty : Format(value.Value);
}
