using AL.Data;
using AL.Services;
using AL.ViewModels;
using Xunit;

namespace AL.Tests;

/// <summary>
/// ТЕСТ 506 (задание пользователя, 27.10.2026; оптимизация интерфейса «1. Объекты»): а) новая кнопка-список – три списка, черта,
/// «Добавить», «Разделить», «Соединить», «Изменить», «Удалить»; список меняет окно, как прежняя кнопка, действия пока не работают
/// (сообщение); б) поле «Орудие:» – по умолчанию текущий субъект, окно выбора – фактические без денег, «Выбрать» ставит вещь,
/// «Назад» – прежнее, крестик – снова текущий субъект.
/// </summary>
[Collection("Настройки программы")]
public sealed class ObjectMenuToolTests : IDisposable
{
    private readonly TestBase _db;

    public ObjectMenuToolTests()
    {
        _db = new TestBase();
    }

    public void Dispose() => _db.Dispose();

    private static ObjectChooserViewModel Chooser(MainHost host) => (ObjectChooserViewModel)((OperationsViewModel)host.Main.Nodes[0]).Objects;

    [Fact]
    public void Первое_открытие_Объектов_показывает_иконки_а_затем_запоминает_таблицу()
    {
        const string key = "2. Выбрать объект";
        var settings = UserSettings.Current;
        var hadView = settings.ViewModeByReport.Remove(key, out var view);
        var hadForm = settings.FormModeByReport.Remove(key, out var form);
        try
        {
            UiThread.Run(() =>
            {
                using (var first = new MainHost(_db))
                {
                    var chooser = Chooser(first);
                    first.Main.Navigate(chooser);
                    var list = Assert.IsAssignableFrom<CurrentObjectsViewModel>(chooser.Active);
                    list.Activate(); // Обычно вызывает CurrentObjectsView при загрузке.
                    Assert.True(list.IsIconMode);
                    list.ViewModeCode = 0;
                }

                using var second = new MainHost(_db);
                var reopened = Chooser(second);
                second.Main.Navigate(reopened);
                var reopenedList = Assert.IsAssignableFrom<CurrentObjectsViewModel>(reopened.Active);
                reopenedList.Activate();
                Assert.Equal(0, reopenedList.ViewModeCode);
            });
        }
        finally
        {
            if (hadView) settings.ViewModeByReport[key] = view;
            else settings.ViewModeByReport.Remove(key);
            if (hadForm) settings.FormModeByReport[key] = form;
            else settings.FormModeByReport.Remove(key);
        }
    }

    [Fact]
    public void а_Новая_кнопка_пункты_и_выбор()
    {
        MainHost.SeedObject(_db);
        using var host = new MainHost(_db);
        UiThread.Run(() =>
        {
            var chooser = Chooser(host);
            var menu = chooser.ObjectMenu!;
            Assert.Equal(new[] { "1. Разделить", "2. Изменить", "3. Соединить" }, menu.Entries.Select(e => e.ListText));
            Assert.All(menu.Entries, e => Assert.False(e.SeparatorAfter));
            host.Main.Navigate(chooser);
            Assert.True(menu.SelectShortcutNumber(5));
            Assert.Equal("Соединить", menu.ButtonText);
            Assert.Equal(ObjectMenuKind.Delete, menu.OperationKind);
            Assert.True(menu.IsZeroSelected);
            Assert.True(menu.ShowsCtrlHint);
            Assert.True(menu.SelectShortcutNumber(1));
            Assert.Equal("Разделить", menu.ButtonText);
            Assert.Equal(ObjectMenuKind.Add, menu.OperationKind);
            menu.IsZeroSelected = false;
            Assert.True(menu.SelectShortcutNumber(2));
            Assert.Equal("Изменить", menu.ButtonText);
            Assert.True(menu.SelectShortcutNumber(3));
            Assert.Equal("Соединить", menu.ButtonText);
            Assert.True(menu.SelectNumber(2));
            Assert.Equal("Изменить", menu.ButtonText);
            Assert.True(menu.SelectStep(1));
            Assert.Equal("Соединить", menu.ButtonText);
            Assert.True(menu.SelectStep(1));
            Assert.Equal("Разделить", menu.ButtonText);
            Assert.True(menu.SelectStep(-1));
            Assert.Equal("Соединить", menu.ButtonText);
            Assert.False(menu.SelectNumber(9));
            Assert.True(menu.CanRun);
        });
    }

