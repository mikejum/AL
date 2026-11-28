using System.Data;
using System.Data.OleDb;

namespace AL.Data;

/// <summary>
/// ИЗМЕРИТЕЛЬ ОБЪЕКТА — ОДНО ОПИСАНИЕ НА ВСЮ СИСТЕМУ (этап 1 задания «новые измерители»,
/// 26.09.2026). Прежде три измерителя — количество, масса, номинал — были зашиты в код
/// тройными переключателями: код 0/1/2, «Фт» 1/2/3, три столбца в каждом запросе, три поля
/// в каждой строке ввода. Чтобы добавить объём, длину и площадь, измеритель описывается
/// здесь один раз, а код проходит по перечню <see cref="Measures.All"/>.
///
/// Что знает измеритель: внутренний код (прежние 0/1/2), код формата эталона «Фт», столбец в
/// «Объектах» и в «Фифо», имя поля в окнах и документах, сокращение столбца, слово формата
/// для сообщений, точность хранения и тип столбца Access.
/// </summary>
public sealed class Measure
{
    internal Measure(int code, int format, string column, string lotColumn, string field, string shortName,
        string word, int decimals, OleDbType dbType, bool isMoney)
    {
        Code = code;
        Format = format;
        Column = column;
        LotColumn = lotColumn;
        Field = field;
        Short = shortName;
        Word = word;
        Decimals = decimals;
        DbType = dbType;
        IsMoney = isMoney;
    }

    /// <summary>Внутренний код: 0 — количество, 1 — масса, 2 — номинал (прежние коды сохранены).</summary>
    public int Code { get; }

    /// <summary>Код формата эталона «Фт» (см. <see cref="ObjectTraits.Format"/>): 1 штучный, 2 весовой, 3 денежный.</summary>
    public int Format { get; }

    /// <summary>Столбец в таблице «Объекты» («Сумма» у номинала — историческое имя).</summary>
    public string Column { get; }

    /// <summary>Столбец в таблице «Фифо».</summary>
    public string LotColumn { get; }

    /// <summary>Имя поля в окнах ввода, столбцах отчётов и документах («Номинал», не «Сумма»).</summary>
    public string Field { get; }

    /// <summary>Сокращение столбца в таблицах: К, М, Н.</summary>
    public string Short { get; }

    /// <summary>Слово формата для сообщений: штучный, весовой, денежный.</summary>
    public string Word { get; }

    /// <summary>Знаков после запятой в хранении: 0 у количества, 4 у массы, 2 у номинала.</summary>
    public int Decimals { get; }

    /// <summary>Тип столбца Access.</summary>
    public OleDbType DbType { get; }

    /// <summary>Денежный измеритель (номинал): особые правила цен, труда и перевода.</summary>
    public bool IsMoney { get; }

    /// <summary>Пользовательский измеритель (числовое поле объектов; ключ поля – <see cref="Column"/>).</summary>
    public bool IsUser => Code == Measures.UserCode;

    /// <summary>Штучный измеритель (количество): целые штуки, деление кучи, а не величины.</summary>
    public bool IsPiece => Code == 0;

    /// <summary>Целочисленный (количество).</summary>
    public bool IsInteger => Decimals == 0;

    /// <summary>Наименьшая хранимая доля: 1, 0,0001, 0,01.</summary>
    public decimal Epsilon => Decimals == 0 ? 1m : (decimal)Math.Pow(10, -Decimals);

    /// <summary>Округление до хранимой точности (от нуля).</summary>
    public decimal Round(decimal value) => Math.Round(value, Decimals, MidpointRounding.AwayFromZero);

    /// <summary>Округление, сохраняющее «нет показателя».</summary>
    public decimal? Round(decimal? value) => value is null ? null : Round(value.Value);

    /// <summary>
    /// Величина в наименьших хранимых долях — для точных сравнений без погрешности двоичной
    /// дроби (у массы прежде <c>MassUnits</c>: 0,0001).
    /// </summary>
    public long Units(decimal? value)
        => value is null ? 0L : (long)Math.Round(value.Value * (decimal)Math.Pow(10, Decimals), MidpointRounding.AwayFromZero);

