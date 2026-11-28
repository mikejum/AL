using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using AL.Data;
using AL.Services;
using AL.ViewModels;
using AL.Views;
using Xunit;

namespace AL.Tests;

public sealed partial class TemplateReplayTests
{
    private const string ReceiptProperty = "Проверка сорта";
    private const string ReceiptOperation = "Проверка операции";
    private const string ReceiptPhase = "Проверка прихода";
    private const string OperationPrefix = "Операция: ";
    private const string UnitSuffix = ": единица";

    public static IEnumerable<object[]> ReceiptEditableFields()
    {
        foreach (var units in new[] { false, true })
        {
            foreach (var name in new[] { "Название", ObjectStorage.DefaultColumn, ReceiptProperty,
                         ObjectTraits.Format, ObjectTraits.Structure, ObjectTraits.Matter, "Цена", "Цена" + UnitSuffix })
                yield return new object[] { units, name };
            foreach (var name in units ? new[] { "Число", "Единица измерения" } : Measures.All.Select(m => m.Field))
                yield return new object[] { units, name };
            foreach (var name in new[] { ManualExchangeViewModel.FOpTime, ManualExchangeViewModel.FComment,
                         ReceiptOperation, PhaseFieldRule.Named(ReceiptPhase, false), "Доходы", "Отправитель",
                         LabourField.FieldName, LabourField.FieldName + UnitSuffix })
                yield return new object[] { units, OperationPrefix + name };
        }
    }

    [Theory]
    [MemberData(nameof(ReceiptEditableFields))]
    public void Получение_Ins_сохраняет_редактируемое_поле_предыдущего_объекта(bool unitInput, string key)
        => UiThread.Run(() =>
        {
            using var settings = new ReceiptInputSettings(unitInput);
            PrepareReceiptFields();
            var vm = NewReceiptForFields();
            var view = new ManualExchangeView { DataContext = vm };
            var window = ReceiptWindow(view);
            try
            {
                var field = ReceiptField(vm, key);
                Assert.False(field.IsReadOnly);
                if (field.IsLabour) vm.Labour.SetTool(Add("Орудие проверки", 1), "Орудие проверки");
                var grid = (DataGrid)view.FindName(key.StartsWith(OperationPrefix) ? "GiveOpGrid" : "GiveGrid");
                var expected = EditReceiptField(grid, field, key, second: false);
                // Ins приходит, пока редактор ещё открыт: намеренно не вызываем CommitEdit/UpdateSource.
                InsertReceipt(view, window);
                Assert.Equal(2, vm.RecordCount);
                Assert.Equal(1, vm.CurrentIndex);
                Assert.Equal(expected, ReceiptFieldValue(field, key));
                if (field.IsLabour) Assert.Equal("Орудие проверки", field.LabourToolName);

                if (!key.StartsWith(OperationPrefix))
                {
                    var next = ReceiptField(vm, key);
                    Assert.NotSame(field, next);
                    var second = EditReceiptField(grid, next, key, second: true);
                    NavigateReceipt(view, vm, first: true);
                    Assert.Equal(0, vm.CurrentIndex);
                    Assert.Same(field, ReceiptField(vm, key));
                    Assert.Equal(expected, ReceiptFieldValue(ReceiptField(vm, key), key));
                    NavigateReceipt(view, vm, first: false);
                    Assert.Equal(second, ReceiptFieldValue(ReceiptField(vm, key), key));
                }
                else
                {
                    NavigateReceipt(view, vm, first: true);
                    Assert.Same(field, ReceiptField(vm, key));
                    Assert.Equal(expected, ReceiptFieldValue(field, key));
                }
            }
            finally { window.Close(); }
        });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Получение_проверки_Ins_охватывают_все_доступные_поля(bool unitInput)
        => UiThread.Run(() =>
        {
            using var settings = new ReceiptInputSettings(unitInput);
            PrepareReceiptFields();
            var vm = NewReceiptForFields();
            var covered = ReceiptEditableFields().Where(c => (bool)c[0] == unitInput).Select(c => (string)c[1]).ToHashSet();
            foreach (var field in vm.ShownGiveFields.Where(f => !f.IsReadOnly))
            {
                Assert.Contains(field.Name, covered);
                if (field.HasTimeUnits) Assert.Contains(field.Name + UnitSuffix, covered);
            }
            foreach (var field in vm.GiveOpFields.Where(f => !f.IsReadOnly))
            {
                Assert.Contains(OperationPrefix + field.Name, covered);
                if (field.HasTimeUnits) Assert.Contains(OperationPrefix + field.Name + UnitSuffix, covered);
            }
        });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Получение_Ins_не_перезаписывает_эталон_при_выборе_известного_названия(bool unitInput)
        => UiThread.Run(() =>
        {
            using var settings = new ReceiptInputSettings(unitInput);
            PrepareReceiptFields();
            _db.Repo.InsertReturningId("Справочник объектов", new Dictionary<string, object?>
                { ["Название"] = "Известный предмет", [ReceiptProperty] = "Эталонный сорт" });
            var vm = NewReceiptForFields();
            var view = new ManualExchangeView { DataContext = vm };
            var window = ReceiptWindow(view);
            try
            {
                var grid = (DataGrid)view.FindName("GiveGrid");
                var property = ReceiptField(vm, ReceiptProperty);
                EditReceiptField(grid, property, ReceiptProperty, false, "Вписанный сорт");
                EditReceiptField(grid, ReceiptField(vm, "Название"), "Название", false, "Известный предмет");
                InsertReceipt(view, window);
                NavigateReceipt(view, vm, first: true);
                Assert.Equal("Известный предмет", ReceiptField(vm, "Название").Value);
                Assert.True(property.IsReadOnly);
                Assert.Equal("Эталонный сорт", property.Value);
            }
            finally { window.Close(); }
        });

