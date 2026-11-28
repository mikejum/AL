using System.Data.OleDb;

namespace AL.Data;

/// <summary>
/// ЦЕНА И ВАЛЮТА НОВЫХ НАЗВАНИЙ – ОБЯЗАТЕЛЬНЫ И ПИШУТСЯ ТРАНЗАКЦИЕЙ ДЕЙСТВИЯ (решение пользователя, 09.10.2026). Прежде при
/// «Принудительном расчёте трудовой стоимости» цену (и валюту денежного) спрашивали ПОСЛЕ записи действия, и отказ ничего не
/// отменял (NewNamePriceNotice, MoneyObjectNotice). Теперь перед фиксацией транзакции (<see cref="CommitTx"/>) репозиторий
/// находит названия, впервые получившие в ней объекты (заведённые ею же или раньше – в «Свойствах объектов»), которым не хватает цены или валюты, и спрашивает их обработчиком окна
/// (<see cref="PriceRequestHandler"/>). Ответ пишется той же транзакцией; отказ – откат всего действия.
///
/// Что нужно названию: денежному (формат по эталону либо записанная валюта) – валюта, а при неосновной валюте и цена (курс);
/// прочим – цена. Субъектные объекты (свои и работники) исключены из запроса цены. Цену, записанную самой операцией (правила WriteOperationPrices),
/// не спрашиваем – она уже есть к фиксации.
/// </summary>
public sealed partial class AccessReferenceRepository
{
    /// <inheritdoc />
    public Func<PriceRequest, IReadOnlyList<PriceAnswer>?>? PriceRequestHandler { get; set; }

    /// <summary>Ошибка шага записи: служебное «[шаг: …]» – кроме отказа без цены (сообщение для пользователя, 09.10.2026).</summary>
    private static Exception StepError(string step, Exception ex)
        => ex is MissingPriceException ? ex : new InvalidOperationException($"[шаг: {step}] {ex.Message}", ex);

    /// <summary>Проверка нужна: флажок «Принудительного расчёта трудовой стоимости» и обработчик окна.</summary>
    private bool PricesRequired => PriceRequestHandler is not null && AL.Services.UserSettings.Current.ForceCostCalculation;

    /// <summary>
    /// Рубеж объектов транзакции – наибольший ключ «Объектов» при открытии (только если проверка нужна): новое название – то,
    /// чьи первые объекты появились в этой транзакции (заведено ли оно ею же или раньше, в «Свойствах объектов», – не важно).
    /// </summary>
    private void RememberCatalogBaseline(OleDbConnection conn, OleDbTransaction tx)
    {
        if (!PricesRequired)
        {
            return;
        }

        MemoryOf(tx).CatalogBaseline = ObjectBaselineOf(conn, tx);
    }

    /// <summary>
    /// ЗАФИКСИРОВАТЬ ТРАНЗАКЦИЮ – общий путь всех транзакций репозитория: сперва цена и валюта новых названий (см. описание
    /// класса), затем Commit. Отказ окна – <see cref="MissingPriceException"/>, транзакцию откатывает вызывающий (catch).
    /// </summary>
    private void CommitTx(OleDbConnection conn, OleDbTransaction tx)
    {
        // Пользовательские измерители новых объектов – по их операциям (решение пользователя, 09.10.2026).
        WriteUserMeasuresOfTx(conn, tx);

        // Связи новых объектов с субъектами – по их операциям, с вопросом о переносе (решение пользователя, 10.10.2026).
        WriteSubjectLinksOfTx(conn, tx);

        // Места хранения новых объектов – по их операциям (задание пользователя, 11.10.2026).
        ResolvePlacesTx(conn, tx);

        // Статьи новых объектов – по их операциям (решения пользователя, 16.10.2026; см. ObjectArticle).
        ResolveArticlesTx(conn, tx);

        // Свойства служебных операций и их фаз – из «Умолчаний» (решение пользователя, 20.10.2026).
        ApplyServiceDefaultsTx(conn, tx);

        WriteActionPricesTx(conn, tx);

        if (MemoryOf(tx).CatalogBaseline is { } baseline && PriceRequestHandler is { } handler)
        {
            var missing = MissingPricesTx(conn, tx, baseline);
            if (missing.Count > 0)
            {
                var main = TextNorm.Normalize(AL.Services.UserSettings.Current.MainCurrency ?? string.Empty);
                var answers = handler(new PriceRequest(missing, CurrenciesTx(conn, tx, main), main, MainCurrencyUnitsTx(conn, tx, main)));
                if (answers is null)
                {
                    throw new MissingPriceException(MissingPriceException.Declined);
                }

                WritePriceAnswersTx(conn, tx, missing, answers, main);
            }
        }

        SaveReserveHistory(conn, tx);
        conn.ClearInsertCommands();
        tx.Commit();
    }

