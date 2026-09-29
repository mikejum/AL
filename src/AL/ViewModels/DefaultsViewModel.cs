using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using AL.Data;
using AL.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace AL.ViewModels;

/// <summary>
/// Строка умолчания: какое значение подставлять в свойство при данной операции.
///
/// Правится прямо в таблице; изменение сразу сохраняется — отдельной кнопки «Записать»
/// нет, как и в прочих настройках.
/// </summary>
public sealed partial class DefaultRow : ObservableObject, IFieldRow
{
    /// <summary>
    /// Поле за ячейкой — общий механизм ввода спрашивает у строки, что редактируемо
    /// (см. <see cref="IFieldRow"/>). Без этого правка не открывалась вовсе: механизм
    /// считал ячейку нередактируемой.
    /// </summary>
    public FieldEntry? FieldForColumn(string? columnHeader)
        => columnHeader == "Вставлять по умолчанию" ? ValueField : null;

    /// <summary>Поле значения — им правится умолчание.</summary>
    public FieldEntry ValueField { get; }

    private readonly Action<DefaultRow>? _onChanged;

    public DefaultRow(string key, int operationNumber, string operationVerb, string property,
        string value, bool service, string explanation = "", Action<DefaultRow>? onChanged = null,
        bool auto = false)
    {
        Key = key;
        OperationNumber = operationNumber;
        _operationVerb = operationVerb;
        PropertyName = property;
        Explanation = explanation;
        Service = service;
        Auto = auto;
        _value = value;
        _onChanged = onChanged;

        ValueField = new FieldEntry { Name = "Вставлять по умолчанию", Value = value };
        ValueField.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(FieldEntry.Value))
            {
                Value = ValueField.Value;
            }
        };
    }

    /// <summary>Ключ хранения — по нему умолчание находится при открытии окна операции.</summary>
    public string Key { get; }

    public int OperationNumber { get; }

    /// <summary>Название операции ПО-РУССКИ — оно же ключ перевода.</summary>
    private readonly string _operationVerb;

    /// <summary>
    /// «1 (Добавить)»: номер и расшифровка, как просили. СКЛАДЫВАЕТСЯ КАЖДЫЙ РАЗ, а перевод
    /// берётся у названия операции: номер к языку отношения не имеет. Складывать заранее
    /// нельзя — язык переключают при открытом окне, и готовая строка осталась бы на прежнем
    /// языке до следующего захода в «Умолчания» (см. RefreshTexts).
    /// </summary>
    public string OperationText
        => OperationNumber.ToString(System.Globalization.CultureInfo.CurrentCulture)
            + " (" + AL.Services.Lang.T(_operationVerb) + ")";

    /// <summary>
    /// Язык сменился — перечитать надписи строки. НАЗВАНИЕ СВОЙСТВА ТОЖЕ: его переводит
    /// привязка столбца (LocField), но сама она языка не слушает — переводчик у неё обычный,
    /// а не привязка к языку, как у надписей разметки. Без этого уведомления строка вышла бы
    /// наполовину переведённой: операция по-английски, свойство по-русски.
    /// </summary>
    public void RefreshTexts()
    {
        OnPropertyChanged(nameof(OperationText));
        OnPropertyChanged(nameof(PropertyName));
    }

    /// <summary>
    /// Свойство фазы или операции (для служебных — всегда «Комментарий»).
    ///
    /// Имя НЕ «Property»: так называется понятие самого WPF, и привязка к нему приводила
    /// к странностям при прокрутке — столбец показывал устаревшие значения, пока соседние
    /// прокручивались.
    /// </summary>
    public string PropertyName { get; }

    /// <summary>
    /// Для служебных операций — когда именно она происходит. Пользователь по номеру
    /// операции этого не поймёт: под одним номером бывает несколько служебных случаев.
    /// </summary>
    public string Explanation { get; }

    /// <summary>
    /// Строка вкладки «СЛУЖЕБНЫЕ ОПЕРАЦИИ». От этого зависит, что показывает форма третьей
    /// строкой: у служебных — «Расшифровку» (когда именно операция происходит), у
    /// пользовательских — «Свойство».
    ///
    /// НЕ ПУТАТЬ С <see cref="Auto"/>. Раньше это было одно поле на два разных смысла, и
    /// четыре нижние строки служебной вкладки — те, где операцию делает пользователь, а текст
    /// подставляет Система, — показывали в форме «Свойство: Комментарий» вместо расшифровки:
    /// в таблице колонка была верной, а в форме нет.
    /// </summary>
    public bool Service { get; }

    /// <summary>
    /// Операцию выполняет САМА СИСТЕМА — от этого зависит ТОЛЬКО значок «Тип» (машинка против
    /// человечка). Служебная вкладка держит и те операции, что делает пользователь.
    /// </summary>
    public bool Auto { get; }

    /// <summary>Значок «Тип»: операция Системы или пользователя.</summary>
    public int TypeIcon => Auto ? 1 : 0;

    [ObservableProperty]
    private string _value;

    partial void OnValueChanged(string value)
    {
        // Таблица привязана к `Value`, форма — к `ValueField`. Держим их согласованными:
        // иначе правка в ячейке не видна в форме (и наоборот), а переход между режимами
        // затирает введённое. Рекурсии нет — оба сеттера отсекают равное значение.
        if (!string.Equals(ValueField.Value, value, StringComparison.Ordinal))
        {
            ValueField.Value = value;
        }

        _onChanged?.Invoke(this);
    }

    /// <summary>Значение отличается от сохранённого — строка ждёт записи.</summary>
    public bool Dirty { get; set; }
}

