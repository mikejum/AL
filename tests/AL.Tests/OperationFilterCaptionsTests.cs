using System.Windows;
using System.Windows.Controls;
using AL.ViewModels;
using AL.Views;
using Xunit;

namespace AL.Tests;

/// <summary>
/// ТЕСТ 229 (замечание пользователя, 11.10.2026): из отборов «Операций» пропали текстовые пояснения. В раскрытых
/// списках «Тип» и «Пл» были одни значки (подписи пустые), у «№» – одни цифры. Ожидается: в раскрытом списке каждого
/// отбора у пункта есть видимая подпись (у «Действия» и «№» – номер и название), а на кнопке – только значок или номер.
/// </summary>
[Collection("Настройки программы")]
public sealed class OperationFilterCaptionsTests : IDisposable
{
    private readonly TestBase _db = new();

    public void Dispose() => _db.Dispose();

    [Fact]
    public void Подписи_в_раскрытых_отборах_операций()
    {
        var failures = new List<string>();
        UiThread.Run(() =>
        {
            var vm = new CurrentOperationsViewModel(_db.Repo, new MainHost.StateStub { CurrentSubjectId = _db.Me },
                new MainHost.DialogStub(), new MainHost.ShellStub());
            var host = new ContentControl { Content = new CurrentOperationsView { DataContext = vm } };
            var win = new Window
            {
                Width = 1400, Height = 800, Left = -3000, Top = 0, ShowInTaskbar = false,
                WindowStyle = WindowStyle.None, Content = host
            };
            win.Show();
            try
            {
                for (var i = 0; i < 6; i++) { UiThread.DoEvents(); win.UpdateLayout(); }
                var filters = new[] { "Отбор по действию", "Отбор по номеру", "Отбор по типу", "Отбор: плановые" };
                foreach (var box in UiThread.Find<ComboBox>(host))
                {
                    var tip = box.ToolTip as string ?? string.Empty;
                    if (!filters.Any(f => tip.StartsWith(f, StringComparison.Ordinal)))
                    {
                        continue;
                    }

                    box.IsDropDownOpen = true;
                    for (var i = 0; i < 4; i++) { UiThread.DoEvents(); }
                    for (var k = 0; k < box.Items.Count; k++)
                    {
                        var item = (FrameworkElement)box.ItemContainerGenerator.ContainerFromIndex(k);
                        var words = UiThread.Find<TextBlock>(item)
                            .Where(t => t.IsVisible && t.Text.Any(char.IsLetter)).ToList();
                        if (words.Count == 0)
                        {
                            failures.Add($"{tip}: пункт {k} без подписи");
                        }
                    }

                    box.IsDropDownOpen = false;
                    UiThread.DoEvents();

                    // На кнопке подписи нет – полоса отбора остаётся узкой.
                    box.SelectedIndex = 1;
                    for (var i = 0; i < 3; i++) { UiThread.DoEvents(); win.UpdateLayout(); }
                    var shown = UiThread.Find<ContentPresenter>(box)
                        .SelectMany(p => UiThread.Find<TextBlock>(p))
                        .Where(t => t.IsVisible && t.Text.Any(char.IsLetter)).Select(t => t.Text).ToList();
                    if (shown.Count > 0)
                    {
                        failures.Add($"{tip}: на кнопке подпись «{string.Join(", ", shown)}»");
                    }

                    box.SelectedIndex = 0;
                    UiThread.DoEvents();
                }
            }
            finally
            {
                win.Close();
            }
        });
        Assert.True(failures.Count == 0, string.Join("\n", failures));
    }
}
