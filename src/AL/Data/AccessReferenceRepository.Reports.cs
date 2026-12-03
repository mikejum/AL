using System.Data;
using System.Data.OleDb;
using AL.Services;

namespace AL.Data;

/// <summary>
/// ОСТАТКИ И ОБОРОТЫ (данные отчёта).
///
/// Часть общего класса доступа к базе: файл AccessReferenceRepository.cs разросся до
/// пятнадцати тысяч строк, и разбирать в нём что-либо стало нельзя. Деление ПО СМЫСЛУ,
/// а не по размеру: в одной части — одно дело.
/// </summary>
public sealed partial class AccessReferenceRepository
{
    /// <summary>
    /// Объём, длина, площадь – читаются отдельно от прежней тройки (запрос и PrihodInfo прежних
    /// столбцов не тронуты); свои столбцы отчёта у них с этапа 6 (см. ReportMeasure).
    /// </summary>
    private static readonly IReadOnlyList<Measure> ReportOwnOnly =
        new[] { Measures.Volume, Measures.Length, Measures.Area };

    public DataTable GetBalanceData(IReadOnlyList<int> subjectIds, DateTime toDate,
        IReadOnlyList<CharacteristicKey> characteristics,
        int? planned = 0, bool? composite = null, bool? complex = null,
        int? objectType = null, string? quantity = null,
        // ОТБОР «Рз»: код ObjectReserve.Filter… (null – не отбирать; «О»/«Н» – с 01.10.2026).
        int? reserve = null,
        DateTime? excludePlannedBefore = null,
        string? reportCurrency = null, DateTime? priceMoment = null,
        bool useRegistrationMoment = false,
        decimal? reportCurrencyPrice = 1m,
        string? mainCurrency = null,
        decimal? workTimePrice = null,
        DateTime? factorMoment = null,
        // ПЛАНОВЫЕ — ПО МОМЕНТУ ОПЕРАЦИИ: задан порог, и плановый объект со сроком ПОЗЖЕ него
        // в отчёт не идёт (решение пользователя, 10.09.2026). null — как прежде, по моменту
        // регистрации: план виден с того дня, как записан.
        DateTime? plannedNotAfter = null,
        bool wear = false,
        // ПОЛЬЗОВАТЕЛЬСКИЕ ИЗМЕРИТЕЛИ (09.10.2026): ключи полей по номеру – столбцы «__um0»… с числом у объекта (пусто – неизвестно).
        IReadOnlyList<string?>? userMeasureKeys = null, bool? subjectLink = null)
    {
        var table = new DataTable();
        table.Columns.Add("__date", typeof(DateTime));
        table.Columns.Add("__kind", typeof(int)); // 0 — приход (создание объекта), 1 — расход
        // Дата выбытия объекта у приходной строки — для расчёта ОСТАТКОВ по наличию (существует ли
        // объект на дату). Пусто — объект ещё в наличии. У расходных строк не используется.
        table.Columns.Add("__departure", typeof(DateTime)).AllowDBNull = true;
        // 1 — движение ПОЛЬЗОВАТЕЛЬСКОЙ операции (учитывается в ОБОРОТАХ), 0 — служебной (в оборотах
        // не учитывается; в остатках наличие объекта учитывается независимо от этого).
        table.Columns.Add("__user", typeof(int));
        table.Columns.Add("__qty", typeof(double));
        table.Columns.Add("__mass", typeof(double));
        table.Columns.Add("__sum", typeof(decimal));
        // Объём, длина, площадь (этап 6 «новых измерителей»): как масса.
        foreach (var m in ReportOwnOnly)
        {
            AL.Services.ReportBuild.Check();
            table.Columns.Add(ReportMeasure.Column(m), typeof(double));
        }

        table.Columns.Add("__cost", typeof(decimal));
        // Собственная величина объекта (до перевода коэффициентами) – множитель пользовательских
        // измерителей отчёта (решение пользователя, 05.10.2026).
        table.Columns.Add(ReportMeasure.OwnAmount, typeof(double));
        table.Columns.Add(ReportMeasure.NameRef, typeof(int));

        // РАБОЧЕЕ ВРЕМЯ — такой же числовой показатель отчёта, как количество, масса и
        // номинал: складывается по остаткам и оборотам наравне с ними.
        table.Columns.Add("__work", typeof(double));
        table.Columns.Add(Labor.ConsumedReportColumn, typeof(double));   // Пв и Ов (14.10.2026)
        table.Columns.Add(Labor.SpentReportColumn, typeof(double));
        var umKeys = userMeasureKeys ?? Array.Empty<string?>();
        for (var i = 0; i < umKeys.Count; i++)
        {
            AL.Services.ReportBuild.Check();
            table.Columns.Add(ReportMeasure.UserColumn(i), typeof(double)).AllowDBNull = true;
        }
        // ЦЕНА НЕИЗВЕСТНА (1) — стоимость движения посчитать нечем: цена не задана ни объекту,
        // ни (при отчёте в неосновной валюте) самой валюте отчёта. Сама «__cost» при этом ноль
        // — иного числа взять неоткуда, — но отчёт покажет в ячейке «?», а не ноль: «ничего не
        // стоит» и «неизвестно, сколько стоит» — разные утверждения.
        table.Columns.Add("__costUnknown", typeof(int));
        // ИЗНОС (решение пользователя, 01.10.2026): сведения WearInfo у приходной строки фактического
        // объекта, зарезервированного необязательством; у прочих пусто. Столбец – только по просьбе.
        if (wear)
        {
            table.Columns.Add(WearRule.Column, typeof(object));
        }

        // СВЯЗКА СТОРОН: у характеристики приходной стороны (фаза либо отправитель) может быть
        // привязана противоположная, расходная (LinkedExpenseName) — они образуют ОДИН уровень
        // отчёта. Для данных это две отдельные характеристики (свои столбцы): у приходных строк
        // значение берётся из приходной, у расходных — из расходной. Разворачиваем связку в две
        // характеристики; расходная категория — LinkedCategory.
        var chars0 = characteristics ?? (IReadOnlyList<CharacteristicKey>)Array.Empty<CharacteristicKey>();
        var chars = new List<CharacteristicKey>();
        foreach (var c in chars0)
        {
            AL.Services.ReportBuild.Check();
            chars.Add(c);
            if (!string.IsNullOrEmpty(c.LinkedExpenseName))
            {
                chars.Add(new CharacteristicKey(c.LinkedCategory, c.LinkedExpenseName));
            }
        }

        foreach (var c in chars)
        {
            AL.Services.ReportBuild.Check();
            // Ключ столбца КВАЛИФИЦИРОВАННЫЙ (у «Контрагент» и фаз — «Категория: Имя»), иначе
            // одноимённые поля разных категорий слились бы в один столбец.
            var colKey = CharacteristicKey.ColumnKey(c.Category, c.Name);
            if (!table.Columns.Contains(colKey))
            {
                table.Columns.Add(colKey, typeof(string));
            }
        }

        using var conn = OpenConnection();

        // Пустой список субъектов = БЕЗ ограничения по субъекту (все субъекты). Отбор нужного
        // субъекта делает критерий иерархии «Субъект: имя = …» уже в самом отчёте — так субъект
        // задаётся в одном месте, без дублирующего выбора. Непустой список (старые сохранённые
        // отчёты) по-прежнему ограничивает выборку этими субъектами.
        var subjClause = subjectIds is { Count: > 0 }
            ? $" AND o.[Субъект] IN ({string.Join(",", subjectIds)})"
            : string.Empty;

        // Иконочные отборы настройки отчёта (мир «Плановый» + Составной/Сложный/Тип/Количество).
        // Те же условия, что на панели операций (IconFilter). Пусто в отборе — условие не ставим;
        // мир «Плановый» пусто — считаем ОБА мира (прежний параметр давал только один).
        var iconFilter = new System.Text.StringBuilder();
        if (planned is int pl)
        {
            // ЧЕТЫРЕ ЗНАЧЕНИЯ, КАК В СПИСКАХ ОБЪЕКТОВ (решение пользователя): фактический,
            // плановый, обязательство, не обязательство. Прежде отбор был двоичный («да/нет»)
            // и значками отличался от того же отбора на прочих экранах.
            //
            // ОБЯЗАТЕЛЬСТВО = плановый объект С КОНТРАГЕНТОМ. Пустой контрагент бывает и NULL,
            // и 0 (старые записи) — проверяем оба вида. Условия дословно те же, что в
            // CurrentObjectsViewModel.IconFilter.
            const string isFuture = "o.[Плановый] = True";
            const string notFuture = "(o.[Плановый] = False OR o.[Плановый] IS NULL)";
            const string hasContra = "(o.[Контрагент] IS NOT NULL AND o.[Контрагент] <> 0)";
            const string noContra = "(o.[Контрагент] IS NULL OR o.[Контрагент] = 0)";
            iconFilter.Append(pl switch
            {
                0 => $" AND {notFuture}",
                1 => $" AND {isFuture}",
                2 => $" AND ({isFuture} AND {hasContra})",
                3 => $" AND ({isFuture} AND {noContra})",
                // 4 — ПРОСРОЧЕННЫЕ, 5 — НЕ ПРОСРОЧЕННЫЕ (решение пользователя, 16.09.2026).
                // Просрочка считается от ТЕКУЩЕГО момента, и разбирается она построчно, вместе
                // с прежней галочкой «Считать без просроченных» (см. ниже): здесь у отбора
                // «просроченные» лишь сужаем выборку до плановых.
                4 => $" AND {isFuture}",
                // 6 — ПОЛОЖИТЕЛЬНЫЕ, 7 — ОТРИЦАТЕЛЬНЫЕ (решение пользователя, 03.10.2026): знак по
                // всем измерителям, как в списках объектов.
                6 => " AND " + Measures.NoNegativeSql("o"),
                7 => " AND " + Measures.AnyNegativeSql("o"),
                _ => string.Empty
            });
        }

        // СОСТАВНОСТЬ И ВЕЩЕСТВЕННОСТЬ — ПО ЭТАЛОНУ названия (снятие чтений из «Объектов»,
        // 11.09.2026): so — «Справочник объектов» в запросе прихода ниже.
        // РЕЗЕРВ (решение пользователя, 12.09.2026): ключ второй половины в поле
        // «Зарезервировано»; пусто или 0 — объект свободен (см. ObjectReserve).
        if (ObjectReserve.Where(reserve, "o") is { } reserveWhere)
        {
            iconFilter.Append(" AND " + reserveWhere);
        }

        if (composite is bool cm)
        {
            iconFilter.Append(" AND " + ObjectTraits.CompositeWhere("so", cm));
        }

        if (complex is bool cx)
        {
            iconFilter.Append(" AND " + ObjectTraits.ComplexWhere("so", cx));
        }

        if (objectType is int ot)
        {
            // ТИП — ПО НЕНУЛЕВОМУ ПОЛЮ, А НЕ ПО ПОЛОЖИТЕЛЬНОМУ (то же правило, что в списках
            // объектов и у значка типа). Плановое обязательство записывается отрицательным
            // числом, и с «больше нуля» отчёт терял его: на экране весы, а отбор «весовой»
            // такую строку не показывал.
            // Условия — общие с отбором в списках объектов (см. Measures.TypeWhereSql). «КРОМЕ
            // ДЕНЕЖНЫХ» (код 3) — всё, что не денежное; тот же пункт, что и в списках.
            // Абстрактный (код 6) – по эталону названия, штучный – без абстрактных (04.10.2026).
            iconFilter.Append(Measures.TypeFilterSql("o", ot) is { Length: > 0 } typeSql
                ? $" AND {typeSql}"
                : string.Empty);
        }

        // «< 0» — ТОЛЬКО отрицательное количество; пустое (NULL) сюда не идёт («К» – только количество, 03.10.2026).
        if (string.Equals(quantity, "<0", StringComparison.Ordinal))
        {
            iconFilter.Append(" AND o.[Количество] < 0");
        }
        else if (string.Equals(quantity, "=1", StringComparison.Ordinal))
        {
            // «= 1» — ровно одна штука; пустое количество сюда не идёт.
            iconFilter.Append(" AND o.[Количество] = 1");
        }
        else if (string.Equals(quantity, ">=0", StringComparison.Ordinal))
        {
            // «≥ 0» — не отрицательное; пустое количество (весовые, денежные) сюда идёт.
            iconFilter.Append(" AND (o.[Количество] >= 0 OR o.[Количество] IS NULL)");
        }
        else if (string.Equals(quantity, ">0", StringComparison.Ordinal))
        {
            iconFilter.Append(" AND o.[Количество] > 0");
        }
        else if (string.Equals(quantity, "0..1", StringComparison.Ordinal))
        {
            // «0 ≤ К ≤ 1» — то же «≤ 1», но без отрицательных.
            iconFilter.Append(" AND ((o.[Количество] >= 0 AND o.[Количество] <= 1) OR o.[Количество] IS NULL)");
        }
        else if (string.Equals(quantity, "<=1", StringComparison.Ordinal))
        {
            iconFilter.Append(" AND (o.[Количество] <= 1 OR o.[Количество] IS NULL)");
        }
        else if (string.Equals(quantity, ">1", StringComparison.Ordinal))
        {
            iconFilter.Append(" AND o.[Количество] > 1");
        }

        var iconClause = iconFilter.ToString();

        // «Период» — не свойство справочника: вычисляется из даты самого движения (WritePeriods). Прочие свойства считает общий
        // кусок (CharacteristicFiller); здесь – лишь нужны ли отчёту фазы операций: у свойств фаз и путей от полей фазы.
        var periodChars = chars.Where(c => c.Category == CharacteristicKey.PeriodCategory).ToList();
        var needsOperationPhases = chars.Any(c => c.Category.StartsWith("Фаза", StringComparison.Ordinal));

        // 0. ЦЕНЫ для числового поля «Стоимость»: цена каждого объекта справочника на выбранный
        //    момент (текущий момент Системы либо конец периода — решает настройка отчёта) и
        //    список объектов ОСНОВНОЙ валюты (они идут по номиналу, минуя цену).
        //    Момент НЕ ЗАДАН — «Стоимость» в отчёте не показывается, и читать нечего: это
        //    несколько лишних запросов к базе на каждое построение.
        // ЦЕНЫ и ссылки объектов, помеченных ВАЛЮТОЙ ОТЧЁТА (по умолчанию основной): такие
        // объекты идут по номиналу, прочие — измеритель × цена ÷ reportCurrencyPrice.
        //
        // Отдельно — ссылки объектов ОСНОВНОЙ валюты, когда отчёт считается в ДРУГОЙ. Своя
        // цена у основной валюты может быть записана (основную валюту меняют, и вчерашняя цена
        // никуда не девается), но ПОКА ВАЛЮТА ОСНОВНАЯ, роли она не играет: рубль стоит рубль.
        // Считать такие деньги общим правилом «измеритель × цена» значило бы взять случайную
        // старую цену или, чаще, ноль — и все рублёвые остатки молча пропали бы из долларового
        // отчёта. Их цена равна единице по определению, отсюда «номинал ÷ цену валюты
        // отчёта» (см. CostOf).
        var prices = new Dictionary<int, decimal?>();
        var reportCurrencyRefs = new HashSet<int>();
        var mainCurrencyRefs = new HashSet<int>();
        // НАЗВАНИЯ СУБЪЕКТНОГО ФОРМАТА: их Ов в «Амортизацию» не идёт; их цена – ставка часа, а не стоимость (решение пользователя,
        // 10.10.2026) – в «Стоимость» они не входят.
        var subjectRefs = new HashSet<int>();
        using (var sc = new OleDbCommand(
            $"SELECT [ID] FROM [{ObjectTraits.Table}] WHERE [{ObjectTraits.Format}] = {ObjectTraits.SubjectFormat}", conn))
        using (var sr = sc.ExecuteReader())
        {
            while (sr.Read())
            {
                AL.Services.ReportBuild.Check();
                subjectRefs.Add(Convert.ToInt32(sr[0]));
            }
        }

        if (priceMoment is DateTime priceAt)
        {
            (prices, reportCurrencyRefs, mainCurrencyRefs) =
                LoadPriceContext(conn, priceAt, reportCurrency, mainCurrency, earliestIfNone: false);
        }

        // КОЭФФИЦИЕНТЫ ПЕРЕВОДА — на свой момент, отдельно от цены (в настройке отчёта у них
        // своя пара радиокнопок: современные или исторические). Момент не задан — переводов
        // не делаем вовсе, и лишних запросов к базе тоже.
        var factors = new Dictionary<int, FactorValues>();
        if (factorMoment is DateTime factorAt)
        {
            factors = LoadFactorContext(conn, factorAt);
        }

        // 0. МОМЕНТ РЕГИСТРАЦИИ — только когда его просили учитывать (два лишних запроса).
        //    Регистрация хранится не у операции, а у её ОПЕРАЦИОННОГО БЛОКА: операции одного
        //    блока записаны одним действием пользователя и регистрируются вместе.
        //    Вторая карта — «объект → операция, которая его списала»: момент выбытия тоже
        //    сдвигается регистрацией той операции, а не операции прихода.
        var opReg = new Dictionary<int, DateTime>();
        var departureOp = new Dictionary<int, int>();

        // «СЧИТАТЬ ПЛАНОВЫЕ ОБЪЕКТЫ ПО МОМЕНТУ РЕГИСТРАЦИИ» (порог plannedNotAfter не задан) —
        // плановому объекту нужна регистрация его операции: по ней он и датируется (см. ниже).
        var plannedByRegistration = plannedNotAfter is null;
        if (useRegistrationMoment || plannedByRegistration)
        {
            using (var cmd = new OleDbCommand(
                "SELECT op.[ID] AS Op, blk.[Дата регистрации] AS R " +
                "FROM [Операции] op INNER JOIN [Операционные блоки] blk ON op.[Блок]=blk.[ID]", conn))
            using (var r = cmd.ExecuteReader())
            {
                while (r.Read())
                {
                    AL.Services.ReportBuild.Check();
                    if (r["Op"] is null or DBNull || r["R"] is not DateTime reg)
                    {
                        continue;
                    }

                    opReg[Convert.ToInt32(r["Op"])] = reg;
                }
            }

            // Карта выбытий нужна лишь учёту момента регистрации: плановым по регистрации — нет.
            if (useRegistrationMoment)
            using (var cmd = new OleDbCommand(
                "SELECT g.[Объект] AS Id, f.[Операция] AS Op " +
                "FROM [Группы] g INNER JOIN [Фаза] f ON g.[Фаза]=f.[ID] WHERE f.[Расход]=True", conn))
            using (var r = cmd.ExecuteReader())
            {
                while (r.Read())
                {
                    AL.Services.ReportBuild.Check();
                    if (r["Id"] is null or DBNull || r["Op"] is null or DBNull)
                    {
                        continue;
                    }

                    departureOp[Convert.ToInt32(r["Id"])] = Convert.ToInt32(r["Op"]);
                }
            }
        }

        // Момент движения с оглядкой на регистрацию: позднейший из двух. Признак выключен —
        // возвращаем момент как есть, и весь остальной расчёт даже не замечает разницы.
        DateTime WithReg(DateTime moment, int operationId)
            => useRegistrationMoment && opReg.TryGetValue(operationId, out var reg) && reg > moment
                ? reg
                : moment;

        DateTime? WithRegNullable(DateTime? moment, int objectId)
            => moment is DateTime m && departureOp.TryGetValue(objectId, out var op)
                ? WithReg(m, op)
                : moment;

        // 1. Дата операции = минимальная «Дата создания» её приходных объектов.
        var opDate = new Dictionary<int, DateTime>();
        using (var cmd = new OleDbCommand(
            "SELECT f.[Операция] AS Op, MIN(o.[Дата создания]) AS D " +
            "FROM ([Группы] g INNER JOIN [Фаза] f ON g.[Фаза]=f.[ID]) INNER JOIN [Объекты] o ON g.[Объект]=o.[ID] " +
            "WHERE f.[Расход]=False GROUP BY f.[Операция]", conn))
        using (var r = cmd.ExecuteReader())
        {
            while (r.Read())
            {
                AL.Services.ReportBuild.Check();
                if (r["Op"] is null or DBNull || r["D"] is null or DBNull)
                {
                    continue;
                }

                opDate[Convert.ToInt32(r["Op"])] = Convert.ToDateTime(r["D"]);
            }
        }

        // 2. Приход = КАЖДЫЙ созданный объект (его приходной фазой), вне зависимости от того, чья
        //    операция его создала: это одновременно и «строка объекта» для ОСТАТКОВ (по наличию —
        //    дата создания/выбытия), и приходное движение для ОБОРОТОВ. Признак Создание (Cr) метит
        //    пользовательское (0) движение против служебного — в оборотах учитываются только
        //    пользовательские, а в остатках наличие объекта учитывается в любом случае.
        var prihod = new Dictionary<int, PrihodInfo>();
        // ПРИБАВКА Рв И Ов СЛУЖЕБНЫМ ШАГОМ – В ОБОРОТАХ КАК ПОЛЬЗОВАТЕЛЬСКАЯ (решение пользователя, 08.10.2026): иначе остаток
        // на конец не сходился с началом и оборотами (Ов орудия, Рв полученного в сделке).
        var workChanges = WorkChangeOperations(conn);
        // Ключ второй половины резерва – для износа (см. WearRule).
        var reserveKeys = new Dictionary<int, int>();
        // МЕСТО ХРАНЕНИЯ объекта (11.10.2026): пусто – основное (в отчёте – имя основного ярлыка).
        var places = new Dictionary<int, string>();
        var storageColumn = StorageColumn;
        var mainPlace = MainStorageName;
        using (var cmd = new OleDbCommand(
            "SELECT o.[ID] AS Id, o.[Дата создания] AS D, o.[Дата выбытия] AS Dep, o.[Количество] AS Q, " +
            $"o.[Масса] AS M, o.[Сумма] AS S, o.[{WorkTimeRule.Column}] AS Wk, o.[{Labor.ConsumedColumn}] AS Pv, o.[{Labor.SpentColumn}] AS Ov, o.[Контрагент] AS Cnt, " +
            // Объём, длина, площадь – свои столбцы отчёта (этап 6) и источник перевода коэффициентами.
            string.Concat(ReportOwnOnly.Select(m => $"o.[{m.Column}] AS Own{m.Code}, ")) +
            "o.[Объект] AS ORef, o.[Субъект] AS SRef, o.[Плановый] AS Pl, " +
            // Резерв объекта — для служебного свойства «Рз» (решение пользователя, 12.09.2026).
            $"o.{Q(ObjectReserve.Column)} AS Rsv, " +
            $"o.{Q(storageColumn)} AS Loc, " +
            "f.[ID] AS Ph, f.[Операция] AS Op, " +
            "op2.[Создание] AS Cr, op2.[Номер операции] AS OpNum " +
            "FROM (((([Группы] g INNER JOIN [Фаза] f ON g.[Фаза]=f.[ID]) " +
            "INNER JOIN [Операции] op2 ON f.[Операция]=op2.[ID]) INNER JOIN [Объекты] o ON g.[Объект]=o.[ID]) " +
            // Эталон названия — для отбора по составности и вещественности (см. iconClause).
            "LEFT JOIN [Справочник объектов] so ON o.[Объект]=so.[ID]) " +
            // Миры считаются по отдельности: отчёт строится ЛИБО по фактическим объектам,
            // ЛИБО по плановым. Складывать их нельзя — плановые заводятся по образцу
            // фактических, и сумма считала бы одно и то же дважды (мир задаёт iconClause).
            $"WHERE f.[Расход]=False{subjClause}{iconClause}", conn))
        using (var r = cmd.ExecuteReader())
        {
            while (r.Read())
            {
                AL.Services.ReportBuild.Check();
                if (r["Id"] is null or DBNull)
                {
                    continue;
                }

                // «Считать без просроченных»: плановый объект, чья плановая дата (Дата создания)
                // раньше ТЕКУЩЕГО момента (порог передан вызывающим), фактически не сбылся — в
                // подсчёт не берём вовсе (ни в остатки, ни в обороты). Фактических это не касается.
                if (excludePlannedBefore is DateTime overdueThreshold)
                {
                    var isPlanned = r["Pl"] is not (null or DBNull) && Convert.ToBoolean(r["Pl"]);
                    var created = r["D"] is DateTime dCreated ? dCreated : DateTime.MinValue;
                    if (isPlanned && created < overdueThreshold)
                    {
                        continue;
                    }
                }

                // ОТБОР «Пл» — «ПРОСРОЧЕННОЕ» (4) И «НЕ ПРОСРОЧЕННОЕ» (5), решение пользователя,
                // 16.09.2026. Просрочка — положение дел на СЕГОДНЯ (срок прошёл, а план не
                // исполнен), поэтому считается она здесь, по строке, как и прежняя галочка выше.
                // «Не просроченное» — всё, кроме просроченных: и фактические, и плановые в срок.
                if (planned is 4 or 5)
                {
                    var isPlanned = r["Pl"] is not (null or DBNull) && Convert.ToBoolean(r["Pl"]);
                    var created = r["D"] is DateTime dPlanned ? dPlanned : DateTime.MinValue;
                    var overdue = isPlanned && created < AppClock.Now;
                    if (overdue != (planned == 4))
                    {
                        continue;
                    }
                }

                // «СЧИТАТЬ ПЛАНОВЫЕ ПО МОМЕНТУ ОПЕРАЦИИ» (решение пользователя, 10.09.2026):
                // у планового объекта «Дата создания» И ЕСТЬ момент операции — его срок. Взят
                // этот способ счёта — в отчёт идут только те планы, чей срок УЖЕ ПОДОШЁЛ: план,
                // записанный в августе на октябрь, в сентябрьском отчёте не показывается —
                // к сентябрю он ещё и не обещан. Фактических объектов это не касается.
                if (plannedNotAfter is DateTime arrivalThreshold)
                {
                    var isPlanned = r["Pl"] is not (null or DBNull) && Convert.ToBoolean(r["Pl"]);
                    var created = r["D"] is DateTime dArrival ? dArrival : DateTime.MinValue;
                    if (isPlanned && created > arrivalThreshold)
                    {
                        continue;
                    }
                }

                var pQty = r["Q"] is null or DBNull ? 0d : Convert.ToDouble(r["Q"]);
                var pMass = r["M"] is null or DBNull ? 0d : Convert.ToDouble(r["M"]);
                var pSum = r["S"] is null or DBNull ? 0m : Convert.ToDecimal(r["S"]);
                var pWork = r["Wk"] is null or DBNull ? 0d : Convert.ToDouble(r["Wk"]);
                var pConsumed = r["Pv"] is null or DBNull ? 0d : Convert.ToDouble(r["Pv"]);
                var pSpent = r["Ov"] is null or DBNull ? 0d : Convert.ToDouble(r["Ov"]);
                var pRef = r["ORef"] is null or DBNull ? 0 : Convert.ToInt32(r["ORef"]);

                // ОБЪЁМ, ДЛИНА, ПЛОЩАДЬ (этап 6): свои числа – как масса, индекс – код измерителя.
                var pOwn = new double[Measures.Count];
                foreach (var m in ReportOwnOnly)
                {
                    AL.Services.ReportBuild.Check();
                    pOwn[m.Code] = r[$"Own{m.Code}"] is { } ov and not DBNull ? Convert.ToDouble(ov) : 0d;
                }

                var pId = Convert.ToInt32(r["Id"]);
                var pOp = r["Op"] is null or DBNull ? 0 : Convert.ToInt32(r["Op"]);

                // СТОИМОСТЬ считается здесь, а не читается из базы: измеритель × цена (объекты
                // валюты отчёта — по номиналу). Прежнее хранимое поле отменено. Вторым числом
                // приходит признак «цена неизвестна» — ячейку отчёта он превратит в «?».
                // Цена объекта отсутствует в словаре (объект удалён из справочника) — она
                // именно НЕИЗВЕСТНА, а не нулевая: отсюда null, а не 0.
                //
                // МОМЕНТ ЦЕНЫ НЕ ЗАДАН — «Стоимость» в отчёте не показывается, и цены не
                // читались вовсе. Считать тут нечего, а главное — НЕЛЬЗЯ ставить признак
                // неизвестности: он означал бы «цена не задана», тогда как её попросту не
                // спрашивали, и любой, кто позже возьмётся читать этот столбец, был бы обманут.
                var pCost = 0m;
                var pCostUnknown = false;
                if (priceMoment is not null && !subjectRefs.Contains(pRef))
                {
                    // ПО ВСЕМ ИЗМЕРИТЕЛЯМ (этап 6): прежняя тройка давала объёмному, протяжённому,
                    // плоскому объекту стоимость ноль – цена на объём не умножалась вовсе.
                    var all = ReportOwnOnly.Aggregate(
                        Amounts.Of((int)pQty, Math.Abs(pMass) < (double)decimal.MaxValue ? pMass : 0d, pSum),
                        (acc, m) => pOwn[m.Code] == 0d ? acc : acc.With(m, (decimal)pOwn[m.Code]));
                    (pCost, pCostUnknown) = CostOf(
                        reportCurrencyRefs.Contains(pRef), all,
                        prices.TryGetValue(pRef, out var pPrice) ? pPrice : null,
                        reportCurrencyPrice,
                        mainCurrencyRefs.Contains(pRef));

                    // СТОИМОСТЬ С УЧЁТОМ ТРУДА (отдельный флажок настройки отчёта): к цене
                    // вещи прибавляется вложенное в неё рабочее время, умноженное на цену
                    // единицы труда («Параметры системы»). Цена труда не задана — прибавлять
                    // нечего, и флажок ничего не меняет.
                    //
                    // ВАЛЮТА. Цена труда задана в ОСНОВНОЙ валюте, а CostOf уже вернул стоимость
                    // В ВАЛЮТЕ ОТЧЁТА (поделив на цену её единицы). Прибавлять к пересчитанному
                    // непересчитанное нельзя: в отчёте по доллару два часа труда по 100 рублей
                    // давали не 2,22, а 200 «долларов». Делим тем же курсом. Курс неизвестен —
                    // прибавлять не к чему и незачем: цена и так объявлена неизвестной.
                    if (workTimePrice is decimal wtp && pWork != 0d)
                    {
                        if (reportCurrencyPrice is decimal rate)
                        {
                            // ЗАПИСАННЫЙ НОЛЬ — ОБЫЧНОЕ ЧИСЛО, а не «цена неизвестна»: так же
                            // считает и CostOf. Делить на него нельзя, но и знака вопроса он
                            // не заслуживает — труд просто не прибавляется.
                            if (rate != 0m)
                            {
                                pCost += (decimal)pWork * wtp / rate;
                            }
                        }
                        else
                        {
                            pCostUnknown = true;
                        }
                    }
                }

                // СОБСТВЕННАЯ ВЕЛИЧИНА ОБЪЕКТА – ДО ПЕРЕВОДА (решение пользователя, 05.10.2026): множитель
                // пользовательских измерителей отчёта (значение числового поля названия × она). Первый
                // заполненный показатель в порядке перечня – то же правило, что у перевода ниже (штучный и
                // абстрактный – количество, весовой – масса, денежный – номинал, прочие – свой).
                var rawOwn = new double[Measures.Count];
                rawOwn[Measures.Qty.Code] = pQty;
                rawOwn[Measures.Mass.Code] = pMass;
                rawOwn[Measures.Sum.Code] = (double)pSum;
                foreach (var m in ReportOwnOnly)
                {
                    AL.Services.ReportBuild.Check();
                    rawOwn[m.Code] = pOwn[m.Code];
                }

                var pOwnAmount = Measures.All.Select(m => rawOwn[m.Code]).FirstOrDefault(v => v != 0d);

                // ⚠️ ПЕРЕВОД ИЗМЕРИТЕЛЕЙ — ПОСЛЕ СТОИМОСТИ, И ЭТО ВАЖНО. «Стоимость» есть
                // «собственный измеритель × цена», и подставь мы выведенную массу раньше,
                // цена штучного объекта умножалась бы на килограммы (см. CostOf).
                //
                // Своим измерителем объекта считаем тот, что заполнен: количество, иначе
                // масса, иначе номинал, — то же правило, по которому Система всюду решает,
                // штучный объект, весовой или денежный. Пустой показатель заполняем переводом:
                // ЛЮБОЙ ПУСТОЙ СТОЛБЕЦ – ПО ПРЯМОМУ КОЭФФИЦИЕНТУ (решение пользователя, этап 4 «новых
                // измерителей»): величина = свой × коэффициент пары «свой ↔ столбец» (FactorValues.To).
                // Денежный не переводится ни во что. Заполненный не трогаем никогда: у объекта есть
                // своё число, и подменять его расчётным нельзя.
                // С ЭТАПА 6 – и в объём, длину, площадь (масса = объём × «М↔О», объём = штуки × «К↔О»).
                if (factors.TryGetValue(pRef, out var fac))
                {
                    var vals = new double[Measures.Count];
                    vals[Measures.Qty.Code] = pQty;
                    vals[Measures.Mass.Code] = pMass;
                    vals[Measures.Sum.Code] = (double)pSum;
                    foreach (var m in ReportOwnOnly)
                    {
                        AL.Services.ReportBuild.Check();
                        vals[m.Code] = pOwn[m.Code];
                    }

                    // Свой измеритель – первый заполненный в порядке перечня (К, М, Н, О, Д, П).
                    var ownMeasure = Measures.All.FirstOrDefault(m => vals[m.Code] != 0d);
                    if (ownMeasure is not null)
                    {
                        var own = vals[ownMeasure.Code];
                        foreach (var m in Measures.All.Where(m => !m.IsMoney && vals[m.Code] == 0d))
                        {
                            AL.Services.ReportBuild.Check();
                            // КОЛИЧЕСТВО — ДО ЦЕЛОГО (решение пользователя): штук пол не бывает ни
                            // у объекта, ни в отчёте, и «3,3 штуки» в остатке читались бы как
                            // ошибка. Округляем КАЖДОЕ движение, а не итог: итог есть сумма
                            // движений, и складывать целые правильнее, чем округлять сумму дробей.
                            // Прочие – до хранимой точности измерителя.
                            if (fac.To(ownMeasure, m) is double k)
                            {
                                vals[m.Code] = Math.Round(own * k, m.Decimals, MidpointRounding.AwayFromZero);
                            }
                        }

                        pQty = vals[Measures.Qty.Code];
                        pMass = vals[Measures.Mass.Code];
                        foreach (var m in ReportOwnOnly)
                        {
                            AL.Services.ReportBuild.Check();
                            pOwn[m.Code] = vals[m.Code];
                        }
                    }
                }

                // ПЛАНОВЫЙ ОБЪЕКТ ПО МОМЕНТУ РЕГИСТРАЦИИ (тесты пользователя № 46, 47, 16.09.2026):
                // план виден с того дня, как записан, — значит, в отчёте он появляется в момент
                // регистрации своей операции, а не в срок. Прежде оба способа счёта датировали
                // план сроком («Дата создания»), и «по регистрации» записанный 10-го на 25-е план
                // на 15-е не показывался. По моменту операции — как и было: по сроку.
                var arrival = r["D"] is DateTime dt ? dt : DateTime.MinValue;
                if (plannedByRegistration
                    && r["Pl"] is not (null or DBNull) && Convert.ToBoolean(r["Pl"])
                    && opReg.TryGetValue(pOp, out var planRegistered) && planRegistered < arrival)
                {
                    arrival = planRegistered;
                }

                prihod[pId] = new PrihodInfo(
                    // Момент прихода — с оглядкой на регистрацию (если её просили учитывать).
                    WithReg(arrival, pOp),
                    // Момент выбытия — по регистрации ТОЙ операции, что объект списала.
                    WithRegNullable(r["Dep"] is DateTime dep ? dep : (DateTime?)null, pId),
                    pQty,
                    pMass,
                    pSum,
                    pCost,
                    r["Cnt"] is null or DBNull ? 0 : Convert.ToInt32(r["Cnt"]),
                    pRef,
                    r["SRef"] is null or DBNull ? 0 : Convert.ToInt32(r["SRef"]),
                    r["Ph"] is null or DBNull ? 0 : Convert.ToInt32(r["Ph"]),
                    pOp,
                    // Создание=0 — пользовательская операция; иначе служебная/контрагента. Прибавка Рв/Ов – как пользовательская.
                    r["Cr"] is not (null or DBNull) && Convert.ToInt32(r["Cr"]) == 0 || workChanges.Contains(pOp),
                    pCostUnknown,
                    pWork,
                    r["Pl"] is not (null or DBNull) && Convert.ToBoolean(r["Pl"]),
                    ObjectReserve.IsReserved(r["Rsv"]),
                    pOwn,
                    pOwnAmount,
                    pConsumed,
                    pSpent);
                places[pId] = ObjectStorage.Norm(r["Loc"] is DBNull ? null : r["Loc"]?.ToString());
                // Ключ второй половины – и для износа, и для вида резерва («Рз» в иерархии).
                if (ObjectReserve.IsReserved(r["Rsv"]))
                {
                    reserveKeys[pId] = ObjectReserve.KeyOf(r["Rsv"]);
                }
            }
        }

        if (subjectLink is bool linked)
        {
            var links = GetSubjectLinks(prihod.Keys.ToList());
            foreach (var id in prihod.Keys.Where(id => (links.TryGetValue(id, out var fields) && fields.Count > 0) != linked).ToList())
                prihod.Remove(id);
        }

        if (prihod.Count == 0)
        {
            return table;
        }


        // ИЗНОС: сведения по каждому фактическому объекту, зарезервированному необязательством.
        var wearInfos = wear
            ? WearOfVersions(conn, prihod, reserveKeys)
            : new Dictionary<int, WearInfo>();

        // 3. Расход — для ОБОРОТОВ: объекты из прихода, списанные ПОЛЬЗОВАТЕЛЬСКОЙ операцией
        //    (op2.[Создание]=0). Служебные списания (авто-соединение/разрезание и пр.) в обороты
        //    НЕ идут — они лишь перекладывают объекты внутри и задваивали бы оборот. На остаток же
        //    их выбытие влияет и так — через «Дату выбытия» объекта в приходной строке (см. п. 2).
        //    Дата расхода = дата выбытия объекта. Запоминаем и списавшую операцию, и её расходную
        //    фазу (f.[ID]) — по ним берутся свойства «Фаза (расход)»/«Операция».
        var rashod = new List<(int Id, DateTime Date, int Op, int Phase)>();

        // Объекты, у которых расход уже посчитан: выбывают один раз, и второй строкой быть не может.
        var seenExpense = new HashSet<int>();
        using (var cmd = new OleDbCommand(
            "SELECT g.[Объект] AS Id, f.[Операция] AS Op, f.[ID] AS Ph, o.[Дата выбытия] AS Dv, op2.[Создание] AS Cr " +
            "FROM ((([Группы] g INNER JOIN [Фаза] f ON g.[Фаза]=f.[ID]) " +
            "INNER JOIN [Операции] op2 ON f.[Операция]=op2.[ID]) INNER JOIN [Объекты] o ON g.[Объект]=o.[ID]) " +
            // ПОРЯДОК ЗАДАЁМ ЯВНО: у одного объекта расходных строк может оказаться две (дубль
            // строки «Группы»; отменённая операция свою расходную строку не убирает). Лишнюю мы
            // отсекаем ниже — и должны отсечь СТАРУЮ, а не новую: выбыл объект по последней
            // операции, ей и принадлежат фаза, операция и момент движения. Без ORDER BY порядок
            // отдаёт база, то есть какой придётся.
            "WHERE f.[Расход]=True AND (op2.[Создание]=0 OR op2.[Номер операции] IN " + OperationLabor.RowWiseSql + ") ORDER BY f.[Операция] DESC", conn))
        using (var r = cmd.ExecuteReader())
        {
            while (r.Read())
            {
                AL.Services.ReportBuild.Check();
                if (r["Id"] is null or DBNull)
                {
                    continue;
                }

                var id = Convert.ToInt32(r["Id"]);
                if (!prihod.ContainsKey(id))
                {
                    // Считаем только объекты, попавшие в приходную выборку (п. 2): она уже
                    // отобрана по миру, субъектам и значкам, и в ней же посчитана СТОИМОСТЬ —
                    // расходная строка берёт её готовой, чтобы приход и расход одного объекта
                    // считались по одной цене. Пользовательской операции здесь не требуется:
                    // это условие стоит на самой расходной выборке (op2.[Создание]=0).
                    continue;
                }

                var op = r["Op"] is null or DBNull ? 0 : Convert.ToInt32(r["Op"]);
                var ph = r["Ph"] is null or DBNull ? 0 : Convert.ToInt32(r["Ph"]);
                if (r["Cr"] is not (null or DBNull) && Convert.ToInt32(r["Cr"]) != 0 && !workChanges.Contains(op))
                {
                    continue;   // служебное «Изменить» – не прибавка Рв/Ов: в обороты не идёт
                }

                // Дата расхода = ДАТА ВЫБЫТИЯ израсходованного объекта (когда операция его списала).
                // Прежде бралась «дата операции» = минимальная дата создания её ПРИХОДНЫХ объектов;
                // но у операций-выбытий (Удалить и др.) прихода нет — даты не находилось, и расход
                // (выбытие) в отчёт НЕ ПОПАДАЛ вовсе. Дата выбытия хранится прямо у объекта и есть
                // у любого списанного. На случай старых данных без неё — откат к дате операции.
                DateTime d;
                if (r["Dv"] is DateTime dv)
                {
                    d = dv;
                }
                else if (opDate.TryGetValue(op, out var od))
                {
                    d = od;
                }
                else
                {
                    continue;
                }

                // ДУБЛИ ОТСЕКАЕМ. Строка «Группы» могла задвоиться (так же, как в PhaseObjects и
                // в обходе предков), да и отменённая операция оставляет свою расходную строку на
                // месте — а объект выбывает ОДИН РАЗ, и второй расход был бы выдумкой: обороты
                // расходились бы с остатком ровно на его величину. Приход от этого защищён сам
                // (складывается в словарь по объекту), расход собирался списком.
                if (!seenExpense.Add(id))
                {
                    continue;
                }

                rashod.Add((id, WithReg(d, op), op, ph));
            }
        }

        // Соответствие «операция → её приходная / расходная фаза» — чтобы у приходного движения
        // взять расходную фазу той же операции, а у расходного — приходную. Одна фаза на сторону.
        var opIncomePhase = new Dictionary<int, int>();
        var opExpensePhase = new Dictionary<int, int>();
        if (needsOperationPhases)
        {
            using var cmd = new OleDbCommand(
                "SELECT [Операция] AS Op, [ID] AS Ph, [Расход] AS Ex FROM [Фаза]", conn);
            using var r = cmd.ExecuteReader();
            while (r.Read())
            {
                AL.Services.ReportBuild.Check();
                if (r["Op"] is null or DBNull || r["Ph"] is null or DBNull)
                {
                    continue;
                }

                var op = Convert.ToInt32(r["Op"]);
                var ph = Convert.ToInt32(r["Ph"]);
                var ex = r["Ex"] is not (null or DBNull) && Convert.ToBoolean(r["Ex"]);
                var map = ex ? opExpensePhase : opIncomePhase;
                if (!map.ContainsKey(op))
                {
                    map[op] = ph;
                }
            }
        }

        // 4. ХАРАКТЕРИСТИКИ – ОБЩИМ КУСКОМ С «ТРАССИРОВКОЙ» (CharacteristicFiller, 13.10.2026; код перенесён без изменений):
        //    значения свойств движения – объект, его приходная и расходная фаза, операция движения. Нужны значения фаз ОБЕИХ
        //    сторон: приходные фазы объектов + расходная фаза их операции (для приходных движений) и расходные фазы + приходная
        //    фаза расходующей операции; операции – и создатели объектов, и расходующие.
        var movementPhases = new HashSet<int>();
        foreach (var v in prihod.Values)
        {
            AL.Services.ReportBuild.Check();
            if (v.Phase > 0) { movementPhases.Add(v.Phase); }
            if (v.Op > 0 && opExpensePhase.TryGetValue(v.Op, out var ep) && ep > 0) { movementPhases.Add(ep); }
        }

        foreach (var rr in rashod)
        {
            AL.Services.ReportBuild.Check();
            if (rr.Phase > 0) { movementPhases.Add(rr.Phase); }
            if (rr.Op > 0 && opIncomePhase.TryGetValue(rr.Op, out var ip) && ip > 0) { movementPhases.Add(ip); }
        }

        var movementOps = new HashSet<int>(prihod.Values.Select(v => v.Op).Where(x => x > 0));
        foreach (var rr in rashod)
        {
            AL.Services.ReportBuild.Check();
            if (rr.Op > 0) { movementOps.Add(rr.Op); }
        }

        var fillCharacteristics = CharacteristicFiller(conn, chars, prihod.Keys.ToList(), movementPhases, movementOps,
            reserveKeys, places);

        // incomePhase/expensePhase/opId — контекст ДВИЖЕНИЯ: у прихода это приходная фаза объекта
        // и расходная фаза той же операции; у расхода — расходная фаза (израсходовавшая объект) и
        // приходная фаза той же расходующей операции. opId — операция движения (создатель/расходчик).
        void Fill(DataRow row, PrihodInfo p, int incomePhase, int expensePhase, int opId, int objectId, bool expense)
            => fillCharacteristics(CharacteristicSink.Of(row), p, incomePhase, expensePhase, opId, objectId, expense);

        // ПРОМЕЖУТОЧНЫЕ ПЕРИОДЫ (год/квартал/месяц/неделя/день) — из МОМЕНТА САМОГО ДВИЖЕНИЯ,
        // того же, по которому отчёт решает, в какой оборот движение попадает (с оглядкой на
        // регистрацию, если её просили учитывать). Приход берёт свою дату, расход — свою:
        // ровно как связка фаз, где приходная строка читает приходную фазу, а расходная —
        // расходную.
        //
        // ОБРЕЗАТЬ КРАЙНИЕ ПРОМЕЖУТКИ здесь не нужно и НЕЛЬЗЯ: в таблице лежит вся история
        // с начала базы (без неё не посчитать входящий остаток), а какие движения попадают в
        // ОБОРОТ, решает уже отчёт — по своему периоду. Он же и отбрасывает промежутки, целиком
        // лежащие вне отчёта. Поэтому крайний месяц сам собой выходит неполным: отчёт с 28
        // января даст в строке «январь» движения с 28-го по 31-е.
        void WritePeriods(DataRow row, DateTime moment)
        {
            foreach (var c in periodChars)
            {
                AL.Services.ReportBuild.Check();
                row[CharacteristicKey.ColumnKey(c.Category, c.Name)] =
                    CharacteristicKey.PeriodLabel(c.Name, moment);
            }
        }

        // Числа пользовательских измерителей у объектов (09.10.2026): записанные, у старых – по названию.
        var umValues = umKeys.Any(k => k is not null)
            ? GetUserMeasureValues(prihod.Keys.ToList())
            : new Dictionary<int, IReadOnlyDictionary<string, double>>();
        void WriteUserMeasures(DataRow row, int objectId)
        {
            for (var i = 0; i < umKeys.Count; i++)
            {
                AL.Services.ReportBuild.Check();
                row[ReportMeasure.UserColumn(i)] = umKeys[i] is { } k && umValues.TryGetValue(objectId, out var map)
                    && map.TryGetValue(k, out var v) ? v : DBNull.Value;
            }
        }

        // 5. Ряды-движения (до конечной даты периода — дальше отчёту не нужно).
        foreach (var kv in prihod)
        {
            AL.Services.ReportBuild.Check();
            var p = kv.Value;
            if (p.Date > toDate)
            {
                continue;
            }

            var row = table.NewRow();
            row["__date"] = p.Date;
            WritePeriods(row, p.Date);
            row["__kind"] = 0;
            // Для остатков: дата выбытия объекта (пусто — в наличии) и признак пользовательской
            // операции (для оборотного прихода).
            row["__departure"] = p.Departure.HasValue ? p.Departure.Value : (object)DBNull.Value;
            row["__user"] = p.IsUser ? 1 : 0;
            row["__qty"] = p.Qty;
            row["__mass"] = p.Mass;
            row["__sum"] = p.Sum;
            foreach (var m in ReportOwnOnly)
            {
                AL.Services.ReportBuild.Check();
                row[ReportMeasure.Column(m)] = p.Own(m);
            }

            row["__cost"] = p.Cost;
            row[ReportMeasure.OwnAmount] = p.OwnAmount;
            row[ReportMeasure.NameRef] = p.ObjRef;
            row["__costUnknown"] = p.CostUnknown ? 1 : 0;
            if (wearInfos.TryGetValue(kv.Key, out var wi))
            {
                row[WearRule.Column] = wi;
            }

            row["__work"] = p.Work;
            row[Labor.ConsumedReportColumn] = p.Consumed;
            row[Labor.SpentReportColumn] = p.Spent;
            WriteUserMeasures(row, kv.Key);
            // Приход: приходная фаза объекта; расходная фаза — той же операции.
            Fill(row, p, p.Phase, opExpensePhase.GetValueOrDefault(p.Op), p.Op, kv.Key, expense: false);
            table.Rows.Add(row);
        }

        foreach (var (id, date, rop, rph) in rashod)
        {
            if (date > toDate)
            {
                continue;
            }

            var p = prihod[id];
            var row = table.NewRow();
            // Расход тоже несёт сведения об износе: стоимость с учётом износа – на момент выбытия.
            if (wearInfos.TryGetValue(id, out var wo))
            {
                row[WearRule.Column] = wo;
            }

            row["__date"] = date;
            WritePeriods(row, date);
            row["__kind"] = 1;
            // Расходная строка идёт только в обороты (остатки — по приходным строкам с датой
            // выбытия); выборка расхода уже только пользовательская, поэтому __user = 1.
            row["__departure"] = DBNull.Value;
            row["__user"] = 1;
            row["__qty"] = p.Qty;
            row["__mass"] = p.Mass;
            row["__sum"] = p.Sum;
            foreach (var m in ReportOwnOnly)
            {
                AL.Services.ReportBuild.Check();
                row[ReportMeasure.Column(m)] = p.Own(m);
            }

            row["__cost"] = p.Cost;
            row[ReportMeasure.OwnAmount] = p.OwnAmount;
            row[ReportMeasure.NameRef] = p.ObjRef;
            row["__costUnknown"] = p.CostUnknown ? 1 : 0;
            row["__work"] = p.Work;
            row[Labor.ConsumedReportColumn] = p.Consumed;
            row[Labor.SpentReportColumn] = p.Spent;
            WriteUserMeasures(row, id);
            // Расход: расходная фаза (израсходовала объект) и приходная фаза той же операции.
            Fill(row, p, opIncomePhase.GetValueOrDefault(rop), rph, rop, id, expense: true);
            table.Rows.Add(row);
        }

        // НЕСКОЛЬКО ЗНАЧЕНИЙ СВОЙСТВА (партнёры по труду – «Орудие», «Предмет»; решение пользователя, 19.10.2026): строка движения
        // разворачивается – по строке на значение, числа повторяются в каждой; значения одного партнёра (Название, Имя…) – по номеру.
        var multiColumns = chars.Where(c => CharacteristicKey.IsLaborCategory(c.Category, true) || CharacteristicKey.IsLaborCategory(c.Category, false))
            .Select(c => CharacteristicKey.ColumnKey(c.Category, c.Name)).Where(table.Columns.Contains).Distinct().ToList();
        if (multiColumns.Count > 0)
        {
            foreach (var row in table.Rows.Cast<DataRow>().ToList())
            {
                AL.Services.ReportBuild.Check();
                var parts = multiColumns.Select(k => CharacteristicKey.SplitValues(row[k] as string)).ToList();
                var count = parts.Max(p => p.Length);
                if (count < 2)
                {
                    continue;
                }

                for (var n = 1; n < count; n++)
                {
                    AL.Services.ReportBuild.Check();
                    var copy = table.NewRow();
                    copy.ItemArray = row.ItemArray;
                    for (var c = 0; c < multiColumns.Count; c++)
                    {
                        AL.Services.ReportBuild.Check();
                        copy[multiColumns[c]] = parts[c].Length == 1 ? parts[c][0] : n < parts[c].Length ? parts[c][n] : string.Empty;
                    }

                    table.Rows.Add(copy);
                }

                for (var c = 0; c < multiColumns.Count; c++)
                {
                    AL.Services.ReportBuild.Check();
                    row[multiColumns[c]] = parts[c][0];
                }
            }
        }

        return table;
    }

