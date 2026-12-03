using System.Data;
using AL.Data;
using AL.Services;

namespace AL.ViewModels;

/// <summary>
/// Объекты одной фазы операции (для «Расшифровки»): те же столбцы и значки, что и
/// в «Текущих объектах», но отбор — по конкретной операции и направлению
/// (приход/расход), без фильтра по субъекту/дате/наличию. Панель даты скрыта,
/// «Актуализировать» недоступна. Только просмотр (таблица/форма), навигация и поиск.
/// </summary>
public sealed class BreakdownObjectsViewModel : CurrentObjectsViewModel
{
    private const string TblObjects = "Объекты";
    private const string TblPhase = "Фаза";
    private const string TblRecords = "Группы";
    private const string CatalogObjects = "Справочник объектов";

    private int[] _operationIds;

    private readonly bool _isExpense;

    /// <summary>
    /// ПУСТАЯ СТОРОНА — ЭТО ПРАВДА, А НЕ НЕУДАЧА ОТБОРА. У передачи-получения одна сторона у
    /// участника всегда пуста: отдал – значит, «Стало» у него ничего; получил – значит, пусто
    /// «Было». Показывать там объекты второй стороны нельзя (см. страховку в BuildData).
    /// </summary>
    private bool _emptySideIsTruth;

    public BreakdownObjectsViewModel(IReferenceRepository repo, IAppState appState, IDialogService dialog,
        int operationId, bool isExpense, int[]? scopeOperationIds = null, bool emptySideIsTruth = false)
        : base(repo, appState, dialog)
    {
        // Обмен/передача пишутся как две операции одного блока; расшифровка собирается по
        // ВСЕМ операциям блока (объекты ниже фильтруются по субъекту), чтобы «Было-Стало»
        // соответствовало взгляду участника. Прочие операции — сами по себе.
        _operationIds = scopeOperationIds is { Length: > 0 } ? scopeOperationIds : new[] { operationId };
        _isExpense = isExpense;
        _emptySideIsTruth = emptySideIsTruth;
    }

    /// <summary>
    /// ДРУГАЯ ОПЕРАЦИЯ В ТОМ ЖЕ ОКНЕ (листание «Детализации», решение пользователя, 20.10.2026): список остаётся, следующий Load
    /// перезаполняет прежнюю таблицу – она не строится заново и не «смаргивает».
    /// </summary>
    public void Retarget(int operationId, int[]? scopeOperationIds, bool emptySideIsTruth)
    {
        _operationIds = scopeOperationIds is { Length: > 0 } ? scopeOperationIds : new[] { operationId };
        _emptySideIsTruth = emptySideIsTruth;
    }

    /// <summary>В «Детализации» фильтр по дате не нужен.</summary>
    public override bool ShowDateFilter => false;

    /// <summary>В «Детализации» поиск — на уровне ярлыка, поэтому в браузере скрыт.</summary>
    public override bool ShowSearch => false;

    protected override bool ShowCounterparty => true;

    /// <summary>
    /// Детализация показывает ВСЕ объекты операции (ошибка пользователя, 15.10.2026; тест 303): отбор «Фт» окон выбора («кроме
    /// субъектных» и пр.) прежде доставался и ей, и у служебной операции «Я сам» обе стороны были пусты.
    /// </summary>
    protected override int? LockedObjectType => null;


