using System.Data.OleDb;
using System.IO;
using AL.Data;
using AL.Services;
using AL.Views;
using Xunit;
using Xunit.Abstractions;

namespace AL.Tests;

/// <summary>
/// ТЕСТ 470 – РЕГИСТРАЦИЯ В СИСТЕМЕ (решения пользователя, 24.10.2026): таблица «Операторы» (пароль – хэшем с солью), поле
/// «Оператор» у объектов и строк «Архива цен», ветвь «Операторы» в отчётах, отбор «Оператор» в «Все объекты», окно «Войти в
/// Систему» и контроль внешних изменений базы (отпечаток данных, журнал).
/// </summary>
[Collection("Настройки программы")]
public sealed class OperatorsTests : IDisposable
{
    private readonly TestBase _db;
    private readonly ITestOutputHelper _out;
    private int _step;

    public OperatorsTests(ITestOutputHelper output)
    {
        _db = new TestBase();
        _out = output;
        Operators.CurrentId = null;
    }

    public void Dispose()
    {
        Operators.CurrentId = null;
        Operators.CurrentLogin = string.Empty;
        _db.Dispose();
    }

    private static readonly IReadOnlyList<PhaseValueData> NoValues = Array.Empty<PhaseValueData>();

    private int CatalogRef(string name)
        => _db.Repo.FindId("Справочник объектов", "Название", name) is { } id
            ? Convert.ToInt32(id)
            : _db.Repo.InsertReturningId("Справочник объектов", new Dictionary<string, object?> { ["Название"] = name });

    private void Add(string name, int qty)
    {
        var n = DateTime.Now.AddMinutes(-30 + _step++);
        var m = new DateTime(n.Year, n.Month, n.Day, n.Hour, n.Minute, 0);
        _db.Repo.AddObjectsWithMerge(_db.Me, null, m, new[] { new ObjectAddData(CatalogRef(name), m, qty, null, null, 0d) }, NoValues, NoValues);
    }

    private object? Scalar(string sql)
    {
        using var conn = new OleDbConnection(_db.ConnectionString);
        conn.Open();
        using var cmd = new OleDbCommand(sql, conn);
        return cmd.ExecuteScalar();
    }

    private void Exec(string sql)
    {
        using var conn = new OleDbConnection(_db.ConnectionString);
        conn.Open();
        using var cmd = new OleDbCommand(sql, conn);
        cmd.ExecuteNonQuery();
    }

    [Fact]
    public void Очистка_данных_удаляет_логины_и_пароли_операторов()
    {
        _db.Repo.RegisterOperator("Оператор очистки", "тестовый пароль");
        Add("Удаляемый объект", 2);
        _db.Repo.ClearAllData();
        Assert.Empty(_db.Repo.GetOperatorLogins());
        Assert.Null(_db.Repo.CheckOperator("Оператор очистки", "тестовый пароль"));
        Assert.Empty(_db.LiveObjectIds());
    }

    [Fact]
    public void а_Пароль_хэшем_с_солью()
    {
        var h1 = Operators.Hash("секрет");
        var h2 = Operators.Hash("секрет");
        Assert.NotEqual(h1, h2);   // соль случайная
        Assert.DoesNotContain("секрет", h1);
        Assert.True(Operators.Verify("секрет", h1));
        Assert.False(Operators.Verify("Секрет", h1));
        Assert.False(Operators.Verify("секрет", "мусор"));
    }

    [Fact]
    public void б_Регистрация_и_вход()
    {
        var anna = _db.Repo.RegisterOperator("Анна", "1");
        _db.Repo.RegisterOperator("Борис", string.Empty);   // пароль может быть пустым
        Assert.Equal(new[] { "Анна", "Борис" }, _db.Repo.GetOperatorLogins());
        Assert.Throws<InvalidOperationException>(() => _db.Repo.RegisterOperator("анна", "2"));   // без учёта регистра

        Assert.Equal(anna.Id, _db.Repo.CheckOperator("АННА", "1")!.Id);
        Assert.Null(_db.Repo.CheckOperator("Анна", "2"));
        Assert.Null(_db.Repo.CheckOperator("Вера", "1"));
        Assert.NotNull(_db.Repo.CheckOperator("Борис", string.Empty));

        // В базе – хэш, не пароль.
        var stored = Scalar("SELECT [Пароль] FROM [Операторы] WHERE [Логин] = 'Анна'")?.ToString();
        Assert.StartsWith("pbkdf2$", stored);
    }