    /// <summary>Данные приходного движения объекта — для сборки приходов и расходов.
    /// <paramref name="Departure"/> — дата выбытия объекта (null — в наличии), нужна для остатков.
    /// <paramref name="IsUser"/> — создан ПОЛЬЗОВАТЕЛЬСКОЙ операцией (для оборотов).
    /// <paramref name="CostUnknown"/> — стоимость посчитать было нечем (цена не задана): само
    /// <paramref name="Cost"/> при этом ноль, но отчёт покажет «?».</summary>
    private readonly record struct PrihodInfo(
        DateTime Date, DateTime? Departure, double Qty, double Mass, decimal Sum, decimal Cost,
        int Counterparty, int ObjRef, int SubjRef, int Phase, int Op, bool IsUser,
        bool CostUnknown = false, double Work = 0d,
        // ПЛАНОВЫЙ ЛИ ОБЪЕКТ — для служебного свойства «Тип объекта» (см. ObjectKind): вещь,
        // обязательство или плановое необязательство.
        bool Planned = false,
        // ОТЛОЖЕН ЛИ ОБЪЕКТ — для служебного свойства «Рз» (см. ObjectReserve).
        bool Reserved = false,
        // ОБЪЁМ, ДЛИНА, ПЛОЩАДЬ (этап 6): индекс – код измерителя; null – нули.
        double[]? OwnValues = null,
        // СОБСТВЕННАЯ ВЕЛИЧИНА (до перевода) – множитель пользовательских измерителей (05.10.2026).
        double OwnAmount = 0d,
        // ПВ И ОВ – накопители Труда (решение пользователя, 14.10.2026).
        double Consumed = 0d, double Spent = 0d)
    {
        public double Own(Measure m) => OwnValues is { } v && m.Code < v.Length ? v[m.Code] : 0d;
    }


