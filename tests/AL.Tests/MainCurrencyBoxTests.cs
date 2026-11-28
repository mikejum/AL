using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using AL.Services;
using AL.ViewModels;
using Xunit;

namespace AL.Tests;

/// <summary>
/// ТЕСТ 78. Поле «Основная валюта» – в «Параметрах системы» (решение пользователя, 07.10.2026; прежде – под словарём
/// валют в дереве, где и вскрылась ошибка 22.09.2026: уход с ветки стирал поле). Красная обводка, только выбор.
/// </summary>
[Collection("Настройки программы")]
public sealed class MainCurrencyBoxTests : IDisposable
{
    private readonly TestBase _db;
    private readonly string _wasCurrency;

    public MainCurrencyBoxTests()
    {
        _db = new TestBase();
        _wasCurrency = UserSettings.Current.MainCurrency;
        UserSettings.Current.MainCurrency = "Рубли";
    }

    public void Dispose()
    {
        UserSettings.Current.MainCurrency = _wasCurrency;
        UserSettings.Current.Save();
        _db.Dispose();
    }

    private sealed class Dialog : IDialogService
    {
        public void ShowMessage(string message, string title = "AL") { }
        public void ShowError(string message, string title = "Ошибка") { }
        public bool Confirm(string message, string title = "Подтверждение") => true;
        public string? Prompt(string message, string title = "AL", string initial = "") => null;
    }

    private sealed class Shell : IShellHost
    {
        public object? OverlayContent => null;
        public bool IsModalActive => false;
        public int ModalGeneration => 0;
        public bool IsMenuBlocked => false;
        public bool? ShowModal(object content, bool blocksMenu = true) => true;
        public void CloseModal(bool? result) { }
        public void CloseAllModals() { }
    }

    private sealed class State : IAppState
    {
        public event PropertyChangedEventHandler? PropertyChanged { add { } remove { } }
        public string CurrentSubjectName { get; set; } = "Я сам";
        public int? CurrentSubjectId { get; set; }
        public int? LastCounterpartyId { get; set; }
        public string LastCounterpartyName { get; set; } = string.Empty;
        public bool IncludeFutureInReports { get; set; }
        public bool ShowServiceRecords { get; set; }
        public bool AutoPrice { get; set; }
        public bool SyncWithCounterparties { get; set; }
        public bool AutoLoadMail { get; set; }
        public string WriteOffMethod { get; set; } = "ФИФО";
        public bool CompositionForSingleUnit { get; set; }
        public bool CreatePacketFields { get; set; }
        public bool RenameConflictingObjects { get; set; }
        public bool ShowWorkTime { get; set; }
        public int TreeDepth { get; set; } = 10;
        public bool UseSystemTime { get; set; } = true;
        public bool UseCustomTime { get; set; }
        public DateTime CustomNow { get; set; }
        public string CustomNowText { get; set; } = string.Empty;
    }

    private static void Pump(int times = 10)
    {
        for (var i = 0; i < times; i++)
        {
            UiThread.DoEvents();
        }
    }

    private static System.Windows.Media.Color BrushColor(System.Windows.Media.Brush? brush)
        => (brush as System.Windows.Media.SolidColorBrush)?.Color ?? default;

    [Fact]
    public void Текущий_момент_с_обоими_переключателями_и_датой_в_красной_рамке()
        => UiThread.Run(() =>
        {
            var (window, _, _) = OpenParameters(new Dialog());
            try
            {
                var view = (AL.Views.SystemParametersView)window.Content;
                view.Tabs.SelectedIndex = 1;
                Pump();
                var frame = (Border)view.FindName("CurrentMomentFrame");
                Assert.True(frame.IsVisible);
                Assert.True(frame.ActualWidth > 0 && frame.ActualHeight > 0);
                Assert.Equal(System.Windows.Media.Color.FromRgb(0xD3, 0x2F, 0x2F), BrushColor(frame.BorderBrush));
                Assert.Equal(new Thickness(3), frame.BorderThickness);
                Assert.Contains(UiThread.Find<TextBlock>(frame), t => t.Text == "Текущий момент");
                Assert.Equal(2, UiThread.Find<RadioButton>(frame).Count());
                Assert.Single(UiThread.Find<TextBox>(frame));
                Assert.Contains(UiThread.Find<TextBlock>(frame), t => t.Text == "дд-мм-гггг чч:мм");
            }
            finally { window.Close(); }
        });