    [Fact]
    public void в_Оператор_у_объекта_и_строки_архива_цен()
    {
        Add("До входа", 1);
        var anna = _db.Repo.RegisterOperator("Анна", "1");
        Operators.CurrentId = anna.Id;
        Add("Гвоздь", 5);
        Add("Гвоздь", 3);   // авто-соединение – служебная операция тоже с оператором
        _db.Repo.SetNamePrice(CatalogRef("Гвоздь"), 10m, DateTime.Now);

        Assert.True(Scalar("SELECT o.[Оператор] FROM [Объекты] AS o INNER JOIN [Справочник объектов] AS s ON o.[Объект] = s.[ID] "
                           + "WHERE s.[Название] = 'До входа'") is DBNull);
        Assert.Equal(0, Convert.ToInt32(Scalar("SELECT COUNT(*) FROM [Объекты] AS o INNER JOIN [Справочник объектов] AS s ON o.[Объект] = s.[ID] "
                                               + $"WHERE s.[Название] = 'Гвоздь' AND (o.[Оператор] Is Null OR o.[Оператор] <> {anna.Id})")));
        Assert.Equal(anna.Id, Convert.ToInt32(Scalar("SELECT TOP 1 [Оператор] FROM [Архив цен] WHERE [Название] = 'Гвоздь'")));
    }

    [Fact]
    public void г_Ветвь_Операторы_в_отчёте_и_отбор_Все_объекты()
    {
        var anna = _db.Repo.RegisterOperator("Анна", "1");
        var boris = _db.Repo.RegisterOperator("Борис", "2");
        Operators.CurrentId = anna.Id;
        Add("Стол", 1);
        Operators.CurrentId = boris.Id;
        Add("Стул", 2);
        Operators.CurrentId = null;
        Add("Шкаф", 1);

        Assert.Equal(new[] { "Анна", "Борис" }, _db.Repo.GetCharacteristicValues("Объект", Operators.Field));

        var byName = new CharacteristicKey("Объект", "Название");
        var op = new CharacteristicKey("Объект", Operators.Field);
        var data = _db.Repo.GetBalanceData(new[] { _db.Me }, DateTime.Now.AddDays(1), new[] { byName, op }, planned: null);
        var rows = data.Rows.Cast<System.Data.DataRow>()
            .Select(r => (Name: r[CharacteristicKey.ColumnKey("Объект", "Название")]?.ToString()?.Trim(), Op: r[CharacteristicKey.ColumnKey("Объект", Operators.Field)]?.ToString()))
            .Distinct().ToList();
        foreach (var r in rows) { _out.WriteLine($"{r.Name} | {r.Op}"); }
        Assert.Contains(("Стол", "Анна"), rows);
        Assert.Contains(("Стул", "Борис"), rows);
        Assert.Contains(("Шкаф", string.Empty), rows);

        var vm = ObjectListTestFactory.All(_db.Repo, new MainHost.StateStub { CurrentSubjectId = _db.Me },
            new MainHost.DialogStub(), new MainHost.ShellStub());
        Assert.True(vm.ShowsOperatorFilter);
        vm.Activate();
        Assert.Equal(new[] { string.Empty, "Анна", "Борис" }, vm.OperatorChoices);   // «все» – пустой пункт
        List<string> Names() => vm.View!.Cast<System.Data.DataRowView>()
            .Select(r => r["Название"]?.ToString()?.Trim() ?? string.Empty).Distinct().OrderBy(s => s).ToList();

        Assert.Contains("Шкаф", Names());
        vm.FilterOperator = "Борис";
        Assert.True(vm.OperatorFilterChanged);
        Assert.Equal(new[] { "Стул" }, Names());
        vm.ResetFiltersCommand.Execute(null);
        Assert.Equal(string.Empty, vm.FilterOperator);
        Assert.Contains("Стол", Names());

        // В прочих списках отбора нет.
        Assert.False(new AL.ViewModels.CurrentObjectsViewModel(_db.Repo, new MainHost.StateStub { CurrentSubjectId = _db.Me },
            new MainHost.DialogStub(), new MainHost.ShellStub()).ShowsOperatorFilter);
    }

    [Fact]
    public void д_Отпечаток_данных()
    {
        Add("Гвоздь", 5);
        var a = _db.Repo.ComputeFingerprint();
        Assert.Empty(_db.Repo.ComputeFingerprint().DifferencesFrom(a));

        // Пустой столбец и пустая таблица (так Система дополняет схему при открытии) отпечатка не меняют.
        Exec("ALTER TABLE [Объекты] ADD COLUMN [Пробный] TEXT(50)");
        Exec("CREATE TABLE [Пробная] ([ID] COUNTER PRIMARY KEY, [Текст] TEXT(50))");
        Assert.Empty(_db.Repo.ComputeFingerprint().DifferencesFrom(a));

        // Правка значения – изменение; число строк то же.
        Exec("UPDATE [Объекты] SET [Количество] = 7");
        var diff = _db.Repo.ComputeFingerprint().DifferencesFrom(a);
        _out.WriteLine(string.Join("\n", diff));
        Assert.Contains(diff, d => d.StartsWith("«Объекты»: изменены значения", StringComparison.Ordinal));
    }

