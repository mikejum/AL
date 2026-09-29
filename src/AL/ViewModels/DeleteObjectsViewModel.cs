using System;
using System.Collections.Generic;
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

    /// <summary>
    /// Крайний правый столбец «Контрагент» — тот, перед кем обязательство (или от кого объект
    /// получен). Виден и у фактических объектов: контрагент остаётся у объекта и после
    /// исполнения обещания.
    /// </summary>
    protected override bool ShowCounterparty => true;

    /// <summary>Экран принимает перетаскивание: он умеет работать с выбранными объектами.</summary>
    public override bool AcceptsDroppedObjects => true;

    public override string HeaderText => Step(1, "Выбрать текущие объекты");

    /// <summary>
    /// Экран операции: фильтр всегда от текущего времени. Иначе только что добавленный
    /// объект не попадает в прежнее окно и выглядит пропавшим.
    /// </summary>
    protected override bool RememberFilter => false;

    public override bool IsMergeable => true;

    /// <summary>Удаление отрицательного планового объекта — отмена плана; разрешено.</summary>
    protected override bool AllowsNegativeObjects => true;

    /// <summary>Ctrl+«Удалить» открывает пустое окно ручного ввода (см. RunSelectionAction без выбора).</summary>
    public override bool SupportsManualEntry => true;


    public override string MergeActionText => "Выбрать для удаления";

    public override string MergeActionTooltip => "Удалить выбранные объекты из базы (Ctrl – вписать объект вручную)";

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
            var manual = new ManualDepartureViewModel(Repo, AppState, Dialog, _shell);
            var done = _shell.ShowModal(manual);
            if (done == true)
            {
                Load();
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

        var editor = new DeleteOperationViewModel(Repo, AppState, Dialog, _shell, targets);
        if (!editor.Load())
        {
            return false;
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
