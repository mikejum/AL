using System;
using System.Collections.Generic;
using System.Data;
using System.Linq;
using AL.Data;
using AL.Services;

namespace AL.ViewModels;

/// <summary>
/// «Действия → 6. Расплавить/Смешать» (решение пользователя, 24.09.2026): прежние пункты
/// «6. Сплавить/Смешать» и «7. Расплавить» слиты в один. ЭТО ТОЛЬКО ИНТЕРФЕЙС – номера операций
/// прежние: несколько объектов сплавляются («Сплавить/Смешать», операция 6), один объект –
/// расплавляется («Расплавить», операция 7). Отбор первого окна – прежний отбор «Сплавить»
/// (составность не навязана); что этим отбором пропущено, отлавливается при переходе во второе
/// окно (<see cref="RunSelectionAction"/>).
///
/// Сплавление: то же, что «Соединить», но новому объекту присваивается «Сложный» = true, а
/// название нового объекта не может совпадать с названием простого (несложного) смешиваемого
/// объекта. Наследует всю логику выбора и открытия окна.
/// </summary>
public class MixObjectsViewModel : MergeObjectsViewModel
{
    private readonly IShellHost _shell;

    public MixObjectsViewModel(IReferenceRepository repo, IAppState appState, IDialogService dialog,
        IShellHost shell)
        : base(repo, appState, dialog, shell)
    {
        _shell = shell;
    }

    public override string Title => "6. Расплавить/Смешать";

    /// <summary>
    /// Своя подпись в меню. ОБЯЗАТЕЛЬНА: базовый «Соединить» переопределяет
    /// <see cref="NavItemViewModel.MenuTitle"/> на «Собрать в целое», и без этого пункт
    /// унаследовал бы чужую подпись. Возвращаем собственное название.
    /// </summary>
    public override string MenuTitle => "6. Расплавить/Смешать";

    /// <summary>
    /// Глава помощи – «Сплавить/Смешать»: у слитого пункта своей главы нет, а по названию
    /// «Расплавить/Смешать» каталог главу не нашёл бы. Окно операции расплавления ведёт в
    /// «Расплавить» само (<see cref="RemeltOperationViewModel.HelpTopic"/>).
    /// </summary>
    public override string HelpTopic => "Сплавить/Смешать";

    /// <summary>Экран принимает перетаскивание: он умеет работать с выбранными объектами.</summary>
    public override bool AcceptsDroppedObjects => true;

    protected override bool MixMode => true;

    protected override string MergeActionGenitive => "плавки";

    /// <summary>
    /// ОДНОГО ОБЪЕКТА ДОСТАТОЧНО: один расплавляется (составной в количестве 1) либо сплавляется
    /// по штукам (количество больше 1). Через <see cref="MergeObjectsViewModel.MinChosen"/> это же
    /// правило видит быстрый переход: один брошенный объект открывает второе окно сразу.
    /// </summary>
    protected override int MinSources => 1;

    /// <summary>Объектов не взято вовсе – единственный недобор при минимуме в один объект.</summary>
    protected override string NotEnoughMessage(int chosen) =>
        "Для плавки нужен хотя бы один объект, а не выбрано ни одного. Поместите в нижнюю таблицу "
            + "объект (составной в количестве 1 – расплавить, количеством больше 1 – сплавить по штукам) "
            + "или несколько объектов – сплавить вместе.";

    public override string MergeActionText => "Выбрать для расплавления";

    public override string MergeActionTooltip =>
        "Расплавить один составной объект (1 шт.) в сложный элементарный; сплавить не менее двух объектов "
            + "либо один объект количеством больше 1 – в один";

