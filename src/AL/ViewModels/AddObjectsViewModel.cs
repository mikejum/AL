using System.Data;
using AL.Data;
using AL.Services;

namespace AL.ViewModels;

/// <summary>
/// «ДОБАВИТЬ/ПЛАНИРОВАТЬ +» – ДЕЙСТВИЕ ОКНА «2. ВЫБРАТЬ ОБЪЕКТ» (решение пользователя, 09.10.2026; прежде – свой пункт
/// «1. Выбрать шаблон» со справочником названий). Образец – объект списка: в окно добавления переносится ТОЛЬКО ЕГО
/// НАЗВАНИЕ, число не берётся (решение пользователя). Ничего не выбрано или кнопка с Ctrl – пустое окно добавления.
/// Само окно добавления и запись – прежние (<see cref="AddOperationViewModel"/>, <see cref="AddOperationViewModel.OpenAddPanel"/>).
/// </summary>
public sealed class AddObjectsViewModel : CurrentObjectsViewModel
{
    public AddObjectsViewModel(AddOperationViewModel engine, IReferenceRepository repo, IAppState appState,
        IDialogService dialog, IShellHost shell)
        : base(repo, appState, dialog, shell)
    {
        Engine = engine;
    }

    /// <summary>Окно добавления и запись объектов (прежняя модель «Выбрать шаблон», в меню её больше нет).</summary>
    public AddOperationViewModel Engine { get; }

    // Title – ключ настроек и тема Помощи прежнего пункта «Добавить».
    public override string Title => "1. Добавить";

    public override string MenuTitle => "Добавить (Пл.+)";

    public override string HeaderText => "1. Объекты";

    protected override bool RememberFilter => false;

    public override bool IsMergeable => true;

    public override bool SupportsManualEntry => true;

    public override bool ShowsCtrlHint => true;

    /// <summary>Образец даёт только название – резерв его не затрагивается, спрашивать не о чем.</summary>
    protected override bool SkipReserveWarning => true;

    public override string MergeActionText => "Добавить";

    public override string MergeActionTooltip => "Добавить объекты по образцу (Ctrl – без образца)";

    /// <summary>Названия выбранных строк без повторов, в порядке выбора.</summary>
    public static IReadOnlyList<string> NamesOf(IEnumerable<DataRowView> rows)
    {
        var names = new List<string>();
        foreach (var row in rows)
        {
            if (row.Row.Table.Columns.Contains("Название") && row["Название"] is not (null or DBNull) and var v
                && v.ToString()!.Trim() is { Length: > 0 } name
                && !names.Contains(name, StringComparer.CurrentCultureIgnoreCase))
            {
                names.Add(name);
            }
        }

        return names;
    }

    public override bool RunSelectionAction(IReadOnlyList<DataRowView> rows)
    {
        if (!Engine.OpenAddPanel(NamesOf(rows ?? Array.Empty<DataRowView>())))
        {
            return false;
        }

        ReloadIfShown();
        return true;
    }
}
