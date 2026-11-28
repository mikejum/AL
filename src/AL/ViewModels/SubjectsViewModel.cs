using System.Data;
using AL.Data;
using AL.Services;
using Microsoft.Extensions.Options;

namespace AL.ViewModels;

/// <summary>
/// Справочник субъектов. Дополнительно: обеспечивает стартовую запись (первого субъекта
/// заводят с именем «Я сам», переименовать его можно) и устанавливает текущего субъекта —
/// по двойному клику по строке (см. <see cref="SetAsCurrentSubject"/>), отображается внизу
/// левой панели.
///
/// ТРИ ГРУППЫ — «Свои», «Чужие», «Работники» (см. <see cref="SubjectSide"/>, 30.09.2026): своих
/// ведёт эта база, чужие живут в базах контрагентов, работники — те же чужие без синхронизации,
/// с «Ценой Рв». Переключаются ярлыками, признак — столбец «Группа».
/// </summary>
public sealed class SubjectsViewModel : ReferenceTableViewModel
{
    private readonly IAppState _appState;

    public SubjectsViewModel(
        IOptions<DatabaseOptions> options,
        IReferenceRepository repository,
        IDialogService dialog,
        IAppState appState,
        IShellHost shell)
        : base("Субъекты", options.Value.Tables["Subjects"], repository, dialog, shell)
    {
        _appState = appState;

        // ЯРЛЫК ПРОШЛОГО СЕАНСА. Ставим ДО первой загрузки: отбор половины накладывает сама
        // загрузка, и таблица открывается сразу на нужном ярлыке, без промежуточного показа
        // чужой половины. Записи в настройки здесь не происходит — см. OnSideTabChanged.
        SelectedSideTab = SubjectSide.Clamp(UserSettings.Current.SubjectsTab);

        // РАБОТНИКИ – ТОЛЬКО У «Я САМ» (решение пользователя, 16.10.2026): работники принадлежат ему (их объекты-субъекты – у него),
        // у прочих своих ярлык «Работники» притушен. Сменили текущего субъекта – ярлык перепроверяется.
        KeepWorkerTabAvailable();
        _appState.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(IAppState.CurrentSubjectId))
            {
                OnPropertyChanged(nameof(SideTab3Enabled));
                KeepWorkerTabAvailable();
            }
        };
    }

    // ==================== Ярлыки «Свои» / «Чужие» / «Работники» ====================

    /// <summary>Ярлык «Работники» – только у «Я сам» (текущий субъект – первая запись справочника; 16.10.2026).</summary>
    public override bool SideTab3Enabled
    {
        get
        {
            try
            {
                return Repository.GetSelfSubject() is not { } self || _appState.CurrentSubjectId is not int id || id == self.Id;
            }
            catch
            {
                return true;   // база не прочиталась – не запираем
            }
        }
    }

    /// <summary>Притушенный ярлык «Работники» открытым не остаётся – «Свои».</summary>
    private void KeepWorkerTabAvailable()
    {
        if (SelectedSideTab == SubjectSide.WorkerTab && !SideTab3Enabled)
        {
            SelectedSideTab = SubjectSide.OwnTab;
        }
    }

    /// <summary>Три группы справочника; порядок задан номерами в <see cref="SubjectSide"/>.</summary>
    public override IReadOnlyList<string> SideTabs { get; } = SubjectSide.Titles;

    /// <summary>
    /// Отбор открытой группы. Столбца может не оказаться (база старой схемы) — тогда отбора
    /// нет вовсе: пустой отбор показывает всех, а неверный уронил бы и сам показ, и запасной
    /// путь разбора отбора (он присваивает то же выражение).
    /// </summary>
    protected override string SideFilter
        => View?.Table is { } data && data.Columns.Contains(SubjectSide.Column)
            ? SubjectSide.Where(SubjectSide.Clamp(SelectedSideTab))
            : string.Empty;

    /// <summary>
    /// КНОПКА «ИНДИВИДУАЛЬНЫЕ НАСТРОЙКИ» — только на ярлыке «Чужие» (решение пользователя):
    /// настройка про переписку с контрагентом, а со своими переписки нет.
    /// </summary>
    public override bool ShowSubjectSettingsButton => SelectedSideTab == SubjectSide.OtherTab;

    /// <summary>
    /// Открыть настройки выбранного контрагента. Запись не выбрана — говорим об этом: кнопка
    /// действует на строку, а не на справочник целиком.
    /// </summary>
    public void OpenSubjectSettings()
    {
        if (SelectedRow is not { } row || row.Row["ID"] is null or DBNull)
        {
            Dialog.ShowMessage("Выберите контрагента.");
            return;
        }

        var id = System.Convert.ToInt32(row.Row["ID"]);
        var nameObj = row.Row.Table.Columns.Contains(Table.UniqueColumn)
            ? row.Row[Table.UniqueColumn]
            : null;
        var name = nameObj is null or DBNull ? string.Empty : nameObj.ToString() ?? string.Empty;

        var settings = new SubjectSettingsViewModel(Repository, Dialog, Shell, id, name);
        if (Shell.ShowModal(settings) == true)
        {
            // Папки изменились — служба папок держит их список в памяти, и его надо перечитать.
            (AL.Services.DownloadFolder.Individual as AL.Services.IndividualFolders)?.Forget();
        }
    }

    /// <summary>Открытый ярлык запоминается между сеансами (см. UserSettings.SubjectsTab).</summary>
    protected override void OnSideTabChanged(int tab)
    {
        // Кнопка настроек живёт только на «Чужих», а ярлык переключают на ходу — без
        // уведомления она осталась бы в том виде, в каком окно открылось.
        OnPropertyChanged(nameof(ShowSubjectSettingsButton));

        // Восстановление ярлыка при создании окна проходит этим же путём — записывать в файл
        // то, что в нём и лежит, незачем.
        if (UserSettings.Current.SubjectsTab == tab)
        {
            return;
        }

        UserSettings.Current.SubjectsTab = tab;
        UserSettings.Current.Save();
    }

    /// <summary>
    /// «Группа» (и прежний «Свой») — служебный столбец: полем справочника он не показывается ни
    /// в таблице, ни в форме, ни в списке полей. Его показ — ярлыки и три ветви дерева структуры.
    /// </summary>
    public override bool IsHiddenColumn(string? name)
        => base.IsHiddenColumn(name)
           || SubjectSide.IsServiceColumn(name)
           // Индивидуальные настройки контрагента — тоже служебные: их место в своём окне
           // (кнопка «Индивидуальные настройки»), а не в ряду полей справочника.
           || SubjectSettings.IsSettingColumn(name);

    /// <summary>
    /// ВЫГРУЗКА В ФАЙЛ служебный столбец тоже пропускает — по пометке (см. ServiceColumn):
    /// иначе рядом с именами в файле стоял бы столбец «Свой» со значениями «Да/Нет».
    /// Помечаем сразу после чтения, до показа.
    /// </summary>
    protected override void OnDataLoaded(DataTable data)
    {
        ServiceColumn.Mark(data, SubjectSide.Column);

        foreach (var c in SubjectSettings.Columns)
        {
            ServiceColumn.Mark(data, c);
        }
    }

    /// <summary>
    /// НОВАЯ ЗАПИСЬ ПОПАДАЕТ В ОТКРЫТУЮ ГРУППУ. Поля «Группа» в форме нет (оно служебное),
    /// поэтому признак ставит окно — по ярлыку, на котором запись заводят. У ПРАВКИ признак не
    /// трогаем: переноса между группами нет (см. SubjectSide). Прежний «Свой» ставится тоже:
    /// свой — Да, чужой и работник — Нет (им пользуется сборка из папки бота).
    /// </summary>
    protected override void OnBeforeRowSave(DataRow row, bool inserting)
    {
        if (!inserting)
        {
            return;
        }

        var group = SubjectSide.Clamp(SelectedSideTab);
        if (row.Table.Columns.Contains(SubjectSide.Column))
        {
            row[SubjectSide.Column] = group;
        }
    }

    /// <summary>
    /// ИМЕНА СУБЪЕКТОВ НЕ ПОВТОРЯЮТСЯ НИ В ОДНОЙ ИЗ ГРУПП: имя — ключ, по которому субъекта
    /// находят отборы и отчёты, и два «Иванова» в разных ярлыках были бы неразличимы. Но
    /// занятое имя может лежать на ДРУГОМ ярлыке, и обычный отказ «уже существует» указывал бы
    /// на запись, которой на экране нет. Поэтому называем ярлык.
    /// </summary>
    protected override string DuplicateKeyMessage(string name)
    {
        var clash = FindRowByName(name);
        if (clash is null)
        {
            return base.DuplicateKeyMessage(name);
        }

        var clashGroup = GroupOfRow(clash);
        if (clashGroup == SubjectSide.Clamp(SelectedSideTab))
        {
            return base.DuplicateKeyMessage(name);   // повтор на том же ярлыке — он и так виден
        }

        return $"Субъект «{name}» уже заведён на ярлыке "
               + $"«{SubjectSide.TitleOf(clashGroup)}». "
               + "Имена субъектов не могут повторяться ни на одной из вкладок справочника.";
    }

    /// <summary>Строка с таким именем (без учёта регистра) или null. Ищется по ВСЕЙ таблице.</summary>
    private DataRow? FindRowByName(string name)
    {
        if (View?.Table is not { } data || !data.Columns.Contains(Table.UniqueColumn))
        {
            return null;
        }

        foreach (DataRow r in data.Rows)
        {
            if (r.RowState == DataRowState.Deleted || r[Table.UniqueColumn] is null or DBNull)
            {
                continue;
            }

            if (string.Equals(r[Table.UniqueColumn].ToString()?.Trim(), name,
                    StringComparison.OrdinalIgnoreCase))
            {
                return r;
            }
        }

        return null;
    }

    /// <summary>
    /// Группа строки. Столбца может не быть (база старой схемы) — тогда своими считаем всех: так
    /// справочник работает ровно как до деления на группы, а не запрещает всё подряд.
    /// </summary>
    private static int GroupOfRow(DataRow row)
        => row.Table.Columns.Contains(SubjectSide.Column)
            ? SubjectSide.Read(row[SubjectSide.Column])
            : SubjectSide.OwnTab;

    /// <summary>Строка — СВОЙ субъект (работник и чужой — нет).</summary>
    private static bool IsOwnRow(DataRow row) => GroupOfRow(row) == SubjectSide.OwnTab;

    /// <summary>
    /// СЛУЖЕБНОЕ ИМЯ. Отчёт хранит критерий «Субъект: Имя = [Текущий субъект]» — подстановку,
    /// которая на показе заменяется тем, кто отчёт смотрит. Заведи пользователь субъекта с таким
    /// именем — вышло бы два разных смысла у одной строки, и сохранённый отчёт стал бы показывать
    /// не то, что обещает.
    /// </summary>
    public const string CurrentSubjectName = "Текущий субъект";

    /// <summary>Имя субъекта не может совпасть со служебной подстановкой текущего субъекта.</summary>
    protected override string? ValidateFieldValueCore(string column, string text)
    {
        if (string.Equals(column, "Имя", System.StringComparison.OrdinalIgnoreCase))
        {
            var name = TextNorm.Normalize(text);

            // И САМО СЛУЖЕБНОЕ ИМЯ, И ЕГО ЗАПИСЬ В СКОБКАХ: в критерии отчёта подстановка стои́т
            // как «[Текущий субъект]», и субъект с таким именем подменялся бы именем смотрящего.
            if (string.Equals(name, CurrentSubjectName, System.StringComparison.CurrentCultureIgnoreCase)
                || string.Equals(name, CharacteristicKey.CurrentSubjectToken,
                    System.StringComparison.CurrentCultureIgnoreCase))
            {
                return $"Имя «{CurrentSubjectName}» служебное, его ввод запрещен.";
            }

            // ИМЯ НЕ ПЕРЕСЕКАЕТСЯ С НАЗВАНИЕМ ОБЪЕКТА (субъектный формат, решение пользователя, 05.10.2026):
            // свои и работники – ещё и объекты под своим именем.
            if (Repository.SubjectNameClash(name) is { } clash)
            {
                return clash;
            }
        }

        return base.ValidateFieldValueCore(column, text);
    }

    private const string EditHeader = "1. Свойства субъектов";
    private const string SelectHeader = "Выбрать текущий субъект (двойным кликом)";

    private string _headerText = EditHeader;

    // Падежи «субъект» для заголовков окон добавления/правки/полей.
    protected override string NounEnglish => "a subject";

    protected override string NounPluralEnglish => "subjects";

    protected override string NounAccusative => "субъекта";
    protected override string NounGenitive => "субъекта";
    protected override string NounPluralGenitive => "субъектов";

    /// <summary>
    /// ЗАГОЛОВОК ОКНА ДОБАВЛЕНИЯ – С ГРУППОЙ ОТКРЫТОГО ЯРЛЫКА (решение пользователя, 21.10.2026): «Добавить субъекта «Свой» в
    /// справочник» (Свой, Чужой, Работник).
    /// </summary>
    public override string AddTitle => AL.Services.Lang.F("Добавить субъекта «{0}» в справочник",
        AL.Services.Lang.T(SubjectSide.Clamp(SelectedSideTab) switch
        {
            SubjectSide.OtherTab => "Чужой",
            SubjectSide.WorkerTab => "Работник",
            _ => "Свой"
        }));

    /// <summary>
    /// Заголовок правой панели. По умолчанию — «Редактировать справочник субъектов»
    /// (переход по меню). При переходе из блока текущего субъекта в левой панели —
    /// «Выбрать текущий субъект».
    /// </summary>
    public override string HeaderText => _headerText;

    /// <summary>
    /// Переключить режим заголовка: true — «Выбрать текущий субъект»
    /// (переход из нижнего блока левой панели), false — обычное редактирование.
    /// </summary>
    public void SetSelectMode(bool select)
    {
        var value = select ? SelectHeader : EditHeader;
        if (!string.Equals(_headerText, value, System.StringComparison.Ordinal))
        {
            _headerText = value;
            OnPropertyChanged(nameof(HeaderText));
        }
    }

    /// <summary>
    /// САМ ПОЛЬЗОВАТЕЛЬ — ПЕРВАЯ запись справочника (наименьший ID), а НЕ запись с именем
    /// «Я сам». Имя это пользователь вправе сменить на своё (себя логично звать по имени),
    /// а вот запись остаётся той же: на неё ссылаются все его объекты и операции.
    /// </summary>
    private bool IsSelfSubject(DataRow row)
    {
        if (!row.Table.Columns.Contains(Table.IdColumn) || row[Table.IdColumn] is null or DBNull)
        {
            return false;
        }

        var id = System.Convert.ToInt32(row[Table.IdColumn]);
        var min = int.MaxValue;
        foreach (DataRow r in row.Table.Rows)
        {
            if (r.RowState == DataRowState.Deleted || r[Table.IdColumn] is null or DBNull)
            {
                continue;
            }

            var v = System.Convert.ToInt32(r[Table.IdColumn]);
            if (v < min)
            {
                min = v;
            }
        }

        return id == min;
    }

    /// <summary>В справочнике субъектов есть кнопка назначения текущего субъекта.</summary>
    public override bool CanSetCurrentSubject => true;

    /// <summary>
    /// Помощь: обычный заход по меню — глава о справочниках; заход «Выбрать текущий субъект»
    /// (из блока в левом нижнем углу) — глава «Текущий субъект»: окно то же, а вопрос у
    /// пользователя в этот момент совсем другой.
    /// </summary>
    public override string HelpTopic =>
        string.Equals(_headerText, SelectHeader, StringComparison.Ordinal)
            ? "Текущий субъект"
            : "Справочник субъектов";

    /// <summary>
    /// Самого себя удалять нельзя: без владельца учёта программе не с кем работать, а его
    /// объекты и операции остались бы без хозяина. ПЕРЕИМЕНОВАТЬ себя можно (см.
    /// <see cref="IsSelfSubject"/>) — запрета на правку больше нет.
    /// </summary>
    protected override string? DeleteBlockReason(DataRow row)
        => IsSelfSubject(row) ? "Самого себя (первого субъекта) удалить нельзя." : null;

    /// <summary>
    /// Перед загрузкой гарантируем, что субъект ЕСТЬ. Заводим по имени только пустой
    /// справочник: проверка «есть ли запись „Я сам“» вернула бы переименованному себе двойника.
    /// </summary>
    protected override void OnBeforeLoad()
    {
        try
        {
            Repository.EnsureSelfSubject();

            // Столбцы индивидуальных настроек — тоже перед чтением: у баз, начатых раньше, их
            // нет вовсе (программа при запуске базу не правит).
            Repository.EnsureSubjectSettingColumns();
        }
        catch
        {
            // Если не удалось (например, база недоступна) — Load() покажет ошибку.
        }
    }

    /// <summary>
    /// Служебный столбец-признак «это вы» (для значка). В файлы не выгружается («__»).
    ///
    /// ИМЯ НЕ «__Свой», ХОТЯ ПРЕЖДЕ БЫЛО ИМ: рядом теперь живёт НАСТОЯЩИЙ столбец базы «Свой»
    /// (свой субъект или чужой, см. <see cref="SubjectSide"/>), и два почти одинаковых имени в
    /// одной и той же таблице путали бы при каждой привязке. Смыслы разные: «Свой» — половина
    /// справочника, «__ЭтоВы» — ПЕРВАЯ запись, сам пользователь.
    /// </summary>
    private const string SelfColumn = "__ЭтоВы";

    /// <summary>
    /// ПОМЕТИТЬ СЕБЯ. Первая запись справочника (наименьший ID) — сам пользователь: её нельзя
    /// удалить, и по виду таблицы это ниоткуда не следовало. Ставим признак служебным столбцом,
    /// а значок «Тип» красит по нему свой рисунок красным (см. SubjectTypeIcon в App.xaml).
    /// Столбец служебный: в таблице он не показывается и в выгрузку не идёт — оба отбора ищут
    /// в имени двойное подчёркивание.
    /// </summary>
    protected override void OnAfterLoad()
    {
        if (View?.Table is not DataTable data || !data.Columns.Contains(Table.IdColumn))
        {
            return;
        }

        if (!data.Columns.Contains(SelfColumn))
        {
            data.Columns.Add(SelfColumn, typeof(bool));
        }

        // Наименьший ID — та же мерка, что у запрета на удаление (см. IsSelfSubject); отсчёт от
        // int.MaxValue, а не от −1: отрицательный ключ (ручная правка базы) сбивал бы поиск.
        var self = int.MaxValue;
        foreach (DataRow r in data.Rows)
        {
            if (r.RowState == DataRowState.Deleted || r[Table.IdColumn] is null or DBNull)
            {
                continue;
            }

            var id = System.Convert.ToInt32(r[Table.IdColumn]);
            if (id < self)
            {
                self = id;
            }
        }

        foreach (DataRow r in data.Rows)
        {
            if (r.RowState == DataRowState.Deleted || r[Table.IdColumn] is null or DBNull)
            {
                continue;
            }

            r[SelfColumn] = System.Convert.ToInt32(r[Table.IdColumn]) == self;
        }

        // Пометка — не правка данных: пусть таблица не считается изменённой.
        data.AcceptChanges();
    }

    /// <summary>
    /// После записи строки — сверить имя ТЕКУЩЕГО субъекта с базой: его могли только что
    /// переименовать. Имя текущего субъекта показано внизу левой панели и служит ключом
    /// поиска почти во всех окнах (`FindId` по имени), поэтому устаревшим ему оставаться
    /// нельзя. Сверяем по ID — он при переименовании не меняется.
    /// </summary>
    protected override void OnAfterRowSave(bool inserting)
    {
        // Объект-человек – вслед за именем субъекта (субъектный формат, 05.10.2026).
        if (!inserting)
        {
            Repository.SyncSubjectObjectNames();
        }

        if (inserting || _appState.CurrentSubjectId is not int id || View?.Table is not DataTable data
            || !data.Columns.Contains(Table.IdColumn) || !data.Columns.Contains(Table.UniqueColumn))
        {
            return;
        }

        foreach (DataRow r in data.Rows)
        {
            if (r.RowState == DataRowState.Deleted
                || r[Table.IdColumn] is null or DBNull
                || System.Convert.ToInt32(r[Table.IdColumn]) != id)
            {
                continue;
            }

            var name = r[Table.UniqueColumn]?.ToString()?.Trim() ?? string.Empty;
            if (name.Length > 0 && !string.Equals(name, _appState.CurrentSubjectName, StringComparison.Ordinal))
            {
                _appState.CurrentSubjectName = name;
            }

            return;
        }
    }

    /// <summary>
    /// СУБЪЕКТ – ОН ЖЕ ОБЪЕКТ (решение пользователя, 05.10.2026): у своего и работника заводится объект-человек
    /// (К = 1, субъектный, составной, сложный) служебным «Добавить»; владелец – сам свой субъект, у работника – «Я сам».
    /// </summary>
    /// <summary>
    /// НОВЫЙ СУБЪЕКТ, ЕГО ОБЪЕКТ И ЦЕНА ЧАСА – ОДНОЙ ТРАНЗАКЦИЕЙ (решение пользователя, 15.10.2026): прежде запись субъекта фиксировалась
    /// сама, и «Назад» в окне цены оставлял субъекта без объекта и цены. Отказ теперь откатывает всё, окно записи остаётся заполненным.
    /// </summary>
    protected override void SaveData(DataTable data)
    {
        if (data.GetChanges(DataRowState.Added) is null)
        {
            base.SaveData(data);
            return;
        }

        Repository.SaveSubjectsWithObjects(Table, data, AL.Services.AppClock.Now);
    }

    protected override void OnRecordSaved(string name, System.Collections.Generic.IReadOnlyList<FieldEntry> fields)
    {
        try
        {
            if (Repository.FindId(SubjectSide.Table, "Имя", name) is { } id)
            {
                Repository.EnsureSubjectObject(System.Convert.ToInt32(id), AL.Services.AppClock.Now);
            }
        }
        catch (System.Exception ex)
        {
            Dialog.ShowMessage(ex.Message);
        }
    }

    /// <summary>Удаление субъекта уносит его незадействованный объект-человек (05.10.2026).</summary>
    protected override void OnRowDeleting(DataRow row, object id)
    {
        if (id is not (null or System.DBNull))
        {
            Repository.DeleteSubjectObject(System.Convert.ToInt32(id));
        }
    }

    /// <summary>
    /// Установить выбранную строку текущим субъектом. Вызывается ТОЛЬКО по двойному
    /// клику по строке (не при обычном выборе строки). После установки — сообщение.
    ///
    /// ТОЛЬКО СВОЙ СУБЪЕКТ. Текущий субъект — это тот, ОТ ЧЬЕГО ИМЕНИ ведётся учёт в ЭТОЙ базе;
    /// чужой субъект ведёт свой учёт у себя, и залезть в его базу нельзя. Отказ ОБЪЯСНЯЕМ:
    /// молчание на двойной клик читалось бы как поломка окна.
    /// </summary>
    public void SetAsCurrentSubject()
    {
        var row = SelectedRow;
        if (row is null || !row.Row.Table.Columns.Contains(Table.UniqueColumn))
        {
            return;
        }

        if (!IsOwnRow(row.Row))
        {
            Dialog.ShowMessage(
                "Текущим субъектом можно сделать только своего – за чужого и работника учёт "
                + "ведётся не в этой базе.");
            return;
        }

        var value = row[Table.UniqueColumn];
        if (value is null or DBNull)
        {
            return;
        }

        var name = value.ToString();
        if (string.IsNullOrWhiteSpace(name))
        {
            return;
        }

        _appState.CurrentSubjectName = name!;

        // Запоминаем и ID текущего субъекта.
        if (row.Row.Table.Columns.Contains(Table.IdColumn))
        {
            var idValue = row[Table.IdColumn];
            _appState.CurrentSubjectId = idValue is null or DBNull ? null : System.Convert.ToInt32(idValue);
        }

        // Сообщения нет намеренно: оно требовало лишнего щелчка. О смене субъекта
        // говорит блок «Текущий субъект» внизу левой панели — он мигает зелёным
        // ободком (MainWindow подписан на изменение имени в AppState).
    }
}
