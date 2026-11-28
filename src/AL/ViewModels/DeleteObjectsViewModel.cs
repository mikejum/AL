using System.Data;
using AL.Data;
using AL.Services;

namespace AL.ViewModels;

/// <summary>
/// «Операции → Удалить»: список текущих объектов (включая плановые — их тоже можно
/// удалять, в общем порядке) с множественным выбором и кнопкой «Удалить» (не менее
/// одного объекта). По кнопке открывается окно удаления.
/// </summary>
public sealed class DeleteObjectsViewModel : CurrentObjectsViewModel
{
    private readonly IShellHost _shell;

    public DeleteObjectsViewModel(IReferenceRepository repo, IAppState appState, IDialogService dialog,
        IShellHost shell)
        : base(repo, appState, dialog, shell)
    {
        _shell = shell;
    }

    public override string Title => "13. Удалить";

    // ПОДПИСЬ В МЕНЮ (решение пользователя, 03.10.2026): заголовок окна, ключи настроек и тема
    // Помощи – прежние (Title).
    public override string MenuTitle => "14. Удалить (Пл.–)";

    /// <summary>
    /// Крайний правый столбец «Контрагент» — тот, перед кем обязательство (или от кого объект
    /// получен). Виден и у фактических объектов: контрагент остаётся у объекта и после
    /// исполнения обещания.
    /// </summary>
    protected override bool ShowCounterparty => true;

    public override string HeaderText => Step(1, "Выбрать текущие объекты");

    /// <summary>
    /// При каждом открытии восстанавливаем умолчание, чтобы случайный старый отбор не скрывал объекты.
    /// </summary>
    protected override bool RememberFilter => false;

    /// <summary>Удаление и отмена плана доступны до его срока, в том числе для будущих обязательств.</summary>
    protected override DateTime DefaultFilterMoment => AppClock.FarFuture;

    public override bool IsMergeable => true;

    /// <summary>Удаление отрицательного планового объекта — отмена плана; разрешено.</summary>
    protected override bool AllowsNegativeObjects => true;

    /// <summary>Ctrl+«Удалить» открывает пустое окно ручного ввода (см. RunSelectionAction без выбора).</summary>
    public override bool SupportsManualEntry => true;

    /// <summary>«Ctrl+» перед «Выбрать для удаления» (решение пользователя, 03.10.2026).</summary>
    public override bool ShowsCtrlHint => true;


    public override string MergeActionText => "Выбрать для удаления";

    public override string MergeActionTooltip => "Удалить выбранные объекты из базы (Ctrl – вписать объект вручную)";

    /// <summary>План с фактом в одном выборе – кнопка притушена, в правом меню действия нет (11.10.2026).</summary>
    protected override bool SamePlannedKindOnly => true;

    /// <summary>
    /// Открыть окно удаления для выбранных строк (не менее одного объекта).
    /// Возвращает true, если удаление выполнено (окно выбора нужно очистить).
    /// </summary>
    public override bool RunSelectionAction(IReadOnlyList<DataRowView> rows)
    {
        // Ничего не выбрано → ручной ввод: пользователь впишет объект и число сам. Так можно
        // запланировать выбытие ещё не существующего объекта (будущей датой) — отрицательный
        // плановый объект, который затем актуализируют.
        if (rows is null || rows.Count < 1)
        {
            // Окно строится в области чтения – одним соединением (18.10.2026; прежде 17 соединений, 222 → 52 мс).
            ManualDepartureViewModel manual;
            using (Repo.ReadMemo())
            {
                manual = new ManualDepartureViewModel(Repo, AppState, Dialog, _shell);
            }

            var done = _shell.ShowModal(manual);
            if (done == true)
            {
                ReloadIfShown();
                return true;
            }

            return false;
        }

        if (!EnsureSamePlannedKind(rows))
        {
            return false;
        }

        var ids = new List<int>();
        foreach (var row in rows)
        {
            if (!row.Row.Table.Columns.Contains("ID"))
            {
                continue;
            }

            var v = row["ID"];
            if (v is null or DBNull)
            {
                continue;
            }

            ids.Add(Convert.ToInt32(v));
        }

        if (ids.Count < 1)
        {
            Dialog.ShowMessage("Поместите в нижнюю таблицу или выделите хотя бы один объект.");
            return false;
        }

        // Если выбран плановый объект, который уже выбыл, удаляем то, что из него
        // получилось: иначе план пришлось бы удалять по цепочке вручную. Для объектов
        // в наличии (в том числе всех фактических) список не меняется.
        var targets = ResolveSurvivingTargets(ids);
        if (targets is null)
        {
            return false;
        }

        // Область чтения (07.10.2026): окно при открытии спрашивает одни и те же поля и названия – раз.
        DeleteOperationViewModel editor;
        using (Repo.ReadMemo())
        {
            editor = new DeleteOperationViewModel(Repo, AppState, Dialog, _shell, targets);
            if (!editor.Load())
            {
                return false;
            }
        }

        // ОБЯЗАТЕЛЬСТВО — ПРЕДУПРЕЖДАЕМ СРАЗУ, на входе во второе окно, а не перед записью:
        // незачем вести пользователя через заполнение формы, чтобы отказать в конце.
        // Взаимосвязанно у обеих сторон регистрируются только СОЗДАНИЕ обязательства и его
        // АКТУАЛИЗАЦИЯ; всё остальное правится в одной базе.
        if (editor.HasObligation && !Dialog.Confirm(
                "Вы пытаетесь удалить обязательство. Делать это не рекомендуется. "
                + "Все изменения производятся только в вашей базе – соответствие с базой "
                + "контрагента будет утеряно. Продолжить?"))
        {
            return false;
        }

        var ok = _shell.ShowModal(editor);
        if (ok == true)
        {
            Load();
            return true;
        }

        return false;
    }
}