    /// <summary>Значения указанных столбцов справочника по ID записи.</summary>
    /// <summary>Значения ветвей групп субъектов: имя — у субъекта своей группы, пусто — у прочих.</summary>
    private static void AddSubjectGroupValues(OleDbConnection conn,
        Dictionary<int, Dictionary<string, string>> subjRef, IReadOnlyList<string> groupNames)
    {
        try
        {
            using var cmd = new OleDbCommand(
                $"SELECT [ID], [Имя], {Q(SubjectSide.Column)} FROM {Q(SubjectSide.Table)}", conn);
            using var r = cmd.ExecuteReader();
            while (r.Read())
            {
                AL.Services.ReportBuild.Check();
                if (r[0] is null or DBNull)
                {
                    continue;
                }

                var id = Convert.ToInt32(r[0]);
                var name = r[1] is null or DBNull ? string.Empty : (r[1].ToString() ?? string.Empty).Trim();
                var group = SubjectSide.Read(r[2]);
                if (!subjRef.TryGetValue(id, out var map))
                {
                    subjRef[id] = map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                }

                foreach (var g in groupNames)
                {
                    AL.Services.ReportBuild.Check();
                    // «ТИПАЖ» (решение пользователя, 19.10.2026) – название группы субъекта.
                    map[g] = string.Equals(g, SubjectSide.KindTitle, StringComparison.OrdinalIgnoreCase) ? SubjectSide.KindOf(group)
                        : SubjectSide.GroupOf(g) == group ? name : string.Empty;
                }
            }
        }
        catch
        {
            // столбца групп нет — ветви остаются пустыми
        }
    }

