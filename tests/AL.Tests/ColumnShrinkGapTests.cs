using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.ExceptionServices;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Threading;
using AL.Data;
using AL.Services;
using AL.ViewModels;
using Xunit;
using Xunit.Abstractions;

namespace AL.Tests;

/// <summary>
/// ОДИН ПОТОК ИНТЕРФЕЙСА НА ВСЕ ТЕСТЫ ОКОН. Приложение WPF заводится в процессе лишь однажды, и
/// живёт оно на своём потоке — туда и отправляется вся работа с окнами.
/// </summary>
internal static class UiThread
{
    private static readonly Lazy<Dispatcher> Lazy = new(Start);

    private static Dispatcher Start()
    {
        Dispatcher? dispatcher = null;
        using var ready = new ManualResetEventSlim();
        var thread = new Thread(() =>
        {
            var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
            foreach (var d in new[] { "Theme", "Styles", "Templates" })
            {
                app.Resources.MergedDictionaries.Add(new ResourceDictionary
                {
                    Source = new Uri($"pack://application:,,,/AL;component/Resources/{d}.xaml")
                });
            }

            // То, что программа заводит при запуске для всех таблиц (App.OnStartup).
            AL.Views.ColumnResizeGap.Register();

            dispatcher = Dispatcher.CurrentDispatcher;
            ready.Set();
            Dispatcher.Run();
        })
        {
            IsBackground = true
        };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        ready.Wait();
        return dispatcher!;
    }

    public static void Run(Action action)
    {
        ExceptionDispatchInfo? error = null;
        Lazy.Value.Invoke(() =>
        {
            try
            {
                action();
            }
            catch (Exception ex)
            {
                error = ExceptionDispatchInfo.Capture(ex);
            }
        });
        error?.Throw();
    }

    /// <summary>Дать окну разложиться: прокачать очередь до простоя.</summary>
    public static void DoEvents()
    {
        var frame = new DispatcherFrame();
        Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.ContextIdle, new Action(() => frame.Continue = false));
        Dispatcher.PushFrame(frame);
    }

    public static IEnumerable<T> Find<T>(DependencyObject root) where T : DependencyObject
    {
        var n = VisualTreeHelper.GetChildrenCount(root);
        for (var i = 0; i < n; i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is T t)
            {
                yield return t;
            }

            foreach (var x in Find<T>(child))
            {
                yield return x;
            }
        }
    }
}

/// <summary>
/// ТЕСТ ПОЛЬЗОВАТЕЛЯ № 43 (16.09.2026). Во всех таблицах с режимом «Таблица» ухватить последний
/// столбец за правый край и уменьшить ширину:
/// а) столбец уменьшается, между ним и краем окна образуется промежуток;
/// НЕ ДОЛЖНО БЫТЬ: столбец сужается, а остальные «растягиваются» и промежутка нет.
///
/// Сбой проявлялся ПОСЛЕ ДОБАВЛЕНИЯ СВОЙСТВ ОБЪЕКТА (уточнение пользователя): столбцы переставали
/// помещаться в окно, таблица прокручивалась по горизонтали, и прокрученная до конца, при сужении
/// последнего столбца сдвигала прокрутку следом — правый край оставался у края окна. Поэтому в
/// справочник заводится несколько свойств, окно у́же суммы столбцов, таблица прокручена вправо.
///
/// Край тянется НАСТОЯЩЕЙ ручкой заголовка (события перетаскивания Thumb), как это делает мышь.
/// Ширины столбцов и режимы окон при этом запоминаются в настройках программы — тест возвращает
/// прежние записи.
/// </summary>
[Collection("Настройки программы")]
public sealed class ColumnShrinkGapTests : IDisposable
{
    private const double Step = -10;
    private const int Steps = 4;

    private readonly TestBase _db;
    private readonly ITestOutputHelper _out;
    private readonly DateTime _t0 = new(2026, 1, 1, 10, 0, 0);
    private int _step;
    private readonly Dictionary<string, Dictionary<string, double>> _widths;
    private readonly Dictionary<string, bool> _forms;
    private readonly Dictionary<string, int> _views;

