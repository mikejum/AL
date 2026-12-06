using System.Data.OleDb;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using AL.Data;
using AL.Services;
using AL.ViewModels;
using Xunit;
using Xunit.Abstractions;

namespace AL.Tests;

/// <summary>
/// ТЕСТ ПОЛЬЗОВАТЕЛЯ № 67 (19.09.2026). Экспорт и импорт базы.
/// Базу экспортировать, файл скопировать в другую папку, одну из копий испортить удалением
/// случайного поля и последовательно импортировать обе.
/// а) исправный файл загружается (прежняя база остаётся рядом под другим именем), испорченный —
///    нет, с сообщением, и рабочая база после него та же, что была.
///
/// Проверка файла идёт по служебной схеме (<see cref="DatabaseSchema"/>); второй тест следит,
/// чтобы эта схема не разошлась с эталоном.
/// </summary>
[Collection("Настройки программы")]
public sealed partial class DatabaseImportTests : IDisposable
{
    private const string Marker = "Маркер экспорта";

    private readonly TestBase _db;
    private readonly ITestOutputHelper _out;
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "AL.Tests", "import-" + Guid.NewGuid().ToString("N"));

    public DatabaseImportTests(ITestOutputHelper output)
    {
        _db = new TestBase();
        _out = output;
        Directory.CreateDirectory(_dir);
    }

    public void Dispose()
    {
        _db.Dispose();
        OleDbConnection.ReleaseObjectPool();
        try { Directory.Delete(_dir, recursive: true); } catch { /* временная папка */ }
    }

    private sealed class Dialog : IDialogService
    {
        public List<string> Messages { get; } = new();
        public List<string> Errors { get; } = new();
        public bool ConfirmAnswer { get; set; } = true;
        public Action? OnConfirm { get; set; }
        public string? Confirmation { get; private set; }
        public void ShowMessage(string message, string title = "AL") => Messages.Add(message);
        public void ShowError(string message, string title = "Ошибка") => Errors.Add(message);
        public bool Confirm(string message, string title = "Подтверждение")
        {
            Confirmation = message;
            OnConfirm?.Invoke();
            return ConfirmAnswer;
        }
        public string? Prompt(string message, string title = "AL", string initial = "") => null;
    }

    private sealed class State : IAppState
    {
        public event System.ComponentModel.PropertyChangedEventHandler? PropertyChanged { add { } remove { } }
        public string CurrentSubjectName { get; set; } = "Я сам";
        public int? CurrentSubjectId { get; set; }
        public int? LastCounterpartyId { get; set; }
        public string LastCounterpartyName { get; set; } = string.Empty;
        public bool IncludeFutureInReports { get; set; }
        public bool ShowServiceRecords { get; set; }
        public bool AutoPrice { get; set; } = true;
        public bool SyncWithCounterparties { get; set; }
        public bool AutoLoadMail { get; set; }
        public string WriteOffMethod { get; set; } = "ФИФО";
        public bool CompositionForSingleUnit { get; set; }
        public bool CreatePacketFields { get; set; }
        public bool RenameConflictingObjects { get; set; }
        public bool ShowWorkTime { get; set; }
        public int TreeDepth { get; set; } = 10;
        public bool UseSystemTime { get; set; } = true;
        public bool UseCustomTime { get; set; }
        public DateTime CustomNow { get; set; }
        public string CustomNowText { get; set; } = string.Empty;
    }

    private static OleDbConnection Open(string file)
    {
        var conn = new OleDbConnection($"Provider=Microsoft.ACE.OLEDB.12.0;Data Source={file};OLE DB Services=-4;");
        conn.Open();
        return conn;
    }

    private bool HasMarker()
        => _db.Repo.FindId("Справочник субъектов", "Имя", Marker) is not null;

    [Fact]
    public void Отказ_в_первом_сообщении_не_импортирует_и_не_перезапускает()
    {
        var exported = _db.Repo.ExportDatabase(Path.Combine(_dir, "отмена.accdb"));
        _db.Repo.InsertReturningId("Справочник субъектов", new Dictionary<string, object?> { ["Имя"] = Marker });
        var dialog = new Dialog { ConfirmAnswer = false };
        var restarts = new List<string>();
        var vm = new SystemParametersViewModel(new State(), _db.Repo, dialog, restarts.Add);
        UiThread.Run(() => vm.ImportDatabaseFrom(exported));
        Assert.Equal("Импортировать выбранные разделы из файла «отмена.accdb»? "
            + "Резервная копия рабочей базы будет сохранена в той же папке, а программа перезапущена.", dialog.Confirmation);
        Assert.True(HasMarker());
        Assert.Empty(Backups());
        Assert.Empty(restarts);
        Assert.Empty(dialog.Messages);
        Assert.Empty(dialog.Errors);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void После_подтверждения_импорта_часы_держатся_до_перезапуска_и_снимаются_после_ошибки(bool broken)
        => UiThread.Run(() =>
    {
        var file = Path.Combine(_dir, "busy-import.accdb");
        if (broken) File.WriteAllText(file, "Повреждённый файл");
        else file = _db.Repo.ExportDatabase(file);
        var confirmed = false;
        var restarted = false;
        var dialog = new Dialog { OnConfirm = () =>
        {
            Assert.False(UiBusy.IsBusy);
            Assert.Null(System.Windows.Input.Mouse.OverrideCursor);
            confirmed = true;
        }};
        var vm = new SystemParametersViewModel(new State(), _db.Repo, dialog, _ =>
        {
            Assert.True(UiBusy.IsBusy);
            Assert.Same(System.Windows.Input.Cursors.Wait, System.Windows.Input.Mouse.OverrideCursor);
            restarted = true;
        });
        vm.ImportDatabaseFrom(file);
        Assert.True(confirmed);
        Assert.Equal(!broken, restarted);
        if (broken) Assert.Single(dialog.Errors);
        else Assert.Empty(dialog.Errors);
        Assert.False(UiBusy.IsBusy);
        Assert.Null(System.Windows.Input.Mouse.OverrideCursor);
    });

    [Theory]
    [InlineData("objects", "Объекты и операции")]
    [InlineData("balance", "Остатки и обороты")]
    [InlineData("trace", "Трассировка")]
    [InlineData("forms", "Формы")]
    [InlineData("pictures", "Картинки")]
    [InlineData("defaults", "Умолчания")]
    [InlineData("system", "Настройки")]
    public void Тест67_Каждый_раздел_можно_исключить_из_экспорта_и_импорта(string excluded, string title)
    {
        var settings = UserSettings.Current;
        var before = (settings.DatabaseSectionChoices, settings.SavedReports, settings.LastReportSetup,
            settings.SavedTraceReports, settings.ChosenTraceReport, settings.SavedForms,
            settings.OperationDefaults, settings.PicturesDeclined, settings.DefaultPicturesInstalled);
        var pics = Directory.CreateDirectory(ObjectPictures.FolderForDatabase(_db.DbOptions.Path)).FullName;
        const string exported = "Из файла";
        const string local = "Местное";
        const string picture = "Проверка.png";
        void SetSections(string value)
        {
            settings.SavedReports = new() { new() { Name = value } };
            settings.SavedTraceReports = new() { new() { Name = value } };
            settings.SavedForms = new() { new() { Name = value } };
            settings.OperationDefaults = new() { ["проверка"] = value };
            settings.PicturesDeclined = new();
            File.WriteAllText(Path.Combine(pics, picture), value);
        }

        try
        {
            settings.DatabaseSectionChoices = new();
            settings.LastReportSetup = null;
            settings.ChosenTraceReport = null;
            SetSections(exported);
            MainHost.SeedObject(_db);
            var dialog = new Dialog();
            var vm = new SystemParametersViewModel(new State(), _db.Repo, dialog);
            var full = Path.Combine(_dir, "все.accdb");
            var selective = Path.Combine(_dir, "выборочно.accdb");
            UiThread.Run(() => vm.ExportDatabaseTo(full));
            Assert.Empty(dialog.Errors);
            File.Copy(full, selective);
            var choice = Assert.Single(vm.DatabaseSections, row => row.Title == title);
            choice.Export = false;
            UiThread.Run(() => vm.ExportDatabaseTo(selective));
            Assert.Empty(dialog.Errors);
            using (var conn = Open(selective))
            {
                using var cmd = new OleDbCommand("SELECT DISTINCT [Раздел] FROM [AL_Разделы_экспорта] ORDER BY [Раздел]", conn);
                var sections = new List<string>();
                using (var reader = cmd.ExecuteReader())
                    while (reader.Read())
                        sections.Add(reader.GetString(0));
                var keys = new[] { "balance", "defaults", "forms", "objects", "pictures", "report-units", "system", "trace" };
                Assert.Equal(keys.Where(key => key != excluded), sections);

                foreach (var table in new[] { "Объекты", "Операции" })
                {
                    cmd.CommandText = $"SELECT COUNT(*) FROM [{table}]";
                    Assert.Equal(excluded != "objects", Convert.ToInt32(cmd.ExecuteScalar()) > 0);
                }
            }

            _db.Repo.ClearAllData();
            var time = DateTime.Today.AddDays(-1);
            var catalog = _db.Repo.InsertReturningId("Справочник объектов", new Dictionary<string, object?> { ["Название"] = local });
            _db.Repo.AddObjectsWithMerge(_db.Me, null, time, new[] { new ObjectAddData(catalog, time, 1, null, null) },
                Array.Empty<PhaseValueData>(), Array.Empty<PhaseValueData>());
            SetSections(local);
            choice.Import = false;
            UiThread.Run(() => vm.ImportDatabaseFrom(full));
            Assert.Empty(dialog.Errors);
            string Expected(string key) => key == excluded ? local : exported;
            Assert.Equal(excluded != "objects", _db.Repo.FindId("Справочник объектов", "Название", "Образец") is not null);
            Assert.Equal(excluded == "objects", _db.Repo.FindCurrentObjectByCatalog(_db.Me, catalog, allowNegative: false) is not null
                && _db.Repo.FindId("Справочник объектов", "Название", local) is not null);
            Assert.Equal(Expected("balance"), Assert.Single(settings.SavedReports).Name);
            Assert.Equal(Expected("trace"), Assert.Single(settings.SavedTraceReports).Name);
            Assert.Equal(Expected("forms"), Assert.Single(settings.SavedForms).Name);
            Assert.Equal(Expected("defaults"), settings.OperationDefaults["проверка"]);
            Assert.Equal(Expected("pictures"), File.ReadAllText(Path.Combine(pics, picture)));
        }
        finally
        {
            (settings.DatabaseSectionChoices, settings.SavedReports, settings.LastReportSetup,
                settings.SavedTraceReports, settings.ChosenTraceReport, settings.SavedForms,
                settings.OperationDefaults, settings.PicturesDeclined, settings.DefaultPicturesInstalled) = before;
            TraceReportStore.Reload();
            FormStore.Reload();
            settings.Save();
        }
    }

    private string[] Backups()
        => Directory.GetFiles(Path.GetDirectoryName(_db.DbOptions.Path)!, "*_до импорта_*.accdb");

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Снятая_в_таблице_галочка_импорта_сохраняет_показатели_трассировки(bool importReports)
        => UiThread.Run(() =>
        {
            var settings = UserSettings.Current;
            var before = (settings.DatabaseSectionChoices, settings.SavedTraceReports, settings.ChosenTraceReport);
            try
            {
                settings.DatabaseSectionChoices = new();
                settings.ChosenTraceReport = null;
                var old = new SavedTraceReport { Name = "Вещественный состав", UseQuantity = false, UseMass = true };
                settings.SavedTraceReports = new() { old };
                var dialog = new Dialog();
                var vm = new SystemParametersViewModel(new State(), _db.Repo, dialog, _ => { });
                foreach (var row in vm.DatabaseSections) row.Export = row.Title is "Объекты и операции" or "Трассировка";
                var path = Path.Combine(_dir, "старые отчёты.accdb");
                vm.ExportDatabaseTo(path);
                Assert.Empty(dialog.Errors);
                var current = new SavedTraceReport { Name = old.Name, UseQuantity = true, UseMass = true,
                    UseVolume = true, UseLength = true, UseArea = true };
                settings.SavedTraceReports = new() { current };
                var view = new AL.Views.SystemParametersView { DataContext = vm };
                var window = new Window { Content = view, Width = 1100, Height = 800,
                    Left = -10000, Top = -10000, ShowActivated = false, ShowInTaskbar = false };
                try
                {
                    window.Show();
                    view.Tabs.SelectedIndex = 2;
                    UiThread.DoEvents();
                    window.UpdateLayout();
                    var trace = vm.DatabaseSections.Single(row => row.Title == "Трассировка");
                    var check = Assert.Single(UiThread.Find<CheckBox>(view), box => ReferenceEquals(box.DataContext, trace)
                        && BindingOperations.GetBinding(box, CheckBox.IsCheckedProperty)?.Path.Path == nameof(DatabaseSectionChoice.Import));
                    // Соседние столбцы тоже должны менять модель до команды и смены фокуса.
                    var clear = Assert.Single(UiThread.Find<CheckBox>(view), box => ReferenceEquals(box.DataContext, trace)
                        && BindingOperations.GetBinding(box, CheckBox.IsCheckedProperty)?.Path.Path == nameof(DatabaseSectionChoice.Clear));
                    var clearWas = trace.Clear;
                    clear.SetCurrentValue(CheckBox.IsCheckedProperty, !clearWas);
                    Assert.Equal(!clearWas, trace.Clear);
                    clear.SetCurrentValue(CheckBox.IsCheckedProperty, clearWas);
                    check.SetCurrentValue(CheckBox.IsCheckedProperty, false);
                    Assert.False(trace.Import);
                    if (importReports) check.SetCurrentValue(CheckBox.IsCheckedProperty, true);
                    vm.ImportDatabaseFrom(path);
                    Assert.Empty(dialog.Errors);
                    var kept = Assert.Single(settings.SavedTraceReports);
                    Assert.Equal(!importReports, kept.UseQuantity);
                    Assert.True(kept.UseMass);
                    Assert.Equal(!importReports, kept.UseVolume);
                    Assert.Equal(!importReports, kept.UseLength);
                    Assert.Equal(!importReports, kept.UseArea);
                    Assert.Equal(importReports, trace.Import);
                    var tag = AppInstance.IsProgramBase ? string.Empty : AppInstance.Tag;
                    var profile = Path.Combine(UserSettings.SettingsDirectory, tag.Length == 0 ? "settings.json" : $"settings-{tag}.json");
                    var loaded = System.Text.Json.JsonSerializer.Deserialize<UserSettings>(File.ReadAllText(profile))!;
                    Assert.Equal(System.Text.Json.JsonSerializer.Serialize(kept),
                        System.Text.Json.JsonSerializer.Serialize(Assert.Single(loaded.SavedTraceReports)));
                    Assert.Equal(importReports, loaded.DatabaseSectionChoices["trace.Import"]);
                }
                finally { window.Close(); }
            }
            finally
            {
                (settings.DatabaseSectionChoices, settings.SavedTraceReports, settings.ChosenTraceReport) = before;
                TraceReportStore.Reload();
                settings.Save();
            }
        });

    [Fact]
    public void Разделы_переносятся_выборочно_в_том_же_файле()
    {
        var s = UserSettings.Current;
        var before = (s.DatabaseSectionChoices, s.SavedReports, s.LastReportSetup, s.SavedTraceReports,
            s.ChosenTraceReport, s.SavedForms, s.OperationDefaults, s.PicturesDeclined, s.DefaultPicturesInstalled);
        try
        {
            s.DatabaseSectionChoices = new();
            s.SavedReports = new() { new() { Name = "Остатки из файла" } };
            s.LastReportSetup = null;
            s.SavedTraceReports = new() { new() { Name = "Трассировка из файла" } };
            s.ChosenTraceReport = null;
            s.SavedForms = new() { new() { Name = "Форма из файла" } };
            s.OperationDefaults = new() { ["проверка"] = "Из файла" };
            s.PicturesDeclined = new();
            var pics = Directory.CreateDirectory(ObjectPictures.FolderForDatabase(_db.DbOptions.Path)).FullName;
            var bytes = Enumerable.Range(0, 32_001).Select(i => (byte)(i % 251)).ToArray();
            File.WriteAllBytes(Path.Combine(pics, "Картинка.png"), bytes);
            MainHost.SeedObject(_db);
            var local = _db.Repo.RegisterOperator("Местный", "Местный пароль");
            var dialog = new Dialog();
            var vm = new SystemParametersViewModel(new State(), _db.Repo, dialog);
            vm.DatabaseSections[0].Export = false;
            vm.DatabaseSections[2].Export = false;
            var path = Path.Combine(_dir, "разделы.accdb");
            UiThread.Run(() => vm.ExportDatabaseTo(path));
            Assert.Empty(dialog.Errors);
            using (var conn = Open(path))
            using (var cmd = new OleDbCommand("SELECT COUNT(*) FROM [Объекты]", conn))
                Assert.Equal(0, Convert.ToInt32(cmd.ExecuteScalar()));

            s.SavedReports = new();
            s.SavedTraceReports = new() { new() { Name = "Местная трассировка" } };
            s.SavedForms = new() { new() { Name = "Местная форма" } };
            s.OperationDefaults = new();
            File.Delete(Path.Combine(pics, "Картинка.png"));
            File.WriteAllText(Path.Combine(pics, "Местная.png"), "местная");
            vm.DatabaseSections[3].Import = false;
            UiThread.Run(() => vm.ImportDatabaseFrom(path));
            Assert.Empty(dialog.Errors);
            Assert.Equal("Остатки из файла", Assert.Single(s.SavedReports).Name);
            Assert.Equal("Местная трассировка", Assert.Single(s.SavedTraceReports).Name);
            Assert.Equal("Местная форма", Assert.Single(s.SavedForms).Name);
            Assert.Equal("Из файла", s.OperationDefaults["проверка"]);
            Assert.Equal(bytes, File.ReadAllBytes(Path.Combine(pics, "Картинка.png")));
            Assert.False(File.Exists(Path.Combine(pics, "Местная.png")));
            var sizeWithPictures = new FileInfo(path).Length;
            UiThread.Run(() =>
            {
                var view = new AL.Views.SystemParametersView { DataContext = vm };
                view.Tabs.SelectedIndex = 2;
                var window = new Window { Content = view, Width = 1100, Height = 800, Left = -3000, ShowInTaskbar = false };
                window.Show();
                try
                {
                    UiThread.DoEvents();
                    var pictures = vm.DatabaseSections.Single(row => row.Title == "Картинки");
                    var checkbox = Assert.Single(UiThread.Find<CheckBox>(view), box => ReferenceEquals(box.DataContext, pictures)
                        && BindingOperations.GetBinding(box, CheckBox.IsCheckedProperty)?.Path.Path == nameof(DatabaseSectionChoice.Export));
                    Assert.True(checkbox.IsChecked);
                    checkbox.SetCurrentValue(CheckBox.IsCheckedProperty, false);
                    vm.ExportDatabaseTo(path);
                }
                finally
                {
                    window.Close();
                }
            });
            Assert.Empty(dialog.Errors);
            using (var conn = Open(path))
            using (var cmd = new OleDbCommand("SELECT COUNT(*) FROM [AL_Разделы_экспорта] WHERE [Раздел] = 'pictures'", conn))
                Assert.Equal(0, Convert.ToInt32(cmd.ExecuteScalar()));
            Assert.True(new FileInfo(path).Length < sizeWithPictures);
            Assert.Equal(local, _db.Repo.CheckOperator("Местный", "Местный пароль"));
            Assert.NotNull(_db.Repo.FindId("Справочник объектов", "Название", "Образец"));

            foreach (var row in vm.DatabaseSections)
                row.Clear = false;
            vm.DatabaseSections[1].Clear = true;
            UiThread.Run(() => vm.ClearDatabaseCommand.Execute(null));
            Assert.Empty(dialog.Errors);
            Assert.Empty(s.SavedReports);
            Assert.Equal("Местная трассировка", Assert.Single(s.SavedTraceReports).Name);
            Assert.Equal(local, _db.Repo.CheckOperator("Местный", "Местный пароль"));
            Assert.NotNull(_db.Repo.FindId("Справочник объектов", "Название", "Образец"));
        }
        finally
        {
            (s.DatabaseSectionChoices, s.SavedReports, s.LastReportSetup, s.SavedTraceReports,
                s.ChosenTraceReport, s.SavedForms, s.OperationDefaults, s.PicturesDeclined, s.DefaultPicturesInstalled) = before;
            TraceReportStore.Reload();
            FormStore.Reload();
            s.Save();
        }
    }

    /// <summary>
    /// Испортить копию: удалить СЛУЧАЙНОЕ служебное поле (не ключ). Access не даёт удалить поле,
    /// входящее в индекс или связь, — тогда берём другое. Выбранное пишется в вывод теста: по нему
    /// провал воспроизводится.
    /// </summary>
    private (string Table, string Column) Corrupt(string file)
    {
        var seed = Environment.TickCount;
        var random = new Random(seed);
        var candidates = DatabaseSchema.Required
            .SelectMany(t => t.Value.Where(c => c != "ID").Select(c => (Table: t.Key, Column: c)))
            .OrderBy(_ => random.Next())
            .ToList();

        using var conn = Open(file);
        foreach (var (table, column) in candidates)
        {
            try
            {
                using var cmd = new OleDbCommand($"ALTER TABLE [{table}] DROP COLUMN [{column}]", conn);
                cmd.ExecuteNonQuery();
                // Поле, которое импорт не отвергает (переименуемое «Место хранения»), порчей не считается – берём следующее.
                if (DatabaseSchema.Missing(conn).Count == 0)
                {
                    _out.WriteLine($"поле «{column}» таблицы «{table}» необязательно – дальше");
                    continue;
                }

                _out.WriteLine($"испорчено (seed {seed}): удалено поле «{column}» таблицы «{table}»");
                return (table, column);
            }
            catch (OleDbException ex)
            {
                _out.WriteLine($"поле «{column}» таблицы «{table}» не удаляется: {ex.Message}");
            }
        }

        throw new InvalidOperationException("ни одно поле не удалилось");
    }

    [Fact]
    public void а_Исправный_файл_загружается_испорченный_нет_с_сообщением()
    {
        // Метка, по которой видно, какая база сейчас рабочая.
        _db.Repo.InsertReturningId("Справочник субъектов", new Dictionary<string, object?> { ["Имя"] = Marker });
        const string login = "ExportOperatorProbe";
        var registered = _db.Repo.RegisterOperator(login, "Пароль для проверки");
        var pictures = Directory.CreateDirectory(ObjectPictures.FolderForDatabase(_db.DbOptions.Path));
        File.WriteAllText(Path.Combine(pictures.FullName, "Пользовательская.png"), "прежняя картинка");
        var defaults = Assert.IsType<string>(DefaultPictures.FindFolder());
        var defaultPicture = Path.GetFileName(Directory.GetFiles(defaults, "*.png").First());

        // Экспорт, копия в другую папку, порча копии.
        var exported = _db.Repo.ExportDatabase(Path.Combine(_dir, "экспорт", "base.accdb"));
        Assert.Contains(login, _db.Repo.GetOperatorLogins());
        using (var conn = Open(exported))
        using (var cmd = new OleDbCommand("SELECT COUNT(*) FROM [Операторы]", conn))
        {
            Assert.Equal(0, Convert.ToInt32(cmd.ExecuteScalar()));
        }
        var otherDir = Directory.CreateDirectory(Path.Combine(_dir, "другая папка")).FullName;
        var broken = Path.Combine(otherDir, "base.accdb");
        File.Copy(exported, broken);
        var (table, column) = Corrupt(broken);

        // После экспорта рабочая база меняется: метки в ней больше нет.
        using (var conn = Open(_db.DbOptions.Path))
        using (var cmd = new OleDbCommand("DELETE FROM [Справочник субъектов] WHERE [Имя] = ?", conn))
        {
            cmd.Parameters.AddWithValue("?", Marker);
            cmd.ExecuteNonQuery();
        }

        Assert.False(HasMarker());

        using (var conn = Open(exported))
        using (var cmd = new OleDbCommand("INSERT INTO [Операторы] ([Логин], [Пароль]) VALUES (?, ?)", conn))
        {
            cmd.Parameters.AddWithValue("?", "ImportedOperatorProbe");
            cmd.Parameters.AddWithValue("?", Operators.Hash("Чужой пароль"));
            cmd.ExecuteNonQuery();
        }
        var dialog = new Dialog();
        var restartMessages = new List<string>();
        var vm = new SystemParametersViewModel(new State(), _db.Repo, dialog, message =>
        {
            Assert.Empty(dialog.Messages); // сообщение об успехе передаётся новому экземпляру
            Assert.True(HasMarker());      // перезапуск запрашивается после импорта
            restartMessages.Add(message);
        });

        // 1) исправный файл — загружается, прежняя база сохранена рядом. Окно ставит курсор
        //    ожидания, а ему нужен поток разметки (STA) — как в программе.
        UiThread.Run(() => vm.ImportDatabaseFrom(exported));
        foreach (var m in dialog.Messages.Concat(dialog.Errors)) _out.WriteLine("сообщение: " + m);
        Assert.Empty(dialog.Errors);
        Assert.Empty(dialog.Messages);
        Assert.True(HasMarker(), "рабочая база – не импортированная");
        var backup = Assert.Single(Backups());
        Assert.Contains($"База импортирована из файла: {exported}. Прежняя база сохранена в папке: {Path.GetDirectoryName(backup)}.",
            restartMessages);
        Assert.Equal(registered, _db.Repo.CheckOperator(login, "Пароль для проверки"));
        Assert.Null(_db.Repo.FindOperator("ImportedOperatorProbe"));
        Assert.False(File.Exists(Path.Combine(pictures.FullName, "Пользовательская.png")));
        Assert.True(File.Exists(Path.Combine(pictures.FullName, defaultPicture)));
        Assert.True(File.Exists(Path.Combine(Path.GetDirectoryName(ObjectPictures.FolderForDatabase(_db.DbOptions.Path))!, Path.GetFileNameWithoutExtension(backup) + "_pics", "Пользовательская.png")));

        // 2) испорченный — не загружается, сообщение называет недостающее поле.
        dialog.Messages.Clear();
        UiThread.Run(() => vm.ImportDatabaseFrom(broken));
        foreach (var m in dialog.Messages.Concat(dialog.Errors)) _out.WriteLine("сообщение: " + m);
        var error = Assert.Single(dialog.Errors);
        Assert.StartsWith("Не удалось импортировать базу.", error, StringComparison.Ordinal);
        Assert.Contains($"нет поля «{column}» в таблице «{table}»", error, StringComparison.Ordinal);
        Assert.Empty(dialog.Messages);

        Assert.Single(restartMessages); // повреждённый импорт не вызывает второй перезапуск
        // Рабочая база осталась той, что загружена первой, и лишней копии не появилось.
        Assert.True(HasMarker(), "испорченный файл подменил рабочую базу");
        Assert.Single(Backups());
        using (var conn = Open(_db.DbOptions.Path))
        {
            Assert.Empty(DatabaseSchema.Missing(conn));
        }
    }

    /// <summary>
    /// ТЕСТ ПОЛЬЗОВАТЕЛЯ № 68 (19.09.2026). Сторонний файл (документ Word, картинка, текст) с
    /// приписанным расширением .accdb.
    /// а) импорт отказывает с сообщением об ошибке формата; рабочая база не трогается.
    /// Начало каждого файла — настоящая подпись своего формата: так их и распознают.
    /// </summary>
    [Theory]
    [InlineData("документ.doc", new byte[] { 0xD0, 0xCF, 0x11, 0xE0, 0xA1, 0xB1, 0x1A, 0xE1 })]   // Word 97–2003
    [InlineData("документ.docx", new byte[] { 0x50, 0x4B, 0x03, 0x04, 0x14, 0x00, 0x06, 0x00 })]  // Word (zip)
    [InlineData("картинка.png", new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A })]
    [InlineData("текст.txt", new byte[] { 0xEF, 0xBB, 0xBF, 0xD0, 0x9F, 0xD1, 0x80, 0xD0 })]
    public void Тест68_Сторонний_файл_ошибка_формата(string original, byte[] signature)
    {
        // Сторонний файл: подпись формата и за ней случайное содержимое, имя — с расширением .accdb.
        var body = new byte[64 * 1024];
        new Random(original.Length).NextBytes(body);
        signature.CopyTo(body, 0);
        var file = Path.Combine(_dir, Path.GetFileNameWithoutExtension(original)
                                      + Path.GetExtension(original).Replace('.', '_') + ".accdb");
        File.WriteAllBytes(file, body);

        _db.Repo.InsertReturningId("Справочник субъектов", new Dictionary<string, object?> { ["Имя"] = Marker });

        var dialog = new Dialog();
        var vm = new SystemParametersViewModel(new State(), _db.Repo, dialog);
        UiThread.Run(() => vm.ImportDatabaseFrom(file));
        foreach (var m in dialog.Messages.Concat(dialog.Errors)) _out.WriteLine("сообщение: " + m);

        var error = Assert.Single(dialog.Errors);
        Assert.StartsWith("Не удалось импортировать базу.", error, StringComparison.Ordinal);
        Assert.Contains("Неверный формат файла", error, StringComparison.Ordinal);
        Assert.Empty(dialog.Messages);

        // Рабочая база прежняя, копии «до импорта» нет.
        Assert.True(HasMarker(), "рабочая база подменена");
        Assert.Empty(Backups());
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Импорт_старой_и_новой_базы_сохраняет_данные_и_обновляет_служебное_поле(bool withoutHistory)
    {
        MainHost.SeedObject(_db);
        var file = _db.Repo.ExportDatabase(Path.Combine(_dir, "импорт.accdb"));
        using (var conn = Open(file))
        using (var cmd = new OleDbCommand(withoutHistory
            ? "ALTER TABLE [Операционные блоки] DROP COLUMN [Резерв до операции]"
            : "UPDATE [Операционные блоки] SET [Резерв до операции] = '{}'", conn))
            cmd.ExecuteNonQuery();

        // Маркер только в действующей базе: после импорта он должен остаться в резервной копии.
        _db.Repo.InsertReturningId("Справочник субъектов", new Dictionary<string, object?> { ["Имя"] = Marker });
        var dialog = new Dialog();
        var restarted = false;
        var choices = UserSettings.Current.DatabaseSectionChoices;
        UserSettings.Current.DatabaseSectionChoices = new();
        try
        {
            var vm = new SystemParametersViewModel(new State(), _db.Repo, dialog, _ => restarted = true);
            UiThread.Run(() => vm.ImportDatabaseFrom(file));

            Assert.Empty(dialog.Errors);
            Assert.Empty(dialog.Messages);
            Assert.True(restarted);
            Assert.False(HasMarker(), "импорт не заменил действующую базу");
            var backup = Assert.Single(Backups());
            using (var conn = Open(backup))
            using (var cmd = new OleDbCommand("SELECT COUNT(*) FROM [Справочник субъектов] WHERE [Имя] = ?", conn))
            {
                cmd.Parameters.AddWithValue("?", Marker);
                Assert.Equal(1, Convert.ToInt32(cmd.ExecuteScalar()));
            }

            // Новый экземпляр репозитория, как после штатного перезапуска программы.
            (_db.Repo as IDisposable)?.Dispose();
            using var reopened = new AccessReferenceRepository(Microsoft.Extensions.Options.Options.Create(_db.DbOptions));
            Assert.Empty(reopened.GetUndoneOperationBlocks());
            using (var conn = Open(_db.DbOptions.Path))
            {
                Assert.Contains("Резерв до операции", DatabaseSchema.Read(conn)["Операционные блоки"]);
                using var data = new OleDbCommand("SELECT COUNT(*) FROM [Объекты]", conn);
                Assert.True(Convert.ToInt32(data.ExecuteScalar()) > 0, "импорт потерял объекты");
                using var history = new OleDbCommand("SELECT [Резерв до операции] FROM [Операционные блоки]", conn);
                using var rows = history.ExecuteReader();
                Assert.True(rows.HasRows);
                while (rows.Read())
                    if (withoutHistory) Assert.True(rows.IsDBNull(0));
                    else Assert.Equal("{}", rows.GetString(0));
            }
            using (var conn = Open(file))
                Assert.Equal(!withoutHistory, DatabaseSchema.Read(conn)["Операционные блоки"].Contains("Резерв до операции"));
        }
        finally { UserSettings.Current.DatabaseSectionChoices = choices; }
    }

    [Fact]
    public void Старый_файл_без_основного_поля_по_прежнему_отклоняется_без_замены_базы()
    {
        var file = _db.Repo.ExportDatabase(Path.Combine(_dir, "повреждённая старая база.accdb"));
        using (var conn = Open(file))
        {
            using var history = new OleDbCommand("ALTER TABLE [Операционные блоки] DROP COLUMN [Резерв до операции]", conn);
            history.ExecuteNonQuery();
            using var required = new OleDbCommand("ALTER TABLE [Операции] DROP COLUMN [Комментарий]", conn);
            required.ExecuteNonQuery();
        }
        _db.Repo.InsertReturningId("Справочник субъектов", new Dictionary<string, object?> { ["Имя"] = Marker });
        var dialog = new Dialog();
        var restarted = false;
        var vm = new SystemParametersViewModel(new State(), _db.Repo, dialog, _ => restarted = true);
        UiThread.Run(() => vm.ImportDatabaseFrom(file));

        Assert.Contains("нет поля «Комментарий» в таблице «Операции»", Assert.Single(dialog.Errors));
        Assert.Empty(dialog.Messages);
        Assert.False(restarted);
        Assert.True(HasMarker(), "неполная база заменила действующую");
        Assert.Empty(Backups());
    }

    /// <summary>
    /// Служебная схема, по которой проверяется импорт, — ровно схема эталона: ни лишнего поля
    /// (иначе отвергались бы исправные базы), ни недостающего (испорченная прошла бы).
    /// </summary>
    [Fact]
    public void Служебная_схема_совпадает_с_эталоном()
    {
        using var conn = Open(Path.Combine(AppContext.BaseDirectory, "base.test.accdb"));
        var etalon = DatabaseSchema.Read(conn)
            .Where(t => !t.Key.StartsWith("MSys", StringComparison.OrdinalIgnoreCase)
                        && !DatabaseSchema.IsExtraReferenceTable(t.Key))
            .ToDictionary(t => t.Key, t => t.Value, StringComparer.OrdinalIgnoreCase);

        Assert.Equal(etalon.Keys.OrderBy(k => k), DatabaseSchema.Required.Keys.OrderBy(k => k));
        foreach (var (table, columns) in DatabaseSchema.Required)
        {
            Assert.True(etalon[table].SetEquals(columns),
                $"«{table}»: в эталоне {string.Join(", ", etalon[table])}; в перечне {string.Join(", ", columns)}");
        }
    }
}
