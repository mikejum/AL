using System.Data;
using System.Data.OleDb;
using System.IO;
using System.Runtime.InteropServices;
using Microsoft.Extensions.Options;
using AL.Services;

namespace AL.Data;

/// <summary>
/// Реализация доступа к справочникам через OLEDB-провайдер Access (ACE).
///
/// ⚠️ КЛАСС ЧАСТИЧНЫЙ И ПОДЕЛЁН ПО СМЫСЛУ — в одной части одно дело. Файл разросся до
/// пятнадцати тысяч строк, и разбирать в нём что-либо стало нельзя; деление сделано переносом
/// текста, без единой правки логики.
///
/// В ЭТОМ файле осталось общее: соединение с базой, мелкие помощники, добавление объектов,
/// поиск по справочнику, плановые пары, соединение и удаление частей, работа со временем и
/// «Изменить», низкоуровневая запись (InsertTx, охрана от отрицательных, единство свойств
/// одноимённых).
///
/// Прочее — по частям:
///   .Tables       — общий доступ к таблицам и выгрузка в файл;
///   .Fields       — поля операций и фаз, реестры видимости и порядка, словари значений;
///   .Actualize    — актуализация плановых объектов;
///   .Corrections  — исправление и отмена операций;
///   .History      — история объекта, вложенность и вещественный состав;
///   .Disassemble  — разрезание и разборка;
///   .Reports      — «Остатки и обороты» (данные отчёта);
///   .Decompose    — разложение, расплавление и сплавление;
///   .Exchange     — сетевой обмен с чужими субъектами (предложения, решения, документы);
///   .Price        — цена и коэффициенты перевода, архив;
///   .Extra        — дополнительные справочники;
///   .Dictionary   — словари значений полей;
///   .SubjectSettings — индивидуальные настройки контрагентов.
/// </summary>
public sealed partial class AccessReferenceRepository : IReferenceRepository, IDisposable
{
    private readonly DatabaseOptions _options;

    /// <summary>
    /// ДЕЖУРНОЕ СОЕДИНЕНИЕ – движок Access не выгружается между запросами (22.09.2026). Пул
    /// выключен (см. <see cref="ConnectionString"/>), и каждый запрос открывает и закрывает своё
    /// соединение; с закрытием последнего ACE 2016 освобождает своё хозяйство, а отложенное
    /// оконное сообщение приходит в mso99Lwin32client.dll уже в освобождённую память – процесс
    /// падает без исключения и без записи в журнал (0xc000041d/0xc0000005, смещение 0x182020:
    /// AL.exe 07.09 и 22.09, testhost 15.09 и 21.09). Дежурное соединение ничего не читает, таблиц
    /// не запирает и схемы не кэширует – у каждого запроса по-прежнему своё соединение.
    /// </summary>
    private OleDbConnection? _keepAlive;

    private void KeepEngineLoaded()
    {
        if (_keepAlive is not null)
        {
            return;
        }

        var conn = new OleDbConnection(ConnectionString);
        try
        {
            conn.Open();
            _keepAlive = conn;
        }
        catch
        {
            // Не открылось – работаем как прежде: причину скажет сам запрос.
            conn.Dispose();
        }
    }

    /// <summary>Отпустить файл базы: перед его заменой (импорт) и при выходе.</summary>
    private void ReleaseKeepAlive()
    {
        _keepAlive?.Dispose();
        _keepAlive = null;
    }

    public void Dispose() => ReleaseKeepAlive();

    public AccessReferenceRepository(IOptions<DatabaseOptions> options)
    {
        _options = options.Value;
    }

    /// <summary>Строка подключения к базе Access.</summary>
    public string ConnectionString
    {
        get
        {
            // «OLE DB Services=-4» отключает пул соединений. Иначе провайдер Access
            // кэширует схему между соединениями из пула, и изменения структуры справочника
            // (удаление/добавление полей) не видны другим запросам до перезапуска приложения.
            var cs = $"Provider={_options.Provider};Data Source={ResolvedDbPath};OLE DB Services=-4;";
            if (!string.IsNullOrEmpty(_options.Password))
            {
                cs += $"Jet OLEDB:Database Password={_options.Password};";
            }

            return cs;
        }
    }

    /// <summary>
    /// Полный путь к рабочей базе: относительное имя вычисляется от папки exe.
    /// Абсолютный путь, явно указанный пользователем, используется как есть.
    /// </summary>
    public string ResolvedDbPath => AppInstance.ResolveDatabasePath(_options.Path);

    /// <summary>Путь к «эталонному» файлу базы рядом с приложением (в bin).</summary>
    private string SeedDbPath => Path.Combine(AppContext.BaseDirectory, "base.accdb");

    public void EnsureDatabaseFile()
    {
        var target = ResolvedDbPath;
        if (!File.Exists(target))
        {
            var dir = Path.GetDirectoryName(target);
            if (!string.IsNullOrEmpty(dir))
            {
                Directory.CreateDirectory(dir);
            }

            var seed = SeedDbPath;

            // СВОЯ БАЗА ПРОГРАММЫ и есть файл рядом с ней: копировать её не из чего.
            if (string.Equals(Path.GetFullPath(seed), Path.GetFullPath(target), StringComparison.OrdinalIgnoreCase))
            {
                throw new FileNotFoundException(
                    $"Не найден файл базы: {target}\n" +
                    "Положите «base.accdb» рядом с программой и запустите её снова.");
            }

            if (!File.Exists(seed))
            {
                throw new FileNotFoundException(
                    $"Не найден исходный файл базы: {seed}\n" +
                    "Положите «base.accdb» в корень папки AL (рядом с AL.sln) и пересоберите проект.");
            }

            File.Copy(seed, target); // первичное создание рабочей базы из эталона
        }

        // ⚠️ И СТОЛБЦЫ НАСТРОЕК КОНТРАГЕНТОВ — ЗДЕСЬ ЖЕ, А НЕ ПО ПЕРВОМУ СПРОСУ. Правило
        // «синхронизируемся ли с этим контрагентом» спрашивается ИЗ ТРАНЗАКЦИИ записи операции
        // (см. MirrorlessSkip), а заведение столбца — это DDL, и идёт оно своим соединением к
        // тому же файлу: ACE на таком сочетании подвисает. Проверив схему заранее, из
        // транзакции мы уже ничего не создаём — только читаем.
        EnsureSubjectSettingColumns();
    }

    private OleDbConnection OpenConnection()
    {
        if (!File.Exists(ResolvedDbPath))
        {
            EnsureDatabaseFile();
        }

        // «Место хранения» в «Объектах» (11.10.2026) – тем же порядком: его пишет фиксация транзакции всякого действия.
        EnsureStorageColumn();

        // «Шаблоны» (22.10.2026) – прежним рабочим базам заводится при открытии.
        EnsureTemplatesTable();

        // «Операторы» и поля «Оператор» (регистрация, 24.10.2026) – тем же порядком.
        EnsureOperatorSchema();
        EnsureUndoBlockColumn();

        KeepEngineLoaded();

        // ОБЛАСТЬ ЧТЕНИЯ – ОДНО СОЕДИНЕНИЕ НА ВСЮ ОБЛАСТЬ (ускорение открытия окон, 10.10.2026; см. ScopedConnection).
        if (ScopeConnectionAllowed())
        {
            _scopeConnection ??= OpenRealConnection();
            return new OleDbConnection(_scopeConnection, OpenRealConnection);
        }

        return new OleDbConnection(OpenRealConnection());
    }

    /// <summary>Открыть настоящее соединение (счётчик и сторож зависаний).</summary>
    private System.Data.OleDb.OleDbConnection OpenRealConnection()
    {
        var conn = new System.Data.OleDb.OleDbConnection(ConnectionString);
        var started = System.Diagnostics.Stopwatch.GetTimestamp();
        DbCounter.Begin("[открытие соединения] " + ResolvedDbPath);   // сторож зависаний: ожидание базы (09.10.2026)
        try
        {
            conn.Open();
        }
        finally
        {
            DbCounter.End();
        }

        // Счётчик обращений к базе (07.10.2026): число соединений и их время – в журнал по отметкам (см. DbCounter).
        DbCounter.Count(conn, System.Diagnostics.Stopwatch.GetTimestamp() - started);
        return conn;
    }

    /// <summary>Обернуть идентификатор (имя таблицы/поля) в квадратные скобки.</summary>
    private static string Q(string identifier) => "[" + identifier.Replace("]", string.Empty) + "]";

    /// <summary>
    /// Комментарий ПОЛЬЗОВАТЕЛЬСКОЙ операции. Пусто → NULL: система свой текст больше не
    /// придумывает. Умолчание подставляет ОКНО (из «Настройка → Умолчания»), а пустое
    /// поле означает «без комментария». Этим пользовательские операции отличаются от
    /// служебных авто-операций, где встроенный текст (<see cref="OperationDefaults.ForService"/>)
    /// сохраняется — их комментарий пользователь не заполняет.
    /// </summary>
    private static object UserComment(string? comment)
        => string.IsNullOrWhiteSpace(comment) ? DBNull.Value : TextNorm.Normalize(comment);

    /// <summary>
    /// Масса хранится с четырьмя знаками после запятой: иначе накопленная погрешность
    /// двоичной дроби (деление/сложение частей) вылезает в таблицы длинным «хвостом».
    /// </summary>
    /// <summary>
    /// Кого записать в «Инициатор». Обычно это субъект, от чьего имени идёт работа
    /// (приходит из окна). Если он неизвестен (0), берётся владелец затронутых объектов:
    /// для операций над своими объектами это одно и то же.
    /// </summary>
    private static object? InitiatorOr(int initiatorSubjectId, IEnumerable<int> affectedSubjects)
    {
        if (initiatorSubjectId != 0)
        {
            return initiatorSubjectId;
        }

        foreach (var s in affectedSubjects)
        {
            if (s != 0)
            {
                return s;
            }
        }

        return null;
    }

    /// <summary>
    /// ДВА МИРА: фактический и плановый.
    ///
    /// Операция уходит в плановый мир, если её время позже времени регистрации
    /// (<c>opTime &gt; regDate</c>) — то есть приход датирован позже расхода. Тогда
    /// фактические объекты НЕ МЕНЯЮТСЯ вовсе: ни расхода, ни прихода, ни «Наличия».
    /// Вместо этого по образцу фактического объекта заводится плановая копия, и вся
    /// операция дальше идёт над копиями — план живёт своей жизнью и с фактом фазами
    /// не связан. Связь остаётся только через общий блок.
    ///
    /// Зачем: раньше правка плана расходовала фактический объект раньше его же
    /// поступления (отрицательное время жизни) и плодила обороты на пустом месте.
    ///
    /// Копия приходит ВРЕМЕНЕМ ОПЕРАЦИИ, а не регистрации: внутри планового мира расход
    /// и приход происходят в один момент, вся цепочка плана стоит на одной дате. Копия
    /// возникает и тут же участвует в операции.
    ///
    /// Объект, уже плановый, копировать незачем — возвращается он сам.
    /// </summary>
    private int EnsurePlannedCopy(OleDbConnection conn, OleDbTransaction tx, int blockId,
        int objectId, DateTime operationTime)
    {
        const string TblObjects = "Объекты";
        const string TblOperations = "Операции";
        const string TblPhase = "Фаза";
        const string TblRecords = "Группы";

        int subj, objRef;
        Amounts amounts;
        bool composite, complex, planned;
        int? inherits;

        using (var cmd = new OleDbCommand(
            $"SELECT [Субъект], [Объект], {Measures.ColumnsSql()}, {ObjectTraits.CompositeOfObjectSql()}, " +
            $"{ObjectTraits.ComplexOfObjectSql()}, [Плановый], [Наследует] FROM {Q(TblObjects)} WHERE [ID] = ?", conn, tx))
        {
            cmd.Parameters.Add("?", OleDbType.Integer).Value = objectId;
            using var r = cmd.ExecuteReader();
            if (!r.Read())
            {
                throw new InvalidOperationException("Объект для плановой копии не найден.");
            }

            planned = r["Плановый"] is not (null or DBNull) && Convert.ToBoolean(r["Плановый"]);
            if (planned)
            {
                return objectId; // уже в плановом мире
            }

            subj = r["Субъект"] is null or DBNull ? 0 : Convert.ToInt32(r["Субъект"]);
            objRef = r["Объект"] is null or DBNull ? 0 : Convert.ToInt32(r["Объект"]);
            amounts = Amounts.Read(r);
            composite = r["Составной"] is not (null or DBNull) && Convert.ToBoolean(r["Составной"]);
            complex = r["Сложный"] is not (null or DBNull) && Convert.ToBoolean(r["Сложный"]);
            inherits = ToIntOrNull(r["Наследует"]);
        }

        // Служебное «Добавить» (Номер 1, Создание=1) в текущем блоке: у копии только приход —
        // она возникает из замысла, а не из другого объекта. Отдельного номера у создания
        // плановой копии нет: планирование и служебность видны по значкам объекта и операции.
        var opId = InsertTx(conn, tx, TblOperations,
            ("Блок", OleDbType.Integer, blockId),
            ("Номер операции", OleDbType.Integer, 1),
            ("Создание", OleDbType.Integer, 1),
            ("Плановая", OleDbType.Boolean, true),
            ("Комментарий", OleDbType.LongVarWChar,
                        OperationDefaults.ForService(1, "Плановая копия",
                            "[Плановые объекты по образцу]")));

        var incomePhaseId = InsertTx(conn, tx, TblPhase,
            ("Операция", OleDbType.Integer, opId), ("Расход", OleDbType.Boolean, false));

        var copyId = InsertTx(conn, tx, TblObjects, ObjectFields(amounts,
            ("Субъект", OleDbType.Integer, subj),
            ("Объект", OleDbType.Integer, objRef),
            ("Дата создания", OleDbType.DBTimeStamp, operationTime),
            // ПВ И ОВ НА КОПИЮ НЕ ПЕРЕНОСЯТСЯ (решение пользователя, 18.10.2026; прежде переносились): факт остаётся со своим трудом,
            // и копия с тем же трудом удвоила бы его. Труд у плана – только начисленный.
            (WorkTimeRule.Column, OleDbType.Double, Labor.Zero),
            ("Составной", OleDbType.Boolean, composite),
            ("Сложный", OleDbType.Boolean, complex),
            ("Плановый", OleDbType.Boolean, true),
            ("Наследует", OleDbType.Integer, inherits)));

        InsertRowTx(conn, tx, TblRecords,
            ("Фаза", OleDbType.Integer, incomePhaseId), ("Объект", OleDbType.Integer, copyId));

        return copyId;
    }

    private static double? RoundMass(double? value)
        => value is null ? null : Math.Round(value.Value, 4, MidpointRounding.AwayFromZero);

    /// <summary>
    /// Рабочее время объекта по его ID. Нужно там, где вложенный труд переносится или
    /// складывается, а передавать его параметром через полтора десятка вызывающих
    /// (авто-соединение) означало бы однажды забыть — и молча обнулить.
    /// </summary>
    private static double ReadWorkTime(OleDbConnection conn, OleDbTransaction? tx, int objectId)
    {
        using var cmd = new OleDbCommand(
            $"SELECT [{WorkTimeRule.Column}] FROM [Объекты] WHERE [ID] = ?", conn, tx);
        cmd.Parameters.Add("?", OleDbType.Integer).Value = objectId;
        var v = cmd.ExecuteScalar();
        return v is null or DBNull ? 0d : Convert.ToDouble(v);
    }

    /// <summary>Труд объекта с обоими накопителями (Пв, Ов) – для переноса на преемника и части (<see cref="Labor"/>).</summary>
    private static Labor ReadLabor(OleDbConnection conn, OleDbTransaction? tx, int objectId)
        => ScopeRead("labor", objectId.ToString(), tx, () => ReadLaborCore(conn, tx, objectId));

    private static Labor ReadLaborCore(OleDbConnection conn, OleDbTransaction? tx, int objectId)
    {
        using var cmd = new OleDbCommand($"SELECT {Labor.ColumnsSql()} FROM [Объекты] WHERE [ID] = ?", conn, tx);
        cmd.Parameters.Add("?", OleDbType.Integer).Value = objectId;
        using var r = cmd.ExecuteReader();
        return r.Read() ? Labor.Read(r) : Labor.Zero;
    }

    /// <summary>Разделить Труд с накопителями между частями (тем же правилом, что <see cref="SplitWork(double, IReadOnlyList{double})"/>).</summary>
    private static Labor[] SplitWork(Labor work, IReadOnlyList<double> weights)
        => Labor.Split(work, weights);

    /// <summary>
    /// Разделить труд между частями. Сам расчёт переехал в <see cref="WorkTimeRule.Split"/> —
    /// туда, где до него дотягиваются и ОКНА: они показывают пользователю, сколько труда уйдёт
    /// со взятой частью, и обязаны считать это ровно тем же кодом, что и запись в базу.
    /// Здесь остался короткий проводник, чтобы не переписывать дюжину мест вызова.
    /// </summary>
    private static double[] SplitWork(double work, IReadOnlyList<double> weights)
        => WorkTimeRule.Split(work, weights);

    /// <summary>
    /// ПО КАКОМУ ЧИСЛУ делить рабочее время: по тому показателю, которым объект учитывается
    /// (количество → масса → номинал → …). Возвращает пару «часть, целое»; доля — их отношение.
    /// Измеритель — первый показатель в порядке измерителей, ненулевой хоть у одной половины; иначе
    /// последний. Перегрузка прежней тройкой снята (этап 6 «новых измерителей», 02.10.2026).
    /// </summary>
    private static (double Part, double Whole) WorkMeasure(Amounts part, Amounts rest)
    {
        var m = Measures.All.FirstOrDefault(x => part.Value(x) != 0m || rest.Value(x) != 0m) ?? Measures.All[^1];
        return ((double)part.Value(m), (double)(part.Value(m) + rest.Value(m)));
    }

    /// <summary>
    /// Служебная операция «Изменить» (Номер 9, Создание=1) в текущем блоке: объект выбывает,
    /// вместо него приходит такой же, но с нулевой массой. Нужна перед разрезанием, когда
    /// массу нельзя поделить без нулевых частей: свободно менять массу вправе только
    /// «Изменить», поэтому обнуление оформляется ею, а не прячется внутрь разрезания.
    /// Авто-соединение здесь не выполняется — новый объект тут же расходуется разрезанием.
    /// Возвращает ID нового объекта (с нулевой массой).
    /// </summary>
    private int AutoZeroMass(OleDbConnection conn, OleDbTransaction tx, int blockId, int sourceId,
        DateTime operationTime, bool isPlanned, IReadOnlyList<Measure>? measures = null)
    {
        const string TblObjects = "Объекты";
        const string TblOperations = "Операции";
        const string TblPhase = "Фаза";
        const string TblRecords = "Группы";

        int subj;
        int objRef;
        Amounts amounts;
        bool composite;
        bool complex;
        bool planned;
        int? inherits;
        DateTime created;
        int? counterparty;
        using (var cmd = new OleDbCommand(
            $"SELECT [Субъект], [Объект], {Measures.ColumnsSql()}, {ObjectTraits.CompositeOfObjectSql()}, {ObjectTraits.ComplexOfObjectSql()}, " +
            $"[Плановый], [Наследует], [Дата создания], [Контрагент] FROM {Q(TblObjects)} WHERE [ID] = ?", conn, tx))
        {
            cmd.Parameters.Add("?", OleDbType.Integer).Value = sourceId;
            using var r = cmd.ExecuteReader();
            if (!r.Read())
            {
                throw new InvalidOperationException("Объект для обнуления массы не найден.");
            }

            subj = r["Субъект"] is null or DBNull ? 0 : Convert.ToInt32(r["Субъект"]);
            objRef = r["Объект"] is null or DBNull ? 0 : Convert.ToInt32(r["Объект"]);
            // Обнуляются переданные сохраняющие измерители (по умолчанию масса; этап 6 «новых измерителей»,
            // 02.10.2026 – и объём, длина, площадь); прочие показатели переносятся как есть.
            amounts = ZeroOut(Amounts.Read(r), measures ?? new[] { Measures.Mass });
            composite = r["Составной"] is not (null or DBNull) && Convert.ToBoolean(r["Составной"]);
            complex = r["Сложный"] is not (null or DBNull) && Convert.ToBoolean(r["Сложный"]);
            planned = r["Плановый"] is not (null or DBNull) && Convert.ToBoolean(r["Плановый"]);
            inherits = ToIntOrNull(r["Наследует"]);
            created = r["Дата создания"] is null or DBNull
                ? operationTime
                : Convert.ToDateTime(r["Дата создания"]);
            counterparty = ToIntOrNull(r["Контрагент"]);
        }

        var opId = InsertTx(conn, tx, TblOperations,
            ("Блок", OleDbType.Integer, blockId),
            ("Номер операции", OleDbType.Integer, 9), // «Изменить» (было 7)
            ("Создание", OleDbType.Integer, 1), // 1 — авто (в составе разрезания)
            ("Плановая", OleDbType.Boolean, isPlanned),
            ("Комментарий", OleDbType.LongVarWChar,
                        OperationDefaults.ForService(9, OperationDefaults.ZeroingCase, "[Величина обнулена]")));

        var expensePhaseId = InsertTx(conn, tx, TblPhase,
            ("Операция", OleDbType.Integer, opId), ("Расход", OleDbType.Boolean, true));
        InsertRowTx(conn, tx, TblRecords,
            ("Фаза", OleDbType.Integer, expensePhaseId), ("Объект", OleDbType.Integer, sourceId));
        SetDeparted(conn, tx, TblObjects, sourceId, operationTime);

        // Новый объект — точная копия прежнего с нулевой массой: планирование, плановая дата
        // и «Наследует» переносятся, иначе объект потерял бы место в своей иерархии.
        //
        // «Дата создания» У ПЛАНОВОГО ОБЪЕКТА — ЭТО СРОК ПОСТУПЛЕНИЯ, и подменять его временем
        // служебной операции нельзя: план молча отодвинулся бы на момент обнуления массы (а
        // обнуление — часть авто-разрезания, пользователь его не заказывал). У фактического
        // объекта дата создания — момент появления, и он как раз равен времени операции.
        // «Контрагент» — связь плановой пары, копируем вместе с прочим.
        var incomePhaseId = InsertTx(conn, tx, TblPhase,
            ("Операция", OleDbType.Integer, opId), ("Расход", OleDbType.Boolean, false));
        var newId = InsertTx(conn, tx, TblObjects, ObjectFields(amounts,
            ("Субъект", OleDbType.Integer, subj),
            ("Объект", OleDbType.Integer, objRef),
            ("Дата создания", OleDbType.DBTimeStamp, planned ? created : operationTime),
            // Обнуляется МАССА, а не труд: объект тот же, и вложенное в него переходит
            // как есть (правило «б»).
            (WorkTimeRule.Column, OleDbType.Double, ReadLabor(conn, tx, sourceId)),
            ("Составной", OleDbType.Boolean, composite),
            ("Сложный", OleDbType.Boolean, complex),
            ("Плановый", OleDbType.Boolean, planned),
            ("Наследует", OleDbType.Integer, inherits),
            ("Контрагент", OleDbType.Integer, counterparty)));
        InsertRowTx(conn, tx, TblRecords,
            ("Фаза", OleDbType.Integer, incomePhaseId), ("Объект", OleDbType.Integer, newId));

        return newId;
    }


    /// <summary>
    /// Гарантия того, что СУБЪЕКТ ЕСТЬ: без него программе не с кем работать. Справочник пуст —
    /// заводим первого с именем «Я сам». Это ПОСТОЯННАЯ проверка, а не миграция: ничего не
    /// удаляет и не правит.
    ///
    /// ПРОВЕРЯЕТСЯ НАЛИЧИЕ ЗАПИСИ, А НЕ ИМЕНИ «Я сам». Имя первого субъекта пользователь вправе
    /// сменить на своё (переименование разрешено), и проверка по имени завела бы ему рядом
    /// второго, «Я сам», — при каждом запуске.
    /// </summary>
    public void EnsureSelfSubject()
    {
        try
        {
            var tables = GetTableNames();
            if (!tables.Any(x => string.Equals(x, "Справочник субъектов", StringComparison.OrdinalIgnoreCase)))
            {
                return;
            }

            using var conn = OpenConnection();
            using var cnt = new OleDbCommand("SELECT COUNT(*) FROM [Справочник субъектов]", conn);
            if (Convert.ToInt32(cnt.ExecuteScalar() ?? 0) == 0)
            {
                using var ins = new OleDbCommand(
                    "INSERT INTO [Справочник субъектов] ([Имя]) VALUES (?)", conn);
                ins.Parameters.Add("?", OleDbType.VarWChar).Value = "Я сам";
                ins.ExecuteNonQuery();
            }

            MarkFirstSubjectOwn(conn);
        }
        catch
        {
            // Гарантия субъекта — не критична: если не вышло, продолжаем без неё.
        }
    }

    /// <summary>
    /// ПЕРВАЯ ЗАПИСЬ СПРАВОЧНИКА — ВСЕГДА СВОЯ (см. <see cref="SubjectSide"/>). Это сам
    /// пользователь: его нельзя удалить и нельзя объявить чужим, иначе учёт оказался бы не за
    /// кем вести — текущим субъектом становится только свой.
    /// </summary>
    private void MarkFirstSubjectOwn(OleDbConnection conn)
    {
        try
        {
            var columns = GetColumnNames(SubjectSide.Table);
            bool Has(string column) => columns.Any(c => string.Equals(c, column, StringComparison.OrdinalIgnoreCase));

            var first = $"WHERE [ID] = (SELECT MIN([ID]) FROM {Q(SubjectSide.Table)})";
            if (Has(SubjectSide.Column))
            {
                using var own = new OleDbCommand(
                    $"UPDATE {Q(SubjectSide.Table)} SET {Q(SubjectSide.Column)} = {SubjectSide.OwnTab} {first}", conn);
                own.ExecuteNonQuery();
            }
        }
        catch
        {
            // Не вышло — не беда: своим первого субъекта считает и сам справочник (IsOwnRow).
        }
    }

    /// <summary>
    /// САМ ПОЛЬЗОВАТЕЛЬ — первая запись справочника субъектов (наименьший ID): её заводит
    /// <see cref="EnsureSelfSubject"/> при первом запуске, и все прочие субъекты — контрагенты,
    /// заведённые позже. Опознаём по ID, а не по имени «Я сам»: имя переименовываемо, ID — нет.
    /// null — справочника нет или он пуст.
    /// </summary>
    public (int Id, string Name)? GetSelfSubject()
    {
        try
        {
            var tables = GetTableNames();
            if (!tables.Any(x => string.Equals(x, "Справочник субъектов", StringComparison.OrdinalIgnoreCase)))
            {
                return null;
            }

            using var conn = OpenConnection();
            using var cmd = new OleDbCommand(
                "SELECT TOP 1 [ID], [Имя] FROM [Справочник субъектов] ORDER BY [ID]", conn);
            using var r = cmd.ExecuteReader();
            if (r.Read() && r[0] is not (null or DBNull))
            {
                return (Convert.ToInt32(r[0]),
                    r[1] is null or DBNull ? string.Empty : (r[1].ToString() ?? string.Empty).Trim());
            }
        }
        catch
        {
            // база недоступна — субъект определится позже, при обращении к экранам
        }

        return null;
    }

    public (int Id, string Name)? GetSubjectById(int id)
    {
        try
        {
            var tables = GetTableNames();
            if (!tables.Any(x => string.Equals(x, "Справочник субъектов", StringComparison.OrdinalIgnoreCase)))
            {
                return null;
            }

            using var conn = OpenConnection();
            using var cmd = new OleDbCommand(
                "SELECT [ID], [Имя] FROM [Справочник субъектов] WHERE [ID] = ?", conn);
            cmd.Parameters.Add("?", OleDbType.Integer).Value = id;
            using var r = cmd.ExecuteReader();
            if (r.Read() && r[0] is not (null or DBNull))
            {
                return (Convert.ToInt32(r[0]),
                    r[1] is null or DBNull ? string.Empty : (r[1].ToString() ?? string.Empty).Trim());
            }
        }
        catch
        {
            // база недоступна — субъект определится позже, при обращении к экранам
        }

        return null;
    }

    public void ClearAllData()
    {
        UnitShow.Invalidate();   // единицы и валюты для показа устарели (см. UnitShow)
        ObjectTraits.Touch();   // эталон уходит вместе со справочником – окна перечитают абстрактные названия
        var tables = GetTableNames();

        // Дочерние → родительские: значения/группы/фазы, операции, блоки, объекты, справочник.
        // Плюс определения полей фаз и операций — иначе после очистки остаются старые поля.
        var order = new[]
        {
            // АРХИВ ДОКУМЕНТОВ СДЕЛОК — ТОЖЕ ОЧИЩАЕТСЯ: иначе после очистки оставались бы старые
            // номера и темы, и заново присланный документ база считала бы уже загруженным.
            DealArchive.Table,
            // ШАБЛОНЫ ОПЕРАЦИЙ (решение пользователя, 22.10.2026): ссылаются на операции – раньше них; операций не останется – и шаблонов.
            OperationTemplates.Table,
            // ПАРТИИ («Фифо») – тоже данные: прежде их в перечне не было, и партии удалённых объектов
            // оставались (найдено 02.10.2026, тест 126). Ссылаются на объекты – раньше «Объектов».
            Lots.Table,
            // ПОЛЬЗОВАТЕЛЬСКИЕ ИЗМЕРИТЕЛИ ОБЪЕКТОВ (09.10.2026): ссылаются на объекты – раньше них.
            UserMeasureLog.Table,
            // СВЯЗИ ОБЪЕКТОВ С СУБЪЕКТАМИ (10.10.2026): ссылаются на объекты – раньше них.
            SubjectLink.Table,
            "Значения фазы", "Значения операции", "Группы", "Фаза",
            "Операции", "Операционные блоки", "Объекты", "Справочник объектов",
            "Поля фазы", "Поля операции",
            PriceCatalog.Archive,  // журнал цен: объектов не останется — и истории цен тоже
            // КОЭФФИЦИЕНТЫ ПАР И ИХ ЖУРНАЛ (13.10.2026): названий не останется – и пар.
            PairFactors.Archive, PairFactors.Table,
            // ЕДИНИЦЫ НАЗВАНИЙ (ветка units, 05.10.2026): названий не останется – и их единиц.
            MeasureUnits.NameUnitsTable,
            // ЕДИНИЦЫ ИЗМЕРЕНИЯ – ТОЖЕ (решение пользователя, 11.10.2026; прежде «настройка, а не данные»): иначе оставались бы
            // единицы удалённых валют и числовых полей. Умолчания заводятся заново при первом обращении (GetMeasureUnits).
            MeasureUnits.Table, Operators.Table
        };
        var present = order
            .Where(t => tables.Any(x => string.Equals(x, t, StringComparison.OrdinalIgnoreCase)))
            .ToList();

        using var conn = OpenConnection();

        // Несколько проходов без единой транзакции: если удаление таблицы блокируется
        // связью, повторяем его после очистки зависимых. Так очистка не срывается целиком
        // из-за одной таблицы — в частности, «Справочник объектов» очищается после «Объектов».
        var remaining = new List<string>(present);
        var guard = remaining.Count + 2;
        while (remaining.Count > 0 && guard-- > 0)
        {
            var failed = new List<string>();
            foreach (var t in remaining)
            {
                try
                {
                    // СЛУЖЕБНЫЕ ПОЛЯ ФАЗ НЕ УДАЛЯЮТСЯ (решение пользователя): «Доходы»/«Расходы»
                    // (см. PhaseCatalog) и стороны сделки (см. DealParty) — часть устройства
                    // базы, а не данные. Прочие поля фаз уходят вместе с данными.
                    var sql = string.Equals(t, "Поля фазы", StringComparison.OrdinalIgnoreCase)
                        ? $"DELETE FROM {Q(t)} WHERE [Название поля] NOT IN ('{PhaseCatalog.Income}', "
                          + $"'{PhaseCatalog.Expense}', '{DealParty.Senders}', '{DealParty.Receivers}', '{DealParty.Consumers}')"
                        : $"DELETE FROM {Q(t)}";
                    using var cmd = new OleDbCommand(sql, conn);
                    cmd.ExecuteNonQuery();
                }
                catch
                {
                    failed.Add(t); // связь мешает — попробуем в следующем проходе
                }
            }

            if (failed.Count == remaining.Count)
            {
                break; // прогресса нет — дальнейшие попытки бесполезны
            }

            remaining = failed;
        }

        if (remaining.Contains(Operators.Table))
        {
            throw new InvalidOperationException("Не удалось удалить учётные записи операторов.");
        }

        // Служебные поля фаз, которых почему-либо не было, заводятся заново: пометка «уже
        // проверено» после очистки не в счёт.
        _phaseServiceFieldsChecked = false;
        EnsurePhaseServiceFields();

        // В справочнике субъектов оставляем ТОЛЬКО САМОГО ПОЛЬЗОВАТЕЛЯ — первую запись
        // (наименьший ID), как бы она ни была названа: имя первого субъекта переименовываемо,
        // и отбор по «Я сам» стёр бы его вместе с контрагентами. Справочник опустел (или его
        // ещё не было) — заводим «Я сам» заново.
        //
        // И ПЕРЕИМЕНОВЫВАЕМ ОСТАВШЕГОСЯ ОБРАТНО В «Я сам» (по просьбе пользователя): очистка
        // возвращает базу к состоянию чистого листа, а на чистом листе первого субъекта зовут
        // именно так. Своё имя пользователь поставит снова, если оно ему нужно.
        if (tables.Any(x => string.Equals(x, "Справочник субъектов", StringComparison.OrdinalIgnoreCase)))
        {
            try
            {
                int? selfId = null;
                using (var sel = new OleDbCommand(
                    "SELECT TOP 1 [ID] FROM [Справочник субъектов] ORDER BY [ID]", conn))
                {
                    var v = sel.ExecuteScalar();
                    if (v is not (null or DBNull))
                    {
                        selfId = Convert.ToInt32(v);
                    }
                }

                if (selfId is int keep)
                {
                    using (var del = new OleDbCommand(
                        "DELETE FROM [Справочник субъектов] WHERE [ID] <> ?", conn))
                    {
                        del.Parameters.Add("?", OleDbType.Integer).Value = keep;
                        del.ExecuteNonQuery();
                    }

                    // Параметры позиционные: сначала имя, потом ID.
                    using var ren = new OleDbCommand(
                        "UPDATE [Справочник субъектов] SET [Имя] = ? WHERE [ID] = ?", conn);
                    ren.Parameters.Add("?", OleDbType.VarWChar).Value = "Я сам";
                    ren.Parameters.Add("?", OleDbType.Integer).Value = keep;
                    ren.ExecuteNonQuery();
                }
                else
                {
                    using var ins = new OleDbCommand("INSERT INTO [Справочник субъектов] ([Имя]) VALUES (?)", conn);
                    ins.Parameters.Add("?", OleDbType.VarWChar).Value = "Я сам";
                    ins.ExecuteNonQuery();
                }

                // Оставшийся (или заново заведённый) первый субъект — свой: чистый лист начинается
                // с одного своего субъекта, чужие контрагенты заводятся потом.
                MarkFirstSubjectOwn(conn);
            }
            catch
            {
                // справочник субъектов не тронулся — не критично для очистки данных
            }
        }

        // Сбросить пользовательские поля (столбцы) справочников — оставить только базовые.
        try
        {
            // «Валюта» – часть схемы (05.10.2026), а не пользовательское поле.
            DropExtraColumns("Справочник объектов", new[] { "ID", "Название", PriceCatalog.Currency });

            // «Группа» — не пользовательское поле, а часть схемы (группы субъектов):
            // очистка данных её сносить не должна, иначе после неё пропали бы ярлыки
            // справочника субъектов.
            DropExtraColumns("Справочник субъектов", new[]
            {
                "ID", "Имя", SubjectSide.Column
            });
        }
        catch
        {
            // столбцы могли не удалиться (индекс/связь) — не критично
        }

        // Дополнительные справочники и реестры полей — иначе имена полей ОСТАЮТСЯ «занятыми»
        // после очистки: столбцы допсправочников, записи реестров скрытых полей и порядка полей
        // числятся в базе, и новое поле с тем же именем создать не дают (напр., «Регион» с
        // зависимой веткой). Удаляем таблицы допсправочников и чистим реестры — имена снова свободны.
        try
        {
            foreach (var link in GetExtraReferences())
            {
                TryExecuteDdl($"DROP TABLE {Q(link.TableName)}");
            }
        }
        catch
        {
            // реестра допсправочников может не быть — тогда и чистить нечего
        }

        // Словари полей: их таблицы и реестр — иначе останутся после очистки.
        try
        {
            if (tables.Any(x => string.Equals(x, DictRegistry, StringComparison.OrdinalIgnoreCase)))
            {
                using var dconn = OpenConnection();
                using var dcmd = new OleDbCommand($"SELECT [Таблица] FROM {Q(DictRegistry)}", dconn);
                using var dr = dcmd.ExecuteReader();
                var dictTables = new List<string>();
                while (dr.Read())
                {
                    var t = dr["Таблица"]?.ToString()?.Trim();
                    if (!string.IsNullOrEmpty(t))
                    {
                        dictTables.Add(t);
                    }
                }

                dr.Close();
                foreach (var t in dictTables)
                {
                    TryExecuteDdl($"DROP TABLE {Q(t)}");
                }
            }
        }
        catch
        {
            // реестра словарей может не быть — чистить нечего
        }

        foreach (var registry in new[] { ExtraRegistry, TblHiddenFields, TblFieldOrder, DictRegistry })
        {
            if (!tables.Any(x => string.Equals(x, registry, StringComparison.OrdinalIgnoreCase)))
            {
                continue;
            }

            try
            {
                using var del = new OleDbCommand($"DELETE FROM {Q(registry)}", conn);
                del.ExecuteNonQuery();
            }
            catch
            {
                // реестр не очистился — не критично для очистки данных
            }
        }

        // Служебный столбец «Цена» снесло вместе с пользовательскими (DropExtraColumns), а
        // порядок полей журнала — чисткой реестров. Возвращаем ЗДЕСЬ ЖЕ: запуск базу больше не
        // чинит (схема живёт в эталоне), второй попытки не будет. Идёт ПОСЛЕДНИМ — после всех чисток.
        try
        {
            EnsurePriceTables();          // столбец «Цена» и журнал «Архив цен»
        }
        catch
        {
            // не вышло — справочник останется без «Валюты»/«Цены»; лечится повторной очисткой
        }

        // «Место хранения»: реестр стёрт – столбец под имя по умолчанию, основной ярлык – «Основное» (11.10.2026).
        ResetStorageAfterClear();
    }

    /// <summary>Удалить из таблицы все столбцы, кроме перечисленных в <paramref name="keep"/>.</summary>
    private void DropExtraColumns(string table, string[] keep)
    {
        IReadOnlyList<string> cols;
        try
        {
            cols = GetColumnNames(table);
        }
        catch
        {
            return; // таблицы может не быть
        }

        foreach (var c in cols)
        {
            if (keep.Any(k => string.Equals(k, c, StringComparison.OrdinalIgnoreCase)))
            {
                continue;
            }

            try
            {
                ExecuteDdl($"ALTER TABLE {Q(table)} DROP COLUMN {Q(c)}");
            }
            catch
            {
                // отдельный столбец мог не удалиться (индекс/связь) — пропускаем
            }
        }
    }

    public string ExportDatabase(string targetPath, IReadOnlyDictionary<string, string>? sections = null, bool includeObjects = true)
    {
        var live = ResolvedDbPath;
        if (!File.Exists(live))
        {
            throw new FileNotFoundException($"Файл рабочей базы не найден: {live}");
        }

        var target = (targetPath ?? string.Empty).Trim();
        if (target.Length == 0)
        {
            throw new ArgumentException("Не указан файл для сохранения.", nameof(targetPath));
        }

        target = Path.GetFullPath(target);
        if (string.Equals(target, Path.GetFullPath(live), StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException(
                "Это и есть рабочая база – выберите другой файл.");
        }

        var dir = Path.GetDirectoryName(target);
        if (!string.IsNullOrEmpty(dir))
        {
            Directory.CreateDirectory(dir);
        }

        // Учётные записи удаляются из промежуточной копии. Готовый файл заменяем только после очистки.
        var temporary = Path.Combine(UserSettings.SettingsDirectory, "Temp");
        Directory.CreateDirectory(temporary);
        var copy = Path.Combine(temporary, $"al-export-{Guid.NewGuid():N}.accdb");
        var staged = Path.Combine(dir!, $".al-export-{Guid.NewGuid():N}.accdb");
        try
        {
            File.Copy(includeObjects ? live : SeedDbPath, copy);
            if (!includeObjects)
            {
                using var conn = OpenDatabaseFile(copy);
                foreach (var table in new[] { "Объекты", "Операции" })
                {
                    using var cmd = new OleDbCommand($"SELECT COUNT(*) FROM {Q(table)}", conn);
                    if (Convert.ToInt32(cmd.ExecuteScalar()) != 0)
                        throw new InvalidOperationException("Эталон базы содержит объекты или операции.");
                }
            }
            RemoveOperatorsFromExport(copy);
            WriteExportSections(copy, sections, includeObjects);
            CompactExport(copy, staged);
            File.Move(staged, target, overwrite: true);
        }
        finally
        {
            File.Delete(copy);
            File.Delete(staged);
        }

        return target;
    }

    private OleDbConnection OpenDatabaseFile(string path)
    {
        var settings = new OleDbConnectionStringBuilder
        {
            Provider = _options.Provider,
            DataSource = path,
            ["OLE DB Services"] = -4
        };
        if (!string.IsNullOrEmpty(_options.Password))
        {
            settings["Jet OLEDB:Database Password"] = _options.Password;
        }

        var conn = new OleDbConnection(settings.ConnectionString);
        try
        {
            conn.Open();
            return conn;
        }
        catch
        {
            conn.Dispose();
            throw;
        }
    }

    private void RemoveOperatorsFromExport(string path)
    {
        using var conn = OpenDatabaseFile(path);
        var schema = DatabaseSchema.Read(conn);
        if (!schema.ContainsKey(Operators.Table))
        {
            return;
        }

        using var tx = conn.BeginTransaction();
        ClearOperatorAttribution(conn, tx);

        using var remove = new OleDbCommand($"DELETE FROM {Q(Operators.Table)}", conn, tx);
        remove.ExecuteNonQuery();
        tx.Commit();
    }

    private void CompactExport(string source, string destination)
    {
        // Новый файл Access содержит действующие записи, без удалённых страниц с учётными данными.
        var type = Type.GetTypeFromProgID("DAO.DBEngine.120")
            ?? throw new InvalidOperationException("Для экспорта базы нужен компонент DAO Microsoft Access Database Engine.");
        var engine = Activator.CreateInstance(type)!;
        try
        {
            dynamic dao = engine;
            if (string.IsNullOrEmpty(_options.Password))
            {
                dao.CompactDatabase(source, destination);
            }
            else
            {
                var password = ";pwd=" + _options.Password;
                dao.CompactDatabase(source, destination, password, 0, password);
            }
        }
        finally
        {
            Marshal.FinalReleaseComObject(engine);
        }
    }

    /// <inheritdoc />
    /// <remarks>
    /// ПРЕЖНЯЯ БАЗА НЕ УДАЛЯЕТСЯ (решение пользователя, 19.09.2026): она переименовывается
    /// («base_до импорта_ГГГГ-ММ-ДД_ЧЧ-ММ-СС.accdb») и остаётся в папке рабочей базы. Файл
    /// сперва проверяется – открывается ли он как база Access и есть ли в нём «Объекты»: иначе
    /// программа после перезапуска не поднялась бы вовсе. Сбой копирования возвращает прежнюю
    /// базу на место.
    /// </remarks>
    public string ImportDatabase(string sourcePath) => ImportDatabase(sourcePath, true, _ => { });

    public string ImportDatabase(string sourcePath, bool includeObjects,
        Action<IReadOnlyDictionary<string, string>?> prepareSections)
    {
        var live = Path.GetFullPath(ResolvedDbPath);
        var source = (sourcePath ?? string.Empty).Trim();
        if (source.Length == 0)
        {
            throw new ArgumentException("Не указан файл базы.", nameof(sourcePath));
        }

        source = Path.GetFullPath(source);
        if (!File.Exists(source))
        {
            throw new FileNotFoundException($"Файл не найден: {source}");
        }

        if (string.Equals(source, live, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException("Это и есть рабочая база – выберите другой файл.");
        }

        // ФОРМАТ — ПО ПОДПИСИ В НАЧАЛЕ ФАЙЛА (тест 68): документ, картинка с приписанным «.accdb»
        // отвергаются сразу и с внятным словом, а не сырым текстом провайдера после долгой попытки
        // открыть файл.
        if (!HasAccessSignature(source))
        {
            throw new InvalidOperationException(
                $"Неверный формат файла: «{Path.GetFileName(source)}» – не база Access (*.accdb).");
        }

        // Проверяем обязательное ядро схемы (DatabaseSchema). Поля, создаваемые при открытии,
        // могут отсутствовать в старом экспорте. Проверка не обновляет исходный файл;
        // недостающее служебное поле появится в импортированной копии после перезапуска.
        IReadOnlyDictionary<string, string>? sections;
        try
        {
            using var conn = OpenDatabaseFile(source);
            var missing = DatabaseSchema.Missing(conn);
            if (missing.Count > 0)
            {
                const int shown = 5;
                throw new InvalidOperationException(
                    "Файл не подходит: в нём нет "
                    + string.Join(", ", missing.Take(shown))
                    + (missing.Count > shown ? $" и ещё {missing.Count - shown}" : string.Empty)
                    + ". Файл испорчен либо создан не этой программой.");
            }
            sections = ReadExportSections(conn);
        }
        catch (InvalidOperationException)
        {
            throw;
        }
        catch (Exception ex)
        {
            // Подпись верна, а база не открылась — файл повреждён.
            throw new InvalidOperationException("Файл повреждён: база Access не открывается.\n" + ex.Message, ex);
        }

        prepareSections(sections);
        var dir = Path.GetDirectoryName(live)!;
        var backup = Path.Combine(dir,
            $"{Path.GetFileNameWithoutExtension(live)}_до импорта_{DateTime.Now:yyyy-MM-dd_HH-mm-ss-fff}{Path.GetExtension(live)}");
        if (!includeObjects || sections?.ContainsKey(ObjectsExportSection) == false)
        {
            File.Copy(live, backup);
            return backup;
        }

        var staged = Path.Combine(dir, $".al-import-{Guid.NewGuid():N}.accdb");
        try
        {
            File.Copy(source, staged);
            PreserveLocalOperators(live, staged);
            // Дежурное соединение держит файл – без него замена не пройдёт.
            ReleaseKeepAlive();
            File.Replace(staged, live, backup);
        }
        finally
        {
            File.Delete(staged);
        }

        return backup;
    }

    /// <summary>
    /// Подпись базы Access: с 4-го байта — «Standard ACE DB» (.accdb) либо «Standard Jet DB»
    /// (.mdb прежних версий).
    /// </summary>
    private static bool HasAccessSignature(string file)
    {
        var head = new byte[19];
        using (var stream = File.OpenRead(file))
        {
            if (stream.Read(head, 0, head.Length) < head.Length)
            {
                return false;
            }
        }

        var text = System.Text.Encoding.ASCII.GetString(head, 4, 15);
        return text is "Standard ACE DB" or "Standard Jet DB";
    }

    public string? ProjectFolder => FindProjectFolder();

    /// <summary>Папка проекта — та, где лежит AL.sln (ищем вверх от папки приложения).</summary>
    private static string? FindProjectFolder()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "AL.sln")))
            {
                return dir.FullName;
            }

            dir = dir.Parent;
        }

        return null;
    }

    /// <summary>Список имён пользовательских таблиц базы.</summary>
    private IReadOnlyList<string> GetTableNames()
        // Из памяти схемы (07.10.2026; см. SchemaCache).
        => Remembered(TableMemory, SchemaKey(string.Empty), () => ReadTableNames().ToArray());

    private IReadOnlyList<string> ReadTableNames()
    {
        using var conn = OpenConnection();
        var schema = conn.GetSchema("Tables");
        var names = new List<string>();
        foreach (DataRow row in schema.Rows)
        {
            var type = row["TABLE_TYPE"]?.ToString();
            if (string.Equals(type, "TABLE", StringComparison.OrdinalIgnoreCase))
            {
                var name = row["TABLE_NAME"]?.ToString();
                if (!string.IsNullOrEmpty(name))
                {
                    names.Add(name);
                }
            }
        }

        return names;
    }


    public void AddObjectsWithMerge(object subjectId, string? comment, DateTime operationDate,
        IReadOnlyList<ObjectAddData> objects, IReadOnlyList<PhaseValueData> phaseValues,
        IReadOnlyList<PhaseValueData> operationValues,
        CatalogNames? names = null, AddObjectsExtras? extras = null, int? replacesOperationId = null)
    {

        var subj = Convert.ToInt32(subjectId);

        // Названия, под которыми заведены объекты: по ним после записи убирается коэффициент,
        // ставший бессмысленным (см. в конце метода).
        var addedRefs = new HashSet<int>();

        // Операция будущая, если все добавляемые объекты будущие (время операции
        // позже времени регистрации). Смешивать текущие и будущие нельзя.
        var opFuture = objects.Count > 0 && objects.All(o => o.EditDate > operationDate);

        // Блок — и после коммита: строка архива, стирающая лишний коэффициент, ссылается на него.
        int blockId;

        // Служебная таблица единиц названий заводится ДО транзакции: изменение схемы внутри неё Access не любит.
        if (extras is { NameUnits.Count: > 0 })
        {
            EnsureNameUnitsTable();
        }

        // Таблицы словарей полей – по реестру, ДО транзакции (чтение); значения пишутся в ней (WriteAddExtrasTx).
        var dictionaryRows = (extras?.DictionaryValues ?? Array.Empty<(string Field, string Value)>())
            .Select(d => (Dict: FindFieldDictionary(d.Field), Field: (d.Field ?? string.Empty).Trim(), Value: (d.Value ?? string.Empty).Trim()))
            .Where(d => d.Dict is not null && d.Field.Length > 0 && d.Value.Length > 0)
            .Select(d => (Table: d.Dict!.TableName, d.Field, d.Value))
            .ToList();

        using var conn = OpenConnection();
        using var tx = BeginTx(conn);
        try
        {
            if (replacesOperationId is int original)
            {
                UndoLatestOperationTx(conn, tx, original, 1, subj);
            }

            blockId = AddObjectsCoreTx(conn, tx, subj, comment, operationDate, objects, phaseValues, operationValues, names, extras,
                dictionaryRows, addedRefs, opFuture);
            CommitTx(conn, tx);
        }
        catch
        {
            try { tx.Rollback(); } catch { /* игнорируем — соединение всё равно закрывается */ }
            throw; // все объекты и объединения атомарны: при сбое не добавляется ничего
        }

        // ⚠️ ИЗМЕРИТЕЛЬ НАЗВАНИЯ ТОЛЬКО ЧТО МОГ ОПРЕДЕЛИТЬСЯ — и тогда один из коэффициентов
        // перевода стал бессмыслицей (решение пользователя). Название заводят и заранее, когда
        // объектов под ним нет вовсе; измеритель тогда неизвестен, и Система позволяет вписать
        // оба. Стираем лишний обычным порядком — правкой записи и строкой журнала.
        //
        // ПОСЛЕ КОММИТА, А НЕ ВНУТРИ: измеритель читается по уже записанным объектам, да и
        // сбой уборки не должен отменять само добавление — оно состоялось.
        DropMeaninglessFactors(addedRefs, blockId);
    }

    /// <summary>
    /// ЯДРО «ДОБАВИТЬ» В ТРАНЗАКЦИИ ЗОВУЩЕГО (15.10.2026): объект-человек заводится им вместе с записью субъекта и ценой часа одной
    /// транзакцией (SaveSubjectsWithObjects). Возвращает блок операции; фиксирует зовущий.
    /// </summary>
    private int AddObjectsCoreTx(OleDbConnection conn, OleDbTransaction tx, int subj, string? comment, DateTime operationDate,
        IReadOnlyList<ObjectAddData> objects, IReadOnlyList<PhaseValueData> phaseValues, IReadOnlyList<PhaseValueData> operationValues,
        CatalogNames? names, AddObjectsExtras? extras, List<(string Table, string Field, string Value)> dictionaryRows,
        HashSet<int> addedRefs, bool opFuture)
    {
        const string TblObjects = "Объекты";
        const string TblOperations = "Операции";
        const string TblPhase = "Фаза";
        const string TblRecords = "Группы";
        const string TblPhaseValues = "Значения фазы";
        const string TblOperationValues = "Значения операции";

        int blockId;
        {
            // НОВЫЕ НАЗВАНИЯ И ПРАВКА СВОЙСТВ – ТОЙ ЖЕ ТРАНЗАКЦИЕЙ (решение пользователя, 08.10.2026): отказ любой сверки ниже
            // не оставляет в справочнике ни названия, ни правки.
            var newRefs = WriteCatalogNamesTx(conn, tx, names);
            int CatalogRef(ObjectAddData o) => o.ObjectRefId is NewCatalogRef nr
                ? newRefs[nr.Index]
                : Convert.ToInt32(o.ObjectRefId);
            var batchReads = objects.Count >= 50;
            var catalogNames = batchReads
                ? PrefetchAddCatalog(conn, tx, objects.Select(CatalogRef))
                : null;
            string CatalogName(int id) => catalogNames is not null && catalogNames.TryGetValue(id, out var name)
                ? name
                : ReadCatalogName(conn, tx, id);
            var twins = objects.Count >= 25
                ? ReadAddTwins(conn, tx, subj, operationDate, objects.Select(o => (CatalogRef(o), o.EditDate)), catalogNames)
                : null;

            // Блок операции: дата регистрации + главная операция (добавление, Номер 1).
            blockId = InsertTx(conn, tx, "Операционные блоки",
                ("Дата регистрации", OleDbType.DBTimeStamp, operationDate),
                ("Действие", OleDbType.Integer, 1));

            // Одна операция (Тип 1, поступление) на ВСЕ объекты + одна фаза-следствие.
            var opId = InsertTx(conn, tx, TblOperations,
                ("Блок", OleDbType.Integer, blockId),
                ("Номер операции", OleDbType.Integer, 1),
                ("Создание", OleDbType.Integer, 0), // 0 — создан пользователем
                ("Плановая", OleDbType.Boolean, opFuture),
                ("Комментарий", OleDbType.LongVarWChar, UserComment(comment)));

            var phaseId = InsertTx(conn, tx, TblPhase,
                ("Операция", OleDbType.Integer, opId),
                ("Расход", OleDbType.Boolean, false)); // false = приход (поступление)

            // Значения полей фазы (по приходу) — на всю операцию: ID фазы + ID поля + значение.
            foreach (var pv in phaseValues)
            {
                var val = TextNorm.Normalize(pv.Value);
                if (val.Length == 0)
                {
                    continue;
                }

                InsertRowTx(conn, tx, TblPhaseValues,
                    ("Фаза", OleDbType.Integer, phaseId),
                    ("Поле", OleDbType.Integer, pv.FieldId),
                    ("Значение", OleDbType.LongVarWChar, val));
            }

            // Значения полей операции — на всю операцию: ID операции + ID поля + значение.
            foreach (var ov in operationValues)
            {
                var val = TextNorm.Normalize(ov.Value);
                if (val.Length == 0)
                {
                    continue;
                }

                InsertRowTx(conn, tx, TblOperationValues,
                    ("Операция", OleDbType.Integer, opId),
                    ("Поле", OleDbType.Integer, ov.FieldId),
                    ("Значение", OleDbType.LongVarWChar, val));
            }

            // Авто-объединение по одному объекту (своя операция Тип 2). Локальная функция —
            // захватывает conn/tx/subj и имена таблиц.
            void MergeIfIdentical(int addedObjId, int objRef, DateTime editDate, Amounts added, double addedWork, bool isFuture)
            {
                // Поступление сохраняет заданную дату, а фактические объекты соединяются
                // текущим моментом регистрации. У плановых дата остаётся общим сроком.
                var mergeDate = isFuture ? editDate : operationDate;
                // ЗАРЕЗЕРВИРОВАННЫЙ НЕ АВТО-СОЕДИНЯЕТСЯ (решение пользователя, 12.09.2026) – но добавляемый объект только что
                // записан этим же действием без ссылки резерва, он всегда свободен: читать поле незачем (ускорение,
                // 07.10.2026). Резерв ему ставит авто-резервирование в конце действия, после соединения.

                int foundId = 0;
                var foundWork = Labor.Zero;
                var foundAmounts = Amounts.Empty;
                var foundComposite = false;
                var foundComplex = false;
                var found = false;
                // МЕСТО ХРАНЕНИЯ — свойство (решение пользователя, 11.10.2026): тёзка из того же места.
                var addedPlace = PlaceForMerge(conn, tx, addedObjId);

                if (twins is not null && twins.TryGetValue(objRef, out var match) && match.Place == addedPlace)
                {
                    if (match.Twin is not { } twin)
                    {
                        return;
                    }

                    found = true;
                    foundId = twin.Id;
                    foundAmounts = twin.Amounts;
                    foundWork = twin.Work;
                    var traits = ReadTraits(conn, tx, objRef);
                    foundComposite = ObjectTraits.IsYes(traits.Structure);
                    foundComplex = ObjectTraits.IsYes(traits.Matter);
                }
                // Объединять можно только объекты одного разряда: текущий с текущим,
                // будущий с будущим (совместные операции текущих и будущих запрещены).
                else
                using (var cmd = new OleDbCommand(
                    $"SELECT [ID], {Measures.ColumnsSql()}, {ObjectTraits.CompositeOfObjectSql()}, {ObjectTraits.ComplexOfObjectSql()}, [Контрагент], " +
                    $"{Labor.ColumnsSql()} " +
                    $"FROM {Q(TblObjects)} " +
                    $"WHERE [Субъект] = ? AND [Дата выбытия] IS NULL " +
                    // У ПЛАНОВОГО срок и контрагент — свойства (решение пользователя, 11.09.2026,
                    // см. MergeIdentical): добавляемый объект без контрагента, и тёзка нужен с тем
                    // же сроком и тоже без контрагента.
                    AddTwinDateSql(isFuture) +
                    $"AND [Объект] = ? AND [ID] <> ? AND [Плановый] = ? " +
                    SamePlaceSql() +
                    // Не соединяемся с ОТРИЦАТЕЛЬНЫМ плановым объектом (это плановое удаление).
                    // NULL-безопасно: у весового объекта [Сумма] пуста (NULL), у штучного пусты
                    // и [Масса], и [Сумма]. Прежнее «NOT (… < 0)» из-за трёхзначной логики SQL
                    // (NULL < 0 = NULL, NOT NULL = NULL) ОТСЕИВАЛО такие строки целиком — и
                    // авто-соединение не находило тёзку. Теперь пусто/ноль/плюс — годятся,
                    // отсекается только настоящий минус (плановое удаление).
                    $"AND {NonNegativeMeasuresSql()} " +
                    // Тёзка тоже должен быть свободен (резерв — свойство, см. ObjectReserve).
                    $"AND {ObjectReserve.FreeWhere()} " +
                    $"ORDER BY [Дата создания] DESC, [ID] DESC", conn, tx))
                {
                    cmd.Parameters.Add("?", OleDbType.Integer).Value = subj;
                    cmd.Parameters.Add("?", OleDbType.DBTimeStamp).Value = mergeDate;
                    cmd.Parameters.Add("?", OleDbType.Integer).Value = objRef;
                    cmd.Parameters.Add("?", OleDbType.Integer).Value = addedObjId;
                    cmd.Parameters.Add("?", OleDbType.Boolean).Value = isFuture;
                    cmd.Parameters.Add("?", OleDbType.VarWChar).Value = addedPlace;

                    using var r = cmd.ExecuteReader();
                    if (r.Read())
                    {
                        found = true;
                        foundId = Convert.ToInt32(r["ID"]);
                        foundAmounts = Amounts.Read(r).NullsToZero();
                        foundComposite = r["Составной"] is not (null or DBNull) && Convert.ToBoolean(r["Составной"]);
                        foundComplex = r["Сложный"] is not (null or DBNull) && Convert.ToBoolean(r["Сложный"]);
                        foundWork = Labor.Read(r);
                    }
                }

                if (!found)
                {
                    return;
                }

                // ОТРИЦАТЕЛЬНЫЙ присоединяемый объект (плановое выбытие) не сливаем с плюсом — тот же
                // запрет, что и в общем авто-соединении (MergeIdentical). Обязательства соединять
                // можно (решение пользователя, 11.09.2026): срок и контрагент сверены при отборе тёзки.
                if (added.AnyNegative)
                {
                    return;
                }

                // Проверка типа (правило «а»): у одноимённого объекта в базе должно быть
                // заполнено ТО ЖЕ числовое поле. Если у тёзки другой тип (например, он
                // весовой, а добавляют штучный) — соединять нельзя; сообщаем, каким полем
                // задан объект в базе, и предлагаем заполнить его же либо переименовать.
                var addedType = added.FirstPositiveOrQty().Code;
                var foundType = foundAmounts.FirstPositiveOrQty().Code;
                if (addedType != foundType)
                {
                    // В сообщении об отказе показываем название из справочника.
                    var name = CatalogName(objRef);
                    var dn = string.IsNullOrWhiteSpace(name) ? "без названия" : $"«{name}»";
                    throw new AutoMergeStructureException(
                        $"В базе обнаружен объект с таким же названием ({dn}), но с другим числовым полем – " +
                        $"{NumericFieldName(foundType)}. Заполните только это числовое поле либо переименуйте объект.");
                }

                // СВЯЗИ С СУБЪЕКТАМИ – ТОЖЕ СВОЙСТВО (решение пользователя, 10.10.2026): разные связи по одному полю – выбор одного
                // значения из списка, без выбора кучи не соединяются (LinksAllowMerge).
                if (!LinksAllowMerge(conn, tx, addedObjId, foundId, CatalogName(objRef)))
                {
                    return;
                }

                // СТРУКТУРНОЙ СВЕРКИ С ТЁЗКОЙ БОЛЬШЕ НЕТ (снятие чтений из «Объектов», 11.09.2026):
                // одно название — одни свойства, и их уже сверила с эталоном точка записи
                // (GuardSameNameProperties) при заведении добавляемого объекта.

                // Авто-соединение — в том же блоке, что и добавление (одно действие пользователя).
                // Служебный тип 20 (авто-соединение одинаковых), а не пользовательская сборка (2).
                var mergeOpId = InsertTx(conn, tx, TblOperations,
                    ("Блок", OleDbType.Integer, blockId),
                    ("Номер операции", OleDbType.Integer, 20),
                    ("Создание", OleDbType.Integer, 1), // 1 — авто-создание (авто-объединение)
                    ("Плановая", OleDbType.Boolean, isFuture),
                    ("Комментарий", OleDbType.LongVarWChar, OperationDefaults.ForService(20, "Авто-соединение", "[Объекты соединены]")));

                SetDeparted(conn, tx, TblObjects, mergeDate, addedObjId, foundId);

                var causePhaseId = InsertTx(conn, tx, TblPhase,
                    ("Операция", OleDbType.Integer, mergeOpId),
                    ("Расход", OleDbType.Boolean, true)); // true = расход (выбытие)
                InsertRowTx(conn, tx, TblRecords,
                    ("Фаза", OleDbType.Integer, causePhaseId), ("Объект", OleDbType.Integer, addedObjId));
                InsertRowTx(conn, tx, TblRecords,
                    ("Фаза", OleDbType.Integer, causePhaseId), ("Объект", OleDbType.Integer, foundId));

                var mergedAmounts = added.Plus(foundAmounts);
                var newObjId = InsertTx(conn, tx, TblObjects, ObjectFields(mergedAmounts,
                    ("Субъект", OleDbType.Integer, subj),
                    ("Объект", OleDbType.Integer, objRef),
                    ("Дата создания", OleDbType.DBTimeStamp, mergeDate),
                    // РАБОЧЕЕ ВРЕМЯ СУММИРУЕТСЯ, как и при обычной сборке (правило «д»):
                    // в кучу сложили два объекта — труд, вложенный в них, сложился тоже.
                    (WorkTimeRule.Column, OleDbType.Double, foundWork + addedWork),
                    ("Составной", OleDbType.Boolean, foundComposite),
                    // Сложный, если сложен хотя бы один из соединяемых. Добавляемый
                    // объект простой, поэтому это сводится к «Сложный» найденного.
                    ("Сложный", OleDbType.Boolean, foundComplex),
                    // Разряд соединённого — РАЗРЯД СОЕДИНЯЕМЫХ (как в MergeIdentical): тёзка
                    // отобран по «[Плановый] = isFuture», значит и результат такой же. Здесь
                    // сравнение дат давало то же самое, но это та же ловушка: момент операции
                    // легко оказывается позже момента регистрации у записи задним числом.
                    ("Плановый", OleDbType.Boolean, isFuture)));

                var effectPhaseId = InsertTx(conn, tx, TblPhase,
                    ("Операция", OleDbType.Integer, mergeOpId),
                    ("Расход", OleDbType.Boolean, false)); // false = приход (поступление)
                InsertRowTx(conn, tx, TblRecords,
                    ("Фаза", OleDbType.Integer, effectPhaseId), ("Объект", OleDbType.Integer, newObjId));

                // ПАРТИИ КУЧИ (см. Lots): из чего и когда она сложена — по партиям обеих половин.
                WriteMergeLots(conn, tx, newObjId, new[] { addedObjId, foundId },
                    (objRef, addedObjId, editDate, added, mergedAmounts));
            }

            // Каждый объект: добавление под общую фазу-следствие + авто-объединение.
            foreach (var o in objects)
            {
                var objRef = CatalogRef(o);
                addedRefs.Add(objRef);

                // Правило «в»: количество может быть 0 (весовой/денежный объект или штучный
                // «который не учитывается»). В базе всегда значится целое ≥ 0; пусто/меньше 0 → 0.
                // Величины по всем измерителям (этап 3, 27.09.2026). Незаполненное или отрицательное
                // количество хранится нулём (правило «в»: «в базе пусть тоже значится 0»).
                var added = o.Amounts;
                added = added.With(Measures.Qty, Math.Max(0m, added.Value(Measures.Qty)));

                // РАБОЧЕЕ ВРЕМЯ ВОЗНИКАЕТ ЗДЕСЬ (правило «а»): при добавлении объекта, при
                // «Изменить» и в своей операции — больше нигде. Не задано — нуль, а не
                // пусто: столбец числовой, и пустота в нём читалась бы как «неизвестно».
                var workVal = WorkTimeRule.Round(ToDoubleOrNull(o.WorkTime)) ?? 0d;

                // СВОЙСТВА НАЗВАНИЯ, ВЫБРАННЫЕ ПОЛЬЗОВАТЕЛЕМ (решение пользователя, 11.09.2026).
                // «Не известен» — по эталону: название уже может значиться составным, и прежнее «нет»
                // отвергло бы его. Неизвестные и там Сч/Вщ точка записи запишет элементарным/простым.
                var etalon = ReadTraits(conn, tx, objRef);
                var composite = (o.Traits.Structure != ObjectTraits.Unknown ? o.Traits.Structure : etalon.Structure) == 2;
                var complex = composite
                              || (o.Traits.Matter != ObjectTraits.Unknown ? o.Traits.Matter : etalon.Matter) == 2;

                var addedObjId = InsertTx(conn, tx, TblObjects, ObjectFields(added,
                    ("Субъект", OleDbType.Integer, subj),
                    ("Объект", OleDbType.Integer, objRef),
                    ("Дата создания", OleDbType.DBTimeStamp, o.EditDate),
                    // ТРУДА ЗАПИСЬ НЕ НЕСЁТ (решение пользователя, 15.10.2026): вписанное начисляет «Начислить труд» (34) в конце блока.
                    (WorkTimeRule.Column, OleDbType.Double, 0d),
                    ("Составной", OleDbType.Boolean, composite),
                    ("Сложный", OleDbType.Boolean, complex),
                    (ObjectTraits.Format, OleDbType.Integer, o.Traits.Format),
                    // будущий, если время операции позже времени регистрации
                    ("Плановый", OleDbType.Boolean, o.EditDate > operationDate)));

                InsertRowTx(conn, tx, TblRecords,
                    ("Фаза", OleDbType.Integer, phaseId),
                    ("Объект", OleDbType.Integer, addedObjId));

                // Объект «из ничего»: ни источника, ни партий – его партия он сам (см. TxMemory, LotsOf).
                MarkWithoutSource(tx, addedObjId);

                // Вписанное Рв – труд текущего субъекта: те же часы в его Ов (08.10.2026, п. 4).
                CreditLabour(tx, subj, addedObjId, workVal);

                // Авто-соединение работает в обоих мирах: плановый объект соединяется
                // с плановым, фактический — с фактическим.
                MergeIfIdentical(addedObjId, objRef, o.EditDate, added.NullsToZero(), 0d,
                    isFuture: o.EditDate > operationDate);
            }

            // Добавленное (уже соединённое с тёзками) ищет своего отрицательного двойника.
            AutoReserveOfBlock(conn, tx, blockId, batchIncoming: batchReads);

            // Валюта и единица названия – тоже здесь (решение пользователя, 08.10.2026).
            WriteAddExtrasTx(conn, tx, extras, dictionaryRows, operationDate);

        }

        return blockId;
    }

    /// <summary>Имя числового поля по типу — для сообщений пользователю.</summary>
    private static string NumericFieldName(int type)
        => $"«{Measures.ByCode(type).Field}»";

    /// <summary>
    /// Авто-соединение по величинам присоединяемого объекта по всем измерителям (этап 3, 27.09.2026;
    /// перегрузка прежней тройкой снята на этапе 6 «новых измерителей», 02.10.2026: она теряла объём,
    /// длину и площадь).
    /// </summary>
    private void MergeIdentical(OleDbConnection conn, OleDbTransaction tx, int subj, int blockId, DateTime operationDate,
        int addedObjId, int objRef, DateTime editDate, Amounts added, bool isFuture,
        bool excludeSameDate = false)
    {
        const string TblObjects = "Объекты";
        const string TblOperations = "Операции";
        const string TblPhase = "Фаза";
        const string TblRecords = "Группы";
        const string CatalogObjects = "Справочник объектов";

        // ПРИСОЕДИНЯЕМЫЙ ОБЪЕКТ МОГ УЖЕ ВЫБЫТЬ — тогда соединять нечего, выходим.
        //
        // Операции, создающие НЕСКОЛЬКО объектов, сперва пишут их все, а потом соединяют в
        // отдельном проходе (актуализация, «Изменить», обмен). Если среди созданных оказались
        // ДВА ОДНОИМЁННЫХ у одного субъекта, первый же вызов сливает их в один и гасит оба —
        // а второй вызов приходил с уже погашенным объектом, находил результат первого слияния
        // и складывал его ЕЩЁ РАЗ: 40 и 60 давали не 100, а 160. Величины при этом берутся из
        // набора, собранного до записи, поэтому ошибка не бросалась в глаза.
        //
        // Проверка здесь, а не у вызывающих: форма «создать всё, потом соединить» есть в
        // нескольких операциях, и правило у них одно.
        // Заодно читается «Контрагент» присоединяемого: он участвует в решении ниже, и
        // отдельного обращения к базе за ним не нужно.
        var addedContra = 0;
        // СРОК присоединяемого: у планового объекта он — свойство (см. отбор тёзки ниже). Берём
        // его из самой записи, а не из editDate: вызывающие передают туда момент операции.
        var addedTerm = editDate;
        using (var cmd = new OleDbCommand(
            $"SELECT [Дата выбытия], [Контрагент], [Дата создания], {Q(ObjectReserve.Column)} " +
            $"FROM {Q(TblObjects)} WHERE [ID] = ?", conn, tx))
        {
            cmd.Parameters.Add("?", OleDbType.Integer).Value = addedObjId;
            using var r = cmd.ExecuteReader();
            if (!r.Read())
            {
                return;   // объекта уже нет
            }

            if (r["Дата выбытия"] is not DBNull)
            {
                return;   // объект выбыл (слит предыдущим вызовом)
            }

            addedContra = r["Контрагент"] is null or DBNull ? 0 : Convert.ToInt32(r["Контрагент"]);
            addedTerm = r["Дата создания"] is null or DBNull ? editDate : Convert.ToDateTime(r["Дата создания"]);

            // ЗАРЕЗЕРВИРОВАННЫЕ НЕ АВТО-СОЕДИНЯЮТСЯ (решение пользователя, 12.09.2026). Резерв
            // условно считается свойством объекта, а совпасть у двух резервов оно не может: ссылка
            // у каждого своя (см. ObjectReserve). Поэтому зарезервированный объект тёзку не ищет,
            // а свободный не берёт в тёзки зарезервированного (условие в отборе ниже).
            if (ObjectReserve.IsReserved(r[ObjectReserve.Column]))
            {
                return;
            }
        }

        // МЕСТО ХРАНЕНИЯ — ТОЖЕ СВОЙСТВО (решение пользователя, 11.10.2026): одноимённые из разных мест не соединяются. Места
        // объектов транзакции разрешаются заранее (PlaceForMerge).
        var addedPlace = PlaceForMerge(conn, tx, addedObjId);

        // ЗНАК — ТОЖЕ СВОЙСТВО (решение пользователя, 11.09.2026). Отрицательный плановый объект
        // (обязанность отдать) соединяется с таким же отрицательным — того же срока и контрагента,
        // — но никогда с положительным: обязанность отдать и ожидаемое поступление — разные вещи,
        // и слипшись, они дали бы странную величину и двойной счёт при парной актуализации.
        // Фактических отрицательных не бывает; пришёл такой — соединять нечего.
        var negative = added.AnyNegative;
        if (negative && !isFuture)
        {
            return;
        }

        // excludeSameDate: объединять только с объектами, существовавшими ДО этой операции. Нужно
        // для разрезания — чтобы новые части не объединялись между собой, но объединялись с прежними.
        // ⚠️ НЕ ПО ДАТЕ, А ПО БЛОКУ (найдено пользователем, 25.09.2026): прежде «до операции» значило
        // «строго раньше по «Дата создания»», и часть, отделённая другой операцией В ТУ ЖЕ МИНУТУ
        // (второе «Разделить» подряд под тем же «Новое название»), тёзкой не считалась — оставались
        // два одноимённых объекта. Теперь исключаются лишь объекты, пришедшие в ЭТОМ блоке (как у
        // плановых, см. ниже), а дата – «не позже операции», как у всех.
        const string dateOp = "<=";

        // У ПЛАНОВОГО ОБЪЕКТА СРОК И КОНТРАГЕНТ — СВОЙСТВА (решение пользователя, 11.09.2026).
        // Обязательства соединяются по тем же правилам, что и фактические объекты, но тёзкой
        // считается лишь объект с ТЕМ ЖЕ сроком и ТЕМ ЖЕ контрагентом (оба пусты — тоже тот же).
        // Прежде плановые с контрагентом не соединялись вовсе, а без контрагента — при любых
        // сроках, и срок одного из них пропадал. Срок сравнивается на совпадение: обе половины
        // пишутся одним и тем же значением, а точность до секунды практического смысла не имеет.
        // excludeSameDate у ПЛАНОВЫХ: срок у новых частей общий, и «строго раньше» по дате их не
        // отличить — поэтому исключаются объекты, пришедшие в этом же блоке. Иначе части,
        // разделённые под одним названием, тут же слились бы обратно.
        var dateCond = !isFuture
            ? $"[Дата создания] {dateOp} ? "
            : "[Дата создания] = ? " + (addedContra == 0
                ? "AND ([Контрагент] IS NULL OR [Контрагент] = 0) "
                : "AND [Контрагент] = ? ");

        // Объекты, пришедшие в этом блоке, — отдельным запросом, а не подзапросом в отборе: такой
        // подзапрос Access молча не исполнял, и плановая часть не находила прежнего тёзку.
        var sameBlock = excludeSameDate
            ? IncomingOfBlock(conn, tx, blockId)
            : new HashSet<int>();

        var foundId = 0;
        var foundAmounts = Amounts.Empty;
        var foundComposite = false;
        var foundComplex = false;
        var foundContra = 0;
        var foundWork = Labor.Zero;
        var found = false;

        // Объединять можно только объекты одного разряда: текущий с текущим,
        // будущий с будущим (совместные операции текущих и будущих запрещены).
        using (var cmd = new OleDbCommand(
            $"SELECT [ID], {Measures.ColumnsSql()}, {ObjectTraits.CompositeOfObjectSql()}, {ObjectTraits.ComplexOfObjectSql()}, [Контрагент], " +
            $"{Labor.ColumnsSql()} FROM {Q(TblObjects)} " +
            $"WHERE [Субъект] = ? AND [Дата выбытия] IS NULL AND {dateCond}" +
            $"AND [Объект] = ? AND [ID] <> ? AND [Плановый] = ? " +
            SamePlaceSql() +
            // У ФАКТИЧЕСКОГО объекта контрагент в сличении не участвует: он говорит лишь, от
            // кого объект достался, и соединению не мешает.
            // ЗНАК ТЁЗКИ — ЗНАК ПРИСОЕДИНЯЕМОГО (см. выше). NULL-безопасно: пустые показатели
            // (NULL) раньше отсеивались трёхзначной логикой SQL, и авто-соединение не находило тёзку.
            (negative
                ? $"AND {NegativeMeasuresSql()} "
                : $"AND {NonNegativeMeasuresSql()} ") +
            // ТЁЗКА ТОЖЕ ДОЛЖЕН БЫТЬ СВОБОДЕН (см. выше о резерве как свойстве).
            $"AND {ObjectReserve.FreeWhere()} " +
            $"ORDER BY [Дата создания] DESC, [ID] DESC", conn, tx))
        {
            cmd.Parameters.Add("?", OleDbType.Integer).Value = subj;
            cmd.Parameters.Add("?", OleDbType.DBTimeStamp).Value = isFuture ? addedTerm : editDate;
            if (isFuture && addedContra != 0)
            {
                cmd.Parameters.Add("?", OleDbType.Integer).Value = addedContra;
            }

            cmd.Parameters.Add("?", OleDbType.Integer).Value = objRef;
            cmd.Parameters.Add("?", OleDbType.Integer).Value = addedObjId;
            cmd.Parameters.Add("?", OleDbType.Boolean).Value = isFuture;
            cmd.Parameters.Add("?", OleDbType.VarWChar).Value = addedPlace;

            using var r = cmd.ExecuteReader();
            while (!found && r.Read())
            {
                if (sameBlock.Contains(Convert.ToInt32(r["ID"])))
                {
                    continue;   // пришёл в этой же операции (см. sameBlock)
                }

                found = true;
                foundId = Convert.ToInt32(r["ID"]);
                foundAmounts = Amounts.Read(r).NullsToZero();
                foundComposite = r["Составной"] is not (null or DBNull) && Convert.ToBoolean(r["Составной"]);
                foundComplex = r["Сложный"] is not (null or DBNull) && Convert.ToBoolean(r["Сложный"]);
                foundContra = r["Контрагент"] is null or DBNull ? 0 : Convert.ToInt32(r["Контрагент"]);
                foundWork = Labor.Read(r);
            }
        }

        if (!found)
        {
            // Живого тёзки нет — соединять не с чем. Сличение измерителя с ВЫБЫВШИМ тёзкой
            // здесь не нужно: оно стои́т в единой точке записи (GuardSameNameProperties),
            // мимо которой не проходит ни одна операция.
            return;
        }

        // «Контрагент» присоединяемого объекта (addedContra) прочитан выше: у плановых он уже
        // участвовал в отборе тёзки (тот же контрагент, тот же срок), у фактических определяет
        // «Контрагента» результата. ЗАПРЕТА СОЕДИНЯТЬ ОБЯЗАТЕЛЬСТВА БОЛЬШЕ НЕТ (решение
        // пользователя, 11.09.2026): при совпадении всех свойств они соединяются, как и
        // фактические объекты; разные контрагенты или сроки до сюда не доходят.

        string name;
        using (var cmd = new OleDbCommand(
            $"SELECT [Название] FROM {Q(CatalogObjects)} WHERE [ID] = ?", conn, tx))
        {
            cmd.Parameters.Add("?", OleDbType.Integer).Value = objRef;
            var v = cmd.ExecuteScalar();
            name = v is null or DBNull ? string.Empty : v.ToString() ?? string.Empty;
        }

        // Проверка типа (правило «а»): у результата операции и у одноимённого объекта в
        // базе должно быть заполнено ТО ЖЕ числовое поле. Иначе (например, тёзка весовой,
        // а результат штучный) соединять нельзя — сообщаем, каким полем задан объект в базе.
        // По модулю: у отрицательных (обязанность отдать) заполненное поле — то же, только с минусом.
        var addedType = added.Abs().FirstPositiveOrQty().Code;
        var foundType = foundAmounts.Abs().FirstPositiveOrQty().Code;
        if (addedType != foundType)
        {
            var dn = string.IsNullOrWhiteSpace(name) ? "без названия" : $"«{name}»";
            throw new AutoMergeStructureException(
                $"В базе обнаружен объект с таким же названием ({dn}), но с другим "
                    + $"числовым полем – {NumericFieldName(foundType)}. Задайте объекту "
                    + $"то же числовое поле либо переименуйте его.");
        }

        // СВЯЗИ С СУБЪЕКТАМИ – ТОЖЕ СВОЙСТВО (решение пользователя, 10.10.2026): разные связи по одному полю – выбор одного значения
        // из списка, без выбора кучи не соединяются (LinksAllowMerge).
        if (!LinksAllowMerge(conn, tx, addedObjId, foundId, name))
        {
            return;
        }

        // СТРУКТУРНОЙ СВЕРКИ С ТЁЗКОЙ БОЛЬШЕ НЕТ (снятие чтений из «Объектов», 11.09.2026): одно
        // название — одни свойства, и точка записи (GuardSameNameProperties) сверила их с эталоном,
        // когда заводила присоединяемый объект. Его наличие проверено в начале метода.

        // Авто-соединение одинаковых объектов — отдельный СЛУЖЕБНЫЙ тип операции (20),
        // а не пользовательская сборка (2): у пользователя одинаковых объектов нет — есть
        // один объект, измеряемый количеством. Создание=1 — операция авто-создаётся.
        var mergeOpId = InsertTx(conn, tx, TblOperations,
            ("Блок", OleDbType.Integer, blockId),
            ("Номер операции", OleDbType.Integer, 20),
            ("Создание", OleDbType.Integer, 1), // 1 — авто-создание (авто-объединение)
            ("Плановая", OleDbType.Boolean, isFuture),
            ("Комментарий", OleDbType.LongVarWChar, OperationDefaults.ForService(20, "Авто-соединение", "[Объекты соединены]")));

        SetDeparted(conn, tx, TblObjects, editDate, addedObjId, foundId);

        var causePhaseId = InsertTx(conn, tx, TblPhase,
            ("Операция", OleDbType.Integer, mergeOpId),
            ("Расход", OleDbType.Boolean, true)); // true = расход (выбытие)
        InsertRowTx(conn, tx, TblRecords,
            ("Фаза", OleDbType.Integer, causePhaseId), ("Объект", OleDbType.Integer, addedObjId));
        InsertRowTx(conn, tx, TblRecords,
            ("Фаза", OleDbType.Integer, causePhaseId), ("Объект", OleDbType.Integer, foundId));

        // КОНТРАГЕНТ СОЕДИНЁННОГО объекта: сохраняется, только если у ОБЕИХ частей он один и
        // тот же. Куча, сложенная из полученного от Петрова и из своего, больше ничья — сказать
        // «эти яблоки от Петрова» о ней уже нельзя, и поле честнее оставить пустым. Зато чистая
        // куча (всё от одного) происхождение помнит, иначе отчётный уровень «Контрагент» терял
        // бы остатки сразу после обмена: полученное почти всегда слипается с таким же своим.
        //
        // У ПЛАНОВЫХ сюда доходят только объекты БЕЗ связи (половины пары не соединяются вовсе,
        // см. выше), поэтому общее правило годится и им: связь переносится, если она у обеих
        // сторон одна и та же, — а у плановых она с обеих сторон пуста.
        var mergedContra = addedContra == foundContra ? addedContra : 0;

        var newObjId = InsertTx(conn, tx, TblObjects, ObjectFields(added.Plus(foundAmounts),
            ("Субъект", OleDbType.Integer, subj),
            ("Объект", OleDbType.Integer, objRef),
            // У ПЛАНОВОГО «Дата создания» — СРОК, общий у обоих соединяемых: он сохраняется.
            ("Дата создания", OleDbType.DBTimeStamp, isFuture ? addedTerm : editDate),
            // РАБОЧЕЕ ВРЕМЯ СУММИРУЕТСЯ (правило «д»): труд, вложенный в оба объекта, теперь
            // вложен в кучу. Читаем его ЗДЕСЬ, у обоих объектов, а не принимаем параметром:
            // MergeIdentical зовут полтора десятка операций, и любая забытая передача молча
            // обнулила бы вложенный труд.
            (WorkTimeRule.Column, OleDbType.Double,
                ReadLabor(conn, tx, addedObjId) + foundWork),
            ("Составной", OleDbType.Boolean, foundComposite),
            ("Сложный", OleDbType.Boolean, foundComplex),
            // РАЗРЯД СОЕДИНЁННОГО — РАЗРЯД СОЕДИНЯЕМЫХ (isFuture), а не сравнение дат. Оба
            // объекта заведомо одного разряда: отбор тёзки идёт по «[Плановый] = isFuture».
            // Сравнение «время операции позже времени регистрации» стояло здесь по недосмотру
            // и давало ПЛАНОВЫЙ объект там, где соединялись два ФАКТИЧЕСКИХ: у операции,
            // записанной задним числом, момент операции легко оказывается позже момента
            // регистрации, снятого при открытии окна. Объект после этого пропадал из текущих.
            ("Плановый", OleDbType.Boolean, isFuture),
            ("Контрагент", OleDbType.Integer, mergedContra == 0 ? (object?)null : mergedContra)));

        var effectPhaseId = InsertTx(conn, tx, TblPhase,
            ("Операция", OleDbType.Integer, mergeOpId),
            ("Расход", OleDbType.Boolean, false)); // false = приход (поступление)
        InsertRowTx(conn, tx, TblRecords,
            ("Фаза", OleDbType.Integer, effectPhaseId), ("Объект", OleDbType.Integer, newObjId));

        // ПАРТИИ КУЧИ (см. Lots): из чего и когда она сложена — по партиям обеих половин.
        // У обязанности отдать партий нет: это не вещь, а будущий расход.
        if (!negative)
        {
            WriteMergeLots(conn, tx, newObjId, new[] { addedObjId, foundId });
        }
    }


    /// <summary>
    /// По ОБРАЗЦУ из справочника (ссылка «Объект») найти ЕДИНСТВЕННЫЙ текущий объект субъекта:
    /// в «Добавить»/справочнике перетаскивают строку справочника, а операциям нужен сам объект.
    /// Такой в базе только один (одинаковые авто-соединяются). Берём НЕвыбывший; фактический
    /// предпочтительнее планового (плановый — копия по образцу). Не нашли — null.
    ///
    /// ОТРИЦАТЕЛЬНЫЕ (плановое выбытие) ПРОПУСКАЕМ, пока <paramref name="allowNegative"/> не
    /// сказано обратное: «обязанность отдать» — не объект и образцом быть не может. Иначе
    /// перетаскивание строки справочника на операцию подставляло бы её, и операция упиралась бы
    /// в отказ уже в самом конце. Экраны, которым отрицательные как раз и нужны («Удалить»,
    /// «Изменить», «Актуализировать»), просят их явно.
    /// </summary>
    public int? FindCurrentObjectByCatalog(int subjectId, int catalogRef, bool allowNegative = false)
    {
        const string TblObjects = "Объекты";
        using var conn = OpenConnection();
        using var cmd = new OleDbCommand(
            $"SELECT [ID], [Плановый], {Measures.ColumnsSql()} FROM {Q(TblObjects)} " +
            $"WHERE [Субъект] = ? AND [Объект] = ? AND [Дата выбытия] IS NULL " +
            $"ORDER BY [Дата создания] DESC, [ID] DESC", conn);
        cmd.Parameters.Add("?", OleDbType.Integer).Value = subjectId;
        cmd.Parameters.Add("?", OleDbType.Integer).Value = catalogRef;

        int? factual = null, planned = null;
        using var r = cmd.ExecuteReader();
        while (r.Read())
        {
            var id = Convert.ToInt32(r["ID"]);
            var isPlanned = r["Плановый"] is not (null or DBNull) && Convert.ToBoolean(r["Плановый"]);

            if (!allowNegative && Amounts.Read(r).AnyNegative)
            {
                continue;
            }

            if (isPlanned)
            {
                planned ??= id;
            }
            else
            {
                factual ??= id;
            }
        }

        return factual ?? planned;
    }

    public IReadOnlyList<string> GetObjectCatalogNames()
    {
        const string CatalogObjects = "Справочник объектов";
        var names = new List<string>();
        var seen = new HashSet<string>(StringComparer.CurrentCultureIgnoreCase);
        using var conn = OpenConnection();
        using var cmd = new OleDbCommand($"SELECT [Название] FROM {Q(CatalogObjects)}", conn);
        using var r = cmd.ExecuteReader();
        while (r.Read())
        {
            var name = r["Название"] is null or DBNull ? string.Empty : (r["Название"].ToString() ?? string.Empty).Trim();
            if (name.Length > 0 && seen.Add(name))
            {
                names.Add(name);
            }
        }

        names.Sort(StringComparer.CurrentCultureIgnoreCase);
        return names;
    }

    /// <summary>
    /// ПОДЗАПРОС «ОБЪЕКТЫ, СОЗДАНИЕ КОТОРЫХ ОТМЕНЕНО». Отмена (операция 17) не стирает
    /// созданный объект, а СНИМАЕТ его: ставит дату выбытия и заводит обратную фазу-расход со
    /// снятыми объектами. Для истории это правильно — видно и что было, и что отменили, — но
    /// для СВОЙСТВ НАЗВАНИЯ такой объект свидетелем быть не может: пользователь добавил вещь,
    /// тут же передумал, а измеритель («штучный») оставался за названием навсегда, и «Добавить»
    /// потом не давало выбрать другой (замечено пользователем).
    ///
    /// Правило общее, а не только для «Добавить»: чем бы объект ни был создан, если ту операцию
    /// отменили — объекта как бы и не было.
    /// </summary>
    private const string UndoneObjectsSql =
        // Имена таблиц В КВАДРАТНЫХ СКОБКАХ, как во всех прочих запросах файла: Jet кириллицу
        // без скобок принимает не всегда, а вложенные соединения ему нужны в скобках попарно
        // (тот же вид, что у запроса сбора объектов отменяемой операции).
        "SELECT g.[Объект] FROM (([Группы] g " +
        "INNER JOIN [Фаза] f ON g.[Фаза] = f.[ID]) " +
        "INNER JOIN [Операции] o ON f.[Операция] = o.[ID]) " +
        "WHERE f.[Расход] = True AND o.[Номер операции] = 17";

    public int? GetObjectTypeByName(string name, int? subjectId)
    {
        var target = (name ?? string.Empty).Trim();
        if (target.Length == 0)
        {
            return null;
        }

        using var conn = OpenConnection();

        // Субъект не спрашиваем: формат — свойство названия во всей Системе (одно название — одни
        // свойства), и форма обязана согласиться с записью, которая сверяет именно его.
        // ТОЛЬКО ЭТАЛОН (решение пользователя, 11.09.2026): формат названия записан в «Справочнике
        // объектов» при первом воплощении и не меняется. Перебор объектов снят: любой объект с этим
        // названием, живой или выбывший, уже вписал свой формат в эталон. Эталон молчит — название
        // ещё не воплощалось, измеритель СВОБОДЕН (null), и форма предложит все три поля.
        if (FindCatalogRefByName(conn, null, target) is int refId
            && ObjectTraits.MeasureOfFormat(ReadTraits(conn, null, refId).Format) is int etalonMeasure)
        {
            return etalonMeasure;
        }

        // Исключение — ВАЛЮТА: она учитывается только номиналом, и это известно по метке
        // допсправочника, без всяких экземпляров.
        return IsCurrencyName(conn, target) ? 2 : null;
    }

    /// <summary>
    /// Наибольший ID таблицы объектов. Нужен напоминанию о валюте как ДЕШЁВЫЙ признак «в базе
    /// объектов не прибавилось»: запрос идёт по первичному ключу, а полный разбор денежных
    /// названий — соединение с проходом по всей таблице, и делать его после каждой операции
    /// впустую незачем. 0 — объектов нет; <b>−1 — прочитать не удалось</b>: в этом случае
    /// быстрый выход НЕ применяется (лучше лишний раз прочитать, чем молча замолчать).
    /// </summary>
    public int MaxObjectId()
    {
        const string TblObjects = "Объекты";
        try
        {
            using var conn = OpenConnection();
            using var cmd = new OleDbCommand($"SELECT MAX([ID]) FROM {Q(TblObjects)}", conn);
            var v = cmd.ExecuteScalar();
            return v is null or DBNull ? 0 : Convert.ToInt32(v);
        }
        catch
        {
            return -1;
        }
    }

    /// <summary>
    /// Названия ДЕНЕЖНЫХ объектов, у которых НЕ ЗАДАНА валюта. Денежный объект — номинал больше
    /// нуля, ни количества, ни массы (дословно то же правило, что и на экранах, см. MoneyRowSql).
    /// Валюта живёт в допсправочнике «Названия» (столбец «Валюта»), и сопоставляем мы в памяти:
    /// «Название» в справочнике — Memo, а по Memo ACE не соединяет.
    ///
    /// Нужно напоминанию о расчётной валюте (<c>MoneyObjectNotice</c>): без валюты денежный
    /// объект не отличить от вещи, и стоимость его в основной валюте посчитать не из чего.
    ///
    /// ОШИБКУ НЕ ГЛОТАЕМ — бросаем. «Таких названий нет» и «прочитать не удалось» для
    /// напоминания разные вещи: приняв второе за первое, оно замолчало бы навсегда и молча.
    /// </summary>
    public IReadOnlyList<string> MoneyNamesWithoutCurrency() => MoneyNotices(string.Empty).WithoutCurrency;

    /// <summary>
    /// НОВЫЕ ДЕНЕЖНЫЕ НАЗВАНИЯ НЕОСНОВНОЙ ВАЛЮТЫ БЕЗ ЦЕНЫ (ошибка пользователя, 06.10.2026): цена такого названия – курс
    /// в основной валюте, без неё стоимость не посчитать. Валюта записана (её выбирают вместе с единицей в «Добавить»),
    /// а напоминание прежде знало только названия без валюты и о цене молчало.
    /// </summary>
    public IReadOnlyList<string> MoneyNamesWithoutPrice(string mainCurrency) => MoneyNotices(mainCurrency).WithoutPrice;

    /// <summary>
    /// ОБА НАПОМИНАНИЯ О ДЕНЬГАХ – ОДНИМ ЗАПРОСОМ (ускорение, 07.10.2026): прежде два соединения и пять чтений после каждого
    /// действия (живые денежные названия дважды, валюты дважды, цены). Валюта и цена – столбцы той же записи
    /// справочника, что и название: берутся тем же соединением объектов со справочником.
    /// Без валюты – название без «Валюты»; без цены – с валютой, не основной, без «Цены». Ошибку не глотает.
    /// </summary>
    public (IReadOnlyList<string> WithoutCurrency, IReadOnlyList<string> WithoutPrice) MoneyNotices(string mainCurrency)
    {
        const string TblObjects = "Объекты";

        var main = TextNorm.Normalize(mainCurrency);
        var withoutCurrency = new List<string>();
        var withoutPrice = new List<string>();
        var seen = new HashSet<string>(StringComparer.CurrentCultureIgnoreCase);
        using var conn = OpenConnection();
        using var cmd = new OleDbCommand(
            $"SELECT c.{Q(PriceCatalog.Owner)}, c.{Q(PriceCatalog.Currency)}, c.{Q(PriceCatalog.Price)} "
                + $"FROM {Q(TblObjects)} o INNER JOIN {Q(PriceCatalog.OwnerTable)} c ON o.[Объект] = c.[ID] "
                // Денежная строка — по всем измерителям (этап 6 «новых измерителей», 02.10.2026): прочие
                // показатели, включая объём, длину и площадь, пусты.
                + $"WHERE o.[Дата выбытия] IS NULL AND o.[Сумма] > 0 AND {Measures.MoneyRowSql("o")}", conn);
        using var r = cmd.ExecuteReader();
        while (r.Read())
        {
            var n = r[0] is null or DBNull ? string.Empty : (r[0].ToString() ?? string.Empty).Trim();
            if (n.Length == 0 || !seen.Add(n))
            {
                continue;
            }

            var currency = CurText(r[1]);
            if (currency.Length == 0)
            {
                withoutCurrency.Add(n);
            }
            else if (r[2] is null or DBNull
                     && !string.Equals(TextNorm.Normalize(currency), main, StringComparison.CurrentCultureIgnoreCase))
            {
                withoutPrice.Add(n);
            }
        }

        return (withoutCurrency, withoutPrice);
    }

    /// <summary>
    /// Пары «ID записи справочника объектов → название». Нужны свойствам названия: метка
    /// денежности живёт в допсправочнике по НАЗВАНИЮ, а свойства раздаются по ID.
    /// </summary>
    private static IEnumerable<(int Ref, string Name)> CatalogObjectNamesByRef(OleDbConnection conn)
    {
        const string CatalogObjects = "Справочник объектов";
        var list = new List<(int, string)>();
        using var cmd = new OleDbCommand($"SELECT [ID], [Название] FROM {Q(CatalogObjects)}", conn);
        using var r = cmd.ExecuteReader();
        while (r.Read())
        {
            if (r[0] is null or DBNull)
            {
                continue;
            }

            var name = r[1] is null or DBNull ? string.Empty : (r[1].ToString() ?? string.Empty).Trim();
            if (name.Length > 0)
            {
                list.Add((Convert.ToInt32(r[0]), name));
            }
        }

        return list;
    }

    /// <summary>
    /// ВСЕ ДЕНЕЖНЫЕ НАЗВАНИЯ — одним чтением: названия с непустой «Валютой» в самом справочнике
    /// объектов (решение пользователя, 05.10.2026; прежде – всякое имя, заведённое в допсправочнике
    /// «Названия», где жила «Валюта»: теперь под «Названием» живут обычные пользовательские поля, и
    /// строка там о деньгах ничего не говорит).
    ///
    /// ОДНИМ, А НЕ ПО ИМЕНИ ЗА РАЗ: набор строится один раз, дальше сравнение идёт в памяти.
    /// Сравнение без оглядки на регистр и пробелы — как и во всём остальном коде.
    /// </summary>
    private HashSet<string> CurrencyNames(OleDbConnection conn)
    {
        try
        {
            return new HashSet<string>(ReadCurrencyByName(conn).Keys, StringComparer.CurrentCultureIgnoreCase);
        }
        catch
        {
            return new HashSet<string>(StringComparer.CurrentCultureIgnoreCase); // столбца нет — валют нет
        }
    }

    /// <summary>
    /// Заведено ли такое название в допсправочнике валют (то есть денежное ли оно по самому
    /// этому факту). Для ОДНОЙ проверки; там, где имён много, читайте набор
    /// <see cref="CurrencyNames"/> один раз и спрашивайте его.
    /// </summary>
    private bool IsCurrencyName(OleDbConnection conn, string name)
    {
        var target = (name ?? string.Empty).Trim();
        return target.Length > 0 && CurrencyNames(conn).Contains(target);
    }

    /// <summary>Ссылка справочника по названию (Название — Memo, сравниваем в памяти). null — нет.</summary>
    private int? FindCatalogRefByName(OleDbConnection conn, OleDbTransaction? tx, string name)
    {
        const string CatalogObjects = "Справочник объектов";
        var target = (name ?? string.Empty).Trim();
        if (target.Length == 0)
        {
            return null;
        }

        // ОТБОР – В БАЗЕ (ускорение, 07.10.2026): прежде читался весь справочник при каждом поиске, а зовут его по названию в
        // циклах. Сравнение Access без учёта регистра (и для кириллицы; «Ё» ≠ «Е», как и ниже) пропускает всё, что
        // пропустило бы прежнее; окончательная сверка – прежняя, в памяти. Memo в условии допустим (не в JOIN/ORDER).
        using var cmd = new OleDbCommand(
            $"SELECT [ID],[Название] FROM {Q(CatalogObjects)} WHERE Trim([Название]) = ?", conn, tx);
        cmd.Parameters.Add("?", OleDbType.VarWChar).Value = target;
        using var r = cmd.ExecuteReader();
        while (r.Read())
        {
            var n = r["Название"] is null or DBNull ? string.Empty : (r["Название"].ToString() ?? string.Empty).Trim();
            if (string.Equals(n, target, StringComparison.CurrentCultureIgnoreCase))
            {
                return Convert.ToInt32(r["ID"]);
            }
        }

        return null;
    }

    /// <summary>
    /// Признаки «Составной»/«Сложный» ОБРАЗЦА — самого свежего ФАКТИЧЕСКОГО объекта субъекта с
    /// этим названием. Нужны там, где плановый объект задаётся НАЗВАНИЕМ (одалживание,
    /// авто-возврат, ручное плановое выбытие): у него нет объекта-источника, а признаки писать
    /// надо — по ним актуализация ищет фактический объект, из которого списывать. Прежде им
    /// жёстко писалось «нет»/«нет», и возврат составного объекта актуализировать было нечем.
    /// Образца нет (объект ещё не заводили) — оба признака «нет», как и было.
    /// <para>
    /// ОБРАЗЕЦ ИЩЕТСЯ ТРЕМЯ ЗАХОДАМИ, от близкого к дальнему: свой субъект фактически → свой
    /// субъект любого разряда → ВСЯ СИСТЕМА. Третий заход появился вместе с правилом единства
    /// одноимённых объектов: свойства принадлежат НАЗВАНИЮ, а не субъекту, и если Система уже
    /// знает, что «Ящик» составной, то плановое выбытие «Ящика» у субъекта, который его пока
    /// не держит, обязано писать «составной» — иначе оно само же нарушит правило и будет
    /// отвергнуто при записи.
    /// </para>
    /// </summary>
    private static (bool Composite, bool Complex)? SampleObjectFlags(
        OleDbConnection conn, OleDbTransaction? tx, int subjectId, int objRef)
    {
        if (objRef <= 0)
        {
            return null;
        }

        // ТОЛЬКО ЭТАЛОН (решение пользователя, 11.09.2026): составность и вещественность названия
        // записаны в «Справочнике объектов» и не меняются. Поиск образца среди объектов снят
        // вместе с чтениями «Составной»/«Сложный» из «Объектов»: объект с этим названием, будь он
        // где угодно, уже вписал свои свойства в эталон. Эталон молчит — образца нет.
        var etalon = ReadTraits(conn, tx, objRef);
        return etalon.Structure != ObjectTraits.Unknown && etalon.Matter != ObjectTraits.Unknown
            ? (etalon.Structure == 2, etalon.Matter == 2)
            : null;
    }

    /// <summary>
    /// ИЗМЕРИТЕЛЬ НАЗВАНИЯ: 0 — количество, 1 — масса, 2 — номинал; null — название базе
    /// неизвестно либо ещё ни разу не воплощалось.
    ///
    /// Измеритель принадлежит названию, а не отдельному объекту: «Песок» весят все и всегда. Он
    /// записан в эталоне («Фт» «Справочника объектов») первым же объектом и не меняется, поэтому
    /// берётся ОТТУДА, без перебора объектов (решение пользователя, 11.09.2026).
    /// </summary>
    public int? MeasureOfObjectName(string name)
    {
        var wanted = (name ?? string.Empty).Trim();
        if (wanted.Length == 0)
        {
            return null;
        }

        try
        {
            using var conn = OpenConnection();
            return FindCatalogRefByName(conn, null, wanted) is int refId
                ? ObjectTraits.MeasureOfFormat(ReadTraits(conn, null, refId).Format)
                : null;
        }
        catch
        {
            // не прочиталось — измеритель неизвестен, окно оставит все три поля открытыми
            return null;
        }
    }

    public int? FindCurrentObjectByName(int subjectId, string name)
    {
        const string TblObjects = "Объекты";
        using var conn = OpenConnection();
        var refId = FindCatalogRefByName(conn, null, name);
        if (refId is null)
        {
            return null;
        }

        using var cmd = new OleDbCommand(
            $"SELECT [ID] FROM {Q(TblObjects)} WHERE [Субъект] = ? AND [Объект] = ? " +
            $"AND [Дата выбытия] IS NULL AND [Плановый] = ? " +
            $"ORDER BY [Дата создания] DESC, [ID] DESC", conn);
        cmd.Parameters.Add("?", OleDbType.Integer).Value = subjectId;
        cmd.Parameters.Add("?", OleDbType.Integer).Value = refId.Value;
        cmd.Parameters.Add("?", OleDbType.Boolean).Value = false;
        using var r = cmd.ExecuteReader();
        return r.Read() ? Convert.ToInt32(r["ID"]) : (int?)null;
    }

    /// <inheritdoc />
    public IReadOnlyList<int> FindCurrentObjectsByName(int subjectId, string name)
    {
        const string TblObjects = "Объекты";
        var ids = new List<int>();

        using var conn = OpenConnection();
        var refId = FindCatalogRefByName(conn, null, name);
        if (refId is null)
        {
            return ids;
        }

        using var cmd = new OleDbCommand(
            $"SELECT [ID] FROM {Q(TblObjects)} WHERE [Субъект] = ? AND [Объект] = ? " +
            $"AND [Дата выбытия] IS NULL AND [Плановый] = ? " +
            $"ORDER BY [Дата создания] DESC, [ID] DESC", conn);
        cmd.Parameters.Add("?", OleDbType.Integer).Value = subjectId;
        cmd.Parameters.Add("?", OleDbType.Integer).Value = refId.Value;
        cmd.Parameters.Add("?", OleDbType.Boolean).Value = false;
        using var r = cmd.ExecuteReader();
        while (r.Read())
        {
            ids.Add(Convert.ToInt32(r["ID"]));
        }

        return ids;
    }

    public void RegisterPlannedDeparture(int subjectId, string objectName, int typeField, decimal magnitude,
        DateTime planDate, string? comment,
        IReadOnlyList<PhaseValueData>? phaseValues = null,
        IReadOnlyList<PhaseValueData>? operationValues = null,
        ObjectTraitValues traits = default, double addedWork = 0d, int? replacesOperationId = null)
    {
        const string TblObjects = "Объекты";
        const string TblOperations = "Операции";
        const string TblPhase = "Фаза";
        const string TblRecords = "Группы";
        const string TblPhaseValues = "Значения фазы";
        const string TblOperationValues = "Значения операции";

        var name = (objectName ?? string.Empty).Trim();
        if (name.Length == 0)
        {
            throw new InvalidOperationException("Не задано название объекта.");
        }

        if (magnitude <= 0m)
        {
            throw new InvalidOperationException(NumericField.GreaterThanZeroMessage);
        }

        var step = "старт";
        using var conn = OpenConnection();
        using var tx = BeginTx(conn);
        try
        {
            if (replacesOperationId is int original)
            {
                step = "отмена исправляемой операции";
                UndoLatestOperationTx(conn, tx, original, 14, subjectId);
            }

            // Запись справочника – в той же транзакции (решение пользователя, 08.10.2026: все записи действия – одной транзакцией;
            // прежде – отдельным соединением до неё, «Jet проверяет ссылочную целостность по зафиксированным данным» – в одной
            // транзакции ссылка на только что заведённую запись принимается, см. тест 179).
            var objRef = CatalogRefTx(conn, tx, name);

            var planned = planDate.AddTicks(-(planDate.Ticks % TimeSpan.TicksPerSecond));
            var now = AppClock.Now;
            now = now.AddTicks(-(now.Ticks % TimeSpan.TicksPerSecond));

            step = "блок/операция";
            var blockId = InsertTx(conn, tx, "Операционные блоки",
                ("Дата регистрации", OleDbType.DBTimeStamp, now),
                ("Действие", OleDbType.Integer, 14));
            var opId = InsertTx(conn, tx, TblOperations,
                ("Блок", OleDbType.Integer, blockId),
                ("Номер операции", OleDbType.Integer, 14),
                ("Создание", OleDbType.Integer, 0),
                ("Плановая", OleDbType.Boolean, true),
                ("Комментарий", OleDbType.LongVarWChar,
                    string.IsNullOrWhiteSpace(comment)
                        ? OperationDefaults.ForService(14, "Плановое выбытие", "[Плановое выбытие]")
                        : comment.Trim()));

            if (operationValues is not null)
            {
                foreach (var ov in operationValues)
                {
                    var val = TextNorm.Normalize(ov.Value);
                    if (val.Length == 0) continue;
                    InsertRowTx(conn, tx, TblOperationValues,
                        ("Операция", OleDbType.Integer, opId),
                        ("Поле", OleDbType.Integer, ov.FieldId),
                        ("Значение", OleDbType.LongVarWChar, val));
                }
            }

            // Приход отрицательного планового объекта (расхода/наличия факта нет).
            step = "фаза-приход";
            var incomePlanId = InsertTx(conn, tx, TblPhase,
                ("Операция", OleDbType.Integer, opId), ("Расход", OleDbType.Boolean, false));

            if (phaseValues is not null)
            {
                foreach (var pv in phaseValues)
                {
                    var val = TextNorm.Normalize(pv.Value);
                    if (val.Length == 0) continue;
                    InsertRowTx(conn, tx, TblPhaseValues,
                        ("Фаза", OleDbType.Integer, incomePlanId),
                        ("Поле", OleDbType.Integer, pv.FieldId),
                        ("Значение", OleDbType.LongVarWChar, val));
                }
            }

            step = "отрицательный плановый объект";
            // ПРИЗНАКИ — ВЫБРАННЫЕ ПОЛЬЗОВАТЕЛЕМ у нового названия (решение пользователя, 11.09.2026),
            // иначе — по эталону: объекта-источника здесь нет (плановое выбытие задано названием), а
            // запись сверит объект с эталоном и отвергнет жёсткие «нет»/«нет» у составного названия.
            var depEtalon = ReadTraits(conn, tx, objRef);
            var depComposite = (traits.Structure != ObjectTraits.Unknown ? traits.Structure : depEtalon.Structure) == 2;
            var depComplex = depComposite
                             || (traits.Matter != ObjectTraits.Unknown ? traits.Matter : depEtalon.Matter) == 2;
            var negId = InsertTx(conn, tx, TblObjects, ObjectFields(Amounts.Single(Measures.ByCode(typeField), -magnitude),
                (WorkTimeRule.Column, OleDbType.Double, Labor.Of(addedWork)),
                ("Субъект", OleDbType.Integer, subjectId),
                ("Объект", OleDbType.Integer, objRef),
                ("Дата создания", OleDbType.DBTimeStamp, planned),
                ("Составной", OleDbType.Boolean, depComposite),
                ("Сложный", OleDbType.Boolean, depComplex),
                (ObjectTraits.Format, OleDbType.Integer, traits.Format),
                ("Плановый", OleDbType.Boolean, true)));
            InsertRowTx(conn, tx, TblRecords,
                ("Фаза", OleDbType.Integer, incomePlanId), ("Объект", OleDbType.Integer, negId));

            // Плановое выбытие — обязательство: при совпадении всех свойств (название, срок,
            // контрагент, знак) авто-соединяется с тёзкой (решение пользователя, 11.09.2026).
            step = "авто-соединение плановых";
            MergePlannedOfBlock(conn, tx, blockId);

            step = "авто-резервирование";
            AutoReserveOfBlock(conn, tx, blockId);

            CommitTx(conn, tx);
        }
        catch (Exception ex)
        {
            try { tx.Rollback(); } catch { /* игнорируем */ }
            throw ex is InvalidOperationException
                ? ex
                : StepError(step, ex);
        }
    }


    /// <summary>
    /// ЧЬЮ ПОЛОВИНУ ЗАПИСИ ПИСАТЬ НЕЛЬЗЯ (0 — обе можно). Это половина ЧУЖОГО субъекта, с
    /// которым синхронизация выключена: его учёт ведётся не у нас, и заводить в нём нечего
    /// (правило «за контрагента не пишет никто»).
    ///
    /// Спрашиваем ОБЕ стороны, а не одну: роли в записи бывают переставлены — возврат
    /// одолженного пишется от лица контрагента, — и своим оказывается то первый, то второй.
    /// Обе чужими быть не могут: одна из сторон всегда хозяин этой базы.
    /// </summary>
    private int MirrorlessSkip(OleDbConnection conn, OleDbTransaction? tx, int first, int second)
    {
        // С 07.09.2026 ЧУЖОЙ — ВСЕГДА БЕЗ ЗЕРКАЛА, синхронизация ни при чём: сделки с
        // синхронизируемым контрагентом согласуются документами, а в учёт каждая сторона
        // пишет только свою половину (решение пользователя, «Протокол обмена документами.md»).
        bool Unsynced(int id) => id != 0 && !IsOwnSubjectTx(conn, tx, id);

        return Unsynced(first) ? first : Unsynced(second) ? second : 0;
    }
    public void ExchangePlanned(int subjectId, int counterpartyId,
        IReadOnlyList<MergePartInput> given, IReadOnlyList<MergePartInput> taken,
        ExchangeSideInput giveSide, ExchangeSideInput takeSide, int operationNumber,
        string? mainCurrency = null, double givenWork = 0d, int? replacesOperationId = null)
    {
        using var conn = OpenConnection();
        using var tx = BeginTx(conn);
        if (replacesOperationId is int original)
        {
            UndoLatestOperationTx(conn, tx, original, operationNumber, subjectId);
        }

        if (IsWorkerTransferTx(conn, tx, counterpartyId, operationNumber, given.Count, taken.Count))
        {
            var written = WriteWorkerTransferTx(conn, tx, given, giveSide, givenWork,
                p => IsMoneyPartTx(conn, tx, p), (parts, block, work) =>
                {
                    var id = ExchangePlannedCore(conn, tx, subjectId, counterpartyId, parts, taken,
                        giveSide, takeSide, operationNumber, mainCurrency, block);
                    if (work > 0d) AddWorkToPlannedGivenTx(conn, tx, id, subjectId, work, Sec(giveSide.RegistrationDate));
                    return (0, id);
                });
            LinkDealReplacementTx(conn, tx, replacesOperationId, written.BlockId);
            ApplyStagedReceivedWorkTx(conn, tx);
            CommitTx(conn, tx);
            return;
        }

        ForbidOwnSwapTx(conn, tx, subjectId, counterpartyId,
            given is { Count: > 0 } && taken is { Count: > 0 } || operationNumber is 13);   // обмен – обе стороны; одностороннее – передача (получение), хоть и с номером 12

        // Числа — ДО записи: плановая пара заменяет отложенный объект такой же с резервом.
        // Величины — по всем измерителям (этап 3, 27.09.2026): у части незаданный показатель — как у объекта.
        (int ObjRef, Amounts A) Taken(MergePartInput p)
        {
            var (objRef, whole) = ReadObjectRefAmounts(conn, tx, p.SourceId);
            return p.WholeObject
                ? (objRef, whole)
                : (objRef, Measures.All.Aggregate(p.Taken, (acc, m) => acc[m] is null ? acc.With(m, whole[m]) : acc));
        }

        var givenNumbers = (given ?? Array.Empty<MergePartInput>()).Select(Taken).ToList();
        var takenNumbers = (taken ?? Array.Empty<MergePartInput>()).Select(Taken).ToList();

        var blockId = ExchangePlannedCore(conn, tx, subjectId, counterpartyId, given, taken, giveSide, takeSide, operationNumber, mainCurrency);

        // «Работа выполнена» плановой передачи – на зарезервированное под неё (решение пользователя, 04.10.2026).
        if (givenWork > 0d)
        {
            AddWorkToPlannedGivenTx(conn, tx, blockId, subjectId, givenWork, Sec(giveSide.RegistrationDate));
        }

        // Цена покупки — как у фактического обмена (см. WritePlannedExchangePrices).
        WritePlannedExchangePrices(conn, tx, counterpartyId, givenNumbers, takenNumbers,
            Sec(takeSide.RegistrationDate), mainCurrency, blockId);
        LinkDealReplacementTx(conn, tx, replacesOperationId, blockId);
        ApplyStagedReceivedWorkTx(conn, tx);   // Рв на полученное – в транзакции сделки (08.10.2026)
        CommitTx(conn, tx);
    }

    /// <returns>ID блока — для ссылки строк «Архива цен», записанных вызывающим после ядра.</returns>
    private int ExchangePlannedCore(OleDbConnection conn, OleDbTransaction tx, int subjectId, int counterpartyId,
        IReadOnlyList<MergePartInput> given, IReadOnlyList<MergePartInput> taken,
        ExchangeSideInput giveSide, ExchangeSideInput takeSide, int operationNumber,
        string? mainCurrency = null, int? existingBlockId = null)
    {
        const string TblObjects = "Объекты";
        const string TblOperations = "Операции";
        const string TblPhase = "Фаза";
        const string TblRecords = "Группы";
        const string TblPhaseValues = "Значения фазы";
        const string TblOperationValues = "Значения операции";

        // Чью половину плановой пары писать нельзя (0 — обе можно). См. MirrorlessSkip.
        var mirrorlessSkip = MirrorlessSkip(conn, tx, subjectId, counterpartyId);

        given ??= Array.Empty<MergePartInput>();
        taken ??= Array.Empty<MergePartInput>();

        if (given.Count < 1 && taken.Count < 1)
        {
            throw new InvalidOperationException("Не выбраны объекты для операции.");
        }

        if (counterpartyId == subjectId)
        {
            throw new InvalidOperationException("Контрагент и субъект не могут быть одним лицом.");
        }

        // Прочитать исходные объекты (given принадлежат S, taken — контрагенту C): в наличии.
        // Владелец нужен для проверки принадлежности, разряд — для авто-удаления (см. ниже).
        //
        // ПЛАНОВЫЙ ОБЪЕКТ ПЕРЕДАВАТЬ МОЖНО (положительный). Он не «перемещается» к контрагенту:
        // такое перемещение стёрло бы само обязательство — плюс просто сменил бы хозяина, а
        // минуса (обязанности отдать) не возникло бы вовсе. Поэтому переданный плановый объект
        // АВТО-УДАЛЯЕТСЯ, а взамен пишется обычная плановая пара «минус у отдающего / плюс у
        // получателя» — то есть всё дальнейшее идёт прежним порядком.
        //
        // ОТРИЦАТЕЛЬНЫЙ плановый (плановое выбытие) передавать по-прежнему НЕЛЬЗЯ: передача
        // обязанности отдать означала бы у получателя плановое ПОСТУПЛЕНИЕ по чужому долгу, а
        // отдельного входа «Получение» в Системе нет — такую операцию некому начать.
        var src = new Dictionary<int, (int Owner, int ObjRef, Amounts A, bool Composite, bool Complex, bool Planned, DateTime Created, int? Counterparty)>();
        var allIds = given.Select(p => p.SourceId).Concat(taken.Select(p => p.SourceId)).ToList();
        if (allIds.Count > 0)
        {
            var idList = string.Join(",", allIds);
            using var cmd = new OleDbCommand(
                $"SELECT [ID],[Субъект],[Объект],[Дата выбытия],{Measures.ColumnsSql()},{ObjectTraits.CompositeOfObjectSql()},{ObjectTraits.ComplexOfObjectSql()},[Плановый],"
                    + $"[Дата создания],[Контрагент] " +
                $"FROM {Q(TblObjects)} WHERE [ID] IN ({idList})", conn, tx);
            using var r = cmd.ExecuteReader();
            while (r.Read())
            {
                if (r["Дата выбытия"] is not (null or DBNull))
                {
                    throw new InvalidOperationException("Один из объектов уже выбыл: операция невозможна.");
                }

                var planned = r["Плановый"] is not (null or DBNull) && Convert.ToBoolean(r["Плановый"]);
                var amounts = Amounts.Read(r);
                var negative = amounts.AnyNegative;

                if (planned && negative)
                {
                    throw new InvalidOperationException(
                        "Отрицательный плановый объект (плановое выбытие) передать нельзя: "
                            + "это обязанность отдать, а не объект.");
                }

                var id = Convert.ToInt32(r["ID"]);
                src[id] = (
                    r["Субъект"] is null or DBNull ? 0 : Convert.ToInt32(r["Субъект"]),
                    r["Объект"] is null or DBNull ? 0 : Convert.ToInt32(r["Объект"]),
                    amounts,
                    r["Составной"] is not (null or DBNull) && Convert.ToBoolean(r["Составной"]),
                    r["Сложный"] is not (null or DBNull) && Convert.ToBoolean(r["Сложный"]),
                    planned,
                    // Срок поступления планового объекта (у фактического — момент появления) и
                    // связь плановой пары: и то и другое переносится в половинки авто-разрезания.
                    r["Дата создания"] is null or DBNull ? default : Convert.ToDateTime(r["Дата создания"]),
                    r["Контрагент"] is null or DBNull ? (int?)null : Convert.ToInt32(r["Контрагент"]));
            }
        }

        foreach (var p in given)
        {
            if (!src.TryGetValue(p.SourceId, out var s) || s.Owner != subjectId)
            {
                throw new InvalidOperationException("Передаётся объект, не принадлежащий текущему субъекту.");
            }
        }

        foreach (var p in taken)
        {
            if (!src.TryGetValue(p.SourceId, out var s) || s.Owner != counterpartyId)
            {
                throw new InvalidOperationException("Получаемый объект принадлежит не контрагенту.");
            }
        }

        // ОДАЛЖИВАНИЕ (13) — ТОЛЬКО ФАКТИЧЕСКОЕ. Одолжить можно лишь то, что есть: у одалживания
        // сразу пишется и плановый возврат, а возвращать несуществующее нечего. Экран это уже
        // запрещает (LockedPlanned = false), но защита нужна и здесь: авто-удаление планового
        // источника ниже номера операции не различает и молча съело бы объект.
        if (operationNumber == 13 && given.Concat(taken).Any(p => src[p.SourceId].Planned))
        {
            throw new InvalidOperationException(
                "Одолжить можно только фактический объект: плановый ещё не поступил.");
        }

        // Ссылки справочника для переименованных объектов заводим ОТДЕЛЬНО (авто-фиксация) — Jet
        // проверяет ссылочную целостность по зафиксированным данным. Обе записи пары (−/+)
        // используют ОДНО название, чтобы совпадать при парной актуализации.
        var nameRef = new Dictionary<int, int>();
        foreach (var p in given.Concat(taken))
        {
            if (string.IsNullOrWhiteSpace(p.NewName))
            {
                nameRef[p.SourceId] = src[p.SourceId].ObjRef;
            }
            else
            {
                // В транзакции сделки (решение пользователя, 08.10.2026: все записи действия – одной транзакцией).
                nameRef[p.SourceId] = CatalogRefTx(conn, tx, p.NewName!.Trim());
            }
        }

        var regDate = giveSide.RegistrationDate.AddTicks(-(giveSide.RegistrationDate.Ticks % TimeSpan.TicksPerSecond));

        var step = "старт";
        var blockId = 0;
        try
        {
            step = "блок/операция";
            // Блок либо создаётся здесь, либо передан извне (одалживание пишет передачу и
            // возврат в ОДИН блок, чтобы в «Текущих операциях» они шли вместе с подсветкой).
            blockId = existingBlockId ?? InsertTx(conn, tx, "Операционные блоки",
                ("Дата регистрации", OleDbType.DBTimeStamp, regDate),
                ("Действие", OleDbType.Integer, operationNumber));
            // АВТО-УДАЛЕНИЕ ПЕРЕДАННОГО ПЛАНОВОГО ОБЪЕКТА. Плановый объект, пущенный в передачу,
            // не переезжает к контрагенту, а исчезает: вместо него пишется обычная плановая пара
            // (см. CreatePair). Удаление оформлено ОТДЕЛЬНОЙ авто-операцией того же блока
            // («Удалить», Создание=1, плановая) — так его видно в истории объекта и в детализации.
            //
            // ЧАСТИЧНАЯ ПЕРЕДАЧА — В ОБЩЕМ ПОРЯДКЕ: объект сперва авто-разрезается на переданную
            // часть и остаток, удаляется только переданная часть, остаток живёт дальше плановым.
            int AutoRemovePlannedSource(MergePartInput p, DateTime срок)
            {
                var s = src[p.SourceId];
                if (!s.Planned)
                {
                    return 0;
                }

                var removeId = p.SourceId;

                // Взятое и остаток — общим расчётом изъятия части (см. PlanWithdrawal).
                var sourceAmounts = s.A;
                var w = PlanWithdrawal(conn, tx, s.ObjRef, sourceAmounts, p.Taken); // взятое по всем измерителям (этап 3 «новых измерителей»)
                var taken = w.Taken;
                var rem = w.Remainder;
                var hasRemainder = w.HasRemainder;

                if (!p.WholeObject && hasRemainder)
                {
                    ForbidPartialComposite(conn, tx, s.ObjRef, s.Composite, sourceAmounts, taken);
                    step = "авто-разрезание планового объекта";

                    // Массы может не хватить обеим половинам хотя бы на 0,0001 — тогда сперва
                    // служебное «Изменить» обнуляет массу (общий приём, см. изъятие частей).
                    var splitSourceId = removeId;

                    // ИЗМЕРИТЕЛЬ ЧИТАЕМ ДО ОБНУЛЕНИЯ МАССЫ: после него у весового объекта
                    // массы уже нет, и он ошибочно сошёл бы за штучный (номер 4 вместо 3).
                    var splitNum = SplitOpNumber(IsPieceObjectTx(conn, tx, splitSourceId));

                    // ВЕСА ДЛЯ ДЕЛЕНИЯ ТРУДА ЗАПОМИНАЕМ ДО ОБНУЛЕНИЯ: после него у весового
                    // объекта делить было бы не по чему, и весь труд достался бы одной половине.
                    var wTaken = taken.WorkWeight;
                    var wRem = rem.WorkWeight;

                    if (TooSmallToSplit(sourceAmounts) is { Count: > 0 } tiny)
                    {
                        splitSourceId = AutoZeroMass(conn, tx, blockId, splitSourceId, срок, true, tiny);
                        taken = ZeroOut(taken, tiny);
                        rem = ZeroOut(rem, tiny);
                    }

                    var splitOpId = InsertTx(conn, tx, TblOperations,
                        ("Блок", OleDbType.Integer, blockId),
                        ("Номер операции", OleDbType.Integer, splitNum),
                        ("Создание", OleDbType.Integer, 1),
                        ("Плановая", OleDbType.Boolean, true),
                        ("Комментарий", OleDbType.LongVarWChar,
                            OperationDefaults.ForService(splitNum, "Разделение при изъятии", SplitOpFallback(splitNum))));

                    var splitExpense = InsertTx(conn, tx, TblPhase,
                        ("Операция", OleDbType.Integer, splitOpId), ("Расход", OleDbType.Boolean, true));
                    InsertRowTx(conn, tx, TblRecords,
                        ("Фаза", OleDbType.Integer, splitExpense), ("Объект", OleDbType.Integer, splitSourceId));
                    SetDeparted(conn, tx, TblObjects, splitSourceId, срок);

                    var splitIncome = InsertTx(conn, tx, TblPhase,
                        ("Операция", OleDbType.Integer, splitOpId), ("Расход", OleDbType.Boolean, false));

                    // ОБЕ ПОЛОВИНКИ — ТОЧНЫЕ КОПИИ ИСХОДНОГО, различаются только величиной.
                    // «Дата создания» планового объекта — его СРОК ПОСТУПЛЕНИЯ, а не момент
                    // появления записи: подставив сюда время передачи, мы отодвинули бы срок
                    // остатка (передача не раньше поступления, значит срок всегда бы уезжал
                    // вперёд). «Контрагент» — связь плановой пары, по которой остаток находит
                    // свою половину при актуализации; потеряв её, остаток осиротел бы.
                    var срокПоступления = s.Created == default ? срок : s.Created;

                    // ТРУД ДЕЛИТСЯ ВМЕСТЕ С ОБЪЕКТОМ (правило «б»): передаваемая половина
                    // уносит свою долю (у получателя она всё равно обнулится — правило «в»),
                    // а ОСТАЮЩАЯСЯ У ВЛАДЕЛЬЦА обязана сохранить свою.
                    var apWork = SplitWork(ReadLabor(conn, tx, splitSourceId), new[] { wTaken, wRem });

                    removeId = InsertTx(conn, tx, TblObjects, ObjectFields(taken,
                        ("Субъект", OleDbType.Integer, s.Owner),
                        ("Объект", OleDbType.Integer, s.ObjRef),
                        ("Дата создания", OleDbType.DBTimeStamp, срокПоступления),
                        (WorkTimeRule.Column, OleDbType.Double, apWork[0]),
                        ("Составной", OleDbType.Boolean, s.Composite),
                        ("Сложный", OleDbType.Boolean, s.Complex),
                        ("Плановый", OleDbType.Boolean, true),
                        ("Контрагент", OleDbType.Integer, s.Counterparty)));
                    InsertRowTx(conn, tx, TblRecords,
                        ("Фаза", OleDbType.Integer, splitIncome), ("Объект", OleDbType.Integer, removeId));

                    var remId = InsertTx(conn, tx, TblObjects, ObjectFields(rem,
                        ("Субъект", OleDbType.Integer, s.Owner),
                        ("Объект", OleDbType.Integer, s.ObjRef),
                        ("Дата создания", OleDbType.DBTimeStamp, срокПоступления),
                        (WorkTimeRule.Column, OleDbType.Double, apWork[1]),
                        ("Составной", OleDbType.Boolean, s.Composite),
                        ("Сложный", OleDbType.Boolean, s.Complex),
                        ("Плановый", OleDbType.Boolean, true),
                        ("Контрагент", OleDbType.Integer, s.Counterparty)));
                    InsertRowTx(conn, tx, TblRecords,
                        ("Фаза", OleDbType.Integer, splitIncome), ("Объект", OleDbType.Integer, remId));

                    // Партии плановой кучи: взятые — под передаваемую часть, прочие — под остаток.
                    TakeLots(conn, tx, splitSourceId, removeId, remId, срок);

                    // Резерв (он бывает и у планового объекта) остаётся у остатка, основание
                    // делится по нему — решение пользователя, 12.09.2026.
                    MoveReserveToRemainder(conn, tx, blockId, splitSourceId, remId, срок);
                }

                step = "авто-удаление планового объекта";
                var delOpId = InsertTx(conn, tx, TblOperations,
                    ("Блок", OleDbType.Integer, blockId),
                    ("Номер операции", OleDbType.Integer, 14),
                    ("Создание", OleDbType.Integer, 1),
                    ("Плановая", OleDbType.Boolean, true),
                    ("Комментарий", OleDbType.LongVarWChar,
                        OperationDefaults.ForService(14, "Удаление планового объекта при передаче",
                            "[Плановый объект передан]")));

                var delExpense = InsertTx(conn, tx, TblPhase,
                    ("Операция", OleDbType.Integer, delOpId), ("Расход", OleDbType.Boolean, true));
                InsertRowTx(conn, tx, TblRecords,
                    ("Фаза", OleDbType.Integer, delExpense), ("Объект", OleDbType.Integer, removeId));
                SetDeparted(conn, tx, TblObjects, removeId, срок);

                // ОТДАННЫЙ ПЛАН ПЕРЕДАЁТ ТРУД ПОЛУЧЕННОМУ, КАК ФАКТ (решение пользователя, 18.10.2026; прежде уходил с удалённым
                // планом): в обмене – CarryGivenWorkOfBlock по этой отметке, своему – получатель берёт его целиком (CreatePair).
                MemoryOf(tx).GivenPlanned[removeId] = s.Owner;
                return removeId;
            }

            // Пара «минус у отдающего / плюс у получателя» на срок = времени операции стороны.
            void CreatePair(int giverId, int receiverId, MergePartInput p, DateTime срок, int incomeId, int removedPlan)
            {
                var s = src[p.SourceId];
                var objRef = nameRef[p.SourceId];

                // Величина пары — общим расчётом (см. PlannedPairAmounts): плюс у получателя, минус у
                // отдающего; количество — только у штучного (по формату эталона; решение пользователя,
                // 26.09.2026).
                var pos = PlannedPairAmounts(conn, tx, objRef, s.A,
                    p.Taken); // взятое по всем измерителям (этап 3 «новых измерителей»)
                var neg = pos.Negate();

                // ПЛАНОВАЯ ПАРА ТРУДА НЕ НЕСЁТ: труд отданной вещи переходит на полученное в обмен (RedirectReservedLaborOfBlock),
                // своему – при актуализации; у минус-плана отдающего труда нет – это обязательство отдать (18.10.2026).
                // ⚠️ ПОЛОВИНА ЧУЖОГО БЕЗ СИНХРОНИЗАЦИИ НЕ ПИШЕТСЯ (см. MirrorlessSkip): его
                // учёт ведётся не у нас. Плановая пара тогда становится одиночкой — нашим
                // обязательством отдать либо нашим ожиданием получить, — и это верно: вторая
                // половина живёт в чужой голове, а не в нашей базе.
                if (giverId != mirrorlessSkip)
                {
                    var negId = InsertTx(conn, tx, TblObjects, ObjectFields(neg,
                        ("Субъект", OleDbType.Integer, giverId),
                        ("Объект", OleDbType.Integer, objRef),
                        ("Дата создания", OleDbType.DBTimeStamp, срок),
                        ("Составной", OleDbType.Boolean, s.Composite),
                        ("Сложный", OleDbType.Boolean, s.Complex),
                        ("Плановый", OleDbType.Boolean, true),
                        ("Контрагент", OleDbType.Integer, receiverId)));
                    InsertRowTx(conn, tx, TblRecords,
                        ("Фаза", OleDbType.Integer, incomeId), ("Объект", OleDbType.Integer, negId));

                    // РЕЗЕРВ ПОД ОБЯЗАТЕЛЬСТВО ОТДАТЬ (решение пользователя, 12.09.2026).
                    // Обещанная ВЕЩЬ становится РЕЗЕРВОМ, обязательство — её ОСНОВАНИЕМ, и
                    // ссылаются они друг на друга (см. ObjectReserve). При плановой передаче вещь
                    // остаётся у владельца, но ссылка в живущий объект не вписывается: вещь
                    // заменяется такой же авто-изменением, а при передаче ЧАСТИ — делится
                    // авто-разрезанием, и отложена лишь обещанная часть.
                    //
                    // Плановый источник резервировать нечего: он тут же авто-удаляется (см.
                    // AutoRemovePlannedSource) — обещание заменяет его собой. Уже
                    // зарезервированную вещь не трогаем, и обязательство остаётся без связи
                    // (п. 6а ТЗ). Вещь берём только у того, кто её отдаёт: во второй половине
                    // пары (получение) объект принадлежит контрагенту.
                    if (ReserveEnabled && !s.Planned && s.Owner == giverId)
                    {
                        var reserveId = ReserveObjectForGround(conn, tx, blockId, p.SourceId, regDate,
                            p.WholeObject, p.Taken);
                        if (reserveId != ObjectReserve.Free)
                        {
                            LinkReserve(conn, tx, reserveId, negId);
                        }
                    }
                }

                // СВОИ ПРИРАВНЕНЫ К СЕБЕ САМОМУ (решение пользователя, 18.10.2026): отданный своему ПЛАН (он удалён выше) передаёт
                // получателю Пв и Ов целиком. Отданный факт – при актуализации (ActualizeNegativePlan, ActualizeObjectsEdited).
                var ownLabor = removedPlan > 0 && IsOwnSubjectTx(conn, tx, giverId) && IsOwnSubjectTx(conn, tx, receiverId)
                    ? ReadLabor(conn, tx, removedPlan) : Labor.Zero;

                if (receiverId != mirrorlessSkip)
                {
                    var posId = InsertTx(conn, tx, TblObjects, ObjectFields(pos,
                        ("Субъект", OleDbType.Integer, receiverId),
                        ("Объект", OleDbType.Integer, objRef),
                        ("Дата создания", OleDbType.DBTimeStamp, срок),
                        (WorkTimeRule.Column, OleDbType.Double, ownLabor),
                        ("Составной", OleDbType.Boolean, s.Composite),
                        ("Сложный", OleDbType.Boolean, s.Complex),
                        ("Плановый", OleDbType.Boolean, true),
                        ("Контрагент", OleDbType.Integer, giverId)));
                    InsertRowTx(conn, tx, TblRecords,
                        ("Фаза", OleDbType.Integer, incomeId), ("Объект", OleDbType.Integer, posId));
                }
            }

            // ОДНА сторона = ОДНА операция в ОБЩЕМ блоке (объединение по блоку, а не по операции).
            // Своя операция → свои даты/комментарий/свойства и своя приходная фаза с парами.
            // ОПЕРАЦИЯ ОДНА — ПЕРЕДАЧА-ПОЛУЧЕНИЕ (см. OperationVerbs.Transfer), и у плановой
            // пары тоже: имя ей даёт сторона смотрящего, а не записанный номер.
            void WriteSideOp(int giverId, int receiverId, IReadOnlyList<MergePartInput> parts, ExchangeSideInput side)
            {
                if (parts.Count == 0)
                {
                    return;
                }

                var срок = side.OperationTime.AddTicks(-(side.OperationTime.Ticks % TimeSpan.TicksPerSecond));
                var opId = InsertTx(conn, tx, TblOperations,
                    ("Блок", OleDbType.Integer, blockId),
                    ("Номер операции", OleDbType.Integer, AL.Services.OperationVerbs.Transfer),
                    ("Создание", OleDbType.Integer, 0),
                    ("Плановая", OleDbType.Boolean, true),
                    ("Выбранные объекты", OleDbType.LongVarWChar, SerializeSelectedParts(parts)),
                    ("Комментарий", OleDbType.LongVarWChar, UserComment(side.Comment)));

                foreach (var ov in side.OperationValues)
                {
                    var val = TextNorm.Normalize(ov.Value);
                    if (val.Length == 0) continue;
                    InsertRowTx(conn, tx, TblOperationValues,
                        ("Операция", OleDbType.Integer, opId),
                        ("Поле", OleDbType.Integer, ov.FieldId),
                        ("Значение", OleDbType.LongVarWChar, val));
                }

                // Фаза нужна и без исходных свойств: в окне исправления их можно заполнить.
                {
                    var expenseId = InsertTx(conn, tx, TblPhase,
                        ("Операция", OleDbType.Integer, opId), ("Расход", OleDbType.Boolean, true));
                    foreach (var pv in side.ExpensePhaseValues)
                    {
                        var val = TextNorm.Normalize(pv.Value);
                        if (val.Length == 0) continue;
                        InsertRowTx(conn, tx, TblPhaseValues,
                            ("Фаза", OleDbType.Integer, expenseId),
                            ("Поле", OleDbType.Integer, pv.FieldId),
                            ("Значение", OleDbType.LongVarWChar, val));
                    }
                }

                var incomeId = InsertTx(conn, tx, TblPhase,
                    ("Операция", OleDbType.Integer, opId), ("Расход", OleDbType.Boolean, false));
                foreach (var pv in side.IncomePhaseValues)
                {
                    var val = TextNorm.Normalize(pv.Value);
                    if (val.Length == 0) continue;
                    InsertRowTx(conn, tx, TblPhaseValues,
                        ("Фаза", OleDbType.Integer, incomeId),
                        ("Поле", OleDbType.Integer, pv.FieldId),
                        ("Значение", OleDbType.LongVarWChar, val));
                }

                foreach (var p in parts)
                {
                    // Сначала убираем плановый источник (если он плановый), затем пишем пару:
                    // порядок важен для истории — сперва объект исчез, потом появилось обязательство.
                    var removedPlan = AutoRemovePlannedSource(p, срок);
                    CreatePair(giverId, receiverId, p, срок, incomeId, removedPlan);
                }
            }

            step = "операция отдачи (S→C)";
            WriteSideOp(subjectId, counterpartyId, given, giveSide);

            step = "операция получения (C→S)";
            WriteSideOp(counterpartyId, subjectId, taken, takeSide);

            // Половины пары — обязательства: при совпадении всех свойств авто-соединяются.
            step = "авто-соединение плановых";
            MergePlannedOfBlock(conn, tx, blockId);

            step = "авто-резервирование";
            AutoReserveOfBlock(conn, tx, blockId);
        }
        catch (Exception ex)
        {
            try { tx.Rollback(); } catch { /* игнорируем */ }
            throw ex is InvalidOperationException
                ? ex
                : StepError(step, ex);
        }

        return blockId;
    }

    public void ExchangePlannedByNames(int subjectId, int counterpartyId,
        IReadOnlyList<PlannedExchangeItem> give, IReadOnlyList<PlannedExchangeItem> take,
        ExchangeSideInput giveSide, ExchangeSideInput takeSide, int operationNumber, int creation = 0,
        string? mainCurrency = null, double givenWork = 0d, int? replacesOperationId = null)
    {
        using var conn = OpenConnection();
        using var tx = BeginTx(conn);
        if (replacesOperationId is int original)
        {
            UndoLatestOperationTx(conn, tx, original, operationNumber, subjectId);
        }

        if (IsWorkerTransferTx(conn, tx, counterpartyId, operationNumber, give.Count, take.Count))
        {
            var written = WriteWorkerTransferTx(conn, tx, give, giveSide, givenWork,
                p => p.Measure.IsMoney, (parts, block, work) =>
                {
                    var id = ExchangePlannedByNamesCore(conn, tx, subjectId, counterpartyId, parts, take,
                        giveSide, takeSide, operationNumber, creation, block);
                    if (work > 0d) AddWorkToPlannedGivenTx(conn, tx, id, subjectId, work, Sec(giveSide.RegistrationDate));
                    return (0, id);
                });
            LinkDealReplacementTx(conn, tx, replacesOperationId, written.BlockId);
            ApplyStagedReceivedWorkTx(conn, tx);
            CommitTx(conn, tx);
            return;
        }

        ForbidOwnSwapTx(conn, tx, subjectId, counterpartyId,
            give is { Count: > 0 } && take is { Count: > 0 } || operationNumber is 13);   // обмен – обе стороны; одностороннее – передача (получение), хоть и с номером 12
        var blockId = ExchangePlannedByNamesCore(conn, tx, subjectId, counterpartyId, give, take, giveSide, takeSide, operationNumber, creation);

        // «Работа выполнена» плановой передачи по названиям – на вещь, авто-зарезервированную под обязательство
        // (решение пользователя, 04.10.2026); нет такой – отказ, ничего не записано.
        if (givenWork > 0d)
        {
            AddWorkToPlannedGivenTx(conn, tx, blockId, subjectId, givenWork, Sec(giveSide.RegistrationDate));
        }

        // Цена покупки — как у фактического обмена (см. WritePlannedExchangePrices). Названия
        // в справочнике уже заведены самой записью.
        List<(int ObjRef, Amounts A)> Numbers(IReadOnlyList<PlannedExchangeItem>? items)
            => (items ?? Array.Empty<PlannedExchangeItem>())
                .Select(it => (FindCatalogRefByName(conn, tx, it.Name) ?? 0, it.Amounts))
                .ToList();

        WritePlannedExchangePrices(conn, tx, counterpartyId, Numbers(give), Numbers(take),
            Sec(takeSide.RegistrationDate), mainCurrency, blockId);
        LinkDealReplacementTx(conn, tx, replacesOperationId, blockId);
        ApplyStagedReceivedWorkTx(conn, tx);   // Рв на полученное – в транзакции сделки (08.10.2026)
        CommitTx(conn, tx);
    }

    /// <returns>ID блока — для ссылки строк «Архива цен», записанных вызывающим после ядра.</returns>
    private int ExchangePlannedByNamesCore(OleDbConnection conn, OleDbTransaction tx, int subjectId, int counterpartyId,
        IReadOnlyList<PlannedExchangeItem> give, IReadOnlyList<PlannedExchangeItem> take,
        ExchangeSideInput giveSide, ExchangeSideInput takeSide, int operationNumber, int creation = 0,
        int? existingBlockId = null)
    {
        const string TblObjects = "Объекты";
        const string TblOperations = "Операции";
        const string TblPhase = "Фаза";
        const string TblRecords = "Группы";
        const string TblPhaseValues = "Значения фазы";
        const string TblOperationValues = "Значения операции";

        give ??= Array.Empty<PlannedExchangeItem>();
        take ??= Array.Empty<PlannedExchangeItem>();

        if (give.Count < 1 && take.Count < 1)
        {
            throw new InvalidOperationException("Не заданы объекты для обмена.");
        }

        if (counterpartyId == subjectId)
        {
            throw new InvalidOperationException("Контрагент и субъект не могут быть одним лицом.");
        }

        foreach (var it in give.Concat(take))
        {
            if (string.IsNullOrWhiteSpace(it.Name))
            {
                throw new InvalidOperationException("Не задано название объекта.");
            }

            if (it.Magnitude <= 0m)
            {
                throw new InvalidOperationException(NumericField.GreaterThanZeroMessage);
            }
        }

        // Ссылки справочника заводим ОТДЕЛЬНО и СРАЗУ (авто-фиксация) — Jet проверяет ссылочную
        // целостность по зафиксированным данным (см. RegisterPlannedDeparture). Кэшируем по имени.
        var refByName = new Dictionary<string, int>(StringComparer.CurrentCultureIgnoreCase);
        foreach (var it in give.Concat(take))
        {
            var name = it.Name.Trim();
            if (refByName.ContainsKey(name))
            {
                continue;
            }

            // В транзакции сделки (решение пользователя, 08.10.2026: все записи действия – одной транзакцией).
            refByName[name] = CatalogRefTx(conn, tx, name);
        }

        var regDate = giveSide.RegistrationDate.AddTicks(-(giveSide.RegistrationDate.Ticks % TimeSpan.TicksPerSecond));

        // Чью половину пары писать нельзя (0 — обе можно). Роли здесь бывают переставлены:
        // возврат одолженного пишется от лица контрагента (см. MirrorlessSkip).
        var mirrorlessSkip = MirrorlessSkip(conn, tx, subjectId, counterpartyId);

        var step = "старт";
        var blockId = 0;
        try
        {
            step = "блок";
            // Блок либо создаётся здесь, либо передан извне (одалживание пишет передачу и
            // возврат в ОДИН блок, чтобы в «Текущих операциях» они шли вместе с подсветкой).
            blockId = existingBlockId ?? InsertTx(conn, tx, "Операционные блоки",
                ("Дата регистрации", OleDbType.DBTimeStamp, regDate),
                ("Действие", OleDbType.Integer, operationNumber));

            void CreatePair(int giverId, int receiverId, PlannedExchangeItem it, DateTime срок, int incomeId)
            {
                var objRef = refByName[it.Name.Trim()];

                // ПРИЗНАКИ БЕРЁМ У ОБРАЗЦА — фактического объекта ОТДАЮЩЕГО с этим названием:
                // объект задан названием, источника у него нет, а обеим половинам пары надо
                // писать одно и то же устройство. Прежде им жёстко писалось «нет»/«нет», и
                // возврат (или выбытие) СОСТАВНОГО объекта потом нечем было актуализировать:
                // фактический объект для списания ищется в том числе по совпадению признаков.
                // У отдающего образца может не быть (обычный случай для стороны «получить»:
                // объект ожидается ОТ контрагента, и в нашей базе его вещей нет) — тогда
                // SampleObjectFlags сам смотрит ШИРЕ: сначала у отдающего, затем по всей
                // Системе. Отдельного захода к получателю больше не нужно: общесистемный
                // заход накрывает и его. Именно «нет образца», а не «образец простой»: у
                // простого оба признака «нет», и подменять их чужими нельзя.
                var (pairComposite, pairComplex) =
                    SampleObjectFlags(conn, tx, giverId, objRef) ?? (false, false);

                // Плановая пара труда не несёт — то же правило «в», что и у пары по объектам:
                // обещают вещь, а не вложенный в неё труд.
                // ПОЛОВИНА ОТДАЮЩЕГО — ТОЛЬКО ЕСЛИ ОН НАШ. У чужого субъекта обязательство
                // живёт в его базе, и его половина не пишется вовсе (MirrorlessSkip).
                if (giverId != mirrorlessSkip)
                {
                    var negId = InsertTx(conn, tx, TblObjects, ObjectFields(it.Amounts.Negate(),
                        ("Субъект", OleDbType.Integer, giverId),
                        ("Объект", OleDbType.Integer, objRef),
                        ("Дата создания", OleDbType.DBTimeStamp, срок),
                        ("Составной", OleDbType.Boolean, pairComposite),
                        ("Сложный", OleDbType.Boolean, pairComplex),
                        ("Плановый", OleDbType.Boolean, true),
                        ("Контрагент", OleDbType.Integer, receiverId)));
                    InsertRowTx(conn, tx, TblRecords,
                        ("Фаза", OleDbType.Integer, incomeId), ("Объект", OleDbType.Integer, negId));
                }

                // ПОЛОВИНА ПОЛУЧАТЕЛЯ — ТОЖЕ ТОЛЬКО ЕСЛИ ОН НАШ (тест «Одалживание на двух базах»,
                // 19.09.2026). Обычно получатель — мы, но при «Взять в долг» роли переставлены:
                // вернуть предстоим мы, получает контрагент, и у чужого его ожидание возврата
                // писалось в НАШУ базу – объект Ивана в базе Петра.
                if (receiverId == mirrorlessSkip)
                {
                    return;
                }

                var posId = InsertTx(conn, tx, TblObjects, ObjectFields(it.Amounts,
                    ("Субъект", OleDbType.Integer, receiverId),
                    ("Объект", OleDbType.Integer, objRef),
                    ("Дата создания", OleDbType.DBTimeStamp, срок),
                    ("Составной", OleDbType.Boolean, pairComposite),
                    ("Сложный", OleDbType.Boolean, pairComplex),
                    ("Плановый", OleDbType.Boolean, true),
                    ("Контрагент", OleDbType.Integer, giverId)));
                InsertRowTx(conn, tx, TblRecords,
                    ("Фаза", OleDbType.Integer, incomeId), ("Объект", OleDbType.Integer, posId));
            }

            // ОДНА сторона = ОДНА операция в ОБЩЕМ блоке (объединение по блоку, а не по операции).
            void WriteSideOp(int giverId, int receiverId, IReadOnlyList<PlannedExchangeItem> items, ExchangeSideInput side)
            {
                if (items.Count == 0)
                {
                    return;
                }

                var срок = side.OperationTime.AddTicks(-(side.OperationTime.Ticks % TimeSpan.TicksPerSecond));
                // Комментарий: обычно — введённый пользователем (Одолжить). Для СЛУЖЕБНОГО
                // авто-возврата (операция 21, Создание=1) пользователь ничего не вводит, поэтому при
                // пустом комментарии берём СЛУЖЕБНОЕ умолчание «Авто-возврат» (настраивается в
                // «Умолчания → Служебные операции»), с запасным текстом.
                object commentValue = operationNumber == 21 && string.IsNullOrWhiteSpace(side.Comment)
                    ? OperationDefaults.ForService(21, "Авто-возврат", "[Авто. Возврат одолженных объектов]")
                    : UserComment(side.Comment);

                // ВСЯКАЯ СДЕЛКА ЗАПИСЫВАЕТСЯ ПЕРЕДАЧЕЙ-ПОЛУЧЕНИЕМ (11): и обмен (12), и одалживание
                // (13), и возврат (21) — своей операции у них нет, это действия блока (см.
                // OperationVerbs.Transfer и «Действие» блока выше). Прежде 12 и 13 проходили сюда как
                // есть и в «Операциях» плановая сделка по названиям значилась «Обменять»/«Дать в долг»
                // (решение пользователя, 26.09.2026). Номер на входе остаётся ПРИЗНАКОМ НАМЕРЕНИЯ:
                // по 21 берётся служебное умолчание комментария «Авто-возврат».
                var written = AL.Services.OperationVerbs.IsDeal(operationNumber) || operationNumber == 21
                    ? AL.Services.OperationVerbs.Transfer
                    : operationNumber;

                var opId = InsertTx(conn, tx, TblOperations,
                    ("Блок", OleDbType.Integer, blockId),
                    ("Номер операции", OleDbType.Integer, written),
                    ("Создание", OleDbType.Integer, creation),
                    ("Плановая", OleDbType.Boolean, true),
                    ("Комментарий", OleDbType.LongVarWChar, commentValue));

                foreach (var ov in side.OperationValues)
                {
                    var val = TextNorm.Normalize(ov.Value);
                    if (val.Length == 0) continue;
                    InsertRowTx(conn, tx, TblOperationValues,
                        ("Операция", OleDbType.Integer, opId),
                        ("Поле", OleDbType.Integer, ov.FieldId),
                        ("Значение", OleDbType.LongVarWChar, val));
                }

                // Фаза нужна и без исходных свойств: в окне исправления их можно заполнить.
                {
                    var expenseId = InsertTx(conn, tx, TblPhase,
                        ("Операция", OleDbType.Integer, opId), ("Расход", OleDbType.Boolean, true));
                    foreach (var pv in side.ExpensePhaseValues)
                    {
                        var val = TextNorm.Normalize(pv.Value);
                        if (val.Length == 0) continue;
                        InsertRowTx(conn, tx, TblPhaseValues,
                            ("Фаза", OleDbType.Integer, expenseId),
                            ("Поле", OleDbType.Integer, pv.FieldId),
                            ("Значение", OleDbType.LongVarWChar, val));
                    }
                }

                var incomeId = InsertTx(conn, tx, TblPhase,
                    ("Операция", OleDbType.Integer, opId), ("Расход", OleDbType.Boolean, false));
                foreach (var pv in side.IncomePhaseValues)
                {
                    var val = TextNorm.Normalize(pv.Value);
                    if (val.Length == 0) continue;
                    InsertRowTx(conn, tx, TblPhaseValues,
                        ("Фаза", OleDbType.Integer, incomeId),
                        ("Поле", OleDbType.Integer, pv.FieldId),
                        ("Значение", OleDbType.LongVarWChar, val));
                }

                foreach (var it in items)
                {
                    CreatePair(giverId, receiverId, it, срок, incomeId);
                }
            }

            step = "операция отдачи (S→C)";
            WriteSideOp(subjectId, counterpartyId, give, giveSide);

            step = "операция получения (C→S)";
            WriteSideOp(counterpartyId, subjectId, take, takeSide);

            // Половины пары — обязательства: при совпадении всех свойств авто-соединяются.
            step = "авто-соединение плановых";
            MergePlannedOfBlock(conn, tx, blockId);

            step = "авто-резервирование";
            AutoReserveOfBlock(conn, tx, blockId);
        }
        catch (Exception ex)
        {
            try { tx.Rollback(); } catch { /* игнорируем */ }
            throw ex is InvalidOperationException
                ? ex
                : StepError(step, ex);
        }

        return blockId;
    }

    public void ModifyNegativePlan(int oldObjectId, string newName, DateTime newPlanDate, string? comment,
        decimal? newMagnitude = null,
        IReadOnlyList<PhaseValueData>? phaseValues = null,
        IReadOnlyList<PhaseValueData>? operationValues = null,
        int? newCounterpartyId = null, string? newCounterpartyName = null, int? replacesOperationId = null,
        int? initiatorSubjectId = null)
    {
        const string TblObjects = "Объекты";
        const string TblOperations = "Операции";
        const string TblPhase = "Фаза";
        const string TblRecords = "Группы";
        const string TblPhaseValues = "Значения фазы";
        const string TblOperationValues = "Значения операции";

        var name = (newName ?? string.Empty).Trim();
        if (name.Length == 0)
        {
            throw new InvalidOperationException("Не задано название объекта.");
        }

        using var conn = OpenConnection();
        using var tx = BeginTx(conn);
        if (replacesOperationId is int original)
        {
            UndoLatestOperationTx(conn, tx, original, 9, initiatorSubjectId);
        }

        // Прочитать старый отрицательный плановый объект.
        int subj;
        Amounts amounts;
        int? contra;
        bool composite, complex, planned;
        using (var cmd = new OleDbCommand(
            $"SELECT [Субъект],{Measures.ColumnsSql()},{ObjectTraits.CompositeOfObjectSql()},{ObjectTraits.ComplexOfObjectSql()},[Плановый],[Дата выбытия],[Контрагент] " +
            $"FROM {Q(TblObjects)} WHERE [ID] = ?", conn, tx))
        {
            cmd.Parameters.Add("?", OleDbType.Integer).Value = oldObjectId;
            using var r = cmd.ExecuteReader();
            if (!r.Read())
            {
                throw new InvalidOperationException("Плановый объект не найден.");
            }

            if (r["Дата выбытия"] is not (null or DBNull))
            {
                throw new InvalidOperationException("Объект выбыл: операции с ним невозможны.");
            }

            subj = r["Субъект"] is null or DBNull ? 0 : Convert.ToInt32(r["Субъект"]);
            amounts = Amounts.Read(r);
            composite = r["Составной"] is not (null or DBNull) && Convert.ToBoolean(r["Составной"]);
            complex = r["Сложный"] is not (null or DBNull) && Convert.ToBoolean(r["Сложный"]);
            planned = r["Плановый"] is not (null or DBNull) && Convert.ToBoolean(r["Плановый"]);
            contra = ToIntOrNull(r["Контрагент"]);
        }

        if (!planned)
        {
            throw new InvalidOperationException("Это фактический объект.");
        }

        int typeField;
        decimal magnitude;
        if (Measures.All.FirstOrDefault(m => amounts.Value(m) < 0m) is { } negMeasure)
        {
            // Определяющее поле — первый отрицательный показатель в порядке перечня (этап 3, 27.09.2026).
            typeField = negMeasure.Code;
            magnitude = -amounts.Value(negMeasure);
        }
        else
        {
            throw new InvalidOperationException("Это не плановое выбытие (величина не отрицательна).");
        }

        // ВЕЛИЧИНУ МОЖНО СМЕНИТЬ («Изменить» открывает у минус-объекта его числовое поле).
        // Тип при этом не меняется: измеритель принадлежит объекту, а не правке.
        if (newMagnitude is { } m && m > 0m)
        {
            magnitude = typeField == 0 ? decimal.Round(m, 0, MidpointRounding.AwayFromZero) : m;
        }

        var planDate = newPlanDate.AddTicks(-(newPlanDate.Ticks % TimeSpan.TicksPerSecond));
        var now = AppClock.Now;
        now = now.AddTicks(-(now.Ticks % TimeSpan.TicksPerSecond));

        var step = "старт";
        try
        {
            // Ссылка справочника нового названия – в той же транзакции (решение пользователя, 08.10.2026; прежде – отдельным
            // соединением до неё, и отказ оставлял название).
            step = "справочник";
            var newRef = CatalogRefTx(conn, tx, name);
            if (!string.IsNullOrWhiteSpace(newCounterpartyName))
                contra = SubjectRefTx(conn, tx, newCounterpartyName.Trim());
            else if (newCounterpartyId is int selected)
                contra = selected == 0 ? null : selected;

            step = "блок/операция";
            var blockId = InsertTx(conn, tx, "Операционные блоки",
                ("Дата регистрации", OleDbType.DBTimeStamp, now),
                ("Действие", OleDbType.Integer, 9));
            var opId = InsertTx(conn, tx, TblOperations,
                ("Блок", OleDbType.Integer, blockId),
                ("Номер операции", OleDbType.Integer, 9),
                ("Создание", OleDbType.Integer, 0),
                ("Плановая", OleDbType.Boolean, true),
                ("Комментарий", OleDbType.LongVarWChar,
                    string.IsNullOrWhiteSpace(comment)
                        ? OperationDefaults.ForService(9, "Изменение планового выбытия",
                            "[Плановое выбытие изменено]")
                        : comment.Trim()));

            if (operationValues is not null)
            {
                foreach (var ov in operationValues)
                {
                    var val = TextNorm.Normalize(ov.Value);
                    if (val.Length == 0) continue;
                    InsertRowTx(conn, tx, TblOperationValues,
                        ("Операция", OleDbType.Integer, opId),
                        ("Поле", OleDbType.Integer, ov.FieldId),
                        ("Значение", OleDbType.LongVarWChar, val));
                }
            }

            // Расход: старый отрицательный плановый объект выбывает «сейчас».
            step = "фаза-расход (старый)";
            var expenseId = InsertTx(conn, tx, TblPhase,
                ("Операция", OleDbType.Integer, opId), ("Расход", OleDbType.Boolean, true));
            InsertRowTx(conn, tx, TblRecords,
                ("Фаза", OleDbType.Integer, expenseId), ("Объект", OleDbType.Integer, oldObjectId));
            SetDeparted(conn, tx, TblObjects, oldObjectId, now);

            // Приход: новый отрицательный плановый объект (новое название/срок, та же величина/тип).
            step = "фаза-приход (новый)";
            var incomeId = InsertTx(conn, tx, TblPhase,
                ("Операция", OleDbType.Integer, opId), ("Расход", OleDbType.Boolean, false));

            if (phaseValues is not null)
            {
                foreach (var pv in phaseValues)
                {
                    var val = TextNorm.Normalize(pv.Value);
                    if (val.Length == 0) continue;
                    InsertRowTx(conn, tx, TblPhaseValues,
                        ("Фаза", OleDbType.Integer, incomeId),
                        ("Поле", OleDbType.Integer, pv.FieldId),
                        ("Значение", OleDbType.LongVarWChar, val));
                }
            }

            var newId = InsertTx(conn, tx, TblObjects, ObjectFields(Amounts.Single(Measures.ByCode(typeField), -magnitude),
                (WorkTimeRule.Column, OleDbType.Double, ReadLabor(conn, tx, oldObjectId)),
                ("Субъект", OleDbType.Integer, subj),
                ("Объект", OleDbType.Integer, newRef),
                ("Дата создания", OleDbType.DBTimeStamp, planDate),
                ("Составной", OleDbType.Boolean, composite),
                ("Сложный", OleDbType.Boolean, complex),
                ("Плановый", OleDbType.Boolean, true),
                // «КОНТРАГЕНТ» ПЕРЕНОСИТСЯ. Без него правка планового выбытия молча ПЕРЕСТАВАЛА
                // быть обязательством: половина пары у контрагента оставалась сиротой, а его
                // актуализация создавала объект из ничего (пара не находилась ни по блоку, ни
                // по связи «Контрагент»).
                ("Контрагент", OleDbType.Integer, contra)));
            InsertRowTx(conn, tx, TblRecords,
                ("Фаза", OleDbType.Integer, incomeId), ("Объект", OleDbType.Integer, newId));

            // Правленое выбытие — снова обязательство: при совпадении всех свойств авто-соединяется
            // с тёзкой (решение пользователя, 11.09.2026).
            step = "авто-соединение плановых";
            MergePlannedOfBlock(conn, tx, blockId);

            step = "авто-резервирование";
            AutoReserveOfBlock(conn, tx, blockId);

            CommitTx(conn, tx);
        }
        catch (Exception ex)
        {
            try { tx.Rollback(); } catch { /* игнорируем */ }
            throw ex is InvalidOperationException ? ex : StepError(step, ex);
        }
    }

    public void CancelNegativePlan(int negObjectId, decimal cancelMagnitude, string? comment,
        IReadOnlyList<PhaseValueData>? phaseValues = null,
        IReadOnlyList<PhaseValueData>? operationValues = null, int? replacesOperationId = null,
        int? initiatorSubjectId = null)
    {
        const string TblObjects = "Объекты";
        const string TblOperations = "Операции";
        const string TblPhase = "Фаза";
        const string TblRecords = "Группы";
        const string TblPhaseValues = "Значения фазы";
        const string TblOperationValues = "Значения операции";

        if (cancelMagnitude <= 0m)
        {
            throw new InvalidOperationException(NumericField.GreaterThanZeroMessage);
        }

        using var conn = OpenConnection();
        using var tx = BeginTx(conn);
        if (replacesOperationId is int original)
        {
            UndoLatestOperationTx(conn, tx, original, 14, initiatorSubjectId);
        }

        // Прочитать старый отрицательный плановый объект (то же название/срок/тип/ссылка сохраняются).
        int subj, objRef;
        DateTime planDate;
        Amounts amounts;
        bool composite, complex, planned;
        int? contra;
        using (var cmd = new OleDbCommand(
            $"SELECT [Субъект],[Объект],[Дата создания],{Measures.ColumnsSql()},{ObjectTraits.CompositeOfObjectSql()},{ObjectTraits.ComplexOfObjectSql()},[Плановый],[Дата выбытия],[Контрагент] " +
            $"FROM {Q(TblObjects)} WHERE [ID] = ?", conn, tx))
        {
            cmd.Parameters.Add("?", OleDbType.Integer).Value = negObjectId;
            using var r = cmd.ExecuteReader();
            if (!r.Read())
            {
                throw new InvalidOperationException("Плановый объект не найден.");
            }

            if (r["Дата выбытия"] is not (null or DBNull))
            {
                throw new InvalidOperationException("Объект уже выбыл – его нельзя отменить.");
            }

            subj = r["Субъект"] is null or DBNull ? 0 : Convert.ToInt32(r["Субъект"]);
            objRef = r["Объект"] is null or DBNull ? 0 : Convert.ToInt32(r["Объект"]);
            planDate = r["Дата создания"] is null or DBNull ? AppClock.Now : Convert.ToDateTime(r["Дата создания"]);
            amounts = Amounts.Read(r);
            composite = r["Составной"] is not (null or DBNull) && Convert.ToBoolean(r["Составной"]);
            complex = r["Сложный"] is not (null or DBNull) && Convert.ToBoolean(r["Сложный"]);
            planned = r["Плановый"] is not (null or DBNull) && Convert.ToBoolean(r["Плановый"]);

            // КОНТРАГЕНТ переносится в остаток отменяемого планового выбытия: без него
            // половина плановой пары у контрагента осталась бы сиротой (см. раунд 101).
            contra = ToIntOrNull(r["Контрагент"]);
        }

        if (!planned)
        {
            throw new InvalidOperationException("Это фактический объект.");
        }

        int typeField;
        decimal magnitude;
        if (Measures.All.FirstOrDefault(m => amounts.Value(m) < 0m) is { } negMeasure)
        {
            // Определяющее поле — первый отрицательный показатель в порядке перечня (этап 3, 27.09.2026).
            typeField = negMeasure.Code;
            magnitude = -amounts.Value(negMeasure);
        }
        else
        {
            throw new InvalidOperationException("Это не плановое выбытие (величина не отрицательна).");
        }

        // Отменяем не больше, чем есть; остаток — снова минус-объект на тот же срок.
        var cancel = cancelMagnitude > magnitude ? magnitude : cancelMagnitude;
        var remaining = magnitude - cancel;
        var planDateSec = planDate.AddTicks(-(planDate.Ticks % TimeSpan.TicksPerSecond));

        var step = "старт";
        try
        {
            var now = AppClock.Now;
            now = now.AddTicks(-(now.Ticks % TimeSpan.TicksPerSecond));

            step = "блок/операция";
            var blockId = InsertTx(conn, tx, "Операционные блоки",
                ("Дата регистрации", OleDbType.DBTimeStamp, now),
                ("Действие", OleDbType.Integer, 14));
            var opId = InsertTx(conn, tx, TblOperations,
                ("Блок", OleDbType.Integer, blockId),
                ("Номер операции", OleDbType.Integer, 14),
                ("Создание", OleDbType.Integer, 0),
                ("Плановая", OleDbType.Boolean, true),
                ("Комментарий", OleDbType.LongVarWChar,
                    string.IsNullOrWhiteSpace(comment)
                        ? OperationDefaults.ForService(14, "Отмена планового выбытия",
                            "[Отмена планового выбытия]")
                        : comment.Trim()));

            if (operationValues is not null)
            {
                foreach (var ov in operationValues)
                {
                    var val = TextNorm.Normalize(ov.Value);
                    if (val.Length == 0) continue;
                    InsertRowTx(conn, tx, TblOperationValues,
                        ("Операция", OleDbType.Integer, opId),
                        ("Поле", OleDbType.Integer, ov.FieldId),
                        ("Значение", OleDbType.LongVarWChar, val));
                }
            }

            // Расход: старый отрицательный плановый объект выбывает «сейчас».
            step = "фаза-расход (старый)";
            var expenseId = InsertTx(conn, tx, TblPhase,
                ("Операция", OleDbType.Integer, opId), ("Расход", OleDbType.Boolean, true));
            InsertRowTx(conn, tx, TblRecords,
                ("Фаза", OleDbType.Integer, expenseId), ("Объект", OleDbType.Integer, negObjectId));
            SetDeparted(conn, tx, TblObjects, negObjectId, now);

            // Приход нового минус-объекта только если отменяется не всё выбытие.
            var remainingGroundId = 0;
            if (remaining > 0m)
            {
                step = "фаза-приход (остаток)";
                var incomeId = InsertTx(conn, tx, TblPhase,
                    ("Операция", OleDbType.Integer, opId), ("Расход", OleDbType.Boolean, false));

                if (phaseValues is not null)
                {
                    foreach (var pv in phaseValues)
                    {
                        var val = TextNorm.Normalize(pv.Value);
                        if (val.Length == 0) continue;
                        InsertRowTx(conn, tx, TblPhaseValues,
                            ("Фаза", OleDbType.Integer, incomeId),
                            ("Поле", OleDbType.Integer, pv.FieldId),
                            ("Значение", OleDbType.LongVarWChar, val));
                    }
                }

                var newId = remainingGroundId = InsertTx(conn, tx, TblObjects, ObjectFields(Amounts.Single(Measures.ByCode(typeField), -remaining),
                    (WorkTimeRule.Column, OleDbType.Double, SplitWork(ReadLabor(conn, tx, negObjectId), new[] { (double)cancel, (double)remaining })[1]),
                    ("Субъект", OleDbType.Integer, subj),
                    ("Объект", OleDbType.Integer, objRef),
                    ("Дата создания", OleDbType.DBTimeStamp, planDateSec),
                    ("Составной", OleDbType.Boolean, composite),
                    ("Сложный", OleDbType.Boolean, complex),
                    ("Плановый", OleDbType.Boolean, true),
                    // «КОНТРАГЕНТ» ПЕРЕНОСИТСЯ: отменили часть обязательства — остаток
                    // обязательством и остаётся. Без этого он выпадал из пары, и актуализация
                    // у контрагента создавала объект из ничего.
                    ("Контрагент", OleDbType.Integer, contra)));
                InsertRowTx(conn, tx, TblRecords,
                    ("Фаза", OleDbType.Integer, incomeId), ("Объект", OleDbType.Integer, newId));
            }

            // РЕЗЕРВ ПРИ ОТМЕНЕ ВЫБЫТИЯ (решение пользователя, 12.09.2026, п. 10 ТЗ). Отменили
            // часть — резерв продолжается с остатком основания; отменили всё — основания больше
            // нет, и отложенная под него вещь освобождается авто-изменением в этом же блоке.
            step = "резерв при отмене выбытия";
            if (remainingGroundId != 0)
            {
                RepointReserve(conn, tx, negObjectId, remainingGroundId);
            }
            else
            {
                ReleasePartnerReserve(conn, tx, blockId, negObjectId, now);
            }

            // Остаток выбытия — обязательство: при совпадении всех свойств авто-соединяется с
            // тёзкой (решение пользователя, 11.09.2026).
            step = "авто-соединение плановых";
            MergePlannedOfBlock(conn, tx, blockId);

            step = "авто-резервирование";
            AutoReserveOfBlock(conn, tx, blockId);

            CommitTx(conn, tx);
        }
        catch (Exception ex)
        {
            try { tx.Rollback(); } catch { /* игнорируем */ }
            throw ex is InvalidOperationException ? ex : StepError(step, ex);
        }
    }

    public IReadOnlyList<MergeObjectInfo> GetObjectsInfo(IReadOnlyList<int> ids)
    {
        const string TblObjects = "Объекты";
        const string CatalogObjects = "Справочник объектов";

        var result = new List<MergeObjectInfo>();
        if (ids is null || ids.Count == 0)
        {
            return result;
        }

        var idList = string.Join(",", ids);
        using var conn = OpenConnection();

        // Поля справочника (без ID) — для показа названий и характеристик объектов.
        // «Цена» — служебное поле справочника (задаётся только там), в свойства объекта для
        // окон операций не отдаём. См. PriceCatalog.
        var catalogCols = GetColumnNames(CatalogObjects)
            .Where(c => !string.Equals(c, "ID", StringComparison.OrdinalIgnoreCase)
                        && !string.Equals(c, PriceCatalog.Price, StringComparison.OrdinalIgnoreCase)
                        // «Валюта» — служебное поле справочника (05.10.2026), в операциях её нет.
                        && !PriceCatalog.IsCurrency(c))
            .ToList();

        // Каталог: ref → (колонка → значение). Из той же записи — составность и вещественность
        // названия (эталон, снятие чтений из «Объектов»): отдельного обращения к базе не нужно.
        var catalog = new Dictionary<int, Dictionary<string, string>>();
        var traits = new Dictionary<int, (bool Composite, bool Complex, bool IsAbstract)>();
        // Только названия запрошенных объектов (07.10.2026): прежде читался весь справочник ради нескольких записей.
        using (var cmd = new OleDbCommand(
            $"SELECT * FROM {Q(CatalogObjects)} WHERE [ID] IN (SELECT [Объект] FROM {Q(TblObjects)} WHERE [ID] IN ({idList}))",
            conn))
        using (var r = cmd.ExecuteReader())
        {
            while (r.Read())
            {
                var cid = Convert.ToInt32(r["ID"]);
                var map = new Dictionary<string, string>();
                foreach (var c in catalogCols)
                {
                    map[c] = r[c] is null or DBNull ? string.Empty : r[c].ToString() ?? string.Empty;
                }

                catalog[cid] = map;
                var (composite, complex) = TraitFlagsOfRecord(r);
                traits[cid] = (composite, complex, ObjectTraits.IsAbstract(TraitValue(r[ObjectTraits.Format])));
            }
        }

        using (var cmd = new OleDbCommand(
            $"SELECT [ID], [Объект], [Дата выбытия], {Measures.ColumnsSql()}, " +
            $"[Плановый], [Дата создания], [Субъект], [Контрагент], {Labor.ColumnsSql()}, " +
            $"{Q(ObjectReserve.Column)} " +
            $"FROM {Q(TblObjects)} WHERE [ID] IN ({idList})", conn))
        using (var r = cmd.ExecuteReader())
        {
            while (r.Read())
            {
                var id = Convert.ToInt32(r["ID"]);
                var objRef = r["Объект"] is null or DBNull ? 0 : Convert.ToInt32(r["Объект"]);
                var fields = catalog.TryGetValue(objRef, out var m) ? m : new Dictionary<string, string>();
                var name = fields.TryGetValue("Название", out var nm) ? nm : string.Empty;

                var flags = traits.TryGetValue(objRef, out var tf) ? tf : default;
                // Величины по всем измерителям (этап 3, 27.09.2026); тройка — из них же.
                var values = Amounts.Read(r);
                result.Add(new MergeObjectInfo(
                    id,
                    name,
                    fields,
                    values.Qty,
                    values.Mass,
                    values.Sum,
                    flags.Composite,
                    flags.Complex,
                    r["Дата выбытия"] is null or DBNull,
                    r["Плановый"] is not (null or DBNull) && Convert.ToBoolean(r["Плановый"]),
                    r["Дата создания"] is null or DBNull ? null : Convert.ToDateTime(r["Дата создания"]),
                    r["Субъект"] is null or DBNull ? 0 : Convert.ToInt32(r["Субъект"]),
                    r["Контрагент"] is null or DBNull ? 0 : Convert.ToInt32(r["Контрагент"]),
                    r[WorkTimeRule.Column] is null or DBNull ? null : Convert.ToDouble(r[WorkTimeRule.Column]),
                    ObjectReserve.KeyOf(r[ObjectReserve.Column]),
                    values,
                    Labor.Read(r)) { IsAbstract = flags.IsAbstract });
            }
        }

        return result;
    }

    // ⚠️ MergeObjects (соединение ЦЕЛЫХ объектов) УДАЛЁН, 255 строк: его вытеснил
    // MergeObjectParts — тот же самый учёт, но с отделяемыми частями, и окно «Соединить»
    // зовёт только его. Две дороги к одному результату расходятся при первой же правке.

    public int MergeObjectParts(IReadOnlyList<MergePartInput> parts, DateTime registrationDate, DateTime operationTime,
        string newName, IReadOnlyDictionary<string, object?> newCatalogValues, string? comment,
        IReadOnlyList<PhaseValueData> expensePhaseValues, IReadOnlyList<PhaseValueData> incomePhaseValues,
        IReadOnlyList<PhaseValueData> operationValues, bool mix = false, decimal? newSum = null,
        int? newQty = null, double? newMass = null, IReadOnlyCollection<string>? createdNames = null,
        double addedWork = 0d, Amounts? newValues = null, int? replacesOperationId = null,
        int? initiatorSubjectId = null)
    {
        const string TblObjects = "Объекты";
        const string TblOperations = "Операции";
        const string TblPhase = "Фаза";
        const string TblRecords = "Группы";
        const string TblPhaseValues = "Значения фазы";
        const string TblOperationValues = "Значения операции";
        const string CatalogObjects = "Справочник объектов";

        // И «Сплавить», и «Соединить» требуют не менее двух объектов
        // (расплавка одного объекта убрана).
        const int minParts = 2;
        if (parts is null || parts.Count < minParts)
        {
            throw new InvalidOperationException(mix
                ? "Для сплавления нужно выбрать не менее двух объектов."
                : "Для сборки нужно выбрать не менее двух объектов.");
        }

        var name = TextNorm.Normalize(newName);
        if (name.Length == 0)
        {
            throw new InvalidOperationException("Не задано название нового объекта.");
        }

        var regDate = registrationDate.AddTicks(-(registrationDate.Ticks % TimeSpan.TicksPerSecond));
        var opTime = operationTime.AddTicks(-(operationTime.Ticks % TimeSpan.TicksPerSecond));
        var isPlanned = opTime > regDate;
        var step = "старт";
        int blockId;

        using var conn = OpenConnection();
        using var tx = BeginTx(conn);
        try
        {
            if (replacesOperationId is int original)
            {
                step = "отмена исправляемой операции";
                UndoLatestOperationTx(conn, tx, original, mix ? 6 : 2, initiatorSubjectId);
            }

            // Прочитать исходные объекты (все сразу — до вставок).
            step = "чтение объектов";
            var src = new Dictionary<int, (int Subj, int ObjRef, Amounts A, bool Composite, bool Complex)>();
            var subj = 0;
            var idList = string.Join(",", parts.Select(p => p.SourceId));
            using (var cmd = new OleDbCommand(
                $"SELECT [ID], [Субъект], [Объект], [Дата выбытия], {Measures.ColumnsSql()}, {ObjectTraits.CompositeOfObjectSql()}, {ObjectTraits.ComplexOfObjectSql()}, [Плановый] " +
                $"FROM {Q(TblObjects)} WHERE [ID] IN ({idList})", conn, tx))
            using (var r = cmd.ExecuteReader())
            {
                while (r.Read())
                {
                    if (r["Дата выбытия"] is not (null or DBNull))
                    {
                        throw new InvalidOperationException("Один из выбранных объектов уже выбыл. Операция невозможна.");
                    }

                    var id = Convert.ToInt32(r["ID"]);
                    subj = r["Субъект"] is null or DBNull ? subj : Convert.ToInt32(r["Субъект"]);

                    // РАЗРЯД НАСЛЕДУЕТСЯ: операция над ПЛАНОВЫМ объектом сама плановая, и всё,
                    // что она порождает, — тоже плановое (мешать план и факт на одном экране
                    // не дают, но проверка «хоть один» надёжнее).
                    isPlanned = isPlanned
                        || (r["Плановый"] is not (null or DBNull) && Convert.ToBoolean(r["Плановый"]));

                    src[id] = (
                        r["Субъект"] is null or DBNull ? 0 : Convert.ToInt32(r["Субъект"]),
                        r["Объект"] is null or DBNull ? 0 : Convert.ToInt32(r["Объект"]),
                        Amounts.Read(r),
                        r["Составной"] is not (null or DBNull) && Convert.ToBoolean(r["Составной"]),
                        r["Сложный"] is not (null or DBNull) && Convert.ToBoolean(r["Сложный"]));
                }
            }

            if (src.Count != parts.Count)
            {
                throw new InvalidOperationException("Некоторые из выбранных объектов не обнаружены. Обновите таблицу "
                    + "и повторите.");
            }

            // РАСКЛАДКА ЧАСТЕЙ — ДО ВСЯКОЙ ЗАПИСИ: сколько от какого объекта берётся и сколько
            // остаётся. Считается ровно то же, что раньше считалось по ходу разрезания, но
            // раньше него: ЦЕНА пишется ПЕРВОЙ (см. ниже), а вывести её без величин взятых
            // частей нельзя.
            var taken = new List<TakenPart>();
            foreach (var p in parts)
            {
                var s = src[p.SourceId];

                // Взятые значения (в пределах исходных); остаток = исходное − взятое (см. PlanWithdrawal).
                var sourceAmounts = s.A;
                var w = PlanWithdrawal(conn, tx, s.ObjRef, sourceAmounts, p.Taken);
                var takenAmounts = w.Taken;
                var rem = w.Remainder;

                // Целый объект (либо взятый без остатка) идёт в соединение как есть — резать
                // нечего, и в соединении участвуют его собственные величины.
                var split = !p.WholeObject && w.HasRemainder;
                if (split)
                {
                    ForbidPartialComposite(conn, tx, s.ObjRef, s.Composite, sourceAmounts, takenAmounts);
                }

                // Массы может не хватить, чтобы обеим половинам досталось хотя бы 0,0001
                // (наименьшая хранимая доля): тогда её обнуляет служебное «Изменить», и
                // делится уже нуль. Решается это здесь же — от массы зависит и цена.
                var zeroMass = split ? TooSmallToSplit(sourceAmounts) : Array.Empty<Measure>();
                if (zeroMass.Count > 0)
                {
                    takenAmounts = ZeroOut(takenAmounts, zeroMass);
                    rem = ZeroOut(rem, zeroMass);
                }

                taken.Add(new TakenPart(p.SourceId, split, split ? takenAmounts : sourceAmounts, rem, zeroMass));
            }

            // ВЕСОВОЙ РЕЗУЛЬТАТ ИЗ ОБЪЕКТОВ БЕЗ МАССЫ (решение пользователя, 13.09.2026; общее для
            // «Собрать» и «Сплавить»): штучные добавляют массу, значит итог обязан превышать массу
            // весовых исходных. Запрет — до всякой записи; окно проверяет то же самое.
            // ВЕЛИЧИНЫ БУДУЩЕГО ОБЪЕКТА ПО ВСЕМ ИЗМЕРИТЕЛЯМ (этап 3, 27.09.2026). Заданы окном
            // (newValues) — берутся как есть; незаданные сопутствующие показатели — суммы взятых
            // частей (как прежде масса), количество — умолчание операции, номинал — сумма частей.
            // Без newValues — прежние newQty/newMass/newSum. Сумма правится в окне операции:
            // стоимость результата не обязана равняться сумме исходных.
            var totals = taken.Aggregate(Amounts.Empty, (acc, t) => acc.Plus(t.Taken));
            var totalMass = totals.Mass ?? 0d;
            var totalSum = totals.Sum ?? 0m;
            var requestedSum = newValues is { } nv0 ? nv0[Measures.Sum] : newSum;
            var resultSum = requestedSum is null
                ? totalSum
                : decimal.Round(Math.Max(0m, requestedSum.Value), 2, MidpointRounding.AwayFromZero);
            // ПЕРЕГРУЗКА С «ПУСТО» (int?, double?): у перегрузки без «пусто» нуль значит «показателя
            // нет», и заданное окном количество 0 (весовой итог «Собрать») превращалось в 1 —
            // итог выходил штучным с массой, а запрет «итог больше весовых исходных» молчал
            // (тест 1 пользователя, «в базе»; найдено 27.09.2026 при этапе 3).
            var resultAmounts = newValues ?? Amounts.Of((int?)(newQty ?? (mix ? 0 : 1)), (double?)(newMass ?? totalMass), (decimal?)resultSum);
            if (resultAmounts[Measures.Qty] is null)
            {
                resultAmounts = resultAmounts.With(Measures.Qty, mix ? 0 : 1);
            }

            resultAmounts = resultAmounts.With(Measures.Sum, resultSum);
            foreach (var m in Measures.Conserved)
            {
                if (resultAmounts[m] is null && totals[m] is not null)
                {
                    resultAmounts = resultAmounts.With(m, totals[m]);
                }
            }

            // НЕСОВМЕСТИМЫЙ ИТОГ (решение пользователя, 01.10.2026; страховка – окно проверяет то же):
            // объём, длина и площадь между собой не переводятся. Исходный годится, если измеритель
            // итога у него есть либо у его собственного измерителя («Фт» эталона) есть с ним прямая пара.
            // Измеритель итога – по заданному окном (newValues), до дополнения сопутствующими суммами частей.
            if (MeasureConversion.ResultMeasure(newValues ?? resultAmounts) is { } resultMeasure)
            {
                foreach (var p in parts)
                {
                    var s = src[p.SourceId];
                    if (MeasureOfObjectTx(conn, tx, s.ObjRef, s.A) is { } own && !MeasureConversion.Joins(own, s.A, resultMeasure))
                    {
                        throw new InvalidOperationException(
                            MeasureConversion.JoinMessage(ReadCatalogName(conn, tx, s.ObjRef), own, resultMeasure));
                    }
                }
            }

            // ВЕСОВОЙ РЕЗУЛЬТАТ ИЗ ОБЪЕКТОВ БЕЗ МАССЫ (решение пользователя, 13.09.2026; общее для
            // «Собрать» и «Сплавить»): штучные добавляют массу, значит итог обязан превышать массу
            // весовых исходных. Запрет — до всякой записи; окно проверяет то же самое. То же —
            // для всякого сохраняющего измерителя итога (объём, длина, площадь): исходные без
            // него добавляют величину, итог обязан превышать сумму исходных с ним.
            if (resultAmounts.Value(Measures.Qty) == 0m)
            {
                foreach (var cm in Measures.Conserved)
                {
                    // НУЛЕВАЯ ВЕЛИЧИНА — ИЗМЕРИТЕЛЯ У ИТОГА НЕТ (окна операций пишут нули прочим
                    // сохраняющим показателям нештучного итога, этап 3, 27.09.2026): проверять нечего.
                    // Прежде нуль шёл в проверку, и объёмный итог из объёмных отвергался по массе.
                    if (resultAmounts[cm] is not { } resultValue || cm.Units(resultValue) == 0L)
                    {
                        continue;
                    }

                    var without = taken.Where(t => cm.Units(src[t.SourceId].A[cm]) == 0).ToList();
                    var withMeasure = taken.Aggregate(0m, (acc, t) => acc + t.Taken.Value(cm));

                    // ИЗМЕРИТЕЛЬ ЕСТЬ У ВСЕХ ИСХОДНЫХ – итог равен сумме взятого (решение пользователя, 05.10.2026; окно
                    // проверяет то же самое).
                    if (without.Count == 0)
                    {
                        if (cm.Units(resultValue) != cm.Units(withMeasure))
                        {
                            throw new InvalidOperationException(
                                $"«{cm.Field}» на выходе должна равняться сумме взятых частей: "
                                + $"{withMeasure.ToString("0.####", System.Globalization.CultureInfo.CurrentCulture)}.");
                        }

                        continue;
                    }

                    if (cm.Units(resultValue) <= cm.Units(withMeasure))
                    {
                        // Тот же текст, что в окне: строки — порядок частей (он же порядок строк «Было»).
                        var rows = parts
                            .Select((p, i) => (p.SourceId, No: i + 1))
                            .Where(x => cm.Units(src[x.SourceId].A[cm]) > 0)
                            .Select(x => x.No.ToString(System.Globalization.CultureInfo.CurrentCulture));
                        throw new InvalidOperationException(
                            (cm == Measures.Mass
                                ? "Масса на выходе должна превышать массу исходных весовых объектов: "
                                : $"«{cm.Field}» на выходе должна превышать «{cm.Field}» исходных объектов с этим измерителем: ")
                            + $"величина {withMeasure.ToString("0.####", System.Globalization.CultureInfo.CurrentCulture)}, "
                            + $"строка {string.Join(", ", rows)}.");
                    }

                    // ИТОГ ПО КОЭФФИЦИЕНТАМ (решения пользователя, 12.10.2026): у исходных без измерителя есть коэффициенты –
                    // итог равен величине по ним, если коэффициент этим действием не переписывается.
                    GuardFactorResultTx(conn, tx, cm, resultValue, withMeasure, newName,
                        without.Select(t => (t.SourceId, src[t.SourceId].ObjRef, src[t.SourceId].A, t.Taken)).ToList(),
                        pairsAllowed: src.Values.Select(s => s.ObjRef).Distinct().Count() == 1);   // пары – только у одноимённых (22.10.2026)
                }
            }

            // Вес штуки («К↔М» её названия) здесь НЕ пишется: записать ли новый коэффициент,
            // спрашивает пользователя окно операции (решение пользователя, 13.09.2026).

            // Результат слияния ВСЕГДА «Сложный» = true: и «Сплавить», и «Собрать» дают
            // объект, составленный из нескольких (по требованию — «Собрать» тоже всегда
            // сложный, независимо от того, был ли сложным кто-то из исходных).
            var anyComplex = true;

            // Ссылка на справочник для нового объекта: по названию — существующая, иначе создаём.
            step = "справочник";
            int objRef;
            var catalogCreated = false;
            using (var cmd = new OleDbCommand(
                $"SELECT [ID] FROM {Q(CatalogObjects)} WHERE [Название] = ?", conn, tx))
            {
                cmd.Parameters.Add("?", OleDbType.VarWChar).Value = name;
                var v = cmd.ExecuteScalar();
                if (v is not (null or DBNull))
                {
                    objRef = Convert.ToInt32(v);
                }
                else
                {
                    catalogCreated = true;
                    var cols = new List<string> { "Название" };
                    var vals = new List<object?> { name };
                    foreach (var kv in newCatalogValues)
                    {
                        if (string.Equals(kv.Key, "Название", StringComparison.OrdinalIgnoreCase))
                        {
                            continue;
                        }

                        cols.Add(kv.Key);
                        vals.Add(kv.Value is string s ? TextNorm.Normalize(s) : kv.Value);
                    }

                    var colList = string.Join(", ", cols.Select(Q));
                    var ph = string.Join(", ", cols.Select(_ => "?"));
                    using var ins = new OleDbCommand(
                        $"INSERT INTO {Q(CatalogObjects)} ({colList}) VALUES ({ph})", conn, tx);
                    for (var i = 0; i < cols.Count; i++)
                    {
                        ins.Parameters.Add("?", OleDbType.LongVarWChar).Value = vals[i] ?? DBNull.Value;
                    }

                    ins.ExecuteNonQuery();
                    using var idCmd = new OleDbCommand("SELECT @@IDENTITY", conn, tx);
                    objRef = Convert.ToInt32(idCmd.ExecuteScalar());
                }
            }

            // Блок операции: все операции ниже (разрезания, соединение, авто-соединение) —
            // одного блока; главная операция, запущенная пользователем: «Собрать» (Номер 2)
            // либо «Сплавить» (Номер 6). ПРЕЖДЕ ЦЕНЫ: строка «Архива цен» ссылается на блок
            // (решение пользователя, 13.09.2026), а сам блок от цены не зависит ничем.
            var mainOp = mix ? 6 : 2;
            step = "блок";
            blockId = InsertTx(conn, tx, "Операционные блоки",
                ("Дата регистрации", OleDbType.DBTimeStamp, regDate),
                ("Действие", OleDbType.Integer, mainOp));

            // ЦЕНА — ПЕРВОЙ ЗАПИСЬЮ ОПЕРАЦИИ: остальные записи блока должны соответствовать
            // ей, а не наоборот. «Собрать» и «Сплавить» считаются одинаково — стоимость взятых
            // частей на измеритель выхода, — а разными их делает сам измеритель: у собранного
            // это количество (штуки), у сплавленного — масса, отчего и выходит средняя цена.
            step = "цена";
            // Величины — по всем измерителям (этап 6 «новых измерителей», 02.10.2026): тройка теряла
            // объём, длину и площадь, и объёмный итог оставался без цены.
            var priceInputs = new List<(int ObjRef, Amounts A)>();
            foreach (var t in taken)
            {
                priceInputs.Add((src[t.SourceId].ObjRef, t.Taken.ZerosToNull()));
            }

            var priceOutputs = new[]
            {
                (objRef, IsNewCatalogName(name, catalogCreated, createdNames), resultAmounts.ZerosToNull())
            };
            if (ReadPriceInfo(conn, tx, priceInputs.Select(x => x.ObjRef).Append(objRef).ToList()) is { } priceInfo)
            {
                WriteOperationPrices(conn, tx, priceInfo, priceInputs, priceOutputs,
                    inheritPrice: false, regDate, blockId);
            }

            // (а) Разрезать объекты с указанной частью; собрать «эффективные» объекты для соединения.
            var effective = new List<(int Id, double Mass, decimal Sum, bool Complex)>();
            foreach (var t in taken)
            {
                var s = src[t.SourceId];

                if (!t.Split)
                {
                    // Целый объект участвует в соединении как есть.
                    effective.Add((t.SourceId, s.A.Mass ?? 0d, s.A.Sum ?? 0m, s.Complex));
                    continue;
                }

                // Операция «Разрезать» (Номер 3): исходный объект → «взятая часть» + «остаток».
                var splitSourceId = t.SourceId;

                // ИЗМЕРИТЕЛЬ ЧИТАЕМ ДО ОБНУЛЕНИЯ МАССЫ: после него у весового объекта
                // массы уже нет, и он ошибочно сошёл бы за штучный (номер 4 вместо 3).
                var splitNum = SplitOpNumber(IsPieceObjectTx(conn, tx, splitSourceId));

                if (t.ZeroMass)
                {
                    step = "авто-изменение (обнуление массы)";
                    splitSourceId = AutoZeroMass(conn, tx, blockId, splitSourceId, opTime, isPlanned, t.Zeroed);
                }

                step = "разделение";
                string srcName;
                using (var nc = new OleDbCommand(
                    $"SELECT [Название] FROM {Q(CatalogObjects)} WHERE [ID] = ?", conn, tx))
                {
                    nc.Parameters.Add("?", OleDbType.Integer).Value = s.ObjRef;
                    var nv = nc.ExecuteScalar();
                    srcName = nv is null or DBNull ? string.Empty : nv.ToString() ?? string.Empty;
                }

                var splitOpId = InsertTx(conn, tx, TblOperations,
                    ("Блок", OleDbType.Integer, blockId),
                    ("Номер операции", OleDbType.Integer, splitNum),
                    ("Создание", OleDbType.Integer, 1), // 1 — авто-создание (в составе соединения)
                    ("Плановая", OleDbType.Boolean, isPlanned),
                    ("Комментарий", OleDbType.LongVarWChar,
                        OperationDefaults.ForService(splitNum, "Разделение при изъятии", SplitOpFallback(splitNum))));

                var splitExpense = InsertTx(conn, tx, TblPhase,
                    ("Операция", OleDbType.Integer, splitOpId), ("Расход", OleDbType.Boolean, true));
                InsertRowTx(conn, tx, TblRecords,
                    ("Фаза", OleDbType.Integer, splitExpense), ("Объект", OleDbType.Integer, splitSourceId));
                SetDeparted(conn, tx, TblObjects, splitSourceId, opTime);

                var splitIncome = InsertTx(conn, tx, TblPhase,
                    ("Операция", OleDbType.Integer, splitOpId), ("Расход", OleDbType.Boolean, false));

                // Труд делится вместе с объектом (правило «б»): в соединение уходит доля
                // взятой части, остающемуся достаётся своя.
                var partWork = SplitWork(ReadLabor(conn, tx, splitSourceId), new[] { t.Taken.WorkWeight, t.Rem.WorkWeight });

                var takenId = InsertTx(conn, tx, TblObjects, ObjectFields(t.Taken,
                    ("Субъект", OleDbType.Integer, subj),
                    ("Объект", OleDbType.Integer, s.ObjRef),
                    ("Дата создания", OleDbType.DBTimeStamp, opTime),
                    (WorkTimeRule.Column, OleDbType.Double, partWork[0]),
                    ("Составной", OleDbType.Boolean, s.Composite),
                    ("Сложный", OleDbType.Boolean, s.Complex),
                    ("Плановый", OleDbType.Boolean, isPlanned)));
                InsertRowTx(conn, tx, TblRecords,
                    ("Фаза", OleDbType.Integer, splitIncome), ("Объект", OleDbType.Integer, takenId));

                var remId = InsertTx(conn, tx, TblObjects, ObjectFields(t.Rem,
                    ("Субъект", OleDbType.Integer, subj),
                    ("Объект", OleDbType.Integer, s.ObjRef),
                    ("Дата создания", OleDbType.DBTimeStamp, opTime),
                    (WorkTimeRule.Column, OleDbType.Double, partWork[1]),
                    ("Составной", OleDbType.Boolean, s.Composite),
                    ("Сложный", OleDbType.Boolean, s.Complex),
                    ("Плановый", OleDbType.Boolean, isPlanned)));
                InsertRowTx(conn, tx, TblRecords,
                    ("Фаза", OleDbType.Integer, splitIncome), ("Объект", OleDbType.Integer, remId));

                // Партии кучи: взятые — под взятую часть, прочие — под остаток (см. Lots).
                TakeLots(conn, tx, splitSourceId, takenId, remId, opTime);

                // Резерв остаётся у остатка, основание делится по нему (решение пользователя,
                // 12.09.2026): в дело ушла только взятая часть.
                MoveReserveToRemainder(conn, tx, blockId, splitSourceId, remId, opTime);

                effective.Add((takenId, t.Mass ?? 0d, t.Sum ?? 0m, s.Complex));
            }

            // (б) Соединить эффективные объекты в один (операция «Соединить», Номер 2).
            step = "операция";
            var opId = InsertTx(conn, tx, TblOperations,
                ("Блок", OleDbType.Integer, blockId),
                ("Номер операции", OleDbType.Integer, mainOp),
                ("Создание", OleDbType.Integer, 0),
                ("Плановая", OleDbType.Boolean, isPlanned),
                ("Комментарий", OleDbType.LongVarWChar, UserComment(comment)));

            step = "фаза-расход";
            var expensePhaseId = InsertTx(conn, tx, TblPhase,
                ("Операция", OleDbType.Integer, opId), ("Расход", OleDbType.Boolean, true));
            foreach (var e in effective)
            {
                InsertRowTx(conn, tx, TblRecords,
                    ("Фаза", OleDbType.Integer, expensePhaseId), ("Объект", OleDbType.Integer, e.Id));
                SetDeparted(conn, tx, TblObjects, e.Id, opTime);

                // СПЛАВЛЕНИЕ: партии источников выбывают — состав сплава однороден (см. Lots).
                if (mix)
                {
                    DepartLots(conn, tx, e.Id, opTime);
                }
            }

            foreach (var pv in expensePhaseValues)
            {
                var val = TextNorm.Normalize(pv.Value);
                if (val.Length == 0) continue;
                InsertRowTx(conn, tx, TblPhaseValues,
                    ("Фаза", OleDbType.Integer, expensePhaseId),
                    ("Поле", OleDbType.Integer, pv.FieldId),
                    ("Значение", OleDbType.LongVarWChar, val));
            }

            step = "новый объект";
            // «Сплавить»: новый объект элементарный (Составной=false) и сложный (Сложный=true).
            // «Собрать» (Составной=true) — СОСТАВНОЙ объект. ИЗМЕРИТЕЛЬ РЕЗУЛЬТАТА ВЫБИРАЕТ ОКНО
            // (решение пользователя, 06.09.2026): штучный — newQty > 0 и newMass = 0, весовой —
            // newQty = 0 и newMass > 0. Без указания — прежние умолчания: «Собрать» штучный
            // (Количество = 1), «Сплавить» весовой (количество 0, масса — сумма масс частей).
            // РАБОЧЕЕ ВРЕМЯ СУММИРУЕТСЯ — и при сборке, и при сплавлении (правило «д»):
            // труд вошедших вещей вошёл в результат вместе с ними.
            var effectiveWorkTotal = Labor.Zero;
            foreach (var e in effective)
            {
                effectiveWorkTotal += ReadLabor(conn, tx, e.Id);
            }

            // ТРУД, ВЛОЖЕННЫЙ В САМОЙ ЭТОЙ ОПЕРАЦИИ (строка «Работа выполнена»), сюда не прибавляется: его начисляет
            // «Начислить труд» (34) в конце блока (решение пользователя, 15.10.2026).


            var newId = InsertTx(conn, tx, TblObjects, ObjectFields(resultAmounts,
                ("Субъект", OleDbType.Integer, subj),
                ("Объект", OleDbType.Integer, objRef),
                ("Дата создания", OleDbType.DBTimeStamp, opTime),
                (WorkTimeRule.Column, OleDbType.Double, effectiveWorkTotal),
                ("Составной", OleDbType.Boolean, !mix),
                ("Сложный", OleDbType.Boolean, anyComplex),
                ("Плановый", OleDbType.Boolean, isPlanned)));


            step = "фаза-приход";
            var incomePhaseId = InsertTx(conn, tx, TblPhase,
                ("Операция", OleDbType.Integer, opId), ("Расход", OleDbType.Boolean, false));
            InsertRowTx(conn, tx, TblRecords,
                ("Фаза", OleDbType.Integer, incomePhaseId), ("Объект", OleDbType.Integer, newId));
            CreditLabour(tx, subj, newId, addedWork);   // «Работа выполнена» – в Ов субъекта (08.10.2026)

            foreach (var pv in incomePhaseValues)
            {
                var val = TextNorm.Normalize(pv.Value);
                if (val.Length == 0) continue;
                InsertRowTx(conn, tx, TblPhaseValues,
                    ("Фаза", OleDbType.Integer, incomePhaseId),
                    ("Поле", OleDbType.Integer, pv.FieldId),
                    ("Значение", OleDbType.LongVarWChar, val));
            }

            step = "значения операции";
            foreach (var ov in operationValues)
            {
                var val = TextNorm.Normalize(ov.Value);
                if (val.Length == 0) continue;
                InsertRowTx(conn, tx, TblOperationValues,
                    ("Операция", OleDbType.Integer, opId),
                    ("Поле", OleDbType.Integer, ov.FieldId),
                    ("Значение", OleDbType.LongVarWChar, val));
            }

            // (в) авто-соединение (только для текущего объекта; плановый не участвует).
            //
            // ЧИСЛА ПЕРЕДАЁМ ТЕ ЖЕ, ЧТО ЗАПИСАНЫ. Прежде сюда уходили «1» и сумма масс частей —
            // а в базу ложились другие значения (у «Сплавить» количество 0 и своя масса, у
            // «Собрать» масса 0). Авто-соединение считало по одним числам, а соединяло строку с
            // другими: «Сплавить» во второй раз в то же название падало на «другом числовом
            // поле» (тёзка весовой, а мы объявили себя штучным), а «Собрать» второго такого же
            // объекта давало массу из воздуха (складывались массы частей, которых у собранного
            // объекта нет).
            // И у планового результата (решение пользователя, 11.09.2026): свойства — ещё срок и
            // контрагент (см. MergeIdentical).
            step = "авто-соединение";
            // Те же величины итога, что записаны (resultAmounts), по всем измерителям (этап 6 «новых
            // измерителей», 02.10.2026): прежняя тройка теряла объём, длину и площадь, и второй
            // объёмный итог под тем же названием падал на «другом числовом поле».
            MergeIdentical(conn, tx, subj, blockId, regDate, newId, objRef, opTime,
                resultAmounts.Rounded().NullsToZero(), isFuture: isPlanned);

            // Кто ушёл в операцию целиком — тот больше не резерв: вторую половину
            // освобождаем здесь же (решение пользователя, 12.09.2026, п. 11 ТЗ).
            ReleaseLostReservesOfBlock(conn, tx, blockId, opTime);

            // Новые объекты операции ищут двойников для резерва (решение пользователя, 17.09.2026).
            AutoReserveOfBlock(conn, tx, blockId);

            ApplyStagedFactorsTx(conn, tx);   // коэффициент, вычисленный окном, – в транзакции операции (08.10.2026)
            CommitTx(conn, tx);
        }
        catch (Exception ex)
        {
            try { tx.Rollback(); } catch { /* игнорируем */ }
            throw ex is AutoMergeStructureException
                ? new AutoMergeStructureException(ex.Message)
                : StepError(step, ex);
        }

        return blockId;
    }

    public int DeleteObjectParts(IReadOnlyList<MergePartInput> parts, DateTime registrationDate, DateTime operationTime,
        string? comment, IReadOnlyList<PhaseValueData> expensePhaseValues,
        IReadOnlyList<PhaseValueData> operationValues, double addedWork = 0d, int? replacesOperationId = null,
        int? initiatorSubjectId = null)
        => DeleteObjectPartsCore(parts, registrationDate, operationTime, comment, expensePhaseValues, operationValues,
            consumerId: null, addedWork, replacesOperationId, initiatorSubjectId);

    /// <summary>
    /// Общая запись «Удалить» и «Потребить» (решение пользователя, 05.10.2026: потребление пишется как удаление
    /// текущим моментом). <paramref name="consumerId"/> – потребитель: не null – действие «Потребить»
    /// (<see cref="Consumption"/>), только текущим моментом и только фактические объекты; ключ потребителя ложится
    /// в поле «Потребители» расходной фазы.
    /// </summary>
    private int DeleteObjectPartsCore(IReadOnlyList<MergePartInput> parts, DateTime registrationDate, DateTime operationTime,
        string? comment, IReadOnlyList<PhaseValueData> expensePhaseValues,
        IReadOnlyList<PhaseValueData> operationValues, int? consumerId, double addedWork = 0d,
        int? replacesOperationId = null, int? initiatorSubjectId = null)
    {
        var consume = consumerId is not null;
        // ЗАПИСАННОЕ УДАЛЕНИЕ возвращается наружу (ID операции удаления).
        var writtenOpId = 0;
        const string TblObjects = "Объекты";
        const string TblOperations = "Операции";
        const string TblPhase = "Фаза";
        const string TblRecords = "Группы";
        const string TblPhaseValues = "Значения фазы";
        const string TblOperationValues = "Значения операции";
        const string CatalogObjects = "Справочник объектов";

        if (parts is null || parts.Count < 1)
        {
            throw new InvalidOperationException("Для удаления нужно выбрать хотя бы один объект.");
        }

        var regDate = registrationDate.AddTicks(-(registrationDate.Ticks % TimeSpan.TicksPerSecond));
        var opTime = operationTime.AddTicks(-(operationTime.Ticks % TimeSpan.TicksPerSecond));
        var isPlanned = opTime > regDate;
        var step = "старт";

        // «ПОТРЕБИТЬ» БУДУЩИМ МОМЕНТОМ (решение пользователя, 05.10.2026) – плановой ветвью «Удалить»: отрицательный
        // плановый объект (необязательство) операцией 33, потребитель – в её фазе (WriteConsumer); при актуализации
        // он переходит в фазу расхода (ActualizeNegativePlan).

        using var conn = OpenConnection();
        using var tx = BeginTx(conn);
        try
        {
            if (replacesOperationId is int original)
            {
                step = "отмена исправляемой операции";
                UndoLatestOperationTx(conn, tx, original, consume ? Consumption.Action : 14, initiatorSubjectId);
            }

            // ПЛАНОВОЕ ВЫБЫТИЕ ПОД ДРУГИМ НАЗВАНИЕМ (решение пользователя, 18.09.2026): отрицательный объект описывает
            // пользователь, и назвать его можно иначе, чем выбранный. Ссылка справочника – в той же транзакции (решение
            // пользователя, 08.10.2026; прежде – отдельным соединением до неё).
            var renamedRef = new Dictionary<int, int>();
            if (isPlanned)
            {
                foreach (var p in parts.Where(p => !string.IsNullOrWhiteSpace(p.NewName)))
                {
                    renamedRef[p.SourceId] = CatalogRefTx(conn, tx, p.NewName!.Trim());
                }
            }

            // Прочитать исходные объекты (все сразу — до вставок). Планирование нужно,
            // чтобы остаток при разделении сохранил разряд.
            step = "чтение объектов";
            var src = new Dictionary<int, (int Subj, int ObjRef, Amounts A,
                bool Composite, bool Complex, bool Planned, DateTime Created, int? Contra)>();
            var idList = string.Join(",", parts.Select(p => p.SourceId));
            using (var cmd = new OleDbCommand(
                $"SELECT [ID], [Субъект], [Объект], [Дата выбытия], {Measures.ColumnsSql()}, " +
                $"{ObjectTraits.CompositeOfObjectSql()}, {ObjectTraits.ComplexOfObjectSql()}, [Плановый], [Дата создания], [Контрагент] " +
                $"FROM {Q(TblObjects)} WHERE [ID] IN ({idList})", conn, tx))
            using (var r = cmd.ExecuteReader())
            {
                while (r.Read())
                {
                    if (r["Дата выбытия"] is not (null or DBNull))
                    {
                        throw new InvalidOperationException("Один из выбранных объектов уже выбыл. Операция невозможна.");
                    }

                    var id = Convert.ToInt32(r["ID"]);
                    src[id] = (
                        r["Субъект"] is null or DBNull ? 0 : Convert.ToInt32(r["Субъект"]),
                        r["Объект"] is null or DBNull ? 0 : Convert.ToInt32(r["Объект"]),
                        Amounts.Read(r),
                        r["Составной"] is not (null or DBNull) && Convert.ToBoolean(r["Составной"]),
                        r["Сложный"] is not (null or DBNull) && Convert.ToBoolean(r["Сложный"]),
                        r["Плановый"] is not (null or DBNull) && Convert.ToBoolean(r["Плановый"]),
                        // СРОК и КОНТРАГЕНТ планового объекта: половинам служебного разделения
                        // они обязаны достаться (см. ниже).
                        r["Дата создания"] is null or DBNull ? opTime : Convert.ToDateTime(r["Дата создания"]),
                        ToIntOrNull(r["Контрагент"]));
                }
            }

            if (src.Count != parts.Count)
            {
                throw new InvalidOperationException("Некоторые из выбранных объектов не обнаружены. Обновите таблицу "
                    + "и повторите.");
            }

            // Потребляют то, что есть: плановый объект потребить нельзя (окно его не пускает, база – тоже).
            if (consume && src.Values.Any(v => v.Planned))
            {
                throw new InvalidOperationException("Потребить можно только фактические объекты.");
            }

            // Блок операции: главная операция — «Удалить» (Номер 14), запущенная пользователем
            // («Потребить» – действие 20, операция 33, см. Consumption).
            if (!consume && isPlanned && src.Values.Any(v => v.Planned))
            {
                throw new InvalidOperationException(ObjectPlanned.FutureDeletionRefusal);
            }

            step = "блок";
            var blockId = InsertTx(conn, tx, "Операционные блоки",
                ("Дата регистрации", OleDbType.DBTimeStamp, regDate),
                ("Действие", OleDbType.Integer, consume ? Consumption.Action : 14));

            // ДВА МИРА. Удаление, датированное будущим (время операции позже времени
            // регистрации), фактический объект НЕ ТРОГАЕТ. Объект живёт ПО ПРИХОДУ — расход
            // лишь вторая фаза, по нему зарегистрировать объект нельзя. Поэтому плановое
            // выбытие записываем как ПРИХОД планового объекта с ОТРИЦАТЕЛЬНОЙ величиной:
            // в течение срока он виден среди плановых (как будущий приход), а отрицательный
            // знак свидетельствует, что это расход. Наступит срок без актуализации —
            // объект станет просроченным в общем порядке; актуализируют — см.
            // ActualizeNegativePlan (найдёт фактический тёзку и изымет из него эту величину).
            //
            // Только из фактического мира: у уже плановых объектов время операции почти
            // всегда позже регистрации, и без этой проверки удаление плана превращалось бы
            // в создание отрицательной копии вместо самого удаления планового объекта.
            var toPlannedWorld = isPlanned && !src.Values.Any(v => v.Planned);
            if (toPlannedWorld)
            {
                step = "плановое удаление (отрицательный объект)";
                // Ключ этой операции возвращается наружу, как и у обычного удаления: прежде
                // плановая ветвь отдавала 0, и найти записанное было нечем (нужно проверкам).
                var opPlanId = InsertTx(conn, tx, TblOperations,
                    ("Блок", OleDbType.Integer, blockId),
                    ("Номер операции", OleDbType.Integer, consume ? Consumption.Operation : 14), // «Удалить» / «Потребить»
                    ("Создание", OleDbType.Integer, 0),
                    ("Плановая", OleDbType.Boolean, true),
                    ("Выбранные объекты", OleDbType.LongVarWChar, SerializeSelectedParts(parts)),
                    ("Комментарий", OleDbType.LongVarWChar, UserComment(comment)));

                writtenOpId = opPlanId;

                // Приход отрицательного планового объекта (расхода/«Наличия» факта нет).
                var incomePlanId = InsertTx(conn, tx, TblPhase,
                    ("Операция", OleDbType.Integer, opPlanId), ("Расход", OleDbType.Boolean, false));

                // Плановое потребление: кто потребит – в фазе операции (05.10.2026).
                if (consume)
                {
                    WriteConsumer(conn, tx, incomePlanId, consumerId!.Value);
                }

                // Работа — поровну на выбранные объекты, с сохранением округлённой общей величины.
                var plannedWork = WorkTimeRule.Split(addedWork, Enumerable.Repeat(1d, parts.Count).ToArray());
                var plannedWorkIndex = 0;
                foreach (var p in parts)
                {
                    var s = src[p.SourceId];

                    // ПЛАНИРУЕМ РОВНО СТОЛЬКО, СКОЛЬКО ПОПРОСИЛИ, — наличие тут ни при чём.
                    // Прежде величина ужималась до имеющегося (Math.Min с самим объектом), и
                    // плановое выбытие пятёрки при единице в наличии записывалось единицей:
                    // четыре просто пропадали (замечено пользователем). Будущее выбытие — это
                    // ЗАМЫСЕЛ, а замыслить можно и больше, чем есть сейчас: к сроку объект
                    // может прийти. Нехватку разберёт актуализация — она спишет с фактического
                    // тёзки сколько найдёт, а недостачу оставит плановой (см. ActualizeDelete).
                    //
                    // Тем же путём идёт и выбытие ВОВСЕ НЕ СУЩЕСТВУЮЩЕГО объекта
                    // (RegisterPlannedDeparture): там величина берётся как есть, и расходиться
                    // этим двум путям нельзя — запрос-то один и тот же.
                    // Величина не ограничена наличием (см. выше): взятое — как задано, не меньше нуля.
                    var sourceAmounts = s.A;
                    var requested = p.Taken;
                    var takenAmounts = Amounts.Empty;
                    foreach (var m in Measures.All)
                    {
                        takenAmounts = takenAmounts.With(m,
                            sourceAmounts[m] is null ? null : Math.Max(0m, requested[m] ?? sourceAmounts.Value(m)));
                    }

                    // Знак минус ставим ТОЛЬКО определяющему тип полю (штучный → количество,
                    // весовой → масса, денежный → номинал). Остальные — пусты, как у самого объекта.
                    // Количество — только у штучного.
                    var neg = Amounts.Empty;
                    foreach (var m in Measures.All.Where(m => !m.IsPiece))
                    {
                        neg = neg.With(m, sourceAmounts.Value(m) > 0m ? -takenAmounts.Value(m) : null);
                    }

                    if (IsPieceFormatTx(conn, tx, s.ObjRef, sourceAmounts))
                    {
                        neg = neg.With(Measures.Qty, -Math.Max(1m, takenAmounts.Value(Measures.Qty)));
                    }

                    // Другое название — признаки по его эталону (известные), иначе — как у выбранного.
                    var renamed = renamedRef.TryGetValue(p.SourceId, out var newRef);
                    var objRef = renamed ? newRef : s.ObjRef;
                    var composite = s.Composite;
                    var complex = s.Complex;
                    if (renamed)
                    {
                        var etalon = ReadTraits(conn, tx, objRef);
                        composite = etalon.Structure != ObjectTraits.Unknown ? etalon.Structure == 2 : s.Composite;
                        complex = composite
                                  || (etalon.Matter != ObjectTraits.Unknown ? etalon.Matter == 2 : s.Complex);
                    }

                    var negId = InsertTx(conn, tx, TblObjects, ObjectFields(neg,
                        (WorkTimeRule.Column, OleDbType.Double, Labor.Of(plannedWork[plannedWorkIndex++])),
                        ("Субъект", OleDbType.Integer, s.Subj),
                        ("Объект", OleDbType.Integer, objRef),
                        ("Дата создания", OleDbType.DBTimeStamp, opTime),
                        ("Составной", OleDbType.Boolean, composite),
                        ("Сложный", OleDbType.Boolean, complex),
                        ("Плановый", OleDbType.Boolean, true)));
                    InsertRowTx(conn, tx, TblRecords,
                        ("Фаза", OleDbType.Integer, incomePlanId), ("Объект", OleDbType.Integer, negId));

                    // РЕЗЕРВИРОВАНИЕ ПОД БУДУЩЕЕ ВЫБЫТИЕ (решение пользователя, 17.09.2026):
                    // первым двойником служит САМ ВЫБРАННЫЙ объект, и резервируются РАВНЫЕ
                    // величины — большая половина делится (см. PairReserve). Прежде при выбытии
                    // больше наличного вещь резервировалась целиком под большее основание.
                    // Уже зарезервированный объект не трогаем; непокрытое ищет других тёзок
                    // общим проходом в конце операции (AutoReserveOfBlock).
                    // Под другим названием выбранный объект двойником не служит — тёзок ищет
                    // общий проход (AutoReserveOfBlock).
                    if (!renamed)
                    {
                        step = "резервирование";
                        PairReserveByIds(conn, tx, blockId, negId, p.SourceId);
                    }
                }

                // Свойства фаз (по расходу — так задаёт окно) и операции сохраняем на этой
                // операции: другой фазы у планового удаления нет.
                foreach (var pv in expensePhaseValues)
                {
                    var val = TextNorm.Normalize(pv.Value);
                    if (val.Length == 0) continue;
                    InsertRowTx(conn, tx, TblPhaseValues,
                        ("Фаза", OleDbType.Integer, incomePlanId),
                        ("Поле", OleDbType.Integer, pv.FieldId),
                        ("Значение", OleDbType.LongVarWChar, val));
                }

                foreach (var ov in operationValues)
                {
                    var val = TextNorm.Normalize(ov.Value);
                    if (val.Length == 0) continue;
                    InsertRowTx(conn, tx, TblOperationValues,
                        ("Операция", OleDbType.Integer, opPlanId),
                        ("Поле", OleDbType.Integer, ov.FieldId),
                        ("Значение", OleDbType.LongVarWChar, val));
                }

                // Плановое удаление — обязательство: при совпадении всех свойств авто-соединяется
                // с тёзкой (решение пользователя, 11.09.2026).
                step = "авто-соединение плановых";
                MergePlannedOfBlock(conn, tx, blockId);

                step = "авто-резервирование";
                AutoReserveOfBlock(conn, tx, blockId);

                CommitTx(conn, tx);
                return writtenOpId;
            }

            // Немедленное удаление (или удаление уже планового объекта) — прежним порядком.
            var plannedCopy = new Dictionary<int, int>();

            // Объект, с которым работаем: в плановом мире — копия, иначе сам объект.
            int Work(int sourceId) => plannedCopy.TryGetValue(sourceId, out var copy) ? copy : sourceId;

            // ⚠️ БОЛЬШЕ, ЧЕМ ЕСТЬ, НЕМЕДЛЕННО УДАЛИТЬ НЕЛЬЗЯ — И МОЛЧАТЬ ОБ ЭТОМ ТОЖЕ. Прежде
            // запрошенная величина молча ужималась до наличия: попросив удалить пять при одном
            // в наличии, пользователь получал удаление одного и ни слова (замечено
            // пользователем). Молчаливая поправка хуже отказа: человек уверен, что списал пять.
            //
            // К ПЛАНОВОМУ ВЫБЫТИЮ это не относится (ветвь выше): там величина — замысел, и она
            // вправе превышать сегодняшнее наличие.
            step = "проверка величины";
            foreach (var p in parts)
            {
                if (p.WholeObject)
                {
                    continue;
                }

                var s = src[p.SourceId];
                string? over = null;
                var requested = p.Taken;
                foreach (var m in Measures.All)
                {
                    // Отрицательное наличие (обязанность отдать) не ограничивает; у дробных — прежний допуск.
                    var have = s.A.Value(m);
                    if (requested[m] is not { } want || have < 0m || want <= have + (m.IsInteger ? 0m : 0.000000001m))
                    {
                        continue;
                    }

                    over = $"{m.Field.ToLowerInvariant()}: в наличии {have.ToString(System.Globalization.CultureInfo.CurrentCulture)}, "
                           + $"запрошено {want.ToString(System.Globalization.CultureInfo.CurrentCulture)}";
                    break;
                }

                if (over is not null && consume)
                {
                    throw new InvalidOperationException(
                        "Нельзя потребить больше, чем имеется.");
                }

                if (over is not null)
                {
                    throw new InvalidOperationException(
                        "Нельзя удалить больше, чем имеется.");
                }
            }

            // (а) Разрезать объекты с указанной частью; собрать «эффективные» объекты для удаления.
            var effective = new List<int>();
            foreach (var p in parts)
            {
                var s = src[p.SourceId];

                // Взятое и остаток — общим расчётом изъятия части (см. PlanWithdrawal).
                var sourceAmounts = s.A;
                var w = PlanWithdrawal(conn, tx, s.ObjRef, sourceAmounts, p.Taken); // по всем измерителям (этап 3)
                var taken = w.Taken;
                var rem = w.Remainder;
                var hasRemainder = w.HasRemainder;

                if (!p.WholeObject && hasRemainder)
                {
                    ForbidPartialComposite(conn, tx, s.ObjRef, s.Composite, sourceAmounts, taken);
                }

                if (p.WholeObject || !hasRemainder)
                {
                    // Целый объект удаляется как есть.
                    effective.Add(Work(p.SourceId));
                    continue;
                }

                // Операция «Разрезать» (Номер 3): исходный объект → «удаляемая часть» + «остаток».
                // Массы может не хватить обеим половинам хотя бы на 0,0001 (наименьшую
                // хранимую долю) — тогда сперва служебное «Изменить» обнуляет массу.
                var splitSourceId = Work(p.SourceId);

                // ИЗМЕРИТЕЛЬ ЧИТАЕМ ДО ОБНУЛЕНИЯ МАССЫ: после него у весового объекта
                // массы уже нет, и он ошибочно сошёл бы за штучный (номер 4 вместо 3).
                var splitNum = SplitOpNumber(IsPieceObjectTx(conn, tx, splitSourceId));

                // ВЕСА ДЛЯ ДЕЛЕНИЯ ТРУДА ЗАПОМИНАЕМ ДО ОБНУЛЕНИЯ (см. ниже).
                var wTaken = taken.WorkWeight;
                var wRem = rem.WorkWeight;

                if (TooSmallToSplit(sourceAmounts) is { Count: > 0 } tiny)
                {
                    step = "авто-изменение (обнуление массы)";
                    splitSourceId = AutoZeroMass(conn, tx, blockId, splitSourceId, opTime, s.Planned || toPlannedWorld, tiny);
                    taken = ZeroOut(taken, tiny);
                    rem = ZeroOut(rem, tiny);
                }

                step = "разделение";
                string srcName;
                using (var nc = new OleDbCommand(
                    $"SELECT [Название] FROM {Q(CatalogObjects)} WHERE [ID] = ?", conn, tx))
                {
                    nc.Parameters.Add("?", OleDbType.Integer).Value = s.ObjRef;
                    var nv = nc.ExecuteScalar();
                    srcName = nv is null or DBNull ? string.Empty : nv.ToString() ?? string.Empty;
                }

                var splitOpId = InsertTx(conn, tx, TblOperations,
                    ("Блок", OleDbType.Integer, blockId),
                    ("Номер операции", OleDbType.Integer, splitNum),
                    ("Создание", OleDbType.Integer, 1), // 1 — авто-создание (в составе удаления)
                    ("Плановая", OleDbType.Boolean, s.Planned || toPlannedWorld),
                    ("Комментарий", OleDbType.LongVarWChar,
                        OperationDefaults.ForService(splitNum, "Разделение при изъятии", SplitOpFallback(splitNum))));

                var splitExpense = InsertTx(conn, tx, TblPhase,
                    ("Операция", OleDbType.Integer, splitOpId), ("Расход", OleDbType.Boolean, true));
                InsertRowTx(conn, tx, TblRecords,
                    ("Фаза", OleDbType.Integer, splitExpense), ("Объект", OleDbType.Integer, splitSourceId));
                SetDeparted(conn, tx, TblObjects, splitSourceId, opTime);

                var splitIncome = InsertTx(conn, tx, TblPhase,
                    ("Операция", OleDbType.Integer, splitOpId), ("Расход", OleDbType.Boolean, false));

                // У ПЛАНОВОГО ОБЪЕКТА «Дата создания» — ЭТО СРОК, а «Контрагент» — связь пары.
                // Прежде обе половины получали время операции и пустого контрагента: нетронутый
                // ОСТАТОК обязательства переставал быть обязательством, срок его молча съезжал,
                // и половина пары у контрагента оставалась сиротой (его актуализация создавала
                // объект из ничего). Тот же приём, что в SplitObjectElementary и AutoZeroMass.
                var splitCreated = s.Planned ? s.Created : opTime;

                // Труд делится вместе с объектом (правило «б»). Удаляемая часть уносит свою
                // долю в небытие, ОСТАВШЕМУСЯ достаётся своя — прежде остаток обнулялся, и
                // удаление части стирало труд у выжившего объекта.
                var delWork = SplitWork(ReadLabor(conn, tx, splitSourceId), new[] { wTaken, wRem });

                var takenId = InsertTx(conn, tx, TblObjects, ObjectFields(taken,
                    ("Субъект", OleDbType.Integer, s.Subj),
                    ("Объект", OleDbType.Integer, s.ObjRef),
                    ("Дата создания", OleDbType.DBTimeStamp, splitCreated),
                    (WorkTimeRule.Column, OleDbType.Double, delWork[0]),
                    ("Составной", OleDbType.Boolean, s.Composite),
                    ("Сложный", OleDbType.Boolean, s.Complex),
                    ("Плановый", OleDbType.Boolean, s.Planned || toPlannedWorld),
                    ("Контрагент", OleDbType.Integer, s.Contra)));
                InsertRowTx(conn, tx, TblRecords,
                    ("Фаза", OleDbType.Integer, splitIncome), ("Объект", OleDbType.Integer, takenId));

                var remId = InsertTx(conn, tx, TblObjects, ObjectFields(rem,
                    ("Субъект", OleDbType.Integer, s.Subj),
                    ("Объект", OleDbType.Integer, s.ObjRef),
                    ("Дата создания", OleDbType.DBTimeStamp, splitCreated),
                    (WorkTimeRule.Column, OleDbType.Double, delWork[1]),
                    ("Составной", OleDbType.Boolean, s.Composite),
                    ("Сложный", OleDbType.Boolean, s.Complex),
                    ("Плановый", OleDbType.Boolean, s.Planned || toPlannedWorld),
                    ("Контрагент", OleDbType.Integer, s.Contra)));
                InsertRowTx(conn, tx, TblRecords,
                    ("Фаза", OleDbType.Integer, splitIncome), ("Объект", OleDbType.Integer, remId));

                // Партии кучи: взятые — под удаляемую часть, прочие — под остаток (см. Lots).
                TakeLots(conn, tx, splitSourceId, takenId, remId, opTime);

                // РЕЗЕРВ ОСТАЁТСЯ У ОСТАТКА (решение пользователя, 12.09.2026, п. 11 ТЗ):
                // удаление части резерва не снимает, уходит в небытие только взятая часть.
                // Обещано было больше, чем осталось, — основание делится по остатку.
                MoveReserveToRemainder(conn, tx, blockId, splitSourceId, remId, opTime);

                effective.Add(takenId);
            }

            // «РАБОТА ВЫПОЛНЕНА» (решение пользователя, 18.10.2026) – на удаляемые (потребляемые) ФАКТИЧЕСКИЕ объекты, поровну, до
            // выбытия: актом «Начислить труд» (34) этого блока (как при передаче, AddWorkToGivenTx); выбывают преемники. Будущим
            // моментом – не пишется: работа вписывается при актуализации.
            if (addedWork > 0d && !toPlannedWorld)
            {
                step = "работа выполнена";
                var factual = effective.Where((id, i) => !src[parts[i].SourceId].Planned).ToList();
                if (factual.Count == 0)
                {
                    throw new InvalidOperationException("Трудовое время вписывается только на фактические объекты. Очистите поле «Работа выполнена».");
                }

                var moved = AddWorkToGivenTx(conn, tx, blockId, factual, addedWork, opTime);
                for (var i = 0; i < effective.Count; i++)
                {
                    effective[i] = moved.GetValueOrDefault(effective[i], effective[i]);
                }
            }

            // (б) Удалить целые объекты и удаляемые части (операция «Удалить», Номер 9).
            step = "операция";

            // Плановая, если датирована будущим ИЛИ удаляет плановые объекты: такое
            // удаление — часть плана, а не свершившийся факт. Разряды в одной операции
            // не смешиваются (проверяется на экране выбора).
            var plannedOperation = isPlanned || src.Values.Any(v => v.Planned);

            var opId = InsertTx(conn, tx, TblOperations,
                ("Блок", OleDbType.Integer, blockId),
                // «Удалить» (было 10); «Потребить» – 33 (см. Consumption)
                ("Номер операции", OleDbType.Integer, consume ? Consumption.Operation : 14),
                ("Создание", OleDbType.Integer, 0),
                ("Плановая", OleDbType.Boolean, plannedOperation),
                ("Комментарий", OleDbType.LongVarWChar, UserComment(comment)));

            writtenOpId = opId;

            step = "фаза-расход";
            var expensePhaseId = InsertTx(conn, tx, TblPhase,
                ("Операция", OleDbType.Integer, opId), ("Расход", OleDbType.Boolean, true));

            // ПОТРЕБИТЕЛЬ – В СЛУЖЕБНОЕ ПОЛЕ РАСХОДНОЙ ФАЗЫ «Потребители» (решение пользователя, 05.10.2026).
            if (consumerId is int consumer)
            {
                step = "потребитель";
                WriteConsumer(conn, tx, expensePhaseId, consumer);
            }
            // ПОТРЕБЛЁННОЕ ВОЗДЕЙСТВУЕТ НА ПОТРЕБИТЕЛЯ ПЕРЕД ВЫБЫТИЕМ (решения пользователя, 15–16.10.2026): актом «Начислить труд» (34) –
            // положительный Труд вещи в её Ов, потребителю в Пв; выбывает преемник. «Удалить» не пишет ничего.
            // ПОТРЕБЛЁННОЕ – «ПРЕДМЕТЫ ПОТРЕБЛЕНИЯ» (решение пользователя, 22.10.2026); плановое – при актуализации.
            if (consumerId is not null && !plannedOperation)
            {
                NoteArticle(tx, effective, ObjectArticle.ConsumptionSubjects);
            }

            if (consumerId is int consumerOfLabor)
            {
                step = "трудовое время потреблённого";
                var made = ConsumeLaborTx(conn, tx, blockId, consumerOfLabor, effective, opTime);
                for (var i = 0; i < effective.Count; i++)
                {
                    effective[i] = made.GetValueOrDefault(effective[i], effective[i]);
                }
            }

            foreach (var id in effective)
            {
                InsertRowTx(conn, tx, TblRecords,
                    ("Фаза", OleDbType.Integer, expensePhaseId), ("Объект", OleDbType.Integer, id));
                SetDeparted(conn, tx, TblObjects, id, opTime);

                // УДАЛЁННЫЙ ОБЪЕКТ РЕЗЕРВОМ БЫТЬ ПЕРЕСТАЁТ (решение пользователя, 12.09.2026,
                // п. 10 ТЗ): вторая половина остаётся ни с чем, и её резерв снимается
                // авто-изменением в этом же блоке. Это же правило действует, когда удаляют
                // само основание.
                ReleasePartnerReserve(conn, tx, blockId, id, opTime);
            }

            foreach (var pv in expensePhaseValues)
            {
                var val = TextNorm.Normalize(pv.Value);
                if (val.Length == 0) continue;
                InsertRowTx(conn, tx, TblPhaseValues,
                    ("Фаза", OleDbType.Integer, expensePhaseId),
                    ("Поле", OleDbType.Integer, pv.FieldId),
                    ("Значение", OleDbType.LongVarWChar, val));
            }

            step = "значения операции";
            foreach (var ov in operationValues)
            {
                var val = TextNorm.Normalize(ov.Value);
                if (val.Length == 0) continue;
                InsertRowTx(conn, tx, TblOperationValues,
                    ("Операция", OleDbType.Integer, opId),
                    ("Поле", OleDbType.Integer, ov.FieldId),
                    ("Значение", OleDbType.LongVarWChar, val));
            }

            // Новые объекты операции ищут двойников для резерва (решение пользователя, 17.09.2026).
            AutoReserveOfBlock(conn, tx, blockId);

            CommitTx(conn, tx);
        }
        catch (Exception ex)
        {
            try { tx.Rollback(); } catch { /* игнорируем */ }
            throw ex is AutoMergeStructureException
                ? new AutoMergeStructureException(ex.Message)
                : StepError(step, ex);
        }

        return writtenOpId;
    }

    /// <summary>
    /// Названия ВСЕХ денежных объектов (поле «Валюта» справочника объектов непусто — любой
    /// валютой; решение пользователя, 05.10.2026). Пусто — валют нет.
    /// </summary>
    public IReadOnlyList<string> GetCurrencyObjectNames()
        => Memo("currencynames", GetCurrencyObjectNamesCore);

    private IReadOnlyList<string> GetCurrencyObjectNamesCore()
    {
        try
        {
            using var conn = OpenConnection();
            return ReadCurrencyByName(conn).Keys.ToList();
        }
        catch
        {
            return new List<string>(); // столбца «Валюта» ещё нет — валют нет
        }
    }

    // ОТБОРА «ТОЛЬКО ОСНОВНАЯ ВАЛЮТА» (ResolveCurrencyRefs) ЗДЕСЬ БОЛЬШЕ НЕТ. Обмен считает
    // цену по деньгам ЛЮБОЙ валюты, приводя их номинал к основной через курс, — а для этого
    // нужен не набор ссылок, а карта «ссылка → курс» (см. ResolveMoneyRates ниже).

    /// <summary>
    /// ДЕНЕЖНЫЕ ОБЪЕКТЫ ОБМЕНА И ИХ КУРС: ссылка справочника → сколько единиц ОСНОВНОЙ валюты
    /// стоит единица номинала этих денег. Отбираются объекты, у которых проставлена «Валюта»
    /// (правило Системы «валюта ⇒ объект денежный»).
    ///
    /// Курс: у денег ОСНОВНОЙ валюты он равен единице — рубль стоит рубль, и своя записанная
    /// цена (она могла остаться от тех времён, когда основной была другая валюта) роли не
    /// играет. У прочих валют курс — ЦЕНА САМОГО ОБЪЕКТА: она и говорит, сколько за единицу
    /// дают в основной. Цена не задана — курс НЕИЗВЕСТЕН (null): такими деньгами цену
    /// посчитать нельзя, и записывать её Система не станет (выдумывать курс она не вправе).
    ///
    /// Цена берётся ДЕЙСТВУЮЩАЯ, из справочника: обмен происходит сейчас, и курс у него
    /// сегодняшний. Ноль отличается от пустоты: записанный ноль — это объявленная цена, и
    /// плата такими деньгами выйдет нулевой, что честно.
    /// </summary>
    private Dictionary<int, decimal?> ResolveMoneyRates(OleDbConnection conn, OleDbTransaction tx,
        IEnumerable<int> objRefs, string? mainCurrency)
    {
        var result = new Dictionary<int, decimal?>();
        var refs = objRefs.Where(r => r > 0).Distinct().ToList();
        if (refs.Count == 0)
        {
            return result;
        }

        // Валюты названий — столбец «Валюта» справочника объектов (решение пользователя,
        // 05.10.2026). ЧТЕНИЕ ПОД ЗАЩИТОЙ: мы внутри ТРАНЗАКЦИИ ОБМЕНА — исключение отсюда
        // откатило бы весь обмен, то есть необязательная запись цены обрушила бы саму операцию.
        // Не увидели валют — значит, денег Система не знает: цена просто не запишется.
        Dictionary<string, string> currencyOf;
        try
        {
            currencyOf = ReadCurrencyByName(conn, tx);
        }
        catch
        {
            return result;
        }

        if (currencyOf.Count == 0)
        {
            return result;
        }

        var main = (mainCurrency ?? string.Empty).Trim();
        var idList = string.Join(",", refs);
        using (var cmd = new OleDbCommand(
            $"SELECT [ID], [Название], {Q(PriceCatalog.Price)} FROM {Q("Справочник объектов")} " +
            $"WHERE [ID] IN ({idList})", conn, tx))
        using (var r = cmd.ExecuteReader())
        {
            while (r.Read())
            {
                var name = r["Название"] is null or DBNull
                    ? string.Empty
                    : (r["Название"].ToString() ?? string.Empty).Trim();
                if (name.Length == 0 || !currencyOf.TryGetValue(name, out var currency))
                {
                    continue;   // объект не денежный — курса у него и не бывает
                }

                var id = Convert.ToInt32(r["ID"]);
                result[id] = string.Equals(currency, main, StringComparison.CurrentCultureIgnoreCase)
                    ? 1m
                    : r[PriceCatalog.Price] is null or DBNull
                        ? (decimal?)null
                        : Convert.ToDecimal(r[PriceCatalog.Price]);
            }
        }

        return result;
    }

    /// <summary>
    /// «Обменять» (Номер операции 12). Субъект передаёт контрагенту объекты
    /// <paramref name="given"/> и получает от него <paramref name="taken"/>; любая из
    /// сторон может быть пустой — тогда это односторонняя передача или получение.
    /// Одна расходная и одна приходная фаза, в каждой — несколько объектов: по расходу
    /// выбывают объекты обоих субъектов, по приходу появляются они же у нового владельца.
    /// Части, взятые не целиком, предварительно отделяются операцией «Разрезать» (Номер 3).
    /// В конце — обычное авто-соединение, отдельно у каждого из субъектов.
    /// </summary>
    public void ExchangeObjects(int subjectId, int counterpartyId,
        IReadOnlyList<MergePartInput> given, IReadOnlyList<MergePartInput> taken,
        DateTime registrationDate, DateTime operationTime, string? comment,
        IReadOnlyList<PhaseValueData> expensePhaseValues,
        IReadOnlyList<PhaseValueData> incomePhaseValues,
        IReadOnlyList<PhaseValueData> operationValues, string? mainCurrency = null)
    {
        // Один набор дат и свойств на обе стороны — частный случай.
        var side = new ExchangeSideInput(registrationDate, operationTime, comment,
            expensePhaseValues, incomePhaseValues, operationValues);
        ExchangeObjects(subjectId, counterpartyId, given, taken, side, side, 12, mainCurrency);
    }

    /// <summary>
    /// «Одолжить» (Номер 13): передача с возвратом. Две операции (обе — Номер 13), каждая
    /// стандартной записью в базах субъекта и контрагента:
    ///   (1) ПЕРЕДАЧА — объекты субъекта уходят контрагенту. Фактическая (обе даты «сейчас»)
    ///       или плановая (время операции в будущем) — как обычная односторонняя передача;
    ///   (2) ВОЗВРАТ — «инициируемое получение»: плановая передача контрагента субъекту
    ///       (роли переставлены), заданная НАЗВАНИЯМИ (величины возврата могут отличаться от
    ///       переданных). Всегда плановый и всегда позже передачи.
    /// Одалживание — две операции передачи-получения (11) одного блока с действием 13; связь
    /// удержана блоком, датами и названиями. Величины возврата описываются <see cref="PlannedExchangeItem"/>.
    /// </summary>
    public int LendObjects(int subjectId, int counterpartyId,
        IReadOnlyList<MergePartInput> lent, IReadOnlyList<PlannedExchangeItem> returned,
        ExchangeSideInput transferSide, ExchangeSideInput returnSide,
        bool transferPlanned, string? mainCurrency = null, int? replacesOperationId = null,
        double givenWork = 0d, int? givenToolId = null)
    {
        if (subjectId == counterpartyId)
        {
            throw new InvalidOperationException("Контрагент и субъект не могут быть одним лицом.");
        }

        if (lent is null || lent.Count == 0)
        {
            throw new InvalidOperationException("Для одалживания нужно выбрать хотя бы один объект.");
        }

        if (returned is null || returned.Count == 0)
        {
            throw new InvalidOperationException("Укажите, что и в каком количестве необходимо вернуть.");
        }

        var empty = new List<MergePartInput>();
        var emptyPlanned = new List<PlannedExchangeItem>();

        // ОДНА транзакция на обе операции: если возврат не запишется, откатывается и передача
        // (передача и возврат — единое действие «одолжить»). Каждый Core на ошибке откатывает
        // ЭТУ транзакцию и пробрасывает исключение; при успехе фиксируем один раз.
        using var conn = OpenConnection();
        using var tx = BeginTx(conn);
        if (replacesOperationId is int original)
        {
            UndoLatestOperationTx(conn, tx, original, 13, subjectId);
        }

        ForbidOwnSwapTx(conn, tx, subjectId, counterpartyId, swap: true);

        // ОДАЛЖИВАНИЕ ЧУЖОМУ пишется как своему, только без его половины (MirrorlessSkip):
        // учёт чужого ведётся в его базе. Согласование с ним — документами, до записи
        // (решение пользователя, 07.09.2026; см. «Протокол обмена документами.md»).

        // ОДИН операционный блок на передачу И возврат: в «Текущих операциях» они идут вместе,
        // одной группой с подсветкой (главная операция блока — «Одолжить», 13). Блок создаём
        // здесь и передаём обоим Core; они его не создают заново.
        static DateTime SecT(DateTime v) => v.AddTicks(-(v.Ticks % TimeSpan.TicksPerSecond));
        var blockId = InsertTx(conn, tx, "Операционные блоки",
            ("Дата регистрации", OleDbType.DBTimeStamp, SecT(transferSide.RegistrationDate)),
            ("Действие", OleDbType.Integer, 13));

        // (1) Передача субъект → контрагент (Номер 13): фактическая или плановая.
        var mainOpId = 0;
        {
            using var transferTool = givenWork > 0d ? LabourTool.UseForOperation(givenToolId) : null;
            if (transferPlanned)
            {
                ExchangePlannedCore(conn, tx, subjectId, counterpartyId, lent, empty,
                    transferSide, transferSide, 13, mainCurrency, existingBlockId: blockId);
                if (givenWork > 0d)
                    AddWorkToPlannedGivenTx(conn, tx, blockId, subjectId, givenWork, SecT(transferSide.RegistrationDate));
            }
            else
            {
                mainOpId = ExchangeObjectsCore(conn, tx, subjectId, counterpartyId, lent, empty,
                    transferSide, transferSide, 13, mainCurrency, existingBlockId: blockId, givenWork: givenWork);
            }
        }

        // (2) ВОЗВРАТ — ВТОРАЯ ОПЕРАЦИЯ ТОГО ЖЕ БЛОКА: плановый, по названиям (инициируемое
        // получение — переставлены роли). В «Текущих операциях» одалживание и возврат идут
        // одной группой. Служебная 21 (Создание = 1): вещь ушла, и обязательство вернуть
        // возникло на самом деле. Половину чужого контрагента (его обязательство вернуть)
        // запись сама не пишет — она чужая (см. MirrorlessSkip).
        ExchangePlannedByNamesCore(conn, tx, counterpartyId, subjectId, returned, emptyPlanned,
            returnSide, returnSide, operationNumber: 21, creation: 1, existingBlockId: blockId);

        LinkDealReplacementTx(conn, tx, replacesOperationId, blockId);
        ApplyStagedReceivedWorkTx(conn, tx);   // Рв на полученное – в транзакции сделки (08.10.2026)
        CommitTx(conn, tx);
        return mainOpId;
    }

    /// <summary>
    /// «ОДОЛЖИТЬ» ПО НАЗВАНИЯМ (решение пользователя): одолжить вещь, которой в учёте ещё нет.
    /// Окно ввода то же, что у передачи по названиям, а запись собрана из тех же частей, что
    /// «Дать в долг» и «Взять в долг»:
    ///   (1) ПЛАНОВАЯ ПЕРЕДАЧА названных объектов (13) — у субъекта возникает отрицательный
    ///       объект со сроком, у своего контрагента — положительный (пара); у чужого без
    ///       синхронизации его половина не пишется (MirrorlessSkip);
    ///   (2) ПЛАНОВЫЙ ВОЗВРАТ (служебная 21) — те же названия, роли переставлены; всегда
    ///       позже передачи.
    /// Обе записи — в ОДНОМ блоке с действием 13, как и у обычного одалживания.
    ///
    /// ЧУЖОМУ С СИНХРОНИЗАЦИЕЙ окно сначала выписывает документ-предложение (см. DealFlow),
    /// а сюда приходят при исполнении сделки по «Выполнено».
    /// </summary>
    public void LendObjectsByNames(int subjectId, int counterpartyId,
        IReadOnlyList<PlannedExchangeItem> lent, ExchangeSideInput transferSide,
        IReadOnlyList<PlannedExchangeItem> returned, ExchangeSideInput returnSide, int? replacesOperationId = null)
    {
        if (subjectId == counterpartyId)
        {
            throw new InvalidOperationException("Контрагент и субъект не могут быть одним лицом.");
        }

        if (lent is null || lent.Count == 0)
        {
            throw new InvalidOperationException("Не задано, что одалживается.");
        }

        if (returned is null || returned.Count == 0)
        {
            throw new InvalidOperationException("Укажите, что и в каком количестве необходимо вернуть.");
        }

        // ВОЗВРАТ ВСЕГДА ПОЗЖЕ ПЕРЕДАЧИ — то же правило, что у «Дать в долг» и «Взять в долг».
        if (Sec(returnSide.OperationTime) <= Sec(transferSide.OperationTime))
        {
            throw new InvalidOperationException("Получение должно состояться позже передачи.");
        }

        using var conn = OpenConnection();
        using var tx = BeginTx(conn);
        if (replacesOperationId is int original)
        {
            UndoLatestOperationTx(conn, tx, original, 13, subjectId);
        }

        ForbidOwnSwapTx(conn, tx, subjectId, counterpartyId, swap: true);

        // ОДИН БЛОК НА ПЕРЕДАЧУ И ВОЗВРАТ: в «Текущих операциях» они идут вместе, одной группой.
        var blockId = InsertTx(conn, tx, "Операционные блоки",
            ("Дата регистрации", OleDbType.DBTimeStamp, Sec(transferSide.RegistrationDate)),
            ("Действие", OleDbType.Integer, 13));

        // (1) Плановая передача по названиям субъект → контрагент (13). Каждый Core на ошибке
        // откатывает ЭТУ транзакцию и пробрасывает исключение; при успехе фиксируем один раз.
        var empty = new List<PlannedExchangeItem>();
        ExchangePlannedByNamesCore(conn, tx, subjectId, counterpartyId, lent, empty,
            transferSide, transferSide, operationNumber: 13, existingBlockId: blockId);

        // (2) Возврат — вторая операция того же блока: служебная (Создание = 1), роли переставлены.
        ExchangePlannedByNamesCore(conn, tx, counterpartyId, subjectId, returned, empty,
            returnSide, returnSide, operationNumber: 21, creation: 1, existingBlockId: blockId);

        LinkDealReplacementTx(conn, tx, replacesOperationId, blockId);
        ApplyStagedReceivedWorkTx(conn, tx);   // Рв на полученное – в транзакции сделки (08.10.2026)
        CommitTx(conn, tx);
    }

    /// <param name="operationNumber">Номер операции: 12 — «Обменять» (двусторонний), 11 —
    /// «Передать» (односторонняя передача). По умолчанию 12.</param>
    /// <returns>ID записанной операции (0 — операций не записано).</returns>
    public int ExchangeObjects(int subjectId, int counterpartyId,
        IReadOnlyList<MergePartInput> given, IReadOnlyList<MergePartInput> taken,
        ExchangeSideInput givingSide, ExchangeSideInput takingSide, int operationNumber = 12,
        string? mainCurrency = null, double givenWork = 0d, int? replacesOperationId = null)
    {
        using var conn = OpenConnection();
        using var tx = BeginTx(conn);
        if (replacesOperationId is int original)
        {
            UndoLatestOperationTx(conn, tx, original, operationNumber, subjectId);
        }

        if (IsWorkerTransferTx(conn, tx, counterpartyId, operationNumber, given.Count, taken.Count))
        {
            var written = WriteWorkerTransferTx(conn, tx, given, givingSide, givenWork,
                p => IsMoneyPartTx(conn, tx, p), (parts, block, work) =>
                {
                    var id = ExchangeObjectsCore(conn, tx, subjectId, counterpartyId, parts, taken,
                        givingSide, takingSide, operationNumber, mainCurrency, block, work, salaryTransfer: block.HasValue);
                    return (id, CascadeBlockOf(conn, id, tx));
                });
            LinkDealReplacementTx(conn, tx, replacesOperationId, written.BlockId);
            ApplyStagedReceivedWorkTx(conn, tx);
            CommitTx(conn, tx);
            return written.OperationId;
        }

        var opId = ExchangeObjectsCore(conn, tx, subjectId, counterpartyId, given, taken,
            givingSide, takingSide, operationNumber, mainCurrency, givenWork: givenWork);
        if (replacesOperationId.HasValue)
        {
            LinkDealReplacementTx(conn, tx, replacesOperationId, CascadeBlockOf(conn, opId, tx));
        }

        ApplyStagedReceivedWorkTx(conn, tx);   // Рв на полученное – в транзакции сделки (08.10.2026)
        CommitTx(conn, tx);
        return opId;
    }

    /// <returns>ID главной операции (0 — операций нет).</returns>
    private int ExchangeObjectsCore(OleDbConnection conn, OleDbTransaction tx, int subjectId, int counterpartyId,
        IReadOnlyList<MergePartInput> given, IReadOnlyList<MergePartInput> taken,
        ExchangeSideInput givingSide, ExchangeSideInput takingSide, int operationNumber = 12,
        string? mainCurrency = null, int? existingBlockId = null, double givenWork = 0d, bool salaryTransfer = false)
    {
        const string TblObjects = "Объекты";
        const string TblOperations = "Операции";
        const string TblPhase = "Фаза";
        const string TblRecords = "Группы";
        const string TblPhaseValues = "Значения фазы";
        const string TblOperationValues = "Значения операции";

        // ЧУЖОМУ СУБЪЕКТУ ПОЛОВИНА КОНТРАГЕНТА НЕ ПИШЕТСЯ ВОВСЕ (решение пользователя). Учёт
        // ведётся только у себя: чужой базы нет, и заводить в ней нечего. Вещь уходит сразу, как
        // своему, но у передачи остаётся один расход (mirrorless). Операция и номер при этом
        // обычные — сделка от того, что контрагент чужой, сделкой быть не перестаёт.
        // Согласование с чужим идёт документами, ДО записи (07.09.2026, см. «Протокол обмена
        // документами.md»); прежнего резерва «в ожидании ответа» больше нет.
        //
        //   свой   → обе половины;
        //   чужой  → одна наша половина (mirrorless).
        var deal = AL.Services.OperationVerbs.IsDeal(operationNumber);
        var mirrorless = deal && !IsOwnSubjectTx(conn, tx, counterpartyId);
        // СВОИ – КАК СЕБЕ САМОМУ (решение пользователя, 18.10.2026): Пв и Ов отданного своему переходят к получателю целиком.
        var ownToOwn = IsOwnSubjectTx(conn, tx, subjectId) && IsOwnSubjectTx(conn, tx, counterpartyId);

        var giveList = given ?? new List<MergePartInput>();
        var takeList = taken ?? new List<MergePartInput>();

        if (giveList.Count + takeList.Count < 1)
        {
            throw new InvalidOperationException("Для обмена нужно выбрать хотя бы один объект.");
        }

        if (subjectId == counterpartyId)
        {
            throw new InvalidOperationException("Контрагент и субъект не могут быть одним лицом.");
        }

        ForbidOwnSwapTx(conn, tx, subjectId, counterpartyId,
            giveList.Count > 0 && takeList.Count > 0 || operationNumber is 13);   // обмен – обе стороны; одностороннее – передача (получение), хоть и с номером 12

        static DateTime Sec(DateTime v) => v.AddTicks(-(v.Ticks % TimeSpan.TicksPerSecond));

        // У каждой стороны свои даты: отдать можно одним числом, а получить другим,
        // в том числе будущим (и наоборот, и обоими будущими). Дата ярлыка управляет
        // переходом целиком — и выбытием у одного, и приходом у другого, иначе объект
        // успел бы выбыть и не появиться.
        var giveReg = Sec(givingSide.RegistrationDate);
        var giveOp = Sec(givingSide.OperationTime);
        var takeReg = Sec(takingSide.RegistrationDate);
        var takeOp = Sec(takingSide.OperationTime);

        // Блок регистрируется тогда, когда сделана первая из записей.
        var regDate = giveList.Count == 0 ? takeReg
            : takeList.Count == 0 ? giveReg
            : (giveReg <= takeReg ? giveReg : takeReg);
        var step = "старт";

        try
        {
            // Прочитать все исходные объекты обеих сторон — до каких-либо вставок.
            step = "чтение объектов";
            var allParts = new List<MergePartInput>();
            allParts.AddRange(giveList);
            allParts.AddRange(takeList);

            var src = new Dictionary<int, (int Subj, int ObjRef, Amounts A,
                bool Composite, bool Complex, bool Planned, DateTime Created, int? Contra)>();
            var idList = string.Join(",", allParts.Select(p => p.SourceId));
            using (var cmd = new OleDbCommand(
                $"SELECT [ID], [Субъект], [Объект], [Дата выбытия], {Measures.ColumnsSql()}, " +
                $"{ObjectTraits.CompositeOfObjectSql()}, {ObjectTraits.ComplexOfObjectSql()}, [Плановый], [Дата создания], [Контрагент] " +
                $"FROM {Q(TblObjects)} WHERE [ID] IN ({idList})", conn, tx))
            using (var r = cmd.ExecuteReader())
            {
                while (r.Read())
                {
                    if (r["Дата выбытия"] is not (null or DBNull))
                    {
                        throw new InvalidOperationException(
                            "Один из выбранных объектов уже выбыл. Операция невозможна.");
                    }

                    src[Convert.ToInt32(r["ID"])] = (
                        r["Субъект"] is null or DBNull ? 0 : Convert.ToInt32(r["Субъект"]),
                        r["Объект"] is null or DBNull ? 0 : Convert.ToInt32(r["Объект"]),
                        Amounts.Read(r),
                        r["Составной"] is not (null or DBNull) && Convert.ToBoolean(r["Составной"]),
                        r["Сложный"] is not (null or DBNull) && Convert.ToBoolean(r["Сложный"]),
                        r["Плановый"] is not (null or DBNull) && Convert.ToBoolean(r["Плановый"]),
                        // СРОК и КОНТРАГЕНТ планового объекта — половинам служебного разделения.
                        r["Дата создания"] is null or DBNull ? DateTime.Now : Convert.ToDateTime(r["Дата создания"]),
                        ToIntOrNull(r["Контрагент"]));
                }
            }

            if (src.Count != allParts.Count)
            {
                throw new InvalidOperationException("Некоторые из выбранных объектов не обнаружены. Обновите таблицу "
                    + "и повторите.");
            }

            // Объекты каждой стороны должны принадлежать своему владельцу.
            step = "проверка владельцев";
            foreach (var p in giveList)
            {
                if (src[p.SourceId].Subj != subjectId)
                {
                    throw new InvalidOperationException("Передаваемый объект принадлежит другому субъекту.");
                }
            }

            foreach (var p in takeList)
            {
                if (src[p.SourceId].Subj != counterpartyId)
                {
                    throw new InvalidOperationException("Получаемый объект принадлежит не контрагенту.");
                }
            }

            // Блок операции: главная операция — «Обменять» (12) или «Передать» (11).
            step = "блок";
            // Блок либо создаётся здесь, либо передан извне (одалживание пишет передачу и
            // возврат в ОДИН блок, чтобы в «Текущих операциях» они шли вместе с подсветкой).
            var blockId = existingBlockId ?? InsertTx(conn, tx, "Операционные блоки",
                ("Дата регистрации", OleDbType.DBTimeStamp, regDate),
                ("Действие", OleDbType.Integer, operationNumber));

            // (а) Отделить взятые части: объект, у которого остаётся остаток, сначала делится
            // операцией «Разрезать» (Номер 3), и в обмен уходит только отделённая часть.
            var effective = new List<(int Id, int ObjRef, int NewObjRef, Amounts A,
                bool Composite, bool Complex, bool FromGiver, bool Planned)>();

            // Новое имя объекта (передача/обмен) отображается в ссылку справочника: под ним
            // объект появится у получателя. Пустое/совпадающее имя даёт прежнюю ссылку.
            int TargetRef(MergePartInput p, int currentRef)
                => string.IsNullOrWhiteSpace(p.NewName) ? currentRef : EnsureCatalogRef(conn, tx, p.NewName!.Trim());

            void PrepareSide(IReadOnlyList<MergePartInput> parts, bool fromGiver,
                DateTime sideRegDate, DateTime sideOpTime)
            {
                // ДВА МИРА. Сторона, датированная будущим (время операции позже времени
                // регистрации), фактические объекты НЕ ТРОГАЕТ: они остаются у владельца
                // и могут быть переданы на самом деле позже. Вместо них по образцу
                // заводятся плановые копии, и передаются именно они.
                //
                // Только из фактического мира: у уже плановых объектов время операции
                // почти всегда позже регистрации, и без этой проверки передача плана
                // превращалась бы в создание копии вместо самой передачи.
                var sidePlanned = sideOpTime > sideRegDate;

                foreach (var p in parts)
                {
                    var s = src[p.SourceId];
                    var oid = p.SourceId;

                    // ⚠️ ЧУЖОМУ ПЛАНОВОЙ КОПИИ НЕ ДЕЛАЕМ (решение пользователя). Копия нужна
                    // плановой ПАРЕ, а пары с чужим не бывает: его половина живёт в его базе.
                    // Прежде копия всё же заводилась, и выходило скверно: сама вещь оставалась
                    // свободной (её можно было отдать ещё раз), копия получала срок «сегодня»
                    // вместо назначенного, а зарезервированное было датировано будущим и в
                    // списке не показывалось вовсе.
                    //
                    // Чужому резервируется САМА ВЕЩЬ, сегодняшним числом и фактической, — она
                    // видна в списке и распорядиться ею уже нельзя. Срок же уезжает в
                    // накладной (см. PacketOperation.Term) и возвращается в извещении.
                    if (sidePlanned && !s.Planned)
                    {
                        // Копия появляется датой регистрации, а уходит датой операции.
                        oid = EnsurePlannedCopy(conn, tx, blockId, oid, sideRegDate);

                        // СРОК И КОНТРАГЕНТ КОПИИ. «Дата создания» у планового объекта — это
                        // СРОК, и у копии он равен дате её появления (EnsurePlannedCopy пишет
                        // туда переданный момент). Контрагента у копии нет: источник был
                        // ФАКТИЧЕСКИМ, а у факта это поле пусто по правилу Системы.
                        s = (s.Subj, s.ObjRef, s.A, s.Composite, s.Complex,
                            true, sideRegDate, (int?)null);
                    }

                    // Взятое и остаток — общим расчётом изъятия части (см. PlanWithdrawal).
                    var sourceAmounts = s.A;
                    var w = PlanWithdrawal(conn, tx, s.ObjRef, sourceAmounts, p.Taken); // взятое по всем измерителям (этап 3 «новых измерителей»)
                    var taken = w.Taken;
                    var rem = w.Remainder;
                    var hasRemainder = w.HasRemainder;

                    if (!p.WholeObject && hasRemainder)
                    {
                        ForbidPartialComposite(conn, tx, s.ObjRef, s.Composite, sourceAmounts, taken);
                    }

                    if (p.WholeObject || !hasRemainder)
                    {
                        effective.Add((oid, s.ObjRef, TargetRef(p, s.ObjRef), s.A,
                            s.Composite, s.Complex, fromGiver, s.Planned));
                        continue;
                    }

                    // Массы может не хватить обеим половинам хотя бы на 0,0001 (наименьшую
                    // хранимую долю) — тогда сперва служебное «Изменить» обнуляет массу,
                    // и делится уже нуль.
                    var splitSourceId = oid;

                    // ИЗМЕРИТЕЛЬ ЧИТАЕМ ДО ОБНУЛЕНИЯ МАССЫ: после него у весового объекта
                    // массы уже нет, и он ошибочно сошёл бы за штучный (номер 4 вместо 3).
                    var splitNum = SplitOpNumber(IsPieceObjectTx(conn, tx, splitSourceId));

                    // ВЕСА ДЛЯ ДЕЛЕНИЯ ТРУДА ЗАПОМИНАЕМ ДО ОБНУЛЕНИЯ (см. ниже).
                    var wTaken = taken.WorkWeight;
                    var wRem = rem.WorkWeight;

                    if (TooSmallToSplit(sourceAmounts) is { Count: > 0 } tiny)
                    {
                        step = "авто-изменение (обнуление массы)";
                        splitSourceId = AutoZeroMass(conn, tx, blockId, splitSourceId, sideOpTime, s.Planned, tiny);
                        taken = ZeroOut(taken, tiny);
                        rem = ZeroOut(rem, tiny);
                    }

                    step = "разделение";
                    var splitOpId = InsertTx(conn, tx, TblOperations,
                        ("Блок", OleDbType.Integer, blockId),
                        ("Номер операции", OleDbType.Integer, splitNum),
                        ("Создание", OleDbType.Integer, 1), // 1 — авто-создание (в составе обмена)
                        ("Плановая", OleDbType.Boolean, s.Planned),
                        ("Комментарий", OleDbType.LongVarWChar, OperationDefaults.ForService(splitNum, "Разделение при изъятии", SplitOpFallback(splitNum))));

                    var splitExpense = InsertTx(conn, tx, TblPhase,
                        ("Операция", OleDbType.Integer, splitOpId), ("Расход", OleDbType.Boolean, true));
                    InsertRowTx(conn, tx, TblRecords,
                        ("Фаза", OleDbType.Integer, splitExpense), ("Объект", OleDbType.Integer, splitSourceId));
                    SetDeparted(conn, tx, TblObjects, splitSourceId, sideOpTime);

                    var splitIncome = InsertTx(conn, tx, TblPhase,
                        ("Операция", OleDbType.Integer, splitOpId), ("Расход", OleDbType.Boolean, false));

                    // У ПЛАНОВОГО ОБЪЕКТА «Дата создания» — ЭТО СРОК, а «Контрагент» — связь пары:
                    // обе половины обязаны их сохранить (как в AutoRemovePlannedSource).
                    var splitCreated = s.Planned ? s.Created : sideOpTime;

                    // Труд делится вместе с объектом (правило «б»). Ушедшая к контрагенту
                    // половина его всё равно потеряет (правило «в»), но ОСТАВШАЯСЯ обязана
                    // сохранить свою долю: прежде остаток у отдающего обнулялся.
                    var exWork = SplitWork(ReadLabor(conn, tx, splitSourceId), new[] { wTaken, wRem });

                    var partId = InsertTx(conn, tx, TblObjects, ObjectFields(taken,
                        ("Субъект", OleDbType.Integer, s.Subj),
                        ("Объект", OleDbType.Integer, s.ObjRef),
                        ("Дата создания", OleDbType.DBTimeStamp, splitCreated),
                        (WorkTimeRule.Column, OleDbType.Double, exWork[0]),
                        ("Составной", OleDbType.Boolean, s.Composite),
                        ("Сложный", OleDbType.Boolean, s.Complex),
                        // Разделение разряда не меняет: обе половины планового объекта плановые.
                        ("Плановый", OleDbType.Boolean, s.Planned),
                        ("Контрагент", OleDbType.Integer, s.Contra)));
                    InsertRowTx(conn, tx, TblRecords,
                        ("Фаза", OleDbType.Integer, splitIncome), ("Объект", OleDbType.Integer, partId));

                    var remId = InsertTx(conn, tx, TblObjects, ObjectFields(rem,
                        ("Субъект", OleDbType.Integer, s.Subj),
                        ("Объект", OleDbType.Integer, s.ObjRef),
                        ("Дата создания", OleDbType.DBTimeStamp, splitCreated),
                        (WorkTimeRule.Column, OleDbType.Double, exWork[1]),
                        ("Составной", OleDbType.Boolean, s.Composite),
                        ("Сложный", OleDbType.Boolean, s.Complex),
                        ("Плановый", OleDbType.Boolean, s.Planned),
                        ("Контрагент", OleDbType.Integer, s.Contra)));
                    InsertRowTx(conn, tx, TblRecords,
                        ("Фаза", OleDbType.Integer, splitIncome), ("Объект", OleDbType.Integer, remId));

                    // Партии кучи: взятые — под передаваемую часть, прочие — под остаток (см. Lots).
                    TakeLots(conn, tx, splitSourceId, partId, remId, sideOpTime);

                    // РЕЗЕРВ ОСТАЁТСЯ У ОСТАТКА, а основание делится по нему (решение
                    // пользователя, 12.09.2026): передана часть — обещано меньше.
                    MoveReserveToRemainder(conn, tx, blockId, splitSourceId, remId, sideOpTime);

                    effective.Add((partId, s.ObjRef, TargetRef(p, s.ObjRef), taken,
                        s.Composite, s.Complex, fromGiver, s.Planned));
                }
            }

            // Служебное разрезание идёт по дате той стороны, чей объект режется.
            PrepareSide(giveList, fromGiver: true, giveReg, giveOp);
            PrepareSide(takeList, fromGiver: false, takeReg, takeOp);

            // «РАБОТА ВЫПОЛНЕНА» ПРИ ПЕРЕДАЧЕ (решение пользователя, 04.10.2026) – на передаваемое, внутри блока (см.
            // AddWorkToGivenTx): после отделения частей, чтобы прибавка досталась именно уходящему.
            if (givenWork > 0d)
            {
                step = "трудовое время передачи";
                var moved = AddWorkToGivenTx(conn, tx, blockId,
                    effective.Where(e => e.FromGiver).Select(e => e.Id).ToList(), givenWork, giveOp);
                for (var i = 0; i < effective.Count; i++)
                {
                    if (effective[i].FromGiver && moved.TryGetValue(effective[i].Id, out var to) && to != effective[i].Id)
                    {
                        effective[i] = effective[i] with { Id = to };
                    }
                }
            }

            // СТАТЬЯ ОТДАННОГО (решения пользователя, 22.10.2026): продано («Передать», «Обменять» «чужому» или работнику) – «Товары»;
            // безвозмездно работнику – как потребление, «Предметы потребления»; своему и в долг – статья не меняется.
            var gratisToWorker = (existingBlockId is null || salaryTransfer) && operationNumber == AL.Services.OperationVerbs.Transfer && takeList.Count == 0
                && SubjectGroupTx(conn, tx, counterpartyId) == SubjectSide.WorkerTab;
            if (operationNumber != 13 && !IsOwnSubjectTx(conn, tx, counterpartyId))
            {
                NoteArticle(tx, effective.Where(e => e.FromGiver && !e.Planned).Select(e => e.Id),
                    gratisToWorker ? ObjectArticle.ConsumptionSubjects : ObjectArticle.Goods);
            }

            // Безвозмездная передача работнику, включая новую зарплату: положительный Труд — работнику до выбытия;
            // уходит преемник. Это также важно при отмене/исправлении выплаты с «Работа выполнена».
            // Прежние составные блоки зарплаты передают Труд сами, если salaryTransfer не задан.
            if (gratisToWorker)
            {
                step = "трудовое время переданного работнику";
                var made = ConsumeLaborTx(conn, tx, blockId, counterpartyId,
                    effective.Where(e => e.FromGiver && !e.Planned).Select(e => e.Id).ToList(), giveOp,
                    salaryTransfer ? SalaryCase : ConsumptionCase,
                    salaryTransfer ? "[Авто. Труд выплаченных денег передан работнику]" : "[Авто. Труд потреблённого передан потребителю]");
                for (var i = 0; i < effective.Count; i++)
                {
                    if (made.TryGetValue(effective[i].Id, out var to))
                    {
                        effective[i] = effective[i] with { Id = to };
                    }
                }
            }

            // (а2) ДЕНЬГИ участников обмена и их КУРС. Нужны ЦЕНЕ (см. WriteSide): цена
            // записывается покупателю — тому, кто расплатился деньгами, — и считается из
            // НОМИНАЛА отданных денег, приведённого к основной валюте.
            //
            // ВАЛЮТА ПЛАТЫ НЕ ОБЯЗАНА БЫТЬ ОСНОВНОЙ. Отдали доллары — цена всё равно
            // записывается в основной валюте (в ней записаны все цены Системы): номинал
            // умножается на курс, то есть на цену самих этих денег. Курс основной валюты —
            // единица. Деньги определяются свойством «Валюта» объекта (допсправочник на
            // «Названии»); цена этих денег не задана — курс неизвестен, и цену Система не
            // пишет вовсе, а не подставляет ноль.
            step = "деньги обмена";
            var moneyRates = ResolveMoneyRates(conn, tx,
                effective.SelectMany(e => new[] { e.ObjRef, e.NewObjRef }), mainCurrency);

            // Названия справочника — для записи ЦЕНЫ (см. ниже, в WriteSide). Читаем по мере
            // надобности и запоминаем: у обмена объекты часто одноимённые, а каждое обращение
            // к ACE недёшево.
            var catalogNames = new Dictionary<int, string>();

            string CatalogNameOf(int objRef)
            {
                if (catalogNames.TryGetValue(objRef, out var cached))
                {
                    return cached;
                }

                using var cmd = new OleDbCommand(
                    $"SELECT {Q(PriceCatalog.Owner)} FROM {Q(PriceCatalog.OwnerTable)} WHERE [ID] = ?", conn, tx);
                cmd.Parameters.Add("?", OleDbType.Integer).Value = objRef;
                var value = cmd.ExecuteScalar();
                var name = value is null or DBNull ? string.Empty : (value.ToString() ?? string.Empty).Trim();
                catalogNames[objRef] = name;
                return name;
            }

            // (б) Операции обмена. Обмен — единственная операция, связывающая двух
            // участников, поэтому пользовательских операций здесь ДВЕ (по одной на
            // сторону), и связывает их общий блок:
            //   — операция передачи: выбывают объекты субъекта, появляются у контрагента;
            //   — операция получения: выбывают объекты контрагента, появляются у субъекта.
            // У каждой свои даты, комментарий и свойства фаз. Односторонний обмен — одна
            // операция. В базе у обеих «Создание» = 0 и записавший субъект: «на стороне»
            // подставляется при показе тому, для кого операцию сделал кто-то другой.
            var created = new List<(int Id, int Subj, int ObjRef, Amounts A,
                bool Planned, DateTime OpTime, DateTime RegDate)>();

            // ID главной операции — для накладной и пакета (заполняется в WriteSide).
            var mainOpId = 0;

            // ЦЕНА ОБМЕНА — ПЕРВОЙ ЗАПИСЬЮ: остальные записи операции должны соответствовать
            // цене, а не наоборот, поэтому считается и пишется она ОТДЕЛЬНЫМ ПРОХОДОМ, до
            // обеих сторон. Всё нужное для неё уже готово: состав сторон (effective) и курсы
            // денег (moneyRates).
            //
            // ЦЕНА ПИШЕТСЯ ТОЛЬКО ПОКУПАТЕЛЮ — тому, кто отдал ДЕНЬГИ и получил неденежный
            // объект. У продавца (отдал товар, получил деньги) цены не возникает. Чем
            // расплатился получатель ЭТОЙ стороны — это выбывшие объекты ДРУГОЙ стороны.
            // Для расчёта цены обмен должен содержать один денежный и один неденежный объект.
            void WriteSidePrice(bool fromGiver, DateTime sideReg)
            {
                // ПАРАМЕТР СИСТЕМЫ «ВЫСЧИТЫВАТЬ ЦЕНУ АВТОМАТИЧЕСКИ». Снят — Система цен не
                // назначает: ни выведенной из платежа, ни унаследованной переименованием.
                if (!AutoPriceEnabled)
                {
                    return;
                }

                var mine = effective.Where(e => e.FromGiver == fromGiver).ToList();
                var payment = effective.Where(e => e.FromGiver != fromGiver).ToList();

                // ПЕРЕИМЕНОВАНИЕ ПРИ ПЕРЕДАЧЕ ЦЕНУ НЕ ТЕРЯЕТ (правило пользователя, п. «ж»).
                // Получатель вправе назвать полученное по-своему; вещь при этом та же, и
                // измеритель тот же — значит, и цена та же. Прежде цена писалась только при
                // покупке ЗА ДЕНЬГИ, и подаренный или обменянный объект под новым названием
                // оставался без цены, хотя у прежнего названия она известна.
                //
                // Пишется цена ТОЛЬКО НОВОМУ названию: у прежнего своя, и трогать её незачем.
                foreach (var e in mine)
                {
                    if (e.NewObjRef == e.ObjRef || moneyRates.ContainsKey(e.NewObjRef))
                    {
                        continue;   // название прежнее либо это деньги (цена денег — курс)
                    }

                    var renameInfo = ReadPriceInfo(conn, tx, new[] { e.ObjRef, e.NewObjRef });
                    if (renameInfo is null
                        || !renameInfo.TryGetValue(e.ObjRef, out var oldInfo)
                        || !renameInfo.TryGetValue(e.NewObjRef, out var newInfo)
                        || newInfo.Money
                        || oldInfo.Price is not decimal oldPrice || oldPrice < 0m)
                    {
                        continue;
                    }

                    // Измеритель сверять не с чем: передаётся ТОТ ЖЕ объект, меняется только
                    // его название, — значит, и измеритель тот же по построению.
                    var newName = ReadCatalogName(conn, tx, e.NewObjRef).Trim();
                    if (newName.Length > 0)
                    {
                        WritePriceTx(conn, tx, newName, oldPrice, sideReg, blockId);
                    }
                }

                if (mine.Count != 1 || payment.Count != 1
                    || !moneyRates.TryGetValue(payment[0].ObjRef, out var rate))
                {
                    return;
                }

                var goods = mine[0];
                if (moneyRates.ContainsKey(goods.NewObjRef))
                {
                    TryWriteCurrencyExchangePrice(conn, tx, payment[0].ObjRef, payment[0].A.Value(Measures.Sum),
                        goods.NewObjRef, goods.A.Value(Measures.Sum), sideReg, mainCurrency, blockId,
                        allowReverse: false);
                    return;
                }

                if (rate is not decimal known)
                {
                    return;
                }

                var cost = payment[0].A.Value(Measures.Sum) * known;
                if (UnitPriceFromCost(cost, goods.A.Abs()) is not decimal unitPrice || unitPrice <= 0m)
                {
                    return;
                }

                var priceOwner = CatalogNameOf(goods.NewObjRef);
                if (priceOwner.Length > 0)
                {
                    step = "цена по обмену";
                    WritePriceTx(conn, tx, priceOwner, unitPrice, sideReg, blockId);
                }
            }

            void WriteSide(bool fromGiver, ExchangeSideInput side, DateTime sideReg, DateTime sideOp)
            {
                var mine = effective.Where(e => e.FromGiver == fromGiver).ToList();
                if (mine.Count == 0)
                {
                    return;
                }

                var sidePlanned = sideOp > sideReg;

                step = fromGiver ? "операция передачи" : "операция получения";

                // ОПЕРАЦИЯ ОДНА — ПЕРЕДАЧА-ПОЛУЧЕНИЕ (см. OperationVerbs.Transfer). Три действия
                // («Передать», «Обменять», «Дать в долг») записывают её же; чем они друг от друга
                // отличаются, говорит ДЕЙСТВИЕ в блоке и число таких операций в нём.
                //
                // Имя операции даёт СТОРОНА смотрящего: чьи объекты в расходной фазе — тот
                // передал, прочим она читается как «получили». Номеров «Получить», «Взять в
                // долг», «Купля», «Продажа», «Возврат» больше нет.
                var opNumber = AL.Services.OperationVerbs.Transfer;

                var opId = InsertTx(conn, tx, TblOperations,
                    ("Блок", OleDbType.Integer, blockId),
                    ("Номер операции", OleDbType.Integer, opNumber),
                    ("Создание", OleDbType.Integer, 0),
                    ("Инициатор", OleDbType.Integer, subjectId),
                    ("Плановая", OleDbType.Boolean, sidePlanned),
                    ("Комментарий", OleDbType.LongVarWChar, UserComment(side.Comment)));

                // ГЛАВНАЯ ОПЕРАЦИЯ — ПЕРВАЯ ЗАПИСАННАЯ (её ID возвращается зовущему).
                // У односторонней передачи она единственная; у обмена первой идёт передающая
                // сторона.
                if (mainOpId == 0)
                {
                    mainOpId = opId;
                }

                // Расход: объекты стороны выбывают.
                step = "фаза-расход";
                var expensePhaseId = InsertTx(conn, tx, TblPhase,
                    ("Операция", OleDbType.Integer, opId), ("Расход", OleDbType.Boolean, true));

                // СТОРОНА СДЕЛКИ ПО РАСХОДУ — получатель: кому уходят объекты этой стороны.
                // Только по факту (см. WriteDealParty).
                if (!sidePlanned)
                {
                    WriteDealParty(conn, tx, expensePhaseId, isExpense: true, fromGiver ? counterpartyId : subjectId);
                }

                // ⚠️ ЧУЖОМУ БУДУЩЕЙ ДАТОЙ ВЕЩЬ ВЫБЫВАЕТ СЕГОДНЯ, а не в назначенный день: она
                // уже отложена под сделку. Прежде выбытие датировалось будущим, и до самого
                // срока в списке жили ОБЕ записи — исходная и зарезервированная.
                var departAt = sideOp;

                foreach (var e in mine)
                {
                    InsertRowTx(conn, tx, TblRecords,
                        ("Фаза", OleDbType.Integer, expensePhaseId), ("Объект", OleDbType.Integer, e.Id));
                    SetDeparted(conn, tx, TblObjects, e.Id, departAt);
                }

                foreach (var pv in side.ExpensePhaseValues)
                {
                    var val = TextNorm.Normalize(pv.Value);
                    if (val.Length == 0) continue;
                    InsertRowTx(conn, tx, TblPhaseValues,
                        ("Фаза", OleDbType.Integer, expensePhaseId),
                        ("Поле", OleDbType.Integer, pv.FieldId),
                        ("Значение", OleDbType.LongVarWChar, val));
                }

                // ⚠️ БЕЗ СИНХРОНИЗАЦИИ ЧУЖОЙ ПОЛОВИНЫ НЕТ ВОВСЕ. Приход этой стороны —
                // объекты, появляющиеся У КОНТРАГЕНТА; его учёта у нас нет, и писать за него
                // мы не вправе (правило «за контрагента не пишет никто»). Остаётся один
                // расход: вещь ушла, и это всё, что нам о ней известно.
                //
                // Фазы тоже не заводим: пустая приходная фаза сказала бы «ничего не появилось»,
                // а правда в том, что появившееся не наше дело.
                if (mirrorless && fromGiver)
                {
                    step = "значения операции";
                    foreach (var ov in side.OperationValues)
                    {
                        var val = TextNorm.Normalize(ov.Value);
                        if (val.Length == 0) continue;
                        InsertRowTx(conn, tx, TblOperationValues,
                            ("Операция", OleDbType.Integer, opId),
                            ("Поле", OleDbType.Integer, ov.FieldId),
                            ("Значение", OleDbType.LongVarWChar, val));
                    }

                    return;
                }

                // Приход: те же объекты появляются у второй стороны — в тот же момент.
                step = "фаза-приход";
                var incomePhaseId = InsertTx(conn, tx, TblPhase,
                    ("Операция", OleDbType.Integer, opId), ("Расход", OleDbType.Boolean, false));

                // СТОРОНА СДЕЛКИ ПО ПРИХОДУ — отправитель: от кого объекты пришли.
                if (!sidePlanned)
                {
                    WriteDealParty(conn, tx, incomePhaseId, isExpense: false, fromGiver ? subjectId : counterpartyId);
                }

                foreach (var e in mine)
                {
                    // Переданное — контрагенту, полученное — текущему субъекту.
                    var owner = e.FromGiver ? counterpartyId : subjectId;

                    // КОНТРАГЕНТ ОБЪЕКТА — ВТОРАЯ СТОРОНА обмена, та, ОТ КОГО объект пришёл.
                    // Без этой записи объект не помнит, откуда взялся, и отчётный уровень
                    // «Контрагент: …» выходил пустым по всей таблице: свойства контрагента
                    // берутся у объекта именно по этому полю. Плановый обмен его писал всегда
                    // (см. ExchangePlanned), обычный — нет; отсюда и расхождение.
                    var contra = owner == subjectId ? counterpartyId : subjectId;

                    var planned = e.Planned || sidePlanned;

                    // Под каким именем объект появляется у получателя: новым (если его
                    // задали в передаче/обмене) или прежним. Выбывший объект дарителя
                    // сохраняет своё исходное имя — переименование затрагивает только
                    // появляющийся у получателя.
                    var newId = InsertTx(conn, tx, TblObjects, ObjectFields(e.A,
                        ("Субъект", OleDbType.Integer, owner),
                        ("Объект", OleDbType.Integer, e.NewObjRef),
                        ("Дата создания", OleDbType.DBTimeStamp, sideOp),
                        // РАБОЧЕЕ ВРЕМЯ ОЧИЩАЕТСЯ ПРИ ПЕРЕДАЧЕ (правило «в»): объект поступает
                        // к новому владельцу с нулевым трудом (труд отданного в обмене – полученному
                        // актом, CarryGivenWorkOfBlock). ИСКЛЮЧЕНИЕ – СВОИ (решение пользователя,
                        // 18.10.2026): свои приравнены к себе самому, Пв и Ов переходят целиком.
                        (WorkTimeRule.Column, OleDbType.Double, ownToOwn ? ReadLabor(conn, tx, e.Id) : Labor.Zero),
                        ("Составной", OleDbType.Boolean, e.Composite),
                        ("Сложный", OleDbType.Boolean, e.Complex),
                        // Обмен — по сути правка «Субъект»: разряд объекта не меняется.
                        // Плановый остаётся плановым, фактический — фактическим; будущая
                        // дата этой стороны делает плановым и фактический.
                        ("Плановый", OleDbType.Boolean, planned),
                        // Ноль (сам себе контрагентом объект быть не может) пишем пустотой.
                        ("Контрагент", OleDbType.Integer, contra == 0 ? (object?)null : contra)));

                    InsertRowTx(conn, tx, TblRecords,
                        ("Фаза", OleDbType.Integer, incomePhaseId), ("Объект", OleDbType.Integer, newId));

                    created.Add((newId, owner, e.NewObjRef, e.A.NullsToZero(),
                        planned, sideOp, sideReg));
                }

                foreach (var pv in side.IncomePhaseValues)
                {
                    var val = TextNorm.Normalize(pv.Value);
                    if (val.Length == 0) continue;
                    InsertRowTx(conn, tx, TblPhaseValues,
                        ("Фаза", OleDbType.Integer, incomePhaseId),
                        ("Поле", OleDbType.Integer, pv.FieldId),
                        ("Значение", OleDbType.LongVarWChar, val));
                }

                step = "значения операции";
                foreach (var ov in side.OperationValues)
                {
                    var val = TextNorm.Normalize(ov.Value);
                    if (val.Length == 0) continue;
                    InsertRowTx(conn, tx, TblOperationValues,
                        ("Операция", OleDbType.Integer, opId),
                        ("Поле", OleDbType.Integer, ov.FieldId),
                        ("Значение", OleDbType.LongVarWChar, val));
                }
            }

            // Цена — прежде самих операций обмена (см. WriteSidePrice).
            WriteSidePrice(fromGiver: true, giveReg);
            WriteSidePrice(fromGiver: false, takeReg);

            WriteSide(fromGiver: true, givingSide, giveReg, giveOp);
            WriteSide(fromGiver: false, takingSide, takeReg, takeOp);

            // Авто-соединение — у каждого владельца со своими прежними объектами, по
            // датам той операции, которой объект пришёл. Разряд передаётся тот, что
            // получил новый объект: плановое соединяется только с плановым.
            step = "авто-соединение";
            foreach (var c in created)
            {
                MergeIdentical(conn, tx, c.Subj, blockId, c.RegDate, c.Id, c.ObjRef, c.OpTime,
                    c.A, isFuture: c.Planned);
            }

            // Кто ушёл в операцию целиком — тот больше не резерв: вторую половину
            // освобождаем здесь же (решение пользователя, 12.09.2026, п. 11 ТЗ).
            ReleaseLostReservesOfBlock(conn, tx, blockId, giveOp);

            // Новые объекты операции ищут двойников для резерва (решение пользователя, 17.09.2026).
            AutoReserveOfBlock(conn, tx, blockId);

            return mainOpId;
        }
        catch (Exception ex)
        {
            try { tx.Rollback(); } catch { /* игнорируем */ }
            throw ex is AutoMergeStructureException
                ? new AutoMergeStructureException(ex.Message)
                : StepError(step, ex);
        }
    }



    public SplitSource? GetSplitSource(object objectId)
    {
        const string TblObjects = "Объекты";
        const string CatalogObjects = "Справочник объектов";

        var oid = Convert.ToInt32(objectId);
        using var conn = OpenConnection();

        int objRef;
        Amounts values; double? work;
        bool available, planned, obligation;
        DateTime? deadline;
        using (var cmd = new OleDbCommand(
            $"SELECT [Объект], {Measures.ColumnsSql()}, [Дата выбытия], " +
            $"[Плановый], [Дата создания], [Контрагент], [{WorkTimeRule.Column}] " +
            $"FROM {Q(TblObjects)} WHERE [ID] = ?", conn))
        {
            cmd.Parameters.Add("?", OleDbType.Integer).Value = oid;
            using var r = cmd.ExecuteReader();
            if (!r.Read())
            {
                return null;
            }

            objRef = r["Объект"] is null or DBNull ? 0 : Convert.ToInt32(r["Объект"]);
            // Величины по всем измерителям (этап 3, 27.09.2026).
            values = Amounts.Read(r);
            available = r["Дата выбытия"] is null or DBNull;
            planned = r["Плановый"] is not (null or DBNull) && Convert.ToBoolean(r["Плановый"]);
            // СРОК и ОБЯЗАТЕЛЬСТВО — для значка «Пл» (см. SplitSource): у плановой записи
            // «Дата создания» есть срок, а заполненный «Контрагент» делает план обязательством.
            deadline = r["Дата создания"] is null or DBNull ? null : Convert.ToDateTime(r["Дата создания"]);
            obligation = planned && r["Контрагент"] is not (null or DBNull)
                && Convert.ToInt32(r["Контрагент"]) != 0;
            work = r[WorkTimeRule.Column] is null or DBNull ? null : Convert.ToDouble(r[WorkTimeRule.Column]);
        }

        // «Цена» — служебное поле справочника (задаётся только там), в свойства объекта для
        // окон операций не отдаём. См. PriceCatalog.
        var catalogCols = GetColumnNames(CatalogObjects)
            .Where(c => !string.Equals(c, "ID", StringComparison.OrdinalIgnoreCase)
                        && !string.Equals(c, PriceCatalog.Price, StringComparison.OrdinalIgnoreCase)
                        // «Валюта» — служебное поле справочника (05.10.2026), в операциях её нет.
                        && !PriceCatalog.IsCurrency(c))
            .ToList();
        var name = string.Empty;
        var catalogFields = new Dictionary<string, string>();
        // Составность и вещественность — по эталону названия, из той же записи справочника.
        var composite = false;
        var complex = false;
        using (var cmd = new OleDbCommand($"SELECT * FROM {Q(CatalogObjects)} WHERE [ID] = ?", conn))
        {
            cmd.Parameters.Add("?", OleDbType.Integer).Value = objRef;
            using var r = cmd.ExecuteReader();
            if (r.Read())
            {
                foreach (var c in catalogCols)
                {
                    var v = r[c] is null or DBNull ? string.Empty : r[c].ToString() ?? string.Empty;
                    catalogFields[c] = v;
                    if (string.Equals(c, "Название", StringComparison.OrdinalIgnoreCase))
                    {
                        name = v;
                    }
                }

                (composite, complex) = TraitFlagsOfRecord(r);
            }
        }

        var components = new List<SplitComponentInfo>();
        var canUndo = false;
        if (composite)
        {
            var mergeOpId = FindCreatingOperation(conn, null, oid, 2); // 2 — «Соединить»
            if (mergeOpId > 0)
            {
                canUndo = true;
                components = ReadMergeComponents(conn, null, mergeOpId);
            }
        }

        return new SplitSource(oid, objRef, name, catalogFields, values.Qty, values.Mass, values.Sum,
            composite, complex, available, planned, canUndo, components, work, deadline, obligation, values);
    }

    public SplitSource? GetDecomposeSource(object objectId)
    {
        const string TblObjects = "Объекты";
        const string CatalogObjects = "Справочник объектов";

        var oid = Convert.ToInt32(objectId);
        using var conn = OpenConnection();

        int objRef;
        Amounts values; double? work;
        bool available, planned, obligation;
        DateTime? deadline;
        using (var cmd = new OleDbCommand(
            $"SELECT [Объект], {Measures.ColumnsSql()}, [Дата выбытия], " +
            $"[Плановый], [Дата создания], [Контрагент], [{WorkTimeRule.Column}] " +
            $"FROM {Q(TblObjects)} WHERE [ID] = ?", conn))
        {
            cmd.Parameters.Add("?", OleDbType.Integer).Value = oid;
            using var r = cmd.ExecuteReader();
            if (!r.Read())
            {
                return null;
            }

            objRef = r["Объект"] is null or DBNull ? 0 : Convert.ToInt32(r["Объект"]);
            // Величины по всем измерителям (этап 3, 27.09.2026).
            values = Amounts.Read(r);
            available = r["Дата выбытия"] is null or DBNull;
            planned = r["Плановый"] is not (null or DBNull) && Convert.ToBoolean(r["Плановый"]);
            // СРОК и ОБЯЗАТЕЛЬСТВО — для значка «Пл» (см. SplitSource): у плановой записи
            // «Дата создания» есть срок, а заполненный «Контрагент» делает план обязательством.
            deadline = r["Дата создания"] is null or DBNull ? null : Convert.ToDateTime(r["Дата создания"]);
            obligation = planned && r["Контрагент"] is not (null or DBNull)
                && Convert.ToInt32(r["Контрагент"]) != 0;
            work = r[WorkTimeRule.Column] is null or DBNull ? null : Convert.ToDouble(r[WorkTimeRule.Column]);
        }

        // «Цена» — служебное поле справочника (задаётся только там), в свойства объекта для
        // окон операций не отдаём. См. PriceCatalog.
        var catalogCols = GetColumnNames(CatalogObjects)
            .Where(c => !string.Equals(c, "ID", StringComparison.OrdinalIgnoreCase)
                        && !string.Equals(c, PriceCatalog.Price, StringComparison.OrdinalIgnoreCase)
                        // «Валюта» — служебное поле справочника (05.10.2026), в операциях её нет.
                        && !PriceCatalog.IsCurrency(c))
            .ToList();
        var name = string.Empty;
        var catalogFields = new Dictionary<string, string>();
        // Составность и вещественность — по эталону названия, из той же записи справочника.
        var composite = false;
        var complex = false;
        using (var cmd = new OleDbCommand($"SELECT * FROM {Q(CatalogObjects)} WHERE [ID] = ?", conn))
        {
            cmd.Parameters.Add("?", OleDbType.Integer).Value = objRef;
            using var r = cmd.ExecuteReader();
            if (r.Read())
            {
                foreach (var c in catalogCols)
                {
                    var v = r[c] is null or DBNull ? string.Empty : r[c].ToString() ?? string.Empty;
                    catalogFields[c] = v;
                    if (string.Equals(c, "Название", StringComparison.OrdinalIgnoreCase))
                    {
                        name = v;
                    }
                }

                (composite, complex) = TraitFlagsOfRecord(r);
            }
        }

        // Начальные объекты плавки (Номер 6) — для показа и воссоздания.
        var components = new List<SplitComponentInfo>();
        var canUndo = false;
        var mixOpId = FindCreatingOperation(conn, null, oid, 6); // 6 — «Сплавить» (было 5)
        if (mixOpId > 0)
        {
            canUndo = true;
            components = ReadMergeComponents(conn, null, mixOpId);
        }

        return new SplitSource(oid, objRef, name, catalogFields, values.Qty, values.Mass, values.Sum,
            composite, complex, available, planned, canUndo, components, work, deadline, obligation, values);
    }

    /// <summary>
    /// НАЙТИ СОЕДИНЕНИЕ, КОТОРЫМ СОБРАН ОБЪЕКТ, ПОДНИМАЯСЬ ПО ПРЕДКАМ – ПО КЛАССИФИКАТОРУ СВЯЗЕЙ (решение пользователя,
    /// 12.10.2026: алгоритмы отчётов и операций – одни; первым потребителем классификатора стал «Разобрать»).
    ///
    /// Состав составного объекта задаёт «Собрать» (2). Между сборкой и сегодняшним днём объект мог пройти связи, СОСТАВА НЕ
    /// МЕНЯЮЩИЕ; по ним и идём вверх, пока у объекта ровно один такой предок:
    ///   • продолжение – «Изменить», учёт труда, передача между своими, остаток актуализации;
    ///   • доля – «Разделить» (куча одинаковых составных делится штуками, у каждой тот же состав);
    ///   • штуки кучи – штука смешанной кучи ведёт к своему слагаемому по партиям (тест 206);
    ///   • прежнее «я» – часть, уже побывавшая в разборке.
    /// Нашли объект, созданный «Собрать», – это и есть операция соединения. Прочее (кусок составного, плавка, извлечение,
    /// исполнение плана, граница, несколько предков) – 0: состав не выводится либо неоднозначен. Прежде здесь был свой
    /// поиск предка (единственный расход либо одноимённый), и он расходился с деревом «Составных частей» (тест 238, О4).
    ///
    /// Работает внутри транзакции записи: чтения классификатора идут ею (AmbientTransaction). Глубина ограничена: битая
    /// цепочка не должна крутить бесконечный цикл.
    /// </summary>
    private int FindMergeOperationUpChain(OleDbConnection conn, OleDbTransaction? tx, int oid)
    {
        using var ambient = AmbientTransaction.Use(conn, tx);
        var cur = oid;
        var seen = new HashSet<int>();
        for (var depth = 0; depth < 64 && cur > 0 && seen.Add(cur); depth++)
        {
            var links = ObjectLinksOf(conn, cur);
            if (links.OperationNumber == 2 && links.Links.Count > 0 && links.Links.All(l => l.Kind == LinkKind.Assembly))
            {
                return links.OperationId;   // нашли соединение
            }

            if (links.Links.Count != 1 || links.Links[0].Kind is not (LinkKind.Continuation or LinkKind.Share
                    or LinkKind.HeapTerm or LinkKind.PreviousSelf))
            {
                return 0;   // предка нет, он неоднозначен либо связь состав не проносит
            }

            cur = links.Links[0].ParentId;
        }

        return 0;
    }

    /// <summary>
    /// СКВОЗНЫЕ ОПЕРАЦИИ — те, что дают НОВУЮ СТРОКУ ТОГО ЖЕ ОБЪЕКТА, не меняя ни состава, ни
    /// вещества: правка (9), передача (11), обмен (12), одалживание (13), возврат (21). В дереве
    /// такой предок не образует уровня (узел-изменение), и по ним же идёт вверх поиск соединения
    /// при разборке. Список общий НАРОЧНО: разойдясь, дерево и запись начинают считать уровни
    /// по-разному, и «Разобрать» изымает не ту часть.
    ///
    /// АКТУАЛИЗАЦИЯ (10) СКВОЗНОЙ НЕ ЯВЛЯЕТСЯ — правило пользователя: «при актуализации любая
    /// связь обрывается; ни один плановый объект не имеет ничего общего ни с одним фактическим».
    /// План и факт — разные сущности: план есть замысел или обещание, факт есть вещь. Прежде
    /// актуализация считалась сквозной, и в одной её операции лежат ШЕСТЬ строк одного названия
    /// (±планы и факты обеих сторон) — отбор по названию и разряду вытаскивал ЧУЖОЙ объект, и
    /// история показывала происхождение из склада контрагента.
    ///
    /// «РАБОЧЕЕ ВРЕМЯ» (15) СЮДА ВХОДИТ, и это обязательно: она не трогает в объекте ничего,
    /// кроме счёта вложенного труда, — та же вещь, новая строка. Не будь её в списке, запись
    /// труда обрывала бы поиск сборки, и разобрать изделие после неё стало бы нельзя.
    ///
    /// «Исправить» (16) и «Отменить» (17) сюда НЕ ВХОДЯТ. Исправление объектов не трогает вовсе
    /// (его фазы пусты), а отмена восстанавливает ВСЕ объекты блока одной приходной фазой: сочтя
    /// её сквозной, дерево выдало бы соседей по блоку — и объекты другого названия, и чужие —
    /// за «тот же объект». Поиску соединения они и не нужны: первым приходом объекта отмена не
    /// бывает.
    /// </summary>
    private static readonly int[] PassThroughOperations = { 9, 11, 12, 13, 15, 21, OperationLabor.Operation };   // 34 – «Начислить труд» (15.10.2026)

    /// <summary>
    /// ОПЕРАЦИИ, РВУЩИЕ ВСЯКУЮ СВЯЗЬ. Отмена (17) не превращает объекты друг в друга, а
    /// возвращает состояние: её приходная фаза содержит ВСЕ восстановленные объекты блока
    /// (и чужие, и другого названия), и связывание по ней выдавало изделие за его же детали.
    ///
    /// Актуализация (10) сюда НЕ ВХОДИТ, хотя связь план↔факт рвёт наглухо (см. ветку 10 в
    /// RelatedByOperation): у неё остаётся ОДНА законная связь — продолжение САМОГО объекта
    /// в своём разряде и у своего субъекта (остаток плана при частичной актуализации, остаток
    /// факта у отдающего). Оборви и её — частично актуализированный план стал бы «пропавшим»
    /// для всех операций.
    /// </summary>
    private static readonly int[] SeveringOperations = { 17 };

    /// <summary>
    /// ОБЪЕКТ ШТУЧНЫЙ — единственный его измеритель количество (ни массы, ни номинала).
    /// Составной объект («одна штука с массой») штучным НЕ считается: у него два числа,
    /// и часть от него отделяется по массе.
    /// </summary>
    private static bool IsPieceObjectTx(OleDbConnection conn, OleDbTransaction? tx, int objectId)
    {
        using var cmd = new OleDbCommand(
            $"SELECT {Measures.ColumnsSql()} FROM [Объекты] WHERE [ID] = ?", conn, tx);
        cmd.Parameters.Add("?", OleDbType.Integer).Value = objectId;
        using var r = cmd.ExecuteReader();
        if (!r.Read())
        {
            return false;
        }

        // Штучный по числам: количество есть, прочих показателей нет (в хранимых долях).
        var a = Amounts.Read(r);
        return a.Value(Measures.Qty) != 0m
               && Measures.All.Where(m => !m.IsPiece).All(m => m.Units(a[m]) == 0L);
    }

    /// <summary>
    /// ШТУЧНЫЙ ЛИ ОБЪЕКТ — ПО ФОРМАТУ ЭТАЛОНА НАЗВАНИЯ («Фт»); формат ещё не известен (старые базы) —
    /// по числам, тем же порядком, что при сверке с эталоном (количество, затем масса, затем номинал).
    /// Нужен местам изъятия части и плановым парам: количество делится и остаётся ТОЛЬКО у штучного,
    /// у весового и денежного его нет. Прежнее «у весового количество — число куч, не меньше единицы» —
    /// пережиток старого хранения, снят 26.09.2026 (решение пользователя): половины нештучного объекта
    /// пишутся без количества, и старые записи с ним вычищаются по мере деления.
    /// </summary>
    private static bool IsPieceFormatTx(OleDbConnection conn, OleDbTransaction? tx, int objRef, Amounts amounts)
        => MeasureOfObjectTx(conn, tx, objRef, amounts)?.IsPiece ?? false;

    /// <summary>
    /// ИЗМЕРИТЕЛЬ ОБЪЕКТА — по формату эталона названия («Фт»); формат не известен — первый ненулевой
    /// показатель в порядке измерителей (см. <see cref="Amounts.FirstNonZero()"/>); null — пусто.
    /// </summary>
    private static Measure? MeasureOfObjectTx(OleDbConnection conn, OleDbTransaction? tx, int objRef, Amounts amounts)
        => Measures.ByFormat(ReadTraits(conn, tx, objRef).Format) ?? amounts.FirstNonZero();

    /// <summary>
    /// ИЗЪЯТИЕ ЧАСТИ — ОБЩИЙ РАСЧЁТ ВЗЯТОГО И ОСТАТКА (этап 1 «новых измерителей», 26.09.2026).
    /// Прежде каждое из восьми мест изъятия (сделки, соединение, удаление, изменение, актуализация,
    /// разложение, резерв) считало это своими тремя строками на показатель. Правила:
    /// взятое — в пределах исходного (не задано — целиком), остаток — исходное минус взятое;
    /// КОЛИЧЕСТВО — ТОЛЬКО У ШТУЧНОГО (по формату эталона; решение пользователя, 26.09.2026): у
    /// прочих его нет, обе половины пишутся без него; у штучного при делении по сопутствующему
    /// показателю (составной «штука с массой») и часть, и остаток получают не меньше единицы.
    /// </summary>
    private readonly record struct Withdrawal(Amounts Taken, Amounts Remainder, bool HasRemainder);

    /// <summary>
    /// Раскладка одного исходного объекта операции: взятое (при делении — часть, иначе весь объект),
    /// остаток, признаки деления и обнуления массы, доля труда. Прежняя тройка чисел — свойствами.
    /// </summary>
    private sealed record TakenPart(int SourceId, bool Split, Amounts Taken, Amounts Rem, IReadOnlyList<Measure> Zeroed, double Share = 1d)
    {
        /// <summary>Есть ли обнуляемые измерители (прежде – только масса; этап 6 «новых измерителей», 02.10.2026).</summary>
        public bool ZeroMass => Zeroed.Count > 0;

        public double? Mass => Taken.Mass;

        public decimal? Sum => Taken.Sum;
    }

    private static Withdrawal PlanWithdrawal(OleDbConnection conn, OleDbTransaction? tx, int objRef,
        Amounts source, Amounts requested)
    {
        var taken = source.Take(requested);
        var rem = source.Minus(taken);
        var hasRemainder = rem.AnyPositive;

        if (!IsPieceFormatTx(conn, tx, objRef, source))
        {
            taken = taken.With(Measures.Qty, null);
            rem = rem.With(Measures.Qty, null);
            hasRemainder = rem.AnyPositive;
        }
        else if (hasRemainder && source.Value(Measures.Qty) > 0m)
        {
            taken = taken.With(Measures.Qty, Math.Max(1m, taken.Value(Measures.Qty)));
            rem = rem.With(Measures.Qty, Math.Max(1m, rem.Value(Measures.Qty)));
        }

        return new Withdrawal(taken, rem, hasRemainder);
    }

    /// <summary>
    /// ВЕЛИЧИНА ПЛАНОВОЙ ПАРЫ (плюс у получателя; отдающему — с обратным знаком): взятое в пределах
    /// исходного; сопутствующий показатель идёт в пару, только если он есть у исходного; количество —
    /// только у штучного (по формату эталона) и не меньше единицы (решение пользователя, 26.09.2026).
    /// </summary>
    private static Amounts PlannedPairAmounts(OleDbConnection conn, OleDbTransaction? tx, int objRef,
        Amounts source, Amounts requested)
    {
        var taken = source.Take(requested);
        var pos = Amounts.Empty;
        foreach (var m in Measures.All.Where(m => !m.IsPiece))
        {
            pos = pos.With(m, source.Value(m) > 0m ? taken.Value(m) : null);
        }

        return IsPieceFormatTx(conn, tx, objRef, source)
            ? pos.With(Measures.Qty, Math.Max(1m, taken.Value(Measures.Qty)))
            : pos;
    }

    /// <summary>
    /// Массы может не хватить обеим половинам хотя бы на 0,0001 (наименьшую хранимую долю): тогда
    /// сперва служебное «Изменить» обнуляет её (<see cref="AutoZeroMass"/>), и делится уже нуль.
    /// ТО ЖЕ У ВСЯКОГО СОХРАНЯЮЩЕГО ИЗМЕРИТЕЛЯ (этап 6 «новых измерителей», 02.10.2026): объём, длина,
    /// площадь хранятся теми же четырьмя знаками, и их остаток мельче двух долей так же не делится.
    /// Возвращает измерители, которые придётся обнулить (пусто — делится всё).
    /// </summary>
    /// <param name="parts">На сколько частей делится величина (у изъятия части — две половины).</param>
    private static IReadOnlyList<Measure> TooSmallToSplit(Amounts source, int parts = 2)
        => Measures.Conserved.Where(m => m.Units(source[m]) > 0 && m.Units(source[m]) < parts).ToList();

    /// <summary>Те же величины с обнулёнными измерителями (после <see cref="AutoZeroMass"/>).</summary>
    private static Amounts ZeroOut(Amounts a, IReadOnlyList<Measure> measures)
        => measures.Aggregate(a, (acc, m) => acc.With(m, 0m));

    /// <summary>
    /// SQL: ни один показатель не отрицателен (пусто/ноль/плюс годятся) — отсев ОТРИЦАТЕЛЬНОГО планового
    /// объекта (плановое удаление) при подборе тёзки. NULL-безопасно: у объекта иного измерителя
    /// показатель пуст, и «NOT (… &lt; 0)» из-за трёхзначной логики SQL отсеивал бы такие строки целиком.
    /// </summary>
    private static string NonNegativeMeasuresSql(string? alias = null)
        => string.Join(" AND ", Measures.All.Select(m =>
        {
            var col = alias is null ? $"[{m.Column}]" : $"{alias}.[{m.Column}]";
            return $"({col} IS NULL OR {col} >= 0)";
        }));

    /// <summary>SQL: хоть один показатель отрицателен — отрицательный плановый объект (обязанность отдать).</summary>
    private static string NegativeMeasuresSql(string? alias = null)
        => "(" + string.Join(" OR ", Measures.All.Select(m =>
            (alias is null ? $"[{m.Column}]" : $"{alias}.[{m.Column}]") + " < 0")) + ")";

    /// <summary>Поля записи объекта: величины по всем измерителям плюс остальные поля.</summary>
    private static (string col, OleDbType type, object? val)[] ObjectFields(Amounts amounts,
        params (string col, OleDbType type, object? val)[] rest)
        => rest.Concat(amounts.DbFields()).ToArray();

    /// <summary>
    /// НОМЕР ОПЕРАЦИИ РАЗДЕЛЕНИЯ — 4 «Разделить» либо 3 «Разрезать».
    ///
    /// Правило пользователя: у ШТУЧНОГО объекта изъятие части есть ДЕЛЕНИЕ КУЧИ — каждая штука
    /// остаётся собой, делится только их число, и это «Разделить» (в том числе авто-разделение,
    /// когда часть берётся внутри другой операции). У весового и денежного делится сама
    /// величина — это «Разрезать».
    ///
    /// Прежде и то и другое писалось номером 3, а номер 4 в справочнике операций был объявлен,
    /// но не использовался. По номеру классификатор связей отличает «долю» (4)
    /// от «куска составного» (3).
    ///
    /// У ПОЛЬЗОВАТЕЛЬСКИХ операций номер задаёт САМ ПУНКТ МЕНЮ, а не измеритель: «Разделить по
    /// количеству» — всегда 4, «Разрезать» — всегда 3. Так пользователь видит в «Текущих
    /// операциях» ровно то, что выбрал. Измеритель решает только у СЛУЖЕБНЫХ разделений: там
    /// пункта меню нет, и по-другому «взятие части» от «взятия доли» не отличить.
    ///
    /// ВАЖНО: вызывать ДО служебного обнуления массы (AutoZeroMass). После него у весового
    /// объекта массы уже нет, и он сошёл бы за штучный.
    /// </summary>
    private static int SplitOpNumber(bool piece) => piece ? 4 : 3;

    /// <summary>Встроенный комментарий служебного разделения — по его номеру.</summary>
    private static string SplitOpFallback(int splitOpNumber)
        => splitOpNumber == 4 ? "[Объект разделён]" : "[Объект разрезан]";

    /// <summary>ID операции создания объекта, если её «Номер операции» = <paramref name="wantedNum"/>; иначе 0.</summary>
    private static int FindCreatingOperation(OleDbConnection conn, OleDbTransaction? tx, int oid, int wantedNum)
    {
        // Операция создания = приходная фаза, в которой объект появился (2-табличный джойн,
        // как в GetActualizationSource — во избежание ошибок Jet с многотабличными джойнами).
        var opId = 0;
        using (var cmd = new OleDbCommand(
            "SELECT ph.[Операция] AS Op FROM [Фаза] AS ph " +
            "INNER JOIN [Группы] AS gr ON gr.[Фаза] = ph.[ID] " +
            "WHERE gr.[Объект] = ? AND ph.[Расход] = False ORDER BY ph.[ID]", conn, tx))
        {
            cmd.Parameters.Add("?", OleDbType.Integer).Value = oid;
            using var r = cmd.ExecuteReader();
            if (r.Read())
            {
                opId = Convert.ToInt32(r["Op"]);
            }
        }

        if (opId == 0)
        {
            return 0;
        }

        var opNum = 0;
        using (var cmd = new OleDbCommand("SELECT [Номер операции] FROM [Операции] WHERE [ID] = ?", conn, tx))
        {
            cmd.Parameters.Add("?", OleDbType.Integer).Value = opId;
            var v = cmd.ExecuteScalar();
            opNum = v is null or DBNull ? 0 : Convert.ToInt32(v);
        }

        return opNum == wantedNum ? opId : 0;
    }

    /// <summary>Объекты расходной фазы операции соединения — исходные части (с названиями).</summary>
    private List<SplitComponentInfo> ReadMergeComponents(OleDbConnection conn, OleDbTransaction? tx, int mergeOpId)
    {
        var list = new List<SplitComponentInfo>();

        // ID объектов расходной фазы (2-табличный джойн). ПОРЯДОК — по ID группы и БЕЗ ДУБЛЕЙ,
        // как в PhaseObjects и ReadComponents: по этому списку идут позиционные сопоставления,
        // а без сортировки порядок вообще не определён.
        var objIds = new List<int>();
        using (var cmd = new OleDbCommand(
            "SELECT gr.[Объект] AS Obj FROM [Фаза] AS ph " +
            "INNER JOIN [Группы] AS gr ON gr.[Фаза] = ph.[ID] " +
            "WHERE ph.[Операция] = ? AND ph.[Расход] = True ORDER BY gr.[ID]", conn, tx))
        {
            cmd.Parameters.Add("?", OleDbType.Integer).Value = mergeOpId;
            using var r = cmd.ExecuteReader();
            while (r.Read())
            {
                if (r["Obj"] is null or DBNull)
                {
                    continue;
                }

                var obj = Convert.ToInt32(r["Obj"]);
                if (!objIds.Contains(obj))
                {
                    objIds.Add(obj);
                }
            }
        }

        if (objIds.Count == 0)
        {
            return list;
        }

        var idList = string.Join(",", objIds);
        using (var cmd = new OleDbCommand(
            $"SELECT [ID], [Объект], {Measures.ColumnsSql()}, {ObjectTraits.CompositeOfObjectSql()}, {ObjectTraits.ComplexOfObjectSql()} " +
            $"FROM [Объекты] WHERE [ID] IN ({idList})", conn, tx))
        {
            using var r = cmd.ExecuteReader();
            while (r.Read())
            {
                var rf = r["Объект"] is null or DBNull ? 0 : Convert.ToInt32(r["Объект"]);
                // Величины по всем измерителям (этап 3, 27.09.2026).
                var values = Amounts.Read(r);
                list.Add(new SplitComponentInfo(
                    rf, string.Empty,
                    values.Qty, values.Mass, values.Sum,
                    r["Составной"] is not (null or DBNull) && Convert.ToBoolean(r["Составной"]),
                    r["Сложный"] is not (null or DBNull) && Convert.ToBoolean(r["Сложный"]),
                    r["ID"] is null or DBNull ? 0 : Convert.ToInt32(r["ID"]),
                    values));
            }
        }

        for (var i = 0; i < list.Count; i++)
        {
            list[i] = list[i] with { Name = ReadCatalogName(conn, tx, list[i].ObjRef) };
        }

        // ПОРЯДОК — ПО ФАЗЕ, А НЕ ПО ВОЛЕ ДВИЖКА. Запрос по «IN (…)» отдаёт строки в своём
        // порядке, и сортировка, поставленная выше, до результата не доходила: по этому
        // списку идут позиционные сопоставления, и порядок обязан совпадать с деревом.
        return objIds
            .Select(id => list.FirstOrDefault(c => c.SourceObjectId == id))
            .Where(c => c is not null)
            .Select(c => c!)
            .ToList();
    }

    private static string ReadCatalogName(OleDbConnection conn, OleDbTransaction? tx, int objRef)
    {
        using var cmd = new OleDbCommand(
            "SELECT [Название] FROM [Справочник объектов] WHERE [ID] = ?", conn, tx);
        cmd.Parameters.Add("?", OleDbType.Integer).Value = objRef;
        var v = cmd.ExecuteScalar();
        return v is null or DBNull ? string.Empty : v.ToString() ?? string.Empty;
    }

    /// <summary>Ссылка на справочник по названию: существующая либо новая (создаётся).</summary>
    private int EnsureCatalogRef(OleDbConnection conn, OleDbTransaction tx, string name)
        => EnsureCatalogRef(conn, tx, name, out _);

    /// <summary>
    /// То же, но с признаком «название ЗАВЕДЕНО ЭТИМ ВЫЗОВОМ». Признак нужен ЦЕНЕ: Система
    /// назначает её только названию, которого в справочнике до операции не было (правила «в»
    /// и «г», см. <see cref="WriteOperationPrices"/>); у прежнего названия цена своя, и
    /// операции её не переписывать.
    /// </summary>
    private int EnsureCatalogRef(OleDbConnection conn, OleDbTransaction tx, string name, out bool created)
    {
        const string CatalogObjects = "Справочник объектов";
        created = false;
        // Название вводит пользователь — нормализуем (обрезка, кратные пробелы, первая буква).
        name = TextNorm.Normalize(name);
        using (var cmd = new OleDbCommand($"SELECT [ID] FROM {Q(CatalogObjects)} WHERE [Название] = ?", conn, tx))
        {
            cmd.Parameters.Add("?", OleDbType.VarWChar).Value = name;
            var v = cmd.ExecuteScalar();
            if (v is not (null or DBNull))
            {
                return Convert.ToInt32(v);
            }
        }

        using (var ins = new OleDbCommand($"INSERT INTO {Q(CatalogObjects)} ([Название]) VALUES (?)", conn, tx))
        {
            ins.Parameters.Add("?", OleDbType.LongVarWChar).Value = name;
            ins.ExecuteNonQuery();
        }

        created = true;
        using var idCmd = new OleDbCommand("SELECT @@IDENTITY", conn, tx);
        return Convert.ToInt32(idCmd.ExecuteScalar());
    }

    /// <summary>ID служебных полей сторон сделки по стороне (см. DealParty) — на время жизни репозитория.</summary>
    private readonly Dictionary<bool, int> _dealPartyIds = new();

    /// <summary>
    /// ЗАПИСАТЬ СТОРОНУ СДЕЛКИ в фазу (решение пользователя, 08.09.2026): у прихода — ключ
    /// отправителя, у расхода — ключ получателя. Только по факту: плановые фазы стороны не
    /// пишут, их запишет актуализация. Поля ещё нет (база без фаз) — запись молча пропускается.
    /// </summary>
    private void WriteDealParty(OleDbConnection conn, OleDbTransaction tx, int phaseId, bool isExpense, int partySubjectId)
    {
        if (phaseId <= 0 || partySubjectId <= 0)
        {
            return;
        }

        if (!_dealPartyIds.TryGetValue(isExpense, out var fieldId))
        {
            using var find = new OleDbCommand(
                $"SELECT [ID] FROM [Поля фазы] WHERE [Название поля] = ? AND [Расходы] = {(isExpense ? "True" : "False")}",
                conn, tx);
            find.Parameters.Add("?", OleDbType.VarWChar).Value = DealParty.Name(isExpense);
            var v = find.ExecuteScalar();
            if (v is null or DBNull)
            {
                // ПОЛЯ ЕЩЁ НЕТ — ЗАВОДИМ ЗДЕСЬ ЖЕ, В ТОЙ ЖЕ ТРАНЗАКЦИИ: обычно его заводит первое
                // чтение полей фаз (EnsurePhaseServiceFields), но операция могла прийти раньше
                // любого окна с полями фаз. Второе соединение посреди записи ACE не терпит.
                int order;
                using (var last = new OleDbCommand(
                    $"SELECT MAX([Порядок]) FROM [Поля фазы] WHERE [Расходы] = {(isExpense ? "True" : "False")}", conn, tx))
                {
                    var m = last.ExecuteScalar();
                    order = m is null or DBNull ? 1 : Convert.ToInt32(m) + 1;
                }

                fieldId = InsertTx(conn, tx, "Поля фазы",
                    ("Название поля", OleDbType.VarWChar, DealParty.Name(isExpense)),
                    ("Расходы", OleDbType.Boolean, isExpense),
                    ("Порядок", OleDbType.Integer, order));
            }
            else
            {
                fieldId = Convert.ToInt32(v);
            }

            _dealPartyIds[isExpense] = fieldId;
        }

        InsertRowTx(conn, tx, "Значения фазы",
            ("Фаза", OleDbType.Integer, phaseId),
            ("Поле", OleDbType.Integer, fieldId),
            ("Значение", OleDbType.LongVarWChar, partySubjectId.ToString(System.Globalization.CultureInfo.InvariantCulture)));
    }

    private static void WritePhaseValues(OleDbConnection conn, OleDbTransaction tx, string table,
        int phaseId, IReadOnlyList<PhaseValueData> values)
    {
        foreach (var pv in values)
        {
            var val = TextNorm.Normalize(pv.Value);
            if (val.Length == 0) continue;
            InsertRowTx(conn, tx, table,
                ("Фаза", OleDbType.Integer, phaseId),
                ("Поле", OleDbType.Integer, pv.FieldId),
                ("Значение", OleDbType.LongVarWChar, val));
        }
    }

    private static void WriteOperationValues(OleDbConnection conn, OleDbTransaction tx, string table,
        int opId, IReadOnlyList<PhaseValueData> values)
    {
        foreach (var ov in values)
        {
            var val = TextNorm.Normalize(ov.Value);
            if (val.Length == 0) continue;
            InsertRowTx(conn, tx, table,
                ("Операция", OleDbType.Integer, opId),
                ("Поле", OleDbType.Integer, ov.FieldId),
                ("Значение", OleDbType.LongVarWChar, val));
        }
    }

    public int ModifyObjects(IReadOnlyList<ModifyObjectInput> items, DateTime registrationDate, DateTime operationTime,
        string? comment, IReadOnlyList<PhaseValueData> expensePhaseValues,
        IReadOnlyList<PhaseValueData> incomePhaseValues, IReadOnlyList<PhaseValueData> operationValues,
        IReadOnlyCollection<string>? createdNames = null, double addedWork = 0d, int? replacesOperationId = null,
        int? initiatorSubjectId = null)
    {
        const string TblObjects = "Объекты";
        const string TblOperations = "Операции";
        const string TblPhase = "Фаза";
        const string TblRecords = "Группы";
        const string TblPhaseValues = "Значения фазы";
        const string TblOperationValues = "Значения операции";
        const string CatalogObjects = "Справочник объектов";

        if (items is null || items.Count < 1)
        {
            throw new InvalidOperationException("Для изменения нужно выбрать хотя бы один объект.");
        }

        var regDate = registrationDate.AddTicks(-(registrationDate.Ticks % TimeSpan.TicksPerSecond));
        var opTime = operationTime.AddTicks(-(operationTime.Ticks % TimeSpan.TicksPerSecond));
        var isPlanned = opTime > regDate;
        var step = "старт";

        // ТРУД, ВЛОЖЕННЫЙ В САМОМ ИЗМЕНЕНИИ (строка «Работа выполнена»), — ПОРОВНУ МЕЖДУ ОБЪЕКТАМИ,
        // независимо от их числовых характеристик (решение пользователя): изменяли их всех, а
        // делить работу по массе или количеству тут не за что. Веса единичные; остаток от
        // округления, как и всюду, достаётся последней доле — сумма долей в точности равна
        // вписанному числу. Считается ОДИН РАЗ на всю операцию: и мир плановой копии, и
        // обычный мир берут доли отсюда (пути взаимоисключающие, удвоения быть не может).
        var addedShares = WorkTimeRule.Split(addedWork, Enumerable.Repeat(1d, items.Count).ToList());
        var blockId = 0;

        using var conn = OpenConnection();
        using var tx = BeginTx(conn);
        try
        {
            if (replacesOperationId is int original)
            {
                step = "отмена исправляемой операции";
                UndoLatestOperationTx(conn, tx, original, ModifyBlockAction, initiatorSubjectId);
            }

            step = "чтение объектов";
            var src = new Dictionary<int, (int Subj, int ObjRef, bool Composite, bool Complex,
                bool Planned, Amounts A, string Name, int? Contra,
                DateTime Created, Labor Work)>();
            var idList = string.Join(",", items.Select(i => i.SourceId));
            using (var cmd = new OleDbCommand(
                // Составность и вещественность — по эталону названия (снятие чтений из «Объектов»).
                $"SELECT o.[ID], o.[Субъект], o.[Объект], o.[Дата выбытия], " +
                $"{ObjectTraits.CompositeOfObjectSql("o.[Объект]")}, {ObjectTraits.ComplexOfObjectSql("o.[Объект]")}, " +
                $"o.[Плановый], {Measures.ColumnsSql("o")}, so.[Название], o.[Контрагент], " +
                $"o.[Дата создания], {Labor.ColumnsSql("o")} " +
                $"FROM {Q(TblObjects)} AS o INNER JOIN {Q(CatalogObjects)} AS so ON o.[Объект] = so.[ID] " +
                $"WHERE o.[ID] IN ({idList})", conn, tx))
            using (var r = cmd.ExecuteReader())
            {
                while (r.Read())
                {
                    if (r["Дата выбытия"] is not (null or DBNull))
                    {
                        throw new InvalidOperationException("Один из выбранных объектов уже выбыл. Операция невозможна.");
                    }

                    var id = Convert.ToInt32(r["ID"]);
                    src[id] = (
                        r["Субъект"] is null or DBNull ? 0 : Convert.ToInt32(r["Субъект"]),
                        r["Объект"] is null or DBNull ? 0 : Convert.ToInt32(r["Объект"]),
                        r["Составной"] is not (null or DBNull) && Convert.ToBoolean(r["Составной"]),
                        r["Сложный"] is not (null or DBNull) && Convert.ToBoolean(r["Сложный"]),
                        r["Плановый"] is not (null or DBNull) && Convert.ToBoolean(r["Плановый"]),
                        Amounts.Read(r),
                        r["Название"] is null or DBNull ? string.Empty : r["Название"].ToString() ?? string.Empty,
                        ToIntOrNull(r["Контрагент"]),
                        // СРОК планового объекта: и половинам служебного разделения, и
                        // результату он обязан достаться (см. ниже).
                        r["Дата создания"] is null or DBNull ? opTime : Convert.ToDateTime(r["Дата создания"]),
                        Labor.Read(r));
                }
            }

            if (src.Count != items.Count)
            {
                throw new InvalidOperationException("Некоторые из выбранных объектов не обнаружены. Обновите таблицу "
                    + "и повторите.");
            }

            // СВОЙСТВА РЕЗУЛЬТАТА (решение пользователя, 11.09.2026): у нового названия их выбирает
            // пользователь, «не известен» — как у исходного объекта. «Изменить» — исключение среди
            // порождающих операций: может объявить объект составным (из одной части) или сложным (из
            // одного вещества), но не понижает — составной не становится элементарным, сложный
            // простым (для этого объект расплавляют). Составной всегда сложный.
            var outFlags = new List<(bool Composite, bool Complex)>();
            foreach (var it in items)
            {
                var s = src[it.SourceId];
                var outComposite = it.Traits.Structure != ObjectTraits.Unknown ? it.Traits.Structure == 2 : s.Composite;
                var outComplex = outComposite && it.Traits.Structure == 2
                                 || (it.Traits.Matter != ObjectTraits.Unknown ? it.Traits.Matter == 2 : s.Complex);

                if (s.Composite && !outComposite)
                {
                    throw new AutoMergeStructureException(
                        $"«Изменить» не делает составной объект «{s.Name.Trim()}» элементарным – для этого объект нужно расплавить.");
                }

                if (s.Complex && !outComplex)
                {
                    throw new AutoMergeStructureException(
                        $"«Изменить» не делает сложный объект «{s.Name.Trim()}» простым – для этого объект нужно расплавить.");
                }

                outFlags.Add((outComposite, outComplex));
            }

            // СМЕНА ФОРМАТА – ТОЛЬКО МЕЖДУ ИЗМЕРИТЕЛЯМИ С ПРЯМОЙ ПАРОЙ КОЭФФИЦИЕНТА (решение пользователя,
            // 01.10.2026; страховка – окно проверяет то же): объём, длина и площадь между собой не
            // переводятся. Собственный измеритель исходного – по эталону названия («Фт»).
            foreach (var it in items)
            {
                var s = src[it.SourceId];
                if (MeasureOfObjectTx(conn, tx, s.ObjRef, s.A) is { } own
                    && MeasureConversion.ResultMeasure(it.Amounts) is { } target
                    && !MeasureConversion.Changes(own, target))
                {
                    throw new InvalidOperationException(MeasureConversion.FormatMessage(s.Name, own, target));
                }

                // ВЕЛИЧИНА ПО КОЭФФИЦИЕНТУ (решения пользователя, 12.10.2026): у прежнего названия коэффициент в новый формат
                // есть – новая величина равна взятой × коэффициент, если коэффициент этим действием не переписывается.
                if (MeasureOfObjectTx(conn, tx, s.ObjRef, s.A) is { IsMoney: false } own2
                    && MeasureConversion.ResultMeasure(it.Amounts) is { IsMoney: false } target2 && target2 != own2)
                {
                    var y = (it.Taken.IsEmpty ? s.A : it.Taken).Value(own2);
                    GuardModifyFactorTx(conn, tx, it.SourceId, s.ObjRef, own2, target2, y, it.Amounts.Value(target2), it.Name ?? s.Name);
                }
            }

            // ДВА МИРА. Операция, датированная будущим (время операции позже времени
            // регистрации), фактические объекты НЕ ТРОГАЕТ вовсе: ни расхода, ни прихода,
            // ни «Наличия». Вместо изменения пишется одна операция — появление плановых
            // объектов ПО ОБРАЗЦУ выбранных, со свойствами, которые задал пользователь.
            //
            // Никакой особой логики у планового мира больше нет: дальше эти объекты живут
            // по обычным правилам. Разделения на «копию» и «изменение копии» тоже нет —
            // это плодило бы пустое изменение «объект стал сам собой».
            //
            // ВАЖНО: это переход ИЗ фактического мира В плановый. Если объекты уже
            // плановые, операция идёт обычным порядком — внутри планового мира. У
            // плановых объектов время операции почти всегда позже регистрации (план ведь
            // в будущем), и без этой проверки любое изменение плана превращалось бы в
            // создание копии вместо правки. Разряды в одной операции не смешиваются,
            // поэтому достаточно посмотреть на любой источник.
            var toPlannedWorld = isPlanned && !src.Values.Any(v => v.Planned);

            // РАСКЛАДКА ЧАСТЕЙ — ДО ВСЯКОЙ ЗАПИСИ (тем же порядком, что и у сборки, см.
            // MergeObjectParts): изменить можно не весь объект, а его часть, и в операцию
            // идёт именно она. Считается это раньше самих записей, потому что в операции
            // участвует ВЗЯТАЯ ЧАСТЬ, а не весь объект, — и ЦЕНА считается по ней же.
            var takenOf = new List<TakenPart>();
            foreach (var it in items)
            {
                var s = src[it.SourceId];

                // Взятое и остаток — общим расчётом изъятия части (см. PlanWithdrawal).
                var sourceAmounts = s.A;
                var w = PlanWithdrawal(conn, tx, s.ObjRef, sourceAmounts, it.Taken); // по всем измерителям (этап 3)
                var takenAmounts = w.Taken;
                var rem = w.Remainder;

                var split = !it.WholeObject && w.HasRemainder;
                if (split)
                {
                    ForbidPartialComposite(conn, tx, s.ObjRef, s.Composite, sourceAmounts, takenAmounts);
                }

                // ДОЛЯ ВЗЯТОГО — СЧИТАЕТСЯ ЗДЕСЬ, ДО ВОЗМОЖНОГО ОБНУЛЕНИЯ МАССЫ. По ней
                // делится рабочее время. Считать её позже нельзя: у весового объекта, чью
                // массу пришлось обнулить (см. zeroMass ниже), делить было бы уже нечего —
                // все показатели нули, — и весь труд молча достался бы остатку.
                var shareOf = WorkMeasure(takenAmounts, rem);
                var share = !split || shareOf.Whole == 0d ? 1d : shareOf.Part / shareOf.Whole;

                // Массы может не хватить обеим половинам хотя бы на 0,0001 — тогда сперва
                // служебное «Изменить» обнуляет её, и делится уже нуль.
                var zeroMass = split ? TooSmallToSplit(sourceAmounts) : Array.Empty<Measure>();
                if (zeroMass.Count > 0)
                {
                    takenAmounts = ZeroOut(takenAmounts, zeroMass);
                    rem = ZeroOut(rem, zeroMass);
                }

                takenOf.Add(new TakenPart(it.SourceId, split, split ? takenAmounts : sourceAmounts, rem, zeroMass, share));
            }

            // Названия объектов на выходе заводятся ДО всех прочих записей: с них начинается
            // ЦЕНА, а она пишется первой. Название не задано — остаётся прежним, и цена, само
            // собой, тоже прежняя (правило «в»).
            // АБСТРАКТНЫЙ ФОРМАТ (решение пользователя, 04.10.2026): только с одноимёнными, переименование –
            // в несуществующее название, формат не меняется ни туда, ни обратно.
            step = "абстрактный формат";
            var stampAbstract = CheckAbstractModify(conn, tx,
                items.Select((x, k) => (k, src[x.SourceId].ObjRef, src[x.SourceId].Name, x.Name, x.Traits.Format)).ToList(),
                createdNames);

            // СУБЪЕКТНЫЙ ФОРМАТ (решение пользователя, 05.10.2026): только Рв, название – из «Свойств субъектов».
            CheckSubjectModify(conn, tx,
                items.Select(x => (src[x.SourceId].ObjRef, src[x.SourceId].Name, x.Name, src[x.SourceId].A, x.Amounts, x.Traits.Format)).ToList());

            step = "названия";
            var outRefs = new List<(int Ref, bool IsNew)>();
            for (var k = 0; k < items.Count; k++)
            {
                var it = items[k];
                if (string.IsNullOrWhiteSpace(it.Name))
                {
                    outRefs.Add((src[it.SourceId].ObjRef, false));
                    continue;
                }

                var itemRef = EnsureCatalogRef(conn, tx, it.Name.Trim(), out var itemIsNew);
                outRefs.Add((itemRef, IsNewCatalogName(it.Name.Trim(), itemIsNew, createdNames)));

                // Новое название абстрактного – абстрактное: по числам (количество) запись сочла бы его штучным.
                if (stampAbstract.Contains(k))
                {
                    StampAbstract(conn, tx, itemRef);
                }
            }

            // ЦЕНА — ПЕРВОЙ ЗАПИСЬЮ ОПЕРАЦИИ: у изменённого объекта ЦЕНА ИСХОДНОГО. Вещь
            // осталась той же, изменились её свойства; переоценивать её Система не берётся.
            // Пишется цена лишь названиям, заведённым этим самым изменением (правила «в» и «г»).
            //
            // ПЕРЕХОД ФАКТА В ПЛАН цены не назначает: там не изменение, а плановая копия по
            // образцу (служебное «Добавить», Номер 1) — исходный объект остаётся на месте, а
            // цену объекту, которого ещё нет, определяет пользователь.
            //
            // БЛОК — ПРЕЖДЕ ЦЕНЫ: строка «Архива цен» ссылается на него (решение пользователя,
            // 13.09.2026), а сам блок от цены не зависит ничем.
            if (!toPlannedWorld)
            {
                step = "блок";
                blockId = InsertTx(conn, tx, "Операционные блоки",
                    ("Дата регистрации", OleDbType.DBTimeStamp, regDate),
                    ("Действие", OleDbType.Integer, ModifyBlockAction)); // «Изменить» (было 7); от «Переместить» – 22 (11.10.2026)
            }

            step = "цена";
            if (!toPlannedWorld)
            {
                var priceRefs = items.Select(x => src[x.SourceId].ObjRef)
                    .Concat(outRefs.Select(o => o.Ref)).ToList();

                // ОДНО НОВОЕ НАЗВАНИЕ НА НЕСКОЛЬКО ИЗМЕНЯЕМЫХ ОБЪЕКТОВ: цена у названия одна,
                // а исходных цен несколько, и какая из них верна, знает только пользователь.
                // Таким названиям не пишем ничего — то же правило, что и при нескольких
                // выходах у прочих операций (см. WriteOperationPrices).
                var repeated = outRefs.GroupBy(o => o.Ref).Where(g => g.Count() > 1)
                    .Select(g => g.Key).ToHashSet();

                if (ReadPriceInfo(conn, tx, priceRefs) is { } priceInfo)
                {
                    for (var i = 0; i < items.Count; i++)
                    {
                        if (repeated.Contains(outRefs[i].Ref))
                        {
                            continue;
                        }

                        var it = items[i];
                        var priceSrc = src[it.SourceId];
                        var t = takenOf[i];

                        // В операции участвует ВЗЯТАЯ ЧАСТЬ: по ней и стоимость. Величины — по всем измерителям
                        // (этап 6 «новых измерителей», 02.10.2026): тройка теряла объём, длину и площадь.
                        WriteOperationPrices(conn, tx, priceInfo,
                            new[] { (priceSrc.ObjRef, t.Taken.ZerosToNull()) },
                            new[] { (outRefs[i].Ref, outRefs[i].IsNew, it.Amounts.ZerosToNull()) },
                            inheritPrice: true, regDate, blockId);
                    }
                }
            }

            if (toPlannedWorld)
            {
                step = "блок";
                var planBlockId = InsertTx(conn, tx, "Операционные блоки",
                    ("Дата регистрации", OleDbType.DBTimeStamp, regDate),
                    ("Действие", OleDbType.Integer, 1));

                step = "операция";
                var planOpId = InsertTx(conn, tx, TblOperations,
                    ("Блок", OleDbType.Integer, planBlockId),
                    // Переход факта в план — служебное «Добавить» (№ 1): отдельного номера у
                    // создания плановой копии нет, планирование видно по значку.
                    ("Номер операции", OleDbType.Integer, 1),
                    ("Создание", OleDbType.Integer, 0),
                    ("Инициатор", OleDbType.Integer,
                        InitiatorOr(0, src.Values.Select(v => v.Subj))),
                    ("Плановая", OleDbType.Boolean, true),
                    ("Комментарий", OleDbType.LongVarWChar,
                        string.IsNullOrWhiteSpace(comment)
                            // Умолчание служебного случая «Плановая копия» — то же, что у
                            // плановой копии в других операциях: случай один, текст один.
                            // ЧИСЛО ОБЪЕКТОВ БОЛЬШЕ НЕ РАЗБИРАЕМ: текст настраивается в
                            // «Умолчаниях» одной строкой, и единственного числа у него быть
                            // не может (решение пользователя) — множественное верно и для
                            // одного объекта.
                            ? OperationDefaults.ForService(1, "Плановая копия",
                                "[Плановые объекты по образцу]")
                            : TextNorm.Normalize(comment)));

                step = "фаза-приход";
                var planPhaseId = InsertTx(conn, tx, TblPhase,
                    ("Операция", OleDbType.Integer, planOpId), ("Расход", OleDbType.Boolean, false));

                var planCreated = new List<(int Id, int Subj, int ObjRef, Amounts A)>();
                for (var i = 0; i < items.Count; i++)
                {
                    var it = items[i];
                    var s = src[it.SourceId];
                    var objRef = outRefs[i].Ref;

                    var planObjId = InsertTx(conn, tx, TblObjects, ObjectFields(it.Amounts,
                        ("Субъект", OleDbType.Integer, s.Subj),
                        ("Объект", OleDbType.Integer, objRef),
                        ("Дата создания", OleDbType.DBTimeStamp, opTime),
                        // Плановая копия по образцу фактического: ПВ И ОВ ФАКТА НЕ ПЕРЕНОСЯТСЯ (решение пользователя,
                        // 18.10.2026; прежде переносились – факт оставался со своим трудом, и он удваивался); заданное в окне
                        // – задаётся (это правка, а не перенос). Доля «Работы выполнена» – операцией «Начислить труд» (34)
                        // в конце блока (15.10.2026).
                        (WorkTimeRule.Column, OleDbType.Double,
                            it.Labor is { } l0 ? l0 : it.WorkTime is double w0 ? Labor.Zero.EditTo(w0) : Labor.Zero),
                        ("Составной", OleDbType.Boolean, outFlags[i].Composite),
                        ("Сложный", OleDbType.Boolean, outFlags[i].Complex),
                        ("Плановый", OleDbType.Boolean, true)));

                    InsertRowTx(conn, tx, TblRecords,
                        ("Фаза", OleDbType.Integer, planPhaseId), ("Объект", OleDbType.Integer, planObjId));

                    planCreated.Add((planObjId, s.Subj, objRef, it.Amounts.NullsToZero()));
                    CreditLabour(tx, s.Subj, planObjId, addedShares[i]);   // «Работа выполнена» – в Ов субъекта (08.10.2026)
                }

                WritePhaseValues(conn, tx, TblPhaseValues, planPhaseId, incomePhaseValues);
                WriteOperationValues(conn, tx, TblOperationValues, planOpId, operationValues);

                step = "авто-соединение";
                foreach (var c in planCreated)
                {
                    MergeIdentical(conn, tx, c.Subj, planBlockId, regDate, c.Id, c.ObjRef, opTime,
                        c.A, isFuture: true);
                }

                // Новые объекты операции ищут двойников для резерва (решение пользователя, 17.09.2026).
                AutoReserveOfBlock(conn, tx, planBlockId);

                ApplyStagedFactorsTx(conn, tx);   // коэффициент, вычисленный окном, – в транзакции операции (08.10.2026)
                CommitTx(conn, tx);
                return planBlockId;
            }

            // (а) Изменить можно не весь объект, а его часть: тогда объект сначала делится
            // служебным «Разрезать» (Номер 3) на изменяемую часть и остаток. Остаток
            // сохраняет прежние свойства и разряд, меняется только отделённая часть.
            var effective = new List<int>();

            // РАБОЧЕЕ ВРЕМЯ ТОГО, ЧТО РЕАЛЬНО ИЗМЕНЯЕТСЯ — по порядку items. У целого объекта
            // это его собственное время; у отделённой части — её доля (остаток унёс свою).
            // Без этого списка изменённая часть получила бы труд ЦЕЛОГО, и он удвоился бы.
            var effectiveWork = new List<Labor>();
            for (var i = 0; i < items.Count; i++)
            {
                var it = items[i];
                var t = takenOf[i];
                var s = src[it.SourceId];
                var oid = it.SourceId;
                var itemWork = s.Work;

                if (t.Split)
                {
                    // Массы может не хватить обеим половинам хотя бы на 0,0001 — тогда
                    // сперва служебное «Изменить» обнуляет её (см. раздел о сохранении
                    // массы), и делится уже нуль.
                    // ИЗМЕРИТЕЛЬ ЧИТАЕМ ДО ОБНУЛЕНИЯ МАССЫ: после него у весового объекта
                    // массы уже нет, и он ошибочно сошёл бы за штучный (номер 4 вместо 3).
                    var splitNum = SplitOpNumber(IsPieceObjectTx(conn, tx, oid));

                    if (t.ZeroMass)
                    {
                        step = "авто-изменение (обнуление массы)";
                        oid = AutoZeroMass(conn, tx, blockId, oid, opTime, s.Planned || isPlanned, t.Zeroed);
                    }

                    step = "разделение";
                    var splitOpId = InsertTx(conn, tx, TblOperations,
                        ("Блок", OleDbType.Integer, blockId),
                        ("Номер операции", OleDbType.Integer, splitNum),
                        ("Создание", OleDbType.Integer, 1), // 1 — авто-создание (в составе изменения)
                        ("Плановая", OleDbType.Boolean, s.Planned || isPlanned),
                        ("Комментарий", OleDbType.LongVarWChar, OperationDefaults.ForService(splitNum, "Разделение при изъятии", SplitOpFallback(splitNum))));

                    var splitExpense = InsertTx(conn, tx, TblPhase,
                        ("Операция", OleDbType.Integer, splitOpId), ("Расход", OleDbType.Boolean, true));
                    InsertRowTx(conn, tx, TblRecords,
                        ("Фаза", OleDbType.Integer, splitExpense), ("Объект", OleDbType.Integer, oid));
                    SetDeparted(conn, tx, TblObjects, oid, opTime);

                    var splitIncome = InsertTx(conn, tx, TblPhase,
                        ("Операция", OleDbType.Integer, splitOpId), ("Расход", OleDbType.Boolean, false));

                    // СРОК ПЛАНОВОГО ОБЪЕКТА СОХРАНЯЕТСЯ. Время операции у просроченного плана
                    // не совпадает со сроком, и подмена молча делала просроченное обязательство
                    // «своевременным», а его половину пары — ненаходимой (поиск пары сверяет
                    // срок с точностью ±1 с).
                    // ТОЛЬКО У ИСХОДНО ПЛАНОВОГО. Если плановым объект становится ЗДЕСЬ (операция
                    // датирована будущим), его срок — это как раз время операции, а «Дата создания»
                    // фактического источника лежит в прошлом.
                    var planCreated = s.Planned ? s.Created : opTime;

                    // РАБОЧЕЕ ВРЕМЯ ДЕЛИТСЯ ВМЕСТЕ С ОБЪЕКТОМ, пропорционально измерителю
                    // (правило «б»): труд, вложенный в целое, распределяется по частям, а не
                    // достаётся одной из них и не пропадает. Доля посчитана ВЫШЕ, до
                    // обнуления массы. Остаток получает ровно то, что не ушло с отделённой
                    // частью, — так сумма частей равна исходному труду и после округления.
                    var partWork = s.Work.Times(t.Share);
                    var restWork = s.Work - partWork;

                    var partId = InsertTx(conn, tx, TblObjects, ObjectFields(t.Taken,
                        ("Субъект", OleDbType.Integer, s.Subj),
                        ("Объект", OleDbType.Integer, s.ObjRef),
                        ("Дата создания", OleDbType.DBTimeStamp, planCreated),
                        (WorkTimeRule.Column, OleDbType.Double, partWork),
                        ("Составной", OleDbType.Boolean, s.Composite),
                        ("Сложный", OleDbType.Boolean, s.Complex),
                        ("Плановый", OleDbType.Boolean, s.Planned || isPlanned),
                        // КОНТРАГЕНТ ОБЕИМ ПОЛОВИНАМ. Обе остаются частями того же обязательства;
                        // без этого НЕТРОНУТЫЙ ОСТАТОК оставался плановым, но переставал быть
                        // обещанным — то есть «Изменить» рвало обязательство с другого конца.
                        ("Контрагент", OleDbType.Integer, s.Contra)));
                    InsertRowTx(conn, tx, TblRecords,
                        ("Фаза", OleDbType.Integer, splitIncome), ("Объект", OleDbType.Integer, partId));

                    var remId = InsertTx(conn, tx, TblObjects, ObjectFields(t.Rem,
                        ("Субъект", OleDbType.Integer, s.Subj),
                        ("Объект", OleDbType.Integer, s.ObjRef),
                        ("Дата создания", OleDbType.DBTimeStamp, planCreated),
                        (WorkTimeRule.Column, OleDbType.Double, restWork),
                        ("Составной", OleDbType.Boolean, s.Composite),
                        ("Сложный", OleDbType.Boolean, s.Complex),
                        ("Плановый", OleDbType.Boolean, s.Planned || isPlanned),
                        // КОНТРАГЕНТ ОБЕИМ ПОЛОВИНАМ. Обе остаются частями того же обязательства;
                        // без этого НЕТРОНУТЫЙ ОСТАТОК оставался плановым, но переставал быть
                        // обещанным — то есть «Изменить» рвало обязательство с другого конца.
                        ("Контрагент", OleDbType.Integer, s.Contra)));
                    InsertRowTx(conn, tx, TblRecords,
                        ("Фаза", OleDbType.Integer, splitIncome), ("Объект", OleDbType.Integer, remId));

                    // Партии кучи: взятые — под отделённую часть, прочие — под остаток (см. Lots).
                    TakeLots(conn, tx, oid, partId, remId, opTime);

                    // РЕЗЕРВ ОСТАЁТСЯ У ОСТАТКА (решение пользователя, 12.09.2026, п. 11 ТЗ):
                    // изъятие части резерва не снимает — меняется лишь то, на чём он держится.
                    // Изменяемая часть уходит свободной, а основание делится по остатку.
                    MoveReserveToRemainder(conn, tx, blockId, oid, remId, opTime);

                    // Дальше изменяется отделённая часть — и труд у неё теперь свой.
                    oid = partId;
                    itemWork = partWork;
                }

                effective.Add(oid);
                effectiveWork.Add(itemWork);
            }

            // (б) ВЕЛИЧИНА МЕНЯЕТСЯ УДАЛЕНИЕМ И ДОБАВЛЕНИЕМ (решение пользователя, 11.09.2026; см.
            // AccessReferenceRepository.ModifyAmount.cs). Сравнивается то, что реально изменяется
            // (взятая в «Было» часть), в одном измерителе. МЕНЬШЕ — излишек удаляется ЗДЕСЬ, до
            // изменения, и дальше изменяется остаток; БОЛЬШЕ — изменённый объект пишется с прежней
            // величиной, а недостающее добавляется после изменения (см. (в)).
            var baseAmount = new List<Amounts>();
            var missing = new List<Amounts?>();
            for (var i = 0; i < items.Count; i++)
            {
                var it = items[i];
                var t = takenOf[i];
                var s = src[it.SourceId];
                var change = AmountChangeOf(t.Taken, it.Amounts);
                if (change is null || change.Value.Sign == 0)
                {
                    baseAmount.Add(it.Amounts);
                    missing.Add(null);
                    continue;
                }

                var c = change.Value;
                var unit = c.Unit;

                // ПЕРЕИМЕНОВАНИЕ – ПРЕВРАЩЕНИЕ (решения пользователя, 22.10.2026: «удаляться должно лишь в случае сохранения названия»;
                // увеличение – тоже, без «Добавить»): было два стула, стал один «Мебельный набор» – оба вошли в него; излишек не
                // удаляется и недостающее не добавляется – взятое целиком становится новым объектом с новой величиной, Труд – весь.
                if (outRefs[i].Ref != s.ObjRef)
                {
                    baseAmount.Add(it.Amounts);
                    missing.Add(null);
                    continue;
                }

                if (c.Sign < 0)
                {
                    // Излишек и остаток — в измерителе; прочие показатели у обеих половин прежние
                    // (сопутствующие числа составного). Количество — только у штучного (по формату
                    // эталона): у прочих его нет (решение пользователя, 26.09.2026).
                    var pieceFormat = IsPieceFormatTx(conn, tx, s.ObjRef, t.Taken);
                    var excess = t.Taken.With(unit, -c.Diff);
                    var rest = t.Taken.With(unit, it.Amounts[unit]);
                    if (!unit.IsPiece && !pieceFormat)
                    {
                        excess = excess.With(Measures.Qty, null);
                        rest = rest.With(Measures.Qty, null);
                    }

                    // Составной не режется и здесь: излишек у него — только целыми штуками.
                    ForbidPartialComposite(conn, tx, s.ObjRef, s.Composite, t.Taken, excess);

                    step = "авто-удаление излишка";
                    var beforeExcess = effective[i];
                    (effective[i], effectiveWork[i]) = AutoRemoveExcess(conn, tx, blockId, effective[i], s.Subj, s.ObjRef,
                        s.Composite, s.Complex, s.Planned || isPlanned, s.Planned ? s.Created : opTime, s.Contra,
                        piece: unit.IsPiece, effectiveWork[i], excess, rest, opTime);   // излишек уносит долю Труд (10.10.2026)

                    // Уменьшение величины пересоздаёт объект — ссылка резерва переходит на
                    // преемника (решение пользователя, 12.09.2026): объект тот же, стало меньше.
                    RepointReserve(conn, tx, beforeExcess, effective[i]);
                    baseAmount.Add(it.Amounts);
                    missing.Add(null);
                }
                else
                {
                    // Величина до добавления — прежняя в измерителе, прочие показатели новые.
                    baseAmount.Add(it.Amounts.With(unit, t.Taken[unit]));
                    missing.Add(Amounts.Single(unit, c.Diff));
                }
            }

            step = "операция";

            // Операция плановая, если она датирована будущим ИЛИ правит плановые объекты:
            // её результат тоже плановый и требует актуализации. Смешивать разряды в одной
            // операции нельзя (проверяется на экране выбора), поэтому достаточно «любой».
            var plannedOperation = isPlanned || src.Values.Any(v => v.Planned);

            // ОПЕРАЦИЯ НА КАЖДЫЙ ОБЪЕКТ (решение пользователя, 11.10.2026): окно правит несколько объектов разом, но каждое
            // изменение пишется своей операцией со своими фазами – в одном блоке («Отменить» снимает всё разом). Прежде одна
            // операция несла общий расход и общий приход, и кто чей предок, читалось по порядку строк; разные места
            // Системы читали его по-разному (тест 238, О4: «Разобрать» не находил частей).
            var created = new List<(int Id, int Subj, int ObjRef, Amounts A, bool Planned)>();

            // Названия, у которых пользователь снял резерв («Свободно»): авто-резервирование их не
            // трогает до следующей операции (решение пользователя, 17.09.2026).
            var freedNames = new HashSet<(int Subj, int ObjRef)>();
            for (var i = 0; i < items.Count; i++)
            {
                var it = items[i];
                var s = src[it.SourceId];

                step = "операция";
                var opId = InsertTx(conn, tx, TblOperations,
                    ("Блок", OleDbType.Integer, blockId),
                    ("Номер операции", OleDbType.Integer, 9), // «Изменить» (было 7)
                    ("Создание", OleDbType.Integer, 0),
                    ("Плановая", OleDbType.Boolean, plannedOperation),
                    ("Комментарий", OleDbType.LongVarWChar, UserComment(comment)));

                step = "фаза-расход";
                var expensePhaseId = InsertTx(conn, tx, TblPhase,
                    ("Операция", OleDbType.Integer, opId), ("Расход", OleDbType.Boolean, true));
                InsertRowTx(conn, tx, TblRecords,
                    ("Фаза", OleDbType.Integer, expensePhaseId), ("Объект", OleDbType.Integer, effective[i]));
                SetDeparted(conn, tx, TblObjects, effective[i], opTime);
                WritePhaseValues(conn, tx, TblPhaseValues, expensePhaseId, expensePhaseValues);

                step = "фаза-приход";
                var incomePhaseId = InsertTx(conn, tx, TblPhase,
                    ("Операция", OleDbType.Integer, opId), ("Расход", OleDbType.Boolean, false));

                // Название можно исправить: если такого объекта в справочнике нет, он туда
                // добавляется — но не здесь, а выше, вместе с ценой (см. outRefs). Пустое
                // название — прежнее.
                var objRef = outRefs[i].Ref;

                // Разряд потомка: у планового объекта потомок плановый. Фактический
                // объект тоже может породить плановый — если операция датирована будущим
                // (opTime > regDate). Обратно (плановый → фактический) нельзя: это только
                // через актуализацию.
                var newPlanned = s.Planned || isPlanned;

                // ВЕЛИЧИНА — ДО АВТО-ДОБАВЛЕНИЯ (см. (б)): при увеличении прибавку принесёт
                // служебное «Добавить» уже с новыми свойствами.
                var newId = InsertTx(conn, tx, TblObjects, ObjectFields(baseAmount[i],
                    ("Субъект", OleDbType.Integer, s.Subj),
                    ("Объект", OleDbType.Integer, objRef),
                    // У ПЛАНОВОГО ОБЪЕКТА «Дата создания» — ЭТО СРОК (см. выше про половины).
                    ("Дата создания", OleDbType.DBTimeStamp, s.Planned ? s.Created : opTime),
                    // РАБОЧЕЕ ВРЕМЯ: null во входе — «не трогать», то есть перенести прежнее.
                    // Именно так приходит окно, когда показ рабочего времени выключен: молчание
                    // окна не должно стирать вложенный труд. Заданное значение — новое.
                    //
                    // ПЛЮС ДОЛЯ ТРУДА, ВЛОЖЕННОГО В САМОЙ ЭТОЙ ОПЕРАЦИИ (строка «Работа выполнена»).
                    // Поля действуют СООБЩА (решение пользователя): «Рв» верхней таблицы задаёт
                    // объекту его собственное время, а эта доля прибавляется сверх него – операцией «Начислить труд» (34) в
                    // конце блока (15.10.2026). Доля
                    // достаётся ИЗМЕНЯЕМОМУ объекту; ОСТАТОК, отделённый служебным разрезанием
                    // выше, её не получает — работали над тем, что меняли (то же правило, что
                    // в «Разобрать» и «Разложить»).
                    (WorkTimeRule.Column, OleDbType.Double,
                        it.Labor is { } l1 ? l1 : it.WorkTime is double w1 ? effectiveWork[i].EditTo(w1) : effectiveWork[i]),
                    ("Составной", OleDbType.Boolean, outFlags[i].Composite),
                    ("Сложный", OleDbType.Boolean, outFlags[i].Complex),
                    ("Плановый", OleDbType.Boolean, newPlanned),
                    // «КОНТРАГЕНТ» ПЕРЕНОСИТСЯ, а при желании и ПРАВИТСЯ. Прежде он здесь не
                    // писался вовсе — и «Изменить» молча РАЗРЫВАЛО обязательство: объект
                    // оставался плановым, но переставал быть обещанным кому-то, а его половина
                    // пары оставалась сиротой. Хозяйственная жизнь требует и смены контрагента
                    // (долг переуступили) — для этого у входа есть Counterparty:
                    // null — оставить как есть, 0 — очистить, иначе — новый субъект.
                    // У ФАКТИЧЕСКОГО объекта поле всё равно пустое: его чистит сам InsertTx.
                    ("Контрагент", OleDbType.Integer,
                        (it.NewCounterpartyName is { Length: > 0 } newContra ? SubjectRefTx(conn, tx, newContra) : it.Counterparty)
                            is int nc ? (nc == 0 ? (object?)null : nc) : s.Contra)));
                InsertRowTx(conn, tx, TblRecords,
                    ("Фаза", OleDbType.Integer, incomePhaseId), ("Объект", OleDbType.Integer, newId));
                CreditLabour(tx, s.Subj, newId, addedShares[i]);   // «Работа выполнена» – в Ов субъекта (08.10.2026)
                // РЕЗЕРВ ПЕРЕХОДИТ К ИЗМЕНЁННОМУ ОБЪЕКТУ (решение пользователя, 12.09.2026,
                // п. 11 ТЗ): «Изменить» — тот же объект с другими свойствами, и отложен он
                // по-прежнему. Выбрано «Свободно» (п. 12 ТЗ) — резерв снимается у обеих
                // половин: у пары авто-изменением в этом же блоке.
                // СМЕНА НАЗВАНИЯ – ТОЖЕ УТЕРЯ РЕЗЕРВА (решение пользователя, 01.10.2026): пока вещь
                // сохраняет название, резерв остаётся; другое название – другая вещь, и её необязательство
                // удаляется (обязательство освобождается), как при «Свободно».
                if (it.FreeReserve || objRef != s.ObjRef)
                {
                    ReleasePartnerReserve(conn, tx, blockId, effective[i], opTime);
                    freedNames.Add((s.Subj, objRef));
                    freedNames.Add((s.Subj, s.ObjRef));
                }
                else
                {
                    RepointReserve(conn, tx, effective[i], newId);
                }

                // Величина — та, что записана выше (до авто-добавления): по ней авто-соединение
                // складывает объект с тёзкой.
                created.Add((newId, s.Subj, objRef, baseAmount[i].NullsToZero(), newPlanned));

                WritePhaseValues(conn, tx, TblPhaseValues, incomePhaseId, incomePhaseValues);
                WriteOperationValues(conn, tx, TblOperationValues, opId, operationValues);
            }

            // Авто-соединение: название теперь правится, и изменённый объект может совпасть
            // с уже имеющимся у того же субъекта. Объединяются только объекты одного
            // разряда, поэтому разряд передаётся тот, что получил новый объект.
            //
            // (в) НЕДОСТАЮЩЕЕ — служебным «Добавить» с НОВЫМИ свойствами ПОСЛЕ изменения (см. (б)),
            // и ОБЩЕЕ авто-соединение складывает его с изменённым в один объект: свойства у них
            // совпадают, у обязательств — и контрагент, и срок. Образец свойств — сам изменённый
            // объект, даже если он уже соединился с тёзкой.
            for (var i = 0; i < created.Count; i++)
            {
                var c = created[i];
                step = "авто-соединение";
                MergeIdentical(conn, tx, c.Subj, blockId, regDate, c.Id, c.ObjRef, opTime,
                    c.A, isFuture: c.Planned);

                if (missing[i] is not { } add)
                {
                    continue;
                }

                step = "авто-добавление недостающего";
                var addedId = AutoAddMissing(conn, tx, blockId, c.Id, add, opTime);
                // Величина добавки — по всем измерителям (этап 3, 27.09.2026): у прежней тройки то же.
                MergeIdentical(conn, tx, c.Subj, blockId, regDate, addedId, c.ObjRef, opTime,
                    add.NullsToZero(), isFuture: c.Planned);
            }

            step = "авто-резервирование";
            AutoReserveOfBlock(conn, tx, blockId, freedNames);

            ApplyStagedFactorsTx(conn, tx);   // коэффициент, вычисленный окном, – в транзакции операции (08.10.2026)
            CommitTx(conn, tx);
        }
        catch (Exception ex)
        {
            try { tx.Rollback(); } catch { /* игнорируем */ }
            throw ex is AutoMergeStructureException
                ? new AutoMergeStructureException(ex.Message)
                : StepError(step, ex);
        }

        return blockId;
    }

    private static int? ToIntOrNull(object? v) => v is null or DBNull ? null : Convert.ToInt32(v);
    private static double? ToDoubleOrNull(object? v) => v is null or DBNull ? null : Convert.ToDouble(v);

    /// <summary>
    /// Пометить объект выбывшим, записав МОМЕНТ выбытия.
    ///
    /// Прежде здесь был флаг «Наличие». Флаг говорил, что объекта больше нет, но не
    /// говорил КОГДА — и время приходилось выводить косвенно: из объектов, которые
    /// операция приходовала. Для операции без прихода (удаления) выводить было не из
    /// чего, и в ход шла дата регистрации блока — отсюда выбытие «не тем числом».
    /// Дата выбытия хранится прямо у объекта, симметрично дате создания: пусто — объект
    /// в наличии.
    /// </summary>
    /// <summary>Выбытие нескольких строк одним запросом (ускорение, 07.10.2026: авто-соединение выводит двоих сразу).</summary>
    private static void SetDeparted(OleDbConnection conn, OleDbTransaction tx, string table, DateTime when, params int[] ids)
    {
        using var cmd = new OleDbCommand(
            $"UPDATE {Q(table)} SET [Дата выбытия] = ? WHERE [ID] IN ({string.Join(", ", ids.Select(_ => "?"))})", conn, tx);
        cmd.Parameters.Add("?", OleDbType.DBTimeStamp).Value = when;
        foreach (var id in ids)
        {
            cmd.Parameters.Add("?", OleDbType.Integer).Value = id;
        }

        cmd.ExecuteNonQuery();
    }

    private static void SetDeparted(OleDbConnection conn, OleDbTransaction tx, string table, int id, DateTime when)
    {
        using var cmd = new OleDbCommand($"UPDATE {Q(table)} SET [Дата выбытия] = ? WHERE [ID] = ?", conn, tx);
        cmd.Parameters.Add("?", OleDbType.DBTimeStamp).Value = when;
        cmd.Parameters.Add("?", OleDbType.Integer).Value = id;
        cmd.ExecuteNonQuery();
    }

    /// <summary>
    /// ДАТА, ОКРУГЛЁННАЯ ДО СЕКУНДЫ. Обязательно для КАЖДОЙ даты, уходящей в базу: ACE не
    /// принимает <c>DBTimeStamp</c> с долями секунды и отвергает запись — «Data type mismatch
    /// in criteria expression», причём жалуется не на дату, а на всю команду. Правило общее
    /// для всей Системы.
    /// </summary>
    private static DateTime Sec(DateTime v) => v.AddTicks(-(v.Ticks % TimeSpan.TicksPerSecond));

    private sealed record ReplacementBlock(int Id);
    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<OleDbTransaction, ReplacementBlock> ReplacementBlocks = new();

    /// <summary>Вставка с явными типами параметров и возвратом автономера в транзакции.</summary>
    private static int InsertTx(OleDbConnection conn, OleDbTransaction tx, string tableName,
        params (string col, OleDbType type, object? val)[] fields)
    {
        // Отмена и новая операция исправления принадлежат одному блоку и транзакции.
        if (tableName == "Операционные блоки" && ReplacementBlocks.TryGetValue(tx, out var replacement))
        {
            using var update = new OleDbCommand("UPDATE [Операционные блоки] SET [Действие] = ?, [Дата регистрации] = ? WHERE [ID] = ?", conn, tx);
            update.Parameters.Add("?", OleDbType.Integer).Value = fields.First(f => f.col == "Действие").val;
            update.Parameters.Add("?", OleDbType.DBTimeStamp).Value = fields.First(f => f.col == "Дата регистрации").val;
            update.Parameters.Add("?", OleDbType.Integer).Value = replacement.Id;
            update.ExecuteNonQuery();
            MemoryOf(tx).ReserveBlock = replacement.Id;
            return replacement.Id;
        }
        var inserted = InsertCore(conn, tx, tableName, fields, returnId: true);
        if (tableName == "Операционные блоки")
            MemoryOf(tx).ReserveBlock = inserted;
        else if (tableName == "Операции")
            MemoryOf(tx).ReserveBlock = Convert.ToInt32(fields.First(f => f.col == "Блок").val);
        return inserted;
    }

    /// <summary>
    /// ВСТАВКА БЕЗ ЗАПРОСА АВТОНОМЕРА (ускорение, 07.10.2026): те же проверки и запись, что у
    /// <see cref="InsertTx"/>, но без «SELECT @@IDENTITY» – там, где номер новой строки не нужен («Группы»,
    /// значения фаз и операций, партии…). Каждая вставка экономит обращение к базе; при массовых действиях их
    /// сотни.
    /// </summary>
    private static void InsertRowTx(OleDbConnection conn, OleDbTransaction tx, string tableName,
        params (string col, OleDbType type, object? val)[] fields)
        => InsertCore(conn, tx, tableName, fields, returnId: false);

    private static int InsertCore(OleDbConnection conn, OleDbTransaction tx, string tableName,
        (string col, OleDbType type, object? val)[] fields, bool returnId)
    {
        ValidateSubjectFieldValue(conn, tx, tableName, fields);
        // Единственная законная отрицательная запись — ПЛАНОВОЕ УДАЛЕНИЕ: плановый объект
        // с отрицательным показателем (знак свидетельствует о будущем расходе). Такой объект
        // всегда помечается «Плановый» = true. Только для него снимаем защиту от отрицательных;
        // фактические объекты (Плановый=false) по-прежнему под охраной.
        var plannedNegativeAllowed =
            string.Equals(tableName, "Объекты", StringComparison.OrdinalIgnoreCase) &&
            fields.Any(f => string.Equals(f.col, "Плановый", StringComparison.OrdinalIgnoreCase)
                && f.val is bool b && b);

        // «КОНТРАГЕНТ» — ТОЛЬКО У ПЛАНОВОГО ОБЪЕКТА. Контрагент означает лицо, с которым есть
        // ОБЯЗАТЕЛЬСТВО; как только объект стал фактическим (актуализация исполнила обещание),
        // обязательства больше нет, и поле обязано быть пустым. От кого вещь пришла, рассказывает
        // ИСТОРИЯ объекта, а не это поле.
        //
        // Правило проведено ЗДЕСЬ, а не по каждому месту записи: фактические объекты рождаются
        // в полутора десятках мест (актуализация, авто-соединение, отмена, исправление…), и
        // достаточно забыть одно, чтобы у факта остался контрагент. Здесь же его не забудешь.
        fields = string.Equals(tableName, "Объекты", StringComparison.OrdinalIgnoreCase)
                 && !plannedNegativeAllowed
                 && fields.Any(f => string.Equals(f.col, "Плановый", StringComparison.OrdinalIgnoreCase))
            ? fields.Select(f => string.Equals(f.col, "Контрагент", StringComparison.OrdinalIgnoreCase)
                    ? (f.col, f.type, (object?)null)
                    : f).ToArray()
            : fields;

        // ЕДИНСТВО СВОЙСТВ ОДНОИМЁННЫХ ОБЪЕКТОВ. В Системе название объекта — это его
        // сущность: «Ящик» обязан всюду означать одно и то же. Поэтому двух ЖИВЫХ объектов
        // с одним названием, но РАЗНЫМИ свойствами, быть не может. Проверка — здесь же, в
        // единой точке записи, по той же причине, что и правило «Контрагента»: объекты
        // рождаются в полутора десятках мест, и достаточно забыть одно.
        // Порядок проверок: сначала числа, потом название. Отрицательное значение — признак
        // сбоя алгоритма, и сообщать о нём надо именно как о нём, а не как о тёзке.
        fields = ExpandLabor(tableName, fields);

        // ОПЕРАТОР, ЗАПИСАВШИЙ ОБЪЕКТ (регистрация, решение пользователя, 24.10.2026) – здесь же, в единой точке записи: объекты
        // рождаются в десятках мест. Никто не вошёл (тесты, запись при запуске) – поле пусто.
        if (Operators.CurrentId is int operatorId
            && string.Equals(tableName, "Объекты", StringComparison.OrdinalIgnoreCase)
            && !fields.Any(f => string.Equals(f.col, Operators.Column, StringComparison.OrdinalIgnoreCase)))
        {
            fields = fields.Append((Operators.Column, OleDbType.Integer, (object?)operatorId)).ToArray();
        }

        foreach (var f in fields)
        {
            GuardNonNegative(tableName, f.col, f.val, plannedNegativeAllowed);
        }

        GuardSameNameProperties(conn, tx, tableName, fields);

        // «СОСТАВНОЙ»/«СЛОЖНЫЙ» — СВЕДЕНИЯ ДЛЯ ЭТАЛОНА, А НЕ СТОЛБЦЫ (решение пользователя,
        // 11.09.2026). Операции по-прежнему сообщают их вместе с объектом: точка записи сверила их
        // со «Справочником объектов» и вписала туда то, что стало известно (строкой выше). В таблицу
        // объектов они не идут: таких столбцов у неё нет (удалены из эталона).
        if (string.Equals(tableName, "Объекты", StringComparison.OrdinalIgnoreCase))
        {
            fields = fields
                .Where(f => !string.Equals(f.col, ObjectTraits.CompositeColumn, StringComparison.OrdinalIgnoreCase)
                            && !string.Equals(f.col, ObjectTraits.ComplexColumn, StringComparison.OrdinalIgnoreCase)
                            // «Фт», выбранный пользователем, — тоже сведение для эталона (см. сверку).
                            && !string.Equals(f.col, ObjectTraits.Format, StringComparison.OrdinalIgnoreCase))
                .ToArray();
        }

        var cmd = conn.GetInsertCommand(tx, tableName, fields);
        for (var i = 0; i < fields.Length; i++)
        {
            cmd.Parameters[i].Value = fields[i].val ?? DBNull.Value;
        }

        cmd.ExecuteNonQuery();

        if (!returnId)
        {
            return 0;
        }

        int newId;
        using (var idCmd = new OleDbCommand("SELECT @@IDENTITY", conn, tx))
        {
            var result = idCmd.ExecuteScalar();
            newId = result is null or DBNull ? 0 : Convert.ToInt32(result);
        }

        NoteServiceRow(tx, tableName, fields, newId);
        return newId;
    }

    /// <summary>
    /// СВОЙСТВА СЛУЖЕБНЫХ ОПЕРАЦИЙ ИЗ «УМОЛЧАНИЙ» (решение пользователя, 20.10.2026; прежде у служебных был только комментарий): точка
    /// записи запоминает служебную операцию (Создание ≠ 0) с её случаем – по последнему ForService с тем же текстом комментария – и её
    /// фазы; значения пишет общий шаг фиксации (<see cref="ApplyServiceDefaultsTx"/>). Мест записи служебных операций – десятки.
    /// </summary>
    private static void NoteServiceRow(OleDbTransaction tx, string tableName, (string col, OleDbType type, object? val)[] fields, int id)
    {
        if (id <= 0)
        {
            return;
        }

        object? Val(string col) => fields.FirstOrDefault(f => string.Equals(f.col, col, StringComparison.OrdinalIgnoreCase)).val;
        if (string.Equals(tableName, "Операции", StringComparison.OrdinalIgnoreCase))
        {
            var auto = Val("Создание") is { } c and not DBNull && Convert.ToInt32(c) != 0;
            var service = AL.Services.OperationDefaults.TakeService(Val("Комментарий") is string s ? s : null);
            if (auto && service is { } sc)
            {
                MemoryOf(tx).ServiceOps[id] = sc;
            }
        }
        else if (string.Equals(tableName, "Фаза", StringComparison.OrdinalIgnoreCase)
                 && Val("Операция") is { } op and not DBNull && MemoryOf(tx).ServiceOps.ContainsKey(Convert.ToInt32(op)))
        {
            MemoryOf(tx).ServicePhases[id] = (Convert.ToInt32(op), Val("Расход") is bool e && e);
        }
    }

    /// <summary>Записать умолчания свойств служебных операций транзакции и их фаз – только незаполненные поля (см. NoteServiceRow).</summary>
    private static void ApplyServiceDefaultsTx(OleDbConnection conn, OleDbTransaction tx)
    {
        var memory = MemoryOf(tx);
        if (memory.ServiceOps.Count == 0)
        {
            return;
        }

        List<(int Id, string Name, bool? Expense)> Fields(string sql)
        {
            var list = new List<(int, string, bool?)>();
            using var cmd = new OleDbCommand(sql, conn, tx);
            using var r = cmd.ExecuteReader();
            while (r.Read())
            {
                var name = (r[1]?.ToString() ?? string.Empty).Trim();
                if (name.Length > 0)
                {
                    list.Add((Convert.ToInt32(r[0]), name, r.FieldCount > 2 && r[2] is bool b ? b : null));
                }
            }

            return list;
        }

        HashSet<int> Filled(string table, string owner, int id)
        {
            var set = new HashSet<int>();
            using var cmd = new OleDbCommand($"SELECT [Поле] FROM {Q(table)} WHERE {Q(owner)} = {id}", conn, tx);
            using var r = cmd.ExecuteReader();
            while (r.Read())
            {
                if (r[0] is not (null or DBNull))
                {
                    set.Add(Convert.ToInt32(r[0]));
                }
            }

            return set;
        }

        void Write(string table, string owner, int id, (int Number, string Case) sc, IEnumerable<(int Id, string Name, bool? Expense)> fields)
        {
            var filled = Filled(table, owner, id);
            var links = SubjectFieldIds(conn, tx, table == "Значения фазы" ? "Поля фазы" : "Поля операции");
            foreach (var f in fields.Where(f => !filled.Contains(f.Id)))
            {
                if (links.Contains(f.Id) && !AL.Services.UserSettings.HasDefault(
                        AL.Services.OperationDefaults.ServicePropertyKey(sc.Number, sc.Case, f.Name))) continue;
                var value = TextNorm.Normalize(AL.Services.OperationDefaults.ForServiceProperty(sc.Number, sc.Case, f.Name));
                if (value.Length > 0)
                {
                    InsertRowTx(conn, tx, table, (owner, OleDbType.Integer, id), ("Поле", OleDbType.Integer, f.Id),
                        ("Значение", OleDbType.LongVarWChar, value));
                }
            }
        }

        var opFields = Fields("SELECT [ID], [Название поля] FROM [Поля операции]");
        var phaseFields = Fields("SELECT [ID], [Название поля], [Расходы] FROM [Поля фазы]");
        foreach (var (opId, sc) in memory.ServiceOps)
        {
            Write("Значения операции", "Операция", opId, sc, opFields);
        }

        foreach (var (phaseId, (opId, expense)) in memory.ServicePhases)
        {
            Write("Значения фазы", "Фаза", phaseId, memory.ServiceOps[opId],
                phaseFields.Where(f => (f.Expense ?? false) == expense && !DealParty.IsParty(f.Name)));
        }

        memory.ServiceOps.Clear();
        memory.ServicePhases.Clear();
    }

    // ==================== Централизованная защита от отрицательных чисел ====================
    //
    // Однажды в базу попало отрицательное числовое значение объекта; воспроизвести не удалось,
    // но алгоритм какой-то операции, видимо, при определённых условиях пропускает отрицательное.
    // Здесь — общий предохранитель: ВСЕ пути записи объектов проходят через одни и те же помощники
    // (InsertTx, InsertReturningId, UpdateRow) плюс единичный «сырой» UPDATE суммы при разборке —
    // и каждый из них перед записью зовёт GuardNonNegative. Если охраняемому столбцу пытаются
    // записать отрицательное значение, бросаем исключение: транзакция откатывается, в базу НИЧЕГО
    // не попадает, а сообщение помогает найти сбойную операцию.

    /// <summary>
    /// ТРУД – ТРИ СТОЛБЦА (решения пользователя, 14.10.2026; <see cref="Labor"/>): значение поля «Труд» вставки объекта
    /// раскладывается на «Труд», «Потребленное время» и «Отработанное время». <see cref="Labor"/> несёт обе перенесённые
    /// величины; простое число – воздействие на пустом месте (плюс – Пв, минус – Ов). Так разница Пв − Ов равна Труду при
    /// всякой записи, сколько бы мест ни рождало объекты.
    /// </summary>
    private static (string col, OleDbType type, object? val)[] ExpandLabor(string tableName,
        (string col, OleDbType type, object? val)[] fields)
    {
        if (!string.Equals(tableName, "Объекты", StringComparison.OrdinalIgnoreCase))
        {
            return fields;
        }

        var i = Array.FindIndex(fields, f => string.Equals(f.col, WorkTimeRule.Column, StringComparison.OrdinalIgnoreCase));
        if (i < 0)
        {
            return fields;
        }

        var labor = fields[i].val switch
        {
            Labor l => l,
            null or DBNull => Labor.Zero,
            var v => Labor.Of(Convert.ToDouble(v)),
        };

        var result = fields
            .Where(f => !string.Equals(f.col, Labor.ConsumedColumn, StringComparison.OrdinalIgnoreCase)
                        && !string.Equals(f.col, Labor.SpentColumn, StringComparison.OrdinalIgnoreCase))
            .ToList();
        var at = result.FindIndex(f => string.Equals(f.col, WorkTimeRule.Column, StringComparison.OrdinalIgnoreCase));
        result[at] = (WorkTimeRule.Column, OleDbType.Double, labor.Work);
        result.Insert(at + 1, (Labor.ConsumedColumn, OleDbType.Double, labor.Consumed));
        result.Insert(at + 2, (Labor.SpentColumn, OleDbType.Double, labor.Spent));
        return result.ToArray();
    }

    /// <summary>Числовые показатели объектов, которым отрицательные значения запрещены.</summary>
    private static readonly HashSet<string> NonNegativeColumns =
        new(Measures.All.Select(m => m.Column), StringComparer.OrdinalIgnoreCase)
        {
            // ТРУДОВОГО ВРЕМЕНИ здесь нет (решение пользователя, 10.10.2026): у орудия оно отрицательное – отдало труд.
        };


    /// <summary>
    /// Отклонить запись отрицательного значения в охраняемый числовой столбец. Вызывается всеми
    /// путями записи перед добавлением параметра. Для неохраняемых столбцов и неотрицательных
    /// значений — ничего не делает.
    /// </summary>
    private static void GuardNonNegative(string tableName, string column, object? value,
        bool allowNegative = false)
    {
        if (!allowNegative && NonNegativeColumns.Contains(column) && IsNegativeNumber(value))
        {
            throw new InvalidOperationException(
                $"Отклонена запись отрицательного значения: «{column}» = {value} в "
                    + $"таблицу «{tableName}». Числовые показатели объектов (количество, "
                    + $"масса, сумма, трудовое время) не могут быть отрицательными. Операция отменена – "
                    + $"если это повторится, сообщите, при каком действии.");
        }
    }

    /// <summary>Значение — отрицательное число (любого числового типа)? Null/DBNull/текст — нет.</summary>
    private static bool IsNegativeNumber(object? value) => value switch
    {
        null or DBNull => false,
        sbyte v => v < 0,
        short v => v < 0,
        int v => v < 0,
        long v => v < 0,
        float v => v < 0f,
        double v => v < 0d,
        decimal v => v < 0m,
        _ => false
    };

    // ==================== Единство свойств одноимённых объектов ====================
    //
    // ПРАВИЛО. Название объекта в Системе — не подпись, а сущность. Если в базе живут
    // «Ящик» собранный (составной) и «Ящик» простой, то ни История, ни Вещественный
    // состав, ни цены не могут сказать, о чём идёт речь: одно название означает две
    // разные вещи. Поэтому Система обязана не допускать появления одноимённых объектов
    // с разными свойствами — операция, которая пытается такой объект породить,
    // запрещается целиком (транзакция откатывается), а пользователю предлагается
    // переименовать объект.
    //
    // ЧТО СЧИТАЕТСЯ СВОЙСТВАМИ. Только неизменяемая природа объекта, а не его текущая
    // величина:
    //   • «Составной» — собран ли объект из других объектов;
    //   • «Сложный»   — состоит ли из нескольких веществ;
    //   • ИЗМЕРИТЕЛЬ  — штучный / весовой / денежный.
    // Количество, масса и номинал СРАВНИВАТЬСЯ НЕ МОГУТ: одноимённые объекты как раз и
    // отличаются величиной (для того и существует авто-соединение). Сравнивается лишь
    // то, КАКИМ полем объект задан, — это и есть измеритель.
    //
    // ПОЧЕМУ ПРОВЕРКА ЗДЕСЬ. InsertTx — единственная дверь, через которую объект попадает
    // в таблицу «Объекты». Правило поставлено при входе в дверь и потому действует во ВСЕХ
    // операциях без исключения: добавление, сборка, разрезание, разделение, разборка,
    // сплавление, расплавление, разложение, изменение, актуализация, передача, обмен,
    // одалживание, возврат, исправление, отмена, авто-соединение и служебные разрезания.
    //
    // ПОЧЕМУ НЕ ЛОВИТ САМ СЕБЯ. Операция, изменяющая свойства объекта, сначала выводит
    // исходный объект из обращения (проставляет «Дату выбытия»), и лишь затем записывает
    // результат. Проверка смотрит только на ЖИВЫЕ объекты («Дата выбытия» пуста), поэтому
    // прежнее состояние того же самого объекта ей не мешает; мешает только ЧУЖОЙ тёзка.
    //
    // ГДЕ ИСХОДНЫЙ ОБЪЕКТ ОСТАЁТСЯ ЖИВЫМ — а таких мест четыре (плановая копия при передаче
    // будущей датой, плановое выбытие, плановое удаление части, изменение будущей датой) —
    // новый объект ВСЕГДА пишется с признаками источника либо с признаками ОБРАЗЦА
    // (см. SampleObjectFlags), то есть заведомо совпадает с ним. Плановый объект не
    // расходует фактический: они сосуществуют одноимённо и обязаны быть одинаковы.
    //
    // ЗНАК НЕ СЧИТАЕТСЯ РАЗЛИЧИЕМ: у планового удаления показатель отрицательный, измеритель
    // тот же. ВЕЛИЧИНА ТЕМ БОЛЕЕ: одноимённые объекты именно ею и отличаются.
    //
    // СТАРЫЕ БАЗЫ. Правило запрещает СОЗДАВАТЬ нарушение, но не чинит уже созданное: если в
    // базе с прежних времён лежат два одноимённых объекта разного устройства, любая операция
    // с этим названием будет отвергнута, пока пользователь не переименует один из них
    // («Изменить» с новым названием проходит: старый объект выбывает, а новое название
    // проверяется само по себе).

    /// <summary>
    /// СВОЙСТВА НАЗВАНИЙ — для «Справочника объектов» и окна «Добавить». Свойства принадлежат
    /// НАЗВАНИЮ и записаны в ЭТАЛОНЕ — столбцах «Фт», «Сч», «Вщ» самого справочника (решение
    /// пользователя, 11.09.2026); объекты не перебираются. Возвращается по ссылке справочника:
    /// измеритель (0 штучный, 1 весовой, 2 денежный), «Составной» и «Сложный» (0 нет, 1 да).
    /// <b>−1 — НЕ ОПРЕДЕЛЕНО</b>: название ещё не воплощалось. Названия с пустым эталоном в
    /// словарь не попадают (кроме валют), и вызывающий показывает им знак вопроса.
    /// <para>
    /// <c>Live</c> — всегда «да»: свойства эталона не зависят от того, живы ли объекты, и по ним
    /// можно запрещать (точка записи сверяет именно с эталоном).
    /// </para>
    /// <para>
    /// Один запрос на весь справочник, а не по запросу на название.
    /// </para>
    /// </summary>
    public IReadOnlyDictionary<int, (int Measure, int Composite, int Complex, bool Live)> GetCatalogObjectTraits()
    {
        var map = new Dictionary<int, (int Measure, int Composite, int Complex, bool Live)>();

        try
        {
            using var conn = OpenConnection();

            using (var etalonCmd = new OleDbCommand(
                $"SELECT [ID], {Q(ObjectTraits.Format)}, {Q(ObjectTraits.Structure)}, {Q(ObjectTraits.Matter)} "
                    + $"FROM {Q(ObjectTraits.Table)}", conn))
            using (var er = etalonCmd.ExecuteReader())
            {
                while (er.Read())
                {
                    if (er[0] is null or DBNull)
                    {
                        continue;
                    }

                    var refId = Convert.ToInt32(er[0]);
                    var etalon = new ObjectTraitValues(TraitValue(er[1]), TraitValue(er[2]), TraitValue(er[3]));
                    if (etalon.IsEmpty)
                    {
                        continue;
                    }

                    map[refId] = (
                        // Абстрактный – свой код значка (6), величина у него в количестве (04.10.2026).
                        Measures.TypeCodeOfFormat(etalon.Format),
                        etalon.Structure == ObjectTraits.Unknown ? -1 : (etalon.Structure == 2 ? 1 : 0),
                        etalon.Matter == ObjectTraits.Unknown ? -1 : (etalon.Matter == 2 ? 1 : 0),
                        true);
                }
            }

            // ВАЛЮТА — ДЕНЕЖНАЯ И БЕЗ ЕДИНОГО ЭКЗЕМПЛЯРА. Имя, заведённое в допсправочнике
            // валют, денежное по самому этому факту: измеритель у него определён, и объектов
            // для этого не требуется. Прежде такое название стояло в справочнике с тремя
            // знаками вопроса, хотя окно «Добавить» уже предлагало ему один только номинал
            // (замечено пользователем) — справочник и форма говорили разное.
            //
            // Ставим ТОЛЬКО там, где измеритель неизвестен: живой одноимённый объект (мало ли
            // как он заведён) — свидетель более веский, чем метка допсправочника.
            var currencyNames = CurrencyNames(conn);
            foreach (var (refId, name) in CatalogObjectNamesByRef(conn))
            {
                if (!currencyNames.Contains(name))
                {
                    continue;
                }

                // ДЕНЕЖНЫЙ ОБЪЕКТ ВСЕГДА ПРОСТОЙ И ЭЛЕМЕНТАРНЫЙ (правило Системы, подтверждено
                // пользователем): деньги не собирают, не сплавляют и не переводят в них штучное
                // или весовое. Значит, у валютного названия известен не только измеритель, но и
                // оба признака — «Сч» и «Вщ» нет. Прежде рядом с денежным значком стояли два
                // вопроса: измеритель Система знала, а признаки считала неизвестными, хотя
                // выяснять тут нечего.
                //
                // ЖИВОЙ ОДНОИМЁННЫЙ ОБЪЕКТ ВСЁ РАВНО СИЛЬНЕЕ (0 — «нет» от него же): признаки
                // берём от него, а не от метки допсправочника; ставим свои только там, где
                // сведений не было вовсе (−1).
                if (map.TryGetValue(refId, out var had))
                {
                    map[refId] = (
                        had.Measure < 0 ? 2 : had.Measure,
                        had.Composite < 0 ? 0 : had.Composite,
                        had.Complex < 0 ? 0 : had.Complex,
                        had.Live);
                }
                else
                {
                    // Объектов под этим названием нет вовсе — всё известно из самой метки.
                    // Пометка «живой» здесь не значит объекта: она значит «сведения не от
                    // выбывшего», и запрещать по ним ничего нельзя.
                    map[refId] = (2, 0, 0, true);
                }
            }
        }
        catch
        {
            // не прочиталось — свойства просто не показываем
        }

        return map;
    }

    /// <summary>
    /// Запретить запись объекта, чьи свойства (формат, составность, вещественность) расходятся
    /// с ЭТАЛОНОМ названия в «Справочнике объектов», а неизвестные свойства эталона — записать
    /// (см. <see cref="ObjectTraits"/>). Для таблиц, отличных от «Объекты», — ничего не делает.
    /// </summary>
    private static void GuardSameNameProperties(OleDbConnection conn, OleDbTransaction tx,
        string tableName, (string col, OleDbType type, object? val)[] fields)
    {
        if (!string.Equals(tableName, "Объекты", StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        // Ссылка на справочник названий. Нет ссылки — сравнивать не с чем.
        var objRef = FieldAsInt(fields, "Объект");
        if (objRef <= 0)
        {
            return;
        }

        // СВЕРКА — ПО ЭТАЛОНУ «СПРАВОЧНИКА ОБЪЕКТОВ» (решение пользователя, 11.09.2026).
        //
        // Прежде свойства названия выводились из самих объектов: перебирались все тёзки, живые и
        // выбывшие, и правило держалось на оговорках («измеритель — со всеми, устройство — только
        // с живыми»), а тёзка, выбывший в той же операции, проходил мимо проверки. Теперь формат,
        // составность и вещественность записаны в эталоне при первом воплощении названия, и новый
        // объект обязан им соответствовать — одним чтением, без перебора. Операции, законно
        // меняющие устройство («Разрезать» составной, «Расплавить»), обязаны дать результату
        // НОВОЕ название; иначе — запрет здесь.
        //
        // Пустая строка (все показатели нули) формата не имеет и эталону его не навязывает.
        //
        // ФОРМАТ, ВЫБРАННЫЙ ПОЛЬЗОВАТЕЛЕМ (решение пользователя, 11.09.2026), операция передаёт полем
        // «Фт»: он нужен, когда числа формата не задают (например, количество 0), — после операции
        // вопросительного знака быть не должно. Числа, если они есть, сильнее.
        var format = ObjectTraits.FormatOfMeasure(AmountsOfFields(fields).FirstNonZero());
        var chosen = FieldAsInt(fields, ObjectTraits.Format);
        if (format == ObjectTraits.Unknown
            // АБСТРАКТНЫЙ ПО ЧИСЛАМ НЕ ОТЛИЧИТЬ ОТ ШТУЧНОГО (хранится в количестве, 04.10.2026) – выбор сильнее.
            || (ObjectTraits.IsQuantityLike(chosen) && format == Measures.Qty.Format))
        {
            format = chosen;
        }

        var incoming = new ObjectTraitValues(
            format,
            ObjectTraits.StructureOf(FieldAsBool(fields, "Составной")),
            ObjectTraits.MatterOf(FieldAsBool(fields, "Сложный")));

        var differs = CheckAndStampTraits(conn, tx, objRef, incoming);
        if (differs.Count == 0)
        {
            return;
        }

        // Имя — отдельным запросом ПОСЛЕ сверки: читатель эталона к этому времени закрыт, а OleDb
        // не допускает двух активных команд на одном соединении в одной транзакции.
        var name = ReadCatalogName(conn, tx, objRef).Trim();
        var shown = name.Length == 0 ? "без названия" : $"«{name}»";

        // Тип исключения — тот же, каким сообщает о тёзке авто-соединение: он проходит сквозь
        // обработчики операций НЕОБЁРНУТЫМ, и пользователь читает текст как написан, без
        // служебной приписки «[шаг: …]». Перечислены свойства ЭТАЛОНА, которым объект не
        // соответствует, — иначе пользователю нечего исправлять, кроме названия.
        throw new AutoMergeStructureException(
            $"Объект {shown} зарегистрирован в «Свойствах объектов» как {string.Join(", ", differs)}. "
                + "Объект с другими свойствами под этим названием зарегистрировать нельзя. "
                + "Дайте объекту другое название.");
    }

    /// <summary>Величины объекта из набора полей записи (по столбцам измерителей; нет поля — пусто).</summary>
    private static Amounts AmountsOfFields((string col, OleDbType type, object? val)[] fields)
    {
        var a = Amounts.Empty;
        foreach (var m in Measures.All)
        {
            var v = FieldValue(fields, m.Column);
            a = a.With(m, v is null or DBNull ? null : Convert.ToDecimal(v));
        }

        return a;
    }

    /// <summary>Значение поля из набора записи (null, если поля в наборе нет).</summary>
    private static object? FieldValue((string col, OleDbType type, object? val)[] fields, string column)
        => fields.FirstOrDefault(f => string.Equals(f.col, column, StringComparison.OrdinalIgnoreCase)).val;

    private static int FieldAsInt((string col, OleDbType type, object? val)[] fields, string column)
    {
        var v = FieldValue(fields, column);
        return v is null or DBNull ? 0 : Convert.ToInt32(v);
    }

    private static bool FieldAsBool((string col, OleDbType type, object? val)[] fields, string column)
    {
        var v = FieldValue(fields, column);
        return v is not (null or DBNull) && Convert.ToBoolean(v);
    }

    public void RenameColumn(ReferenceTableOptions table, string oldName, string newName)
    {
        // Access (ACE) не умеет переименовывать столбец через SQL, но это делает
        // ADOX (Microsoft ADO Ext.) — при этом позиция столбца сохраняется.
        var catalogType = Type.GetTypeFromProgID("ADOX.Catalog");
        var connectionType = Type.GetTypeFromProgID("ADODB.Connection");
        if (catalogType is null || connectionType is null)
        {
            throw new InvalidOperationException(
                "Не найден компонент ADOX/ADODB (Microsoft ADO Ext.), необходимый для переименования поля.");
        }

        object? catalog = null;
        object? connection = null;
        try
        {
            connection = Activator.CreateInstance(connectionType);
            dynamic conn = connection!;
            conn.Open(ConnectionString);

            catalog = Activator.CreateInstance(catalogType);
            dynamic cat = catalog!;
            cat.ActiveConnection = conn;
            cat.Tables[table.TableName].Columns[oldName].Name = newName;
            SchemaChanged();
            UserMeasureColumnGone(table.TableName, oldName, newName);   // ключ поля у чисел объектов (09.10.2026)
            SubjectLinkColumnGone(table.TableName, oldName, newName);   // ключ ссылочного поля у связей объектов (10.10.2026)
            StorageColumnRenamed(table.TableName, oldName, newName);   // реестр имени места хранения (11.10.2026)

            conn.Close();
        }
        finally
        {
            if (catalog is not null && Marshal.IsComObject(catalog))
            {
                Marshal.ReleaseComObject(catalog);
            }

            if (connection is not null && Marshal.IsComObject(connection))
            {
                Marshal.ReleaseComObject(connection);
            }
        }
    }

    public int CountReferences(ReferenceTableOptions table, object id)
    {
        if (string.IsNullOrEmpty(table.ReferencedByTable) ||
            string.IsNullOrEmpty(table.ReferencedByColumn))
        {
            return 0;
        }

        using var conn = OpenConnection();
        var sql = $"SELECT COUNT(*) FROM {Q(table.ReferencedByTable)} " +
                  $"WHERE {Q(table.ReferencedByColumn)} = ?";
        using var cmd = new OleDbCommand(sql, conn);
        cmd.Parameters.AddWithValue("@id", id ?? DBNull.Value);

        var result = cmd.ExecuteScalar();
        var count = result is null or DBNull ? 0 : Convert.ToInt32(result);

        // СУБЪЕКТ ЗАПИСАН НЕ ТОЛЬКО ВЛАДЕЛЬЦЕМ ОБЪЕКТА (решение пользователя, 30.09.2026): он
        // бывает контрагентом объекта, инициатором операции и стороной сделки в фазе. Работник и
        // чужой встречаются в базе как раз так — прежняя проверка одного «Субъекта» дала бы их
        // удалить при записях о них.
        if (count == 0 && id is not (null or DBNull)
            && string.Equals(table.TableName, SubjectSide.Table, StringComparison.OrdinalIgnoreCase))
        {
            count = CountSubjectMentions(conn, Convert.ToInt32(id));
        }

        // СУБЪЕКТ – ОН ЖЕ ОБЪЕКТ (субъектный формат, 05.10.2026): его объект-человек, ещё нигде не задействованный,
        // удалению не мешает (удаляется вместе с субъектом, DeleteSubjectObject); задействованный – мешает.
        if (id is not (null or DBNull)
            && string.Equals(table.TableName, SubjectSide.Table, StringComparison.OrdinalIgnoreCase))
        {
            var subjectId = Convert.ToInt32(id);
            count = Math.Max(0, count - SubjectOwnObjectReferences(conn, subjectId));
            if (SubjectObjectUsed(conn, subjectId))
            {
                count = Math.Max(count, 1);
            }
        }

        return count;
    }

    /// <summary>Сколько раз субъект назван контрагентом, инициатором, стороной сделки или потребителем.</summary>
    private int CountSubjectMentions(OleDbConnection conn, int subjectId)
    {
        int Scalar(string sql, params object[] args)
        {
            try
            {
                using var c = new OleDbCommand(sql, conn);
                foreach (var a in args)
                {
                    c.Parameters.AddWithValue("?", a);
                }

                var v = c.ExecuteScalar();
                return v is null or DBNull ? 0 : Convert.ToInt32(v);
            }
            catch
            {
                return 0; // столбца или таблицы нет — и ссылок там нет
            }
        }

        var total = Scalar("SELECT COUNT(*) FROM [Объекты] WHERE [Контрагент] = ?", subjectId)
                    + Scalar("SELECT COUNT(*) FROM [Операции] WHERE [Инициатор] = ?", subjectId);

        // И СВЯЗЬ С ОБЪЕКТОМ (ссылочные поля, 10.10.2026): связанный субъект упомянут в учёте.
        total += CountSubjectLinkMentions(conn, subjectId);

        // И ПОТРЕБИТЕЛЬ («Потребители» расходной фазы, решение пользователя, 05.10.2026): потребивший субъект
        // упомянут в учёте так же, как получатель.
        var (senders, receivers) = GetDealPartyFieldIds();
        foreach (var field in new[] { senders, receivers, GetConsumerFieldId() }.Where(f => f > 0))
        {
            total += Scalar("SELECT COUNT(*) FROM [Значения фазы] WHERE [Поле] = ? AND [Значение] = ?",
                field, subjectId.ToString(System.Globalization.CultureInfo.InvariantCulture));
        }

        return total;
    }

    public bool EnsureRow(ReferenceTableOptions table, string uniqueValue)
    {
        using var conn = OpenConnection();

        var checkSql = $"SELECT COUNT(*) FROM {Q(table.TableName)} " +
                       $"WHERE {Q(table.UniqueColumn)} = ?";
        using (var check = new OleDbCommand(checkSql, conn))
        {
            check.Parameters.AddWithValue("@v", uniqueValue);
            var exists = Convert.ToInt32(check.ExecuteScalar()) > 0;
            if (exists)
            {
                return false;
            }
        }

        var insertSql = $"INSERT INTO {Q(table.TableName)} ({Q(table.UniqueColumn)}) VALUES (?)";
        using var insert = new OleDbCommand(insertSql, conn);
        insert.Parameters.AddWithValue("@v", uniqueValue);
        insert.ExecuteNonQuery();
        return true;
    }
}