    [Theory]
    [InlineData(false, "Название")]
    [InlineData(true, "Название")]
    [InlineData(false, ObjectStorage.DefaultColumn)]
    [InlineData(true, ObjectStorage.DefaultColumn)]
    [InlineData(false, ReceiptProperty)]
    [InlineData(true, ReceiptProperty)]
    public void Получение_Ins_сохраняет_ввод_в_словаре_без_редактирования_строки(bool unitInput, string key)
        => UiThread.Run(() =>
        {
            using var settings = new ReceiptInputSettings(unitInput);
            PrepareReceiptFields();
            var vm = NewReceiptForFields();
            var view = new ManualExchangeView { DataContext = vm };
            var window = ReceiptWindow(view);
            try
            {
                var field = ReceiptField(vm, key);
                var grid = (DataGrid)view.FindName("GiveGrid");
                var expected = EditReceiptField(grid, field, key, false, inline: true);
                InsertReceipt(view, window);
                Assert.Equal(2, vm.RecordCount);
                Assert.Equal(expected, field.Value);
                NavigateReceipt(view, vm, first: true);
                Assert.Equal(expected, ReceiptField(vm, key).Value);
            }
            finally { window.Close(); }
        });

    private void PrepareReceiptFields()
    {
        _db.Repo.AddTextColumn(new ReferenceTableOptions
            { TableName = "Справочник объектов", IdColumn = "ID", UniqueColumn = ReceiptProperty }, ReceiptProperty);
        _db.Repo.InsertReturningId("Поля операции", new Dictionary<string, object?>
            { ["Название поля"] = ReceiptOperation, ["Порядок"] = 100 });
        _db.Repo.EnsureFieldDictionary(ReceiptOperation);
        _db.Repo.InsertReturningId("Поля фазы", new Dictionary<string, object?>
            { ["Название поля"] = ReceiptPhase, ["Расходы"] = false, ["Порядок"] = 100 });
        _db.Repo.EnsureFieldDictionary(ReceiptPhase);
        _db.Repo.AddCurrencyToDictionary("Евро");
    }

