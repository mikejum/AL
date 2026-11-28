using AL.Data;
using AL.Services;
using AL.ViewModels;
using Xunit;

namespace AL.Tests;

[Collection("Настройки программы")]
public sealed class ExecutionPartyTests : IDisposable
{
    private readonly TestBase _db = new();
    public void Dispose() => _db.Dispose();

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Контрагент_только_у_получаемого_объекта_при_будущей_дате(bool receive)
        => UiThread.Run(() =>
        {
            var other = _db.AddSubject("Пётр");
            _db.AddSubject("Иван");
            var vm = new ManualExchangeViewModel(_db.Repo,
                new MainHost.StateStub { CurrentSubjectId = _db.Me }, new MainHost.DialogStub(),
                new MainHost.ShellStub(), other, "Пётр", receive: receive, oneWay: !receive);
            var counterparty = Assert.Single(vm.GiveFields, f => f.Name == "Контрагент");
            Assert.Empty(counterparty.Value);
            Assert.True(counterparty.IsReadOnly);
            Assert.Null(counterparty.Suggestions);
            var party = Assert.Single(vm.GiveOpFields, f => f.Name == (receive ? "Отправитель" : "Получатель"));
            Assert.False(party.IsReadOnly);
            Assert.True(party.IsCounterpartyChoice);
            Assert.Contains("Иван", party.Suggestions!);
            var date = vm.GiveOpFields.Single(f => f.Name == ManualExchangeViewModel.FOpTime);
            var original = date.Value;
            date.Value = AppClock.Now.AddDays(2).ToString("dd-MM-yyyy HH:mm");
            Assert.Equal(receive ? "Пётр" : "", counterparty.Value);
            party.Value = "Иван";
            Assert.Equal(receive ? "Иван" : "", counterparty.Value);
            date.Value = original;
            Assert.Empty(counterparty.Value);
            Assert.Equal("Иван", party.Value);
        });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Будущая_передача_не_меняет_контрагента_исходного_объекта(bool deferred)
        => UiThread.Run(() =>
        {
            var other = _db.AddSubject("Пётр");
            _db.AddSubject("Иван");
            MainHost.SeedObject(_db);
            var vm = new ExchangeOperationViewModel(_db.Repo, new MainHost.DialogStub(),
                new MainHost.ShellStub(), _db.Me, "Я сам", other, "Пётр", _db.LiveObjectIds(),
                Array.Empty<int>(), operationNumber: deferred ? 12 : 11) { DeferWrite = deferred };
            Assert.True(vm.Load());
            var row = Assert.Single(vm.BeforeRows);
            Assert.Empty(row.CounterpartyField.Value);
            var date = vm.Fields.Single(f => f.Name == ExchangeOperationViewModel.FOpTime);
            var original = date.Value;
            date.Value = AppClock.Now.AddDays(2).ToString("dd-MM-yyyy HH:mm");
            Assert.Empty(row.CounterpartyField.Value);
            Assert.True(row.Reserved);
            vm.Fields.Single(f => f.Name == "Получатель").Value = "Иван";
            Assert.Empty(row.CounterpartyField.Value);
            date.Value = original;
            Assert.Empty(row.CounterpartyField.Value);
            Assert.Equal(row.ReservedInBase, row.Reserved);
        });

