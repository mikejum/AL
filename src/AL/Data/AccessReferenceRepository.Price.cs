using System.Data.OleDb;
using AL.Services;   // AppClock — текущий момент («Параметры системы»)

namespace AL.Data;

/// <summary>
/// ЦЕНА — служебное поле «Справочника объектов» и журнал «Архив цен» (см. <see cref="PriceCatalog"/>).
/// Здесь: восстановление служебных структур после очистки базы, запись в журнал, чтение цен
/// на момент (для «Остатков и оборотов») и сопровождение переименования объекта.
/// </summary>
public sealed partial class AccessReferenceRepository
{
    /// <summary>
    /// Завести всё, что нужно для цен: столбец `[Цена]` (CURRENCY) в «Справочнике объектов»,
    /// и порядок показа столбцов журнала «Архив цен». Схема живёт в эталоне базы,
    /// поэтому при обычной работе делать тут нечего; метод нужен ПОСЛЕ ОЧИСТКИ базы —
    /// она сносит пользовательские столбцы справочника и реестры, и служебные структуры цен приходится вернуть
    /// (см. <see cref="ClearAllData"/>). Безопасно вызывать многократно.
    /// </summary>
    public void EnsurePriceTables()
    {
        try
        {
            // 1. Служебные столбцы самого справочника объектов: цена и два коэффициента.
            var ownerColumns = GetColumnNames(PriceCatalog.OwnerTable).ToList();

            void AddOwner(string column, string ddlType)
            {
                if (ownerColumns.Any(c => string.Equals(c, column, StringComparison.OrdinalIgnoreCase)))
                {
                    return;
                }

                try
                {
                    ExecuteDdl($"ALTER TABLE {Q(PriceCatalog.OwnerTable)} ADD COLUMN {Q(column)} {ddlType}");
                }
                catch
                {
                    // столбец уже есть — не беда
                }
            }

            AddOwner(PriceCatalog.Price, "CURRENCY");
            // Коэффициенты — DOUBLE: это множители, а не деньги, и четыре знака после запятой
            // им нужны как массе (см. PriceCatalog).
            foreach (var f in Factors.All)
            {
                AddOwner(f.Column, "DOUBLE");
            }

            // Порядок ПОКАЗА столбцов архива: «Название» (ключ, окно ставит его первым), затем
            // «Момент регистрации», затем «Цена». В базе столбцы не переставить (ACE не умеет),
            // поэтому порядок держим в реестре «Порядок полей». Пишем только при расхождении:
            // каждое соединение с ACE стоит около трети секунды.
            try
            {
                var wanted = new[] { PriceCatalog.Moment, PriceCatalog.Price }
                    .Concat(Factors.All.Select(f => f.Column)).ToArray();
                var order = GetFieldOrder(PriceCatalog.Archive);
                var same = order.Count == wanted.Length
                           && wanted.Select((f, i) => order.TryGetValue(f, out var o) && o == i).All(ok => ok);
                if (!same)
                {
                    SetFieldPositions(PriceCatalog.Archive, wanted);
                }
            }
            catch
            {
                // реестра порядка нет — порядок столбцов журнала останется естественным
            }
        }
        catch
        {
            // База недоступна — экраны сообщат об этом сами.
        }
    }

    /// <summary>
    /// Записать в журнал ЦЕНУ И ВСЕ КОЭФФИЦИЕНТЫ. Момент — ТЕКУЩИЙ (пользователь его не
    /// задаёт), с точностью до минуты: ровно так он показан и правится, а ACE не хранит доли
    /// секунды.
    ///
    /// ⚠️ СТРОКА ЖУРНАЛА ХРАНИТ ВСЕ ЗНАЧЕНИЯ (решение пользователя), а пишется при
    /// изменении ЛЮБОГО из них. История общая: чтобы узнать положение на момент, довольно
    /// найти последнюю запись не позже него — и в ней уже всё. Веди Система по журналу на
    /// каждое поле, пришлось бы искать три разные записи и сводить их.
    /// </summary>
    public void ArchivePrice(string name, decimal? price, FactorValues factors, DateTime? moment,
        int? blockId = null)
    {
        var when = moment ?? AppClock.Now;
        using var conn = OpenConnection();
        ArchivePrice(conn, name, price, factors, when, blockId);
    }

    /// <summary>Та же запись истории на уже открытом соединении, в том числе при пакетной очистке коэффициентов.</summary>
    private static void ArchivePrice(OleDbConnection conn, string name, decimal? price, FactorValues factors,
        DateTime? moment, int? blockId)
    {
        var when = moment ?? AppClock.Now;
        when = when.AddTicks(-(when.Ticks % TimeSpan.TicksPerMinute));

        using var cmd = new OleDbCommand(
            $"INSERT INTO {Q(PriceCatalog.Archive)} " +
            $"({Q(PriceCatalog.Owner)}, {Q(PriceCatalog.Moment)}, {Q(PriceCatalog.Price)}, " +
            $"{Factors.ColumnsSql()}, {Q(PriceCatalog.Block)}, {Q(Operators.Column)}) VALUES (?, ?, ?, {Factors.PlaceholdersSql()}, ?, ?)",
            conn);

        cmd.Parameters.Add("?", OleDbType.VarWChar).Value =
            string.IsNullOrWhiteSpace(name) ? DBNull.Value : name;
        cmd.Parameters.Add("?", OleDbType.DBTimeStamp).Value = when;
        cmd.Parameters.Add("?", OleDbType.Currency).Value =
            price.HasValue ? price.Value : DBNull.Value;
        factors.AddParameters(cmd);
        // Ссылка на блок — у строк, записанных операцией; вписанное пользователем — без неё.
        cmd.Parameters.Add("?", OleDbType.Integer).Value =
            blockId.HasValue ? blockId.Value : DBNull.Value;
        cmd.Parameters.Add("?", OleDbType.Integer).Value = Operators.CurrentValue;   // кто записал (24.10.2026)

        cmd.ExecuteNonQuery();
    }

    /// <summary>Дополнить отсутствующие измерители узлов коэффициентами, не меняя записанных величин.</summary>
    public IReadOnlyList<Amounts?> AmountsAtMoments(IReadOnlyList<(int ObjRef, Amounts? Values, DateTime Moment)> items)
    {
        var result = items.Select(i => i.Values).ToArray();
        if (items.Count == 0) return result;
        EnsureFactorColumns();
        using var conn = OpenConnection();
        var contexts = LoadFactorContexts(conn, items.Select(i => i.Moment).Distinct().ToArray());
        foreach (var group in items.Select((item, index) => (item, index)).GroupBy(x => x.item.Moment))
        {
            AL.Services.ReportBuild.Check();
            var factors = contexts[group.Key];
            foreach (var (item, index) in group)
            {
                AL.Services.ReportBuild.Check();
                if (item.Values is not { } values || !factors.TryGetValue(item.ObjRef, out var factor)) continue;
                var original = values;
                var own = Measures.All.FirstOrDefault(m => original.Value(m) != 0m);
                if (own is null || own.IsMoney) continue;
                foreach (var measure in Measures.All.Where(m => !m.IsMoney && original.Value(m) == 0m))
                    if (factor.To(own, measure) is double k)
                        values = values.With(measure, Math.Round(original.Value(own) * (decimal)k,
                            measure.Decimals, MidpointRounding.AwayFromZero));
                result[index] = values;
            }
        }
        return result;
    }

    /// <summary>
    /// КОЭФФИЦИЕНТЫ ПЕРЕВОДА НА МОМЕНТ — по тому же правилу, что и цена: последняя запись
    /// журнала не позже момента, а нет истории вовсе — действующие значения справочника.
    /// Ключ — ID записи «Справочника объектов».
    ///
    /// ОТДЕЛЬНО ОТ ЦЕНЫ, и это не лишний проход: момент у них СВОЙ (в настройке отчёта две
    /// пары радиокнопок — своя для цены, своя для коэффициентов), да и нужны они не тогда,
    /// когда цена: цена — «Стоимости», коэффициенты — «Количеству» и «Массе».
    /// </summary>
    private Dictionary<int, FactorValues> LoadFactorContext(OleDbConnection conn, DateTime moment)
        => LoadFactorContexts(conn, new[] { moment })[moment];

    /// <summary>Справочник и архив читаются один раз для всех моментов узлов трассировки.</summary>
    private Dictionary<DateTime, Dictionary<int, FactorValues>> LoadFactorContexts(OleDbConnection conn, IReadOnlyList<DateTime> moments)
    {
        EnsureFactorColumns();
        var contexts = moments.Distinct().ToDictionary(m => m, _ => new Dictionary<int, FactorValues>());
        var catalog = new List<(int Id, string Name, FactorValues Values)>();
        try
        {
            using var cmd = new OleDbCommand($"SELECT [ID], {Q(PriceCatalog.Owner)}, {Factors.ColumnsSql()} "
                + $"FROM {Q(PriceCatalog.OwnerTable)}", conn);
            using var reader = cmd.ExecuteReader();
            while (reader.Read())
            {
                AL.Services.ReportBuild.Check();
                if (reader[0] is null or DBNull) continue;
                catalog.Add((Convert.ToInt32(reader[0]), reader[1] is null or DBNull ? string.Empty : (reader[1].ToString() ?? string.Empty).Trim(),
                    FactorValues.Read(reader)));
            }
        }
        catch (OperationCanceledException) { throw; }
        catch { return contexts; }

        var history = new Dictionary<string, List<(DateTime When, int Id, FactorValues Values)>>(StringComparer.CurrentCultureIgnoreCase);
        try
        {
            using var cmd = new OleDbCommand($"SELECT [ID], {Q(PriceCatalog.Owner)}, {Q(PriceCatalog.Moment)}, "
                + $"{Factors.ColumnsSql()} FROM {Q(PriceCatalog.Archive)}", conn);
            using var reader = cmd.ExecuteReader();
            while (reader.Read())
            {
                AL.Services.ReportBuild.Check();
                var name = reader[1] is null or DBNull ? string.Empty : (reader[1].ToString() ?? string.Empty).Trim();
                if (name.Length == 0 || reader[2] is not DateTime when) continue;
                if (!history.TryGetValue(name, out var rows)) history[name] = rows = new();
                rows.Add((when, reader[0] is null or DBNull ? 0 : Convert.ToInt32(reader[0]), FactorValues.Read(reader)));
            }
        }
        catch (OperationCanceledException) { throw; }
        catch { history.Clear(); }

        foreach (var rows in history.Values)
            rows.Sort((a, b) => a.When != b.When ? a.When.CompareTo(b.When) : a.Id.CompareTo(b.Id));
        foreach (var (moment, factors) in contexts)
        {
            AL.Services.ReportBuild.Check();
            foreach (var (id, name, current) in catalog)
            {
                // Истории нет — действующий справочник. Вся история позже момента — коэффициента ещё нет.
                factors[id] = history.TryGetValue(name, out var rows)
                    ? rows.LastOrDefault(r => r.When <= moment).Values : current;
            }
        }
        return contexts;
    }

