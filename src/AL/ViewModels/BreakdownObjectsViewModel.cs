using System;
using System.Data;
using System.Linq;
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

    private readonly int[] _operationIds;

    private readonly bool _isExpense;

    /// <summary>
    /// ПУСТАЯ СТОРОНА — ЭТО ПРАВДА, А НЕ НЕУДАЧА ОТБОРА. У передачи-получения одна сторона у
    /// участника всегда пуста: отдал – значит, «Стало» у него ничего; получил – значит, пусто
    /// «Было». Показывать там объекты второй стороны нельзя (см. страховку в BuildData).
    /// </summary>
    private readonly bool _emptySideIsTruth;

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

    /// <summary>В «Детализации» фильтр по дате не нужен.</summary>
    public override bool ShowDateFilter => false;

    /// <summary>В «Детализации» поиск — на уровне ярлыка, поэтому в браузере скрыт.</summary>
    public override bool ShowSearch => false;

    /// <summary>Ширина здесь мала: столбцы по содержимому, с горизонтальной прокруткой.</summary>
    public override bool StretchTextColumn => false;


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
                        && !AL.Data.PriceCatalog.IsService(c)
                        && !hiddenCols.Contains(c))
            .ToList();

        var selectCols = string.Join(", ", catalogCols.Select(c => $"so.[{c}]"));

        // СТОЛБЕЦ «Рв» — КАК В ОСТАЛЬНЫХ СПИСКАХ ОБЪЕКТОВ. Запрос здесь свой, и про рабочее
        // время он не знал: в детализации (в том числе во вторых окнах «Исправить» и
        // «Отменить») столбца не было даже при включённой галочке. Не запрашиваем его, когда
        // галочка снята, — по той же причине, что и в основном списке: незачем тянуть из базы
        // то, чего никто не увидит.
        var workTimeCol = ShowWorkTime ? $", o.[{AL.Data.WorkTimeRule.Column}]" : string.Empty;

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
            $"o.[Количество], o.[Масса], o.[Сумма]{workTimeCol}, " +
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

        AddFutureStatus(dt);
        AddReserveStatus(dt);
        AddObjectTypeStatus(dt, CurrencyObjectNames);
        ApplyCurrencyTypeFilter(dt);
        return dt;
    }
}
