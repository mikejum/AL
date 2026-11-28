using System.Data;
using System.Windows;
using System.Windows.Controls;
using AL.Data;
using AL.Services;
using AL.ViewModels;
using AL.Views;
using Xunit;

namespace AL.Tests;

[Collection("Настройки программы")]
public sealed class ExecutionExchangeMenuTests : IDisposable
{
    private readonly TestBase _db = new();
    public void Dispose() => _db.Dispose();

    private static void Fill(IReadOnlyList<FieldEntry> fields, string name, string quantity)
    {
        fields.Single(f => f.Name == "Название").Value = name;
        if (fields.FirstOrDefault(f => f.IsUnitPicker) is { } unit)
            unit.SelectedUnit = unit.UnitItems!.First(choice => choice.Unit?.Name == "штуки");
        fields.Single(f => f.IsUnitNumber || f.Name == "Количество" && !f.IsReadOnly).Value = quantity;
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public void Из_удаления_доступен_обмен_с_возвратом_без_записи(bool manual, bool planned)
        => UiThread.Run(() =>
        {
            _db.AddSubject("Пётр");
            MainHost.SeedObject(_db);
            var dialog = new MainHost.DialogStub();
            var shell = new MainHost.ShellStub();
            var state = new MainHost.StateStub { CurrentSubjectId = _db.Me };
            var delete = manual ? null : new DeleteOperationViewModel(_db.Repo, state, dialog, shell, _db.LiveObjectIds());
            var entry = manual ? new ManualDepartureViewModel(_db.Repo, state, dialog, shell) : null;
            if (delete is not null) Assert.True(delete.Load());
            if (entry is not null) entry.ObjectFields.Single(f => f.Name == "Название").Value = "Образец";
            var fields = entry?.Fields.ToList() ?? delete!.Fields;
            var party = fields.Single(f => f.Name == "Получатель");
            var window = (IGiveWindow?)entry ?? delete!;
            Assert.Null(window.GiveSwitch);
            party.Value = "Пётр";
            Assert.Contains(GiveKind.Exchange, window.GiveSwitch!.Choices);
            window.ChooseGive(GiveKind.Exchange);
            Assert.Equal("Обменять", entry?.CommitText ?? delete!.ShownOkText);
            if (planned) fields.Single(f => f.Name == "Момент операции").Value =
                AppClock.Now.AddDays(2).ToString("dd-MM-yyyy HH:mm");
            fields.Single(f => f.Name == "Комментарий").Value = "Сохранить комментарий";
            var marker = _db.Repo.LastBlockId();
            bool Commit() => entry?.TryCommit() ?? delete!.TryCommit();
            shell.Answer = content => { Assert.IsType<ManualExchangeViewModel>(content); return false; };
            Assert.False(Commit());
            Assert.Equal(marker, _db.Repo.LastBlockId());
            Assert.Equal("Сохранить комментарий", fields.Single(f => f.Name == "Комментарий").Value);
            Assert.Equal("Пётр", party.Value);
            shell.Answer = content =>
            {
                var receive = Assert.IsType<ManualExchangeViewModel>(content);
                Fill(receive.ShownGiveFields.ToList(), "Полученная вещь", "2");
                return receive.TryCommit();
            };
            Assert.True(Commit(), string.Join(" | ", dialog.Messages));
            AssertExchange();
        });

    [Fact]
    public void Из_добавления_доступен_обмен_с_возвратом_без_потери_ввода()
        => UiThread.Run(() =>
        {
            _db.AddSubject("Пётр");
            MainHost.SeedObject(_db);
            using var host = new MainHost(_db);
            var engine = host.Main.FindPage<AddObjectsViewModel>()!.Engine;
            var back = true;
            host.Shell.Answer = content =>
            {
                if (content is TabbedAddPanel panel)
                {
                    var fields = ((DataGrid)panel.FindName("RecordGrid")).Items.Cast<FieldEntry>().ToList();
                    var operation = ((DataGrid)panel.FindName("OpGrid")).Items.Cast<FieldEntry>().ToList();
                    Fill(fields, "Полученная вещь", "2");
                    var party = operation.Single(f => f.Name == "Отправитель");
                    party.Value = "Пётр";
                    Assert.Equal(Visibility.Visible, ((Button)panel.FindName("ReceiveArrow")).Visibility);
                    Assert.Contains(GiveKind.Exchange, panel.GiveSwitch!.Choices);
                    panel.ChooseGive(GiveKind.Exchange);
                    Assert.Equal("Обменять", ((Button)panel.FindName("OkButton")).Content);
                    bool Commit() => engine.CommitObjects(new[] { ((IReadOnlyList<FieldEntry>)fields, (DataRowView?)null) }, operation);
                    var marker = _db.Repo.LastBlockId();
                    Assert.False(Commit());
                    Assert.Equal(marker, _db.Repo.LastBlockId());
                    Assert.Equal("Полученная вещь", fields.Single(f => f.Name == "Название").Value);
                    Assert.Equal("Пётр", party.Value);
                    back = false;
                    return Commit();
                }
                if (content is ExchangeGivePickViewModel pick)
                {
                    if (back) return false;
                    pick.Load();
                    return pick.RunSelectionAction(new[] { pick.View!.Cast<DataRowView>().First(r => r["Название"].ToString() == "Образец") });
                }
                return Assert.IsType<ExchangeOperationViewModel>(content).TryCommit();
            };
            Assert.True(engine.OpenAddPanel(Array.Empty<string>()), string.Join(" | ", host.Dialog.Messages));
            AssertExchange();
        });

    private void AssertExchange()
    {
        var action = _db.Repo.Query("SELECT TOP 1 [Действие] FROM [Операционные блоки] ORDER BY [ID] DESC", Array.Empty<object?>());
        Assert.Equal(12, Convert.ToInt32(action.Rows[0][0]));
        Assert.Contains(_db.Repo.GetObjectsInfo(_db.LiveObjectIds()), item => item.Name.Trim() == "Полученная вещь");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Выбор_получателя_меняет_действие_без_перехода_в_другую_ячейку(bool manual)
        => UiThread.Run(() =>
        {
            _db.AddSubject("Пётр");
            MainHost.SeedObject(_db);
            var state = new MainHost.StateStub { CurrentSubjectId = _db.Me };
            var dialog = new MainHost.DialogStub();
            var shell = new MainHost.ShellStub();
            var delete = manual ? null : new DeleteOperationViewModel(_db.Repo, state, dialog, shell, _db.LiveObjectIds());
            if (delete is not null) Assert.True(delete.Load());
            var entry = manual ? new ManualDepartureViewModel(_db.Repo, state, dialog, shell) : null;
            var party = (entry?.Fields.ToList() ?? delete!.Fields).Single(f => f.Name == "Получатель");
            var styles = new SharedStyles();
            var content = (FrameworkElement)((DataTemplate)styles["FormQuickCombo"]).LoadContent();
            content.DataContext = party;
            var combo = UiThread.Find<ComboBox>(content).Single();
            combo.DataContext = party;
            System.Windows.Threading.Dispatcher.CurrentDispatcher.Invoke(() => { },
                System.Windows.Threading.DispatcherPriority.ApplicationIdle);
            combo.GetBindingExpression(ItemsControl.ItemsSourceProperty)!.UpdateTarget();
            Assert.Contains("Пётр", combo.Items.Cast<string>());
            void Choose(string value)
            {
                combo.SelectedItem = value;
                Assert.Equal(value, combo.SelectedItem);
                typeof(ComboBox).GetMethod("OnDropDownClosed",
                    System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!
                    .Invoke(combo, new object[] { EventArgs.Empty });
            }
            Choose("Пётр");
            Assert.Equal("Пётр", party.Value);
            Assert.Equal("Передать", entry?.CommitText ?? delete!.ShownOkText);
            Assert.True(entry?.HasGiveSwitch ?? delete!.HasGiveSwitch);
            Choose(CharacteristicKey.EmptyToken);
            Assert.Empty(party.Value);
            Assert.Equal("Удалить", entry?.CommitText ?? delete!.ShownOkText);
            Assert.False(entry?.HasGiveSwitch ?? delete!.HasGiveSwitch);
        });
}
