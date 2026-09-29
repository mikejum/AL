using System;
using System.Collections.Generic;
using System.Linq;
using AL.Data;
using AL.Services;
using AL.ViewModels;
using Xunit;

namespace AL.Tests;

/// <summary>
/// ТЕСТ 97 (решение пользователя, 26.09.2026). ДОСТУПНОСТЬ ПУНКТОВ МЕНЮ ПО БАЗЕ:
/// а) пустая база – доступны «Добавить», «Удалить», «Передать/Получить» (29.09.2026), «Одобрить/Отклонить» и вся
///    «Настройка», прочие притушены и не
///    открываются;
/// б) первый объект – оживают все, кроме «Актуализировать» и «Плановых объектов»;
/// в) первый плановый объект – оживают и они;
/// г) очистка базы – начальное положение.
/// </summary>
[Collection("Настройки программы")]
public sealed class MenuAvailabilityTests : IDisposable
{
    private readonly TestBase _db;
    private readonly MainHost _host;

    public MenuAvailabilityTests()
    {
        _db = new TestBase();
        AppClock.UseSystemTime = true;
        _host = new MainHost(_db);
    }

    public void Dispose()
    {
        _host.Dispose();
        _db.Dispose();
    }

    private void Add(string name, bool planned)
    {
        var n = DateTime.Now.AddMinutes(-5);
        var m = new DateTime(n.Year, n.Month, n.Day, n.Hour, n.Minute, n.Second);
        var reference = _db.Repo.InsertReturningId("Справочник объектов", new Dictionary<string, object?> { ["Название"] = name });
        // Плановый – будущим моментом (срок через десять дней).
        _db.Repo.AddObjectsWithMerge(_db.Me, null, m,
            new[] { new ObjectAddData(reference, planned ? m.AddDays(10) : m, 1, null, null) },
            Array.Empty<PhaseValueData>(), Array.Empty<PhaseValueData>());
    }

    [Fact]
    public void Пункты_оживают_с_объектами_и_гаснут_при_очистке()
        => UiThread.Run(() =>
        {
            var main = _host.Main;
            var actions = main.Nodes[0].Children;
            var reports = main.Nodes[1].Children;
            var settings = main.Nodes[2].Children;
            var add = actions.Single(i => i.GetType() == typeof(AddOperationViewModel));
            var delete = actions.Single(i => i.GetType() == typeof(DeleteObjectsViewModel));
            var actualize = actions.Single(i => i.GetType() == typeof(ActualizeObjectsViewModel));
            var future = reports.Single(i => i.GetType() == typeof(FutureObjectsViewModel));
            var merge = actions.Single(i => i.GetType() == typeof(MergeObjectsViewModel));
            var current = reports.Single(i => i.GetType() == typeof(CurrentObjectsViewModel));
            var deals = actions.OfType<DealListViewModel>().Single();
            var transfer = actions.OfType<TransferObjectsViewModel>().Single();

            // а) пустая база.
            Assert.False(add.IsDimmed);
            Assert.False(transfer.IsDimmed);
            Assert.False(delete.IsDimmed);
            Assert.False(deals.IsDimmed);
            Assert.All(settings, s => Assert.False(s.IsDimmed, s.Title));
            Assert.All(actions.Where(i => i != add && i != delete && i != deals && i != transfer), i => Assert.True(i.IsDimmed, i.Title));
            Assert.All(reports, i => Assert.True(i.IsDimmed, i.Title));
            main.Navigate(merge);
            Assert.NotSame(merge, main.SelectedContent);

            // б) первый (фактический) объект.
            Add("Болт", planned: false);
            main.RefreshAvailability();
            Assert.False(merge.IsDimmed);
            Assert.False(current.IsDimmed);
            Assert.True(actualize.IsDimmed);
            Assert.True(future.IsDimmed);
            Assert.All(actions.Where(i => i != actualize), i => Assert.False(i.IsDimmed, i.Title));
            Assert.All(reports.Where(i => i != future), i => Assert.False(i.IsDimmed, i.Title));
            main.Navigate(merge);
            Assert.Same(merge, main.SelectedContent);

            // в) первый плановый.
            Add("Гайка", planned: true);
            main.RefreshAvailability();
            Assert.All(actions.Concat(reports).Concat(settings), i => Assert.False(i.IsDimmed, i.Title));

            // г) очистка базы – начальное положение.
            _db.Repo.ClearAllData();
            DataEvents.RaiseDatabaseCleared();
            Assert.True(merge.IsDimmed);
            Assert.True(actualize.IsDimmed);
            Assert.True(current.IsDimmed);
            Assert.False(add.IsDimmed);
            Assert.False(delete.IsDimmed);
            Assert.False(deals.IsDimmed);
            Assert.False(transfer.IsDimmed);
        });
}
