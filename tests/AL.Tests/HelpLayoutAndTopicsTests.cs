using System.Windows;
using System.Windows.Controls;
using AL.Services;
using AL.ViewModels;
using AL.Views;
using Xunit;

namespace AL.Tests;

[Collection("Настройки программы")]
public sealed class HelpLayoutAndTopicsTests
{
    private static Window Show(FrameworkElement view, double width)
    {
        var window = new Window { Content = view, Width = width, Height = 750,
            ShowActivated = false, ShowInTaskbar = false, Left = -10000, Top = -10000 };
        window.Show();
        UiThread.DoEvents();
        return window;
    }

    [Theory]
    [InlineData(false, "ru")]
    [InlineData(true, "ru")]
    [InlineData(false, "en")]
    [InlineData(true, "en")]
    public void Текст_помощи_занимает_ширину_поля_и_следует_за_размером_окна(bool landing, string language)
        => UiThread.Run(() =>
        {
            var previous = Lang.Code;
            try
            {
                Lang.Set(language);
                var article = HelpCatalog.Articles[0];
                UserControl view = landing ? new HelpLandingView { Topic = article.Title }
                    : new HelpView { DataContext = new HelpViewModel(new MainHost.ShellStub(), article) };
                var window = Show(view, 1600);
                try
                {
                    var scroller = (ScrollViewer)view.FindName("Scroller");
                    var body = Assert.Single(UiThread.Find<ItemsControl>(view), c =>
                        c.GetBindingExpression(ItemsControl.ItemsSourceProperty)?.ParentBinding.Path.Path == "Body");
                    foreach (var width in new[] { 1600d, 800d, 1800d })
                    {
                        window.Width = width;
                        UiThread.DoEvents();
                        var available = scroller.ActualWidth - scroller.Padding.Left - scroller.Padding.Right;
                        Assert.InRange(body.ActualWidth, available - 30, available);
                        var paragraph = UiThread.Find<TextBlock>(body).First(t => t.IsVisible);
                        Assert.Equal(TextWrapping.Wrap, paragraph.TextWrapping);
                        Assert.InRange(paragraph.ActualWidth, body.ActualWidth - 1, body.ActualWidth + 1);
                    }
                }
                finally { window.Close(); }
            }
            finally { Lang.Set(previous); }
        });

    [Theory]
    [InlineData("ru")]
    [InlineData("en")]
    public void Действия_Объекты_и_Операции_открывают_свои_главы(string language)
        => UiThread.Run(() =>
        {
            var previous = Lang.Code;
            try
            {
                Lang.Set(language);
                using var db = new TestBase();
                using var host = new MainHost(db);
                var actions = (OperationsViewModel)host.Main.Nodes[0];
                foreach (var (model, topic) in new[]
                {
                    ((NavItemViewModel)actions, "Действия"),
                    (actions.Objects, "Объекты в реальности и в Системе"),
                    (actions.OperationsHost, "Операции Системы"),
                })
                    Assert.Same(HelpCatalog.Find(topic), HelpCatalog.Find(model.HelpTopic));
                var section = new OperationsView { DataContext = actions };
                var sectionWindow = Show(section, 1200);
                try
                {
                    var landing = Assert.Single(UiThread.Find<HelpLandingView>(section));
                    Assert.Equal(actions.HelpTopic, landing.Topic);
                }
                finally { sectionWindow.Close(); }
                var objects = new CurrentObjectsView { DataContext = actions.Objects.Active };
                var objectsWindow = Show(objects, 1200);
                try
                {
                    var button = Assert.Single(UiThread.Find<HelpButton>(objects));
                    Assert.Equal(actions.Objects.HelpTopic, button.Topic);
                    Assert.Same(HelpCatalog.Find(actions.Objects.HelpTopic), HelpCatalog.Find(button.Topic));
                }
                finally { objectsWindow.Close(); }
                var about = new HelpLanding("О программе");
                var prices = HelpCatalog.Find("Цены и коэффициенты");
                Assert.Contains(about.Links, link => ReferenceEquals(prices, link.Target) && link.Text == prices!.Title);
                Assert.Equal(new[] { "Нулевой объект", "Объекты и действия с ними", "Фазы существования объекта",
                    "Операции Системы", "Кем выполнена операция" }, HelpCatalog.Ru[2].SeeAlso);
            }
            finally { Lang.Set(previous); }
        });
}
