using System;
using System.Collections.Generic;
using System.Data;
using AL.Data;
using AL.Services;

namespace AL.ViewModels;

/// <summary>
/// «Отчёты → Вложенность», первый экран: список объектов, из которого выбирается
/// один — двойным щелчком, Enter или кнопкой. Показываются только **составные**
/// объекты: у элементарного разбирать нечего.
/// </summary>
public sealed class ComplectObjectsViewModel : CurrentObjectsViewModel
{
    private readonly IShellHost _shell;

    public ComplectObjectsViewModel(IReferenceRepository repo, IAppState appState, IDialogService dialog,
        IShellHost shell)
        : base(repo, appState, dialog, shell)
    {
        _shell = shell;
    }

    public override string Title => "Составные части";

    /// <summary>Экран принимает перетаскивание: он умеет работать с выбранными объектами.</summary>
    public override bool AcceptsDroppedObjects => true;

    /// <summary>Смотровой отчёт по объекту — открывается и по ВЫБЫВШЕМУ (из «Все объекты»).</summary>
    public override bool OpensObjectViewer => true;

    /// <summary>
    /// ОТРИЦАТЕЛЬНЫЙ ПЛАНОВЫЙ ОБЪЕКТ СМОТРЕТЬ МОЖНО. Прежде признак не переопределялся, и
    /// такой объект в списке ПОКАЗЫВАЛСЯ (отбора по знаку в запросе нет), а по Enter получал
    /// отказ «для отрицательного планового объекта доступны «Удалить», «Изменить» и
    /// «Актуализировать»» — про операции, которых он и не просил: это смотровой отчёт.
    /// </summary>
    protected override bool AllowsNegativeObjects => true;

    /// <summary>
    /// Подсказка при перетаскивании неподходящего объекта. Общая говорит «не подходит для этой
    /// операции», а здесь не операция и причина другая: у элементарного объекта частей нет.
    /// </summary>
    protected override string? SuitabilityHint(MergeObjectInfo info)
        => "У элементарного объекта составных частей нет: выберите составной объект.";

    // Денежные объекты (правила г/д): у них нет вложенности — в списке «Вложенности» не нужны.
    protected override bool AllowsMoney => false;

    public override string HeaderText => Step(1, "Выбрать из справочника");

    /// <summary>Объект берётся один — двойным щелчком, Enter или кнопкой.</summary>
    public override bool PickSingle => true;

    public override string MergeActionText => "Выбрать";

    public override string MergeActionTooltip => "Показать вложенность выбранного объекта";

    /// <summary>
    /// К обычному отбору добавляется условие «объект составной»: вложенность
    /// элементарного объекта пуста по определению.
    /// </summary>
    protected override bool? LockedComposite => true;


    /// <summary>Отбор тот же, что в FutureFilter: составные части есть только у составного объекта.</summary>
    public override bool Accepts(bool composite, bool complex, bool planned) => composite;
    /// <summary>
    /// Экран операции: фильтр всегда от текущего времени. Иначе только что добавленный
    /// объект не попадает в прежнее окно и выглядит пропавшим.
    /// </summary>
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

        var report = new ComplectViewModel(Repo, AppState, Dialog, _shell, id);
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
