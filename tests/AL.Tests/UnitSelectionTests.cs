using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using AL.Data;
using AL.Services;
using AL.ViewModels;
using AL.Views;
using Microsoft.Extensions.Options;
using Xunit;

namespace AL.Tests;

[Collection("Настройки программы")]
public sealed class UnitSelectionTests
{
    private static void Click(FrameworkElement panel, string name)
        => ((Button)panel.FindName(name)).RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));

    [Theory]
    [InlineData(true, false)]
    [InlineData(true, true)]
    [InlineData(false, false)]
    [InlineData(false, true)]
    public void Разделение_сохраняет_доступные_единицы_и_выбор_после_справочника(bool byCount, bool accept)
        => UiThread.Run(() =>
        {
            using var db = new TestBase();
            var own = byCount ? Measures.Qty : Measures.Mass;
            var alternate = db.Repo.AddMeasureUnit(own, "", "упаковка", 2);
            var catalog = db.Repo.InsertReturningId("Справочник объектов", new Dictionary<string, object?> { ["Название"] = "Персик" });
            var moment = DateTime.Now.AddMinutes(-5);
            moment = moment.AddTicks(-(moment.Ticks % TimeSpan.TicksPerMinute));
            db.Repo.AddObjectsWithMerge(db.Me, null, moment,
                new[] { new ObjectAddData(catalog, moment, null, null, null, Values: Amounts.Single(own, 10m)) },
                Array.Empty<PhaseValueData>(), Array.Empty<PhaseValueData>());
            UnitShow.Init(db.Repo);
            var shell = new MainHost.ShellStub();
            var dialog = new MainHost.DialogStub();
            var vm = new SplitOperationViewModel(db.Repo, new MainHost.StateStub { CurrentSubjectId = db.Me },
                dialog, shell, db.LiveObjectIds().Max(), byCount: byCount) { UnitInput = true };
            Assert.True(vm.Load(), string.Join(" | ", dialog.Messages));
            // Последняя часть автоматически вычисляется, но её единицу менять можно.
            var row = vm.Parts.Last();
            var field = row.UnitField!;
            var original = field.SelectedUnit!.Unit!.Id;
            var originalAmount = row.FieldOf(own).Value;
            shell.Answer = content =>
            {
                var panel = Assert.IsType<MeasureUnitsPanel>(content);
                var grid = (DataGrid)panel.FindName("UnitsGrid");
                var choices = grid.Items.OfType<MeasureUnitsPanel.UnitRow>().ToList();
                Assert.Contains(choices, r => r.Unit.Id == original && r.IsAvailable);
                var other = choices.Single(r => r.Unit.Id == alternate);
                Assert.True(other.IsAvailable);
                grid.SelectedItem = other;
                Click(panel, accept ? "PickButton" : "BackButton");
                return accept;
            };
            UnitSelection.Open(field, db.Repo, shell, dialog);
            Assert.Equal(accept ? alternate : original, field.SelectedUnit!.Unit!.Id);
            Assert.Contains(field.SelectedUnit, field.UnitItems!);
            Assert.True(field.SelectedUnit.IsSelectable);
            Assert.Equal(originalAmount, row.FieldOf(own).Value);
            // Повторный вход не теряет ни список, ни текущую единицу.
            var selected = field.SelectedUnit.Unit.Id;
            UnitSelection.Refresh(field);
            Assert.Equal(selected, field.SelectedUnit!.Unit!.Id);
            Assert.Contains(field.SelectedUnit, field.UnitItems!);
        });

    [Fact]
    public void Новая_единица_из_окна_операции_попадает_в_список_и_меняет_формат()
        => UiThread.Run(() =>
        {
            using var db = new TestBase();
            UnitShow.Init(db.Repo);
            var shell = new MainHost.ShellStub();
            var dialog = new MainHost.DialogStub();
            var catalog = new ObjectsRefViewModel(Options.Create(db.DbOptions), db.Repo, dialog, shell);
            catalog.Load();
            var vm = new AddOperationViewModel(catalog, db.Repo,
                new MainHost.StateStub { CurrentSubjectId = db.Me }, dialog, shell) { UnitInput = true };
            var fields = vm.BuildOperationFieldsFor(null);
            fields.Single(f => f.Name == "Название").Value = "Верёвка";
            fields.Single(f => f.Name == "Число").Value = "3";
            var field = fields.Single(f => f.IsUnitPicker);
            shell.Answer = content =>
            {
                if (content is TabbedAddPanel add)
                {
                    var values = Assert.Single(add.Records).Fields;
                    values.Single(f => f.Name == "Единица измерения").Value = "моток";
                    values.Single(f => f.Name == "Соотношение").Value = "25";
                    Click(add, "OkButton");
                    return true;
                }
                var panel = Assert.IsType<MeasureUnitsPanel>(content);
                var tabs = (TabControl)panel.FindName("MeasureTabs");
                tabs.SelectedItem = tabs.Items.OfType<TabItem>().Single(t => Equals(t.Tag, Measures.Length));
                Click(panel, "AddButton");
                var grid = (DataGrid)panel.FindName("UnitsGrid");
                var row = Assert.IsType<MeasureUnitsPanel.UnitRow>(grid.SelectedItem);
                Assert.Equal("моток", row.Name);
                Assert.True(row.IsAvailable);
                Click(panel, "PickButton");
                return true;
            };
            UnitSelection.Open(field, db.Repo, shell, dialog);
            Assert.Equal("моток", field.SelectedUnit!.Unit!.Name);
            Assert.Equal(Measures.Length, field.SelectedUnit.Measure);
            Assert.Equal(25d, field.SelectedUnit.Unit.Ratio);
            Assert.Equal(Measures.Length.Format, ObjectTraitFields.Of(fields)!.Values.Format);
            Assert.Equal("3", fields.Single(f => f.Name == "Число").Value);
            Assert.Contains(field.SelectedUnit, field.UnitItems!);
            Assert.Equal(2, shell.Shown);
            Assert.Empty(dialog.Messages);
            Assert.Empty(db.LiveObjectIds()); // Открытие справочника не выполняет операцию.
        });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Ограничения_формата_и_валюты_и_возврат_без_выбора(bool money)
        => UiThread.Run(() =>
        {
            using var db = new TestBase();
            UnitShow.Init(db.Repo);
            var own = money ? Measures.Sum : Measures.Mass;
            var currency = money ? db.Repo.GetMeasureUnits().First(u => u.Measure.IsMoney).Currency : null;
            db.Repo.AddFieldDictionaryValue("Валюта", "Тестовая валюта");
            var field = new FieldEntry { Name = "Единица измерения", IconKind = UnitPicker.Kind };
            field.RebuildUnitItems = () =>
            {
                var choices = UnitPicker.Build(Measures.All, UnitShow.Units, currency ?? "");
                UnitPicker.Restrict(choices, own, currency);
                return choices;
            };
            field.UnitItems = UnitSelection.Refresh(field);
            field.SelectedUnit = field.UnitItems.First(i => i.IsSelectable && i.Unit is not null);
            var original = field.SelectedUnit.Unit!.Id;
            var shell = new MainHost.ShellStub();
            var dialog = new MainHost.DialogStub();
            shell.Answer = content =>
            {
                var panel = Assert.IsType<MeasureUnitsPanel>(content);
                var tabs = (TabControl)panel.FindName("MeasureTabs");
                tabs.SelectedItem = tabs.Items.OfType<TabItem>().Single(t => Equals(t.Tag, money ? Measures.Sum : Measures.Length));
                if (money)
                {
                    var currencies = (TabControl)panel.FindName("CurrencyTabs");
                    currencies.SelectedItem = currencies.Items.OfType<TabItem>().Single(t => Equals(t.Tag, "Тестовая валюта"));
                }
                var grid = (DataGrid)panel.FindName("UnitsGrid");
                Assert.All(grid.Items.OfType<MeasureUnitsPanel.UnitRow>(), r => Assert.False(r.IsAvailable));
                Assert.False(((Button)panel.FindName("PickButton")).IsEnabled);
                Click(panel, "PickButton"); // Даже прямой вызов не должен принять недоступную единицу.
                Assert.Null(panel.Chosen);
                Click(panel, "BackButton");
                return false;
            };
            UnitSelection.Open(field, db.Repo, shell, dialog);
            Assert.Equal(original, field.SelectedUnit!.Unit!.Id);
            Assert.Contains(field.SelectedUnit, field.UnitItems!);
        });

    [Fact]
    public void Выбор_через_справочник_пересчитывает_число_как_список()
        => UiThread.Run(() =>
        {
            using var db = new TestBase();
            var added = db.Repo.AddMeasureUnit(Measures.Length, "", "моток", 25);
            UnitShow.Init(db.Repo);
            var source = new FieldEntry { Name = Measures.Length.Field, Value = "50" };
            var set = new UnitFieldSet(new[] { source }, () => "Верёвка");
            var shell = new MainHost.ShellStub();
            shell.Answer = content =>
            {
                var panel = Assert.IsType<MeasureUnitsPanel>(content);
                var grid = (DataGrid)panel.FindName("UnitsGrid");
                grid.SelectedItem = grid.Items.OfType<MeasureUnitsPanel.UnitRow>().Single(r => r.Unit.Id == added);
                Assert.Null(panel.FindName("MakeCurrentButton"));
                Assert.Null(panel.Chosen);
                Click(panel, "PickButton");
                return true;
            };
            UnitSelection.Open(set.Unit, db.Repo, shell, new MainHost.DialogStub());
            Assert.Equal("2", set.Number.Value);
            Assert.Equal("50", source.Value);
        });

    [Fact]
    public void Кнопка_справочника_и_панель_без_выбора_умолчания()
        => UiThread.Run(() =>
        {
            using var db = new TestBase();
            UnitShow.Init(db.Repo);
            var panel = new MeasureUnitsPanel(db.Repo, new MainHost.ShellStub(), new MainHost.DialogStub());
            Assert.Null(panel.FindName("MakeCurrentButton"));
            Assert.Equal(3, ((DataGrid)panel.FindName("UnitsGrid")).Columns.Count);

            var field = new FieldEntry { Name = "Единица измерения", IconKind = UnitPicker.Kind,
                UnitItems = UnitPicker.OfMeasure(Measures.Length, UnitShow.Units, null) };
            field.SelectedUnit = field.UnitItems[0];
            var host = new ContentControl { Content = field,
                ContentTemplate = (DataTemplate)Application.Current.FindResource("FormIcon_UnitPicker") };
            var layout = new DockPanel();
            DockPanel.SetDock(host, Dock.Bottom);
            layout.Children.Add(host);
            layout.Children.Add(panel);
            var window = new Window { Content = layout, Width = 1000, Height = 700, ShowActivated = false,
                ShowInTaskbar = false, Left = -10000, Top = -10000 };
            var show = UnitSelection.Show;
            try
            {
                window.Show();
                UiThread.DoEvents();
                var button = UiThread.Find<Button>(host).Single(b => b.Name == "BrowseUnits");
                var combo = UiThread.Find<ComboBox>(host).Single();
                Assert.True(button.TranslatePoint(new Point(), host).X >= combo.TranslatePoint(new Point(combo.ActualWidth, 0), host).X);
                FieldEntry? chosen = null;
                UnitSelection.Show = f => chosen = f;
                button.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
                Assert.Same(field, chosen);
                var bitmap = new System.Windows.Media.Imaging.RenderTargetBitmap(1000, 700, 96, 96, PixelFormats.Pbgra32);
                bitmap.Render(layout);
                var encoder = new System.Windows.Media.Imaging.PngBitmapEncoder();
                encoder.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(bitmap));
                using var image = System.IO.File.Create(System.IO.Path.Combine(AppContext.BaseDirectory, "unit-selection-preview.png"));
                encoder.Save(image);
            }
            finally { UnitSelection.Show = show; window.Close(); }
        });
}