    /// <summary>
    /// Новые названия транзакции – все объекты названия появились в ней (ключ объекта больше рубежа), – которым не хватает цены
    /// или валюты. Рубеж – числом в тексте: параметры во вложенных запросах Access связывает не по порядку (см. LiveSuccessorInBlock).
    /// </summary>
    private List<MissingPrice> MissingPricesTx(OleDbConnection conn, OleDbTransaction tx, int baseline)
    {
        var fresh = new List<(int Id, string Name, bool HasPrice, string? Currency)>();
        using (var cmd = new OleDbCommand(
                   $"SELECT s.[ID], s.{Q(PriceCatalog.Owner)}, s.{Q(PriceCatalog.Price)}, s.{Q(PriceCatalog.Currency)} "
                   + $"FROM {Q(PriceCatalog.OwnerTable)} AS s "
                   + $"WHERE s.[ID] IN (SELECT o.[Объект] FROM [Объекты] AS o WHERE o.[ID] > {baseline}) "
                   + $"AND NOT EXISTS (SELECT 1 FROM [Объекты] AS p WHERE p.[Объект] = s.[ID] AND p.[ID] <= {baseline}) "
                   + "ORDER BY s.[ID]", conn, tx))
        {
            using var r = cmd.ExecuteReader();
            while (r.Read())
            {
                var name = (r[1]?.ToString() ?? string.Empty).Trim();
                var currency = r[3] is null or DBNull ? null : TextNorm.Normalize(r[3].ToString() ?? string.Empty);
                if (name.Length > 0)
                {
                    fresh.Add((Convert.ToInt32(r[0]), name, r[2] is not (null or DBNull), currency is { Length: > 0 } ? currency : null));
                }
            }
        }

        var main = TextNorm.Normalize(AL.Services.UserSettings.Current.MainCurrency ?? string.Empty);
        var result = new List<MissingPrice>();
        foreach (var (id, name, hasPrice, currency) in fresh)
        {
            var format = ReadTraits(conn, tx, id).Format;
            if (format == ObjectTraits.SubjectFormat)
                continue;

            var money = format == 3 || currency is not null;
            var needsCurrency = money && currency is null;
            var needsPrice = !hasPrice && (!money || (currency is not null
                                                      && !string.Equals(currency, main, StringComparison.CurrentCultureIgnoreCase)));
            if (!needsCurrency && !needsPrice)
            {
                continue;
            }

            if (FirstAppearanceTx(conn, tx, id) is not { } moment)
            {
                continue;   // объектов нет – название завели без действия, спрашивать не о чем
            }

            result.Add(new MissingPrice(id, name, money, needsCurrency, needsPrice, currency, moment));
        }

        return result;
    }