    [Fact]
    public void е_Контроль_внешних_изменений_и_журнал()
    {
        var path = _db.Repo.ResolvedDbPath;
        foreach (var f in Directory.GetFiles(UserSettings.SettingsDirectory, "dbguard-*.dat"))
        {
            File.Delete(f);
        }

        Add("Гвоздь", 5);
        Assert.False(DbGuard.CheckAtStartup(_db.Repo));   // первое открытие – наблюдение начинается
        Add("Гвоздь", 1);                                  // запись самой программы
        DbGuard.Close();
        Assert.False(DbGuard.CheckAtStartup(_db.Repo));   // ничего вне программы
        Assert.Empty(DbGuard.Journal(path));
        DbGuard.Close();

        Exec("UPDATE [Объекты] SET [Количество] = 20");
        Assert.False(DbGuard.CheckAtStartup(_db.Repo, freshDatabase: true));
        Assert.Empty(DbGuard.Journal(path)); // исходная база новой сборки заняла прежний путь
        DbGuard.Close();

        Assert.False(DbGuard.CheckAtStartup(_db.Repo));
        _db.Repo.ClearAllData();
        DbGuard.ClearJournal(path);
        DbGuard.Close(databaseCleared: true);
        _db.Repo.GetMeasureUnits(); // Служебные таблицы восстанавливаются при обращении к очищенной базе.
        Assert.False(DbGuard.CheckAtStartup(_db.Repo));
        Assert.Empty(DbGuard.Journal(path));
        Add("Гвоздь", 5);
        DbGuard.Close();

        Exec("UPDATE [Объекты] SET [Количество] = 99");     // внешнее изменение
        Assert.True(DbGuard.CheckAtStartup(_db.Repo));
        var entry = Assert.Single(DbGuard.Journal(path));
        Assert.Equal(DbGuard.ExternalChange, entry.Message);
        Assert.Contains("«Объекты»", entry.Note);

        // Аварийное завершение: повторное открытие без закрытия – запись без сообщения.
        Assert.False(DbGuard.CheckAtStartup(_db.Repo));
        Assert.Equal(DbGuard.CrashNote, DbGuard.Journal(path)[0].Message);
        DbGuard.Close();

        // Файл состояния зашифрован – логина базы и текста журнала в нём не видно.
        var raw = File.ReadAllText(Directory.GetFiles(UserSettings.SettingsDirectory, "dbguard-*.dat").Single());
        Assert.DoesNotContain("Объекты", raw);
    }

    [Fact]
    public void ж_Окно_входа()
    {
        _db.Repo.RegisterOperator("Анна", "1");
        UiThread.Run(() =>
        {
            var dialog = new MainHost.DialogStub();
            var shell = new MainHost.ShellStub();
            var panel = new LoginPanel(_db.Repo, dialog, shell);
            Assert.Equal(LoginPanel.LoginTitle, panel.Title);

            // Стрелки – по строкам формы; кнопка слева – «Покинуть Систему» (замечания пользователя, 24.10.2026).
            Assert.Same(panel.PasswordBox, panel.ArrowTarget(panel.LoginBox, System.Windows.Input.Key.Down));
            Assert.Same(panel.LoginBox, panel.ArrowTarget(panel.PasswordBox, System.Windows.Input.Key.Up));
            Assert.Null(panel.ArrowTarget(panel.LoginBox, System.Windows.Input.Key.Up));
            Assert.Equal("Покинуть Систему", panel.ExitButtonText);

            panel.LoginBox.Text = "Анна";
            panel.PasswordBox.Password = "2";
            Assert.False(panel.TryEnter());
            Assert.Equal(LoginPanel.WrongPassword, dialog.Messages.Last());
            Assert.Null(Operators.CurrentId);

            panel.LoginBox.Text = "Вера";
            Assert.Equal(LoginPanel.RegisterTitle, panel.Title);
            panel.PasswordBox.Password = "3";

            // Новый логин – вопрос (решение пользователя, 24.10.2026): «Нет» – ничего не записано, окно остаётся.
            dialog.Answer = false;
            Assert.False(panel.TryEnter());
            Assert.Equal(LoginPanel.RegisterQuestion, dialog.Questions.Last());
            Assert.Null(_db.Repo.FindOperator("Вера"));
            Assert.Null(Operators.CurrentId);

            dialog.Answer = true;
            Assert.True(panel.TryEnter());
            Assert.Equal("Вера", Operators.CurrentLogin);
            Assert.Equal(_db.Repo.FindOperator("Вера")!.Id, Operators.CurrentId);
            Assert.Equal(new[] { "Анна", "Вера" }, _db.Repo.GetOperatorLogins());
        });
    }
}
