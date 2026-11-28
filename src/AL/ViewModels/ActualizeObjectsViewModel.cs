using System.Data;
using AL.Data;
using AL.Services;

namespace AL.ViewModels;

/// <summary>
/// «Операции → Актуализировать»: список будущих объектов (как «Будущие объекты»), но
/// кнопка «Актуализировать» открывает окно правки свойств (ActualizeOperationView),
/// а не переводит объект в текущие напрямую.
/// </summary>
public sealed class ActualizeObjectsViewModel : CurrentObjectsViewModel
{
    private readonly IShellHost _shell;

    public ActualizeObjectsViewModel(IReferenceRepository repo, IAppState appState, IDialogService dialog,
        IShellHost shell)
        : base(repo, appState, dialog, shell)
    {
        _shell = shell;
    }

    public override string Title => "9. Актуализировать";

    /// <summary>Подпись в правом меню объектов и номер в списке «2. Выбрать объект» (07.10.2026); Title – ключ настроек.</summary>
    public override string MenuTitle => "8. Актуализировать";

    /// <summary>Заголовок правой панели.</summary>
    public override string HeaderText => Step(1, "Выбрать текущий объект");

    /// <summary>Всегда только плановые объекты — отбор показан и заблокирован на панели.</summary>
    // ВСЁ ПЛАНОВОЕ — и обязательства, и собственные замыслы: актуализируется любой план.
    protected override int? LockedPlanned => PlannedAny;

    /// <summary>Плановые объекты Передачи/Обмена — показываем крайний правый столбец «Контрагент».</summary>
    protected override bool ShowCounterparty => true;


    /// <summary>Отбор тот же, что в FutureFilter: актуализируют только плановый объект.</summary>
    public override bool Accepts(bool composite, bool complex, bool planned) => planned;

    /// <summary>Точная причина отказа: «Актуализировать» работает только с плановыми.</summary>
    protected override string? SuitabilityHint(MergeObjectInfo info)
        => info.Planned
            ? null
            : $"Объект «{info.Name}» – фактический; «Актуализировать» переводит в факт плановые (будущие) объекты.";
    /// <summary>
    /// Экран операции: фильтр всегда от текущего времени. Иначе только что добавленный
    /// объект не попадает в прежнее окно и выглядит пропавшим.
    /// </summary>
    protected override bool RememberFilter => false;

    /// <summary>
    /// По умолчанию фильтр стоит на 3000 год — чтобы показать все плановые объекты
    /// (их время операции всегда позже «сейчас»). Как в отчёте «Плановые объекты».
    ///
    /// Фильтр показывается и работает: сдвинув его в прошлое, пользователь видит
    /// объекты, существовавшие на тот момент, — в том числе плановые, которые уже
    /// выбыли (их изменили, обменяли, разрезали). Так до них и добираются, чтобы
    /// актуализировать то, что от них осталось.
    /// </summary>
    protected override System.DateTime DefaultFilterMoment => AL.Services.AppClock.FarFuture;

    /// <summary>Кнопка «Актуализировать» доступна.</summary>
    public override bool IsActualizable => true;

    /// <summary>
    /// ВЫДЕЛЕНИЕ МНОЖЕСТВЕННОЕ: актуализируют сколько угодно объектов одной операцией
    /// (решение пользователя). Окно актуализации листает их и правит каждый по-своему —
    /// ровно как «Изменить», и корзина в нём та же.
    ///
    /// Одиночным выделение было ровно потому, что окно брало только ПЕРВУЮ строку: выходило
    /// приглашение сделать то, чего окно не делает. Теперь берутся все выделенные
    /// (см. RunSelectionAction), и запрет больше не нужен.
    /// </summary>
    public override bool MultiSelect => true;

    /// <summary>Актуализировать плановое выбытие (отрицательный объект) — разрешено.</summary>
    protected override bool AllowsNegativeObjects => true;

    /// <summary>
    /// ПРО РЕЗЕРВ ЗДЕСЬ НЕ СПРАШИВАЕМ (решение пользователя, 12.09.2026, п. 15 ТЗ):
    /// актуализация исполняет тот самый план, ради которого вещь и отложена.
    /// </summary>
    protected override bool SkipReserveWarning => true;

    /// <summary>
    /// Открыть окно «Актуализировать объект» для выбранного объекта.
    ///
    /// Если выбран плановый объект, который уже выбыл (его изменили, обменяли, разрезали),
    /// актуализируются те его потомки, что уцелели и сами остались плановыми: иначе план
    /// пришлось бы актуализировать по цепочке вручную. Отбор по планированию важен: цепочка
    /// могла дойти до уже актуализированного потомка, и его нельзя актуализировать
    /// повторно. Для объекта в наличии список не меняется — он сам себе потомок.
    /// </summary>
    /// <summary>Строка — плановое удаление (отрицательный плановый объект)?</summary>
    private static bool IsNegativePlan(DataRowView? row)
    {
        if (row is null)
        {
            return false;
        }

        bool Neg(string col) => row.Row.Table.Columns.Contains(col)
            && row[col] is not (null or DBNull)
            && Convert.ToDecimal(row[col]) < 0m;

        // По всем измерителям (этап 6 «новых измерителей», 02.10.2026): прежде только К, М, Н.
        return Measures.All.Any(m => Neg(m.Column));
    }