    /// <summary>
    /// ОДИН объект: составной в количестве 1 – РАСПЛАВИТЬ (операция 7, <see cref="RemeltOperationViewModel"/>);
    /// количеством больше 1 – сплавить его единицы в один элементарный ВЕСОВОЙ объект (операция 6,
    /// то же окно в режиме единиц). Элементарный в количестве 1 (и весовой, и денежный) – отказ с
    /// подсказкой. Два и более объектов – обычное смешивание базового класса.
    /// </summary>
    public override bool RunSelectionAction(IReadOnlyList<DataRowView> rows)
    {
        // План и факт в одной операции не мешаются (см. базовый класс): разряд результата
        // наследуется от источников, и смешанный набор дал бы фактическое выбытие ради плана.
        if (rows is not null && rows.Count > 1 && !EnsureSamePlannedKind(rows))
        {
            return false;
        }

        var ids = new List<int>();
        if (rows is not null)
        {
            foreach (var row in rows)
            {
                if (!row.Row.Table.Columns.Contains("ID") || row["ID"] is null or DBNull)
                {
                    continue;
                }

                ids.Add(Convert.ToInt32(row["ID"]));
            }
        }

        if (ids.Count == 1)
        {
            return RunSingle(ids[0]);
        }

        return base.RunSelectionAction(rows ?? Array.Empty<DataRowView>());
    }

    /// <summary>
    /// Один объект: количество и составность читаем ИЗ БАЗЫ, а не из строки – строка может прийти
    /// с дерева или из справочника без числовых столбцов, и отбор первого окна составность не
    /// проверял (она и не навязана: несколько объектов сплавляются любые).
    /// </summary>
    private bool RunSingle(int id)
    {
        MergeObjectInfo? info;
        try
        {
            info = Repo.GetObjectsInfo(new[] { id }).FirstOrDefault();
        }
        catch (Exception ex)
        {
            Dialog.ShowError($"Не удалось прочитать объект.\n{ex.Message}");
            return false;
        }

        if (info is null)
        {
            Dialog.ShowMessage("Объект не найден: он не подходит для этой операции или уже выбыл.");
            return false;
        }

        var qty = info.Quantity ?? 0;
        var meltUnits = qty > 1;

        // Один объект в количестве не больше 1 расплавляется – а расплавлять есть что только у
        // составного. Элементарный (в т. ч. весовой и денежный) – отказ с подсказкой, куда идти.
        if (!meltUnits && !info.Composite)
        {
            Dialog.ShowMessage(Lang.F(
                "Объект «{0}» не составной – расплавлять нечего, а сплавить один объект можно "
                    + "только количеством больше 1. Элементарный объект изменяют операцией «Изменить»; "
                    + "для плавки нескольких объектов выберите не менее двух.", info.Name));
            return false;
        }

        var editor = new RemeltOperationViewModel(Repo, AppState, Dialog, _shell, id, meltUnits: meltUnits);
        if (!editor.Load())
        {
            return false;
        }

        // РАСПЛАВЛЕНИЕ СОСТАВНОГО ОБЪЕКТА — ПОТЕРЯ СТРУКТУРЫ (решение пользователя, 11.09.2026): какие
        // части были внутри, у сплава уже не установить. Спрашиваем ДО второго окна, как «Разрезать»:
        // после записи возвращать нечего. Объект прочитан — вопрос не опередит сообщение об ошибке.
        if (!ConfirmStructureLoss(new[] { id }))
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

    /// <summary>Несколько объектов: тот же вопрос о потере структуры (см. ConfirmStructureLoss).</summary>
    protected override bool ConfirmBeforeEditor(IReadOnlyList<int> ids) => ConfirmStructureLoss(ids);

    /// <summary>
    /// СПЛАВЛЕНИЕ СОСТАВНОГО ОБЪЕКТА — ПОТЕРЯ СТРУКТУРЫ (решение пользователя, 11.09.2026): тот же
    /// вопрос, что при расплавлении, — и для кучи одинаковых составных, и когда составной объект
    /// сплавляется с другими. Спрашиваем ДО второго окна: после записи возвращать нечего. Без
    /// составных среди выбранных вопроса нет.
    /// </summary>
    private bool ConfirmStructureLoss(IReadOnlyList<int> ids)
    {
        bool anyComposite;
        try
        {
            anyComposite = Repo.GetObjectsInfo(ids).Any(i => i.Composite);
        }
        catch
        {
            anyComposite = false; // не прочиталось — не мешаем работе, вопроса просто не будет
        }

        return !anyComposite
               || Dialog.Confirm("Если составной объект расплавить, он навсегда утеряет внутреннюю "
                   + "(составную) структуру. Продолжить?");
    }
}
