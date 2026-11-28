using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Markup;
using System.Xml.Linq;
using AL.ViewModels;
using Xunit;

namespace AL.Tests;

/// <summary>
/// ТЕСТ 166 (решения пользователя, 06.10.2026): подписи разделов меню – с клавишами раздела
/// («I. Действия с объектами (Ctrl+№)» …). С 07.10.2026 (решение пользователя) подписи клавиш сняты: «I. Действия», «II. Отчёты», «III. Настройка».
/// </summary>
[Collection("Настройки программы")]
public sealed class MenuSectionKeysTests : IDisposable
{
    private readonly TestBase _db;
    private readonly MainHost _host;

    public MenuSectionKeysTests()
    {
        _db = new TestBase();
        _host = new MainHost(_db);
    }

    public void Dispose()
    {
        _host.Dispose();
        _db.Dispose();
    }

    [Fact]
    public void Разделы_меню_с_клавишами()
        => UiThread.Run(() =>
        {
            var main = _host.Main;
            Assert.Equal("I. Действия", main.Nodes[0].MenuTitle);
            // С 28.10.2026 «Отчёты» – снова свой раздел (решение пользователя).
            Assert.Equal(3, main.Nodes.Count);
            Assert.Equal("II. Отчёты", main.Nodes[1].MenuTitle);
            Assert.Equal("III. Настройка", main.Nodes[2].MenuTitle);
        });

    [Theory]
    [InlineData(0, "Alt")]
    [InlineData(1, "Ctrl+Shift")]
    [InlineData(2, "Ctrl+Alt")]
    public void Подсказки_пунктов_показывают_клавиши_и_сохраняют_причину_недоступности(int section, string modifier)
        => UiThread.Run(() =>
        {
            var root = new DirectoryInfo(AppContext.BaseDirectory);
            while (root is not null && !File.Exists(Path.Combine(root.FullName, "src", "AL", "Views", "MainWindow.xaml")))
                root = root.Parent;
            var document = XDocument.Load(Path.Combine(root!.FullName, "src", "AL", "Views", "MainWindow.xaml"));
            XNamespace p = "http://schemas.microsoft.com/winfx/2006/xaml/presentation";
            XNamespace x = "http://schemas.microsoft.com/winfx/2006/xaml";
            var markup = new XElement(document.Descendants(p + "Style").Single(e => (string?)e.Attribute(x + "Key") == "TreeNode"));
            // Проверяем настоящий стиль меню; обработчики мыши принадлежат MainWindow и здесь не нужны.
            markup.Descendants(p + "EventSetter").Remove();
            var resources = new XElement(p + "ResourceDictionary", new XAttribute(XNamespace.Xmlns + "x", x), markup);
            var style = (Style)((ResourceDictionary)XamlReader.Parse(resources.ToString()))["TreeNode"];
            var nodes = _host.Main.Nodes[section].Children;
            var entries = nodes.Select(n => new TreeViewItem { DataContext = n, Header = n.MenuTitle, Style = style }).ToArray();
            var list = new StackPanel();
            foreach (var entry in entries) list.Children.Add(entry);
            var window = new Window { Content = list, Width = 500, Height = 350,
                Left = -10000, Top = -10000, ShowActivated = false, ShowInTaskbar = false };
            try
            {
                window.Show();
                UiThread.DoEvents();
                window.UpdateLayout();
                for (var i = 0; i < nodes.Count; i++)
                {
                    var key = $"{modifier}+{i + 1}";
                    Assert.StartsWith(key, Assert.IsType<string>(entries[i].ToolTip));
                    nodes[i].DimmedTip = "Проверка недоступного пункта";
                    nodes[i].IsDimmed = true;
                    UiThread.DoEvents();
                    Assert.False(entries[i].IsEnabled);
                    Assert.True(ToolTipService.GetShowOnDisabled(entries[i]));
                    Assert.Equal(key + "\nПроверка недоступного пункта", entries[i].ToolTip);
                    nodes[i].IsDimmed = false;
                    UiThread.DoEvents();
                    Assert.Equal(key, entries[i].ToolTip);
                    Assert.True(entries[i].IsEnabled);
                }
            }
            finally { window.Close(); }
        });
}
