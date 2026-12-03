using System.Collections.ObjectModel;
using System.Data;
using System.Globalization;
using System.Text;
using AL.Data;
using AL.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace AL.ViewModels;

/// <summary>
/// Базовый отчёт (только просмотр): загрузка данных, поиск, сортировка.
/// </summary>
public abstract partial class ReportViewModelBase : NavItemViewModel, IExportableView, IOnDemandPage
{
    protected readonly IReferenceRepository Repo;
    protected readonly IAppState AppState;
    protected readonly IDialogService Dialog;

    protected DataTable? Data;

    /// <summary>
    /// НАЗВАНИЕ ОПЕРАЦИИ БЕЗ НОМЕРА: «7. Расплавить» → «Расплавить». Берётся из
    /// <see cref="NavItemViewModel.Title"/>, чтобы не заводить второго источника имён —
    /// разойдись они, в заголовке окна стояло бы одно, а в меню другое.
    /// </summary>
    protected string OperationName
    {
        get
        {
            // ПО ПОДПИСИ МЕНЮ, а не по Title: у семи операций они различаются («Разрезать» —
            // «Разрезать на части», «Разобрать» — «Разобрать/Вынуть»…), и в заголовке окна
            // стояло бы одно слово, а в меню другое — ровно то, чего мы избегаем.
            var t = (MenuTitle ?? Title ?? string.Empty).Trim();
            // Номер – только ведущие цифры с точкой: точка внутри подписи («Добавить (Пл.+)») номером не считается (15.10.2026;
            // прежде заголовок выходил «…: +)»).
            var m = System.Text.RegularExpressions.Regex.Match(t, @"^\d+\.\s*");
            return m.Success && m.Length < t.Length ? t[m.Length..].Trim() : t;
        }
    }

    /// <summary>
    /// Заголовок ПЕРВОГО окна операции: «1. Выбрать текущий объект: Расплавить». Название
    /// операции в заголовке нужно потому, что окно выбора у всех операций одно и то же, и по
    /// одному «Выбрать текущий объект» не видно, что именно сейчас делается.
    /// </summary>
    ///
    /// ПЕРЕВОДИТСЯ ПО ЧАСТЯМ. Заголовок здесь СОБИРАЕТСЯ из номера, подписи шага и названия
    /// операции, и целиком в словаре его быть не может: сочетаний столько же, сколько
    /// операций. Поэтому переводим слагаемые — каждое из них в словаре есть.
    protected string Step(int number, string caption)
        => $"{number}. {AL.Services.Lang.T(caption)}: {AL.Services.Lang.T(OperationName)}";

    protected ReportViewModelBase(IReferenceRepository repo, IAppState appState, IDialogService dialog)
    {
        Repo = repo;
        AppState = appState;
        Dialog = dialog;
    }

    /// <summary>
    /// Общее состояние приложения для привязок разметки (настройки показа значков
    /// «по умолчанию» в столбцах). Ячейкам таблицы оно доступно через посредник
    /// <see cref="AL.Views.BindingProxy"/>.
    /// </summary>
    public IAppState AppSettings => AppState;