    private (Window Window, ComboBox Box, SystemParametersViewModel Vm) OpenParameters(Dialog dialog)
    {
        var vm = new SystemParametersViewModel(new State { CurrentSubjectId = _db.Me }, _db.Repo, dialog);
        vm.OnOpened();
        var view = new AL.Views.SystemParametersView { DataContext = vm };
        var window = new Window { Content = view, Width = 1200, Height = 900, ShowActivated = false,
            WindowStartupLocation = WindowStartupLocation.Manual, Left = -10000, Top = -10000 };
        window.Show();
        Pump();
        view.Tabs.SelectedIndex = 0;   // основная валюта — на вкладке «Вычисления и интерфейс»
        Pump();
        return (window, UiThread.Find<ComboBox>(view).First(c => c.Name == "MainCurrencyBox"), vm);
    }

    /// <summary>
    /// а) ОСНОВНАЯ ВАЛЮТА – В «ПАРАМЕТРАХ СИСТЕМЫ» (решение пользователя, 07.10.2026): поле показывает «Рубли» выбранным
    /// элементом (на экране – элемент, не текст), только выбор, в красной обводке, как у «Очистить базу».
    /// </summary>
    [Fact]
    public void а_Поле_в_Параметрах_системы_рубли_в_красной_рамке()
        => UiThread.Run(() =>
        {
            var (window, box, _) = OpenParameters(new Dialog());
            try
            {
                Assert.False(box.IsEditable);
                Assert.Equal("Рубли", box.SelectedItem?.ToString());
                // Рамка – вокруг подписи и поля (07.10.2026).
                var frame = (System.Windows.Controls.Border)window.FindName("MainCurrencyFrame")
                            ?? UiThread.Find<System.Windows.Controls.Border>((DependencyObject)window.Content).First(b => b.Name == "MainCurrencyFrame");
                Assert.Equal(System.Windows.Media.Color.FromRgb(0xD3, 0x2F, 0x2F), BrushColor(frame.BorderBrush));
                Assert.Contains(UiThread.Find<TextBlock>(frame), t => t.Text == "Основная валюта:");
                Assert.Contains(box, UiThread.Find<ComboBox>(frame));
            }
            finally
            {
                window.Close();
            }
        });

    /// <summary>б) Выбор в поле (закрытие списка) меняет основную валюту; цен в базе нет – без вопросов.</summary>
    [Fact]
    public void б_Выбор_в_поле_меняет_основную_валюту()
        => UiThread.Run(() =>
        {
            _db.Repo.AddCurrencyToDictionary("Евро");
            var (window, box, vm) = OpenParameters(new Dialog());
            try
            {
                Assert.Contains("Евро", box.Items.Cast<object>().Select(o => o.ToString()));
                box.SelectedItem = "Евро";
                typeof(ComboBox).GetMethod("OnDropDownClosed",
                        System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!
                    .Invoke(box, new object[] { EventArgs.Empty });
                Pump();

                Assert.Equal("Евро", UserSettings.Current.MainCurrency);
                Assert.Equal("Евро", vm.MainCurrencyItem);
                Assert.Equal("Евро", box.SelectedItem?.ToString());
            }
            finally
            {
                window.Close();
            }
        });

    /// <summary>в) В дереве «Цен и коэффициентов» поля основной валюты больше нет (ветка «Валюта» – только словарь).</summary>
    [Fact]
    public void в_В_дереве_поля_нет()
        => UiThread.Run(() =>
        {
            var dialog = new Dialog();
            var vm = new ReferenceNavViewModel(_db.Repo, dialog, new Shell(),
                "Справочник объектов", "Справочник объектов", () => null!)
            {
                OpensAsPage = true,
                ObjectScope = AL.ViewModels.ObjectFieldsScope.Service,
                Currency = new SystemParametersViewModel(new State { CurrentSubjectId = _db.Me }, _db.Repo, dialog)
            };
            var view = new AL.Views.ReferenceNavView { DataContext = vm };
            var window = new Window { Content = view, Width = 1200, Height = 800, ShowActivated = false,
                WindowStartupLocation = WindowStartupLocation.Manual, Left = -10000, Top = -10000 };
            window.Show();
            try
            {
                vm.Load();
                Pump();
                var item = UiThread.Find<TreeViewItem>(view)
                    .First(t => t.DataContext is AL.ViewModels.ObjectHistoryNode n && n.Name == "Валюта");
                item.IsSelected = true;
                Pump();

                Assert.True(vm.IsCurrencyDictionary);
                Assert.DoesNotContain(UiThread.Find<ComboBox>(view), c => c.Name == "MainCurrencyBox");
            }
            finally
            {
                window.Close();
            }
        });
}
