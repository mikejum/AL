using System.Collections.ObjectModel;
using System.Globalization;
using AL.Data;
using AL.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace AL.ViewModels;

/// <summary>Строка таблицы вложенности — один объект.</summary>
public sealed class ComplectRow
{
    /// <param name="measureShown">Показ О, Д, П по правилу окна (этап 6 «новых измерителей», 02.10.2026);
    /// не задан – показ включён либо величина есть у самой строки.</param>
    public ComplectRow(ObjectHistoryItem item, Func<Measure, bool>? measureShown = null)
    {
        Item = item;

        FormFields = BuildFormFields(item, measureShown);
    }

    /// <summary>
    /// Собрать строки формы. Отдельным методом, а не одним списком: строка «Рабочее время»
    /// появляется не всегда — она живёт по галочке «Показывать в таблицах поле Рабочего
    /// времени», как и одноимённый столбец таблицы и дерева. Прежде поле «Рв» было только в
    /// таблице, и три режима одного окна показывали разное (то же поправлено в «Истории»).
    /// </summary>
    private static List<FieldEntry> BuildFormFields(ObjectHistoryItem item, Func<Measure, bool>? measureShown)
    {
        var fields = new List<FieldEntry>
        {
            // «Тип» — первым, как и столбец таблицы (тем же расчётом, что ComplectRow.ObjectType):
            // значок измерителя был только в таблице, а форма о типе молчала.
            new()
            {
                Name = "Фт", IconKind = "ObjectType", IsReadOnly = true,
                IconValue = TypeCode(item)
            },
            new() { Name = "Сч", IconKind = "Composite", IconValue = item.Composite, IsReadOnly = true },
            new() { Name = "Вщ", IconKind = "Complex", IconValue = item.Complex, IsReadOnly = true },
            // Значок «Пл» — тем же расчётом, что и в столбце: обязательство и просрочка.
            new()
            {
                Name = "Пл", IconKind = "Future",
                IconValue = PlannedCode(item.Planned, item.Obligation, item.EditDate),
                IsReadOnly = true
            },
            // «Рз» — там же, где «Пл» (решение пользователя, 12.09.2026).
            new()
            {
                Name = AL.Data.ObjectReserve.ShortName, IconKind = "Reserve",
                IconValue = item.Reserved, IsReadOnly = true
            },
            new() { Name = "Объект", Value = item.Name, IsReadOnly = true },
            new() { Name = "Поступил", Value = FormatTime(item), IsReadOnly = true },
            new()
            {
                Name = "Выбыл",
                Value = item.Departed is DateTime dep
                    ? dep.ToString("dd-MM-yyyy HH:mm", CultureInfo.CurrentCulture)
                    : string.Empty,
                IsReadOnly = true
            },
            new() { Name = "№ операции", Value = FormatOperation(item), IsReadOnly = true },
            new() { Name = "Количество", Value = FormatNum(item.Quantity), IsReadOnly = true },
            new() { Name = "Масса", Value = FormatMass(item.Mass), IsReadOnly = true },
            new() { Name = "Номинал", Value = FormatMoney(item.Sum), IsReadOnly = true },
        };

        // О, Д, П – по правилу показа окна (этап 6 «новых измерителей», 02.10.2026).
        foreach (var m in MeasureDisplay.Hideable)
        {
            if (measureShown?.Invoke(m) ?? MeasureDisplay.IsShown(m, new[] { item.Amounts }))
            {
                fields.Add(new FieldEntry { Name = m.Field, Value = ObjectHistoryNode.FormatMeasure(item.Amounts[m]), IsReadOnly = true });
            }
        }

        // Резервирование выключено в «Параметрах системы» – строки «Рз» нет (17.09.2026).
        if (!CurrentObjectsViewModel.ReserveEnabled)
        {
            fields.RemoveAll(f => f.IconKind == "Reserve");
        }

        // МЕСТО СТРОКИ — то же, что у столбца: между «Номиналом» и «Субъектом».
        if (UserSettings.Current.ShowWorkTime)
        {
            fields.Add(new FieldEntry
            {
                // Имя поля в модели полное; ПОКАЗЫВАЕТСЯ «Рв» с подсказкой, как в таблице (LocField,
                // решение пользователя, 29.09.2026).
                Name = AL.Data.WorkTimeRule.Column,
                Value = AL.Data.WorkTimeRule.Text(item.WorkTime),
                IsReadOnly = true
            });
        }


        fields.Add(new FieldEntry { Name = "Субъект", Value = item.Subject, IsReadOnly = true });

        // СТРОКА ВОПРОСОВ: вопрос во всех значениях, значков нет.
        if (item.IsUnknownRow)
        {
            fields.RemoveAll(f => !string.IsNullOrEmpty(f.IconKind));
            foreach (var f in fields)
            {
                f.Value = "?";
            }
        }

        return fields;
    }

