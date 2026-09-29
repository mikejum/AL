using System.Collections.Generic;
using System.Data;
using AL.Data;
using AL.Services;

namespace AL.ViewModels;

/// <summary>
/// «Отчёты → История объекта», первый экран: обычный список объектов, из которого
/// выбирается **один** — двойным щелчком или Enter, без нижней таблицы выбора.
/// Дальше открывается окно с деревом происхождения объекта.
/// </summary>
public sealed class ObjectHistoryViewModel : CurrentObjectsViewModel
{
    private readonly IShellHost _shell;

    public ObjectHistoryViewModel(IReferenceRepository repo, IAppState appState, IDialogService dialog,
        IShellHost shell)
        : base(repo, appState, dialog, shell)
    {
        _shell = shell;
    }

    public override string Title => "История объекта";

    /// <summary>Экран принимает перетаскивание: он умеет работать с выбранными объектами.</summary>
    public override bool AcceptsDroppedObjects => true;

    /// <summary>Смотровой отчёт по объекту — открывается и по ВЫБЫВШЕМУ (из «Все объекты»).</summary>
    public override bool OpensObjectViewer => true;

    /// <summary>История отрицательного планового объекта тоже нужна — смотреть можно.</summary>
    protected override bool AllowsNegativeObjects => true;

    public override string HeaderText => Step(1, "Выбрать из справочника");

    /// <summary>Объект выбирается двойным щелчком или Enter; нижней таблицы нет.</summary>
    public override bool PickSingle => true;

    /// <summary>
    /// ИСТОРИЯ СТРОИТСЯ ПО ОДНОМУ ОБЪЕКТУ. Прежде ограничения не было, и брошенные на пункт
    /// три объекта давали историю первого попавшегося, а о двух других не говорилось ни слова.
    /// </summary>
    public override int MaxChosen => 1;

    public override string MergeActionText => "Выбрать";

    public override string MergeActionTooltip => "Показать историю выбранного объекта";

    public override bool RunSelectionAction(IReadOnlyList<DataRowView> rows)
    {
        if (rows.Count == 0)
        {
            return false;
        }

        var row = rows[0];
        if (!row.Row.Table.Columns.Contains("ID") || row["ID"] is null or DBNull)
        {
            return false;
        }

        var id = System.Convert.ToInt32(row["ID"]);
        var name = row.Row.Table.Columns.Contains("Название") && row["Название"] is not (null or DBNull)
            ? row["Название"].ToString() ?? string.Empty
            : string.Empty;

        var tree = new ObjectHistoryTreeViewModel(Repo, AppState, Dialog, _shell, id, name);
        if (!tree.Load())
        {
            // Не прочиталось — сообщение уже показано; пустое окно поверх него ни к чему.
            return false;
        }

        // blocksMenu: false — окно НЕ блокирует левое меню. Во-первых, это смотровое
        // окно, а не ввод: уход по меню его просто закрывает. Во-вторых, из его дерева
        // можно перетащить объект на пункт меню — а на заблокированное меню не бросить.
        _shell.ShowModal(tree, blocksMenu: false);

        // Отчёт: список после просмотра истории перечитывать незачем.
        return false;
    }
}
