using System.Data;
using System.IO;
using System.Reflection;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using AL.Data;
using AL.Services;
using AL.ViewModels;
using Xunit;

namespace AL.Tests;

public sealed partial class DatabaseImportTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Импортированные_без_базы_отчёты_строятся_по_местным_объектам(bool fileIncludesObjects)
        => UiThread.Run(() =>
        {
            var settings = UserSettings.Current;
            var original = JsonSerializer.Serialize(settings);
            try
            {
                settings.DatabaseSectionChoices = new();
                settings.SavedReports = new() { new() { Name = "Остатки", UseQuantity = true, UseClosing = true,
                    SubjectAuto = false, PeriodPreset = BalanceReportSetupViewModel.Custom,
                    DateTo = DateTime.Now.AddDays(1).ToString(System.Globalization.CultureInfo.CurrentCulture),
                    Hierarchy = new() { new() { Category = "Объект", Name = "Название" } } } };
                settings.SavedTraceReports = new() { new() { Name = "Состав", UseQuantity = true, UseMass = false,
                    ShareMode = 1, HeapMode = 0, Rows = new() { new() { Name = "Строка 1",
                        Levels = new() { new() { Section = "Объекты", Field = "Название" } } } } } };
                var dialog = new Dialog();
                var vm = new SystemParametersViewModel(new State(), _db.Repo, dialog, _ => { });
                MainHost.SeedObject(_db);
                foreach (var row in vm.DatabaseSections)
                    row.Export = row.Title is "Остатки и обороты" or "Трассировка"
                        || fileIncludesObjects && row.Title == "Объекты и операции";
                var path = Path.Combine(_dir, "reports-only.accdb");
                vm.ExportDatabaseTo(path);
                Assert.Empty(dialog.Errors);
                _db.Repo.ClearAllData();
                var catalog = _db.Repo.InsertReturningId("Справочник объектов", new Dictionary<string, object?> { ["Название"] = "Местный товар" });
                var when = DateTime.Today.AddDays(-1);
                _db.Repo.AddObjectsWithMerge(_db.Me, null, when, new[] { new ObjectAddData(catalog, when, 7m, null, null) },
                    Array.Empty<PhaseValueData>(), Array.Empty<PhaseValueData>());
                var objectId = _db.Repo.FindCurrentObjectByCatalog(_db.Me, catalog)!.Value;
                settings.SavedReports = new();
                settings.SavedTraceReports = new();
                foreach (var row in vm.DatabaseSections) row.Import = row.Title is "Остатки и обороты" or "Трассировка";
                vm.ImportDatabaseFrom(path);
                Assert.Empty(dialog.Errors);
                Assert.Equal(objectId, _db.Repo.FindCurrentObjectByCatalog(_db.Me, catalog));
                var state = new MainHost.StateStub { CurrentSubjectId = _db.Me };
                var shell = new MainHost.ShellStub();
                var reportDialog = new MainHost.DialogStub();
                var setup = new BalanceReportSetupViewModel(_db.Repo, state, reportDialog, shell);
                var list = new SavedReportsViewModel(_db.Repo, shell, reportDialog, state, setup);
                list.ShowCommand.Execute(Assert.Single(settings.SavedReports));
                var balance = Assert.IsType<BalanceReportViewModel>(shell.Contents.Last());
                var rowResult = Assert.Single(balance.Rows, r => r.Label == "Местный товар");
                Assert.Equal("7", rowResult.Cells["close_qty"]);
                var trace = new TraceSetupViewModel(_db.Repo, state, reportDialog, shell, objectId,
                    "Местный товар", Assert.Single(settings.SavedTraceReports));
                trace.RunSaved();
                Assert.NotNull(trace.ResultView);
                var found = Assert.Single(trace.ResultView.Cast<DataRowView>(), r => r[0].ToString() == "Местный товар");
                Assert.Equal("7", found["К"].ToString());
                Assert.Empty(reportDialog.Messages);
            }
            finally
            {
                var saved = JsonSerializer.Deserialize<UserSettings>(original)!;
                foreach (var property in typeof(UserSettings).GetProperties(BindingFlags.Public | BindingFlags.Instance).Where(p => p.CanWrite))
                    property.SetValue(settings, property.GetValue(saved));
                TraceReportStore.Reload();
                FormStore.Reload();
                settings.Save();
            }
        });

    [Fact]
    public void Все_сочетания_импорта_меняют_только_выбранные_и_присутствующие_разделы()
        => UiThread.Run(() =>
        {
            var settings = UserSettings.Current;
            var original = JsonSerializer.Serialize(settings);
            var pics = Directory.CreateDirectory(ObjectPictures.FolderForDatabase(_db.DbOptions.Path)).FullName;
            var keys = new[] { "objects", "balance", "trace", "forms", "pictures", "defaults", "system" };
            var dialog = new Dialog();
            var restarted = false;
            settings.DatabaseSectionChoices = new();
            var vm = new SystemParametersViewModel(new State(), _db.Repo, dialog, _ => restarted = true);
            var view = new AL.Views.SystemParametersView { DataContext = vm };
            view.Tabs.SelectedIndex = 2;
            var window = new Window { Content = view, Width = 1100, Height = 800,
                Left = -10000, Top = -10000, ShowActivated = false, ShowInTaskbar = false };

            void SetLocalSections(bool exported)
            {
                var name = exported ? "Из файла" : "Местное";
                settings.SavedReports = new() { new() { Name = name, Id = name + "-balance", UseQuantity = exported } };
                settings.LastReportSetup = new() { Name = name + "-setup" };
                settings.SavedTraceReports = new() { new() { Name = name, Id = name + "-trace",
                    UseQuantity = exported, UseVolume = exported, UseLength = exported, UseArea = exported } };
                settings.ChosenTraceReport = name;
                settings.SavedForms = new() { new() { Name = name, Elements = new() { new() { Text = name } } } };
                settings.OperationDefaults = new() { ["Проверка"] = name };
                settings.MainCurrency = exported ? "USD" : "RUB";
                settings.AutoPrice = exported;
                settings.PicturesDeclined = new() { name };
                settings.DefaultPicturesInstalled = true;
                foreach (var file in Directory.GetFiles(pics, "*.png")) File.Delete(file);
                File.WriteAllText(Path.Combine(pics, name + ".png"), name);
            }

            try
            {
                _db.Repo.InsertReturningId("Справочник субъектов", new Dictionary<string, object?> { ["Имя"] = Marker });
                MainHost.SeedObject(_db);
                SetLocalSections(true);
                var sources = new Dictionary<int, string>();
                foreach (var sourceMask in new[] { 127, 6, 1, 0 })
                {
                    var path = Path.Combine(_dir, $"sections-{sourceMask}.accdb");
                    for (var i = 0; i < keys.Length; i++) vm.DatabaseSections[i].Export = (sourceMask & (1 << i)) != 0;
                    if (sourceMask == 0) _db.Repo.ExportDatabase(path, new Dictionary<string, string>(), false);
                    else vm.ExportDatabaseTo(path);
                    Assert.Empty(dialog.Errors);
                    sources.Add(sourceMask, path);
                }
                using (var connection = Open(_db.Repo.ResolvedDbPath))
                using (var remove = new System.Data.OleDb.OleDbCommand("DELETE FROM [Справочник субъектов] WHERE [Имя] = ?", connection))
                {
                    remove.Parameters.AddWithValue("?", Marker);
                    Assert.Equal(1, remove.ExecuteNonQuery());
                }
                _db.Repo.InsertReturningId("Справочник субъектов", new Dictionary<string, object?> { ["Имя"] = "Местный субъект" });
                var local = _db.Repo.ExportDatabase(Path.Combine(_dir, "local.accdb"));
                window.Show();
                UiThread.DoEvents();
                window.UpdateLayout();
                var checks = vm.DatabaseSections.Select(row => Assert.Single(UiThread.Find<CheckBox>(view), box =>
                    ReferenceEquals(box.DataContext, row)
                    && BindingOperations.GetBinding(box, CheckBox.IsCheckedProperty)?.Path.Path == nameof(DatabaseSectionChoice.Import))).ToArray();
                var count = 0;
                foreach (var (sourceMask, path) in sources)
                foreach (var mask in sourceMask == 127 ? Enumerable.Range(0, 128) : new[] { 0, 1, 6, 127 })
                {
                    _db.Repo.ImportDatabase(local);
                    SetLocalSections(false);
                    dialog.Errors.Clear();
                    dialog.Messages.Clear();
                    restarted = false;
                    var effective = mask & sourceMask;
                    var label = $"source={sourceMask}, selected={mask}, effective={effective}";
                    _out.WriteLine(label);
                    for (var i = 0; i < checks.Length; i++)
                    {
                        var selected = (mask & (1 << i)) != 0;
                        checks[i].SetCurrentValue(CheckBox.IsCheckedProperty, !selected);
                        checks[i].SetCurrentValue(CheckBox.IsCheckedProperty, selected);
                        Assert.Equal(selected, vm.DatabaseSections[i].Import);
                    }
                    var bytes = File.ReadAllBytes(_db.Repo.ResolvedDbPath);
                    var backups = Backups().Length;
                    vm.ImportDatabaseFrom(path);
                    Assert.Equal(effective != 0, restarted);
                    Assert.Equal(backups + (effective != 0 ? 1 : 0), Backups().Length);
                    if (mask != 0 && effective == 0) Assert.Single(dialog.Errors);
                    else Assert.Empty(dialog.Errors);
                    if (mask == 0) Assert.Contains("Выберите разделы для импорта.", dialog.Messages);
                    if ((effective & 1) == 0)
                        Assert.True(bytes.SequenceEqual(File.ReadAllBytes(_db.Repo.ResolvedDbPath)), "Изменилась невыбранная база: " + label);
                    Assert.Equal((effective & 1) != 0, HasMarker());
                    Assert.Equal((effective & 1) == 0, _db.Repo.FindId("Справочник субъектов", "Имя", "Местный субъект") is not null);
                    string Expected(int bit) => (effective & (1 << bit)) != 0 ? "Из файла" : "Местное";
                    Assert.Equal(Expected(1), Assert.Single(settings.SavedReports).Name);
                    Assert.Equal(Expected(1) + "-setup", settings.LastReportSetup!.Name);
                    Assert.Equal(Expected(2), Assert.Single(settings.SavedTraceReports).Name);
                    Assert.Equal((effective & 4) != 0, settings.SavedTraceReports[0].UseVolume);
                    Assert.Equal(Expected(2), settings.ChosenTraceReport);
                    Assert.Equal(Expected(3), Assert.Single(settings.SavedForms).Name);
                    Assert.Equal(Expected(3), Assert.Single(settings.SavedForms[0].Elements).Text);
                    Assert.Equal(Expected(4), File.ReadAllText(Assert.Single(Directory.GetFiles(pics, "*.png"))));
                    Assert.Equal(Expected(4), Assert.Single(settings.PicturesDeclined));
                    Assert.Equal(Expected(5), settings.OperationDefaults["Проверка"]);
                    Assert.Equal((effective & 64) != 0 ? "USD" : "RUB", settings.MainCurrency);
                    Assert.Equal((effective & 64) != 0, settings.AutoPrice);
                    var tag = AppInstance.IsProgramBase ? string.Empty : AppInstance.Tag;
                    var profile = Path.Combine(UserSettings.SettingsDirectory, tag.Length == 0 ? "settings.json" : $"settings-{tag}.json");
                    var loaded = JsonSerializer.Deserialize<UserSettings>(File.ReadAllText(profile))!;
                    Assert.Equal(JsonSerializer.Serialize(settings.SavedReports), JsonSerializer.Serialize(loaded.SavedReports));
                    Assert.Equal(JsonSerializer.Serialize(settings.SavedTraceReports), JsonSerializer.Serialize(loaded.SavedTraceReports));
                    Assert.Equal(JsonSerializer.Serialize(settings.SavedForms), JsonSerializer.Serialize(loaded.SavedForms));
                    Assert.Equal(settings.MainCurrency, loaded.MainCurrency);
                    Assert.Equal(settings.OperationDefaults["Проверка"], loaded.OperationDefaults["Проверка"]);
                    count++;
                }
                Assert.Equal(140, count);
            }
            finally
            {
                window.Close();
                var saved = JsonSerializer.Deserialize<UserSettings>(original)!;
                foreach (var property in typeof(UserSettings).GetProperties(BindingFlags.Public | BindingFlags.Instance).Where(p => p.CanWrite))
                    property.SetValue(settings, property.GetValue(saved));
                TraceReportStore.Reload();
                FormStore.Reload();
                settings.Save();
            }
        });
}