    private static Dictionary<int, Dictionary<string, string>> LoadRefValues(
        OleDbConnection conn, string tableName, IEnumerable<string> columns)
    {
        var result = new Dictionary<int, Dictionary<string, string>>();
        var cols = columns.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        if (cols.Count == 0)
        {
            return result;
        }

        var colList = string.Join(", ", cols.Select(Q));
        try
        {
            using var cmd = new OleDbCommand($"SELECT [ID], {colList} FROM {Q(tableName)}", conn);
            using var r = cmd.ExecuteReader();
            while (r.Read())
            {
                AL.Services.ReportBuild.Check();
                if (r["ID"] is null or DBNull)
                {
                    continue;
                }

                var id = Convert.ToInt32(r["ID"]);
                var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                foreach (var c in cols)
                {
                    AL.Services.ReportBuild.Check();
                    // Денежные столбцы (напр. «Цена») ACE отдаёт с четырьмя знаками — показываем
                    // их ТОЧНО ТАК ЖЕ, КАК СПРАВОЧНИК: два знака обязательно, четыре — если есть
                    // («0.00##»). Жёсткое «0.00» показывало цену вида 0,0040 как 0,00, и в отчёте
                    // выходило, что вещь ничего не стоит, тогда как в справочнике у неё цена есть.
                    map[c] = r[c] switch
                    {
                        null or DBNull => string.Empty,
                        decimal m => m.ToString("0.00##", System.Globalization.CultureInfo.CurrentCulture),
                        var v => v.ToString() ?? string.Empty
                    };
                }

                result[id] = map;
            }
        }
        catch
        {
            // столбца может не быть — оставляем пусто
        }

        return result;
    }

