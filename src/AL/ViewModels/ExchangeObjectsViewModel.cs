using System;
using System.Collections.Generic;
using System.Data;
using AL.Data;
using AL.Services;
using AL.Views;

namespace AL.ViewModels;

/// <summary>
/// «Операции → Обменять», первый экран: выбор контрагента и наших объектов, которые ему
/// передаются. Устроен как первое окно «Передать» и «Одолжить» — и служит им общим предком:
/// строка контрагента, список наших объектов, нижняя таблица выбора.
///
/// ДАЛЬШЕ ДОРОГИ ДВЕ (решение пользователя): свой контрагент — окно его объектов (что мы
/// получаем взамен), чужой — сразу окно предложения, потому что объектов чужого в нашей базе
/// нет вовсе. Отдельного окна выбора контрагента у обмена БОЛЬШЕ НЕТ: оно оказалось лишним —
/// у своего сливалось со следующим, у чужого не показывало ничего.
/// </summary>
public class ExchangeObjectsViewModel : CurrentObjectsViewModel
{
    protected readonly IShellHost _shell;

    /// <summary>
    /// КОНТРАГЕНТ ВЫБИРАЕТСЯ ЗДЕСЬ ЖЕ, В ПЕРВОМ ОКНЕ, — у всех трёх операций передачи
    /// (решение пользователя). Прежде обмен спрашивал его отдельным окном, и то окно оказалось
    /// лишним: у своего контрагента оно сливалось со следующим, у чужого — не показывало
    /// ничего. Устройство взято у «Одолжить», где так было с самого начала.
    /// </summary>
    protected int _counterpartyId;
    protected string _counterpartyName = string.Empty;

    public ExchangeObjectsViewModel(IReferenceRepository repo, IAppState appState, IDialogService dialog,
        IShellHost shell)
        : base(repo, appState, dialog, shell)
    {
        _shell = shell;

        // Контрагент, выбранный последним в пределах сеанса, подставляется сам.
        var remembered = appState.LastCounterpartyId;
        if (remembered is int id && id != (CurrentSubjectId() ?? 0))
        {
            _counterpartyId = id;
            _counterpartyName = appState.LastCounterpartyName;
        }

        // Текущим субъектом могут сделать самого контрагента — тогда подстановку забываем
        // (см. ForgetCounterpartyIfSelf). Окно живёт до конца работы программы, отписка не нужна.
        appState.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(IAppState.CurrentSubjectId)
                || e.PropertyName == nameof(IAppState.CurrentSubjectName))
            {
                ForgetCounterpartyIfSelf();
            }