    /// <summary>
    /// Значение для параметра Access: Integer, Double либо Currency; null — пусто. Целое и дробное
    /// (Double) округляются до хранимой точности (как прежде <c>RoundMass</c>); денежное пишется как есть —
    /// столбец Currency хранит четыре знака, и прежние места записи его не округляли.
    /// </summary>
    public object? DbValue(decimal? value) => value is null ? null : DbType switch
    {
        OleDbType.Integer => decimal.ToInt32(Round(value.Value)),
        OleDbType.Double => (double)Round(value.Value),
        _ => value.Value
    };

    /// <summary>Поле для записи в «Объекты» (см. <c>InsertTx</c>).</summary>
    public (string col, OleDbType type, object? val) DbField(decimal? value) => (Column, DbType, DbValue(value));

    /// <summary>Значение из читателя по столбцу «Объектов» (null — пусто либо столбца нет).</summary>
    public decimal? Read(IDataRecord r) => ReadColumn(r, Column);

    /// <summary>Значение из читателя по столбцу «Фифо».</summary>
    public decimal? ReadLot(IDataRecord r) => ReadColumn(r, LotColumn);

    /// <summary>Значение из строки таблицы данных по столбцу «Объектов» (null — пусто либо столбца нет).</summary>
    public decimal? Read(DataRow row)
        => row.Table.Columns.Contains(Column) && row[Column] is not (null or DBNull) ? Convert.ToDecimal(row[Column]) : null;

    private static decimal? ReadColumn(IDataRecord r, string column)
    {
        int ordinal;
        try
        {
            ordinal = r.GetOrdinal(column);
        }
        catch (IndexOutOfRangeException)
        {
            return null;
        }

        var v = r[ordinal];
        return v is null or DBNull ? null : Convert.ToDecimal(v);
    }

    public override string ToString() => Field;
}

/// <summary>Перечень измерителей Системы и поиск по кодам и именам.</summary>
public static class Measures
{
    /// <summary>Количество (штучный).</summary>
    public static readonly Measure Qty = new(0, 1, "Количество", Lots.Quantity, "Количество", "К", "штучный", 0, OleDbType.Integer, false);

    /// <summary>Масса (весовой).</summary>
    public static readonly Measure Mass = new(1, 2, "Масса", Lots.Mass, "Масса", "М", "весовой", 4, OleDbType.Double, false);

    /// <summary>Номинал (денежный); в «Объектах» столбец зовётся «Сумма».</summary>
    public static readonly Measure Sum = new(2, 3, "Сумма", Lots.Sum, "Номинал", "Н", "денежный", 2, OleDbType.Currency, true);

    // НОВЫЕ ИЗМЕРИТЕЛИ (этап 2, задание пользователя 26.09.2026): ведут себя как масса — сохраняют
    // величину, хранятся DOUBLE с четырьмя знаками; «Фт» 4, 5, 6. Порядок столбцов — решение
    // пользователя: К, М, Н, О, Д, П (прежние столбцы не сдвигаются).

    /// <summary>Объём (объёмный).</summary>
    public static readonly Measure Volume = new(3, 4, "Объём", "Объём", "Объём", "О", "объёмный", 4, OleDbType.Double, false);

    /// <summary>Длина (протяжённый).</summary>
    public static readonly Measure Length = new(4, 5, "Длина", "Длина", "Длина", "Д", "протяжённый", 4, OleDbType.Double, false);

    /// <summary>Площадь (плоский).</summary>
    public static readonly Measure Area = new(5, 6, "Площадь", "Площадь", "Площадь", "П", "плоский", 4, OleDbType.Double, false);

    /// <summary>Все измерители в порядке столбцов: К, М, Н, О, Д, П.</summary>
    public static readonly IReadOnlyList<Measure> All = new[] { Qty, Mass, Sum, Volume, Length, Area };

