using System.Data;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using AL.Services;
using AL.ViewModels;
using AL.Views;
using Xunit;

namespace AL.Tests;

[Collection("Настройки программы")]
public sealed class HostSubjectErrorTests
{
    [Fact]
    public void Текущий_субъект_сначала_мигает_полем_затем_сообщение_и_новое_мигание()
        => UiThread.Run(() =>
        {
            using var db = new TestBase();
            MainHost.SeedObject(db);
            using var host = new MainHost(db);
            var main = host.Main;
            main.AppState.CurrentSubjectId = db.Me;
            var chooser = (ObjectChooserViewModel)((OperationsViewModel)main.Nodes[0]).Objects;
            main.Navigate(chooser);
            var view = new CurrentObjectsView { DataContext = chooser.Active };
            var window = new Window { Content = view, Width = 1400, Height = 900, Left = -10000,
                Top = -10000, ShowInTaskbar = false, ShowActivated = false };
            void Pump() { for (var i = 0; i < 3; i++) { UiThread.DoEvents(); window.UpdateLayout(); } }
            FieldErrorGate.Reset();
            try
            {
                window.Show();
                Pump();
                typeof(ActionHostViewModel).GetMethod("SetHostSubject", BindingFlags.Instance | BindingFlags.NonPublic)!
                    .Invoke(chooser, new object[] { db.Me, "Я сам" });
                var run = typeof(CurrentObjectsView).GetMethod("RunObjectMenu", BindingFlags.Instance | BindingFlags.NonPublic)!;
                void Attempt() => run.Invoke(view, new object?[] { chooser.ObjectMenu.EntryFor(ObjectMenuKind.Add), true, Array.Empty<DataRowView>() });
                var box = (TextBox)view.FindName("HostSubjectBox");
                var layer = AdornerLayer.GetAdornerLayer(box)!;
                Attempt();
                Pump();
                Assert.Empty(host.Dialog.Messages);
                var first = layer.GetAdorners(box) ?? Array.Empty<Adorner>();
                Assert.Contains(first, a => ReferenceEquals(a.AdornedElement, box) && a.GetType().Name.Contains("Flash"));
                Attempt();
                Pump();
                Assert.Equal(SubjectChoiceRules.SelfOnlyConsumption, Assert.Single(host.Dialog.Messages));
                var after = layer.GetAdorners(box) ?? Array.Empty<Adorner>();
                Assert.Contains(after, a => !first.Contains(a) && a.GetType().Name.Contains("Flash"));
                Assert.Equal("Я сам", box.Text);
                host.Dialog.Messages.Clear();
                var setSubject = typeof(ActionHostViewModel).GetMethod("SetHostSubject", BindingFlags.Instance | BindingFlags.NonPublic)!;
                setSubject.Invoke(chooser, new object[] { 0, "" });
                setSubject.Invoke(chooser, new object[] { db.Me, "Я сам" });
                Attempt();
                Pump();
                Assert.Empty(host.Dialog.Messages); // после изменения поля снова первая попытка
            }
            finally { window.Close(); FieldErrorGate.Reset(); }
        });
}
