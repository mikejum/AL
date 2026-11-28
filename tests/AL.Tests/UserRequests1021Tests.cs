using System.Windows;
using System.Windows.Controls;
using AL.Data;
using AL.Services;
using AL.ViewModels;
using AL.Views;
using Microsoft.Extensions.Options;
using Xunit;

namespace AL.Tests;

/// <summary>Пожелания пользователя 21.10.2026 (вторые): полоска высоты в окнах действий, заголовок окна субъекта, ширина кнопки.</summary>
public sealed class UserRequests1021Tests : IDisposable
{
    private readonly TestBase _db = new();

    public void Dispose() => _db.Dispose();

    private static string SourceDir()
    {
        var dir = AppContext.BaseDirectory;
        while (dir is not null && !System.IO.File.Exists(System.IO.Path.Combine(dir, "src", "AL", "AL.csproj")))
        {
            dir = System.IO.Path.GetDirectoryName(dir);
        }

        return System.IO.Path.Combine(dir!, "src", "AL", "Views");
    }

    /// <summary>
    /// ТЕСТ 422: в окнах действий над нижней таблицей – полоска изменения высоты, общая с «1. Объекты» и «Детализацией» (HeightSplitter,
    /// шаблон SplitterGrip); ставится вложенным свойством views:HeightSplitter.Key на нижнее окно, высота запоминается между сеансами.
    /// </summary>
    [Fact]
    public void Тест422_полоска_высоты_в_окнах_действий()
    {
        foreach (var view in new[] { "MergeOperationView", "SplitOperationView", "DecomposeOperationView", "ModifyOperationView",
                     "DeleteOperationView", "ExchangeOperationView", "ManualExchangeView", "ManualDepartureView", "ActualizeOperationView",
                     "ActualizeDeleteView", "DoWorkOperationView", "UndoOperationView", "TabbedAddPanel" })
        {
            Assert.Contains("views:HeightSplitter.Key=", System.IO.File.ReadAllText(System.IO.Path.Combine(SourceDir(), view + ".xaml")));
        }

        UiThread.Run(() =>
        {
            // Сетка: Border > ScrollViewer – полоса в той же ячейке, в верхнем отступе рамки.
            var scroll = new ScrollViewer { MaxHeight = 200, Content = new Border { Height = 600 } };
            HeightSplitter.SetKey(scroll, "Тест 422: высота нижней таблицы");
            var frame = new Border { Margin = new Thickness(0, 12, 0, 0), Child = scroll };
            var grid = new Grid();
            grid.RowDefinitions.Add(new RowDefinition());
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            Grid.SetRow(frame, 1);
            grid.Children.Add(frame);

            // DockPanel («Исправить текст»): полоса – своим элементом над окном.
            var tabs = new TabControl { Margin = new Thickness(0, 14, 0, 0), MaxHeight = 240 };
            HeightSplitter.SetKey(tabs, "Тест 422: исправить");
            var dock = new DockPanel();
            DockPanel.SetDock(tabs, Dock.Bottom);
            dock.Children.Add(tabs);
            dock.Children.Add(new Border());

            var root = new StackPanel();
            var host = new Grid { Height = 500 };
            host.Children.Add(grid);
            root.Children.Add(host);
            root.Children.Add(new Grid { Height = 400, Children = { dock } });
            var window = new Window { Content = root, Width = 800, Height = 1000, ShowActivated = false,
                WindowStartupLocation = WindowStartupLocation.Manual, Left = -10000, Top = -10000 };
            window.Show();
            UiThread.DoEvents();
            try
            {
                var splitter = grid.Children.OfType<HeightSplitter>().Single();
                Assert.Same(scroll, splitter.Target);
                Assert.Equal(1, Grid.GetRow(splitter));
                Assert.Equal(VerticalAlignment.Top, splitter.VerticalAlignment);
                Assert.Equal("Тест 422: высота нижней таблицы", splitter.MemoryKey);

                var docked = dock.Children.OfType<HeightSplitter>().Single();
                Assert.Same(tabs, docked.Target);
                Assert.Equal(dock.Children.IndexOf(tabs) + 1, dock.Children.IndexOf(docked));
                Assert.Equal(Dock.Bottom, DockPanel.GetDock(docked));
            }
            finally
            {
                window.Close();
            }
        });
    }

    /// <summary>ТЕСТ 423: окно добавления субъекта – «Добавить субъекта «Свой» в справочник» (Свой, Чужой, Работник – по ярлыку).</summary>
    [Fact]
    public void Тест423_заголовок_добавления_субъекта()
    {
        UiThread.Run(() =>
        {
            var was = UserSettings.Current.SubjectsTab;
            try
            {
                var vm = new SubjectsViewModel(Options.Create(_db.DbOptions), _db.Repo, new MainHost.DialogStub(),
                    new MainHost.StateStub { CurrentSubjectId = _db.Me }, new MainHost.ShellStub());
                vm.SelectedSideTab = SubjectSide.OwnTab;
                Assert.Equal("Добавить субъекта «Свой» в справочник", vm.AddTitle);
                vm.SelectedSideTab = SubjectSide.OtherTab;
                Assert.Equal("Добавить субъекта «Чужой» в справочник", vm.AddTitle);
                vm.SelectedSideTab = SubjectSide.WorkerTab;
                Assert.Equal("Добавить субъекта «Работник» в справочник", vm.AddTitle);
            }
            finally
            {
                UserSettings.Current.SubjectsTab = was;
            }
        });
    }

    /// <summary>ТЕСТ 424: кнопка «Восстановить отчеты по умолчанию» – по ширине строки «Основная валюта» (рамки MainCurrencyFrame).</summary>
    [Fact]
    public void Тест424_ширина_кнопки_восстановить()
    {
        var xaml = System.IO.File.ReadAllText(System.IO.Path.Combine(SourceDir(), "SystemParametersView.xaml"));
        Assert.Matches(@"RestoreDefaultReportsCommand\}""\s+HorizontalAlignment=""Left"" Width=""\{Binding ActualWidth, ElementName=MainCurrencyFrame\}""", xaml);
    }
}
