using System.Data.OleDb;

namespace AL.Data;

/// <summary>
/// СУБЪЕКТНЫЙ ФОРМАТ (решения пользователя, 05.10.2026; см. <see cref="ObjectTraits.SubjectFormat"/>): люди –
/// свои субъекты и работники – одновременно субъекты и объекты. Объект-человек заводится, переименовывается и
/// удаляется ТОЛЬКО из «Свойств субъектов»; название связано с субъектом ссылкой «Субъект» эталона.
/// Владелец: «Я сам» – себя и всех работников, прочие свои – только себя. К = 1, тёзки не бывает.
/// </summary>
public sealed partial class AccessReferenceRepository
{
    /// <summary>Названия, которым сейчас разрешено служебное «Добавить» (заведение объекта-человека).</summary>
    private readonly HashSet<int> _subjectCreation = new();

    /// <summary>
    /// Случай «Умолчаний» служебного «Добавить», заводящего объект-человека (замечание пользователя, 19.10.2026: прежде комментарий
    /// «Субъектный объект» был зашит в код и в «Умолчаниях» не показывался).
    /// </summary>
    public const string SubjectObjectCase = "Заведение субъектного объекта";

    /// <summary>Ключ «Я сам» – наименьший ключ справочника субъектов.</summary>
    private static int SelfSubjectIdOf(OleDbConnection conn, OleDbTransaction? tx)
    {
        using var cmd = new OleDbCommand($"SELECT MIN([ID]) FROM [{SubjectSide.Table}]", conn, tx);
        var v = cmd.ExecuteScalar();
        return v is null or DBNull ? 0 : Convert.ToInt32(v);
    }

    /// <summary>Название эталона, связанное с субъектом (null – нет).</summary>
    private static int? SubjectObjectRefOf(OleDbConnection conn, OleDbTransaction? tx, int subjectId)
    {
        using var cmd = new OleDbCommand(
            $"SELECT [ID] FROM [{ObjectTraits.Table}] WHERE [{ObjectTraits.SubjectLink}] = ?", conn, tx);
        cmd.Parameters.Add("?", OleDbType.Integer).Value = subjectId;
        var v = cmd.ExecuteScalar();
        return v is null or DBNull ? null : Convert.ToInt32(v);
    }

    /// <inheritdoc />
    public string? SubjectNameClash(string name)
    {
        var n = TextNorm.Normalize(name ?? string.Empty);
        if (n.Length == 0)
        {
            return null;
        }

        try
        {
            using var conn = OpenConnection();
            return SubjectNameClashTx(conn, null, n);
        }
        catch
        {
            return null;   // не прочиталось – окно не запрещает, а точка записи сверит название сама
        }
    }

    /// <summary>Пересечение имени субъекта с названием объекта – на данном соединении (и в транзакции записи).</summary>
    private string? SubjectNameClashTx(OleDbConnection conn, OleDbTransaction? tx, string n)
    {
        if (FindCatalogRefByName(conn, tx, n) is not int objRef)
        {
            return null;
        }

        // Своё же название (субъект с этим именем, связанный с записью) – не пересечение.
        using var cmd = new OleDbCommand(
            $"SELECT s.[Имя] FROM [{ObjectTraits.Table}] AS c INNER JOIN [{SubjectSide.Table}] AS s "
            + $"ON c.[{ObjectTraits.SubjectLink}] = s.[ID] WHERE c.[ID] = ?", conn, tx);
        cmd.Parameters.Add("?", OleDbType.Integer).Value = objRef;
        var linked = cmd.ExecuteScalar();
        if (linked is not (null or DBNull)
            && string.Equals(TextNorm.Normalize(linked.ToString()), n, StringComparison.CurrentCultureIgnoreCase))
        {
            return null;
        }

        return $"Название «{n}» уже есть в «Свойствах объектов». Имя субъекта не может совпадать с названием объекта.";
    }

