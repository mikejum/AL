using System.Data.OleDb;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Text.Json;
using AL.Data;
using AL.Services;
using Xunit;
using Connection = AL.Data.OleDbConnection;
using Command = AL.Data.OleDbCommand;

namespace AL.Tests;

[Collection("Настройки программы")]
public sealed class DatabaseWritePerformanceMeasurements
{
    private delegate int InsertDelegate(Connection connection, OleDbTransaction transaction, string table,
        (string col, OleDbType type, object? val)[] fields, bool returnId);

    [Theory]
    [InlineData(24, false)]
    [InlineData(24, true)]
    [InlineData(25, false)]
    [InlineData(25, true)]
    public void AcceptTwinBatchThreshold(int count, bool withTwins)
    {
        using var db = new TestBase();
        using var reserveEnabled = TestBase.ReserveOn();
        var moment = new DateTime(2026, 1, 1, 10, 0, 0);
        var empty = Array.Empty<PhaseValueData>();
        var rows = Enumerable.Range(0, count).Select(i => new ObjectAddData(
            db.Repo.InsertReturningId("Справочник объектов",
                new Dictionary<string, object?> { ["Название"] = $"Порог {i}" }),
            moment, 1, null, null)).ToArray();
        if (withTwins)
        {
            db.Repo.AddObjectsWithMerge(db.Me, null, moment, rows, empty, empty);
        }

        var queries = new List<string>();
        DbCounter.QueryObserver = (sql, _) => queries.Add(sql);
        try
        {
            db.Repo.AddObjectsWithMerge(db.Me, null, moment, rows, empty, empty);
        }
        finally
        {
            DbCounter.QueryObserver = null;
        }

        Assert.Equal(count == 24 ? 24 : 0, queries.Count(IsSingleTwinLookup));
        Assert.Equal(count == 25 ? 1 : 0, queries.Count(IsBatchTwinLookup));
        Assert.DoesNotContain(queries, sql => sql.StartsWith(
            "SELECT [ID], [Название], [Фт], [Сч], [Вщ]", StringComparison.Ordinal));
        Assert.DoesNotContain(queries, sql => sql.StartsWith(
            "SELECT [ID], [Субъект], [Объект], [Количество]", StringComparison.Ordinal)
            && sql.Contains("WHERE [ID] IN (", StringComparison.Ordinal)
            && sql.Contains("[Зарезервировано]", StringComparison.Ordinal));
        var live = db.Repo.GetObjectsInfo(db.LiveObjectIds())
            .Where(row => row.Name.StartsWith("Порог ", StringComparison.Ordinal)).ToArray();
        Assert.Equal(count, live.Length);
        Assert.All(live, row => Assert.Equal(withTwins ? 2 : 1, row.Quantity));
    }

    [Theory]
    [InlineData(25)]
    [InlineData(50)]
    public void MassAcceptKeepsSequentialMergesForRepeatedName(int count)
    {
        using var db = new TestBase();
        var moment = new DateTime(2026, 1, 1, 10, 0, 0);
        var empty = Array.Empty<PhaseValueData>();
        ObjectAddData Row(int id) => new(id, moment, 1, null, null);
        int CatalogRef(string name) => db.Repo.InsertReturningId("Справочник объектов",
            new Dictionary<string, object?> { ["Название"] = name });
        var repeated = CatalogRef("Повторяющееся название");
        db.Repo.AddObjectsWithMerge(db.Me, null, moment, new[] { Row(repeated) }, empty, empty);
        var rows = Enumerable.Range(0, count - 3).Select(i => Row(CatalogRef("Название " + i))).ToList();
        rows.Insert(0, Row(repeated));
        rows.Insert(count / 2, Row(repeated));
        rows.Add(Row(repeated));

        var singleLookups = 0;
        var batchLookups = 0;
        DbCounter.QueryObserver = (sql, _) =>
        {
            if (IsSingleTwinLookup(sql)) singleLookups++;
            if (IsBatchTwinLookup(sql)) batchLookups++;
        };
        try
        {
            db.Repo.AddObjectsWithMerge(db.Me, null, moment, rows, empty, empty);
        }
        finally
        {
            DbCounter.QueryObserver = null;
        }

        Assert.Equal(3, singleLookups);
        Assert.Equal(1, batchLookups);
        using var connection = Open(db);
        using var command = new Command(
            "SELECT [Количество], [Дата выбытия] FROM [Объекты] WHERE [Объект] = ? ORDER BY [ID]", connection);
        command.Parameters.Add("?", OleDbType.Integer).Value = repeated;
        using var reader = command.ExecuteReader();
        foreach (var quantity in new[] { 1, 1, 2, 1, 3, 1, 4 })
        {
            Assert.True(reader.Read());
            Assert.Equal(quantity, Convert.ToInt32(reader[0]));
            Assert.Equal(quantity < 4, reader[1] is not DBNull);
        }
        Assert.False(reader.Read());
    }

