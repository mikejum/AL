using System;
using System.Collections.Generic;
using System.Data;
using AL.Data;
using AL.Services;

namespace AL.ViewModels;

/// <summary>
/// «Операции → Изменить»: список текущих объектов с множественным выбором (один или
/// несколько). По кнопке открывается окно изменения числовых полей.
/// </summary>
public sealed class ModifyObjectsViewModel : CurrentObjectsViewModel
{
    private readonly IShellHost _shell;

    public ModifyObjectsViewModel(IReferenceRepository repo, IAppState appState, IDialogService dialog,
        IShellHost shell)
        : base(repo, appState, dialog, shell)
    {
        _shell = shell;
    }

    public override string Title => "8. Изменить";

    /// <summary>
    /// Крайний правый столбец «Контрагент» — тот, перед кем обязательство (или от кого объект
    /// получен). Виден и у фактических объектов: контрагент остаётся у объекта и после
    /// исполнения обещания.
    /// </summary>
    protected override bool ShowCounterparty => true;

    /// <summary>Экран принимает перетаскивание: он умеет работать с выбранными объектами.</summary>
    public override bool AcceptsDroppedObjects => true;

    public override string HeaderText => Step(1, "Выбрать текущие объекты");

    // Изменять можно и плановые, и фактические объекты — операция отбор не навязывает.
    // Смешивать их в одной операции нельзя, это проверяется при выборе.

    /// <summary>
    /// Экран операции: фильтр всегда от текущего времени. Иначе только что добавленный
    /// объект не попадает в прежнее окно и выглядит пропавшим.
    /// </summary>
    protected override bool RememberFilter => false;

    /// <summary>
    /// Момент отбора по умолчанию – 3000 год (решение пользователя, 22.09.2026): «Изменить»
    /// работает и с плановыми объектами, а при отборе «сейчас» их в списке нет.
    /// </summary>
    protected override System.DateTime DefaultFilterMoment => AL.Services.AppClock.FarFuture;

    public override bool IsMergeable => true;

    /// <summary>Изменить отрицательный плановый объект (название/срок выбытия) — разрешено.</summary>
    protected override bool AllowsNegativeObjects => true;

    /// <summary>
    /// ПРО РЕЗЕРВ ЗДЕСЬ НЕ СПРАШИВАЕМ (решение пользователя, 12.09.2026, п. 13 ТЗ): в «Изменить»
    /// резерв как раз и снимают, а вопрос задаётся во втором окне — при выполнении и только
    /// если «Рз» оставлен как был.
    /// </summary>
    protected override bool SkipReserveWarning => true;


    public override string MergeActionText => "Выбрать для изменения";

    public override string MergeActionTooltip => "Изменить числовые поля выбранных объектов";

    public override bool RunSelectionAction(IReadOnlyList<DataRowView> rows)
    {
        if (!EnsureSamePlannedKind(rows))
        {
            return false;
        }

        var ids = new List<int>();
        if (rows is not null)
        {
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
        }

        if (ids.Count < 1)
        {
            Dialog.ShowMessage("Поместите в нижнюю таблицу или выделите хотя бы один объект.");
            return false;
        }

        var editor = new ModifyOperationViewModel(Repo, AppState, Dialog, _shell, ids);
        if (!editor.Load())
        {
            return false;
        }

        // ОБЯЗАТЕЛЬСТВО — ПРЕДУПРЕЖДАЕМ СРАЗУ, на входе во второе окно, а не перед записью:
        // незачем вести пользователя через заполнение формы, чтобы отказать в конце.
        // Взаимосвязанно у обеих сторон регистрируются только СОЗДАНИЕ обязательства и его
        // АКТУАЛИЗАЦИЯ; всё остальное правится в одной базе.
        if (editor.HasObligation && !Dialog.Confirm(
                "Вы пытаетесь изменить обязательство. Делать это не рекомендуется. "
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
