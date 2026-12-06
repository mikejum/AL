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
    [InlineData("balance-row")]
    [InlineData("balance-column")]
    [InlineData("balance-measure")]
    [InlineData("trace-level")]
    [InlineData("trace-condition")]
    [InlineData("trace-stop")]
    [InlineData("trace-detail")]
    [InlineData("trace-measure")]
    public void Отсутствующее_поле_после_импорта_предупреждает_как_после_удаления(string location)
        => UiThread.Run(() =>
        {
            const string field = "Тестовый показатель отчёта";
            var settings = UserSettings.Current;
            var original = JsonSerializer.Serialize(settings);
            try
            {
                settings.DatabaseSectionChoices = new();
                MainHost.SeedObject(_db);
                var objectId = _db.Repo.GetTraceableObjects().Single().Id;
                var extra = _db.Repo.CreateExtraReference("Справочник объектов", "Название");
                _db.Repo.AddNumericColumn(extra.TableName, field);
                var measure = new SavedUserMeasure { Category = "Объект: Название", Name = field };
                var balance = new SavedReport { Name = "Проверка полей", UseQuantity = true, UseClosing = true,
                    Hierarchy = new() { new() { Category = "Объект", Name = "Название" } } };
                var trace = new SavedTraceReport { Name = balance.Name, UseQuantity = true, UseMass = false,
                    ShareMode = 1, HeapMode = 0, Rows = new() { new() { Name = "Строка 1",
                        Levels = new() { new() { Section = "Объекты", Field = "Название" } } } } };
                var characteristic = new SavedChar { Category = measure.Category, Name = field };
                switch (location)
                {
                    case "balance-row": balance.Hierarchy.Add(characteristic); break;
                    case "balance-column": balance.ColumnHierarchy.Add(characteristic); break;
                    case "balance-measure": balance.UserMeasures.Add(measure); break;
                    case "trace-level": trace.Rows[0].Levels.Add(new() { Section = "Объекты", Field = field }); break;
                    case "trace-condition": trace.Rows[0].Conditions.Add(new() { Section = "Объекты", Field = field, Values = new() { ">0" } }); break;
                    case "trace-stop": trace.Rows[0].StopConditions.Add(new() { Section = "Объекты", Field = field, Values = new() { ">0" } }); break;
                    case "trace-detail": trace.DetailFields.Add(new() { Section = "Объекты", Field = field }); break;
                    case "trace-measure": trace.UserMeasures.Add(measure); break;
                }
                bool isBalance = location.StartsWith("balance", StringComparison.Ordinal);
                settings.SavedReports = new() { balance };
                settings.SavedTraceReports = new() { trace };
                var importDialog = new Dialog();
                var import = new SystemParametersViewModel(new State(), _db.Repo, importDialog, _ => { });
                var files = new List<string>();
                foreach (var includeObjects in new[] { false, true })
                {
                    foreach (var row in import.DatabaseSections)
                        row.Export = row.Title is "Остатки и обороты" or "Трассировка"
                            || includeObjects && row.Title == "Объекты и операции";
                    var path = Path.Combine(_dir, $"missing-{includeObjects}.accdb");
                    import.ExportDatabaseTo(path);
                    Assert.Empty(importDialog.Errors);
                    files.Add(path);
                }

                List<string> Run()
                {
                    var dialog = new Dialog();
                    var state = new MainHost.StateStub { CurrentSubjectId = _db.Me };
                    var shell = new MainHost.ShellStub();
                    if (isBalance)
                    {
                        var setup = new BalanceReportSetupViewModel(_db.Repo, state, dialog, shell);
                        var list = new SavedReportsViewModel(_db.Repo, shell, dialog, state, setup);
                        list.ShowCommand.Execute(Assert.Single(settings.SavedReports));
                    }
                    else
                    {
                        var setup = new TraceSetupViewModel(_db.Repo, state, dialog, shell, objectId,
                            "Образец", Assert.Single(settings.SavedTraceReports));
                        setup.RunSaved();
                        if (dialog.Messages.Any(m => m.Contains(field)))
                        {
                            Assert.Null(setup.ResultView);
                            Assert.NotEqual(TraceSetupViewModel.ResultPage, setup.Page);
                        }
                    }
                    Assert.Empty(dialog.Errors);
                    return dialog.Messages;
                }

                Assert.DoesNotContain(Run(), m => m.Contains(field));
                _db.Repo.DropColumn(new ReferenceTableOptions { TableName = extra.TableName, IdColumn = "ID", UniqueColumn = "Название" }, field);
                var afterDelete = Run();
                Assert.Contains(afterDelete, m => m.Contains(field));
                foreach (var path in files)
                {
                    settings.SavedReports = new();
                    settings.SavedTraceReports = new();
                    foreach (var row in import.DatabaseSections) row.Import = row.Title is "Остатки и обороты" or "Трассировка";
                    import.ImportDatabaseFrom(path);
                    Assert.Empty(importDialog.Errors);
                    Assert.DoesNotContain(field, _db.Repo.GetColumnNames(extra.TableName));
                    var savedJson = JsonSerializer.Serialize(isBalance ? (object)settings.SavedReports : settings.SavedTraceReports);
                    Assert.Contains(field, System.Text.RegularExpressions.Regex.Unescape(savedJson));
                    Assert.Equal(afterDelete, Run());
                    Assert.Equal(savedJson, JsonSerializer.Serialize(isBalance ? (object)settings.SavedReports : settings.SavedTraceReports));
                }
                _db.Repo.AddNumericColumn(extra.TableName, field);
                Assert.DoesNotContain(Run(), m => m.Contains(field));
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
}
