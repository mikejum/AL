using System.Data;
using System.Data.OleDb;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using AL.Data;
using AL.ViewModels;
using AL.Views;
using Xunit;

namespace AL.Tests;

/// <summary>
/// ТЕСТ 183 (просьба пользователя, 08.10.2026; после ошибки «выбор единицы не меняет числа», тест 175): ПЕРЕСЧЁТ «ЧИСЛА»
/// ЕДИНИЦАМИ ИЗМЕРЕНИЯ в окне выбора объектов. Для объектов разных форматов перебираются ВСЕ единицы списка «Ед.» – выбором в
/// самом списке, как мышью, – и «Число» сверяется с посчитанным в тесте независимо, в данных строки и на экране:
/// • свой формат – величина ÷ соотношение единицы (песок 2 500 кг: 2,5 т, 25 ц, 2 500 000 г; вода 1 500 л: 1,5 куб. м);
/// • другой формат по коэффициенту названия (вода 1 500 л, «М↔О» 1,2 кг на литр: 1 800 кг, 1,8 т); количество не переводится –
///   коэффициенты с количеством с 13.10.2026 у пар названий (прежде стол 3 шт., «К↔М» 15 кг: 45 кг);
/// • стоимость по цене – в единицах основной валюты (стол по 1 000: 3 000 рублей, 300 000 копеек);
/// • деньги основной валюты – в её единицах (250,5 рубля: 25 050 копеек).
/// </summary>
[Collection("Настройки программы")]
public sealed class UnitRecalcTests : IDisposable
{
    private readonly TestBase _db = new();
    private readonly bool _wasNumberUnit = AL.Services.UserSettings.Current.NumberUnitMode;
    private readonly string _wasCurrency = AL.Services.UserSettings.Current.MainCurrency;

    public UnitRecalcTests()
    {
        AL.Services.UserSettings.Current.NumberUnitMode = true;
        AL.Services.UserSettings.Current.MainCurrency = "Рубли";
    }

    public void Dispose()
    {
        AL.Services.UserSettings.Current.NumberUnitMode = _wasNumberUnit;
        AL.Services.UserSettings.Current.MainCurrency = _wasCurrency;
        _db.Dispose();
    }

    private static readonly IReadOnlyList<PhaseValueData> NoValues = Array.Empty<PhaseValueData>();

    private int Name(string name)
        => Convert.ToInt32(_db.Repo.InsertReturningId("Справочник объектов", new Dictionary<string, object?> { ["Название"] = name }));

    private void SetPrice(string name, decimal price)
    {
        using var conn = new OleDbConnection(_db.ConnectionString);
        conn.Open();
        using var cmd = new OleDbCommand($"UPDATE [{PriceCatalog.OwnerTable}] SET [{PriceCatalog.Price}] = ? WHERE [Название] = ?", conn);
        cmd.Parameters.Add("?", OleDbType.Currency).Value = price;
        cmd.Parameters.Add("?", OleDbType.VarWChar).Value = name;
        cmd.ExecuteNonQuery();
    }

    private void Seed()
    {
        var n = DateTime.Now.AddMinutes(-5);
        var m = new DateTime(n.Year, n.Month, n.Day, n.Hour, n.Minute, 0);
        var sand = Name("Песок");
        var water = Name("Вода");
        var table = Name("Стол");
        var rub = Name("Рубль");
        _db.Repo.SetObjectCurrency("Рубль", "Рубли");
        _db.Repo.AddObjectsWithMerge(_db.Me, null, m, new[]
        {
            new ObjectAddData(sand, m, null, 2500d, null),
            new ObjectAddData(water, m, null, null, null, Values: Amounts.Single(Measures.Volume, 1500m)),
            new ObjectAddData(table, m, 3, null, null),
            new ObjectAddData(rub, m, null, null, 250.5m),
        }, NoValues, NoValues);
        Assert.True(_db.Repo.SetNameFactor("Вода", Factors.MassVolume, 1.2d));
        SetPrice("Стол", 1000m);
    }

    /// <summary>Ожидаемое «Число» по единицам – посчитано в тесте, а не взято у Системы.</summary>
    private static readonly Dictionary<string, Dictionary<string, decimal>> Expected = new()
    {
        ["Песок"] = new() { ["килограмм"] = 2500m, ["тонна"] = 2.5m, ["центнер"] = 25m, ["грамм"] = 2500000m },
        ["Вода"] = new()
        {
            ["литр"] = 1500m, ["куб. метр"] = 1.5m, ["миллилитр"] = 1500000m,
            ["килограмм"] = 1800m, ["тонна"] = 1.8m, ["центнер"] = 18m, ["грамм"] = 1800000m
        },
        ["Стол"] = new() { ["штуки"] = 3m, ["рубли"] = 3000m, ["копейки"] = 300000m },
        ["Рубль"] = new() { ["рубли"] = 250.5m, ["копейки"] = 25050m },
    };