            // ЗАПОМНЕННЫЙ КОНТРАГЕНТ СБРОШЕН (очистка базы, см. SystemParametersViewModel) —
            // забываем и здесь: субъекта в базе больше нет.
            if (e.PropertyName == nameof(IAppState.LastCounterpartyId)
                && appState.LastCounterpartyId is null)
            {
                ForgetCounterparty();
            }
        };
    }

    /// <summary>
    /// КОНТРАГЕНТА БОЛЬШЕ НЕТ В БАЗЕ (найдено пользователем, 22.09.2026): его выбрали, затем базу
    /// очистили (или субъекта удалили в справочнике), а окно помнило прежний ID. Несуществующий
    /// субъект читается «своим» (см. IsOwnSubject), и обмен шёл дорогой своего контрагента —
    /// открывалось окно его объектов с требованием выбрать получаемое. Проверяется перед каждым
    /// действием с контрагентом: пропал — забываем его и просим выбрать заново.
    /// </summary>
    protected bool CounterpartyGone()
    {
        if (_counterpartyId == 0 || Repo.GetSubjectById(_counterpartyId) is not null)
        {
            return false;
        }

        ForgetCounterparty();
        if (AppState.LastCounterpartyId is not null)
        {
            AppState.LastCounterpartyId = null;
            AppState.LastCounterpartyName = string.Empty;
        }

        return true;
    }

    private void ForgetCounterparty()
    {
        if (_counterpartyId == 0)
        {
            return;
        }

        _counterpartyId = 0;
        _counterpartyName = string.Empty;
        OnPropertyChanged(nameof(CounterpartyName));
        OnPropertyChanged(nameof(SecondActionEnabled));
        OnPropertyChanged(nameof(SecondActionTooltip));
    }

    /// <summary>
    /// СМЕНИЛСЯ ТЕКУЩИЙ СУБЪЕКТ. Окно живёт всё время работы программы (это пункт меню), а
    /// контрагента подставляет по памяти сеанса — и человек мог сделать текущим субъектом
    /// как раз его. Тогда подстановку забываем: контрагента выберут заново.
    /// </summary>
    private void ForgetCounterpartyIfSelf()
    {
        if (CounterpartyIsSelf(_counterpartyId))
        {
            ForgetCounterparty();
        }
    }

    /// <summary>Панель контрагента показана прямо здесь — отдельного окна для него нет.</summary>
    public override bool ShowCounterpartyBar => true;

    public override string CounterpartyName => _counterpartyName;

    /// <summary>Выбрать контрагента-получателя.</summary>
    public override void PickCounterparty()
    {
        var current = CurrentSubjectId() ?? 0;

        var panel = new SubjectPickPanel(Repo, _shell, Dialog, current);
        if (_shell.ShowModal(panel) != true || panel.ChosenId == 0)
        {
            return;
        }

        _counterpartyId = panel.ChosenId;
        _counterpartyName = panel.ChosenName;

        AppState.LastCounterpartyId = _counterpartyId;
        AppState.LastCounterpartyName = _counterpartyName;

        OnPropertyChanged(nameof(CounterpartyName));

        // Доступность второй кнопки зависит от контрагента («Выбрать для получения» работает
        // только у чужого без синхронизации) — вместе с именем обновляем и её.
        OnPropertyChanged(nameof(SecondActionEnabled));
        OnPropertyChanged(nameof(SecondActionTooltip));
    }

    public override string Title => "11. Обменять";

    /// <summary>
    /// Крайний правый столбец «Контрагент» — тот, перед кем обязательство (или от кого объект
    /// получен). Виден и у фактических объектов: контрагент остаётся у объекта и после
    /// исполнения обещания.
    /// </summary>
    protected override bool ShowCounterparty => true;

    /// <summary>Подпись только в левом меню (заголовок окна и прочее — по <see cref="Title"/>).</summary>
    public override string MenuTitle => "11. Обменять";

    /// <summary>Экран принимает перетаскивание: он умеет работать с выбранными объектами.</summary>
    public override bool AcceptsDroppedObjects => true;

    public override string HeaderText => Step(1, "Выбрать текущие объекты (передача)");

    /// <summary>
    /// ОТБОР ЗАПЕРТ НА ФАКТИЧЕСКИХ (решение пользователя) – и в обмене, и в передаче, и у своих,
    /// и у чужих. Меняют и передают то, что есть.
    ///
    /// ⚠️ Прежде разряд не навязывался: плановый объект можно было передать и обменять – он
    /// авто-удалялся, а между субъектами писалась плановая пара (ExchangePlannedCore). Теперь
    /// такие объекты в списке не показываются и перетаскиванию не поддаются.
    /// </summary>
    protected override int? LockedPlanned => PlannedActual;

    /// <summary>
    /// Экран операции: фильтр всегда от текущего времени. Иначе только что добавленный
    /// объект не попадает в прежнее окно и выглядит пропавшим.
    /// </summary>
    protected override bool RememberFilter => false;

    public override bool IsMergeable => true;


    /// <summary>Выбор сохраняется при возврате из следующего окна.</summary>
    public override bool KeepChosen => true;

    /// <summary>
    /// ПЕРЕТАЩЕННЫЕ ОБЪЕКТЫ ОСТАЮТСЯ ЗДЕСЬ, а не уносят человека дальше сами (замечено
    /// пользователем). Прежде бросок на «Обменять» немедленно открывал второе окно — выбор
    /// контрагента, — и получалось, что человек бросил объекты, а видит пустой экран: ни
    /// того, что он выбрал, ни списка. Со стороны это выглядело так, будто перетаскивание
    /// перестало работать вовсе.
    ///
    /// Теперь оно ведёт себя как у «Передать» и «Одолжить»: объекты ложатся в нижнюю таблицу
    /// выбора, человек их видит и сам решает, когда идти дальше.
    /// </summary>
    public override bool AutoRunAfterChosen => false;

    /// <summary>
    /// «ВЫБРАТЬ ДЛЯ ОБМЕНА», а не «для передачи» (решение пользователя): это первое окно
    /// ОБМЕНА, и передачей оно не занимается — та живёт под своим пунктом меню.
    /// </summary>
    public override string MergeActionText => "Выбрать для обмена";

    public override string MergeActionTooltip =>
        "Перейти к обмену с выбранным контрагентом (Ctrl – вписать объекты вручную)";

    /// <summary>
    /// Ctrl+кнопка — ПУСТОЕ ОКНО ВВОДА (решение пользователя): обменять, передать или
    /// одолжить вещь, которой в учёте ещё нет, — операция при этом плановая. Тот же приём, что
    /// у Ctrl+«Удалить». Наследники («Передать», «Одолжить») признак наследуют.
    /// </summary>
    public override bool SupportsManualEntry => true;

    /// <summary>
    /// ПО Ctrl — СРАЗУ ОКНО ВВОДА, минуя окно объектов контрагента: пустой выбор у своего
    /// контрагента ведёт через него (там ещё можно выбрать, что получить), а Ctrl означает, что
    /// вписывать будут обе стороны. Наследники это переопределяют: у них промежуточного окна нет.
    /// </summary>
    public override bool RunManualEntry()
    {
        if (_counterpartyId == 0 || CounterpartyGone())
        {
            ShowOffSelection("Выберите контрагента.");
            return false;
        }

        var subjectId = CurrentSubjectId() ?? 0;
        if (subjectId == 0)
        {
            ShowOffSelection("Не определён текущий субъект.");
            return false;
        }

        return OpenManualExchange();
    }

    /// <summary>
    /// ОКНО ОБМЕНА ПО НАЗВАНИЯМ — для всех трёх дорог: своему пишется плановая пара, чужому без
    /// синхронизации — только наши половины (см. MirrorlessSkip), чужому с синхронизацией —
    /// предложение (бумага, см. OfferByNames).
    /// </summary>
    private bool OpenManualExchange(IReadOnlyList<ManualExchangeViewModel.Sample>? samples = null)
    {
        var offer = !Repo.IsOwnSubject(_counterpartyId) && Repo.SyncWithCounterparty(_counterpartyId);

        var manual = new ManualExchangeViewModel(Repo, AppState, Dialog, _shell,
            _counterpartyId, _counterpartyName, offer: offer, samples: samples);
        if (_shell.ShowModal(manual) != true)
        {
            return false;
        }

        Load();
        return true;
    }

    /// <summary>
    /// ДАЛЬШЕ ДОРОГИ ДВЕ, и развилка здесь, по контрагенту:
    ///   • СВОЙ — открывается окно его объектов (что получаем взамен). Контрагент там уже не
    ///     спрашивается: он назван здесь;
    ///   • ЧУЖОЙ — окна его объектов не бывает вовсе (учёт ведётся в его базе), и мы сразу
    ///     переходим к окну предложения. Что причитается взамен, назовёт он сам — встречной
    ///     накладной.
    ///
    /// ⚠️ ОТДЕЛЬНОГО ОКНА ВЫБОРА КОНТРАГЕНТА БОЛЬШЕ НЕТ (решение пользователя): оно оказалось
    /// лишним — у своего сливалось со следующим, у чужого не показывало ничего.
    /// </summary>
    public override bool RunSelectionAction(IReadOnlyList<DataRowView> rows)
    {
        if (_counterpartyId == 0 || CounterpartyGone())
        {
            ShowOffSelection("Выберите контрагента.");
            return false;
        }

        if (!EnsureSamePlannedKind(rows))
        {
            return false;
        }

        var given = CollectIds(rows);

        // Выбран плановый объект, который уже выбыл, — передаём то, что от него осталось.
        // Пустой выбор допустим (только получение), поэтому подстановку делаем лишь тогда,
        // когда что-то выбрано.
        if (given.Count > 0)
        {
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

        // ЧУЖОЙ — СРАЗУ К ПРЕДЛОЖЕНИЮ: выбирать его объекты негде и не из чего.
        if (!Repo.IsOwnSubject(_counterpartyId))
        {
            var subjectId = CurrentSubjectId() ?? 0;
            if (subjectId == 0)
            {
                ShowOffSelection("Не определён текущий субъект.");
                return false;
            }

            // ⚠️ БЕЗ СИНХРОНИЗАЦИИ ПЕРЕПИСКИ НЕТ ВОВСЕ, И ПРЕДЛАГАТЬ НЕКОМУ (замысел
            // пользователя). Обмен тогда — ДВА СОБЫТИЯ У СЕБЯ: наше уходит, названное приходит.
            // Оба ложатся в ОДИН блок: действие у человека одно.
            if (!Repo.SyncWithCounterparty(_counterpartyId))
            {
                return ExchangeWithoutSync(given, subjectId);
            }

            // С СИНХРОНИЗАЦИЕЙ — ПРЕДЛОЖЕНИЕ ДОКУМЕНТОМ (решение пользователя 07.09.2026): окно
            // ввода по названиям с двумя списками — что предлагаем и что просим взамен; выбранные
            // объекты входят в него образцами. В учёт при предложении не пишется ничего.
            return OpenManualExchange(given.Count > 0 ? TransferObjectsViewModel.SamplesFrom(rows) : null);
        }

        var receive = new ExchangeReceiveViewModel(Repo, AppState, Dialog, _shell,
            given, _counterpartyId, _counterpartyName);
        var ok = _shell.ShowModal(receive, blocksMenu: false);

        if (ok == true)
        {
            Load();
            return true;
        }

        return false;
    }


    /// <summary>
    /// ОБМЕН С ЧУЖИМ БЕЗ СИНХРОНИЗАЦИИ (замысел пользователя).
    ///
    /// Переписки нет — предлагать некому и ждать нечего. Значит, обмен есть просто ДВА события
    /// в нашем учёте: наше ушло, чужое пришло. Записываются они двумя операциями, но в ОДНОМ
    /// блоке с действием «Обменять»: действие-то у человека одно.
    ///
    /// Окна те же, что и всюду: сперва обычное окно операции (наша половина), следом окно
    /// получения по названиям. Выбранного у контрагента нет и быть не может — его учёт не наш,
    /// — поэтому пришедшее вписывают, а не выбирают.
    ///
    /// ⚠️ ДО КОНЦА НЕ ЗАПИСЫВАЕТСЯ НИЧЕГО (замечено пользователем). Оба окна только СОБИРАЮТ
    /// введённое, а пишет всё разом одна транзакция. Иначе отказ от второго окна оставлял бы
    /// половину обмена — передачу, которой человек не заказывал; а передумать он вправе до
    /// самого конца, и нажать кнопку заново тоже.
    /// </summary>
    private bool ExchangeWithoutSync(IReadOnlyList<int> given, int subjectId)
    {
        // НИЧЕГО НЕ ВЫБРАНО — обе половины вписываются руками, обычным окном обмена: пишутся
        // при этом только НАШИ (см. MirrorlessSkip).
        if (given.Count == 0)
        {
            return OpenManualExchange();
        }

        // ПЕРВОЕ ОКНО — что отдаём. Кнопка там «Дальше»: ничего ещё не совершилось.
        var editor = new ExchangeOperationViewModel(
            Repo, Dialog, _shell, subjectId, AppState.CurrentSubjectName,
            _counterpartyId, _counterpartyName, given, System.Array.Empty<int>())
        {
            DeferWrite = true
        };

        if (!editor.Load() || _shell.ShowModal(editor) != true
            || editor.CollectedGiven is not { } collectedGiven
            || editor.CollectedGiveSide is not { } collectedGiveSide)
        {
            return false;
        }

        // ВТОРОЕ ОКНО — что получено взамен. Кнопка там «Обменять»: обмен состоится по ней.
        var receive = new ManualExchangeViewModel(Repo, AppState, Dialog, _shell,
            _counterpartyId, _counterpartyName, receive: true)
        {
            DeferWrite = true
        };

        if (_shell.ShowModal(receive) != true
            || receive.CollectedItems is not { } received
            || receive.CollectedSide is not { } receivedSide)
        {
            return false; // передумал — в базе не появилось ничего
        }

        try
        {
            Repo.ExchangeWithoutSync(subjectId, _counterpartyId,
                collectedGiven, collectedGiveSide, received, receivedSide,
                AL.Services.UserSettings.Current.MainCurrency);
        }
        catch (System.Exception ex)
        {
            Dialog.ShowError($"Не удалось выполнить обмен.\n{ex.Message}");
            return false;
        }

        Load();
        return true;
    }
    /// <summary>Идентификаторы объектов из строк нижней таблицы выбора.</summary>
    internal static List<int> CollectIds(IReadOnlyList<DataRowView>? rows)
    {
        var ids = new List<int>();
        if (rows is null)
        {
            return ids;
        }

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

            var id = Convert.ToInt32(v);
            if (!ids.Contains(id))
            {
                ids.Add(id);
            }
        }

        return ids;
    }
}
