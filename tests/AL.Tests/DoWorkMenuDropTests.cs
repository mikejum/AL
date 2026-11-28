using System.Data;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using AL.Data;
using AL.ViewModels;
using AL.Views;
using Xunit;
using Xunit.Abstractions;

namespace AL.Tests;

/// <summary>
/// ТЕСТ 365 (ошибка пользователя, 18.10.2026, в AL_new): «Выполнить работу» из правого меню строки «Я сам» в «1. Объекты»
/// регулярно отвечала «Объект не подходит для этой операции или уже выбыл.». Причина – отбор «Ст» по умолчанию действия
/// («Орудия труда»; в master снят 18.10.2026, но остался у «Потребить» – «Предметы труда»): переход его ставит, а правое меню
/// его не учитывает – пункт есть, а в списке окна брошенного объекта нет. Теперь объект, пришедший правым меню, отбор «Ст»
/// снимает (он не запирается). Переход – тем же путём, что MainWindow.DropOnto (ключи строк, переход, RequestChosen).
/// </summary>
[Collection("Настройки программы")]
public sealed class DoWorkMenuDropTests : IDisposable
{
    private readonly TestBase _db = new();
    private readonly ITestOutputHelper _out;

    public DoWorkMenuDropTests(ITestOutputHelper output)
    {
        _out = output;
        _db.Repo.EnsureSelfSubjectObject();
        var n = DateTime.Now.AddMinutes(-10);
        var m = new DateTime(n.Year, n.Month, n.Day, n.Hour, n.Minute, n.Second);
        var reference = _db.Repo.InsertReturningId("Справочник объектов", new Dictionary<string, object?> { ["Название"] = "Стул Т365" });
        _db.Repo.AddObjectsWithMerge(_db.Me, null, m, new[] { new ObjectAddData(reference, m, 1, null, null) },
            Array.Empty<PhaseValueData>(), Array.Empty<PhaseValueData>());
    }

    public void Dispose() => _db.Dispose();

    /// <summary>Из каждого пункта окна выбора, где объект виден, – правым меню на действие; второе окно открыто, сообщений нет.</summary>
    private void Drop<TAction, TSecond>(string objectName, Action<TAction>? prepare = null) where TAction : CurrentObjectsViewModel
    {
        using var host = new MainHost(_db);
        UiThread.Run(() =>
        {
            var main = host.Main;
            var pane = new PageCache { DataContext = main };
            pane.SetBinding(PageCache.PageProperty, new System.Windows.Data.Binding(nameof(MainViewModel.SelectedContent)));
            var window = new Window { Content = pane, Width = 1400, Height = 800, ShowActivated = false,
                WindowStartupLocation = WindowStartupLocation.Manual, Left = -10000, Top = -10000 };
            window.Show();
            UiThread.DoEvents();
            var failures = new List<string>();
            var tried = 0;
            try
            {
                var chooser = ((OperationsViewModel)main.Nodes[0]).Objects;
                var action = main.FindPage<TAction>()!;
                prepare?.Invoke(action);
                main.Navigate(chooser);
                UiThread.DoEvents();
                foreach (var entry in chooser.Entries.Where(e => e.Target is CurrentObjectsViewModel && !ReferenceEquals(e.Target, action)))
                {
                    chooser.SelectNumber(entry.Number);
                    UiThread.DoEvents();
                    var shown = (CurrentObjectsViewModel)main.SelectedContent!;
                    var row = shown.View?.Cast<DataRowView>().FirstOrDefault(r => r["Название"]?.ToString()?.Trim() == objectName);
                    if (row is null)
                    {
                        continue;   // окно объекта не показывает – правым меню отсюда не перейти
                    }

                    tried++;
                    var ids = new List<int> { Convert.ToInt32(row["ID"]) };   // как DropOnto: ключи – до перехода
                    var messages = host.Dialog.Messages.Count;
                    var opened = host.Shell.Contents.Count;
                    main.Navigate(action);
                    action.IsSelected = true;
                    action.RequestChosen(ids);
                    UiThread.DoEvents();
                    UiThread.DoEvents();

                    var second = host.Shell.Contents.Skip(opened).Any(c => c is TSecond);
                    var said = host.Dialog.Messages.Skip(messages).ToList();
                    _out.WriteLine($"{entry.Number}. {entry.Target!.Title}: второе окно {(second ? "открыто" : "НЕТ")}; {string.Join(" | ", said)}");
                    if (!second || said.Count > 0)
                    {
                        failures.Add($"{entry.Number}. {entry.Target.Title}: {string.Join(" | ", said)}");
                    }

                    main.Navigate(chooser);
                    UiThread.DoEvents();
                }
            }
            finally
            {
                window.Close();
            }

            Assert.True(tried > 0);
            Assert.Empty(failures);
        });
    }

    [Fact]
    public void а_Выполнить_работу_Я_сам() => Drop<WorkToolsViewModel, WorkTargetsViewModel>("Я сам");

    [Fact]
    public void б_Потребить_объект_со_статьёй_Запасы()   // потребитель выбран (по умолчанию его нет с 22.10.2026)
        => Drop<ConsumeObjectsViewModel, ConsumeOperationViewModel>("Стул Т365", a => Assert.True(a.SetConsumer(_db.Me)));