    /// <summary>
    /// ЦЕНЫ И ОСНОВНАЯ ВАЛЮТА НА МОМЕНТ — всё, что нужно «Стоимости» в «Остатках и оборотах».
    /// Ключ обоих наборов — ID записи «Справочника объектов».
    ///
    /// ЦЕНА берётся из «Архива цен»: он журнал КАЖДОГО заданного значения, поэтому цена на
    /// момент — последняя запись не позже момента. Действующее значение из справочника идёт в
    /// ход только для объектов, у которых В АРХИВЕ НЕТ НИ ОДНОЙ ГОДНОЙ записи (архив правится
    /// вручную; без этой поблажки такой объект молча считался бы по нулю).
    ///
    /// ЦЕНА — <c>decimal?</c>, И ЭТО ГЛАВНОЕ ЗДЕСЬ РАЗЛИЧЕНИЕ. Ноль и «неизвестно» — разные
    /// вещи: ноль записан пользователем и значит, что вещь ничего не стоит, а null значит, что
    /// цены нет вовсе и стоимость посчитать НЕЧЕМ. Отчёт показывает эти случаи по-разному
    /// (ноль числом, неизвестность — знаком «?»), поэтому склеивать их здесь, в чтении, нельзя.
    /// Неизвестной цена оказывается в двух случаях: ячейка «Цены» пуста (в справочнике или в
    /// последней годной записи архива) либо в архиве есть история, но ВСЯ она позже момента —
    /// на тот момент цену ещё не назначали.
    ///
    /// ВАЛЮТА ОТЧЁТА (по умолчанию основная) определяется свойством «Валюта» объекта
    /// (допсправочник на «Названии»). Такие объекты берутся по номиналу, цена им не нужна.
    ///
    /// Справочник читается ОДИН раз на оба набора: каждое обращение к ACE недёшево, а отчёт и
    /// без того делает много запросов. Ошибки глушим: отчёт должен строиться и на базе, где
    /// журнала цен ещё нет.
    /// </summary>
    private (Dictionary<int, decimal?> Prices, HashSet<int> CurrencyRefs, HashSet<int> MainRefs) LoadPriceContext(
        OleDbConnection conn, DateTime moment, string? reportCurrency, string? mainCurrency = null, bool earliestIfNone = true)
    {
        var prices = new Dictionary<int, decimal?>();
        var currencyRefs = new HashSet<int>();
        var mainRefs = new HashSet<int>();

        // 1. Справочник (один проход): ID → название и действующая цена (null — не задана).
        List<(int Id, string Name, decimal? Price)> catalog;
        try
        {
            // В области чтения – раз (07.10.2026): «Себестоимость» строила контекст на каждую дату поступления.
            catalog = Memo("price:catalog", () => ReadPriceCatalogRows(conn));
        }
        catch
        {
            return (prices, currencyRefs, mainRefs);
        }

        // 2. Архив: по названию — последняя запись не позже момента. Строки без момента
        //    пропускаем целиком (датировать их нечем — вручную такое завести можно).
        //    При совпадении моментов (они хранятся с точностью до минуты) побеждает запись с
        //    бо́льшим [ID] — то есть введённая позже.
        var latest = new Dictionary<string, (DateTime When, int Id, decimal? Price)>(
            StringComparer.CurrentCultureIgnoreCase);
        // Имена, у которых в архиве вообще есть годная (датированная) запись — пусть даже вся
        // их история ПОЗЖЕ момента. Тогда на тот момент цены ещё не назначали, и берётся
        // САМАЯ РАННЯЯ из известных (решение пользователя, 01.10.2026; прежде – «неизвестна»), а не
        // действующая: без этого набора «записей нет вовсе» и «все записи из будущего» неразличимы.
        var known = new HashSet<string>(StringComparer.CurrentCultureIgnoreCase);
        // САМАЯ РАННЯЯ ЦЕНА ПОСЛЕ МОМЕНТА – когда на сам момент цены ещё не было (решение пользователя,
        // 01.10.2026): цену обычно вносят задним числом, уже после начала учёта.
        var earliest = new Dictionary<string, (DateTime When, int Id, decimal? Price)>(StringComparer.CurrentCultureIgnoreCase);
        try
        {
            foreach (var (rowId, name, moment0, rowPrice) in Memo("price:archive", () => ReadPriceArchiveRows(conn)))
            {
                if (name.Length == 0 || moment0 is not DateTime when)
                {
                    continue; // строка без момента: датировать нечем, в расчёт не берём
                }

                known.Add(name);

                if (when > moment)
                {
                    var laterId = rowId;
                    var laterPrice = rowPrice;
                    if (laterPrice is not null
                        && (!earliest.TryGetValue(name, out var first) || when < first.When
                            || (when == first.When && laterId > first.Id)))
                    {
                        earliest[name] = (when, laterId, laterPrice);
                    }

                    continue;
                }

                var id = rowId;
                var price = rowPrice;
                if (!latest.TryGetValue(name, out var best)
                    || when > best.When
                    || (when == best.When && id >= best.Id))
                {
                    latest[name] = (when, id, price);
                }
            }
        }
        catch
        {
            // журнала нет — обойдёмся действующими ценами справочника
            latest.Clear();
            known.Clear();
            earliest.Clear();
        }

        foreach (var (id, name, current) in catalog)
        {
            prices[id] = name.Length == 0 || !known.Contains(name)
                ? current                                                      // истории нет — действующая цена
                : latest.TryGetValue(name, out var best) ? best.Price
                // ВСЯ ИСТОРИЯ ПОЗЖЕ МОМЕНТА – самая ранняя известная цена (решение пользователя, 01.10.2026;
                // прежде – «неизвестна»).
                // «Остатки и обороты» и «Трассировка» (стоимость, эталон) – цены на момент нет, она неизвестна (решение пользователя,
                // 15.10.2026: earliestIfNone = false); амортизация – тоже; самая ранняя – только «Себестоимость» (уходит).
                : earliestIfNone && earliest.TryGetValue(name, out var first) ? first.Price : null;
        }

        // 3. Ссылки объектов ИСКОМОЙ валюты: имена из связанной таблицы допсправочника (в самом
        //    справочнике «Название» — Memo, а по Memo Access не соединяет), сопоставление — в памяти.
        //    Наборов ДВА, и оба берутся здесь же: справочник с архивом читать второй раз ради
        //    одного лишь набора ссылок — непозволительная роскошь (каждое обращение к базе
        //    недёшево, ради того и заведён этот единый проход).
        currencyRefs = RefsOfCurrency(conn, catalog, reportCurrency);

        var main = (mainCurrency ?? string.Empty).Trim();
        mainRefs = main.Length > 0
            && !string.Equals(main, (reportCurrency ?? string.Empty).Trim(),
                StringComparison.CurrentCultureIgnoreCase)
            ? RefsOfCurrency(conn, catalog, main)
            : new HashSet<int>();

        return (prices, currencyRefs, mainRefs);
    }

    /// <summary>Справочник для цен: ID, название, действующая цена (см. LoadPriceContext; в области чтения – раз).</summary>
    private static List<(int Id, string Name, decimal? Price)> ReadPriceCatalogRows(OleDbConnection conn)
    {
        var catalog = new List<(int Id, string Name, decimal? Price)>();
        using var cmd = new OleDbCommand(
            $"SELECT [ID], {Q(PriceCatalog.Owner)}, {Q(PriceCatalog.Price)} " +
            $"FROM {Q(PriceCatalog.OwnerTable)}", conn);
        using var r = cmd.ExecuteReader();
        while (r.Read())
        {
            if (r[0] is null or DBNull)
            {
                continue;
            }

            catalog.Add((
                Convert.ToInt32(r[0]),
                r[1] is null or DBNull ? string.Empty : (r[1].ToString() ?? string.Empty).Trim(),
                r[2] is null or DBNull ? (decimal?)null : Convert.ToDecimal(r[2])));
        }

        return catalog;
    }

    /// <summary>«Архив цен» целиком: ID, название, момент (пусто – нет), цена (см. LoadPriceContext; в области чтения – раз).</summary>
    private static List<(int Id, string Name, DateTime? When, decimal? Price)> ReadPriceArchiveRows(OleDbConnection conn)
    {
        var rows = new List<(int Id, string Name, DateTime? When, decimal? Price)>();
        using var cmd = new OleDbCommand(
            $"SELECT [ID], {Q(PriceCatalog.Owner)}, {Q(PriceCatalog.Moment)}, {Q(PriceCatalog.Price)} " +
            $"FROM {Q(PriceCatalog.Archive)}", conn);
        using var r = cmd.ExecuteReader();
        while (r.Read())
        {
            rows.Add((
                r[0] is null or DBNull ? 0 : Convert.ToInt32(r[0]),
                r[1] is null or DBNull ? string.Empty : (r[1].ToString() ?? string.Empty).Trim(),
                r[2] is DateTime when ? when : null,
                r[3] is null or DBNull ? (decimal?)null : Convert.ToDecimal(r[3])));
        }

        return rows;
    }

    /// <summary>
    /// Ссылки объектов справочника, помеченных данной валютой. Пусто — валюта не задана,
    /// допсправочник не заведён или таких объектов нет.
    /// </summary>
    private HashSet<int> RefsOfCurrency(OleDbConnection conn,
        List<(int Id, string Name, decimal? Price)> catalog, string? currency)
    {
        var refs = new HashSet<int>();
        var wanted = (currency ?? string.Empty).Trim();
        if (wanted.Length == 0)
        {
            return refs;
        }

        try
        {
            // Валюта — столбец самого справочника объектов (решение пользователя, 05.10.2026).
            var names = new HashSet<string>(
                ReadCurrencyByName(conn)
                    .Where(kv => string.Equals(kv.Value, wanted, StringComparison.CurrentCultureIgnoreCase))
                    .Select(kv => kv.Key),
                StringComparer.CurrentCultureIgnoreCase);

            foreach (var (id, name, _) in catalog)
            {
                if (name.Length > 0 && names.Contains(name))
                {
                    refs.Add(id);
                }
            }
        }
        catch
        {
            // допсправочник «Валюта» ещё не заведён — валют нет
        }

        return refs;
    }