    public ColumnShrinkGapTests(ITestOutputHelper output)
    {
        _db = new TestBase();
        _out = output;
        AppClock.UseSystemTime = true;
        _widths = UserSettings.Current.ColumnWidthsByReport.ToDictionary(kv => kv.Key, kv => new Dictionary<string, double>(kv.Value));
        _forms = new Dictionary<string, bool>(UserSettings.Current.FormModeByReport);
        _views = new Dictionary<string, int>(UserSettings.Current.ViewModeByReport);
    }

    public void Dispose()
    {
        UserSettings.Current.ColumnWidthsByReport = _widths;
        UserSettings.Current.FormModeByReport = _forms;
        UserSettings.Current.ViewModeByReport = _views;
        UserSettings.Current.Save();
        _db.Dispose();
    }

    private static readonly IReadOnlyList<PhaseValueData> NoValues = Array.Empty<PhaseValueData>();

    // ---------------- заглушки окружения окна ----------------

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
        public event System.ComponentModel.PropertyChangedEventHandler? PropertyChanged { add { } remove { } }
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
        public bool ShowWorkTime { get; set; } = true;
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

    private readonly Dialog _dialog = new();
    private readonly Shell _shell = new();
    private IAppState NewState() => new State { CurrentSubjectId = _db.Me };

    // ---------------- данные ----------------

    private int CatalogRef(string name)
        => _db.Repo.FindId("Справочник объектов", "Название", name) is { } id
            ? Convert.ToInt32(id)
            : _db.Repo.InsertReturningId("Справочник объектов", new Dictionary<string, object?> { ["Название"] = name });

    private int Add(string name, int? qty = null, double? mass = null, DateTime? operation = null)
    {
        var m = _t0.AddMinutes(++_step);
        _db.Repo.AddObjectsWithMerge(_db.Me, null, m,
            new[] { new ObjectAddData(CatalogRef(name), operation ?? m, qty, mass, null) }, NoValues, NoValues);
        return Id(name);
    }

    private int Id(string name)
        => _db.Repo.GetObjectsInfo(_db.LiveObjectIds()).Where(i => i.Name.Trim() == name && i.SubjectId == _db.Me).Max(i => i.Id);

    private int Merge(string name, bool mix, params int[] ids)
    {
        var m = _t0.AddMinutes(++_step);
        _db.Repo.MergeObjectParts(ids.Select(i => new MergePartInput(i, true, null, null, null)).ToList(),
            m, m, name, new Dictionary<string, object?>(), null, NoValues, NoValues, NoValues,
            mix: mix, newSum: null, newQty: mix ? 0 : 1, newMass: mix ? 15d : null);
        return Id(name);
    }

    /// <summary>Объекты всех видов и свойства справочника — столбцов больше, чем помещается в окно.</summary>
    private void Data()
    {
        foreach (var property in new[] { "Сорт", "Марка", "Производитель", "Страна", "Цвет", "Артикул" })
        {
            _db.Repo.AddTextColumn(new ReferenceTableOptions
            {
                TableName = "Справочник объектов", IdColumn = "ID", UniqueColumn = property
            }, property);
        }

        Add("Болт", qty: 5);
        Add("Гайка", qty: 3);
        Add("Песок", mass: 10d);
        Add("Глина", mass: 5d);
        Merge("Узел", false, Add("Винт", qty: 1), Add("Шайба", qty: 1));
        Merge("Смесь", true, Add("Мел", mass: 3d), Add("Известь", mass: 2d));
        Add("Гвоздь", qty: 4, operation: DateTime.Today.AddDays(9).AddHours(12));
    }

    // ---------------- окна ----------------

    public static IEnumerable<object[]> Windows => new[]
    {
        "1: Собрать", "1: Разрезать", "1: Разделить", "1: Разобрать", "1: Сплавить", "1: Разложить",
        "1: Изменить", "1: Актуализировать", "1: Передать", "1: Обменять", "1: Одолжить", "1: Удалить", "1: Рабочее время",
        "Текущие объекты", "Плановые объекты", "Все объекты", "Текущие операции", "Справочник объектов",
        "Составные части", "Вещественный состав", "История объекта", "Поставщики объекта",
        "2: Собрать", "2: Сплавить", "2: Разрезать", "2: Разделить", "2: Разобрать", "2: Разложить",
        "2: Изменить", "2: Обменять", "2: Удалить", "2: Рабочее время",
        // Исправлены по итогам теста (решение пользователя, 16.09.2026): у «Умолчаний» последний
        // столбец не сужался (минимум 200), у «Актуализировать» «Название» тянулось на всю ширину.
        "Умолчания", "2: Актуализировать"
    }.Select(w => new object[] { w });