    /// <summary>Те же поля построчно — для режима формы.</summary>
    public List<FieldEntry> FormFields { get; }

    public ObjectHistoryItem Item { get; }

    public int Id => Item.ObjectId;

    public string Name => Item.Name;

    public string Subject => Item.Subject;

    public bool Composite => Item.Composite;

    public bool Complex => Item.Complex;

    /// <summary>Значок «Пл»: 0 — фактический; 1/2 — ОБЯЗАТЕЛЬСТВО в срок/просроченное;
    /// 3/4 — плановый БЕЗ контрагента в срок/просроченный. Те же коды и тот же расчёт, что в
    /// списках объектов (см. AddFutureStatus): у планового объекта «Дата создания» — это СРОК,
    /// и прошедший срок означает просрочку. Прежде просрочка не выставлялась нигде, кроме
    /// списков, и просроченное обязательство внутри вложенности было серым.</summary>
    public int PlannedStatus => PlannedCode(Item.Planned, Item.Obligation, Item.EditDate);

    /// <summary>Значок «Рз»: отложен ли объект под основание (решение пользователя, 12.09.2026).</summary>
    public bool Reserved => Item.Reserved;

    /// <summary>Код значка «Пл» — общий расчёт для всех деревьев Системы.</summary>
    public static int PlannedCode(bool planned, bool obligation, DateTime deadline)
    {
        if (!planned)
        {
            return 0;
        }

        var overdue = deadline < AppClock.Now;
        return obligation ? (overdue ? 2 : 1) : (overdue ? 4 : 3);
    }

    /// <summary>Объект выбыл (в дереве это надо видеть: операции с ним невозможны).</summary>
    public bool Departed => Item.Departed is not null;

    /// <summary>Дата выбытия для столбца (пусто — объект жив).</summary>
    public string DepartedText => IsUnknownRow ? "?" : Item.Departed is DateTime d
        ? d.ToString("dd-MM-yyyy HH:mm", CultureInfo.CurrentCulture)
        : string.Empty;

    /// <summary>Обязательство (плановый объект с контрагентом) — для перетаскивания.</summary>
    public bool Obligation => Item.Obligation;

    /// <summary>Строка вопросов: состав не установить (см. ComplectViewModel.ShowsUnknownParts).</summary>
    public bool IsUnknownRow => Item.IsUnknownRow;

    public string TimeText => IsUnknownRow ? "?" : FormatTime(Item);

    /// <summary>Новый интерфейс величин (05.10.2026): число и единица (см. UnitShow).</summary>
    public string NumberText => UnitShow.Number(Item.Name, Item.Values, IsUnknownRow);

    public string UnitText => UnitShow.Unit(Item.Name, Item.Values, IsUnknownRow);

    /// <summary>Количество (пусто, если у объекта его нет).</summary>
    public string QuantityText => IsUnknownRow ? "?" : FormatNum(Item.Quantity);

    /// <summary>Масса — не более четырёх знаков после запятой.</summary>
    public string MassText => IsUnknownRow ? "?" : FormatMass(Item.Mass);

    /// <summary>Сумма — денежный формат.</summary>
    public string SumText => IsUnknownRow ? "?" : FormatMoney(Item.Sum);

    /// <summary>Объём, длина, площадь (этап 6 «новых измерителей», 02.10.2026).</summary>
    public string VolumeText => MeasureText(Measures.Volume);

    public string LengthText => MeasureText(Measures.Length);

    public string AreaText => MeasureText(Measures.Area);

    private string MeasureText(Measure m) => IsUnknownRow ? "?" : ObjectHistoryNode.FormatMeasure(Item.Amounts[m]);

    /// <summary>Рабочее время — два знака после запятой (столбец «Рв»).</summary>
    public string WorkText => IsUnknownRow ? "?" : AL.Data.WorkTimeRule.Text(Item.WorkTime);


    private static string FormatTime(ObjectHistoryItem item)
        => item.EditDate.ToString("dd-MM-yyyy HH:mm", CultureInfo.CurrentCulture);

    private static string FormatOperation(ObjectHistoryItem item)
        => item.OperationNumber > 0 ? item.OperationNumber.ToString(CultureInfo.CurrentCulture) : string.Empty;

    private static string FormatNum(int? value)
        => value is null or 0 ? string.Empty : value.Value.ToString("#,##0", CultureInfo.CurrentCulture);

    private static string FormatMass(double? value)
        => value is null || value.Value == 0 ? string.Empty
            : Math.Round(value.Value, 4, MidpointRounding.AwayFromZero)
                .ToString("#,##0.####", CultureInfo.CurrentCulture);

