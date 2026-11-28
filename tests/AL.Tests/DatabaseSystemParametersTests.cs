using System.Data.OleDb;
using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using AL.Data;
using AL.Services;
using AL.ViewModels;
using AL.Views;
using Xunit;

namespace AL.Tests;

[Collection("Настройки программы")]
public sealed class DatabaseSystemParametersTests : IDisposable
{
    private readonly TestBase _db = new();
    private static readonly Dictionary<string, object?> Exported = new()
    {
        [nameof(UserSettings.ForceCostCalculation)] = true,
        [nameof(UserSettings.ReserveEnabled)] = true,
        [nameof(UserSettings.WriteOffMethod)] = Lots.Lifo,
        [nameof(UserSettings.AutoPrice)] = false,
        [nameof(UserSettings.AutoFactors)] = false,
        [nameof(UserSettings.MainCurrency)] = "Доллары",
        [nameof(UserSettings.UseSystemTime)] = false,
        [nameof(UserSettings.CustomNow)] = new DateTime(2026, 2, 3, 4, 5, 0),
        [nameof(UserSettings.SyncWithCounterparties)] = true,
        [nameof(UserSettings.AutoLoadMail)] = false,
        [nameof(UserSettings.CreatePacketFields)] = true,
        [nameof(UserSettings.RenameConflictingObjects)] = true,
        [nameof(UserSettings.LoadOnDemand)] = true
    };
    private readonly Dictionary<string, object?> _before;
    private readonly Dictionary<string, bool> _choices = new(UserSettings.Current.DatabaseSectionChoices);
    private string DirectoryPath => Path.GetDirectoryName(_db.DbOptions.Path)!;

    public DatabaseSystemParametersTests()
        => _before = Exported.Keys.ToDictionary(name => name, name => typeof(UserSettings).GetProperty(name)!.GetValue(UserSettings.Current));

    private static void Set(IReadOnlyDictionary<string, object?> values)
    {
        foreach (var pair in values) typeof(UserSettings).GetProperty(pair.Key)!.SetValue(UserSettings.Current, pair.Value);
    }

    public void Dispose()
    {
        Set(_before);
        UserSettings.Current.DatabaseSectionChoices = _choices;
        UserSettings.Current.Save();
        _db.Dispose();
    }

    private sealed class Dialog : IDialogService
    {
        public List<string> Errors { get; } = new();
        public bool ConfirmAnswer { get; init; } = true;
        public List<string> Messages { get; } = new();
        public string? Confirmation { get; private set; }
        public void ShowMessage(string message, string title = "AL") => Messages.Add(message);
        public void ShowError(string message, string title = "Ошибка") => Errors.Add(message);
        public bool Confirm(string message, string title = "Подтверждение") { Confirmation = message; return ConfirmAnswer; }
        public string? Prompt(string message, string title = "AL", string initial = "") => null;
    }