/// <summary>
/// «Настройка → Умолчания»: что подставлять в свойства операций по умолчанию.
///
/// Значения попадают в окна операций при открытии и остаются РЕДАКТИРУЕМЫМИ — это
/// подсказка, а не запрет. Смысл в том, что одни и те же пояснения приходится вписывать
/// снова и снова.
///
/// Два ярлыка:
/// — «Операции пользователя»: перебор всех свойств фаз и операций (включая «Комментарий»)
///   по каждой операции. Число строк постоянно и задаётся справочниками свойств;
/// — «Служебные операции»: только «Комментарий», зато с расшифровкой случая — под одним
///   номером операции служебных случаев бывает несколько (например, разрезание бывает и
///   при взятии части, и при обнулении массы).
/// </summary>
public sealed partial class DefaultsViewModel : NavItemViewModel, IExportableView
{
    private readonly IReferenceRepository _repo;
    private readonly IDialogService _dialog;

    private System.ComponentModel.ICollectionView? _userView;
    private System.ComponentModel.ICollectionView? _serviceView;

    public DefaultsViewModel(IReferenceRepository repo, IDialogService dialog)
    {
        _repo = repo;
        _dialog = dialog;

        // РЕЖИМ — ПОСЛЕДНИЙ, С КОТОРОГО ВЫШЛИ (тест пользователя № 33, 15.09.2026).
        _isFormMode = UserSettings.Current.GetFormMode(ViewModeKey, fallback: false);
    }

    private const string ViewModeKey = "defaults:form";

    partial void OnIsFormModeChanged(bool value)
    {
        UserSettings.Current.SetFormMode(ViewModeKey, value);
        UserSettings.Current.Save();
    }

    public override string Title => "Умолчания";

    public override string HeaderText => "Значения по умолчанию";

    /// <summary>Ярлык 1: операции пользователя.</summary>
    public ObservableCollection<DefaultRow> UserRows { get; } = new();

    /// <summary>Ярлык 2: служебные операции (только «Комментарий»).</summary>
    public ObservableCollection<DefaultRow> ServiceRows { get; } = new();

    [ObservableProperty]
    private int _activeTab;

    /// <summary>
    /// Операции пользователя: номер, название и признак «ТОЛЬКО КОММЕНТАРИЙ».
    ///
    /// Обычная операция даёт столько строк, сколько у Системы свойств: умолчание настраивается
    /// каждому. У РЕШЕНИЙ по присланному (18 «Одобрить», 19 «Отклонить») это не нужно (решение
    /// пользователя): свойства присланного он правит прямо в окне рассмотрения, а собственных
    /// свойств у решения одно — комментарий.
    /// </summary>
    private static readonly (int Number, string Name, bool CommentOnly)[] UserOperations =
    {
        (1, "Добавить", false), (2, "Собрать", false), (3, "Разрезать", false),
        (4, "Разделить", false), (5, "Разобрать", false), (6, "Сплавить", false),
        (7, "Расплавить", false), (8, "Разложить", false), (9, "Изменить", false),
        (10, "Актуализировать", false), (11, "Передать", false), (12, "Обменять", false),
        (13, "Дать в долг", false), (14, "Удалить", false), (15, "Рабочее время", false),
        (16, "Исправить", false), (17, "Отменить", false),
        // СДЕЛКИ С ЧУЖИМИ. У каждой своё имя с каждой стороны (см. OperationVerbs), и
        // умолчания у них тоже свои: «Передали» и «Получили» — разные записи в разных базах.
        (22, "Получить", false), (25, "Взять в долг", false),
        (26, "Купля", false), (27, "Продажа", false)
    };

