using System.Collections.ObjectModel;
using System.Data;
using System.Text;
using AL.Data;
using AL.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace AL.ViewModels;

/// <summary>
/// Базовый экран справочника: таблица (только просмотр), поиск, сортировка.
/// Добавление и редактирование записей — через модальное окно.
/// </summary>
public partial class ReferenceTableViewModel : NavItemViewModel, IExportableView
{
    protected readonly IReferenceRepository Repository;
    protected readonly IDialogService Dialog;
    protected readonly ReferenceTableOptions Table;

    private readonly string _title;
    private readonly IShellHost _shell;
    private DataTable? _data;

    /// <summary>
    /// Дополнительный справочник — обычный справочник, поэтому создаётся той же моделью.
    /// Отдельный вход нужен потому, что основной конструктор защищённый: справочники
    /// субъектов и объектов — наследники.
    /// </summary>
    public static ReferenceTableViewModel ForExtra(string title, ReferenceTableOptions table,
        IReferenceRepository repository, IDialogService dialog, IShellHost shell, int level,
        int refNumber = 0)
        => new(title, table, repository, dialog, shell)
        {
            ShowBackButton = true,
            WindowLevel = level,
            IsExtraReference = true,
            RefNumber = refNumber,
        };

    protected ReferenceTableViewModel(
        string title,
        ReferenceTableOptions table,
        IReferenceRepository repository,
        IDialogService dialog,
        IShellHost shell)
    {
        _title = title;
        Table = table;
        Repository = repository;
        Dialog = dialog;
        _shell = shell;

        // Режим просмотра (таблица/форма) — как пользователь оставил в прошлый раз для
        // ЭТОГО справочника. Ставим напрямую в поле, чтобы не запускать OnIsFormModeChanged
        // во время построения.
        _isFormMode = UserSettings.Current.GetFormMode(ViewModeKey, fallback: false);
    }

    /// <summary>Ключ запоминания режима просмотра между сеансами (свой у каждого справочника).</summary>
    private string ViewModeKey => "ref:" + Table.TableName;

    /// <summary>Хост встроенных окон (для формы добавления в правом окне).</summary>
    public IShellHost Shell => _shell;

    /// <summary>Служба диалогов (для сообщений из представления).</summary>
    public IDialogService Dialogs => Dialog;

    /// <summary>Заголовок раздела (для меню и шапки).</summary>
    public override string Title => _title;

    public string ExportTitle => _title;

    /// <summary>Сохранить таблицу справочника (с учётом фильтра) в Access и Excel.</summary>
    public void ExportCurrent(string accessPath, string excelPath)
        => ExportHelper.Run(View, _title, Repository, Dialog, accessPath, excelPath);

    /// <summary>Имя поля-ключа (скрытая колонка).</summary>
    public string IdColumn => Table.IdColumn;

    /// <summary>Имя уникального поля («Имя» / «Название»).</summary>
    public string UniqueColumn => Table.UniqueColumn;

    // ===== Нумерация заголовков окон (единая схема) =====
    // Корневой справочник — «1», его окно полей — «2», дерево — «0». Окна добавления/правки —
    // «X.1»/«X.2». У ДОПСПРАВОЧНИКА номера НЕТ ВОВСЕ: раньше в заголовок шёл его номер записи
    // в реестре — величина техническая, к порядку окон отношения не имеющая. Из заголовка
    // самого допсправочника её убрали раньше, из дочерних окон — теперь.

    /// <summary>Номер справочника в заголовках (корневой = 1). У допсправочника не используется.</summary>
    public int RefNumber { get; init; } = 1;

    /// <summary>Это допсправочник (иначе — корневой справочник объектов/субъектов).</summary>
    public bool IsExtraReference { get; init; }

    /// <summary>Название записи в винительном падеже — «Добавить &lt;объект&gt; в справочник».</summary>
    protected virtual string NounAccusative => "объект";

    /// <summary>Название записи в родительном падеже — «Изменить свойства &lt;объекта&gt;».</summary>
    protected virtual string NounGenitive => "объекта";

    /// <summary>Название записей во множественном родительном — «Свойства &lt;объектов&gt; (поля)».</summary>
    protected virtual string NounPluralGenitive => "объектов";

    /// <summary>
    /// НАЗВАНИЕ ЗАПИСИ ПО-АНГЛИЙСКИ. Русские заголовки склоняют слово по падежам («объект»,
    /// «объекта», «объектов»); в английском падежей нет, и все три формы сходятся в одну.
    /// Держим её отдельно, а не переводим каждую форму: перевод падежей дал бы три одинаковых
    /// статьи словаря и обратный перевод, путающий их между собой.
    /// </summary>
    protected virtual string NounEnglish => "an object";

    /// <summary>То же во множественном числе — для заголовка окна полей.</summary>
    protected virtual string NounPluralEnglish => "objects";

    /// <summary>Название записи для нынешнего языка (по-русски — в нужном падеже).</summary>
    private string Noun(string russianCase) => AL.Services.Lang.IsEnglish ? NounEnglish : russianCase;

    /// <summary>Заголовок окна добавления записей.</summary>
    public virtual string AddTitle => IsExtraReference
        ? AL.Services.Lang.F("Добавить {0} в справочник", Noun(NounAccusative))
        : AL.Services.Lang.F("{0}.1. Добавить {1} в справочник", RefNumber, Noun(NounAccusative));

    /// <summary>Заголовок окна изменения записей.</summary>
    public virtual string EditTitle => IsExtraReference
        ? AL.Services.Lang.F("Изменить свойства {0}", Noun(NounGenitive))
        : AL.Services.Lang.F("{0}.2. Изменить свойства {1}", RefNumber, Noun(NounGenitive));

    /// <summary>
    /// Заголовок окна полей: у корневого справочника — следующий номер («2»), у
    /// допсправочника — без номера (окно узнаётся по слову «Свойства»).
    /// </summary>
    public string FieldsTitle => IsExtraReference
        ? AL.Services.Lang.F("Свойства (поля): {0}", UniqueColumn)
        : AL.Services.Lang.F("{0}. Свойства {1} (поля)", RefNumber + 1,
            AL.Services.Lang.IsEnglish ? NounPluralEnglish : NounPluralGenitive);

    /// <summary>Показывать кнопку «сделать текущим субъектом» (только справочник субъектов).</summary>
    public virtual bool CanSetCurrentSubject => false;

    /// <summary>Данные уже загружались.</summary>
    public bool IsLoaded { get; private set; }

    /// <summary>Представление данных для привязки к DataGrid.</summary>
    [ObservableProperty]
    private DataView? _view;

    /// <summary>Текущая выбранная строка.</summary>
    [ObservableProperty]
    private DataRowView? _selectedRow;

    /// <summary>Строка поиска.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSearchText))]
    private string _searchText = string.Empty;

    /// <summary>В строке поиска есть текст (для показа крестика очистки).</summary>
    public bool HasSearchText => !string.IsNullOrEmpty(SearchText);

    // ==================== ЯРЛЫКИ ТАБЛИЦЫ ====================
    //
    // Таблица справочника может делиться на ПОЛОВИНЫ, между которыми переключаются ярлыками:
    // у субъектов это «Свои» и «Чужие» (см. SubjectSide). Половина — не отдельная таблица, а
    // ОТБОР по служебному столбцу: записи те же, добавление и правка идут в ту половину,
    // которая открыта. Общее окно справочников ярлыки показывает только тогда, когда подкласс
    // их задал, — у остальных справочников всё как прежде.

    /// <summary>Надписи ярлыков; пусто — ярлыков у таблицы нет. Задаёт подкласс.</summary>
    public virtual IReadOnlyList<string> SideTabs => System.Array.Empty<string>();

    /// <summary>У таблицы есть ярлыки (по ним показывается их полоска).</summary>
    public bool HasSideTabs => SideTabs.Count > 0;

    // НАДПИСИ ЯРЛЫКОВ — ОТДЕЛЬНЫМИ СВОЙСТВАМИ, а не привязкой по номеру («SideTabs[0]»).
    // Окно справочников одно на все таблицы, и у тех, где ярлыков нет, привязка по номеру
    // ругалась бы в журнал привязок на каждом открытии — при том, что полоска и так скрыта.

    /// <summary>Надпись первого ярлыка; пусто — ярлыков нет.</summary>
    public string SideTab1 => SideTabs.Count > 0 ? SideTabs[0] : string.Empty;

    /// <summary>Надпись второго ярлыка; пусто — второго ярлыка нет.</summary>
    public string SideTab2 => SideTabs.Count > 1 ? SideTabs[1] : string.Empty;

    /// <summary>Надпись третьего ярлыка («Работники» у субъектов); пусто — третьего нет.</summary>
    public string SideTab3 => SideTabs.Count > 2 ? SideTabs[2] : string.Empty;

    /// <summary>Есть третий ярлык.</summary>
    public bool HasSideTab3 => SideTabs.Count > 2;

    /// <summary>Третий ярлык доступен (у субъектов «Работники» – только у «Я сам», решение пользователя, 16.10.2026).</summary>
    public virtual bool SideTab3Enabled => true;

    /// <summary>Открытый ярлык. Смена ярлыка пересчитывает отбор.</summary>
    [ObservableProperty]
    private int _selectedSideTab;

    partial void OnSelectedSideTabChanged(int value)
    {
        OnSideTabChanged(value);

        // ОТБОР — ТОЛЬКО ПО ЗАГРУЖЕННОЙ ТАБЛИЦЕ. Ярлык могут переключить до первой загрузки
        // (например, восстановив его из настроек при создании окна): View тогда ещё нет, и
        // отбор наложит сама загрузка — она зовёт ApplyFilter в конце.
        ApplyFilter();
    }

    /// <summary>Ярлык переключили: подкласс может запомнить выбор. Зовётся ДО пересчёта отбора.</summary>
    protected virtual void OnSideTabChanged(int tab) { }

    /// <summary>
    /// Условие отбора открытого ярлыка (пусто — ярлыков нет или отбирать нечего). Складывается
    /// с закреплённым отбором и поиском тем же способом, что и они (см. ApplyFilter).
    /// </summary>
    protected virtual string SideFilter => string.Empty;

    /// <summary>Условие отборов по свойствам названия (пусто – не отбирать; см. ObjectsRefViewModel).</summary>
    protected virtual string TraitFilter => string.Empty;

    /// <summary>Показывать отборы Фт/Сч/Вщ и переоценку (только «Свойства объектов», 30.09.2026).</summary>
    public virtual bool ShowTraitTools => false;

    // ==================== Закреплённый отбор «элементарный и простой» ====================
    //
    // Операция «Добавить» заводит ПРОСТОЙ ЭЛЕМЕНТАРНЫЙ объект — другого она и не умеет.
    // Составным объект становится сборкой, сложным — сплавлением; выбрать в «Добавить»
    // название, которое в Системе уже значится составным или сложным, бессмысленно: запись
    // отвергнет его по правилу единства одноимённых объектов. Поэтому такие названия окно
    // ВООБЩЕ НЕ ПОКАЗЫВАЕТ, а отбор помечен закреплённым — снять его нельзя.
    //
    // Названия, чьи свойства ЕЩЁ НЕ ОПРЕДЕЛЕНЫ (объектов под ними не заводили, в столбцах
    // стоит «?»), под отбор подпадают: как раз их в «Добавить» и заводят.
    //
    // И ТУДА ЖЕ — названия, у которых живых объектов НЕ ОСТАЛОСЬ (столбец «__Жив»). В
    // справочнике им показываются свойства последнего выбывшего — это правда о названии, —
    // но запретом они быть не могут: запись сторожится по ЖИВЫМ одноимённым, и полностью
    // разобранный «Комплект» она примет как простой элементарный. Считай отбор иначе — и
    // название исчезло бы из выбора навсегда, без всякого объяснения.

    /// <summary>Показывать только элементарные и простые названия (закреплённый отбор).</summary>
    [ObservableProperty]
    private bool _lockedSimpleOnly;

    // ПОКАЗ ОТБОРА — ПО ОБЩЕМУ ОБРАЗЦУ (CurrentObjectsViewModel): подпись поля, значок в
    // выпадающем списке, жёлтая рамка у заблокированного. Список из ОДНОГО пункта и всегда
    // выключен: этот отбор пользователю не принадлежит, менять его нечем.

    /// <summary>Всегда false: отбор задан операцией. Отсюда и жёлтая рамка, и «только чтение».</summary>
    public bool LockedFilterEnabled => false;

    /// <summary>Единственный пункт отбора «Сч» — элементарный.</summary>
    public IReadOnlyList<CurrentObjectsViewModel.IconChoice> LockedCompositeChoices { get; } =
        new List<CurrentObjectsViewModel.IconChoice> { new(false, "Элементарный", 0) };

    /// <summary>Единственный пункт отбора «Вщ» — простой.</summary>
    public IReadOnlyList<CurrentObjectsViewModel.IconChoice> LockedComplexChoices { get; } =
        new List<CurrentObjectsViewModel.IconChoice> { new(false, "Простой", 1) };

    /// <summary>Подсказка отбора «Сч» — в той же форме, что у прочих отборов Системы.</summary>
    public string LockedCompositeTip => "Задан отбор: Элементарный";

    /// <summary>Подсказка отбора «Вщ».</summary>
    public string LockedComplexTip => "Задан отбор: Простой";

    partial void OnLockedSimpleOnlyChanged(bool value) => ApplyFilter();

    /// <summary>Очистить строку поиска.</summary>
    /// <summary>
    /// ПРИТУХАНИЕ КНОПОК НАВИГАЦИИ: на первой записи недоступны «первая»/«предыдущая», на
    /// последней — «следующая»/«последняя». Правило Системы общее для всех окон (образец —
    /// ReportViewModelBase): кнопка, которой сейчас нечего делать, притухает, а не отвечает
    /// молчанием на нажатие.
    /// </summary>
    private bool CanGoBackRecord() => (View?.Count ?? 0) > 0 && CurrentIndex() > 0;

    private bool CanGoForwardRecord() => (View?.Count ?? 0) > 0 && CurrentIndex() < (View?.Count ?? 0) - 1;

    /// <summary>Пересчитать доступность кнопок навигации (после перехода и смены набора).</summary>
    private void NotifyNavRecord()
    {
        FirstRecordCommand.NotifyCanExecuteChanged();
        PrevRecordCommand.NotifyCanExecuteChanged();
        NextRecordCommand.NotifyCanExecuteChanged();
        LastRecordCommand.NotifyCanExecuteChanged();
    }

    [RelayCommand]
    private void ClearSearch() => SearchText = string.Empty;

