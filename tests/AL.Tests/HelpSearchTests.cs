using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using AL.Services;
using AL.ViewModels;
using AL.Views;
using Xunit;

namespace AL.Tests;

[Collection("Настройки программы")]
public sealed class HelpSearchTests
{
    [Fact]
    public void Поиск_только_в_главе_сохраняет_разметку_и_очищается_при_переходе()
    {
        var target = HelpCatalog.Articles[1];
        var article = new HelpArticle("Проверка", new[] { "Первый абзац", "Сос\u0001тав\u0002ной отчёт" }, new[] { target.Title });
        var vm = new HelpViewModel(new MainHost.ShellStub(), article) { SearchText = "  СОСТАВНОЙ  " };
        Assert.Equal(article.Body[1], Assert.Single(vm.Body));
        Assert.Empty(vm.Links);
        Assert.False(vm.NothingFound);

        vm.SearchText = target.Body[0].Replace("\u0001", string.Empty).Replace("\u0002", string.Empty);
        Assert.Empty(vm.Body); // содержимое соседней главы в поиск не входит
        Assert.Empty(vm.Links);
        Assert.True(vm.NothingFound);

        vm.SearchText = target.Title;
        var link = Assert.Single(vm.Links);
        Assert.True(vm.HasLinks);
        vm.OpenCommand.Execute(link);
        Assert.Same(target, vm.Current);
        Assert.Equal(string.Empty, vm.SearchText);
        Assert.Equal(target.Body, vm.Body);
        vm.BackCommand.Execute(null);
        Assert.Same(article, vm.Current);
        Assert.Equal(article.Body, vm.Body);

        vm.SearchText = "нет такого текста";
        vm.ClearSearchCommand.Execute(null);
        Assert.False(vm.HasSearchText);
        Assert.False(vm.NothingFound);
        Assert.Equal(article.Body, vm.Body);
        Assert.Single(vm.Links);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Стандартный_поиск_очистка_и_CtrlF_работают_в_окне_и_на_странице(bool landing)
        => UiThread.Run(() =>
        {
            var article = HelpCatalog.Articles[0];
            UserControl view = landing ? new HelpLandingView { Topic = article.Title }
                : new HelpView { DataContext = new HelpViewModel(new MainHost.ShellStub(), article) };
            var model = landing
                ? Assert.IsAssignableFrom<HelpSearchViewModel>(((FrameworkElement)view.FindName("Root")).DataContext)
                : Assert.IsAssignableFrom<HelpSearchViewModel>(view.DataContext);
            var window = new Window { Content = view, Width = 1000, Height = 700, ShowActivated = false,
                ShowInTaskbar = false, Left = -10000, Top = -10000, WindowStartupLocation = WindowStartupLocation.Manual };
            window.Show();
            UiThread.DoEvents();
            try
            {
                var original = model.Body.ToArray();
                var box = (TextBox)view.FindName("SearchBox");
                box.Text = "zzzz_no_such_help_text_zzzz";
                box.GetBindingExpression(TextBox.TextProperty)!.UpdateSource();
                UiThread.DoEvents();
                Assert.Equal(box.Text, model.SearchText);
                Assert.True(model.NothingFound);
                Assert.True(SearchFocus.FocusIn(view));
                Assert.Same(box, FocusManager.GetFocusedElement(window));
                Assert.Equal(box.Text, box.SelectedText);
                Assert.Contains(UiThread.Find<TextBlock>(view), t => t.IsVisible && t.Text == Lang.T("Ничего не найдено."));

                var clear = Assert.Single(UiThread.Find<Button>(view), b => ReferenceEquals(b.Command, model.ClearSearchCommand));
                clear.Command.Execute(null);
                UiThread.DoEvents();
                Assert.Equal(string.Empty, box.Text);
                Assert.Equal(original, model.Body);
                Assert.False(model.NothingFound);

                if (view is HelpLandingView page)
                {
                    model.SearchText = "нет такого текста";
                    page.Topic = HelpCatalog.Articles[1].Title;
                    UiThread.DoEvents();
                    Assert.Equal(string.Empty, box.Text);
                    Assert.Equal(HelpCatalog.Articles[1].Body,
                        Assert.IsType<HelpLanding>(((FrameworkElement)page.FindName("Root")).DataContext).Body);
                }
            }
            finally { window.Close(); }
        });
}
