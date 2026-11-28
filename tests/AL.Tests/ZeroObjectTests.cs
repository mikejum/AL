using System.Data;
using AL.Services;
using AL.ViewModels;
using AL.Views;
using Xunit;

namespace AL.Tests;

[Collection("Настройки программы")]
public sealed class ZeroObjectTests : IDisposable
{
    private readonly TestBase _db = new();
    public ZeroObjectTests() => AppClock.UseSystemTime = true;
    public void Dispose() => _db.Dispose();
    private static ObjectChooserViewModel Chooser(MainHost host)
        => (ObjectChooserViewModel)((OperationsViewModel)host.Main.Nodes[0]).Objects;

    [Theory]
    [InlineData("ZeroObject", false)]
    [InlineData("HostSubjectRow", false)]
    [InlineData("HostSubjectBox", false)]
    [InlineData("HostSubjectBox", true)]
    public void Меню_среды_на_строке_выбора_имеет_те_же_команды_и_сохраняет_выделение(string targetName, bool selected)
        => UiThread.Run(() =>
    {
        using var host = new MainHost(_db);
        var chooser = Chooser(host);
        chooser.ObjectMenu!.IsZeroSelected = selected;
        var view = new CurrentObjectsView { DataContext = chooser.Active };
        var window = new System.Windows.Window { Content = view, Width = 1400, Height = 900,
            ShowActivated = false, ShowInTaskbar = false, Left = -10000, Top = -10000 };
        try
        {
            window.Show();
            UiThread.DoEvents();
            var target = (System.Windows.FrameworkElement)view.FindName(targetName);
            var zero = (System.Windows.FrameworkElement)view.FindName("ZeroObject");
            Assert.NotNull(target.ContextMenu);
            Assert.Same(zero.ContextMenu, target.ContextMenu);
            void OpenMenu()
            {
                var opening = (System.Windows.Controls.ContextMenuEventArgs)Activator.CreateInstance(
                    typeof(System.Windows.Controls.ContextMenuEventArgs),
                    System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic,
                    null, new object[] { target, true }, null)!;
                target.RaiseEvent(opening);
            }
            OpenMenu();
            OpenMenu(); // Повторное открытие не размножает команды.
            var items = target.ContextMenu.Items.Cast<System.Windows.Controls.MenuItem>().ToArray();
            Assert.Equal(chooser.ObjectMenu.Entries.Select(e => e.ListText), items.Select(i => i.Header));
            Assert.Equal(new[] { true, false, true }, items.Select(i => i.IsEnabled));
            target.ContextMenu.PlacementTarget = target;
            target.ContextMenu.IsOpen = true;
            UiThread.DoEvents();
            var grid = (System.Windows.Controls.DataGrid)view.FindName("Grid");
            Assert.True(SelectionLook.GetHoldActive(grid));
            target.ContextMenu.IsOpen = false;
            var closing = System.Diagnostics.Stopwatch.StartNew();
            while (SelectionLook.GetHoldActive(grid) && closing.Elapsed < TimeSpan.FromSeconds(2))
            {
                UiThread.DoEvents();
                Thread.Sleep(10); // Дождаться завершения штатной анимации Popup.
            }
            Assert.False(SelectionLook.GetHoldActive(grid));
            items[0].RaiseEvent(new System.Windows.RoutedEventArgs(System.Windows.Controls.MenuItem.ClickEvent));
            UiThread.DoEvents();
            Assert.IsType<TabbedAddPanel>(Assert.Single(host.Shell.Contents));
            Assert.Equal(selected, chooser.ObjectMenu.IsZeroSelected);
            Assert.Empty(host.Dialog.Messages);
        }
        finally { window.Close(); }
    });

