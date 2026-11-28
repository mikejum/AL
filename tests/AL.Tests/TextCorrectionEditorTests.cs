using System.Data;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using AL.Data;
using AL.ViewModels;
using AL.Views;
using Xunit;

namespace AL.Tests;

[Collection("Настройки программы")]
public sealed class TextCorrectionEditorTests
{
    [Theory]
    [InlineData(false, true, false)]
    [InlineData(true, true, false)]
    [InlineData(false, false, false)]
    [InlineData(false, true, true)]
    public void Зависимая_операция_использует_стандартный_редактор_с_запертыми_объектами(bool phase, bool save, bool restore)
        => UiThread.Run(() =>
        {
            using var db = new TestBase();
            using var host = new MainHost(db);
            var values = Array.Empty<PhaseValueData>();
            var name = db.Repo.InsertReturningId("Справочник объектов", new Dictionary<string, object?> { ["Название"] = "Гайка" });
            var moment = DateTime.Now.AddMinutes(-10);
            moment = moment.AddTicks(-(moment.Ticks % TimeSpan.TicksPerMinute));
            var fieldId = phase
                ? db.Repo.InsertReturningId("Поля фазы", new Dictionary<string, object?> { ["Расходы"] = false, ["Название поля"] = "Упаковка", ["Порядок"] = 100 })
                : db.Repo.InsertReturningId("Поля операции", new Dictionary<string, object?> { ["Название поля"] = "Упаковка", ["Порядок"] = 100 });
            db.Repo.AddObjectsWithMerge(db.Me, null, moment,
                new[] { new ObjectAddData(name, moment, 4, null, null) }, values, values);
            int Scalar(string sql) => Convert.ToInt32(db.Repo.Query(sql, Array.Empty<object?>()).Rows[0][0]);
            var block = Scalar("SELECT MAX([ID]) FROM [Операционные блоки]");
            var operation = Scalar($"SELECT [ID] FROM [Операции] WHERE [Блок] = {block} AND [Создание] = 0");
            var source = db.Repo.FindCurrentObjectByCatalog(db.Me, name, allowNegative: true)!.Value;
            db.Repo.ModifyObjects(new[] { new ModifyObjectInput(source, 6, null, null, "Гайка") },
                moment.AddMinutes(1), moment.AddMinutes(1), null, values, values, values);
            var live = db.LiveObjectIds().OrderBy(id => id).ToArray();
            var lastBlock = Scalar("SELECT MAX([ID]) FROM [Операционные блоки]");
            var originalMoment = db.Repo.GetOperationMoments(operation);
            var fix = new FixOperationsViewModel(db.Repo,
                new MainHost.StateStub { CurrentSubjectId = db.Me }, host.Dialog, host.Shell);
            fix.FocusBlock(block);
            host.Shell.Answer = content =>
            {
                var editor = Assert.IsType<CorrectOperationViewModel>(content);
                var view = new CorrectOperationView { DataContext = editor };
                var window = new Window { Content = view, Width = 1200, Height = 900,
                    Left = -10000, Top = -10000, ShowInTaskbar = false, ShowActivated = false };
                try
                {
                    window.Show();
                    for (var i = 0; i < 3; i++) { UiThread.DoEvents(); window.UpdateLayout(); }
                    Dispatcher.CurrentDispatcher.Invoke(DispatcherPriority.SystemIdle, new Action(() => { }));
                    var panel = Assert.Single(UiThread.Find<TabbedAddPanel>(view));
                    Assert.Contains(UiThread.Find<HelpButton>(panel), button => button.Topic == "Исправить");
                    var tabs = (TabControl)panel.FindName("Tabs");
                    Assert.Equal(2, tabs.Items.Count);
                    Assert.Equal("#FFFFFDE7", ((TabItem)tabs.Items[0]).Background.ToString());
                    Assert.Equal("#FFBDF9FC", ((TabItem)tabs.Items[1]).Background.ToString());
                    Assert.DoesNotContain(UiThread.Find<TabControl>(view), t => t.Name == "LowerTabs");
                    var browsers = UiThread.Find<CurrentObjectsView>(panel).ToArray();
                    Assert.NotEmpty(browsers);
                    Assert.All(browsers.SelectMany(UiThread.Find<DataGrid>), g => Assert.True(g.IsReadOnly));
                    var grid = (DataGrid)panel.FindName("OpGrid");
                    Assert.NotEmpty(HeightSplitter.GetKey(grid));
                    var fields = grid.Items.OfType<FieldEntry>().ToArray();
                    Assert.All(fields.Where(f => f.Name is "Момент операции" or "Момент регистрации"), f => Assert.True(f.IsReadOnly));
                    var field = editor.AfterFields.Single(f => f.SourceFieldId == fieldId
                        && (phase ? f.FieldGroup?.StartsWith("phase:") == true : f.FieldGroup == "operation"));
                    Assert.Contains(field, fields);
                    grid.ScrollIntoView(field);
                    grid.CurrentCell = new DataGridCellInfo(field, grid.Columns[1]);
                    Assert.True(grid.BeginEdit());
                    UiThread.DoEvents();
                    var input = Assert.Single(UiThread.Find<TextBox>(grid), t => ReferenceEquals(t.DataContext, field));
                    input.Text = "Коробка";
                    if (restore)
                    {
                        UiThread.DoEvents();
                        var button = (RestoreOperationButton)panel.FindName("RestoreButton");
                        Assert.True(button.IsEnabled);
                        button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                        UiThread.DoEvents();
                        Assert.Equal(string.Empty, field.Value);
                        input.Text = "Коробка";
                    }
                    if (!save)
                    {
                        ((Button)panel.FindName("BackButton")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                        return false;
                    }
                    var extra = (Expander)panel.FindName("ExtraFieldsHost");
                    Assert.False(extra.IsExpanded);
                    editor.CorrectionFields.Single(f => f.Name == "Комментарий").Value = "Причина исправления";
                    var correctionTime = editor.CorrectionFields.Single(f => f.Name == "Момент операции");
                    correctionTime.Value = DateTime.Now.AddDays(1).ToString("dd-MM-yyyy HH:mm");
                    ((Button)panel.FindName("OkButton")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    Assert.Equal(0, host.Shell.Closed);
                    Assert.True(extra.IsExpanded);
                    correctionTime.Value = DateTime.Now.AddMinutes(-1).ToString("dd-MM-yyyy HH:mm");
                    ((Button)panel.FindName("OkButton")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    Assert.True(host.Shell.Closed > 0);
                    return true;
                }
                finally { window.Close(); }
            };
            Assert.Equal(save, fix.RunAction());
            Assert.Equal(live, db.LiveObjectIds().OrderBy(id => id).ToArray());
            Assert.DoesNotContain(block, db.Repo.GetUndoneOperationBlocks());
            Assert.Equal(originalMoment, db.Repo.GetOperationMoments(operation));
            var corrected = db.Repo.GetOperationCorrection(operation);
            var text = phase ? corrected.Phases.Single(p => !p.IsExpense).Values : corrected.OperationValues;
            if (save)
            {
                Assert.Equal("Коробка", text[fieldId]);
                Assert.Equal(16, Scalar("SELECT [Действие] FROM [Операционные блоки] WHERE [ID] = (SELECT MAX([ID]) FROM [Операционные блоки])"));
                var correction = Scalar("SELECT MAX([ID]) FROM [Операции]");
                Assert.Equal("Причина исправления", db.Repo.GetOperationCorrection(correction).Comment);
            }
            else
            {
                Assert.False(text.ContainsKey(fieldId));
                Assert.Equal(lastBlock, Scalar("SELECT MAX([ID]) FROM [Операционные блоки]"));
            }
        });
}
