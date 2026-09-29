using System;
using System.Collections.Generic;
using System.Data;
using System.Data.OleDb;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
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
    public DataTable GetBalanceData(IReadOnlyList<int> subjectIds, DateTime toDate,
        IReadOnlyList<CharacteristicKey> characteristics,
        int? planned = 0, bool? composite = null, bool? complex = null,
        int? objectType = null, string? quantity = null,
        // ОТБОР «Рз» (решение пользователя, 12.09.2026): null — не отбирать, false — свободные,
        // true — зарезервированные (см. ObjectReserve).
        bool? reserve = null,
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
        DateTime? plannedNotAfter = null)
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
        table.Columns.Add("__cost", typeof(decimal));

        // РАБОЧЕЕ ВРЕМЯ — такой же числовой показатель отчёта, как количество, масса и
        // номинал: складывается по остаткам и оборотам наравне с ними.
        table.Columns.Add("__work", typeof(double));
        // ЦЕНА НЕИЗВЕСТНА (1) — стоимость движения посчитать нечем: цена не задана ни объекту,
        // ни (при отчёте в неосновной валюте) самой валюте отчёта. Сама «__cost» при этом ноль
        // — иного числа взять неоткуда, — но отчёт покажет в ячейке «?», а не ноль: «ничего не
        // стоит» и «неизвестно, сколько стоит» — разные утверждения.
        table.Columns.Add("__costUnknown", typeof(int));

        // СВЯЗКА СТОРОН: у характеристики приходной стороны (фаза либо отправитель) может быть
        // привязана противоположная, расходная (LinkedExpenseName) — они образуют ОДИН уровень
        // отчёта. Для данных это две отдельные характеристики (свои столбцы): у приходных строк
        // значение берётся из приходной, у расходных — из расходной. Разворачиваем связку в две
        // характеристики; расходная категория — LinkedCategory.
        var chars0 = characteristics ?? (IReadOnlyList<CharacteristicKey>)Array.Empty<CharacteristicKey>();
        var chars = new List<CharacteristicKey>();
        foreach (var c in chars0)
        {
            chars.Add(c);
            if (!string.IsNullOrEmpty(c.LinkedExpenseName))
            {
                chars.Add(new CharacteristicKey(c.LinkedCategory, c.LinkedExpenseName));
            }
        }

        foreach (var c in chars)
        {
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
                3 => $" AND ({notFuture} OR {noContra})",
                // 4 — ПРОСРОЧЕННЫЕ, 5 — НЕ ПРОСРОЧЕННЫЕ (решение пользователя, 16.09.2026).
                // Просрочка считается от ТЕКУЩЕГО момента, и разбирается она построчно, вместе
                // с прежней галочкой «Считать без просроченных» (см. ниже): здесь у отбора
                // «просроченные» лишь сужаем выборку до плановых.
                4 => $" AND {isFuture}",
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
            const string qNon = "(o.[Количество] IS NULL OR o.[Количество] = 0)";
            const string mNon = "(o.[Масса] IS NULL OR o.[Масса] = 0)";
            const string sNon = "(o.[Сумма] IS NULL OR o.[Сумма] = 0)";
            const string qYes = "(o.[Количество] IS NOT NULL AND o.[Количество] <> 0)";
            const string mYes = "(o.[Масса] IS NOT NULL AND o.[Масса] <> 0)";
            const string sYes = "(o.[Сумма] IS NOT NULL AND o.[Сумма] <> 0)";
            iconFilter.Append(ot switch
            {
                0 => $" AND ({qYes} OR ({qNon} AND {mNon} AND {sNon}))",
                1 => $" AND ({qNon} AND {mYes})",
                2 => $" AND ({qNon} AND {mNon} AND {sYes})",
                // «КРОМЕ ДЕНЕЖНЫХ» (код 3) — всё, что не денежное: штучное ИЛИ весовое.
                // Тот же пункт, что и в списках объектов; в отчёте его недоставало.
                3 => $" AND NOT ({qNon} AND {mNon} AND {sYes})",
                _ => string.Empty
            });
        }

        // «< 0» — ТОЛЬКО отрицательное количество; пустое (NULL) сюда не идёт.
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

        var objChars = chars.Where(c => c.Category == "Объект").ToList();
        var subjChars = chars.Where(c => c.Category == "Субъект").ToList();
        // Свойства фаз идут ДВУМЯ категориями — «Фаза (приход)» и «Фаза (расход)» (окно
        // настройки заводит их раздельно). Прежний код сверял с «Фаза» и НИКОГДА не совпадал,
        // поэтому свойства фаз всегда оставались пустыми. Разбираем обе стороны отдельно.
        var phaseIncomeChars = chars.Where(c => c.Category == "Фаза (приход)").ToList();
        var phaseExpenseChars = chars.Where(c => c.Category == "Фаза (расход)").ToList();
        var opChars = chars.Where(c => c.Category == "Операция").ToList();
        // «Контрагент» — поля СУБЪЕКТА, но резолвятся на контрагента объекта (по o.[Контрагент]).
        var contraChars = chars.Where(c => c.Category == CharacteristicKey.CounterpartyCategory).ToList();
        // «Отправитель»/«Получатель» — поля СУБЪЕКТА по ключу из служебного поля фазы (см. DealParty):
        // отправитель — у приходной фазы, получатель — у расходной.
        var senderChars = chars.Where(c => c.Category == CharacteristicKey.SenderCategory).ToList();
        var receiverChars = chars.Where(c => c.Category == CharacteristicKey.ReceiverCategory).ToList();

        // ЗАВИСИМЫЕ (ДОПОЛНИТЕЛЬНЫЕ) СПРАВОЧНИКИ. Свойство может лежать не в самом каталоге, а в
        // доп-таблице, привязанной ПО ЗНАЧЕНИЮ поля-владельца (напр. «Регион» в доп-таблице от
        // «Название»). У такой характеристики Категория — ПУТЬ («Объект: Название»), а не одна из
        // базовых. Раньше отчёт такие свойства не заполнял (столбец оставался пустым), и на нижнем
        // уровне иерархии показывалось «(не задано)»/ничего. Теперь разбираем цепочку связей.
        // «Период» — не свойство справочника: он вычисляется из даты самого движения (см. ниже,
        // при сборке строк), поэтому в разбор зависимых справочников не идёт.
        var periodChars = chars.Where(c => c.Category == CharacteristicKey.PeriodCategory).ToList();

        var depChars = chars.Where(c =>
            c.Category is not ("Объект" or "Субъект" or "Операция"
                or CharacteristicKey.CounterpartyCategory or CharacteristicKey.PeriodCategory
                or CharacteristicKey.SenderCategory or CharacteristicKey.ReceiverCategory)
            && !c.Category.StartsWith("Фаза (", StringComparison.Ordinal)).ToList();

        var links = depChars.Count > 0
            ? GetExtraReferences()
            : (IReadOnlyList<ExtraReference>)Array.Empty<ExtraReference>();

        // Путь связи — как в настройке отчёта (BalanceReportSetupViewModel.PathOf): «Объект: Название».
        static string DepHead(string ownerTable) => ownerTable switch
        {
            "Справочник субъектов" => "Субъект",
            "Справочник объектов" => "Объект",
            "Поля фазы" => "Фаза",
            "Поля операции" => "Операция",
            _ => ownerTable
        };

        string DepPath(ExtraReference link, int depth)
        {
            if (depth > 10)
            {
                return link.Field;
            }

            var owner = links.FirstOrDefault(r =>
                string.Equals(r.TableName, link.OwnerTable, StringComparison.OrdinalIgnoreCase));
            return owner is not null
                ? $"{DepPath(owner, depth + 1)}: {link.Field}"
                : $"{DepHead(link.OwnerTable)}: {link.Field}";
        }

        // Цепочка связей от БАЗОВОГО каталога до таблицы-владельца поля (сверху вниз).
        List<ExtraReference> DepChain(ExtraReference target)
        {
            var chain = new List<ExtraReference> { target };
            var cur = target;
            for (var guard = 0; guard < 20; guard++)
            {
                var owner = links.FirstOrDefault(r =>
                    string.Equals(r.TableName, cur.OwnerTable, StringComparison.OrdinalIgnoreCase));
                if (owner is null)
                {
                    break;
                }

                chain.Insert(0, owner);
                cur = owner;
            }

            return chain;
        }

        // План разбора каждого зависимого свойства: цепочка связей + базовый каталог и базовое
        // поле (ключ первой связи, напр. «Название» в «Справочнике объектов»).
        var depPlans = new List<(CharacteristicKey Char, List<ExtraReference> Chain, string BaseTable, string BaseField, string? Party)>();
        foreach (var c in depChars)
        {
            var target = links.FirstOrDefault(l =>
                string.Equals(DepPath(l, 0), CharacteristicKey.SubjectPathOf(c.Category), StringComparison.OrdinalIgnoreCase));
            if (target is null)
            {
                continue; // связь не нашлась — свойство останется пустым
            }

            var chain = DepChain(target);
            depPlans.Add((c, chain, chain[0].OwnerTable, chain[0].Field, CharacteristicKey.PartyOfPath(c.Category)));
        }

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
        if (priceMoment is DateTime priceAt)
        {
            (prices, reportCurrencyRefs, mainCurrencyRefs) =
                LoadPriceContext(conn, priceAt, reportCurrency, mainCurrency);
        }

        // КОЭФФИЦИЕНТЫ ПЕРЕВОДА — на свой момент, отдельно от цены (в настройке отчёта у них
        // своя пара радиокнопок: современные или исторические). Момент не задан — переводов
        // не делаем вовсе, и лишних запросов к базе тоже.
        var factors = new Dictionary<int, (double? ToMass, double? ToQty)>();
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
        using (var cmd = new OleDbCommand(
            "SELECT o.[ID] AS Id, o.[Дата создания] AS D, o.[Дата выбытия] AS Dep, o.[Количество] AS Q, " +
            $"o.[Масса] AS M, o.[Сумма] AS S, o.[{WorkTimeRule.Column}] AS Wk, o.[Контрагент] AS Cnt, " +
            "o.[Объект] AS ORef, o.[Субъект] AS SRef, o.[Плановый] AS Pl, " +
            // Резерв объекта — для служебного свойства «Рз» (решение пользователя, 12.09.2026).
            $"o.{Q(ObjectReserve.Column)} AS Rsv, " +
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
                var pRef = r["ORef"] is null or DBNull ? 0 : Convert.ToInt32(r["ORef"]);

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
                if (priceMoment is not null)
                {
                    (pCost, pCostUnknown) = CostOf(
                        reportCurrencyRefs.Contains(pRef), pQty, pMass, pSum,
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

                // ⚠️ ПЕРЕВОД ИЗМЕРИТЕЛЕЙ — ПОСЛЕ СТОИМОСТИ, И ЭТО ВАЖНО. «Стоимость» есть
                // «собственный измеритель × цена», и подставь мы выведенную массу раньше,
                // цена штучного объекта умножалась бы на килограммы (см. CostOf).
                //
                // Своим измерителем объекта считаем тот, что заполнен: количество, иначе
                // масса, иначе номинал, — то же правило, по которому Система всюду решает,
                // штучный объект, весовой или денежный. Пустой показатель заполняем переводом:
                // масса = свой × «К→М», количество = свой × «М→К». Заполненный не трогаем
                // никогда: у объекта есть своё число, и подменять его расчётным нельзя.
                if (factors.TryGetValue(pRef, out var fac))
                {
                    var own = pQty != 0d ? pQty : pMass != 0d ? pMass : (double)pSum;
                    if (own != 0d)
                    {
                        if (pMass == 0d && fac.ToMass is double toMass)
                        {
                            pMass = Math.Round(own * toMass, 4, MidpointRounding.AwayFromZero);
                        }

                        // КОЛИЧЕСТВО — ДО ЦЕЛОГО (решение пользователя): штук пол не бывает ни
                        // у объекта, ни в отчёте, и «3,3 штуки» в остатке читались бы как
                        // ошибка. Округляем КАЖДОЕ движение, а не итог: итог есть сумма
                        // движений, и складывать целые правильнее, чем округлять сумму дробей.
                        if (pQty == 0d && fac.ToQty is double toQty)
                        {
                            pQty = Math.Round(own * toQty, 0, MidpointRounding.AwayFromZero);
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
                    // Создание=0 — пользовательская операция; иначе служебная/контрагента.
                    r["Cr"] is not (null or DBNull) && Convert.ToInt32(r["Cr"]) == 0,
                    pCostUnknown,
                    pWork,
                    r["Pl"] is not (null or DBNull) && Convert.ToBoolean(r["Pl"]),
                    ObjectReserve.IsReserved(r["Rsv"]));
            }
        }

        if (prihod.Count == 0)
        {
            return table;
        }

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
            "SELECT g.[Объект] AS Id, f.[Операция] AS Op, f.[ID] AS Ph, o.[Дата выбытия] AS Dv " +
            "FROM ((([Группы] g INNER JOIN [Фаза] f ON g.[Фаза]=f.[ID]) " +
            "INNER JOIN [Операции] op2 ON f.[Операция]=op2.[ID]) INNER JOIN [Объекты] o ON g.[Объект]=o.[ID]) " +
            // ПОРЯДОК ЗАДАЁМ ЯВНО: у одного объекта расходных строк может оказаться две (дубль
            // строки «Группы»; отменённая операция свою расходную строку не убирает). Лишнюю мы
            // отсекаем ниже — и должны отсечь СТАРУЮ, а не новую: выбыл объект по последней
            // операции, ей и принадлежат фаза, операция и момент движения. Без ORDER BY порядок
            // отдаёт база, то есть какой придётся.
            "WHERE f.[Расход]=True AND op2.[Создание]=0 ORDER BY f.[Операция] DESC", conn))
        using (var r = cmd.ExecuteReader())
        {
            while (r.Read())
            {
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
        if (phaseIncomeChars.Count > 0 || phaseExpenseChars.Count > 0)
        {
            using var cmd = new OleDbCommand(
                "SELECT [Операция] AS Op, [ID] AS Ph, [Расход] AS Ex FROM [Фаза]", conn);
            using var r = cmd.ExecuteReader();
            while (r.Read())
            {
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

        // 4. Характеристики: объект/субъект — из справочников; фаза/операция — из
        //    приходной фазы/операции объекта.
        // Каталожные (объект/субъект) читаем из ОБОИХ справочников: одно и то же имя поля
        // может быть в обоих (напр. «Страна»), и категория при дедупликации назначается
        // произвольно — поэтому берём непустое значение из любого справочника.
        var catalogChars = objChars.Concat(subjChars)
            .GroupBy(c => c.Name, StringComparer.OrdinalIgnoreCase)
            .Select(g => g.First())
            .ToList();

        HashSet<string> objCols, subjCols;
        try { objCols = new HashSet<string>(GetColumnNames("Справочник объектов"), StringComparer.OrdinalIgnoreCase); }
        catch { objCols = new HashSet<string>(StringComparer.OrdinalIgnoreCase); }
        try { subjCols = new HashSet<string>(GetColumnNames("Справочник субъектов"), StringComparer.OrdinalIgnoreCase); }
        catch { subjCols = new HashSet<string>(StringComparer.OrdinalIgnoreCase); }

        // К именам характеристик добавляем БАЗОВЫЕ поля зависимых цепочек (ключ первой связи —
        // напр. «Название»), даже если самого «Названия» нет в иерархии: без него не с чего
        // начать разбор доп-таблиц.
        var objRefCols = catalogChars.Select(c => c.Name)
            .Concat(depPlans.Where(p => p.BaseTable == "Справочник объектов").Select(p => p.BaseField))
            .Where(objCols.Contains)
            .Distinct(StringComparer.OrdinalIgnoreCase);
        var subjRefCols = catalogChars.Select(c => c.Name)
            .Concat(contraChars.Select(c => c.Name)) // поля контрагента — из того же справочника субъектов
            .Concat(senderChars.Select(c => c.Name))
            .Concat(receiverChars.Select(c => c.Name))
            .Concat(depPlans.Where(p => p.BaseTable == "Справочник субъектов").Select(p => p.BaseField))
            .Where(subjCols.Contains)
            .Distinct(StringComparer.OrdinalIgnoreCase);

        var objRef = LoadRefValues(conn, "Справочник объектов", objRefCols);

        // СВОЙСТВА НАЗВАНИЯ — ОТДЕЛЬНЫМ ЧТЕНИЕМ: столбцы «Фт», «Сч», «Вщ» из списка полей
        // справочника исключены (текстом они не показываются нигде, см. Tables.cs), а отчёту
        // нужны — как типовые свойства объекта (решение пользователя, 12.09.2026).
        var traitRef = catalogChars.Any(c => ObjectTraits.IsTrait(c.Name))
            ? LoadRefValues(conn, "Справочник объектов", ObjectTraits.Columns)
            : new Dictionary<int, Dictionary<string, string>>();
        var subjRef = LoadRefValues(conn, "Справочник субъектов", subjRefCols);

        var phaseValues = new Dictionary<(int Phase, int Field), string>();
        var opValues = new Dictionary<(int Op, int Field), string>();
        // Имена полей фаз уникальны в пределах стороны, но одно имя может быть и в приходе, и в
        // расходе — поэтому карты полей РАЗДЕЛЬНЫЕ (id прихода и id расхода различаются).
        var phaseFieldId = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);         // приход
        var phaseExpenseFieldId = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);  // расход
        var opFieldId = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);

        // Стороны сделки читаются из тех же «Значений фазы» — по ID служебных полей.
        var partyDeps = depPlans.Any(p => p.Party is CharacteristicKey.SenderCategory or CharacteristicKey.ReceiverCategory);
        var (senderFieldId, receiverFieldId) = senderChars.Count > 0 || receiverChars.Count > 0 || partyDeps
            ? GetDealPartyFieldIds()
            : (0, 0);

        if (phaseIncomeChars.Count > 0 || phaseExpenseChars.Count > 0
            || senderChars.Count > 0 || receiverChars.Count > 0 || partyDeps
            || depPlans.Any(p => p.BaseTable == "Поля фазы"))
        {
            foreach (var fld in GetPhaseFields(isExpense: false))
            {
                phaseFieldId[fld.Name] = fld.Id;
            }

            foreach (var fld in GetPhaseFields(isExpense: true))
            {
                phaseExpenseFieldId[fld.Name] = fld.Id;
            }

            // Нужны значения ОБЕИХ сторон: приходные фазы объектов + расходная фаза их операции
            // (для приходных движений) и расходные фазы + приходная фаза расходующей операции.
            var phaseIds = new HashSet<int>();
            foreach (var v in prihod.Values)
            {
                if (v.Phase > 0) { phaseIds.Add(v.Phase); }
                if (v.Op > 0 && opExpensePhase.TryGetValue(v.Op, out var ep) && ep > 0) { phaseIds.Add(ep); }
            }

            foreach (var rr in rashod)
            {
                if (rr.Phase > 0) { phaseIds.Add(rr.Phase); }
                if (rr.Op > 0 && opIncomePhase.TryGetValue(rr.Op, out var ip) && ip > 0) { phaseIds.Add(ip); }
            }

            if (phaseIds.Count > 0)
            {
                using var cmd = new OleDbCommand(
                    $"SELECT [Фаза], [Поле], [Значение] FROM [Значения фазы] WHERE [Фаза] IN ({string.Join(",", phaseIds)})", conn);
                using var r = cmd.ExecuteReader();
                while (r.Read())
                {
                    if (r["Фаза"] is not (null or DBNull) && r["Поле"] is not (null or DBNull))
                    {
                        phaseValues[(Convert.ToInt32(r["Фаза"]), Convert.ToInt32(r["Поле"]))] =
                            r["Значение"] is null or DBNull ? string.Empty : r["Значение"].ToString() ?? string.Empty;
                    }
                }
            }
        }


        // ⚠️ «ДЕЙСТВИЕ» — ПО СВЯЗИ ОПЕРАЦИИ С БЛОКОМ, а не из «Значений операции». Значений у
        // него там нет и быть не может: действие принадлежит БЛОКУ, а операция знает лишь свой
        // блок. Связь однозначная — у операции ровно один блок, у блока ровно одно действие
        // (см. OperationAction).
        var opAction = new Dictionary<int, string>();
        if (opChars.Any(c => AL.Data.OperationAction.IsAction(c.Name)))
        {
            var opIdSet = new HashSet<int>(prihod.Values.Select(v => v.Op).Where(x => x > 0));
            foreach (var rr in rashod)
            {
                if (rr.Op > 0)
                {
                    opIdSet.Add(rr.Op);
                }
            }

            if (opIdSet.Count > 0)
            {
                using var cmd = new OleDbCommand(
                    "SELECT op.[ID] AS O, b.[Действие] AS D FROM ([Операции] AS op "
                    + "LEFT JOIN [Операционные блоки] AS b ON op.[Блок] = b.[ID]) "
                    + $"WHERE op.[ID] IN ({string.Join(",", opIdSet)})", conn);
                using var r = cmd.ExecuteReader();
                while (r.Read())
                {
                    if (r["O"] is null or DBNull)
                    {
                        continue;
                    }

                    opAction[Convert.ToInt32(r["O"])] = r["D"] is null or DBNull
                        ? AL.Data.OperationAction.Undefined
                        : AL.Data.OperationAction.NameOf(Convert.ToInt32(r["D"]));
                }
            }
        }
        if (opChars.Count > 0 || depPlans.Any(p => p.BaseTable == "Поля операции"))
        {
            foreach (var fld in GetOperationFields())
            {
                opFieldId[fld.Name] = fld.Id;
            }

            // И приходные операции (создатели объектов), и расходующие — у расходного движения
            // «Операция» = операция, которая объект израсходовала.
            var opIdSet = new HashSet<int>(prihod.Values.Select(v => v.Op).Where(x => x > 0));
            foreach (var rr in rashod)
            {
                if (rr.Op > 0) { opIdSet.Add(rr.Op); }
            }

            var ids = opIdSet.ToList();
            if (ids.Count > 0)
            {
                using var cmd = new OleDbCommand(
                    $"SELECT [Операция], [Поле], [Значение] FROM [Значения операции] WHERE [Операция] IN ({string.Join(",", ids)})", conn);
                using var r = cmd.ExecuteReader();
                while (r.Read())
                {
                    if (r["Операция"] is not (null or DBNull) && r["Поле"] is not (null or DBNull))
                    {
                        opValues[(Convert.ToInt32(r["Операция"]), Convert.ToInt32(r["Поле"]))] =
                            r["Значение"] is null or DBNull ? string.Empty : r["Значение"].ToString() ?? string.Empty;
                    }
                }
            }
        }

        // Доп-таблицы, участвующие в разборе, — по ключевому столбцу (поле-владелец): значение
        // ключа → строка (все столбцы). Одна таблица грузится один раз, даже если её используют
        // несколько зависимых свойств.
        var depTables = new Dictionary<string, Dictionary<string, Dictionary<string, string>>>(
            StringComparer.OrdinalIgnoreCase);

        Dictionary<string, Dictionary<string, string>> LoadKeyedTable(string tableName, string keyColumn)
        {
            var result = new Dictionary<string, Dictionary<string, string>>(StringComparer.Ordinal);
            try
            {
                using var cmd = new OleDbCommand($"SELECT * FROM {Q(tableName)}", conn);
                using var rr = cmd.ExecuteReader();

                var names = new List<string>();
                for (var i = 0; i < rr.FieldCount; i++)
                {
                    names.Add(rr.GetName(i));
                }

                while (rr.Read())
                {
                    var rowd = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                    foreach (var n in names)
                    {
                        var v = rr[n];
                        rowd[n] = v is null or DBNull ? string.Empty : v.ToString() ?? string.Empty;
                    }

                    var key = rowd.TryGetValue(keyColumn, out var kv) ? kv : string.Empty;
                    if (key.Length > 0 && !result.ContainsKey(key))
                    {
                        result[key] = rowd;
                    }
                }
            }
            catch
            {
                // таблицы может не быть — свойство останется пустым
            }

            return result;
        }

        foreach (var plan in depPlans)
        {
            foreach (var link in plan.Chain)
            {
                if (!depTables.ContainsKey(link.TableName))
                {
                    depTables[link.TableName] = LoadKeyedTable(link.TableName, link.Field);
                }
            }
        }

        // Разбор одного зависимого свойства для конкретного движения: базовое значение из каталога,
        // затем по цепочке связей — из доп-таблицы в доп-таблицу — до искомого столбца.
        // Субъект стороны сделки, записанный в служебном поле фазы (0 — не записан).
        int PartySubject(int phase, int fieldId)
            => fieldId > 0 && phaseValues.TryGetValue((phase, fieldId), out var key)
               && int.TryParse(key, out var sid) ? sid : 0;

        string ResolveDep(
            (CharacteristicKey Char, List<ExtraReference> Chain, string BaseTable, string BaseField, string? Party) plan,
            PrihodInfo p, int incomePhase, int expensePhase)
        {
            string cur;
            switch (plan.BaseTable)
            {
                case "Справочник объектов":
                    cur = objRef.TryGetValue(p.ObjRef, out var od) && od.TryGetValue(plan.BaseField, out var ov) ? ov : string.Empty;
                    break;
                case "Справочник субъектов":
                    // ЧЕЙ СУБЪЕКТ (решение пользователя, 17.09.2026): у свойства стороны сделки —
                    // контрагента объекта, отправителя из приходной фазы, получателя из расходной
                    // (см. DealParty); у прочих — владельца объекта. Прежде разбор шёл только от
                    // владельца, и связанные справочники сторон в отчёт не выбирались вовсе.
                    var who = plan.Party switch
                    {
                        CharacteristicKey.CounterpartyCategory => p.Counterparty,
                        CharacteristicKey.SenderCategory => PartySubject(incomePhase, senderFieldId),
                        CharacteristicKey.ReceiverCategory => PartySubject(expensePhase, receiverFieldId),
                        _ => p.SubjRef
                    };
                    cur = who != 0 && subjRef.TryGetValue(who, out var sd) && sd.TryGetValue(plan.BaseField, out var sv) ? sv : string.Empty;
                    break;
                case "Поля фазы":
                    cur = phaseFieldId.TryGetValue(plan.BaseField, out var pf) && phaseValues.TryGetValue((p.Phase, pf), out var pv) ? pv : string.Empty;
                    break;
                case "Поля операции":
                    cur = opFieldId.TryGetValue(plan.BaseField, out var of) && opValues.TryGetValue((p.Op, of), out var opv) ? opv : string.Empty;
                    break;
                default:
                    return string.Empty;
            }

            if (cur.Length == 0)
            {
                return string.Empty;
            }

            for (var i = 0; i < plan.Chain.Count; i++)
            {
                var link = plan.Chain[i];
                if (!depTables.TryGetValue(link.TableName, out var tbl) || !tbl.TryGetValue(cur, out var rowd))
                {
                    return string.Empty;
                }

                if (i < plan.Chain.Count - 1)
                {
                    // Переход глубже: ключ следующей связи — столбец в текущей строке.
                    cur = rowd.TryGetValue(plan.Chain[i + 1].Field, out var nv) ? nv : string.Empty;
                    if (cur.Length == 0)
                    {
                        return string.Empty;
                    }
                }
                else
                {
                    return rowd.TryGetValue(plan.Char.Name, out var fv) ? fv : string.Empty;
                }
            }

            return string.Empty;
        }

        // incomePhase/expensePhase/opId — контекст ДВИЖЕНИЯ: у прихода это приходная фаза объекта
        // и расходная фаза той же операции; у расхода — расходная фаза (израсходовавшая объект) и
        // приходная фаза той же расходующей операции. opId — операция движения (создатель/расходчик).
        void Fill(DataRow row, PrihodInfo p, int incomePhase, int expensePhase, int opId)
        {
            foreach (var c in catalogChars)
            {
                // «ТИП ОБЪЕКТА» — СЛУЖЕБНОЕ СВОЙСТВО БЕЗ СТОЛБЦА (решение пользователя,
                // 10.09.2026): вещь либо обязательство, и знак величины говорит, в какую
                // сторону обещание (см. ObjectKind). Выводится из самого движения, а не из
                // справочника, поэтому стои́т первым — прежде такая характеристика осталась бы
                // пустой.
                if (ObjectKind.IsField(c.Name))
                {
                    row[c.Name] = ObjectKind.Of(p.Planned, p.Counterparty, p.Qty, p.Mass, p.Sum);
                    continue;
                }

                // «Рз» — ТОЖЕ СВОЙСТВО САМОГО ДВИЖЕНИЯ (решение пользователя, 12.09.2026):
                // отложен объект под основание или свободен (см. ObjectReserve).
                if (ObjectReserve.IsField(c.Name))
                {
                    row[c.Name] = p.Reserved ? ObjectReserve.HeldWord : ObjectReserve.FreeWord;
                    continue;
                }

                // «Пл» — тоже свойство самого движения (решение пользователя, 19.09.2026).
                if (ObjectPlanned.IsField(c.Name))
                {
                    row[c.Name] = ObjectPlanned.WordOf(p.Planned);
                    continue;
                }

                // «Фт», «Сч», «Вщ» — СВОЙСТВА НАЗВАНИЯ: живут в эталоне, а не столбцами
                // справочника (см. ObjectTraits), поэтому и здесь берутся оттуда.
                if (ObjectTraits.IsTrait(c.Name))
                {
                    row[c.Name] = traitRef.TryGetValue(p.ObjRef, out var tv)
                                  && tv.TryGetValue(c.Name, out var code) && int.TryParse(code, out var num)
                        ? ObjectTraits.WordOf(c.Name, num)
                        : string.Empty;
                    continue;
                }

                var value = string.Empty;
                if (objRef.TryGetValue(p.ObjRef, out var od) && od.TryGetValue(c.Name, out var ov) && ov.Length > 0)
                {
                    value = ov;
                }

                if (value.Length == 0 && subjRef.TryGetValue(p.SubjRef, out var sd) && sd.TryGetValue(c.Name, out var sv))
                {
                    value = sv;
                }

                row[c.Name] = value;
            }

            // «Контрагент»: те же поля субъекта, но по КОНТРАГЕНТУ объекта (o.[Контрагент]).
            // Ключ столбца квалифицированный, чтобы не совпасть с одноимённым полем «Субъект».
            foreach (var c in contraChars)
            {
                var value = p.Counterparty != 0
                            && subjRef.TryGetValue(p.Counterparty, out var cd) && cd.TryGetValue(c.Name, out var cv)
                    ? cv
                    : string.Empty;
                row[CharacteristicKey.ColumnKey(c.Category, c.Name)] = value;
            }

            // «Отправитель» — субъект из приходной фазы, «Получатель» — из расходной (ключ в
            // служебном поле фазы, см. DealParty); свойства — из справочника субъектов.
            string PartyValue(int phase, int fieldId, string name)
                => fieldId > 0 && phaseValues.TryGetValue((phase, fieldId), out var key)
                   && int.TryParse(key, out var sid) && subjRef.TryGetValue(sid, out var pd)
                   && pd.TryGetValue(name, out var pv)
                    ? pv
                    : string.Empty;

            foreach (var c in senderChars)
            {
                row[CharacteristicKey.ColumnKey(c.Category, c.Name)] = PartyValue(incomePhase, senderFieldId, c.Name);
            }

            foreach (var c in receiverChars)
            {
                row[CharacteristicKey.ColumnKey(c.Category, c.Name)] = PartyValue(expensePhase, receiverFieldId, c.Name);
            }

            // «Фаза (приход)» — по приходной фазе и приходным полям; «Фаза (расход)» — по расходной.
            foreach (var c in phaseIncomeChars)
            {
                row[CharacteristicKey.ColumnKey(c.Category, c.Name)] =
                    phaseFieldId.TryGetValue(c.Name, out var fid)
                    && phaseValues.TryGetValue((incomePhase, fid), out var v) ? v : string.Empty;
            }

            foreach (var c in phaseExpenseChars)
            {
                row[CharacteristicKey.ColumnKey(c.Category, c.Name)] =
                    phaseExpenseFieldId.TryGetValue(c.Name, out var fid)
                    && phaseValues.TryGetValue((expensePhase, fid), out var v) ? v : string.Empty;
            }

            foreach (var c in opChars)
            {
                // «Действие» берётся не из значений, а по связи с блоком (см. opAction выше).
                row[c.Name] = AL.Data.OperationAction.IsAction(c.Name)
                    ? (opAction.TryGetValue(opId, out var act) ? act : AL.Data.OperationAction.Undefined)
                    : opFieldId.TryGetValue(c.Name, out var fid) && opValues.TryGetValue((opId, fid), out var v)
                        ? v
                        : string.Empty;
            }

            foreach (var plan in depPlans)
            {
                row[CharacteristicKey.ColumnKey(plan.Char.Category, plan.Char.Name)] =
                    ResolveDep(plan, p, incomePhase, expensePhase);
            }
        }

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
                row[CharacteristicKey.ColumnKey(c.Category, c.Name)] =
                    CharacteristicKey.PeriodLabel(c.Name, moment);
            }
        }

        // 5. Ряды-движения (до конечной даты периода — дальше отчёту не нужно).
        foreach (var kv in prihod)
        {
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
            row["__cost"] = p.Cost;
            row["__costUnknown"] = p.CostUnknown ? 1 : 0;
            row["__work"] = p.Work;
            // Приход: приходная фаза объекта; расходная фаза — той же операции.
            Fill(row, p, p.Phase, opExpensePhase.GetValueOrDefault(p.Op), p.Op);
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
            row["__cost"] = p.Cost;
            row["__costUnknown"] = p.CostUnknown ? 1 : 0;
            row["__work"] = p.Work;
            // Расход: расходная фаза (израсходовала объект) и приходная фаза той же операции.
            Fill(row, p, opIncomePhase.GetValueOrDefault(rop), rph, rop);
            table.Rows.Add(row);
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
        bool Reserved = false);


    /// <summary>Значения указанных столбцов справочника по ID записи.</summary>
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
                if (r["ID"] is null or DBNull)
                {
                    continue;
                }

                var id = Convert.ToInt32(r["ID"]);
                var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                foreach (var c in cols)
                {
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

    /// <summary>Число, запись справочника и числа объекта — для склейки и расчётов.</summary>
    private static (int ObjRef, int Qty, double Mass, decimal Sum) ReadObjectNumbers(
        OleDbConnection conn, OleDbTransaction tx, int objectId)
    {
        using var cmd = new OleDbCommand(
            "SELECT [Объект], [Количество], [Масса], [Сумма] FROM [Объекты] WHERE [ID] = ?", conn, tx);
        cmd.Parameters.Add("?", OleDbType.Integer).Value = objectId;
        using var r = cmd.ExecuteReader();
        if (!r.Read())
        {
            return (0, 1, 0d, 0m);
        }

        return (
            r["Объект"] is null or DBNull ? 0 : Convert.ToInt32(r["Объект"]),
            r["Количество"] is null or DBNull ? 1 : Convert.ToInt32(r["Количество"]),
            r["Масса"] is null or DBNull ? 0d : Convert.ToDouble(r["Масса"]),
            r["Сумма"] is null or DBNull ? 0m : Convert.ToDecimal(r["Сумма"]));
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