    /// <summary>
    /// ВРЕМЯ (решение пользователя, 09.10.2026): измеритель только для «Единиц измерения» – Рв и Ов хранятся в часах, единицы
    /// (минута, день, рабочий день) – для ввода. У объектов его нет: в <see cref="All"/> не входит, столбца нет.
    /// </summary>
    public static readonly Measure Time = new(50, 0, string.Empty, string.Empty, "Время", "Вр", "временной", 4, OleDbType.Double, false);

    /// <summary>
    /// ПОЛЬЗОВАТЕЛЬСКИЙ ИЗМЕРИТЕЛЬ (решения пользователя, 09.10.2026): числовое поле объектов («Калории») – свой ярлык «Единиц
    /// измерения» и список единиц в «Остатках и оборотах». Код у всех один (<see cref="UserCode"/>), поле различает КЛЮЧ
    /// (<see cref="UserMeasureLog"/>) – он лежит в <see cref="Measure.Column"/> и в столбце «Валюта» таблицы единиц, как валюта у
    /// номинала. Экземпляр на ключ один (сравнение – по ссылке, как у прочих). У объектов столбца нет – в <see cref="All"/> не входит.
    /// </summary>
    public const int UserCode = 60;

    private static readonly Dictionary<string, Measure> UserMeasures = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Измеритель пользовательского поля по ключу «таблица.столбец»; имя – столбец.</summary>
    public static Measure UserOf(string key)
    {
        lock (UserMeasures)
        {
            if (!UserMeasures.TryGetValue(key, out var m))
            {
                var name = UserMeasureLog.Split(key)?.Column ?? key;
                m = new Measure(UserCode, 0, key, string.Empty, name, name, "пользовательский", 4, OleDbType.Double, false);
                UserMeasures[key] = m;
            }

            return m;
        }
    }

    /// <summary>Измерители «Единиц измерения»: объектные и время.</summary>
    public static readonly IReadOnlyList<Measure> WithTime = new[] { Qty, Mass, Sum, Volume, Length, Area, Time };

    /// <summary>Измерители, сохраняющие величину (все, кроме количества и номинала): масса, объём, длина, площадь.</summary>
    public static readonly IReadOnlyList<Measure> Conserved = new[] { Mass, Volume, Length, Area };

    /// <summary>Число измерителей.</summary>
    public static int Count => All.Count;

    /// <summary>
    /// КОД ОТБОРА «КРОМЕ ДЕНЕЖНЫХ» — сверх кодов измерителей (прежде 3, а с появлением объёма 3 —
    /// его код; этап 2, 27.09.2026). Хранится в сохранённых отчётах и обязательных отборах окон.
    /// </summary>
    public const int ExceptMoneyCode = 99;

    /// <summary>
    /// КОД ОТБОРА «КРОМЕ СУБЪЕКТНЫХ» (решение пользователя, 05.10.2026): все, кроме людей (субъектного формата);
    /// навязан «Потребить».
    /// </summary>
    public const int ExceptSubjectCode = 98;

    /// <summary>
    /// КОД ОТБОРА «КРОМЕ СУБЪЕКТНЫХ И ДЕНЕЖНЫХ» (решение пользователя, 09.10.2026): ни людей, ни денег; навязан «Потребить».
    /// </summary>
    public const int ExceptSubjectMoneyCode = 97;

    /// <summary>«Кроме субъектных и абстрактных» (решение пользователя, 09.10.2026: отбор окна выводится из правил действия).</summary>
    public const int ExceptSubjectAbstractCode = 96;

    /// <summary>«Кроме денежных, абстрактных и субъектных».</summary>
    public const int ExceptSubjectAbstractMoneyCode = 95;

    /// <summary>«Кроме абстрактных и денежных».</summary>
    public const int ExceptAbstractMoneyCode = 94;

    /// <summary>«Кроме абстрактных».</summary>
    public const int ExceptAbstractCode = 93;

