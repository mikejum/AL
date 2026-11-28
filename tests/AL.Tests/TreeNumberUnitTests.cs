using System.Windows;
using System.Windows.Controls;
using AL.Data;
using AL.Services;
using AL.ViewModels;
using Xunit;

namespace AL.Tests;

/// <summary>
/// ТЕСТ 207 (ошибка пользователя, 10.10.2026): в деревьях «Составных частей», второго окна «Разобрать» и в сети «Истории
/// объекта» остался прежний интерфейс – столбцы К, М, Н, О, Д, П, а в таблицах уже «Число» и «Ед.» со списком единиц.
/// Ожидается в новом интерфейсе величин: у шапки дерева К…П – нулевой ширины, «Число» и «Ед.» – с шириной; у узла –
/// список единиц своего формата, выбор единицы пересчитывает «Число». В прежнем интерфейсе – как было.
/// </summary>
[Collection("Настройки программы")]
public sealed class TreeNumberUnitTests : IDisposable
{
    private static readonly IReadOnlyList<PhaseValueData> NoValues = Array.Empty<PhaseValueData>();
    private readonly TestBase _db = new();
    private readonly bool _wasUnits = UserSettings.Current.NumberUnitMode;
    private readonly DateTime _t0 = new(2026, 1, 1, 10, 0, 0);
    private readonly MainHost.DialogStub _dialog = new();
    private readonly MainHost.ShellStub _shell = new();
    private int _step;

    public void Dispose()
    {
        UserSettings.Current.NumberUnitMode = _wasUnits;
        _db.Dispose();
    }

    private DateTime Moment() => _t0.AddMinutes(++_step);

    private MainHost.StateStub State() => new() { CurrentSubjectId = _db.Me };

    private int CatalogRef(string name)
        => _db.Repo.FindId("Справочник объектов", "Название", name) is { } id
            ? Convert.ToInt32(id)
            : _db.Repo.InsertReturningId("Справочник объектов", new Dictionary<string, object?> { ["Название"] = name });

    private int Obj(string name)
        => _db.Repo.FindCurrentObjectByCatalog(_db.Me, CatalogRef(name), allowNegative: true)
           ?? throw new InvalidOperationException($"объекта «{name}» нет среди текущих");

    private void Add(string name, Measure measure, decimal value)
    {
        var moment = Moment();
        _db.Repo.AddObjectsWithMerge(_db.Me, null, moment,
            new[] { new ObjectAddData(CatalogRef(name), moment, null, null, null, Values: Amounts.Single(measure, value)) },
            NoValues, NoValues);
    }

    /// <summary>«Кабачки-Брюква» из 1 шт. кабачков и 2 кг брюквы.</summary>
    private int Scenario()
    {
        Add("Кабачки", Measures.Qty, 3m);
        Add("Брюква", Measures.Mass, 5m);
        var moment = Moment();
        _db.Repo.MergeObjectParts(
            new[]
            {
                MergePartInput.Of(Obj("Кабачки"), false, Amounts.Single(Measures.Qty, 1m)),
                MergePartInput.Of(Obj("Брюква"), false, Amounts.Single(Measures.Mass, 2m))
            },
            moment, moment, "Кабачки-Брюква", new Dictionary<string, object?>(), null, NoValues, NoValues, NoValues,
            mix: false, newSum: null, newQty: 1, newMass: null);
        return Obj("Кабачки-Брюква");
    }

    private void Units(bool on)
    {
        UserSettings.Current.NumberUnitMode = on;   // только в памяти
        UnitShow.Init(_db.Repo);
        UnitShow.Invalidate();
        UnitShow.Refresh();
    }

