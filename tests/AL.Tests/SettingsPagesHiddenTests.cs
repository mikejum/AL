using System.Windows;
using System.Windows.Controls;
using AL.ViewModels;
using AL.Views;
using Xunit;

namespace AL.Tests;

/// <summary>
/// ТЕСТ 204 (в ветке – 196; просьба пользователя, 09.10.2026): «Свойства» и «Параметры системы» запоминаются и при уходе прячутся.
/// а) дерево «Свойств» при неизменной структуре не перестраивается – ни при заходе (отпечаток), ни при уходе (прежде уход
/// пересобирал общее дерево); б) клавиатурный фокус не остаётся в спрятанном окне; в) окно показано снова – сигнал
/// IPageShownAgain (фокус на ветвь), «Параметры системы» – тот же экземпляр разметки.
/// </summary>
[Collection("Настройки программы")]
public sealed class SettingsPagesHiddenTests : IDisposable
{
    private readonly TestBase _db = new();

    public void Dispose() => _db.Dispose();

    [Fact]
    public void Свойства_и_Параметры_системы_прячутся_и_не_перестраиваются()
    {
        MainHost.SeedObject(_db);
        using var host = new MainHost(_db);
        UiThread.Run(() =>
        {
            var main = host.Main;
            var settings = (SettingsViewModel)main.Nodes[2];
            var props = settings.Properties;
            var sys = settings.Children.OfType<SystemParametersViewModel>().Single();
            Assert.True(props.KeepsView && props.StaysAttached);
            Assert.True(sys.KeepsView && sys.StaysAttached);

            var other = ((OperationsViewModel)main.Nodes[0]).Children.Last();
            main.Navigate(other);
            var pane = new PageCache { DataContext = main };
            pane.SetBinding(PageCache.PageProperty, new System.Windows.Data.Binding(nameof(MainViewModel.SelectedContent)));
            var window = new Window { Content = pane, Width = 1400, Height = 800, ShowActivated = false,
                WindowStartupLocation = WindowStartupLocation.Manual, Left = -10000, Top = -10000 };
            window.Show();
            UiThread.DoEvents();
            try
            {
                main.Navigate(props);
                UiThread.DoEvents();
                var root = props.TreeRoots[0];
                var section = root.Children[0];
                var view = UiThread.Find<ReferenceNavView>(pane).Single(v => v.IsVisible);

                // Фокус в дереве – уход его снимает (в спрятанном окне клавиши не работают).
                var item = UiThread.Find<TreeViewItem>(view).First();
                item.Focus();
                Assert.True(view.IsKeyboardFocusWithin);
                main.Navigate(sys);
                UiThread.DoEvents();
                Assert.False(view.IsKeyboardFocusWithin);
                Assert.False(view.IsVisible);
                Assert.Same(section, props.TreeRoots[0].Children[0]);   // уход без правок дерево не пересобирает
                var sysView = UiThread.Find<SystemParametersView>(pane).Single();

                main.Navigate(props);
                UiThread.DoEvents();
                Assert.True(view.IsVisible);
                Assert.Same(view, UiThread.Find<ReferenceNavView>(pane).Single(v => v.IsVisible));
                Assert.Same(section, props.TreeRoots[0].Children[0]);   // заход с той же структурой – то же дерево

                main.Navigate(sys);
                UiThread.DoEvents();
                Assert.Same(sysView, UiThread.Find<SystemParametersView>(pane).Single(v => v.IsVisible));
            }
            finally
            {
                window.Close();
            }
        });
    }
}