    /// <inheritdoc />
    public bool EnsureSubjectObject(int subjectId, DateTime moment)
    {
        using var conn = OpenConnection();
        using var tx = BeginTx(conn);
        try
        {
            if (!EnsureSubjectObjectTx(conn, tx, subjectId, moment))
            {
                tx.Rollback();
                return false;
            }

            CommitTx(conn, tx);
            return true;
        }
        catch
        {
            try { tx.Rollback(); } catch { /* игнорируем */ }
            throw;
        }
    }

    /// <inheritdoc />
    public void SaveSubjectsWithObjects(ReferenceTableOptions table, System.Data.DataTable data, DateTime moment)
    {
        UnitShow.Invalidate();

        // Имена новых записей – до записи (после неё строки уже не «добавленные»).
        var added = data.Rows.Cast<System.Data.DataRow>()
            .Where(r => r.RowState == System.Data.DataRowState.Added && data.Columns.Contains("Имя"))
            .Select(r => TextNorm.Normalize(r["Имя"]?.ToString() ?? string.Empty))
            .Where(n => n.Length > 0)
            .ToList();

        using var conn = OpenConnection();
        using var tx = BeginTx(conn);
        try
        {
            using (var adapter = new OleDbDataAdapter(SelectVisibleSql(table.TableName), conn)
                   {
                       MissingSchemaAction = System.Data.MissingSchemaAction.AddWithKey,
                       AcceptChangesDuringUpdate = false   // принимаются после фиксации: откат оставляет строки «добавленными»
                   })
            {
                adapter.SelectCommand!.Transaction = tx;
                using var builder = new OleDbCommandBuilder(adapter) { QuotePrefix = "[", QuoteSuffix = "]" };
                adapter.InsertCommand = builder.GetInsertCommand();
                adapter.UpdateCommand = builder.GetUpdateCommand();
                adapter.DeleteCommand = builder.GetDeleteCommand();
                adapter.InsertCommand.Transaction = tx;
                adapter.UpdateCommand.Transaction = tx;
                adapter.DeleteCommand.Transaction = tx;
                adapter.Update(data);
                RenameSubjectFieldsInRows(conn, tx, data);
            }

            foreach (var name in added)
            {
                using var cmd = new OleDbCommand($"SELECT [ID] FROM [{SubjectSide.Table}] WHERE [Имя] = ?", conn, tx);
                cmd.Parameters.Add("?", OleDbType.VarWChar).Value = name;
                if (cmd.ExecuteScalar() is { } id and not DBNull)
                {
                    EnsureSubjectObjectTx(conn, tx, Convert.ToInt32(id), moment);
                }
            }

            CommitTx(conn, tx);
        }
        catch
        {
            try { tx.Rollback(); } catch { /* игнорируем */ }
            throw;
        }

        data.AcceptChanges();
    }

