using System;
using System.ComponentModel;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using AL.Services;
using AL.ViewModels;
using Xunit;

namespace AL.Tests;

/// <summary>
/// ТЕСТ 78 (найдено пользователем, 22.09.2026). Поле «Основная валюта» под словарём «Валюты» в
/// дереве «Справочника объектов»: стоило уйти с ветки «Валюта» на другую и вернуться – поле
/// показывало пустоту, а значение параметра сбрасывалось. Уход с ветки прячет поле и опустошает
/// список выбора; редактируемый ComboBox при смене списка стирает свой текст, и пустота уходила
/// в параметр по потере фокуса.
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
        public bool ShowElementaryIcon { get; set; }
        public bool ShowSimpleIcon { get; set; }
        public bool ShowNonPlannedIcon { get; set; }
        public bool ShowUserTypeIcon { get; set; }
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

    [Fact]
    public void Уход_с_ветки_Валюта_и_возврат_не_сбрасывают_основную_валюту()
    {
        var dialog = new Dialog();
        var state = new State { CurrentSubjectId = _db.Me };

        UiThread.Run(() =>
        {
            var vm = new ReferenceNavViewModel(_db.Repo, dialog, new Shell(),
                "Справочник объектов", "Справочник объектов", () => null!)
            {
                OpensAsPage = true,
                Currency = new SystemParametersViewModel(state, _db.Repo, dialog)
            };

            var view = new AL.Views.ReferenceNavView { DataContext = vm };
            var window = new Window { Content = view, Width = 1200, Height = 800 };
            window.Show();
            window.Activate();
            vm.Load();
            Pump();

            try
            {
                TreeViewItem Item(string name) => UiThread.Find<TreeViewItem>(view)
                    .First(t => t.DataContext is ObjectHistoryNode n && n.Name == name);

                void Select(string name)
                {
                    var item = Item(name);
                    item.Focus();
                    item.IsSelected = true;
                    Pump();
                }

                Item("Название").IsExpanded = true;
                Pump();

                ComboBox Box() => UiThread.Find<ComboBox>(view).First(c => c.Name == "MainCurrencyBox");

                Select("Валюта");
                Assert.Equal("Рубли", Box().Text);

                // Курсор побывал в поле – как у человека, который смотрел на валюту, – и ушёл
                // на другую ветку дерева.
                Box().Focus();
                Pump();
                Select("Название");
                Select("Валюта");

                Assert.Equal("Рубли", Box().Text);
                Assert.Equal("Рубли", UserSettings.Current.MainCurrency);
                Assert.Equal("Рубли", vm.Currency!.MainCurrency);
            }
            finally
            {
                window.Close();
            }
        });
    }

    /// <summary>
    /// ПЕРЕХОД ПО МЕНЮ: представление дерева ОДНО на справочники объектов и субъектов (шаблон
    /// переиспользуется, меняется DataContext), и на каждом переходе дерево перечитывается
    /// (MainViewModel.Navigate → Load). У дерева субъектов модели параметров нет – поле и список
    /// пропадают, а по возврату к объектам поле должно снова показать «Рубли».
    /// </summary>
    [Fact]
    public void Переход_на_другой_справочник_и_обратно_не_сбрасывает_основную_валюту()
    {
        var dialog = new Dialog();
        var state = new State { CurrentSubjectId = _db.Me };

        UiThread.Run(() =>
        {
            var objects = new ReferenceNavViewModel(_db.Repo, dialog, new Shell(),
                "Справочник объектов", "Справочник объектов", () => null!)
            {
                OpensAsPage = true,
                Currency = new SystemParametersViewModel(state, _db.Repo, dialog)
            };
            var subjects = new ReferenceNavViewModel(_db.Repo, dialog, new Shell(),
                "Справочник субъектов", "Справочник субъектов", () => null!)
            {
                OpensAsPage = true
            };

            var view = new AL.Views.ReferenceNavView { DataContext = objects };
            var window = new Window { Content = view, Width = 1200, Height = 800 };
            window.Show();
            window.Activate();
            objects.Load();
            Pump();

            try
            {
                TreeViewItem Item(string name) => UiThread.Find<TreeViewItem>(view)
                    .First(t => t.DataContext is ObjectHistoryNode n && n.Name == name);

                void Select(string name)
                {
                    var item = Item(name);
                    item.Focus();
                    item.IsSelected = true;
                    Pump();
                }

                ComboBox Box() => UiThread.Find<ComboBox>(view).First(c => c.Name == "MainCurrencyBox");

                Item("Название").IsExpanded = true;
                Pump();
                Select("Валюта");
                Assert.Equal("Рубли", Box().Text);

                // «Справочник субъектов» → «Справочник объектов» (как в MainViewModel.Navigate).
                subjects.Load();
                view.DataContext = subjects;
                Pump();
                objects.Load();
                view.DataContext = objects;
                Pump();

                // Ветка «Валюта» осталась выбранной (Load хранит путь); поле показано.
                Assert.True(objects.ShowMainCurrencyEditor);
                Assert.Equal("Рубли", Box().Text);
                Assert.Equal("Рубли", UserSettings.Current.MainCurrency);

                // И после повторного выбора ветки – тоже.
                Item("Название").IsExpanded = true;
                Pump();
                Select("Название");
                Select("Валюта");
                Assert.Equal("Рубли", Box().Text);
                Assert.Equal("Рубли", UserSettings.Current.MainCurrency);
            }
            finally
            {
                window.Close();
            }
        });
    }

    /// <summary>
    /// ВОЗВРАТ НА СТРАНИЦУ С ДРУГОГО ОКНА («Поставщики объекта» → «Справочник объектов»):
    /// представление создаётся ЗАНОВО, а ветка «Валюта» уже выбрана и список валют уже прочитан.
    /// Тогда список ставится раньше текста, текст «Рубли» находит себя в списке и становится
    /// ВЫБРАННЫМ элементом; уход на другую ветку опустошает список – WPF снимает выбор и стирает
    /// текст, а по возврату поле пусто (и пустота ушла бы в параметр по потере фокуса).
    /// </summary>
    [Fact]
    public void Новое_представление_с_выбранной_Валютой_и_прогулка_по_дереву()
    {
        var dialog = new Dialog();
        var state = new State { CurrentSubjectId = _db.Me };

        UiThread.Run(() =>
        {
            var vm = new ReferenceNavViewModel(_db.Repo, dialog, new Shell(),
                "Справочник объектов", "Справочник объектов", () => null!)
            {
                OpensAsPage = true,
                Currency = new SystemParametersViewModel(state, _db.Repo, dialog)
            };

            var host = new ContentControl();
            var window = new Window { Content = host, Width = 1200, Height = 800 };
            window.Show();
            window.Activate();

            try
            {
                AL.Views.ReferenceNavView Show()
                {
                    var view = new AL.Views.ReferenceNavView { DataContext = vm };
                    host.Content = view;
                    vm.Load();
                    Pump();
                    return view;
                }

                TreeViewItem Item(AL.Views.ReferenceNavView view, string name) => UiThread.Find<TreeViewItem>(view)
                    .First(t => t.DataContext is ObjectHistoryNode n && n.Name == name);

                void Select(AL.Views.ReferenceNavView view, string name)
                {
                    var item = Item(view, name);
                    item.Focus();
                    item.IsSelected = true;
                    Pump();
                }

                ComboBox Box(AL.Views.ReferenceNavView view)
                    => UiThread.Find<ComboBox>(view).First(c => c.Name == "MainCurrencyBox");

                var first = Show();
                Item(first, "Название").IsExpanded = true;
                Pump();
                Select(first, "Валюта");
                Assert.Equal("Рубли", Box(first).Text);

                // Ушли на другую страницу и вернулись: новое представление, ветка та же.
                host.Content = null;
                Pump();
                var second = Show();
                Assert.True(vm.ShowMainCurrencyEditor);
                Assert.Equal("Рубли", Box(second).Text);

                // Прогулка по дереву вверх и вниз – и обратно на «Валюту».
                Box(second).Focus();
                Pump();
                Select(second, "Название");
                Select(second, "Цена");
                Select(second, "Валюта");

                Assert.Equal("Рубли", Box(second).Text);
                Assert.Equal("Рубли", vm.Currency!.MainCurrency);
                Assert.Equal("Рубли", UserSettings.Current.MainCurrency);
            }
            finally
            {
                window.Close();
            }
        });
    }
}
