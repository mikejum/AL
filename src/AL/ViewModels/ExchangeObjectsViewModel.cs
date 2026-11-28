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
        if (remembered is int id)
        {
            _counterpartyId = id;
            _counterpartyName = appState.LastCounterpartyName;
        }

        // Выбранный субъект может стать текущим: допустимость проверяется при выполнении действия.
        appState.PropertyChanged += (_, e) =>
        {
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

    /// <summary>Выбор текущего субъекта разрешён для потребления, прочие действия отказывают с подсветкой поля.</summary>
    protected bool RejectSelfCounterparty()
    {
        if (CounterpartyIsSelf(_counterpartyId))
        {
            ShowMissingSubject(SubjectChoiceRules.SelfOnlyConsumption);
            return true;
        }
        return false;
    }

    /// <summary>Выбранный субъект (0 – не выбран): поле «Субъект:» окна выбора общее на все действия.</summary>
    public int SubjectId => _counterpartyId;

    /// <summary>
    /// ПРИНЯТЬ СУБЪЕКТА, ВЫБРАННОГО В ДРУГОМ ДЕЙСТВИИ того же окна выбора (решение пользователя, 07.10.2026):
    /// поле одно. Годится ли он этому действию (чужой, свой, работник), проверяет, как прежде, запуск действия.
    /// </summary>
    public void AdoptSubject(int id, string name)
    {
        if (id == _counterpartyId)
        {
            return;
        }

        _counterpartyId = id;
        _counterpartyName = name;
        OnPropertyChanged(nameof(CounterpartyName));
        OnPropertyChanged(nameof(SecondActionEnabled));
        OnPropertyChanged(nameof(SecondActionTooltip));
    }

    /// <summary>
    /// КРЕСТИК ОЧИСТКИ ПОЛЯ «СУБЪЕКТ:» (решение пользователя, 27.10.2026): субъект забывается и в памяти сеанса –
    /// поле общее на все действия, прочие окна сделок забывают его вслед (подписка на LastCounterpartyId).
    /// </summary>
    public void ClearSubject()
    {
        ForgetCounterparty();
        if (AppState.LastCounterpartyId is not null)
        {
            AppState.LastCounterpartyId = null;
            AppState.LastCounterpartyName = string.Empty;
        }
    }

    /// <summary>Панель контрагента показана прямо здесь — отдельного окна для него нет.</summary>
    public override bool ShowCounterpartyBar => true;

    public bool RunTemplateGive(IReadOnlyList<NavItemViewModel> actions, IReadOnlyList<DataRowView> rows, GiveKind initial)
        => new GiveFlow(actions, Repo, AppState, Dialog, _shell).Run(_counterpartyId, _counterpartyName, rows, initial);

    public override string CounterpartyName => _counterpartyName;

    /// <summary>Поставить контрагента по объекту-субъекту, перетащенному на поле.</summary>
    public void AdoptSubjectObject(int subjectId, string subjectName)
    {
        _counterpartyId = subjectId;
        _counterpartyName = subjectName;
        AppState.LastCounterpartyId = subjectId;
        AppState.LastCounterpartyName = subjectName;
        OnPropertyChanged(nameof(CounterpartyName));
        OnPropertyChanged(nameof(SecondActionEnabled));
        OnPropertyChanged(nameof(SecondActionTooltip));
    }

    /// <summary>Выбрать контрагента-получателя.</summary>
    public override void PickCounterparty()
    {
        var panel = new SubjectPickPanel(Repo, _shell, Dialog);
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
    ///
    /// СУБЪЕКТ УЖЕ ВЫБРАН – СРАЗУ ВТОРОЕ ОКНО (решение пользователя, 18.10.2026): дополнительного выбора
    /// не требуется, и правое меню ведёт себя как у прочих действий. Не выбран – как прежде, объекты ждут в
    /// нижней таблице, пока его выберут.
    /// </summary>
    public override bool AutoRunAfterChosen => _counterpartyId != 0;

    /// <summary>
    /// СУБЪЕКТ НЕ ВЫБРАН – ПОЛЕ «СУБЪЕКТ:» МИГАЕТ ПРИ ПЕРЕХОДЕ ПРАВЫМ МЕНЮ (решение пользователя, 26.10.2026; прежде – только «Потребить» и
    /// «Выплатить зарплату»): «Передать», «Получить», «Обменять», «Дать в долг», «Взять в долг» – объекты ложатся в нижнюю таблицу, поле
    /// подсказывает, что выбрать дальше.
    /// </summary>
    public override bool FlashesMissingSubject => true;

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
    /// «Ctrl+» у кнопки – там, где ручной ввод есть: «Передать», «Получить», «Обменять», «Дать в долг»,
    /// «Попросить в долг» (решение пользователя, 08.10.2026; у второй кнопки Ctrl тоже открывает пустое окно).
    /// </summary>
    public override bool ShowsCtrlHint => SupportsManualEntry;

    /// <summary>
    /// ОБМЕН И ОДАЛЖИВАНИЕ МЕЖДУ СВОИМИ ЗАПРЕЩЕНЫ (решение пользователя, 12.10.2026): контрагент свой – сообщение, действие не
    /// идёт («Обменять», «Одолжить»; «Передать/Получить» и «Потребить» свои пути переопределяют). Работник – как чужой.
    /// </summary>
    protected bool OwnSwapRefused()
    {
        if (RejectSelfCounterparty()) return true;
        if (_counterpartyId == 0 || !Repo.IsOwnSubject(_counterpartyId))
        {
            return false;
        }

        ShowOffSelection(AL.Data.SubjectSide.OwnSwapRefusal);
        return true;
    }

    /// <summary>
    /// ПО Ctrl — СРАЗУ ОКНО ВВОДА, минуя окно объектов контрагента: пустой выбор у своего
    /// контрагента ведёт через него (там ещё можно выбрать, что получить), а Ctrl означает, что
    /// вписывать будут обе стороны. Наследники это переопределяют: у них промежуточного окна нет.
    /// </summary>
    public override bool RunManualEntry()
    {
        if (_counterpartyId == 0 || CounterpartyGone())
        {
            ShowMissingSubject("Выберите контрагента.");
            return false;
        }

        if (OwnSwapRefused())
        {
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
    /// ОКНО ОБМЕНА ПО НАЗВАНИЯМ: своему пишется плановая пара, чужому — только наши половины (см. MirrorlessSkip);
    /// извещение «чужому» – после записи (DealFlow.SendNew).
    /// </summary>
    private bool OpenManualExchange(IReadOnlyList<ManualExchangeViewModel.Sample>? samples = null)
    {
        // Окна строятся в области чтения – одним соединением (18.10.2026; ввод по названиям 105 → 24 мс); запись – вне её.
        ManualExchangeViewModel manual;
        using (Repo.ReadMemo())
        {
            manual = new ManualExchangeViewModel(Repo, AppState, Dialog, _shell,
                _counterpartyId, _counterpartyName, samples: samples);
        }

        if (_shell.ShowModal(manual) != true)
        {
            return false;
        }

        Load();
        return true;
    }

    /// <summary>План с фактом в одном выборе – кнопка притушена, в правом меню действия нет (11.10.2026).</summary>
    protected override bool SamePlannedKindOnly => true;

    /// <summary>
    /// ДАЛЬШЕ ДОРОГИ ДВЕ, и развилка здесь, по контрагенту:
    ///   • СВОЙ — открывается окно его объектов (что получаем взамен). Контрагент там уже не
    ///     спрашивается: он назван здесь;
    ///   • ЧУЖОЙ — окна его объектов не бывает вовсе (учёт ведётся в его базе): отданное
    ///     собирает окно операции, полученное вписывается названиями (ExchangeWithoutSync).
    ///
    /// ⚠️ ОТДЕЛЬНОГО ОКНА ВЫБОРА КОНТРАГЕНТА БОЛЬШЕ НЕТ (решение пользователя): оно оказалось
    /// лишним — у своего сливалось со следующим, у чужого не показывало ничего.
    /// </summary>
    public override bool RunSelectionAction(IReadOnlyList<DataRowView> rows)
    {
        if (_counterpartyId == 0 || CounterpartyGone())
        {
            ShowMissingSubject("Выберите контрагента.");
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

            // ОБМЕН С ЧУЖИМ – ДВА СОБЫТИЯ У СЕБЯ: наше уходит, названное приходит, одним блоком (замысел пользователя).
            // Переписки нет; при обмене извещениями отданное уходит извещением после записи (DealFlow.SendNew).
            return ExchangeWithoutSync(given, subjectId);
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

        var replay = TemplateReplay.Pending;
        var receiptFirst = replay?.Sample.ExchangeReceiptFirst == true;
        ExchangeOperationViewModel editor;
        ManualExchangeViewModel receive;
        using (Repo.ReadMemo())
        {
            editor = new ExchangeOperationViewModel(
                Repo, Dialog, _shell, subjectId, AppState.CurrentSubjectName,
                _counterpartyId, _counterpartyName, given, System.Array.Empty<int>())
            {
                DeferWrite = true,
                FinalCommit = receiptFirst
            };
            if (!editor.Load())
            {
                return false;
            }

            receive = new ManualExchangeViewModel(Repo, AppState, Dialog, _shell,
                _counterpartyId, _counterpartyName, receive: true, allowCounterpartyChange: true)
            {
                DeferWrite = true,
                ContinueExchange = receiptFirst
            };
        }

        bool ShowGiven() => _shell.ShowModal(editor) == true
            && editor.CollectedGiven is not null && editor.CollectedGiveSide is not null;
        bool ShowReceived() => _shell.ShowModal(receive) == true
            && receive.CollectedItems is not null && receive.CollectedSide is not null;

        bool ShowFirst() => receiptFirst ? ShowReceived() : ShowGiven();
        bool ShowSecond() => receiptFirst ? ShowGiven() : ShowReceived();

        // Шаблон уже содержит обе половины. Первую заполняем без показа, чтобы её можно было
        // открыть по «Назад» и поправить. Проверяем её перед записью, даже если не открывали.
        if (replay is not null)
        {
            TemplateReplay.PassBefore(editor);
            TemplateReplay.PassBefore(receive);
        }

        try
        {
            var firstConfirmed = false;
            if (replay is null)
            {
                if (!ShowFirst())
                {
                    return false;
                }

                firstConfirmed = true;
                receive.TemplateName = editor.TemplateName;
            }

            while (true)
            {
                if (ShowSecond() && (firstConfirmed || (receiptFirst ? receive.TryCommit() : editor.TryCommit())))
                {
                    break;
                }

                if (replay is null)
                {
                    return false;
                }

                Repo.DiscardStaged();
                if (receiptFirst)
                {
                    receive.TemplateName = editor.TemplateName;
                }
                else
                {
                    editor.TemplateName = receive.TemplateName;
                }

                if (!ShowFirst())
                {
                    return false;
                }

                firstConfirmed = true;
                if (receiptFirst)
                {
                    editor.TemplateName = receive.TemplateName;
                }
                else
                {
                    receive.TemplateName = editor.TemplateName;
                }
            }

            // «Работа выполнена» окна полученного – на полученное (решение пользователя, 04.10.2026), в транзакции обмена вместе
            // с отложенными окном полученного названиями (решение пользователя, 08.10.2026: всё действие – одной транзакцией).
            Repo.StageReceivedWork(subjectId, receive.CollectedWork, receive.Labour.ToolId);
            using var labourToolScope = editor.Labour.UseTool();
            Repo.ExchangeWithoutSync(subjectId, _counterpartyId,
                editor.CollectedGiven!, editor.CollectedGiveSide!, receive.CollectedItems!, receive.CollectedSide!,
                AL.Services.UserSettings.Current.MainCurrency, givenWork: editor.GivenWork,
                receivedFromCounterpartyId: receive.CollectedCounterpartyId);
            var template = receiptFirst ? editor.DeferredTemplate : receive.DeferredTemplate;
            template.Complete(exchangeReceiptFirst: receiptFirst);
        }
        catch (System.Exception ex)
        {
            Dialog.ShowError($"Не удалось выполнить обмен. {ex.Message}");
            return false;
        }
        finally
        {
            Repo.DiscardStaged();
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
