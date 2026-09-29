using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using AL.Data;
using AL.Services;
using AL.ViewModels;
using Xunit;
using Xunit.Abstractions;

namespace AL.Tests;

/// <summary>
/// ТЕСТ ПОЛЬЗОВАТЕЛЯ № 44 (16.09.2026). Синхронизация таблиц. В первых окнах операций, где две
/// таблицы — верхняя (список объектов) и нижняя (выбор объектов), — изменить ширину столбца в
/// верхней таблице:
/// а) в нижней таблице ширина того же столбца меняется так же.
///
/// Окна перебираются все; две таблицы — у тех, что выбирают объекты в нижнюю таблицу
/// (IsMergeable). Край столбца тянется настоящей ручкой заголовка, как мышью: сперва шире, затем
/// уже. Проверяются ВСЕ столбцы верхней таблицы — значковые, текстовые, числовые и свойства
/// справочника. Ширины и режимы окон запоминаются в настройках программы — тест возвращает
/// прежние записи.
/// </summary>
[Collection("Настройки программы")]
public sealed class ChosenWidthSyncTests : IDisposable
{
    private readonly TestBase _db;
    private readonly ITestOutputHelper _out;
    private readonly DateTime _t0 = new(2026, 1, 1, 10, 0, 0);
    private int _step;
    private readonly Dictionary<string, Dictionary<string, double>> _widths;
    private readonly Dictionary<string, bool> _forms;
    private readonly Dictionary<string, int> _views;