    [Fact]
    public void Передача_по_названиям_переключается_на_обмен_без_потери_ввода()
        => UiThread.Run(() =>
        {
            var other = _db.AddSubject("Пётр");
            var vm = new ManualExchangeViewModel(_db.Repo,
                new MainHost.StateStub { CurrentSubjectId = _db.Me }, new MainHost.DialogStub(),
                new MainHost.ShellStub(), other, "Пётр", oneWay: true) { TransferMenu = true };
            vm.GiveFields.Single(f => f.Name == "Название").Value = "Доска";
            Assert.True(vm.ShowsReceiveMenu);
            vm.Next = ReceiveNext.Exchange;
            Assert.True(vm.ShowReceiveSide);
            Assert.Equal("Обменять", vm.CommitText);
            Assert.Equal("Доска", vm.GiveFields.Single(f => f.Name == "Название").Value);
            vm.Next = ReceiveNext.Receive;
            Assert.False(vm.ShowReceiveSide);
            Assert.Equal("Передать", vm.CommitText);
        });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Записывается_выбранный_участник_фазы(bool consume)
        => UiThread.Run(() =>
        {
            var first = _db.AddSubject("Пётр", own: true);
            var second = _db.AddSubject("Иван", own: true);
            MainHost.SeedObject(_db);
            var ids = _db.LiveObjectIds();
            var state = new MainHost.StateStub { CurrentSubjectId = _db.Me };
            var dialog = new MainHost.DialogStub();
            var shell = new MainHost.ShellStub();
            var marker = _db.Repo.LastBlockId();
            if (consume)
            {
                var vm = new ConsumeOperationViewModel(_db.Repo, state, dialog, shell, ids, first, "Пётр");
                Assert.True(vm.Load());
                var party = vm.Fields.Single(f => f.Name == "Потребитель");
                Assert.True(party.IsCounterpartyChoice);
                party.Value = "Иван";
                Assert.True(vm.TryCommit(), string.Join(" | ", dialog.Messages));
            }
            else
            {
                var vm = new ExchangeOperationViewModel(_db.Repo, dialog, shell, _db.Me, "Я сам",
                    first, "Пётр", ids, Array.Empty<int>(), operationNumber: 11);
                Assert.True(vm.Load());
                var party = vm.Fields.Single(f => f.Name == "Получатель");
                Assert.True(party.IsCounterpartyChoice);
                party.Value = "Иван";
                Assert.True(vm.TryCommit(), string.Join(" | ", dialog.Messages));
            }
            var sample = _db.Repo.GetTemplateSample(_db.Repo.MainOperationAfter(marker)!.Value)!;
            Assert.Equal(second, consume ? sample.Main.Consumer : sample.Main.Receiver);
        });

