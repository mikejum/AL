using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using AL.Data;

namespace AL.Services;

/// <summary>
/// КОНТРОЛЬ ВНЕШНИХ ИЗМЕНЕНИЙ БАЗЫ (решения пользователя, 24.10.2026). При закрытии программы Система записывает отпечаток данных
/// базы (<see cref="DbFingerprint"/>), при открытии – сверяет: данные изменились без программы (в Access, подменой файла) – сообщение
/// «Зафиксировано внешнее изменение базы.» и запись в журнал. Программа закрылась аварийно (отпечаток при выходе не записан) –
/// только запись в журнал, без сообщения: проверка невозможна (выбор пользователя).
///
/// ХРАНИТСЯ НЕ В БАЗЕ (просьба пользователя), а файлом в папке настроек, свой на каждую базу; файл зашифрован средствами Windows
/// (DPAPI, учётная запись пользователя): прочесть и подправить его вне программы нельзя. На другом компьютере (или у другой учётной
/// записи) он не читается – наблюдение начинается заново.
///
/// ЖУРНАЛ – недокументированная возможность: Ctrl+Alt+F показывает его таблицей «Время», «Сообщение», «Примечание».
/// </summary>
public static class DbGuard
{
    public const string ExternalChange = "Несанкционированное изменение базы";
    public const string CrashNote = "Предыдущий сеанс завершён аварийно";
    public const string Message = "Зафиксировано внешнее изменение базы.";

    private static readonly byte[] Entropy = Encoding.UTF8.GetBytes("AL.DbGuard.2026");

    private static IReferenceRepository? _repo;
    private static bool _closed;

    /// <summary>Запись журнала.</summary>
    public sealed class Entry
    {
        public DateTime Time { get; set; }
        public string Message { get; set; } = string.Empty;
        public string Note { get; set; } = string.Empty;
    }

    private sealed class State
    {
        public string DbPath { get; set; } = string.Empty;
        /// <summary>Сеанс идёт (открыт и ещё не закрыт): найдено при запуске – прежний сеанс закрылся аварийно.</summary>
        public bool Open { get; set; }
        public DateTime Saved { get; set; }
        public DbFingerprint? Fingerprint { get; set; }
        public List<Entry> Journal { get; set; } = new();
    }