    /// <summary>
    /// ОТБОР «Фт» ОКНА ДЕЙСТВИЯ ПО ЕГО ПРАВИЛАМ (решение пользователя, 09.10.2026): чего действие не принимает – денег, абстрактных,
    /// субъектных, – того в его списке и нет; правое меню, перетаскивание и кнопка сверяются с тем же. null – принимает всё.
    /// </summary>
    public static int? ExceptCode(bool money, bool abstr, bool subject) => (money, abstr, subject) switch
    {
        (false, false, false) => null,
        (true, false, false) => ExceptMoneyCode,
        (false, false, true) => ExceptSubjectCode,
        (true, false, true) => ExceptSubjectMoneyCode,
        (false, true, true) => ExceptSubjectAbstractCode,
        (true, true, true) => ExceptSubjectAbstractMoneyCode,
        (true, true, false) => ExceptAbstractMoneyCode,
        (false, true, false) => ExceptAbstractCode,
    };

    /// <summary>Что исключает код «Кроме …» (null – это не такой код).</summary>
    public static (bool Money, bool Abstract, bool Subject)? Excludes(int code) => code switch
    {
        ExceptMoneyCode => (true, false, false),
        ExceptSubjectCode => (false, false, true),
        ExceptSubjectMoneyCode => (true, false, true),
        ExceptSubjectAbstractCode => (false, true, true),
        ExceptSubjectAbstractMoneyCode => (true, true, true),
        ExceptAbstractMoneyCode => (true, true, false),
        ExceptAbstractCode => (false, true, false),
        _ => null
    };

    /// <summary>По внутреннему коду; неизвестный код — количество (прежнее поведение переключателей).</summary>
    public static Measure ByCode(int code) => All.FirstOrDefault(m => m.Code == code) ?? Qty;

    /// <summary>По внутреннему коду, null — кода нет.</summary>
    public static Measure? ByCodeOrNull(int? code) => code is null ? null : All.FirstOrDefault(m => m.Code == code);

    /// <summary>
    /// По коду «Фт» эталона; неизвестный формат — null. АБСТРАКТНЫЙ (7) хранится в количестве –
    /// его измеритель количество (решение пользователя, 04.10.2026).
    /// </summary>
    public static Measure? ByFormat(int format)
        => ObjectTraits.IsQuantityLike(format) ? Qty : All.FirstOrDefault(m => m.Format == format);

    /// <summary>
    /// КОД ЗНАЧКА И ОТБОРА «Фт» АБСТРАКТНОГО ОБЪЕКТА (решение пользователя, 04.10.2026): сверх кодов
    /// измерителей 0–5 – столбец «ТипОбъекта» списков, «__Тип» справочника, отбор «Фт». Измерителем
    /// его не считать: величина – в количестве (ByCode(6) – количество).
    /// </summary>
    public const int AbstractCode = 6;

    /// <summary>Код значка и отбора «Фт» СУБЪЕКТНОГО объекта (решение пользователя, 05.10.2026) – формат − 1, как у прочих.</summary>
    public const int SubjectCode = 7;

    /// <summary>Код значка «Фт» по формату эталона: абстрактный – 6, субъектный – 7, прочие – код измерителя, неизвестный – −1.</summary>
    public static int TypeCodeOfFormat(int format)
        => format == ObjectTraits.AbstractFormat ? AbstractCode
            : format == ObjectTraits.SubjectFormat ? SubjectCode
            : ByFormat(format)?.Code ?? -1;

    /// <summary>SQL: название объекта (ссылка <c>alias.[Объект]</c>) – абстрактного формата по эталону.</summary>
    public static string AbstractSql(string alias) => FormatSql(alias, ObjectTraits.AbstractFormat);

    /// <summary>SQL: название объекта – заданного формата «Фт» по эталону.</summary>
    public static string FormatSql(string alias, int format)
        => $"EXISTS (SELECT 1 FROM [{ObjectTraits.Table}] AS fta WHERE fta.[ID] = {alias}.[Объект] "
           + $"AND fta.[{ObjectTraits.Format}] = {format})";

