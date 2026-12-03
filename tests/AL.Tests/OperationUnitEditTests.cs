using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using AL.Data;
using AL.Services;
using AL.ViewModels;
using AL.Views;
using Xunit;

namespace AL.Tests;

/// <summary>ТЕСТ 517: переход из формы в таблицу и смена единицы сразу после правки числа.</summary>
[Collection("Настройки программы")]
public sealed class OperationUnitEditTests
{
    [Theory]
    [InlineData("Собрать", 3)]
    [InlineData("Собрать", 4)]
    [InlineData("Разрезать", 4)]
    [InlineData("Разделить", 4)]
    [InlineData("Изменить", 4)]
    [InlineData("Сплавить", 4)]
    [InlineData("Разобрать", 4)]
    [InlineData("Разложить", 4)]
    [InlineData("Обменять", 4)]
    [InlineData("Обменять (получаемое)", 4)]
    [InlineData("Передать", 4)]
    [InlineData("Одолжить", 4)]
    [InlineData("Удалить", 4)]
    [InlineData("Актуализировать расход", -4)]
    [InlineData("Выполнить работу", 4)]
    public void Тест517_Выбор_единицы_фиксирует_число_до_пересчёта(string operation, int original)
    {
        using var db = new TestBase();
        var settings = UserSettings.Current;
        var wasNumberUnit = settings.NumberUnitMode;
        var modeKey = operation switch
        {
            "Собрать" or "Сплавить" => "op:merge:before",
            "Разрезать" or "Разделить" => "op:split:parts",
            "Разобрать" => "op:disassemble:rows",
            "Разложить" => "op:decompose:parts",
            "Обменять" or "Передать" or "Одолжить" => "op:exchange:before",
            "Обменять (получаемое)" => "op:exchange:after",
            "Удалить" => "op:delete:before",
            "Актуализировать расход" => "op:actualize-delete",
            "Выполнить работу" => "op:dowork:rows",
            _ => "op:modify:rows"
        };
        var wasFormMode = settings.GetFormMode(modeKey,
            fallback: operation is "Собрать" or "Сплавить" or "Обменять" or "Обменять (получаемое)" or "Передать" or "Одолжить" or "Удалить");
        settings.NumberUnitMode = true;
        try
        {
            var time = DateTime.Today.AddDays(-1);
            var byCount = operation is "Разделить" or "Разобрать";
            if (byCount)
                db.Repo.AddMeasureUnit(Measures.Qty, "", "пара", 2);

            var sourceId = byCount
                ? Add("Стол", operation == "Разделить" ? original * 2 : original, null)
                : Add("Песок", null, operation == "Разрезать" ? original * 2 : Math.Abs(original));
            UiThread.Run(() =>
            {
                var state = new MainHost.StateStub { CurrentSubjectId = db.Me };
                var dialog = new MainHost.DialogStub();
                var shell = new MainHost.ShellStub();
                UserControl view;
                object row;
                FieldEntry number;
                FieldEntry unit;
                string gridName;
                switch (operation)
                {
                    case "Собрать":
                    case "Сплавить":
                        var mix = operation == "Сплавить";
                        var second = mix ? Add("Глина", null, 2) : Add("Стол", 1, null);
                        var merge = new MergeOperationViewModel(db.Repo, state, dialog, shell, new[] { second, sourceId }, mix);
                        Assert.True(merge.Load(), string.Join(Environment.NewLine, dialog.Messages));
                        var source = merge.BeforeRows.Single(item => item.ObjectId == sourceId);
                        view = new MergeOperationView { DataContext = merge };
                        (row, number, unit, gridName) = (source, source.UnitNumberField!, source.UnitField!, "Before");
                        break;
                    case "Разрезать":
                    case "Разделить":
                        var split = new SplitOperationViewModel(db.Repo, state, dialog, shell, sourceId, operation == "Разделить");
                        Assert.True(split.Load(), string.Join(Environment.NewLine, dialog.Messages));
                        var part = split.Parts.First();
                        view = new SplitOperationView { DataContext = split };
                        (row, number, unit, gridName) = (part, part.UnitNumberField!, part.UnitField!, "Parts");
                        break;
                    case "Разобрать":
                        var assembly = Combine("Узел", false, Add("Гайка", 1, null));
                        var root = db.Repo.GetComposition(assembly, 10)!;
                        var child = root.Children.Select((item, index) => (item, index)).Single(x => x.item.Name == "Стол");
                        var disassemble = new DisassembleOperationViewModel(db.Repo, dialog, shell, root,
                            new[] { (new ComplectRow(child.item), (IReadOnlyList<int>)new[] { child.index }) });
                        Assert.True(disassemble.Load(), string.Join(Environment.NewLine, dialog.Messages));
                        var extracted = disassemble.AfterRows.Single(item => item.Name == "Стол");
                        view = new ModifyOperationView { DataContext = disassemble };
                        (row, number, unit, gridName) = (extracted, extracted.UnitNumberField!, extracted.UnitField!, "After");
                        break;
                    case "Разложить":
                        var alloy = Combine("Смесь", true, Add("Глина", null, 2));
                        var substances = db.Repo.GetMaterialComposition(alloy).Parts.OrderByDescending(p => p.Mass)
                            .Select(p => new DecomposePartInput(p.ObjectRef, p.Name, p.Mass, null, Chosen: true,
                                Quantity: p.Quantity, SourceId: p.SourceId)).ToList();
                        var decompose = new DecomposeOperationViewModel(db.Repo, state, dialog, shell, alloy, substances);
                        Assert.True(decompose.Load(), string.Join(Environment.NewLine, dialog.Messages));
                        // У двух переименованных веществ первая масса правится, вторая считается как остаток.
                        var substance = decompose.Parts[0];
                        substance.NameField.Value = "Фракция А";
                        decompose.Parts[1].NameField.Value = "Фракция Б";
                        view = new DecomposeOperationView { DataContext = decompose };
                        (row, number, unit, gridName) = (substance, substance.UnitNumberField!, substance.UnitField!, "Parts");
                        break;
                    case "Обменять":
                    case "Обменять (получаемое)":
                    case "Передать":
                    case "Одолжить":
                        var counterparty = db.AddSubject("Павел", own: true);
                        var takes = operation == "Обменять (получаемое)";
                        var exchange = operation == "Одолжить"
                            ? new LendOperationViewModel(db.Repo, dialog, shell, db.Me, "Я сам", counterparty, "Павел", new[] { sourceId })
                            : new ExchangeOperationViewModel(db.Repo, dialog, shell, db.Me, "Я сам", counterparty, "Павел",
                                new[] { sourceId }, takes ? new[] { Add("Глина", null, original, counterparty) } : Array.Empty<int>(),
                                operationNumber: operation == "Передать" ? 11 : 12);
                        Assert.True(exchange.Load(), string.Join(Environment.NewLine, dialog.Messages));
                        var exchanged = (takes ? exchange.AfterRows : exchange.BeforeRows).Single();
                        view = new ExchangeOperationView { DataContext = exchange };
                        (row, number, unit, gridName) = (exchanged, exchanged.UnitNumberField!, exchanged.UnitField!, takes ? "After" : "Before");
                        break;
                    case "Удалить":
                        var delete = new DeleteOperationViewModel(db.Repo, state, dialog, shell, new[] { sourceId });
                        Assert.True(delete.Load(), string.Join(Environment.NewLine, dialog.Messages));
                        var deleted = delete.BeforeRows.Single();
                        view = new DeleteOperationView { DataContext = delete };
                        (row, number, unit, gridName) = (deleted, deleted.UnitNumberField!, deleted.UnitField!, "Before");
                        break;
                    case "Актуализировать расход":
                        db.Repo.RegisterPlannedDeparture(db.Me, "Песок", Measures.Mass.Code, -original, DateTime.Today.AddDays(5), null);
                        var planId = db.Repo.GetObjectsInfo(db.LiveObjectIds()).Single(item => item.Name == "Песок" && item.Planned).Id;
                        var actualize = Assert.IsType<ActualizeDeleteViewModel>(ActualizeDeleteViewModel.TryCreate(db.Repo, dialog, shell, planId));
                        var plan = actualize.PlanRow;
                        view = new ActualizeDeleteView { DataContext = actualize };
                        (row, number, unit, gridName) = (plan, plan.UnitNumberField!, plan.UnitField!, "Before");
                        break;
                    case "Выполнить работу":
                        var tool = new WorkTool(Add("Молоток", 1, null), "Молоток", false, null, null, null, false);
                        var work = new DoWorkOperationViewModel(db.Repo, dialog, shell, db.Me,
                            new[] { tool }, new[] { sourceId }, Array.Empty<WorkPaymentDraft>());
                        Assert.True(work.Load(), string.Join(Environment.NewLine, dialog.Messages));
                        var target = work.BeforeRows.Single(item => item.Name == "Песок");
                        view = new DoWorkOperationView { DataContext = work };
                        (row, number, unit, gridName) = (target, target.UnitNumberField!, target.UnitField!, "Before");
                        break;
                    default:
                        var modify = new ModifyOperationViewModel(db.Repo, state, dialog, shell, new[] { sourceId });
                        Assert.True(modify.Load(), string.Join(Environment.NewLine, dialog.Messages));
                        var before = modify.BeforeRows.Single();
                        view = new ModifyOperationView { DataContext = modify };
                        (row, number, unit, gridName) = (before, before.UnitNumberField!, before.UnitField!, "Before");
                        break;
                }

                Check(view, row, number, unit, gridName, original, byCount, readOnly: operation == "Выполнить работу");
            });

            int Add(string name, int? count, double? weight, int? owner = null)
            {
                var nameId = db.Repo.InsertReturningId("Справочник объектов",
                    new Dictionary<string, object?> { ["Название"] = name });
                db.Repo.AddObjectsWithMerge(owner ?? db.Me, null, time,
                    new[] { new ObjectAddData(nameId, time, count, weight, null) },
                    Array.Empty<PhaseValueData>(), Array.Empty<PhaseValueData>());
                return db.Repo.GetObjectsInfo(db.LiveObjectIds()).Single(item => item.Name.Trim() == name).Id;
            }

            int Combine(string name, bool mix, int second)
            {
                var moment = time.AddMinutes(1);
                db.Repo.MergeObjectParts(new[] { sourceId, second }.Select(id => new MergePartInput(id, true, null, null, null)).ToList(),
                    moment, moment, name, new Dictionary<string, object?>(), null,
                    Array.Empty<PhaseValueData>(), Array.Empty<PhaseValueData>(), Array.Empty<PhaseValueData>(),
                    mix: mix, newSum: null, newQty: mix ? 0 : 1, newMass: mix ? original + 2d : null);
                return db.Repo.GetObjectsInfo(db.LiveObjectIds()).Single(item => item.Name == name).Id;
            }
        }
        finally
        {
            settings.NumberUnitMode = wasNumberUnit;
            settings.SetFormMode(modeKey, wasFormMode);
        }
    }

