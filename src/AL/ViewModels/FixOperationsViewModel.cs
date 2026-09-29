using System;
using AL.Data;
using AL.Services;

namespace AL.ViewModels;

/// <summary>
/// «Операции → Исправить», первый экран: тот же список операций, что и в «Текущих
/// операциях», но с кнопкой «Исправить». Операция выбирается одна — та, на которой
/// стоит курсор.
/// </summary>
public sealed class FixOperationsViewModel : CurrentOperationsViewModel
{
    private readonly IShellHost _shell;

    public FixOperationsViewModel(IReferenceRepository repo, IAppState appState, IDialogService dialog,
        IShellHost shell)
        : base(repo, appState, dialog, shell)
    {
        _shell = shell;
    }

    /// <summary>Окно ВЫБОРА операции: фильтр встаёт на «сейчас» — исправляют состоявшееся,
    /// а не всё подряд (у списка «Операции» момент уведён в будущее).</summary>
    protected override DateTime DefaultFilterMoment => AppClock.Now;

    public override string Title => "15. Исправить";

    /// <summary>Подпись только в левом меню (заголовок окна и прочее — по <see cref="Title"/>).</summary>
    public override string MenuTitle => "15. Исправить текст";

    /// <summary>Перетащенная операция идёт в собственное действие экрана, а не в детализацию.</summary>
    public override bool RunDroppedAction() => RunAction();

    /// <summary>Перетаскивание объекта (встать на операцию-создателя) — только в «Текущих
    /// операциях»; здесь у пункта своё действие по операции.</summary>
    public override bool LocatesDroppedObject => false;

    // Прежде операцию исправления (№16) исправлять было нельзя (боязнь запутать цепочку
    // «Актуальности»). По просьбе пользователя запрет снят: исправление op 16 идёт тем же
    // путём, что и правка любой другой операции (ResolveActual ведёт по цепочке версий).
    // Accepts не переопределяем — принимаем все операции (база => true).

    public override string HeaderText => Step(1, "Выбрать текущую операцию");

    /// <summary>Экран служит для выбора исправляемой операции — детализация здесь лишняя.</summary>
    public override bool ShowBreakdownButton => false;

    public override bool ShowActionButton => true;

    public override string ActionText => "Выбрать для исправления";

    /// <summary>Открыть окно исправления для выбранной операции.</summary>
    public override bool RunAction()
    {
        var row = SelectedRow;
        if (row is null)
        {
            Dialog.ShowMessage("Выберите операцию.");
            return false;
        }

        if (!row.Row.Table.Columns.Contains("ID") || row["ID"] is null or DBNull)
        {
            return false;
        }

        var operationId = Convert.ToInt32(row["ID"]);

        var editor = new CorrectOperationViewModel(Repo, AppState, Dialog, _shell, operationId);
        if (!editor.Load())
        {
            return false;
        }

        if (_shell.ShowModal(editor) != true)
        {
            return false;
        }

        // Момент отбора имеет точность до минуты, а исправление только что записано —
        // сдвигаем его на «сейчас», иначе новая операция не попадёт в список.
        ResetFilterMoment();
        return true;
    }
}