    /// <summary>
    /// СТОИМОСТЬ движения для отчёта «Остатки и обороты»: ИЗМЕРИТЕЛЬ × ЦЕНА.
    ///
    /// Измеритель — то единственное числовое поле, которым объект задан (правило типов):
    /// штучный — количество, весовой — масса, денежный — номинал. Логических неувязок быть не
    /// может: поле всегда ровно одно.
    ///
    /// Сравнение с нулём — ПО МОДУЛЮ: у планового удаления определяющее поле хранится со
    /// ЗНАКОМ МИНУС, и такое движение должно давать отрицательную стоимость, а не ноль
    /// (иначе плановое выбытие не вычиталось бы из остатка в денежном выражении).
    ///
    /// ИСКЛЮЧЕНИЕ — ВАЛЮТА ОТЧЁТА: такие объекты идут по НОМИНАЛУ, есть за ними цена или нет.
    /// Деньги стоят ровно столько, сколько на них написано.
    ///
    /// ВАЛЮТА ОТЧЁТА — не обязательно основная. Цены в базе выражены в ОСНОВНОЙ валюте, поэтому
    /// отчёт в другой валюте считается так:
    ///   • объект в валюте отчёта — по номиналу (он уже в нужной валюте);
    ///   • деньги ОСНОВНОЙ валюты — номинал ÷ <paramref name="currencyPrice"/>. Своя цена у
    ///     основной валюты может быть записана (основную валюту меняют, и вчерашняя цена
    ///     никуда не девается), но ПОКА ВАЛЮТА ОСНОВНАЯ, она роли не играет: рубль стоит
    ///     рубль. Считать такие деньги общим правилом «измеритель × цена» было бы неверно —
    ///     они пошли бы по случайной старой цене или, чаще, по нулю, и рублёвые остатки молча
    ///     пропали бы из долларового отчёта;
    ///   • всякий другой — измеритель × цена (она в основной валюте) ÷ цену валюты отчёта.
    ///
    /// <paramref name="currencyPrice"/> — цена ЕДИНИЦЫ валюты отчёта в основной валюте
    /// (сколько рублей за доллар). Отчёт в основной валюте — тот же случай при цене 1,
    /// поэтому отдельной ветки нет.
    ///
    /// ЦЕНА НЕ ЗАДАНА (null) — И У ОБЪЕКТА, И У ВАЛЮТЫ ОТЧЁТА — ЭТО НЕ НОЛЬ, А НЕИЗВЕСТНОСТЬ.
    /// Считать её мы всё равно можем только нулём (иного числа взять неоткуда), но ОТДАЁМ ОБ
    /// ЭТОМ ПРИЗНАК: отчёт покажет в такой ячейке «?» вместо нуля. Разница существенная —
    /// ноль значит «вещь ничего не стоит», «?» значит «мы не знаем, сколько она стоит», и
    /// молча выдавать второе за первое нельзя. Ноль, ЗАПИСАННЫЙ пользователем (и у объекта, и
    /// у валюты), — обычное число: стоимость нулевая, признака неизвестности нет.
    ///
    /// НЕИЗВЕСТНОСТЬ ОТМЕЧАЕТСЯ, ТОЛЬКО ЕСЛИ ЦЕНА ВООБЩЕ НУЖНА. Нулевой измеритель даёт
    /// нулевую стоимость при любой цене — вопросительный знак там был бы ложной тревогой;
    /// объекты в валюте отчёта идут по номиналу, цена им не нужна вовсе; деньгам основной
    /// валюты не нужна СВОЯ цена (она по определению единица), но нужна цена валюты отчёта.
    ///
    /// ДЕЛИМ, а не умножаем на заранее посчитанный 1/цена: 900 ÷ 90 даёт ровно 10, тогда как
    /// 900 × (1/90) — 9,999…, и такой хвост тянулся бы по всем итогам.
    ///
    /// Правило самосогласовано: объект в валюте отчёта, посчитанный общим путём, дал бы
    /// номинал × цену_валюты ÷ цену_валюты = номинал — ровно то, что даёт первый.
    /// </summary>
    /// <returns>Стоимость и признак «цена неизвестна» (стоимость при нём всегда ноль).</returns>
    internal static (decimal Cost, bool Unknown) CostOf(bool isReportCurrency, Amounts amounts,
        decimal? price, decimal? currencyPrice = 1m, bool isMainCurrency = false)
    {
        var sum = amounts.Value(Measures.Sum);

        // Объект в валюте отчёта — по номиналу: он уже выражен в нужной валюте, и никакая
        // цена (ни своя, ни валютная) в счёт не идёт. Неизвестности здесь быть не может.
        if (isReportCurrency)
        {
            return (sum, false);
        }

        if (isMainCurrency)
        {
            // Деньги основной валюты: номинал ÷ цену валюты отчёта. Своя цена не нужна.
            if (sum == 0m)
            {
                return (0m, false);
            }

            if (currencyPrice is not decimal mainRate)
            {
                return (0m, true);   // цена валюты отчёта неизвестна — пересчитать нечем
            }

            // Записанный ноль — обычное число: пересчитывать не через что, стоимость нулевая
            // (и никакого деления на ноль). Отчёт в основной валюте сюда не попадает: там 1.
            return mainRate == 0m ? (0m, false) : (sum / mainRate, false);
        }

        // ИЗМЕРИТЕЛЬ (правило типов): первый ненулевой показатель в порядке перечня (количество,
        // масса, номинал, …). Сравнение с нулём по модулю — у планового выбытия поле хранится со
        // знаком минус, и стоимость такого движения обязана быть отрицательной, а не нулевой.
        var measure = amounts.FirstNonZero() is { } own ? amounts.Value(own) : 0m;

        if (measure == 0m)
        {
            return (0m, false);   // считать нечего — цена не понадобилась, вопроса нет
        }

        if (price is not decimal unit || currencyPrice is not decimal rate)
        {
            return (0m, true);    // нет цены объекта либо цены валюты отчёта — неизвестность
        }

        return rate == 0m ? (0m, false) : (measure * unit / rate, false);
    }

    /// <summary>
    /// СЛОВАРЬ ВАЛЮТ: значения словаря поля «Валюта» ПЛЮС значения, уже проставленные объектам.
    /// Объединение, а не «одно вместо другого»: основную валюту вписывают руками на пустой базе
    /// (объектов ещё нет), а объектам её проставляют позже — оба источника нужны сразу.
    /// Сравнение без учёта регистра, порядок — по алфавиту.
    /// </summary>
    public IReadOnlyList<string> GetCurrencyDictionary()
    {
        var seen = new HashSet<string>(StringComparer.CurrentCultureIgnoreCase);
        var list = new List<string>();

        void AddAll(IEnumerable<string> values)
        {
            foreach (var v in values)
            {
                var t = (v ?? string.Empty).Trim();
                if (t.Length > 0 && seen.Add(t))
                {
                    list.Add(t);
                }
            }
        }

        try
        {
            // Без проверки «а заведён ли словарь»: её ответ нам не нужен, а стоит она ещё
            // одного обращения к базе — при отсутствии словаря значений просто не будет.
            AddAll(GetFieldDictionaryValues(CurrencyField));
        }
        catch
        {
            // словаря поля нет — обойдёмся значениями объектов
        }

        try
        {
            // Валюта — столбец самого справочника объектов (решение пользователя, 05.10.2026).
            AddAll(GetDistinctColumnValues(PriceCatalog.OwnerTable, CurrencyField));
        }
        catch
        {
            // столбца ещё нет — остаётся словарь поля
        }

        list.Sort(StringComparer.CurrentCultureIgnoreCase);
        return list;
    }

    /// <summary>Дописать значение в словарь поля «Валюта» (заведя словарь, если его нет).</summary>
    public void AddCurrencyToDictionary(string currency)
    {
        var value = TextNorm.Normalize(currency);
        if (value.Length == 0)
        {
            return;
        }

        try
        {
            EnsureFieldDictionary(CurrencyField);
            AbsorbIntoFieldDictionary(CurrencyField, value);
        }
        catch
        {
            // не удалось завести словарь — значение всё равно сохранено в параметрах
        }
    }

    /// <inheritdoc />
    public bool RenameCurrency(string oldName, string newName)
    {
        UnitShow.Invalidate();   // единицы и валюты для показа устарели (см. UnitShow)
        var from = TextNorm.Normalize(oldName);
        var to = TextNorm.Normalize(newName);
        if (from.Length == 0 || to.Length == 0
            || string.Equals(from, to, StringComparison.CurrentCulture))
        {
            return false;
        }

        // ВАЛЮТА ХРАНИТСЯ ТЕКСТОМ, А НЕ ССЫЛКОЙ НА КЛЮЧ. Она лежит в двух местах: значением
        // столбца «Валюта» у записей допсправочника (у каждого денежного объекта своя строка)
        // и строкой в СЛОВАРЕ этого поля. Ключей у неё нет, поэтому переименование — это
        // именно правка текста в обоих местах, одной транзакцией.
        var changed = false;
        EnsureUnitsTable();
        EnsureNameUnitsTable();
        using var conn = OpenConnection();
        using var tx = BeginTx(conn);
        try
        {
            RenameCurrencyUnits(conn, tx, from, to);

            // Валюта — столбец самого справочника объектов (решение пользователя, 05.10.2026).
            {
                using var cmd = new OleDbCommand(
                    $"UPDATE {Q(PriceCatalog.OwnerTable)} SET {Q(CurrencyField)} = ? WHERE {Q(CurrencyField)} = ?",
                    conn, tx);
                cmd.Parameters.Add("?", OleDbType.VarWChar).Value = to;
                cmd.Parameters.Add("?", OleDbType.VarWChar).Value = from;
                changed |= cmd.ExecuteNonQuery() > 0;
            }

            if (FindFieldDictionary(CurrencyField) is { } dict)
            {
                // Ключевой столбец словаря поля назван ИМЕНЕМ ПОЛЯ (см. GetOrCreateFieldDictionary).
                using var cmd = new OleDbCommand(
                    $"UPDATE {Q(dict.TableName)} SET {Q(CurrencyField)} = ? WHERE {Q(CurrencyField)} = ?",
                    conn, tx);
                cmd.Parameters.Add("?", OleDbType.VarWChar).Value = to;
                cmd.Parameters.Add("?", OleDbType.VarWChar).Value = from;
                changed |= cmd.ExecuteNonQuery() > 0;
            }

            CommitTx(conn, tx);
        }
        catch
        {
            try { tx.Rollback(); } catch { /* игнорируем */ }
            throw;
        }

        return changed;
    }

    /// <summary>
    /// ПЕРЕИМЕНОВАНИЕ ВАЛЮТЫ ПЕРЕИМЕНОВЫВАЕТ И ЕЁ ЕДИНИЦЫ (решение пользователя, 06.10.2026): ярлык валюты в «Единицах
    /// измерения» переходит к новому названию со всеми единицами («копейки» и т. п.), основная единица получает имя
    /// валюты; ключи единиц прежние – единицы названий («Единицы названий») остаются в силе. Прежде ярлык старой валюты
    /// оставался сиротой, а новая получала одну основную единицу. Единицы, оставшиеся у новой валюты от прежних правок
    /// (валюты в базе не было – иначе это не переименование), удаляются вместе со ссылками на них.
    /// </summary>
    private void RenameCurrencyUnits(OleDbConnection conn, OleDbTransaction tx, string from, string to)
    {
        OleDbCommand Cmd(string sql, params object[] args)
        {
            var cmd = new OleDbCommand(sql, conn, tx);
            foreach (var a in args)
            {
                cmd.Parameters.Add("?", a is int ? OleDbType.Integer : OleDbType.VarWChar).Value = a;
            }

            return cmd;
        }

        var code = Measures.Sum.Code;
        var units = Q(MeasureUnits.Table);
        var currency = Q(MeasureUnits.Currency);
        var measure = Q(MeasureUnits.MeasureCode);

        // Сравнение текста в Access без учёта регистра: «рубли» → «Рубли» – та же валюта, сирот нет.
        if (!string.Equals(from, to, StringComparison.CurrentCultureIgnoreCase))
        {
            var orphans = new List<int>();
            using (var sel = Cmd($"SELECT {Q(MeasureUnits.Id)} FROM {units} WHERE {measure} = ? AND {currency} = ?", code, to))
            using (var r = sel.ExecuteReader())
            {
                while (r.Read())
                {
                    orphans.Add(Convert.ToInt32(r[0]));
                }
            }

            foreach (var id in orphans)
            {
                using (var del = Cmd($"DELETE FROM {Q(MeasureUnits.NameUnitsTable)} WHERE {Q(MeasureUnits.NameUnitUnit)} = ?", id))
                {
                    del.ExecuteNonQuery();
                }

                using var delUnit = Cmd($"DELETE FROM {units} WHERE {Q(MeasureUnits.Id)} = ?", id);
                delUnit.ExecuteNonQuery();
            }
        }

        using (var baseName = Cmd(
                   $"UPDATE {units} SET {Q(MeasureUnits.Name)} = ? WHERE {measure} = ? AND {currency} = ? AND {Q(MeasureUnits.IsBase)} = True",
                   to, code, from))
        {
            baseName.ExecuteNonQuery();
        }

        using var rename = Cmd($"UPDATE {units} SET {currency} = ? WHERE {measure} = ? AND {currency} = ?", to, code, from);
        rename.ExecuteNonQuery();
    }

    /// <summary>Имя служебного поля валюты (столбец самого справочника объектов с 05.10.2026).</summary>
    private const string CurrencyField = PriceCatalog.Currency;

    /// <summary>
    /// ЭТАЛОНЫ СТОИМОСТИ — денежные объекты справочника: у кого проставлена «Валюта», тот и
    /// деньги (правило Системы «валюта ⇒ объект денежный»). Отдаём пару «название — валюта».
    ///
    /// ЗАЧЕМ ЭТАЛОН, А НЕ ПРОСТО ВАЛЮТА. Пересчёт отчёта в неосновную валюту идёт через ЦЕНУ
    /// денег этой валюты. Но одну валюту могут нести НЕСКОЛЬКО объектов («Доллар» и «Доллар
    /// США»), и цены у них разные — коэффициент оказывался неопределённым, и Система брала
    /// первый попавшийся. Объект же всегда один, и цена у него одна: выбирая эталон, а не
    /// валюту, пользователь задаёт коэффициент однозначно. Валюта эталона при этом
    /// продолжает работать как раньше — ПО НОМИНАЛУ идут ВСЕ объекты той же валюты, а не
    /// один только эталон: доллар остаётся долларом, каким объектом его ни назови.
    ///
    /// Порядок — по названию. Ошибки глушим: списку эталонов позволительно быть пустым
    /// (допсправочник «Валюта» могли ещё не завести).
    /// </summary>
    public IReadOnlyList<PriceStandard> GetPriceStandards()
    {
        var list = new List<PriceStandard>();
        try
        {
            // Валюта — столбец самого справочника объектов (решение пользователя, 05.10.2026).
            using var conn = OpenConnection();
            foreach (var (name, currency) in ReadCurrencyByName(conn))
            {
                list.Add(new PriceStandard(name, currency));
            }
        }
        catch
        {
            // столбца «Валюта» ещё нет — эталонов не бывает
        }

        list.Sort((a, b) => string.Compare(a.Name, b.Name, StringComparison.CurrentCultureIgnoreCase));
        return list;
    }

