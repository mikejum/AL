using System.Windows;
using System.Windows.Controls;
using AL.ViewModels;
using AL.Views;
using Xunit;
using Xunit.Abstractions;

namespace AL.Tests;

/// <summary>
/// ТЕСТ 176 (ошибка пользователя, 07.10.2026): переход на «Выплатить зарплату» в «2. Выбрать объект» – исключение
/// RowNotInTableException («This row has been removed from a table»). Окна выбора делят ОДНУ таблицу на все действия
/// (ActionHostViewModel.SharedData): каждое действие при входе перезаполняет её, а прежнее помнит выделенную строку –
/// уже удалённую. Проверка: обход действий с выделением строки в каждом, в таблице и в форме, и возвраты.
/// </summary>
[Collection("Настройки программы")]
public sealed class SharedTableStaleRowTests : IDisposable
{
    private readonly TestBase _db;
    private readonly ITestOutputHelper _out;

    public SharedTableStaleRowTests(ITestOutputHelper output)
    {
        _db = new TestBase();
        _out = output;
    }

    public void Dispose() => _db.Dispose();

    /// <summary>Объекты разных видов: штучные, весовой, деньги (для «Выплатить зарплату»).</summary>
    private void SeedMore()
    {
        var n = DateTime.Now.AddMinutes(-5);
        var m = new DateTime(n.Year, n.Month, n.Day, n.Hour, n.Minute, n.Second);
        var rows = new List<AL.Data.ObjectAddData>();
        foreach (var (name, qty, mass, sum) in new (string, object?, object?, object?)[]
                 {
                     ("Стол", 3, null, null), ("Песок", null, 12.5, null), ("Рубли", null, null, 1000m)
                 })
        {
            var reference = _db.Repo.InsertReturningId("Справочник объектов", new Dictionary<string, object?> { ["Название"] = name });
            rows.Add(new AL.Data.ObjectAddData(reference, m, qty, mass, sum));
        }

        _db.Repo.SetObjectCurrency("Рубли", "Рубли");
        _db.Repo.AddObjectsWithMerge(_db.Me, null, m, rows,
            Array.Empty<AL.Data.PhaseValueData>(), Array.Empty<AL.Data.PhaseValueData>());
    }

    private static List<T> FindAll<T>(DependencyObject root) where T : DependencyObject
    {
        var found = new List<T>();
        for (var i = 0; i < System.Windows.Media.VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = System.Windows.Media.VisualTreeHelper.GetChild(root, i);
            if (child is T t)
            {
                found.Add(t);
            }

            found.AddRange(FindAll<T>(child));
        }

        return found;
    }

    [Theory]
    [InlineData(0, false)]   // таблица
    [InlineData(1, false)]   // форма
    [InlineData(4, false)]   // иконки
    [InlineData(0, true)]    // таблица, в нижней таблице выбора – строка
    [InlineData(1, true)]
    public void Смена_действия_с_выделенной_строкой_без_исключения(int mode, bool chosen)
    {
        MainHost.SeedObject(_db);
        SeedMore();
        using var host = new MainHost(_db);
        UiThread.Run(() =>
        {
            var main = host.Main;
            var chooser = ((OperationsViewModel)main.Nodes[0]).Objects;
            main.Navigate(chooser.Actions.First(a => a.GetType() == typeof(MergeObjectsViewModel)));

            var pane = new ContentControl { DataContext = main };
            pane.SetBinding(ContentControl.ContentProperty,
                new System.Windows.Data.Binding(nameof(MainViewModel.SelectedContent)) { Converter = PageContentConverter.Instance });
            var window = new Window { Content = pane, Width = 1400, Height = 800, ShowActivated = false,
                WindowStartupLocation = WindowStartupLocation.Manual, Left = -10000, Top = -10000 };
            window.Show();
            UiThread.DoEvents();
            var log = new List<string>();
            // Visual Studio останавливается на исключении, прошедшем через код программы, даже если WPF его потом гасит
            // (привязки) – тест ловит такие исключения в момент возникновения, со стеком.
            var stale = new List<string>();
            void OnFirstChance(object? sender, System.Runtime.ExceptionServices.FirstChanceExceptionEventArgs e)
            {
                if (e.Exception is System.Data.RowNotInTableException or System.Data.DeletedRowInaccessibleException)
                {
                    stale.Add($"после {string.Join(" → ", log)}:\n{Environment.StackTrace}");
                }
            }

            AppDomain.CurrentDomain.FirstChanceException += OnFirstChance;
            try
            {
                ((CurrentObjectsViewModel)main.SelectedContent!).ViewModeCode = mode;
                UiThread.DoEvents();

                // Порядок пользователя (журнал 07.10.2026) и возвраты: каждое действие – с выделенной строкой.
                foreach (var number in new[] { 12, 10, 7, 5, 4, 2, 8, 9, 12, 16, 1, 16, 12, 16, 14, 16 }.Select(n => n + 3))   // с 09.10.2026 в начале списка – три отчёта-списка
                {
                    if (main.SelectedContent is CurrentObjectsViewModel { View: { Count: > 0 } view } vm)
                    {
                        vm.SelectedRow = (System.Data.DataRowView)view[0];
                        if (chosen)
                        {
                            var list = FindAll<CurrentObjectsView>(pane).Single();
                            var controller = typeof(CurrentObjectsView).GetField("_chosen",
                                System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.GetValue(list)!;
                            controller.GetType().GetMethod("Add")!.Invoke(controller, new object[] { new[] { (System.Data.DataRowView)view[0] } });
                        }
                    }

                    log.Add(number.ToString());
                    if (!chooser.SelectNumber(number))
                    {
                        log.Add("(притушен)");
                        continue;
                    }

                    UiThread.DoEvents();
                }

                Assert.True(stale.Count == 0, $"обращений к удалённой строке: {stale.Count}\n{string.Join("\n----\n", stale.Take(2))}");
            }
            catch (Exception ex) when (ex is not Xunit.Sdk.XunitException)
            {
                _out.WriteLine(ex.ToString());
                throw new Xunit.Sdk.XunitException($"путь {string.Join(" → ", log)}: {ex.GetType().Name}: {ex.Message}\n{ex.StackTrace}");
            }
            finally
            {
                AppDomain.CurrentDomain.FirstChanceException -= OnFirstChance;
                window.Close();
            }
        });
    }
}