    /// <summary>
    /// SQL-ОТБОР «Фт» СПИСКОВ И ОТЧЁТА по коду пункта: измеритель – <see cref="TypeWhereSql"/> (штучный –
    /// без абстрактных), <see cref="AbstractCode"/> – абстрактные, <see cref="ExceptMoneyCode"/> – кроме
    /// денежных; прочее – пусто.
    /// </summary>
    public static string TypeFilterSql(string alias, int code)
        => code == AbstractCode ? $"({AbstractSql(alias)})"
            : code == SubjectCode ? $"({FormatSql(alias, ObjectTraits.SubjectFormat)})"
            : ByCodeOrNull(code) is { } m
                ? (m.IsPiece
                    ? $"({TypeWhereSql(alias, m)} AND NOT {AbstractSql(alias)} AND NOT {FormatSql(alias, ObjectTraits.SubjectFormat)})"
                    : TypeWhereSql(alias, m))
                : Excludes(code) is { } ex
                    ? "(" + string.Join(" AND ", new[]
                        {
                            ex.Money ? NotMoneyWhereSql(alias) : null,
                            ex.Abstract ? $"NOT {AbstractSql(alias)}" : null,
                            ex.Subject ? $"NOT {FormatSql(alias, ObjectTraits.SubjectFormat)}" : null
                        }.Where(p => p is not null)) + ")"
                : string.Empty;

    /// <summary>По столбцу «Объектов» либо имени поля (без учёта регистра).</summary>
    public static Measure? ByColumn(string? name)
        => name is null ? null : All.FirstOrDefault(m =>
            string.Equals(m.Column, name, StringComparison.OrdinalIgnoreCase)
            || string.Equals(m.Field, name, StringComparison.OrdinalIgnoreCase));

    /// <summary>По сокращению столбца (К, М, Н) либо имени поля.</summary>
    public static Measure? ByShortOrField(string? name)
        => name is null ? null : All.FirstOrDefault(m =>
            string.Equals(m.Short, name, StringComparison.OrdinalIgnoreCase)
            || string.Equals(m.Field, name, StringComparison.OrdinalIgnoreCase)
            || string.Equals(m.Column, name, StringComparison.OrdinalIgnoreCase));

    /// <summary>Столбцы «Объектов» через запятую с псевдонимом: <c>o.[Количество], o.[Масса], o.[Сумма]</c>.</summary>
    public static string ColumnsSql(string? alias = null)
        => string.Join(", ", All.Select(m => alias is null ? $"[{m.Column}]" : $"{alias}.[{m.Column}]"));

    /// <summary>Столбцы «Фифо» через запятую.</summary>
    public static string LotColumnsSql() => string.Join(", ", All.Select(m => $"[{m.LotColumn}]"));

    // ==================== Отбор по измерителю в SQL ====================
    // ТИП ОБЪЕКТА — ПО НЕНУЛЕВОМУ ПОЛЮ, А НЕ ПО ПОЛОЖИТЕЛЬНОМУ (правило списков объектов, значка
    // типа и отчёта): плановое обязательство записывается отрицательным числом, и «больше нуля»
    // теряло его. Измеритель — первый ненулевой показатель в порядке перечня.

    /// <summary>SQL: показатель пуст либо ноль.</summary>
    public static string EmptySql(string alias, Measure m) => $"({alias}.[{m.Column}] IS NULL OR {alias}.[{m.Column}] = 0)";

    /// <summary>SQL: показатель задан и не ноль.</summary>
    public static string NonZeroSql(string alias, Measure m) => $"({alias}.[{m.Column}] IS NOT NULL AND {alias}.[{m.Column}] <> 0)";

    /// <summary>SQL: все показатели пусты (строка без измерителя — по умолчанию штучная).</summary>
    public static string AllEmptySql(string alias) => "(" + string.Join(" AND ", All.Select(m => EmptySql(alias, m))) + ")";

    /// <summary>
    /// SQL-условие «объект этого измерителя»: старшие показатели пусты, свой — не ноль. У штучного
    /// (первого) — ещё и строка без единого показателя (catch-all значка типа).
    /// </summary>
    public static string TypeWhereSql(string alias, Measure m)
    {
        var older = All.TakeWhile(x => x != m).Select(x => EmptySql(alias, x)).ToList();
        var own = string.Join(" AND ", older.Append(NonZeroSql(alias, m)));
        return m.IsPiece ? $"(({own}) OR {AllEmptySql(alias)})" : $"({own})";
    }

