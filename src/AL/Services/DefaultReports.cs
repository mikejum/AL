using System.IO;
using System.Text.Json;

namespace AL.Services;

/// <summary>Содержимое файла готовой версии: «Остатки и обороты», «Трассировка», «Формы».</summary>
public sealed class DefaultReportsFile
{
    public List<SavedReport> BalanceReports { get; set; } = new();

    public List<SavedTraceReport> TraceReports { get; set; } = new();

    public List<SavedForm> Forms { get; set; } = new();
}

/// <summary>
/// ОТЧЁТЫ ГОТОВОЙ ВЕРСИИ (решения пользователя, 16.10.2026; отчёты «Остатков и оборотов» – 27.10.2026). Файл <see cref="FileName"/>
/// лежит рядом с программой (его кладёт сценарий «Собрать готовую версию» из release\default-reports.json). При запуске каждый отчёт из
/// файла, ещё не предлагавшийся, заводится у пользователя – если отчёта с таким названием у него нет; предложенный помечается
/// (UserSettings.DefaultReportsOffered: «balance:…», «trace:…», «form:…») и больше не заводится: удалённый пользователем не возвращается. Свой
/// отчёт пользователя с тем же названием не перезаписывается.
/// </summary>
public static class DefaultReports
{
    public const string FileName = "default-reports.json";

    /// <summary>Файл рядом с программой.</summary>
    public static string ProgramFile => Path.Combine(AppContext.BaseDirectory, FileName);

    /// <summary>Раздел файла: отчёты одного вида и их место в настройках.</summary>
    private sealed record Section<T>(string Prefix, List<T> FromFile, List<T> Target, Func<T, string?> Name,
        Func<T, string?> Id, Action<T, string?> SetId);

    private static DefaultReportsFile? Read(string? path, string what)
    {
        if (path is null || !File.Exists(path))
        {
            return null;
        }

        try
        {
            return JsonSerializer.Deserialize<DefaultReportsFile>(File.ReadAllText(path));
        }
        catch (Exception ex)
        {
            DebugLog.Write($"{what} не прочитаны ({path}): {ex.Message}");
            return null;
        }
    }

    private static (Section<SavedReport> Balance, Section<SavedTraceReport> Trace, Section<SavedForm> Forms) SectionsOf(DefaultReportsFile file)
    {
        var settings = UserSettings.Current;
        return (
            new Section<SavedReport>("balance:", file.BalanceReports ?? new(), settings.SavedReports ??= new(),
                r => r.Name, r => r.Id, (r, id) => r.Id = id),
            new Section<SavedTraceReport>("trace:", file.TraceReports ?? new(), settings.SavedTraceReports ??= new(),
                r => r.Name, r => r.Id, (r, id) => r.Id = id),
            new Section<SavedForm>("form:", file.Forms ?? new(), settings.SavedForms ??= new(),
                f => f.Name, _ => null, (_, _) => { }));
    }

    // У одноимённого пользовательского отчёта свой ключ. Новая форма должна ссылаться на него.
    private static void RebindForms<T>(DefaultReportsFile file, Section<T> section, T source, T target)
    {
        if (section.Prefix == "form:") return;
        var sourceId = section.Id(source);
        var links = (file.Forms ?? new()).SelectMany(f => f.Elements)
            .Where(e => e.IsLink && e.IsTrace == (section.Prefix == "trace:")
                && ((!string.IsNullOrWhiteSpace(sourceId) && e.ReportId == sourceId)
                    || string.Equals(e.ReportName, section.Name(source), StringComparison.CurrentCultureIgnoreCase)))
            .ToList();
        if (links.Count == 0) return;
        var targetId = section.Id(target);
        if (string.IsNullOrWhiteSpace(targetId))
        {
            targetId = Guid.NewGuid().ToString("N");
            section.SetId(target, targetId);
        }
        foreach (var link in links) link.ReportId = targetId;
    }

    private static int IndexOf<T>(Section<T> s, string name)
        => s.Target.FindIndex(r => string.Equals(s.Name(r)?.Trim(), name, StringComparison.CurrentCultureIgnoreCase));

    /// <summary>Завести неперечисленные отчёты из файла; возвращает число заведённых. Нет файла или он испорчен – ничего (в журнал).</summary>
    public static int Apply(string path)
    {
        if (Read(path, "отчёты готовой версии") is not { } file)
        {
            return 0;
        }

        var offered = UserSettings.Current.DefaultReportsOffered ??= new List<string>();
        var changed = false;
        var added = 0;

        void Offer<T>(Section<T> s)
        {
            foreach (var report in s.FromFile.Where(r => !string.IsNullOrWhiteSpace(s.Name(r))))
            {
                var name = s.Name(report)!.Trim();
                var at = IndexOf(s, name);
                if (at >= 0) RebindForms(file, s, report, s.Target[at]);
                if (offered.Contains(s.Prefix + name, StringComparer.CurrentCultureIgnoreCase))
                {
                    continue;
                }

                offered.Add(s.Prefix + name);
                changed = true;
                if (IndexOf(s, name) < 0)
                {
                    s.Target.Add(report);
                    added++;
                }
            }
        }

        var (balance, trace, forms) = SectionsOf(file);
        Offer(balance);
        Offer(trace);
        Offer(forms);
        if (changed)
        {
            UserSettings.Current.Save();
            TraceReportStore.Reload();
            FormStore.Reload();
            DebugLog.Write($"отчёты готовой версии: заведено {added}");
        }

        return added;
    }

    /// <summary>
    /// Файл отчётов по умолчанию: рядом с программой (готовая версия); включая отладочную сборку. За пределами папки exe не ищется. null – не найден.
    /// </summary>
    public static string? FindFile()
    {
        return File.Exists(ProgramFile) ? ProgramFile : null;
    }

    /// <summary>
    /// «ВОССТАНОВИТЬ ОТЧЁТЫ ПО УМОЛЧАНИЮ» («Параметры системы», «Прочее»; решение пользователя, 21.10.2026): каждый отчёт файла
    /// заводится заново в исходном виде – отчёт пользователя с тем же названием (изменённый, скрытый) заменяется, удалённый
    /// возвращается; прочие отчёты пользователя не трогаются. Ключ заменённого сохраняется: на него ссылаются «Формы».
    /// Возвращает число восстановленных; −1 – файла нет или он испорчен.
    /// </summary>
    public static int Restore(string? path)
    {
        if (Read(path, "отчёты по умолчанию") is not { } file)
        {
            return -1;
        }

        var offered = UserSettings.Current.DefaultReportsOffered ??= new List<string>();
        var restored = 0;

        void Put<T>(Section<T> s)
        {
            foreach (var report in s.FromFile.Where(r => !string.IsNullOrWhiteSpace(s.Name(r))))
            {
                var name = s.Name(report)!.Trim();
                var at = IndexOf(s, name);
                if (at >= 0)
                {
                    RebindForms(file, s, report, s.Target[at]);
                    s.SetId(report, s.Id(s.Target[at]) ?? s.Id(report));
                    s.Target[at] = report;
                }
                else
                {
                    s.Target.Add(report);
                }

                if (!offered.Contains(s.Prefix + name, StringComparer.CurrentCultureIgnoreCase))
                {
                    offered.Add(s.Prefix + name);
                }

                restored++;
            }
        }

        var (balance, trace, forms) = SectionsOf(file);
        Put(balance);
        Put(trace);
        Put(forms);
        UserSettings.Current.Save();
        TraceReportStore.Reload();
        FormStore.Reload();
        DebugLog.Write($"отчёты по умолчанию восстановлены: {restored}");
        return restored;
    }
}