    [Fact]
    public void б_Поле_Орудие_по_умолчанию_субъект_выбор_вещи()
    {
        MainHost.SeedObject(_db);
        using var host = new MainHost(_db);
        UiThread.Run(() =>
        {
            var chooser = Chooser(host);
            var subject = host.Services.GetService(typeof(AL.Services.IAppState)) is AL.Services.IAppState s ? s.CurrentSubjectName : "";
            Assert.Null(chooser.ToolId);
            Assert.False(chooser.HasOwnTool);
            Assert.Equal(subject, chooser.ToolName);
            Assert.Equal(subject, new LabourField().Field.LabourToolName);

            // «Назад» – поле прежнее.
            host.Shell.Answer = _ => false;
            chooser.PickTool();
            var pick = Assert.IsType<ToolPickViewModel>(host.Shell.Contents.Last());
            Assert.Null(chooser.ToolId);

            // «Выбрать» – вещь становится орудием.
            host.Shell.Answer = content =>
            {
                var p = (ToolPickViewModel)content;
                p.Load();
                var row = p.View!.Cast<System.Data.DataRowView>().First(r => r.Row.ItemArray.Any(v => v?.ToString()?.Trim() == "Образец"));
                return p.RunSelectionAction(new[] { row });
            };
            chooser.PickTool();
            Assert.NotNull(chooser.ToolId);
            Assert.Equal("Образец", chooser.ToolName);
            var field = new LabourField().Field;
            var culture = System.Globalization.CultureInfo.CurrentCulture;
            Assert.Equal("Образец", field.LabourToolName);
            Assert.Equal(AL.Services.Lang.Field(LabourField.FieldName),
                AL.Views.LocFieldConverter.Instance.Convert(field, typeof(string), null, culture));
            Assert.True(chooser.HasOwnTool);

            chooser.ResetTool();
            Assert.Null(chooser.ToolId);
            Assert.Equal(subject, chooser.ToolName);
        });
    }

    [Fact]
    public void в_На_орудие_нельзя_перетащить_абстрактный_денежный_или_плановый_объект()
    {
        var at = DateTime.Now.AddMinutes(-5);
        var now = new DateTime(at.Year, at.Month, at.Day, at.Hour, at.Minute, 0);
        int Add(string name, int? qty, decimal? sum, DateTime moment, ObjectTraitValues traits = default)
        {
            var reference = _db.Repo.InsertReturningId("Справочник объектов",
                new Dictionary<string, object?> { ["Название"] = name });
            _db.Repo.AddObjectsWithMerge(_db.Me, null, now,
                new[] { new ObjectAddData(reference, moment, qty, null, sum, Traits: traits) },
                Array.Empty<PhaseValueData>(), Array.Empty<PhaseValueData>());
            var rows = _db.Repo.Query("SELECT [ID] FROM [Объекты] WHERE [Объект] = ?", new object?[] { reference });
            return Assert.IsType<int>(Assert.Single(rows.Rows.Cast<System.Data.DataRow>())["ID"]);
        }

        var blocked = new[]
        {
            Add("Лицензия", 1, null, now, new ObjectTraitValues(ObjectTraits.AbstractFormat, 0, 0)),
            Add("Рубли", null, 100m, now),
            Add("Плановый станок", 1, null, now.AddDays(1))
        };
        var allowed = Add("Станок", 1, 100m, now);

        using var host = new MainHost(_db);
        UiThread.Run(() =>
        {
            var chooser = Chooser(host);
            var confirms = host.Dialog.Confirms;
            Assert.All(blocked, id => Assert.False(chooser.TryDropToolObject(id)));
            Assert.Equal(confirms, host.Dialog.Confirms);
            Assert.Null(chooser.ToolId);
            Assert.True(chooser.TryDropToolObject(allowed));
            Assert.Equal("Операция запишет время воздействие орудия на предметы. Вы уверены в выборе?",
                Assert.Single(host.Dialog.Questions));
            Assert.Equal(allowed, chooser.ToolId);
            Assert.Equal("Станок", chooser.ToolName);
            chooser.ResetTool();
        });
    }

