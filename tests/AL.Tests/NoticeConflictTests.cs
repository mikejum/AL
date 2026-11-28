using AL.Data;
using AL.Services;
using AL.Services.Exchange;
using AL.ViewModels;
using AL.Views;
using System.Data;
using System.Windows;
using System.Windows.Controls;
using Xunit;

namespace AL.Tests;

[Collection("Настройки программы")]
public sealed class NoticeConflictTests : IDisposable
{
    private readonly TestBase _db = new();
    private readonly bool _rename = UserSettings.Current.RenameConflictingObjects;
    private readonly bool _numberMode = NumberUnitPreview.Enabled;
    public void Dispose()
    {
        UserSettings.Current.RenameConflictingObjects = _rename;
        NumberUnitPreview.Enabled = _numberMode;
        SynonymBook.Invalidate();
        _db.Dispose();
    }

    private void Add(string name, Measure measure, decimal amount, string? sort = null)
    {
        var values = new Dictionary<string, object?> { ["Название"] = name };
        if (sort is not null) values["Сорт"] = sort;
        var id = _db.Repo.InsertReturningId(ObjectTraits.Table, values);
        var time = DateTime.Now.AddMinutes(-5);
        time = time.AddTicks(-(time.Ticks % TimeSpan.TicksPerSecond));
        _db.Repo.AddObjectsWithMerge(_db.Me, null, time,
            new[] { new ObjectAddData(id, time, null, null, null,
                Values: Amounts.Single(measure, amount)) }, Array.Empty<PhaseValueData>(), Array.Empty<PhaseValueData>());
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void Разное_значение_свойства_учитывает_общие_и_индивидуальные_настройки(bool individual, bool globalRename)
        => UiThread.Run(() =>
        {
            UserSettings.Current.RenameConflictingObjects = globalRename;
            var rename = individual ? !globalRename : globalRename;
            _db.Repo.AddTextColumn(new ReferenceTableOptions { TableName = ObjectTraits.Table }, "Сорт");
            Add("Сапог", Measures.Qty, 2m, "Первый");
            var sender = _db.AddSubject("Отправитель");
            ConfigureSender(sender, individual, globalRename);
            var doc = new DealDocument { Items = new() { new DealItem { Name = "Сапог", Quantity = 1,
                Fields = new() { new PacketField { Name = "Сорт", Value = "Высший" } } } } };
            var samples = DealFlow.SamplesOf(_db.Repo, doc, sender);
            Assert.Equal(rename ? "Сапог 2" : "Сапог", Assert.Single(samples).Name);
            Assert.Equal(1, samples[0].Amounts.Qty);
            // Повторная поставка должна попасть в совместимое название, не в чужой сорт.
            Add("Сапог 2", Measures.Qty, 1m, "Другой");
            samples = DealFlow.SamplesOf(_db.Repo, doc, sender);
            Assert.Equal(rename ? "Сапог 3" : "Сапог", Assert.Single(samples).Name);
            Assert.Equal("Первый", _db.Repo.Query("SELECT [Сорт] FROM [Справочник объектов] WHERE [Название] = ?",
                new object?[] { "Сапог" }).Rows[0][0]);
            NoticeReceive.Run(_db, "Отправитель", doc.Items.ToArray());
            Assert.Equal(rename ? "Высший" : "Первый", _db.Repo.Query(
                "SELECT [Сорт] FROM [Справочник объектов] WHERE [Название] = ?",
                new object?[] { rename ? "Сапог 3" : "Сапог" }).Rows[0][0]);
            Assert.Equal(rename ? "Сапог 3" : "Сапог", Assert.Single(DealFlow.SamplesOf(_db.Repo, doc, sender)).Name);
        });

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void Другой_измеритель_требует_ручного_числа_либо_нового_названия(bool individual, bool globalRename)
        => UiThread.Run(() =>
        {
            UserSettings.Current.RenameConflictingObjects = globalRename;
            var rename = individual ? !globalRename : globalRename;
            Add("Джекфрут", Measures.Mass, 5m);
            NumberUnitPreview.Enabled = true;
            var sender = _db.AddSubject("Отправитель");
            ConfigureSender(sender, individual, globalRename);
            var doc = new DealDocument { Number = 1, Sender = "Отправитель", Receiver = "Я сам",
                Created = DateTime.Now, Items = new() { new DealItem { Name = "Джекфрут", Quantity = 1 } } };
            var archive = _db.Repo.SaveDealDocument(doc, received: true);
            using var host = new MainHost(_db);
            var seen = false;
            host.Shell.Answer = content =>
            {
                var vm = Assert.IsType<ManualExchangeViewModel>(content);
                vm.Next = ReceiveNext.Receive;
                seen = true;
                Assert.Equal(rename ? "Джекфрут 2" : "Джекфрут", vm.GiveFields.Single(f => f.Name == "Название").Value);
                var number = vm.ShownGiveFields.Single(f => f.Name == "Число");
                var unit = vm.ShownGiveFields.Single(f => f.IsUnitPicker).SelectedUnit!.Unit!;
                Assert.Equal(rename ? Measures.Qty : Measures.Mass, unit.Measure);
                if (rename) Assert.Equal("1", number.Value);
                else
                {
                    Assert.Equal(string.Empty, number.Value);
                    Assert.Contains(host.Dialog.Messages, m => m.Contains("Джекфрут") && m.Contains("впишите"));
                    Assert.False(vm.TryCommit());
                    Assert.Single(_db.LiveObjectIds());
                    number.Value = "2,5";
                }
                return vm.TryCommit();
            };
            Assert.True(DealFlow.Receive(_db.Repo, host.Main.AppState, host.Dialog, host.Shell,
                _db.Repo.GetDealDocument(archive)!));
            Assert.True(seen);
            var live = _db.Repo.GetObjectsInfo(_db.LiveObjectIds());
            Assert.Equal(rename ? 5d : 7.5d, live.Where(o => o.Name == "Джекфрут").Sum(o => o.Mass ?? 0));
            Assert.Equal(rename ? 1 : 0, live.Where(o => o.Name == "Джекфрут 2").Sum(o => o.Quantity ?? 0));
            Assert.NotNull(_db.Repo.GetDealDocument(archive)!.Block);
        });

    private void ConfigureSender(int sender, bool individual, bool globalRename)
    {
        using var host = new MainHost(_db);
        var subjects = (SubjectsViewModel)host.Services.GetService(typeof(SubjectsViewModel))!;
        var previousTab = UserSettings.Current.SubjectsTab;
        var globalCreate = UserSettings.Current.CreatePacketFields;
        var opened = false;
        try
        {
            subjects.SelectedSideTab = SubjectSide.OtherTab;
            subjects.Load();
            subjects.SelectedRow = subjects.View!.Cast<DataRowView>().Single(r => Convert.ToInt32(r["ID"]) == sender);
            Assert.True(subjects.ShowSubjectSettingsButton);
            host.Shell.Answer = content =>
            {
                var settings = Assert.IsType<SubjectSettingsViewModel>(content);
                opened = true;
                // Папки пользователя не участвуют: пустые пути допустимы и ничего не создают.
                settings.Incoming = settings.Outgoing = string.Empty;
                var view = new SubjectSettingsView { DataContext = settings };
                var window = new Window { Content = view, Width = 1000, Height = 900,
                    ShowActivated = false, ShowInTaskbar = false, Left = -10000, Top = -10000 };
                try
                {
                    window.Show(); UiThread.DoEvents();
                    Radio(nameof(settings.Individual)).IsChecked = true;
                    Check(nameof(settings.Sync)).IsChecked = true;
                    Radio(globalRename ? nameof(settings.KeepOurProperties) : nameof(settings.Rename)).IsChecked = true;
                    Check(nameof(settings.CreateFields)).IsChecked = !globalCreate;
                    if (!individual) Radio(nameof(settings.UseCommon)).IsChecked = true;
                    UiThread.DoEvents();
                    Assert.Equal(individual, settings.Individual);
                    Assert.Equal(!globalRename, settings.Rename);
                    Assert.Equal(!globalCreate, settings.CreateFields);
                    Assert.Equal(individual, Check(nameof(settings.CreateFields)).IsEnabled);
                    Assert.True(settings.TryCommit(), string.Join(" | ", host.Dialog.Messages));
                    return true;
                }
                finally { window.Close(); }

                RadioButton Radio(string property) => UiThread.Find<RadioButton>(view).Single(r =>
                    r.GetBindingExpression(RadioButton.IsCheckedProperty)?.ParentBinding.Path.Path == property);
                CheckBox Check(string property) => UiThread.Find<CheckBox>(view).Single(c =>
                    c.GetBindingExpression(CheckBox.IsCheckedProperty)?.ParentBinding.Path.Path == property);
            };
            subjects.OpenSubjectSettings();
            Assert.True(opened);
            var reloaded = new SubjectSettingsViewModel(_db.Repo, host.Dialog, host.Shell, sender, "Отправитель");
            Assert.Equal(individual, reloaded.Individual);
            Assert.Equal(!globalRename, reloaded.Rename);
            Assert.Equal(!globalCreate, reloaded.CreateFields);
            Assert.True(reloaded.Sync);
            Assert.Equal((individual ? !globalRename : globalRename, individual ? !globalCreate : globalCreate),
                IncomingRules.RulesFor(_db.Repo, sender));
            Assert.Equal(globalRename, UserSettings.Current.RenameConflictingObjects);
            Assert.Equal(globalCreate, UserSettings.Current.CreatePacketFields);
        }
        finally { UserSettings.Current.SubjectsTab = previousTab; }
    }

    [Fact]
    public void Неизвестный_формат_названия_учитывает_первую_строку_того_же_извещения()
        => UiThread.Run(() =>
        {
            UserSettings.Current.RenameConflictingObjects = true;
            _db.Repo.InsertReturningId(ObjectTraits.Table, new Dictionary<string, object?> { ["Название"] = "Новое" });
            var sender = _db.AddSubject("Отправитель");
            var doc = new DealDocument { Items = new()
                { new DealItem { Name = "Новое", Quantity = 2 }, new DealItem { Name = "Новое", Mass = 3 } } };
            Assert.Equal(new[] { "Новое", "Новое 2" }, DealFlow.SamplesOf(_db.Repo, doc, sender).Select(s => s.Name));
        });

    [Fact]
    public void Разные_сорта_в_одном_извещении_получают_разные_свободные_названия()
        => UiThread.Run(() =>
        {
            UserSettings.Current.RenameConflictingObjects = true;
            _db.Repo.AddTextColumn(new ReferenceTableOptions { TableName = ObjectTraits.Table }, "Сорт");
            Add("Сапог", Measures.Qty, 2m, "Первый");
            var sender = _db.AddSubject("Отправитель");
            var doc = new DealDocument { Items = new() { Item("Высший"), Item("Второй"), Item("Высший") } };
            var names = DealFlow.SamplesOf(_db.Repo, doc, sender).Select(s => s.Name);
            Assert.Equal(new[] { "Сапог 2", "Сапог 3", "Сапог 2" }, names);
            Assert.Null(_db.Repo.FindId(ObjectTraits.Table, "Название", "Сапог 2"));
            NoticeReceive.Run(_db, "Отправитель", doc.Items.ToArray());
            var live = _db.Repo.GetObjectsInfo(_db.LiveObjectIds());
            Assert.Equal(2, live.Where(o => o.Name == "Сапог 2").Sum(o => o.Quantity ?? 0));
            Assert.Equal(1, live.Where(o => o.Name == "Сапог 3").Sum(o => o.Quantity ?? 0));
            static DealItem Item(string sort) => new() { Name = "Сапог", Quantity = 1,
                Fields = new() { new PacketField { Name = "Сорт", Value = sort } } };
        });
}