    /// <summary>
    /// Служебные операции: номер, название и СЛУЧАЙ. Список составлен по коду записи —
    /// это все места, где операция создаётся самой программой. Расшифровки прошу
    /// проверить: их видит пользователь.
    /// </summary>
    // ВНИМАНИЕ: «Случай» (Case) — это КЛЮЧ умолчания (ServiceKey), он должен ТОЧНО совпадать со
    // строкой в коде операции (OperationDefaults.ForService(номер, случай, …)). Менять можно только
    // расшифровку (Explanation) — её видит пользователь. Список сверен с реальной записью операций.
    //
    // Актуализировать (10) и Исправить (16) отсюда УБРАНЫ: это ПОЛЬЗОВАТЕЛЬСКИЕ операции, и их
    // комментарий по умолчанию теперь берётся из вкладки «Операции пользователя» (10/16 · Комментарий).
    //
    // «Плановая копия» ВОЗВРАЩЕНА в список (решение пользователя): создание планового объекта
    // не выделяется отдельной операцией — оно записывается под тем же номером, что и обычное
    // «Добавить» (№ 1), — но комментарий у него свой, и настраивать его пользователь хочет
    // наравне с прочими служебными.
    //
    // Остаток невыбранных веществ: при РАЗЛОЖЕНИИ он СПЛАВЛЯЕТСЯ (операция 6, «Остаток сплавлен
    // заново» — результат сложный элементарный), при РАЗБОРКЕ разные части СОБИРАЮТСЯ обратно
    // (операция 2, «Сборка уровня» — результат составной). Идентичные вещества и там, и там
    // соединяются по количеству служебной 18 («Авто-соединение»). Случаи здесь обязаны дословно
    // совпадать со строками ForService в коде операций.
    /// <summary>
    /// <c>Auto</c> — операцию выполняет САМА СИСТЕМА (в таблицах у неё значок-машинка,
    /// в списках она прячется как служебная). У четырёх нижних строк это НЕ так: операции
    /// пользовательские, Система лишь подставляет текст, когда комментарий не вписан, —
    /// поэтому значок у них человеческий, как и в «Текущих операциях».
    /// </summary>
    private static readonly (int Number, string Name, string Case, string Explanation, bool Auto)[] ServiceOperations =
    {
        (20, "Авто-соединить", "Авто-соединение",
            "Соединение идентичных объектов по количеству (операция № 20)", true),
        (21, "Авто-возврат", "Авто-возврат",
            "Плановый возврат одолженных объектов (операция № 21)", true),
        (6, "Сплавить", "Остаток сплавлен заново",
            "Сплавка не выбранных веществ обратно в объект (при разложении)", true),
        (3, "Разрезать", "Взятие части",
            "Изъятие части из ВЕСОВОГО или ДЕНЕЖНОГО объекта (по указанию пользователя)", true),
        (3, "Разрезать", "Разделение при изъятии",
            "Отделение части ВЕСОВОГО или ДЕНЕЖНОГО объекта перед другой операцией", true),
        // РАЗБОРКА УРОВНЯ (номер 5) — служебный шаг самой разборки: составной объект
        // разбирается на части, из которых был собран. Прежде шаг писался номером 3
        // («Разделение при изъятии»), и в истории разборка выглядела чередой разрезаний
        // (замечено пользователем).
        (5, "Разобрать", "Разборка уровня",
            "Разделение составного объекта на составные части (при разборке)", true),
        // АВТО-РАЗДЕЛЕНИЕ (номер 4). У ШТУЧНОГО объекта изъятие части — деление кучи, а не
        // разрезание: каждая штука остаётся собой, делится только их число. Случаи те же, что
        // у номера 3, поэтому и умолчания заводятся парами.
        (4, "Разделить", "Взятие части",
            "Изъятие количественной части из ШТУЧНОГО объекта (по указанию пользователя)", true),
        (4, "Разделить", "Разделение при изъятии",
            "Авто-разделение штучного объекта при изъятии части", true),
        (9, "Изменить", "Обнуление массы",
            "Списание неделимого остатка массы", true),
        // «ИЗМЕНИТЬ» МЕНЯЕТ ВЕЛИЧИНУ УДАЛЕНИЕМ И ДОБАВЛЕНИЕМ (решение пользователя, 11.09.2026).
        (14, "Удалить", "Авто-удаление при изменении",
            "Удаление излишка, когда «Изменить» уменьшает количество, массу или номинал", true),
        (1, "Добавить", "Авто-добавление при изменении",
            "Добавление недостающей части, когда «Изменить» увеличивает количество, массу или номинал", true),
        (2, "Собрать", "Сборка уровня",
            "Соединение оставшихся одинаковых объектов (при разборке)", true),
        // ОТМЕНА ПО ОПЕРАЦИИ (ошибка, найденная пользователем 14.09.2026): служебные операции
        // отменяемого блока отменяются своими служебными отменами.
        (17, "Отменить", "Отмена служебной операции",
            "Отмена служебной операции отменяемого блока (авто-соединения, разделения и т. п.)", true),
        // ЗНАЧОК МАШИНКИ (Auto=true) — ПО ГЛАВНОМУ ПИСАТЕЛЮ: плановая копия по образцу
        // создаётся самой Системой (Создание=1). Тот же текст берёт и перевод факта в план
        // («Создание»=0), но только когда пользователь оставил комментарий пустым, — случай
        // один, текст один, а значок в таблице может быть лишь один.
        (1, "Добавить", "Плановая копия",
            "Создание плановой копии объекта по образцу (операция № 1). Тот же текст "
                + "подставляется при переводе факта в план, если комментарий пуст", true),
        (14, "Удалить", "Удаление планового объекта при передаче",
            "Переданный (обменянный) плановый объект удаляется: вместо него пишется "
                + "плановая пара «минус у отдающего / плюс у получателя»", true),

        // ПЛАНОВЫЕ ВЫБЫТИЯ. Операции ПОЛЬЗОВАТЕЛЬСКИЕ, но текст Система подставляет сама —
        // когда комментарий не вписан. Держим их СЛУЧАЯМИ, а не одной строкой на операцию:
        // под номером 14 таких случая два («Плановое выбытие» и «Отмена планового выбытия»),
        // и смысл у них разный — одной подписи на оба не хватило бы.
        //
        // О ПОРЯДКЕ СТАРШИНСТВА (он назван и в расшифровках, чтобы был виден в самой таблице):
        // окно этих операций подставляет в комментарий умолчание из вкладки «Операции
        // пользователя» (тот же номер · Комментарий). Если оно задано — в базу пойдёт оно,
        // и строка отсюда не понадобится. Строки ниже — на случай, когда комментарий пуст.
        (14, "Удалить", "Плановое выбытие",
            "Выбытие записано будущей датой. Подставляется, если комментарий пуст "
                + "и не задано умолчание «14 · Комментарий»", false),
        (14, "Удалить", "Отмена планового выбытия",
            "Отменено ранее записанное плановое выбытие. Подставляется, если комментарий пуст "
                + "и не задано умолчание «14 · Комментарий»", false),
        (9, "Изменить", "Изменение планового выбытия",
            "Правка названия или срока планового выбытия. Подставляется, если комментарий пуст "
                + "и не задано умолчание «9 · Комментарий»", false),
        (10, "Актуализировать", "Актуализация планового удаления",
            "Плановое удаление наступило и записывается фактически. Подставляется, если "
                + "комментарий пуст и не задано умолчание «10 · Комментарий»", false)
    };

