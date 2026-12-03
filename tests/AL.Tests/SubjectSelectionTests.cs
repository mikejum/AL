using System.Data;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using AL.Data;
using AL.Services;
using AL.ViewModels;
using AL.Views;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace AL.Tests;

[Collection("Настройки программы")]
public sealed class SubjectSelectionTests
{
    [Theory]
    [InlineData(false, SubjectSide.OwnTab)]
    [InlineData(false, SubjectSide.OtherTab)]
    [InlineData(false, SubjectSide.WorkerTab)]
    [InlineData(true, SubjectSide.OwnTab)]
    [InlineData(true, SubjectSide.OtherTab)]
    [InlineData(true, SubjectSide.WorkerTab)]
    public void Новый_субъект_из_окна_выбора_сохраняется_в_ссылочном_поле(bool dependent, int group)
        => UiThread.Run(() =>
        {
            using var db = new TestBase();
            using var host = new MainHost(db);
            var state = host.Services.GetRequiredService<IAppState>();
            state.CurrentSubjectId = db.Me;
            const string property = "Подотчет";
            const string objectName = "Новый объект";
            const string subjectName = "Новый субъект из выбора";
            var catalog = host.Services.GetRequiredService<ObjectsRefViewModel>();
            ReferenceTableViewModel? reference = null;
            AddOperationViewModel? add = null;
            string? dependentTable = null;
            List<FieldEntry> fields;
            if (dependent)
            {
                var extra = db.Repo.CreateExtraReference(SubjectLink.ObjectsTable, "Название");
                dependentTable = extra.TableName;
                db.Repo.AddLinkColumn(extra.TableName, property);
                reference = ReferenceTableViewModel.ForExtra("Допсправочник: Название",
                    new ReferenceTableOptions { TableName = extra.TableName, IdColumn = "ID", UniqueColumn = "Название" },
                    db.Repo, host.Dialog, host.Shell, 2);
                reference.Load();
                fields = reference.BuildFields(null);
            }
            else
            {
                db.Repo.AddLinkColumn(SubjectLink.ObjectsTable, property);
                catalog.Load();
                add = new AddOperationViewModel(catalog, db.Repo, state, host.Dialog, host.Shell);
                fields = add.BuildOperationFieldsFor(null);
                fields.Single(f => f.Name == "Количество").Value = "1";
            }
            fields.Single(f => f.Name == "Название").Value = objectName;
            var field = fields.Single(f => f.Name == property);
            Assert.DoesNotContain(subjectName, field.Suggestions!);
            var content = new ContentControl { Content = field,
                ContentTemplate = (DataTemplate)Application.Current.FindResource("FormIcon_LinkChoice") };
            var window = new Window { DataContext = host.Main, Content = content, Width = 500, Height = 100,
                ShowActivated = false, ShowInTaskbar = false, Left = -10000, Top = -10000 };
            var previousWindow = Application.Current.MainWindow;
            var previousShow = SubjectSelection.Show;
            var previousTab = UserSettings.Current.CounterpartyTab;
            var previousSubjectsTab = UserSettings.Current.SubjectsTab;
            try
            {
                Application.Current.MainWindow = window;
                SubjectSelection.Show = f => SubjectSelection.Open(f, db.Repo, host.Shell, host.Dialog);
                host.Shell.Answer = modal =>
                {
                    if (modal is TabbedAddPanel editor)
                    {
                        var grid = (DataGrid)editor.FindName("RecordGrid");
                        grid.Items.Cast<FieldEntry>().Single(f => f.Name == "Имя").Value = subjectName;
                        Invoke(editor, "OnOk");
                        return true;
                    }
                    var picker = Assert.IsType<SubjectPickPanel>(modal);
                    window.Content = picker; window.Height = 650; window.Activate(); UiThread.DoEvents();
                    ((TabControl)picker.FindName("SideTabs")).SelectedIndex = group;
                    Invoke(picker, "OnAddSubject");
                    UiThread.DoEvents();
                    var subjects = (DataGrid)picker.FindName("SubjectsGrid");
                    Assert.Equal(subjectName, Assert.IsType<DataRowView>(subjects.SelectedItem)["Имя"]);
                    Assert.True(subjects.IsKeyboardFocusWithin);
                    Invoke(picker, "OnChoose");
                    Assert.Equal(subjectName, picker.ChosenName);
                    window.Content = content;
                    return true;
                };
                window.Show(); UiThread.DoEvents();
                UiThread.Find<Button>(content).Single(b => b.Name == "BrowseSubjects")
                    .RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
                Assert.Equal(subjectName, field.Value);
                var id = Convert.ToInt32(db.Repo.FindId("Справочник субъектов", "Имя", subjectName));
                if (dependent)
                {
                    Assert.True(reference!.SaveRecord(null, fields), string.Join(" | ", host.Dialog.Messages));
                    Assert.Equal(id, Convert.ToInt32(db.Repo.Query($"SELECT [{property}] FROM [{dependentTable}]", Array.Empty<object?>()).Rows[0][0]));
                }
                else
                {
                    Assert.True(add!.CommitObjects(new[] { ((IReadOnlyList<FieldEntry>)fields, (DataRowView?)null) }, add.BuildOperationLevelFields()),
                        string.Join(" | ", host.Dialog.Messages));
                    var links = Assert.Single(db.Repo.GetSubjectLinks(db.LiveObjectIds()));
                    Assert.Equal(id, links.Value[property]);
                }
                Assert.Empty(host.Dialog.Messages);
            }
            finally
            {
                SubjectSelection.Show = previousShow;
                Application.Current.MainWindow = previousWindow;
                window.Close();
                UserSettings.Current.CounterpartyTab = previousTab;
                UserSettings.Current.SubjectsTab = previousSubjectsTab;
            }

            static void Invoke(UserControl control, string method)
                => control.GetType().GetMethod(method, BindingFlags.Instance | BindingFlags.NonPublic)!
                    .Invoke(control, new object[] { control, new RoutedEventArgs() });
        });