    /// <summary>Загрузить данные из базы.</summary>
    [RelayCommand]
    public void Load()
    {
        // Перечитали — прежнее выделение уже не то, что видел пользователь.
        SelectionMadeByUser = false;

        try
        {
            OnBeforeLoad();
            var previous = _data;
            _linkColumns = null;   // ссылочные поля и имена субъектов – заново (10.10.2026)
            _subjectNames = null;
            _data = Repository.Load(Table);

            // СЛУЖЕБНЫЕ СТОЛБЦЫ ОКНА («__…») — сразу после чтения, ДО показа: сетка строит
            // столбцы в тот момент, когда ей отдают View, и позже добавленный столбец она
            // увидела бы лишь при перестроении.
            OnDataLoaded(_data);
            ApplyFieldOrder(); // столбцы — в порядке реестра «Порядок полей» (как в дереве структуры)

            // ДАННЫЕ ТЕ ЖЕ – ТАБЛИЦУ НЕ ЗАМЕНЯЕМ (09.10.2026, «Коэффициенты»): новая таблица заставила бы сетку построить все
            // строки заново (~25 мс строка), хотя показать нужно то же самое. Прежнее выделение тоже остаётся.
            if (previous is not null && View is not null && SameData(previous, _data))
            {
                _data = previous;
                OnPropertyChanged(nameof(RecordPosition));
                OnAfterLoad();
                return;
            }

            View = _data.DefaultView;

            // Новые записи сверху: единый порядок для всех таблиц приложения.
            if (_data.Columns.Contains(Table.IdColumn))
            {
                View.Sort = $"[{Table.IdColumn}] DESC";
            }

            ApplyFilter();

            // В режиме ФОРМЫ показываем первую запись сразу после загрузки: форма
            // привязана к «текущей строке», и с null она пуста — из-за этого только что
            // добавленные записи (например, в справочнике объектов) выглядели как
            // «ничего не записалось», хотя строки в таблице есть. В режиме таблицы
            // выбор оставляем пустым (как было).
            SelectedRow = IsFormMode && View is { Count: > 0 } ? View[0] : null;
            OnPropertyChanged(nameof(RecordPosition));
            OnPropertyChanged(nameof(IsHiddenByFilter));
            IsLoaded = true;
            OnAfterLoad();
        }
        catch (Exception ex)
        {
            Dialog.ShowError(
                $"Не удалось загрузить таблицу «{Table.TableName}». {ex.Message}");
        }
    }

    /// <summary>
    /// Таблицы совпадают: те же столбцы (имена, типы, порядок) и строки (порядок, значения), у прежней нет несохранённых правок.
    /// </summary>
    private static bool SameData(DataTable old, DataTable fresh)
    {
        if (old.Columns.Count != fresh.Columns.Count || old.Rows.Count != fresh.Rows.Count)
        {
            return false;
        }

        for (var c = 0; c < old.Columns.Count; c++)
        {
            if (old.Columns[c].ColumnName != fresh.Columns[c].ColumnName || old.Columns[c].DataType != fresh.Columns[c].DataType)
            {
                return false;
            }
        }

        for (var r = 0; r < old.Rows.Count; r++)
        {
            var a = old.Rows[r];
            if (a.RowState != DataRowState.Unchanged)
            {
                return false;
            }

            var b = fresh.Rows[r];
            for (var c = 0; c < old.Columns.Count; c++)
            {
                if (!Equals(a[c], b[c]))
                {
                    return false;
                }
            }
        }

        return true;
    }

    /// <summary>
    /// ЗАРАНЕЕ (PageCache.Prebuild, 09.10.2026): справочник, чьё окно строится заранее («Коэффициенты»), читается тогда же –
    /// таблица строит строки в простое после запуска; при заходе Load видит те же данные и сетку не трогает.
    /// </summary>
    public override void PrepareForPrebuild()
    {
        if (_data is null)
        {
            Load();
        }
    }

