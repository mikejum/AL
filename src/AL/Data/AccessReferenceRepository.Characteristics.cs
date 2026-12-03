using System.Data;

namespace AL.Data;

/// <summary>Приёмник значений свойств: строка таблицы «Остатков и оборотов» либо словарь узла «Трассировки».</summary>
internal sealed class CharacteristicSink
{
    private readonly Action<string, object> _put;

    public CharacteristicSink(Action<string, object> put) => _put = put;

    public object this[string key]
    {
        set => _put(key, value);
    }

    public static CharacteristicSink Of(DataRow row) => new((k, v) => row[k] = v);
}

public sealed partial class AccessReferenceRepository
{
    /// <summary>
    /// ЗНАЧЕНИЯ СВОЙСТВ ОБЪЕКТОВ – ОБЩИЙ КУСОК «ОСТАТКОВ И ОБОРОТОВ» И «ТРАССИРОВКИ» (решение пользователя, 13.10.2026: отчёты
    /// живут бок о бок, общий только расчёт значения свойства). Код перенесён из GetBalanceData без изменений: разбор категорий,
    /// пути зависимых справочников, загрузка справочников, значений фаз и операций, резерва; результат – Fill: значения всех
    /// свойств движения (объект, его приходная и расходная фаза, операция движения) в приёмник, ключ –
    /// CharacteristicKey.ColumnKey. objectIds – объекты (связи с субъектами), movementPhases и movementOps – фазы и операции
    /// движений (их значения читаются), reserveKeys – вторые половины резерва, places – места хранения объектов.
    /// </summary>
    private Action<CharacteristicSink, PrihodInfo, int, int, int, int, bool> CharacteristicFiller(OleDbConnection conn,
        IReadOnlyList<CharacteristicKey> chars, IReadOnlyCollection<int> objectIds, IReadOnlyCollection<int> movementPhases,
        IReadOnlyCollection<int> movementOps, IReadOnlyDictionary<int, int> reserveKeys, IReadOnlyDictionary<int, string> places)
    {
        // «ОПЕРАЦИИ (ВЫБЫТИЕ)» (решение пользователя, 26.10.2026): те же свойства операции, но у операции, израсходовавшей объект.
        // Считает тот же кусок – под категорией «Операция» и операцией выбытия вместо операции движения; ключи переводятся обратно.
        var departure = chars.Where(c => CharacteristicKey.IsDepartureOp(c.Category)).ToList();
        if (departure.Count == 0)
        {
            return CharacteristicFillerCore(conn, chars, objectIds, movementPhases, movementOps, reserveKeys, places);
        }

        var departureOps = DepartureOpsOf(conn, objectIds);
        var outer = CharacteristicFillerCore(conn, chars.Except(departure).ToList(), objectIds, movementPhases, movementOps,
            reserveKeys, places);
        var inner = CharacteristicFillerCore(conn,
            departure.Select(c => c with { Category = CharacteristicKey.DepartureBase(c.Category) }).ToList(),
            objectIds, Array.Empty<int>(), departureOps.Values.Distinct().ToList(), reserveKeys, places);
        var keys = new Dictionary<string, string>(StringComparer.Ordinal);   // ключ свойства операции → ключ свойства выбытия
        foreach (var c in departure)
        {
            keys.TryAdd(CharacteristicKey.ColumnKey(CharacteristicKey.DepartureBase(c.Category), c.Name),
                CharacteristicKey.ColumnKey(c.Category, c.Name));
        }

        return (row, p, incomePhase, expensePhase, opId, objectId, expense) =>
        {
            outer(row, p, incomePhase, expensePhase, opId, objectId, expense);
            if (departureOps.TryGetValue(objectId, out var departureOp))
            {
                inner(new CharacteristicSink((k, v) =>
                {
                    if (keys.TryGetValue(k, out var key))
                    {
                        row[key] = v;
                    }
                }), p, 0, 0, departureOp, objectId, true);   // «№» – по расходной стороне (у передачи – «Передать»)
            }
            else
            {
                foreach (var key in keys.Values)
                {
                    row[key] = string.Empty;   // не выбыл
                }
            }
        };
    }