    private static string FormatMoney(decimal? value)
        => value is null || value.Value == 0 ? string.Empty
            : value.Value.ToString("N2", CultureInfo.CurrentCulture);

    public string OperationText => IsUnknownRow ? "?" : FormatOperation(Item);

    public int OperationNumber => Item.OperationNumber;

    /// <summary>Есть ли во что углубляться (составные части).</summary>
    public bool HasParts => Item.Children.Count > 0;

    /// <summary>
    /// Тип объекта для значка столбца «Фт» – код измерителя: 0 штучный … 5 плоский (этап 6
    /// «новых измерителей», 02.10.2026; прежде только 0–2).
    /// </summary>
    public int ObjectType => TypeCode(Item);

    // ПО НЕНУЛЕВОМУ ПОЛЮ, а не «> 0»: у планового удаления величина отрицательная,
    // но тип объекта тот же. Ровно так считают и списки объектов.
    private static int TypeCode(ObjectHistoryItem item) => AL.Services.AbstractNames.TypeCode(item.Amounts.FirstNonZero()?.Code ?? 0, item.Name);
}

/// <summary>
/// Встроенное окно «Вложенность»: та же иерархия предков, что и в истории объекта,
/// но не деревом, а таблицей с переходом по уровням.
///
/// Начинается с самого объекта одной строкой. «Вниз» (или Enter, или щелчок) заменяет
/// таблицу его составными частями, «Вверх» возвращает на уровень выше — и так без
/// ограничения вложенности. Отдельно есть «Показать все»: пока кнопка нажата, в таблице
/// лежат все **элементарные** предки текущего объекта, потому что составные разложены
/// и в таблицу не попадают. Отжали — вернулись к тому уровню, где стояли.
/// </summary>
public partial class ComplectViewModel : ObservableObject
{
    private readonly IReferenceRepository _repo;
    private readonly IAppState _appState;
    private readonly IDialogService _dialog;
    private readonly IShellHost _shell;
    private readonly int _objectId;

    /// <summary>Корень: выбранный объект со всей его историей происхождения.</summary>
    private ObjectHistoryItem? _root;

    /// <summary>Путь вглубь: последний элемент — объект, чьи части показаны.</summary>
    private readonly List<ObjectHistoryItem> _path = new();

    /// <remarks>
    /// <paramref name="appState"/> самому окну не нужен — он нужен «Детализации операции»,
    /// которую отсюда открывает кнопка «Показать операцию».
    /// </remarks>
    public ComplectViewModel(IReferenceRepository repo, IAppState appState, IDialogService dialog,
        IShellHost shell, int objectId)
    {
        _repo = repo;
        _appState = appState;
        _dialog = dialog;
        _shell = shell;
        _objectId = objectId;

        // РЕЖИМ — ПОСЛЕДНИЙ, С КОТОРОГО ВЫШЛИ (тест пользователя № 33, 15.09.2026). Прежде окно
        // всякий раз открывалось на режиме по умолчанию. Отчёт и окно отбора частей помнят каждый своё.
        ViewMode = Math.Clamp(UserSettings.Current.GetViewMode(ViewModeKey, DefaultViewMode), 0, 2);
    }

    /// <summary>Ключ запоминания режима: у отчёта «Составные части» и у отбора частей — свой.</summary>
    private string ViewModeKey => IsPicker ? "complect:picker:view" : "complect:report:view";

    /// <summary>
    /// Режим, с которого окно открывается. Отчёт «Вложенность» показывает дерево:
    /// иерархия видна целиком сразу. Окно отбора частей начинает с таблицы.
    /// </summary>
    protected virtual int DefaultViewMode => 2;

    public IShellHost Shell => _shell;

    /// <summary>Глава помощи: сам отчёт «Составные части»; во 2-м окне «Разобрать/Вынуть» — переопределяется.</summary>
    public virtual string HelpTopic => "Разобрать/Вынуть";

    protected IReferenceRepository Repo => _repo;

    protected IDialogService Dialog => _dialog;

    /// <summary>Разбираемый объект со всей загруженной иерархией (пусто до загрузки).</summary>
    protected ObjectHistoryItem? Root => _root;

    /// <summary>
    /// Окно работает отбором частей (разборка), а не просто показывает вложенность.
    /// От этого зависит нижнее окошко выбора и набор кнопок внизу.
    /// </summary>
    public virtual bool IsPicker => false;

    /// <summary>Обратное <see cref="IsPicker"/> — для видимости кнопки «Назад».</summary>
    public bool IsReport => !IsPicker;

    /// <summary>Начало заголовка окна — при разборке оно называется иначе.</summary>
    protected virtual string HeaderPrefix => "2. Составные части";

