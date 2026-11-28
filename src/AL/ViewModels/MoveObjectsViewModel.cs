using System.Data;
using AL.Data;
using AL.Services;

namespace AL.ViewModels;

/// <summary>
/// «18. ПЕРЕМЕСТИТЬ», ПЕРВОЕ ОКНО (задание пользователя, 11.10.2026; см. ObjectStorage): список объектов с множественным выбором;
/// нижнюю таблицу можно собрать с разных ярлыков мест. Кнопка открывает второе окно – окно «Изменить» в режиме перемещения
/// (ModifyOperationViewModel, move; решение пользователя: по образцу «Изменить»): часть в «Было», новое место в «Станет»,
/// «Работа выполнена». Без окна объекты перемещаются перетаскиванием на ярлык места.
/// Абстрактные и субъектные объекты места не имеют смысла – не перемещаются (в базе отказ – действие 22 вне их перечня).
/// </summary>
public sealed class MoveObjectsViewModel : CurrentObjectsViewModel
{
    private readonly IShellHost _shell;

    public MoveObjectsViewModel(IReferenceRepository repo, IAppState appState, IDialogService dialog, IShellHost shell)
        : base(repo, appState, dialog, shell)
    {
        _shell = shell;
    }

    /// <summary>Ключ настроек и тема Помощи.</summary>
    public override string Title => "18. Переместить";

    public override string MenuTitle => "18. Переместить";

    public override string HeaderText => Step(1, "Выбрать объекты для перемещения");

    protected override bool RememberFilter => false;

    public override bool IsMergeable => true;

    protected override bool AllowsAbstract => false;

    // ОБЪЕКТ-СУБЪЕКТ ПЕРЕМЕЩАЕТСЯ (решение пользователя, 13.10.2026): человек меняет место хранения, прочее у него прежнее
    // (база – GuardSubjectOfBlock, «Изменить» – только место).
    protected override bool AllowsSubjective => true;

    /// <summary>Перемещение объекта – тот же объект в другом месте: резерв переходит, спрашивать незачем.</summary>
    protected override bool SkipReserveWarning => true;

    protected override bool SamePlannedKindOnly => true;

    public override string MergeActionText => "Выбрать для перемещения";

    public override string MergeActionTooltip => "Переместить выбранные объекты в другое место хранения";

    public override bool RunSelectionAction(IReadOnlyList<DataRowView> rows)
    {
        if (rows is null || rows.Count < 1)
        {
            Dialog.ShowMessage("Поместите в нижнюю таблицу или выделите хотя бы один объект.");
            return false;
        }

        if (!EnsureSamePlannedKind(rows))
        {
            return false;
        }

        var ids = new List<int>();
        foreach (var row in rows)
        {
            if (row.Row.Table.Columns.Contains("ID") && row["ID"] is not (null or DBNull))
            {
                ids.Add(Convert.ToInt32(row["ID"]));
            }
        }

        if (ids.Count < 1)
        {
            Dialog.ShowMessage("Поместите в нижнюю таблицу или выделите хотя бы один объект.");
            return false;
        }

        ModifyOperationViewModel editor;
        using (Repo.ReadMemo())
        {
            editor = new ModifyOperationViewModel(Repo, AppState, Dialog, _shell, ids, move: true);
            if (!editor.Load())
            {
                return false;
            }
        }

        if (_shell.ShowModal(editor) == true)
        {
            Load();
            return true;
        }

        return false;
    }
}
