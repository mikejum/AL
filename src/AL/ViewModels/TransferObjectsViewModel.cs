using System.Collections.Generic;
using System.Data;
using AL.Data;
using AL.Services;
using AL.Views;

namespace AL.ViewModels;

/// <summary>
/// «Операции → Передать» (11): ОДНОСТОРОННЯЯ передача. Одно окно объединяет оба окна
/// «Обмена»: список наших передаваемых объектов (как в первом окне обмена) и выбор
/// контрагента (панель контрагента, как во втором окне обмена). Объект уходит
/// контрагенту — у нас выбытие, у него поступление. Встречного получения нет: оно
/// регистрируется контрагентом в его базе (там это его передача).
/// </summary>
public sealed class TransferObjectsViewModel : ExchangeObjectsViewModel
{

    public TransferObjectsViewModel(IReferenceRepository repo, IAppState appState, IDialogService dialog,
        IShellHost shell)
        : base(repo, appState, dialog, shell)
    {
    }

    public override string Title => "10. Передать/Получить";

    /// <summary>
    /// Крайний правый столбец «Контрагент» — тот, перед кем обязательство (или от кого объект
    /// получен). Виден и у фактических объектов: контрагент остаётся у объекта и после
    /// исполнения обещания.
    /// </summary>
    protected override bool ShowCounterparty => true;

    public override string MenuTitle => "10. Передать/Получить";

    public override string HeaderText => Step(1, "Выбрать текущие объекты");

    /// <summary>
    /// ОТБОР ЗАПЕРТ НА ФАКТИЧЕСКИХ (решение пользователя): передают то, что есть.
    ///
    /// ⚠️ Прежде разряд не навязывался, и плановый объект передать было можно (он при этом
    /// авто-удалялся, а между субъектами писалась плановая пара). Теперь такие объекты в списке
    /// не показываются и перетаскиванию не поддаются — обмен и одалживание этого запрета не
    /// получили, у них отбор прежний.
    /// </summary>
    protected override int? LockedPlanned => PlannedActual;

    public override string MergeActionText => "Выбрать для передачи";

    public override string MergeActionTooltip
        => "Перейти к передаче выбранных объектов выбранному контрагенту (Ctrl – вписать объект вручную)";

    /// <summary>
    /// Ctrl+кнопка — то же, что кнопка при пустом выборе: окно плановой передачи по названиям.
    /// Промежуточного окна, как у обмена, здесь нет, и обход предка не нужен.
    /// </summary>
    public override bool RunManualEntry() => RunSelectionAction(System.Array.Empty<DataRowView>());

    // ==================== ВТОРАЯ КНОПКА: «ВЫБРАТЬ ДЛЯ ПОЛУЧЕНИЯ» ====================
    //
    // ⚠️ ОТДЕЛЬНОГО ПУНКТА «ПОЛУЧИТЬ» У СИСТЕМЫ НЕТ (замысел пользователя). Со СВОИМ субъектом
    // получение оформляют с другой стороны: заходят в его базу и записывают там передачу — она
    // же и есть наше получение. С ЧУЖИМ так не выйдет: его базы у нас нет, а при выключенной
    // синхронизации нет и накладной, которой он бы о передаче сообщил.
    //
    // Поэтому получение оформляется отсюда же, второй кнопкой, а окно называется
    // «Передать/Получить»: во второе окно человек приходит, УЖЕ ВЫБРАВ, что делает.

    public override string SecondActionText => "Выбрать для получения";

    public override bool ShowSecondAction => true;

    public override string SecondActionTooltip
        => "Записать получение объекта от выбранного контрагента; с синхронизацией – попросить его "
           + "передать документом (Ctrl – пустое окно)";

    /// <summary>
    /// Получение – только от ЧУЖОГО. У своего получение записывается передачей из его базы. У
    /// чужого без синхронизации — своя запись прихода; с синхронизацией — ПРОСЬБА передать
    /// (документ «Предложение» с пустым «Предлагаю», решение пользователя 07.09.2026).
    ///
    /// КНОПКА ГОРИТ ВСЕГДА (решение пользователя, 22.09.2026): притушенная без объяснения
    /// сбивала с толку. Не «чужой» контрагент – сообщение при нажатии (RunSecondSelectionAction).
    /// </summary>
    private bool ForeignCounterparty
        => _counterpartyId != 0 && !Repo.IsOwnSubject(_counterpartyId);

    /// <summary>
    /// Перейти к получению. Выбранные объекты служат ОБРАЗЦАМИ: с них списываются название и
    /// числа (решение пользователя) — привязки к ним нет и быть не может, приходит-то чужая
    /// вещь; сколько выделили, столько и загружается. Ctrl либо пустой выбор — окно с чистого
    /// листа.
    /// </summary>
    public override bool RunSecondSelectionAction(IReadOnlyList<DataRowView> rows, bool blank)
    {
        if (_counterpartyId == 0 || CounterpartyGone())
        {
            ShowOffSelection("Выберите контрагента-отправителя.");
            return false;
        }

        if (!ForeignCounterparty)
        {
            ShowOffSelection(
                "Получить объекты можно только от «чужого» контрагента. Для получения от «своего» "
                + "сделайте его текущим и передайте объекты.");
            return false;
        }

        var samples = blank ? null : SamplesFrom(rows);

        // С синхронизацией — просьба передать (документ), без неё — своя запись прихода.
        var offer = Repo.SyncWithCounterparty(_counterpartyId);
        var manual = new ManualExchangeViewModel(Repo, AppState, Dialog, _shell,
            _counterpartyId, _counterpartyName, receive: true, samples: samples, offer: offer);

        if (_shell.ShowModal(manual) != true)
        {
            return false;
        }

        Load();
        return true;
    }