    public ChosenWidthSyncTests(ITestOutputHelper output)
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
        return _db.Repo.GetObjectsInfo(_db.LiveObjectIds()).Where(i => i.Name.Trim() == name).Max(i => i.Id);
    }

    private void Merge(string name, bool mix, params int[] ids)
    {
        var m = _t0.AddMinutes(++_step);
        _db.Repo.MergeObjectParts(ids.Select(i => new MergePartInput(i, true, null, null, null)).ToList(),
            m, m, name, new Dictionary<string, object?>(), null, NoValues, NoValues, NoValues,
            mix: mix, newSum: null, newQty: mix ? 0 : 1, newMass: mix ? 15d : null);
    }

    private void Data()
    {
        foreach (var property in new[] { "Сорт", "Марка" })
        {
            _db.Repo.AddTextColumn(new ReferenceTableOptions
            {
                TableName = "Справочник объектов", IdColumn = "ID", UniqueColumn = property
            }, property);
        }

        Add("Болт", qty: 5);
        Add("Гайка", qty: 3);
        Add("Песок", mass: 10d);
        Merge("Узел", false, Add("Винт", qty: 1), Add("Шайба", qty: 1));
        Merge("Смесь", true, Add("Мел", mass: 3d), Add("Известь", mass: 2d));
        Add("Гвоздь", qty: 4, operation: DateTime.Today.AddDays(9).AddHours(12));
    }

    private static readonly string[] FirstWindows =
    {
        // «Добавить» — справочник объектов в режиме выбора: прежде нижняя таблица не получала
        // столбцов свойств (Фт, Сч, Вщ) и ширины не следовали за верхней (замечено пользователем).
        "1. Добавить",
        "2. Собрать", "3. Разрезать", "4. Разделить", "5. Разобрать", "6. Сплавить",
        "8. Разложить", "9. Изменить", "10. Актуализировать", "11. Передать", "12. Обменять",
        "13. Одолжить", "14. Удалить", "15. Рабочее время",
        "Составные части", "Вещественный состав", "История объекта", "Поставщики объекта"
    };

    /// <summary>Открыть окно в режиме «Таблица».</summary>
    private object Open(string window)
    {
        if (window == "1. Добавить")
        {
            var catalog = new ObjectsRefViewModel(Microsoft.Extensions.Options.Options.Create(_db.DbOptions), _db.Repo, _dialog, _shell);
            catalog.Load();
            catalog.IsFormMode = false;
            return new AddOperationViewModel(catalog, _db.Repo, NewState(), _dialog, _shell);
        }

        var vm = OpenObjects(window);
        vm.Activate();
        vm.IsFormMode = false;
        return vm;
    }

    private CurrentObjectsViewModel OpenObjects(string window) => window switch
    {
        "2. Собрать" => new MergeObjectsViewModel(_db.Repo, NewState(), _dialog, _shell),
        "3. Разрезать" => new SplitObjectsViewModel(_db.Repo, NewState(), _dialog, _shell),
        "4. Разделить" => new DivideObjectsViewModel(_db.Repo, NewState(), _dialog, _shell),
        "5. Разобрать" => new DisassembleObjectsViewModel(_db.Repo, NewState(), _dialog, _shell),
        "6. Сплавить" => new MixObjectsViewModel(_db.Repo, NewState(), _dialog, _shell),
        "8. Разложить" => new DecomposeObjectsViewModel(_db.Repo, NewState(), _dialog, _shell),
        "9. Изменить" => new ModifyObjectsViewModel(_db.Repo, NewState(), _dialog, _shell),
        "10. Актуализировать" => new ActualizeObjectsViewModel(_db.Repo, NewState(), _dialog, _shell),
        "11. Передать" => new TransferObjectsViewModel(_db.Repo, NewState(), _dialog, _shell),
        "12. Обменять" => new ExchangeObjectsViewModel(_db.Repo, NewState(), _dialog, _shell),
        "13. Одолжить" => new LendObjectsViewModel(_db.Repo, NewState(), _dialog, _shell),
        "14. Удалить" => new DeleteObjectsViewModel(_db.Repo, NewState(), _dialog, _shell),
        "15. Рабочее время" => new WorkTimeObjectsViewModel(_db.Repo, NewState(), _dialog, _shell),
        "Составные части" => new ComplectObjectsViewModel(_db.Repo, NewState(), _dialog, _shell),
        "Вещественный состав" => new MaterialObjectsViewModel(_db.Repo, NewState(), _dialog, _shell),
        "История объекта" => new ObjectHistoryViewModel(_db.Repo, NewState(), _dialog, _shell),
        "Поставщики объекта" => new SupplierObjectsViewModel(_db.Repo, NewState(), _dialog, _shell),
        _ => throw new ArgumentOutOfRangeException(nameof(window))
    };

    [Fact]
    public void Тест44_ширина_столбца_нижней_таблицы_следует_за_верхней()
    {
        Data();
        var log = new List<string>();
        var failures = new List<string>();
        var twoTables = new List<string>();

        UiThread.Run(() =>
        {
            foreach (var window in FirstWindows)
            {
                var vm = Open(window);

                var win = new Window
                {
                    Width = 1400, Height = 900, Left = -3000, Top = 0, ShowInTaskbar = false,
                    WindowStyle = WindowStyle.None, Content = new ContentControl { Content = vm }
                };
                win.Show();
                try
                {
                    for (var i = 0; i < 6; i++) { UiThread.DoEvents(); win.UpdateLayout(); }

                    var grids = UiThread.Find<DataGrid>(win).ToList();
                    var upper = grids.FirstOrDefault(g => g.Name == "Grid" && g.IsVisible);
                    var lower = grids.FirstOrDefault(g => g.Name == "ChosenGrid" && g.IsVisible);
                    if (upper is null || lower is null)
                    {
                        log.Add($"«{window}»: одна таблица");
                        continue;
                    }

                    twoTables.Add(window);
                    var sv = (ScrollViewer)upper.Template.FindName("DG_ScrollViewer", upper);

                    // Все столбцы верхней таблицы по порядку показа.
                    var columns = upper.Columns.Where(c => c.Visibility == Visibility.Visible && c.CanUserResize)
                        .OrderBy(c => c.DisplayIndex).ToList();

                    string Mismatch(string when)
                    {
                        var bad = new List<string>();
                        foreach (var up in columns)
                        {
                            var index = upper.Columns.IndexOf(up);
                            if (index >= lower.Columns.Count)
                            {
                                bad.Add($"«{up.Header}» — в нижней нет столбца");
                                continue;
                            }

                            var down = lower.Columns[index];
                            if (Math.Abs(up.ActualWidth - down.ActualWidth) > 1)
                            {
                                bad.Add($"«{up.Header}» {up.ActualWidth:0} ≠ {down.ActualWidth:0}");
                            }
                        }

                        return bad.Count == 0 ? string.Empty : $"{when}: {string.Join(", ", bad)}";
                    }

                    var start = Mismatch("при открытии");
                    if (start.Length > 0)
                    {
                        failures.Add($"«{window}» {start}");
                    }

                    foreach (var column in columns)
                    {
                        // До ручки столбца надо докрутить: за краем окна её не ухватить.
                        var header = UiThread.Find<DataGridColumnHeader>(upper).FirstOrDefault(h => ReferenceEquals(h.Column, column));
                        if (header is null)
                        {
                            sv.ScrollToRightEnd();
                            for (var i = 0; i < 3; i++) { UiThread.DoEvents(); win.UpdateLayout(); }
                            header = UiThread.Find<DataGridColumnHeader>(upper).First(h => ReferenceEquals(h.Column, column));
                        }

                        var gripper = (Thumb)header.Template.FindName("PART_RightHeaderGripper", header);
                        var before = column.ActualWidth;

                        foreach (var (delta, what) in new[] { (30.0, "шире"), (-20.0, "уже") })
                        {
                            gripper.RaiseEvent(new DragStartedEventArgs(0, 0));
                            gripper.RaiseEvent(new DragDeltaEventArgs(delta, 0));
                            gripper.RaiseEvent(new DragCompletedEventArgs(0, 0, false));
                            for (var i = 0; i < 3; i++) { UiThread.DoEvents(); win.UpdateLayout(); }

                            var mismatch = Mismatch($"«{column.Header}» {what}");
                            if (mismatch.Length > 0)
                            {
                                failures.Add($"«{window}» {mismatch}");
                            }
                        }

                        if (Math.Abs(column.ActualWidth - before) < 1)
                        {
                            failures.Add($"«{window}»: ширина «{column.Header}» в верхней таблице не изменилась");
                        }
                    }

                    log.Add($"«{window}»: две таблицы, проверено столбцов {columns.Count}: "
                            + string.Join(", ", columns.Select(c =>
                                $"{c.Header} {c.ActualWidth:0}/{lower.Columns.ElementAtOrDefault(upper.Columns.IndexOf(c))?.ActualWidth:0}")));
                }
                finally
                {
                    win.Close();
                }
            }
        });

        foreach (var line in log)
        {
            _out.WriteLine(line);
        }

        Assert.True(twoTables.Count > 0, "не нашлось ни одного окна с двумя таблицами");
        Assert.True(failures.Count == 0, string.Join("; ", failures));
    }
}
