using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using AL.Data;
using AL.Services;
using AL.ViewModels;
using AL.Views;
using Microsoft.Extensions.DependencyInjection;

namespace AL.StartupProbe;

internal static class MailSettingsProbe
{
    private const string Name = "Проверка перезапуска почты";

    internal static void Run(IServiceProvider services, string dir, bool seed, bool useCommon)
    {
        var repo = services.GetRequiredService<IReferenceRepository>();
        var state = services.GetRequiredService<IAppState>();
        var dialog = services.GetRequiredService<IDialogService>();
        var shell = new ProbeShell();
        var common = new CorrespondenceViewModel(repo, state, dialog, shell) { ActiveTab = 0 };
        if (seed)
        {
            string Folder(string name) => Directory.CreateDirectory(Path.Combine(dir, name)).FullName;
            var view = new CorrespondenceView { DataContext = common };
            var window = new Window { Content = view, Width = 1100, Height = 900, ShowActivated = false };
            try
            {
                window.Show(); Pump();
                FolderBox(view).SetCurrentValue(TextBox.TextProperty, Folder("common-in"));
                common.ActiveTab = 1;
                Pump();
                FolderBox(view).SetCurrentValue(TextBox.TextProperty, Folder("common-out"));
            }
            finally { window.Close(); }
            var id = repo.InsertReturningId("Справочник субъектов", new Dictionary<string, object?>
                { ["Имя"] = Name, [SubjectSide.Column] = SubjectSide.OtherTab });
            var settings = new SubjectSettingsViewModel(repo, dialog, shell, id, Name)
                { Individual = !useCommon, Sync = true, Rename = true, CreateFields = true };
            var settingsView = new SubjectSettingsView { DataContext = settings };
            var settingsWindow = new Window { Content = settingsView, Width = 1100, Height = 900, ShowActivated = false };
            try
            {
                settingsWindow.Show(); Pump();
                // При общих настройках поля выключены, но сохранённые индивидуальные значения не стираются.
                settings.Individual = true;
                foreach (var field in new[] { "Incoming", "Outgoing" })
                    Descendants<TextBox>(settingsView).Single(b => b.GetBindingExpression(TextBox.TextProperty)?.ParentBinding.Path.Path == field)
                        .SetCurrentValue(TextBox.TextProperty, Folder(field == "Incoming" ? "individual-in" : "individual-out"));
                settings.Individual = !useCommon;
                Descendants<Button>(settingsView).Single(b => b.IsDefault).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                if (!shell.Saved) throw new InvalidOperationException("Настройки контрагента не записаны.");
            }
            finally { settingsWindow.Close(); }
        }
        var subjectId = Convert.ToInt32(repo.FindId("Справочник субъектов", "Имя", Name));
        var reopened = new SubjectSettingsViewModel(repo, dialog, shell, subjectId, Name);
        common.ActiveTab = 0;
        var incoming = common.CommonFolder;
        common.ActiveTab = 1;
        var individual = new IndividualFolders(repo);
        File.WriteAllText(Path.Combine(dir, seed ? "mail-seeded.json" : "mail-reloaded.json"), JsonSerializer.Serialize(new
        {
            Pid = Environment.ProcessId, Base = repo.ResolvedDbPath, Profile = UserSettings.SettingsDirectory,
            CommonIncoming = incoming, CommonOutgoing = common.CommonFolder,
            reopened.Individual, reopened.Incoming, reopened.Outgoing, reopened.Sync, reopened.Rename, reopened.CreateFields,
            EffectiveIncoming = individual.IncomingOf(Name), EffectiveOutgoing = individual.OutgoingOf(Name)
        }));
    }

    private static TextBox FolderBox(DependencyObject view) => Descendants<TextBox>(view).Single(b => b.IsVisible
        && b.GetBindingExpression(TextBox.TextProperty)?.ParentBinding.Path.Path == "CommonFolderDraft");

    private static IEnumerable<T> Descendants<T>(DependencyObject root) where T : DependencyObject
    {
        for (var i = 0; i < System.Windows.Media.VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = System.Windows.Media.VisualTreeHelper.GetChild(root, i);
            if (child is T item) yield return item;
            foreach (var nested in Descendants<T>(child)) yield return nested;
        }
    }

    private static void Pump()
    {
        var frame = new DispatcherFrame();
        Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, new Action(() => frame.Continue = false));
        Dispatcher.PushFrame(frame);
    }

    private sealed class ProbeShell : IShellHost
    {
        public bool Saved { get; private set; }
        public object? OverlayContent => null;
        public bool IsModalActive => false;
        public int ModalGeneration => 0;
        public bool IsMenuBlocked => false;
        public bool? ShowModal(object content, bool blocksMenu = true) => throw new InvalidOperationException("Неожиданное окно.");
        public void CloseModal(bool? result) => Saved = result == true;
        public void CloseAllModals() { }
    }
}