    private SystemParametersViewModel Model(Dialog dialog) => new(new MainHost.StateStub(), _db.Repo, dialog, _ => { });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Прочее_правила_приёма_переключаются_сохраняются_и_восстанавливаются(bool initialRename)
        => UiThread.Run(() =>
        {
            Assert.NotNull(UserSettings.DirectoryOverride); // только профиль TestSettingsIsolation
            UserSettings.Current.SyncWithCounterparties = false;
            UserSettings.Current.RenameConflictingObjects = initialRename;
            UserSettings.Current.CreatePacketFields = false;
            var state = new AppState();
            SystemParametersView View(AppState appState)
            {
                var result = new SystemParametersView
                {
                    DataContext = new SystemParametersViewModel(appState, _db.Repo, new Dialog(), _ => { })
                };
                result.Tabs.SelectedIndex = 1;
                return result;
            }
            var view = View(state);
            var window = new Window { Content = view, Width = 1100, Height = 850,
                Left = -10000, Top = -10000, ShowActivated = false, ShowInTaskbar = false };
            void Pump() { for (var i = 0; i < 3; i++) { UiThread.DoEvents(); window.UpdateLayout(); } }
            RadioButton[] Choices() => UiThread.Find<RadioButton>(view)
                .Where(b => b.GroupName == "ConflictingObjects").ToArray();
            CheckBox Box(string property) => UiThread.Find<CheckBox>(view).Single(b =>
                b.GetBindingExpression(ToggleButton.IsCheckedProperty)?.ParentBinding.Path.Path == "AppState." + property);
            try
            {
                window.Show();
                Pump();
                var choices = Choices();
                Assert.Equal(2, choices.Length);
                Assert.Equal(!initialRename, choices[0].IsChecked); // наши свойства
                Assert.Equal(initialRename, choices[1].IsChecked); // другое название
                Assert.All(choices, b => Assert.False(b.IsEnabled));
                var create = Box(nameof(AppState.CreatePacketFields));
                Assert.False(create.IsEnabled);

                Box(nameof(AppState.SyncWithCounterparties)).SetCurrentValue(ToggleButton.IsCheckedProperty, true);
                Pump();
                Assert.All(choices, b => Assert.True(b.IsEnabled));
                Assert.True(create.IsEnabled);
                // Проверяем обе стороны привязки и взаимное исключение переключателей.
                foreach (var rename in new[] { !initialRename, initialRename })
                {
                    choices[rename ? 1 : 0].SetCurrentValue(ToggleButton.IsCheckedProperty, true);
                    Pump();
                    Assert.Equal(!rename, choices[0].IsChecked);
                    Assert.Equal(rename, choices[1].IsChecked);
                    Assert.Equal(rename, state.RenameConflictingObjects);
                    Assert.Equal(rename, UserSettings.Current.RenameConflictingObjects);
                }
                create.SetCurrentValue(ToggleButton.IsCheckedProperty, true);
                Pump();
                Assert.True(state.CreatePacketFields);
                Assert.True(UserSettings.Current.CreatePacketFields);
                Box(nameof(AppState.SyncWithCounterparties)).SetCurrentValue(ToggleButton.IsCheckedProperty, false);
                Pump();
                Assert.All(choices, b => Assert.False(b.IsEnabled));
                Assert.False(create.IsEnabled);
                Assert.Equal(initialRename, state.RenameConflictingObjects);
                Assert.True(state.CreatePacketFields); // выключение обмена не сбрасывает выбор

                var tag = AppInstance.IsProgramBase ? "" : AppInstance.Tag;
                var file = Path.Combine(UserSettings.SettingsDirectory, tag.Length == 0 ? "settings.json" : $"settings-{tag}.json");
                using var json = JsonDocument.Parse(File.ReadAllText(file));
                Assert.Equal(initialRename, json.RootElement.GetProperty(nameof(UserSettings.RenameConflictingObjects)).GetBoolean());
                Assert.True(json.RootElement.GetProperty(nameof(UserSettings.CreatePacketFields)).GetBoolean());

                window.Close();
                view = View(new AppState());
                window = new Window { Content = view, Width = 1100, Height = 850,
                    Left = -10000, Top = -10000, ShowActivated = false, ShowInTaskbar = false };
                window.Show();
                Pump();
                Assert.Equal(!initialRename, Choices()[0].IsChecked);
                Assert.Equal(initialRename, Choices()[1].IsChecked);
                Assert.True(Box(nameof(AppState.CreatePacketFields)).IsChecked);
            }
            finally { window.Close(); }
        });

