using System.Data.OleDb;
using System.Reflection;
using AL.Data;
using Xunit;
using Connection = AL.Data.OleDbConnection;
using Command = AL.Data.OleDbCommand;

namespace AL.Tests;

/// <summary>Проверки на отдельной копии эталона: повторные вставки, параметры, ID и откат.</summary>
public sealed class DatabaseWriteOptimizationTests : IDisposable
{
    private readonly TestBase _db = new();
    private const string Table = "WriteProbe";

    public void Dispose() => _db.Dispose();

    private Connection Open()
    {
        var connection = new Connection(((AccessReferenceRepository)_db.Repo).ConnectionString);
        connection.Open();
        return connection;
    }

    private static void CreateTable(Connection connection)
    {
        using var command = new Command(
            $"CREATE TABLE [{Table}] ([ID] COUNTER PRIMARY KEY, [Label] TEXT(255), [Memo] LONGTEXT, [Value] DOUBLE)", connection);
        command.ExecuteNonQuery();
    }

    private static int Insert(Connection connection, OleDbTransaction transaction,
        params (string col, OleDbType type, object? val)[] fields)
        => (int)typeof(AccessReferenceRepository).GetMethod("InsertCore", BindingFlags.Static | BindingFlags.NonPublic)!
            .Invoke(null, new object[] { connection, transaction, Table, fields, true })!;

    private static Command CachedCommand(Connection connection, OleDbTransaction transaction,
        string table, params (string col, OleDbType type, object? val)[] fields)
        => (Command)typeof(Connection).GetMethod("GetInsertCommand", BindingFlags.Instance | BindingFlags.NonPublic)!
            .Invoke(connection, new object[] { transaction, table, fields })!;

    [Fact]
    public void Повторная_вставка_не_обрезает_строки_и_не_сохраняет_старые_значения()
    {
        using var connection = Open();
        CreateTable(connection);
        int first, second, third;
        var longText = new string('Я', 12000);
        using (var transaction = connection.BeginTransaction())
        {
            first = Insert(connection, transaction, ("Label", OleDbType.VarWChar, "А"),
                ("Memo", OleDbType.LongVarWChar, "Б"), ("Value", OleDbType.Double, 1d));
            second = Insert(connection, transaction, ("Label", OleDbType.VarWChar, null),
                ("Memo", OleDbType.LongVarWChar, DBNull.Value), ("Value", OleDbType.Double, null));
            third = Insert(connection, transaction, ("Label", OleDbType.VarWChar, new string('В', 255)),
                ("Memo", OleDbType.LongVarWChar, longText), ("Value", OleDbType.Double, 3.5d));
            Assert.True(first > 0 && second > first && third > second);
            transaction.Commit();
        }

        using var command = new Command($"SELECT [ID], [Label], [Memo], [Value] FROM [{Table}] ORDER BY [ID]", connection);
        using var reader = command.ExecuteReader();
        Assert.True(reader.Read());
        Assert.Equal(first, Convert.ToInt32(reader[0]));
        Assert.Equal("А", reader[1]);
        Assert.Equal("Б", reader[2]);
        Assert.Equal(1d, Convert.ToDouble(reader[3]));
        Assert.True(reader.Read());
        Assert.Equal(second, Convert.ToInt32(reader[0]));
        Assert.True(reader.IsDBNull(1) && reader.IsDBNull(2) && reader.IsDBNull(3));
        Assert.True(reader.Read());
        Assert.Equal(third, Convert.ToInt32(reader[0]));
        Assert.Equal(new string('В', 255), reader[1]);
        Assert.Equal(longText, reader[2]);
        Assert.Equal(3.5d, Convert.ToDouble(reader[3]));
        Assert.False(reader.Read());
    }

    [Fact]
    public void Команды_различают_таблицу_порядок_и_типы_параметров()
    {
        using var connection = Open();
        using var transaction = connection.BeginTransaction();
        var command = CachedCommand(connection, transaction, Table,
            ("Label", OleDbType.VarWChar, "А"), ("Value", OleDbType.Double, 1d));
        Assert.Same(command, CachedCommand(connection, transaction, Table,
            ("Label", OleDbType.VarWChar, null), ("Value", OleDbType.Double, 99d)));
        Assert.NotSame(command, CachedCommand(connection, transaction, Table,
            ("Value", OleDbType.Double, 1d), ("Label", OleDbType.VarWChar, "А")));
        Assert.NotSame(command, CachedCommand(connection, transaction, Table,
            ("Label", OleDbType.VarWChar, "А"), ("Value", OleDbType.Integer, 1)));
        Assert.NotSame(command, CachedCommand(connection, transaction, "AnotherTable",
            ("Label", OleDbType.VarWChar, "А"), ("Value", OleDbType.Double, 1d)));
        transaction.Rollback();
    }

    [Fact]
    public void После_отката_новая_транзакция_получает_новые_команды()
    {
        using var connection = Open();
        CreateTable(connection);
        Command old;
        using (var transaction = connection.BeginTransaction())
        {
            Insert(connection, transaction, ("Label", OleDbType.VarWChar, "Отменено"));
            old = CachedCommand(connection, transaction, Table, ("Label", OleDbType.VarWChar, null));
            transaction.Rollback();
        }

        using (var transaction = connection.BeginTransaction())
        {
            Assert.NotSame(old, CachedCommand(connection, transaction, Table, ("Label", OleDbType.VarWChar, null)));
            Insert(connection, transaction, ("Label", OleDbType.VarWChar, "Сохранено"));
            transaction.Commit();
        }

        using var command = new Command($"SELECT [Label] FROM [{Table}]", connection);
        using var reader = command.ExecuteReader();
        Assert.True(reader.Read());
        Assert.Equal("Сохранено", reader[0]);
        Assert.False(reader.Read());
    }

    [Fact]
    public void Общий_рубеж_читается_один_раз_в_каждой_транзакции()
    {
        using var connection = Open();
        var method = typeof(AccessReferenceRepository).GetMethod("ObjectBaselineOf", BindingFlags.Static | BindingFlags.NonPublic)!;
        for (var attempt = 0; attempt < 2; attempt++)
        {
            using var transaction = connection.BeginTransaction();
            var before = DbCounter.QueriesOnThisThread;
            var first = method.Invoke(null, new object[] { connection, transaction });
            Assert.Equal(1L, DbCounter.QueriesOnThisThread - before);
            Assert.Equal(first, method.Invoke(null, new object[] { connection, transaction }));
            Assert.Equal(1L, DbCounter.QueriesOnThisThread - before);
            transaction.Rollback();
        }
    }
}