    protected override DataTable? BuildData()
    {
        // Субъект подставляется прямо в текст запроса: в ACE порядок «?» вперемешку
        // с подзапросом ненадёжен, а лишний параметр перед IN (…) обнулял выборку.
        var subjectId = SubjectFilterId();
        var subjectFilter = subjectId is null
            ? string.Empty
            : $"o.[Субъект] = {System.Convert.ToInt32(subjectId)} AND ";

        // Столбцы справочника объектов в списке. «Цена» и коэффициенты перевода — служебные
        // поля справочника: они задаются и правятся только там, а в операциях и списках
        // объектов не участвуют (см. PriceCatalog).
        // Скрытое поле не показывается и здесь — как во всех списках объектов (см.
        // CurrentObjectsViewModel): «скрыто» значит скрыто везде.
        var hiddenCols = Repo.GetHiddenFieldNames();

        var catalogCols = Repo.GetColumnNames(CatalogObjects)
            .Where(c => !string.Equals(c, "ID", StringComparison.OrdinalIgnoreCase)
                        && !AL.Data.PriceCatalog.IsHiddenInOperations(c)
                        && !hiddenCols.Contains(c))
            .ToList();

        // Ссылка принадлежит экземпляру объекта, а не строке справочника.
        // Как в основном списке объектов, после запроса подставляем имена субъектов.
        var linkCols = Repo.GetObjectLinkFields().Where(c => !hiddenCols.Contains(c)).ToList();
        catalogCols = catalogCols.Where(c => !linkCols.Contains(c, StringComparer.OrdinalIgnoreCase)).ToList();
        var selectCols = string.Join(", ", catalogCols.Select(c => $"so.[{c}]"));

        // СТОЛБЕЦ «Рв» — КАК В ОСТАЛЬНЫХ СПИСКАХ ОБЪЕКТОВ. Запрос здесь свой, и про рабочее
        // время он не знал: в детализации (в том числе во вторых окнах «Исправить» и
        // «Отменить») столбца не было даже при включённой галочке. Не запрашиваем его, когда
        // галочка снята, — по той же причине, что и в основном списке: незачем тянуть из базы
        // то, чего никто не увидит.
        var workTimeCol = ShowWorkTime ? ", " + AL.Data.Labor.ColumnsSql("o") : string.Empty;   // Труд, Пв, Ов (14.10.2026)

        // Операции блока — целочисленные ID из базы, подставляются литералами (как и в
        // «Текущих операциях»): в ACE список «?» внутри подзапроса ненадёжен.
        var opList = string.Join(",", _operationIds);

        var sql =
            // Значковые «Составной»/«Сложный»/«Плановый» — сразу после ID (порядок столбцов = порядок в SELECT).
            // Составность и вещественность — по эталону названия (к «да/нет» приводит AddFutureStatus).
            $"SELECT o.[ID], {AL.Data.ObjectTraits.CompositeSql("so")} AS [Составной], " +
            $"{AL.Data.ObjectTraits.ComplexSql("so")} AS [Сложный], o.[Плановый], " +
            // Резерв — служебным столбцом, как в списках объектов (решение пользователя,
            // 12.09.2026): по нему рисуется значок «Рз» на обеих вкладках детализации.
            $"o.[{AL.Data.ObjectReserve.Column}] AS [{AL.Data.ObjectReserve.RowKeyColumn}], " +
            $"o.[Дата создания], {selectCols}, " +
            // Служебный ID контрагента — как в основном списке: без него КАЖДОЕ обязательство
            // в расшифровке (а там их большинство — половины плановых пар) рисовалось бы
            // значком «не обязательство». ИМЯ контрагента — крайним столбцом: в детализации
            // операции обмена без него не видно, чьи это объекты (замечено пользователем).
            // ВСЕ ИЗМЕРИТЕЛИ (этап 6 «новых измерителей», 02.10.2026): прежде только К, М, Н – у
            // объёмного объекта не было ни величины, ни верного значка «Фт».
            $"{AL.Data.Measures.ColumnsSql("o")}{workTimeCol}, " +
            $"o.[Контрагент] AS [{CounterpartyIdColumn}], cp.[Имя] AS [Контрагент] " +
            $"FROM ([{TblObjects}] AS o INNER JOIN [{CatalogObjects}] AS so ON o.[Объект] = so.[ID]) " +
            $"LEFT JOIN [Справочник субъектов] AS cp ON o.[Контрагент] = cp.[ID] " +
            // Отбор по субъекту обязателен: в обмене одна фаза содержит объекты обеих
            // сторон, и без него в расход попадали бы ещё и объекты контрагента.
            // Для остальных операций объекты и так принадлежат одному субъекту.
            $"WHERE {subjectFilter}o.[ID] IN (" +
            $"SELECT gr.[Объект] FROM [{TblRecords}] AS gr INNER JOIN [{TblPhase}] AS ph ON gr.[Фаза] = ph.[ID] " +
            $"WHERE ph.[Операция] IN ({opList}) AND ph.[Расход] = ?) " +
            $"ORDER BY o.[ID] DESC";

        var dt = Repo.Query(sql, new object?[] { _isExpense });


        // Страховка: если по текущему субъекту в этой фазе ничего не нашлось, показываем
        // фазу целиком — пустая детализация хуже, чем детализация с лишними строками.
        //
        // ⚠️ КРОМЕ ПЕРЕДАЧИ-ПОЛУЧЕНИЯ. Там пустая сторона — не неудача отбора, а суть дела:
        // отдавший ничего не получил, получивший ничего не отдал. Страховка подставляла туда
        // объект второй стороны, и «Было» со «Стало» выходили одинаковыми (замечено
        // пользователем).
        if (!_emptySideIsTruth && subjectFilter.Length > 0 && (dt is null || dt.Rows.Count == 0))
        {
            var all = sql.Replace(subjectFilter, string.Empty);
            dt = Repo.Query(all, new object?[] { _isExpense });
        }

        dt = InRowOrder(dt, opList);
        _laborRoles = LaborRoles();

        AddFutureStatus(dt);
        AddReserveStatus(dt);
        AddObjectTypeStatus(dt, CurrencyObjectNames);
        ApplyCurrencyTypeFilter(dt);
        RefreshSubjectLinkFilter();
        AddSubjectLinkColumns(dt, linkCols, catalogCols);
        MarkSubjectProperties(dt, catalogCols);   // у объекта-субъекта свойств нет – крестик (09.10.2026)
        // О, Д, П без величин в детализации при снятом показе – не выводятся (см. MeasureDisplay).
        AL.Services.MeasureDisplay.MarkHiddenColumns(dt);
        AL.Data.ServiceColumn.Mark(dt, AL.Data.WorkTimeRule.Column);   // Труд – расчётный, не выводится (16.10.2026)
        PrepareNumberUnits(dt); // «Число + Ед.» – как во всех списках объектов
        return dt;
    }

