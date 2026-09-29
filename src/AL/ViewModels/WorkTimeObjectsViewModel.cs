using System;
using System.Collections.Generic;
using System.Data;
using AL.Data;
using AL.Services;

namespace AL.ViewModels;

/// <summary>
/// «Операции → 15. Рабочее время»: список текущих объектов с множественным выбором. По
/// кнопке открывается окно, где вложенный в объект труд УВЕЛИЧИВАЮТ (или уменьшают).
///
/// ЗАЧЕМ ОТДЕЛЬНАЯ ОПЕРАЦИЯ, а не поле в «Изменить». Труд вкладывают ПОСЛЕ того, как вещь
/// уже сделана и записана: поработал день над столом — стол тот же, а труда в нём стало
/// больше. «Изменить» для этого не годится: она правит свойства вещи (название, величину),
/// и заводить её ради одного числа значило бы каждый раз объявлять вещь изменённой.
///
/// ОТБОР — КРОМЕ ДЕНЕЖНЫХ И КРОМЕ ОБЯЗАТЕЛЬСТВ. Деньги не делают руками: труд в номинал
/// купюры не вкладывают. Обязательство же передаётся в том виде, в котором обещано, — а
/// операция создаёт объект заново, и обещанное перестало бы совпадать с обещанием.
/// </summary>
public sealed class WorkTimeObjectsViewModel : CurrentObjectsViewModel
{
    private readonly IShellHost _shell;

    public WorkTimeObjectsViewModel(IReferenceRepository repo, IAppState appState, IDialogService dialog,
        IShellHost shell)
        : base(repo, appState, dialog, shell)
    {
        _shell = shell;
    }

    public override string Title => "14. Рабочее время";

    public override string MenuTitle => "14. Рабочее время";

    /// <summary>Экран принимает перетаскивание: он умеет работать с выбранными объектами.</summary>
    public override bool AcceptsDroppedObjects => true;

    public override string HeaderText => Step(1, "Выбрать текущие объекты");

    /// <summary>Денежные объекты труда не несут (см. пояснение к классу).</summary>
    protected override bool AllowsMoney => false;

    /// <summary>ТОЛЬКО НЕ ОБЯЗАТЕЛЬСТВА — отбор навязан и виден на панели.</summary>
    protected override int? LockedPlanned => PlannedNotObligation;

    /// <summary>
    /// ТОЛЬКО НЕ ОТРИЦАТЕЛЬНЫЕ (решение пользователя, 16.09.2026, по тесту № 40): труд
    /// вкладывают в вещь, а не в плановое выбытие. «≥ 0», а не «> 0»: весовой объект хранится
    /// с количеством 0, и труд в нём есть.
    /// </summary>
    protected override string? LockedQuantity => ">=0";

    /// <summary>
    /// Экран операции: фильтр всегда от текущего времени. Иначе только что добавленный
    /// объект не попадает в прежнее окно и выглядит пропавшим.
    /// </summary>
    protected override bool RememberFilter => false;

    public override bool IsMergeable => true;

    public override string MergeActionText => "Выбрать объект";

    public override string MergeActionTooltip => "Записать рабочее время, вложенное в выбранные объекты";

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

        var editor = new WorkTimeOperationViewModel(Repo, AppState, Dialog, _shell, ids);
        if (!editor.Load())
        {
            return false;
        }

        if (_shell.ShowModal(editor) == true)
        {
            Load();
            return true;
        }

        return false;
    }
}