    /// <summary>
    /// ДЕЙСТВУЮЩИЕ цены справочника: название → цена (null — не задана). Именно действующие,
    /// из самого справочника, а не из архива на момент: смена основной валюты — событие
    /// «сейчас», и курс для неё берётся по сегодняшней цене.
    /// </summary>
    public IReadOnlyDictionary<string, decimal?> GetCatalogPrices()
    {
        var map = new Dictionary<string, decimal?>(StringComparer.CurrentCultureIgnoreCase);
        try
        {
            using var conn = OpenConnection();
            using var cmd = new OleDbCommand(
                $"SELECT {Q(PriceCatalog.Owner)}, {Q(PriceCatalog.Price)} FROM {Q(PriceCatalog.OwnerTable)}", conn);
            using var r = cmd.ExecuteReader();
            while (r.Read())
            {
                var name = r[0] is null or DBNull ? string.Empty : (r[0].ToString() ?? string.Empty).Trim();
                if (name.Length > 0)
                {
                    map[name] = r[1] is null or DBNull ? (decimal?)null : Convert.ToDecimal(r[1]);
                }
            }
        }
        catch
        {
            // справочник недоступен — считаем, что цен нет
        }

        return map;
    }

    /// <summary>
    /// Есть ли в базе ХОТЬ ОДНА записанная цена — в справочнике объектов или в архиве.
    /// Нужно смене основной валюты: пересчитывать нечего — и спрашивать не о чем, и запрещать
    /// не за что (на пустой базе основную валюту как раз и задают в первый раз).
    /// </summary>
    public bool HasAnyPrice()
    {
        try
        {
            using var conn = OpenConnection();

            bool Any(string table)
            {
                try
                {
                    using var cmd = new OleDbCommand(
                        $"SELECT COUNT(*) FROM {Q(table)} WHERE {Q(PriceCatalog.Price)} IS NOT NULL", conn);
                    return Convert.ToInt32(cmd.ExecuteScalar() ?? 0) > 0;
                }
                catch
                {
                    return false;   // таблицы или столбца нет — цен в ней и подавно
                }
            }

            return Any(PriceCatalog.OwnerTable) || Any(PriceCatalog.Archive);
        }
        catch
        {
            return false;
        }
    }

    /// <summary>
    /// ДЕНОМИНАЦИЯ: разделить ВСЕ записанные цены на курс — и действующие в «Справочнике
    /// объектов», и всю историю в «Архиве цен». Нужна при смене основной валюты: цены
    /// записаны в ней, и без пересчёта они молча стали бы числами в неизвестно чём.
    ///
    /// ДВЕ ТАБЛИЦЫ И ОДНА ТРАНЗАКЦИЯ. Пересчитать справочник и не пересчитать архив (или
    /// наоборот) — хуже, чем не пересчитывать вовсе: отчёт на сегодня и отчёт на вчера
    /// разошлись бы в разы, и понять почему было бы нельзя. Либо оба, либо ни одного.
    ///
    /// ПУСТЫЕ ЦЕНЫ НЕ ТРОГАЕМ (WHERE ... IS NOT NULL): пустая цена — «неизвестна», и делить
    /// незнание не на что; сделав из неё ноль, мы объявили бы вещь бесплатной.
    ///
    /// ЕДИНЫЙ КУРС НА ВСЮ ИСТОРИЮ. Курсы прошлых лет в базе не хранятся — их просто нет,
    /// и взять неоткуда. Это денежная деноминация: все прежние цены выражаются в новой
    /// валюте по сегодняшнему соотношению. Зато остаётся верным главный закон Системы —
    /// «все цены записаны в текущей основной валюте», — и отчёты на разные даты по-прежнему
    /// сравнимы между собой.
    ///
    /// Округление — то, что даёт сам ACE для типа CURRENCY (четыре знака). Ошибки НЕ глушим:
    /// пересчёт либо прошёл целиком, либо не начинался, и пользователь должен об этом узнать.
    /// </summary>
    public void RescalePrices(decimal rate)
    {
        if (rate <= 0m)
        {
            throw new InvalidOperationException("Курс пересчёта должен быть больше нуля.");
        }

        var tables = GetTableNames();
        (string Table, string Column)[] targets = new (string Table, string Column)[]
        {
            (PriceCatalog.OwnerTable, PriceCatalog.Price), (PriceCatalog.Archive, PriceCatalog.Price),
        }.Where(t => tables.Any(x => string.Equals(x, t.Table, StringComparison.OrdinalIgnoreCase))).ToArray();

        using var conn = OpenConnection();
        using var tx = BeginTx(conn);
        try
        {
            // СНАЧАЛА СЧИТАЕМ ПОТЕРИ. Цена в базе — тип CURRENCY, четыре знака после запятой.
            // Делёж на крупный курс превращает мелкие цены в 0,0000 — а НОЛЬ в Системе значит
            // «вещь ничего не стоит», в отличие от пустоты («цена неизвестна»). Такой пересчёт
            // не просто теряет точность: он МЕНЯЕТ УТВЕРЖДЕНИЕ о вещи, и вернуть прежнее число
            // будет уже неоткуда. Нашли хоть одну такую цену — не начинаем вовсе.
            int Vanishing(string table, string column)
            {
                try
                {
                    using var cmd = new OleDbCommand(
                        $"SELECT COUNT(*) FROM {Q(table)} WHERE {Q(column)} IS NOT NULL " +
                        $"AND {Q(column)} <> 0 AND ABS({Q(column)} / ?) < 0.00005",
                        conn, tx);
                    cmd.Parameters.Add("?", OleDbType.Currency).Value = rate;
                    return Convert.ToInt32(cmd.ExecuteScalar() ?? 0);
                }
                catch
                {
                    return 0;   // таблицы нет — и терять в ней нечего
                }
            }

            var lost = targets.Sum(t => Vanishing(t.Table, t.Column));
            if (lost > 0)
            {
                throw new InvalidOperationException(
                    $"курс слишком велик: {lost} цен(ы) или сумм(ы) обратились бы в ноль, "
                    + "то есть из «стоит копейки» стали бы «не стоит ничего». "
                    + "Цена хранится с четырьмя знаками после запятой.");
            }

            void Divide(string table, string column)
            {
                using var cmd = new OleDbCommand(
                    $"UPDATE {Q(table)} SET {Q(column)} = {Q(column)} / ? " +
                    $"WHERE {Q(column)} IS NOT NULL", conn, tx);
                cmd.Parameters.Add("?", OleDbType.Currency).Value = rate;
                cmd.ExecuteNonQuery();
            }

            foreach (var t in targets)
            {
                Divide(t.Table, t.Column);
            }
            CommitTx(conn, tx);
        }
        catch
        {
            try { tx.Rollback(); } catch { /* игнорируем */ }
            throw;
        }
    }

    /// <summary>
    /// ПЕРЕОЦЕНКА (решение пользователя, 30.09.2026): цена каждой записи «Справочника объектов»
    /// из <paramref name="ids"/> умножается на <paramref name="factor"/> (1 + процент/100), и
    /// новая цена заносится в «Архив цен» вместе с действующими коэффициентами – как при правке
    /// цены руками (строка журнала хранит цену и все коэффициенты). Записи без цены пропускаются: цена
    /// неизвестна, переоценивать нечего. Всё одной транзакцией. Возвращает число переоценённых.
    /// </summary>
    public int RevaluePrices(IReadOnlyList<int> ids, decimal factor)
    {
        if (factor < 0m)
        {
            throw new InvalidOperationException("Цена не может стать отрицательной.");
        }

        EnsureFactorColumns();
        var when = AppClock.Now;
        when = when.AddTicks(-(when.Ticks % TimeSpan.TicksPerMinute));

        using var conn = OpenConnection();
        using var tx = BeginTx(conn);
        try
        {
            var done = 0;
            foreach (var id in ids.Distinct())
            {
                string name;
                decimal price;
                FactorValues factors;
                using (var read = new OleDbCommand(
                           $"SELECT {Q(PriceCatalog.Owner)}, {Q(PriceCatalog.Price)}, {Factors.ColumnsSql()} " +
                           $"FROM {Q(PriceCatalog.OwnerTable)} WHERE [ID] = ?", conn, tx))
                {
                    read.Parameters.Add("?", OleDbType.Integer).Value = id;
                    using var r = read.ExecuteReader();
                    if (r is null || !r.Read() || r.IsDBNull(1))
                    {
                        continue;   // записи нет либо цена не задана
                    }

                    name = r.IsDBNull(0) ? string.Empty : Convert.ToString(r.GetValue(0)) ?? string.Empty;
                    price = Convert.ToDecimal(r.GetValue(1));
                    factors = FactorValues.Read(r);
                }

                // Четыре знака – столько хранит CURRENCY; округляем сами, чтобы журнал и
                // справочник держали одно и то же число.
                var now = Math.Round(price * factor, 4, MidpointRounding.AwayFromZero);

                using (var upd = new OleDbCommand(
                           $"UPDATE {Q(PriceCatalog.OwnerTable)} SET {Q(PriceCatalog.Price)} = ? WHERE [ID] = ?",
                           conn, tx))
                {
                    upd.Parameters.Add("?", OleDbType.Currency).Value = now;
                    upd.Parameters.Add("?", OleDbType.Integer).Value = id;
                    upd.ExecuteNonQuery();
                }

                using (var arc = new OleDbCommand(
                           $"INSERT INTO {Q(PriceCatalog.Archive)} " +
                           $"({Q(PriceCatalog.Owner)}, {Q(PriceCatalog.Moment)}, {Q(PriceCatalog.Price)}, " +
                           $"{Factors.ColumnsSql()}, {Q(Operators.Column)}) VALUES (?, ?, ?, {Factors.PlaceholdersSql()}, ?)", conn, tx))
                {
                    arc.Parameters.Add("?", OleDbType.VarWChar).Value =
                        string.IsNullOrWhiteSpace(name) ? DBNull.Value : name.Trim();
                    arc.Parameters.Add("?", OleDbType.DBTimeStamp).Value = when;
                    arc.Parameters.Add("?", OleDbType.Currency).Value = now;
                    factors.AddParameters(arc);
                    arc.Parameters.Add("?", OleDbType.Integer).Value = Operators.CurrentValue;
                    arc.ExecuteNonQuery();
                }

                done++;
            }

            CommitTx(conn, tx);
            return done;
        }
        catch
        {
            try { tx.Rollback(); } catch { /* игнорируем */ }
            throw;
        }
    }

    /// <summary>
    /// ЦЕНА ЭТАЛОНА на момент — тот самый коэффициент пересчёта: сколько единиц ОСНОВНОЙ
    /// валюты дают за единицу валюты эталона. Читается ровно так же, как любая цена (через
    /// «Архив цен» на момент), — иначе исторический отчёт считался бы по сегодняшнему курсу.
    ///
    /// NULL — ЦЕНА НЕИЗВЕСТНА: эталона с таким названием в справочнике нет либо цена ему не
    /// задана. Пересчитывать не через что, и отчёт покажет «?» (но построится). Записанный
    /// ноль возвращается числом: это объявленная нулевой цена, а не незнание.
    /// </summary>
    public decimal? GetStandardPrice(string standard, DateTime moment)
    {
        var wanted = (standard ?? string.Empty).Trim();
        if (wanted.Length == 0)
        {
            return null;
        }

        using var conn = OpenConnection();
        var (prices, _, _) = LoadPriceContext(conn, moment, null, earliestIfNone: false);   // эталон отчётов – как сама стоимость (15.10.2026)
        return CatalogIdByName(conn, wanted) is int id && prices.TryGetValue(id, out var price)
            ? price
            : null;
    }