    [Fact]
    public void Расчет_и_резервирование_по_умолчанию_выключены()
    {
        var settings = new UserSettings();
        Assert.False(settings.ForceCostCalculation);
        Assert.False(settings.ReserveEnabled);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void Удаление_без_выбора_переключается_по_получателю(bool planned, bool transfer)
        => UiThread.Run(() =>
        {
            var other = _db.AddSubject("Пётр");
            MainHost.SeedObject(_db);
            var dialog = new MainHost.DialogStub();
            var vm = new ManualDepartureViewModel(_db.Repo,
                new MainHost.StateStub { CurrentSubjectId = _db.Me }, dialog, new MainHost.ShellStub());
            var name = vm.ObjectFields.Single(f => f.Name == "Название");
            name.Value = "Образец";
            if (planned) vm.Fields.Single(f => f.Name == ManualDepartureViewModel.FOpTime).Value =
                AppClock.Now.AddDays(2).ToString("dd-MM-yyyy HH:mm");
            var party = vm.Fields.Single(f => f.Name == "Получатель");
            Assert.Contains("Пётр", party.Suggestions!);
            Assert.False(party.IsReadOnly);
            var counterparty = vm.ShownObjectFields.Single(f => f.Name == "Контрагент");
            Assert.True(counterparty.IsReadOnly);
            Assert.Null(counterparty.Suggestions);
            party.Value = "Пётр";
            Assert.Equal("Передать", vm.CommitText);
            Assert.Empty(counterparty.Value);
            party.Value = CharacteristicKey.EmptyToken;
            Assert.Equal("Удалить", vm.CommitText);
            Assert.Empty(counterparty.Value);
            Assert.Equal("Образец", name.Value);
            if (transfer) party.Value = "Пётр";
            Assert.True(vm.TryCommit(), string.Join(" | ", dialog.Messages));
            var action = _db.Repo.Query("SELECT TOP 1 [Действие] FROM [Операционные блоки] ORDER BY [ID] DESC", Array.Empty<object?>());
            Assert.Equal(transfer ? 11 : 14, Convert.ToInt32(action.Rows[0][0]));
            if (planned && transfer)
                Assert.Contains(_db.Repo.GetObjectsInfo(_db.LiveObjectIds()),
                    item => item.Amounts.AnyNegative && item.CounterpartyId == other);
        });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Удаление_переключается_на_передачу_и_обратно(bool planned)
        => UiThread.Run(() =>
        {
            var other = _db.AddSubject("Пётр");
            MainHost.SeedObject(_db);
            var dialog = new MainHost.DialogStub();
            var vm = new DeleteOperationViewModel(_db.Repo,
                new MainHost.StateStub { CurrentSubjectId = _db.Me }, dialog, new MainHost.ShellStub(), _db.LiveObjectIds());
            Assert.True(vm.Load());
            var party = vm.Fields.Single(f => f.Name == "Получатель");
            var date = vm.Fields.Single(f => f.Name == DeleteOperationViewModel.FOpTime);
            if (planned) date.Value = AppClock.Now.AddDays(2).ToString("dd-MM-yyyy HH:mm");
            party.Value = "Пётр";
            Assert.Equal("Передать", vm.ShownOkText);
            Assert.All(vm.BeforeRows, row =>
            {
                Assert.True(row.CounterpartyField.IsReadOnly);
                Assert.Null(row.CounterpartyField.Suggestions);
                Assert.Empty(row.CounterpartyField.Value);
            });
            party.Value = CharacteristicKey.EmptyToken;
            Assert.Equal("Удалить", vm.ShownOkText);
            Assert.All(vm.BeforeRows, row => Assert.Empty(row.CounterpartyField.Value));
            party.Value = "Пётр";
            var marker = _db.Repo.LastBlockId();
            Assert.True(vm.TryCommit(), string.Join(" | ", dialog.Messages));
            var sample = _db.Repo.GetTemplateSample(_db.Repo.MainOperationAfter(marker)!.Value)!;
            if (planned)
                Assert.Contains(_db.Repo.GetObjectsInfo(_db.LiveObjectIds()),
                    item => item.Amounts.AnyNegative && item.CounterpartyId == other);
            else
                Assert.Equal(other, sample.Main.Receiver);
        });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Пустой_получатель_переключает_передачу_на_удаление(bool planned)
        => UiThread.Run(() =>
        {
            var other = _db.AddSubject("Пётр");
            MainHost.SeedObject(_db);
            var dialog = new MainHost.DialogStub();
            var vm = new ExchangeOperationViewModel(_db.Repo, dialog, new MainHost.ShellStub(),
                _db.Me, "Я сам", other, "Пётр", _db.LiveObjectIds(), Array.Empty<int>(), operationNumber: 11);
            Assert.True(vm.Load());
            if (planned) vm.Fields.Single(f => f.Name == ExchangeOperationViewModel.FOpTime).Value =
                AppClock.Now.AddDays(2).ToString("dd-MM-yyyy HH:mm");
            var party = vm.Fields.Single(f => f.Name == "Получатель");
            party.Value = CharacteristicKey.EmptyToken;
            Assert.Equal("Удалить", vm.CommitText);
            Assert.All(vm.BeforeRows, row => Assert.Empty(row.CounterpartyField.Value));
            party.Value = "Пётр";
            Assert.Equal("Передать", vm.CommitText);
            party.Value = "";
            Assert.True(vm.TryCommit(), string.Join(" | ", dialog.Messages));
            var action = _db.Repo.Query("SELECT TOP 1 [Действие] FROM [Операционные блоки] ORDER BY [ID] DESC", Array.Empty<object?>());
            Assert.Equal(14, Convert.ToInt32(action.Rows[0][0]));
        });
}
