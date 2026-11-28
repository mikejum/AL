using System.Data;
using AL.Data;
using AL.Services;

namespace AL.ViewModels;

/// <summary>
/// «Операции → Соединить»: список текущих объектов с множественным выбором и кнопкой
/// «Соединить» (не менее двух объектов). Плановые объекты не показываются (в операциях
/// не участвуют). По кнопке открывается окно соединения.
/// </summary>
public class MergeObjectsViewModel : CurrentObjectsViewModel
{
    /// <summary>Абстрактный объект не собирают и не сплавляют (решение пользователя, 04.10.2026).</summary>
    protected override bool AllowsAbstract => false;

    private readonly IShellHost _shell;

    public MergeObjectsViewModel(IReferenceRepository repo, IAppState appState, IDialogService dialog,
        IShellHost shell)
        : base(repo, appState, dialog, shell)
    {
        _shell = shell;
    }

    public override string Title => "2. Собрать в целое";

    /// <summary>
    /// ТОЛЬКО НЕ ОБЯЗАТЕЛЬСТВА. Обязательство передаётся в том виде, в котором обещано:
    /// пообещал объект А — вернуть должен А, а не Б и В. Поэтому обещанное не режут, не делят,
    /// не сплавляют, не расплавляют, не раскладывают и не разбирают. Отбор «Пл» навязан и виден
    /// на панели перечёркнутым значком обязательства.
    /// </summary>
    protected override int? LockedPlanned => PlannedNotObligation;

    /// <summary>Подпись только в левом меню (заголовок окна и прочее — по <see cref="Title"/>).</summary>
    public override string MenuTitle => "1. Собрать в целое";

    // Денежные объекты (правила г/д): соединять/сплавлять их нельзя. Наследник «Сплавить»
    // (MixObjectsViewModel) получает запрет автоматически.
    protected override bool AllowsMoney => false;

    public override string HeaderText => Step(1, "Выбрать текущие объекты");

    /// <summary>
    /// ТОЛЬКО НЕ ОТРИЦАТЕЛЬНЫЕ (решение пользователя, 16.09.2026, по тесту № 40). Плановое
    /// выбытие записывается количеством со знаком минус, соединять и сплавлять его нельзя, —
    /// и список обязан это показывать, как всякий другой отбор. «≥ 0», а не «> 0»: весовые и
    /// денежные объекты хранятся с количеством 0, и они этой операции годятся.
    /// Наследник «Сплавить» (MixObjectsViewModel) получает отбор вместе с прочими.
    /// </summary>
    protected override string? LockedQuantity => ">=0";


    /// <summary>
    /// Экран операции: фильтр всегда от текущего времени. Иначе только что добавленный
    /// объект не попадает в прежнее окно и выглядит пропавшим.
    /// </summary>
    protected override bool RememberFilter => false;

    public override bool IsMergeable => true;

    public override string MergeActionText => "Выбрать для сборки";


    /// <summary>Режим «Сплавить» (иначе — «Соединить»). Переопределяется в «Сплавить».</summary>
    protected virtual bool MixMode => false;

    /// <summary>Родительный падеж действия для сообщений («соединения»/«смешивания»).</summary>
    protected virtual string MergeActionGenitive => "соединения";

    /// <summary>
    /// Сколько объектов нужно для операции. «Соединить» — не менее двух: соединять нечего, если
    /// объект один. «Расплавить/Смешать» (MixObjectsViewModel) отвечает «один»: один объект
    /// расплавляется либо сплавляется по штукам (решение пользователя, 24.09.2026).
    /// </summary>
    protected virtual int MinSources => 2;

    /// <summary>То же требование для быстрых переходов (см. базовый класс).</summary>
    public override int MinChosen => MinSources;

    /// <summary>Сообщение, когда объектов взято меньше нужного: сколько взято и что делать.
    /// Число не называем — см. <see cref="ChosenCountWords"/>.</summary>
    protected virtual string NotEnoughMessage(int chosen) =>
        $"Для {MergeActionGenitive} нужно не менее двух объектов, а {ChosenCountWords(chosen)}. " +
        (chosen == 1
            ? "Добавьте ещё минимум один объект в нижнюю таблицу."
            : "Добавьте минимум два объекта в нижнюю таблицу.");

    /// <summary>
    /// Вопрос перед открытием окна операции, когда объекты уже прочитаны. false — пользователь
    /// отказался. У «Соединить» спрашивать не о чем.
    /// </summary>
    protected virtual bool ConfirmBeforeEditor(IReadOnlyList<int> ids) => true;

    /// <summary>Окно выполнения – со списком «Собрать в целое» / «Сплавить/Смешать» (зовёт «Соединить» новой кнопки, 27.10.2026).</summary>
    public bool SwitchableEditor { get; set; }

    /// <summary>План с фактом в одном выборе – кнопка притушена, в правом меню действия нет (11.10.2026).</summary>
    protected override bool SamePlannedKindOnly => true;

    /// <summary>
    /// Открыть окно соединения/смешивания для выбранных строк (не менее <see cref="MinSources"/>
    /// объектов). Возвращает true, если операция выполнена (окно выбора нужно очистить).
    /// </summary>
    public override bool RunSelectionAction(IReadOnlyList<DataRowView> rows)
    {
        if (rows is null || rows.Count < MinSources)
        {
            Dialog.ShowMessage(NotEnoughMessage(rows?.Count ?? 0));
            return false;
        }

        // ПЛАН И ФАКТ В ОДНОЙ ОПЕРАЦИИ НЕ МЕШАЮТСЯ. Разряд результата наследуется от источников
        // (операция над планом сама плановая), и смешанный набор дал бы бессмыслицу: фактический
        // объект выбыл бы, а взамен появился бы только план — вещь, которой в действительности
        // нет. То же правило уже действует в «Изменить», «Удалить», передаче и обмене.
        if (!EnsureSamePlannedKind(rows))
        {
            return false;
        }

        if (RejectNegativeSelection(rows))
        {
            return false;
        }

        var ids = new List<int>();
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

        if (ids.Count < MinSources)
        {
            Dialog.ShowMessage(NotEnoughMessage(ids.Count));
            return false;
        }

        // Область чтения (07.10.2026): окно при открытии спрашивает одни и те же поля и названия – раз.
        MergeOperationViewModel editor;
        using (Repo.ReadMemo())
        {
            editor = new MergeOperationViewModel(Repo, AppState, Dialog, _shell, ids, MixMode) { CanSwitchMode = SwitchableEditor };
            if (!editor.Load())
            {
                return false;
            }
        }

        // Объекты прочитаны — последний вопрос перед окном операции (у «Сплавить» — о потере структуры).
        if (!ConfirmBeforeEditor(ids))
        {
            return false;
        }

        var ok = _shell.ShowModal(editor);
        if (ok == true)
        {
            Load();
            return true;
        }

        return false;
    }
}