    [Fact]
    public void Субъект_можно_выбрать_при_любом_действии_и_выделении_среды()
        => UiThread.Run(() =>
    {
        using var host = new MainHost(_db);
        var chooser = Chooser(host);
        var menu = chooser.ObjectMenu!;
        foreach (var selected in new[] { false, true })
        {
            menu.IsZeroSelected = selected;
            foreach (var entry in menu.Entries)
            {
                menu.Select(entry);
                Assert.True(chooser.SubjectEnabled);
            }
        }
    });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Разделение_среды_открывает_добавление_с_образцом_или_без_него(bool blank)
        => UiThread.Run(() =>
    {
        MainHost.SeedObject(_db);
        using var host = new MainHost(_db);
        var chooser = Chooser(host);
        var list = (CurrentObjectsViewModel)chooser.Active;
        list.Load();
        var rows = list.View!.Cast<DataRowView>().Where(r => r["Название"].ToString() == "Образец").ToList();
        Assert.NotEmpty(rows);
        list.SelectedRow = rows[0];
        var count = _db.LiveObjectIds().Count;
        var menu = chooser.ObjectMenu!;
        menu.IsZeroSelected = true;
        Assert.Same(rows[0], list.SelectedRow);
        menu.Run(list, rows, blank, menu.EntryFor(ObjectMenuKind.Divide));
        var panel = Assert.IsType<TabbedAddPanel>(host.Shell.Contents.Last());
        var form = Assert.IsType<System.Windows.Controls.DataGrid>(panel.FindName("RecordGrid"));
        Assert.True(form.Columns[0].Width.IsAbsolute);
        Assert.True(form.Columns[0].Width.Value > form.Columns[0].MinWidth);
        Assert.True(form.Columns[1].Width.IsStar);
        var name = panel.Records[0].Fields.Single(f => f.Name == "Название").Value;
        Assert.Equal(blank ? string.Empty : rows[0]["Название"].ToString(), name);
        Assert.Equal(count, _db.LiveObjectIds().Count); // закрыли окно без записи; среды среди учётных объектов нет
        menu.IsZeroSelected = false;
        Assert.Same(rows[0], list.SelectedRow);
    });

    [Fact]
    public void Соединение_со_средой_открывает_удаление_а_пустой_выбор_ручной_ввод()
        => UiThread.Run(() =>
    {
        MainHost.SeedObject(_db);
        using var host = new MainHost(_db);
        var chooser = Chooser(host);
        var list = (CurrentObjectsViewModel)chooser.Active;
        list.Load();
        var rows = list.View!.Cast<DataRowView>().Where(r => r["Название"].ToString() == "Образец").ToList();
        Assert.NotEmpty(rows);
        var menu = chooser.ObjectMenu!;
        menu.IsZeroSelected = true;
        menu.Run(list, rows, false, menu.EntryFor(ObjectMenuKind.Join));
        Assert.IsType<DeleteOperationViewModel>(host.Shell.Contents.Last());
        menu.Run(list, Array.Empty<DataRowView>(), false, menu.EntryFor(ObjectMenuKind.Join));
        Assert.IsType<ManualDepartureViewModel>(host.Shell.Contents.Last());
        var opened = host.Shell.Shown;
        menu.Select(menu.EntryFor(ObjectMenuKind.Modify));
        Assert.True(menu.CanRun);
        Assert.True(menu.CanRunEntry(menu.EntryFor(ObjectMenuKind.Modify)));
        Assert.False(menu.Run(list, rows, false, menu.EntryFor(ObjectMenuKind.Modify)));
        Assert.True(menu.ZeroRejected);
        Assert.Equal(opened, host.Shell.Shown);
        Assert.Contains("Нулевой объект не может участвовать в действии \"Изменить\". Снимите выделение.", host.Dialog.Messages);
        menu.IsZeroSelected = false;
        menu.Run(list, Array.Empty<DataRowView>(), false, menu.EntryFor(ObjectMenuKind.Modify));
        Assert.False(menu.ZeroRejected);
    });

