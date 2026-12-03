using System.Data;
using AL.Data;
using AL.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace AL.ViewModels;

/// <summary>
/// «Расшифровка по операции»: встроенное окно с двумя ярлыками — «Стало» (приход) и
/// «Было» (расход). В каждом ярлыке — таблица свойств фаз (в режиме «Форма») и
/// браузер объектов этой фазы (таблица/форма, навигация, поиск). Ярлык без объектов
/// скрывается. Кнопка «Назад» возвращает к «Текущим операциям». Редактирование запрещено.
///
/// Уровень операции (даты, комментарий, свойства операции) показывается по просьбе зовущего —
/// см. <see cref="ShowOperationLevel"/>: «Детализация» показывает операцию ПОЛНОСТЬЮ, а окна
/// «Исправить» и «Отменить» держат те же поля в своих редактируемых таблицах.
/// </summary>
public sealed partial class OperationBreakdownViewModel : ObservableObject
{
    private readonly IShellHost _shell;
    private readonly IReferenceRepository _repo;
    /// <summary>
    /// Разбираемая операция. НЕ readonly: по ней ходят кнопками «Предыдущая» и
    /// «Следующая», не возвращаясь в список операций.
    /// </summary>
    private int _operationId;

    /// <summary>Операции того же списка, по порядку, — по ним и ходим.</summary>
    private IReadOnlyList<int> _siblings = System.Array.Empty<int>();

    // Нужны, чтобы пересоздавать стороны при переходе к соседней операции.
    private readonly IAppState _appState;



    public OperationBreakdownViewModel(IReferenceRepository repo, IAppState appState, IDialogService dialog,
        IShellHost shell, int operationId, bool swapSides = false, bool futureTense = false,
        IReadOnlyList<int>? siblings = null)
    {
        _siblings = siblings ?? System.Array.Empty<int>();
        _appState = appState;
        _shell = shell;
        _repo = repo;
        _operationId = operationId;
        // Обычно «Стало» = приход, «Было» = расход. В отмене меняются местами ДАННЫЕ
        // (не ярлыки): под «Было» показываем приход (он будет снят), под «Стало» — расход
        // (он восстановится). Ярлыки и их порядок остаются прежними.
        // futureTense: в окнах операций «Стало» → «Станет» (действие ещё не совершено).
        var scope = ScopeOperationIds(operationId);

        // ПЕРЕДАЧА-ПОЛУЧЕНИЕ: пустая сторона участника — это правда, а не неудача отбора
        // (см. BreakdownObjectsViewModel). Отдал — «Стало» у него пусто; получил — пусто «Было».
        var transfer = IsTransferScope(operationId);

        Income = new BreakdownSideViewModel(repo, appState, dialog, operationId,
            isExpense: swapSides, futureTense ? "Станет" : "Стало", scope, transfer);
        Expense = new BreakdownSideViewModel(repo, appState, dialog, operationId,
            isExpense: !swapSides, "Было", scope, transfer);
        _sides = new[] { Income, Expense };
        _activeSide = Income;
    }

    public BreakdownSideViewModel Income { get; private set; }

    public BreakdownSideViewModel Expense { get; private set; }

    /// <summary>Показываемые ярлыки (без объектов — скрыты).</summary>
    [ObservableProperty]
    private BreakdownSideViewModel[] _sides;

    [ObservableProperty]
    private BreakdownSideViewModel? _activeSide;