    /// <summary>
    /// SQL-условие «кроме денежных»: номинал пуст либо любой неденежный показатель не ноль.
    /// Пишется ЯВНО, а не отрицанием: в Access сравнение с пустым полем даёт «неизвестно», и
    /// отрицание такого условия строку не возвращает.
    /// </summary>
    public static string NotMoneyWhereSql(string alias)
        => "(" + string.Join(" OR ", new[] { EmptySql(alias, Sum) }.Concat(All.Where(m => !m.IsMoney).Select(m => NonZeroSql(alias, m)))) + ")";

    /// <summary>
    /// SQL-условие «хоть один показатель отрицателен» (отрицательный плановый объект) — по всем
    /// измерителям (этап 6, 02.10.2026: прежде места писали «К &lt; 0 OR М &lt; 0 OR Н &lt; 0» и не
    /// видели объёма, длины и площади). Пустой показатель условию не отвечает.
    /// </summary>
    public static string AnyNegativeSql(string? alias = null)
        => "(" + string.Join(" OR ", All.Select(m => (string.IsNullOrEmpty(alias) ? "" : alias + ".") + $"[{m.Column}] < 0")) + ")";

    /// <summary>
    /// SQL-условие «ни один показатель не отрицателен» (отбор «Пл» – «Положительный», 03.10.2026).
    /// Не «NOT AnyNegativeSql»: у Access сравнение с пустым даёт NULL, и NOT отсёк бы всякий объект
    /// с пустым показателем – пустой здесь считается неотрицательным явно.
    /// </summary>
    public static string NoNegativeSql(string? alias = null)
        => "(" + string.Join(" AND ", All.Select(m =>
        {
            var c = (string.IsNullOrEmpty(alias) ? "" : alias + ".") + $"[{m.Column}]";
            return $"({c} >= 0 OR {c} IS NULL)";
        })) + ")";

    /// <summary>SQL-условие «строка — денежный объект» (номинал не ноль, прочие показатели пусты).</summary>
    public static string MoneyRowSql(string alias)
        => "(" + string.Join(" AND ", new[] { $"{alias}.[{Sum.Column}] <> 0" }.Concat(All.Where(m => !m.IsMoney).Select(m => EmptySql(alias, m)))) + ")";
}

