using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using AL.Data;
using AL.Services;
using AL.ViewModels;
using AL.Views;
using Xunit;

namespace AL.Tests;

/// <summary>
/// ТЕСТЫ 403–406 (решение пользователя, 20.10.2026): СТОПКА ВСТРОЕННЫХ ОКОН (OverlayStack). Окно, поверх которого открылось другое
/// (сообщение, окно поверх окна), прячется и при возврате показывается тем же экземпляром разметки – прежде строилось заново
/// («Назад» в список предметов «Выполнить работу» – около 1 с, закрытое сообщение над окном действия – 0,2–0,5 с). Фокус возвращается
/// на прежнее место; поиск ошибочного поля спрятанное окно не трогает. Окна – как в главном окне: настоящий ShellHost и стопка,
/// привязанная к его OverlayContent.
/// </summary>
public sealed class OverlayStackTests : IDisposable
{
    private readonly TestBase _db = new();
    private static readonly IReadOnlyList<PhaseValueData> No = Array.Empty<PhaseValueData>();

    public void Dispose() => _db.Dispose();

    private List<int> SeedTwo()
    {
        var m = DateTime.Now.AddMinutes(-5);
        m = new DateTime(m.Year, m.Month, m.Day, m.Hour, m.Minute, 0);
        foreach (var name in new[] { "Доска", "Гвоздь" })
        {
            var reference = _db.Repo.InsertReturningId("Справочник объектов", new Dictionary<string, object?> { ["Название"] = name });
            _db.Repo.AddObjectsWithMerge(_db.Me, null, m, new[] { new ObjectAddData(reference, m, 1, null, null) }, No, No);
        }

        return _db.LiveObjectIds().ToList();
    }

    /// <summary>Окно с ModalHost главного окна: стопка встроенных окон над пустой страницей.</summary>
    private static (Window Window, OverlayStack Stack) Host(ShellHost shell)
    {
        var stack = new OverlayStack();
        stack.SetBinding(OverlayStack.TopProperty, new System.Windows.Data.Binding(nameof(ShellHost.OverlayContent)) { Source = shell });
        var window = new Window { Content = new Grid { Children = { stack } }, Width = 1300, Height = 800, ShowActivated = true,
            WindowStartupLocation = WindowStartupLocation.Manual, Left = -3000, Top = -3000 };
        window.Show();
        window.Activate();
        UiThread.DoEvents();
        return (window, stack);
    }

    private MergeOperationViewModel Editor(ShellHost shell, IReadOnlyList<int> ids)
    {
        var editor = new MergeOperationViewModel(_db.Repo, new MainHost.StateStub(), new MainHost.DialogStub(), shell, ids);
        Assert.True(editor.Load());
        return editor;
    }