    /// <summary>
    /// «Уровень операции» (общий для обоих ярлыков): комментарий и пользовательские
    /// свойства операции. Показываются все заданные в справочнике поля, даже пустые.
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowOperation))]
    private DataView? _operationView;

    /// <summary>Показывать блок «уровня операции» (есть хотя бы строка комментария).
    /// Во встроенном виде («Исправить») не показываем: там свойства операции
    /// редактируются в нижней таблице окна, и справочный дубль был бы лишним. Исключение —
    /// «Детализация»: она встроена, но показать уровень операции обязана (см.
    /// <see cref="ShowOperationLevel"/>).</summary>
    public bool ShowOperation =>
        (!IsEmbedded || ShowOperationLevel) && OperationView is not null && OperationView.Count > 0;

    /// <summary>
    /// ПОКАЗЫВАТЬ УРОВЕНЬ ОПЕРАЦИИ (даты, комментарий, свойства операции) — задаёт зовущий.
    /// «Детализация» обычной операции — да: она должна показывать операцию ПОЛНОСТЬЮ, как в
    /// окне самой операции (решение пользователя). Окна «Исправить» и «Отменить» — нет: те же
    /// поля стоят там ниже, в редактируемой таблице. «Детализация исправления» — тоже нет: у
    /// исправления свойства операции живут в нижней таблице «Было/Стало», и действующее
    /// значение сверху спорило бы с ней тремя разными числами об одном поле.
    /// </summary>
    public bool ShowOperationLevel { get; set; }

    /// <summary>
    /// Детализация встроена в другое окно (окно «Исправить»). Тогда у неё нет ни своей
    /// надписи, ни кнопки «Назад» (она закрыла бы всё окно), ни внешних отступов —
    /// поля задаёт окно-владелец.
    /// </summary>
    public bool IsEmbedded { get; init; }

    /// <summary>
    /// Показывать таблицы свойств фаз внутри ярлыков. Задаёт зовущий: «Детализация» — да,
    /// окна «Исправить»/«Отменить» — нет (там те же поля редактируются ниже).
    /// </summary>
    public bool ShowPhaseTables { get; set; } = true;

    /// <summary>Показывать кнопку «Назад».</summary>
    public bool ShowBack => !IsEmbedded;

    /// <summary>Показывать собственную надпись «Детализация операции».</summary>
    public bool ShowHeader => !IsEmbedded;

    /// <summary>Место в списке: «3 / 12». Пусто, если список не передан.</summary>
    public string Position
    {
        get
        {
            var i = IndexInList();
            return i < 0 ? string.Empty : $"{i + 1} / {_siblings.Count}";
        }
    }

    public bool CanGoPrev => IndexInList() > 0;

    public bool CanGoNext => IndexInList() is var i && i >= 0 && i < _siblings.Count - 1;

    private int IndexInList()
    {
        for (var i = 0; i < _siblings.Count; i++)
        {
            if (_siblings[i] == _operationId)
            {
                return i;
            }
        }

        return -1;
    }

    /// <summary>
    /// Область расшифровки — САМА ОПЕРАЦИЯ, и только она.
    ///
    /// ⚠️ ПРЕЖДЕ ЗДЕСЬ СОБИРАЛСЯ ВЕСЬ БЛОК. Это имело смысл, пока обмен был ОДНОЙ сделкой,
    /// показанной одной строкой: «Было-Стало» участника приходилось складывать из двух записей.
    /// Теперь действие разбито на операции передачи-получения, каждая со своей стороной, и
    /// складывать нечего: в передаче участник либо отдал, либо получил, и вторая половина
    /// операции принадлежит не ему. Сбор по блоку показывал в «Было» и «Стало» ОБА объекта
    /// обмена разом (замечено пользователем).
    ///
    /// Метод оставлен, чтобы не разбирать цепочку вызовов: он просто возвращает саму операцию.
    /// </summary>
    private static int[] ScopeOperationIds(int operationId) => new[] { operationId };

    /// <summary>
    /// Операция — ПЕРЕДАЧА-ПОЛУЧЕНИЕ? По ней решается, вправе ли сторона расшифровки остаться
    /// пустой: у передачи одна сторона участника всегда пуста (отдал — значит, не получал), и
    /// это правда, а не неудача отбора. Ею же гасятся свойства ЧУЖОЙ фазы.
    /// </summary>

    /// <summary>
    /// СМОТРЯЩИЙ — ПОЛУЧАТЕЛЬ В ЭТОЙ ОПЕРАЦИИ? Возвращает номер ЕГО стороны (зеркальный
    /// записанному) — или null, если он отдающий либо операция вовсе не передача-получение.
    ///
    /// «Отдал» — это расходная фаза ЛИБО отрицательный плановый объект в приходе (обязательство
    /// вернуть есть будущая передача). Правило одно на всю Систему — то же, что в списке операций
    /// (CurrentOperationsViewModel.ApplyDealSide) и в заголовке детализации.
    /// </summary>
    private int? ReceivingSide(int operationId)
    {
        try
        {
            var kind = OperationRow(operationId);
            if (kind is null || kind[0] is null or DBNull
                || !AL.Services.OperationVerbs.IsTransfer(Convert.ToInt32(kind[0])))
            {
                return null;
            }

            var subjectId = _appState.CurrentSubjectId is int sid
                ? (object)sid
                : _repo.FindId("Справочник субъектов", "Имя", _appState.CurrentSubjectName);
            if (subjectId is null)
            {
                return null;
            }

            var gave = _repo.Query(
                "SELECT COUNT(*) FROM (([Группы] g INNER JOIN [Фаза] f ON g.[Фаза] = f.[ID]) "
                + "INNER JOIN [Объекты] o ON g.[Объект] = o.[ID]) "
                + "WHERE f.[Операция] = ? AND o.[Субъект] = ? "
                + "AND (f.[Расход] = True OR (o.[Плановый] = True AND "
                + $"{Measures.AnyNegativeSql("o")}))", // знак – по всем измерителям (этап 6, 02.10.2026)
                new object?[] { operationId, subjectId });

            var mine = gave is { Rows.Count: > 0 } && gave.Rows[0][0] is not (null or DBNull)
                && Convert.ToInt32(gave.Rows[0][0]) > 0;

            return mine
                ? null
                : AL.Services.OperationVerbs.Mirror(AL.Services.OperationVerbs.Transfer);
        }
        catch
        {
            return null; // не прочиталось — показываем как записано
        }
    }

    /// <summary>
    /// СТРОКА ОПЕРАЦИИ – ОДНИМ ЧТЕНИЕМ (ускорение, 07.10.2026): номер, «Создание» и комментарий прежде читались четырьмя
    /// отдельными запросами. Помнится до перехода к другой операции; не прочиталась – null (прежние запасные ветви).
    /// </summary>
    private DataRow? OperationRow(int operationId)
    {
        if (_operationRow.Id == operationId)
        {
            return _operationRow.Row;
        }

        DataRow? row = null;
        try
        {
            var t = _repo.Query("SELECT [Номер операции], [Создание], [Комментарий] FROM [Операции] WHERE [ID] = ?",
                new object?[] { operationId });
            if (t is { Rows.Count: > 0 })
            {
                row = t.Rows[0];
            }
        }
        catch
        {
            // не прочиталась – как прежде, «не передача», «пользовательская», без комментария
        }

        _operationRow = (operationId, row);
        return row;
    }

    private (int Id, DataRow? Row) _operationRow = (-1, null);

    private bool IsTransferScope(int operationId)
    {
        try
        {
            var info = OperationRow(operationId);
            if (info is null || info[0] is null or DBNull)
            {
                return false;
            }

            return AL.Services.OperationVerbs.IsTransfer(Convert.ToInt32(info[0]));
        }
        catch
        {
            return false;
        }
    }

    /// <summary>
    /// ДРУГАЯ ОПЕРАЦИЯ В ТОМ ЖЕ ОКНЕ (решение пользователя, 20.10.2026: при листании верхняя таблица «смаргивала» – стороны и их списки
    /// создавались заново). Стороны и списки объектов остаются, получают новую операцию и перечитывают данные в прежние таблицы.
    /// </summary>
    public void Retarget(int operationId)
    {
        _operationId = operationId;
        var scope = ScopeOperationIds(operationId);
        var transfer = IsTransferScope(operationId);
        Income.Retarget(operationId, scope, transfer);
        Expense.Retarget(operationId, scope, transfer);
        Load();
    }

    /// <summary>
    /// Перейти к соседней операции СПИСКА, не возвращаясь в него. Ради этого кнопки и
    /// заводились: детализацию смотрят подряд.
    /// </summary>
    [RelayCommand]
    private void PrevOperation() => MoveBy(-1);

    [RelayCommand]
    private void NextOperation() => MoveBy(+1);

    private void MoveBy(int step)
    {
        var i = IndexInList();
        if (i < 0)
        {
            return;
        }

        var target = i + step;
        if (target < 0 || target >= _siblings.Count)
        {
            return;
        }

        // Курсор занятости на время пересборки детализации (по клику ◄/►): гаснет, как только
        // новая операция отрисована. Пересборка сторон ниже идёт синхронно и ощутимо.
        AL.Services.UiBusy.UntilRendered();

        Retarget(_siblings[target]);

        OnPropertyChanged(nameof(Position));
        OnPropertyChanged(nameof(CanGoPrev));
        OnPropertyChanged(nameof(CanGoNext));
    }

    public string HeaderText => "2. " + "Детализация операции";

    /// <summary>
    /// ПОКАЗ «Рв» ПЕРЕКЛЮЧИЛИ, ПОКА ОКНО ОТКРЫТО. Списки объектов строят столбцы по
    /// прочитанной таблице (столбца «Рв» в запросе может не быть вовсе), поэтому одной
    /// привязки им мало — стороны надо перечитать. Открытый ярлык при этом не трогаем:
    /// полный Load выбрал бы сторону заново, и человек оказался бы не на той, что читал.
    /// </summary>
    public void RefreshWorkTimeColumn()
    {
        // ТОЛЬКО СПИСКИ ОБЪЕКТОВ: столбец «Рв» живёт в них. СТОРОНУ ЦЕЛИКОМ ПЕРЕЧИТЫВАТЬ
        // НЕЛЬЗЯ — вместе со списком она перестраивает и таблицы свойств фаз, а у служебных
        // (авто-) операций их прячет как раз Load, ставя PhasesView = null уже ПОСЛЕ сторон.
        // Перечитав стороны в обход этого, мы вернули бы таблицы свойств на экран у операции,
        // которую человек не заполнял, — и до закрытия окна они бы там и стояли.
        Income.Objects.Load();
        Expense.Objects.Load();
    }

    public void Load()
    {
        Income.Load(includePhaseFields: ShowPhaseTables);
        Expense.Load(includePhaseFields: ShowPhaseTables);

        // ОБЕ стороны показываем ВСЕГДА — для единообразия: у «Добавления» пустой ярлык
        // «По расходу», у «Удаления» — пустой «По приходу». Порядок: сначала «По расходу»
        // (Было), затем «По приходу» (Стало).
        // ТЕ ЖЕ ЯРЛЫКИ – ТОТ ЖЕ МАССИВ (листание, 20.10.2026): новый массив подменил бы список ярлыков под открытым TabControl – ярлыки
        // и списки объектов строились бы заново («смаргивание»; прежде так и падало).
        if (Sides is not { Length: 2 } shown || !ReferenceEquals(shown[0], Expense) || !ReferenceEquals(shown[1], Income))
        {
            Sides = new[] { Expense, Income };
        }

        // Активным делаем сторону С ОБЪЕКТАМИ (у «Удаления» — «По расходу»); если объекты
        // есть на обеих (или ни на одной) — «Стало» (приход), как раньше.
        ActiveSide = !Income.HasObjects && Expense.HasObjects ? Expense : Income;

        // СВОЙСТВА ФАЗ ПОКАЗЫВАЕТ ТОТ, КТО ЗОВЁТ. В окнах «Исправить» и «Отменить» они не нужны:
        // те же поля стоят ниже, в редактируемой таблице, и дубль только путал бы. В
        // «Детализации» — нужны: иначе про фазу операции («Печь», «Основание») там не сказано
        // ничего. Прежде признак выводился из «встроенности», а встроены ОБА случая — и
        // свойства фаз не показывались нигде.
        // СВОЙСТВА ФАЗ – В НИЖНЕЙ ТАБЛИЦЕ, КАК В ОКНАХ ОПЕРАЦИЙ (решение пользователя, 20.10.2026; прежде – отдельной таблицей
        // внутри ярлыков «Было/Стало»): есть уровень операции – они идут в него за свойствами операции, расход первым.
        var phasesBelow = ShowPhaseTables && ShowOperationLevel;
        Income.ShowPhasesInTab = ShowPhaseTables && !phasesBelow;
        Expense.ShowPhasesInTab = ShowPhaseTables && !phasesBelow;

        // УРОВЕНЬ ОПЕРАЦИИ — по просьбе зовущего. В «Детализации» он нужен: она показывает
        // операцию целиком, как её видел человек в окне операции (даты, комментарий,
        // свойства). Где его не просили — таблицы нет вовсе, как и было.
        //
        // У АВТО-ОПЕРАЦИИ – ТОЖЕ ВСЕ СВОЙСТВА (решение пользователя, 20.10.2026; прежде скрывались – «заполнять было некому»):
        // их задают «Умолчания» служебного случая, точка записи пишет их в операцию и фазы (ApplyServiceDefaultsTx).
        if (ShowOperationLevel)
        {
            BuildOperationLevel(withOperationFields: true, withPhases: phasesBelow);
        }
        else
        {
            OperationView = null;
        }
    }

    private bool ShowPhaseSide(BreakdownSideViewModel side)
    {
        var number = _repo.GetOperationKind(_operationId)?.Number;
        return number switch
        {
            1 => !side.IsExpense,
            14 => side.IsExpense,
            11 => side.HasObjects,
            _ => true
        };
    }

    /// <summary>
    /// Построить «УРОВЕНЬ ОПЕРАЦИИ»: два момента времени, «Комментарий» и по строке на каждое
    /// свойство операции из справочника (даже пустое). Значения — из «Значения операции».
    /// Порядок тот же, что в окне самой операции: сначала даты, потом комментарий, потом
    /// свойства.
    /// </summary>
    private void BuildOperationLevel(bool withOperationFields, bool withPhases = false)
    {
        try
        {
            var table = new DataTable();
            table.Columns.Add("Поле", typeof(string));
            table.Columns.Add("Значение", typeof(string));
            table.Columns.Add("БудущийМомент", typeof(bool)).DefaultValue = false;

            // ДАТЫ — ПЕРВЫМИ, ровно теми же двумя строками, что стоя́т в окне операции над
            // ярлыками: «Момент регистрации» (у операционного блока) и «Момент операции».
            // Без них детализация была сокращённой: человек видел, ЧТО сделано, но не КОГДА.
            var (registered, moment) = _repo.GetOperationMoments(_operationId);
            void AddMoment(string name, DateTime? value)
            {
                if (value is not DateTime at)
                {
                    return;
                }

                var mrow = table.NewRow();
                mrow["Поле"] = name;
                mrow["Значение"] = at.ToString("dd-MM-yyyy HH:mm",
                    System.Globalization.CultureInfo.CurrentCulture);
                mrow["БудущийМомент"] = name == "Момент операции" && registered.HasValue && at > registered.Value;
                table.Rows.Add(mrow);
            }

            AddMoment("Момент регистрации", registered);
            AddMoment("Момент операции", moment);

            // КОММЕНТАРИЙ ОПЕРАЦИИ — С ТОЙ ЖЕ ПОПРАВКОЙ, ЧТО В СПИСКЕ. Операция передачи-получения
            // одна, и комментарий у неё один — записанный отдающим («[Передали]»). Получателю он
            // не принадлежит: у него своё событие, и текст ему подставляется из умолчаний.
            //
            // ⚠️ Прежде поправка стояла только в списке операций, и одна и та же запись читалась
            // там «[Получили]», а в детализации «[Передали]» (замечено пользователем). Правило
            // одно, и применяться должно всюду.
            var comment = string.Empty;
            var cmt = OperationRow(_operationId);
            if (cmt is not null && cmt[2] is not (null or DBNull))
            {
                comment = cmt[2].ToString() ?? string.Empty;
            }

            if (ReceivingSide(_operationId) is { } mySide)
            {
                comment = AL.Services.OperationDefaults.ForComment(mySide);
            }

            var crow = table.NewRow();
            crow["Поле"] = "Комментарий";
            crow["Значение"] = comment;
            if (!_repo.IsFieldHidden("Поля операции", "Комментарий")) table.Rows.Add(crow);

            // Значения свойств операции (fieldId → значение).
            var byField = new Dictionary<int, string>();
            var vals = _repo.Query("SELECT [Поле], [Значение] FROM [Значения операции] WHERE [Операция] = ?",
                new object?[] { _operationId });
            if (vals is not null)
            {
                foreach (DataRow r in vals.Rows)
                {
                    if (r["Поле"] is null or DBNull)
                    {
                        continue;
                    }

                    byField[Convert.ToInt32(r["Поле"])] =
                        r["Значение"] is null or DBNull ? string.Empty : r["Значение"].ToString() ?? string.Empty;
                }
            }

            // Все свойства операции из справочника — даже пустые (у авто-операции их не
            // показываем вовсе: заполнять их было некому).
            if (withOperationFields)
            {
                foreach (var f in _repo.GetOperationFields())
                {
                    var row = table.NewRow();
                    row["Поле"] = string.IsNullOrWhiteSpace(f.Name) ? $"Поле {f.Id}" : f.Name.Trim();
                    row["Значение"] = byField.TryGetValue(f.Id, out var v) ? v : string.Empty;
                    table.Rows.Add(row);
                }
            }

            // Свойства фаз – за свойствами операции: расход, затем приход; только свои стороны (у передачи-получения чужая
            // половина пуста). Имя – со стороной, как в окнах операций.
            if (withPhases)
            {
                foreach (var side in new[] { Expense, Income }.Where(s => s.OwnPhases && ShowPhaseSide(s)))
                {
                    foreach (DataRowView pv in side.PhasesView!)
                    {
                        var row = table.NewRow();
                        var name = pv["Поле"]?.ToString();
                        row["Поле"] = name is "Отправитель" or "Получатель" or "Потребитель"
                            ? name : AL.Data.PhaseFieldRule.Named(name, side.IsExpense);
                        row["Значение"] = pv["Значение"];
                        table.Rows.Add(row);
                    }
                }
            }

            OperationView = table.DefaultView;
        }
        catch
        {
            OperationView = null;
        }
    }

    /// <summary>Закрыть «Детализацию» и вернуться к «Текущим операциям».</summary>
    [RelayCommand]
    private void Back() => _shell.CloseModal(false);
}
