using System;
using System.Collections.Generic;
using System.Data.OleDb;
using System.IO;
using System.Linq;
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
public sealed class DatabaseImportTests : IDisposable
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
        public void ShowMessage(string message, string title = "AL") => Messages.Add(message);
        public void ShowError(string message, string title = "Ошибка") => Errors.Add(message);
        public bool Confirm(string message, string title = "Подтверждение") => true;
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
        public bool ShowElementaryIcon { get; set; }
        public bool ShowSimpleIcon { get; set; }
        public bool ShowNonPlannedIcon { get; set; }
        public bool ShowUserTypeIcon { get; set; }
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

    private string[] Backups()
        => Directory.GetFiles(Path.GetDirectoryName(_db.DbOptions.Path)!, "*_до импорта_*.accdb");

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

        // Экспорт, копия в другую папку, порча копии.
        var exported = _db.Repo.ExportDatabase(Path.Combine(_dir, "экспорт", "base.accdb"));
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

        var dialog = new Dialog();
        var vm = new SystemParametersViewModel(new State(), _db.Repo, dialog);

        // 1) исправный файл — загружается, прежняя база сохранена рядом. Окно ставит курсор
        //    ожидания, а ему нужен поток разметки (STA) — как в программе.
        UiThread.Run(() => vm.ImportDatabaseFrom(exported));
        foreach (var m in dialog.Messages.Concat(dialog.Errors)) _out.WriteLine("сообщение: " + m);
        Assert.Empty(dialog.Errors);
        Assert.Contains(dialog.Messages, m => m.StartsWith("База импортирована", StringComparison.Ordinal));
        Assert.True(HasMarker(), "рабочая база – не импортированная");
        Assert.Single(Backups());

        // 2) испорченный — не загружается, сообщение называет недостающее поле.
        dialog.Messages.Clear();
        UiThread.Run(() => vm.ImportDatabaseFrom(broken));
        foreach (var m in dialog.Messages.Concat(dialog.Errors)) _out.WriteLine("сообщение: " + m);
        var error = Assert.Single(dialog.Errors);
        Assert.StartsWith("Не удалось импортировать базу.", error, StringComparison.Ordinal);
        Assert.Contains($"нет поля «{column}» в таблице «{table}»", error, StringComparison.Ordinal);
        Assert.Empty(dialog.Messages);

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