    [Theory]
    [InlineData(true, true, SubjectSide.OwnTab)]
    [InlineData(true, true, SubjectSide.OtherTab)]
    [InlineData(true, true, SubjectSide.WorkerTab)]
    [InlineData(true, false, SubjectSide.OwnTab)]
    [InlineData(false, true, SubjectSide.OwnTab)]
    [InlineData(false, true, SubjectSide.OtherTab)]
    [InlineData(false, true, SubjectSide.WorkerTab)]
    [InlineData(false, false, SubjectSide.OwnTab)]
    public void Ссылка_и_контрагент_выбираются_через_три_точки(bool link, bool accept, int group)
        => UiThread.Run(() =>
        {
            using var db = new TestBase();
            var shell = new MainHost.ShellStub();
            var dialog = new MainHost.DialogStub();
            var id = db.AddSubject("Выбранный участник", group);
            var field = new FieldEntry { Name = link ? "Подотчет" : "Контрагент", IsObjectLevel = true,
                IconKind = link ? FieldEntry.LinkChoiceKind : null, Value = "Прежнее",
                Suggestions = new[] { "Прежнее" } };
            var content = new ContentControl { Content = field, ContentTemplate = (DataTemplate)Application.Current.FindResource(
                link ? "FormIcon_LinkChoice" : "FormQuickCombo") };
            var window = new Window { Content = content, Width = 500, Height = 100, ShowActivated = false,
                ShowInTaskbar = false, Left = -10000, Top = -10000 };
            var previous = SubjectSelection.Show;
            var previousTab = UserSettings.Current.CounterpartyTab;
            var marker = db.Repo.LastBlockId();
            try
            {
                SubjectSelection.Show = f => SubjectSelection.Open(f, db.Repo, shell, dialog);
                shell.Answer = selected =>
                {
                    var picker = Assert.IsType<SubjectPickPanel>(selected);
                    ((TabControl)picker.FindName("SideTabs")).SelectedIndex = group;
                    var grid = (DataGrid)picker.FindName("SubjectsGrid");
                    grid.SelectedItem = grid.Items.Cast<DataRowView>().Single(r => Convert.ToInt32(r["ID"]) == id);
                    if (accept)
                        typeof(SubjectPickPanel).GetMethod("OnChoose", BindingFlags.Instance | BindingFlags.NonPublic)!
                            .Invoke(picker, new object[] { picker, new RoutedEventArgs() });
                    return accept;
                };
                window.Show(); UiThread.DoEvents();
                var button = Assert.Single(UiThread.Find<Button>(content), b => b.Name == "BrowseSubjects");
                Assert.True(button.IsVisible);
                button.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
                UiThread.DoEvents();
                Assert.Equal(1, shell.Shown);
                Assert.Equal(accept ? "Выбранный участник" : "Прежнее", field.Value);
                if (accept)
                {
                    Assert.Contains("Выбранный участник", field.Suggestions!);
                    if (link) Assert.Contains(Lang.T(SubjectLink.NoLink), field.Suggestions!);
                }
                field.IsReadOnly = true; UiThread.DoEvents();
                Assert.False(button.IsVisible);
                SubjectSelection.Open(field, db.Repo, shell, dialog);
                Assert.Equal(1, shell.Shown);
                Assert.Equal(marker, db.Repo.LastBlockId());
                Assert.Empty(dialog.Messages);
            }
            finally
            {
                SubjectSelection.Show = previous;
                UserSettings.Current.CounterpartyTab = previousTab;
                window.Close();
            }
        });