    /// <summary>
    /// Запись справочника и величины объекта по всем измерителям (пусто – null) — для склейки и
    /// расчётов операций. Прежде читалась тройка К/М/Н, и пустое количество становилось единицей:
    /// объём, длина и площадь терялись (этап 6 «новых измерителей», 02.10.2026).
    /// </summary>
    private static (int ObjRef, Amounts A) ReadObjectRefAmounts(
        OleDbConnection conn, OleDbTransaction tx, int objectId)
    {
        using var cmd = new OleDbCommand(
            $"SELECT [Объект], {Measures.ColumnsSql()} FROM [Объекты] WHERE [ID] = ?", conn, tx);
        cmd.Parameters.Add("?", OleDbType.Integer).Value = objectId;
        using var r = cmd.ExecuteReader();
        if (!r.Read())
        {
            return (0, Amounts.Empty);
        }

        return (r["Объект"] is null or DBNull ? 0 : Convert.ToInt32(r["Объект"]), Amounts.Read(r));
    }


    /// <summary>
    /// Составные части соединения — с ID исходного объекта, записью справочника, числами
    /// и флагами. Порядок — по ID группы (как в истории), чтобы индексы совпали с деревом.
    /// </summary>
    private List<(int ObjectId, int ObjRef, int Qty, double Mass, decimal Sum, bool Composite, bool Complex)>
        ReadComponents(OleDbConnection conn, OleDbTransaction tx, int mergeOpId)
    {
        var list = new List<(int, int, int, double, decimal, bool, bool)>();

        var ids = new List<int>();
        using (var cmd = new OleDbCommand(
            "SELECT gr.[Объект] AS Obj FROM [Фаза] AS ph " +
            "INNER JOIN [Группы] AS gr ON gr.[Фаза] = ph.[ID] " +
            "WHERE ph.[Операция] = ? AND ph.[Расход] = True ORDER BY gr.[ID]", conn, tx))
        {
            cmd.Parameters.Add("?", OleDbType.Integer).Value = mergeOpId;
            using var r = cmd.ExecuteReader();
            while (r.Read())
            {
                AL.Services.ReportBuild.Check();
                if (r["Obj"] is null or DBNull)
                {
                    continue;
                }

                // ДУБЛИ ОТСЕКАЕМ — РОВНО КАК В PhaseObjects. По этому списку идёт ПОЗИЦИОННОЕ
                // изъятие части (путь из дерева — индекс здесь), а дерево строится по
                // PhaseObjects, который дубли отсекает. Разойдясь на одну задвоенную строку
                // «Группы», два списка сдвигались друг относительно друга — и «Разобрать»
                // изымала не ту часть: выбрали «Ручку», вынулся «Гвоздь».
                var obj = Convert.ToInt32(r["Obj"]);
                if (!ids.Contains(obj))
                {
                    ids.Add(obj);
                }
            }
        }

        foreach (var id in ids)
        {
            AL.Services.ReportBuild.Check();
            using var cmd = new OleDbCommand(
                // Составность и вещественность — по эталону названия (снятие чтений из «Объектов»).
                $"SELECT [Объект], [Количество], [Масса], [Сумма], {ObjectTraits.CompositeOfObjectSql()}, " +
                $"{ObjectTraits.ComplexOfObjectSql()} " +
                "FROM [Объекты] WHERE [ID] = ?", conn, tx);
            cmd.Parameters.Add("?", OleDbType.Integer).Value = id;
            using var r = cmd.ExecuteReader();
            if (!r.Read())
            {
                continue;
            }

            list.Add((
                id,
                r["Объект"] is null or DBNull ? 0 : Convert.ToInt32(r["Объект"]),
                r["Количество"] is null or DBNull ? 1 : Convert.ToInt32(r["Количество"]),
                r["Масса"] is null or DBNull ? 0d : Convert.ToDouble(r["Масса"]),
                r["Сумма"] is null or DBNull ? 0m : Convert.ToDecimal(r["Сумма"]),
                r["Составной"] is not (null or DBNull) && Convert.ToBoolean(r["Составной"]),
                r["Сложный"] is not (null or DBNull) && Convert.ToBoolean(r["Сложный"])));
        }

        return list;
    }
}