    private static bool IsSingleTwinLookup(string sql)
        => sql.Contains("AND [Объект] = ? AND [ID] <> ?", StringComparison.Ordinal);

    private static bool IsBatchTwinLookup(string sql)
        => sql.StartsWith("SELECT [Объект], [ID], [Количество]", StringComparison.Ordinal)
           && sql.Contains("AND [Объект] IN (", StringComparison.Ordinal);

    [Theory]
    [InlineData("insert_2000_id_False")]
    [InlineData("insert_2000_id_True")]
    [InlineData("begin_transaction_prices")]
    [InlineData("accept_1")]
    [InlineData("accept_50")]
    [InlineData("accept_200")]
    [InlineData("profile_merge_1")]
    [InlineData("profile_merge_50")]
    [InlineData("profile_merge_200")]
    [InlineData("profile_reserve_50")]
    public void Measure(string scenario)
    {
        var output = Environment.GetEnvironmentVariable("AL_WRITE_PERF_OUTPUT");
        if (string.IsNullOrEmpty(output)) return;
        var results = File.Exists(output)
            ? JsonSerializer.Deserialize<List<object>>(File.ReadAllText(output))!
            : new List<object>();
        void Save() => File.WriteAllText(output, JsonSerializer.Serialize(results, new JsonSerializerOptions { WriteIndented = true }));
        void Stage(string stage) => File.AppendAllText(output + ".progress", DateTime.UtcNow.ToString("O") + " " + stage + Environment.NewLine);
        var insert = typeof(AccessReferenceRepository).GetMethod("InsertCore", BindingFlags.NonPublic | BindingFlags.Static)!
            .CreateDelegate<InsertDelegate>();
        var begin = typeof(AccessReferenceRepository).GetMethod("BeginTx", BindingFlags.NonPublic | BindingFlags.Instance)!;
        var moment = new DateTime(2026, 1, 1, 10, 0, 0);

        // Команды вставки отдельно от чтения свойств, вопросов пользователю и обновления окон.
        if (scenario.StartsWith("insert_", StringComparison.Ordinal))
        using (var db = new TestBase())
        using (var connection = Open(db))
        {
            using (var create = new Command("CREATE TABLE [WriteTiming] ([ID] COUNTER PRIMARY KEY, [Label] TEXT(255), [Memo] LONGTEXT, [Value] DOUBLE)", connection))
                create.ExecuteNonQuery();
            foreach (var returnId in new[] { false, true })
            {
                if (scenario != "insert_2000_id_" + returnId) continue;
                const int count = 2000;
                var rows = Enumerable.Range(0, count).Select(i => new (string, OleDbType, object?)[]
                {
                    ("Label", OleDbType.VarWChar, "Объект " + i),
                    ("Memo", OleDbType.LongVarWChar, i % 3 == 0 ? null : new string('Я', 20 + i % 200)),
                    ("Value", OleDbType.Double, (double)i)
                }).ToArray();
                Measure("insert_2000_id_" + returnId, count, 3, 15,
                    () => { using var clear = new Command("DELETE FROM [WriteTiming]", connection); clear.ExecuteNonQuery(); },
                    () =>
                    {
                        using var transaction = connection.BeginTransaction();
                        var previous = 0;
                        foreach (var fields in rows)
                        {
                            var id = insert(connection, transaction, "WriteTiming", fields, returnId);
                            if (returnId) { Assert.True(id > previous); previous = id; }
                        }
                        transaction.Commit();
                    },
                    () =>
                    {
                        using var check = new Command("SELECT COUNT(*), SUM([Value]) FROM [WriteTiming]", connection);
                        using var reader = check.ExecuteReader();
                        Assert.True(reader.Read());
                        Assert.Equal(count, Convert.ToInt32(reader[0]));
                        Assert.Equal(count * (count - 1d) / 2, Convert.ToDouble(reader[1]));
                    });
            }
        }

        // Начало реальной транзакции, включая включённую проверку обязательных цен.
        if (scenario == "begin_transaction_prices")
        using (var db = new TestBase())
        using (var connection = Open(db))
        {
            var repo = (AccessReferenceRepository)db.Repo;
            UserSettings.Current.ForceCostCalculation = true;
            repo.PriceRequestHandler = _ => throw new InvalidOperationException("No UI expected in benchmark");
            try
            {
                Measure("begin_transaction_prices", 0, 5, 35, () => { }, () =>
                {
                    using var transaction = (OleDbTransaction)begin.Invoke(repo, new object[] { connection })!;
                    transaction.Rollback();
                }, () => { });
            }
            finally { UserSettings.Current.ForceCostCalculation = false; repo.PriceRequestHandler = null; }
        }

        // Полное действие «Принять». Подготовка названий исключена, запись и последующая обработка включены.
        foreach (var count in new[] { 1, 50, 200 })
        {
            var merge = scenario == "profile_merge_" + count;
            var reserve = scenario == "profile_reserve_" + count;
            if (!merge && !reserve && scenario != "accept_" + count) continue;
            using var reserveEnabled = TestBase.ReserveOn();
            void Accept(TestBase db, ObjectAddData[] rows) =>
                db.Repo.AddObjectsWithMerge(db.Me, null, moment, rows, Array.Empty<PhaseValueData>(), Array.Empty<PhaseValueData>());
            string Name(int index) => "Замер " + index;
            TestBase? db = null;
            ObjectAddData[] rows = Array.Empty<ObjectAddData>();
            var liveBefore = 0;
            Measure(scenario, count, 2, 11,
                () =>
                {
                    db?.Dispose();
                    db = new TestBase();
                    rows = Enumerable.Range(0, count).Select(i =>
                    {
                        var id = db.Repo.InsertReturningId("Справочник объектов", new Dictionary<string, object?> { ["Название"] = Name(i) });
                        return new ObjectAddData(id, moment, 1, null, null);
                    }).ToArray();
                    if (merge) Accept(db, rows);
                    if (reserve)
                    {
                        var mate = db.AddSubject("Контрагент замера");
                        var empty = Array.Empty<PhaseValueData>();
                        var side = new ExchangeSideInput(moment.AddDays(-1), moment.AddDays(1), null, empty, empty, empty);
                        db.Repo.ExchangePlannedByNames(db.Me, mate,
                            new[] { new PlannedExchangeItem(Name(0), 0, 1), new PlannedExchangeItem(Name(count - 1), 0, 1) },
                            Array.Empty<PlannedExchangeItem>(), side, side, operationNumber: 11);
                    }
                    liveBefore = db.LiveObjectIds().Count;
                },
                () => Accept(db!, rows),
                () =>
                {
                    var live = db!.LiveObjectIds();
                    Assert.Equal(liveBefore + (merge ? 0 : count), live.Count);
                    if (!reserve) return;

                    var reserved = db.Repo.GetObjectsInfo(live).Where(row => row.Reserved).ToArray();
                    Assert.Equal(4, reserved.Length);
                    foreach (var name in new[] { Name(0), Name(count - 1) })
                    {
                        var fact = Assert.Single(reserved, row => row.Name == name && !row.Planned);
                        var plan = Assert.Single(reserved, row => row.Name == name && row.Planned);
                        Assert.Equal(1, fact.Quantity);
                        Assert.Equal(-1, plan.Quantity);
                        Assert.Equal(plan.Id, fact.ReserveKey);
                        Assert.Equal(fact.Id, plan.ReserveKey);
                    }
                });
            db?.Dispose();
        }

        void Measure(string name, int rows, int warmup, int count, Action setup, Action action, Action validate)
        {
            Stage(name + " start");
            var samples = new List<object>();
            for (var i = -warmup; i < count; i++)
            {
                setup();
                var queries = DbCounter.QueriesOnThisThread;
                var opened = DbCounter.OpenedOnThisThread;
                var maxima = 0;
                double sqlMs = 0;
                var statements = new Dictionary<string, (int Calls, double Ms)>(StringComparer.Ordinal);
                DbCounter.QueryObserver = (sql, elapsed) =>
                {
                    sqlMs += elapsed;
                    statements.TryGetValue(sql, out var previous);
                    statements[sql] = (previous.Calls + 1, previous.Ms + elapsed);
                    if (sql == "SELECT MAX([ID]) FROM [Объекты]") maxima++;
                };
                var timer = Stopwatch.StartNew();
                try { action(); }
                finally { timer.Stop(); DbCounter.QueryObserver = null; }
                var queryCount = DbCounter.QueriesOnThisThread - queries;
                var connections = DbCounter.OpenedOnThisThread - opened;
                validate();
                if (i >= 0) samples.Add(new { ms = timer.Elapsed.TotalMilliseconds, queries = queryCount, connections, maxima, sqlMs,
                    statements = statements.Select(entry => new { sql = entry.Key, calls = entry.Value.Calls, ms = entry.Value.Ms }).ToArray() });
            }
            results.Add(new { name, rows, warmup, samples });
            Save();
            Stage(name + " done");
        }
    }

    private static Connection Open(TestBase db)
    {
        var connection = new Connection(((AccessReferenceRepository)db.Repo).ConnectionString);
        connection.Open();
        return connection;
    }
}