    /// <summary>
    /// Момент цены – первое появление объекта названия (у планового – регистрация блока), как у NewNamePriceNotice.
    /// null – объектов нет.
    /// </summary>
    private static DateTime? FirstAppearanceTx(OleDbConnection conn, OleDbTransaction? tx, int catalogId)
    {
        using var cmd = new OleDbCommand(
            "SELECT TOP 1 o.[Дата создания], o.[Плановый], b.[Дата регистрации] "
            + "FROM ((([Объекты] AS o INNER JOIN [Группы] AS g ON g.[Объект] = o.[ID]) "
            + "INNER JOIN [Фаза] AS f ON g.[Фаза] = f.[ID]) INNER JOIN [Операции] AS op ON f.[Операция] = op.[ID]) "
            + "INNER JOIN [Операционные блоки] AS b ON op.[Блок] = b.[ID] "
            + "WHERE o.[Объект] = ? AND f.[Расход] = False ORDER BY o.[ID]", conn, tx);
        cmd.Parameters.Add("?", OleDbType.Integer).Value = catalogId;
        using var r = cmd.ExecuteReader();
        if (!r.Read())
        {
            return null;
        }

        var planned = r[1] is not (null or DBNull) && Convert.ToBoolean(r[1]);
        return planned && r[2] is DateTime reg ? reg
            : r[0] is DateTime created ? created
            : AL.Services.AppClock.Now;
    }

    /// <summary>
    /// Единицы номинала основной валюты – для списка у поля «Цена» (решение пользователя, 15.10.2026). Чтение – в транзакции; таблицы
    /// единиц ещё нет либо не прочиталось – пусто (поле без списка, цена в основной валюте).
    /// </summary>
    private IReadOnlyList<MeasureUnit> MainCurrencyUnitsTx(OleDbConnection conn, OleDbTransaction tx, string main)
    {
        try
        {
            if (!GetTableNames().Contains(MeasureUnits.Table, StringComparer.OrdinalIgnoreCase))
            {
                return Array.Empty<MeasureUnit>();
            }

            return ReadUnits(conn, tx)
                .Where(u => u.Measure == Measures.Sum && string.Equals(u.Currency, main, StringComparison.CurrentCultureIgnoreCase))
                .OrderByDescending(u => u.IsBase).ThenBy(u => u.Ratio)
                .ToList();
        }
        catch (Exception ex)
        {
            AL.Services.DebugLog.Write($"единицы основной валюты не прочитались: {ex.Message}");
            return Array.Empty<MeasureUnit>();
        }
    }

    /// <summary>Валюты на выбор: основная, словарь поля «Валюта» и уже записанные названиям (чтение – в транзакции).</summary>
    private IReadOnlyList<string> CurrenciesTx(OleDbConnection conn, OleDbTransaction tx, string main)
    {
        var seen = new HashSet<string>(StringComparer.CurrentCultureIgnoreCase);
        var list = new List<string>();

        void Add(string? value)
        {
            var v = TextNorm.Normalize(value ?? string.Empty);
            if (v.Length > 0 && seen.Add(v))
            {
                list.Add(v);
            }
        }

        Add(main);
        try
        {
            foreach (var v in GetFieldDictionaryValues(PriceCatalog.Currency))
            {
                Add(v);
            }
        }
        catch
        {
            // словаря поля нет – обойдёмся записанными
        }

        using (var cmd = new OleDbCommand(
                   $"SELECT DISTINCT {Q(PriceCatalog.Currency)} FROM {Q(PriceCatalog.OwnerTable)} "
                   + $"WHERE {Q(PriceCatalog.Currency)} IS NOT NULL", conn, tx))
        using (var r = cmd.ExecuteReader())
        {
            while (r.Read())
            {
                Add(r[0]?.ToString());
            }
        }

        return list;
    }