public sealed partial class AccessReferenceRepository
{
    /// <summary>
    /// СЛУЖЕБНЫЕ ПРИБАВКИ Рв И Ов (решение пользователя, 08.10.2026): служебные «Изменить» (9) и «Рабочее время» (15), где у
    /// объекта, выбывшего и вернувшегося, те же название и величины, а изменилось только рабочее либо отработанное время
    /// («Работа выполнена» в Ов субъекта, Ов орудия «Выполнить работу», Рв на передаваемое, зарплата). В оборотах отчёта они
    /// показываются как пользовательские. Копия с резервом и обнуление величины сюда не попадают: там Рв и Ов прежние.
    /// </summary>
    private static string LaborKey(Labor l)
        => string.Join(";", WorkTimeRule.Units(l.Work), WorkTimeRule.Units(l.Consumed), WorkTimeRule.Units(l.Spent));

    private static HashSet<int> WorkChangeOperations(OleDbConnection conn)
    {
        var sides = new Dictionary<int, (List<(int Ref, string Amounts, string Work)> Out,
            List<(int Ref, string Amounts, string Work)> In)>();
        using (var cmd = new OleDbCommand(
                   $"SELECT op.[ID], f.[Расход], o.[Объект], {Labor.ColumnsSql("o")}, {Measures.ColumnsSql("o")} "
                   + "FROM (([Операции] AS op INNER JOIN [Фаза] AS f ON f.[Операция] = op.[ID]) "
                   + "INNER JOIN [Группы] AS g ON g.[Фаза] = f.[ID]) INNER JOIN [Объекты] AS o ON g.[Объект] = o.[ID] "
                   + "WHERE (op.[Создание] = 1 AND op.[Номер операции] IN (9, 15)) OR op.[Номер операции] = " + OperationLabor.Operation, conn))
        using (var r = cmd.ExecuteReader())
        {
            while (r.Read())
            {
                AL.Services.ReportBuild.Check();
                var op = Convert.ToInt32(r[0]);
                if (!sides.TryGetValue(op, out var s))
                {
                    sides[op] = s = (new(), new());
                }

                var item = (r[2] is null or DBNull ? 0 : Convert.ToInt32(r[2]),
                    string.Join(";", Measures.All.Select(m => Amounts.Read(r).Value(m).ToString(System.Globalization.CultureInfo.InvariantCulture))),
                    LaborKey(Labor.Read(r)));
                (r[1] is not (null or DBNull) && Convert.ToBoolean(r[1]) ? s.Out : s.In).Add(item);
            }
        }

        var result = new HashSet<int>();
        foreach (var (op, s) in sides)
        {
            if (s.Out.Count == 0 || s.Out.Count != s.In.Count)
            {
                continue;
            }

            // Объекты – попарно (название и величины), хоть у одной пары изменилось Труд.
            var outs = s.Out.OrderBy(x => x.Ref).ThenBy(x => x.Amounts, StringComparer.Ordinal).ThenBy(x => x.Work, StringComparer.Ordinal).ToList();
            var ins = s.In.OrderBy(x => x.Ref).ThenBy(x => x.Amounts, StringComparer.Ordinal).ThenBy(x => x.Work, StringComparer.Ordinal).ToList();
            var same = true;
            var changed = false;
            for (var i = 0; i < outs.Count && same; i++)
            {
                AL.Services.ReportBuild.Check();
                same = outs[i].Ref == ins[i].Ref && outs[i].Amounts == ins[i].Amounts;
                changed |= outs[i].Work != ins[i].Work;   // Труд, Пв либо Ов (14.10.2026)
            }

            if (same && changed)
            {
                result.Add(op);
            }
        }

        return result;
    }