    public bool Load()
    {
        try
        {
            BuildUserRows();
            BuildServiceRows();

            // Поиск фильтрует ТЕ ЖЕ представления, что показывает таблица (default view
            // коллекций), поэтому привязки в разметке менять не нужно.
            _userView ??= System.Windows.Data.CollectionViewSource.GetDefaultView(UserRows);
            _serviceView ??= System.Windows.Data.CollectionViewSource.GetDefaultView(ServiceRows);
            _userView.Filter = MatchesSearch;
            _serviceView.Filter = MatchesSearch;

            Current = UserRows.FirstOrDefault();
            HasChanges = false;
            return true;
        }
        catch (Exception ex)
        {
            _dialog.ShowError($"Не удалось прочитать свойства операций.\n{ex.Message}");
            return false;
        }
    }

    // ==================== Поиск ====================

    /// <summary>Строка поиска: отбор по операции, свойству/расшифровке и значению.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSearchText))]
    private string _searchText = string.Empty;

    public bool HasSearchText => !string.IsNullOrEmpty(SearchText);

    partial void OnSearchTextChanged(string value)
    {
        _userView?.Refresh();
        _serviceView?.Refresh();
        OnPropertyChanged(nameof(RowPosition));
    }

    [RelayCommand]
    private void ClearSearch() => SearchText = string.Empty;