    [Theory]
    [InlineData(true, SubjectSide.OwnTab)]
    [InlineData(true, SubjectSide.OtherTab)]
    [InlineData(true, SubjectSide.WorkerTab)]
    [InlineData(false, SubjectSide.OwnTab)]
    public void Три_точки_открывают_выбор_и_обновляют_получателя_без_выполнения_операции(bool accept, int group)
        => UiThread.Run(() =>
        {
            using var db = new TestBase();
            MainHost.SeedObject(db);
            var shell = new MainHost.ShellStub();
            var dialog = new MainHost.DialogStub();
            var vm = new DeleteOperationViewModel(db.Repo,
                new MainHost.StateStub { CurrentSubjectId = db.Me }, dialog, shell, db.LiveObjectIds());
            Assert.True(vm.Load());
            var field = vm.Fields.Single(f => f.Name == "Получатель");
            var id = db.AddSubject("Новый участник", group);
            var marker = db.Repo.LastBlockId();
            var host = new DataGrid { ItemsSource = new[] { field }, AutoGenerateColumns = false,
                CanUserAddRows = false };
            host.Columns.Add(new DataGridTemplateColumn
            {
                CellTemplate = (DataTemplate)Application.Current.FindResource("FormQuickCombo"),
                Width = new DataGridLength(1, DataGridLengthUnitType.Star)
            });
            var window = new Window { Content = host, Width = 600, Height = 100, ShowActivated = false,
                ShowInTaskbar = false, Left = -10000, Top = -10000 };
            var previous = SubjectSelection.Show;
            var previousTab = UserSettings.Current.CounterpartyTab;
            try
            {
                SubjectSelection.Show = f => SubjectSelection.Open(f, db.Repo, shell, dialog);
                shell.Answer = content =>
                {
                    var picker = Assert.IsType<SubjectPickPanel>(content);
                    var tabs = (TabControl)picker.FindName("SideTabs");
                    Assert.Equal(3, tabs.Items.Count);
                    tabs.SelectedIndex = group;
                    var grid = (DataGrid)picker.FindName("SubjectsGrid");
                    grid.SelectedItem = grid.Items.Cast<DataRowView>().Single(r => Convert.ToInt32(r["ID"]) == id);
                    if (accept)
                        typeof(SubjectPickPanel).GetMethod("OnChoose", BindingFlags.Instance | BindingFlags.NonPublic)!
                            .Invoke(picker, new object[] { picker, new RoutedEventArgs() });
                    return accept;
                };
                window.Show();
                UiThread.DoEvents();
                var button = UiThread.Find<Button>(host).Single(b => b.Name == "BrowseSubjects");
                Assert.Equal(Visibility.Visible, button.Visibility);
                button.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
                UiThread.DoEvents();
                Assert.Equal(1, shell.Shown);
                Assert.Equal(accept ? "Новый участник" : "", field.Value);
                Assert.Equal(accept, vm.HasGiveSwitch);
                Assert.Equal(marker, db.Repo.LastBlockId());
                if (accept)
                    Assert.Contains("Новый участник", UiThread.Find<ComboBox>(host).Single().Items.Cast<string>());
                Assert.Empty(dialog.Messages);
            }
            finally
            {
                SubjectSelection.Show = previous;
                UserSettings.Current.CounterpartyTab = previousTab;
                window.Close();
            }
        });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Обычное_или_запертое_поле_не_открывает_выбор(bool readOnly)
        => UiThread.Run(() =>
        {
            using var db = new TestBase();
            var shell = new MainHost.ShellStub();
            var field = new FieldEntry { Name = "Поле", IsCounterpartyChoice = readOnly,
                IsReadOnly = readOnly, Suggestions = new[] { "Прежнее" }, Value = "Прежнее" };
            var styles = new SharedStyles();
            var content = (FrameworkElement)((DataTemplate)styles["FormQuickCombo"]).LoadContent();
            content.DataContext = field;
            UiThread.DoEvents();
            var button = UiThread.Find<Button>(content).Single(b => b.Name == "BrowseSubjects");
            Assert.Equal(Visibility.Collapsed, button.Visibility);
            SubjectSelection.Open(field, db.Repo, shell, new MainHost.DialogStub());
            Assert.Equal(0, shell.Shown);
            Assert.Equal("Прежнее", field.Value);
        });
}
