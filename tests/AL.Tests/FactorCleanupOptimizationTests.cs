using System.Data.OleDb;
using AL.Data;
using Xunit;
using Connection = AL.Data.OleDbConnection;
using Command = AL.Data.OleDbCommand;

namespace AL.Tests;

public sealed class FactorCleanupOptimizationTests : IDisposable
{
    private readonly TestBase _db = new();
    private AccessReferenceRepository Repo => (AccessReferenceRepository)_db.Repo;

    public void Dispose() => _db.Dispose();

    private Connection Open()
    {
        var connection = new Connection(((AccessReferenceRepository)_db.Repo).ConnectionString);
        connection.Open();
        return connection;
    }

    private int Seed(Connection connection, string name, int? format, FactorValues factors)
    {
        using var insert = new Command(
            $"INSERT INTO [{PriceCatalog.OwnerTable}] ([{PriceCatalog.Owner}], [{ObjectTraits.Format}], [{PriceCatalog.Price}], {Factors.ColumnsSql()}) " +
            $"VALUES (?, ?, ?, {Factors.PlaceholdersSql()})", connection);
        insert.Parameters.Add("?", OleDbType.VarWChar).Value = name;
        insert.Parameters.Add("?", OleDbType.Integer).Value = format.HasValue ? format.Value : DBNull.Value;
        insert.Parameters.Add("?", OleDbType.Currency).Value = 12.34m;
        factors.AddParameters(insert);
        insert.ExecuteNonQuery();
        using var identity = new Command("SELECT @@IDENTITY", connection);
        return Convert.ToInt32(identity.ExecuteScalar());
    }

    [Theory]
    [InlineData(1)]
    [InlineData(201)]
    public void Очистка_читает_формат_пакетно_и_пишет_историю_одним_соединением(int count)
    {
        _db.Repo.EnsureFactorColumns();
        var factors = Factors.All.Aggregate(FactorValues.Empty, (values, factor) => values.With(factor, factor.Index + 1d));
        var ids = new List<int>();
        using (var seed = Open())
        {
            for (var i = 0; i < count; i++)
                ids.Add(Seed(seed, "Очистка " + i, Measures.Length.Format, factors));
        }

        const int blockId = 123;
        var opened = DbCounter.OpenedOnThisThread;
        var queries = DbCounter.QueriesOnThisThread;
        Repo.DropMeaninglessFactors(ids.Concat(ids).Append(0).Append(-1), blockId);
        Assert.Equal(1L, DbCounter.OpenedOnThisThread - opened);
        Assert.Equal((long)((count + 199) / 200 + 2 * count), DbCounter.QueriesOnThisThread - queries);

        using var connection = Open();
        foreach (var table in new[] { PriceCatalog.OwnerTable, PriceCatalog.Archive })
        {
            var history = table == PriceCatalog.Archive;
            using var command = new Command(
                $"SELECT [{PriceCatalog.Owner}], [{PriceCatalog.Price}], {Factors.ColumnsSql()}" +
                (history ? $", [{PriceCatalog.Block}], [{PriceCatalog.Moment}], [{Operators.Column}]" : "") +
                $" FROM [{table}]" + (history ? "" : $" WHERE [ID] IN ({string.Join(",", ids)})"), connection);
            using var reader = command.ExecuteReader();
            var names = new HashSet<string>();
            while (reader.Read())
            {
                Assert.True(names.Add(reader[PriceCatalog.Owner].ToString()!));
                Assert.Equal(12.34m, Convert.ToDecimal(reader[PriceCatalog.Price]));
                Assert.Equal(3d, FactorValues.Read(reader)[Factors.MassLength]);
                Assert.Null(FactorValues.Read(reader)[Factors.MassArea]);
                Assert.Null(FactorValues.Read(reader)[Factors.MassVolume]);
                if (history)
                {
                    Assert.Equal(blockId, Convert.ToInt32(reader[PriceCatalog.Block]));
                    Assert.Equal(0L, Convert.ToDateTime(reader[PriceCatalog.Moment]).Ticks % TimeSpan.TicksPerMinute);
                    Assert.Equal(Operators.CurrentValue, reader[Operators.Column]);
                }
            }

            Assert.Equal(count, names.Count);
        }

        // Повторная очистка не создаёт лишних записей истории и не обновляет справочник.
        queries = DbCounter.QueriesOnThisThread;
        Repo.DropMeaninglessFactors(ids, blockId);
        Assert.Equal((long)((count + 199) / 200), DbCounter.QueriesOnThisThread - queries);
    }

    [Fact]
    public void Неизвестный_формат_и_применимые_коэффициенты_остаются_без_записи_истории()
    {
        _db.Repo.EnsureFactorColumns();
        var unknownFactors = FactorValues.Empty.With(Factors.MassArea, 2d);
        var validFactors = FactorValues.Empty.With(Factors.MassLength, 3d);
        int unknown, valid, empty;
        using (var seed = Open())
        {
            unknown = Seed(seed, "Формат не задан", null, unknownFactors);
            valid = Seed(seed, "Применимый", Measures.Length.Format, validFactors);
            empty = Seed(seed, "Без коэффициентов", Measures.Length.Format, FactorValues.Empty);
        }

        var queries = DbCounter.QueriesOnThisThread;
        var opened = DbCounter.OpenedOnThisThread;
        Repo.DropMeaninglessFactors(new[] { unknown, valid, empty });
        Assert.Equal(1L, DbCounter.QueriesOnThisThread - queries);
        Assert.Equal(1L, DbCounter.OpenedOnThisThread - opened);
        Assert.Equal(2d, _db.Repo.FactorsOfName("Формат не задан")!.Value[Factors.MassArea]);
        Assert.Equal(3d, _db.Repo.FactorsOfName("Применимый")!.Value[Factors.MassLength]);
        using var connection = Open();
        using var archive = new Command($"SELECT COUNT(*) FROM [{PriceCatalog.Archive}]", connection);
        Assert.Equal(0, Convert.ToInt32(archive.ExecuteScalar()));
    }
}
