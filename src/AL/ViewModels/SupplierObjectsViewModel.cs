using System;
using System.Collections.Generic;
using System.Data;
using AL.Data;
using AL.Services;

namespace AL.ViewModels;

/// <summary>
/// «Отчёты → Поставщики объекта», первый экран (решение пользователя, 10.09.2026): список
/// объектов, из которого выбирается один — двойным щелчком, Enter или кнопкой.
///
/// ОТБОР «КРОМЕ ДЕНЕЖНЫХ» навязан: у денег поставщика в том смысле, в каком его ищет отчёт,
/// не бывает — деньги приходят и уходят платежом, а не поставкой.
/// </summary>
public sealed class SupplierObjectsViewModel : CurrentObjectsViewModel
{
    private readonly IShellHost _shell;

    public SupplierObjectsViewModel(IReferenceRepository repo, IAppState appState, IDialogService dialog,
        IShellHost shell)
        : base(repo, appState, dialog, shell)
    {
        _shell = shell;
    }

    public override string Title => "Поставщики объекта";

    /// <summary>Экран принимает перетаскивание: он умеет работать с выбранными объектами.</summary>
    public override bool AcceptsDroppedObjects => true;

    /// <summary>Смотровой отчёт по объекту — открывается и по ВЫБЫВШЕМУ (из «Все объекты»).</summary>
    public override bool OpensObjectViewer => true;

    /// <summary>Отчёт, а не операция: отрицательный плановый объект смотреть можно.</summary>
    protected override bool AllowsNegativeObjects => true;

    public override string HeaderText => Step(1, "Выбрать из справочника");

    /// <summary>Объект берётся один — двойным щелчком, Enter или кнопкой.</summary>
    public override bool PickSingle => true;

    public override string MergeActionText => "Выбрать";

    public override string MergeActionTooltip => "Показать поставщиков выбранного объекта";

    /// <summary>Экран выбора: фильтр всегда от текущего времени.</summary>
    protected override bool RememberFilter => false;

    /// <summary>
    /// ДЕНЬГИ ОТЧЁТУ НЕ ПОДХОДЯТ (просьба 10.09.2026): отбор «Т» встаёт на «Кроме денежных» и
    /// заперт — тем же общим правилом, что и у операций, которым деньги запрещены.
    /// </summary>
    protected override bool AllowsMoney => false;

    /// <summary>
    /// ТОЛЬКО ФАКТИЧЕСКИЕ (просьба 10.09.2026): отбор «Пл» встаёт на «Фактический» и заперт.
    /// Поставщик — тот, ОТ КОГО вещь пришла; у планового объекта прихода ещё не было, а
    /// обязательство само по себе и есть обещание контрагента — искать в нём нечего.
    /// </summary>
    protected override int? LockedPlanned => PlannedActual;

    /// <summary>Точная причина отказа: отбор навязан, и по значку о нём не догадаться.</summary>
    // О ПЛАНОВОМ ОБЪЕКТЕ говорит сам базовый класс («…берёт только фактические») — по
    // LockedPlanned; здесь остаётся только объяснение про деньги.
    protected override string? SuitabilityHint(MergeObjectInfo info)
        => (info.Sum ?? 0m) != 0m && (info.Quantity ?? 0) == 0 && Math.Abs(info.Mass ?? 0d) < 1e-9
            ? $"Объект «{info.Name}» – денежный: поставщиков у денег отчёт не ищет."
            : null;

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

        var report = new ObjectSuppliersViewModel(Repo, Dialog, _shell, id, name);
        if (!report.Load())
        {
            return false;
        }

        // blocksMenu: false — смотровое окно левое меню не запирает (как «Вещественный состав»).
        _shell.ShowModal(report, blocksMenu: false);

        // Отчёт: перечитывать список после просмотра незачем.
        return false;
    }
}
