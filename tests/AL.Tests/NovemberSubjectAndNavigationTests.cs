using System.Data;
using AL.Services;
using AL.ViewModels;
using AL.Views;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace AL.Tests;

[Collection("Настройки программы")]
public sealed class NovemberSubjectAndNavigationTests : IDisposable
{
    private readonly TestBase _db = new();
    public void Dispose() => _db.Dispose();

    [Theory]
    [InlineData(false, 1, AL.Data.SubjectSide.OwnTab)]
    [InlineData(false, 2, AL.Data.SubjectSide.OwnTab)]
    [InlineData(true, 1, AL.Data.SubjectSide.OwnTab)]
    [InlineData(true, 2, AL.Data.SubjectSide.OwnTab)]
    [InlineData(false, 1, AL.Data.SubjectSide.OtherTab)]
    [InlineData(false, 2, AL.Data.SubjectSide.OtherTab)]
    [InlineData(true, 1, AL.Data.SubjectSide.OtherTab)]
    [InlineData(true, 2, AL.Data.SubjectSide.OtherTab)]
    [InlineData(false, 1, AL.Data.SubjectSide.WorkerTab)]
    [InlineData(false, 2, AL.Data.SubjectSide.WorkerTab)]
    [InlineData(true, 1, AL.Data.SubjectSide.WorkerTab)]
    [InlineData(true, 2, AL.Data.SubjectSide.WorkerTab)]
    public void После_добавления_выделены_все_новые_субъекты(bool picker, int count, int tab)
        => UiThread.Run(() =>
        {
            using var host = new MainHost(_db);
            host.Services.GetRequiredService<IAppState>().CurrentSubjectId = _db.Me;
            _db.AddSubject("Альфа", tab);
            var subjects = host.Services.GetRequiredService<SettingsViewModel>().Subjects;
            var oldTab = UserSettings.Current.SubjectsTab;
            var oldPickerTab = UserSettings.Current.CounterpartyTab;
            var app = System.Windows.Application.Current;
            var previousWindow = app.MainWindow;
            subjects.SelectedSideTab = tab;
            subjects.IsFormMode = false;
            subjects.Load();
            System.Windows.Controls.UserControl view = picker
                ? new SubjectPickPanel(_db.Repo, host.Shell, host.Dialog, startTab: tab)
                : new ReferenceTableView { DataContext = subjects };
            var window = new System.Windows.Window { DataContext = host.Main, Content = view, Width = 1100, Height = 700,
                ShowActivated = false, ShowInTaskbar = false, Left = -10000 };
            app.MainWindow = window;
            window.Show();
            try
            {
                UiThread.DoEvents();
                var names = new[] { "Новый А", "Новый Б" }.Take(count).ToArray();
                host.Shell.Answer = content =>
                {
                    var panel = Assert.IsType<TabbedAddPanel>(content);
                    for (var i = 0; i < names.Length; i++)
                    {
                        if (i > 0)
                            Invoke(panel, "OnAddRecord");
                        Assert.Single(panel.Records[i].Fields, f => f.Name == subjects.UniqueColumn).Value = names[i];
                    }
                    Invoke(panel, "OnOk");
                    return true;
                };
                Invoke(view, picker ? "OnAddSubject" : "OnAddRecord");
                UiThread.DoEvents();

                var grid = Assert.IsType<System.Windows.Controls.DataGrid>(view.FindName(picker ? "SubjectsGrid" : "Grid"));
                Assert.Equal(tab, picker
                    ? Assert.IsType<System.Windows.Controls.TabControl>(view.FindName("SideTabs")).SelectedIndex
                    : subjects.SelectedSideTab);
                Assert.Contains(grid.Items.OfType<DataRowView>(), row => (string)row["Имя"] == "Альфа");
                Assert.Equal(names.Order(), grid.SelectedItems.OfType<DataRowView>().Select(row => (string)row["Имя"]).Order());
                Assert.Empty(host.Dialog.Messages);
            }
            finally
            {
                app.MainWindow = previousWindow;
                window.Close();
                UserSettings.Current.SubjectsTab = oldTab;
                UserSettings.Current.CounterpartyTab = oldPickerTab;
            }

            static void Invoke(System.Windows.Controls.UserControl control, string handler)
                => control.GetType().GetMethod(handler, System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!
                    .Invoke(control, new object[] { control, new System.Windows.RoutedEventArgs() });
        });

    [Fact]
    public void Текущий_субъект_потребляет_но_не_получает_и_не_передаёт_самому_себе()
        => UiThread.Run(() =>
        {
            MainHost.SeedObject(_db);
            using var host = new MainHost(_db);
            var operations = (OperationsViewModel)host.Main.Nodes[0];
            var state = host.Services.GetRequiredService<IAppState>();
            state.CurrentSubjectId = _db.Me;
            var chooser = (ObjectChooserViewModel)operations.Objects;
            var picker = new SubjectPickPanel(_db.Repo, host.Shell, host.Dialog, startTab: AL.Data.SubjectSide.OwnTab);
            var subjects = (DataView)((System.Windows.Controls.DataGrid)picker.FindName("SubjectsGrid")).ItemsSource;
            Assert.Contains(subjects.Cast<DataRowView>(), r => Convert.ToInt32(r["ID"]) == _db.Me);
            var actions = chooser.ExecutionActions.OfType<CurrentObjectsViewModel>().ToList();
            var transfer = actions.OfType<TransferObjectsViewModel>().Single();
            transfer.AdoptSubject(_db.Me, "Я сам");
            Assert.False(transfer.RunSelectionAction(Array.Empty<DataRowView>()));
            Assert.True(transfer.SubjectMissingMessage);
            Assert.Contains(SubjectChoiceRules.SelfOnlyConsumption, host.Dialog.Messages);
            Assert.False(transfer.RunSecondSelectionAction(Array.Empty<DataRowView>(), blank: true));
            Assert.Equal(0, host.Shell.Shown);

            var consume = actions.OfType<ConsumeObjectsViewModel>().Single();
            Assert.True(consume.SetConsumer(_db.Me));
            var flow = new GiveFlow(chooser, _db.Repo, state, host.Dialog, host.Shell);
            Assert.Equal(GiveKind.Consume, flow.ChoicesFor(_db.Me, Array.Empty<DataRowView>()).Default);

            consume.Activate();
            consume.FilterArticle = null;
            var sample = consume.View!.Cast<DataRowView>().Single(r => r["Название"].ToString() == "Образец");
            consume.RunSelectionAction(new[] { sample });
            Assert.Contains(host.Shell.Contents, c => c is ConsumeOperationViewModel);
        });

    [Fact]
    public void Переход_к_операции_выделяет_цель_до_показа_и_сохраняет_при_активации()
        => UiThread.Run(() =>
        {
            MainHost.SeedObject(_db);
            using var host = new MainHost(_db);
            var operations = host.Main.Reports.Operations;
            var obj = _db.Repo.GetObjectsInfo(_db.LiveObjectIds()).Single(o => o.Name == "Образец");
            var target = _db.Repo.FindCreatingOperationOf(obj.Id)!.Value;
            foreach (var form in new[] { false, true })
            {
                operations.IsFormMode = form;
                operations.LocateByObject(obj.Id);
                Assert.Equal(target, Convert.ToInt32(operations.SelectedRow!["ID"]));
                operations.Activate();
                Assert.Equal(target, Convert.ToInt32(operations.SelectedRow!["ID"]));
            }
        });

    [Fact]
    public void Страница_цен_использует_шапку_оболочки()
        => UiThread.Run(() =>
        {
            using var host = new MainHost(_db);
            _ = host.Main;
            var settings = host.Services.GetRequiredService<SettingsViewModel>();
            Assert.Equal("Цены и коэффициенты", settings.PriceObjects.MenuTitle);
            Assert.Equal("Цены и коэффициенты", settings.PriceObjects.HeaderText);
            Assert.True(settings.PriceObjects.ShowBackButton);
            Assert.False(settings.PriceObjects.ShowsEmbeddedHeader);
            Assert.Equal("Properties", LangEn.Map["Свойства"]);
            Assert.Equal("Units of measurement", LangEn.Map["Единицы измерения"]);
        });

    [Fact]
    public void Очистка_иерархии_и_старые_подписи_сохранённой_трассировки()
        => UiThread.Run(() =>
        {
            using var host = new MainHost(_db);
            var setup = host.Main.Reports.Setup;
            setup.Chosen.Clear();
            setup.ColumnChosen.Clear();
            var row = new CharacteristicItem("Объект", "Название");
            var column = new CharacteristicItem("Субъект", "Имя");
            setup.Chosen.Add(row);
            setup.ColumnChosen.Add(column);
            setup.ChosenSelected = row;
            setup.ColumnsActive = false;
            setup.ClearHierarchyCommand.Execute(null);
            Assert.Empty(setup.Chosen);
            Assert.Single(setup.ColumnChosen);
            Assert.Null(setup.ChosenSelected);
            setup.ColumnsActive = true;
            setup.ColumnSelected = column;
            setup.ClearHierarchyCommand.Execute(null);
            Assert.Empty(setup.ColumnChosen);
            Assert.Null(setup.ColumnSelected);

            var trace = new TraceSetupViewModel(_db.Repo, new MainHost.StateStub(), host.Dialog, host.Shell, 0, "");
            var legacy = new SavedTraceReport { Name = "Прежний отчёт", Rows = new()
            {
                new SavedTraceRow { Conditions = new()
                {
                    new SavedTraceCondition { Section = "Операции (выбытие)", Field = "№", Values = new() { "33. Потребить" } }
                }, Levels = new() { new SavedTraceField { Section = "Фаза (по приходу)", Field = "Доходы" } } }
            } };
            trace.LoadFrom(legacy);
            Assert.Equal("Операции (расход)", trace.Conditions.Single().Field.Section);
            Assert.Equal(new AL.Data.CharacteristicKey(AL.Data.CharacteristicKey.DepartureOpCategory, "№"), trace.KeyOf(trace.Conditions.Single().Field));
            Assert.Equal("Фаза (приход)", trace.Levels.Single().Section);
            Assert.Equal("Операции (расход)", trace.BuildSaved("Новый отчёт").Rows[0].Conditions[0].Section);
        });

    [Fact]
    public void Стрелки_отчётов_учитывают_границы_списков_и_активную_иерархию()
        => UiThread.Run(() =>
        {
            using var host = new MainHost(_db);
            var reports = host.Main.Reports;
            var saved = reports.SavedReports;
            saved.Reports.Clear();
            var a = new SavedReport { Name = "Первый" };
            var b = new SavedReport { Name = "Последний" };
            saved.Reports.Add(a);
            saved.Reports.Add(b);
            saved.Selected = a;
            Assert.False(saved.MoveUpCommand.CanExecute(null));
            Assert.True(saved.MoveDownCommand.CanExecute(null));
            saved.Selected = b;
            Assert.True(saved.MoveUpCommand.CanExecute(null));
            Assert.False(saved.MoveDownCommand.CanExecute(null));
            saved.Reports.Remove(a);
            Assert.False(saved.MoveUpCommand.CanExecute(null));

            var traceList = reports.TraceReports;
            traceList.Reports.Clear();
            var ta = new SavedTraceReport { Name = "Первый" };
            var tb = new SavedTraceReport { Name = "Последний" };
            traceList.Reports.Add(ta);
            traceList.Reports.Add(tb);
            traceList.Selected = ta;
            Assert.False(traceList.MoveUpCommand.CanExecute(null));
            Assert.True(traceList.MoveDownCommand.CanExecute(null));
            traceList.Selected = tb;
            Assert.True(traceList.MoveUpCommand.CanExecute(null));
            Assert.False(traceList.MoveDownCommand.CanExecute(null));

            var setup = reports.Setup;
            setup.Chosen.Clear();
            setup.ColumnChosen.Clear();
            setup.ColumnsActive = false;
            var first = new CharacteristicItem("Объект", "Название");
            var last = new CharacteristicItem("Субъект", "Имя");
            setup.Chosen.Add(first);
            setup.Chosen.Add(last);
            setup.ChosenSelected = first;
            Assert.False(setup.MoveUpCommand.CanExecute(null));
            Assert.True(setup.MoveDownCommand.CanExecute(null));
            setup.ChosenSelected = last;
            Assert.True(setup.MoveUpCommand.CanExecute(null));
            Assert.False(setup.MoveDownCommand.CanExecute(null));
            setup.ColumnChosen.Add(first);
            setup.ColumnSelected = first;
            setup.ColumnsActive = true;
            Assert.False(setup.MoveUpCommand.CanExecute(null));
            Assert.False(setup.MoveDownCommand.CanExecute(null));

            var trace = new TraceSetupViewModel(_db.Repo, new MainHost.StateStub(), host.Dialog, host.Shell, 0, "");
            trace.Levels.Clear();
            var level = new TraceField("Название", false);
            var tail = new TraceField("Имя", false);
            trace.Levels.Add(level);
            trace.Levels.Add(tail);
            trace.ActivePane = 2;
            trace.SelectedLevel = level;
            Assert.False(trace.LevelUpCommand.CanExecute(null));
            Assert.True(trace.LevelDownCommand.CanExecute(null));
            trace.SelectedLevel = tail;
            Assert.True(trace.LevelUpCommand.CanExecute(null));
            Assert.False(trace.LevelDownCommand.CanExecute(null));
            trace.ActivePane = 3;
            trace.DetailFields.Add(level);
            trace.SelectedDetailField = level;
            Assert.False(trace.LevelUpCommand.CanExecute(null));
            Assert.False(trace.LevelDownCommand.CanExecute(null));
        });
}
