using AL.ViewModels;
using AL.Services;
using Xunit;

namespace AL.Tests;

[Collection("Настройки программы")]
public sealed class ObjectPresenceFilterTests
{
    [Theory]
    [InlineData(CurrentObjectsViewModel.PresenceAll)]
    [InlineData(CurrentObjectsViewModel.PresenceDeparted)]
    public void Выбор_ставит_будущий_момент_а_возврат_снимает_критерий(int value)
    {
        using var db = new TestBase();
        using var host = new MainHost(db);
        UiThread.Run(() =>
        {
            var chooser = (ObjectChooserViewModel)((OperationsViewModel)host.Main.Nodes[0]).Objects;
            var vm = (CurrentObjectsViewModel)chooser.Active;
            Assert.True(vm.ShowsPresenceFilter);
            Assert.Equal(CurrentObjectsViewModel.PresenceCurrent, vm.FilterPresence);
            Assert.False(vm.PresenceFilterChanged);
            vm.FilterPresence = value;
            Assert.Equal(AppClock.FarFuture.Date, vm.FilterDate?.Date);
            Assert.Equal("00:00", vm.FilterTime);
            Assert.True(vm.DateFilterChanged);
            Assert.True(vm.PresenceFilterChanged);
            Assert.True(vm.DepartureColumnShown);
            vm.ResetPresenceToDefaultCommand.Execute(null);
            Assert.Equal(CurrentObjectsViewModel.PresenceCurrent, vm.FilterPresence);
            Assert.False(vm.PresenceFilterChanged);
            Assert.False(vm.DepartureColumnShown);
            Assert.Equal(AppClock.Now.Date, vm.FilterDate?.Date);
            Assert.Equal(AppClock.Now.ToString("HH:mm"), vm.FilterTime);
            Assert.False(vm.DateFilterChanged);
            Assert.Equal(new[] { "Разделить", "Изменить", "Соединить" },
                chooser.ObjectMenu!.Entries.Select(e => e.Text));
        });
    }
}
