using System.IO;
using System.Text.Json;
using AL.Services;

namespace AL.ViewModels;

public sealed partial class SystemParametersViewModel
{
    private const string Objects = "objects";
    private const string Balance = "balance";
    private const string Trace = "trace";
    private const string Forms = "forms";
    private const string Pictures = "pictures";
    private const string Defaults = "defaults";
    private const string SystemParameters = "system";

    public IReadOnlyList<DatabaseSectionChoice> DatabaseSections { get; }

    private static IReadOnlyList<DatabaseSectionChoice> CreateDatabaseSections()
    {
        var settings = UserSettings.Current;
        return new[]
        {
            Create(Objects, "Объекты и операции", true),
            Create(Balance, "Остатки и обороты", settings.ClearDeletesBalanceReports),
            Create(Trace, "Трассировка", settings.ClearDeletesTraceReports),
            Create(Forms, "Формы", settings.ClearDeletesForms),
            Create(Pictures, "Картинки", settings.ClearDeletesPictures),
            Create(Defaults, "Умолчания", true),
            Create(SystemParameters, "Настройки", false)
        };

        DatabaseSectionChoice Create(string key, string title, bool clear, bool canClear = true)
        {
            bool Get(string column, bool fallback) => settings.DatabaseSectionChoices.GetValueOrDefault(key + "." + column, fallback);
            var row = new DatabaseSectionChoice(key, title, canClear && Get(nameof(DatabaseSectionChoice.Clear), clear),
                Get(nameof(DatabaseSectionChoice.Export), true), Get(nameof(DatabaseSectionChoice.Import), true), canClear);
            row.PropertyChanged += (_, e) =>
            {
                var value = e.PropertyName switch
                {
                    nameof(DatabaseSectionChoice.Clear) => row.Clear,
                    nameof(DatabaseSectionChoice.Export) => row.Export,
                    _ => row.Import
                };
                UserSettings.Current.DatabaseSectionChoices[key + "." + e.PropertyName] = value;
                UserSettings.Current.Save();
            };
            return row;
        }
    }

    private string PicturesFolder => ObjectPictures.FolderForDatabase(_repo.ResolvedDbPath);

    private sealed record BalanceSection(List<SavedReport> Reports, SavedReport? LastSetup);
    private sealed record TraceSection(List<SavedTraceReport> Reports, string? Chosen);
    private sealed record PictureSection(Dictionary<string, byte[]> Files, List<string> Declined);

    private Dictionary<string, string> CaptureExportSections(HashSet<string> selected)
    {
        var settings = UserSettings.Current;
        var data = new Dictionary<string, string>();
        if (selected.Contains(Balance))
            data.Add(Balance, JsonSerializer.Serialize(new BalanceSection(settings.SavedReports, settings.LastReportSetup)));
        if (selected.Contains(Trace))
            data.Add(Trace, JsonSerializer.Serialize(new TraceSection(settings.SavedTraceReports, settings.ChosenTraceReport)));
        if (selected.Contains(Forms))
            data.Add(Forms, JsonSerializer.Serialize(settings.SavedForms));
        if (selected.Contains(Defaults))
            data.Add(Defaults, JsonSerializer.Serialize(settings.OperationDefaults));
        if (selected.Contains(SystemParameters))
            data.Add(SystemParameters, JsonSerializer.Serialize(SystemSection.Capture(settings)));
        if (selected.Contains(Pictures))
        {
            var files = Directory.Exists(PicturesFolder)
                ? Directory.EnumerateFiles(PicturesFolder, "*.png").ToDictionary(file => Path.GetFileName(file), File.ReadAllBytes, StringComparer.OrdinalIgnoreCase)
                : new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);
            data.Add(Pictures, JsonSerializer.Serialize(new PictureSection(files, settings.PicturesDeclined)));
        }
        return data;
    }

    private Action<string> PrepareImportSections(HashSet<string> selected, IReadOnlyDictionary<string, string>? data)
    {
        if (data is not null && !selected.Any(data.ContainsKey)
            || data is null && !selected.Contains(Objects) && !selected.Contains(Pictures))
            throw new InvalidDataException("В файле нет выбранных для импорта разделов.");

        T? Read<T>(string key) where T : class
            => selected.Contains(key) && data is not null && data.TryGetValue(key, out var json)
                ? JsonSerializer.Deserialize<T>(json) ?? throw new InvalidDataException("В файле повреждён раздел " + key + ".")
                : null;

        var balance = Read<BalanceSection>(Balance);
        var trace = Read<TraceSection>(Trace);
        var forms = Read<List<SavedForm>>(Forms);
        var defaults = Read<Dictionary<string, string>>(Defaults);
        var pictures = Read<PictureSection>(Pictures);
        var system = Read<SystemSection>(SystemParameters);
        if (system is not null && (string.IsNullOrWhiteSpace(system.MainCurrency)
            || system.WriteOffMethod is not (AL.Data.Lots.Fifo or AL.Data.Lots.Lifo)))
            throw new InvalidDataException("В файле повреждены параметры системы.");
        if (balance is { Reports: null } || trace is { Reports: null } || pictures is { Files: null })
            throw new InvalidDataException("В файле повреждены данные выбранного раздела.");
        if (pictures is not null)
            DefaultPictures.ValidateImportFiles(pictures.Files);

        return backup =>
        {
            var settings = UserSettings.Current;
            if (pictures is not null || (data is null && selected.Contains(Pictures)))
                DefaultPictures.ReplaceAfterImport(backup, pictures?.Files, pictures?.Declined, PicturesFolder);
            if (balance is not null)
            {
                settings.SavedReports = balance.Reports;
                settings.LastReportSetup = balance.LastSetup;
            }
            if (trace is not null)
            {
                settings.SavedTraceReports = trace.Reports;
                settings.ChosenTraceReport = trace.Chosen;
                TraceReportStore.Reload();
            }
            if (forms is not null)
            {
                settings.SavedForms = forms;
                FormStore.Reload();
            }
            if (defaults is not null)
                settings.OperationDefaults = defaults;
            system?.Apply(settings);
            if (!settings.Save())
                throw new IOException("Не удалось сохранить настройки импортированных разделов.");
        };
    }
}
