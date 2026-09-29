using System;
using System.Collections.Generic;
using System.Data.OleDb;
using System.Linq;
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
    /// таблицу-журнал «Архив цен» и порядок показа её столбцов. Схема живёт в эталоне базы,
    /// поэтому при обычной работе делать тут нечего; метод нужен ПОСЛЕ ОЧИСТКИ базы —
    /// она сносит допсправочники и реестры, и служебные структуры цен приходится вернуть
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
            AddOwner(PriceCatalog.ToMass, "DOUBLE");
            AddOwner(PriceCatalog.ToQty, "DOUBLE");

            var tables = GetTableNames();

            // 2. Журнал цен.
            if (!tables.Any(t => string.Equals(t, PriceCatalog.Archive, StringComparison.OrdinalIgnoreCase)))
            {
                // Порядок столбцов задаётся ЗДЕСЬ: Access их потом не переставить.
                ExecuteDdl(
                    $"CREATE TABLE {Q(PriceCatalog.Archive)} (" +
                    "[ID] AUTOINCREMENT PRIMARY KEY, " +
                    $"{Q(PriceCatalog.Owner)} TEXT(255), " +
                    $"{Q(PriceCatalog.Moment)} DATETIME, " +
                    $"{Q(PriceCatalog.Price)} CURRENCY, " +
                    $"{Q(PriceCatalog.ToMass)} DOUBLE, " +
                    $"{Q(PriceCatalog.ToQty)} DOUBLE, " +
                    $"{Q(PriceCatalog.Block)} LONG)");
            }
            else
            {
                EnsureArchiveColumns();
            }

            // Порядок ПОКАЗА столбцов архива: «Название» (ключ, окно ставит его первым), затем
            // «Момент регистрации», затем «Цена». В базе столбцы не переставить (ACE не умеет),
            // поэтому порядок держим в реестре «Порядок полей». Пишем только при расхождении:
            // каждое соединение с ACE стоит около трети секунды.
            try
            {
                var wanted = new[]
                {
                    PriceCatalog.Moment, PriceCatalog.Price, PriceCatalog.ToMass, PriceCatalog.ToQty
                };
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

    /// <summary>Дописать недостающие столбцы в уже существующий архив.</summary>
    private void EnsureArchiveColumns()
    {
        List<string> columns;
        try
        {
            columns = GetColumnNames(PriceCatalog.Archive).ToList();
        }
        catch
        {
            return;
        }

        void Add(string column, string ddlType)
        {
            if (columns.Any(c => string.Equals(c, column, StringComparison.OrdinalIgnoreCase)))
            {
                return;
            }

            try
            {
                ExecuteDdl($"ALTER TABLE {Q(PriceCatalog.Archive)} ADD COLUMN {Q(column)} {ddlType}");
            }
            catch
            {
                // столбец уже есть либо провайдер не дал — не беда
            }
        }

        Add(PriceCatalog.Owner, "TEXT(255)");
        Add(PriceCatalog.Moment, "DATETIME");
        Add(PriceCatalog.Price, "CURRENCY");
        Add(PriceCatalog.ToMass, "DOUBLE");
        Add(PriceCatalog.ToQty, "DOUBLE");
        Add(PriceCatalog.Block, "LONG");
    }

    /// <summary>Схема архива проверена в этом сеансе (проверка — раз за запуск).</summary>
    private bool _archiveSchemaChecked;

    /// <summary>
    /// СХЕМА «АРХИВА ЦЕН» У БАЗ, НАЧАТЫХ РАНЬШЕ (решение пользователя, 13.09.2026): столбец момента
    /// переименован в «Зарегистрировано», добавлена ссылка на блок. Эталон уже такой; у старой базы
    /// — тем же приёмом, что «Фр» → «Фт»: Access переименовать столбец запросом не умеет, поэтому
    /// завести новый, перелить значения, старый убрать; строку реестра «Порядок полей» — переименовать.
    ///
    /// ПРИ ОТКРЫТИИ СОЕДИНЕНИЯ, А НЕ ПО ХОДУ ЗАПИСИ: цены пишутся из транзакций операций, а DDL своим
    /// соединением к тому же файлу при открытой транзакции ACE подвешивает (см. EnsureDatabaseFile).
    /// Пометка — до проверки: заведение само открывает соединения, и повторный вход не зацикливается.
    /// </summary>
    private void EnsureArchiveSchema()
    {
        if (_archiveSchemaChecked)
        {
            return;
        }

        _archiveSchemaChecked = true;
        try
        {
            List<string> existing;
            using (var conn = new OleDbConnection(ConnectionString))
            {
                conn.Open();
                existing = ColumnNamesOf(conn, PriceCatalog.Archive).ToList();
            }

            if (existing.Count == 0)
            {
                return; // архива нет вовсе — его заведёт EnsurePriceTables целиком
            }

            bool Has(string column) => existing.Any(c => string.Equals(c, column, StringComparison.OrdinalIgnoreCase));

            if (Has(PriceCatalog.LegacyMoment) && !Has(PriceCatalog.Moment))
            {
                ExecuteDdl($"ALTER TABLE {Q(PriceCatalog.Archive)} ADD COLUMN {Q(PriceCatalog.Moment)} DATETIME");
                ExecuteDdl($"UPDATE {Q(PriceCatalog.Archive)} SET {Q(PriceCatalog.Moment)} = {Q(PriceCatalog.LegacyMoment)}");
                ExecuteDdl($"ALTER TABLE {Q(PriceCatalog.Archive)} DROP COLUMN {Q(PriceCatalog.LegacyMoment)}");

                // Порядок показа хранится по имени поля — переименовываем и его.
                try
                {
                    ExecuteDdl($"UPDATE [Порядок полей] SET [Поле] = '{PriceCatalog.Moment}' " +
                               $"WHERE [Таблица] = '{PriceCatalog.Archive}' AND [Поле] = '{PriceCatalog.LegacyMoment}'");
                }
                catch
                {
                    // реестра порядка нет — столбец просто встанет в естественном порядке
                }
            }

            if (!Has(PriceCatalog.Block))
            {
                ExecuteDdl($"ALTER TABLE {Q(PriceCatalog.Archive)} ADD COLUMN {Q(PriceCatalog.Block)} LONG");
            }
        }
        catch
        {
            _archiveSchemaChecked = false; // не вышло — попробуем при следующем обращении
        }
    }

    /// <summary>
    /// Записать в журнал ЦЕНУ И ОБА КОЭФФИЦИЕНТА. Момент — ТЕКУЩИЙ (пользователь его не
    /// задаёт), с точностью до минуты: ровно так он показан и правится, а ACE не хранит доли
    /// секунды.
    ///
    /// ⚠️ СТРОКА ЖУРНАЛА ХРАНИТ ВСЕ ТРИ ЗНАЧЕНИЯ (решение пользователя), а пишется при
    /// изменении ЛЮБОГО из них. История общая: чтобы узнать положение на момент, довольно
    /// найти последнюю запись не позже него — и в ней уже всё. Веди Система по журналу на
    /// каждое поле, пришлось бы искать три разные записи и сводить их.
    /// </summary>
    public void ArchivePrice(string name, decimal? price, double? toMass, double? toQty, DateTime? moment,
        int? blockId = null)
    {
        var when = moment ?? AppClock.Now;
        when = when.AddTicks(-(when.Ticks % TimeSpan.TicksPerMinute));

        using var conn = OpenConnection();
        using var cmd = new OleDbCommand(
            $"INSERT INTO {Q(PriceCatalog.Archive)} " +
            $"({Q(PriceCatalog.Owner)}, {Q(PriceCatalog.Moment)}, {Q(PriceCatalog.Price)}, " +
            $"{Q(PriceCatalog.ToMass)}, {Q(PriceCatalog.ToQty)}, {Q(PriceCatalog.Block)}) VALUES (?, ?, ?, ?, ?, ?)",
            conn);

        cmd.Parameters.Add("?", OleDbType.VarWChar).Value =
            string.IsNullOrWhiteSpace(name) ? DBNull.Value : name;
        cmd.Parameters.Add("?", OleDbType.DBTimeStamp).Value = when;
        cmd.Parameters.Add("?", OleDbType.Currency).Value =
            price.HasValue ? price.Value : DBNull.Value;
        cmd.Parameters.Add("?", OleDbType.Double).Value =
            toMass.HasValue ? toMass.Value : DBNull.Value;
        cmd.Parameters.Add("?", OleDbType.Double).Value =
            toQty.HasValue ? toQty.Value : DBNull.Value;
        // Ссылка на блок — у строк, записанных операцией; вписанное пользователем — без неё.
        cmd.Parameters.Add("?", OleDbType.Integer).Value =
            blockId.HasValue ? blockId.Value : DBNull.Value;

        cmd.ExecuteNonQuery();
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
    private Dictionary<int, (double? ToMass, double? ToQty)> LoadFactorContext(
        OleDbConnection conn, DateTime moment)
    {
        EnsureFactorColumns();

        var factors = new Dictionary<int, (double? ToMass, double? ToQty)>();

        var catalog = new List<(int Id, string Name, double? ToMass, double? ToQty)>();
        try
        {
            using var cmd = new OleDbCommand(
                $"SELECT [ID], {Q(PriceCatalog.Owner)}, {Q(PriceCatalog.ToMass)}, {Q(PriceCatalog.ToQty)} " +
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
                    r[2] is null or DBNull ? (double?)null : Convert.ToDouble(r[2]),
                    r[3] is null or DBNull ? (double?)null : Convert.ToDouble(r[3])));
            }
        }
        catch
        {
            return factors; // столбцов ещё нет — переводить нечем
        }

        // Последняя запись журнала не позже момента; при совпадении моментов побеждает
        // бо́льший [ID] — то есть введённая позже (то же правило, что у цены).
        var latest = new Dictionary<string, (DateTime When, int Id, double? ToMass, double? ToQty)>(
            StringComparer.CurrentCultureIgnoreCase);
        var known = new HashSet<string>(StringComparer.CurrentCultureIgnoreCase);
        try
        {
            using var cmd = new OleDbCommand(
                $"SELECT [ID], {Q(PriceCatalog.Owner)}, {Q(PriceCatalog.Moment)}, " +
                $"{Q(PriceCatalog.ToMass)}, {Q(PriceCatalog.ToQty)} FROM {Q(PriceCatalog.Archive)}", conn);
            using var r = cmd.ExecuteReader();
            while (r.Read())
            {
                var name = r[1] is null or DBNull ? string.Empty : (r[1].ToString() ?? string.Empty).Trim();
                if (name.Length == 0 || r[2] is not DateTime when)
                {
                    continue; // строка без момента: датировать нечем
                }

                known.Add(name);

                if (when > moment)
                {
                    continue;
                }

                var id = r[0] is null or DBNull ? 0 : Convert.ToInt32(r[0]);
                var km = r[3] is null or DBNull ? (double?)null : Convert.ToDouble(r[3]);
                var mk = r[4] is null or DBNull ? (double?)null : Convert.ToDouble(r[4]);
                if (!latest.TryGetValue(name, out var best)
                    || when > best.When
                    || (when == best.When && id >= best.Id))
                {
                    latest[name] = (when, id, km, mk);
                }
            }
        }
        catch
        {
            latest.Clear();
            known.Clear();
        }

        foreach (var (id, name, km, mk) in catalog)
        {
            if (name.Length == 0 || !known.Contains(name))
            {
                factors[id] = (km, mk);           // истории нет — действующие значения
                continue;
            }

            factors[id] = latest.TryGetValue(name, out var best)
                ? (best.ToMass, best.ToQty)
                : (null, null);                   // вся история позже момента — переводить нечем
        }

        return factors;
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
        OleDbConnection conn, DateTime moment, string? reportCurrency, string? mainCurrency = null)
    {
        var prices = new Dictionary<int, decimal?>();
        var currencyRefs = new HashSet<int>();
        var mainRefs = new HashSet<int>();

        // 1. Справочник (один проход): ID → название и действующая цена (null — не задана).
        var catalog = new List<(int Id, string Name, decimal? Price)>();
        try
        {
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
        // их история ПОЗЖЕ момента. Тогда на тот момент цены ещё не назначали: НЕИЗВЕСТНА (не
        // ноль — нулём считалась бы вещь, объявленная бесплатной). Без этого набора «записей
        // нет вовсе» и «все записи из будущего» неразличимы, и цена из будущего применялась бы
        // задним числом.
        var known = new HashSet<string>(StringComparer.CurrentCultureIgnoreCase);
        try
        {
            using var cmd = new OleDbCommand(
                $"SELECT [ID], {Q(PriceCatalog.Owner)}, {Q(PriceCatalog.Moment)}, {Q(PriceCatalog.Price)} " +
                $"FROM {Q(PriceCatalog.Archive)}", conn);
            using var r = cmd.ExecuteReader();
            while (r.Read())
            {
                var name = r[1] is null or DBNull ? string.Empty : (r[1].ToString() ?? string.Empty).Trim();
                if (name.Length == 0 || r[2] is not DateTime when)
                {
                    continue; // строка без момента: датировать нечем, в расчёт не берём
                }

                known.Add(name);

                if (when > moment)
                {
                    continue;
                }

                var id = r[0] is null or DBNull ? 0 : Convert.ToInt32(r[0]);
                var price = r[3] is null or DBNull ? (decimal?)null : Convert.ToDecimal(r[3]);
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
        }

        foreach (var (id, name, current) in catalog)
        {
            prices[id] = name.Length == 0 || !known.Contains(name)
                ? current                                                      // истории нет — действующая цена
                : latest.TryGetValue(name, out var best) ? best.Price : null;  // вся история позже момента — цена неизвестна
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
            var link = FindExtraReference(PriceCatalog.OwnerTable, PriceCatalog.Owner);
            if (link is null)
            {
                return refs;
            }

            var names = new HashSet<string>(StringComparer.CurrentCultureIgnoreCase);
            using (var cmd = new OleDbCommand(
                       $"SELECT {Q(link.Field)} FROM {Q(link.TableName)} WHERE [Валюта] = ?", conn))
            {
                cmd.Parameters.Add("?", OleDbType.VarWChar).Value = wanted;
                using var r = cmd.ExecuteReader();
                while (r.Read())
                {
                    var name = r[0] is null or DBNull ? string.Empty : (r[0].ToString() ?? string.Empty).Trim();
                    if (name.Length > 0)
                    {
                        names.Add(name);
                    }
                }
            }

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
    internal static (decimal Cost, bool Unknown) CostOf(bool isReportCurrency, double qty, double mass, decimal sum,
        decimal? price, decimal? currencyPrice = 1m, bool isMainCurrency = false)
    {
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

        // ИЗМЕРИТЕЛЬ (правило типов): количество, иначе масса, иначе номинал. Сравнение с нулём
        // по модулю — у планового выбытия поле хранится со знаком минус, и стоимость такого
        // движения обязана быть отрицательной, а не нулевой.
        var measure = qty != 0d
            ? (decimal)qty
            : mass != 0d && Math.Abs(mass) < (double)decimal.MaxValue
                ? (decimal)mass
                : sum;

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
            if (FindExtraReference(PriceCatalog.OwnerTable, PriceCatalog.Owner) is { } link)
            {
                AddAll(GetDistinctColumnValues(link.TableName, CurrencyField));
            }
        }
        catch
        {
            // допсправочник ещё не заведён — остаётся словарь поля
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
        using var conn = OpenConnection();
        using var tx = conn.BeginTransaction();
        try
        {
            if (FindExtraReference(PriceCatalog.OwnerTable, PriceCatalog.Owner) is { } link)
            {
                using var cmd = new OleDbCommand(
                    $"UPDATE {Q(link.TableName)} SET {Q(CurrencyField)} = ? WHERE {Q(CurrencyField)} = ?",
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

            tx.Commit();
        }
        catch
        {
            try { tx.Rollback(); } catch { /* игнорируем */ }
            throw;
        }

        return changed;
    }

    /// <summary>Имя служебного поля валюты (столбец связанной таблицы допсправочника «Названия»).</summary>
    private const string CurrencyField = "Валюта";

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
            if (FindExtraReference(PriceCatalog.OwnerTable, PriceCatalog.Owner) is not { } link)
            {
                return list;
            }

            using var conn = OpenConnection();
            using var cmd = new OleDbCommand(
                $"SELECT {Q(link.Field)}, {Q(CurrencyField)} FROM {Q(link.TableName)}", conn);
            using var r = cmd.ExecuteReader();
            var seen = new HashSet<string>(StringComparer.CurrentCultureIgnoreCase);
            while (r.Read())
            {
                var name = r[0] is null or DBNull ? string.Empty : (r[0].ToString() ?? string.Empty).Trim();
                var currency = r[1] is null or DBNull ? string.Empty : (r[1].ToString() ?? string.Empty).Trim();
                if (name.Length > 0 && currency.Length > 0 && seen.Add(name))
                {
                    list.Add(new PriceStandard(name, currency));
                }
            }
        }
        catch
        {
            // допсправочника «Валюта» ещё нет — эталонов не бывает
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

        using var conn = OpenConnection();
        using var tx = conn.BeginTransaction();
        try
        {
            // СНАЧАЛА СЧИТАЕМ ПОТЕРИ. Цена в базе — тип CURRENCY, четыре знака после запятой.
            // Делёж на крупный курс превращает мелкие цены в 0,0000 — а НОЛЬ в Системе значит
            // «вещь ничего не стоит», в отличие от пустоты («цена неизвестна»). Такой пересчёт
            // не просто теряет точность: он МЕНЯЕТ УТВЕРЖДЕНИЕ о вещи, и вернуть прежнее число
            // будет уже неоткуда. Нашли хоть одну такую цену — не начинаем вовсе.
            int Vanishing(string table)
            {
                try
                {
                    using var cmd = new OleDbCommand(
                        $"SELECT COUNT(*) FROM {Q(table)} WHERE {Q(PriceCatalog.Price)} IS NOT NULL " +
                        $"AND {Q(PriceCatalog.Price)} <> 0 AND ABS({Q(PriceCatalog.Price)} / ?) < 0.00005",
                        conn, tx);
                    cmd.Parameters.Add("?", OleDbType.Currency).Value = rate;
                    return Convert.ToInt32(cmd.ExecuteScalar() ?? 0);
                }
                catch
                {
                    return 0;   // таблицы нет — и терять в ней нечего
                }
            }

            var lost = Vanishing(PriceCatalog.OwnerTable) + Vanishing(PriceCatalog.Archive);
            if (lost > 0)
            {
                throw new InvalidOperationException(
                    $"курс слишком велик: {lost} цен(ы) обратились бы в ноль, "
                    + "то есть из «стоит копейки» стали бы «не стоит ничего». "
                    + "Цена хранится с четырьмя знаками после запятой.");
            }

            void Divide(string table)
            {
                using var cmd = new OleDbCommand(
                    $"UPDATE {Q(table)} SET {Q(PriceCatalog.Price)} = {Q(PriceCatalog.Price)} / ? " +
                    $"WHERE {Q(PriceCatalog.Price)} IS NOT NULL", conn, tx);
                cmd.Parameters.Add("?", OleDbType.Currency).Value = rate;
                cmd.ExecuteNonQuery();
            }

            Divide(PriceCatalog.OwnerTable);
            Divide(PriceCatalog.Archive);
            tx.Commit();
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
        var (prices, _, _) = LoadPriceContext(conn, moment, null);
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
    internal static decimal? UnitPriceFromCost(decimal cost, int? qty, double? mass, decimal? sum)
    {
        var q = qty ?? 0;
        var m = mass ?? 0d;
        var s = sum ?? 0m;

        decimal divisor;
        if (q > 0)
        {
            divisor = q;
        }
        else if (m > 0d && m < (double)decimal.MaxValue)
        {
            divisor = (decimal)m;
            if (divisor <= 0m)
            {
                return null; // масса меньше сотой доли копейки — делить не на что
            }
        }
        else if (s > 0m)
        {
            divisor = s;
        }
        else
        {
            return null;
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
    /// неденежное — плата (в основной валюте, за вычетом сдачи) делится между полученными
    /// партиями поровну, и каждому названию пишется цена за единицу — действующим значением в
    /// справочник и строкой в «Архив цен». Во всех прочих случаях не пишется ничего.
    ///
    /// Зовётся В ТРАНЗАКЦИИ сделки: цена появляется (или нет) вместе с самой операцией.
    /// Неизвестный курс хоть одних денег — цены нет: выдумывать курс Система не вправе.
    /// </summary>
    /// <param name="paid">Отданное: ссылка справочника и номинал.</param>
    /// <param name="received">Полученное: ссылка справочника и величины.</param>
    private void WritePurchasePriceTx(OleDbConnection conn, OleDbTransaction tx,
        IReadOnlyList<(int ObjRef, decimal Sum)> paid,
        IReadOnlyList<(int ObjRef, int Qty, double Mass, decimal Sum)> received,
        DateTime moment, string? mainCurrency, int blockId)
    {
        if (!AutoPriceEnabled || paid.Count == 0 || received.Count == 0)
        {
            return;
        }

        var rates = ResolveMoneyRates(conn, tx,
            paid.Select(p => p.ObjRef).Concat(received.Select(r => r.ObjRef)), mainCurrency);

        // Расплатились не деньгами (или не только деньгами) — цены нет.
        if (!paid.All(p => rates.ContainsKey(p.ObjRef)))
        {
            return;
        }

        var pool = 0m;
        foreach (var p in paid)
        {
            if (rates[p.ObjRef] is not decimal rate)
            {
                return;   // курс этих денег не задан
            }

            pool += Math.Abs(p.Sum) * rate;
        }

        // Сдача — полученные деньги: их покупатель не потратил.
        foreach (var r in received)
        {
            if (!rates.TryGetValue(r.ObjRef, out var rate))
            {
                continue;
            }

            if (rate is not decimal known)
            {
                return;
            }

            pool -= Math.Abs(r.Sum) * known;
        }

        var goods = received.Where(r => !rates.ContainsKey(r.ObjRef)).ToList();
        if (pool <= 0m || goods.Count == 0)
        {
            return;
        }

        // По названию: число партий и их величины — плата делится между партиями поровну,
        // цена считается от итога (как у своих).
        var bought = new Dictionary<int, (int Count, int Qty, double Mass, decimal Sum)>();
        foreach (var g in goods)
        {
            bought.TryGetValue(g.ObjRef, out var acc);
            bought[g.ObjRef] = (acc.Count + 1, acc.Qty + Math.Abs(g.Qty), acc.Mass + Math.Abs(g.Mass),
                acc.Sum + Math.Abs(g.Sum));
        }

        foreach (var (objRef, acc) in bought)
        {
            var share = pool * acc.Count / goods.Count;
            if (UnitPriceFromCost(share, acc.Qty, acc.Mass, acc.Sum) is not decimal unitPrice || unitPrice <= 0m)
            {
                continue;
            }

            var name = ReadCatalogName(conn, tx, objRef).Trim();
            if (name.Length > 0)
            {
                WritePriceTx(conn, tx, name, unitPrice, moment, blockId);
            }
        }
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
    private void WritePlannedExchangePrices(OleDbConnection conn, OleDbTransaction tx, int counterpartyId,
        IReadOnlyList<(int ObjRef, int Qty, double Mass, decimal Sum)> given,
        IReadOnlyList<(int ObjRef, int Qty, double Mass, decimal Sum)> taken,
        DateTime moment, string? mainCurrency, int blockId)
    {
        static (int, int, double, decimal) ByMeasure((int ObjRef, int Qty, double Mass, decimal Sum) x)
            => x.Mass > 0d ? (x.ObjRef, 0, x.Mass, 0m) : x.Sum > 0m ? (x.ObjRef, 0, 0d, x.Sum) : x;

        var givenGoods = given.Select(ByMeasure).ToList();
        var takenGoods = taken.Select(ByMeasure).ToList();

        WritePurchasePriceTx(conn, tx, given.Select(g => (g.ObjRef, g.Sum)).ToList(), takenGoods, moment, mainCurrency, blockId);

        if (IsOwnSubjectTx(conn, tx, counterpartyId))
        {
            WritePurchasePriceTx(conn, tx, taken.Select(t => (t.ObjRef, t.Sum)).ToList(), givenGoods, moment, mainCurrency, blockId);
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

        // СТРОКА ЖУРНАЛА ХРАНИТ ВСЕ ТРИ ЗНАЧЕНИЯ (см. ArchivePrice): цену и ДЕЙСТВУЮЩИЕ коэффициенты.
        // Прежде коэффициенты оставались пустыми, а отчёт берёт последнюю строку целиком — и
        // автоцена покупки молча стирала «К→М»/«М→К» (найдено тестами пользователя, 13.09.2026).
        object km = DBNull.Value, mk = DBNull.Value;
        using (var sel = new OleDbCommand(
                   $"SELECT {Q(PriceCatalog.ToMass)}, {Q(PriceCatalog.ToQty)} FROM {Q(PriceCatalog.OwnerTable)} " +
                   $"WHERE {Q(PriceCatalog.Owner)} = ?", conn, tx))
        {
            sel.Parameters.Add("?", OleDbType.VarWChar).Value = name;
            using var r = sel.ExecuteReader();
            if (r.Read())
            {
                km = r[0] is null or DBNull ? DBNull.Value : Convert.ToDouble(r[0]);
                mk = r[1] is null or DBNull ? DBNull.Value : Convert.ToDouble(r[1]);
            }
        }

        using (var ins = new OleDbCommand(
                   $"INSERT INTO {Q(PriceCatalog.Archive)} " +
                   $"({Q(PriceCatalog.Owner)}, {Q(PriceCatalog.Moment)}, {Q(PriceCatalog.Price)}, " +
                   $"{Q(PriceCatalog.ToMass)}, {Q(PriceCatalog.ToQty)}, {Q(PriceCatalog.Block)}) VALUES (?, ?, ?, ?, ?, ?)", conn, tx))
        {
            ins.Parameters.Add("?", OleDbType.VarWChar).Value = name;
            ins.Parameters.Add("?", OleDbType.DBTimeStamp).Value = when;
            ins.Parameters.Add("?", OleDbType.Currency).Value = price;
            ins.Parameters.Add("?", OleDbType.Double).Value = km;
            ins.Parameters.Add("?", OleDbType.Double).Value = mk;
            // Автоматическая строка — со ссылкой на блок, который её записал (см. PriceCatalog.Block).
            ins.Parameters.Add("?", OleDbType.Integer).Value = blockId;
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
        OleDbConnection conn, OleDbTransaction tx, IReadOnlyList<int> objRefs)
    {
        var result = new Dictionary<int, (decimal? Price, bool Money, bool Main)>();
        var refs = objRefs.Where(r => r > 0).Distinct().ToList();
        if (refs.Count == 0)
        {
            return result;
        }

        var currencyOf = new Dictionary<string, string>(StringComparer.CurrentCultureIgnoreCase);
        if (FindExtraReference(PriceCatalog.OwnerTable, PriceCatalog.Owner) is { } link)
        {
            try
            {
                using var cmd = new OleDbCommand(
                    $"SELECT {Q(link.Field)}, {Q(CurrencyField)} FROM {Q(link.TableName)}", conn, tx);
                using var r = cmd.ExecuteReader();
                while (r.Read())
                {
                    var owner = r[0] is null or DBNull ? string.Empty : (r[0].ToString() ?? string.Empty).Trim();
                    var currency = r[1] is null or DBNull ? string.Empty : (r[1].ToString() ?? string.Empty).Trim();
                    if (owner.Length > 0 && currency.Length > 0)
                    {
                        currencyOf[owner] = currency;
                    }
                }
            }
            catch
            {
                return null;   // столбца «Валюта» нет либо он недоступен — деньги неотличимы
            }
        }

        var main = (UserSettings.Current.MainCurrency ?? string.Empty).Trim();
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
    private void WriteOperationPrices(OleDbConnection conn, OleDbTransaction tx,
        IReadOnlyDictionary<int, (decimal? Price, bool Money, bool Main)> info,
        IReadOnlyList<(int ObjRef, int Qty, double Mass, decimal Sum)> inputs,
        IReadOnlyList<(int Ref, bool NewName, int Qty, double Mass, decimal Sum)> outputs,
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

            var (part, unknown) = CostOf(false, i.Qty, i.Mass, i.Sum, src.Price, 1m, src.Main);
            if (unknown)
            {
                return;
            }

            cost += part;
        }

        // Измеритель входа — только когда вход один: переносить цену (ж) есть откуда лишь
        // тогда. У сборки и сплавления входов много, но им перенос и не нужен.
        var inputKind = inputs.Count == 1
            ? NumericTypeOf(inputs[0].Qty, inputs[0].Mass, inputs[0].Sum)
            : -1;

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
            var inherited = inheritPrice && inputKind >= 0
                && inputKind == NumericTypeOf(o.Qty, o.Mass, o.Sum);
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
                price = UnitPriceFromCost(cost, o.Qty, o.Mass, o.Sum);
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
    /// ДЕЙСТВУЮЩИЕ ЗНАЧЕНИЯ СПРАВОЧНИКА — ПОСЛЕДНЯЯ УЦЕЛЕВШАЯ СТРОКА ЖУРНАЛА: цена и оба
    /// коэффициента (строка хранит все три); не осталось ни одной — пусто, как у названия, которому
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
                object price = DBNull.Value, km = DBNull.Value, mk = DBNull.Value;
                using (var cmd = new OleDbCommand(
                    $"SELECT TOP 1 {Q(PriceCatalog.Price)}, {Q(PriceCatalog.ToMass)}, {Q(PriceCatalog.ToQty)} " +
                    $"FROM {Q(PriceCatalog.Archive)} " +
                    $"WHERE {Q(PriceCatalog.Owner)} = ? AND {Q(PriceCatalog.Moment)} IS NOT NULL " +
                    $"ORDER BY {Q(PriceCatalog.Moment)} DESC, [ID] DESC", conn, tx))
                {
                    cmd.Parameters.Add("?", OleDbType.VarWChar).Value = owner;
                    using var r = cmd.ExecuteReader();
                    if (r.Read())
                    {
                        price = r[0] ?? DBNull.Value;
                        km = r[1] ?? DBNull.Value;
                        mk = r[2] ?? DBNull.Value;
                    }
                }

                using (var upd = new OleDbCommand(
                    $"UPDATE {Q(PriceCatalog.OwnerTable)} SET {Q(PriceCatalog.Price)} = ?, " +
                    $"{Q(PriceCatalog.ToMass)} = ?, {Q(PriceCatalog.ToQty)} = ? " +
                    $"WHERE {Q(PriceCatalog.Owner)} = ?", conn, tx))
                {
                    upd.Parameters.Add("?", OleDbType.Currency).Value = price;
                    upd.Parameters.Add("?", OleDbType.Double).Value = km;
                    upd.Parameters.Add("?", OleDbType.Double).Value = mk;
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
    public (double? ToMass, double? ToQty)? FactorsOfObject(int objectId)
    {
        EnsureFactorColumns();

        try
        {
            using var conn = OpenConnection();
            using var cmd = new OleDbCommand(
                $"SELECT c.{Q(PriceCatalog.ToMass)}, c.{Q(PriceCatalog.ToQty)} " +
                $"FROM [Объекты] AS o INNER JOIN {Q(PriceCatalog.OwnerTable)} AS c " +
                "ON o.[Объект] = c.[ID] WHERE o.[ID] = ?", conn);
            cmd.Parameters.Add("?", OleDbType.Integer).Value = objectId;
            using var r = cmd.ExecuteReader();
            if (!r.Read())
            {
                return null;
            }

            return (
                r[0] is null or DBNull ? (double?)null : Convert.ToDouble(r[0]),
                r[1] is null or DBNull ? (double?)null : Convert.ToDouble(r[1]));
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
    /// его ввели руками, и тем же порядком заносит в журнал: строка архива хранит цену и оба
    /// коэффициента на свой момент.
    ///
    /// <paramref name="toMass"/> — который из двух: true — «К→М», false — «М→К».
    /// Возвращает false, если писать было некуда (нет названия, нет столбцов).
    /// </summary>
    public bool SetObjectFactor(int objectId, bool toMass, double value, int? blockId = null)
    {
        try
        {
            using var conn = OpenConnection();

            int refId;
            string name;
            decimal? price;
            double? km, mk;
            using (var cmd = new OleDbCommand(
                $"SELECT c.[ID], c.{Q(PriceCatalog.Owner)}, c.{Q(PriceCatalog.Price)}, " +
                $"c.{Q(PriceCatalog.ToMass)}, c.{Q(PriceCatalog.ToQty)} " +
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
                km = r[3] is null or DBNull ? (double?)null : Convert.ToDouble(r[3]);
                mk = r[4] is null or DBNull ? (double?)null : Convert.ToDouble(r[4]);
            }

            WriteFactor(conn, refId, name, price, km, mk, toMass, value, blockId);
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
    public bool SetNameFactor(string name, bool toMass, double value, int? blockId = null)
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
            double? km, mk;
            using (var cmd = new OleDbCommand(
                $"SELECT {Q(PriceCatalog.Price)}, {Q(PriceCatalog.ToMass)}, {Q(PriceCatalog.ToQty)} " +
                $"FROM {Q(PriceCatalog.OwnerTable)} WHERE [ID] = ?", conn))
            {
                cmd.Parameters.Add("?", OleDbType.Integer).Value = refId.Value;
                using var r = cmd.ExecuteReader();
                if (!r.Read())
                {
                    return false;
                }

                price = r[0] is null or DBNull ? (decimal?)null : Convert.ToDecimal(r[0]);
                km = r[1] is null or DBNull ? (double?)null : Convert.ToDouble(r[1]);
                mk = r[2] is null or DBNull ? (double?)null : Convert.ToDouble(r[2]);
            }

            WriteFactor(conn, refId.Value, name.Trim(), price, km, mk, toMass, value, blockId);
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
    public (double? ToMass, double? ToQty)? FactorsOfName(string name)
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
                $"SELECT {Q(PriceCatalog.ToMass)}, {Q(PriceCatalog.ToQty)} FROM {Q(PriceCatalog.OwnerTable)} WHERE [ID] = ?", conn);
            cmd.Parameters.Add("?", OleDbType.Integer).Value = refId;
            using var r = cmd.ExecuteReader();
            return r.Read()
                ? (r[0] is null or DBNull ? null : Convert.ToDouble(r[0]), r[1] is null or DBNull ? null : Convert.ToDouble(r[1]))
                : null;
        }
        catch
        {
            return null;
        }
    }

    /// <summary>Правка коэффициента в записи справочника плюс строка журнала со всеми тремя значениями.</summary>
    private void WriteFactor(OleDbConnection conn, int refId, string name, decimal? price,
        double? km, double? mk, bool toMass, double value, int? blockId)
    {
        var column = toMass ? PriceCatalog.ToMass : PriceCatalog.ToQty;
        using (var cmd = new OleDbCommand(
            $"UPDATE {Q(PriceCatalog.OwnerTable)} SET {Q(column)} = ? WHERE [ID] = ?", conn))
        {
            cmd.Parameters.Add("?", OleDbType.Double).Value = value;
            cmd.Parameters.Add("?", OleDbType.Integer).Value = refId;
            cmd.ExecuteNonQuery();
        }

        if (toMass)
        {
            km = value;
        }
        else
        {
            mk = value;
        }

        if (name.Length > 0)
        {
            ArchivePrice(name, price, km, mk, moment: null, blockId);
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
            var whole = owner.Any(c => string.Equals(c, PriceCatalog.ToMass, StringComparison.OrdinalIgnoreCase))
                        && owner.Any(c => string.Equals(c, PriceCatalog.ToQty, StringComparison.OrdinalIgnoreCase))
                        && archive.Any(c => string.Equals(c, PriceCatalog.ToMass, StringComparison.OrdinalIgnoreCase))
                        && archive.Any(c => string.Equals(c, PriceCatalog.ToQty, StringComparison.OrdinalIgnoreCase));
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
    /// СТЕРЕТЬ КОЭФФИЦИЕНТ, СТАВШИЙ БЕССМЫСЛЕННЫМ (решение пользователя).
    ///
    /// Название можно завести в справочнике ЗАРАНЕЕ, когда объектов под ним ещё нет, — тогда
    /// измеритель не определён, и Система позволяет вписать оба коэффициента. Но вот заведён
    /// первый объект, измеритель определился, и один из двух оказался ни к чему: у штучного
    /// «М→К» дал бы количество из количества, у весового «К→М» — массу из массы. Оставить его
    /// значило бы держать в справочнике заведомую бессмыслицу, которая рано или поздно попадёт
    /// в расчёт.
    ///
    /// Стирается ОБЫЧНЫМ ПОРЯДКОМ: правка записи справочника плюс строка журнала со всеми
    /// тремя значениями — так же, как если бы поле очистил человек.
    ///
    /// У ДЕНЕЖНОГО объекта осмысленны оба (из номинала не выводится ни то ни другое), поэтому
    /// у него не стирается ничего.
    /// </summary>
    public void DropMeaninglessFactor(int objectRef, int? blockId = null)
    {
        EnsureFactorColumns();

        try
        {
            using var conn = OpenConnection();

            string name;
            decimal? price;
            double? km, mk;
            using (var cmd = new OleDbCommand(
                $"SELECT {Q(PriceCatalog.Owner)}, {Q(PriceCatalog.Price)}, " +
                $"{Q(PriceCatalog.ToMass)}, {Q(PriceCatalog.ToQty)} " +
                $"FROM {Q(PriceCatalog.OwnerTable)} WHERE [ID] = ?", conn))
            {
                cmd.Parameters.Add("?", OleDbType.Integer).Value = objectRef;
                using var r = cmd.ExecuteReader();
                if (!r.Read())
                {
                    return;
                }

                name = r[0] is null or DBNull ? string.Empty : (r[0].ToString() ?? string.Empty).Trim();
                price = r[1] is null or DBNull ? (decimal?)null : Convert.ToDecimal(r[1]);
                km = r[2] is null or DBNull ? (double?)null : Convert.ToDouble(r[2]);
                mk = r[3] is null or DBNull ? (double?)null : Convert.ToDouble(r[3]);
            }

            // Пусто и стирать нечего — не тревожим ни справочник, ни журнал.
            if (km is null && mk is null)
            {
                return;
            }

            // ИЗМЕРИТЕЛЬ НАЗВАНИЯ — ПО ЭТАЛОНУ (решение пользователя, 11.09.2026): формат записан в
            // «Справочнике объектов» первым же объектом и не меняется. Объекты не перебираем.
            var measure = ObjectTraits.MeasureOfFormat(ReadTraits(conn, null, objectRef).Format);

            // Объектов ещё нет либо все пустые — определять не по чему, и трогать нечего.
            var extra = measure switch
            {
                0 when mk is not null => PriceCatalog.ToQty,
                1 when km is not null => PriceCatalog.ToMass,
                _ => null
            };

            if (extra is null)
            {
                return;
            }

            using (var cmd = new OleDbCommand(
                $"UPDATE {Q(PriceCatalog.OwnerTable)} SET {Q(extra)} = NULL WHERE [ID] = ?", conn))
            {
                cmd.Parameters.Add("?", OleDbType.Integer).Value = objectRef;
                cmd.ExecuteNonQuery();
            }

            if (measure == 0)
            {
                mk = null;
            }
            else
            {
                km = null;
            }

            if (name.Length > 0)
            {
                ArchivePrice(name, price, km, mk, moment: null, blockId);
            }
        }
        catch
        {
            // столбцов ещё нет либо провайдер не дал — на самом добавлении это не сказывается
        }
    }
}