    /// <summary>
    /// Переставить столбцы загруженной таблицы в порядок реестра «Порядок полей» — тот же,
    /// что задаётся деревом структуры. Access физический порядок столбцов не меняет, поэтому
    /// порядок наводим здесь, на загруженной копии. Отражается СРАЗУ везде, что читает эту
    /// таблицу: сетка справочника, окно «Добавить» (Table.BuildFields/ValueColumns).
    /// ID и ключевое поле (Название/Имя) держим впереди; свойства — по реестру; прочее — в хвост.
    /// Таблицы без записей в реестре не трогаем.
    /// </summary>
    private void ApplyFieldOrder()
    {
        if (_data is null)
        {
            return;
        }

        // Реестр порядка может быть пуст (поля ещё не двигали) — раскладка всё равно нужна:
        // служебная «Цена» ставится сразу за «Названием» независимо от реестра. При пустом
        // реестре все поля получают вес 1000+i, то есть остаются в естественном порядке.
        var order = Repository.GetFieldOrder(Table.TableName);

        var props = new List<string>();
        foreach (System.Data.DataColumn c in _data.Columns)
        {
            var n = c.ColumnName;
            if (string.Equals(n, Table.IdColumn, StringComparison.OrdinalIgnoreCase)
                || string.Equals(n, Table.UniqueColumn, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            props.Add(n);
        }

        props = props
            .Select((n, i) => (n, i))
            .OrderBy(x => order.TryGetValue(x.n, out var o) ? o : 1000 + x.i)
            .Select(x => x.n)
            .ToList();

        var ordinal = 0;

        void Place(string name)
        {
            if (_data!.Columns.Contains(name))
            {
                _data.Columns[name]!.SetOrdinal(ordinal++);
            }
        }

        Place(Table.IdColumn);       // ID — первым (скрыт в UI, но порядок держим стабильным)
        Place(Table.UniqueColumn);   // ключ (Название/Имя) — сразу за ним

        // Служебная «Цена» справочника объектов — СРАЗУ ЗА «Названием», до пользовательских
        // полей: место у неё постоянное, и в реестре порядка её нет (там только поля, которыми
        // распоряжается пользователь). В журнале цен это правило не применяется — там свой
        // порядок из реестра (момент, затем цена).
        if (string.Equals(Table.TableName, PriceCatalog.OwnerTable, StringComparison.OrdinalIgnoreCase))
        {
            // «Валюта» — прямо над «Ценой» (решение пользователя, 05.10.2026; прежде – столбец
            // допсправочника «Названия»), затем цена и коэффициенты в порядке перечня: все
            // служебные, место у них постоянное.
            Place(PriceCatalog.Currency);
            Place(PriceCatalog.Price);
            foreach (var factor in Factors.All)
            {
                Place(factor.Column);
            }

            props.RemoveAll(n => PriceCatalog.IsHiddenInOperations(n));
        }

        foreach (var p in props)
        {
            Place(p);
        }
    }

    // ==================== Режим просмотра и навигация ====================

    /// <summary>Режим формы (одна запись «на бок») вместо таблицы.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsTableMode))]
    private bool _isFormMode;

    /// <summary>Режим таблицы.</summary>
    public bool IsTableMode => !IsFormMode;

    /// <summary>При переходе в форму показываем первую запись, если ничего не выбрано.</summary>
    partial void OnIsFormModeChanged(bool value)
    {
        // Выделение перестаёт быть видимым — значит, перестаёт быть и выбором
        // пользователя (см. ChosenOrSelectedRows).
        SelectionMadeByUser = false;

        if (value && SelectedRow is null && View is { Count: > 0 })
        {
            SelectedRow = View[0];
        }

        // Запомнить выбранный режим — восстановится при следующем открытии справочника.
        UserSettings.Current.SetFormMode(ViewModeKey, value);
        UserSettings.Current.Save();
    }

    /// <summary>Поля текущей записи для режима «Форма»: имя — только просмотр, значение правится.</summary>
    public ObservableCollection<FieldEntry> CurrentFields { get; } = new();

    /// <summary>Положение текущей записи: «N / Всего».</summary>
    /// <summary>
    /// Строку выделил пользователь, а не программа. Сбрасывается при смене режима и при
    /// перечитывании: там выделение ставится само и на экране не видно.
    /// </summary>
    public bool SelectionMadeByUser { get; set; }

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

    [RelayCommand(CanExecute = nameof(CanGoBackRecord))]
    private void FirstRecord() => MoveTo(0);

    [RelayCommand(CanExecute = nameof(CanGoBackRecord))]
    private void PrevRecord() => MoveTo(CurrentIndex() - 1);

    [RelayCommand(CanExecute = nameof(CanGoForwardRecord))]
    private void NextRecord() => MoveTo(CurrentIndex() + 1);

    [RelayCommand(CanExecute = nameof(CanGoForwardRecord))]
    private void LastRecord() => MoveTo((View?.Count ?? 0) - 1);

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

        for (var i = 0; i < View.Count; i++)
        {
            if (View[i].Row == SelectedRow.Row)
            {
                return i;
            }
        }

        return -1;
    }

    // ==================== Точки расширения (служебные справочники) ====================
    //
    // Обычный справочник хранит только текст, поэтому базовое поведение простое: значение
    // нормализуется и пишется строкой. Там, где столбцы типизированные (справочник объектов с
    // денежной «Ценой», журнал «Архив цен» с ценой и моментом), нужны свои правила — они и
    // задаются здесь, чтобы ВСЕ три пути записи (форма добавления, форма правки, правка
    // значения в форме) шли одинаково.

    /// <summary>
    /// Столбец только для чтения: пользователь его не правит. <paramref name="inserting"/> —
    /// идёт ДОБАВЛЕНИЕ записи: столбец бывает доступен при заведении и заперт потом (так у цен
    /// ведёт себя «Название»: список зеркалит справочник объектов, а завести новый объект прямо
    /// отсюда можно).
    /// </summary>
    protected virtual bool IsColumnReadOnly(string column, bool inserting) => false;

    /// <summary>
    /// ТО ЖЕ, НО ПРО ЯЧЕЙКУ КОНКРЕТНОЙ ЗАПИСИ. Иное поле недоступно не всегда, а лишь у
    /// некоторых записей: коэффициент применим только к названию с измерителем из его пары
    /// («М↔О» бессмыслен у штучного, «К↔О» — у весового; см. Factors.Applicable), а у денежного — ни один. Судить об этом можно только зная
    /// СТРОКУ, поэтому форма и окно записи спрашивают отдельно.
    ///
    /// По умолчанию отвечает общее правило столбца: у большинства справочников запись на
    /// доступность полей не влияет.
    /// </summary>
    protected virtual bool IsCellReadOnly(string column, DataRow? row, bool inserting)
        => IsColumnReadOnly(column, inserting);

    /// <summary>
    /// Проверить введённое значение до записи. null — всё в порядке, иначе текст сообщения.
    /// </summary>
    protected string? ValidateFieldValue(string column, string text)
        => TextLengthRule.Error(column, text) ?? ValidateFieldValueCore(column, text);

    protected virtual string? ValidateFieldValueCore(string column, string text)
        => IsNumericField(column) ? NumericField.Validate(text) : IsLinkField(column) ? ValidateLink(text) : null;

    /// <summary>
    /// ЧИСЛОВОЕ ПОЛЕ (решение пользователя, 05.10.2026): столбец DOUBLE таблицы допсправочника (см.
    /// <see cref="NumericField"/>). Цены и коэффициенты справочника объектов, архива цен сюда не
    /// относятся – они служебные и живут не в допсправочниках.
    /// </summary>
    public bool IsNumericField(string? column)
        => column is not null && _data is not null && NumericField.CanLiveIn(Table.TableName)
           && _data.Columns.Contains(column) && NumericField.IsNumericType(_data.Columns[column]!.DataType);

    /// <summary>В таблице есть числовое поле – под ней пояснение «* – числовое поле».</summary>
    public bool HasNumericFields
        => _data is not null && _data.Columns.Cast<DataColumn>().Any(c => IsNumericField(c.ColumnName));

    /// <summary>Пояснение под таблицей с числовыми полями.</summary>
    public string NumericCaption => NumericField.Caption;

    // ==================== Ссылочные поля – связь с субъектом (решение пользователя, 10.10.2026; см. SubjectLink) ====================

    private IReadOnlySet<string>? _linkColumns;
    private IReadOnlyDictionary<int, string>? _subjectNames;

    /// <summary>Ссылочные столбцы этой таблицы (только раздел «Объекты»; признак – тип LONG).</summary>
    private IReadOnlySet<string> LinkColumns()
    {
        if (_linkColumns is null)
        {
            try
            {
                _linkColumns = Repository.CanHaveLinkColumn(Table.TableName)
                    ? Repository.GetLinkColumnNames(Table.TableName)
                    : new HashSet<string>();
            }
            catch
            {
                _linkColumns = new HashSet<string>();
            }
        }

        return _linkColumns;
    }

    /// <summary>Имена субъектов по ключу – на одну загрузку таблицы.</summary>
    private IReadOnlyDictionary<int, string> SubjectNames()
    {
        if (_subjectNames is null)
        {
            try { _subjectNames = Repository.GetSubjectNameMap(); }
            catch { _subjectNames = new Dictionary<int, string>(); }
        }

        return _subjectNames;
    }

    /// <summary>
    /// ССЫЛОЧНОЕ ПОЛЕ ЗАВИСИМОЙ ВЕТВИ: столбец хранит ключ субъекта, показывается и вводится его имя. Ссылки верхнего уровня
    /// («Справочник объектов») в таблице «Свойств» не показываются вовсе – значения у объектов (<see cref="IsRootLinkColumn"/>).
    /// </summary>
    public bool IsLinkField(string? column)
        => column is not null && _data is not null && _data.Columns.Contains(column) && LinkColumns().Contains(column);

    /// <summary>Ссылка верхнего уровня – столбец «Справочника объектов» (значения у объектов, в таблице «Свойств» скрыта).</summary>
    protected bool IsRootLinkColumn(string? name)
        => name is not null && string.Equals(Table.TableName, SubjectLink.ObjectsTable, StringComparison.OrdinalIgnoreCase)
           && LinkColumns().Contains(name);

    /// <summary>В таблице есть ссылочное поле – под ней пояснение «** – ссылка на субъект».</summary>
    public bool HasLinkFields
        => _data is not null && _data.Columns.Cast<DataColumn>().Any(c => IsLinkField(c.ColumnName) && !IsHiddenColumn(c.ColumnName));

    /// <summary>Пояснение под таблицей со ссылочными полями.</summary>
    public string LinkCaption => SubjectLink.Caption;

    /// <summary>Имя субъекта по значению столбца (ключ); нет – пусто, неизвестный ключ – сам ключ.</summary>
    public string LinkText(object? value)
    {
        if (value is null or DBNull)
        {
            return string.Empty;
        }

        var id = Convert.ToInt32(value, System.Globalization.CultureInfo.InvariantCulture);
        return SubjectNames().TryGetValue(id, out var name) ? name : id.ToString(System.Globalization.CultureInfo.InvariantCulture);
    }

    /// <summary>Ключ субъекта по имени (без учёта регистра); null – нет такого.</summary>
    private int? SubjectIdOf(string? text)
    {
        var t = TextNorm.Normalize(text);
        if (t.Length == 0)
        {
            return null;
        }

        // Окно выбора позволяет менять справочник субъектов, не закрывая редактор ссылки.
        _subjectNames = null;
        foreach (var (id, name) in SubjectNames())
        {
            if (string.Equals(name, t, StringComparison.CurrentCultureIgnoreCase))
            {
                return id;
            }
        }

        return null;
    }

    /// <summary>Ввод ссылки: пусто либо имя субъекта.</summary>
    private string? ValidateLink(string text)
        => TextNorm.Normalize(text).Length == 0 || SubjectIdOf(text) is not null ? null : SubjectLink.UnknownSubject(TextNorm.Normalize(text));

    /// <summary>Текст поля формы и окна записи: у ссылочного – имя субъекта.</summary>
    private string CellFieldText(DataRow row, string column) => IsLinkField(column) ? LinkText(row[column]) : FieldText(row, column);

    /// <summary>
    /// Пометить поле формы ошибочным — по нему общий механизм и находит, куда вернуть курсор.
    /// Пометка снимается сама, как только значение изменят (см. <see cref="FieldEntry.Invalid"/>).
    /// </summary>
    protected void MarkInvalidField(string column)
    {
        foreach (var f in CurrentFields)
        {
            if (string.Equals(f.Name, column, StringComparison.OrdinalIgnoreCase))
            {
                f.Invalid = true;
                return;
            }
        }
    }

    /// <summary>
    /// ОТКАЗ ПО ПОЛЮ ОКНА ЗАПИСИ (SaveRecord/SaveRecords): пометить поле ошибочным и сказать
    /// почему. Курсор ставит само окно записи (TabbedAddPanel.OnOk): по пометке оно находит поле
    /// среди ВСЕХ записей, показывает нужную и открывает ячейку — а модель не знает, какая запись
    /// сейчас на экране, и общий FieldFocus нашёл бы поле лишь у показанной. Два механизма разом
    /// не зовём: они дерутся за фокус (см. RejectCellEdit). Всегда false — для «return».
    /// </summary>
    private bool FailField(FieldEntry? field, string message)
    {
        if (field is not null)
        {
            field.Invalid = true;
        }

        Dialog.ShowMessage(message);
        if (message == TextLengthRule.Message) FieldFocus.RequestWithFlash(field, error: true);
        return false;
    }

    /// <summary>
    /// Просьба окну вернуть курсор на ошибочное значение. Модель окна не знает — оно
    /// подписывается само (см. ReferenceTableView).
    /// </summary>
    public event Action? FocusInvalidRequested;

    /// <summary>
    /// ОТЛОЖЕННО: мы сейчас внутри фиксации правки ячейки, и трогать фокус посреди неё
    /// нельзя — правка не завершена, и курсор тут же уехал бы обратно.
    /// </summary>
    protected void RequestFocusInvalid()
        => System.Windows.Application.Current?.Dispatcher.BeginInvoke(
            new Action(() => FocusInvalidRequested?.Invoke()),
            System.Windows.Threading.DispatcherPriority.Background);

    /// <summary>
    /// Просьба окну вернуть курсор в ЯЧЕЙКУ ТАБЛИЦЫ (строка + столбец) и открыть правку.
    ///
    /// Почему отдельно от <see cref="FocusInvalidRequested"/>: тот работает по пометке
    /// <c>Invalid</c> у поля формы («Поле/Значение»), а в ТАБЛИЦЕ строка — это запись базы,
    /// никаких полей с пометками в ней нет. Отсюда и вторая просьба, с прямым указанием места.
    /// </summary>
    public event Action<DataRowView, string>? FocusCellRequested;

    /// <summary>
    /// ОТКАЗАТЬ В ПРАВКЕ ЯЧЕЙКИ: вернуть прежнее значение, сказать почему и поставить курсор
    /// обратно в ту же ячейку, открыв правку.
    ///
    /// ПРЕЖДЕ ЗДЕСЬ БЫЛ <c>Load()</c> — перечитывание ВСЕЙ таблицы. Оно и восстанавливало
    /// значение, и заодно теряло всё остальное: строка пересоздавалась, курсор оказывался в
    /// начале таблицы, и после сообщения «поле не может быть пустым» пользователю приходилось
    /// заново искать, где же он был. Теперь откатывается ровно одна ячейка.
    ///
    /// ВОЗВРАЩАЕТСЯ ПРЕЖНЕЕ ЗНАЧЕНИЕ, а не набранное: в этих случаях набранное и есть ошибка
    /// (пусто или уже занятое имя), беречь в нём нечего, а оставить его в ячейке значило бы
    /// получить то же сообщение при следующем же уходе с неё — и так по кругу. Значение
    /// выделено целиком, поэтому набрать поверх можно сразу.
    /// </summary>
    private void RejectCellEdit(DataRowView rowView, DataRow row, string column, string message)
    {
        try
        {
            if (row.RowState == DataRowState.Modified && row.HasVersion(DataRowVersion.Original))
            {
                row[column] = row[column, DataRowVersion.Original];
            }
        }
        catch
        {
            // Строка могла оказаться недоступной — тогда остаётся только сообщение.
        }

        // ФОРМУ ПЕРЕСОБИРАЕМ ОБЯЗАТЕЛЬНО. Откат вернул прежнее значение в СТРОКУ ТАБЛИЦЫ, но
        // форма показывает не её, а свои FieldEntry — и набранное осталось бы в ячейке. А
        // значит, при следующем же уходе с неё правка зафиксировалась бы снова и снова
        // упёрлась в то же сообщение: круг без выхода. Прежний Load() пересобирал форму
        // заодно с перечитыванием таблицы; теперь делаем это прямо.
        RebuildCurrentFields(rowView);

        // ОДИН РЕЖИМ — ОДНА ПРОСЬБА. Два механизма разом звать нельзя: они дерутся за фокус.
        if (IsFormMode)
        {
            // ФОРМА: поле помечается ошибочным, и общий механизм находит его сам.
            MarkInvalidField(column);
            Dialog.ShowMessage(message);

            // ОТЛОЖЕННО и ПОСЛЕ сообщения: модальное окно забирает фокус себе, а сама правка
            // ячейки в этот миг ещё завершается (нас позвали из её обработчика).
            RequestFocusInvalid();
            return;
        }

        // ТАБЛИЦА: пометок в ней нет — строка таблицы это запись базы, а не поля с признаками.
        // Поэтому место называется прямо. И НЕ помечаем поле формы: она сейчас скрыта, а общий
        // механизм нарочно заглядывает и в скрытые таблицы — он открыл бы правку в невидимой
        // форме, отняв фокус у той ячейки, к которой мы возвращаем пользователя.
        Dialog.ShowMessage(message);
        System.Windows.Application.Current?.Dispatcher.BeginInvoke(
            new Action(() => FocusCellRequested?.Invoke(rowView, column)),
            System.Windows.Threading.DispatcherPriority.Background);
    }

    /// <summary>
    /// Введённый текст → значение для строки таблицы. По умолчанию — нормализованный текст
    /// (пусто → NULL). Переопределяется там, где столбец не текстовый.
    /// </summary>
    protected virtual object ConvertFieldValue(string column, string? text)
    {
        if (IsNumericField(column))
        {
            return NumericField.ToValue(text);
        }

        if (IsLinkField(column))
        {
            return SubjectIdOf(text) is int id ? id : DBNull.Value;   // ссылка – ключ субъекта (10.10.2026)
        }

        var t = TextNorm.Normalize(text);
        return t.Length == 0 ? DBNull.Value : t;
    }

    /// <summary>
    /// Строка заполнена новыми значениями, но ещё не записана в базу: последний шанс поправить
    /// служебные столбцы и запомнить, что нужно сделать после записи (например, отправить
    /// прежнюю цену в архив). Прежние значения ещё доступны через <see cref="DataRowVersion.Original"/>.
    /// </summary>
    protected virtual void OnBeforeRowSave(DataRow row, bool inserting) { }

    /// <summary>Запись в базу прошла успешно.</summary>
    protected virtual void OnAfterRowSave(bool inserting) { }

    /// <summary>Перед удалением записи (проверки пройдены): связанное с ней – убрать (объект-человек субъекта, 05.10.2026).</summary>
    protected virtual void OnRowDeleting(DataRow row, object id) { }

    /// <summary>
    /// Запись НЕ состоялась (или отменена проверкой). Всё, что было отложено в
    /// <see cref="OnBeforeRowSave"/>, нужно забыть — иначе оно всплывёт при следующем
    /// сохранении (например, несостоявшаяся цена попала бы в журнал вместе со следующей).
    /// </summary>
    protected virtual void OnRowSaveFailed() { }

    /// <summary>
    /// Проверять ли ключевое поле на дубли. В архиве цен одно название встречается многократно —
    /// там проверка снимается.
    /// </summary>
    protected virtual bool EnforceUniqueKey => true;

    /// <summary>
    /// Текст значения для показа в форме. Дата-время и денежные столбцы показываем в том же
    /// виде, что и везде в программе, а не как их выводит <c>ToString()</c> базы.
    /// </summary>
    protected static string CellText(object? value) => value switch
    {
        null or DBNull => string.Empty,
        System.DateTime d => d.ToString(AppClock.Format, System.Globalization.CultureInfo.CurrentCulture),
        // ДВА ЗНАКА ОБЯЗАТЕЛЬНО, ЧЕТЫРЕ — ЕСЛИ ЕСТЬ. Прежде стояло жёсткое «0.00», и цена
        // вида 0,0040 (обычное дело после пересчёта при смене основной валюты) показывалась
        // как 0,00 — а при следующем сохранении записи такой и уходила в базу, превращая
        // «стоит копейки» в объявленное «не стоит ничего». Обычные денежные значения от
        // этого не меняются: 120 по-прежнему «120,00».
        decimal m => m.ToString("0.00##", System.Globalization.CultureInfo.CurrentCulture),
        // Дробное — коэффициенты перевода справочника объектов: столько же знаков, сколько у
        // массы, и без хвоста нулей («2», а не «2,0000»).
        double f => f.ToString("0.####", System.Globalization.CultureInfo.CurrentCulture),
        // ПРИЗНАК — ГАЛОЧКОЙ, тем же знаком, что и в таблице (см. TrueToTickConverter): в форме
        // иначе стояло бы «True»/«False» — слова из базы, а не из языка Системы.
        bool b => b ? AL.Views.TrueToTickConverter.Tick : string.Empty,
        _ => value.ToString() ?? string.Empty
    };

    /// <summary>
    /// Строки, которые наследник ставит В НАЧАЛО формы и окна записи, — не столбцы таблицы, а
    /// служебные поля со своим способом правки (у «Справочника объектов» — свойства названия Фт, Сч,
    /// Вщ). <paramref name="recordWindow"/> — окно добавления/правки записи (правки там записываются
    /// по «Сохранить», см. <see cref="OnRecordSaved"/>), иначе форма текущей записи.
    /// </summary>
    protected virtual IEnumerable<FieldEntry> LeadingFields(DataRow? row, bool recordWindow)
        => Array.Empty<FieldEntry>();

    /// <summary>Запись из окна записи сохранена — наследник дописывает свои служебные поля.</summary>
    protected virtual void OnRecordSaved(string name, IReadOnlyList<FieldEntry> fields) { }

    /// <summary>Таблица справочника, как её прочитали (для наследников).</summary>
    protected DataTable? Data => _data;

    /// <summary>Пересобрать форму текущей записи (служебные поля могли смениться).</summary>
    protected void RefreshCurrentFields() => RebuildCurrentFields(SelectedRow);

    private void RebuildCurrentFields(DataRowView? row)
    {
        CurrentFields.Clear();
        if (_data is null || row is null)
        {
            return;
        }

        DataRow dr;
        try { dr = row.Row; } catch { return; }
        if (dr.RowState is DataRowState.Detached or DataRowState.Deleted)
        {
            return;
        }

        foreach (var lead in LeadingFields(dr, recordWindow: false))
        {
            CurrentFields.Add(lead);
        }

        foreach (DataColumn col in _data.Columns)
        {
            if (string.Equals(col.ColumnName, Table.IdColumn, StringComparison.OrdinalIgnoreCase)
                || IsHiddenColumn(col.ColumnName))
            {
                continue;
            }

            var fe = new FieldEntry
            {
                Name = col.ColumnName,
                Value = CellFieldText(dr, col.ColumnName),
                IsReadOnly = IsCellReadOnly(col.ColumnName, dr, inserting: false)
            };
            ApplyKeySuggestions(fe, col);
            CurrentFields.Add(fe);
        }
    }

    /// <summary>
    /// СЛУЖЕБНЫЙ СТОЛБЕЦ таблицы — не поле справочника, а признак для значков и подсветки
    /// (напр. «__Свой» у первого субъекта). Признак тот же, что при выгрузке в файл и при
    /// построении столбцов таблицы: двойное подчёркивание в имени (в полях справочников его
    /// не бывает). Такие столбцы не показываются нигде: ни в форме, ни в окне записи, ни в
    /// списке полей справочника — иначе их можно было бы «переименовать» или «удалить» в базе,
    /// где их нет вовсе.
    /// </summary>
    protected static bool IsServiceColumn(string? name)
        => name is not null && name.Contains("__", StringComparison.Ordinal);

    /// <summary>
    /// СТОЛБЕЦ, КОТОРОГО ПОЛЬЗОВАТЕЛЬ НЕ ВИДИТ НИГДЕ: ни столбцом таблицы, ни полем формы, ни
    /// строкой в списке полей справочника. Служебные столбцы окна («__…») — всегда; подкласс
    /// добавляет свои НАСТОЯЩИЕ столбцы базы, у которых есть другой способ показа. Такой у
    /// субъектов «Свой»: его показывают ярлыки «Свои»/«Чужие», а отдельным полем он был бы и
    /// лишним, и опасным — его можно было бы «переименовать» или «удалить».
    ///
    /// Проверка отдельная от <see cref="IsServiceColumn"/> потому, что тот отбирает столбцы,
    /// которых в базе НЕТ ВОВСЕ (их нельзя пускать в запросы), а этот — те, что в базе есть и
    /// в запросы идут, но пользователю не показываются.
    /// </summary>
    public virtual bool IsHiddenColumn(string? name) => IsServiceColumn(name) || IsRootLinkColumn(name);

    /// <summary>
    /// МОЖНО ЛИ ВЕСТИ ЗАПИСИ — добавлять, править, удалять. Обычная таблица справочника для
    /// того и открыта, поэтому по умолчанию да; окно-взгляд (ветвь «Свои» справочника
    /// субъектов) отвечает «нет», и три кнопки в его полосе притухают.
    ///
    /// Кнопки именно ПРИТУХАЮТ, а не прячутся: полоса у всех таблиц одна и та же, и человек
    /// видит, что действия есть, но здесь недоступны, — так же, как это сделано в дереве
    /// структуры на служебных полях.
    /// </summary>
    public virtual bool CanEditRecords => true;

    /// <summary>Можно ли добавлять записи (по умолчанию – как ведение записей; «Цены и коэффициенты» – нет).</summary>
    public virtual bool CanAddRecords => CanEditRecords;

    /// <summary>Можно ли удалять записи (по умолчанию – как ведение записей; «Цены и коэффициенты» – нет).</summary>
    public virtual bool CanDeleteRecords => CanEditRecords;

    /// <summary>Переоценка выделенных на процент (только «Цены и коэффициенты»).</summary>
    public virtual bool ShowRevalue => false;

    /// <summary>Строка поиска растянута влево до значков правки («Коэффициенты», «Архив цен»; решение пользователя, 15.10.2026).</summary>
    public virtual bool StretchSearch => false;

    // ==================== Записи (через модальное окно) ====================

    /// <summary>
    /// Собрать список полей записи для модального редактора.
    /// row = null → пустая форма для добавления; иначе — значения строки для правки.
    /// </summary>
    public List<FieldEntry> BuildFields(DataRowView? row, bool forOperations = false)
    {
        var list = new List<FieldEntry>();
        if (_data is null)
        {
            return list;
        }

        // Служебные поля наследника (у «Справочника объектов» — свойства названия). Операциям они
        // не нужны: там свойства заводит само окно операции.
        if (!forOperations)
        {
            list.AddRange(LeadingFields(row?.Row, recordWindow: true));
        }

        var objectsCatalog = string.Equals(Table.TableName, "Справочник объектов", StringComparison.OrdinalIgnoreCase);
        foreach (DataColumn col in _data.Columns)
        {
            if (string.Equals(col.ColumnName, Table.IdColumn, StringComparison.OrdinalIgnoreCase)
                || IsHiddenColumn(col.ColumnName))
            {
                continue; // ID и служебные признаки пользователю не показываем
            }

            // «Валюта» — служебное поле самого справочника (решение пользователя, 05.10.2026): в
            // справочнике её задают, в операциях она не показывается.
            if (objectsCatalog && forOperations && PriceCatalog.IsCurrency(col.ColumnName))
            {
                continue;
            }

            // «Цена» — служебное поле справочника объектов. В САМОМ справочнике она нужна (там
            // её и задают), а в ОПЕРАЦИЯХ не показывается: операция ценой не распоряжается.
            if (objectsCatalog && forOperations && PriceCatalog.IsService(col.ColumnName))
            {
                continue;
            }

            var value = row is null ? string.Empty : CellFieldText(row.Row, col.ColumnName);

            var fe = new FieldEntry
            {
                Name = col.ColumnName,
                Value = value,
                IsRequired = string.Equals(col.ColumnName, Table.UniqueColumn, StringComparison.OrdinalIgnoreCase),
                IsReadOnly = IsCellReadOnly(col.ColumnName, row?.Row, inserting: row is null)
            };
            ApplyKeySuggestions(fe, col);
            list.Add(fe);
        }

        if (!forOperations)
        {
            OnFieldsBuilt(list, row?.Row);
        }

        return list;
    }

    /// <summary>
    /// Поля окна записи собраны — наследник связывает их между собой (у «Свойств объектов» выбор
    /// формата запирает неприменимые коэффициенты).
    /// </summary>
    protected virtual void OnFieldsBuilt(IReadOnlyList<FieldEntry> fields, DataRow? row)
    {
    }

    /// <summary>
    /// Текст поля формы и окна записи. НЕВОЗМОЖНЫЙ КОЭФФИЦИЕНТ – КРЕСТИК, как в таблице (решение
    /// пользователя: «показывать недоступные коэффициенты крестиком»): пустое запертое поле читалось
    /// бы как «не задан». Правило – общее с таблицей (ObjectsRefViewModel.FactorImpossible; у таблиц
    /// без служебного измерителя оно молчит).
    /// </summary>
    private static string FieldText(DataRow row, string column)
        => ObjectsRefViewModel.CellImpossible(row, column) ? FactorRule.Cross
            : PriceCatalog.IsFactor(column) && row[column] is double factor ? FactorRule.Format(factor)   // 1/3 – дробью (13.10.2026)
            : CellText(row[column]);

    // ============ Выпадающий выбор ключевого (первого) столбца допсправочника ============
    // При наборе зависимой таблицы её ключевой столбец связывает записи с РОДИТЕЛЬСКОЙ таблицей,
    // поэтому его удобно выбирать из значений родителя — как быстрый ввод полей фаз/операций в
    // «Добавить». Механика та же: FieldEntry.Suggestions → шаблон FormQuickCombo (см. разметку).

    private bool _keySuggestionsLoaded;
    private IReadOnlyList<string>? _keySuggestions;

    /// <summary>
    /// Для ДОПСПРАВОЧНИКА — значения РОДИТЕЛЬСКОГО столбца, по которому связана таблица (родитель
    /// и поле берутся из реестра «Доп справочники» по имени этой таблицы). Для корневых
    /// справочников — null (словаря нет). Считается лениво один раз на это окно.
    /// </summary>
    protected virtual IReadOnlyList<string>? KeyColumnSuggestions()
    {
        if (!IsExtraReference)
        {
            return null;
        }

        if (!_keySuggestionsLoaded)
        {
            _keySuggestionsLoaded = true;
            try
            {
                var link = Repository.GetExtraReferences().FirstOrDefault(
                    r => string.Equals(r.TableName, Table.TableName, StringComparison.OrdinalIgnoreCase));

                if (link is not null && !string.IsNullOrWhiteSpace(link.OwnerTable)
                    && !string.IsNullOrWhiteSpace(link.Field))
                {
                    _keySuggestions = ParentKeyValues(link.OwnerTable, link.Field);
                }
            }
            catch
            {
                // родителя нет / запрос не удался — просто без словаря
            }
        }

        return _keySuggestions;
    }

    /// <summary>
    /// «Родительские» значения ключевого столбца допсправочника. Для справочников объектов/
    /// субъектов и вложенных допсправочников это просто ЗНАЧЕНИЯ СТОЛБЦА владельца. Но поля фаз/
    /// операций/суммы хранят свои значения НЕ столбцом, а в таблицах-значениях (по номеру поля) —
    /// у них обычный запрос по столбцу пуст, поэтому для таких владельцев берём СЛОВАРЬ ПОЛЯ
    /// (единый источник значений поля); если словарь ещё пуст, подстраховываемся уже введёнными
    /// значениями. Это и есть причина, по которой раньше словарь появлялся у объектов/субъектов,
    /// но не у фаз/операций.
    /// </summary>
    private IReadOnlyList<string> ParentKeyValues(string ownerTable, string field)
    {
        if (!IsFieldOwnerTable(ownerTable))
        {
            return Repository.GetDistinctColumnValues(ownerTable, field);
        }

        var dict = Repository.GetFieldDictionaryValues(field);
        if (dict.Count > 0)
        {
            return dict;
        }

        // Словарь поля ещё не заведён/пуст — соберём из значений, уже введённых в операциях.
        if (string.Equals(ownerTable, "Поля операции", StringComparison.OrdinalIgnoreCase))
        {
            return Repository.GetDistinctOperationValues(field);
        }

        if (string.Equals(ownerTable, "Поля фазы", StringComparison.OrdinalIgnoreCase))
        {
            // Имя свойства фазы уникально по обеим сторонам — объединяем приход и расход.
            return Repository.GetDistinctPhaseValues(field, false)
                .Concat(Repository.GetDistinctPhaseValues(field, true))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .OrderBy(s => s, StringComparer.CurrentCulture)
                .ToList();
        }

        return dict; // прочие поля-владельцы: только словарь (пусто → просто без выпадающего списка)
    }

    /// <summary>
    /// Таблицы-владельцы, чьи ПОЛЯ хранят значения не столбцом, а в отдельных таблицах-значениях
    /// (фазы/операции). Для них родительские значения берутся из словаря поля, а не запросом
    /// по столбцу владельца.
    /// </summary>
    private static bool IsFieldOwnerTable(string ownerTable)
        => string.Equals(ownerTable, "Поля фазы", StringComparison.OrdinalIgnoreCase)
           || string.Equals(ownerTable, "Поля операции", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Быстрый ввод (выпадающий список + подсказка по образцу) — ЕДИНЫЙ механизм для всех полей
    /// справочника, а не только для ключевого:
    /// • КЛЮЧЕВОЕ поле допсправочника — значения родителя (по нему таблица и связана);
    /// • ОСТАЛЬНЫЕ поля — словарь поля И значения, уже введённые в этот столбец, ВМЕСТЕ.
    ///   Именно вместе: словарь может быть заведён (у «Валюты» его теперь заводит основная
    ///   валюта из «Параметров системы»), но не содержать того, что давно живёт в самом
    ///   справочнике, — и одна вписанная валюта вытеснила бы из подсказок все остальные.
    /// НЕТЕКСТОВОЕ поле («Цена» и прочие числа, даты) списка не получает вовсе — обычный ввод;
    /// ТЕКСТОВОЕ получает всегда, пусть список пока и пуст.
    /// </summary>
    private void ApplyKeySuggestions(FieldEntry field, DataColumn col)
    {
        if (string.Equals(field.Name, Table.UniqueColumn, StringComparison.OrdinalIgnoreCase))
        {
            if (KeyColumnSuggestions() is { Count: > 0 } keySug)
            {
                field.Suggestions = keySug;
            }

            return;
        }

        // ССЫЛКА НА СУБЪЕКТА (10.10.2026) – список имён субъектов (свои, чужие, работники).
        if (IsLinkField(field.Name))
        {
            // Только выбор из списка, вписать нового нельзя (решение пользователя, 10.10.2026); первый пункт – «(без связи)».
            field.IconKind = FieldEntry.LinkChoiceKind;
            field.Suggestions = new[] { AL.Services.Lang.T(SubjectLink.NoLink) }.Concat(SubjectNames().Values.Where(n => n.Length > 0)
                .OrderBy(n => n, StringComparer.CurrentCulture)).ToList();
            return;
        }

        // СЛОВАРЬ — ТОЛЬКО ТЕКСТОВЫМ ПОЛЯМ, ЗАТО ВСЕГДА) (решение пользователя).
        //
        // Прежде список заводился по наличию значений, и выходило наоборот: у ЧИСЛОВОЙ «Цены»
        // словарь появлялся (предлагал выбрать из уже введённых сумм — бессмыслица), а у нового
        // текстового свойства, куда ещё ничего не вписали, — нет, хотя именно там он и нужен.
        //
        // Пустой список допустим: поле показывается тем же редактором со списком, список пока
        // пуст, а вписанное значение появится в нём при следующем открытии окна — список
        // собирается из словаря поля И уже введённых значений столбца (см. ValueColumnSuggestions).
        if (col.DataType != typeof(string))
        {
            field.Suggestions = null;
            return;
        }

        field.Suggestions = ValueColumnSuggestions(field.Name) ?? System.Array.Empty<string>();
    }

    /// <summary>Кэш словарей значений по имени столбца — на одно окно (запрос на каждое поле
    /// каждой записи был бы дорог: соединение с ACE стоит около трети секунды).</summary>
    private readonly Dictionary<string, IReadOnlyList<string>> _valueSuggestions = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Значения для быстрого ввода НЕключевого столбца: словарь поля И то, что уже
    /// введено в этот столбец, — объединением, без повторов, по алфавиту. Подсказка ничего не
    /// запрещает, поэтому терять из неё уже использованное значение только потому, что оно не
    /// попало в словарь, — чистый вред.</summary>
    private IReadOnlyList<string>? ValueColumnSuggestions(string column)
    {
        if (string.IsNullOrWhiteSpace(column))
        {
            return null;
        }

        if (_valueSuggestions.TryGetValue(column, out var cached))
        {
            return cached;
        }

        var seen = new HashSet<string>(StringComparer.CurrentCultureIgnoreCase);
        var values = new List<string>();

        void AddAll(IReadOnlyList<string> from)
        {
            foreach (var v in from)
            {
                var t = (v ?? string.Empty).Trim();
                if (t.Length > 0 && seen.Add(t))
                {
                    values.Add(t);
                }
            }
        }

        try
        {
            AddAll(Repository.GetFieldDictionaryValues(column));
        }
        catch
        {
            // словаря поля нет — обойдёмся введёнными значениями
        }

        try
        {
            AddAll(Repository.GetDistinctColumnValues(Table.TableName, column));
        }
        catch
        {
            // столбца нет / база недоступна — обойдёмся словарём
        }

        values.Sort(StringComparer.CurrentCultureIgnoreCase);
        _valueSuggestions[column] = values;
        return values;
    }

    /// <summary>
    /// Сохранить запись из модального окна. existing = null → вставка, иначе — правка.
    /// Возвращает true при успехе.
    /// </summary>
    public bool SaveRecord(DataRowView? existing, IReadOnlyList<FieldEntry> fields)
    {
        if (_data is null)
        {
            return false;
        }

        // Прежние пометки снимаем: поле могло стать верным без правки (например, повтор
        // названия ушёл с соседней записи), а окно вернуло бы курсор на него по старой пометке.
        foreach (var f in fields)
        {
            f.Invalid = false;
        }

        var nameField = fields
            .FirstOrDefault(f => string.Equals(f.Name, Table.UniqueColumn, StringComparison.OrdinalIgnoreCase));
        var name = nameField?.Value?.Trim() ?? string.Empty;

        if (name.Length == 0)
        {
            return FailField(nameField, $"Поле «{Table.UniqueColumn}» не может быть пустым.");
        }

        if (EnforceUniqueKey && IsDuplicate(name, existing?.Row))
        {
            return FailField(nameField, DuplicateKeyMessage(name));
        }

        // Проверка значений служебных столбцов (напр. цена — число, не отрицательное) — ДО записи,
        // как принято во всех окнах: сначала проверяем, потом трогаем базу.
        foreach (var field in fields)
        {
            if (!_data.Columns.Contains(field.Name) || IsColumnReadOnly(field.Name, existing is null))
            {
                continue;
            }

            if (ValidateFieldValue(field.Name, field.Value ?? string.Empty) is { } error)
            {
                return FailField(field, error);
            }
        }

        try
        {
            var inserting = existing is null;
            var row = inserting ? _data.NewRow() : existing!.Row;

            // Правки значений (для распространения переименования в дочерние справочники):
            // какие поля и как изменились. Только при правке существующей записи.
            var renames = new List<(string Column, string? Old, string? New)>();

            foreach (var field in fields)
            {
                if (!_data.Columns.Contains(field.Name))
                {
                    continue;
                }

                // Служебный столбец (напр. «Момент регистрации» цены) из формы не пишется —
                // его значение ставит программа в OnBeforeRowSave.
                if (IsColumnReadOnly(field.Name, inserting))
                {
                    continue;
                }

                var value = ConvertFieldValue(field.Name, field.Value);
                var newVal = value is DBNull ? null : CellText(value);

                if (!inserting)
                {
                    var oldObj = row[field.Name];
                    var oldVal = oldObj is null or DBNull ? null : CellText(oldObj);
                    if (!string.Equals(oldVal ?? string.Empty, newVal ?? string.Empty, StringComparison.CurrentCulture))
                    {
                        renames.Add((field.Name, oldVal, newVal));
                    }
                }

                row[field.Name] = value;
            }

            if (inserting)
            {
                _data.Rows.Add(row);
            }

            OnBeforeRowSave(row, inserting);

            if (!PersistChanges())
            {
                OnRowSaveFailed();
                return false;
            }

            OnAfterRowSave(inserting);
            OnRecordSaved(name, fields);

            // Ключ записи связанной таблицы должен существовать у родителя (заведём, если нет).
            SyncKeyToParent(name);

            // Изменённые значения родителя — распространить в дочерние справочники.
            foreach (var rn in renames)
            {
                PropagateRenameToChildren(rn.Column, rn.Old, rn.New);
            }

            if (inserting)
            {
                // Показать только что добавленную запись (после перечитывания таблицы).
                SelectByUnique(name);
            }
            else
            {
                // Обновляем форму текущей записи после правки.
                RebuildCurrentFields(existing);
            }

            return true;
        }
        catch (Exception ex)
        {
            try { _data.RejectChanges(); } catch { /* игнорируем */ }
            OnRowSaveFailed();
            Dialog.ShowError($"Не удалось сохранить запись. {ex.Message}");
            return false;
        }
    }

    /// <summary>
    /// Сохранить правку ячейки прямо из таблицы (без модального окна): проверяет защиту
    /// записи и уникальность, при ошибке откатывает (перечитывает таблицу).
    /// </summary>
    public void CommitCellEdit(DataRowView? rowView, string? column)
    {
        if (_data is null || rowView is null || string.IsNullOrEmpty(column))
        {
            return;
        }

        DataRow row;
        try { row = rowView.Row; } catch { return; }
        if (row.RowState is DataRowState.Detached or DataRowState.Deleted || !_data.Columns.Contains(column))
        {
            return;
        }

        // Защищённые записи (например, «Я сам») не правим — откат.
        var block = EditBlockReason(row);
        if (block is not null)
        {
            Dialog.ShowMessage(block);
            Load();
            return;
        }

        // НАБРАННОЕ ПОЛЬЗОВАТЕЛЕМ — ДО всякой обработки. Проверять надо именно его: показанное
        // значение уже отформатировано («0,00001» превращается в «0,00»), и правило «не больше
        // четырёх знаков» по нему не сработало бы НИКОГДА. У нечисловых столбцов набранное и
        // есть содержимое ячейки.
        var typedText = row[column] is null or DBNull ? string.Empty : row[column].ToString() ?? string.Empty;

        // Пустое значение — как NULL; иначе нормализуем пользовательский текст.
        if (row[column] is string s)
        {
            var t = TextNorm.Normalize(s);
            row[column] = t.Length == 0 ? DBNull.Value : t;
            typedText = t;
        }

        // ПРОВЕРКА ЗНАЧЕНИЯ — И В ТАБЛИЦЕ ТОЖЕ. Прежде её знала только форма
        // (CommitFieldEdit), и одно и то же правило (например, «Цена — не больше двух знаков»)
        // в двух режимах одного окна работало по-разному.
        if (ValidateFieldValue(column, typedText) is { } valueError)
        {
            RejectCellEdit(rowView, row, column, valueError);
            return;
        }

        // Уникальное поле: не пустое и без дублей.
        if (string.Equals(column, Table.UniqueColumn, StringComparison.OrdinalIgnoreCase))
        {
            var val = row[column] is null or DBNull ? string.Empty : row[column].ToString()!.Trim();
            if (val.Length == 0)
            {
                RejectCellEdit(rowView, row, column, $"Поле «{Table.UniqueColumn}» не может быть пустым.");
                return;
            }

            if (EnforceUniqueKey && IsDuplicate(val, row))
            {
                RejectCellEdit(rowView, row, column,
                    DuplicateKeyMessage(val));
                return;
            }
        }

        // Старое значение поля (до сохранения) — для распространения переименования в дочерний
        // справочник. После Save (AcceptChanges) версия Original уже совпадёт с текущей, поэтому
        // снимаем ДО записи.
        string? oldValue = null;
        if (row.RowState == DataRowState.Modified && row.HasVersion(DataRowVersion.Original))
        {
            var ov = row[column, DataRowVersion.Original];
            oldValue = ov is null or DBNull ? null : CellText(ov);
        }

        var newValue = row[column] is null or DBNull ? null : CellText(row[column]);

        // Служебные столбцы (напр. момент регистрации цены) и отложенные действия (архив).
        OnBeforeRowSave(row, inserting: false);

        try
        {
            Repository.Save(Table, _data);
        }
        catch (Exception ex)
        {
            try { _data.RejectChanges(); } catch { /* игнорируем */ }
            OnRowSaveFailed();
            Dialog.ShowError($"Не удалось сохранить изменение. {ex.Message}");
            Load();
            return;
        }

        OnAfterRowSave(inserting: false);

        // Правка ключевого поля связанной таблицы: значение ключа должно быть у родителя
        // (см. SyncKeyToParent). Нет — заведём там строку. Прочие поля на родителя не влияют.
        if (string.Equals(column, Table.UniqueColumn, StringComparison.OrdinalIgnoreCase))
        {
            SyncKeyToParent(newValue);
        }

        // Правка значения у РОДИТЕЛЯ — распространить переименование в дочерние таблицы, где
        // это значение встречается (если у родителя оно больше не осталось).
        PropagateRenameToChildren(column, oldValue, newValue);

        // СИНОНИМЫ ПЕРЕИМЕНОВАННОГО ЗНАЧЕНИЯ ПЕРЕЕЗЖАЮТ С НИМ: ключ таблицы «Синонимы» — текст
        // основного значения, и без переноса они осиротели бы (см. репозиторий, Synonyms).
        if (oldValue is { Length: > 0 } && newValue is { Length: > 0 }
            && !string.Equals(oldValue, newValue, StringComparison.Ordinal))
        {
            Repository.RenameSynonymsValue(column, oldValue, newValue);
            AL.Services.SynonymBook.Invalidate();
        }

        // Форма показывает ту же запись: пересобираем её. Значение приводится к своему виду
        // («120» → «120,00»), да и программа могла поправить соседние поля в OnBeforeRowSave.
        // Без этого форма показывала бы набранное, пока пользователь не перейдёт на другую запись.
        if (IsFormMode)
        {
            RebuildCurrentFields(rowView);
        }
    }

    /// <summary>
    /// Значение поля родителя изменилось — переименовать это значение в дочерних связанных
    /// таблицах (у которых ЭТО поле — ключ), рекурсивно вглубь. Делается, только если у
    /// родителя старого значения уже не осталось (у поля с повторами замену в одной строке
    /// распространять нельзя). Ошибку проглатываем: правка родителя уже сохранена.
    /// </summary>
    private void PropagateRenameToChildren(string column, string? oldValue, string? newValue)
    {
        var oldV = TextNorm.Normalize(oldValue);
        var newV = TextNorm.Normalize(newValue);
        if (oldV.Length == 0 || newV.Length == 0
            || string.Equals(oldV, newV, StringComparison.CurrentCulture))
        {
            return;
        }

        try
        {
            Repository.PropagateOwnerValueRename(Table.TableName, column, oldV, newV);
        }
        catch
        {
            // Не мешаем работе со справочником, если дочернюю таблицу обновить не удалось.
        }

        // ЭТАЛОН СТОИМОСТИ зовётся по имени объекта: переименовали денежный объект — надо
        // поправить имя и в сохранённых отчётах, и в открытой настройке «Остатков и оборотов».
        // Иначе отчёт, настроенный на этот эталон, молча стал бы считаться в основной валюте.
        // Проверять, денежный ли объект, незачем: имя эталона совпадёт только у того, кто им
        // и был.
        if (string.Equals(Table.TableName, PriceCatalog.OwnerTable, StringComparison.OrdinalIgnoreCase)
            && string.Equals(column, PriceCatalog.Owner, StringComparison.OrdinalIgnoreCase))
        {
            try
            {
                UserSettings.RenameReportStandard(oldV, newV);
            }
            catch
            {
                // Настройки недоступны — сама правка справочника уже прошла.
            }
        }

        // СУБЪЕКТ в сохранённых отчётах записан ИМЕНЕМ (критерий уровня, подпись списка,
        // сохранённый путь) — переименовали субъекта, значит и там надо поправить, иначе
        // отчёт молча откроется пустым. Касается и самого пользователя: его имя (первого
        // субъекта) тоже переименовываемо.
        if (string.Equals(Table.TableName, "Справочник субъектов", StringComparison.OrdinalIgnoreCase)
            && string.Equals(column, Table.UniqueColumn, StringComparison.OrdinalIgnoreCase))
        {
            try
            {
                UserSettings.RenameSubjectInReports(oldV, newV);
            }
            catch
            {
                // Настройки недоступны — сама правка справочника уже прошла.
            }
        }
    }

    /// <summary>
    /// Сохранить правку значения из режима формы: записать значение в текущую строку и
    /// провести обычную проверку/сохранение (как для правки ячейки таблицы).
    /// </summary>
    public void CommitFieldEdit(DataRowView? rowView, string? column, string? value)
    {
        if (_data is null || rowView is null || string.IsNullOrEmpty(column))
        {
            return;
        }

        DataRow row;
        try { row = rowView.Row; } catch { return; }
        if (row.RowState is DataRowState.Detached or DataRowState.Deleted || !_data.Columns.Contains(column))
        {
            return;
        }

        // Служебный столбец из формы не правится (перестраховка: правку гасит и IsReadOnly).
        if (IsColumnReadOnly(column, inserting: false) || IsCellReadOnly(column, row, inserting: false))
        {
            RebuildCurrentFields(rowView);
            return;
        }

        if (ValidateFieldValue(column, value ?? string.Empty) is { } error)
        {
            if (error == TextLengthRule.Message)
            {
                var field = CurrentFields.FirstOrDefault(f => f.Name == column);
                if (field is not null) field.Invalid = true;
                Dialog.ShowMessage(error);
                System.Windows.Application.Current?.Dispatcher.BeginInvoke(new Action(() =>
                    FieldFocus.RequestWithFlash(field, error: true)), System.Windows.Threading.DispatcherPriority.Background);
                return;
            }
            // ПОЛЕ ПОМЕЧАЕТСЯ ОШИБОЧНЫМ, и общий механизм (EditFlow.FocusInvalid) вернёт на
            // него курсор — как во всех окнах операций. Прежде значение просто откатывалось,
            // а курсор оставался где попало: сообщение прочитано, а править нечего.
            RebuildCurrentFields(rowView); // вернуть прежнее значение в форму
            MarkInvalidField(column);
            Dialog.ShowMessage(error);
            RequestFocusInvalid();
            return;
        }

        row[column] = ConvertFieldValue(column, value);
        CommitCellEdit(rowView, column);
    }

    /// <summary>
    /// Добавить несколько записей (по ярлыкам) за одну операцию. Сначала проверяются
    /// все ярлыки (пустое имя, дубли в базе и между ярлыками); при ошибке не
    /// добавляется ни одна запись. Возвращает true при успехе.
    /// </summary>
    public bool SaveRecords(IReadOnlyList<IReadOnlyList<FieldEntry>> records)
    {
        if (_data is null || records.Count == 0)
        {
            return false;
        }

        // Прежние пометки снимаем (см. SaveRecord).
        foreach (var f in records.SelectMany(r => r))
        {
            f.Invalid = false;
        }

        // Проверка всех ярлыков до вставки.
        var names = new List<string>();
        for (var i = 0; i < records.Count; i++)
        {
            var nameField = records[i]
                .FirstOrDefault(f => string.Equals(f.Name, Table.UniqueColumn, StringComparison.OrdinalIgnoreCase));
            var name = nameField?.Value?.Trim() ?? string.Empty;

            if (name.Length == 0)
            {
                return FailField(nameField, $"Ярлык {i + 1}: поле «{Table.UniqueColumn}» не может быть пустым.");
            }

            if (EnforceUniqueKey && IsDuplicate(name, null))
            {
                return FailField(nameField, DuplicateKeyMessage(name));
            }

            foreach (var field in records[i])
            {
                if (!_data.Columns.Contains(field.Name) || IsColumnReadOnly(field.Name, inserting: true))
                {
                    continue;
                }

                if (ValidateFieldValue(field.Name, field.Value ?? string.Empty) is { } error)
                {
                    return FailField(field, records.Count > 1 && error != TextLengthRule.Message ? $"Ярлык {i + 1}: {error}" : error);
                }
            }

            // Повтор в ярлыках: неладен ВТОРОЙ из одинаковых (этот) — на него и курсор.
            if (EnforceUniqueKey && names.Any(n => string.Equals(n, name, StringComparison.OrdinalIgnoreCase)))
            {
                return FailField(nameField, $"Значение «{name}» повторяется в ярлыках.");
            }

            names.Add(name);
        }

        try
        {
            foreach (var fields in records)
            {
                var row = _data.NewRow();
                foreach (var field in fields)
                {
                    if (!_data.Columns.Contains(field.Name) || IsColumnReadOnly(field.Name, inserting: true))
                    {
                        continue;
                    }

                    row[field.Name] = ConvertFieldValue(field.Name, field.Value);
                }

                _data.Rows.Add(row);
                OnBeforeRowSave(row, inserting: true);
            }

            if (!PersistChanges())  // сохраняет и перечитывает таблицу (были вставки)
            {
                OnRowSaveFailed();
                return false;
            }

            OnAfterRowSave(inserting: true);
            for (var i = 0; i < records.Count && i < names.Count; i++)
            {
                OnRecordSaved(names[i], records[i]);
            }

            // Ключи новых записей связанной таблицы поднимаем к родителю (если их там нет).
            foreach (var name in names)
            {
                SyncKeyToParent(name);
            }

            SelectByUnique(names[0]);
            return true;
        }
        catch (Exception ex)
        {
            try { _data.RejectChanges(); } catch { /* игнорируем */ }
            OnRowSaveFailed();
            Dialog.ShowError($"Не удалось сохранить записи. {ex.Message}");
            return false;
        }
    }

    /// <summary>
    /// ПОКАЗАТЬ ОКНО СРАЗУ С ФОКУСОМ НА ВЫБРАННОЙ ЗАПИСИ. Ставится переходом «за конкретной
    /// записью» (см. <see cref="ReferenceNavViewModel"/>): в таблице БЕЗ ФОКУСА выделение серое,
    /// и найденную строку почти не видно — а ради неё переход и делался. Снимает признак само
    /// окно, поставив фокус.
    /// </summary>
    public bool FocusSelectedOnShow { get; set; }

    /// <summary>
    /// ОТКРЫТЬ ОКНО ПРАВКИ ВЫБРАННОЙ ЗАПИСИ СРАЗУ, как только справочник показан. Просьба
    /// приходит извне – переходом «изменить цену» (Ctrl по значку цены в списках объектов):
    /// человеку нужна не таблица, а поле цены, и лишний щелчок по карандашу тут только мешает.
    /// Признак ОДНОРАЗОВЫЙ: окно снимает его, открыв правку.
    /// </summary>
    public bool EditSelectedOnShow { get; set; }

    /// <summary>
    /// ПОЛЕ, РАДИ КОТОРОГО ПРИШЛИ («Цена», «Валюта»). Нужно режиму ФОРМЫ: окна правки записи
    /// там нет вовсе, правится значение ТЕКУЩЕГО поля, — и встать надо именно на это.
    /// Пусто либо поля в записи нет — правку не открываем: править наугад первое поле
    /// (обычно «Название») значило бы сделать не то, за чем шли.
    /// </summary>
    public string? EditFieldOnShow { get; set; }

    /// <summary>
    /// Выбрать запись по значению уникального поля. Нужно после добавления (встать на новую
    /// запись) и переходу «посмотреть цену» из окон объектов: справочник открывается сразу на
    /// нужном названии. Прокрутка к строке — сама, по смене выбора (см. окно).
    /// </summary>
    public void SelectByUnique(string? name)
    {
        if (View is null || string.IsNullOrWhiteSpace(name))
        {
            return;
        }

        name = name.Trim();

        for (var i = 0; i < View.Count; i++)
        {
            var v = View[i][Table.UniqueColumn];
            if (v is not (null or DBNull) &&
                string.Equals(v.ToString()!.Trim(), name, StringComparison.OrdinalIgnoreCase))
            {
                SelectedRow = View[i];
                return;
            }
        }
    }

    /// <summary>
    /// Отказ по неповторимости ключа. Отдельным методом потому, что повтор ищется по ВСЕЙ
    /// таблице, а показана пользователю может быть лишь её часть: у субъектов — один ярлык из
    /// двух. Тогда «уже существует» про запись, которой на экране нет, выглядит поломкой, и
    /// подкласс уточняет, где именно она лежит.
    /// </summary>
    protected virtual string DuplicateKeyMessage(string name)
        => $"Значение «{name}» в поле «{Table.UniqueColumn}» уже существует.";

    private bool IsDuplicate(string name, DataRow? exclude)
    {
        if (_data is null)
        {
            return false;
        }

        foreach (DataRow r in _data.Rows)
        {
            if (r.RowState == DataRowState.Deleted || ReferenceEquals(r, exclude))
            {
                continue;
            }

            var v = r[Table.UniqueColumn];
            if (v is not (null or DBNull) &&
                string.Equals(v.ToString()!.Trim(), name, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Можно ли удалить (или освободить – ReleaseUsedRecord) хотя бы одну из строк. Ничего не меняет; причины отказа –
    /// в <paramref name="refusal"/> (теми же словами, что и после удаления).
    /// </summary>
    private bool AnyDeletable(IReadOnlyList<DataRowView> rows, out List<string> refusal)
    {
        refusal = new List<string>();
        var blocked = 0;
        foreach (var rv in rows)
        {
            DataRow row;
            try { row = rv.Row; } catch { continue; }

            if (row.RowState is DataRowState.Detached or DataRowState.Deleted)
            {
                continue;
            }

            if (DeleteBlockReason(row) is { } reason)
            {
                if (!refusal.Contains(reason))
                {
                    refusal.Add(reason);
                }

                continue;
            }

            var id = row[Table.IdColumn];
            if (id is (null or DBNull) || Repository.CountReferences(Table, id) == 0 || CanReleaseUsedRecord(row, id))
            {
                return true;
            }

            blocked++;
        }

        if (blocked > 0)
        {
            refusal.Add($"Не удалено записей (используются в базе): {blocked}.");
        }

        return false;
    }

    /// <summary>Можно ли освободить занятую запись без удаления (проверка для <see cref="ReleaseUsedRecord"/>).</summary>
    protected virtual bool CanReleaseUsedRecord(DataRow row, object id) => false;

    /// <summary>
    /// Удалить выбранные строки (с подтверждением). Записи, используемые в
    /// связанной таблице, не удаляются — по ним выводится сообщение.
    /// </summary>
    public void DeleteRows(IReadOnlyList<DataRowView> rows)
    {
        if (_data is null || rows.Count == 0)
        {
            return;
        }

        // СПЕРВА – ВОЗМОЖНО ЛИ УДАЛЕНИЕ, ПОТОМ ВОПРОС (решение пользователя, 04.10.2026; прежде записи удалялись сразу,
        // без вопроса): нечего удалить (защищённые и занятые записи) – только сообщение об отказе; есть что – «Удалить?».
        // Отказ по отдельным записям из выделенных сообщается после удаления остальных, как прежде.
        if (!AnyDeletable(rows, out var refusal))
        {
            if (refusal.Count > 0)
            {
                Dialog.ShowMessage(string.Join("\n", refusal));
            }

            return;
        }

        if (!Dialog.Confirm(rows.Count == 1 ? "Удалить запись?" : "Удалить выделенные записи?", "Удаление"))
        {
            return;
        }

        var blocked = 0;

        // Сколько записей ДЕЙСТВИТЕЛЬНО удалено — только ради зелёной вспышки: подсвечивать
        // кнопку, когда всё выделенное оказалось защищённым или занятым, значило бы сказать
        // «сделано» о том, чего не сделано.
        var deleted = 0;
        var protectedReasons = new HashSet<string>();

        // Занятые записи, освобождённые без удаления (см. ReleaseUsedRecord) — что сделано с каждой.
        var releasedNotes = new List<string>();
        try
        {
            // КУРСОР ОЖИДАНИЯ НА ВСЁ ДЕЙСТВИЕ — включая перебор строк, а не только запись.
            // Проверка ссылок (CountReferences) идёт ОТДЕЛЬНЫМ запросом на каждую выделенную
            // запись, и на нескольких десятках строк ожидание начинается задолго до Save.
            using (AL.Services.UiBusy.Scope())
            {
                foreach (var rv in rows)
                {
                    DataRow row;
                    try { row = rv.Row; } catch { continue; }

                    if (row.RowState is DataRowState.Detached or DataRowState.Deleted)
                    {
                        continue;
                    }

                    // Защищённые записи (например, «Я сам»).
                    var reason = DeleteBlockReason(row);
                    if (reason is not null)
                    {
                        protectedReasons.Add(reason);
                        continue;
                    }

                    var id = row[Table.IdColumn];
                    if (id is not (null or DBNull) && Repository.CountReferences(Table, id) > 0)
                    {
                        // ЗАНЯТУЮ ЗАПИСЬ ИНОГДА МОЖНО ОСВОБОДИТЬ, НЕ УДАЛЯЯ (см. ReleaseUsedRecord):
                        // название, за которым остались одни отменённые объекты.
                        if (ReleaseUsedRecord(row, id) is { } note)
                        {
                            releasedNotes.Add(note);
                            continue;
                        }

                        blocked++;
                        continue; // используется в базе — не удаляем
                    }

                    try
                    {
                        OnRowDeleting(row, id);
                    }
                    catch (Exception ex)
                    {
                        protectedReasons.Add(ex.Message);
                        continue;
                    }

                    row.Delete();
                    deleted++;
                }

                Repository.Save(Table, _data);
                Load();
            }

            var messages = new List<string>(protectedReasons);
            if (blocked > 0)
            {
                messages.Add($"Не удалено записей (используются в базе): {blocked}.");
            }

            messages.AddRange(releasedNotes);

            if (messages.Count > 0)
            {
                Dialog.ShowMessage(string.Join("\n", messages));
            }

            // Записи ушли молча (сообщения при удачном удалении нет вовсе) — зелёная вспышка
            // на кнопке и есть единственный знак, что удаление состоялось.
            if (deleted > 0)
            {
                AL.Views.UiFlash.Ok();
            }
        }
        catch (Exception ex)
        {
            try { _data.RejectChanges(); } catch { /* игнорируем */ }
            Dialog.ShowError($"Не удалось удалить записи. {ex.Message}");
        }
    }

    // ==================== Поля (столбцы) ====================

    // Добавление, переименование и удаление полей выполняются из встроенной панели
    // «Поля справочника» (см. FieldsPanel): имя вводится в форме, как при добавлении
    // поля операции, а не отдельным вопросом-сообщением.

    /// <summary>Добавить новое текстовое поле. false — имя не подошло (сообщение показано).</summary>
    public bool AddField(string name)
    {
        if (_data is null)
        {
            return false;
        }

        // Нормализация пользовательского ввода: регистр, лишние пробелы, обрезка по краям
        // (тот же приём, что для значений записей).
        name = TextNorm.Normalize(name ?? string.Empty);
        if (name.Length == 0)
        {
            Dialog.ShowMessage("Название поля не может быть пустым.");
            return false;
        }

        if (_data.Columns.Contains(name))
        {
            Dialog.ShowMessage($"Поле «{name}» уже существует.");
            return false;
        }

        if (Repository.CharacteristicNameExists(name))
        {
            Dialog.ShowMessage(
                $"Поле «{name}» задействовано в одном из справочников. Поля с одинаковыми "
                    + $"названиями не допускаются.");
            return false;
        }

        var badName = InvalidFieldNameReason(name);
        if (badName is not null)
        {
            Dialog.ShowMessage(badName);
            return false;
        }

        try
        {
            Repository.AddTextColumn(Table, name);
            Load();
            return true;
        }
        catch (Exception ex)
        {
            Dialog.ShowError($"Не удалось добавить поле «{name}». {ex.Message}");
            return false;
        }
    }

    /// <summary>Переименовать поле. false — имя не подошло (сообщение показано).</summary>
    public bool RenameField(string oldName, string newName)
    {
        if (_data is null)
        {
            return false;
        }

        newName = TextNorm.Normalize(newName ?? string.Empty);
        if (newName.Length == 0)
        {
            Dialog.ShowMessage("Название поля не может быть пустым.");
            return false;
        }

        if (string.Equals(newName, oldName, StringComparison.Ordinal))
        {
            return true; // ничего не изменилось
        }

        // Совпадение с любым существующим полем (кроме самого себя) недопустимо.
        if (!string.Equals(newName, oldName, StringComparison.OrdinalIgnoreCase) &&
            _data.Columns.Contains(newName))
        {
            Dialog.ShowMessage($"Поле «{newName}» уже существует.");
            return false;
        }

        var badName = InvalidFieldNameReason(newName);
        if (badName is not null)
        {
            Dialog.ShowMessage(badName);
            return false;
        }

        try
        {
            Repository.RenameColumn(Table, oldName, newName);
            Repository.RenameHiddenField(Table.TableName, oldName, newName); // сохранить скрытость при переименовании
            Load();
            return true;
        }
        catch (Exception ex)
        {
            Dialog.ShowError($"Не удалось переименовать поле «{oldName}». {ex.Message}");
            return false;
        }
    }

    /// <summary>
    /// Удалить пользовательское поле со всеми его значениями. Спрашивает подтверждение:
    /// в отличие от записи, поле уносит с собой данные всех записей справочника.
    /// </summary>
    public bool DeleteField(string name)
    {
        if (_data is null || string.IsNullOrWhiteSpace(name))
        {
            return false;
        }

        name = name.Trim();
        var match = RenamableColumns()
            .FirstOrDefault(c => string.Equals(c, name, StringComparison.OrdinalIgnoreCase));

        if (match is null)
        {
            Dialog.ShowMessage($"Поле «{name}» нельзя удалить или его нет в справочнике.");
            return false;
        }

        // Запрет удаления — ТОЛЬКО для справочника объектов: удаление свойства с
        // использованными значениями могло бы дать одинаковые объекты на текущую дату.
        // У субъектов (и полей фаз/операций) удаление данных учёта не повреждает —
        // там свойство можно удалять свободно. Устаревшее поле всегда можно СКРЫТЬ.
        if (string.Equals(Table.TableName, "Справочник объектов", StringComparison.OrdinalIgnoreCase)
            && Repository.ColumnHasValues(Table.TableName, match))
        {
            Dialog.ShowMessage(
                $"Поле «{match}» задействовано в «Свойствах объектов», поэтому его "
                    + $"нельзя удалить.");
            return false;
        }

        if (!Dialog.Confirm(
                $"При удалении поля «{match}» будут потеряны все относящиеся к нему данные. Удалить?",
                "Удаление поля"))
        {
            return false;
        }

        try
        {
            Repository.DropColumn(Table, match);
            Repository.SetFieldHidden(Table.TableName, match, false); // убрать из реестра, если было скрыто
            Load();
            return true;
        }
        catch (Exception ex)
        {
            Dialog.ShowError($"Не удалось удалить поле «{match}». {ex.Message}");
            return false;
        }
    }

    /// <summary>
    /// Почему имя поля недопустимо (null — годится). Access не разрешает в именах столбцов
    /// точку, восклицательный знак, обратную кавычку и квадратные скобки, а также слишком
    /// длинные имена — иначе создание/переименование столбца падает сырой ошибкой. Общая с
    /// деревом связанных таблиц (<see cref="ReferenceNavViewModel"/>, ввод имени ветки).
    /// </summary>
    internal static string? InvalidFieldNameReason(string name)
    {
        foreach (var ch in name)
        {
            if (ch is '.' or '!' or '`' or '[' or ']')
            {
                return "Имя поля не может содержать символы . ! ` [ ] – уберите их.";
            }
        }

        if (name.Length > 64)
        {
            return "Имя поля слишком длинное (не более 64 символов).";
        }

        return null;
    }

    /// <summary>
    /// Имена всех полей, кроме ID (в порядке следования). <paramref name="forOperations"/> —
    /// список для ОКОН ОПЕРАЦИЙ: оттуда служебная «Цена» исключается (операция ценой не
    /// распоряжается, и записывать её в справочник вместе со свойствами объекта нельзя —
    /// затёрла бы заданную цену).
    /// </summary>
    public IReadOnlyList<string> ValueColumns(bool forOperations = false)
    {
        var list = new List<string>();
        if (_data is null)
        {
            return list;
        }

        var objectsCatalog = string.Equals(Table.TableName, "Справочник объектов", StringComparison.OrdinalIgnoreCase);
        foreach (DataColumn col in _data.Columns)
        {
            // ID и СЛУЖЕБНЫЕ столбцы окна («__…») в список полей не идут. Служебных здесь
            // прежде не проверяли, и это было миной: такой столбец в базе НЕ СУЩЕСТВУЕТ, а
            // список отсюда попадает прямо в INSERT/UPDATE/SELECT справочника объектов
            // (ObjectCatalog) — запрос ложился бы с «неизвестное поле».
            if (string.Equals(col.ColumnName, Table.IdColumn, StringComparison.OrdinalIgnoreCase)
                || IsHiddenColumn(col.ColumnName))
            {
                continue;
            }

            // «Валюта» — служебное поле самого справочника (05.10.2026): в операциях не участвует.
            if (objectsCatalog && forOperations && PriceCatalog.IsCurrency(col.ColumnName))
            {
                continue;
            }

            // «Цена» и коэффициенты перевода — служебные поля: в операциях не участвуют
            // (см. описание метода).
            if (objectsCatalog && forOperations && PriceCatalog.IsService(col.ColumnName))
            {
                continue;
            }

            list.Add(col.ColumnName);
        }

        return list;
    }

    // ==================== Дополнительные справочники ====================

    /// <summary>
    /// Открыть дополнительный справочник. Это ОБЫЧНЫЙ справочник — та же модель и то же
    /// окно: правка записей, свои поля, и у его полей тоже можно завести справочник.
    /// Отличие одно: ключевое поле переименовать отсюда нельзя, его имя задаётся
    /// справочником-владельцем.
    /// </summary>
    public void OpenExtraReference(ExtraReference link)
    {
        var options = new ReferenceTableOptions
        {
            TableName = link.TableName,
            IdColumn = "ID",
            UniqueColumn = link.Field
        };

        // Номер допсправочника (N) в заголовок НЕ выводим — только смысловое имя.
        var vm = ForExtra($"Допсправочник: {link.Field}", options, Repository, Dialog, Shell,
            WindowLevel + 2, refNumber: link.Id);
        vm.Tree = Tree; // то же дерево — иконка перехода работает и во вложенном окне
        vm.Load();
        Shell.ShowModal(vm, blocksMenu: false);
    }

    /// <summary>
    /// Показан встроенным окном (дополнительный справочник), а не страницей меню —
    /// значит, нужна кнопка «Назад»: иначе из окна нет выхода.
    /// </summary>
    /// <summary>
    /// Показан встроенным окном, а не страницей меню. ЗАДАЁТСЯ И ПОСЛЕ СОЗДАНИЯ:
    /// «Субъекты» и «Объекты» живут в приложении постоянно, и одна и та же страница
    /// бывает то страницей, то окном — смотря откуда её открыли.
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowsEmbeddedHeader))]
    private bool _showBackButton;

    /// <summary>
    /// Дерево связанных таблиц этого справочника (иерархия «справочник → свойства → их
    /// справочники»). Пункт меню открывает саму таблицу, а дерево вызывается иконкой из
    /// её окна. Задаётся при сборке (корневые справочники) и передаётся вложенным окнам.
    /// null — дерева нет (иконка скрыта).
    /// </summary>
    public ReferenceNavViewModel? Tree { get; set; }

    /// <summary>Есть ли дерево — для показа иконки перехода к нему.</summary>
    public bool HasTree => Tree is not null;

    /// <summary>
    /// Структура (поля) этого справочника редактируется В ДЕРЕВЕ, а не на самой таблице.
    /// Тогда таблица — только для ДАННЫХ: кнопки «Поля» (создание/правка полей) и «Дерево»
    /// на ней прячутся (в дерево возвращаются кнопкой «Назад»). Ставится там, где дерево
    /// сделано первым экраном справочника (сейчас — «Справочник объектов» и его
    /// допсправочники).
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowFieldsButton))]
    [NotifyPropertyChangedFor(nameof(ShowTreeButton))]
    private bool _structureViaTree;