    /// <summary>Операция, израсходовавшая объект (расходная фаза с ним), – по объектам; не выбывшего нет.</summary>
    private static Dictionary<int, int> DepartureOpsOf(OleDbConnection conn, IReadOnlyCollection<int> objectIds)
    {
        var wanted = objectIds as ISet<int> ?? objectIds.ToHashSet();
        var result = new Dictionary<int, int>();
        using var cmd = new OleDbCommand(
            "SELECT g.[Объект], f.[Операция] FROM [Группы] AS g INNER JOIN [Фаза] AS f ON g.[Фаза] = f.[ID] WHERE f.[Расход] = True", conn);
        using var r = cmd.ExecuteReader();
        while (r.Read())
        {
            if (r[0] is not (null or DBNull) && r[1] is not (null or DBNull) && wanted.Contains(Convert.ToInt32(r[0])))
            {
                result.TryAdd(Convert.ToInt32(r[0]), Convert.ToInt32(r[1]));
            }
        }

        return result;
    }

    private Action<CharacteristicSink, PrihodInfo, int, int, int, int, bool> CharacteristicFillerCore(OleDbConnection conn,
        IReadOnlyList<CharacteristicKey> chars, IReadOnlyCollection<int> objectIds, IReadOnlyCollection<int> movementPhases,
        IReadOnlyCollection<int> movementOps, IReadOnlyDictionary<int, int> reserveKeys, IReadOnlyDictionary<int, string> places)
    {
        var storageColumn = StorageColumn;
        var mainPlace = MainStorageName;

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
        // «Потребитель» – по ключу из поля «Потребители» расходной фазы (05.10.2026; см. DealParty.Consumers).
        var consumerChars = chars.Where(c => c.Category == CharacteristicKey.ConsumerCategory).ToList();
        // «Связанный» – по субъекту, связанному с объектом (ссылочное поле, 10.10.2026; см. SubjectLink).
        var linkedChars = chars.Where(c => CharacteristicKey.IsLinkedCategory(c.Category)).ToList();
        // «Орудие», «Предмет» – объект операции трудового воздействия (14.10.2026; см. LaborOperationsOf).
        var toolChars = chars.Where(c => c.Category == CharacteristicKey.ToolCategory).ToList();
        var targetChars = chars.Where(c => c.Category == CharacteristicKey.TargetCategory).ToList();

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
                or CharacteristicKey.SenderCategory or CharacteristicKey.ReceiverCategory
                or CharacteristicKey.ConsumerCategory or CharacteristicKey.ToolCategory or CharacteristicKey.TargetCategory)
            && !CharacteristicKey.IsLinkedCategory(c.Category)
            && !c.Category.StartsWith("Фаза (", StringComparison.Ordinal)).ToList();

        var links = depChars.Count > 0
            ? GetExtraReferences()
            : (IReadOnlyList<ExtraReference>)Array.Empty<ExtraReference>();

        // Путь связи — как в настройке отчёта (BalanceReportSetupViewModel.PathOf): «Объект: Название».
        static string DepHead(string ownerTable) => ownerTable switch
        {
            "Справочник субъектов" => "Субъект",
            "Справочник объектов" => "Объект",
            ObjectStorage.Table => "Объект",   // зависимая ветвь «Места хранения» (11.10.2026)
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

        // «Рз» ПО ВИДУ ОСНОВАНИЯ (решение пользователя, 02.10.2026): обязательством либо необязательством –
        // основание сам объект либо его вторая половина. Не нашлось (висячая ссылка) – «Зарезервировано».
        var reserveWords = new Dictionary<int, string>();
        if (reserveKeys.Count > 0)
        {
            HashSet<int> Grounds(bool obligation)
            {
                var set = new HashSet<int>();
                using var gc = new OleDbCommand(ObjectReserve.GroundIdsSql(obligation), conn);
                using var gr = gc.ExecuteReader();
                while (gr.Read())
                {
                    set.Add(Convert.ToInt32(gr[0]));
                }

                return set;
            }

            var obligations = Grounds(true);
            var nonObligations = Grounds(false);
            foreach (var (id, key) in reserveKeys)
            {
                reserveWords[id] = obligations.Contains(id) || obligations.Contains(key) ? ObjectReserve.ObligationWord
                    : nonObligations.Contains(id) || nonObligations.Contains(key) ? ObjectReserve.NonObligationWord
                    : ObjectReserve.HeldWord;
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
            .Concat(consumerChars.Select(c => c.Name))
            .Concat(linkedChars.Select(c => c.Name))
            .Concat(toolChars.Concat(targetChars).Select(c => c.Name))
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
        IReadOnlyDictionary<int, string>? linkedSubjectNames = null;
        string LinkedSubjectName(int id) => (linkedSubjectNames ??= GetSubjectNameMap()).GetValueOrDefault(id, string.Empty);
        var subjectLinks = GetLinkColumnNames(SubjectSide.Table);
        foreach (var values in subjRef.Values)
            foreach (var name in subjectLinks.Where(values.ContainsKey))
                values[name] = int.TryParse(values[name], out var id) ? LinkedSubjectName(id) : string.Empty;

        // «СТАТЬЯ БАЛАНСА» – ПОЛЕ «СТАТЬЯ» ОБЪЕКТА (решение пользователя, 16.10.2026; прежде вычислялась здесь): читается раз, лениво.
        Dictionary<int, int>? articles = null;
        // «ОПЕРАТОРЫ» (регистрация, 24.10.2026) – логин записавшего объект: читается раз, лениво.
        Dictionary<int, string>? operators = null;

        // ВЕТВИ ГРУПП «Свои», «Чужие», «Работники» (30.09.2026) — столбцов с такими именами нет:
        // значение ветви — имя субъекта, если он в этой группе, у прочих пусто. Так уровень
        // «Работники» раскладывает обороты по работникам, а остальное собирает в «(не задано)».
        var groupNames = subjChars.Concat(contraChars).Concat(senderChars).Concat(receiverChars).Concat(consumerChars).Concat(linkedChars).Concat(toolChars).Concat(targetChars)
            .Select(c => c.Name)
            .Where(n => SubjectSide.GroupOf(n) >= 0 || string.Equals(n, SubjectSide.KindTitle, StringComparison.OrdinalIgnoreCase))   // и «Типаж» (19.10.2026)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        if (groupNames.Count > 0)
        {
            AddSubjectGroupValues(conn, subjRef, groupNames);
        }

        var phaseValues = new Dictionary<(int Phase, int Field), string>();
        var opValues = new Dictionary<(int Op, int Field), string>();
        // Имена полей фаз уникальны в пределах стороны, но одно имя может быть и в приходе, и в
        // расходе — поэтому карты полей РАЗДЕЛЬНЫЕ (id прихода и id расхода различаются).
        var phaseFieldId = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);         // приход
        var phaseExpenseFieldId = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);  // расход
        var opFieldId = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);

        // Стороны сделки читаются из тех же «Значений фазы» — по ID служебных полей.
        var partyDeps = depPlans.Any(p => p.Party is CharacteristicKey.SenderCategory or CharacteristicKey.ReceiverCategory
            or CharacteristicKey.ConsumerCategory);
        var (senderFieldId, receiverFieldId) = senderChars.Count > 0 || receiverChars.Count > 0 || partyDeps
            ? GetDealPartyFieldIds()
            : (0, 0);
        var consumerFieldId = consumerChars.Count > 0 || depPlans.Any(p => p.Party == CharacteristicKey.ConsumerCategory)
            ? GetConsumerFieldId()
            : 0;

        if (phaseIncomeChars.Count > 0 || phaseExpenseChars.Count > 0
            || senderChars.Count > 0 || receiverChars.Count > 0 || consumerChars.Count > 0 || partyDeps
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

            // Нужны значения ОБЕИХ сторон движений – их фазы передаёт вызывающий (movementPhases).
            var phaseIds = new HashSet<int>(movementPhases.Where(x => x > 0));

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
        // «№» (12.10.2026) – номер операции тем же запросом: значение выводится из него и стороны движения (см. Fill).
        var opAction = new Dictionary<int, string>();
        var opNumber = new Dictionary<int, int>();
        var opKind = new Dictionary<int, (int Creation, int Initiator)>();   // «Кем выполнено» (15.10.2026)
        var opTransform = new Dictionary<(int Operation, int Object, bool Expense), string>();   // «Преобразование» (18.10.2026)
        if (opChars.Any(c => AL.Data.OperationAction.IsService(c.Name)))
        {
            var opIdSet = new HashSet<int>(movementOps.Where(x => x > 0));

            if (opIdSet.Count > 0)
            {
                using var cmd = new OleDbCommand(
                    "SELECT op.[ID] AS O, b.[Действие] AS D, op.[Номер операции] AS N, op.[Создание] AS C, op.[Инициатор] AS I FROM ([Операции] AS op "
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
                    opNumber[Convert.ToInt32(r["O"])] = r["N"] is null or DBNull ? 0 : Convert.ToInt32(r["N"]);
                    opKind[Convert.ToInt32(r["O"])] = (r["C"] is null or DBNull ? 0 : Convert.ToInt32(r["C"]),
                        r["I"] is null or DBNull ? 0 : Convert.ToInt32(r["I"]));
                }
            }

            // «Преобразование» (18.10.2026): число исходных (расходные фазы) и итоговых (приходные) объектов операции.
            if (opIdSet.Count > 0 && opChars.Any(c => AL.Data.OperationTransform.IsTransform(c.Name)))
            {
                opTransform = ReadMaterialTransformations(conn, opIdSet, opNumber);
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
            var opIdSet = new HashSet<int>(movementOps.Where(x => x > 0));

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

        // СВЯЗАННЫЙ СУБЪЕКТ ОБЪЕКТА ПО ССЫЛОЧНОМУ ПОЛЮ (10.10.2026): поле – из категории «Связанный (поле)»; связи всех объектов
        // отчёта читаются разом при первом обращении. 0 – связи нет.
        IReadOnlyDictionary<int, IReadOnlyDictionary<string, int>>? linkedOf = null;
        int LinkedSubject(int objectId, string? category)
        {
            linkedOf ??= GetSubjectLinks(objectIds.ToList());
            return CharacteristicKey.LinkFieldOf(category) is { } field && linkedOf.TryGetValue(objectId, out var map)
                   && map.TryGetValue(field, out var subject) ? subject : 0;
        }

        // ОРУДИЕ И ПРЕДМЕТ – ПАРТНЁР ПО ТРУДОВОЙ СВЯЗИ (решения пользователя, 19.10.2026; прежде, с 14.10.2026, – сам объект движения
        // воздействия): у версии, созданной актом «Начислить труд» (34), предметом – «Орудие» – орудия того же акта, орудием – «Предмет» –
        // его предметы; вторая ветвь пуста, без трудовой связи – обе. Партнёров несколько – отдельными значениями
        // (CharacteristicKey.JoinValues): отчёт делает по строке на партнёра, условие выполнено, если подходит любой.
        var laborParty = toolChars.Count > 0 || targetChars.Count > 0
                         || depPlans.Any(p => p.Party is CharacteristicKey.ToolCategory or CharacteristicKey.TargetCategory);
        var laborPartners = new Dictionary<int, (bool IsTool, List<int> Refs)>();
        var personOf = laborParty
            ? LoadRefValues(conn, "Справочник объектов", new[] { ObjectTraits.SubjectLink })
            : new Dictionary<int, Dictionary<string, string>>();
        if (laborParty)
        {
            var acts = LaborActsOf(conn, objectIds);
            var partnerIds = acts.SelectMany(a => a.Tools.Concat(a.Targets)).Select(s => s.In).Distinct().ToList();
            var refOfObject = new Dictionary<int, int>();
            foreach (var chunk in partnerIds.Chunk(500))
            {
                using var cmd = new OleDbCommand($"SELECT [ID], [Объект] FROM [Объекты] WHERE [ID] IN ({string.Join(",", chunk)})", conn);
                using var r = cmd.ExecuteReader();
                while (r.Read())
                {
                    if (r[1] is not (null or DBNull))
                    {
                        refOfObject[Convert.ToInt32(r[0])] = Convert.ToInt32(r[1]);
                    }
                }
            }

            List<int> RefsOf(IEnumerable<LaborSide> sides)
                => sides.Select(s => refOfObject.TryGetValue(s.In, out var rf) ? rf : 0).Where(rf => rf != 0).ToList();

            foreach (var act in acts)
            {
                foreach (var t in act.Targets)
                {
                    laborPartners[t.In] = (false, RefsOf(act.Tools));
                }

                foreach (var t in act.Tools)
                {
                    laborPartners[t.In] = (true, RefsOf(act.Targets));
                }
            }
        }

        // Партнёры объекта в нужной ветви: «Орудие» (tool) – у предмета, «Предмет» – у орудия.
        IReadOnlyList<int> PartnersOf(int objectId, bool tool)
            => laborPartners.TryGetValue(objectId, out var lp) && lp.IsTool != tool ? lp.Refs : Array.Empty<int>();

        int PersonOf(int objRef)
            => personOf.TryGetValue(objRef, out var pd) && pd.TryGetValue(ObjectTraits.SubjectLink, out var ps)
               && int.TryParse(ps, out var sid) ? sid : 0;

        // Значение поля партнёра: «Название» – объект (и человек, и вещь); человек – поле его субъекта (и ветви групп), вещь – «Вещи» и
        // «Имя» – название.
        string PartnerValue(int partnerRef, string field)
        {
            if (string.Equals(field, "Название", StringComparison.Ordinal))
            {
                return CatalogNames().TryGetValue(partnerRef, out var name) ? name : string.Empty;
            }

            var person = PersonOf(partnerRef);
            if (person != 0)
            {
                return subjRef.TryGetValue(person, out var sd) && sd.TryGetValue(field, out var sv) ? sv : string.Empty;
            }

            // «Типаж» вещи – «Вещи» (19.10.2026).
            if (string.Equals(field, SubjectSide.KindTitle, StringComparison.Ordinal))
            {
                return CatalogNames().ContainsKey(partnerRef) ? SubjectSide.ThingsTitle : string.Empty;
            }

            return string.Equals(field, SubjectSide.ThingsTitle, StringComparison.Ordinal)
                   || string.Equals(field, "Имя", StringComparison.Ordinal)
                ? (CatalogNames().TryGetValue(partnerRef, out var thing) ? thing : string.Empty)
                : string.Empty;
        }

        string LaborValue(int objectId, bool tool, string field)
            => CharacteristicKey.JoinValues(PartnersOf(objectId, tool).Select(rf => PartnerValue(rf, field)));

        // Ссылочные поля корня «Объектов» и названия справочника (ключ → название) – для уровня «Объект: поле».
        HashSet<string>? rootLinkFields = null;
        HashSet<string> RootLinkFields()
            => rootLinkFields ??= new HashSet<string>(GetObjectLinkFields(), StringComparer.OrdinalIgnoreCase);
        Dictionary<int, string>? catalogNames = null;
        Dictionary<int, string> CatalogNames()
        {
            if (catalogNames is null)
            {
                catalogNames = new Dictionary<int, string>();
                using var cmd = new OleDbCommand("SELECT [ID], [Название] FROM [Справочник объектов]", conn);
                using var r = cmd.ExecuteReader();
                while (r.Read())
                {
                    catalogNames[Convert.ToInt32(r[0])] = r[1]?.ToString()?.Trim() ?? string.Empty;
                }
            }

            return catalogNames;
        }

        string ResolveDep(
            (CharacteristicKey Char, List<ExtraReference> Chain, string BaseTable, string BaseField, string? Party) plan,
            PrihodInfo p, int incomePhase, int expensePhase, int opId, int objectId, int laborPartner = 0)
        {
            string cur;
            switch (plan.BaseTable)
            {
                case "Справочник объектов":
                    cur = objRef.TryGetValue(p.ObjRef, out var od) && od.TryGetValue(plan.BaseField, out var ov) ? ov : string.Empty;
                    break;
                case ObjectStorage.Table:
                    cur = places.TryGetValue(objectId, out var placeValue) ? placeValue : string.Empty;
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
                        CharacteristicKey.ConsumerCategory => PartySubject(expensePhase, consumerFieldId),
                        CharacteristicKey.ToolCategory or CharacteristicKey.TargetCategory
                            => PersonOf(laborPartner),   // партнёр по трудовой связи (19.10.2026), см. Fill
                        _ when CharacteristicKey.LinkFieldOf(plan.Party) is not null => LinkedSubject(objectId, plan.Party),
                        _ => p.SubjRef
                    };
                    cur = who != 0 && subjRef.TryGetValue(who, out var sd) && sd.TryGetValue(plan.BaseField, out var sv) ? sv : string.Empty;
                    break;
                // ФАЗА И ОПЕРАЦИЯ – ИЗ ОБСТАНОВКИ ДВИЖЕНИЯ, КАК У ПРЯМЫХ СВОЙСТВ (ошибка, 13.10.2026, тест 247): сторона фазы – по
                // самому полю (поле прихода либо расхода). Прежде поле искалось только среди полей прихода, фаза и операция брались
                // создавшие объект – путь от поля расходной фазы не разрешался никогда, на строке расхода – не та фаза и операция.
                case "Поля фазы":
                    cur = phaseFieldId.TryGetValue(plan.BaseField, out var pf) && phaseValues.TryGetValue((incomePhase, pf), out var pv) ? pv
                        : phaseExpenseFieldId.TryGetValue(plan.BaseField, out var ef) && phaseValues.TryGetValue((expensePhase, ef), out var ev) ? ev
                        : string.Empty;
                    break;
                case "Поля операции":
                    cur = opFieldId.TryGetValue(plan.BaseField, out var of) && opValues.TryGetValue((opId, of), out var opv) ? opv : string.Empty;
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
                    var fv = rowd.TryGetValue(plan.Char.Name, out var found) ? found : string.Empty;
                    // Ссылка хранит ключ; в отчёте показываем имя связанного субъекта.
                    if (GetLinkColumnNames(link.TableName).Contains(plan.Char.Name))
                    {
                        return int.TryParse(fv, out var linkedSubject) ? LinkedSubjectName(linkedSubject) : string.Empty;
                    }

                    return fv;
                }
            }

            return string.Empty;
        }

        // incomePhase/expensePhase/opId — контекст ДВИЖЕНИЯ: у прихода это приходная фаза объекта
        // и расходная фаза той же операции; у расхода — расходная фаза (израсходовавшая объект) и
        // приходная фаза той же расходующей операции. opId — операция движения (создатель/расходчик).
        void Fill(CharacteristicSink row, PrihodInfo p, int incomePhase, int expensePhase, int opId, int objectId, bool expense)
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
                    row[c.Name] = ObjectKind.Of(p.Planned, p.Counterparty, p.Qty, p.Mass, p.Sum,
                        ReportOwnOnly.Any(m => p.Own(m) < 0d));
                    continue;
                }

                // «СТАТЬЯ БАЛАНСА» – поле «Статья» самого объекта (решение пользователя, 16.10.2026; см. ObjectArticle).
                if (ObjectUsage.IsField(c.Name))
                {
                    articles ??= ReadArticles(conn, objectIds);
                    if (!articles.TryGetValue(objectId, out var ac))
                    {
                        ac = articles[objectId] = ReadArticles(conn, new[] { objectId }).GetValueOrDefault(objectId);
                    }

                    row[c.Name] = ObjectArticle.WordOf(ac);
                    continue;
                }

                // «ОПЕРАТОРЫ» – кто записал объект (24.10.2026); без оператора – пусто.
                if (Operators.IsField(c.Name))
                {
                    operators ??= ReadObjectOperators(conn, objectIds);
                    if (!operators.TryGetValue(objectId, out _))
                    {
                        // вне отобранных объектов – дочитать; без оператора – пусто (чтобы не читать снова)
                        operators[objectId] = ReadObjectOperators(conn, new[] { objectId }).GetValueOrDefault(objectId) ?? string.Empty;
                    }

                    row[c.Name] = operators.GetValueOrDefault(objectId) ?? string.Empty;
                    continue;
                }

                // «МЕСТО ХРАНЕНИЯ» – поле самого объекта (11.10.2026); пусто – основное место.
                if (string.Equals(c.Name, storageColumn, StringComparison.OrdinalIgnoreCase) && c.Category == "Объект")
                {
                    row[c.Name] = places.TryGetValue(objectId, out var pl) && pl.Length > 0 ? pl : mainPlace;
                    continue;
                }

                // ССЫЛКА НА СУБЪЕКТА В «ОБЪЕКТАХ» – СВЯЗАННЫЙ ОБЪЕКТ (решение пользователя, 12.10.2026): название самого объекта, если
                // у него есть связь по этому полю («Кабачок»), иначе пусто; связанный субъект и его свойства – «Отношения → Связанные
                // (поле)». Связь лежит не в столбце справочника, а в «Связях с субъектами» – прежде уровень читал пустой столбец, и всё
                // уходило в «(н/з)».
                // Ссылочные поля отчёта содержат имена субъектов (02.12.2026).
                if (c.Category == "Объект" && RootLinkFields().Contains(c.Name))
                {
                    linkedOf ??= GetSubjectLinks(objectIds.ToList());
                    row[c.Name] = linkedOf.TryGetValue(objectId, out var lm) && lm.TryGetValue(c.Name, out var ls) && ls != 0
                        ? LinkedSubjectName(ls)
                        : string.Empty;
                    continue;
                }

                // «Рз» — ТОЖЕ СВОЙСТВО САМОГО ДВИЖЕНИЯ (решение пользователя, 12.09.2026):
                // отложен объект под основание или свободен (см. ObjectReserve).
                if (ObjectReserve.IsField(c.Name))
                {
                    row[c.Name] = !p.Reserved ? ObjectReserve.FreeWord
                        : reserveWords.TryGetValue(objectId, out var rw) ? rw : ObjectReserve.HeldWord;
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

            foreach (var c in consumerChars)
            {
                row[CharacteristicKey.ColumnKey(c.Category, c.Name)] = PartyValue(expensePhase, consumerFieldId, c.Name);
            }

            // «Орудие», «Предмет» – партнёры по трудовой связи (19.10.2026).
            foreach (var c in toolChars)
            {
                row[CharacteristicKey.ColumnKey(c.Category, c.Name)] = LaborValue(objectId, tool: true, c.Name);
            }

            foreach (var c in targetChars)
            {
                row[CharacteristicKey.ColumnKey(c.Category, c.Name)] = LaborValue(objectId, tool: false, c.Name);
            }

            // «Связанный» – поля субъекта, связанного с объектом (10.10.2026).
            foreach (var c in linkedChars)
            {
                var linked = LinkedSubject(objectId, c.Category);
                row[CharacteristicKey.ColumnKey(c.Category, c.Name)] =
                    linked != 0 && subjRef.TryGetValue(linked, out var ld) && ld.TryGetValue(c.Name, out var lv) ? lv : string.Empty;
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
                row[c.Name] = AL.Data.OperationNumber.IsNumber(c.Name)
                    ? AL.Data.OperationNumber.NameOf(opNumber.GetValueOrDefault(opId), expense)   // «№»: у передачи – по стороне движения
                    : AL.Data.OperationKind.IsKind(c.Name)
                    ? (opKind.TryGetValue(opId, out var kind) ? AL.Data.OperationKind.NameOf(kind.Creation, kind.Initiator, p.SubjRef) : string.Empty)
                    : AL.Data.OperationTransform.IsTransform(c.Name)
                    ? opTransform.GetValueOrDefault((opId, objectId, expense), string.Empty)
                    : AL.Data.OperationAction.IsAction(c.Name)
                    ? (opAction.TryGetValue(opId, out var act) ? act : AL.Data.OperationAction.Undefined)
                    : opFieldId.TryGetValue(c.Name, out var fid) && opValues.TryGetValue((opId, fid), out var v)
                        ? v
                        : string.Empty;
            }

            foreach (var plan in depPlans)
            {
                row[CharacteristicKey.ColumnKey(plan.Char.Category, plan.Char.Name)] =
                    plan.Party is CharacteristicKey.ToolCategory or CharacteristicKey.TargetCategory
                        ? CharacteristicKey.JoinValues(PartnersOf(objectId, plan.Party == CharacteristicKey.ToolCategory)
                            .Select(rf => ResolveDep(plan, p, incomePhase, expensePhase, opId, objectId, rf)))
                        : ResolveDep(plan, p, incomePhase, expensePhase, opId, objectId);
            }
        }

        return Fill;
    }
}