    /// <summary>
    /// ID записи «Справочника объектов» по названию. Сравниваем В ПАМЯТИ, а не запросом:
    /// «Название» — поле Memo, а по Memo ACE соединяет и сравнивает не всегда предсказуемо
    /// (по этой же причине названия сопоставляются в памяти и в <see cref="RefsOfCurrency"/>).
    /// </summary>
    private static int? CatalogIdByName(OleDbConnection conn, string name)
    {
        try
        {
            using var cmd = new OleDbCommand(
                $"SELECT [ID], {Q(PriceCatalog.Owner)} FROM {Q(PriceCatalog.OwnerTable)}", conn);
            using var r = cmd.ExecuteReader();
            while (r.Read())
            {
                if (r[0] is null or DBNull)
                {
                    continue;
                }

                var current = r[1] is null or DBNull ? string.Empty : (r[1].ToString() ?? string.Empty).Trim();
                if (string.Equals(current, name, StringComparison.CurrentCultureIgnoreCase))
                {
                    return Convert.ToInt32(r[0]);
                }
            }
        }
        catch
        {
            // справочник недоступен — эталон не опознан
        }

        return null;
    }

    // ЦЕНЫ ПО ВАЛЮТЕ (GetCurrencyPrice) ЗДЕСЬ БОЛЬШЕ НЕТ. Она брала первую ненулевую цену
    // среди объектов валюты — то есть при нескольких долларах с разными ценами выбирала за
    // пользователя, и результат зависел от порядка записей в справочнике. Теперь коэффициент
    // задаёт ЭТАЛОН (конкретный денежный объект, см. GetStandardPrice): у объекта цена одна,
    // и выбирать не из чего.

    /// <summary>
    /// Цена за ЕДИНИЦУ объекта из его стоимости.
    ///
    /// «Стоимость» — величина, приходящаяся на объект ЦЕЛИКОМ; цена — на единицу. Единицу
    /// задаёт тип объекта, а тип — единственное заполненное числовое поле (правило типов,
    /// см. <c>ObjectNumericRule</c>): штучный — количество, весовой — масса, денежный —
    /// номинал. Возвращает null, если делить не на что (все три поля пусты или нули) —
    /// тогда цена не записывается вовсе.
    ///
    /// Округление — до двух знаков: столько же знаков допускает ручной ввод цены.
    /// </summary>
    /// <remarks>Делитель — первый показатель больше нуля в порядке измерителей (перегрузка прежней тройкой
    /// снята, этап 6 «новых измерителей», 02.10.2026).</remarks>
    internal static decimal? UnitPriceFromCost(decimal cost, Amounts amounts)
    {
        var own = Measures.All.FirstOrDefault(m => amounts.Value(m) > 0m);
        if (own is null)
        {
            return null;
        }

        var divisor = amounts.Value(own);
        if (divisor <= 0m)
        {
            return null; // величина меньше сотой доли копейки — делить не на что
        }

        // ЧЕТЫРЕ ЗНАКА (решение пользователя). Прежде округляли до двух: тысяча спичек за
        // 100 давала 0,10 за штуку — верно, а миллион за 100 давал ноль, и цена не писалась
        // вовсе. Четыре знака и дешёвую единицу сохраняют, и потерю на округлении уменьшают
        // на два порядка.
        return decimal.Round(cost / divisor, 4, MidpointRounding.AwayFromZero);
    }

    /// <summary>
    /// ЦЕНА ПОКУПКИ ПО СДЕЛКЕ С ЧУЖИМ (решение пользователя). У обмена со своим цену считает само
    /// ядро обмена (см. WriteSidePrice в ExchangeObjectsCore): там обе стороны известны разом. У
    /// чужого вторая сторона приходит позже — получением по названиям (без синхронизации) либо
    /// ответом контрагента (с синхронизацией), — и до сих пор цена там не писалась вовсе
    /// (замечено пользователем). Правило то же, что у своих: отдали ТОЛЬКО ДЕНЬГИ, получили
    /// неденежное в отношении один к одному — цена за единицу записывается в справочник и архив.
    ///
    /// Зовётся В ТРАНЗАКЦИИ сделки: цена появляется (или нет) вместе с самой операцией.
    /// Неизвестный курс хоть одних денег — цены нет: выдумывать курс Система не вправе.
    /// </summary>
    /// <param name="paid">Отданное: ссылка справочника и номинал.</param>
    /// <param name="received">Полученное: ссылка справочника и величины.</param>
    /// <remarks>Величины — по всем измерителям (перегрузка прежней тройкой снята, этап 6 «новых измерителей»,
    /// 02.10.2026: она теряла объём, длину и площадь).</remarks>
    private void WritePurchasePriceTx(OleDbConnection conn, OleDbTransaction tx,
        IReadOnlyList<(int ObjRef, decimal Sum)> paid,
        IReadOnlyList<(int ObjRef, Amounts A)> received,
        DateTime moment, string? mainCurrency, int blockId)
    {
        if (!AutoPriceEnabled || paid.Count != 1 || received.Count != 1)
        {
            return;
        }

        var payment = paid[0];
        var goods = received[0];
        var rates = ResolveMoneyRates(conn, tx, new[] { payment.ObjRef, goods.ObjRef }, mainCurrency);
        if (rates.ContainsKey(payment.ObjRef) && rates.ContainsKey(goods.ObjRef))
        {
            TryWriteCurrencyExchangePrice(conn, tx, payment.ObjRef, payment.Sum, goods.ObjRef,
                goods.A.Value(Measures.Sum), moment, mainCurrency, blockId);
            return;
        }

        if (!rates.TryGetValue(payment.ObjRef, out var rate) || rate is not decimal known
            || UnitPriceFromCost(Math.Abs(payment.Sum) * known, goods.A.Abs()) is not decimal unitPrice
            || unitPrice <= 0m)
        {
            return;
        }

        var name = ReadCatalogName(conn, tx, goods.ObjRef).Trim();
        if (name.Length > 0)
        {
            WritePriceTx(conn, tx, name, unitPrice, moment, blockId);
        }
    }

    private bool TryWriteCurrencyExchangePrice(OleDbConnection conn, OleDbTransaction tx,
        int paidRef, decimal paidSum, int receivedRef, decimal receivedSum,
        DateTime moment, string? mainCurrency, int blockId, bool allowReverse = true)
    {
        if (paidRef == receivedRef || paidSum == 0m || receivedSum == 0m
            || ReadPriceInfo(conn, tx, new[] { paidRef, receivedRef }, mainCurrency) is not { } info
            || !info.TryGetValue(paidRef, out var paid) || !paid.Money
            || !info.TryGetValue(receivedRef, out var received) || !received.Money
            || paid.Main == received.Main || (!allowReverse && !paid.Main))
        {
            return false;
        }

        var foreignRef = paid.Main ? receivedRef : paidRef;
        var rate = paid.Main ? Math.Abs(paidSum / receivedSum) : Math.Abs(receivedSum / paidSum);
        WritePriceTx(conn, tx, ReadCatalogName(conn, tx, foreignRef).Trim(), rate, moment, blockId);
        return true;
    }

    /// <summary>
    /// ЦЕНА ПОКУПКИ У ПЛАНОВОГО ОБМЕНА (тесты пользователя № 7–9, 13.09.2026). Фактический обмен
    /// на деньги цену пишет (ExchangeWithoutSync, ExchangeObjectsCore), а плановый — окна шлют его
    /// в ExchangePlanned / ExchangePlannedByNames — не писал вовсе: цена зависела от того, «сейчас»
    /// ли стоит момент. Правило то же, что у фактического (см. WritePurchasePriceTx): мы отдали
    /// только деньги и получили неденежное — цена полученному. Со СВОИМ контрагентом — и в обратную
    /// сторону (он заплатил деньгами за наше), как у ExchangeObjectsCore.
    ///
    /// Числа — по измерителю: у объекта с массой или номиналом делителем служит он, а не количество
    /// (у составного рядом с количеством лежит масса частей).
    /// </summary>
    /// <remarks>Перегрузка прежней тройкой снята (этап 6 «новых измерителей», 02.10.2026).</remarks>
    private void WritePlannedExchangePrices(OleDbConnection conn, OleDbTransaction tx, int counterpartyId,
        IReadOnlyList<(int ObjRef, Amounts A)> given,
        IReadOnlyList<(int ObjRef, Amounts A)> taken,
        DateTime moment, string? mainCurrency, int blockId)
    {
        // Измеритель — первый показатель больше нуля из НЕШТУЧНЫХ в порядке перечня (масса,
        // номинал, объём, …); нет такого — как есть (количество).
        static (int ObjRef, Amounts A) ByMeasure((int ObjRef, Amounts A) x)
            => Measures.All.FirstOrDefault(m => !m.IsPiece && x.A.Value(m) > 0m) is { } own
                ? (x.ObjRef, Amounts.Single(own, x.A[own]))
                : x;

        if (AutoPriceEnabled && given.Count == 1 && taken.Count == 1
            && TryWriteCurrencyExchangePrice(conn, tx, given[0].ObjRef, given[0].A.Value(Measures.Sum),
                taken[0].ObjRef, taken[0].A.Value(Measures.Sum), moment, mainCurrency, blockId))
        {
            return;
        }

        var givenGoods = given.Select(ByMeasure).ToList();
        var takenGoods = taken.Select(ByMeasure).ToList();

        WritePurchasePriceTx(conn, tx, given.Select(g => (g.ObjRef, g.A.Value(Measures.Sum))).ToList(),
            takenGoods, moment, mainCurrency, blockId);

        if (IsOwnSubjectTx(conn, tx, counterpartyId))
        {
            WritePurchasePriceTx(conn, tx, taken.Select(t => (t.ObjRef, t.A.Value(Measures.Sum))).ToList(),
                givenGoods, moment, mainCurrency, blockId);
        }
    }

    /// <summary>
    /// Параметр системы «Высчитывать цену автоматически» (по умолчанию да). Читается из
    /// сохранённых настроек НАПРЯМУЮ: репозиторий о состоянии окон не знает, а настройка
    /// одна на приложение. Правило простое: снят флажок — Система не назначает цен ни одной
    /// операцией; цены, ВПИСАННЫЕ пользователем (справочник объектов, архив цен), это,
    /// разумеется, не затрагивает.
    /// </summary>
    private static bool AutoPriceEnabled => UserSettings.Current.AutoPrice;