    /// <summary>Показывать кнопку «Поля» (создание/правка полей). Скрыта, если структура — в дереве.</summary>
    public bool ShowFieldsButton => !StructureViaTree;

    /// <summary>Показывать кнопку «Дерево». Скрыта, если дерева нет или структура ведётся деревом-страницей.</summary>
    /// <summary>
    /// Значок «Иерархия» есть ВСЕГДА, когда дерево вообще есть. Прежде он прятался как раз
    /// там, где нужнее всего, — в таблице, ОТКРЫТОЙ ИЗ ДЕРЕВА (StructureViaTree): вернуться
    /// назад можно было только кнопкой «Назад», а в цепочке окон в ней легко запутаться.
    /// Кнопку «Поля» это не касается: структура при StructureViaTree и правда ведётся деревом.
    /// </summary>
    public bool ShowTreeButton => HasTree;

    /// <summary>
    /// Показывать кнопку «Архив цен» — в самом справочнике объектов (журнал цен ведётся по его
    /// записям) и в СЛОВАРЕ ВАЛЮТ: цена неосновной валюты задаётся в основной, и из словаря
    /// валют в архив ходят так же часто. В прочих справочниках кнопки нет.
    /// </summary>
    public virtual bool ShowPriceArchiveButton => IsCurrencyDictionary;