    [Fact]
    public void а_Узел_дерева_число_в_выбранной_единице()
        => UiThread.Run(() =>
        {
            var set = Scenario();
            Units(true);
            var vm = new ComplectViewModel(_db.Repo, State(), _dialog, _shell, set);
            Assert.True(vm.Load());
            var bruk = Walk(vm.TreeRoots[0]).First(n => n.Name.Trim() == "Брюква");

            Assert.Equal("2", bruk.NumberText);
            Assert.Equal("килограмм", bruk.ChosenUnit?.ToString());
            Assert.True(bruk.UnitChoices.Count > 1);
            Assert.All(bruk.UnitChoices, c => Assert.Equal(Measures.Mass, c.Measure));

            var gram = bruk.UnitChoices.First(c => c.Unit!.Ratio < 1d);
            var changed = new List<string?>();
            bruk.PropertyChanged += (_, e) => changed.Add(e.PropertyName);
            bruk.ChosenUnit = gram;
            Assert.Contains(nameof(ObjectHistoryNode.NumberText), changed);
            Assert.Equal((2m / (decimal)gram.Unit!.Ratio).ToString("#,##0.####"), bruk.NumberText);
        });

    /// <summary>в) Раскрытый список «Ед.» – ячейка в рамке, как текущая ячейка таблицы (просьба пользователя, 10.10.2026).</summary>
    [Fact]
    public void в_Раскрытый_список_ед_в_рамке()
    {
        var set = Scenario();
        Units(true);
        UiThread.Run(() =>
        {
            var vm = new DisassemblePartsViewModel(_db.Repo, State(), _dialog, _shell, set);
            Assert.True(vm.Load());
            Assert.True(vm.IsTreeMode);
            var host = new ContentControl { Content = vm };
            var win = new Window
            {
                Width = 1200, Height = 800, Left = -3000, Top = 0, ShowInTaskbar = false,
                WindowStyle = WindowStyle.None, Content = host
            };
            win.Show();
            try
            {
                foreach (var item in UiThread.Find<TreeViewItem>(host))
                {
                    item.IsExpanded = true;
                }

                for (var i = 0; i < 6; i++) { UiThread.DoEvents(); win.UpdateLayout(); }
                var box = UiThread.Find<ComboBox>(host)
                    .First(c => c.Name == "UnitBox" && c.DataContext is ObjectHistoryNode { CanChooseUnit: true });
                var frame = (System.Windows.Controls.Border)box.Parent;
                Assert.Equal(System.Windows.Media.Colors.Transparent, ((System.Windows.Media.SolidColorBrush)frame.BorderBrush).Color);

                box.IsDropDownOpen = true;
                UiThread.DoEvents();
                Assert.Equal(System.Windows.Media.Colors.Black, ((System.Windows.Media.SolidColorBrush)frame.BorderBrush).Color);

                box.IsDropDownOpen = false;
                UiThread.DoEvents();
                Assert.Equal(System.Windows.Media.Colors.Transparent, ((System.Windows.Media.SolidColorBrush)frame.BorderBrush).Color);
            }
            finally
            {
                win.Close();
            }
        });
    }

    private static IEnumerable<ObjectHistoryNode> Walk(ObjectHistoryNode node)
        => new[] { node }.Concat(node.Children.SelectMany(Walk));

    /// <summary>Ширины столбцов шапки дерева после открытия окна (шаблон из Templates.xaml).</summary>
    private static Dictionary<string, double> ColumnWidths(object vm, params string[] columns)
    {
        var loaded = vm.GetType().GetMethod("Load", Type.EmptyTypes)!.Invoke(vm, null);
        Assert.True(loaded is not false, $"{vm.GetType().Name}: окно не открылось");
        var host = new ContentControl { Content = vm };
        var win = new Window
        {
            Width = 1200, Height = 800, Left = -3000, Top = 0, ShowInTaskbar = false,
            WindowStyle = WindowStyle.None, Content = host
        };
        win.Show();
        try
        {
            for (var i = 0; i < 6; i++) { UiThread.DoEvents(); win.UpdateLayout(); }
            var view = UiThread.Find<UserControl>(host).First();
            return columns.ToDictionary(c => c, c => ((ColumnDefinition)view.FindName(c)).Width.Value);
        }
        finally
        {
            win.Close();
        }
    }
}