    /// <summary>Записать ответы окна в транзакции действия; недостающее – отказ (окно обязано было не пустить).</summary>
    private void WritePriceAnswersTx(OleDbConnection conn, OleDbTransaction tx, IReadOnlyList<MissingPrice> missing,
        IReadOnlyList<PriceAnswer> answers, string main)
    {
        foreach (var m in missing)
        {
            var answer = answers.FirstOrDefault(a => a.CatalogId == m.CatalogId);
            var currency = m.NeedsCurrency ? TextNorm.Normalize(answer?.Currency ?? string.Empty) : m.Currency;
            if (m.NeedsCurrency && string.IsNullOrEmpty(currency))
            {
                throw new MissingPriceException($"Действие не записано: не указана валюта объекта «{m.Name}».");
            }

            // Цена – если её не было; у денежного, которому валюту выбрали только что, – если валюта неосновная (курс).
            var priceNeeded = m.NeedsPrice
                              || (m.NeedsCurrency && !string.Equals(currency, main, StringComparison.CurrentCultureIgnoreCase));
            if (priceNeeded && answer?.Price is not decimal)
            {
                throw new MissingPriceException($"Действие не записано: не указана цена объекта «{m.Name}».");
            }

            if (m.NeedsCurrency)
            {
                using var up = new OleDbCommand(
                    $"UPDATE {Q(PriceCatalog.OwnerTable)} SET {Q(PriceCatalog.Currency)} = ? WHERE [ID] = ?", conn, tx);
                up.Parameters.Add("?", OleDbType.VarWChar).Value = currency!;
                up.Parameters.Add("?", OleDbType.Integer).Value = m.CatalogId;
                up.ExecuteNonQuery();
                UnitShow.Invalidate();
            }

            if (priceNeeded && answer!.Price is decimal price)
            {
                WriteNamePriceTx(conn, tx, m.CatalogId, price, m.Moment);
            }
        }
    }

    /// <summary>Цена названия: справочник и строка «Архива цен» на момент (с действующими коэффициентами) – в транзакции.</summary>
    private void WriteNamePriceTx(OleDbConnection conn, OleDbTransaction tx, int catalogId, decimal price, DateTime moment)
    {
        var when = moment.AddTicks(-(moment.Ticks % TimeSpan.TicksPerMinute));
        string name;
        FactorValues factors;
        using (var read = new OleDbCommand(
                   $"SELECT {Q(PriceCatalog.Owner)}, {Factors.ColumnsSql()} "
                   + $"FROM {Q(PriceCatalog.OwnerTable)} WHERE [ID] = ?", conn, tx))
        {
            read.Parameters.Add("?", OleDbType.Integer).Value = catalogId;
            using var r = read.ExecuteReader();
            if (!r.Read())
            {
                throw new InvalidOperationException("Названия нет в «Свойствах объектов».");
            }

            name = (r[0]?.ToString() ?? string.Empty).Trim();
            factors = FactorValues.Read(r);
        }

        var value = Math.Round(price, 4, MidpointRounding.AwayFromZero);
        using (var upd = new OleDbCommand(
                   $"UPDATE {Q(PriceCatalog.OwnerTable)} SET {Q(PriceCatalog.Price)} = ? WHERE [ID] = ?", conn, tx))
        {
            upd.Parameters.Add("?", OleDbType.Currency).Value = value;
            upd.Parameters.Add("?", OleDbType.Integer).Value = catalogId;
            upd.ExecuteNonQuery();
        }

        using var arc = new OleDbCommand(
            $"INSERT INTO {Q(PriceCatalog.Archive)} "
            + $"({Q(PriceCatalog.Owner)}, {Q(PriceCatalog.Moment)}, {Q(PriceCatalog.Price)}, "
            + $"{Factors.ColumnsSql()}, {Q(Operators.Column)}) VALUES (?, ?, ?, {Factors.PlaceholdersSql()}, ?)", conn, tx);
        arc.Parameters.Add("?", OleDbType.VarWChar).Value = name;
        arc.Parameters.Add("?", OleDbType.DBTimeStamp).Value = when;
        arc.Parameters.Add("?", OleDbType.Currency).Value = value;
        factors.AddParameters(arc);
        arc.Parameters.Add("?", OleDbType.Integer).Value = Operators.CurrentValue;
        arc.ExecuteNonQuery();
    }
}