    /// <summary>Подходит ли строка под текущий поиск (по всем текстовым полям).</summary>
    private bool MatchesSearch(object? item)
    {
        if (string.IsNullOrWhiteSpace(SearchText))
        {
            return true;
        }

        if (item is not DefaultRow r)
        {
            return true;
        }

        var q = SearchText.Trim();
        bool Has(string? s) => !string.IsNullOrEmpty(s)
            && s.Contains(q, StringComparison.CurrentCultureIgnoreCase);

        // ИЩЕМ И ПО ПОКАЗАННОМУ НАЗВАНИЮ СВОЙСТВА. В таблице оно переведено (LocField), а
        // хранится по-русски: без второй проверки в английском виде поиск по видимому слову
        // не находил бы ничего.
        return Has(r.OperationText) || Has(r.PropertyName)
            || Has(AL.Services.Lang.Field(r.PropertyName))
            || Has(r.Explanation) || Has(r.Value);
    }

    // ==================== Сохранение в файл (Access и Excel) ====================

    /// <summary>Имя файла по умолчанию — по открытой вкладке.</summary>
    public string ExportTitle => ActiveTab switch
    {
        1 => "Умолчания (служебные операции)",
        _ => "Умолчания (операции пользователя)"
    };

    /// <summary>
    /// Выгрузить ОТКРЫТУЮ вкладку (с учётом поиска) в Access/Excel — стандартным приёмом.
    /// </summary>
    public void ExportCurrent(string accessPath, string excelPath)
    {
        var table = new System.Data.DataTable();

        var service = ActiveTab == 1;
        table.Columns.Add("Операция", typeof(string));
        table.Columns.Add(service ? "Идентификатор" : "Свойство", typeof(string));
        table.Columns.Add("Вставлять по умолчанию", typeof(string));
        foreach (var r in Rows)
        {
            if (MatchesSearch(r))
            {
                // ВЫГРУЖАЕМ ПОКАЗАННОЕ, а не хранимое: подпись операции переводится, значит и
        // название свойства должно быть переведено — иначе в одном файле два языка.
        table.Rows.Add(r.OperationText,
            service ? r.Explanation : AL.Services.Lang.Field(r.PropertyName), r.Value);
            }
        }

        ExportHelper.Run(table.DefaultView, ExportTitle, _repo, _dialog, accessPath, excelPath);
    }

    /// <summary>
    /// КАКИЕ ФАЗЫ ЕСТЬ У ОПЕРАЦИИ. Умолчание нужно только той фазе, что у операции ДЕЙСТВИТЕЛЬНО
    /// есть: иначе в списке заводятся несуществующие пары («Добавить · поле только по расходу»),
    /// и человек задаёт значения, которые никуда не пойдут.
    ///
    /// ОДНА ФАЗА — У ОДНОСТОРОННИХ ДЕЙСТВИЙ (перечень пользователя):
    ///   • «Добавить» — только приход: объект возникает;
    ///   • «Удалить» — только расход: объект списывается;
    ///   • «Передать», «Дать в долг» — только расход: вещь уходит. Приход достаётся
    ///     ПОЛУЧАТЕЛЮ, и умолчания ему берутся от ЕГО операции («Получить», «Взять в долг») —
    ///     за контрагента здесь не пишут;
    ///   • «Получить», «Взять в долг», «Возврат» — только приход: вещь приходит.
    ///
    /// У прочих операций (собрать, разрезать, изменить, обменять…) есть обе: что-то выбывает и
    /// что-то возникает, и обе стороны принадлежат одному и тому же субъекту.
    /// </summary>
    private static (bool Income, bool Expense) PhaseSides(int operationNumber) => operationNumber switch
    {
        1 => (true, false),    // Добавить — только приход
        11 => (false, true),   // Передать — только расход
        13 => (false, true),   // Дать в долг — только расход
        14 => (false, true),   // Удалить — только расход
        // «Исправить» и «Отменить» свойств фаз в окне не имеют (решение пользователя, 14.09.2026):
        // исправление фаз не заводит вовсе, отмена пишет их без свойств. Строки умолчаний по фазам
        // у них никуда не подставлялись бы.
        16 => (false, false),  // Исправить — фаз со свойствами нет
        17 => (false, false),  // Отменить — фаз со свойствами нет
        21 => (true, false),   // Возврат — только приход
        22 => (true, false),   // Получить — только приход
        25 => (true, false),   // Взять в долг — только приход
        _ => (true, true)
    };