    private static void Only(SystemParametersViewModel vm, string title)
    {
        foreach (var row in vm.DatabaseSections) row.Export = row.Import = row.Title == title;
        Assert.Single(vm.DatabaseSections, row => row.Title == title);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Сообщение_об_очистке_передаётся_перезапуску_после_подтверждения(bool confirm)
        => UiThread.Run(() =>
        {
            var dialog = new Dialog { ConfirmAnswer = confirm };
            var restart = new List<string>();
            var vm = new SystemParametersViewModel(new MainHost.StateStub(), _db.Repo, dialog,
                restartAfterClear: restart.Add);
            foreach (var row in vm.DatabaseSections) row.Clear = row.Title == "Настройки";
            vm.ClearDatabaseCommand.Execute(null);
            Assert.Equal("Очистить выбранные разделы? Действие необратимо, программа после очистки будет перезагружена.", dialog.Confirmation);
            Assert.DoesNotContain("База очищена.", dialog.Messages);
            Assert.Equal(confirm ? new[] { "База очищена." } : Array.Empty<string>(), restart);
            Assert.Empty(dialog.Errors);
        });
    [Fact]
    public void Сброс_настроек_сохраняет_отчёты_формы_и_умолчания()
        => UiThread.Run(() =>
        {
            var settings = UserSettings.Current;
            var reports = settings.SavedReports;
            var forms = settings.SavedForms;
            var defaults = settings.OperationDefaults;
            var report = new SavedReport { Name = "Не удалять" };
            var form = new SavedForm { Name = "Не удалять" };
            try
            {
                settings.SavedReports = new() { report };
                settings.SavedForms = new() { form };
                settings.OperationDefaults = new() { ["Проверка"] = "Не удалять" };
                Set(Exported);
                var dialog = new Dialog();
                var vm = Model(dialog);
                foreach (var row in vm.DatabaseSections) row.Clear = row.Title == "Настройки";
                vm.ClearDatabaseCommand.Execute(null);
                Assert.Empty(dialog.Errors);
                Assert.Same(report, Assert.Single(settings.SavedReports));
                Assert.Same(form, Assert.Single(settings.SavedForms));
                Assert.Equal("Не удалять", settings.OperationDefaults["Проверка"]);
                var reopened = Model(dialog);
                Assert.True(reopened.DatabaseSections.Single(r => r.Title == "Настройки").Clear);
            }
            finally
            {
                settings.SavedReports = reports;
                settings.SavedForms = forms;
                settings.OperationDefaults = defaults;
            }
        });
    [Theory]
    [InlineData(true, true)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    public void Очистка_настроек_зависит_от_флажка_и_не_удаляет_данные(bool clear, bool confirm)
        => UiThread.Run(() =>
        {
            Set(Exported);
            var marker = _db.Repo.InsertReturningId("Справочник объектов",
                new Dictionary<string, object?> { ["Название"] = "Сохранить при сбросе настроек" });
            var dialog = new Dialog { ConfirmAnswer = confirm };
            var vm = Model(dialog);
            foreach (var row in vm.DatabaseSections) row.Clear = row.Title == "Настройки" && clear;
            Assert.True(vm.DatabaseSections.Single(r => r.Title == "Настройки").CanClear);
            vm.ClearDatabaseCommand.Execute(null);
            Assert.Empty(dialog.Errors);
            var defaults = new UserSettings();
            foreach (var pair in Exported)
            {
                var property = typeof(UserSettings).GetProperty(pair.Key)!;
                Assert.Equal(clear && confirm ? property.GetValue(defaults) : pair.Value,
                    property.GetValue(UserSettings.Current));
            }
            Assert.Equal(marker, Convert.ToInt32(_db.Repo.FindId("Справочник объектов", "Название", "Сохранить при сбросе настроек")));
        });
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Отдельный_раздел_переносит_все_параметры_только_если_выбран(bool import)
        => UiThread.Run(() =>
        {
            var dialog = new Dialog();
            var vm = Model(dialog);
            Only(vm, "Настройки");
            Set(Exported);
            var path = Path.Combine(DirectoryPath, "параметры.accdb");
            vm.ExportDatabaseTo(path);
            Assert.Empty(dialog.Errors);
            using (var connection = new OleDbConnection($"Provider=Microsoft.ACE.OLEDB.12.0;Data Source={path};OLE DB Services=-4;"))
            {
                connection.Open();
                using var read = new OleDbCommand("SELECT [Данные] FROM [AL_Разделы_экспорта] WHERE [Раздел] = 'system' ORDER BY [Часть]", connection);
                using var reader = read.ExecuteReader();
                var json = "";
                while (reader.Read()) json += reader.GetString(0);
                using var document = JsonDocument.Parse(json);
                Assert.Equal(Exported.Keys.Order(), document.RootElement.EnumerateObject().Select(p => p.Name).Order());
            }
            var local = Exported.ToDictionary(pair => pair.Key, pair => pair.Value is bool b ? (object)!b : pair.Value);
            local[nameof(UserSettings.MainCurrency)] = "Рубли";
            local[nameof(UserSettings.WriteOffMethod)] = Lots.Fifo;
            local[nameof(UserSettings.CustomNow)] = new DateTime(2025, 1, 1);
            Set(local);
            if (!import)
            {
                // Объекты присутствуют в отдельной полной выгрузке; сам раздел параметров пропускается.
                vm.DatabaseSections.Single(r => r.Title == "Объекты и операции").Export = true;
                Set(Exported);
                vm.ExportDatabaseTo(path);
                Set(local);
                foreach (var row in vm.DatabaseSections) row.Import = row.Title == "Объекты и операции";
            }
            vm.ImportDatabaseFrom(path);
            Assert.Empty(dialog.Errors);
            foreach (var expected in import ? Exported : local)
                Assert.Equal(expected.Value, typeof(UserSettings).GetProperty(expected.Key)!.GetValue(UserSettings.Current));
            Assert.Equal(import, new AppState().SyncWithCounterparties); // состояние нового сеанса
        });

    [Fact]
    public void Строка_параметров_доступна_для_очистки_экспорта_и_импорта()
        => UiThread.Run(() =>
        {
            UserSettings.Current.DatabaseSectionChoices = new();
            UserSettings.Current.SyncWithCounterparties = true;
            var vm = new SystemParametersViewModel(new AppState(), _db.Repo, new Dialog(), _ => { });
            var view = new SystemParametersView { DataContext = vm };
            view.Tabs.SelectedIndex = 2;
            var window = new Window { Content = view, Width = 1100, Height = 800, Left = -10000,
                Top = -10000, ShowActivated = false, ShowInTaskbar = false };
            try
            {
                window.Show();
                void Pump() { for (var i = 0; i < 3; i++) { UiThread.DoEvents(); window.UpdateLayout(); } }
                Pump();
                var section = Assert.Single(vm.DatabaseSections, r => r.Title == "Настройки");
                var grid = (DataGrid)view.FindName("DatabaseSectionsGrid");
                grid.ScrollIntoView(section);
                Pump();
                var row = UiThread.Find<DataGridRow>(grid).Single(r => ReferenceEquals(r.Item, section));
                CheckBox Box(string path) => UiThread.Find<CheckBox>(row).Single(c =>
                    c.GetBindingExpression(ToggleButton.IsCheckedProperty)?.ParentBinding.Path.Path == path);
                Assert.True(Box("Clear").IsEnabled);
                Assert.False(Box("Clear").IsChecked);
                Assert.True(Box("Export").IsChecked);
                Assert.True(Box("Import").IsChecked);
                view.Tabs.SelectedIndex = 1;
                Pump();
                var sync = UiThread.Find<CheckBox>(view).Single(c =>
                    c.GetBindingExpression(ToggleButton.IsCheckedProperty)?.ParentBinding.Path.Path == "AppState.SyncWithCounterparties");
                Assert.True(sync.IsChecked);
            }
            finally { window.Close(); }
        });

    [Fact]
    public void Старый_файл_без_раздела_параметров_не_меняет_галочку_обмена()
        => UiThread.Run(() =>
        {
            UserSettings.Current.SyncWithCounterparties = true;
            var path = _db.Repo.ExportDatabase(Path.Combine(DirectoryPath, "старый.accdb"));
            var dialog = new Dialog();
            var vm = Model(dialog);
            foreach (var row in vm.DatabaseSections)
                row.Import = row.Title is "Объекты и операции" or "Настройки";
            vm.ImportDatabaseFrom(path);
            Assert.Empty(dialog.Errors);
            Assert.True(UserSettings.Current.SyncWithCounterparties);
        });

    [Fact]
    public void Повреждённые_параметры_отклоняются_до_замены_базы()
        => UiThread.Run(() =>
        {
            var dialog = new Dialog();
            var vm = Model(dialog);
            Only(vm, "Настройки");
            var path = Path.Combine(DirectoryPath, "повреждённые.accdb");
            vm.ExportDatabaseTo(path);
            using (var connection = new OleDbConnection($"Provider=Microsoft.ACE.OLEDB.12.0;Data Source={path};OLE DB Services=-4;"))
            {
                connection.Open();
                using var update = new OleDbCommand("UPDATE [AL_Разделы_экспорта] SET [Данные] = ? WHERE [Раздел] = 'system'", connection);
                update.Parameters.AddWithValue("?", "{\"SyncWithCounterparties\":\"bad\"}");
                Assert.Equal(1, update.ExecuteNonQuery());
            }
            var original = UserSettings.Current.SyncWithCounterparties;
            vm.ImportDatabaseFrom(path);
            Assert.Single(dialog.Errors);
            Assert.Equal(original, UserSettings.Current.SyncWithCounterparties);
            Assert.Empty(Directory.GetFiles(DirectoryPath, "*_до импорта_*.accdb"));
        });
}