    [Fact]
    public void Выбор_единицы_пересчитывает_число_всех_форматов()
    {
        Seed();
        using var host = new MainHost(_db);
        UiThread.Run(() =>
        {
            var main = host.Main;
            var chooser = ((OperationsViewModel)main.Nodes[0]).Objects;
            main.Navigate(chooser.ExecutionActions.First(a => a.GetType() == typeof(DeleteObjectsViewModel)));
            var pane = new ContentControl { DataContext = main };
            pane.SetBinding(ContentControl.ContentProperty,
                new System.Windows.Data.Binding(nameof(MainViewModel.SelectedContent)) { Converter = PageContentConverter.Instance });
            var window = new Window { Content = pane, Width = 1400, Height = 900, ShowActivated = false,
                WindowStartupLocation = WindowStartupLocation.Manual, Left = -10000, Top = -10000 };
            window.Show();
            UiThread.DoEvents();
            var failures = new List<string>();
            try
            {
                var grid = (DataGrid)FindAll<CurrentObjectsView>(pane).Single().FindName("Grid");
                foreach (var (name, units) in Expected)
                {
                    var row = grid.Items.OfType<DataRowView>().Single(r => (r["Название"] as string)?.Trim() == name);
                    grid.ScrollIntoView(row);
                    UiThread.DoEvents();
                    var rowElement = (DataGridRow)grid.ItemContainerGenerator.ContainerFromItem(row);
                    var choices = (NumberUnitPreview.UnitChoices)row[NumberUnitPreview.ChoicesColumn];

                    // Список «Ед.» – все ожидаемые единицы и только их.
                    var labels = choices.Labels.ToHashSet();
                    if (!labels.SetEquals(units.Keys))
                    {
                        failures.Add($"«{name}»: единицы списка {string.Join(", ", choices.Labels)}, ожидались {string.Join(", ", units.Keys)}");
                        continue;
                    }

                    // Настоящий список – по нажатию на ячейку (лёгкая ячейка, тест 175).
                    var cell = FindAll<LazyUnitCell>(rowElement).Single();
                    cell.RaiseEvent(new System.Windows.Input.MouseButtonEventArgs(System.Windows.Input.Mouse.PrimaryDevice, 0,
                        System.Windows.Input.MouseButton.Left) { RoutedEvent = UIElement.PreviewMouseLeftButtonDownEvent });
                    UiThread.DoEvents();
                    var combo = FindAll<ComboBox>(rowElement).Single();
                    combo.IsDropDownOpen = false;

                    // Каждая единица – по очереди, и обратно к первой: пересчёт не накапливает ошибки.
                    foreach (var label in units.Keys.Reverse().Concat(units.Keys))
                    {
                        combo.SelectedItem = label;
                        UiThread.DoEvents();
                        var expected = units[label];
                        var number = Convert.ToDecimal(row[NumberUnitPreview.NumberColumn]);
                        if ((string)row[NumberUnitPreview.UnitColumn] != label || number != expected)
                        {
                            failures.Add($"«{name}», {label}: в данных {number} {row[NumberUnitPreview.UnitColumn]}, ожидалось {expected}");
                            continue;
                        }

                        var texts = FindAll<TextBlock>(rowElement).Select(t => Plain(t.Text)).ToList();
                        if (!texts.Contains(expected.ToString("0.##########", CultureInfo.InvariantCulture)) || !texts.Contains(Plain(label)))
                        {
                            failures.Add($"«{name}», {label}: на экране {string.Join(" | ", texts)}, ожидалось {expected}");
                        }
                    }
                }
            }
            finally
            {
                window.Close();
            }

            Assert.True(failures.Count == 0, string.Join("\n", failures));
        });
    }

    /// <summary>Текст без разделителей тысяч, с точкой в дробной части – для сверки с числом.</summary>
    private static string Plain(string s) => new string(s.Where(c => !char.IsWhiteSpace(c)).ToArray()).Replace(",", ".");

    private static List<T> FindAll<T>(DependencyObject root) where T : DependencyObject
    {
        var list = new List<T>();
        var stack = new Stack<DependencyObject>();
        stack.Push(root);
        while (stack.Count > 0)
        {
            var node = stack.Pop();
            if (node is T t)
            {
                list.Add(t);
            }

            var count = node is Visual or System.Windows.Media.Media3D.Visual3D ? VisualTreeHelper.GetChildrenCount(node) : 0;
            for (var i = 0; i < count; i++)
            {
                stack.Push(VisualTreeHelper.GetChild(node, i));
            }

            if (count == 0 && node is ContentControl { Content: DependencyObject content })
            {
                stack.Push(content);
            }
        }

        return list;
    }
}