    /// <summary>
    /// Значок «Посмотреть операцию» (строка записана операцией). Только в «Архиве цен» (решение
    /// пользователя, 13.09.2026); в прочих справочниках записи операциями не пишутся.
    /// </summary>
    public virtual bool ShowOperationsLink => false;

    /// <summary>
    /// Показывать ли кнопку «Индивидуальные настройки». Только в справочнике субъектов, на
    /// ярлыке «Чужие»: настройка про переписку с контрагентом, а со своими её не ведут
    /// (решение пользователя).
    /// </summary>
    public virtual bool ShowSubjectSettingsButton => false;

    /// <summary>
    /// СВОЙ значок столбца «Тип» (ключ ресурса DataTemplate). Пусто — общий выбор окна
    /// (субъект, объект, три точки допсправочника). Заведено ради «Архива цен»: журнал —
    /// формально допсправочник, но три точки в нём ничего не говорят.
    /// </summary>
    public virtual string? TypeIconKey => IsCurrencyDictionary ? "CurrencyRowIcon" : null;

    /// <summary>
    /// ЯРЛЫКИ КОЭФФИЦИЕНТОВ ПАР (решение пользователя, 13.10.2026): у «Коэффициентов» и «Архива цен» таблица справочника – ярлык
    /// «Основные», за ним – К↔М, К↔П, К↔О, К↔Д, К↔К. null – ярлыков нет (прочие справочники).
    /// </summary>
    public virtual IReadOnlyList<PairFactorsViewModel>? PairTabs => null;