    /// <summary>
    /// ПРЕЖНИЕ ВЕРСИИ ЗАРЕЗЕРВИРОВАННОЙ ВЕЩИ (ошибка, найденная 08.10.2026): «Изменить» и «Рабочее время» (9, 15; в том числе
    /// служебные – Ов орудия «Выполнить работу») переносят резерв на преемника и у прежнего объекта его стирают
    /// (RepointReserve). Отчёт видел прежнюю версию свободной – износ и амортизация за время до перехода пропадали («×»).
    /// Теперь версия, выбывшая таким переходом в зарезервированного преемника (цепочкой), считается под тем же основанием,
    /// если появилась не раньше начала резервирования (ReservedFromOf преемника). Возвращает ключи резерва с прежними версиями.
    /// </summary>
    private Dictionary<int, WearInfo> WearOfVersions(OleDbConnection conn,
        IReadOnlyDictionary<int, PrihodInfo> prihod, IReadOnlyDictionary<int, int> reserveKeys)
    {
        var (keys, continued) = WithReservedPredecessors(conn, prihod, reserveKeys);
        var wear = WearInfosOf(conn, keys.Where(kv => !prihod[kv.Key].Planned));
        foreach (var id in continued)
        {
            AL.Services.ReportBuild.Check();
            if (wear.TryGetValue(id, out var w))
            {
                wear[id] = w with { CountFrom = prihod[id].Date };
            }
        }

        return wear;
    }