    /// <summary>
    /// Отобрали объект(ы) для актуализации — кнопкой, клавишей Enter или перетаскиванием — и
    /// сразу открывается ВТОРОЕ окно (окно актуализации), как у прочих операций.
    ///
    /// Объектов может быть несколько: окно актуализации листает их и правит каждый по-своему,
    /// а записывает одной операцией. Отрицательный плановый объект (плановое выбытие) идёт
    /// своим путём — окно у него другое.
    /// </summary>
    public override bool RunSelectionAction(
        System.Collections.Generic.IReadOnlyList<DataRowView> rows)
    {
        if (rows is null || rows.Count < 1)
        {
            return false;
        }

        // Песочные часы — сразу, до чтения базы и построения окна актуализации: иначе они
        // появлялись бы только к концу подготовки (см. CurrentObjectsView.OnMerge).
        AL.Services.UiBusy.UntilRendered();

        // ПЛАНОВОЕ ВЫБЫТИЕ актуализируется ПООДИНОЧКЕ. Окно у него своё: списываемая часть
        // подбирается по фактическому тёзке отрицательного объекта, и общего окна на
        // несколько таких объектов нет. Смешивать их с обычным приходом тем более нельзя.
        var negative = 0;
        foreach (var r in rows)
        {
            if (IsNegativePlan(r))
            {
                negative++;
            }
        }

        if (negative > 0)
        {
            if (rows.Count > 1)
            {
                Dialog.ShowMessage("Плановое выбытие актуализируется по одному объекту: "
                    + "у него своё окно списания. Выберите один такой объект.");
                return false;
            }

            return ActualizeNegative(IdOf(rows[0]));
        }

        var ids = new System.Collections.Generic.List<int>();
        foreach (var r in rows)
        {
            if (IdOf(r) is { } id)
            {
                ids.Add(Convert.ToInt32(id));
            }
        }

        if (ids.Count == 0)
        {
            return false;
        }

        var targets = ResolveSurvivingTargets(ids);
        if (targets is null)
        {
            return false;
        }

        if (HasOwnCounterparty(targets))
        {
            return false;
        }

        // Область чтения (07.10.2026): окно при открытии спрашивает одни и те же поля и названия – раз.
        ActualizeOperationViewModel editor;
        using (Repo.ReadMemo())
        {
            editor = new ActualizeOperationViewModel(Repo, AppState, Dialog, _shell, targets);
            if (!editor.Load())
            {
                return false;
            }
        }

        if (_shell.ShowModal(editor) != true)
        {
            return false;
        }

        Load();
        return true;
    }

    /// <summary>
    /// РАСЧЁТЫ СО «СВОИМ» КОНТРАГЕНТОМ АКТУАЛИЗИРУЮТСЯ С ОТДАЮЩЕЙ СТОРОНЫ (решение пользователя,
    /// 22.09.2026): её отрицательный объект гасит и свою обязанность, и ожидание получателя одной
    /// операцией (парная актуализация, см. репозиторий). Положительный объект со «своим»
    /// контрагентом здесь не актуализируется — сообщение и отказ. Проверяются уже уцелевшие
    /// потомки: «Изменить» могло переуступить долг другому контрагенту.
    /// </summary>
    private bool HasOwnCounterparty(System.Collections.Generic.IReadOnlyList<int> ids)
    {
        System.Collections.Generic.IReadOnlyList<MergeObjectInfo> infos;
        try
        {
            infos = Repo.GetObjectsInfo(ids);
        }
        catch
        {
            return false; // прочитать не вышло — скажет само окно актуализации
        }

        foreach (var info in infos)
        {
            var positive = Measures.All.Any(m => info.Amounts.Value(m) > 0m); // по всем измерителям (этап 6, 02.10.2026)
            if (positive && info.CounterpartyId != 0 && Repo.IsOwnSubject(info.CounterpartyId))
            {
                Dialog.ShowMessage("При расчётах со «своими» контрагентами разрешено актуализировать "
                    + "только отрицательные объекты. Сделайте текущим «своего» контрагента и "
                    + "выполните действие оттуда.");
                return true;
            }
        }

        return false;
    }

    /// <summary>Номер объекта в строке списка (null, если столбца нет или он пуст).</summary>
    private static object? IdOf(DataRowView row)
        => row.Row.Table.Columns.Contains("ID") && row["ID"] is not (null or DBNull)
            ? row["ID"]
            : null;

    /// <summary>
    /// Актуализировать ПЛАНОВОЕ УДАЛЕНИЕ (отрицательный плановый объект): окно «Было/Станет»
    /// по образцу других операций — «Было» — плановое удаление и фактический тёзка (правится
    /// списываемая часть), «Станет» — остатки (пусто, если оба исчезают).
    /// </summary>
    private bool ActualizeNegative(object? idVal)
    {
        if (idVal is null)
        {
            return false;
        }

        var window = ActualizeDeleteViewModel.TryCreate(Repo, Dialog, _shell, idVal);
        if (window is null || _shell.ShowModal(window) != true)
        {
            return false;
        }

        Load();
        return true;
    }

    /// <summary>
    /// Базовая команда «Актуализировать». Кнопка и клавиши приходят сюда только при одиночном
    /// выделении: всё остальное идёт через RunSelectionAction — по всем выделенным строкам.
    /// </summary>
    protected override void PerformActualize(object idVal)
    {
        if (SelectedRow is { } row)
        {
            RunSelectionAction(new[] { row });
        }
    }
}