    [ObservableProperty]
    private DataView? _view;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSearchText))]
    private string _searchText = string.Empty;

    public bool HasSearchText => !string.IsNullOrEmpty(SearchText);

    [RelayCommand]
    private void ClearSearch() => SearchText = string.Empty;

    /// <summary>
    /// Сбросить ВСЕ фильтры отчёта к состоянию «без отбора»: строку поиска и все
    /// дополнительные отборы (значки, номера, дата-время). Общий приём для всех окон
    /// текущих объектов и операций — конкретные отборы обнуляет <see cref="ClearFilters"/>.
    /// </summary>
    [RelayCommand]
    private void ResetFilters()
    {
        SearchText = string.Empty;
        ClearFilters();
    }

    /// <summary>
    /// Обнулить дополнительные отборы отчёта (значки, номера, дата-время) и перечитать
    /// данные. Базовый отчёт своих отборов, кроме поиска, не имеет; переопределяется
    /// в окнах текущих объектов и операций.
    /// </summary>
    protected virtual void ClearFilters()
    {
    }

    partial void OnSearchTextChanged(string value) => ApplyFilter();

    /// <summary>
    /// Список не перечитывается: действие окна выбора выполняется правым меню, не будучи показанным (CurrentObjectsView.RunFromMenu), а
    /// таблица у окна выбора общая – чтение подменило бы строки показанного.
    /// </summary>
    public bool HoldLoad { get; set; }

    /// <summary>Загрузить/пересчитать отчёт.</summary>
    [RelayCommand]
    public void Load()
    {
        if (HoldLoad)
        {
            return;
        }

        _currentFieldsDirty = true;
        _currentFieldsPublished = false;

        // ВЫБОРКА ПО ЗАПРОСУ: не перечитываем. Только окно выбора, сменив действие, показывает общую таблицу (то, что видно и
        // было, – «ничего не происходит»), а не свою прежнюю.
        if (OnDemandBlocked)
        {
            if (Host is { SharedData: { } sharedTable } && !ReferenceEquals(Data, sharedTable))
            {
                Data = sharedTable;
                View = sharedTable.DefaultView;
            }

            return;
        }

        try
        {
            // Запись формы до перечитывания – по ключу (строки таблицы после чтения новые).
            // Удалённая строка (общая таблица окна выбора перезаполнена другим действием) полей не отдаёт – тест 176.
            var keptId = SelectedRow is { } kept && kept.Row.RowState != DataRowState.Detached && kept.Row.Table.Columns.Contains("ID")
                ? kept["ID"] : null;
            System.Data.DataTable? fresh;
            // ОДНИМ СОЕДИНЕНИЕМ (18.10.2026): чтение списка открывало 9 соединений на 8 запросов (~60 мс из ~90) – область
            // чтения одалживает одно на всё чтение. Список только читает.
            using (AL.Services.NavTiming.Scope("список: чтение и обработка"))
            using (Repo.ReadMemo())
            {
                fresh = BuildData();
            }

            // Замер перехода (07.10.2026, NavTiming): всё ниже, до конца загрузки.
            using var refill = AL.Services.NavTiming.Scope("список: перезаполнение, отбор, выделение");
            if (fresh is null)
            {
                Data = null;
                View = null;
                SelectedRow = null;
                OnPropertyChanged(nameof(RecordPosition));
                NotifyNavCommands();
                return;
            }

            // ОКНО ВЫБОРА ДЕЙСТВИЯ – ОДНА ТАБЛИЦА НА ВСЕ ДЕЙСТВИЯ (решение пользователя, 07.10.2026): смена действия
            // перезаполняет её на месте, как смена отбора, – сетка не получает новую таблицу и не строит столбцы заново
            // («смаргивание»). Другой набор столбцов (напр. «Контрагент» у сделок) – своя таблица, как прежде.
            if (Host is { SharedData: { } shared } && !ReferenceEquals(Data, shared) && HaveSameColumns(shared, fresh))
            {
                Data = shared;
                View = shared.DefaultView;
            }

            // СТРОКИ ТЕ ЖЕ – ТАБЛИЦУ НЕ ТРОГАЕМ (09.10.2026): перезаполнение (даже на месте) сбрасывает список у сетки, и она строит
            // все видимые строки заново (~25 мс строка) – при каждом заходе в окно, хотя показать нужно то же самое.
            var unchanged = false;
            if (Data is not null && HaveSameColumns(Data, fresh) && SameRows(Data, fresh))
            {
                // ничего: прежние строки (и отбор строкой поиска – он не менялся; заново применённый, он заставлял сетку
                // раскладывать все строки, ~240 мс при каждом заходе в окно выбора)
                unchanged = true;
            }
            else if (Data is not null && HaveSameColumns(Data, fresh) && RefillByDiff(Data, fresh))
            {
                // ПЕРЕЗАПОЛНЕНИЕ РАЗНИЦЕЙ (решение пользователя, 09.10.2026): лишние строки удалены, недостающие добавлены,
                // изменённые значения переписаны – совпавшие строки остаются теми же, и сетка их не строит заново.
                unchanged = true;
            }
            else if (Data is not null && HaveSameColumns(Data, fresh))
            {
                try
                {
                    // Обновляем строки в существующей таблице: DataView и колонки грида
                    // не пересоздаются, поэтому таблица не «мигает» пустой при перезагрузке.
                    //
                    // BeginLoadData/EndLoadData обязательны. Без них таблица привязана к
                    // гриду всё время перезаполнения: сначала он видит её пустой, потом
                    // строки добавляются по одной, и каждая вызывает пересчёт. На глаз
                    // это и есть «промаргивание недостроенной таблицы» — тем заметнее,
                    // чем больше строк. Между Begin и End уведомления и перестроение
                    // индексов отключены, поэтому грид получает одно обновление в конце.
                    Data.BeginLoadData();
                    try
                    {
                        Data.Rows.Clear();
                        foreach (DataRow r in fresh.Rows)
                        {
                            Data.ImportRow(r);
                        }

                        Data.AcceptChanges();
                    }
                    finally
                    {
                        Data.EndLoadData();
                    }
                }
                catch
                {
                    // Если обновление «на месте» сорвалось — заменяем таблицу целиком,
                    // чтобы отчёт не остался в сломанном состоянии до перекомпиляции.
                    Data = fresh;
                    View = Data.DefaultView;
                }
            }
            else
            {
                // Строки – прочитанное, без правок (служебные столбцы BuildData дописывает после загрузки, строки выходили
                // «изменёнными»): иначе следующий заход счёл бы их другими (SameRows) и перезаполнил таблицу (09.10.2026).
                fresh.AcceptChanges();
                Data = fresh;
                View = Data.DefaultView;
            }

            if (Host is { } chooser)
            {
                chooser.SharedData = Data;
            }

            // Отбор строкой поиска – только если он другой: таблица (и перезаполненная) его держит, а заново применённый он
            // заставлял сетку раскладывать все строки (~240 мс при каждом заходе в окно выбора).
            if (View?.RowFilter != FilterText())
            {
                ApplyFilter();
            }

            AL.Services.NavTiming.Note($"строк в списке {Data.Rows.Count}, показано {View?.Count ?? 0}, столбцов {Data.Columns.Count}");
            // В режиме «Форма» после перезагрузки сразу выделяем первую запись —
            // иначе форма остаётся пустой (например, при возврате в отчёт, который
            // уже находится в режиме формы: смена IsFormMode не срабатывает).
            // В форме перечитывание оставляет ТУ ЖЕ запись, если она ещё в списке (тест ReserveFocusTests:
            // прежде всегда первая – выбранная пользователем запись терялась).
            // Строки те же – прежнее выделение остаётся (сброс и повторный выбор заставляли сетку раскладываться заново).
            if (!(unchanged && (SelectedRow is null ? !(IsFormMode || IsIconMode) : SelectedRow.Row.Table == Data && SelectedRow.Row.RowState != DataRowState.Detached)))
            {
                SelectedRow = !(IsFormMode || IsIconMode) || View is not { Count: > 0 } ? null
                    : View.Cast<DataRowView>().FirstOrDefault(r => keptId is not (null or DBNull)
                        && r.Row.Table.Columns.Contains("ID") && Equals(r["ID"], keptId)) ?? View[0];
            }

            OnPropertyChanged(nameof(RecordPosition));
            NotifyNavCommands();

            // ПОСЛЕ КАЖДОЙ ЗАГРУЗКИ — крючок окна. Нужен переходам, которым надо выделить
            // определённую строку: список перечитывается и при открытии окна, и при смене
            // отбора, и всякий раз выделение снимается строкой выше (решение пользователя,
            // 12.09.2026: «Посмотреть резерв» выделения не показывал).
            RefreshCurrentFieldsForMode();
            AfterLoad();
        }
        catch (Exception ex)
        {
            // СООБЩЕНИЕ — ОТЛОЖЕННО, а не отсюда.
            //
            // Экраны отчётов строятся из обработчика «окно загружено», то есть ПОСРЕДИ
            // раскладки окна. Сообщение показывается встроенным окном, а оно останавливает
            // работу и ждёт ответа (вложенный цикл сообщений). Останавливать раскладку изнутри
            // неё самой нельзя: панель сообщения не успевает разместиться и нарисоваться, и
            // программа замирает намертво — на экране остаётся прежняя страница, а ответить
            // не на что. Откладываем показ до конца раскладки: к этому времени окно уже на
            // экране, и сообщение ведёт себя как обычно.
            var text = $"Не удалось построить отчёт «{Title}». {ex.Message}";
            var app = System.Windows.Application.Current;
            if (app is null)
            {
                Dialog.ShowError(text);
                return;
            }

            app.Dispatcher.BeginInvoke(new Action(() => Dialog.ShowError(text)),
                System.Windows.Threading.DispatcherPriority.Background);
        }
    }

    /// <summary>
    /// Окну есть что доделать после загрузки списка (по умолчанию — нечего). Списки объектов
    /// выделяют здесь строку, ради которой был переход.
    /// </summary>
    protected virtual void AfterLoad()
    {
    }

    public string ExportTitle => Title;

    /// <summary>
    /// Сохранить текущую таблицу (с учётом фильтра и сортировки) в файлы Access и Excel.
    /// </summary>
    public void ExportCurrent(string accessPath, string excelPath)
        => ExportHelper.Run(View, Title, Repo, Dialog, accessPath, excelPath);

    /// <summary>Совпадают ли колонки двух таблиц по количеству и именам (в порядке).</summary>
    /// <summary>Строки совпадают по порядку и значениям (столбцы уже совпали), у показанной нет правок (09.10.2026).</summary>
    private static bool SameRows(DataTable shown, DataTable fresh)
    {
        if (shown.Rows.Count != fresh.Rows.Count)
        {
            return false;
        }

        var columns = shown.Columns.Count;
        for (var r = 0; r < shown.Rows.Count; r++)
        {
            var a = shown.Rows[r];
            if (a.RowState != DataRowState.Unchanged)
            {
                return false;
            }

            var b = fresh.Rows[r];
            for (var c = 0; c < columns; c++)
            {
                if (!Equals(a[c], b[c]))
                {
                    return false;
                }
            }
        }

        return true;
    }

    /// <summary>Предел строк, удаляемых и добавляемых поштучно: больше – одним перезаполнением (событие на строку дороже сброса).</summary>
    private const int DiffLimit = 2000;

    /// <summary>
    /// ПЕРЕЗАПОЛНЕНИЕ РАЗНИЦЕЙ (решение пользователя, 09.10.2026; смена действия в окне выбора): строки, которых нет в прочитанном, –
    /// удалить, недостающие – добавить, у совпавших (по «ID») – переписать изменившиеся значения. Сетка получает поштучные
    /// извещения, а не сброс, и совпавшие строки на экране не строит заново (~17 мс строка). Нельзя – false, таблица не тронута
    /// (кроме сбоя посреди правки: тогда её перезаполнит обычный путь). Условия: ключ «ID» есть и уникален, правок нет, оставшиеся
    /// идут в прочитанном порядке. Новая строка встаёт на своё место (InsertAt; представление без сортировки этот порядок держит).
    /// </summary>
    private static bool RefillByDiff(DataTable shown, DataTable fresh)
    {
        var id = shown.Columns.IndexOf("ID");
        if (id < 0 || shown.Rows.Count == 0 || fresh.Rows.Count == 0)
        {
            return false;
        }

        var freshAt = new Dictionary<object, int>(fresh.Rows.Count);
        for (var i = 0; i < fresh.Rows.Count; i++)
        {
            if (fresh.Rows[i][id] is not { } key || key is DBNull || !freshAt.TryAdd(key, i))
            {
                return false;
            }
        }

        var shownRows = new Dictionary<object, DataRow>(shown.Rows.Count);
        var last = -1;
        var removed = 0;
        foreach (DataRow row in shown.Rows)
        {
            if (row.RowState != DataRowState.Unchanged || row[id] is not { } key || key is DBNull || !shownRows.TryAdd(key, row))
            {
                return false;
            }

            if (!freshAt.TryGetValue(key, out var at))
            {
                removed++;
            }
            else if (at < last)
            {
                return false;   // порядок оставшихся сменился
            }
            else
            {
                last = at;
            }
        }

        var kept = shown.Rows.Count - removed;
        var added = fresh.Rows.Count - kept;
        if (kept == 0 || removed + added > DiffLimit)
        {
            return false;   // общего нет либо разница велика – одно перезаполнение дешевле
        }

        try
        {
            for (var i = shown.Rows.Count - 1; i >= 0 && removed > 0; i--)
            {
                if (!freshAt.ContainsKey(shown.Rows[i][id]))
                {
                    shown.Rows.RemoveAt(i);
                    removed--;
                }
            }

            // Изменения принимаются ПОШТУЧНО: AcceptChanges всей таблицы пересобирает индексы и шлёт представлению сброс.
            var touched = new List<DataRow>();
            var columns = shown.Columns.Count;
            for (var i = 0; i < fresh.Rows.Count; i++)
            {
                var b = fresh.Rows[i];
                if (shownRows.TryGetValue(b[id], out var a))
                {
                    var editing = false;
                    try
                    {
                        for (var c = 0; c < columns; c++)
                        {
                            if (!Equals(a[c], b[c]))
                            {
                                if (!editing)
                                {
                                    a.BeginEdit();
                                    editing = true;
                                }
                                a[c] = b[c];
                            }
                        }
                        // Одно уведомление и пересчёт фильтра на строку, а не на каждое поле.
                        if (editing)
                        {
                            a.EndEdit();
                            touched.Add(a);
                        }
                    }
                    catch
                    {
                        if (editing) a.CancelEdit();
                        throw;
                    }
                }
                else
                {
                    // Строки до i уже на местах (лишние удалены, оставшиеся в прочитанном порядке).
                    var row = shown.NewRow();
                    row.ItemArray = b.ItemArray;
                    shown.Rows.InsertAt(row, i);
                    touched.Add(row);
                }
            }

            foreach (var row in touched)
            {
                row.AcceptChanges();
            }

            return true;
        }
        catch
        {
            return false;
        }
    }

    private static bool HaveSameColumns(DataTable a, DataTable b)
    {
        if (a.Columns.Count != b.Columns.Count)
        {
            return false;
        }

        for (var i = 0; i < a.Columns.Count; i++)
        {
            if (!string.Equals(a.Columns[i].ColumnName, b.Columns[i].ColumnName, StringComparison.Ordinal))
            {
                return false;
            }
        }

        return true;
    }

    // ==================== Режим формы и навигация ====================

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsTableMode))]
    [NotifyPropertyChangedFor(nameof(ViewModeCode))]
    private bool _isFormMode;

    /// <summary>
    /// РЕЖИМ «ИКОНКИ» (решение пользователя, 06.10.2026, попытка № 2; пока только «Все объекты» –
    /// <see cref="SupportsIconMode"/>): плитка круглых значков, как папки в Проводнике, название под значком,
    /// прочее – строкой состояния под полем иконок.
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsTableMode))]
    [NotifyPropertyChangedFor(nameof(ViewModeCode))]
    private bool _isIconMode;

    public bool IsTableMode => !IsFormMode && !IsIconMode;

    /// <summary>Есть ли у окна режим «Иконки».</summary>
    public virtual bool SupportsIconMode => false;

    /// <summary>Набор режимов переключателя (<see cref="AL.Views.ViewModeBox.Modes"/>).</summary>
    public string ViewModes => SupportsIconMode ? "0,1,4" : "0,1";

    public string ViewModesTip => SupportsIconMode ? "Режим просмотра: таблица, форма, иконки" : "Режим просмотра: таблица, форма";

    /// <summary>Код режима для переключателя: 0 – таблица, 1 – форма, 4 – иконки.</summary>
    public int ViewModeCode
    {
        get => IsIconMode ? 4 : IsFormMode ? 1 : 0;
        set
        {
            if (value == ViewModeCode)
            {
                return;
            }

            IsIconMode = value == 4 && SupportsIconMode;
            IsFormMode = value == 1;
        }
    }

    partial void OnIsIconModeChanged(bool value)
    {
        if (value)
        {
            IsFormMode = false;
            // Строке состояния нужен объект – как форме.
            if (SelectedRow is null && View is { Count: > 0 })
            {
                SelectedRow = View[0];
            }
        }

        if (value) RefreshCurrentFieldsForMode();

        UserSettings.Current.SetViewMode(SettingsKey, value ? 4 : 0);
        UserSettings.Current.Save();
    }

    [ObservableProperty]
    private DataRowView? _selectedRow;

    private readonly ObservableCollection<FieldEntry> _currentFields = new();
    private readonly List<FieldEntry> _selectedFields = new();
    private bool _currentFieldsDirty = true;
    private bool _currentFieldsPublished;

    /// <summary>Отложить подготовку скрытой формы; иконки получают поля без уведомлений коллекции формы.</summary>
    protected virtual bool DeferHiddenFormFields => false;

    protected IReadOnlyList<FieldEntry> SelectedFields
    {
        get { EnsureCurrentFieldsBuilt(); return _selectedFields; }
    }

    public ObservableCollection<FieldEntry> CurrentFields
    {
        get
        {
            EnsureCurrentFieldsBuilt();
            PublishCurrentFields();
            return _currentFields;
        }
    }

    public string RecordPosition
    {
        get
        {
            var total = View?.Count ?? 0;
            if (total == 0)
            {
                return "0 / 0";
            }

            var idx = CurrentIndex();
            return $"{(idx < 0 ? 0 : idx + 1)} / {total}";
        }
    }

    partial void OnIsFormModeChanged(bool value)
    {
        if (value)
        {
            IsIconMode = false;
        }

        if (value && SelectedRow is null && View is { Count: > 0 })
        {
            SelectedRow = View[0];
        }

        if (value) RefreshCurrentFieldsForMode();

        // Запоминаем режим просмотра (Таблица/Форма) между сеансами.
        UserSettings.Current.SetFormMode(SettingsKey, value);
        UserSettings.Current.Save();
    }

    private bool _activated;

    /// <summary>Первый ли это вход в отчёт в текущем сеансе (для инициализации фильтра).</summary>
    protected bool FirstActivation()
    {
        if (_activated)
        {
            return false;
        }

        _activated = true;
        return true;
    }

    /// <summary>Восстановить сохранённый режим просмотра (Таблица/Форма) для этого отчёта.</summary>
    protected void RestoreFormMode()
    {
        IsFormMode = UserSettings.Current.GetFormMode(SettingsKey, IsFormMode);
        // «Иконки» – отдельной памятью (FormModeByReport двухпозиционный): форма при них сохранена снятой.
        // «1. Объекты» открывается иконками при первом запуске; явный выбор режима уже
        // хранится по ключу и всегда имеет приоритет. Для остальных списков старое умолчание.
        var defaultMode = Host is ObjectChooserViewModel || GetType() == typeof(CurrentObjectsViewModel) ? 4 : 0;
        if (SupportsIconMode && !IsFormMode && UserSettings.Current.GetViewMode(SettingsKey, defaultMode) == 4)
        {
            IsIconMode = true;
        }
    }

    partial void OnSelectedRowChanged(DataRowView? value)
    {
        RebuildCurrentFields();
        OnPropertyChanged(nameof(RecordPosition));
        OnPropertyChanged(nameof(SelectedIsMoney));
        // Значок «Посмотреть резерв» доступен только на зарезервированной строке. Свойство
        // живёт в списках объектов (см. CurrentObjectsViewModel.SelectedIsReserved), и здесь
        // о нём достаточно сказать по имени: привязка разбирается по самому окну.
        OnPropertyChanged("SelectedIsReserved");
        // Значок извещения в списках объектов и операций зависит от выбранной строки.
        OnPropertyChanged("SelectedHasNotice");
        NotifyNavCommands();
    }

    /// <summary>
    /// ВЫБРАННАЯ СТРОКА — ДЕНЕЖНЫЙ ОБЪЕКТ. Тип объекта в базе не хранится, он выводится из
    /// числовых полей и приходит в таблицу служебным столбцом «ТипОбъекта» (0 — штучный,
    /// 1 — весовой, 2 — денежный) — тем самым, по которому рисуется значок в столбце «Тип».
    ///
    /// Нужен значку «Посмотреть валюту»: у неденежного объекта валюты нет, и значок притушен.
    /// В таблицах без этого столбца (справочники, отчёты) — всегда «нет».
    /// </summary>
    public bool SelectedIsMoney
    {
        get
        {
            if (SelectedRow is not { } row
                || !row.Row.Table.Columns.Contains("ТипОбъекта")
                || row["ТипОбъекта"] is null or System.DBNull)
            {
                return false;
            }

            try
            {
                return System.Convert.ToInt32(row["ТипОбъекта"]) == 2;
            }
            catch
            {
                return false;
            }
        }
    }

    [RelayCommand(CanExecute = nameof(CanGoBack))]
    private void FirstRecord() => MoveTo(0);

    [RelayCommand(CanExecute = nameof(CanGoBack))]
    private void PrevRecord() => MoveTo(CurrentIndex() - 1);

    [RelayCommand(CanExecute = nameof(CanGoForward))]
    private void NextRecord() => MoveTo(CurrentIndex() + 1);

    [RelayCommand(CanExecute = nameof(CanGoForward))]
    private void LastRecord() => MoveTo((View?.Count ?? 0) - 1);

    /// <summary>Есть ли запись ПЕРЕД текущей (иначе «Первая»/«Предыдущая» недоступны — притушены).
    /// При отсутствии выделения (idx = -1) кнопки активны: они выберут первую запись.</summary>
    private bool CanGoBack()
    {
        var total = View?.Count ?? 0;
        return total > 0 && CurrentIndex() != 0;
    }

    /// <summary>Есть ли запись ПОСЛЕ текущей (иначе «Следующая»/«Последняя» недоступны — притушены).</summary>
    private bool CanGoForward()
    {
        var total = View?.Count ?? 0;
        return total > 0 && CurrentIndex() != total - 1;
    }

    /// <summary>Пересчитать доступность кнопок навигации (после смены записи/данных/фильтра).</summary>
    private void NotifyNavCommands()
    {
        FirstRecordCommand.NotifyCanExecuteChanged();
        PrevRecordCommand.NotifyCanExecuteChanged();
        NextRecordCommand.NotifyCanExecuteChanged();
        LastRecordCommand.NotifyCanExecuteChanged();
    }

    private void MoveTo(int index)
    {
        if (View is null || View.Count == 0)
        {
            return;
        }

        index = Math.Clamp(index, 0, View.Count - 1);
        SelectedRow = View[index];
    }

    private int CurrentIndex()
    {
        if (View is null || SelectedRow is null)
        {
            return -1;
        }

        // DataView находит строку в своём индексе с учётом фильтра и сортировки.
        // Счётчик и четыре команды навигации вызывают этот метод при каждом выборе.
        return ((System.Collections.IList)View).IndexOf(SelectedRow);
    }

    /// <summary>
    /// КОНЕЦ ТОЙ ЖЕ МИНУТЫ. Поля отбора задают время с точностью до минуты, а моменты в базе
    /// пишутся с секундами: граница «по 14:07» без этого отсекала всё, что случилось в 14:07:01
    /// и позже. Если секунды в границе заданы явно, ничего не прибавляем. У самого края оси
    /// времени (31-12-9999) прибавлять нечего — возвращаем край.
    /// </summary>
    protected static DateTime EndOfMinute(DateTime moment)
    {
        if (moment.Second != 0 || moment.Millisecond != 0)
        {
            return moment;
        }

        // ТОЛЬКО ЦЕЛЫЕ СЕКУНДЫ. ACE (Access) долей секунды НЕ ХРАНИТ, и значение с
        // миллисекундами, отданное запросу параметром, он отвергает с «Data type mismatch in
        // criteria expression» — отчёт не строится вовсе. Во всей программе моменты
        // округляются до секунды или до минуты именно поэтому; здесь было .999 — и оба списка
        // операций перестали открываться.
        var rest = TimeSpan.FromSeconds(59);

        // Верхний край оси времени — тоже без долей секунды.
        var max = DateTime.MaxValue.AddTicks(-(DateTime.MaxValue.Ticks % TimeSpan.TicksPerSecond));
        return max - moment < rest ? max : moment + rest;
    }

    /// <summary>
    /// ВРЕМЯ ИЗ ПОЛЯ ОТБОРА — ТОЛЬКО «ЧЧ:ММ». Общий разбор промежутка понимает одинокое число
    /// как СУТКИ: набрав «13» (имея в виду час дня), пользователь сдвигал границу отбора на
    /// тринадцать суток вперёд — и в «текущих» появлялись плановые объекты на две недели
    /// вперёд, а в поле по-прежнему стояло «13». Не разобрали — возвращаем null, и зовущий
    /// сам решает, чем заменить.
    /// </summary>
    protected static TimeSpan? ParseClockTime(string? text)
    {
        var v = (text ?? string.Empty).Trim();
        if (v.Length == 0)
        {
            return null;
        }

        string[] formats = { @"hh\:mm", @"h\:mm", @"hh\:mm\:ss", @"h\:mm\:ss" };
        return TimeSpan.TryParseExact(v, formats, CultureInfo.InvariantCulture, out var t)
               && t >= TimeSpan.Zero && t < TimeSpan.FromDays(1)
            ? t
            : (TimeSpan?)null;
    }

    private void RebuildCurrentFields()
    {
        _currentFieldsDirty = true;
        _currentFieldsPublished = false;
        RefreshCurrentFieldsForMode();
    }

    private void RefreshCurrentFieldsForMode()
    {
        if (!DeferHiddenFormFields || IsFormMode || IsIconMode) EnsureCurrentFieldsBuilt();
        if (!DeferHiddenFormFields || IsFormMode) PublishCurrentFields();
    }

    private void EnsureCurrentFieldsBuilt()
    {
        if (!_currentFieldsDirty) return;
        BuildCurrentFields(SelectedRow);
        _currentFieldsDirty = false;
        AfterCurrentFieldsBuilt();
    }

    private void PublishCurrentFields()
    {
        if (_currentFieldsPublished) return;
        _currentFieldsPublished = true;
        _currentFields.Clear();
        foreach (var field in _selectedFields) _currentFields.Add(field);
    }

    /// <summary>Поля формы построены (строка состояния режима «Иконки» строится из них).</summary>
    protected virtual void AfterCurrentFieldsBuilt()
    {
    }

    private void BuildCurrentFields(DataRowView? row)
    {
        _selectedFields.Clear();
        if (Data is null || row is null)
        {
            return;
        }

        DataRow dr;
        try { dr = row.Row; } catch { return; }
        if (dr.RowState is DataRowState.Detached or DataRowState.Deleted)
        {
            return;
        }

        foreach (DataColumn col in Data.Columns)
        {
            if (string.Equals(col.ColumnName, "ID", StringComparison.OrdinalIgnoreCase)
                || (AL.Data.ServiceColumn.Is(col) && !ShowsServiceInForm(col))
                || HiddenInForm(col))
            {
                continue; // служебные столбцы (см. ServiceColumn) в форме не показываем
            }

            try
            {
                var entry = MapFormField(col, dr);
                if (entry is not null)
                {
                    _selectedFields.Add(entry);
                }
            }
            catch
            {
                // Проблемное поле пропускаем, чтобы не рушить всю форму.
            }
        }
    }

    /// <summary>
    /// СЛУЖЕБНЫЙ СТОЛБЕЦ, КОТОРЫЙ ФОРМЕ ВСЁ-ТАКИ НУЖЕН. Служебные столбцы (см. ServiceColumn)
    /// в форме не показываются: числом они ничего не говорят, а в таблице по ним рисуется
    /// значок. Исключение — те, для которых у формы ЕСТЬ свой значок: списки объектов так
    /// показывают «Тип» (штучный/весовой/денежный). Без этого крючка форма молчала бы о том,
    /// что таблица показывает столбцом.
    /// </summary>
    protected virtual bool ShowsServiceInForm(DataColumn col) => false;

    /// <summary>Столбец есть в данных, но окну не нужен (окна выбора действия: общий набор столбцов, см. CurrentObjectsViewModel).</summary>
    protected virtual bool HiddenInForm(DataColumn col) => false;

    /// <summary>
    /// Построить строку режима «Форма» для одного столбца. По умолчанию — название
    /// столбца как есть и текстовое значение. Отчёты переопределяют, чтобы давать
    /// полные названия и значки. Возврат null — столбец в форме не показывать.
    /// </summary>
    protected virtual FieldEntry? MapFormField(DataColumn col, DataRow dr)
        => new FieldEntry
        {
            Name = col.ColumnName,
            Value = FormatCell(col, dr[col.ColumnName])
        };

    /// <summary>
    /// Значение ячейки для режима «Форма». Как в режиме «Таблица»: числовой ноль —
    /// пусто; логическое false — пусто, true — «✓»; NULL — пусто.
    /// </summary>
    protected static string FormatCell(DataColumn col, object? v)
    {
        if (v is null or DBNull)
        {
            return string.Empty;
        }

        var t = col.DataType;

        if (t == typeof(bool))
        {
            return v is true ? "✓" : string.Empty;
        }

        if (IsNumeric(t))
        {
            try
            {
                if (Convert.ToDouble(v, System.Globalization.CultureInfo.InvariantCulture) == 0)
                {
                    return string.Empty;
                }
            }
            catch
            {
                // не число — покажем как есть
            }

            // Масса — не более четырёх знаков после запятой (столько же и хранится),
            // иначе в форму попадает длинный «хвост» двоичной дроби.
            // Показатели измерителей – с разделителем тысяч, как в отчётах (решение пользователя, 02.10.2026).
            var grouped = AL.Data.Measures.ByColumn(col.ColumnName) is not null;
            if (t == typeof(double) && v is double dv)
            {
                return Math.Round(dv, 4, MidpointRounding.AwayFromZero)
                    .ToString(grouped ? "#,##0.####" : "0.####", System.Globalization.CultureInfo.CurrentCulture);
            }

            if (grouped && (t == typeof(int) || t == typeof(long) || t == typeof(short)))
            {
                return Convert.ToInt64(v).ToString("#,##0", System.Globalization.CultureInfo.CurrentCulture);
            }
        }

        return v.ToString() ?? string.Empty;
    }

    private static bool IsNumeric(Type t) =>
        t == typeof(int) || t == typeof(long) || t == typeof(short) || t == typeof(byte) ||
        t == typeof(double) || t == typeof(float) || t == typeof(decimal) ||
        t == typeof(sbyte) || t == typeof(uint) || t == typeof(ulong) || t == typeof(ushort);

    /// <summary>Построить набор данных отчёта.</summary>
    protected abstract DataTable? BuildData();

    // ==================== Выборка по запросу («Показать») ====================

    /// <summary>
    /// ВЫБОРКА ПО ЗАПРОСУ (решение пользователя, 09.10.2026): флажок и кнопка «Показать» в шапке окна, состояние флажка – между
    /// сеансами (<see cref="UserSettings.LoadOnDemand"/>). Флажок снят – всё как прежде. Поставлен – таблица окна (списки
    /// объектов и операций окон выбора «Действий» и «Отчётов», <see cref="NavItemViewModel.SupportsOnDemand"/>) заполняется
    /// только по «Показать»: открытие, смена действия, строка поиска и отборы её не перечитывают и не фильтруют; уход на другой
    /// пункт и включение флажка её очищают (MainViewModel). Переход с целью («Посмотреть операцию», «Посмотреть резерв»,
    /// брошенные на пункт объекты) читает список сам – ему надо, что выделить (<see cref="DemandLoad"/>).
    /// </summary>
    public static bool LoadOnDemandMode => UserSettings.Current.LoadOnDemand;

    /// <summary>Чтение разрешено до конца текущей работы интерфейса (см. <see cref="DemandLoad"/>).</summary>
    private bool _demanded;

    /// <summary>Чтение и фильтрация не выполняются: режим «по запросу», а «Показать» не нажимали.</summary>
    protected bool OnDemandBlocked => SupportsOnDemand && LoadOnDemandMode && !_demanded;

    /// <summary>
    /// Разрешить чтение списка до простоя интерфейса: «Показать» и переходы с целью. До простоя, а не на одно чтение: переход
    /// перечитывает список не раз (момент, отборы, выделение).
    /// </summary>
    public void DemandLoad()
    {
        if (_demanded)
        {
            return;
        }

        _demanded = true;
        System.Windows.Threading.Dispatcher.CurrentDispatcher.BeginInvoke(
            System.Windows.Threading.DispatcherPriority.ApplicationIdle, new Action(() => _demanded = false));
    }

    /// <summary>«Показать»: прочитать список по нынешним отборам и строке поиска.</summary>
    public virtual void ShowOnDemand()
    {
        DemandLoad();
        Load();
    }

    /// <summary>Очистить таблицу (уход с пункта, включение флажка): столбцы остаются, строк нет.</summary>
    public void ClearForDemand()
    {
        if (Data is { } data)
        {
            data.Rows.Clear();
        }

        SelectedRow = null;
        OnPropertyChanged(nameof(RecordPosition));
        NotifyNavCommands();
    }

    protected void ApplyFilter()
    {
        if (View is null || Data is null || OnDemandBlocked)
        {
            return;
        }

        try
        {
            View.RowFilter = FilterText();
        }
        catch
        {
            View.RowFilter = string.Empty;
        }
        finally
        {
            SyncSelectionAfterFilter();
        }
    }

    /// <summary>Отбор строкой поиска (текст для DataView.RowFilter); пусто – без отбора.</summary>
    private string FilterText()
    {
        if (Data is null || string.IsNullOrWhiteSpace(SearchText))
        {
            return string.Empty;
        }

        var term = EscapeLike(SearchText.Trim());
        var parts = new List<string>();
        foreach (DataColumn col in Data.Columns)
        {
            if (col.DataType == typeof(string))
            {
                parts.Add($"[{col.ColumnName}] LIKE '*{term}*'");
            }
        }

        return parts.Count > 0 ? string.Join(" OR ", parts) : string.Empty;
    }

    /// <summary>
    /// ПОСЛЕ ОТБОРА — ВЕРНУТЬ ТЕКУЩУЮ ЗАПИСЬ В ОТОБРАННОЕ. Отбор меняет только состав View,
    /// а «текущая запись» живёт отдельно (SelectedRow), и по ней строится РЕЖИМ ФОРМЫ. Если
    /// прежняя запись отбором отсеяна, форма оставалась пустой или показывала запись, которой
    /// в отборе уже нет («нашёл, но не показывает»), а счётчик читался как «0 / N».
    ///
    /// Правило: запись уцелела — оставляем её (человек искал не для того, чтобы потерять
    /// место); не уцелела — встаём на первую найденную. Тот же приём, что в «Остатках и
    /// оборотах» (BalanceReportViewModel.ApplyFilter), — там он уже работал.
    /// </summary>
    private void SyncSelectionAfterFilter()
    {
        if (View is null)
        {
            return;
        }

        // Переставляем ТОЛЬКО когда есть что переставлять: прежняя запись была и отбором
        // отсеяна, либо мы в режиме формы (там запись обязана быть — иначе пустой лист).
        // В режиме таблицы без выделения ничего не выделяем: пользователь набирает в поиске,
        // а не просит нас что-то выбрать за него.
        if (CurrentIndex() < 0 && (SelectedRow is not null || IsFormMode))
        {
            SelectedRow = View.Count > 0 ? View[0] : null;
        }

        OnPropertyChanged(nameof(RecordPosition));
        NotifyNavCommands();
    }

    protected static string EscapeLike(string value)
    {
        var sb = new StringBuilder();
        foreach (var ch in value)
        {
            switch (ch)
            {
                case '\'':
                    sb.Append("''");
                    break;
                case '[':
                case ']':
                case '%':
                case '*':
                    sb.Append('[').Append(ch).Append(']');
                    break;
                default:
                    sb.Append(ch);
                    break;
            }
        }

        return sb.ToString();
    }
}