/// <summary>
/// ВЕЛИЧИНЫ ОБЪЕКТА ПО ВСЕМ ИЗМЕРИТЕЛЯМ: null — показателя нет (пусто в базе). Неизменяемая;
/// арифметика изъятия части, остатка, доли и знака — здесь, чтобы у каждого места изъятия не
/// было своих трёх строк на каждый показатель.
/// </summary>
public readonly struct Amounts : IEquatable<Amounts>
{
    private readonly decimal?[]? _v;

    private Amounts(decimal?[] v) => _v = v;

    /// <summary>Все показатели пусты.</summary>
    public static Amounts Empty => default;

    /// <summary>Из прежней тройки (количество, масса, номинал).</summary>
    public static Amounts Of(int? qty, double? mass, decimal? sum)
        => Empty.With(Measures.Qty, qty).With(Measures.Mass, mass is null ? null : (decimal)mass.Value).With(Measures.Sum, sum);

    /// <summary>Из прежней тройки без «пусто»: ноль — показателя нет.</summary>
    public static Amounts Of(int qty, double mass, decimal sum)
        => Of(qty == 0 ? null : qty, mass == 0d ? null : mass, sum == 0m ? null : sum);

    /// <summary>Ровно один показатель — величина в измерителе.</summary>
    public static Amounts Single(Measure measure, decimal? value) => Empty.With(measure, value);

    /// <summary>Из читателя — по столбцам «Объектов», какие есть в наборе.</summary>
    public static Amounts Read(IDataRecord r)
    {
        var v = new decimal?[Measures.Count];
        foreach (var m in Measures.All)
        {
            v[m.Code] = m.Read(r);
        }

        return new Amounts(v);
    }

    /// <summary>Из строки таблицы данных — по столбцам «Объектов», какие есть.</summary>
    public static Amounts Read(DataRow row)
    {
        var v = new decimal?[Measures.Count];
        foreach (var m in Measures.All)
        {
            v[m.Code] = m.Read(row);
        }

        return new Amounts(v);
    }

    /// <summary>Из читателя «Фифо».</summary>
    public static Amounts ReadLot(IDataRecord r)
    {
        var v = new decimal?[Measures.Count];
        foreach (var m in Measures.All)
        {
            v[m.Code] = m.ReadLot(r);
        }

        return new Amounts(v);
    }

    /// <summary>Показатель измерителя (null — пусто).</summary>
    public decimal? this[Measure m] => _v is null || m.Code >= _v.Length ? null : _v[m.Code];

    /// <summary>Показатель числом: пусто — ноль.</summary>
    public decimal Value(Measure m) => this[m] ?? 0m;

    /// <summary>Копия с одним изменённым показателем.</summary>
    public Amounts With(Measure m, decimal? value)
    {
        var v = new decimal?[Measures.Count];
        if (_v is not null)
        {
            Array.Copy(_v, v, Math.Min(_v.Length, v.Length));
        }

        v[m.Code] = value;
        return new Amounts(v);
    }

    // ---- Прежняя тройка — для мест, ещё не переведённых на перечень ----

    public int? Qty => this[Measures.Qty] is { } q ? decimal.ToInt32(Math.Round(q, 0, MidpointRounding.AwayFromZero)) : null;

    public double? Mass => this[Measures.Mass] is { } m ? (double)m : null;

    public decimal? Sum => this[Measures.Sum];

    /// <summary>Пусто ли всё (нет ни одного показателя либо все нули).</summary>
    public bool IsEmpty { get { var self = this; return Measures.All.All(m => self.Value(m) == 0m); } }

    /// <summary>Есть ли показатель больше нуля (у дробных — больше ничтожной погрешности 1e-9, как прежде у массы).</summary>
    public bool AnyPositive { get { var self = this; return Measures.All.Any(m => self.Value(m) > 0.000000001m); } }

    /// <summary>Есть ли показатель меньше нуля (отрицательный плановый объект).</summary>
    public bool AnyNegative { get { var self = this; return Measures.All.Any(m => self.Value(m) < 0m); } }

    /// <summary>
    /// Первый ненулевой показатель в порядке измерителей (количество, масса, номинал) — прежнее
    /// <c>MeasureOfValues</c>; null — пусто. Знак не учитывается.
    /// </summary>
    public Measure? FirstNonZero() { var self = this; return Measures.All.FirstOrDefault(m => self.Value(m) != 0m); }

    /// <summary>Первый ненулевой из заданных измерителей в заданном порядке (порядок приоритета у мест разный).</summary>
    public Measure? FirstNonZero(params Measure[] order) { var self = this; return order.FirstOrDefault(m => self.Value(m) != 0m); }

    /// <summary>Первый показатель больше нуля в порядке измерителей — прежнее <c>NumericTypeOf</c> (пусто — количество).</summary>
    public Measure FirstPositiveOrQty() { var self = this; return Measures.All.FirstOrDefault(m => self.Value(m) > 0m) ?? Measures.Qty; }

    /// <summary>
    /// ИЗЪЯТИЕ ЧАСТИ: по каждому показателю взятое — не больше исходного и не меньше нуля; пустой
    /// показатель остаётся пустым; не заданное в запросе берётся целиком.
    /// </summary>
    public Amounts Take(Amounts requested)
    {
        var v = new decimal?[Measures.Count];
        foreach (var m in Measures.All)
        {
            var s = this[m];
            v[m.Code] = s is null ? null : Math.Max(0m, Math.Min(s.Value, requested[m] ?? s.Value));
        }

        return new Amounts(v);
    }

    /// <summary>ОСТАТОК после изъятия: исходное минус взятое; пустой показатель остаётся пустым.</summary>
    public Amounts Minus(Amounts taken)
    {
        var v = new decimal?[Measures.Count];
        foreach (var m in Measures.All)
        {
            var s = this[m];
            v[m.Code] = s is null ? null : s.Value - (taken[m] ?? 0m);
        }

        return new Amounts(v);
    }

    /// <summary>Сумма показателей по измерителям.</summary>
    public Amounts Plus(Amounts other)
    {
        var v = new decimal?[Measures.Count];
        foreach (var m in Measures.All)
        {
            v[m.Code] = this[m] is null && other[m] is null ? null : Value(m) + other.Value(m);
        }

        return new Amounts(v);
    }

    /// <summary>По модулю.</summary>
    public Amounts Abs()
    {
        var v = new decimal?[Measures.Count];
        foreach (var m in Measures.All)
        {
            v[m.Code] = this[m] is { } x ? Math.Abs(x) : null;
        }

        return new Amounts(v);
    }

    /// <summary>С обратным знаком.</summary>
    public Amounts Negate()
    {
        var v = new decimal?[Measures.Count];
        foreach (var m in Measures.All)
        {
            v[m.Code] = this[m] is { } x ? -x : null;
        }

        return new Amounts(v);
    }

    /// <summary>Доля: каждый показатель × <paramref name="share"/>, округлённый до своей точности.</summary>
    public Amounts Scale(decimal share)
    {
        var v = new decimal?[Measures.Count];
        foreach (var m in Measures.All)
        {
            v[m.Code] = this[m] is { } x ? m.Round(x * share) : null;
        }

        return new Amounts(v);
    }

    /// <summary>Округлить все показатели до хранимой точности.</summary>
    public Amounts Rounded()
    {
        var v = new decimal?[Measures.Count];
        foreach (var m in Measures.All)
        {
            v[m.Code] = m.Round(this[m]);
        }

        return new Amounts(v);
    }

    /// <summary>Показатель «нет» (null) у всех измерителей, где стоит ноль.</summary>
    public Amounts ZerosToNull()
    {
        var v = new decimal?[Measures.Count];
        foreach (var m in Measures.All)
        {
            v[m.Code] = Value(m) == 0m ? null : this[m];
        }

        return new Amounts(v);
    }

    /// <summary>Пустые показатели — нулями (для записи там, где столбец не допускает пустоты).</summary>
    public Amounts NullsToZero()
    {
        var v = new decimal?[Measures.Count];
        foreach (var m in Measures.All)
        {
            v[m.Code] = Value(m);
        }

        return new Amounts(v);
    }

    /// <summary>
    /// ВЕС ДЛЯ ДЕЛЕНИЯ ТРУДА — сумма всех показателей числом (прежнее «количество + масса + номинал»
    /// у мест изъятия части).
    /// </summary>
    public double WorkWeight { get { var self = this; return (double)Measures.All.Sum(m => self.Value(m)); } }

    /// <summary>Поля для записи в «Объекты» (см. <c>InsertTx</c>): по одному на измеритель, с округлением.</summary>
    public IEnumerable<(string col, OleDbType type, object? val)> DbFields()
        { var self = this; return Measures.All.Select(m => m.DbField(self[m])); }

    public bool Equals(Amounts other) { var self = this; return Measures.All.All(m => self[m] == other[m]); }

    public override bool Equals(object? obj) => obj is Amounts a && Equals(a);

    public override int GetHashCode()
    {
        var h = new HashCode();
        foreach (var m in Measures.All)
        {
            h.Add(this[m]);
        }

        return h.ToHashCode();
    }

    public static bool operator ==(Amounts a, Amounts b) => a.Equals(b);

    public static bool operator !=(Amounts a, Amounts b) => !a.Equals(b);

    public override string ToString()
        { var self = this; return string.Join(" ", Measures.All.Where(m => self[m] is not null).Select(m => $"{m.Short}={self[m]}")); }
}