    [Fact]
    public void Отказ_изменения_подсвечивает_среду_после_сообщения()
        => UiThread.Run(() =>
    {
        using var host = new MainHost(_db);
        var chooser = Chooser(host);
        var menu = chooser.ObjectMenu!;
        menu.IsZeroSelected = true;
        menu.Select(menu.EntryFor(ObjectMenuKind.Modify));
        var view = new CurrentObjectsView { DataContext = chooser.Active };
        var zero = (System.Windows.Controls.Primitives.ToggleButton)view.FindName("ZeroObject");
        var window = new System.Windows.Window { Content = view, Width = 1000, Height = 700,
            ShowActivated = false, ShowInTaskbar = false, Left = -10000, Top = -10000 };
        window.Show();
        try
        {
            UiThread.DoEvents();
            var layer = System.Windows.Documents.AdornerLayer.GetAdornerLayer(zero);
            Assert.NotNull(layer);
            typeof(CurrentObjectsView).GetMethod("RunObjectMenu",
                System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!
                .Invoke(view, new object?[] { menu.EntryFor(ObjectMenuKind.Modify), false, Array.Empty<DataRowView>() });
            Assert.Equal("Нулевой объект не может участвовать в действии \"Изменить\". Снимите выделение.", Assert.Single(host.Dialog.Messages));
            Assert.Null(layer.GetAdorners(zero));
            UiThread.DoEvents();
            var flash = Assert.Single(layer.GetAdorners(zero));
            var drawing = System.Windows.Media.VisualTreeHelper.GetDrawing(flash);
            var geometry = Assert.IsType<System.Windows.Media.GeometryDrawing>(Assert.Single(drawing.Children));
            var circle = Assert.IsType<System.Windows.Media.EllipseGeometry>(geometry.Geometry);
            Assert.Equal(zero.ActualWidth / 2, circle.RadiusX);
            Assert.Equal(circle.RadiusX, circle.RadiusY);
            Assert.Equal(0, host.Shell.Shown);
        }
        finally { window.Close(); }
    });

    [Fact]
    public void Среда_совмещена_с_полем_субъекта_и_сохраняет_выделение_и_цвет()
        => UiThread.Run(() =>
    {
        using var host = new MainHost(_db);
        var chooser = Chooser(host);
        var view = new CurrentObjectsView { DataContext = chooser.Active };
        var window = new System.Windows.Window { Content = view, Width = 1400, Height = 900,
            ShowActivated = false, ShowInTaskbar = false, Left = -10000, Top = -10000 };
        try
        {
            window.Show();
            UiThread.DoEvents();
            window.UpdateLayout();
            var zero = (System.Windows.Controls.Primitives.ToggleButton)view.FindName("ZeroObject");
            var box = (System.Windows.Controls.TextBox)view.FindName("HostSubjectBox");
            Assert.Equal("Нулевой объект", box.Text);
            Assert.Equal(64, zero.ActualWidth);
            var center = zero.TranslatePoint(new System.Windows.Point(zero.ActualWidth / 2, 0), view);
            Assert.Equal(box.TranslatePoint(new System.Windows.Point(), view).X, center.X, 1);
            var frame = (System.Windows.Shapes.Path)view.FindName("HostSubjectSelectionFrame");
            Assert.False(frame.IsVisible);
            chooser.ObjectMenu!.IsZeroSelected = true;
            UiThread.DoEvents();
            Assert.True(frame.IsVisible);
            Assert.False(frame.IsHitTestVisible);
            typeof(ActionHostViewModel).GetMethod("SetHostSubject",
                System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!
                .Invoke(chooser, new object[] { _db.Me, "Я сам" });
            UiThread.DoEvents();
            Assert.True(zero.IsChecked);
            Assert.Equal("Я сам", box.Text);
            Assert.Equal(box.Background.ToString(), zero.Background.ToString());
            chooser.ClearSubject();
            UiThread.DoEvents();
            Assert.Equal("Нулевой объект", box.Text);
            Assert.True(zero.IsChecked);
            Assert.True(frame.IsVisible);
            chooser.ObjectMenu.IsZeroSelected = false;
            UiThread.DoEvents();
            Assert.False(frame.IsVisible);
        }
        finally { window.Close(); }
    });

    [Fact]
    public void Общий_контур_не_содержит_внутренних_пересечений()
    {
        var converter = new ZeroSubjectOutlineConverter();
        var geometry = (System.Windows.Media.Geometry)converter.Convert(
            new object[] { 300d, 64d, 34d }, typeof(System.Windows.Media.Geometry), null!,
            System.Globalization.CultureInfo.InvariantCulture);
        var stroke = geometry.GetWidenedPathGeometry(new System.Windows.Media.Pen(System.Windows.Media.Brushes.Blue, 3));
        Assert.True(stroke.FillContains(new System.Windows.Point(1.5, 32)));
        Assert.True(stroke.FillContains(new System.Windows.Point(330.5, 32)));
        Assert.False(stroke.FillContains(new System.Windows.Point(62.5, 32)));
        Assert.False(stroke.FillContains(new System.Windows.Point(40, 16.5)));
    }

    [Fact]
    public void Строка_выбора_служит_захватом_среды_и_отступы_уменьшены_только_в_Объектах()
        => UiThread.Run(() =>
    {
        using var host = new MainHost(_db);
        var chooser = Chooser(host);
        var view = new CurrentObjectsView { DataContext = chooser.Active };
        var window = new System.Windows.Window { Content = view, Width = 1400, Height = 900,
            ShowActivated = false, ShowInTaskbar = false, Left = -10000, Top = -10000 };
        try
        {
            window.Show();
            UiThread.DoEvents();
            var box = (System.Windows.Controls.TextBox)view.FindName("HostSubjectBox");
            var down = new System.Windows.Input.MouseButtonEventArgs(
                System.Windows.Input.Mouse.PrimaryDevice, Environment.TickCount, System.Windows.Input.MouseButton.Left)
                { RoutedEvent = System.Windows.Input.Mouse.PreviewMouseDownEvent };
            typeof(System.Windows.Input.MouseButtonEventArgs).GetProperty("ClickCount")!.SetValue(down, 1);
            box.RaiseEvent(down);
            var armed = typeof(CurrentObjectsView).GetField("_zeroDragArmed",
                System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!;
            Assert.True((bool)armed.GetValue(view)!);
            Assert.True(down.Handled);
            box.RaiseEvent(new System.Windows.Input.MouseButtonEventArgs(
                System.Windows.Input.Mouse.PrimaryDevice, Environment.TickCount, System.Windows.Input.MouseButton.Left)
                { RoutedEvent = System.Windows.Input.Mouse.PreviewMouseUpEvent });
            Assert.False((bool)armed.GetValue(view)!);
            Assert.Equal(5, ((System.Windows.Controls.Grid)view.FindName("HostedFilterRow")).Margin.Bottom);
            view.DataContext = null;
            UiThread.DoEvents();
            Assert.Equal(10, ((System.Windows.Controls.Grid)view.FindName("HostedFilterRow")).Margin.Bottom);
        }
        finally { window.Close(); }

    });

    [Theory]
    [InlineData("ZeroObject")]
    [InlineData("HostSubjectBox")]
    public void Общая_зона_принимает_субъекта_как_выбор_а_вещь_как_удаление(string targetName)
        => UiThread.Run(() =>
    {
        MainHost.SeedObject(_db);
        _db.Repo.EnsureSelfSubjectObject();
        using var host = new MainHost(_db);
        var chooser = Chooser(host);
        var list = (CurrentObjectsViewModel)chooser.Active;
        list.Load();
        var view = new CurrentObjectsView { DataContext = list };
        var window = new System.Windows.Window { Content = view, Width = 1400, Height = 900,
            ShowActivated = false, ShowInTaskbar = false, Left = -10000, Top = -10000 };
        try
        {
            window.Show();
            UiThread.DoEvents();
            var target = (System.Windows.UIElement)view.FindName(targetName);
            void Drop(DataRowView row)
            {
                var data = new System.Windows.DataObject("AL.ChosenRows", new List<DataRowView> { row });
                var ctor = typeof(System.Windows.DragEventArgs).GetConstructors(
                    System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)
                    .Single(c => c.GetParameters().Length == 5);
                System.Windows.DragEventArgs Drag(System.Windows.RoutedEvent routedEvent)
                {
                    var e = (System.Windows.DragEventArgs)ctor.Invoke(new object[] { data,
                        System.Windows.DragDropKeyStates.None, System.Windows.DragDropEffects.Copy, target,
                        new System.Windows.Point() });
                    e.RoutedEvent = routedEvent;
                    return e;
                }
                var over = Drag(System.Windows.DragDrop.PreviewDragOverEvent);
                target.RaiseEvent(over);
                Assert.Equal(System.Windows.DragDropEffects.Copy, over.Effects);
                UiThread.DoEvents();
                Assert.True(view.IsSubjectDragOver);
                Assert.True(((System.Windows.Shapes.Path)view.FindName("HostSubjectSelectionFrame")).IsVisible);
                Assert.False(chooser.ObjectMenu!.IsZeroSelected);
                target.RaiseEvent(Drag(System.Windows.DragDrop.PreviewDropEvent));
                UiThread.DoEvents();
                Assert.False(view.IsSubjectDragOver);
            }
            var rows = list.View!.Cast<DataRowView>().ToList();
            Drop(rows.Single(r => r["Название"].ToString() == "Я сам"));
            Assert.Equal(_db.Me, chooser.HostSubjectId);
            Assert.Empty(host.Shell.Contents);
            chooser.ClearSubject();
            Drop(rows.First(r => r["Название"].ToString() == "Образец"));
            Assert.IsType<DeleteOperationViewModel>(host.Shell.Contents.Last());
        }
        finally { window.Close(); }
    });

    [Fact]
    public void Наведение_показывает_общий_контур_без_выбора_среды_а_уход_переноса_убирает_его()
        => UiThread.Run(() =>
    {
        using var host = new MainHost(_db);
        var chooser = Chooser(host);
        var view = new CurrentObjectsView { DataContext = chooser.Active };
        var window = new System.Windows.Window { Content = view, Width = 1400, Height = 900,
            ShowActivated = false, ShowInTaskbar = false, Left = -10000, Top = -10000 };
        try
        {
            window.Show();
            UiThread.DoEvents();
            var area = (System.Windows.Controls.Grid)view.FindName("HostSubjectArea");
            var frame = (System.Windows.Shapes.Path)view.FindName("HostSubjectSelectionFrame");
            var outline = frame.Data;
            var key = (System.Windows.DependencyPropertyKey)typeof(System.Windows.UIElement)
                .GetField("IsMouseOverPropertyKey", System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic)!.GetValue(null)!;
            area.SetValue(key, true);
            UiThread.DoEvents();
            Assert.True(frame.IsVisible);
            Assert.Same(outline, frame.Data);
            Assert.False(chooser.ObjectMenu!.IsZeroSelected);
            area.SetValue(key, false);
            UiThread.DoEvents();
            Assert.False(frame.IsVisible);
            view.SetValue(CurrentObjectsView.IsSubjectDragOverProperty, true);
            UiThread.DoEvents();
            Assert.True(frame.IsVisible);
            var ctor = typeof(System.Windows.DragEventArgs).GetConstructors(
                System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)
                .Single(c => c.GetParameters().Length == 5);
            var leave = (System.Windows.DragEventArgs)ctor.Invoke(new object[] { new System.Windows.DataObject(),
                System.Windows.DragDropKeyStates.None, System.Windows.DragDropEffects.Copy, area, new System.Windows.Point() });
            leave.RoutedEvent = System.Windows.DragDrop.PreviewDragLeaveEvent;
            area.RaiseEvent(leave);
            UiThread.DoEvents();
            Assert.False(view.IsSubjectDragOver);
            Assert.False(frame.IsVisible);
        }
        finally { window.Close(); }
    });

    [Theory]
    [InlineData("ZeroObject", false)]
    [InlineData("HostSubjectBox", false)]
    [InlineData("ZeroObject", true)]
    [InlineData("HostSubjectBox", true)]
    public void Будущий_отрицательный_план_сбрасывается_на_среду_при_пустом_субъекте(string targetName, bool obligation)
        => UiThread.Run(() =>
    {
        const string name = "Яблоко";
        var term = AppClock.Now.AddDays(3);
        _db.Repo.RegisterPlannedDeparture(_db.Me, name, AL.Data.Measures.Mass.Code, 2m, term, null);
        if (obligation)
        {
            var sid = _db.AddSubject("Сидоров");
            var original = Assert.Single(_db.Repo.GetObjectsInfo(_db.LiveObjectIds()));
            _db.Repo.ModifyNegativePlan(original.Id, name, term, null, newCounterpartyId: sid);
        }
        using var host = new MainHost(_db);
        var chooser = Chooser(host);
        var list = (CurrentObjectsViewModel)chooser.Active;
        list.FilterDate = AppClock.FarFuture.Date;
        list.FilterTime = "00:00";
        list.FilterPlanned = CurrentObjectsViewModel.PlannedAny;
        list.Load();
        var row = list.View!.Cast<DataRowView>().Single(r => r["Название"].ToString() == name);
        Assert.Equal(0, chooser.HostSubjectId);
        Assert.False(chooser.HasSubject);
        var view = new CurrentObjectsView { DataContext = list };
        var window = new System.Windows.Window { Content = view, Width = 1400, Height = 900,
            ShowActivated = false, ShowInTaskbar = false, Left = -10000, Top = -10000 };
        try
        {
            window.Show();
            UiThread.DoEvents();
            var target = (System.Windows.UIElement)view.FindName(targetName);
            var ctor = typeof(System.Windows.DragEventArgs).GetConstructors(
                System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)
                .Single(c => c.GetParameters().Length == 5);
            var e = (System.Windows.DragEventArgs)ctor.Invoke(new object[] {
                new System.Windows.DataObject("AL.ChosenRows", new List<DataRowView> { row }),
                System.Windows.DragDropKeyStates.None, System.Windows.DragDropEffects.Copy, target, new System.Windows.Point() });
            e.RoutedEvent = System.Windows.DragDrop.PreviewDropEvent;
            target.RaiseEvent(e);
            UiThread.DoEvents();
            Assert.Empty(host.Dialog.Messages);
            var editor = Assert.IsType<DeleteOperationViewModel>(Assert.Single(host.Shell.Contents));
            Assert.Equal(obligation, editor.HasObligation);
            Assert.True(Assert.Single(editor.BeforeRows).NegativeMode);
            Assert.False(editor.HasGiveSwitch);
            Assert.Equal(0, chooser.HostSubjectId);
        }
        finally { window.Close(); }
    });

    [Fact]
    public void Прямые_Insert_Delete_работают_без_выделения_среды()
        => UiThread.Run(() =>
    {
        using var host = new MainHost(_db);
        var menu = Chooser(host).ObjectMenu!;
        Assert.False(menu.IsZeroSelected);
        menu.Run(null, Array.Empty<DataRowView>(), true, menu.EntryFor(ObjectMenuKind.Add));
        Assert.IsType<TabbedAddPanel>(host.Shell.Contents.Last());
        menu.Run(null, Array.Empty<DataRowView>(), true, menu.EntryFor(ObjectMenuKind.Delete));
        Assert.IsType<ManualDepartureViewModel>(host.Shell.Contents.Last());
        Assert.False(menu.IsZeroSelected);
        Assert.Equal(new[] { ObjectMenuKind.Divide, ObjectMenuKind.Modify, ObjectMenuKind.Join }, menu.Entries.Select(e => e.Kind));
    });
}
