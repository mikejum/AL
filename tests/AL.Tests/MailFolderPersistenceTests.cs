using System.Data;
using System.IO;
using System.Reflection;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using AL.Data;
using AL.Services;
using AL.ViewModels;
using AL.Views;
using Xunit;

namespace AL.Tests;

[Collection("Настройки программы")]
public sealed class MailFolderPersistenceTests : IDisposable
{
    private readonly TestBase _db = new();
    private readonly string _incoming = UserSettings.Current.IncomingFolder;
    private readonly string _outgoing = UserSettings.Current.OutgoingFolder;
    private readonly Dictionary<string, int> _modes = new(UserSettings.Current.ViewModeByReport);
    private readonly int _subjectsTab = UserSettings.Current.SubjectsTab;
    private readonly DownloadFolder.IIndividualFolders? _individual = DownloadFolder.Individual;
    private readonly string _dir = Path.Combine(UserSettings.SettingsDirectory, "mail-test-" + Guid.NewGuid().ToString("N"));

    private string Folder(string name) => Directory.CreateDirectory(Path.Combine(_dir, name)).FullName;

    public void Dispose()
    {
        UserSettings.Current.IncomingFolder = _incoming;
        UserSettings.Current.OutgoingFolder = _outgoing;
        UserSettings.Current.ViewModeByReport = _modes;
        UserSettings.Current.SubjectsTab = _subjectsTab;
        UserSettings.Current.Save();
        DownloadFolder.Individual = _individual;
        _db.Dispose();
    }