    /// <summary>Ярлыки пар есть (полоса видна).</summary>
    public bool HasPairTabs => PairTabs is not null;

    /// <summary>Подписи полосы: «Основные», затем виды пар.</summary>
    public IReadOnlyList<string> PairTabHeaders
        => PairTabs is { } tabs ? new[] { "Основные" }.Concat(tabs.Select(t => t.Header)).ToList() : Array.Empty<string>();

    private int _pairTabIndex;

    /// <summary>Открытый ярлык: 0 – «Основные» (таблица справочника), далее – пары; ярлык пары при открытии перечитывается.</summary>
    public int PairTabIndex
    {
        get => _pairTabIndex;
        set
        {
            var v = Math.Max(0, value);
            if (!SetProperty(ref _pairTabIndex, v))
            {
                return;
            }

            OnPropertyChanged(nameof(ShowsMainTab));
            OnPropertyChanged(nameof(ShowsPairTab));
            OnPropertyChanged(nameof(SelectedPairTab));
            WatchPairTab();
            NotifyEditIcons();
            OnPropertyChanged(nameof(ShowRevalueShown));
            OnPropertyChanged(nameof(ShowTreeShown));
            if (SelectedPairTab is { } tab)
            {
                tab.Load();
                tab.Search(SearchText);
            }
        }
    }