    [Theory]
    [InlineData(Key.Insert, ModifierKeys.None, false, true)]
    [InlineData(Key.Insert, ModifierKeys.Control, false, false)]
    [InlineData(Key.Insert, ModifierKeys.Shift, false, false)]
    [InlineData(Key.Insert, ModifierKeys.Alt, false, false)]
    [InlineData(Key.Insert, ModifierKeys.Windows, false, false)]
    [InlineData(Key.Insert, ModifierKeys.None, true, false)]
    [InlineData(Key.Delete, ModifierKeys.None, false, false)]
    public void Получение_Ins_учитывает_модификаторы_и_автоповтор(Key key, ModifierKeys modifiers, bool repeat, bool adds)
        => UiThread.Run(() =>
        {
            var vm = NewReceiptForFields();
            var view = new ManualExchangeView { DataContext = vm };
            var window = ReceiptWindow(view);
            try
            {
                Assert.Equal(adds, view.TryAddRecord(key, modifiers, repeat));
                UiThread.DoEvents();
                Assert.Equal(adds ? 2 : 1, vm.RecordCount);
                Assert.Equal("Первый новый предмет", vm.GiveRows[0].Fields.Single(f => f.Name == "Название").Value);
            }
            finally { window.Close(); }
        });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Шаблон_получения_Ins_сохраняет_поля_всех_объектов_в_базе(bool unitInput)
        => UiThread.Run(() =>
        {
            using var settings = new ReceiptInputSettings(unitInput);
            PrepareReceiptFields();
            var party = _db.AddSubject("Отправитель проверки");
            Ref("Исходный образец");
            Template("Проверка всех полей получения", () => _db.Repo.ReceiveObjects(_db.Me, party,
                new[] { new PlannedExchangeItem("Исходный образец", Measures.Qty.Code, 1m) }, Side(Moment(3))));
            using var host = new MainHost(_db);
            var names = Enumerable.Range(0, 50).Select(i => $"Предмет проверки {i}").ToArray();
            Assert.True(Repeat(host, "Проверка всех полей получения", content =>
            {
                var vm = Assert.IsType<ManualExchangeViewModel>(content);
                vm.IsFormMode = true;
                var view = new ManualExchangeView { DataContext = vm };
                var window = ReceiptWindow(view);
                try
                {
                    var grid = (DataGrid)view.FindName("GiveGrid");
                    var numberName = unitInput ? "Число" : Measures.Qty.Field;
                    var keys = new[] { ObjectStorage.DefaultColumn, ReceiptProperty, numberName, "Цена" };
                    for (var i = 0; i < names.Length; i++)
                    {
                        if (i > 0) InsertReceipt(view, window);
                        var nameField = ReceiptField(vm, "Название");
                        EditReceiptField(grid, nameField, "Название", false, names[i]);
                        // Привязку обязан сохранить обработчик приложения, а не тест.
                        Assert.True(grid.CommitEdit(DataGridEditingUnit.Row, true));
                        Assert.Equal(names[i], nameField.Value);
                        if (unitInput)
                        {
                            var unit = vm.ShownGiveFields.Single(f => f.IsUnitPicker);
                            grid.ScrollIntoView(unit, grid.Columns[1]); UiThread.DoEvents();
                            var combo = UiThread.Find<ComboBox>(grid).Single(c => c.IsVisible && ReferenceEquals(c.DataContext, unit));
                            var selected = unit.UnitItems!.First(u => u.Unit?.Name == "штуки");
                            combo.SelectedItem = selected;
                            Assert.Equal(selected.Unit!.Id, unit.SelectedUnit!.Unit!.Id);
                        }
                        var values = new Dictionary<string, string>
                        {
                            [ObjectStorage.DefaultColumn] = $"Место проверки {i}", [ReceiptProperty] = $"Сорт проверки {i}",
                            [numberName] = (i + 2).ToString(), ["Цена"] = (i + 10).ToString()
                        };
                        // В каждой строке перед Ins остаётся другой незакрытый редактор.
                        var last = keys[i % keys.Length];
                        foreach (var key in keys.Where(k => k != last).Append(last))
                            EditReceiptField(grid, ReceiptField(vm, key), key, false, values[key]);
                    }
                    Assert.Equal(names.Length, vm.RecordCount);
                    Assert.Equal(names, vm.GiveRows.Select(row => row.Fields.Single(f => f.Name == "Название").Value));
                    vm.Next = ReceiveNext.Receive;
                    var before = _db.Repo.LastBlockId();
                    ((Button)view.FindName("OkButton")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    var written = _db.Repo.LastBlockId() > before;
                    Assert.True(written, string.Join(" | ", host.Dialog.Messages) + "\n" + string.Join("\n",
                        vm.GiveRows.Select((row, n) => $"{n + 1}: " + string.Join("; ", row.Fields.Select(f =>
                            $"{f.Name}={f.Value}{(f.IsUnitPicker ? " [" + f.SelectedUnit?.Unit?.Name + "]" : "")}{(f.Invalid ? " !" : "")}")))));
                    return written;
                }
                finally { window.Close(); }
            }), string.Join(" | ", host.Dialog.Messages));

            var prices = _db.Repo.GetCatalogPrices();
            for (var i = 0; i < names.Length; i++)
            {
                Assert.True(Live(names[i]).Count == 1, names[i] + "; живые: " + string.Join(", ", _db.Repo.GetObjectsInfo(_db.LiveObjectIds()).Select(o => o.Name)));
                Assert.Equal(i + 2, Assert.Single(Live(names[i])).Amounts.Qty);
                var values = _db.Repo.Query("SELECT [Объекты].[Место хранения], [Справочник объектов].[" + ReceiptProperty + "] "
                    + "FROM [Объекты] INNER JOIN [Справочник объектов] ON [Объекты].[Объект] = [Справочник объектов].[ID] "
                    + "WHERE [Справочник объектов].[Название] = ? AND [Объекты].[Дата выбытия] IS NULL", new object?[] { names[i] });
                var row = Assert.Single(values.Rows.Cast<System.Data.DataRow>());
                Assert.Equal($"Место проверки {i}", row[0].ToString());
                Assert.Equal($"Сорт проверки {i}", row[1].ToString());
                Assert.Equal(i + 10m, prices[names[i]]);
            }
        });

    private ManualExchangeViewModel NewReceiptForFields()
    {
        var party = _db.AddSubject("Отправитель проверки");
        _db.AddSubject("Другой отправитель");
        var vm = new ManualExchangeViewModel(_db.Repo, new MainHost.StateStub { CurrentSubjectId = _db.Me },
            new MainHost.DialogStub(), new MainHost.ShellStub(), party, "Отправитель проверки", receive: true)
            { ReceiveMenu = true, IsFormMode = true };
        vm.GiveFields.Single(f => f.Name == "Название").Value = "Первый новый предмет";
        if (NumberUnitPreview.Enabled)
        {
            var unit = vm.ShownGiveFields.Single(f => f.IsUnitPicker);
            unit.SelectedUnit = unit.UnitItems!.First(u => u.Unit?.Name == "штуки");
        }
        return vm;
    }

    private static FieldEntry ReceiptField(ManualExchangeViewModel vm, string key)
    {
        var operation = key.StartsWith(OperationPrefix);
        var name = operation ? key[OperationPrefix.Length..] : key;
        if (name.EndsWith(UnitSuffix)) name = name[..^UnitSuffix.Length];
        return (operation ? vm.GiveOpFields : vm.ShownGiveFields).Single(f => f.Name == name);
    }

    private static string ReceiptFieldValue(FieldEntry field, string key)
        => key.EndsWith(UnitSuffix) ? field.TimeUnit!.Id.ToString(CultureInfo.InvariantCulture)
            : field.IsTrait ? System.Convert.ToString(field.IconValue, CultureInfo.InvariantCulture)!
            : field.IsUnitPicker ? field.SelectedUnit!.Unit!.Id.ToString(CultureInfo.InvariantCulture)
            : field.Value;

    private static string EditReceiptField(DataGrid grid, FieldEntry field, string key, bool second, string? textValue = null, bool inline = false)
    {
        grid.CommitEdit(DataGridEditingUnit.Row, true);
        grid.ScrollIntoView(field, grid.Columns[1]);
        grid.CurrentCell = new DataGridCellInfo(field, grid.Columns[1]);
        UiThread.DoEvents();
        Assert.Contains(field, grid.Items.Cast<FieldEntry>());
        if (field.IsTrait || field.IsUnitPicker || key.EndsWith(UnitSuffix))
        {
            var combo = UiThread.Find<ComboBox>(grid).Single(c => c.IsVisible && ReferenceEquals(c.DataContext, field));
            if (field.IsTrait)
            {
                var expected = field.Name == ObjectTraits.Format ? (second ? Measures.Length.Format : Measures.Mass.Format)
                    : field.Name == ObjectTraits.Structure ? (second ? 2 : 1) : (second ? 1 : 2);
                combo.SelectedValue = expected;
                Assert.Equal(expected, System.Convert.ToInt32(field.IconValue));
            }
            else if (field.IsUnitPicker)
            {
                var selected = field.UnitItems!.First(u => u.Unit is not null && u.Measure == Measures.Mass && u.Unit.IsBase != second);
                combo.SelectedItem = selected;
                Assert.Equal(selected.Unit!.Id, field.SelectedUnit!.Unit!.Id);
            }
            else
            {
                var selected = field.TimeUnits!.First(u => key.StartsWith(OperationPrefix)
                    ? second ? u.IsBase : !u.IsBase
                    : u.Currency == (second ? "Рубли" : "Евро") && u.IsBase);
                combo.SelectedItem = selected;
                Assert.Equal(selected, field.TimeUnit);
            }
            UiThread.DoEvents();
            return ReceiptFieldValue(field, key);
        }

        // Отдельный сценарий проверяет словарь прямо в шаблоне показа, без BeginEdit.
        if (!inline) Assert.True(grid.BeginEdit(), field.Name);
        UiThread.DoEvents();
        var numeric = field.IsNumeric || field.IsUnitNumber || field.IsLabour || Measures.All.Any(m => m.Field == field.Name);
        var number = field.IsUnitNumber || field.Name == Measures.Qty.Field ? second ? "9" : "7"
            : (second ? 9.75m : 7.25m).ToString(CultureInfo.CurrentCulture);
        var value = textValue ?? (field.IsDate ? Moment(-60).ToString(ManualExchangeViewModel.DateFormat)
            : key.EndsWith("Отправитель") ? "Другой отправитель"
            : numeric ? number : second ? "Второе значение" : "Первое значение");
        var quick = UiThread.Find<ComboBox>(grid).SingleOrDefault(c => c.IsVisible && c.IsEditable && ReferenceEquals(c.DataContext, field));
        if (quick is not null)
        {
            var text = (TextBox)quick.Template.FindName("PART_EditableTextBox", quick);
            text.Focus(); text.Text = value;
        }
        else
        {
            var text = UiThread.Find<TextBox>(grid).Single(t => t.IsVisible && ReferenceEquals(t.DataContext, field)
                && t.GetBindingExpression(TextBox.TextProperty)?.ParentBinding.Path.Path is "Value" or "DisplayValue" or "TimeValue");
            text.Focus(); text.Text = value;
        }
        return value;
    }

    private static void NavigateReceipt(ManualExchangeView view, ManualExchangeViewModel vm, bool first)
    {
        var command = first ? vm.FirstRecordCommand : vm.LastRecordCommand;
        var button = UiThread.Find<Button>(view).Single(b => ReferenceEquals(b.Command, command));
        var peer = new System.Windows.Automation.Peers.ButtonAutomationPeer(button);
        ((System.Windows.Automation.Provider.IInvokeProvider)peer.GetPattern(
            System.Windows.Automation.Peers.PatternInterface.Invoke)).Invoke();
        UiThread.DoEvents();
    }

    private sealed class ReceiptInputSettings : IDisposable
    {
        private readonly bool _units = NumberUnitPreview.Enabled;
        private readonly bool _volume = UserSettings.Current.ShowVolume;
        private readonly bool _length = UserSettings.Current.ShowLength;
        private readonly bool _area = UserSettings.Current.ShowArea;
        private readonly bool _work = UserSettings.Current.ShowWorkTime;
        private readonly string _currency = UserSettings.Current.MainCurrency;
        public ReceiptInputSettings(bool units)
        {
            NumberUnitPreview.Enabled = units;
            UserSettings.Current.ShowVolume = UserSettings.Current.ShowLength = UserSettings.Current.ShowArea = true;
            UserSettings.Current.ShowWorkTime = true;
            UserSettings.Current.MainCurrency = "Рубли";
        }
        public void Dispose()
        {
            NumberUnitPreview.Enabled = _units;
            UserSettings.Current.ShowVolume = _volume; UserSettings.Current.ShowLength = _length;
            UserSettings.Current.ShowArea = _area; UserSettings.Current.ShowWorkTime = _work;
            UserSettings.Current.MainCurrency = _currency;
        }
    }
}
