using System;
using System.Collections.Generic;
using System.Data;
using AL.Data;
using AL.Services;

namespace AL.ViewModels;

/// <summary>
/// «Отчёты → Вещественный состав», первый экран: список объектов, из которого выбирается
/// один — двойным щелчком, Enter или кнопкой.
///
/// Показываются только **сложные элементарные** объекты. У простого объекта
/// вещественность однородная — он сам себе состав; у составного разбирается вложенность,
/// а не вещественность.
/// </summary>
public sealed class MaterialObjectsViewModel : CurrentObjectsViewModel
{
    private readonly IShellHost _shell;

    public MaterialObjectsViewModel(IReferenceRepository repo, IAppState appState, IDialogService dialog,
        IShellHost shell)
        : base(repo, appState, dialog, shell)
    {
        _shell = shell;
    }

    public override string Title => "Вещественный состав";

    /// <summary>Экран принимает перетаскивание: он умеет работать с выбранными объектами.</summary>
    public override bool AcceptsDroppedObjects => true;

    /// <summary>Смотровой отчёт по объекту — открывается и по ВЫБЫВШЕМУ (из «Все объекты»).</summary>
    public override bool OpensObjectViewer => true;

    /// <summary>
    /// ОТРИЦАТЕЛЬНЫЙ ПЛАНОВЫЙ ОБЪЕКТ СМОТРЕТЬ МОЖНО — см. ComplectObjectsViewModel: отчёт не
    /// операция, и отказ про «Удалить/Изменить/Актуализировать» тут ни при чём.
    /// </summary>
    protected override bool AllowsNegativeObjects => true;

    /// <summary>Подсказка при перетаскивании неподходящего объекта — про отчёт, а не про операцию.</summary>
    protected override string? SuitabilityHint(MergeObjectInfo info)
        => "У простого объекта вещественного состава нет: выберите сложный объект.";

    public override string HeaderText => Step(1, "Выбрать из справочника");

    /// <summary>Объект берётся один — двойным щелчком, Enter или кнопкой.</summary>
    public override bool PickSingle => true;

    public override string MergeActionText => "Выбрать";

    public override string MergeActionTooltip => "Показать вещественный состав выбранного объекта";

    /// <summary>
    /// СЛОЖНЫЕ — И ЭЛЕМЕНТАРНЫЕ, И СОСТАВНЫЕ. Прежде составные исключались с обоснованием, что
    /// у составного объекта «Сложный» означает лишь «внутри есть хотя бы один сложный». После
    /// правила «составной объект всегда считается сложным» это обоснование отпало: вещества у
    /// составного объекта есть — те, из которых состоят его части, и репозиторий их считает
    /// (составной раскрывается через расход своей операции соединения). Выходило несогласие:
    /// «Разложить» вещества составного объекта показывало и раскладывало, а отчёт
    /// «Вещественный состав» тот же объект в список не брал.
    /// </summary>
    protected override bool? LockedComplex => true;

    /// <summary>Составной или элементарный — всё равно: отбор «Сч» остаётся свободным.</summary>
    protected override bool? LockedComposite => null;

    /// <summary>Отбор тот же, что в FutureFilter: вещественность есть у сложного объекта.</summary>
    public override bool Accepts(bool composite, bool complex, bool planned) => complex;

    /// <summary>Экран выбора: фильтр всегда от текущего времени.</summary>
    protected override bool RememberFilter => false;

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

        var id = Convert.ToInt32(row["ID"]);
        var name = row.Row.Table.Columns.Contains("Название") && row["Название"] is not (null or DBNull)
            ? row["Название"].ToString() ?? string.Empty
            : string.Empty;

        var report = new MaterialCompositionViewModel(Repo, AppState, Dialog, _shell, id, name);
        if (!report.Load())
        {
            return false;
        }

        // blocksMenu: false — окно НЕ блокирует левое меню. Во-первых, это смотровое
        // окно, а не ввод: уход по меню его просто закрывает. Во-вторых, из его дерева
        // можно перетащить объект на пункт меню — а на заблокированное меню не бросить.
        _shell.ShowModal(report, blocksMenu: false);

        // Отчёт: перечитывать список после просмотра незачем.
        return false;
    }
}
