using System.IO;
using System.Reflection;
using System.Text.Json;
using AL.Data;
using AL.Services;
using AL.ViewModels;
using Xunit;

namespace AL.Tests;

public sealed partial class DatabaseImportTests
{
    [Theory]
    [InlineData(false, false, false, false, false)]
    [InlineData(true, false, false, false, false)]
    [InlineData(false, false, true, false, false)]
    [InlineData(false, false, false, true, false)]
    [InlineData(true, true, false, false, false)]
    [InlineData(false, true, false, false, false)]
    [InlineData(true, false, false, false, true)]
    [InlineData(false, false, false, false, true)]
    [InlineData(false, false, false, false, false, true)]
    public void Единицы_импортированных_отчётов_сопоставляются_по_описанию(
        bool fileIncludesObjects, bool legacy, bool missing, bool differentRatio, bool importObjects, bool oldIdAbsent = false)
        => UiThread.Run(() =>
        {
            var settings = UserSettings.Current;
            var original = JsonSerializer.Serialize(settings);
            try
            {
                settings.DatabaseSectionChoices = new();
                var source = _db.Repo.GetMeasureUnits().Single(u => u.Measure == Measures.Mass && u.Name == "тонна");
                Dictionary<string, int> Units() => new() { ["mass"] = source.Id };
                settings.SavedReports = new() { new() { Name = "Остатки", UnitIds = Units() } };
                settings.LastReportSetup = new() { Name = "Последний", UnitIds = Units() };
                settings.SavedTraceReports = new() { new() { Name = "Состав", UnitIds = Units(), UseMass = true } };
                var dialog = new Dialog();
                var vm = new SystemParametersViewModel(new State(), _db.Repo, dialog, _ => { });
                foreach (var row in vm.DatabaseSections)
                    row.Export = row.Title is "Остатки и обороты" or "Трассировка"
                        || fileIncludesObjects && row.Title == "Объекты и операции";
                var file = Path.Combine(_dir, "units.accdb");
                vm.ExportDatabaseTo(file);
                Assert.Empty(dialog.Errors);
                if (legacy)
                {
                    using var conn = Open(file);
                    using var cmd = new System.Data.OleDb.OleDbCommand(
                        "DELETE FROM [AL_Разделы_экспорта] WHERE [Раздел] = 'report-units'", conn);
                    Assert.True(cmd.ExecuteNonQuery() > 0);
                }

                // The old ID now means another unit, while tonne has a different ID (or is absent).
                using (var conn = Open(_db.Repo.ResolvedDbPath))
                using (var cmd = new System.Data.OleDb.OleDbCommand(
                    "UPDATE [Единицы измерения] SET [Название] = 'чужая', [Соотношение] = 0.001 WHERE [ID] = ?", conn))
                {
                    cmd.Parameters.AddWithValue("?", source.Id);
                    Assert.Equal(1, cmd.ExecuteNonQuery());
                }
                var targetId = missing ? -1 : _db.Repo.AddMeasureUnit(Measures.Mass, "", "тонна", differentRatio ? 2000 : 1000);
                Assert.NotEqual(source.Id, targetId);
                if (oldIdAbsent)
                {
                    using var conn = Open(_db.Repo.ResolvedDbPath);
                    using var cmd = new System.Data.OleDb.OleDbCommand("DELETE FROM [Единицы измерения] WHERE [ID] = ?", conn);
                    cmd.Parameters.AddWithValue("?", source.Id);
                    Assert.Equal(1, cmd.ExecuteNonQuery());
                }
                settings.SavedReports = new();
                settings.LastReportSetup = null;
                settings.SavedTraceReports = new();
                foreach (var row in vm.DatabaseSections)
                    row.Import = row.Title is "Остатки и обороты" or "Трассировка"
                        || importObjects && row.Title == "Объекты и операции";
                byte[] Snapshot()
                {
                    using var fileStream = new FileStream(_db.Repo.ResolvedDbPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
                    using var bytes = new MemoryStream();
                    fileStream.CopyTo(bytes);
                    return bytes.ToArray();
                }
                var before = Snapshot();
                vm.ImportDatabaseFrom(file);
                Assert.Empty(dialog.Errors);
                bool replaced = importObjects && fileIncludesObjects;
                if (!replaced) Assert.Equal(before, Snapshot());
                bool fallback = !replaced && (missing || differentRatio || legacy && !fileIncludesObjects);
                foreach (var ids in new[] { Assert.Single(settings.SavedReports).UnitIds,
                    settings.LastReportSetup!.UnitIds, Assert.Single(settings.SavedTraceReports).UnitIds })
                {
                    Assert.NotNull(ids);
                    if (fallback) Assert.False(ids.ContainsKey("mass"));
                    else Assert.Equal(replaced ? source.Id : targetId, ids["mass"]);
                    var pick = new ReportUnitPick(Measures.Mass, _db.Repo.GetExistingMeasureUnits());
                    pick.SelectById(ids.TryGetValue("mass", out var id) ? id : null);
                    Assert.Equal(fallback ? "килограмм" : "тонна", pick.Selected!.Unit.Name);
                    Assert.Equal(fallback ? 1 : 1000, pick.Selected.Unit.Ratio);
                }
                Assert.Equal(fallback, dialog.Messages.Any(m => m.Contains("основные местные единицы")));
                var tag = AppInstance.IsProgramBase || AppInstance.Tag.Length == 0 ? "" : "-" + AppInstance.Tag;
                var saved = JsonSerializer.Deserialize<UserSettings>(File.ReadAllText(
                    Path.Combine(UserSettings.SettingsDirectory, $"settings{tag}.json")))!;
                Assert.Equal(JsonSerializer.Serialize(settings.SavedReports), JsonSerializer.Serialize(saved.SavedReports));
                Assert.Equal(JsonSerializer.Serialize(settings.SavedTraceReports), JsonSerializer.Serialize(saved.SavedTraceReports));
            }
            finally
            {
                var saved = JsonSerializer.Deserialize<UserSettings>(original)!;
                foreach (var property in typeof(UserSettings).GetProperties(BindingFlags.Public | BindingFlags.Instance).Where(p => p.CanWrite))
                    property.SetValue(settings, property.GetValue(saved));
                TraceReportStore.Reload();
                settings.Save();
            }
        });

    [Fact]
    public void Описание_единицы_учитывает_измеритель_валюту_и_соотношение()
    {
        var source = new MeasureUnit(10, Measures.Sum, "Рубли", "копейки", .01, false);
        var portable = ReportUnitTransfer.From(source);
        Assert.True(portable.Matches(source with { Id = 20 }));
        Assert.False(portable.Matches(source with { Currency = "Другая валюта" }));
        Assert.False(portable.Matches(source with { Measure = Measures.Mass }));
        Assert.False(portable.Matches(source with { Ratio = 100 }));
        Assert.False(portable.Matches(source with { Name = "рубли" }));
    }
}