    [Theory]
    [InlineData("Собрать", "Before", "op:merge:before")]
    [InlineData("Сплавить", "Before", "op:merge:before")]
    [InlineData("Разрезать", "Parts", "op:split:parts")]
    [InlineData("Разделить", "Parts", "op:split:parts")]
    [InlineData("Разобрать", "After", "op:disassemble:rows")]
    [InlineData("Разложить", "Parts", "op:decompose:parts")]
    [InlineData("Изменить", "Before", "op:modify:rows")]
    [InlineData("Обменять", "Before", "op:exchange:before")]
    [InlineData("Обменять", "After", "op:exchange:after")]
    [InlineData("Передать", "Before", "op:exchange:before")]
    [InlineData("Одолжить", "Before", "op:exchange:before")]
    [InlineData("Удалить", "Before", "op:delete:before")]
    [InlineData("Выполнить работу", "Before", "op:dowork:rows")]
    [InlineData("Актуализировать", "Plan", "op:actualize")]
    [InlineData("Ручной ввод передачи", "Give", "op:exchange:manual")]
    public void Единицы_при_переходе_с_первого_и_второго_объекта_и_запоминание_режима(
        string operation, string side, string modeKey)
    {
        using var db = new TestBase();
        var settings = UserSettings.Current;
        var wasNumberUnit = settings.NumberUnitMode;
        var modes = settings.FormModeByReport;
        var hadMode = modes.TryGetValue(modeKey, out var wasMode);
        settings.NumberUnitMode = true;
        try
        {
            UiThread.Run(() =>
            {
                var state = new MainHost.StateStub { CurrentSubjectId = db.Me };
                var dialog = new MainHost.DialogStub();
                var shell = new MainHost.ShellStub();
                var time = DateTime.Today.AddDays(-1);
                var counterparty = db.AddSubject("Павел", own: true);
                var ids = new[] { "Песок", "Глина", "Гравий" }.Select(name => Add(name, db.Me)).ToArray();
                var received = operation == "Обменять"
                    ? new[] { "Мел", "Известь", "Цемент" }.Select(name => Add(name, counterparty)).ToArray()
                    : Array.Empty<int>();
                var count = operation == "Разделить" ? Add("Гайка", db.Me, byCount: true) : 0;
                var tool = operation == "Выполнить работу"
                    ? new[] { new WorkTool(Add("Молоток", db.Me, byCount: true), "Молоток", false, null, null, null, false) }
                    : Array.Empty<WorkTool>();
                var assembly = operation is "Разобрать" or "Разложить" ? Combine(operation == "Разложить") : 0;
                var planned = operation == "Актуализировать"
                    ? new[] { "План А", "План Б", "План В" }.Select(name => Add(name, db.Me, planned: true)).ToArray()
                    : Array.Empty<int>();

                UserSettings.Current.SetFormMode(modeKey, true);
                foreach (var from in new[] { 0, 1 })
                {
                    InWindow((view, grid, mode) =>
                    {
                        Assert.True(mode.IsForm);
                        Assert.False(grid.IsVisible);
                        var first = Navigation("First");
                        if (first.IsEnabled)
                            first.Command.Execute(first.CommandParameter);
                        UiThread.DoEvents();
                        var form = Assert.Single(UiThread.Find<DataGrid>(view), item => item.IsVisible
                            && item.Items.Cast<object>().OfType<FieldEntry>().Any(f => f.IsUnitPicker));
                        var firstUnit = Assert.Single(form.Items.OfType<FieldEntry>(), field => field.IsUnitPicker);
                        if (from == 1)
                        {
                            var next = Navigation("Next");
                            Assert.True(next.IsEnabled);
                            next.Command.Execute(next.CommandParameter);
                            UiThread.DoEvents();
                        }

                        var currentUnit = Assert.Single(form.Items.OfType<FieldEntry>(), field => field.IsUnitPicker);
                        if (from == 1)
                            Assert.NotSame(firstUnit, currentUnit);
                        mode.IsForm = false;
                        UiThread.DoEvents();
                        Assert.True(grid.IsVisible);
                        AssertRequiredHeaders(grid, grid.Items[from]);
                        var units = grid.Items.Cast<IFieldRow>().Select(row =>
                            row.FieldForColumn("Ед.") ?? row.FieldForColumn("Единица измерения")).ToArray();
                        Assert.Equal(operation == "Выполнить работу" ? 4 : 3, units.Length);
                        Assert.Same(currentUnit, units[from]);
                        var expected = Enumerable.Repeat(operation == "Разделить" ? "штуки" : "килограмм", 3);
                        if (operation == "Выполнить работу")
                            expected = expected.Append("штуки");
                        Assert.Equal(expected.Order(), units.Select(unit => unit?.SelectedUnit?.Unit?.Name).Order());

                        Button Navigation(string prefix) => Assert.Single(UiThread.Find<Button>(view), button => button.IsVisible
                            && BindingOperations.GetBinding(button, Button.CommandProperty)?.Path.Path is { } path
                            && path.StartsWith(prefix, StringComparison.Ordinal) && path.EndsWith("Command", StringComparison.Ordinal));
                    });
                    InWindow((_, grid, mode) =>
                    {
                        Assert.False(mode.IsForm);
                        Assert.True(grid.IsVisible);
                        AssertRequiredHeaders(grid, grid.Items[0]);
                        mode.IsForm = true;
                        UiThread.DoEvents();
                    });
                }

                void InWindow(Action<UserControl, DataGrid, ViewModeBox> check)
                {
                    var view = CreateView();
                    var window = new Window { Content = view, Width = 1200, Height = 850, Left = -3000, ShowInTaskbar = false };
                    window.Show();
                    try
                    {
                        UiThread.DoEvents();
                        UiThread.Find<TabControl>(view).First().SelectedIndex = side is "After" or "Parts" ? 1 : 0;
                        UiThread.DoEvents();
                        var grid = side switch
                        {
                            "Give" => Assert.IsType<DataGrid>(view.FindName("GiveTable")),
                            "Plan" => Assert.Single(UiThread.Find<DataGrid>(view), item => FieldTable.GetFields(item) is not null),
                            _ => Assert.IsType<DataGrid>(view.FindName(side + "Grid"))
                        };
                        var mode = Assert.Single(UiThread.Find<ViewModeBox>(view), box => box.IsVisible);
                        check(view, grid, mode);
                    }
                    finally
                    {
                        window.Close();
                    }
                }

                UserControl CreateView()
                {
                    switch (operation)
                    {
                        case "Собрать":
                        case "Сплавить":
                            var merge = new MergeOperationViewModel(db.Repo, state, dialog, shell, ids, operation == "Сплавить");
                            Loaded(merge.Load());
                            return new MergeOperationView { DataContext = merge };
                        case "Разрезать":
                        case "Разделить":
                            var split = new SplitOperationViewModel(db.Repo, state, dialog, shell,
                                operation == "Разделить" ? count : ids[0], operation == "Разделить");
                            Loaded(split.Load());
                            split.AddPartCommand.Execute(null);
                            split.FirstPartCommand.Execute(null);
                            return new SplitOperationView { DataContext = split };
                        case "Изменить":
                            var modify = new ModifyOperationViewModel(db.Repo, state, dialog, shell, ids);
                            Loaded(modify.Load());
                            return new ModifyOperationView { DataContext = modify };
                        case "Разобрать":
                            var root = db.Repo.GetComposition(assembly, 10)!;
                            var disassemble = new DisassembleOperationViewModel(db.Repo, dialog, shell, root,
                                root.Children.Select((child, index) => (new ComplectRow(child), (IReadOnlyList<int>)new[] { index })).ToArray());
                            Loaded(disassemble.Load());
                            return new ModifyOperationView { DataContext = disassemble };
                        case "Разложить":
                            var parts = db.Repo.GetMaterialComposition(assembly).Parts.Select(part =>
                                new DecomposePartInput(part.ObjectRef, part.Name, part.Mass, null, Chosen: true,
                                    Quantity: part.Quantity, SourceId: part.SourceId)).ToArray();
                            var decompose = new DecomposeOperationViewModel(db.Repo, state, dialog, shell, assembly, parts);
                            Loaded(decompose.Load());
                            return new DecomposeOperationView { DataContext = decompose };
                        case "Актуализировать":
                            var actualize = new ActualizeOperationViewModel(db.Repo, state, dialog, shell, planned);
                            Loaded(actualize.Load());
                            return new ActualizeOperationView { DataContext = actualize };
                        case "Ручной ввод передачи":
                            var manual = new ManualExchangeViewModel(db.Repo, state, dialog, shell, counterparty, "Павел",
                                oneWay: true, samples: new[] { "Песок", "Глина", "Гравий" }
                                    .Select(name => new ManualExchangeViewModel.Sample(name, null, 12, null)).ToArray());
                            return new ManualExchangeView { DataContext = manual };
                        case "Удалить":
                            var delete = new DeleteOperationViewModel(db.Repo, state, dialog, shell, ids);
                            Loaded(delete.Load());
                            return new DeleteOperationView { DataContext = delete };
                        case "Выполнить работу":
                            var work = new DoWorkOperationViewModel(db.Repo, dialog, shell, db.Me, tool, ids,
                                Array.Empty<WorkPaymentDraft>());
                            Loaded(work.Load());
                            return new DoWorkOperationView { DataContext = work };
                        default:
                            var exchange = operation == "Одолжить"
                                ? new LendOperationViewModel(db.Repo, dialog, shell, db.Me, "Я сам", counterparty, "Павел", ids)
                                : new ExchangeOperationViewModel(db.Repo, dialog, shell, db.Me, "Я сам", counterparty,
                                    "Павел", ids, received, operationNumber: operation == "Передать" ? 11 : 12);
                            Loaded(exchange.Load());
                            return new ExchangeOperationView { DataContext = exchange };
                    }
                }

                void Loaded(bool ok) => Assert.True(ok, string.Join(Environment.NewLine, dialog.Messages));

                int Add(string name, int owner, bool byCount = false, bool planned = false)
                {
                    var nameId = db.Repo.InsertReturningId("Справочник объектов",
                        new Dictionary<string, object?> { ["Название"] = name });
                    db.Repo.AddObjectsWithMerge(owner, null, time,
                        new[] { new ObjectAddData(nameId, planned ? DateTime.Today.AddDays(5) : time,
                            byCount ? 12 : null, byCount ? null : 12, null) },
                        Array.Empty<PhaseValueData>(), Array.Empty<PhaseValueData>());
                    return db.Repo.GetObjectsInfo(db.LiveObjectIds()).Single(item => item.Name.Trim() == name).Id;
                }

                int Combine(bool mix)
                {
                    var moment = time.AddMinutes(1);
                    db.Repo.MergeObjectParts(ids.Select(id => new MergePartInput(id, true, null, null, null)).ToArray(),
                        moment, moment, "Составной объект", new Dictionary<string, object?>(), null,
                        Array.Empty<PhaseValueData>(), Array.Empty<PhaseValueData>(), Array.Empty<PhaseValueData>(),
                        mix: mix, newSum: null, newQty: mix ? 0 : 1, newMass: mix ? 36d : null);
                    return db.Repo.GetObjectsInfo(db.LiveObjectIds()).Single(item => item.Name == "Составной объект").Id;
                }
            });
        }
        finally
        {
            settings.NumberUnitMode = wasNumberUnit;
            if (hadMode)
                modes[modeKey] = wasMode;
            else
                modes.Remove(modeKey);
        }
    }