    /// <summary>
    /// ЗАВЕСТИ ОБЪЕКТ-ЧЕЛОВЕКА В ТРАНЗАКЦИИ ЗОВУЩЕГО: название
    /// со ссылкой на субъекта, свойства, служебное «Добавить». false – объектом этот субъект не бывает либо уже им стал.
    /// </summary>
    private bool EnsureSubjectObjectTx(OleDbConnection conn, OleDbTransaction tx, int subjectId, DateTime moment)
    {
        moment = moment.AddTicks(-(moment.Ticks % TimeSpan.TicksPerSecond));   // Access не принимает долей секунды
        string name;
        int group;
        using (var cmd = new OleDbCommand($"SELECT * FROM [{SubjectSide.Table}] WHERE [ID] = ?", conn, tx))
        {
            cmd.Parameters.Add("?", OleDbType.Integer).Value = subjectId;
            using var r = cmd.ExecuteReader();
            if (!r.Read())
            {
                return false;
            }

            name = TextNorm.Normalize(r["Имя"]?.ToString() ?? string.Empty);
            group = HasColumn(r, SubjectSide.Column) ? SubjectSide.Read(r[SubjectSide.Column]) : SubjectSide.OwnTab;
        }

        // Объектами становятся люди: свои и работники (чужие – нет).
        if (name.Length == 0 || group == SubjectSide.OtherTab || SubjectObjectRefOf(conn, tx, subjectId) is not null)
        {
            return false;
        }

        var self = SelfSubjectIdOf(conn, tx);
        if (SubjectNameClashTx(conn, tx, name) is { } clash)
        {
            throw new AutoMergeStructureException(clash);
        }

        var objRef = EnsureCatalogRef(conn, tx, name);
        using (var cmd = new OleDbCommand(
            $"UPDATE [{ObjectTraits.Table}] SET [{ObjectTraits.SubjectLink}] = ? WHERE [ID] = ?", conn, tx))
        {
            cmd.Parameters.Add("?", OleDbType.Integer).Value = subjectId;
            cmd.Parameters.Add("?", OleDbType.Integer).Value = objRef;
            cmd.ExecuteNonQuery();
        }

        StampTraits(conn, tx, objRef, ReadTraits(conn, tx, objRef), new ObjectTraitValues(ObjectTraits.SubjectFormat, 2, 2));

        // Владелец: работник – объект «Я сам», свой – сам себе (решение пользователя, 05.10.2026).
        var owner = group == SubjectSide.WorkerTab ? self : subjectId;
        lock (_subjectCreation)
        {
            _subjectCreation.Add(objRef);
        }

        int blockId;
        try
        {
            blockId = AddObjectsCoreTx(conn, tx, owner,
                AL.Services.OperationDefaults.ForService(1, SubjectObjectCase, "[Авто. Добавлен субъект-объект]"), moment,
                new[] { new ObjectAddData(objRef, moment, 1, null, null, Traits: new ObjectTraitValues(ObjectTraits.SubjectFormat, 2, 2)) },
                Array.Empty<PhaseValueData>(), Array.Empty<PhaseValueData>(), null, null,
                new List<(string Table, string Field, string Value)>(), new HashSet<int>(), opFuture: false);
        }
        finally
        {
            lock (_subjectCreation)
            {
                _subjectCreation.Remove(objRef);
            }
        }

        // Операция заведения – служебная (Создание = 1): её не «добавлял» пользователь.
        using (var cmd = new OleDbCommand(
            "UPDATE [Операции] SET [Создание] = 1 WHERE [Блок] = ? AND [Номер операции] = 1", conn, tx))
        {
            cmd.Parameters.Add("?", OleDbType.Integer).Value = blockId;
            cmd.ExecuteNonQuery();
        }

        AL.Services.DebugLog.Write($"субъектный объект заведён: «{name}», владелец {owner}");
        return true;
    }

    /// <inheritdoc />
    public void EnsureSelfSubjectObject()
    {
        int self;
        using (var conn = OpenConnection())
        {
            self = SelfSubjectIdOf(conn, null);
        }

        if (self > 0)
        {
            EnsureSubjectObject(self, AL.Services.AppClock.Now);
        }

        // И ВСЕ ПРОЧИЕ ЛЮДИ – свои субъекты и работники (ошибка пользователя, 09.10.2026): заведённые до объектов-субъектов
        // (05–08.10.2026) объекта не имели, и «Работа выполнена» текущего субъекта не шла ни в его Ов, ни в «Амортизацию» –
        // в «Себестоимости» не было «Отработано своими». «Я сам» – первым: он владелец объектов работников.
        var people = new List<int>();
        using (var conn = OpenConnection())
        using (var cmd = new OleDbCommand($"SELECT [ID] FROM [{SubjectSide.Table}] ORDER BY [ID]", conn))
        using (var r = cmd.ExecuteReader())
        {
            while (r.Read())
            {
                var id = Convert.ToInt32(r[0]);
                if (id != self)
                {
                    people.Add(id);
                }
            }
        }

        foreach (var id in people)
        {
            try
            {
                EnsureSubjectObject(id, AL.Services.AppClock.Now);   // чужих и уже заведённых пропускает сам
            }
            catch (Exception ex)
            {
                // Имя совпало с названием объекта и т. п. – объект не заводится, остальным это не мешает.
                AL.Services.DebugLog.Write($"субъектный объект не заведён (субъект {id}): {ex.Message}");
            }
        }
    }

