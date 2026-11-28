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
        // Как при запуске приложения: единицы относятся к базе текущего теста,
        // а не к уже закрытой базе предыдущей проверки.
        UnitShow.Invalidate();
        UnitShow.Init(Repo);

        // ВВОД «ДОБАВИТЬ» – ПРЕЖНИМИ ПОЛЯМИ ИЗМЕРИТЕЛЕЙ (ветка units, 05.10.2026): галочка «Число + Ед.» живёт в
        // настоящем settings.json пользователя; только в памяти, без записи. Тесты двух полей включают её сами.
        AL.Services.UserSettings.Current.NumberUnitMode = false;

        // «ПРИНУДИТЕЛЬНЫЙ РАСЧЁТ ТРУДОВОЙ СТОИМОСТИ» – СНЯТ (07.10.2026): галочка тоже живёт в settings.json пользователя (умолчание
        // с 01.10.2026 – включена), и при ней всякая запись без «Работа выполнена» отказывала – так падали тесты «Изменить» и
        // ReserveDragToAddTests по чужой причине. Тесты самой галочки включают её сами.
        AL.Services.UserSettings.Current.ForceCostCalculation = false;
        // «Выборка по запросу» (09.10.2026) – тоже из настоящего settings.json: при поставленном списки окон выбора открываются пустыми.
        AL.Services.UserSettings.Current.LoadOnDemand = false;
        // Последний режим итога «Трассировки» (19.10.2026) – из прошлого теста не тянется: запомненная «Сеть» открыла бы окно поверх итога.
        AL.Services.UserSettings.Current.ViewModeByReport.Remove("Трассировка: режим итога");
        // СИСТЕМНОЕ ВРЕМЯ (09.10.2026): у пользователя в «Параметрах системы» может стоять своё время (было 10.09.2026 18:29) –
        // «сейчас» окон уходило на месяц назад, засеянный тестом объект в списки не попадал (тесты окон выбора, PageCacheTests).
        AL.Services.AppClock.UseSystemTime = true;
        AL.Data.LabourTool.ObjectId = null;   // орудие «Работы выполнена» (27.10.2026) – статическое, от прошлого теста не остаётся
        AL.Data.LabourTool.DisplayName = string.Empty;

        // Субъект, от имени которого ведётся учёт: после очистки он один и зовётся «Я сам».
        Me = Convert.ToInt32(Repo.FindId("Справочник субъектов", "Имя", "Я сам")
                             ?? throw new InvalidOperationException("в эталоне нет субъекта «Я сам»"));
    }

    /// <summary>Настройки базы — для моделей окон, которые строятся по ним (справочники).</summary>
    public DatabaseOptions DbOptions { get; }

    /// <summary>
    /// Прямые подключения тестов используют те же настройки ACE, что и репозиторий.
    /// Отключение OLE DB Services предотвращает ошибку COM statistics у ACE при параллельных
    /// тестах и соответствует ConnectionString рабочего репозитория.
    /// </summary>
    public string ConnectionString => $"Provider={DbOptions.Provider};Data Source={DbOptions.Path};OLE DB Services=-4;";

    /// <summary>Репозиторий на копии эталона — то же, чем пользуется программа.</summary>
    public IReferenceRepository Repo { get; }

    /// <summary>Текущий субъект («Я сам»).</summary>
    public int Me { get; }

    /// <summary>
    /// Завести субъекта и вернуть его номер. Группа в базе — число «Группа» (0 свой, 1 чужой,
    /// 2 работник; см. SubjectSide). По умолчанию заводим ЧУЖОГО: контрагент сделки в тестах
    /// обычно сторонний.
    /// </summary>
    public int AddSubject(string name, bool own = false)
        => AddSubject(name, own ? SubjectSide.OwnTab : SubjectSide.OtherTab);

    /// <summary>Завести субъекта заданной группы (0 свой, 1 чужой, 2 работник).</summary>
    public int AddSubject(string name, int group)
        => Repo.InsertReturningId("Справочник субъектов",
            new Dictionary<string, object?> { ["Имя"] = name, [SubjectSide.Column] = group });

    /// <summary>
    /// КЛЮЧИ ВСЕХ ЖИВЫХ ОБЪЕКТОВ. Поиск по образцу отдаёт ОДИН объект и предпочитает фактический,
    /// а тесту случается смотреть и на то, что стои́т рядом, — например, на обязательство отдать
    /// при сохранившейся вещи. Единственное место, где тест читает таблицу напрямую.
    /// </summary>
    public IReadOnlyList<int> LiveObjectIds()
    {
        var ids = new List<int>();
        using var conn = new OleDbConnection(ConnectionString);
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
        using var conn = new OleDbConnection(ConnectionString);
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
    public static IDisposable ReserveOn() => Reserve(true);

    /// <summary>
    /// РЕЗЕРВИРОВАНИЕ ВКЛЮЧЕНО ЛИБО ВЫКЛЮЧЕНО НА ВРЕМЯ ТЕСТА – явно: без этого тест берёт параметр из
    /// настоящих настроек пользователя (settings.json) и его итог зависит от них (02.10.2026).
    /// </summary>
    public static IDisposable Reserve(bool on)
    {
        var was = AL.Services.UserSettings.Current.ReserveEnabled;
        AL.Services.UserSettings.Current.ReserveEnabled = on;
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