    /// <summary>
    /// ТЕСТ 446 (решение пользователя, 22.10.2026): «Потребить» правым меню без потребителя – второе окно не открывается, сообщений
    /// нет: первое окно с объектом в нижней таблице, поле «Субъект:» мигает зелёным; потребителя по умолчанию (текущего субъекта)
    /// больше нет.
    /// </summary>
    [Fact]
    public void в_Тест437_Потребить_без_потребителя_первое_окно_и_мигание()
    {
        using var host = new MainHost(_db);
        UiThread.Run(() =>
        {
            var main = host.Main;
            var pane = new PageCache { DataContext = main };
            pane.SetBinding(PageCache.PageProperty, new System.Windows.Data.Binding(nameof(MainViewModel.SelectedContent)));
            var window = new Window { Content = pane, Width = 1400, Height = 800, ShowActivated = false,
                WindowStartupLocation = WindowStartupLocation.Manual, Left = -10000, Top = -10000 };
            window.Show();
            UiThread.DoEvents();
            try
            {
                var chooser = ((OperationsViewModel)main.Nodes[0]).Objects;
                var consume = main.FindPage<ConsumeObjectsViewModel>()!;
                main.Navigate(chooser);
                UiThread.DoEvents();
                var ids = _db.Repo.FindCurrentObjectsByName(_db.Me, "Стул Т365").ToList();

                var messages = host.Dialog.Messages.Count;
                var opened = host.Shell.Contents.Count;
                main.Navigate(consume);
                consume.IsSelected = true;
                consume.RequestChosen(ids);
                UiThread.DoEvents();
                UiThread.DoEvents();

                Assert.Equal(0, consume.ConsumerId);                                          // по умолчанию никого
                Assert.DoesNotContain(host.Shell.Contents.Skip(opened), c => c is ConsumeOperationViewModel);
                Assert.Equal(messages, host.Dialog.Messages.Count);
                Assert.Same(consume, main.SelectedContent);

                var view = Descendants(pane).OfType<CurrentObjectsView>().First(v => v.IsVisible);
                AssertSubjectFlashes(view);
            }
            finally
            {
                window.Close();
            }
        });
    }

    /// <summary>
    /// ТЕСТ 497 (решение пользователя, 26.10.2026): «Передать» (и «Получить» – вторая кнопка того же окна), «Обменять», «Дать в долг» (и «Взять
    /// в долг») правым меню без выбранного субъекта – первое окно с объектом в нижней таблице, поле «Субъект:» мигает зелёным, как у «Потребить».
    /// </summary>
    [Theory]
    [InlineData(typeof(TransferObjectsViewModel))]
    [InlineData(typeof(ExchangeObjectsViewModel))]
    [InlineData(typeof(LendObjectsViewModel))]
    public void г_Тест497_Сделки_без_субъекта_мигание(Type windowType)
    {
        using var host = new MainHost(_db);
        UiThread.Run(() =>
        {
            var main = host.Main;
            var pane = new PageCache { DataContext = main };
            pane.SetBinding(PageCache.PageProperty, new System.Windows.Data.Binding(nameof(MainViewModel.SelectedContent)));
            var window = new Window { Content = pane, Width = 1400, Height = 800, ShowActivated = false,
                WindowStartupLocation = WindowStartupLocation.Manual, Left = -10000, Top = -10000 };
            window.Show();
            UiThread.DoEvents();
            try
            {
                var chooser = ((OperationsViewModel)main.Nodes[0]).Objects;
                var deal = (ExchangeObjectsViewModel)chooser.ExecutionActions.First(t => t.GetType() == windowType);
                // Скрытые исполнители сделок больше не входят в пять пунктов общего окна.
                // Отдельный хозяин воспроизводит окно выбора контрагента для каждого исполнителя.
                var dealChooser = new ObjectChooserViewModel(new[] { new ActionEntry(1, "Сделка", deal) });
                dealChooser.Configure(_db.Repo, main.AppState, host.Dialog, host.Shell);
                Assert.True(deal.FlashesMissingSubject);
                main.Navigate(chooser);
                UiThread.DoEvents();
                var ids = _db.Repo.FindCurrentObjectsByName(_db.Me, "Стул Т365").ToList();

                var opened = host.Shell.Contents.Count;
                main.Navigate(deal);
                deal.IsSelected = true;
                deal.RequestChosen(ids);
                UiThread.DoEvents();
                UiThread.DoEvents();

                Assert.Equal(0, deal.SubjectId);                                               // субъект не выбран
                Assert.Equal(opened, host.Shell.Contents.Count);                               // второе окно не открыто
                var view = Descendants(pane).OfType<CurrentObjectsView>().First(v => v.IsVisible);
                AssertSubjectFlashes(view);
            }
            finally
            {
                window.Close();
            }
        });
    }

    private static void AssertSubjectFlashes(CurrentObjectsView view)
    {
        var field = Assert.IsType<TextBox>(view.FindName("HostSubjectBox"));
        var layer = AdornerLayer.GetAdornerLayer(field);
        Assert.NotNull(layer);
        Assert.Contains(layer.GetAdorners(field) ?? Array.Empty<Adorner>(),
            a => ReferenceEquals(a.AdornedElement, field) && a.GetType().Name.Contains("Flash"));
    }

    private static IEnumerable<DependencyObject> Descendants(DependencyObject root)
    {
        for (var i = 0; i < System.Windows.Media.VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = System.Windows.Media.VisualTreeHelper.GetChild(root, i);
            yield return child;
            foreach (var d in Descendants(child))
            {
                yield return d;
            }
        }
    }
}
