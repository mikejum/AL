using System.Windows.Threading;
using AL.Data;
using AL.Services;
using AL.ViewModels;
using Xunit;

namespace AL.Tests;

[Collection("Настройки программы")]
public sealed class OperationsAfterActionTests
{
    [Theory]
    [InlineData(1, false, false)]
    [InlineData(2, false, false)]
    [InlineData(3, false, false)]
    [InlineData(1, true, false)]
    [InlineData(2, true, false)]
    [InlineData(3, true, false)]
    [InlineData(1, false, true)]
    [InlineData(2, false, true)]
    [InlineData(3, false, true)]
    [InlineData(1, true, true)]
    [InlineData(2, true, true)]
    [InlineData(3, true, true)]
    public void После_ручного_действия_обновляется_список_с_сохранением_отборов(int mode, bool onDemand, bool customMoment)
        => CheckRefresh(mode, onDemand, customMoment);

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public void После_сброса_ручного_момента_автоматический_момент_снова_следует_за_часами(int mode)
        => CheckRefresh(mode, false, false, resetMoment: true);

    private static void CheckRefresh(int mode, bool onDemand, bool customMoment, bool resetMoment = false)
    {
        using var db = new TestBase();
        using var host = new MainHost(db);
        var systemTime = AppClock.UseSystemTime;
        var customTime = AppClock.Custom;
        var demandMode = UserSettings.Current.LoadOnDemand;
        try
        {
            UiThread.Run(() =>
            {
                var opened = new DateTime(2026, 11, 18, 10, 0, 0);
                AppClock.Custom = opened;
                AppClock.UseSystemTime = false;
                UserSettings.Current.LoadOnDemand = onDemand;
                Add("Первый объект", "Запись 1");
                var main = host.Main;
                var chooser = ((OperationsViewModel)main.Nodes[0]).OperationsHost;
                main.Navigate(chooser.Entries.Single(e => e.Number == mode).Target);
                var operations = Assert.IsAssignableFrom<CurrentOperationsViewModel>(main.SelectedContent);
                operations.Activate();
                operations.FilterNumber = 1;
                operations.FilterKind = 0;
                operations.SearchText = "Запись";
                if (customMoment || resetMoment)
                {
                    operations.FilterDate = opened.Date;
                    operations.FilterTime = "10:00";
                }
                if (resetMoment) operations.ResetDateToDefaultCommand.Execute(null);
                operations.ShowOnDemand();
                // Запись в окне действия происходит позже нажатия «Показать»; разрешение чтения уже истекло.
                Dispatcher.CurrentDispatcher.Invoke(DispatcherPriority.SystemIdle, new Action(() => { }));
                var view = operations.View!;
                Assert.Single(view.Cast<System.Data.DataRowView>());
                var filterDate = operations.FilterDate;
                var filterTime = operations.FilterTime;

                AppClock.Custom = opened.AddMinutes(2);
                Add("Новый объект", "Запись 2");
                Assert.Equal(1, view.Count);
                var changes = 0;
                view.ListChanged += (_, _) => changes++;
                // Даже ещё действующее разрешение чтения не отменяет режим «по запросу» после записи.
                if (onDemand) operations.DemandLoad();
                main.AfterManualEntry(main.FindPage<AddObjectsViewModel>()!);

                Assert.Same(operations, main.SelectedContent);
                Assert.Same(view, operations.View);
                Assert.Equal(onDemand || customMoment ? 1 : 2, view.Count);
                Assert.Equal(1, operations.FilterNumber);
                Assert.Equal(0, operations.FilterKind);
                Assert.Equal("Запись", operations.SearchText);
                if (onDemand || customMoment || mode == 3)
                {
                    Assert.Equal(filterDate, operations.FilterDate);
                    Assert.Equal(filterTime, operations.FilterTime);
                }
                else
                {
                    Assert.Equal(AppClock.Now, operations.FilterDate);
                    Assert.Equal("10:02", operations.FilterTime);
                }

                if (onDemand)
                {
                    Assert.Equal(0, changes);
                    operations.ShowOnDemand();
                    Assert.Equal(customMoment ? 1 : 2, view.Count);
                }

                void Add(string name, string comment)
                {
                    var reference = db.Repo.InsertReturningId("Справочник объектов", new Dictionary<string, object?> { ["Название"] = name });
                    db.Repo.AddObjectsWithMerge(db.Me, comment, AppClock.Now,
                        new[] { new ObjectAddData(reference, AppClock.Now, 1, null, null) },
                        Array.Empty<PhaseValueData>(), Array.Empty<PhaseValueData>());
                }
            });
        }
        finally
        {
            UserSettings.Current.LoadOnDemand = demandMode;
            AppClock.Custom = customTime;
            AppClock.UseSystemTime = systemTime;
        }
    }
}
