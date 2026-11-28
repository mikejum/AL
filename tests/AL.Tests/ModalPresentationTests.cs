using System.Windows;
using System.Windows.Data;
using System.Windows.Threading;
using AL.Services;
using AL.Views;
using Xunit;

namespace AL.Tests;

public sealed class ModalPresentationTests
{
    public sealed class FormProbe { }

    [Fact]
    public void Возврат_к_варианту_не_пересоздаёт_элементы_и_не_вызывает_Loaded()
        => UiThread.Run(() =>
        {
            var shell = new ShellHost();
            var stack = new OverlayStack { Host = shell };
            stack.SetBinding(OverlayStack.TopProperty, new Binding(nameof(ShellHost.DisplayedOverlayContent)) { Source = shell });
            stack.Resources.Add(new DataTemplateKey(typeof(FormProbe)), new DataTemplate(typeof(FormProbe))
            { VisualTree = new FrameworkElementFactory(typeof(System.Windows.Controls.TextBox)) });
            var window = new Window { Content = stack, Width = 500, Height = 300, ShowActivated = false,
                Left = -10000, Top = -10000, WindowStartupLocation = WindowStartupLocation.Manual };
            window.Show();
            try
            {
                using (shell.RetainModalPresentation())
                {
                    var first = new FormProbe();
                    System.Windows.Controls.TextBox? original = null;
                    var loadedAgain = 0;
                    void Later(Action action) => Dispatcher.CurrentDispatcher.BeginInvoke(action, DispatcherPriority.ApplicationIdle);
                    Later(() =>
                    {
                        original = Assert.Single(UiThread.Find<System.Windows.Controls.TextBox>(window));
                        original.Text = "Правка";
                        original.Loaded += (_, _) => loadedAgain++;
                        shell.CloseModal(false);
                    });
                    shell.ShowModal(first);
                    Later(() => shell.CloseModal(false));
                    shell.ShowModal(new FormProbe());
                    Later(() =>
                    {
                        var visible = Assert.Single(UiThread.Find<System.Windows.Controls.TextBox>(window).Where(v => v.IsVisible));
                        Assert.Same(original, visible);
                        Assert.Equal("Правка", visible.Text);
                        Assert.Equal(0, loadedAgain);
                        shell.CloseModal(false);
                    });
                    shell.ShowModal(first);
                }
                UiThread.DoEvents();
                Assert.Empty(stack.Children);
            }
            finally { window.Close(); }
        });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Замена_окна_сохраняет_формы_до_завершения_операции(bool withParent)
        => UiThread.Run(() =>
        {
            var shell = new ShellHost();
            var parent = withParent ? new object() : null;
            var stack = new OverlayStack { Host = shell };
            stack.SetBinding(OverlayStack.TopProperty, new Binding(nameof(ShellHost.DisplayedOverlayContent)) { Source = shell });
            void CloseLater() => Application.Current.Dispatcher.BeginInvoke(new Action(() => shell.CloseModal(false)), DispatcherPriority.Background);
            void Run()
            {
                using (shell.RetainModalPresentation())
                {
                    var first = new object();
                    CloseLater();
                    shell.ShowModal(first);
                    Assert.Same(parent, shell.OverlayContent);
                    Assert.Same(first, shell.DisplayedOverlayContent);
                    Assert.True(shell.IsModalActive);
                    Assert.False(shell.IsModalPresentationReady);
                    UiThread.DoEvents();
                    var layers = stack.Children.Count;

                    var second = new object();
                    Application.Current.Dispatcher.BeginInvoke(new Action(() =>
                    {
                        Assert.Same(second, shell.DisplayedOverlayContent);
                        Assert.True(shell.IsModalPresentationReady);
                        Assert.Equal(layers + 1, stack.Children.Count);
                        Assert.Single(stack.Children.OfType<System.Windows.Controls.ContentControl>().Where(c => c.Visibility == Visibility.Visible));
                        // Настоящее вложенное окно возвращает к текущему действию, не к прежнему варианту.
                        CloseLater();
                        shell.ShowModal(new object());
                        Assert.Same(second, shell.DisplayedOverlayContent);
                        shell.CloseModal(false);
                    }), DispatcherPriority.Background);
                    shell.ShowModal(second);
                    Assert.Same(parent, shell.OverlayContent);
                    Assert.Same(second, shell.DisplayedOverlayContent);
                    Assert.DoesNotContain(first, shell.Overlays);

                    var firstHost = stack.Children.OfType<System.Windows.Controls.ContentControl>().Single(c => ReferenceEquals(c.Content, first));
                    Application.Current.Dispatcher.BeginInvoke(new Action(() =>
                    {
                        Assert.Same(firstHost, stack.Children.OfType<System.Windows.Controls.ContentControl>().Single(c => ReferenceEquals(c.Content, first)));
                        Assert.Equal(Visibility.Visible, firstHost.Visibility);
                        Assert.Equal(layers + 1, stack.Children.Count);
                        shell.CloseModal(false);
                    }), DispatcherPriority.Background);
                    shell.ShowModal(first);
                }

                Assert.Same(parent, shell.DisplayedOverlayContent);
                Assert.True(shell.IsModalPresentationReady);
                if (withParent) shell.CloseModal(false);
            }

            if (withParent)
            {
                Application.Current.Dispatcher.BeginInvoke(new Action(Run), DispatcherPriority.Background);
                shell.ShowModal(parent!);
            }
            else Run();
            UiThread.DoEvents();
            Assert.False(shell.IsModalActive);
            Assert.Empty(stack.Children);
        });
}