    /// <summary>Название объекта-человека, если операция – его заведение (служебное «Добавить» блока); иначе null.</summary>
    private static string? SubjectCreationName(OleDbConnection conn, OleDbTransaction? tx, int operationId)
    {
        using var cmd = new OleDbCommand(
            "SELECT TOP 1 so.[Название] FROM (((([Операции] AS me INNER JOIN [Операции] AS op ON op.[Блок] = me.[Блок]) "
            + "INNER JOIN [Фаза] AS ph ON ph.[Операция] = op.[ID]) INNER JOIN [Группы] AS g ON g.[Фаза] = ph.[ID]) "
            + "INNER JOIN [Объекты] AS o ON g.[Объект] = o.[ID]) INNER JOIN [" + ObjectTraits.Table + "] AS so ON o.[Объект] = so.[ID] "
            + "WHERE me.[ID] = ? AND op.[Номер операции] = 1 AND op.[Создание] = 1 AND ph.[Расход] = False "
            + "AND so.[" + ObjectTraits.Format + "] = " + ObjectTraits.SubjectFormat, conn, tx);
        cmd.Parameters.Add("?", OleDbType.Integer).Value = operationId;
        var v = cmd.ExecuteScalar();
        return v is null or DBNull ? null : v.ToString()?.Trim();
    }

