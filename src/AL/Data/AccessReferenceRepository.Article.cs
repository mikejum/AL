using System.Data.OleDb;

namespace AL.Data;

/// <summary>
/// ПОЛЕ «СТАТЬЯ» НАЗВАНИЯ (решения пользователя, 16–17.10.2026; правило – <see cref="ObjectArticle"/>). Столбец «Справочника объектов»
/// (16.10.2026 по ошибке был в «Объектах»). Пишется ОБЩИМ ШАГОМ ФИКСАЦИИ ТРАНЗАКЦИИ (<see cref="ResolveArticlesTx"/> в CommitTx): по
/// операциям, создавшим объекты транзакции, в порядке ключей – статью получает НАЗВАНИЕ объекта. Чтения – пачками (новые объекты,
/// операции с их фазами, исходные, записи справочника).
/// </summary>
public sealed partial class AccessReferenceRepository
{
    /// <inheritdoc />
    public IReadOnlyDictionary<int, int> GetArticles(IReadOnlyCollection<int> objectIds)
    {
        if (objectIds.Count == 0)
        {
            return new Dictionary<int, int>();
        }

        using var conn = OpenConnection();
        return ReadArticles(conn, objectIds);
    }

    /// <inheritdoc />
    public IReadOnlyDictionary<int, int> GetNameArticles()
    {
        var result = new Dictionary<int, int>();
        using var conn = OpenConnection();
        using var cmd = new OleDbCommand($"SELECT [ID], {Q(ObjectArticle.Column)} FROM {Q(ObjectArticle.Table)}", conn);
        using var r = cmd.ExecuteReader();
        while (r.Read())
        {
            result[Convert.ToInt32(r[0])] = ObjectArticle.CodeOf(r[1]);
        }

        return result;
    }

    /// <inheritdoc />
    public void SetNameArticle(int nameId, int code)
    {
        if (!ObjectArticle.Editable.Contains(code))
        {
            throw new InvalidOperationException("Эту статью выбрать нельзя: её задают формат, группа субъекта и плановость.");
        }

        using var conn = OpenConnection();
        using (var check = new OleDbCommand($"SELECT {Q(ObjectTraits.Format)} FROM {Q(ObjectArticle.Table)} WHERE [ID] = {nameId}", conn))
        {
            var format = check.ExecuteScalar() is { } v and not DBNull ? Convert.ToInt32(v) : 0;
            if (ObjectTraits.IsSubject(format) || format == ObjectTraits.AbstractFormat || format == Measures.Sum.Format)
            {
                throw new InvalidOperationException("Для людей, абстрактных и денежных объектов статью задаёт формат – выбрать её нельзя.");
            }
        }

        using var cmd = new OleDbCommand(
            $"UPDATE {Q(ObjectArticle.Table)} SET {Q(ObjectArticle.Column)} = {code} WHERE [ID] = {nameId}", conn);
        cmd.ExecuteNonQuery();
    }

    /// <summary>Статьи объектов: плановый – «Нельзя использовать», иначе – статья названия (нет поля или пусто – «Запасы»).</summary>
    private static Dictionary<int, int> ReadArticles(OleDbConnection conn, IEnumerable<int> ids)
    {
        var result = new Dictionary<int, int>();
        foreach (var chunk in ids.Distinct().Chunk(500))
        {
            using var cmd = new OleDbCommand(
                $"SELECT o.[ID], o.[Плановый], so.{Q(ObjectArticle.Column)} FROM [Объекты] AS o "
                + $"LEFT JOIN {Q(ObjectArticle.Table)} AS so ON o.[Объект] = so.[ID] WHERE o.[ID] IN ({string.Join(",", chunk)})", conn);
            using var r = cmd.ExecuteReader();
            while (r.Read())
            {
                var planned = r[1] is not (null or DBNull) && Convert.ToBoolean(r[1]);
                result[Convert.ToInt32(r[0])] = ObjectArticle.Effective(planned, ObjectArticle.CodeOf(r[2]));
            }
        }

        return result;
    }