    /// <summary>Есть ли в дереве узел с заданным признаком.</summary>
    private static bool AnyNode(ObjectHistoryItem node, Func<ObjectHistoryItem, bool> what)
        => what(node) || node.Children.Any(c => AnyNode(c, what));

    /// <summary>Дописывать ли к заголовку название объекта («…: Имя»). Обычно да; окна с
    /// самодостаточным заголовком (напр. «Вынуть из составного объекта части») его не
    /// показывают.</summary>
    protected virtual bool ShowRootNameInHeader => true;

    /// <summary>Найти объект по номеру в загруженной иерархии.</summary>
    protected ObjectHistoryItem? FindItem(int id) => _root is null ? null : FindItem(_root, id);

    private static ObjectHistoryItem? FindItem(ObjectHistoryItem item, int id)
    {
        if (item.ObjectId == id)
        {
            return item;
        }

        foreach (var child in item.Children)
        {
            var found = FindItem(child, id);
            if (found is not null)
            {
                return found;
            }
        }

        return null;
    }

    /// <summary>
    /// Входит ли объект в состав другого: ищем его в поддереве. Нужно отбору частей —
    /// вместе изымать часть и то, во что она входит, нельзя.
    /// </summary>
    protected static bool IsWithin(ObjectHistoryItem inner, ObjectHistoryItem outer)
    {
        foreach (var child in outer.Children)
        {
            if (child.ObjectId == inner.ObjectId || IsWithin(inner, child))
            {
                return true;
            }
        }

        return false;
    }

    [ObservableProperty]
    private string _headerText = "2. Составные части";


    /// <summary>Строки таблицы.</summary>
    public ObservableCollection<ComplectRow> Rows { get; } = new();

    /// <summary>
    /// ПОКАЗЫВАЕМЫЕ ИЗМЕРИТЕЛИ ОКНА (этап 6 «новых измерителей», 02.10.2026): О, Д, П видны, если
    /// показ включён либо величина есть хотя бы у одного объекта прочитанного состава.
    /// </summary>
    public ShownMeasures Shown { get; } = new();

    /// <summary>Строка таблицы с показом О, Д, П по правилу окна.</summary>
    protected ComplectRow RowOf(ObjectHistoryItem item) => new(item, Shown.Has);

    /// <summary>Корень для режима «Дерево» — то же, что видно таблицей, но иерархией.</summary>
    public ObservableCollection<ObjectHistoryNode> TreeRoots { get; } = new();

    /// <summary>
    /// Путь по уровням, как в диспетчере файлов: на каждое звено можно встать и
    /// перейти к нему.
    /// </summary>
    public ObservableCollection<PathItem> PathItems { get; } = new();

    /// <summary>Перейти к звену пути (0 — исходный объект).</summary>
    public void GoToLevel(int level)
    {
        if (ShowAll)
        {
            ShowAll = false;
        }

        if (level < 0 || level > _path.Count)
        {
            return;
        }

        _path.RemoveRange(level, _path.Count - level);
        Refresh();
    }

    /// <summary>Показывать все элементарные предки вместо текущего уровня.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanGoUp))]
    [NotifyPropertyChangedFor(nameof(CanGoDown))]
    [NotifyPropertyChangedFor(nameof(CanShowAll))]
    private bool _showAll;

    partial void OnShowAllChanged(bool value) => Refresh();

    /// <summary>Строка под курсором.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanGoDown))]
    private ComplectRow? _selected;

    /// <summary>
    /// ВЫБОР МЫШЬЮ ДВИГАЕТ И СЧЁТЧИК. Прежде «N / M» и кнопки перехода вели свой отсчёт, и
    /// после щелчка по седьмой строке панель показывала «1 / 10», а «Следующая» переводила
    /// на вторую.
    /// </summary>
    partial void OnSelectedChanged(ComplectRow? value)
    {
        var at = value is null ? -1 : Rows.IndexOf(value);
        if (at >= 0 && at != _index)
        {
            _index = at;
        }

        OnPropertyChanged(nameof(Position));
    }

    /// <summary>Можно ли подняться на уровень выше.</summary>
    public bool CanGoUp => _path.Count > 0 && !ShowAll;

    /// <summary>
    /// ЕСТЬ ЛИ ЧТО ПОКАЗЫВАТЬ КНОПКОЙ «ВСЕ». Она раскладывает объект до элементарных частей;
    /// у объекта без частей раскладывать нечего, и нажатие не меняло ровно ничего — кнопка
    /// при этом выглядела рабочей. Теперь она притухает, как «Вверх» и «Вниз» (решение
    /// пользователя). Уже нажатую кнопку доступной оставляем всегда: иначе её было бы не
    /// отжать.
    /// </summary>
    public bool CanShowAll => ShowAll || (_root is { } r && r.Children.Count > 0);