    // ЗНАЧКИ ПРАВКИ И ПОИСК – НАД ЯРЛЫКАМИ И ДЛЯ ОТКРЫТОЙ ТАБЛИЦЫ (решение пользователя, 13.10.2026): на ярлыке пары «Добавить,
    // Изменить, Удалить запись» ведут его пары (у журнала пар – его строки, как у «Архива цен»); строка поиска общая; прочие инструменты
    // («Переоценить», дерево) относятся к таблице справочника и на ярлыке пары скрыты.

    /// <summary>«Добавить запись» доступна в открытой таблице.</summary>
    // ПРИТУШЕНЫ, ГДЕ КОМАНДА НЕВЫПОЛНИМА (стандарт, решение пользователя, 13.10.2026): «Изменить» и «Удалить» – без выделенной
    // записи (пустая таблица, ничего не выбрано); «Добавить» – где записи не заводятся. Ярлык пары и журнал пар – правятся.
    public bool CanAddShown => SelectedPairTab is not null || CanAddRecords;

    /// <summary>«Изменить запись» доступна в открытой таблице.</summary>
    public bool CanEditShown => SelectedPairTab is { } t ? t.Selected is not null : CanEditRecords && SelectedRow is not null;

    /// <summary>«Удалить запись» доступна в открытой таблице.</summary>
    public bool CanDeleteShown => SelectedPairTab is { } t ? t.Selected is not null : CanDeleteRecords && SelectedRow is not null;

    /// <summary>«Переоценить» – только с выделенными названиями.</summary>
    public bool CanRevalueShown => SelectedRow is not null;

    private PairFactorsViewModel? _watchedTab;

    /// <summary>Выделение на ярлыке пары сменилось – доступность значков правки.</summary>
    private void WatchPairTab()
    {
        if (_watchedTab is not null)
        {
            _watchedTab.PropertyChanged -= OnPairTabChanged;
        }

        _watchedTab = SelectedPairTab;
        if (_watchedTab is not null)
        {
            _watchedTab.PropertyChanged += OnPairTabChanged;
        }
    }