    private void BuildUserRows()
    {
        UserRows.Clear();

        // Свойства, не зависящие от фазы: «Комментарий» (есть у любой операции, хранится в самой
        // операции) и поля операции.
        var common = new List<string> { "Комментарий" };
        common.AddRange(_repo.GetOperationFields().Select(f => f.Name));

        // Фазовые поля — с разбивкой по стороне. Имя, встречающееся и по приходу, и по расходу,
        // умолчание имеет одно; но показывать его нужно только для той фазы, что у операции есть.
        var expenseFields = _repo.GetPhaseFields(isExpense: true).Select(f => f.Name).ToHashSet();
        var incomeFields = _repo.GetPhaseFields(isExpense: false).Select(f => f.Name).ToHashSet();
        var phaseNames = expenseFields.Union(incomeFields).ToList();

        foreach (var op in UserOperations)
        {
            var (hasIncome, hasExpense) = PhaseSides(op.Number);
            var added = new HashSet<string>();

            void Add(string property)
            {
                if (!added.Add(property))
                {
                    return; // одно имя — одна строка (поле операции важнее одноимённого фазового)
                }

                // Ключ составляется ОДНИМ кодом с окнами операций — иначе разойдутся.
                var key = OperationDefaults.Key(op.Number, property);

                // ЗНАЧЕНИЕ — ЗАДАННОЕ ПОЛЬЗОВАТЕЛЕМ, а если он его не задавал — ЗАВОДСКОЕ (то
                // же правило, что у служебных строк ниже). Прежде строка выглядела пустой, хотя
                // в операцию подставлялся осмысленный текст: пользователь видел «ничего не
                // задано» там, где Система на деле пишет «[Одобрили полученное]» (замечено
                // пользователем на новых операциях переписки). Заводской текст есть у
                // «Комментария» и у свойств, внесённых в набор (см. OperationDefaults.Fallback);
                // у прочих полей его нет, и строка пустует по существу.
                // Пустая строка, заданная НАРОЧНО (пользователь стёр текст), так и остаётся
                // пустой — это его выбор, и HasDefault его помнит.
                var value = UserSettings.HasDefault(key)
                    ? UserSettings.GetDefault(key)
                    : OperationDefaults.Fallback(op.Number, property);

                UserRows.Add(new DefaultRow(key, op.Number, OperationVerbs.Title(op.Number),
                    property, value, service: false, onChanged: Touch));
            }

            // РЕШЕНИЯ ПО ПРИСЛАННОМУ — ТОЛЬКО КОММЕНТАРИЙ (см. UserOperations): прочих свойств
            // у них нет, и строки по каждому полю Системы были бы пустой работой.
            if (op.CommentOnly)
            {
                Add("Комментарий");
                continue;
            }

            foreach (var property in common)
            {
                Add(property);
            }

            foreach (var property in phaseNames)
            {
                // Показываем поле, если оно достижимо ХОТЯ БЫ одной имеющейся у операции фазой.
                var reachable = (expenseFields.Contains(property) && hasExpense)
                    || (incomeFields.Contains(property) && hasIncome);
                if (reachable)
                {
                    Add(property);
                }
            }
        }
    }

    private void BuildServiceRows()
    {
        ServiceRows.Clear();

        foreach (var op in ServiceOperations)
        {
            // В ключ входит СЛУЧАЙ, а не только номер: под одним номером служебных
            // случаев несколько, и умолчания у них разные.
            var key = OperationDefaults.ServiceKey(op.Number, op.Case);

            // ЗНАЧЕНИЕ — ЗАДАННОЕ ПОЛЬЗОВАТЕЛЕМ, а если он его не задавал — ВСТРОЕННОЕ.
            // Прежде строка выглядела пустой, хотя в базу шёл осмысленный текст: пользователь
            // видел «ничего не задано» там, где Система на деле пишет свою формулировку.
            // Пустая строка, заданная НАРОЧНО (пользователь стёр текст), так и остаётся пустой —
            // это его выбор, и HasDefault его помнит.
            var value = UserSettings.HasDefault(key)
                ? UserSettings.GetDefault(key)
                : OperationDefaults.ServiceFallback(op.Number, op.Case);

            // В столбце вместо расшифровки — САМ КЛЮЧ умолчания: по нему Система и находит
            // текст. Расшифровка была лишней (она повторяла название случая своими словами).
            //
            // ПОКАЗЫВАЕМ БЕЗ ВЕРТИКАЛЬНОЙ ЧЕРТЫ: в коде она — разделитель ключа («S9|Обнуление
            // массы»), но в таблице смотрится сором. Случай берём в скобки: «S9 (Обнуление
            // массы)». Сам ключ (Key) остаётся прежним — им и пишутся настройки.
            var shown = $"S{op.Number} ({op.Case})";

            ServiceRows.Add(new DefaultRow(key, op.Number, OperationVerbs.Title(op.Number),
                "Комментарий", value, service: true,
                explanation: shown, onChanged: Touch, auto: op.Auto));
        }
    }

