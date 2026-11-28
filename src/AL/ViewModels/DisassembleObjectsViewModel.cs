using System.Data;
using AL.Data;
using AL.Services;

namespace AL.ViewModels;

/// <summary>
/// «Операции → Разобрать», первый экран: список объектов, из которого берётся один
/// составной — двойным щелчком, Enter или кнопкой. Список тот же, что в первом окне
/// «Комплектности»: у элементарного объекта изымать нечего.
///
/// Разборка — изъятие из составного объекта его частей. Дальше открывается выбор
/// изымаемых частей, а затем обычное окно «Было»/«Стало» (следующие шаги работы).
/// </summary>
public sealed class DisassembleObjectsViewModel : CurrentObjectsViewModel
{
    /// <summary>Абстрактный не разбирают (решение пользователя, 04.10.2026).</summary>
    protected override bool AllowsAbstract => false;

    private readonly IShellHost _shell;

    public DisassembleObjectsViewModel(IReferenceRepository repo, IAppState appState, IDialogService dialog,
        IShellHost shell)
        : base(repo, appState, dialog, shell)
    {
        _shell = shell;
    }

    public override string Title => "5. Разобрать";

    /// <summary>
    /// ТОЛЬКО НЕ ОБЯЗАТЕЛЬСТВА. Обязательство передаётся в том виде, в котором обещано:
    /// пообещал объект А — вернуть должен А, а не Б и В. Поэтому обещанное не режут, не делят,
    /// не сплавляют, не расплавляют, не раскладывают и не разбирают. Отбор «Пл» навязан и виден
    /// на панели перечёркнутым значком обязательства.
    /// </summary>
    protected override int? LockedPlanned => PlannedNotObligation;

    /// <summary>Подпись только в левом меню (заголовок окна и прочее — по <see cref="Title"/>).</summary>
    public override string MenuTitle => "4. Разобрать/Вынуть";

    // Денежные объекты (правила г/д): разбирать нельзя (к тому же они всегда элементарные).
    protected override bool AllowsMoney => false;

    public override string HeaderText => Step(1, "Выбрать текущий объект");

    /// <summary>Объект берётся один — двойным щелчком, Enter или кнопкой.</summary>
    public override bool PickSingle => true;

    public override string MergeActionText => "Выбрать для разборки";

    public override string MergeActionTooltip => "Выбрать составные части, изымаемые из объекта";

    /// <summary>
    /// К обычному отбору добавляется условие «объект составной»: разбирать можно
    /// только то, что из чего-то собрано.
    /// </summary>
    protected override bool? LockedComposite => true;

    /// <summary>
    /// РАЗБИРАЮТ ЕДИНСТВЕННЫЙ ОБЪЕКТ. В куче из двух одинаковых собранных изделий состав один
    /// на обоих, и разобрать «одно из двух» нельзя: разборка расходует объект целиком, а
    /// пересобранный остаток — это снова ОДНА штука, то есть вторая молча пропадала бы. Кучу
    /// сначала делят («Разделить по количеству»), а потом разбирают одну штуку.
    ///
    /// «0 ≤ К ≤ 1» — тот же отбор, что у «Разрезать»: у составного объекта количество всегда не
    /// меньше единицы, так что на деле это и есть «ровно один». Отрицательных (плановое выбытие)
    /// прежнее «≤ 1» пускало, и список расходился с тем, что операция примет (решение
    /// пользователя, 16.09.2026, по тесту № 40).
    /// </summary>
    protected override string? LockedQuantity => "0..1";

    /// <summary>Отбор тот же, что в FutureFilter: разбирают один составной объект.</summary>
    public override bool Accepts(bool composite, bool complex, bool planned) => composite;

    /// <summary>Точная причина отказа: «Вынуть/Разобрать» работает только с составными.</summary>
    protected override string? SuitabilityHint(MergeObjectInfo info)
    {
        if (!info.Composite)
        {
            return $"Объект «{info.Name}» не составной – «Вынуть/Разобрать» работает только с составными объектами (собранными из других).";
        }

        if ((info.Quantity ?? 0) > 1)
        {
            return $"Объект «{info.Name}» лежит в количестве {info.Quantity} – разобрать можно только "
                + "единственный объект. Сначала отделите один («Разделить по количеству»).";
        }

        return null;
    }
    /// <summary>
    /// Экран операции: фильтр всегда от текущего времени. Иначе только что добавленный
    /// объект не попадает в прежнее окно и выглядит пропавшим.
    /// </summary>
    protected override bool RememberFilter => false;

    /// <summary>Переключатель «Разделить» новой кнопки (ставит и снимает ObjectMenuViewModel; 27.10.2026) – окну выбора.</summary>
    public DivideSwitch? Switch { get; set; }

    public override bool RunSelectionAction(IReadOnlyList<DataRowView> rows)
    {
        if (rows.Count == 0 || RejectNegativeSelection(rows))
        {
            return false;
        }

        var row = rows[0];
        if (!row.Row.Table.Columns.Contains("ID") || row["ID"] is null or DBNull)
        {
            return false;
        }

        var id = Convert.ToInt32(row["ID"]);

        // СОСТАВНОЙ БЕЗ ЧАСТЕЙ ИЛИ ИЗ ОДНОЙ ЧАСТИ (решение пользователя, 11.09.2026): такой объект
        // рождают «Добавить» (частей нет вовсе) и «Изменить» (часть одна — прежний объект). В
        // списке он остаётся, а войти во второе окно нельзя: разбирать нечего. Части считаются тем
        // же путём, каким их находит сама разборка.
        int partsCount;
        try
        {
            partsCount = Repo.CountDisassemblyParts(id);
        }
        catch
        {
            partsCount = 2; // не посчиталось — решит сама разборка, как прежде
        }

        if (partsCount < 2)
        {
            Dialog.ShowMessage("Объект не имеет ни одной части (создан добавлением) или единственную часть "
                + "(создан изменением). Разборка невозможна.");
            return false;
        }

        // Область чтения (07.10.2026): окно при открытии спрашивает одни и те же поля и названия – раз.
        DisassemblePartsViewModel parts;
        using (Repo.ReadMemo())
        {
            parts = Switch?.Editor as DisassemblePartsViewModel ?? new DisassemblePartsViewModel(Repo, AppState, Dialog, _shell, id) { Switch = Switch };
            if (Switch?.Editor is null && !parts.Load())
            {
                return false;
            }
        }

        // Разборка записывается из третьего окна; при успехе окно выбора закрывается
        // с true — тогда список объектов устарел и его нужно перечитать.
        if (Switch is { } sw) sw.Editor = parts;
        if (_shell.ShowModal(parts) == true)
        {
            Load();
            return true;
        }

        return false;
    }
}
