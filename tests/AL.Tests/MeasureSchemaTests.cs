using System.Data.OleDb;
using AL.Data;
using Xunit;

namespace AL.Tests;

/// <summary>
/// ТЕСТ 113 (этап 2 «новых измерителей», 27.09.2026). Перечень измерителей и схема базы.
/// а) в перечне шесть измерителей в порядке К, М, Н, О, Д, П; «Фт» 1…6; новые — дробные, как масса;
/// б) эталон несёт столбцы всех измерителей в «Объектах» и «Фифо» (и служебная схема — тоже);
/// в) базе без этих столбцов они заводятся при первом обращении, значения прежних не трогаются;
/// г) величины читаются и пишутся по всем измерителям (Amounts), а измеритель по числам и
///    SQL-отбор по типу узнают новые столбцы.
/// </summary>
public sealed class MeasureSchemaTests : IDisposable
{
    private readonly TestBase _db = new();

    public void Dispose()
    {
        _db.Dispose();
        OleDbConnection.ReleaseObjectPool();
    }

    private string ConnectionString => _db.ConnectionString;

    /// <summary>Момент без долей секунды: ACE не принимает дату с ними (см. Sec в репозитории).</summary>
    private static readonly DateTime Moment = new(2026, 9, 27, 10, 0, 0);

    [Fact]
    public void Measures_are_six_in_user_order()
    {
        Assert.Equal(new[] { "К", "М", "Н", "О", "Д", "П" }, Measures.All.Select(m => m.Short));
        Assert.Equal(new[] { 1, 2, 3, 4, 5, 6 }, Measures.All.Select(m => m.Format));
        Assert.Equal(Enumerable.Range(0, 6), Measures.All.Select(m => m.Code));
        Assert.Equal(new[] { "Количество", "Масса", "Сумма", "Объём", "Длина", "Площадь" }, Measures.All.Select(m => m.Column));
        Assert.Equal(new[] { "Количество", "Масса", "Номинал", "Объём", "Длина", "Площадь" }, Measures.All.Select(m => m.LotColumn));

        foreach (var m in new[] { Measures.Volume, Measures.Length, Measures.Area })
        {
            Assert.Equal(4, m.Decimals);
            Assert.Equal(OleDbType.Double, m.DbType);
            Assert.False(m.IsPiece);
            Assert.False(m.IsMoney);
        }

        Assert.Equal(new[] { Measures.Mass, Measures.Volume, Measures.Length, Measures.Area }, Measures.Conserved);
        Assert.Same(Measures.Volume, Measures.ByFormat(4));
        Assert.Same(Measures.Area, Measures.ByColumn("площадь"));
        Assert.Same(Measures.Length, Measures.ByShortOrField("Д"));
        Assert.Equal("объёмный", ObjectTraits.FormatWord(4));
        Assert.DoesNotContain(Measures.ExceptMoneyCode, Measures.All.Select(m => m.Code));
    }

    [Fact]
    public void Etalon_and_schema_have_measure_columns()
    {
        using var conn = new OleDbConnection(ConnectionString);
        conn.Open();
        var columns = DatabaseSchema.Read(conn);

        foreach (var m in Measures.All)
        {
            Assert.Contains(m.Column, columns["Объекты"]);
            Assert.Contains(m.LotColumn, columns[Lots.Table]);
            Assert.Contains(m.Column, DatabaseSchema.Required["Объекты"]);
            Assert.Contains(m.LotColumn, DatabaseSchema.Required[Lots.Table]);
        }

        Assert.Empty(DatabaseSchema.Missing(conn));
    }

    [Fact]
    public void Amounts_read_and_write_all_measures()
    {
        var name = _db.Repo.InsertReturningId("Справочник объектов",
            new System.Collections.Generic.Dictionary<string, object?> { ["Название"] = "Труба" });
        _db.Repo.AddObjectsWithMerge(_db.Me, null, Moment,
            new[] { new ObjectAddData(name, Moment, 3, null, null) },
            Array.Empty<PhaseValueData>(), Array.Empty<PhaseValueData>());
        var id = _db.LiveObjectIds().Single();

        // Длина пишется прямо в столбец (окна её пока не задают — этап 3): измеритель по числам —
        // первый ненулевой в порядке перечня, отбор по типу «протяжённый» находит строку.
        using var conn = new OleDbConnection(ConnectionString);
        conn.Open();
        using (var upd = new OleDbCommand("UPDATE [Объекты] SET [Количество] = NULL, [Длина] = 7.25 WHERE [ID] = ?", conn))
        {
            upd.Parameters.Add("?", OleDbType.Integer).Value = id;
            upd.ExecuteNonQuery();
        }

        using (var cmd = new OleDbCommand($"SELECT {Measures.ColumnsSql()} FROM [Объекты] WHERE [ID] = ?", conn))
        {
            cmd.Parameters.Add("?", OleDbType.Integer).Value = id;
            using var r = cmd.ExecuteReader();
            Assert.True(r.Read());
            var a = Amounts.Read(r);
            Assert.Equal(7.25m, a[Measures.Length]);
            Assert.Null(a[Measures.Qty]);
            Assert.Same(Measures.Length, a.FirstNonZero());
            Assert.Equal(new decimal?[] { null, null, null, null, 3.625m, null },
                Measures.All.Select(m => a.Scale(0.5m)[m]));
        }

        foreach (var (m, expected) in new[] { (Measures.Length, 1), (Measures.Volume, 0), (Measures.Qty, 0) })
        {
            using var cmd = new OleDbCommand(
                $"SELECT COUNT(*) FROM [Объекты] AS o WHERE o.[ID] = ? AND {Measures.TypeWhereSql("o", m)}", conn);
            cmd.Parameters.Add("?", OleDbType.Integer).Value = id;
            Assert.Equal(expected, Convert.ToInt32(cmd.ExecuteScalar()));
        }

        using (var cmd = new OleDbCommand(
                   $"SELECT COUNT(*) FROM [Объекты] AS o WHERE o.[ID] = ? AND {Measures.NotMoneyWhereSql("o")}", conn))
        {
            cmd.Parameters.Add("?", OleDbType.Integer).Value = id;
            Assert.Equal(1, Convert.ToInt32(cmd.ExecuteScalar()));
        }
    }
}