    private void Touch(DefaultRow row)
    {
        row.Dirty = true;
        HasChanges = true;
    }

    /// <summary>Есть несохранённые правки — от этого зависит доступность кнопки.</summary>
    [ObservableProperty]
    private bool _hasChanges;

    /// <summary>
    /// Записать умолчания. Кнопкой, а не сразу при правке: пользователь проходит много
    /// строк подряд, и запись на каждый знак и мешала бы, и не давала передумать.
    /// </summary>
    [RelayCommand]
    private void Save()
    {
        Write();

        // ЗЕЛЁНАЯ ВСПЫШКА УСПЕХА (общее правило Системы): окно после записи не меняется, и
        // другого знака, что дело сделано, у пользователя нет. Вспышка — ТОЛЬКО у кнопки: при
        // уходе со страницы запись идёт тем же кодом (PromptSaveIfDirty), но последней нажатой
        // там будет ПУНКТ МЕНЮ, и подсветить его значило бы соврать — переход как раз меняет окно.
        AL.Views.UiFlash.Ok();
    }

    /// <summary>Сама запись умолчаний — без вспышки (см. <see cref="Save"/>).</summary>
    private void Write()
    {
        foreach (var row in UserRows.Concat(ServiceRows).Where(r => r.Dirty).ToList())
        {
            // Общий для всей Системы порядок для введённого пользователем текста: обрезать
            // пробелы по краям, схлопнуть кратные, первую букву — в верхний регистр. Пишем
            // нормализованное И показываем его же: иначе в ячейке осталось бы набранное, а в
            // операцию подставлялось другое. Правка идёт через ValueField — таблица привязана
            // к нему; Dirty при этом снова взводится подпиской, поэтому гасим его ПОСЛЕ.
            // Таблица привязана к `Value`, форма — к `ValueField`, а связь между ними
            // односторонняя (поле → значение). Поэтому пишем В ОБА: иначе после правки прямо
            // в ячейке нормализованное ушло бы в настройки, а на экране осталось набранное.
            var normalized = TextNorm.Normalize(row.Value);

            // ОЧИСТИЛ СЛУЖЕБНУЮ ФОРМУЛИРОВКУ — ВОЗВРАЩАЕМ ВСТРОЕННУЮ (правило пользователя).
            // Служебную операцию Система пишет сама, и оставить её вовсе без комментария
            // значит оставить пользователя без объяснения, что произошло. Пустая ячейка тут
            // означает «верните как было», а не «пишите пусто».
            if (row.Service && normalized.Length == 0
                && OperationDefaults.ServiceFallbackByKey(row.Key) is { Length: > 0 } builtIn)
            {
                normalized = builtIn;
            }

            row.Value = normalized;
            row.ValueField.Value = normalized;

            UserSettings.SetDefault(row.Key, normalized);
            row.Dirty = false;
        }

        HasChanges = false;
    }

    /// <summary>
    /// При уходе со страницы «Умолчания» с несохранёнными правками — спросить «Сохранить?».
    /// «Да» — записать и уйти; «Нет» — уйти без записи. Вызывается из
    /// <see cref="MainViewModel.OnSelectedContentChanging"/> при любой смене правой панели.
    /// </summary>
    public void PromptSaveIfDirty()
    {
        if (!HasChanges)
        {
            return;
        }

        // Диалог — это ожидание ОТВЕТА пользователя, а не работа системы: на время вопроса
        // снимаем курсор ожидания (если он стоял из-за перехода). При «Да» Save() отработает сам.
        bool save;
        using (UiBusy.Suspend())
        {
            save = _dialog.Confirm("Сохранить изменения?", "Несохранённые изменения");
        }

        if (save)
        {
            Write();
        }
    }

    // ==================== Режимы просмотра и навигация ====================
    //
    // Значения бывают длинными (пояснения на несколько слов), в таблице их не разглядеть —
    // поэтому есть форма: одна строка целиком. Переключатель и навигация стандартные.