    /// <summary>Отметить событие статьи для названий объектов (продажа, потребление): решится при фиксации транзакции.</summary>
    private static void NoteArticle(OleDbTransaction tx, IEnumerable<int> objectIds, int code)
    {
        var memory = MemoryOf(tx);
        foreach (var id in objectIds.Where(id => id > 0))
        {
            memory.ArticleEvents.Add((id, code));
        }
    }

    /// <summary>Рубеж объектов транзакции для статей (наибольший ключ «Объектов» при открытии).</summary>
    private static void RememberArticleBaseline(OleDbConnection conn, OleDbTransaction tx)
    {
        MemoryOf(tx).ArticleBaseline = ObjectBaselineOf(conn, tx);
    }

    /// <summary>Сведения объекта для правила статьи.</summary>
    private sealed record ArticleRow(int Id, int Ref, bool Planned, int Reserve, double Spent, double Consumed, int Contra, bool Negative);

    /// <summary>Сделки: полученное – поступление, статьи отданного не наследует (номера операций, как у мест хранения).</summary>
    private static readonly HashSet<int> ArticleArrivalOperations = new() { 1, 10, 11 };

    /// <summary>
    /// РЕШИТЬ СТАТЬИ НАЗВАНИЙ ОБЪЕКТОВ ТРАНЗАКЦИИ (см. описание класса и ObjectArticle). У нового объекта, по порядку:
    /// 1) неизменные – объект-субъект (свой – «Потребители», работник – «Работники»), абстрактный – статья названия; плановый статью
    ///    названия не трогает (его «Нельзя использовать» – только показ), кроме обязательства отдать «чужому» или работнику в сделке –
    ///    «Товары»; денежный – «Денежные средства» (оба – 22.10.2026);
    /// 2) события – статья названия: зарезервирован, а исходный – нет: необязательством – «Орудия труда», обязательством перед «чужим»
    ///    или работником – «Товары» (перед своим – прежняя, 22.10.2026);
    ///    «Начислить труд» (34, и прежнее «Отработать» 15): выросло Ов – «Орудия труда» (предметы акта – одни люди: «Орудия
    ///    потребления»), выросло Пв у незарезервированного вне блоков поступления – «Предметы труда», если название не орудие (решения
    ///    пользователя, 16.10.2026, 22.10.2026); акт ПЕРЕНОСА труда статей не ставит; события мест записи (NoteArticle): продано –
    ///    «Товары», потреблено – «Предметы потребления» (22.10.2026);
    /// 3) наследование – только у названия со статьёй «Запасы»: старшая из статей исходных (построчные операции 9, 15, 34 – своей
    ///    строки); поступление («Добавить», сделки, актуализация) и объект без исходных статью названия не меняют.
    /// </summary>
    private void ResolveArticlesTx(OleDbConnection conn, OleDbTransaction tx)
    {
        var memory = MemoryOf(tx);
        if (memory.ArticleBaseline is not int baseline)
        {
            return;
        }

        var columns = $"[ID], [Объект], [Плановый], [Зарезервировано], [{Labor.SpentColumn}], [{Labor.ConsumedColumn}], [Контрагент], "
                      + string.Join(", ", Measures.All.Select(m => $"[{m.Column}]"));
        ArticleRow Read(OleDbDataReader r) => new(
            Convert.ToInt32(r[0]), r[1] is null or DBNull ? 0 : Convert.ToInt32(r[1]),
            r[2] is not (null or DBNull) && Convert.ToBoolean(r[2]), ObjectReserve.KeyOf(r[3]),
            r[4] is null or DBNull ? 0d : Convert.ToDouble(r[4]), r[5] is null or DBNull ? 0d : Convert.ToDouble(r[5]),
            r[6] is null or DBNull ? 0 : Convert.ToInt32(r[6]),
            Measures.All.Select((_, k) => r[7 + k]).Any(v => v is not (null or DBNull) && Convert.ToDouble(v) < 0));

        var rows = new Dictionary<int, ArticleRow>();
        using (var cmd = new OleDbCommand($"SELECT {columns} FROM [Объекты] WHERE [ID] > {baseline}", conn, tx))
        using (var r = cmd.ExecuteReader())
        {
            while (r.Read())
            {
                var row = Read(r);
                rows[row.Id] = row;
            }
        }

        var fresh = rows.Keys.Where(id => !memory.ArticleDecided.ContainsKey(id)).ToHashSet();
        var events = memory.ArticleEvents.ToList();
        memory.ArticleEvents.Clear();
        if (fresh.Count == 0 && events.Count == 0)
        {
            return;
        }

        // Операции, создавшие новые объекты, со всеми строками своих фаз (порядок строк – порядок «Групп»).
        var ops = new List<(int Id, int Number, int Action, List<int> Expense, List<int> Income)>();
        using (var cmd = new OleDbCommand(
                   "SELECT op.[ID], op.[Номер операции], b.[Действие], f.[Расход], g.[Объект] "
                   + "FROM (([Группы] AS g INNER JOIN [Фаза] AS f ON g.[Фаза] = f.[ID]) INNER JOIN [Операции] AS op ON f.[Операция] = op.[ID]) "
                   + "INNER JOIN [Операционные блоки] AS b ON op.[Блок] = b.[ID] "
                   + "WHERE op.[ID] IN (SELECT f2.[Операция] FROM [Группы] AS g2 INNER JOIN [Фаза] AS f2 ON g2.[Фаза] = f2.[ID] "
                   + $"WHERE g2.[Объект] > {baseline} AND f2.[Расход] = False) ORDER BY op.[ID], g.[ID]", conn, tx))
        using (var r = cmd.ExecuteReader())
        {
            while (r.Read())
            {
                var opId = Convert.ToInt32(r[0]);
                if (ops.Count == 0 || ops[^1].Id != opId)
                {
                    ops.Add((opId, r[1] is null or DBNull ? 0 : Convert.ToInt32(r[1]), r[2] is null or DBNull ? 0 : Convert.ToInt32(r[2]),
                        new List<int>(), new List<int>()));
                }

                if (r[4] is null or DBNull)
                {
                    continue;
                }

                var obj = Convert.ToInt32(r[4]);
                var list = r[3] is not (null or DBNull) && Convert.ToBoolean(r[3]) ? ops[^1].Expense : ops[^1].Income;
                if (!list.Contains(obj))
                {
                    list.Add(obj);
                }
            }
        }

        // Исходные прежних транзакций и вторые половины резерва – одной пачкой.
        var extra = ops.SelectMany(o => o.Expense).Concat(rows.Values.Where(x => fresh.Contains(x.Id)).Select(x => x.Reserve))
            .Concat(events.Select(e => e.ObjectId))
            .Where(id => id > 0 && !rows.ContainsKey(id)).Distinct().ToList();
        foreach (var chunk in extra.Chunk(500))
        {
            using var cmd = new OleDbCommand($"SELECT {columns} FROM [Объекты] WHERE [ID] IN ({string.Join(",", chunk)})", conn, tx);
            using var r = cmd.ExecuteReader();
            while (r.Read())
            {
                var row = Read(r);
                rows[row.Id] = row;
            }
        }

        // Статья, формат и субъект названий – новых объектов и их исходных; группа субъекта.
        var refs = rows.Values.Select(x => x.Ref).Where(x => x > 0).Distinct().ToList();
        var names = new Dictionary<int, (int Article, int Format, int Subject)>();
        foreach (var chunk in refs.Chunk(500))
        {
            using var cmd = new OleDbCommand(
                $"SELECT [ID], {Q(ObjectArticle.Column)}, {Q(ObjectTraits.Format)}, {Q(ObjectTraits.SubjectLink)} FROM {Q(ObjectArticle.Table)} "
                + $"WHERE [ID] IN ({string.Join(",", chunk)})", conn, tx);
            using var r = cmd.ExecuteReader();
            while (r.Read())
            {
                names[Convert.ToInt32(r[0])] = (ObjectArticle.CodeOf(r[1]), r[2] is null or DBNull ? 0 : Convert.ToInt32(r[2]),
                    r[3] is null or DBNull ? 0 : Convert.ToInt32(r[3]));
            }
        }

        var subjects = names.Values.Where(t => ObjectTraits.IsSubject(t.Format) && t.Subject > 0).Select(t => t.Subject)
            .Concat(rows.Values.Where(x => x.Contra > 0).Select(x => x.Contra)).Distinct().ToList();   // и контрагенты оснований резерва
        var groups = new Dictionary<int, int>();
        if (subjects.Count > 0)
        {
            using var cmd = new OleDbCommand(
                $"SELECT [ID], {Q(SubjectSide.Column)} FROM {Q(SubjectSide.Table)} WHERE [ID] IN ({string.Join(",", subjects)})", conn, tx);
            using var r = cmd.ExecuteReader();
            while (r.Read())
            {
                groups[Convert.ToInt32(r[0])] = SubjectSide.Clamp(r[1] is null or DBNull ? SubjectSide.OwnTab : Convert.ToInt32(r[1]));
            }
        }

        // Статья названия в ходе решения (события меняют её у всего названия); записываются изменившиеся.
        var article = names.ToDictionary(n => n.Key, n => n.Value.Article);
        int NameArticle(int nameRef) => article.TryGetValue(nameRef, out var a) ? a : ObjectArticle.Stocks;

        int ArticleOfObject(int id) => rows.TryGetValue(id, out var row)
            ? ObjectArticle.Effective(row.Planned, NameArticle(row.Ref))
            : ObjectArticle.Stocks;

        int? Intrinsic(int nameRef)
        {
            var t = names.TryGetValue(nameRef, out var tv) ? tv : (Article: 0, Format: 0, Subject: 0);
            if (ObjectTraits.IsSubject(t.Format))
            {
                return groups.TryGetValue(t.Subject, out var g) && g == SubjectSide.WorkerTab ? ObjectArticle.Workers : ObjectArticle.Consumers;
            }

            return t.Format == ObjectTraits.AbstractFormat ? ObjectArticle.Intangibles
                : t.Format == Measures.Sum.Format ? ObjectArticle.Money   // деньги – особая статья (решение пользователя, 22.10.2026)
                : null;
        }

        void Set(int nameRef, int code)
        {
            if (nameRef > 0)
            {
                article[nameRef] = code;
            }
        }

        bool IsPersonName(int nameRef) => names.TryGetValue(nameRef, out var t) && ObjectTraits.IsSubject(t.Format);

        foreach (var op in ops)
        {
            var rowWise = OperationLabor.IsRowWise(op.Number) && op.Expense.Count == op.Income.Count;
            // Акт «Начислить труд», приложенный к людям, – орудия потребления; к вещам – орудия труда (решение пользователя,
            // 22.10.2026). Перенос труда (обмен, обязательство, потребление, зарплата) статей не ставит.
            var laborAct = rowWise && (op.Number == OperationLabor.Operation || op.Number == 15) && !memory.TransferLaborOps.Contains(op.Id);
            var targets = laborAct
                ? Enumerable.Range(0, op.Income.Count)
                    .Where(j => rows.TryGetValue(op.Income[j], out var a) && rows.TryGetValue(op.Expense[j], out var b)
                                && a.Consumed > b.Consumed + 1e-9)
                    .Select(j => rows[op.Income[j]].Ref).ToList()
                : new List<int>();
            var toolCode = targets.Count > 0 && targets.All(IsPersonName) ? ObjectArticle.ConsumptionTools : ObjectArticle.Tools;
            for (var i = 0; i < op.Income.Count; i++)
            {
                var id = op.Income[i];
                if (!fresh.Contains(id) || memory.ArticleDecided.ContainsKey(id) || !rows.TryGetValue(id, out var x))
                {
                    continue;
                }

                memory.ArticleDecided[id] = 0;
                if (Intrinsic(x.Ref) is int fixedCode)
                {
                    Set(x.Ref, fixedCode);
                    continue;
                }

                if (x.Planned)
                {
                    // ПРОДАЖА БУДУЩИМ МОМЕНТОМ (решение пользователя, 22.10.2026): обязательство отдать «чужому» или работнику в сделке
                    // (не в долг и не возврат взятого) – «Товары». Прочий плановый статью названия не трогает («Нельзя использовать» –
                    // только при показе).
                    if (x.Negative && x.Contra > 0 && AL.Services.OperationVerbs.IsDeal(op.Number) && op.Action is not (13 or OperationAction.Borrow)
                        && groups.TryGetValue(x.Contra, out var contraGroup) && contraGroup != SubjectSide.OwnTab)
                    {
                        Set(x.Ref, ObjectArticle.Goods);
                    }

                    continue;
                }

                var parents = rowWise ? new List<int> { op.Expense[i] }
                    : ArticleArrivalOperations.Contains(op.Number) ? new List<int>()
                    : op.Expense;
                int? evented = null;

                // Резервирование: исходный свободен (или исходных нет) – статья по виду основания: необязательство – «Орудия труда»,
                // обязательство перед «чужим» или работником – «Товары»; перед «своим» – статья прежняя (решение пользователя, 22.10.2026).
                if (x.Reserve != ObjectReserve.Free
                    && !parents.Any(p => rows.TryGetValue(p, out var pr) && pr.Reserve != ObjectReserve.Free))
                {
                    var contra = rows.TryGetValue(x.Reserve, out var ground) ? ground.Contra : 0;
                    evented = contra == 0 ? ObjectArticle.Tools
                        : groups.TryGetValue(contra, out var g) && g != SubjectSide.OwnTab ? ObjectArticle.Goods
                        : null;
                }

                // Начисление труда: Ов – орудие (труда либо потребления); Пв – предмет (у незарезервированного, вне поступления, не орудия).
                if (laborAct && rows.TryGetValue(op.Expense[i], out var before))
                {
                    if (x.Spent > before.Spent + 1e-9)
                    {
                        evented = toolCode;
                    }
                    else if (x.Consumed > before.Consumed + 1e-9 && x.Reserve == ObjectReserve.Free
                             && !ArrivalBlocks.Contains(op.Action) && !ObjectArticle.IsTool(evented ?? NameArticle(x.Ref)))
                    {
                        evented = ObjectArticle.LabourSubjects;
                    }
                }

                if (evented is int e)
                {
                    Set(x.Ref, e);
                }
                else if (parents.Count > 0 && NameArticle(x.Ref) == ObjectArticle.Stocks)
                {
                    Set(x.Ref, ObjectArticle.Merge(parents.Select(ArticleOfObject)));
                }
            }
        }

        // ПРОДАЖА И ПОТРЕБЛЕНИЕ (решения пользователя, 22.10.2026): отмечены местами записи, объекты выбыли – статья их названия, по
        // порядку событий; неизменные (деньги, люди, абстрактные) не меняются.
        foreach (var (objectId, code) in events)
        {
            if (rows.TryGetValue(objectId, out var row) && row.Ref > 0 && Intrinsic(row.Ref) is null)
            {
                Set(row.Ref, code);
            }
        }

        // Объекты транзакции без операции (их не бывает в действиях) – по неизменным.
        foreach (var id in fresh.Where(id => !memory.ArticleDecided.ContainsKey(id)))
        {
            memory.ArticleDecided[id] = 0;
            if (Intrinsic(rows[id].Ref) is int code)
            {
                Set(rows[id].Ref, code);
            }
        }

        foreach (var (nameRef, code) in article)
        {
            if (!names.TryGetValue(nameRef, out var was) || was.Article != code)
            {
                using var cmd = new OleDbCommand(
                    $"UPDATE {Q(ObjectArticle.Table)} SET {Q(ObjectArticle.Column)} = {code} WHERE [ID] = {nameRef}", conn, tx);
                cmd.ExecuteNonQuery();
            }
        }
    }
}
