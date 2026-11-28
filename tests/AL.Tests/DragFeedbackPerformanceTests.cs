using System.Data;
using System.Reflection;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using AL.Data;
using AL.ViewModels;
using AL.Views;
using Xunit;

namespace AL.Tests;

[Collection("Настройки программы")]
public sealed class DragFeedbackPerformanceTests
{
    [Fact]
    public void Наведение_не_повторяет_запросы_для_одного_переноса_а_сброс_проверяет_заново()
        => UiThread.Run(() =>
    {
        using var db = new TestBase();
        MainHost.SeedObject(db);
        db.Repo.EnsureSelfSubjectObject();
        using var host = new MainHost(db);
        var chooser = (ObjectChooserViewModel)((OperationsViewModel)host.Main.Nodes[0]).Objects;
        var list = (CurrentObjectsViewModel)chooser.Active;
        list.Load();
        var proxy = DispatchProxy.Create<IReferenceRepository, RepositoryCounter>();
        var counter = (RepositoryCounter)proxy;
        counter.Target = db.Repo;
        typeof(ObjectChooserViewModel).GetField("_repo", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(chooser, proxy);
        var view = new CurrentObjectsView { DataContext = list };
        var target = (UIElement)view.FindName("HostSubjectBox");
        var rows = list.View!.Cast<DataRowView>().ToList();
        var subject = rows.Single(r => r["Название"].ToString() == "Я сам");
        var thing = rows.First(r => r["Название"].ToString() == "Образец");
        var ctor = typeof(DragEventArgs).GetConstructors(BindingFlags.NonPublic | BindingFlags.Instance)
            .Single(c => c.GetParameters().Length == 5);
        DragEventArgs Drag(List<DataRowView> payload)
        {
            var e = (DragEventArgs)ctor.Invoke(new object[]
                { new DataObject("AL.ChosenRows", payload), DragDropKeyStates.None, DragDropEffects.Copy, target, new Point() });
            e.RoutedEvent = DragDrop.PreviewDragOverEvent;
            return e;
        }
        var over = typeof(CurrentObjectsView).GetMethod("OnHostSubjectDragOver", BindingFlags.Instance | BindingFlags.NonPublic)!;
        var payload = new List<DataRowView> { subject };
        for (var i = 0; i < 100; i++)
        {
            var e = Drag(payload);
            over.Invoke(view, new object[] { target, e });
            Assert.Equal(DragDropEffects.Copy, e.Effects);
        }
        Assert.Equal(1, counter.SubjectReads);
        var things = new List<DataRowView> { thing };
        for (var i = 0; i < 100; i++) over.Invoke(view, new object[] { target, Drag(things) });
        Assert.Equal(2, counter.SubjectReads);
        over.Invoke(view, new object[] { target, Drag(payload) });
        Assert.Equal(3, counter.SubjectReads);
        typeof(CurrentObjectsView).GetMethod("OnHostSubjectDrop", BindingFlags.Instance | BindingFlags.NonPublic)!
            .Invoke(view, new object[] { target, Drag(payload) });
        Assert.True(counter.SubjectReads > 3);
        Assert.Equal(db.Me, chooser.HostSubjectId);
    });

    [Theory]
    [InlineData(32)]
    [InlineData(70)]
    [InlineData(140)]
    public void Системный_курсор_поддерживает_прозрачность_и_разные_размеры(int size)
        => UiThread.Run(() =>
    {
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
            dc.DrawEllipse(Brushes.Goldenrod, new Pen(Brushes.Blue, 2), new Point(size / 2d, size / 2d), size / 3d, size / 3d);
        var bitmap = new RenderTargetBitmap(size, size, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(visual);
        var type = typeof(CurrentObjectsView).Assembly.GetType("AL.Views.ObjectDragFeedback")!;
        var create = type.GetMethod("CursorFromBitmap", BindingFlags.Static | BindingFlags.NonPublic)!;
        using var cursor = Assert.IsType<Cursor>(create.Invoke(null, new object[] { bitmap, size / 2, size / 2 }));
    });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Все_состояния_картинки_переноса_готовятся_один_раз(bool small)
        => UiThread.Run(() =>
    {
        var type = typeof(CurrentObjectsView).Assembly.GetType("AL.Views.ObjectDragFeedback")!;
        var ctor = type.GetConstructors(BindingFlags.Instance | BindingFlags.NonPublic).Single();
        var feedback = ctor.Invoke(new object?[] { new System.Windows.Controls.Grid(), Brushes.Goldenrod, 3, small, null, true });
        var cursors = (Cursor[])type.GetField("_cursors", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(feedback)!;
        try
        {
            Assert.Equal(4, cursors.Length);
            Assert.All(cursors, cursor => Assert.NotNull(cursor));
            Assert.Equal(4, cursors.Distinct().Count());
        }
        finally { foreach (var cursor in cursors) cursor?.Dispose(); }
    });

    public class RepositoryCounter : DispatchProxy
    {
        public IReferenceRepository Target = null!;
        public int SubjectReads;
        protected override object? Invoke(MethodInfo? method, object?[]? args)
        {
            if (method!.Name == nameof(IReferenceRepository.SubjectsOfObjects))
            {
                SubjectReads++;
            }
            try { return method.Invoke(Target, args); }
            catch (TargetInvocationException e) when (e.InnerException is not null)
            {
                System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(e.InnerException).Throw();
                throw;
            }
        }
    }
}