    private object Open(string window)
    {
        switch (window)
        {
            case "1: Собрать": return new MergeObjectsViewModel(_db.Repo, NewState(), _dialog, _shell);
            case "1: Разрезать": return new SplitObjectsViewModel(_db.Repo, NewState(), _dialog, _shell);
            case "1: Разделить": return new DivideObjectsViewModel(_db.Repo, NewState(), _dialog, _shell);
            case "1: Разобрать": return new DisassembleObjectsViewModel(_db.Repo, NewState(), _dialog, _shell);
            case "1: Сплавить": return new MixObjectsViewModel(_db.Repo, NewState(), _dialog, _shell);
            case "1: Разложить": return new DecomposeObjectsViewModel(_db.Repo, NewState(), _dialog, _shell);
            case "1: Изменить": return new ModifyObjectsViewModel(_db.Repo, NewState(), _dialog, _shell);
            case "1: Актуализировать": return new ActualizeObjectsViewModel(_db.Repo, NewState(), _dialog, _shell);
            case "1: Передать": return new TransferObjectsViewModel(_db.Repo, NewState(), _dialog, _shell);
            case "1: Обменять": return new ExchangeObjectsViewModel(_db.Repo, NewState(), _dialog, _shell);
            case "1: Одолжить": return new LendObjectsViewModel(_db.Repo, NewState(), _dialog, _shell);
            case "1: Удалить": return new DeleteObjectsViewModel(_db.Repo, NewState(), _dialog, _shell);
            case "1: Рабочее время": return new WorkTimeObjectsViewModel(_db.Repo, NewState(), _dialog, _shell);
            case "Текущие объекты": return new CurrentObjectsViewModel(_db.Repo, NewState(), _dialog, _shell);
            case "Плановые объекты": return new FutureObjectsViewModel(_db.Repo, NewState(), _dialog, _shell);
            case "Все объекты": return new AllObjectsViewModel(_db.Repo, NewState(), _dialog, _shell);
            case "Текущие операции": return new CurrentOperationsViewModel(_db.Repo, NewState(), _dialog, _shell);
            case "Справочник объектов":
                return new ObjectsRefViewModel(Microsoft.Extensions.Options.Options.Create(_db.DbOptions), _db.Repo, _dialog, _shell);
            case "Составные части": return new ComplectObjectsViewModel(_db.Repo, NewState(), _dialog, _shell);
            case "Вещественный состав": return new MaterialObjectsViewModel(_db.Repo, NewState(), _dialog, _shell);
            case "История объекта": return new ObjectHistoryViewModel(_db.Repo, NewState(), _dialog, _shell);
            case "Поставщики объекта": return new SupplierObjectsViewModel(_db.Repo, NewState(), _dialog, _shell);
            case "2: Собрать": return new MergeOperationViewModel(_db.Repo, NewState(), _dialog, _shell, new[] { Id("Болт"), Id("Гайка") });
            case "2: Сплавить": return new MergeOperationViewModel(_db.Repo, NewState(), _dialog, _shell, new[] { Id("Песок"), Id("Глина") }, true);
            case "2: Разрезать": return new SplitOperationViewModel(_db.Repo, NewState(), _dialog, _shell, Id("Песок"));
            case "2: Разделить": return new SplitOperationViewModel(_db.Repo, NewState(), _dialog, _shell, Id("Болт"), true);
            case "2: Разобрать":
            {
                var root = _db.Repo.GetObjectHistory(Id("Узел"), false, 10, new[] { 3, 4, 6, 7, 8 })!;
                return new DisassembleOperationViewModel(_db.Repo, _dialog, _shell, root,
                    new List<(ComplectRow, IReadOnlyList<int>)> { (new ComplectRow(root.Children[0]), new[] { 0 }) });
            }
            case "2: Разложить":
            {
                var alloy = Id("Смесь");
                var input = _db.Repo.GetMaterialComposition(alloy).Parts.Select((p, i) => new DecomposePartInput(
                    p.ObjectRef, p.Name, p.Mass, null, Chosen: i == 0, Quantity: p.Quantity, SourceId: p.SourceId)).ToList();
                return new DecomposeOperationViewModel(_db.Repo, NewState(), _dialog, _shell, alloy, input);
            }
            case "2: Изменить": return new ModifyOperationViewModel(_db.Repo, NewState(), _dialog, _shell, new[] { Id("Болт") });
            case "2: Обменять":
                return new ExchangeOperationViewModel(_db.Repo, _dialog, _shell, _db.Me, "Я сам",
                    _db.AddSubject("Павел", own: true), "Павел", new[] { Id("Болт") }, Array.Empty<int>(), operationNumber: 12);
            case "2: Удалить": return new DeleteOperationViewModel(_db.Repo, NewState(), _dialog, _shell, new[] { Id("Болт") });
            case "2: Рабочее время": return new WorkTimeOperationViewModel(_db.Repo, NewState(), _dialog, _shell, new[] { Id("Болт") });
            case "Умолчания": return new DefaultsViewModel(_db.Repo, _dialog);
            case "2: Актуализировать":
                return new ActualizeOperationViewModel(_db.Repo, NewState(), _dialog, _shell, new[] { Id("Гвоздь") });
            default: throw new ArgumentOutOfRangeException(nameof(window));
        }
    }

