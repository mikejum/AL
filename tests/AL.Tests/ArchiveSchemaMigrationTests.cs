using System;
using System.Collections.Generic;
using System.Data.OleDb;
using AL.Data;
using Microsoft.Extensions.Options;
using Xunit;

namespace AL.Tests;

/// <summary>
/// СХЕМА «АРХИВА ЦЕН» (решение пользователя, 13.09.2026): столбец «Момент регистрации» зовётся
/// «Зарегистрировано», добавлена ссылка на блок «Блок». В эталоне так уже есть, а у баз на руках —
/// старый вид: Система обязана перестроить архив сама при первом обращении, не потеряв моментов,
/// и переименовать строку реестра «Порядок полей» (по ней окно ставит столбцы).
/// </summary>
public sealed class ArchiveSchemaMigrationTests : IDisposable
{
    private readonly TestBase _db;

    public ArchiveSchemaMigrationTests() => _db = new TestBase();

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

    private bool HasColumn(string name)
    {
        using var conn = Open();
        using var cmd = new OleDbCommand($"SELECT [{name}] FROM [Архив цен]", conn);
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
    public void Эталон_уже_в_новом_виде()
    {
        Assert.True(HasColumn(PriceCatalog.Moment));
        Assert.True(HasColumn(PriceCatalog.Block));
        Assert.False(HasColumn(PriceCatalog.LegacyMoment));
    }

    [Fact]
    public void Старый_архив_перестраивается_с_моментами_и_порядком_полей()
    {
        var moment = new DateTime(2026, 2, 1, 12, 30, 0);
        _db.Repo.ArchivePrice("Болт", 20m, null, null, moment);

        // Возвращаем архив к старому виду: «Момент регистрации» с моментами, без «Блока»; реестр порядка — по-старому.
        Run("ALTER TABLE [Архив цен] ADD COLUMN [Момент регистрации] DATETIME");
        Run("UPDATE [Архив цен] SET [Момент регистрации] = [Зарегистрировано]");
        Run("ALTER TABLE [Архив цен] DROP COLUMN [Зарегистрировано]");
        Run("ALTER TABLE [Архив цен] DROP COLUMN [Блок]");
        Run("UPDATE [Порядок полей] SET [Поле] = 'Момент регистрации' WHERE [Таблица] = 'Архив цен' AND [Поле] = 'Зарегистрировано'");
        Assert.False(HasColumn(PriceCatalog.Moment));

        // Первое же обращение новой Системы перестраивает архив.
        using var repo = new AccessReferenceRepository(Options.Create(_db.DbOptions));
        repo.FactorsOfName("Болт");

        Assert.True(HasColumn(PriceCatalog.Moment));
        Assert.True(HasColumn(PriceCatalog.Block));
        Assert.False(HasColumn(PriceCatalog.LegacyMoment));

        using var conn = Open();
        using (var cmd = new OleDbCommand("SELECT [Зарегистрировано] FROM [Архив цен] WHERE [Название] = 'Болт'", conn))
        {
            Assert.Equal(moment, Convert.ToDateTime(cmd.ExecuteScalar()));
        }

        // ACE ВИДИТ ЧУЖУЮ ЗАПИСЬ НЕ СРАЗУ: реестр переименован соединением миграции, а читается
        // другим соединением, и под нагрузкой полного прогона оно секунды видит прежнее состояние
        // (тест падал только в полном прогоне). Ждём, но не дольше 10 секунд.
        var order = repo.GetFieldOrder(PriceCatalog.Archive);
        for (var wait = 0; wait < 20 && !order.ContainsKey(PriceCatalog.Moment); wait++)
        {
            System.Threading.Thread.Sleep(500);
            order = repo.GetFieldOrder(PriceCatalog.Archive);
        }

        Assert.True(order.ContainsKey(PriceCatalog.Moment));
        Assert.False(order.ContainsKey(PriceCatalog.LegacyMoment));
    }
}