    /// <summary>
    /// Записать цену объекта В ТОЙ ЖЕ ТРАНЗАКЦИИ, что и вызвавшая операция: действующее
    /// значение — в «Справочник объектов», строку — в «Архив цен». Нужно обмену: цену он
    /// проставляет сам, и она должна появиться (или не появиться) вместе с самой операцией.
    ///
    /// Отдельного соединения здесь быть не может: оно не увидит незавершённую транзакцию и
    /// упрётся в блокировку файла ACE.
    ///
    /// Момент округляется до минуты — ровно так цена показывается и правится в архиве.
    /// Ошибки НЕ глушим: если журнал цен недоступен, операция должна отказать целиком, а не
    /// разойтись с архивом молча (таблицы заводятся при каждом старте, см. EnsurePriceTables).
    /// </summary>
    private static void WritePriceTx(OleDbConnection conn, OleDbTransaction tx,
        string name, decimal price, DateTime moment, int blockId)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            return;
        }

        var when = moment.AddTicks(-(moment.Ticks % TimeSpan.TicksPerMinute));

        using (var upd = new OleDbCommand(
                   $"UPDATE {Q(PriceCatalog.OwnerTable)} SET {Q(PriceCatalog.Price)} = ? " +
                   $"WHERE {Q(PriceCatalog.Owner)} = ?", conn, tx))
        {
            upd.Parameters.Add("?", OleDbType.Currency).Value = price;
            upd.Parameters.Add("?", OleDbType.VarWChar).Value = name;
            upd.ExecuteNonQuery();
        }

        // СТРОКА ЖУРНАЛА ХРАНИТ ВСЕ ЗНАЧЕНИЯ (см. ArchivePrice): цену и ДЕЙСТВУЮЩИЕ коэффициенты.
        // Прежде коэффициенты оставались пустыми, а отчёт берёт последнюю строку целиком — и
        // автоцена покупки молча стирала коэффициенты (найдено тестами пользователя, 13.09.2026).
        var factors = FactorValues.Empty;
        using (var sel = new OleDbCommand(
                   $"SELECT {Factors.ColumnsSql()} FROM {Q(PriceCatalog.OwnerTable)} " +
                   $"WHERE {Q(PriceCatalog.Owner)} = ?", conn, tx))
        {
            sel.Parameters.Add("?", OleDbType.VarWChar).Value = name;
            using var r = sel.ExecuteReader();
            if (r.Read())
            {
                factors = FactorValues.Read(r);
            }
        }

        using (var ins = new OleDbCommand(
                   $"INSERT INTO {Q(PriceCatalog.Archive)} " +
                   $"({Q(PriceCatalog.Owner)}, {Q(PriceCatalog.Moment)}, {Q(PriceCatalog.Price)}, " +
                   $"{Factors.ColumnsSql()}, {Q(PriceCatalog.Block)}, {Q(Operators.Column)}) VALUES (?, ?, ?, {Factors.PlaceholdersSql()}, ?, ?)", conn, tx))
        {
            ins.Parameters.Add("?", OleDbType.VarWChar).Value = name;
            ins.Parameters.Add("?", OleDbType.DBTimeStamp).Value = when;
            ins.Parameters.Add("?", OleDbType.Currency).Value = price;
            factors.AddParameters(ins);
            // Автоматическая строка — со ссылкой на блок, который её записал (см. PriceCatalog.Block).
            ins.Parameters.Add("?", OleDbType.Integer).Value = blockId;
            ins.Parameters.Add("?", OleDbType.Integer).Value = Operators.CurrentValue;
            ins.ExecuteNonQuery();
        }
    }

    /// <summary>
    /// ЦЕНЫ И «ДЕНЕЖНОСТЬ» НАЗВАНИЙ, УЧАСТВУЮЩИХ В ОПЕРАЦИИ: по ссылке справочника —
    /// действующая цена, признак денежного объекта и признак ОСНОВНОЙ валюты.
    ///
    /// Деньги узнаются ровно так же, как в обмене (см. <see cref="ResolveMoneyRates"/>): по
    /// свойству «Валюта» дополнительного справочника, привязанного к «Названию». Соединить
    /// таблицы запросом нельзя (в справочнике «Название» — Memo, а по Memo ACE не соединяет),
    /// поэтому сопоставляем в памяти — тем же приёмом, что и всюду в ценах.
    ///
    /// NULL (а не пустой словарь) значит «ВАЛЮТ НЕ ВИДНО»: привязка есть, но прочитать её не
    /// удалось. Отличить деньги от вещей мы в этом случае не можем, а первое правило цены
    /// операций — деньгам цену не назначать; значит, не назначаем никому. Отсутствие самой
    /// привязки — не ошибка, а обычная база без валют: там всякий объект неденежный.
    /// </summary>
    private Dictionary<int, (decimal? Price, bool Money, bool Main)>? ReadPriceInfo(
        OleDbConnection conn, OleDbTransaction tx, IReadOnlyList<int> objRefs, string? mainCurrency = null)
    {
        var result = new Dictionary<int, (decimal? Price, bool Money, bool Main)>();
        var refs = objRefs.Where(r => r > 0).Distinct().ToList();
        if (refs.Count == 0)
        {
            return result;
        }

        // Валюта — столбец самого справочника объектов (решение пользователя, 05.10.2026).
        Dictionary<string, string> currencyOf;
        try
        {
            currencyOf = ReadCurrencyByName(conn, tx);
        }
        catch
        {
            return null;   // столбца «Валюта» нет либо он недоступен — деньги неотличимы
        }

        var main = (mainCurrency ?? UserSettings.Current.MainCurrency ?? string.Empty).Trim();
        using (var cmd = new OleDbCommand(
            $"SELECT [ID], {Q(PriceCatalog.Owner)}, {Q(PriceCatalog.Price)} " +
            $"FROM {Q(PriceCatalog.OwnerTable)} WHERE [ID] IN ({string.Join(",", refs)})", conn, tx))
        using (var r = cmd.ExecuteReader())
        {
            while (r.Read())
            {
                var id = Convert.ToInt32(r[0]);
                var owner = r[1] is null or DBNull ? string.Empty : (r[1].ToString() ?? string.Empty).Trim();
                var price = r[2] is null or DBNull ? (decimal?)null : Convert.ToDecimal(r[2]);
                var currency = owner.Length > 0 && currencyOf.TryGetValue(owner, out var c) ? c : string.Empty;
                var money = currency.Length > 0;
                result[id] = (price, money,
                    money && string.Equals(currency, main, StringComparison.CurrentCultureIgnoreCase));
            }
        }

        return result;
    }

    /// <summary>
    /// НАЗВАНИЕ НА ВЫХОДЕ ОПЕРАЦИИ — НОВОЕ? Новым считается и заведённое самой операцией
    /// (<paramref name="created"/>), и заведённое ОКНОМ операции непосредственно перед ней
    /// (<paramref name="createdNames"/>).
    ///
    /// Второе не тонкость, а главный случай: окно пишет в справочник свойства нового объекта
    /// (см. ObjectCatalogFields.EnsureRecord) — отдельным соединением и до транзакции, — и
    /// внутри операции название выглядит уже существующим. Без этого списка правило «г» гасило
    /// бы цену всегда, и Система не записала бы её ни разу.
    ///
    /// Сравниваем ПО НОРМАЛИЗОВАННОМУ виду: окно нормализует имя (TextNorm), операция —
    /// тоже, но приходит имя сюда как ввёл пользователь.
    /// </summary>
    private static bool IsNewCatalogName(string name, bool created,
        IReadOnlyCollection<string>? createdNames)
    {
        if (created)
        {
            return true;
        }

        if (createdNames is null || createdNames.Count == 0)
        {
            return false;
        }

        var wanted = TextNorm.Normalize(name);
        return createdNames.Any(n => string.Equals(TextNorm.Normalize(n), wanted,
            StringComparison.CurrentCultureIgnoreCase));
    }

    /// <summary>
    /// ЦЕНЫ ОБЪЕКТОВ, ПОЯВИВШИХСЯ В РЕЗУЛЬТАТЕ ОПЕРАЦИИ, — и запись их в ТОЙ ЖЕ ТРАНЗАКЦИИ.
    /// Помимо ручного ввода в справочнике и обмена цена возникает у самих операций — там,
    /// где Система может вывести её из уже известных. Правила:
    ///
    ///   а) ДЕНЕЖНОМУ объекту цену операция не назначает: у денег цена — это курс, и берётся
    ///      он не отсюда;
    ///   б) ХОТЬ У ОДНОГО УЧАСТНИКА ЦЕНЫ НЕТ — на выходе цены не будет: вывести её не из
    ///      чего, а принять неизвестное за ноль значило бы выдать догадку за данные;
    ///   в) объект СОХРАНИЛ НАЗВАНИЕ — цену не трогаем: она уже есть и принадлежит названию;
    ///   г) название НОВОЕ, НО В СПРАВОЧНИКЕ УЖЕ ЕСТЬ — тоже не трогаем: это чужая цена, и
    ///      операция не вправе её переписывать.
    ///      в и г вместе: цена пишется ТОЛЬКО названию, заведённому этой самой операцией
    ///      (о том и говорит признак NewName у выхода);
    ///   д) СБОРКА: объект стоит столько, сколько все его части по отдельности;
    ///   е) СПЛАВЛЕНИЕ: то же самое, но учитывается объект по массе — выходит средняя цена;
    ///   ж) РАЗРЕЗАНИЕ, ИЗМЕНЕНИЕ, РАСПЛАВЛЕНИЕ: у объекта на выходе ЦЕНА ИСХОДНОГО
    ///      (<paramref name="inheritPrice"/>) — вещь та же, изменилась её форма, а не цена.
    ///
    /// д и е — ОДИН расчёт: стоимость входов, делённая на измеритель выхода. Цена в Системе
    /// всегда за ЕДИНИЦУ измерителя (см. <see cref="CostOf"/> и <see cref="UnitPriceFromCost"/>),
    /// а измеритель задаёт тип объекта: у собранного это количество (одна штука — вся сумма
    /// частей), у сплавленного — масса, отчего и получается средняя. Отдельного правила для
    /// среднего не нужно: оно выходит само.
    ///
    /// ж — ПРОСТО ПЕРЕНОС ЧИСЛА, но только пока ИЗМЕРИТЕЛЬ ТОТ ЖЕ. У разрезания так и есть:
    /// части того же рода, что и целое, и цена за единицу у них та же — стоимость делится
    /// между ними сама, пропорционально величинам. А расплавление меняет измеритель (штуки
    /// становятся массой), и его же может сменить изменение: цена за штуку не равна цене за
    /// грамм, переносить число нельзя. Тогда сохраняем не цену, а СТОИМОСТЬ — объект стоит
    /// столько же, сколько стоил, — то есть считаем по тому же правилу, что д и е. Если при
    /// этом выходов НЕСКОЛЬКО, не делаем ничего: как разделить стоимость между ними, знает
    /// только пользователь.
    ///
    /// РАЗБОРКА и РАЗЛОЖЕНИЕ (Номера 5 и 8) сюда не обращаются вовсе: у появляющихся частей
    /// названия прежние, их цена лежит в справочнике, а если не лежит — вывести её из цены
    /// целого нельзя (какая часть чего стоит, знает только пользователь).
    ///
    /// НУЛЕВУЮ ЦЕНУ НЕ ПИШЕМ: у расчётной она означает не «вещь бесплатна», а потерю на
    /// округлении, — а объявить вещь бесплатной вправе только пользователь.
    ///
    /// <paramref name="info"/> читается ОДИН РАЗ НА ОПЕРАЦИЮ (см. <see cref="ReadPriceInfo"/>):
    /// он стоит отдельного соединения, а выходов у операции бывает много.
    /// </summary>
    /// <remarks>Величины — по всем измерителям (перегрузка прежними тройками снята, этап 6 «новых
    /// измерителей», 02.10.2026: она теряла объём, длину и площадь).</remarks>
    private void WriteOperationPrices(OleDbConnection conn, OleDbTransaction tx,
        IReadOnlyDictionary<int, (decimal? Price, bool Money, bool Main)> info,
        IReadOnlyList<(int ObjRef, Amounts A)> inputs,
        IReadOnlyList<(int Ref, bool NewName, Amounts A)> outputs,
        bool inheritPrice, DateTime moment, int blockId)
    {
        // ПАРАМЕТР СИСТЕМЫ «ВЫСЧИТЫВАТЬ ЦЕНУ АВТОМАТИЧЕСКИ». Снят — Система цен не назначает
        // вовсе: все цены вписывает пользователь. Проверка стоит В НАЧАЛЕ, до всякого чтения
        // базы: при выключенном расчёте не нужен и он.
        if (!AutoPriceEnabled)
        {
            return;
        }

        // в, г: цена пишется только названиям, появившимся вместе с операцией.
        var fresh = outputs.Where(o => o.Ref > 0 && o.NewName).ToList();
        if (fresh.Count == 0 || inputs.Count == 0)
        {
            return;
        }

        // б: стоимость входов по действующим ценам; хоть одна неизвестна — выходим ни с чем.
        // Деньги основной валюты идут по номиналу (их «цена» — единица по определению),
        // прочие — по своей цене, то есть по курсу: ровно так же, как считает обмен.
        //
        // ПУСТАЯ ЦЕНА ЗАПРЕЩАЕТ ЗАПИСЬ ДАЖЕ ПРИ НУЛЕВОМ ИЗМЕРИТЕЛЕ. Стоимость такого объекта
        // и вправду нулевая при любой цене (CostOf не считает её неизвестной — там и вопроса
        // нет), но правило «б» говорит не о стоимости, а об УЧАСТНИКЕ: объект без цены в
        // операции есть, и цену на выходе Система не выводит.
        var cost = 0m;
        foreach (var i in inputs)
        {
            if (!info.TryGetValue(i.ObjRef, out var src) || (src.Price is null && !src.Main))
            {
                return;
            }

            var (part, unknown) = CostOf(false, i.A, src.Price, 1m, src.Main);
            if (unknown)
            {
                return;
            }

            cost += part;
        }

        // Измеритель входа — только когда вход один: переносить цену (ж) есть откуда лишь
        // тогда. У сборки и сплавления входов много, но им перенос и не нужен. Измеритель —
        // первый показатель больше нуля в порядке перечня (прежнее NumericTypeOf).
        var inputKind = inputs.Count == 1 ? inputs[0].A.FirstPositiveOrQty() : null;

        var priced = new HashSet<int>();
        foreach (var o in fresh)
        {
            if (!priced.Add(o.Ref))
            {
                continue;   // одно название на несколько выходов — цена у него одна
            }

            // а: деньгам цену назначает курс, а не операция.
            if (!info.TryGetValue(o.Ref, out var output) || output.Money)
            {
                continue;
            }

            decimal? price;
            var inherited = inheritPrice && inputKind is not null
                && ReferenceEquals(inputKind, o.A.FirstPositiveOrQty());
            if (inherited)
            {
                price = info[inputs[0].ObjRef].Price;    // ж: измеритель тот же — цена та же
            }
            else if (inheritPrice && outputs.Count > 1)
            {
                continue;   // измеритель сменился, а выходов несколько — делить нечем
            }
            else
            {
                price = UnitPriceFromCost(cost, o.A);
            }

            // НОЛЬ ПЕРЕНОСИМ, НО НЕ ВЫЧИСЛЯЕМ. Записанный пользователем ноль — объявленная
            // цена («вещь ничего не стоит»), и у части того же рода она та же; а ноль, вышедший
            // из расчёта, означает лишь потерю на округлении, и выдавать его за объявленный
            // нельзя — там честнее «?» (цена неизвестна).
            if (price is not decimal value || value < 0m || (!inherited && value == 0m))
            {
                continue;
            }

            var owner = ReadCatalogName(conn, tx, o.Ref).Trim();
            if (owner.Length == 0)
            {
                continue;
            }

            WritePriceTx(conn, tx, owner, value, moment, blockId);
        }
    }

    /// <summary>
    /// ОТМЕНА ОПЕРАЦИИ УБИРАЕТ ЗА СОБОЙ И ЦЕНУ. Операция, породившая новое название, назначает
    /// ему цену (правила «в»–«ж»), а обмен — купленному объекту: цена пишется и в «Справочник
    /// объектов» (столбец «Цена»), и в «Архив цен». Отменили операцию — назначать эту цену
    /// больше не из чего, а она оставалась действующей и молча шла в отчёты по стоимости.
    ///
    /// ЧТО УДАЛЯЕМ — ПО ССЫЛКЕ НА БЛОК (решение пользователя, 13.09.2026): ровно строки архива,
    /// записанные отменяемыми блоками (цена операции, цена покупки, коэффициенты, определённые
    /// операцией). Прежде искали по названию и моменту — все строки не раньше регистрации блока —
    /// и задевали цены, вписанные пользователем позже, а название, у которого есть и другие
    /// объекты, не трогали вовсе, хотя цену ему назначила именно отменяемая операция.
    ///
    /// ДЕЙСТВУЮЩИЕ ЗНАЧЕНИЯ СПРАВОЧНИКА — ПОСЛЕДНЯЯ УЦЕЛЕВШАЯ СТРОКА ЖУРНАЛА: цена и все
    /// коэффициенты (строка хранит их вместе); не осталось ни одной — пусто, как у названия, которому
    /// их не задавали. Названия, у которых удалять было нечего, не трогаются.
    ///
    /// Строки, записанные до появления ссылки (у них её нет), отмена больше не находит — их
    /// не отличить от вписанных пользователем.
    ///
    /// САМА ЗАПИСЬ СПРАВОЧНИКА ОСТАЁТСЯ. Отмена не удаляет объекты, а помечает их выбывшими —
    /// они нужны истории и отчётам за прошлые даты и по-прежнему ссылаются на это название.
    /// Удалив запись справочника, мы оборвали бы эти ссылки.
    ///
    /// ОШИБКИ ГЛУШИМ ЦЕЛИКОМ, включая чтение регистрации: сама отмена важнее уборки за ней
    /// (в старой базе архива может и не быть вовсе).
    /// </summary>
    private void CleanupUndonePrices(OleDbConnection conn, OleDbTransaction tx, string blockList)
    {
        if (string.IsNullOrWhiteSpace(blockList))
        {
            return;
        }

        try
        {
            // Названия, которым отменяемые блоки писали строки журнала.
            var owners = new HashSet<string>(StringComparer.CurrentCultureIgnoreCase);
            using (var cmd = new OleDbCommand(
                $"SELECT DISTINCT {Q(PriceCatalog.Owner)} FROM {Q(PriceCatalog.Archive)} " +
                $"WHERE {Q(PriceCatalog.Block)} IN ({blockList})", conn, tx))
            using (var r = cmd.ExecuteReader())
            {
                while (r.Read())
                {
                    if (r[0] is not (null or DBNull) && (r[0].ToString() ?? string.Empty).Trim() is { Length: > 0 } n)
                    {
                        owners.Add(n);
                    }
                }
            }

            if (owners.Count == 0)
            {
                return;   // цен эти блоки не писали
            }

            using (var del = new OleDbCommand(
                $"DELETE FROM {Q(PriceCatalog.Archive)} WHERE {Q(PriceCatalog.Block)} IN ({blockList})", conn, tx))
            {
                del.ExecuteNonQuery();
            }

            foreach (var owner in owners)
            {
                // Действующие значения — из последней уцелевшей строки (нет её — пусто).
                object price = DBNull.Value;
                var factors = FactorValues.Empty;
                using (var cmd = new OleDbCommand(
                    $"SELECT TOP 1 {Q(PriceCatalog.Price)}, {Factors.ColumnsSql()} " +
                    $"FROM {Q(PriceCatalog.Archive)} " +
                    $"WHERE {Q(PriceCatalog.Owner)} = ? AND {Q(PriceCatalog.Moment)} IS NOT NULL " +
                    $"ORDER BY {Q(PriceCatalog.Moment)} DESC, [ID] DESC", conn, tx))
                {
                    cmd.Parameters.Add("?", OleDbType.VarWChar).Value = owner;
                    using var r = cmd.ExecuteReader();
                    if (r.Read())
                    {
                        price = r[0] ?? DBNull.Value;
                        factors = FactorValues.Read(r);
                    }
                }

                using (var upd = new OleDbCommand(
                    $"UPDATE {Q(PriceCatalog.OwnerTable)} SET {Q(PriceCatalog.Price)} = ?, " +
                    $"{Factors.AssignmentsSql()} " +
                    $"WHERE {Q(PriceCatalog.Owner)} = ?", conn, tx))
                {
                    upd.Parameters.Add("?", OleDbType.Currency).Value = price;
                    factors.AddParameters(upd);
                    upd.Parameters.Add("?", OleDbType.VarWChar).Value = owner;
                    upd.ExecuteNonQuery();
                }
            }
        }
        catch
        {
            // уборка цен не должна ронять саму отмену
        }
    }

    /// <summary>
    /// Объект переименовали — переименовать его и в журнале цен, чтобы история осталась при нём.
    /// Вызывается из <see cref="PropagateOwnerValueRename"/> (архив не числится в реестре
    /// допсправочников, общий механизм его не находит). Ошибки глушим: правка объекта уже прошла.
    /// </summary>
    public void RenamePriceOwner(string oldName, string newName)
    {
        if (string.IsNullOrWhiteSpace(oldName) || string.IsNullOrWhiteSpace(newName)
            || string.Equals(oldName, newName, StringComparison.CurrentCulture))
        {
            return;
        }

        try
        {
            using var conn = OpenConnection();
            using var cmd = new OleDbCommand(
                $"UPDATE {Q(PriceCatalog.Archive)} SET {Q(PriceCatalog.Owner)} = ? " +
                $"WHERE {Q(PriceCatalog.Owner)} = ?", conn);
            cmd.Parameters.Add("?", OleDbType.VarWChar).Value = newName;
            cmd.Parameters.Add("?", OleDbType.VarWChar).Value = oldName;
            cmd.ExecuteNonQuery();
        }
        catch
        {
            // таблицы ещё нет или провайдер не дал — цены не критичны для самой правки
        }
    }

    /// <summary>
    /// КОЭФФИЦИЕНТЫ ПЕРЕВОДА У НАЗВАНИЯ ОБЪЕКТА (null — названия в справочнике нет).
    ///
    /// Спрашивают по номеру САМОГО объекта, а не по номеру записи справочника: окно решения
    /// держит в руках присланный объект, а до справочника ему дела нет.
    /// </summary>
    public FactorValues? FactorsOfObject(int objectId)
    {
        EnsureFactorColumns();

        try
        {
            using var conn = OpenConnection();
            using var cmd = new OleDbCommand(
                $"SELECT {Factors.ColumnsSql("c")} " +
                $"FROM [Объекты] AS o INNER JOIN {Q(PriceCatalog.OwnerTable)} AS c " +
                "ON o.[Объект] = c.[ID] WHERE o.[ID] = ?", conn);
            cmd.Parameters.Add("?", OleDbType.Integer).Value = objectId;
            using var r = cmd.ExecuteReader();
            return r.Read() ? FactorValues.Read(r) : null;
        }
        catch
        {
            return null; // столбцов ещё нет — переводить нечем
        }
    }

    /// <summary>
    /// ЗАПИСАТЬ КОЭФФИЦИЕНТ, ВЫВЕДЕННЫЙ ИЗ РУЧНОГО ПЕРЕВОДА (решение пользователя).
    ///
    /// Человек перевёл присланное в наш измеритель — значит, он назвал и коэффициент, пусть сам
    /// того и не заметив. Система вписывает его в справочник ПРАВКОЙ ЗАПИСИ, ровно как если бы
    /// его ввели руками, и тем же порядком заносит в журнал: строка архива хранит цену и все
    /// коэффициенты на свой момент.
    ///
    /// <paramref name="factor"/> — который из перечня <see cref="Factors.All"/>; значение — от
    /// собственного измерителя названия. Возвращает false, если писать было некуда (нет названия,
    /// нет столбцов).
    /// </summary>
    public bool SetObjectFactor(int objectId, Factor factor, double value, int? blockId = null)
    {
        try
        {
            using var conn = OpenConnection();

            int refId;
            string name;
            decimal? price;
            FactorValues factors;
            using (var cmd = new OleDbCommand(
                $"SELECT c.[ID], c.{Q(PriceCatalog.Owner)}, c.{Q(PriceCatalog.Price)}, " +
                $"{Factors.ColumnsSql("c")} " +
                $"FROM [Объекты] AS o INNER JOIN {Q(PriceCatalog.OwnerTable)} AS c " +
                "ON o.[Объект] = c.[ID] WHERE o.[ID] = ?", conn))
            {
                cmd.Parameters.Add("?", OleDbType.Integer).Value = objectId;
                using var r = cmd.ExecuteReader();
                if (!r.Read() || r[0] is null or DBNull)
                {
                    return false;
                }

                refId = Convert.ToInt32(r[0]);
                name = r[1] is null or DBNull ? string.Empty : (r[1].ToString() ?? string.Empty).Trim();
                price = r[2] is null or DBNull ? (decimal?)null : Convert.ToDecimal(r[2]);
                factors = FactorValues.Read(r);
            }

            WriteFactor(conn, refId, name, price, factors, factor, value, blockId);
            return true;
        }
        catch
        {
            return false; // столбцов ещё нет либо провайдер не дал — сделка от этого не страдает
        }
    }

    /// <summary>
    /// КОЭФФИЦИЕНТ ПО НАЗВАНИЮ — то же, что <see cref="SetObjectFactor"/>, но запись справочника
    /// ищется по названию: у названия, которое заводит сама операция («Изменить» в новый формат),
    /// объекта до записи нет. Возвращает false, если такого названия нет.
    /// </summary>
    public bool SetNameFactor(string name, Factor factor, double value, int? blockId = null)
    {
        try
        {
            using var conn = OpenConnection();
            var refId = FindCatalogRefByName(conn, null, name);
            if (refId is null)
            {
                return false;
            }

            decimal? price;
            FactorValues factors;
            using (var cmd = new OleDbCommand(
                $"SELECT {Q(PriceCatalog.Price)}, {Factors.ColumnsSql()} " +
                $"FROM {Q(PriceCatalog.OwnerTable)} WHERE [ID] = ?", conn))
            {
                cmd.Parameters.Add("?", OleDbType.Integer).Value = refId.Value;
                using var r = cmd.ExecuteReader();
                if (!r.Read())
                {
                    return false;
                }

                price = r[0] is null or DBNull ? (decimal?)null : Convert.ToDecimal(r[0]);
                factors = FactorValues.Read(r);
            }

            WriteFactor(conn, refId.Value, name.Trim(), price, factors, factor, value, blockId);
            return true;
        }
        catch
        {
            return false;
        }
    }

    /// <summary>
    /// СТРОКИ «АРХИВА ЦЕН», ЗАПИСАННЫЕ БЛОКОМ (решение пользователя, 13.09.2026): переход из
    /// «Операций» в архив выделяет ровно их. По возрастанию ID.
    /// </summary>
    public IReadOnlyList<int> PriceArchiveRowsOfBlock(int blockId)
    {
        var ids = new List<int>();
        try
        {
            using var conn = OpenConnection();
            using var cmd = new OleDbCommand(
                $"SELECT [ID] FROM {Q(PriceCatalog.Archive)} WHERE {Q(PriceCatalog.Block)} = ? ORDER BY [ID]", conn);
            cmd.Parameters.Add("?", OleDbType.Integer).Value = blockId;
            using var r = cmd.ExecuteReader();
            while (r.Read())
            {
                ids.Add(Convert.ToInt32(r[0]));
            }
        }
        catch
        {
            // архива нет — строк нет
        }

        return ids;
    }

    /// <summary>
    /// ПОЛЬЗОВАТЕЛЬСКАЯ ОПЕРАЦИЯ БЛОКА — та, которую запустил человек (Создание = 0 либо пусто);
    /// служебных в блоке может быть много. Нет такой — первая операция блока; нет и её — null.
    /// </summary>
    public int? UserOperationOfBlock(int blockId)
    {
        try
        {
            using var conn = OpenConnection();
            using var cmd = new OleDbCommand(
                "SELECT TOP 1 [ID] FROM [Операции] WHERE [Блок] = ? " +
                "ORDER BY IIF([Создание] IS NULL OR [Создание] = 0, 0, 1), [ID]", conn);
            cmd.Parameters.Add("?", OleDbType.Integer).Value = blockId;
            return cmd.ExecuteScalar() is { } v and not DBNull ? Convert.ToInt32(v) : null;
        }
        catch
        {
            return null;
        }
    }

    /// <summary>Коэффициенты перевода названия (null — названия в справочнике нет).</summary>
    public FactorValues? FactorsOfName(string name)
    {
        EnsureFactorColumns();

        try
        {
            using var conn = OpenConnection();
            if (FindCatalogRefByName(conn, null, name) is not int refId)
            {
                return null;
            }

            using var cmd = new OleDbCommand(
                $"SELECT {Factors.ColumnsSql()} FROM {Q(PriceCatalog.OwnerTable)} WHERE [ID] = ?", conn);
            cmd.Parameters.Add("?", OleDbType.Integer).Value = refId;
            using var r = cmd.ExecuteReader();
            return r.Read() ? FactorValues.Read(r) : null;
        }
        catch
        {
            return null;
        }
    }

    /// <summary>Правка коэффициента в записи справочника плюс строка журнала с ценой и всеми коэффициентами.</summary>
    private void WriteFactor(OleDbConnection conn, int refId, string name, decimal? price,
        FactorValues factors, Factor factor, double value, int? blockId)
    {
        using (var cmd = new OleDbCommand(
            $"UPDATE {Q(PriceCatalog.OwnerTable)} SET {Q(factor.Column)} = ? WHERE [ID] = ?", conn))
        {
            cmd.Parameters.Add("?", OleDbType.Double).Value = value;
            cmd.Parameters.Add("?", OleDbType.Integer).Value = refId;
            cmd.ExecuteNonQuery();
        }

        if (name.Length > 0)
        {
            ArchivePrice(name, price, factors.With(factor, value), moment: null, blockId);
        }
    }

    /// <summary>
    /// Проверено ли в этом сеансе, что столбцы коэффициентов на месте (см. EnsureFactorColumns).
    /// </summary>
    private bool _factorColumnsChecked;

    /// <summary>
    /// ЗАВЕСТИ СТОЛБЦЫ КОЭФФИЦИЕНТОВ, ЕСЛИ ИХ ЕЩЁ НЕТ — по одному разу за сеанс.
    ///
    /// ⚠️ ПРОГРАММА ПРИ ЗАПУСКЕ БАЗУ НЕ ПРАВИТ (см. App.OnStartup): схема живёт в эталоне, а
    /// разовым миграциям там не место — они переживают свой повод. Но столбцы эти заведены
    /// ПОЗЖЕ эталона, и у баз, начатых раньше, их нет вовсе: без них ни справочник не покажет
    /// поля, ни отчёт не переведёт измерители, причём молча. Поэтому — не миграция на старте, а
    /// проверка ПЕРЕД ПЕРВЫМ ОБРАЩЕНИЕМ: тем же приёмом заведён столбец текста документа.
    ///
    /// Проверка идёт один раз за сеанс: дальше признак отвечает сам, без обращения к базе.
    /// </summary>
    public void EnsureFactorColumns()
    {
        if (_factorColumnsChecked)
        {
            return;
        }

        _factorColumnsChecked = true;

        try
        {
            var owner = GetColumnNames(PriceCatalog.OwnerTable);
            var archive = GetColumnNames(PriceCatalog.Archive);
            // Целая схема: все столбцы коэффициентов в обеих таблицах (после очистки базы их приходится вернуть).
            bool Whole(IEnumerable<string> columns)
                => Factors.All.All(f => columns.Any(c => string.Equals(c, f.Column, StringComparison.OrdinalIgnoreCase)));

            var whole = Whole(owner) && Whole(archive);
            if (whole)
            {
                return;
            }
        }
        catch
        {
            return; // базы нет — окна скажут об этом сами
        }

        EnsurePriceTables();
    }

    /// <summary>
    /// СТЕРЕТЬ КОЭФФИЦИЕНТЫ, СТАВШИЕ БЕССМЫСЛЕННЫМИ (решение пользователя).
    ///
    /// Название можно завести в справочнике ЗАРАНЕЕ, когда объектов под ним ещё нет, — тогда
    /// измеритель не определён, и Система позволяет вписать любой коэффициент. Но вот заведён
    /// первый объект, измеритель определился, и часть коэффициентов оказалась ни к чему: значение
    /// считается от собственного измерителя, и пара без него (у штучного — «М↔О», у объёмного —
    /// «К↔М») не значит ничего. Оставить их значило бы держать в справочнике заведомую
    /// бессмыслицу, которая рано или поздно попадёт в расчёт.
    ///
    /// Стирается ОБЫЧНЫМ ПОРЯДКОМ: правка записи справочника плюс строка журнала с ценой и всеми
    /// коэффициентами — так же, как если бы поля очистил человек.
    ///
    /// У ДЕНЕЖНОГО объекта не применим НИ ОДИН (этап 4 «новых измерителей», решение пользователя:
    /// деньги не переводятся ни во что; прежде у него оставлялись оба) — стираются все.
    /// </summary>
    public void DropMeaninglessFactor(int objectRef, int? blockId = null)
        => DropMeaninglessFactors(new[] { objectRef }, blockId);

    /// <summary>
    /// То же для многих названий: одно соединение для чтения, очистки и истории. Формат читается вместе с коэффициентами,
    /// пакетами до 200 названий. Названия без коэффициентов (почти все) дальше не трогаются.
    /// </summary>
    public void DropMeaninglessFactors(IEnumerable<int> objectRefs, int? blockId = null)
    {
        var refs = objectRefs.Where(r => r > 0).Distinct().ToList();
        if (refs.Count == 0)
        {
            return;
        }

        EnsureFactorColumns();

        try
        {
            using var conn = OpenConnection();

            var rows = new List<(int Id, string Name, decimal? Price, FactorValues Factors, int Format)>();
            foreach (var chunk in refs.Chunk(200))
            {
                using var cmd = new OleDbCommand(
                    $"SELECT [ID], {Q(PriceCatalog.Owner)}, {Q(PriceCatalog.Price)}, {Factors.ColumnsSql()}, {Q(ObjectTraits.Format)} " +
                    $"FROM {Q(PriceCatalog.OwnerTable)} WHERE [ID] IN ({string.Join(", ", chunk)})", conn);
                using var r = cmd.ExecuteReader();
                while (r.Read())
                {
                    var factors = FactorValues.Read(r);
                    // Пусто и стирать нечего — не тревожим ни справочник, ни журнал.
                    if (!factors.IsEmpty)
                    {
                        rows.Add((Convert.ToInt32(r["ID"]),
                            r[PriceCatalog.Owner] is null or DBNull ? string.Empty : (r[PriceCatalog.Owner].ToString() ?? string.Empty).Trim(),
                            r[PriceCatalog.Price] is null or DBNull ? (decimal?)null : Convert.ToDecimal(r[PriceCatalog.Price]),
                            factors, TraitValue(r[ObjectTraits.Format])));
                    }
                }
            }

            foreach (var (objectRef, name, price, factors, format) in rows)
            {
                // ИЗМЕРИТЕЛЬ НАЗВАНИЯ — ПО ЭТАЛОНУ (решение пользователя, 11.09.2026): формат записан в
                // «Справочнике объектов» первым же объектом и не меняется. Объекты не перебираем.
                // Формат ещё не известен — определять не по чему, и трогать нечего.
                if (Measures.ByFormat(format) is not { } own)
                {
                    continue;
                }

                // У абстрактного коэффициентов нет вовсе: в другие форматы он не переводится (04.10.2026).
                var kept = ObjectTraits.IsQuantityLike(format) ? FactorValues.Empty : factors.OnlyApplicable(own);
                var extra = Factors.All.Where(f => factors[f] is not null && kept[f] is null).ToList();
                if (extra.Count == 0)
                {
                    continue;
                }

                using (var cmd = new OleDbCommand(
                    $"UPDATE {Q(PriceCatalog.OwnerTable)} SET " +
                    string.Join(", ", extra.Select(f => $"{Q(f.Column)} = NULL")) + " WHERE [ID] = ?", conn))
                {
                    cmd.Parameters.Add("?", OleDbType.Integer).Value = objectRef;
                    cmd.ExecuteNonQuery();
                }

                if (name.Length > 0)
                {
                    ArchivePrice(conn, name, price, kept, moment: null, blockId);
                }
            }
        }
        catch
        {
            // столбцов ещё нет либо провайдер не дал — на самом добавлении это не сказывается
        }
    }
}
