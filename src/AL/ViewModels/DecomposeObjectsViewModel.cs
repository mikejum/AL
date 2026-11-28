using System.Data;
using AL.Data;
using AL.Services;

namespace AL.ViewModels;

/// <summary>
/// «Операции → Разложить»: список объектов, которые можно разложить — СЛОЖНЫЕ (и элементарные,
/// и составные: составной при разложении теряет структуру). Выбирается ровно один объект
/// (проверяется на наличие). По кнопке открывается окно разложения.
/// </summary>
public sealed class DecomposeObjectsViewModel : CurrentObjectsViewModel
{
    /// <summary>Абстрактный не раскладывают (решение пользователя, 04.10.2026).</summary>
    protected override bool AllowsAbstract => false;

    private readonly IShellHost _shell;

    public DecomposeObjectsViewModel(IReferenceRepository repo, IAppState appState, IDialogService dialog,
        IShellHost shell)
        : base(repo, appState, dialog, shell)
    {
        _shell = shell;
    }

    public override string Title => "7. Разложить";

    /// <summary>
    /// ТОЛЬКО НЕ ОБЯЗАТЕЛЬСТВА. Обязательство передаётся в том виде, в котором обещано:
    /// пообещал объект А — вернуть должен А, а не Б и В. Поэтому обещанное не режут, не делят,
    /// не сплавляют, не расплавляют, не раскладывают и не разбирают. Отбор «Пл» навязан и виден
    /// на панели перечёркнутым значком обязательства.
    /// </summary>
    protected override int? LockedPlanned => PlannedNotObligation;

    /// <summary>Подпись только в левом меню (заголовок окна и прочее — по <see cref="Title"/>).</summary>
    public override string MenuTitle => "6. Разложить на вещества";

    // Денежные объекты (правила г/д): раскладывать нельзя (к тому же они всегда простые).
    protected override bool AllowsMoney => false;

    /// <summary>
    /// ТОЛЬКО НЕ ОТРИЦАТЕЛЬНЫЕ (решение пользователя, 16.09.2026, по тесту № 40): плановое
    /// выбытие раскладывать нельзя, и отбор говорит об этом на панели. «≥ 0», а не «> 0»:
    /// раскладывают обычно весовой объект, а у него количество 0.
    /// </summary>
    protected override string? LockedQuantity => ">=0";

    public override string HeaderText => Step(1, "Выбрать текущий объект");

    /// <summary>
    /// РАСКЛАДЫВАТЬ МОЖНО ТОЛЬКО СЛОЖНЫЙ ОБЪЕКТ — и элементарный, и составной (составной при
    /// этом разбирается до веществ и теряет структуру). Отбор ровно этот: «Вщ = сложный», и он
    /// заблокирован, как у прочих операций.
    ///
    /// Прежде здесь стоял особый отбор «кроме простых» (составной ЛИБО сложный) отдельной
    /// нередактируемой плашкой. Он был лишним: «не простой» — это и есть «сложный», а значок
    /// для него уже есть. И «ИЛИ» тут не нужно: по правилу Системы СОСТАВНОЙ ОБЪЕКТ ВСЕГДА
    /// СЧИТАЕТСЯ СЛОЖНЫМ (условно — он собран из разных объектов), поэтому один отбор «Вщ»
    /// накрывает и составные. Правило введено позже самих операций, и два места записи объектов
    /// от него отставали — исправлено вместе с этим (см. репозиторий, «составной = сложный»).
    /// </summary>
    protected override bool? LockedComplex => true;

    /// <summary>Составной или элементарный — всё равно: отбор «Сч» остаётся свободным.</summary>
    protected override bool? LockedComposite => null;

    /// <summary>Годен к разложению СЛОЖНЫЙ объект (простой — нет, в нём нет веществ).</summary>
    public override bool Accepts(bool composite, bool complex, bool planned) => complex;

    /// <summary>Точная причина отказа: нужен сложный объект.</summary>
    protected override string? SuitabilityHint(MergeObjectInfo info)
    {
        if (!info.Complex)
        {
            return $"Объект «{info.Name}» – простой; раскладывать на вещества можно только сложный "
                   + "(составной сложный при этом теряет структуру).";
        }

        return null;
    }

    /// <summary>
    /// Экран операции: фильтр всегда от текущего времени. Иначе только что добавленный
    /// объект не попадает в прежнее окно и выглядит пропавшим.
    /// </summary>
    protected override bool RememberFilter => false;

    /// <summary>
    /// Нижней таблицы выбора здесь нет: объект всегда один, он выбирается двойным
    /// щелчком или Enter.
    /// </summary>
    public override bool IsMergeable => false;

    public override bool PickSingle => true;


    public override string MergeActionText => "Выбрать для разложения";

    public override string MergeActionTooltip => "Разложить выбранный объект на начальные";

    /// <summary>Раскладывается ровно один объект — в выбор больше одного не добавить.</summary>
    public override int MaxChosen => 1;

    /// <summary>Переключатель «Разделить» новой кнопки (ставит и снимает ObjectMenuViewModel; 27.10.2026) – окну выбора.</summary>
    public DivideSwitch? Switch { get; set; }

    public override bool RunSelectionAction(IReadOnlyList<DataRowView> rows)
    {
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

        if (ids.Count != 1)
        {
            Dialog.ShowMessage("Для выполнения операции поместите в таблицу выбора ровно один объект.");
            return false;
        }

        // Второе окно — выбор веществ; третье оно откроет само.
        var chosen = rows[0];
        var name = chosen.Row.Table.Columns.Contains("Название") && chosen["Название"] is not (null or DBNull)
            ? chosen["Название"].ToString() ?? string.Empty
            : string.Empty;

        // Блок простого объекта (на случай перетаскивания в обход отбора «Вщ = сложный»):
        // раскладывать на вещества можно только сложный объект.
        bool RowFlag(string col) => chosen.Row.Table.Columns.Contains(col)
            && chosen[col] is not (null or DBNull) && Convert.ToBoolean(chosen[col]);
        if (!RowFlag("Сложный"))
        {
            Dialog.ShowMessage($"Объект «{name}» – простой; а раскладывать на вещества можно только сложные "
                + $"объекты.");
            return false;
        }

        // Область чтения (07.10.2026): окно при открытии спрашивает одни и те же поля и названия – раз.
        DecomposeSelectViewModel editor;
        using (Repo.ReadMemo())
        {
            editor = Switch?.Editor as DecomposeSelectViewModel ?? new DecomposeSelectViewModel(Repo, AppState, Dialog, _shell, ids[0], name) { Switch = Switch };
            if (Switch?.Editor is null && !editor.Load())
            {
                return false;
            }
        }

        if (Switch is { } sw) sw.Editor = editor;
        var ok = _shell.ShowModal(editor);
        if (ok == true)
        {
            Load();
            return true;
        }

        return false;
    }
}