    [Theory]
    [InlineData("HostToolBox")]
    [InlineData("HostToolArea")]
    public void Голубая_рамка_орудия_появляется_для_допустимого_переноса_и_снимается_при_уходе_и_сбросе(string targetName)
        => UiThread.Run(() =>
    {
        MainHost.SeedObject(_db);
        using var host = new MainHost(_db);
        var chooser = Chooser(host);
        var list = (CurrentObjectsViewModel)chooser.Active;
        list.Load();
        var row = list.View!.Cast<System.Data.DataRowView>().First(r => r["Название"].ToString() == "Образец");
        var id = Convert.ToInt32(row["ID"]);
        var view = new AL.Views.CurrentObjectsView { DataContext = list };
        var window = new System.Windows.Window { Content = view, Width = 1400, Height = 900,
            ShowActivated = false, ShowInTaskbar = false, Left = -10000, Top = -10000 };
        try
        {
            window.Show();
            UiThread.DoEvents();
            var target = (System.Windows.UIElement)view.FindName(targetName);
            var frame = (System.Windows.Controls.Border)view.FindName("HostToolSelectionFrame");
            var ctor = typeof(System.Windows.DragEventArgs).GetConstructors(
                System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)
                .Single(c => c.GetParameters().Length == 5);
            System.Windows.DragEventArgs Drag(System.Windows.RoutedEvent routedEvent, bool money = false)
            {
                var data = new System.Windows.DataObject(DraggedObject.DragFormat,
                    new List<DraggedObject> { new(id, false, false, false, Name: "Образец", Money: money) });
                var e = (System.Windows.DragEventArgs)ctor.Invoke(new object[] { data,
                    System.Windows.DragDropKeyStates.None, System.Windows.DragDropEffects.Copy, target, new System.Windows.Point() });
                e.RoutedEvent = routedEvent;
                return e;
            }
            Assert.False(frame.IsVisible);
            var over = Drag(System.Windows.DragDrop.PreviewDragOverEvent);
            target.RaiseEvent(over);
            UiThread.DoEvents();
            Assert.Equal(System.Windows.DragDropEffects.Copy, over.Effects);
            Assert.True(frame.IsVisible);
            Assert.False(frame.IsHitTestVisible);
            Assert.Equal("#FF75B9FF", frame.BorderBrush.ToString());
            var rejected = Drag(System.Windows.DragDrop.PreviewDragOverEvent, money: true);
            target.RaiseEvent(rejected);
            UiThread.DoEvents();
            Assert.Equal(System.Windows.DragDropEffects.None, rejected.Effects);
            Assert.False(frame.IsVisible);
            target.RaiseEvent(Drag(System.Windows.DragDrop.PreviewDragOverEvent));
            target.RaiseEvent(Drag(System.Windows.DragDrop.PreviewDragLeaveEvent));
            UiThread.DoEvents();
            Assert.False(view.IsToolDragOver);
            Assert.False(frame.IsVisible);
            target.RaiseEvent(Drag(System.Windows.DragDrop.PreviewDragOverEvent));
            target.RaiseEvent(Drag(System.Windows.DragDrop.PreviewDropEvent));
            UiThread.DoEvents();
            Assert.Equal(id, chooser.ToolId);
            Assert.False(view.IsToolDragOver);
            Assert.False(frame.IsVisible);
        }
        finally { window.Close(); }
    });
}
