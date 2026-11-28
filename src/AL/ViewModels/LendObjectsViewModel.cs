using System.Data;
using AL.Data;
using AL.Services;

namespace AL.ViewModels;

/// <summary>
/// «Операции → Одолжить» (13): первое окно — один в один с «Передать». Список наших
/// объектов и выбор контрагента-получателя в одном окне. Отличие — во втором окне
/// (<see cref="LendOperationViewModel"/>): передача сопровождается плановым возвратом.
/// </summary>
public sealed class LendObjectsViewModel : ExchangeObjectsViewModel
{
    /// <summary>
    /// ОДАЛЖИВАНИЕ — ТОЛЬКО ФАКТИЧЕСКИЕ объекты (в отличие от передачи и обмена, которые берут
    /// и плановые). Одолжить можно лишь то, что есть: одалживание обязывает вернуть ТУ ЖЕ вещь,
    /// а вещи, которой ещё нет, и возвращать нечего. Решение пользователя: «одалживание
    /// оставляем как есть».
    /// </summary>
    protected override int? LockedPlanned => PlannedActual;


    public LendObjectsViewModel(IReferenceRepository repo, IAppState appState, IDialogService dialog,
        IShellHost shell)
        : base(repo, appState, dialog, shell)
    {
    }

    /// <summary>
    /// ⚠️ ПУНКТ НАЗВАН «ОДОЛЖИТЬ» (решение пользователя). Одолжить — это и дать в долг, и
    /// взять: действие одно, стороны две. Прежнее «Дать в долг» осталось надписью КНОПКИ,
    /// рядом с которой встала вторая — «Взять в долг».
    /// </summary>
    public override string Title => "12. Одолжить";

    public override string MenuTitle => "12. Одолжить";

    public override string HeaderText => Step(1, "Выбрать текущие объекты");

    // ⚠️ КНОПКИ — «ПРЕДЛОЖИТЬ В ДОЛГ» И «ПОПРОСИТЬ В ДОЛГ» (решение пользователя, 06.09.2026):
    // из первого окна одалживание лишь начинается — своему оно совершится следующим окном,
    // чужому уедет предложением; «дать»/«взять» обещали свершившееся.
    public override string MergeActionText => "Предложить в долг";

    public override string MergeActionTooltip
        => "Перейти к одалживанию выбранных объектов выбранному контрагенту (Ctrl – вписать объект вручную)";

    /// <summary>
    /// Ctrl+кнопка — то же, что кнопка при пустом выборе: окно планового одалживания по
    /// названиям. Промежуточного окна, как у обмена, здесь нет, и обход предка не нужен.
    /// </summary>
    public override bool RunManualEntry() => RunSelectionAction(System.Array.Empty<DataRowView>());

    // ==================== ВТОРАЯ КНОПКА: «ВЗЯТЬ В ДОЛГ» ====================
    //
    // Та же дыра, что была у получения, и закрывается так же (замысел пользователя). Со СВОИМ
    // субъектом взятие в долг оформляют из его базы: там это «Дать в долг», и обе половины
    // ложатся сами. У ЧУЖОГО его базы нет, а без синхронизации нет и накладной — значит,
    // записать взятое можно только у себя, отсюда же.

    public override string SecondActionText => "Взять в долг";   // прежде «Попросить в долг» (решение пользователя, 09.10.2026)

    public override bool ShowSecondAction => true;

    public override string SecondActionTooltip
        => "Записать объект, взятый в долг у выбранного контрагента (Ctrl – пустое окно)";

    /// <summary>
    /// Взять в долг – только у ЧУЖОГО, по тем же причинам, что и «Выбрать для получения»
    /// (см. TransferObjectsViewModel): своя запись.
    /// Кнопка горит всегда (решение пользователя, 22.09.2026), не «чужой» – сообщение при нажатии.
    /// </summary>
    private bool ForeignCounterparty
        => _counterpartyId != 0 && !Repo.IsOwnSubject(_counterpartyId);