    private static void AssertRequiredHeaders(DataGrid grid, object row)
    {
        foreach (var names in new[] { new[] { "Число" }, new[] { "Ед. измерения", "Единица измерения", "Ед." } })
        {
            var column = Assert.Single(grid.Columns, c => names.Contains(Lang.Ru(c.Header as string)));
            grid.ScrollIntoView(row, column);
            grid.UpdateLayout();
            UiThread.DoEvents();
            var header = Assert.Single(UiThread.Find<DataGridColumnHeader>(grid), h => h.Column == column);
            var caption = Assert.IsType<string>(column.Header);
            Assert.Contains(caption + " *", UiThread.Find<TextBlock>(header).Select(t => t.Text));
            Assert.DoesNotContain("*", caption);
        }
    }

    private static void Check(UserControl view, object row, FieldEntry number, FieldEntry unit, string gridName,
        int original, bool byCount, bool readOnly)
    {
        var window = new Window { Content = view, Width = 1200, Height = 850, Left = -3000, ShowInTaskbar = false };
        window.Show();
        try
        {
            UiThread.DoEvents();
            var grid = Assert.IsType<DataGrid>(view.FindName(gridName + "Grid"));
            if (gridName == "After" || view is DecomposeOperationView)
            {
                UiThread.Find<TabControl>(view).First().SelectedIndex = 1;
                UiThread.DoEvents();
            }
            Assert.True(ViewModeBox.SwitchIn(view, 1));
            UiThread.DoEvents();
            var form = view.FindName(gridName + "FormGrid") as DataGrid
                ?? Assert.Single(UiThread.Find<DataGrid>(view), item => item.IsVisible
                    && BindingOperations.GetBinding(item, ItemsControl.ItemsSourceProperty)?.Path.Path == "BeforeCurrent.FormFields");
            Assert.True(form.IsVisible);
            Assert.False(grid.IsVisible);

            Assert.True(ViewModeBox.SwitchIn(view, 0));
            UiThread.DoEvents();
            Assert.False(form.IsVisible);
            Assert.True(grid.IsVisible);

            AssertRequiredHeaders(grid, row);

            var column = Assert.Single(grid.Columns.OfType<DataGridTextColumn>(),
                column => ((Binding?)column.Binding)?.Path.Path == "UnitNumberField.DisplayValue");
            grid.ScrollIntoView(row, column);
            grid.UpdateLayout();
            grid.CurrentCell = new DataGridCellInfo(row, column);
            Assert.Equal(byCount ? "штуки" : "килограмм", unit.SelectedUnit!.Unit!.Name);
            var initial = original.ToString(CultureInfo.CurrentCulture);
            if (readOnly)
            {
                Assert.True(number.IsReadOnly);
                Assert.False(grid.BeginEdit());
            }
            else
            {
                Assert.True(grid.BeginEdit());
                var editor = Assert.IsType<TextBox>(column.GetCellContent(row));
                Assert.Equal(initial, editor.Text);
                editor.Text = (byCount ? 1m : original < 0 ? -0.1m : 0.1m).ToString(CultureInfo.CurrentCulture);
                if (((Binding)column.Binding).UpdateSourceTrigger != UpdateSourceTrigger.PropertyChanged)
                    Assert.Equal(initial, number.Value);
            }

            var picker = Assert.Single(UiThread.Find<ComboBox>(grid),
                box => ReferenceEquals(box.DataContext, unit));
            var targetUnit = Assert.Single(unit.UnitItems!, choice => choice.Unit?.Name == (byCount ? "пара" : "грамм"));
            picker.SetCurrentValue(Selector.SelectedItemProperty, targetUnit);

            var expected = (readOnly ? original * 1000m : byCount ? 0.5m : original < 0 ? -100m : 100m)
                .ToString(CultureInfo.CurrentCulture);
            Assert.Same(targetUnit, unit.SelectedUnit);
            Assert.Equal(expected, number.DisplayValue);
            Assert.Equal(expected, Assert.IsType<TextBlock>(column.GetCellContent(row)).Text);
        }
        finally
        {
            window.Close();
        }
    }
}