    /// <summary>
    /// Можно ли углубиться: только если у выбранного объекта есть части. Кнопка
    /// притухает так же, как «Вверх» на верхнем уровне.
    /// </summary>
    public bool CanGoDown => !ShowAll &&
        (IsTreeMode
            ? SelectedTreeNode is { HasBranches: true } && !ReferenceEquals(SelectedTreeNode, _treeRoot)
            : Selected is { HasParts: true });

    // ===== Режим формы и навигация по строкам =====

    /// <summary>
    /// Режим просмотра: 0 — таблица, 1 — форма, 2 — дерево. Кнопка переключает их
    /// по кругу; какой режим показан сейчас — видно по её значку, подсветки нет.
    /// Начальное значение задаёт <see cref="DefaultViewMode"/>.
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsTableMode))]
    [NotifyPropertyChangedFor(nameof(IsFormMode))]
    [NotifyPropertyChangedFor(nameof(IsTreeMode))]
    [NotifyPropertyChangedFor(nameof(ModeText))]
    [NotifyPropertyChangedFor(nameof(CanGoDown))]
    private int _viewMode;

    public bool IsTableMode => ViewMode == 0;

    public bool IsFormMode => ViewMode == 1;

    public bool IsTreeMode => ViewMode == 2;

    /// <summary>Вида «Сеть» здесь нет: общий переключатель режимов (ModeIcons) спрашивает его у всех.</summary>
    public bool IsNetworkMode => false;

    /// <summary>Подсказка кнопки: какой режим показан сейчас.</summary>
    public string ModeText => ViewMode switch
    {
        1 => "Режим просмотра: форма",
        2 => "Режим просмотра: дерево",
        _ => "Режим просмотра: таблица"
    };

    /// <summary>Следующий режим по кругу: таблица → форма → дерево.</summary>
    /// <summary>
    /// ПРИТУХАНИЕ КНОПОК НАВИГАЦИИ: на первой записи недоступны «первая»/«предыдущая», на
    /// последней — «следующая»/«последняя». Правило Системы общее для всех окон (образец —
    /// ReportViewModelBase): кнопка, которой сейчас нечего делать, притухает, а не отвечает
    /// молчанием на нажатие.
    /// </summary>
    private bool CanGoBack() => Rows.Count > 0 && _index > 0;

    private bool CanGoForward() => Rows.Count > 0 && _index < Rows.Count - 1;

    /// <summary>Пересчитать доступность кнопок навигации (после перехода и смены набора).</summary>
    private void NotifyNav()
    {
        FirstCommand.NotifyCanExecuteChanged();
        PrevCommand.NotifyCanExecuteChanged();
        NextCommand.NotifyCanExecuteChanged();
        LastCommand.NotifyCanExecuteChanged();
    }

    [RelayCommand]
    // С ЗАЖАТОЙ CTRL — В ОБРАТНУЮ СТОРОНУ (решение пользователя): режимов несколько, и до
    // предыдущего иначе шли по кругу.
    private void CycleMode() => ViewMode = (ViewMode + (System.Windows.Input.Keyboard.Modifiers.HasFlag(
        System.Windows.Input.ModifierKeys.Control) ? 3 - 1 : 1)) % 3;

    public string Position => Rows.Count == 0 ? "0 / 0" : $"{_index + 1} / {Rows.Count}";

    private int _index;

    [RelayCommand(CanExecute = nameof(CanGoBack))]
    private void First() => MoveTo(0);

    [RelayCommand(CanExecute = nameof(CanGoBack))]
    private void Prev() => MoveTo(_index - 1);

    [RelayCommand(CanExecute = nameof(CanGoForward))]
    private void Next() => MoveTo(_index + 1);

    [RelayCommand(CanExecute = nameof(CanGoForward))]
    private void Last() => MoveTo(Rows.Count - 1);

    private void MoveTo(int index)
    {
        if (Rows.Count == 0)
        {
            return;
        }

        _index = Math.Clamp(index, 0, Rows.Count - 1);
        Selected = Rows[_index];
        OnPropertyChanged(nameof(Position));
        NotifyNav();
    }

    /// <summary>
    /// Состав выбранного объекта целиком — и в отчёте, и в окне частей «Разобрать».
    /// </summary>
    protected virtual bool? SingleUnit => false;

    public bool Load()
    {
        using var build = ReportBuild.Scope();
        try
        {
            // Разрезание, разложение и смешение состава не образуют: на них ветвь
            // обрывается так же, как на добавлении. Глубина обхода не ограничивается.
            _root = _repo.GetComposition(_objectId, 0, SingleUnit);
            ReportBuild.Check();
        }
        catch (OperationCanceledException)
        {
            _dialog.ShowMessage(Lang.T(EscapeCancel.Message));
            return false;
        }
        catch (Exception ex)
        {
            _dialog.ShowError($"Не удалось прочитать вложенность (составные части объекта). {ex.Message}");
            return false;
        }

        if (_root is null)
        {
            _dialog.ShowMessage("Объект не найден.");
            return false;
        }

        if (ShowsUnknownParts)
        {
            _root = WithUnknownRows(_root);
        }

        if (PrunesUnderElementary)
        {
            _root = WithoutPartsOfElementary(_root);
        }

        // О, Д, П – по всему прочитанному составу (этап 6 «новых измерителей», 02.10.2026).
        var amounts = new List<Amounts>();
        HistoryTree.CollectAmounts(_root, amounts);
        Shown.Update(amounts);

        var truncatedNote = AnyNode(_root, n => n.Truncated) ? " (показано не полностью)" : string.Empty;
        HeaderText = (ShowRootNameInHeader ? $"{HeaderPrefix}: {_root.Name}" : HeaderPrefix) + truncatedNote;
        _path.Clear();
        Refresh();

        // СОСТАВ НЕ НАЙДЕН — тоже говорим. Так бывает, когда объект собран до миграции либо
        // когда сборка была взята частью (служебное разрезание обрывает цепочку). Прежде окно
        // открывалось с одной строкой и молчало, хотя на тех же данных «Разобрать» объясняет.
        if (_root.Composite && _root.Children.Count == 0)
        {
            // Причину не называем: её может быть три — сборки в базе нет, состав уничтожен
            // разрезанием либо связь оборвана актуализацией. Утверждать одну из них наугад
            // хуже, чем честно сказать «не удалось».
            _dialog.ShowMessage("Состав объекта установить не удалось.");
        }

        return true;
    }

    /// <summary>
    /// ПОКАЗ «Рв» ПЕРЕКЛЮЧИЛИ, ПОКА ОКНО ОТКРЫТО. Строки собираются заново (в них и живёт
    /// строка формы «Рабочее время»), а СОСТАВ ИЗ БАЗЫ НЕ ПЕРЕЧИТЫВАЕТСЯ: Load — это путь
    /// ОТКРЫТИЯ окна, он сбрасывает уровень, на который пользователь спустился, и умеет
    /// показывать окна с сообщениями. Настройка показа к данным отношения не имеет.
    ///
    /// ТЕКУЩАЯ ЗАПИСЬ СОХРАНЯЕТСЯ: пересборка ставит первую, а человек нажал сочетание
    /// ровно затем, чтобы увидеть новую строку У ТОЙ ЗАПИСИ, которую читает. MoveTo сам
    /// загоняет номер в пределы, если строк стало меньше.
    /// </summary>
    public void RefreshWorkTimeRow()
    {
        var keep = _index;
        Refresh();
        MoveTo(keep);
    }

    /// <summary>Перестроить таблицу под текущее положение и состояние кнопки «Показать все».</summary>
    private void Refresh()
    {
        Rows.Clear();

        if (_root is null)
        {
            return;
        }

        var context = _path.Count > 0 ? _path[^1] : _root;

        if (ShowAll)
        {
            // Составные разложены: в таблицу попадают только элементарные предки.
            foreach (var item in AllParts(context))
            {
                Rows.Add(RowOf(item));
            }
        }
        else if (_path.Count == 0)
        {
            // Начало: сам объект одной строкой.
            Rows.Add(RowOf(_root));
        }
        else
        {
            foreach (var child in context.Children)
            {
                Rows.Add(RowOf(child));
            }
        }

        _index = 0;
        Selected = Rows.Count > 0 ? Rows[0] : null;

        RebuildTree();
        UpdatePath();
        OnPropertyChanged(nameof(CanGoUp));
        OnPropertyChanged(nameof(CanShowAll));   // состав прочитан — стало известно, есть ли части
        OnPropertyChanged(nameof(Position));
    }

    /// <summary>
    /// СТРОКА ВОПРОСОВ (решение пользователя, 18.09.2026): там, где состав не установить (кусок
    /// разрезанного составного, составной без истории и др., см. PartsUnknown), — одна строка «?».
    /// «Разобрать» её не показывает: вынимать можно только настоящие части.
    /// </summary>
    protected virtual bool ShowsUnknownParts => true;

    /// <summary>
    /// ПОД ЭЛЕМЕНТАРНОЙ ЧАСТЬЮ – НИЧЕГО (ошибка пользователя, 07.10.2026, тест 171): обход вложенности ведёт и сквозь
    /// авто-соединение (20), и под «Карамелью» из двух «Карамелей» стояли обе как её части. В «Разобрать» выбор такой
    /// «части» давал отказ «нет операции соединения»: частей у элементарного объекта нет, вынимать их неоткуда.
    /// Правки (тот же объект на шаг назад) остаются – путь к части они не удлиняют.
    /// </summary>
    protected virtual bool PrunesUnderElementary => false;

    private static ObjectHistoryItem WithoutPartsOfElementary(ObjectHistoryItem node)
    {
        var children = node.Composite
            ? node.Children
            : node.Children.Where(c => c.IsChange).ToList();
        return node with { Children = children.Select(WithoutPartsOfElementary).ToList() };
    }

    /// <summary>Под каждым узлом с неустановленным составом — строка вопросов, последней.</summary>
    private static ObjectHistoryItem WithUnknownRows(ObjectHistoryItem node)
    {
        var children = node.Children.Select(WithUnknownRows).ToList();
        if (node.PartsUnknown)
        {
            children.Add(new ObjectHistoryItem(0, "?", node.EditDate, 0, false, false, false, "?", false,
                null, null, null, false, 0, Array.Empty<ObjectHistoryItem>(), IsUnknownRow: true));
        }

        return node with { Children = children };
    }

    /// <summary>«Показать все»: элементарные предки, строка вопросов — одна, последней.</summary>
    private static List<ObjectHistoryItem> AllParts(ObjectHistoryItem node)
    {
        var all = Elementary(node).ToList();
        var unknown = all.FirstOrDefault(i => i.IsUnknownRow);
        all.RemoveAll(i => i.IsUnknownRow);
        if (unknown is not null)
        {
            all.Add(unknown);
        }

        return all;
    }

    /// <summary>
    /// Элементарные предки: составной объект заменяется своими частями, и так вглубь,
    /// пока не останутся объекты, которые уже ни на что не раскладываются.
    /// </summary>
    private static IEnumerable<ObjectHistoryItem> Elementary(ObjectHistoryItem node)
    {
        foreach (var child in node.Children)
        {
            if (child.Composite && child.Children.Count > 0)
            {
                foreach (var deeper in Elementary(child))
                {
                    yield return deeper;
                }
            }
            else
            {
                yield return child;
            }
        }
    }

    private void UpdatePath()
    {
        PathItems.Clear();
        if (_root is null)
        {
            return;
        }

        var names = new List<string> { _root.Name };
        foreach (var item in _path)
        {
            names.Add(item.Name);
        }

        // В дереве вся иерархия уровня видна сразу, по уровням никуда не спускаются —
        // поэтому путь продолжается хвостом: где внутри неё стоит текущий объект.
        var chain = IsTreeMode && !ShowAll
            ? ObjectHistoryNode.ChainFromRoot(SelectedTreeNode)
            : new List<ObjectHistoryNode>();

        for (var i = 0; i < names.Count; i++)
        {
            var isLast = i == names.Count - 1 && !ShowAll && chain.Count == 0;
            PathItems.Add(new PathItem(names[i], i, isLast));
        }

        if (ShowAll)
        {
            PathItems.Add(new PathItem("все части", names.Count, true));
            return;
        }

        for (var i = 0; i < chain.Count; i++)
        {
            PathItems.Add(new PathItem(chain[i].Name, -1, i == chain.Count - 1, chain[i]));
        }
    }

    /// <summary>
    /// Щелчок по звену строки пути: звено-объект делает своим текущий узел дерева,
    /// звено-уровень поднимает на этот уровень.
    /// </summary>
    public void GoToPath(PathItem? item)
    {
        if (item is null)
        {
            return;
        }

        if (item.Node is not null)
        {
            SelectedTreeNode = item.Node;
            item.Node.IsSelectedNode = true;
            return;
        }

        GoToLevel(item.Level);
    }

    /// <summary>Строки построенного дерева — по ним раскладывается подсветка родства.</summary>
    private List<ObjectHistoryNode> _treeRows = new();

    /// <summary>Корень показанного дерева: с него вглубь идти некуда, он и есть уровень.</summary>
    private ObjectHistoryNode? _treeRoot;

    /// <summary>Собрать дерево для режима «Дерево» из текущего положения.</summary>
    private void RebuildTree()
    {
        TreeRoots.Clear();
        _treeRows = new List<ObjectHistoryNode>();
        _treeRoot = null;

        var context = _path.Count > 0 ? _path[^1] : _root;
        if (context is null)
        {
            SelectedTreeNode = null;
            return;
        }

        // «ПОКАЗАТЬ ВСЕ» ДЕЙСТВУЕТ И В ДЕРЕВЕ. Прежде переключатель менял только таблицу, а
        // дерево — режим по умолчанию! — не менялось ни на строку; при этом «Вверх» и «Вниз»
        // гасли, и окно выглядело сломанным. Теперь под корнем показываются сразу все
        // элементарные части, без промежуточных уровней.
        var source = ShowAll
            ? context with { Children = AllParts(context) }
            : context;

        var roots = HistoryTree.BuildTree(source, forward: false, out var rows);
        var root = roots.Count > 0 ? roots[0] : null;
        _treeRows = rows;
        _treeRoot = root;
        foreach (var row in rows)
        {
            row.MeasureShown = Shown.Has;
        }


        if (root is null)
        {
            return;
        }

        TreeRoots.Add(root);

        // Текущая строка сразу видна: корень выделен, его части подсвечены.
        SelectedTreeNode = root;
        root.IsSelectedNode = true;
    }

    /// <summary>Хвост пути есть только в дереве — при смене режима его надо пересобрать.</summary>
    partial void OnViewModeChanged(int value)
    {
        UpdatePath();
        if (UserSettings.Current.GetViewMode(ViewModeKey, -1) != value)
        {
            UserSettings.Current.SetViewMode(ViewModeKey, value);
            UserSettings.Current.Save();
        }
    }

    /// <summary>Узел, выделенный в режиме «Дерево».</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanGoDown))]
    private ObjectHistoryNode? _selectedTreeNode;

    /// <summary>
    /// Выбор в дереве красит родство: предки бледно-зелёным, потомки бледно-розовым,
    /// сама строка — синей ячейкой названия. Правила общие с «Историей объекта».
    /// </summary>
    partial void OnSelectedTreeNodeChanged(ObjectHistoryNode? value)
    {
        ObjectHistoryNode.ApplyHighlight(_treeRows, value);
        UpdatePath();
    }

    /// <summary>
    /// Спуститься к объекту, выбранному в дереве: путь дополняется всей цепочкой от
    /// текущего уровня до него, поэтому строка иерархии остаётся верной.
    /// </summary>
    private bool GoDownToTreeNode()
    {
        var node = SelectedTreeNode;
        var context = _path.Count > 0 ? _path[^1] : _root;
        if (node is null || context is null)
        {
            return false;
        }

        var chain = new List<ObjectHistoryItem>();
        if (!FindChain(context, node.Id, chain) || chain.Count == 0)
        {
            return false;
        }

        _path.AddRange(chain);
        Refresh();
        return true;
    }

    /// <summary>Найти цепочку от узла до объекта с заданным номером.</summary>
    private static bool FindChain(ObjectHistoryItem from, int objectId, List<ObjectHistoryItem> chain)
    {
        foreach (var child in from.Children)
        {
            chain.Add(child);
            if (child.ObjectId == objectId || FindChain(child, objectId, chain))
            {
                return true;
            }

            chain.RemoveAt(chain.Count - 1);
        }

        return false;
    }

    /// <summary>Углубиться в выбранную строку.</summary>
    public void GoDown(ComplectRow? row)
    {
        if (ShowAll)
        {
            _dialog.ShowMessage("До тех пор, пока показаны все части, переход по уровням недоступен.");
            return;
        }

        // В режиме дерева объект берётся из дерева, а не из таблицы.
        if (IsTreeMode)
        {
            GoDownToTreeNode();
            return;
        }

        if (row is null)
        {
            _dialog.ShowMessage("Выберите объект.");
            return;
        }

        if (!row.HasParts)
        {
            return; // кнопка в этом случае и так притушена
        }

        _path.Add(row.Item);
        Refresh();
    }

    /// <summary>Подняться на уровень выше.</summary>
    public void GoUp()
    {
        if (ShowAll)
        {
            _dialog.ShowMessage("До тех пор, пока показаны все части, переход по уровням недоступен.");
            return;
        }

        if (_path.Count == 0)
        {
            _dialog.ShowMessage("Это верхний уровень.");
            return;
        }

        _path.RemoveAt(_path.Count - 1);
        Refresh();
    }

    /// <summary>
    /// «Показать операцию»: детализация той операции, которой создан выбранный объект.
    /// Строка берётся по режиму — в дереве это узел, в таблице и форме строка списка.
    /// </summary>
    [RelayCommand]
    private void ShowOperation()
    {
        // У строки вопросов операции нет — она не объект.
        var id = IsTreeMode ? SelectedTreeNode?.Id : Selected?.Id;
        OperationDetailOpener.ShowForObject(_repo, _appState, _dialog, _shell, id is > 0 ? id : null);
    }

    [RelayCommand]
    private void Back() => _shell.CloseModal(true);
}