    [Theory]
    [InlineData(0, "tab")]
    [InlineData(1, "tab")]
    [InlineData(0, "close")]
    [InlineData(1, "close")]
    [InlineData(0, "detach")]
    [InlineData(1, "detach")]
    [InlineData(0, "enter")]
    [InlineData(1, "enter")]
    public void Общая_папка_сохраняется_без_перехода_в_другое_поле(int tab, string action)
        => UiThread.Run(() =>
        {
            DownloadFolder.Individual = null;
            var initialIncoming = Folder("old-in");
            var initialOutgoing = Folder("old-out");
            var changed = Folder("new");
            UserSettings.Current.IncomingFolder = initialIncoming;
            UserSettings.Current.OutgoingFolder = initialOutgoing;
            UserSettings.Current.Save();
            var vm = new CorrespondenceViewModel(_db.Repo, new MainHost.StateStub { CurrentSubjectId = _db.Me },
                new MainHost.DialogStub(), new MainHost.ShellStub()) { ActiveTab = tab };
            var view = new CorrespondenceView { DataContext = vm };
            var window = Window(view);
            try
            {
                window.Show(); UiThread.DoEvents();
                var box = Assert.Single(UiThread.Find<TextBox>(view), b => b.IsVisible
                    && b.GetBindingExpression(TextBox.TextProperty)?.ParentBinding.Path.Path is "CommonFolder" or "CommonFolderDraft");
                box.SetCurrentValue(TextBox.TextProperty, changed);
                if (action == "tab") UiThread.Find<TabControl>(view).Single().SelectedIndex = 1 - tab;
                else if (action == "close") window.Close();
                else if (action == "detach")
                {
                    Assert.Equal(changed, vm.CommonFolderDraft);
                    view.DataContext = null;
                    Assert.Equal(changed, vm.CommonFolder);
                }
                else box.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(box), 0, Key.Enter)
                    { RoutedEvent = Keyboard.PreviewKeyDownEvent });
                UiThread.DoEvents();
                var path = (string)typeof(UserSettings).GetProperty("FilePath", BindingFlags.NonPublic | BindingFlags.Static)!.GetValue(null)!;
                var saved = JsonSerializer.Deserialize<UserSettings>(File.ReadAllText(path))!;
                Assert.Equal(tab == 0 ? changed : initialIncoming, saved.IncomingFolder);
                Assert.Equal(tab == 1 ? changed : initialOutgoing, saved.OutgoingFolder);
                var reopened = new CorrespondenceViewModel(_db.Repo, new MainHost.StateStub { CurrentSubjectId = _db.Me },
                    new MainHost.DialogStub(), new MainHost.ShellStub()) { ActiveTab = tab };
                Assert.Equal(changed, reopened.CommonFolder);
            }
            finally { window.Close(); }
        });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Общая_папка_проверяется_при_подтверждении_пустая_возвращает_умолчание(bool clear)
        => UiThread.Run(() =>
        {
            DownloadFolder.Individual = null;
            var initial = Folder("initial");
            UserSettings.Current.IncomingFolder = initial;
            var dialog = new MainHost.DialogStub();
            var vm = new CorrespondenceViewModel(_db.Repo, new MainHost.StateStub { CurrentSubjectId = _db.Me },
                dialog, new MainHost.ShellStub()) { ActiveTab = 0 };
            vm.CommonFolderDraft = clear ? string.Empty : Path.Combine(_dir, "missing");
            Assert.Empty(dialog.Messages);
            vm.CommitCommonFolder();
            Assert.Equal(clear ? string.Empty : initial, UserSettings.Current.IncomingFolder);
            Assert.Equal(clear ? 0 : 1, dialog.Messages.Count);
            Assert.Equal(vm.CommonFolder, vm.CommonFolderDraft);
        });

    [Theory]
    [InlineData("Incoming", true)]
    [InlineData("Outgoing", true)]
    [InlineData("Incoming", false)]
    [InlineData("Outgoing", false)]
    public void Индивидуальные_папки_записываются_кнопкой_по_умолчанию_и_не_пишутся_при_отмене(string field, bool save)
        => UiThread.Run(() =>
        {
            var incoming = Folder("individual-in");
            var outgoing = Folder("individual-out");
            var changed = Folder("changed");
            var subject = _db.AddSubject("Отправитель");
            _db.Repo.SaveSubjectSettings(subject, new SubjectSettingsData(true, incoming, outgoing, false, false, false));
            using var host = new MainHost(_db);
            var folders = new IndividualFolders(_db.Repo);
            DownloadFolder.Individual = folders;
            Assert.Equal(incoming, folders.IncomingOf("Отправитель")); // прогреть кэш до изменения
            var subjects = (SubjectsViewModel)host.Services.GetService(typeof(SubjectsViewModel))!;
            subjects.SelectedSideTab = SubjectSide.OtherTab;
            subjects.Load();
            subjects.SelectedRow = subjects.View!.Cast<DataRowView>().Single(r => Convert.ToInt32(r["ID"]) == subject);
            host.Shell.Answer = content =>
            {
                var settings = Assert.IsType<SubjectSettingsViewModel>(content);
                var view = new SubjectSettingsView { DataContext = settings };
                var window = Window(view);
                try
                {
                    window.Show(); UiThread.DoEvents();
                    var box = UiThread.Find<TextBox>(view).Single(b => b.GetBindingExpression(TextBox.TextProperty)?.ParentBinding.Path.Path == field);
                    box.SetCurrentValue(TextBox.TextProperty, changed);
                    foreach (var check in UiThread.Find<CheckBox>(view)) check.SetCurrentValue(CheckBox.IsCheckedProperty, true);
                    UiThread.Find<RadioButton>(view).Single(r => r.GetBindingExpression(RadioButton.IsCheckedProperty)?.ParentBinding.Path.Path == nameof(settings.Rename))
                        .SetCurrentValue(RadioButton.IsCheckedProperty, true);
                    var button = save ? UiThread.Find<Button>(view).Single(b => b.IsDefault)
                        : UiThread.Find<Button>(view).Single(b => b.Content as string == "Назад");
                    button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    return save;
                }
                finally { window.Close(); }
            };
            subjects.OpenSubjectSettings();
            var reloaded = new SubjectSettingsViewModel(_db.Repo, host.Dialog, host.Shell, subject, "Отправитель");
            Assert.Equal(save && field == "Incoming" ? changed : incoming, reloaded.Incoming);
            Assert.Equal(save && field == "Outgoing" ? changed : outgoing, reloaded.Outgoing);
            Assert.Equal(save, reloaded.Sync);
            Assert.Equal(save, reloaded.Rename);
            Assert.Equal(save, reloaded.CreateFields);
            Assert.Equal(reloaded.Incoming, folders.IncomingOf("Отправитель"));
            Assert.Equal(reloaded.Outgoing, folders.OutgoingOf("Отправитель"));
            reloaded.UseCommon = true;
            Assert.True(reloaded.TryCommit());
            var common = new SubjectSettingsViewModel(_db.Repo, host.Dialog, host.Shell, subject, "Отправитель");
            Assert.True(common.UseCommon);
            Assert.Equal(reloaded.Incoming, common.Incoming);
            Assert.Equal(reloaded.Outgoing, common.Outgoing);
        });

    private static Window Window(object content) => new() { Content = content, Width = 1100, Height = 900,
        ShowActivated = false, ShowInTaskbar = false, Left = -10000, Top = -10000 };
}