    /// <summary>
    /// Режим формы. Режимов два, поэтому обычный признак, а не номер режима: со
    /// стандартным переключателем (ModeToggleButton) он связывается напрямую.
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsTableMode))]
    [NotifyPropertyChangedFor(nameof(FormFields))]
    [NotifyPropertyChangedFor(nameof(RowPosition))]
    private bool _isFormMode;

    public bool IsTableMode => !IsFormMode;

    /// <summary>Строки того ярлыка, что открыт сейчас (0 — пользователя, 1 — служебные).</summary>
    private ObservableCollection<DefaultRow> Rows => ActiveTab switch
    {
        1 => ServiceRows,
        _ => UserRows
    };

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(FormFields))]
    [NotifyPropertyChangedFor(nameof(RowPosition))]
    private DefaultRow? _current;

    partial void OnCurrentChanged(DefaultRow? value) => NotifyNavRow();

    /// <summary>
    /// СМЕНА ЯЗЫКА ПРИ ОТКРЫТОМ ОКНЕ. Заголовки столбцов и названия свойств перечитывает сама
    /// привязка (Loc/LocField слушают язык), а подпись операции складывается в строке — ей
    /// нужно уведомление. Форма собирается заново из той же строки.
    /// </summary>
    public override void RefreshTexts()
    {
        base.RefreshTexts();

        foreach (var row in UserRows)
        {
            row.RefreshTexts();
        }

        foreach (var row in ServiceRows)
        {
            row.RefreshTexts();
        }

        OnPropertyChanged(nameof(FormFields));
    }

    public string RowPosition
    {
        get
        {
            var rows = Rows;
            if (rows.Count == 0)
            {
                return "0 / 0";
            }

            var i = Current is null ? 0 : Math.Max(rows.IndexOf(Current), 0);
            return $"{i + 1} / {rows.Count}";
        }
    }

    /// <summary>Текущая строка в режиме формы — обычный вид «Поле / Значение».</summary>
    public List<FieldEntry> FormFields
    {
        get
        {
            if (Current is not { } row)
            {
                return new List<FieldEntry>();
            }

            var fields = new List<FieldEntry>
            {
                new() { Name = "Тип", IconKind = "Creation", IconValue = row.TypeIcon, IsReadOnly = true },
                new() { Name = "Операция", Value = row.OperationText, IsReadOnly = true }
            };

            if (row.Service)
            {
                fields.Add(new FieldEntry { Name = "Идентификатор", Value = row.Explanation, IsReadOnly = true });
            }
            else
            {
                // ЧЕРЕЗ Lang.Field, как и одноимённый столбец таблицы (LocField в разметке):
                // иначе один и тот же ряд читался бы в таблице по-английски, а в форме
                // по-русски. Поле только для чтения — обратно в умолчания ничего не уходит.
                fields.Add(new FieldEntry
                {
                    Name = "Свойство",
                    Value = AL.Services.Lang.Field(row.PropertyName),
                    IsReadOnly = true
                });
            }

            // Само значение — то же поле, что и в таблице: правится в любом режиме.
            fields.Add(row.ValueField);
            return fields;
        }
    }

    /// <summary>
    /// ПРИТУХАНИЕ КНОПОК НАВИГАЦИИ: на первой записи недоступны «первая»/«предыдущая», на
    /// последней — «следующая»/«последняя». Правило Системы общее для всех окон (образец —
    /// ReportViewModelBase): кнопка, которой сейчас нечего делать, притухает, а не отвечает
    /// молчанием на нажатие.
    /// </summary>
    private bool CanGoBackRow() => Rows.Count > 0 && IndexOfCurrent() > 0;

    private bool CanGoForwardRow() => Rows.Count > 0 && IndexOfCurrent() < Rows.Count - 1;

    /// <summary>Пересчитать доступность кнопок навигации (после перехода и смены набора).</summary>
    private void NotifyNavRow()
    {
        FirstRowCommand.NotifyCanExecuteChanged();
        PrevRowCommand.NotifyCanExecuteChanged();
        NextRowCommand.NotifyCanExecuteChanged();
        LastRowCommand.NotifyCanExecuteChanged();
    }

    [RelayCommand(CanExecute = nameof(CanGoBackRow))] private void FirstRow() => MoveTo(0);

    [RelayCommand(CanExecute = nameof(CanGoBackRow))] private void PrevRow() => MoveTo(IndexOfCurrent() - 1);

    [RelayCommand(CanExecute = nameof(CanGoForwardRow))] private void NextRow() => MoveTo(IndexOfCurrent() + 1);

    [RelayCommand(CanExecute = nameof(CanGoForwardRow))] private void LastRow() => MoveTo(Rows.Count - 1);

    private int IndexOfCurrent() => Current is null ? 0 : Math.Max(Rows.IndexOf(Current), 0);

    private void MoveTo(int index)
    {
        var rows = Rows;
        if (rows.Count > 0)
        {
            Current = rows[Math.Clamp(index, 0, rows.Count - 1)];
        }
    }

    partial void OnActiveTabChanged(int value)
    {
        // У ярлыков свои строки — курсор и счётчик должны идти по открытому.
        Current = Rows.FirstOrDefault();
        OnPropertyChanged(nameof(RowPosition));
    }
}