    private void OnPairTabChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(PairFactorsViewModel.Selected) or nameof(PairFactorsViewModel.View))
        {
            NotifyEditIcons();
        }
    }

    /// <summary>Пересчитать доступность значков правки.</summary>
    protected void NotifyEditIcons()
    {
        OnPropertyChanged(nameof(CanAddShown));
        OnPropertyChanged(nameof(CanEditShown));
        OnPropertyChanged(nameof(CanDeleteShown));
        OnPropertyChanged(nameof(CanRevalueShown));
    }

    /// <summary>Переоценка – только на «Основных».</summary>
    public bool ShowRevalueShown => ShowRevalue && ShowsMainTab;

    /// <summary>Дерево связанных таблиц – только на «Основных».</summary>
    public bool ShowTreeShown => ShowTreeButton && ShowsMainTab;

    /// <summary>Открыт ярлык «Основные» (у справочников без ярлыков – всегда).</summary>
    public bool ShowsMainTab => PairTabIndex == 0 || PairTabs is null;

    /// <summary>Открыт ярлык пары.</summary>
    public bool ShowsPairTab => !ShowsMainTab;

    /// <summary>Модель открытого ярлыка пары (null – «Основные»).</summary>
    public PairFactorsViewModel? SelectedPairTab
        => PairTabs is { } tabs && PairTabIndex > 0 && PairTabIndex <= tabs.Count ? tabs[PairTabIndex - 1] : null;

    /// <summary>
    /// Открыть журнал цен встроенным окном. Реализация ОБЩАЯ: журнал один на всю Систему, и
    /// открывается он одинаково — и из справочника объектов, и из словаря валют.
    /// Окно не блокирует меню: оно смотровое.
    /// </summary>
    public virtual void OpenPriceArchive()
    {
        var vm = PriceArchiveViewModel.Create(Repository, Dialog, Shell, WindowLevel + 2);
        vm.Load();
        if (vm.HasPairTabs && PairTabIndex > 0)
        {
            vm.PairTabIndex = PairTabIndex;   // «Архив цен» с ярлыка пары – сразу на журнал этого вида (13.10.2026)
        }

        Shell.ShowModal(vm, blocksMenu: false);
    }

    /// <summary>Открыть дерево связанных таблиц встроенным окном (с «Назад»).</summary>
    public void OpenTree()
    {
        if (Tree is null)
        {
            return;
        }

        Tree.ShowFromTable();
    }

    /// <summary>
    /// Номер окна в цепочке: страница справочника — 0, её окно полей — 1, дополнительный
    /// справочник — 2, его окно полей — 3 и так далее. Нужен для нумерации заголовков:
    /// вложенность бывает глубокой, и без номеров в ней теряешься.
    /// </summary>
    public int WindowLevel { get; init; }

    /// <summary>
    /// «НАЗАД» ОКНА-СТРАНИЦЫ БЕЗ ПУНКТА МЕНЮ («Коэффициенты» – под «Свойствами», решение пользователя, 28.10.2026): в предыдущее окно
    /// (история главного окна). Встроенным окном таблица по-прежнему просто закрывается.
    /// </summary>
    private Action? _pageBack;
    public Action? PageBack
    {
        get => _pageBack;
        set
        {
            if (SetProperty(ref _pageBack, value)) OnPropertyChanged(nameof(ShowsEmbeddedHeader));
        }
    }

    /// <summary>Страница получает шапку от оболочки; собственная нужна только встроенному окну.</summary>
    public bool ShowsEmbeddedHeader => ShowBackButton && PageBack is null;

    [RelayCommand]
    private void Back()
    {
        if (PageBack is { } back && !ReferenceEquals(Shell.OverlayContent, this))
        {
            back();
            return;
        }

        Shell.CloseModal(true);
    }

    // ==================== Связь с родителем (для доп-справочников) ====================

    private ExtraReference? _parentLink;
    private bool _parentLinkResolved;

    /// <summary>
    /// Связь, в которой ЭТА таблица — дочерняя (доп-справочник): её ключевое поле ссылается
    /// на поле родителя. null — таблица не является связанной (обычный справочник).
    /// Результат кэшируется (структура связей в пределах окна не меняется).
    /// </summary>
    private ExtraReference? ParentLink()
    {
        if (!_parentLinkResolved)
        {
            _parentLinkResolved = true;
            try
            {
                _parentLink = Repository.GetExtraReferences().FirstOrDefault(
                    r => string.Equals(r.TableName, Table.TableName, StringComparison.OrdinalIgnoreCase));
            }
            catch
            {
                _parentLink = null; // реестр связей недоступен — молча считаем обычным справочником
            }
        }

        return _parentLink;
    }

    /// <summary>
    /// Значение ключевого поля строки доп-справочника должно существовать у родителя —
    /// если нет, заводим там строку. Для обычного справочника (не связанного) — ничего.
    /// Ошибку записи в родителя проглатываем: сохранение самого доп-справочника уже прошло.
    /// </summary>
    protected virtual void SyncKeyToParent(string? value)
    {
        if (ParentLink() is not { } link)
        {
            return;
        }

        var v = TextNorm.Normalize(value);
        if (v.Length == 0)
        {
            return;
        }

        try
        {
            Repository.EnsureOwnerFieldValue(link.OwnerTable, link.Field, v);
        }
        catch
        {
            // Не мешаем работе с доп-справочником, если родителя пополнить не удалось.
        }
    }

    /// <summary>Скрыто ли поле — для значка «глаз» в списке полей.</summary>
    public bool IsFieldHidden(string field) => Repository.IsFieldHidden(Table.TableName, field);

    /// <summary>Переключить видимость поля; возвращает НОВОЕ состояние (true — теперь скрыто).</summary>
    public bool ToggleFieldHidden(string field)
    {
        var nowHidden = !Repository.IsFieldHidden(Table.TableName, field);
        Repository.SetFieldHidden(Table.TableName, field, nowHidden);
        return nowHidden;
    }

    /// <summary>Есть ли у поля дополнительный справочник (для пометки в заголовке).</summary>
    public bool HasExtraReference(string field)
        => Repository.FindExtraReference(Table.TableName, field) is not null;

    /// <summary>
    /// Связать поле с дополнительным справочником: создать его, если ещё нет, и вернуть
    /// связь. Повторный вызов ничего не создаёт — просто открывает существующий.
    /// </summary>
    public ExtraReference LinkField(string field)
        => Repository.CreateExtraReference(Table.TableName, field);

    /// <summary>Поля, которые можно переименовать (кроме ID и уникального поля).</summary>
    public IReadOnlyList<string> RenamableColumns()
    {
        var list = new List<string>();
        if (_data is null)
        {
            return list;
        }

        foreach (DataColumn col in _data.Columns)
        {
            if (string.Equals(col.ColumnName, Table.IdColumn, StringComparison.OrdinalIgnoreCase) ||
                string.Equals(col.ColumnName, Table.UniqueColumn, StringComparison.OrdinalIgnoreCase) ||
                IsHiddenColumn(col.ColumnName))
            {
                continue;
            }

            list.Add(col.ColumnName);
        }

        return list;
    }

    /// <summary>
    /// Записать правки в базу. Возвращает false, если запись не удалась (сообщение уже показано,
    /// правки откачены): вызывающий не должен считать сохранение состоявшимся — иначе, например,
    /// прежняя цена ушла бы в архив при несостоявшейся записи новой.
    /// </summary>
    private bool PersistChanges()
    {
        if (_data is null)
        {
            return false;
        }

        // После вставки перечитываем таблицу, чтобы у новых строк были реальные ID.
        var hadInserts = _data.GetChanges(DataRowState.Added) is not null;

        try
        {
            SaveData(_data);
            if (hadInserts)
            {
                Load();
            }

            return true;
        }
        catch (Exception ex)
        {
            try { _data.RejectChanges(); } catch { /* игнорируем */ }
            Dialog.ShowError($"Не удалось сохранить изменения. {ex.Message}");
            return false;
        }
    }

    /// <summary>Записать изменения таблицы в базу (Свойства субъектов – вместе с объектами-людьми, см. SubjectsViewModel).</summary>
    protected virtual void SaveData(DataTable data) => Repository.Save(Table, data);

    // ==================== Поиск ====================

    partial void OnSearchTextChanged(string value)
    {
        ApplyFilter();
        SelectedPairTab?.Search(value);   // строка поиска общая – и ярлыку пары (13.10.2026)
    }

    protected void ApplyFilter()
    {
        if (View is null || _data is null)
        {
            return;
        }

        // ЗАКРЕПЛЁННЫЙ ОТБОР идёт ПЕРВЫМ и не снимается ни поиском, ни сбоем разбора: он
        // выражает не желание пользователя, а требование операции (см. LockedSimpleOnly).
        // Потому и считается ДО try: в catch он обязан уцелеть, иначе окно «Добавить» молча
        // показало бы составные и сложные названия — ровно те, что запись потом отвергнет.
        //
        // ⚠️ ПОСЛАБЛЕНИЕ «ЖИВЫХ НЕТ — СВОЙСТВА НЕ ОПРЕДЕЛЕНЫ» СНЯТО (замечено пользователем).
        // Оно позволяло завести объект под названием полностью разобранного составного — но
        // в списке такие названия стояли со значком составного, под отбором «элементарный и
        // простой», и отбор выглядел неработающим. Окно обязано показывать то, что обещает.
        //
        // Названия, под которыми объектов ещё не заводили, отбор пропускает: свойства у них не
        // определены (−1), а «−1 <> 1» — правда. Иначе первый объект нельзя было бы завести
        // вовсе.
        var locked = LockedSimpleOnly
            && _data.Columns.Contains(ObjectsRefViewModel.TraitComposite)
            && _data.Columns.Contains(ObjectsRefViewModel.TraitComplex)
                ? $"[{ObjectsRefViewModel.TraitComposite}] <> 1 "
                    + $"AND [{ObjectsRefViewModel.TraitComplex}] <> 1"
                : string.Empty;

        // ОТБОР ОТКРЫТОГО ЯРЛЫКА — там же, где закреплённый, и по той же причине: он выражает
        // не желание пользователя, а половину таблицы, в которой он сейчас находится, и поиском
        // не снимается. Оба условия складываются в один «несменяемый» кусок отбора.
        var side = SideFilter;
        if (side.Length > 0)
        {
            locked = locked.Length == 0 ? side : $"({locked}) AND ({side})";
        }

        // ОТБОРЫ ПО СВОЙСТВАМ НАЗВАНИЯ (Фт, Сч, Вщ – «Свойства объектов», 30.09.2026) – тоже мимо
        // поиска: поиск ищет текст, а эти отборы выбраны значками и снимаются только ими.
        var traits = TraitFilter;
        if (traits.Length > 0)
        {
            locked = locked.Length == 0 ? traits : $"({locked}) AND ({traits})";
        }

        try
        {
            if (string.IsNullOrWhiteSpace(SearchText))
            {
                View.RowFilter = locked;
                return;
            }

            var term = EscapeLike(SearchText.Trim());
            var parts = new List<string>();
            foreach (DataColumn col in _data.Columns)
            {
                if (col.DataType == typeof(string))
                {
                    parts.Add($"[{col.ColumnName}] LIKE '*{term}*'");
                }
            }

            var search = parts.Count > 0 ? string.Join(" OR ", parts) : string.Empty;
            View.RowFilter = locked.Length == 0
                ? search
                : (search.Length == 0 ? locked : $"{locked} AND ({search})");
        }
        catch
        {
            View.RowFilter = locked;
        }
        finally
        {
            OnPropertyChanged(nameof(IsHiddenByFilter));

            // ТЕКУЩАЯ ЗАПИСЬ — В ОТОБРАННОЕ. Отбор меняет только состав View, а «текущая
            // запись» живёт отдельно (SelectedRow), и по ней строится РЕЖИМ ФОРМЫ. Если
            // прежняя запись отсеяна, форма оставалась пустой или показывала запись, которой
            // в отборе уже нет («нашёл, но не показывает»). Уцелела — оставляем её (человек
            // искал не для того, чтобы потерять место); не уцелела — встаём на первую найденную.
            if (CurrentIndex() < 0 && (SelectedRow is not null || IsFormMode))
            {
                SelectedRow = View is { Count: > 0 } ? View[0] : null;

                // Выделение поставила ПРОГРАММА, а не пользователь. Иначе в режиме выбора
                // («Добавить») кнопка «Выбрать» приняла бы эту строку за выбранную человеком
                // и добавила объект, которого он не выбирал: он всего лишь искал.
                SelectionMadeByUser = false;
            }

            // Счётчик записей считает по ОТФИЛЬТРОВАННОМУ виду — сообщаем ему в ЛЮБОМ
            // случае: и когда поиск очищен, и когда отбор не удался.
            OnPropertyChanged(nameof(RecordPosition));
        }
    }

    /// <summary>
    /// Записи есть, но поиск не пропустил ни одной. Пустая таблица при этом выглядит как
    /// пропажа данных, а причина — незаметный символ в строке поиска (легко занести
    /// случайным нажатием). Поэтому показываем прямое объяснение с кнопкой очистки.
    /// </summary>
    public bool IsHiddenByFilter
        => _data is { Rows.Count: > 0 } && View is { Count: 0 };

    private static string EscapeLike(string value)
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

    partial void OnSelectedRowChanged(DataRowView? value)
    {
        RebuildCurrentFields(value);
        NotifyEditIcons();   // без выделенной записи «Изменить» и «Удалить» притушены (стандарт, 13.10.2026)
        OnPropertyChanged(nameof(RecordPosition));
        NotifyNavRecord();
        OnSelectionChanged(value);
    }

    /// <summary>Хук: реакция на смену выбранной строки (переопределяется наследниками).</summary>
    protected virtual void OnSelectionChanged(DataRowView? row)
    {
    }

    /// <summary>Причина запрета удаления строки (null — удаление разрешено).</summary>
    protected virtual string? DeleteBlockReason(DataRow row) => null;

    /// <summary>
    /// Освободить ЗАНЯТУЮ запись, не удаляя её (например, сбросить свойства названия, за которым
    /// остались одни отменённые объекты). Вернуть текст для пользователя — сделано; null — запись
    /// остаётся занятой и считается неудалённой. По умолчанию освобождать нечего.
    /// </summary>
    protected virtual string? ReleaseUsedRecord(DataRow row, object id) => null;

    /// <summary>Причина запрета редактирования строки (null — можно редактировать).</summary>
    public string? GetEditBlockReason(DataRowView? rowView)
    {
        if (rowView is null)
        {
            return null;
        }

        try { return EditBlockReason(rowView.Row); }
        catch { return null; }
    }

    protected virtual string? EditBlockReason(DataRow row) => null;

    /// <summary>Хук перед загрузкой (например, обеспечить стартовую запись).</summary>
    protected virtual void OnBeforeLoad()
    {
    }

    /// <summary>
    /// Таблица прочитана из базы, но ещё не показана. Наследник вправе дописать в неё
    /// СЛУЖЕБНЫЕ столбцы («__…») — те, что не хранятся в базе, а вычисляются для значков.
    /// В базу они не уходят: запись идёт по схеме SELECT, лишние столбцы адаптер не видит,
    /// а формы добавления/правки служебные столбцы пропускают (IsServiceColumn).
    /// </summary>
    protected virtual void OnDataLoaded(System.Data.DataTable data) { }

    /// <summary>Хук после загрузки.</summary>
    protected virtual void OnAfterLoad()
    {
        MarkMainCurrency();

        // Признак «это словарь валют» теперь ВЫВОДИТСЯ ИЗ ТАБЛИЦЫ, а таблица к моменту
        // первой привязки ещё не прочитана — сообщаем разметке, что значение появилось.
        OnPropertyChanged(nameof(IsCurrencyDictionary));
        OnPropertyChanged(nameof(ShowPriceArchiveButton));
        OnPropertyChanged(nameof(HasNumericFields));
        OnPropertyChanged(nameof(HasLinkFields));
    }

    /// <summary>
    /// Это СЛОВАРЬ ВАЛЮТ — таблица, ключевое поле которой называется «Валюта» (словарь значений
    /// этого поля). Признак ВЫВОДИТСЯ из самой таблицы, а не передаётся при открытии: словарь
    /// открывается из нескольких мест, и достаточно забыть одно, чтобы пометка пропала.
    /// Даёт две вещи: значок быстрого перехода в «Параметры системы» (где основная валюта и
    /// задаётся) и красную пометку самой основной валюты в списке.
    ///
    /// САМ СПРАВОЧНИК ОБЪЕКТОВ словарём валют не считается, хоть «Валюта» теперь его столбец
    /// (решение пользователя, 05.10.2026): у него свои значки цены и архива, а строки объектов
    /// основной валютой не красятся.
    /// </summary>
    public bool IsCurrencyDictionary => CurrencyColumn is not null
        && !string.Equals(Table.TableName, PriceCatalog.OwnerTable, StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// СТОЛБЕЦ ВАЛЮТЫ в этой таблице — «Валюта», в каком бы виде она в ней ни лежала.
    ///
    /// Прежде признак читался из <c>Table.UniqueColumn</c>, и это была ОШИБКА: у допсправочника
    /// ключ — поле ВЛАДЕЛЬЦА («Название»), а «Валюта» лежит в нём обычным столбцом. Поэтому
    /// словарь валют не опознавался вовсе: ни красной пометки, ни значка перехода не было.
    /// </summary>
    private string? CurrencyColumn
    {
        get
        {
            if (View?.Table is not DataTable data)
            {
                return null;
            }

            foreach (DataColumn c in data.Columns)
            {
                if (string.Equals(c.ColumnName, "Валюта", StringComparison.CurrentCultureIgnoreCase))
                {
                    return c.ColumnName;
                }
            }

            return null;
        }
    }

    /// <summary>Служебный столбец пометки основной валюты (в таблице не показывается).</summary>
    private const string MainCurrencyColumn = "__Основная";

    /// <summary>
    /// Пометить строку основной валюты. Столбец служебный (двойное подчёркивание), поэтому в
    /// таблицу, в форму и в «Поля справочника» он не попадает, а разметка красит по нему строку.
    /// </summary>
    private void MarkMainCurrency()
    {
        if (!IsCurrencyDictionary || CurrencyColumn is not { } currencyColumn || View?.Table is not DataTable data)
        {
            return;
        }

        if (!data.Columns.Contains(MainCurrencyColumn))
        {
            data.Columns.Add(MainCurrencyColumn, typeof(bool));
        }

        var main = TextNorm.Normalize(UserSettings.Current.MainCurrency);
        foreach (DataRow r in data.Rows)
        {
            if (r.RowState == DataRowState.Deleted)
            {
                continue;
            }

            var value = r[currencyColumn] is null or DBNull
                ? string.Empty
                : TextNorm.Normalize(r[currencyColumn].ToString());

            r[MainCurrencyColumn] = main.Length > 0
                && string.Equals(value, main, StringComparison.CurrentCultureIgnoreCase);
        }

        // Пометка — не правка данных: пусть таблица не считается изменённой.
        data.AcceptChanges();
    }
}