    [Theory]
    [MemberData(nameof(Windows))]
    public void Тест43_при_сужении_последнего_столбца_справа_промежуток(string window)
    {
        Data();
        var log = new List<string>();
        var failures = new List<string>();
        var checkedGrids = 0;

        UiThread.Run(() =>
        {
            var vm = Open(window);
            var type = vm.GetType();
            var loaded = (type.GetMethod("Activate", Type.EmptyTypes) ?? type.GetMethod("Load", Type.EmptyTypes))?.Invoke(vm, null);
            Assert.True(loaded is not false, $"«{window}»: окно не открылось");

            // Режим «Таблица» у всех частей окна.
            foreach (var p in type.GetProperties().Where(p => p.Name.EndsWith("IsFormMode") && p.CanWrite && p.PropertyType == typeof(bool)))
            {
                p.SetValue(vm, false);
            }

            // Окно у́же суммы столбцов — как после добавления свойств объекта.
            var win = new Window
            {
                Width = 1000, Height = 900, Left = -3000, Top = 0, ShowInTaskbar = false,
                WindowStyle = WindowStyle.None, Content = new ContentControl { Content = vm }
            };
            win.Show();
            try
            {
                for (var i = 0; i < 6; i++) { UiThread.DoEvents(); win.UpdateLayout(); }

                // Таблицы вторых окон лежат на ярлыках «Было»/«Станет» — проходим каждый ярлык.
                var tab = type.GetProperty("ActiveTab");
                var tabs = tab is { CanWrite: true } && tab.PropertyType == typeof(int) ? new[] { 0, 1, 2 } : new[] { -1 };
                var seen = new HashSet<DataGrid>();
                foreach (var t in tabs)
                {
                if (t >= 0)
                {
                    tab!.SetValue(vm, t);
                    for (var i = 0; i < 4; i++) { UiThread.DoEvents(); win.UpdateLayout(); }
                }

                foreach (var grid in UiThread.Find<DataGrid>(win).Where(g => g.IsVisible && g.CanUserResizeColumns && seen.Add(g)).ToList())
                {
                    var cols = grid.Columns.Where(c => c.Visibility == Visibility.Visible).OrderBy(c => c.DisplayIndex).ToList();

                    // Таблицы «Поле / Значение» (режим «Форма» и свойства операции) растягивают
                    // значение на всю ширину — они не таблицы режима «Таблица».
                    if (cols.Count < 2 || !cols[^1].CanUserResize || cols.Any(c => c.Width.IsStar))
                    {
                        continue;
                    }

                    checkedGrids++;
                    var sv = (ScrollViewer)grid.Template.FindName("DG_ScrollViewer", grid);
                    sv.ScrollToRightEnd();
                    for (var i = 0; i < 3; i++) { UiThread.DoEvents(); win.UpdateLayout(); }

                    var header = UiThread.Find<DataGridColumnHeader>(grid).First(h => ReferenceEquals(h.Column, cols[^1]));
                    var gripper = (Thumb)header.Template.FindName("PART_RightHeaderGripper", header);

                    double Gap() => sv.ViewportWidth - header.TranslatePoint(new Point(header.ActualWidth, 0), sv).X;

                    var before = cols.Select(c => c.ActualWidth).ToList();
                    var gapBefore = Gap();
                    var overflow = sv.ScrollableWidth > 0;

                    // Ухватили правый край последнего столбца и потянули влево — как мышью.
                    gripper.RaiseEvent(new DragStartedEventArgs(0, 0));
                    for (var s = 0; s < Steps; s++)
                    {
                        gripper.RaiseEvent(new DragDeltaEventArgs(Step, 0));
                        UiThread.DoEvents();
                        win.UpdateLayout();
                    }

                    gripper.RaiseEvent(new DragCompletedEventArgs(0, 0, false));
                    for (var i = 0; i < 3; i++) { UiThread.DoEvents(); win.UpdateLayout(); }

                    var after = cols.Select(c => c.ActualWidth).ToList();
                    var shrunk = before[^1] - after[^1];
                    var others = after.Take(after.Count - 1).Sum() - before.Take(before.Count - 1).Sum();
                    var gapAfter = Gap();

                    log.Add($"«{window}» {grid.Name}: прокрутка {(overflow ? "есть" : "нет")}; последний у́же на {shrunk:0}, "
                            + $"прочие {others:+0;-0;0}; промежуток справа {gapBefore:0} → {gapAfter:0}");

                    // а) столбец уменьшился (он вправе упереться в наименьшую ширину раньше, чем
                    // кончится движение мыши, — но сузиться обязан)…
                    if (shrunk < 1)
                    {
                        failures.Add($"{grid.Name}: последний столбец не сузился");
                    }

                    // …за счёт себя, а не соседей…
                    if (Math.Abs(others) >= 1)
                    {
                        failures.Add($"{grid.Name}: прочие столбцы изменились на {others:0}");
                    }

                    // …и между ним и краем образовался промежуток на ту же величину.
                    if (gapAfter - gapBefore < shrunk - 1)
                    {
                        failures.Add($"{grid.Name}: промежуток справа {gapBefore:0} → {gapAfter:0}, ожидался рост на {shrunk:0}");
                    }

                    // ПРОРИСОВКА (замечено пользователем 16.09.2026): строки одной ширины. Поле
                    // справа, удерживающее прокрутку, у всех строк одно; а где прокрутки нет —
                    // его нет вовсе.
                    List<double> Pads() => UiThread.Find<DataGridRow>(grid).Select(r => r.Margin.Right).ToList();
                    var pads = Pads();
                    if (pads.Distinct().Count() > 1)
                    {
                        failures.Add($"{grid.Name}: строки разной ширины, поле справа {string.Join("/", pads.Distinct().Select(p => p.ToString("0")))}");
                    }

                    if (!overflow && pads.Any(p => p > 0.5))
                    {
                        failures.Add($"{grid.Name}: прокрутки нет, а у строк поле справа {pads.Max():0}");
                    }

                    // Прокрутили влево — промежуток ушёл с экрана, поле снимается.
                    sv.ScrollToLeftEnd();
                    for (var i = 0; i < 3; i++) { UiThread.DoEvents(); win.UpdateLayout(); }
                    if (Pads().Any(p => p > 0.5))
                    {
                        failures.Add($"{grid.Name}: после прокрутки влево у строк осталось поле {Pads().Max():0}");
                    }
                }
                }
            }
            finally
            {
                win.Close();
            }
        });

        foreach (var line in log)
        {
            _out.WriteLine(line);
        }

        Assert.True(checkedGrids > 0, $"«{window}»: не нашлось таблицы режима «Таблица»");
        Assert.True(failures.Count == 0, $"«{window}»: {string.Join("; ", failures)}");
    }
}