    /// <summary>Файл состояния этой базы: в папке настроек, имя – по пути к базе.</summary>
    private static string FileOf(string dbPath)
    {
        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes(Path.GetFullPath(dbPath).ToLowerInvariant()));
        return Path.Combine(UserSettings.SettingsDirectory, $"dbguard-{Convert.ToHexString(bytes, 0, 6)}.dat");
    }

    private static State Load(string dbPath)
    {
        try
        {
            var file = FileOf(dbPath);
            if (!File.Exists(file))
            {
                return new State { DbPath = dbPath };
            }

            var json = ProtectedData.Unprotect(File.ReadAllBytes(file), Entropy, DataProtectionScope.CurrentUser);
            return JsonSerializer.Deserialize<State>(json) ?? new State { DbPath = dbPath };
        }
        catch (Exception ex)
        {
            // Чужой компьютер, другая учётная запись, испорченный файл – наблюдение начинается заново.
            DebugLog.Write($"контроль базы: состояние не прочитано – {ex.Message}");
            return new State { DbPath = dbPath };
        }
    }

    private static void Save(string dbPath, State state)
    {
        try
        {
            Directory.CreateDirectory(UserSettings.SettingsDirectory);
            var json = JsonSerializer.SerializeToUtf8Bytes(state);
            File.WriteAllBytes(FileOf(dbPath), ProtectedData.Protect(json, Entropy, DataProtectionScope.CurrentUser));
        }
        catch (Exception ex)
        {
            DebugLog.Write($"контроль базы: состояние не записано – {ex.Message}");
        }
    }

    /// <summary>
    /// ПРОВЕРКА ПРИ ОТКРЫТИИ – до всякой записи программы в базу. true – данные изменены вне программы (показать сообщение).
    /// Сеанс помечается открытым.
    /// </summary>
    public static bool CheckAtStartup(IReferenceRepository repo, bool freshDatabase = false)
    {
        _repo = repo;
        _closed = false;
        var path = repo.ResolvedDbPath;
        DbFingerprint now;
        try
        {
            now = repo.ComputeFingerprint();
        }
        catch (Exception ex)
        {
            DebugLog.Write($"контроль базы: отпечаток не снят – {ex.Message}");
            return false;
        }

        var state = Load(path);
        var changed = false;
        if (!freshDatabase && state.Fingerprint is { } before)
        {
            if (state.Open)
            {
                state.Journal.Add(new Entry
                {
                    Time = DateTime.Now, Message = CrashNote,
                    Note = $"Сеанс, начатый {state.Saved:dd.MM.yyyy HH:mm:ss}, не завершился закрытием программы (сбой, снятие задачи, "
                           + "выключение компьютера) – состояние базы при выходе не записано, проверка невозможна.",
                });
            }
            else if (now.DifferencesFrom(before) is { Count: > 0 } diff)
            {
                changed = true;
                state.Journal.Add(new Entry
                {
                    Time = DateTime.Now, Message = ExternalChange,
                    Note = $"После закрытия программы {state.Saved:dd.MM.yyyy HH:mm:ss}: " + string.Join("; ", diff) + ".",
                });
            }
        }

        state.DbPath = path;
        state.Open = true;
        state.Saved = DateTime.Now;
        state.Fingerprint = now;
        Save(path, state);
        if (changed)
        {
            DebugLog.Write("контроль базы: " + Message);
        }

        return changed;
    }

    internal static bool IsPackagedSeed(string path, string? expectedSha256)
    {
        if (expectedSha256?.Length != 64)
        {
            return false;
        }

        try
        {
            using var file = File.OpenRead(path);
            return string.Equals(Convert.ToHexString(SHA256.HashData(file)), expectedSha256,
                StringComparison.OrdinalIgnoreCase);
        }
        catch (IOException)
        {
            return false;
        }
        catch (UnauthorizedAccessException)
        {
            return false;
        }
    }

    /// <summary>ЗАКРЫТИЕ ПРОГРАММЫ (и перезапуск после импорта): отпечаток данных – в состояние, сеанс закрыт. Повторный вызов ничего не делает.</summary>
    public static void Close(bool databaseCleared = false)
    {
        if (_closed || _repo is not { } repo)
        {
            return;
        }

        _closed = true;
        try
        {
            var path = repo.ResolvedDbPath;
            var state = Load(path);
            state.DbPath = path;
            // После штатной очистки новый сеанс сам снимет исходный отпечаток.
            state.Fingerprint = databaseCleared ? null : repo.ComputeFingerprint();
            state.Open = false;
            state.Saved = DateTime.Now;
            Save(path, state);
        }
        catch (Exception ex)
        {
            DebugLog.Write($"контроль базы: отпечаток при выходе не снят – {ex.Message}");
        }
    }

    /// <summary>
    /// «ОЧИСТИТЬ БАЗУ» ОЧИЩАЕТ И ЖУРНАЛ (решение пользователя, 27.10.2026): записи удаляются, состояние наблюдения (сеанс открыт,
    /// отпечаток) остаётся до перезапуска.
    /// </summary>
    public static void ClearJournal(string dbPath)
    {
        var state = Load(dbPath);
        if (state.Journal.Count == 0)
        {
            return;
        }

        state.Journal.Clear();
        Save(dbPath, state);
    }

    /// <summary>Журнал этой базы, новые записи сверху.</summary>
    public static IReadOnlyList<Entry> Journal(string dbPath)
        => Load(dbPath).Journal.OrderByDescending(e => e.Time).ToList();
}