    /// <summary>
    /// Образцы ИЗ ВСЕХ ВЫДЕЛЕННЫХ СТРОК, по одному на строку (null — строк нет). Прежде брался
    /// лишь первый выделенный объект, и остальные приходилось дописывать во втором окне плюсом
    /// (замечено пользователем): выделили несколько — все они и должны загрузиться, как в
    /// «Изменить» и «Передать».
    /// </summary>
    internal static IReadOnlyList<ManualExchangeViewModel.Sample>? SamplesFrom(IReadOnlyList<DataRowView> rows)
    {
        if (rows is null || rows.Count == 0)
        {
            return null;
        }

        var samples = new List<ManualExchangeViewModel.Sample>(rows.Count);
        foreach (var row in rows)
        {
            T? Num<T>(string column, System.Func<object, T> read) where T : struct
                => row.Row.Table.Columns.Contains(column) && row[column] is not (null or DBNull)
                    ? read(row[column])
                    : null;

            var name = row.Row.Table.Columns.Contains("Название") && row["Название"] is not (null or DBNull)
                ? row["Название"].ToString() ?? string.Empty
                : string.Empty;

            samples.Add(new ManualExchangeViewModel.Sample(
                name,
                Num("Количество", v => System.Convert.ToInt32(v)),
                Num("Масса", v => System.Convert.ToDouble(v)),
                Num("Сумма", v => System.Convert.ToDecimal(v))));
        }

        return samples;
    }

    // SubjectFilterId НЕ переопределяем: список — наши объекты (текущий субъект), как в
    // первом окне обмена. Контрагент — только получатель, его объекты здесь не нужны.

    /// <summary>Провести одностороннюю передачу: наши объекты уходят контрагенту.</summary>
    public override bool RunSelectionAction(IReadOnlyList<DataRowView> rows)
    {
        if (_counterpartyId == 0 || CounterpartyGone())
        {
            ShowOffSelection("Выберите контрагента-получателя.");
            return false;
        }

        if (!EnsureSamePlannedKind(rows))
        {
            return false;
        }

        // ПУСТОЙ ВЫБОР ДОПУСКАЕТСЯ — как в обмене: это ПЛАНОВАЯ передача, обещание отдать то,
        // чего ещё нет. Объекты в следующем окне задаются названиями вручную. Прежде передача
        // требовала хотя бы один объект, и плановую передачу нельзя было начать вовсе, хотя
        // обмен её допускал; передача же плановой быть может (в отличие от одалживания).
        var given = CollectIds(rows);
        if (given.Count > 0)
        {
            // Плановый объект мог уже выбыть — передаём то, что от него осталось.
            var targets = ResolveSurvivingTargets(given);
            if (targets is null)
            {
                return false;
            }

            // Потомок мог уйти к другому субъекту — передать его текущий субъект не может.
            var owned = KeepOwnedBy(targets, CurrentSubjectId() ?? 0, "передать");
            if (owned is null)
            {
                return false;
            }

            given = owned;
        }

        var subjectId = CurrentSubjectId() ?? 0;
        if (subjectId == 0)
        {
            ShowOffSelection("Не определён текущий субъект.");
            return false;
        }

        // НИЧЕГО НЕ ВЫБРАНО (указан только контрагент) → РУЧНАЯ плановая передача: объект,
        // которого ещё нет, задаётся названием и одним числовым значением. То же окно, что и в
        // обмене, но в ОДНОСТОРОННЕМ режиме: вкладки получения скрыты, номер операции 11.
        //
        // ЧУЖОМУ С СИНХРОНИЗАЦИЕЙ — ПРЕДЛОЖЕНИЕМ, общим порядком (решение пользователя): в учёт
        // не пишется ничего, уезжает накладная со сделкой 11, а обещанное восстановится из неё
        // при согласии — как у обмена и одалживания по названиям (OfferByNames). Прежде здесь
        // писалась плановая пара с половиной чужого, а накладной не было вовсе.
        // С 07.09.2026 ПРЕДЛОЖЕНИЕ — ДОКУМЕНТ СДЕЛКИ, и выбранные объекты идут в него ОБРАЗЦАМИ
        // (название и число): в учёт при предложении не пишется ничего, а вещь найдётся в
        // наличии при исполнении, когда стороны договорятся («Протокол обмена документами.md»).
        var offer = !Repo.IsOwnSubject(_counterpartyId) && Repo.SyncWithCounterparty(_counterpartyId);
        if (given.Count == 0 || offer)
        {
            var manual = new ManualExchangeViewModel(Repo, AppState, Dialog, _shell,
                _counterpartyId, _counterpartyName, oneWay: true, offer: offer,
                samples: offer && given.Count > 0 ? SamplesFrom(rows) : null);
            if (_shell.ShowModal(manual) != true)
            {
                return false;
            }

            Load();
            return true;
        }

        // Односторонняя передача: получаемых объектов нет (пустой список), номер операции 11.
        var editor = new ExchangeOperationViewModel(
            Repo, Dialog, _shell, subjectId, AppState.CurrentSubjectName,
            _counterpartyId, _counterpartyName, given, new List<int>(), operationNumber: 11);

        if (!editor.Load())
        {
            return false;
        }

        if (_shell.ShowModal(editor) != true)
        {
            return false;
        }

        Load();
        return true;
    }
}
