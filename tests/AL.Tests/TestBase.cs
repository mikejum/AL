using System;
using System.Collections.Generic;
using System.Data.OleDb;
using System.IO;
using AL.Data;
using Microsoft.Extensions.Options;

namespace AL.Tests;

/// <summary>
/// БАЗА ДЛЯ ОДНОГО ТЕСТА. Тесты работают с настоящей базой Access — иначе проверять нечего:
/// вся суть Системы живёт в запросах и обходах репозитория, и подделка репозитория проверяла
/// бы пустоту.
///
/// Каждому тесту — СВОЯ КОПИЯ эталона во временной папке: тесты не мешают друг другу, а
/// рабочая база пользователя не участвует вовсе. Копия удаляется по окончании теста.
/// </summary>
public sealed class TestBase : IDisposable
{
    private readonly string _dir;

    public TestBase()
    {
        _dir = Path.Combine(Path.GetTempPath(), "AL.Tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_dir);

        var file = Path.Combine(_dir, "base.accdb");
        File.Copy(Path.Combine(AppContext.BaseDirectory, "base.test.accdb"), file);

        var options = new DatabaseOptions
        {
            Provider = "Microsoft.ACE.OLEDB.12.0",
            Path = file,
            Tables = new Dictionary<string, ReferenceTableOptions>
            {
                ["Subjects"] = new()
                {
                    TableName = "Справочник субъектов",
                    IdColumn = "ID",
                    UniqueColumn = "Имя",
                    ReferencedByTable = "Объекты",
                    ReferencedByColumn = "Субъект"
                },
                ["Objects"] = new()
                {
                    TableName = "Справочник объектов",
                    IdColumn = "ID",
                    UniqueColumn = "Название",
                    ReferencedByTable = "Объекты",
                    ReferencedByColumn = "Объект"
                }
            }
        };

        DbOptions = options;
        Repo = new AccessReferenceRepository(Options.Create(options));

        // ЧИСТЫЙ ЛИСТ. Эталон и так пуст, но очистка страхует от того, что в него однажды
        // попадут чужие данные: тест обязан начинаться с известного состояния.
        Repo.ClearAllData();

        // Субъект, от имени которого ведётся учёт: после очистки он один и зовётся «Я сам».
        Me = Convert.ToInt32(Repo.FindId("Справочник субъектов", "Имя", "Я сам")
                             ?? throw new InvalidOperationException("в эталоне нет субъекта «Я сам»"));
    }

    /// <summary>Настройки базы — для моделей окон, которые строятся по ним (справочники).</summary>
    public DatabaseOptions DbOptions { get; }

    /// <summary>Репозиторий на копии эталона — то же, чем пользуется программа.</summary>
    public IReferenceRepository Repo { get; }

    /// <summary>Текущий субъект («Я сам»).</summary>
    public int Me { get; }

    /// <summary>
    /// Завести субъекта и вернуть его номер. Признак половины в базе зовётся «Свой» (в
    /// единственном числе); «Свои» — это лишь заголовок столбца в окне (см. SubjectSide).
    /// По умолчанию заводим ЧУЖОГО: контрагент сделки в тестах обычно сторонний.
    /// </summary>
    public int AddSubject(string name, bool own = false)
        => Repo.InsertReturningId("Справочник субъектов",
            new Dictionary<string, object?> { ["Имя"] = name, [SubjectSide.Column] = own });

    /// <summary>
    /// КЛЮЧИ ВСЕХ ЖИВЫХ ОБЪЕКТОВ. Поиск по образцу отдаёт ОДИН объект и предпочитает фактический,
    /// а тесту случается смотреть и на то, что стои́т рядом, — например, на обязательство отдать
    /// при сохранившейся вещи. Единственное место, где тест читает таблицу напрямую.
    /// </summary>
    public IReadOnlyList<int> LiveObjectIds()
    {
        var ids = new List<int>();
        using var conn = new OleDbConnection($"Provider={DbOptions.Provider};Data Source={DbOptions.Path}");
        conn.Open();
        using var cmd = new OleDbCommand(
            "SELECT [ID] FROM [Объекты] WHERE [Дата выбытия] IS NULL ORDER BY [ID]", conn);
        using var r = cmd.ExecuteReader();
        while (r.Read())
        {
            ids.Add(Convert.ToInt32(r["ID"]));
        }

        return ids;
    }

    /// <summary>
    /// НОМЕР ОПЕРАЦИИ, СОЗДАВШЕЙ ОБЪЕКТ (приходная фаза, 0 — такой нет). Нужен там, где проверяется,
    /// какими именно служебными операциями Система разложила действие: скажем, основание сперва
    /// авто-разделяется, и лишь потом авто-изменение вписывает в половину резерв.
    /// </summary>
    public int OperationThatCreated(int objectId)
    {
        using var conn = new OleDbConnection($"Provider={DbOptions.Provider};Data Source={DbOptions.Path}");
        conn.Open();
        using var cmd = new OleDbCommand(
            "SELECT o.[Номер операции] FROM (([Группы] AS g " +
            "INNER JOIN [Фаза] AS f ON g.[Фаза] = f.[ID]) " +
            "INNER JOIN [Операции] AS o ON f.[Операция] = o.[ID]) " +
            "WHERE g.[Объект] = ? AND f.[Расход] = False", conn);
        cmd.Parameters.Add("?", OleDbType.Integer).Value = objectId;
        var value = cmd.ExecuteScalar();
        return value is null or DBNull ? 0 : Convert.ToInt32(value);
    }

    /// <summary>
    /// ВКЛЮЧИТЬ РЕЗЕРВИРОВАНИЕ НА ВРЕМЯ ТЕСТА (параметр системы, по умолчанию выключен — решение
    /// пользователя, 17.09.2026): <c>using var _ = TestBase.ReserveOn();</c>. Прежнее значение
    /// возвращается при выходе. Класс с таким тестом — в коллекции «Настройки программы».
    /// </summary>
    public static IDisposable ReserveOn()
    {
        var was = AL.Services.UserSettings.Current.ReserveEnabled;
        AL.Services.UserSettings.Current.ReserveEnabled = true;
        return new Restore(() => AL.Services.UserSettings.Current.ReserveEnabled = was);
    }

    private sealed class Restore(Action undo) : IDisposable
    {
        public void Dispose() => undo();
    }

    public void Dispose()
    {
        // Дежурное соединение репозитория держит файл – отпускаем, иначе папка не удалится.
        (Repo as IDisposable)?.Dispose();

        try
        {
            Directory.Delete(_dir, recursive: true);
        }
        catch
        {
            // Файл мог остаться заперт провайдером — временную папку подчистит система.
        }
    }
}