    private static (Dictionary<int, int> Keys, HashSet<int> Continued) WithReservedPredecessors(OleDbConnection conn,
        IReadOnlyDictionary<int, PrihodInfo> prihod, IReadOnlyDictionary<int, int> reserveKeys)
    {
        var result = new Dictionary<int, int>(reserveKeys);
        var continued = new HashSet<int>();

        // Переходы «тот же объект»: операции 9 и 15, где выбывший и появившийся – одного названия, по одному на название.
        var sides = new Dictionary<int, (List<(int Id, int Ref)> Out, List<(int Id, int Ref)> In)>();
        using (var cmd = new OleDbCommand(
                   "SELECT op.[ID], f.[Расход], g.[Объект], o.[Объект] FROM (([Операции] AS op INNER JOIN [Фаза] AS f ON f.[Операция] = op.[ID]) "
                   + "INNER JOIN [Группы] AS g ON g.[Фаза] = f.[ID]) INNER JOIN [Объекты] AS o ON g.[Объект] = o.[ID] "
                   + "WHERE op.[Номер операции] IN " + OperationLabor.RowWiseSql, conn))
        using (var r = cmd.ExecuteReader())
        {
            while (r.Read())
            {
                AL.Services.ReportBuild.Check();
                var op = Convert.ToInt32(r[0]);
                if (!sides.TryGetValue(op, out var s))
                {
                    sides[op] = s = (new(), new());
                }

                var item = (Convert.ToInt32(r[2]), r[3] is null or DBNull ? 0 : Convert.ToInt32(r[3]));
                (r[1] is not (null or DBNull) && Convert.ToBoolean(r[1]) ? s.Out : s.In).Add(item);
            }
        }

        var next = new Dictionary<int, int>();
        foreach (var (_, s) in sides)
        {
            foreach (var o in s.Out)
            {
                AL.Services.ReportBuild.Check();
                var same = s.In.Where(i => i.Ref == o.Ref).ToList();
                if (same.Count == 1 && s.Out.Count(x => x.Ref == o.Ref) == 1)
                {
                    next[o.Id] = same[0].Id;
                }
            }
        }

        var from = new Dictionary<int, DateTime?>();
        foreach (var (id, p) in prihod)
        {
            if (result.ContainsKey(id) || p.Planned || p.Departure is null)
            {
                continue;
            }

            var cur = id;
            var chain = new List<int>();
            for (var guard = 0; guard < 64 && next.TryGetValue(cur, out var succ); guard++)
            {
                AL.Services.ReportBuild.Check();
                cur = succ;
                chain.Add(cur);
                if (!reserveKeys.TryGetValue(cur, out var ground))
                {
                    continue;
                }

                if (!from.TryGetValue(cur, out var start))
                {
                    var (measure, value, _) = MeasureAndValue(conn, null, cur);
                    start = ReservedFromOf(conn, cur, ground, measure, value);
                    from[cur] = start;
                }

                if (start is DateTime s0 && p.Date >= s0)
                {
                    result[id] = ground;
                    continued.UnionWith(chain.Where(prihod.ContainsKey));   // версии после этой – только со своего появления
                }

                break;
            }
        }

        // Промежуточные версии цепочки получают основание сами: каждая выбывшая проходит этот цикл.
        return (result, continued);
    }
}