    /// <summary>Выполнить <paramref name="step"/>, когда интерфейс успокоится (внутри вложенного цикла открытого окна).</summary>
    private static void Later(Action step) => Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, step);

    [Fact]
    public void Тест403_окно_под_сообщением_не_строится_заново()
    {
        var ids = SeedTwo();
        UiThread.Run(() =>
        {
            var shell = new ShellHost();
            var (window, stack) = Host(shell);
            try
            {
                MergeOperationView? before = null, after = null;
                var loaded = 0;
                bool hiddenUnder = false, covered = false, uncoveredAfter = false, visibleAfter = false;
                Later(() =>
                {
                    before = UiThread.Find<MergeOperationView>(window).Single();
                    before.Loaded += (_, _) => loaded++;
                    Later(() =>
                    {
                        hiddenUnder = !before.IsVisible;
                        covered = OverlayStack.IsCovered(before);
                        Assert.Single(UiThread.Find<MessagePanel>(window));
                        shell.CloseModal(true);
                    });
                    shell.ShowModal(new MessagePanel(shell, MessageKind.Info, "AL", "Проверка"));
                    UiThread.DoEvents();
                    after = UiThread.Find<MergeOperationView>(window).Single();
                    visibleAfter = after.IsVisible;
                    uncoveredAfter = !OverlayStack.IsCovered(after);
                    shell.CloseModal(false);
                });
                shell.ShowModal(Editor(shell, ids));
                UiThread.DoEvents();

                Assert.True(hiddenUnder, "окно действия под сообщением спрятано");
                Assert.True(covered);
                Assert.Same(before, after);   // тот же экземпляр разметки – не построено заново
                Assert.Equal(0, loaded);      // Loaded при возврате не приходил
                Assert.True(visibleAfter);
                Assert.True(uncoveredAfter);
                Assert.Empty(stack.Children);   // всё закрыто – слоёв нет
            }
            finally
            {
                window.Close();
            }
        });
    }

    [Fact]
    public void Тест404_фокус_возвращается_после_сообщения()
    {
        var ids = SeedTwo();
        UiThread.Run(() =>
        {
            var shell = new ShellHost();
            var (window, _) = Host(shell);
            try
            {
                Button? back = null;
                object? whileMessage = null, afterMessage = null;
                Later(() =>
                {
                    var view = UiThread.Find<MergeOperationView>(window).Single();
                    back = (Button)view.FindName("BackButton");
                    back.Focus();
                    FocusManager.SetFocusedElement(window, back);
                    UiThread.DoEvents();
                    Later(() =>
                    {
                        whileMessage = FocusManager.GetFocusedElement(window);
                        shell.CloseModal(true);
                    });
                    shell.ShowModal(new MessagePanel(shell, MessageKind.Info, "AL", "Проверка"));
                    UiThread.DoEvents();
                    afterMessage = FocusManager.GetFocusedElement(window);
                    shell.CloseModal(false);
                });
                shell.ShowModal(Editor(shell, ids));
                UiThread.DoEvents();

                Assert.NotSame(back, whileMessage);   // пока открыто сообщение, фокус не в спрятанном окне
                Assert.Same(back, afterMessage);      // закрыли – фокус на прежнем месте
            }
            finally
            {
                window.Close();
            }
        });
    }

    [Fact]
    public void Тест405_ошибочное_поле_в_спрятанном_окне_не_трогается()
    {
        var ids = SeedTwo();
        UiThread.Run(() =>
        {
            var shell = new ShellHost();
            var (window, _) = Host(shell);
            try
            {
                bool? underMessage = null, afterMessage = null;
                Later(() =>
                {
                    var editor = (MergeOperationViewModel)shell.OverlayContent!;
                    var field = editor.Fields.First(f => !f.IsReadOnly);
                    field.Invalid = true;
                    UiThread.DoEvents();
                    Later(() =>
                    {
                        underMessage = EditFlow.FocusInvalid((DependencyObject)window.Content);
                        shell.CloseModal(true);
                    });
                    shell.ShowModal(new MessagePanel(shell, MessageKind.Info, "AL", "Проверка"));
                    // Окно показано снова – раскладка может прийти тактом позже: повторяем поиск, пока таблица не видна.
                    for (var i = 0; i < 5 && afterMessage != true; i++)
                    {
                        UiThread.DoEvents();
                        afterMessage = EditFlow.FocusInvalid((DependencyObject)window.Content);
                    }

                    UiThread.DoEvents();
                    shell.CloseModal(false);
                });
                shell.ShowModal(Editor(shell, ids));
                UiThread.DoEvents();

                Assert.True(underMessage == false, $"под сообщением поиск ошибочного поля вернул {underMessage?.ToString() ?? "–"}");   // не трогаем
                Assert.True(afterMessage == true, $"после сообщения поиск вернул {afterMessage?.ToString() ?? "–"}");   // курсор на ошибочное поле
            }
            finally
            {
                window.Close();
            }
        });
    }

    [Fact]
    public void Тест406_окно_поверх_окна_назад_тем_же_экземпляром()
    {
        var ids = SeedTwo();
        UiThread.Run(() =>
        {
            var shell = new ShellHost();
            var (window, stack) = Host(shell);
            try
            {
                MergeOperationView? lower = null, lowerAfter = null;
                var layersWithTwo = 0;
                Later(() =>
                {
                    lower = UiThread.Find<MergeOperationView>(window).Single();
                    Later(() =>
                    {
                        layersWithTwo = stack.Children.Count;
                        Assert.Single(UiThread.Find<MergeOperationView>(window).Where(v => v.IsVisible));
                        shell.CloseModal(false);   // «Назад» верхнего окна
                    });
                    shell.ShowModal(Editor(shell, ids));
                    UiThread.DoEvents();
                    lowerAfter = UiThread.Find<MergeOperationView>(window).Single(v => v.IsVisible);
                    shell.CloseModal(false);
                });
                shell.ShowModal(Editor(shell, ids));
                UiThread.DoEvents();

                Assert.Equal(2, layersWithTwo);
                Assert.Same(lower, lowerAfter);
                Assert.Empty(stack.Children);
            }
            finally
            {
                window.Close();
            }
        });
    }
}