    private Dictionary<int, bool> _laborRoles = new();

    public override bool? LaborRoleOf(int objectId) => _laborRoles.TryGetValue(objectId, out var tool) ? tool : null;

    /// <summary>
    /// ОРУДИЯ И ПРЕДМЕТЫ «НАЧИСЛИТЬ ТРУД» (34) – РАЗНЫМИ ЦВЕТАМИ, как в окне «Выполнить работу» (решение пользователя, 19.10.2026):
    /// строки «Было» и «Стало» сопоставлены порядком записей фазы; у орудия выросло Ов, у предмета – Пв. Роль – обоим объектам пары.
    /// </summary>
    private Dictionary<int, bool> LaborRoles()
    {
        var roles = new Dictionary<int, bool>();
        if (_operationIds.Length != 1)
        {
            return roles;
        }

        var rows = Repo.Query(
            $"SELECT ph.[Расход], gr.[Объект], o.[{AL.Data.Labor.ConsumedColumn}], o.[{AL.Data.Labor.SpentColumn}] " +
            $"FROM (([Операции] AS op INNER JOIN [{TblPhase}] AS ph ON ph.[Операция] = op.[ID]) " +
            $"INNER JOIN [{TblRecords}] AS gr ON gr.[Фаза] = ph.[ID]) INNER JOIN [{TblObjects}] AS o ON gr.[Объект] = o.[ID] " +
            $"WHERE op.[ID] = {_operationIds[0]} AND op.[Номер операции] = {AL.Data.OperationLabor.Operation} ORDER BY gr.[ID]",
            Array.Empty<object?>());
        if (rows is null)
        {
            return roles;
        }

        static double Num(object v) => v is null or DBNull ? 0d : Convert.ToDouble(v);
        var before = new List<(int Id, double Consumed, double Spent)>();
        var after = new List<(int Id, double Consumed, double Spent)>();
        foreach (DataRow r in rows.Rows)
        {
            (r[0] is not DBNull && Convert.ToBoolean(r[0]) ? before : after).Add((Convert.ToInt32(r[1]), Num(r[2]), Num(r[3])));
        }

        for (var i = 0; i < Math.Min(before.Count, after.Count); i++)
        {
            bool? tool = after[i].Spent - before[i].Spent > 0.00005d ? true
                : after[i].Consumed - before[i].Consumed > 0.00005d ? false : null;
            if (tool is { } t)
            {
                roles[before[i].Id] = t;
                roles[after[i].Id] = t;
            }
        }

        return roles;
    }

    /// <summary>
    /// ОБЪЕКТ В «СТАЛО» – НА ТОЙ ЖЕ СТРОКЕ, ЧТО В «БЫЛО» (решение пользователя, 16.10.2026): у построчных операций («Изменить»,
    /// «Рабочее время», «Начислить труд» – OperationLabor.IsRowWise) строки идут порядком записей фазы («Группы»), по которому
    /// и сопоставлены «было – стало». Прежний порядок по убыванию ключа их переставлял: преемники заводятся порядком строк, а
    /// исходные объекты – старше и в любом порядке.
    /// </summary>
    private DataTable? InRowOrder(DataTable? dt, string opList)
    {
        if (dt is null || dt.Rows.Count < 2 || _operationIds.Length != 1)
        {
            return dt;
        }

        var number = Repo.Query($"SELECT [Номер операции] FROM [Операции] WHERE [ID] = {_operationIds[0]}", Array.Empty<object?>());
        if (number is not { Rows.Count: 1 } || number.Rows[0][0] is DBNull
            || !AL.Data.OperationLabor.IsRowWise(Convert.ToInt32(number.Rows[0][0])))
        {
            return dt;
        }

        var order = Repo.Query(
            $"SELECT gr.[Объект] FROM [{TblRecords}] AS gr INNER JOIN [{TblPhase}] AS ph ON gr.[Фаза] = ph.[ID] " +
            $"WHERE ph.[Операция] IN ({opList}) AND ph.[Расход] = ? ORDER BY gr.[ID]", new object?[] { _isExpense });
        if (order is null)
        {
            return dt;
        }

        var rank = new Dictionary<int, int>();
        foreach (DataRow r in order.Rows)
        {
            rank.TryAdd(Convert.ToInt32(r[0]), rank.Count);
        }

        var sorted = dt.Clone();
        foreach (var row in dt.Rows.Cast<DataRow>()
                     .OrderBy(r => rank.TryGetValue(Convert.ToInt32(r["ID"]), out var k) ? k : int.MaxValue))
        {
            sorted.ImportRow(row);
        }

        sorted.AcceptChanges();
        return sorted;
    }
}