    private static bool HasColumn(System.Data.IDataRecord r, string column)
    {
        for (var i = 0; i < r.FieldCount; i++)
        {
            if (string.Equals(r.GetName(i), column, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    /// <inheritdoc />
    public void SyncSubjectObjectNames()
    {
        try
        {
            using var conn = OpenConnection();
            var renames = new List<(int Ref, string Name)>();
            using (var cmd = new OleDbCommand(
                $"SELECT c.[ID], c.[Название], s.[Имя] FROM [{ObjectTraits.Table}] AS c INNER JOIN [{SubjectSide.Table}] AS s "
                + $"ON c.[{ObjectTraits.SubjectLink}] = s.[ID]", conn))
            using (var r = cmd.ExecuteReader())
            {
                while (r.Read())
                {
                    var now = TextNorm.Normalize(r[2]?.ToString() ?? string.Empty);
                    if (now.Length > 0 && !string.Equals(TextNorm.Normalize(r[1]?.ToString() ?? string.Empty), now, StringComparison.Ordinal))
                    {
                        renames.Add((Convert.ToInt32(r[0]), now));
                    }
                }
            }

            foreach (var (objRef, name) in renames)
            {
                using var up = new OleDbCommand($"UPDATE [{ObjectTraits.Table}] SET [Название] = ? WHERE [ID] = ?", conn);
                up.Parameters.Add("?", OleDbType.VarWChar).Value = name;
                up.Parameters.Add("?", OleDbType.Integer).Value = objRef;
                up.ExecuteNonQuery();
                ObjectTraits.Touch();
                AL.Services.DebugLog.Write($"субъектный объект переименован вслед за субъектом: «{name}»");
            }
        }
        catch (Exception ex)
        {
            AL.Services.DebugLog.Write($"переименование субъектных объектов: {ex.Message}");
        }
    }

    /// <summary>
    /// Блоки, в которых участвовал объект-человек субъекта, кроме блока его заведения. Нет таких –
    /// объект «не задействован», и субъекта можно удалить вместе с ним.
    /// </summary>
    private static (int? Ref, int CreationBlock, int OtherBlocks) SubjectObjectUsage(OleDbConnection conn, OleDbTransaction? tx, int subjectId)
    {
        if (SubjectObjectRefOf(conn, tx, subjectId) is not int objRef)
        {
            return (null, 0, 0);
        }

        var blocks = new List<(int Block, int Number, int Service)>();
        using (var cmd = new OleDbCommand(
            "SELECT DISTINCT op.[Блок], op.[Номер операции], op.[Создание] FROM (([Группы] AS g INNER JOIN [Фаза] AS ph ON g.[Фаза] = ph.[ID]) "
            + "INNER JOIN [Операции] AS op ON ph.[Операция] = op.[ID]) INNER JOIN [Объекты] AS o ON g.[Объект] = o.[ID] "
            + "WHERE o.[Объект] = ?", conn, tx))
        {
            cmd.Parameters.Add("?", OleDbType.Integer).Value = objRef;
            using var r = cmd.ExecuteReader();
            while (r.Read())
            {
                blocks.Add((Convert.ToInt32(r[0]), r[1] is null or DBNull ? 0 : Convert.ToInt32(r[1]),
                    r[2] is null or DBNull ? 0 : Convert.ToInt32(r[2])));
            }
        }

        var creation = blocks.Where(b => b.Number == 1 && b.Service == 1).Select(b => b.Block).DefaultIfEmpty(0).Min();
        return (objRef, creation, blocks.Select(b => b.Block).Distinct().Count(b => b != creation));
    }

    /// <summary>Задействован ли объект-человек субъекта где-либо, кроме своего заведения.</summary>
    private static bool SubjectObjectUsed(OleDbConnection conn, int subjectId)
        => SubjectObjectUsage(conn, null, subjectId).OtherBlocks > 0;

    /// <summary>Ссылки на объект-человека, не мешающие удалению субъекта (заведение не в счёт).</summary>
    private static int SubjectOwnObjectReferences(OleDbConnection conn, int subjectId)
    {
        if (SubjectObjectUsage(conn, null, subjectId) is not { Ref: int objRef, OtherBlocks: 0 })
        {
            return 0;
        }

        using var cmd = new OleDbCommand("SELECT COUNT(*) FROM [Объекты] WHERE [Объект] = ? AND [Субъект] = ?", conn);
        cmd.Parameters.Add("?", OleDbType.Integer).Value = objRef;
        cmd.Parameters.Add("?", OleDbType.Integer).Value = subjectId;
        return Convert.ToInt32(cmd.ExecuteScalar());
    }

    /// <inheritdoc />
    public void DeleteSubjectObject(int subjectId)
    {
        using var conn = OpenConnection();
        using var tx = BeginTx(conn);
        try
        {
            var (objRef, creation, others) = SubjectObjectUsage(conn, tx, subjectId);
            if (objRef is null)
            {
                tx.Rollback();
                return;
            }

            if (others > 0)
            {
                throw new AutoMergeStructureException("Субъект задействован в базе как объект – удалить его нельзя.");
            }

            void Run(string sql, int arg)
            {
                using var c = new OleDbCommand(sql, conn, tx);
                c.Parameters.Add("?", OleDbType.Integer).Value = arg;
                c.ExecuteNonQuery();
            }

            if (creation > 0)
            {
                Run("DELETE FROM [Значения фазы] WHERE [Фаза] IN (SELECT ph.[ID] FROM [Фаза] AS ph INNER JOIN [Операции] AS op ON ph.[Операция] = op.[ID] WHERE op.[Блок] = ?)", creation);
                Run("DELETE FROM [Группы] WHERE [Фаза] IN (SELECT ph.[ID] FROM [Фаза] AS ph INNER JOIN [Операции] AS op ON ph.[Операция] = op.[ID] WHERE op.[Блок] = ?)", creation);
                Run("DELETE FROM [Фаза] WHERE [Операция] IN (SELECT [ID] FROM [Операции] WHERE [Блок] = ?)", creation);
                Run("DELETE FROM [Значения операции] WHERE [Операция] IN (SELECT [ID] FROM [Операции] WHERE [Блок] = ?)", creation);
                Run("DELETE FROM [Операции] WHERE [Блок] = ?", creation);
                Run("DELETE FROM [Операционные блоки] WHERE [ID] = ?", creation);
            }

            Run($"DELETE FROM [{Lots.Table}] WHERE [{Lots.Owner}] IN (SELECT [ID] FROM [Объекты] WHERE [Объект] = ?)", objRef.Value);
            Run($"DELETE FROM [{SubjectLink.Table}] WHERE [{SubjectLink.Object}] IN (SELECT [ID] FROM [Объекты] WHERE [Объект] = ?)", objRef.Value);
            Run("DELETE FROM [Объекты] WHERE [Объект] = ?", objRef.Value);
            using (var c = new OleDbCommand($"DELETE FROM [{PriceCatalog.Archive}] WHERE [{PriceCatalog.Owner}] = ?", conn, tx))
            {
                c.Parameters.Add("?", OleDbType.VarWChar).Value = ReadCatalogName(conn, tx, objRef.Value).Trim();
                c.ExecuteNonQuery();
            }

            DeletePairFactorsOfNameTx(conn, tx, objRef.Value);   // пары названия (13.10.2026)
            Run($"DELETE FROM [{ObjectTraits.Table}] WHERE [ID] = ?", objRef.Value);
            CommitTx(conn, tx);
            ObjectTraits.Touch();
        }
        catch
        {
            try { tx.Rollback(); } catch { /* игнорируем */ }
            throw;
        }
    }

    /// <summary>
    /// Сверка блока по субъектному формату: создание из «Свойств субъектов», изменение, труд и перемещение.
    /// Субъектный объект фактический и существует в одном экземпляре.
    /// </summary>
    private void GuardSubjectOfBlock(OleDbConnection conn, OleDbTransaction tx, int blockId)
    {
        if (blockId <= 0)
        {
            return;
        }

        int action;
        using (var cmd = new OleDbCommand("SELECT [Действие] FROM [Операционные блоки] WHERE [ID] = ?", conn, tx))
        {
            cmd.Parameters.Add("?", OleDbType.Integer).Value = blockId;
            var v = cmd.ExecuteScalar();
            action = v is null or DBNull ? 0 : Convert.ToInt32(v);
        }

        var subjects = new List<(int Ref, string Name, bool Planned)>();
        using (var cmd = new OleDbCommand(
            "SELECT o.[Объект], so.[Название], o.[Плановый], op.[ID] "
            + "FROM ((([Группы] AS g INNER JOIN [Фаза] AS ph ON g.[Фаза] = ph.[ID]) "
            + "INNER JOIN [Операции] AS op ON ph.[Операция] = op.[ID]) "
            + "INNER JOIN [Объекты] AS o ON g.[Объект] = o.[ID]) "
            + "INNER JOIN [" + ObjectTraits.Table + "] AS so ON o.[Объект] = so.[ID] "
            + $"WHERE op.[Блок] = ? AND so.[{ObjectTraits.Format}] = {ObjectTraits.SubjectFormat}", conn, tx))
        {
            cmd.Parameters.Add("?", OleDbType.Integer).Value = blockId;
            using var r = cmd.ExecuteReader();
            while (r.Read())
            {
                // Ов объекта-субъекта, записанное за «Работу выполнена», – не участие субъекта в действии (08.10.2026).
                if (r[0] is null or DBNull || MemoryOf(tx).LabourOps.Contains(Convert.ToInt32(r[3])))
                {
                    continue;
                }

                subjects.Add((Convert.ToInt32(r[0]), (r[1]?.ToString() ?? string.Empty).Trim(),
                    r[2] is not (null or DBNull) && Convert.ToBoolean(r[2])));
            }
        }

        if (subjects.Count == 0)
        {
            return;
        }

        var first = subjects[0].Name;
        if (subjects.Any(x => x.Planned))
        {
            throw new AutoMergeStructureException($"Объект «{first}» не может быть плановым.");
        }

        switch (action)
        {
            case 1:
                bool allowed;
                lock (_subjectCreation)
                {
                    allowed = subjects.All(x => _subjectCreation.Contains(x.Ref));
                }

                if (!allowed)
                {
                    throw new AutoMergeStructureException(
                        $"Объект «{first}» заводится только в «Свойствах субъектов».");
                }

                break;

            case 9:
            case DoWorkAction:   // «Выполнить работу»: объект-субъект – орудие и предмет (08.10.2026)
            case OperationAction.PaySalary:   // «Выплатить зарплату»: работник – предмет акта труда выплаченных денег (26.10.2026)
            case ObjectStorage.MoveAction:   // «Переместить»: человек меняет место хранения (решение пользователя, 13.10.2026)
                break;

            default:
                throw new AutoMergeStructureException(
                    string.Format(SubjectSide.ObjectActionRefusal, first));
        }

        // ОДИН ЖИВОЙ, К = 1: тёзки не бывает, авто-соединение не применяется.
        foreach (var objRef in subjects.Select(x => x.Ref).Distinct())
        {
            using var cmd = new OleDbCommand(
                "SELECT COUNT(*), SUM([Количество]) FROM [Объекты] WHERE [Объект] = ? AND [Дата выбытия] IS NULL", conn, tx);
            cmd.Parameters.Add("?", OleDbType.Integer).Value = objRef;
            using var r = cmd.ExecuteReader();
            r.Read();
            var count = Convert.ToInt32(r[0]);
            var qty = r[1] is null or DBNull ? 0 : Convert.ToInt32(r[1]);
            if (count == 0)
            {
                var who = subjects.First(x => x.Ref == objRef).Name;
                throw new AutoMergeStructureException($"Объект «{who}» не может выбыть: он остаётся на выходе под своим названием.");
            }

            if (count > 1 || (count == 1 && qty != 1))
            {
                throw new AutoMergeStructureException(
                    $"Объект «{subjects.First(x => x.Ref == objRef).Name}» существует в единственном числе (К = 1).");
            }
        }
    }

    /// <summary>
    /// «ИЗМЕНИТЬ» СУБЪЕКТНОГО – ТОЛЬКО Рв (решение пользователя, 05.10.2026): название, величина и свойства
    /// прежние. Объект другого формата субъектным не становится.
    /// </summary>
    private void CheckSubjectModify(OleDbConnection conn, OleDbTransaction tx,
        IReadOnlyList<(int SourceRef, string SourceName, string? NewName, Amounts Before, Amounts After, int ChosenFormat)> items)
    {
        foreach (var it in items)
        {
            var subject = ObjectTraits.IsSubject(ReadTraits(conn, tx, it.SourceRef).Format);
            var renamed = !string.IsNullOrWhiteSpace(it.NewName)
                          && !string.Equals(TextNorm.Normalize(it.NewName), TextNorm.Normalize(it.SourceName), StringComparison.CurrentCultureIgnoreCase);
            if (subject)
            {
                if (renamed)
                {
                    throw new AutoMergeStructureException(
                        $"Название объекта «{it.SourceName.Trim()}» меняется только в «Свойствах субъектов».");
                }

                if (it.After.Value(Measures.Qty) != 1m || Measures.All.Any(m => !m.IsPiece && it.After.Value(m) != it.Before.Value(m)))
                {
                    throw new AutoMergeStructureException(
                        $"У объекта «{it.SourceName.Trim()}» вы можете изменить только потребленное и отработанное время.");
                }

                continue;
            }

            if (ObjectTraits.IsSubject(it.ChosenFormat)
                || (renamed && FindCatalogRefByName(conn, tx, TextNorm.Normalize(it.NewName!)) is int target
                    && ObjectTraits.IsSubject(ReadTraits(conn, tx, target).Format)))
            {
                throw new AutoMergeStructureException(
                    $"Объект «{it.SourceName.Trim()}» не может представлять человека: такие объекты заводятся в «Свойствах субъектов».");
            }
        }
    }
}

public sealed partial class AccessReferenceRepository
{
    /// <summary>Живой объект-субъект субъекта (орудие «Работы выполнена» по умолчанию; «Изменить» новой кнопки, 27.10.2026).</summary>
    public int? LiveSubjectObject(int subjectId)
    {
        using var conn = OpenConnection();
        return SubjectObjectRefOf(conn, null, subjectId) is int objRef ? LiveSubjectObjectOf(conn, null!, objRef) : null;
    }
}
