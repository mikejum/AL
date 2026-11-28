using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using AL.ViewModels;
using AL.Views;
using Xunit;

namespace AL.Tests;

/// <summary>
/// ТЕСТ 456 (в ветке – 450; решения пользователя, 23.10.2026):
/// а) ручное выбытие (Ctrl+Delete) – ярлыки «Было» (вписываемый объект, открыт) и «Станет» (пустой), как «Было» у «Добавить»;
/// б) «Выполнить работу», окно сроков выбытия орудий – по умолчанию текущий момент; не будущий срок – сообщение
///    «Для орудия нужно указать предполагаемую (будущую) дату выбытия.» и операция не идёт (как «Назад»); будущий – принимается.
/// </summary>
[Collection("Настройки программы")]
public sealed class UserRequests1023Tests : IDisposable
{
    private readonly TestBase _db = new();

    public void Dispose() => _db.Dispose();

    [Fact]
    public void а_Ручное_выбытие_ярлыки_Было_и_пустой_Станет()
    {
        UiThread.Run(() =>
        {
            var vm = new ManualDepartureViewModel(_db.Repo, new MainHost.StateStub { CurrentSubjectId = _db.Me },
                new MainHost.DialogStub(), new MainHost.ShellStub());
            var view = new ManualDepartureView { DataContext = vm };
            var window = new Window { Content = view, Width = 1100, Height = 800, ShowActivated = false,
                WindowStartupLocation = WindowStartupLocation.Manual, Left = -10000, Top = -10000 };
            window.Show();
            UiThread.DoEvents();
            try
            {
                var tabs = (TabControl)view.FindName("Tabs");
                var headers = tabs.Items.Cast<TabItem>().Select(t => t.Header?.ToString()).ToArray();
                Assert.Equal(new[] { "Было", "Станет" }, headers);
                Assert.Equal(0, tabs.SelectedIndex);   // открыт «Было» – объект

                var objectGrid = (DataGrid)view.FindName("ObjectGrid");
                Assert.Same(objectGrid, Assert.Single(UiThread.Find<DataGrid>((DependencyObject)((TabItem)tabs.Items[0]).Content)));
                Assert.True(objectGrid.Items.Count > 0);

                var after = (TabItem)tabs.Items[1];
                tabs.SelectedItem = after;
                UiThread.DoEvents();
                var empty = Assert.Single(UiThread.Find<DataGrid>((DependencyObject)after.Content));
                Assert.Empty(empty.Items);
                Assert.Equal(new[] { "Поле", "Значение" }, empty.Columns.Select(c => c.Header?.ToString()).ToArray());
            }
            finally
            {
                window.Close();
            }
        });
    }

    [Theory]
    [InlineData(false)]   // текущий момент (по умолчанию) – отказ
    [InlineData(true)]    // будущий – принимается
    public void б_Срок_выбытия_орудия(bool future)
    {
        UiThread.Run(() =>
        {
            var dialog = new MainHost.DialogStub();
            var shell = new MainHost.ShellStub();
            string? shownDefault = null;
            shell.Answer = content =>
            {
                var panel = (TabbedAddPanel)content;
                var window = new Window { Content = panel, Width = 1100, Height = 800, ShowActivated = false,
                    WindowStartupLocation = WindowStartupLocation.Manual, Left = -10000, Top = -10000 };
                window.Show();
                UiThread.DoEvents();
                try
                {
                    var field = DateField(panel);
                    shownDefault = field.Value;
                    if (future)
                    {
                        field.Value = AL.Services.AppClock.Now.AddYears(1).ToString(WorkToolsViewModel.DateFormat);
                    }

                    ((Button)panel.FindName("OkButton")).RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
                    UiThread.DoEvents();
                }
                finally
                {
                    window.Close();
                }

                return null;
            };

            var vm = new WorkToolsViewModel(_db.Repo, new MainHost.StateStub { CurrentSubjectId = _db.Me }, dialog, shell);
            var tools = new List<WorkTool> { new(1, "Станок", false, null, null, null, false) };
            var result = vm.AskReserveDeadlines(tools);

            // По умолчанию – текущий момент (до минуты).
            Assert.True(DateTime.TryParseExact(shownDefault, WorkToolsViewModel.DateFormat, System.Globalization.CultureInfo.CurrentCulture,
                System.Globalization.DateTimeStyles.None, out var shown));
            Assert.True(Math.Abs((shown - AL.Services.AppClock.Now).TotalMinutes) < 2);

            if (future)
            {
                Assert.NotNull(result);
                Assert.True(result![0].ReserveUntil > AL.Services.AppClock.Now);
                Assert.DoesNotContain(WorkToolsViewModel.NoFutureDateMessage, dialog.Messages);
            }
            else
            {
                Assert.Null(result);   // как «Назад»
                Assert.Contains(WorkToolsViewModel.NoFutureDateMessage, dialog.Messages);
            }
        });
    }

    private static FieldEntry DateField(TabbedAddPanel panel)
        => UiThread.Find<DataGrid>(panel)
            .SelectMany(g => g.Items.OfType<object>())
            .OfType<FieldEntry>()
            .First(f => f.Name == "Срок выбытия");

}
