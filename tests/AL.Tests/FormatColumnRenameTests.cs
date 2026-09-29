using System;
using System.Collections.Generic;
using System.Data.OleDb;
using AL.Data;
using Microsoft.Extensions.Options;
using Xunit;

namespace AL.Tests;

/// <summary>
/// ПЕРЕИМЕНОВАНИЕ «Фр» → «Фт» (решение пользователя, 12.09.2026). В эталоне столбец формата уже
/// зовётся «Фт», но на руках у пользователя базы со старым именем: Система обязана переименовать
/// столбец сама, при первом же обращении, и не потерять значений. Access переименовывать столбцы
/// запросом не умеет — отсюда «завести, перелить, убрать» (`EnsureObjectTraitColumns`).
/// </summary>
public sealed class FormatColumnRenameTests : IDisposable
{
    private readonly TestBase _db;

    public FormatColumnRenameTests() => _db = new TestBase();

    public void Dispose() => _db.Dispose();

    private OleDbConnection Open()
    {
        var conn = new OleDbConnection($"Provider={_db.DbOptions.Provider};Data Source={_db.DbOptions.Path}");
        conn.Open();
        return conn;
    }

    private void Run(string sql)
    {
        using var conn = Open();
        using var cmd = new OleDbCommand(sql, conn);
        cmd.ExecuteNonQuery();
    }

    /// <summary>Есть ли такой столбец у «Справочника объектов».</summary>
    private bool HasColumn(string name)
    {
        using var conn = Open();
        using var cmd = new OleDbCommand($"SELECT [{name}] FROM [Справочник объектов]", conn);
        try
        {
            using var r = cmd.ExecuteReader();
            return true;
        }
        catch (OleDbException)
        {
            return false;
        }
    }

    [Fact]
    public void Старое_имя_столбца_меняется_на_новое_со_значениями()
    {
        var brass = _db.Repo.InsertReturningId("Справочник объектов",
            new Dictionary<string, object?> { ["Название"] = "Латунь" });
        Run($"UPDATE [Справочник объектов] SET [Фт] = 2 WHERE [ID] = {brass}");

        // Возвращаем базу к старому виду: столбец зовётся «Фр», значения при нём.
        Run("ALTER TABLE [Справочник объектов] ADD COLUMN [Фр] INTEGER");
        Run("UPDATE [Справочник объектов] SET [Фр] = [Фт]");
        Run("ALTER TABLE [Справочник объектов] DROP COLUMN [Фт]");
        Assert.False(HasColumn("Фт"));

        // Первое же обращение новой Системы к такой базе переименовывает столбец.
        using var repo = new AccessReferenceRepository(Options.Create(_db.DbOptions));
        Assert.Equal(2, repo.GetObjectTraits(brass).Format);

        Assert.True(HasColumn("Фт"));
        Assert.False(HasColumn("Фр"));
    }
}