    /// <summary>
    /// Перейти к взятию в долг. Выбранные объекты — ОБРАЗЦЫ (название и числа), а не предмет
    /// операции: берём-то чужую вещь; сколько выделили, столько и загружается. Ctrl либо
    /// пустой выбор — окно с чистого листа.
    /// </summary>
    public override bool RunSecondSelectionAction(IReadOnlyList<DataRowView> rows, bool blank)
    {
        if (RejectSelfCounterparty()) return false;
        if (_counterpartyId == 0 || CounterpartyGone())
        {
            ShowMissingSubject("Выберите контрагента-заимодавца.");
            return false;
        }

        if (!ForeignCounterparty)
        {
            // Между своими одалживания нет вовсе (решение пользователя, 12.10.2026) – прежний совет «сделайте его текущим и
            // одолжите» снят.
            ShowOffSelection("Взять объекты в долг можно только у «чужого» контрагента или работника.");
            return false;
        }

        if (!blank && RejectSampleSubjects(rows))
        {
            return false;
        }

        // Окна ввода по названиям строятся в области чтения – одним соединением (18.10.2026).
        ManualExchangeViewModel manual;
        using (Repo.ReadMemo())
        {
            manual = new ManualExchangeViewModel(Repo, AppState, Dialog, _shell,
                _counterpartyId, _counterpartyName, borrow: true,
                samples: blank ? null : TransferObjectsViewModel.SamplesFrom(rows));
        }

        if (_shell.ShowModal(manual) != true)
        {
            return false;
        }

        Load();
        return true;
    }

    /// <summary>Провести одалживание: наши объекты уходят контрагенту с плановым возвратом.</summary>
    public override bool RunSelectionAction(IReadOnlyList<DataRowView> rows)
    {
        if (_counterpartyId == 0 || CounterpartyGone())
        {
            ShowMissingSubject("Выберите контрагента-заемщика.");
            return false;
        }

        if (OwnSwapRefused())
        {
            return false;
        }

        if (!EnsureSamePlannedKind(rows))
        {
            return false;
        }

        var given = CollectIds(rows);

        // НИЧЕГО НЕ ВЫБРАНО (либо Ctrl+кнопка) → ОДОЛЖИТЬ ПО НАЗВАНИЯМ (решение пользователя):
        // вещь, которой в учёте ещё нет, вписывается названием и одним числом, и одалживание
        // проводится планово — у нас возникает отрицательный объект со сроком, а рядом, в том
        // же блоке, обязательство контрагента вернуть. Прежде здесь был отказ «выберите хотя бы
        // один объект», хотя передача и обмен пустой выбор давно допускали.
        if (given.Count == 0)
        {
            ManualExchangeViewModel manual;
            using (Repo.ReadMemo())
            {
                manual = new ManualExchangeViewModel(Repo, AppState, Dialog, _shell,
                    _counterpartyId, _counterpartyName, lend: true);
            }

            if (_shell.ShowModal(manual) != true)
            {
                return false;
            }

            Load();
            return true;
        }

        // Плановый объект мог уже выбыть — одалживаем то, что от него осталось.
        var targets = ResolveSurvivingTargets(given);
        if (targets is null)
        {
            return false;
        }

        // Потомок мог уйти к другому субъекту — одолжить его текущий субъект не может.
        var owned = KeepOwnedBy(targets, CurrentSubjectId() ?? 0, "одолжить");
        if (owned is null)
        {
            return false;
        }

        given = owned;

        var subjectId = CurrentSubjectId() ?? 0;
        if (subjectId == 0)
        {
            ShowOffSelection("Не определён текущий субъект.");
            return false;
        }

        // Область чтения (07.10.2026): окно при открытии спрашивает одни и те же поля и названия – раз.
        LendOperationViewModel editor;
        using (Repo.ReadMemo())
        {
            editor = new LendOperationViewModel(Repo, Dialog, _shell, subjectId, AppState.CurrentSubjectName,
                _counterpartyId, _counterpartyName, given);
            if (!editor.Load())
            {
                return false;
            }
        }

        if (_shell.ShowModal(editor) != true)
        {
            return false;
        }

        Load();
        return true;
    }
}
