using System.Data;
using AL.Data;
using AL.Services;

namespace AL.ViewModels;

/// <summary>
/// «Операции → Обменять», второй экран: объекты контрагента, из которых выбираются
/// получаемые. Выбор может остаться пустым — тогда речь о плановом обмене (объекты
/// вписываются руками в следующем окне). По кнопке открывается окно операции с ярлыками
/// «Было»/«Стало».
///
/// ⚠️ ОТКРЫВАЕТСЯ ТОЛЬКО ДЛЯ СВОЕГО КОНТРАГЕНТА, и контрагент приходит сюда ГОТОВЫМ — его
/// называют в первом окне (решение пользователя). Прежде этот экран сам спрашивал контрагента
/// и оказался лишним: у своего он сливался со следующим окном, а у чужого не показывал ничего
/// (учёт чужого ведётся в его базе, объектов его здесь нет). С чужим первое окно ведёт прямо
/// к окну предложения.
/// </summary>
public sealed class ExchangeReceiveViewModel : CurrentObjectsViewModel
{
    private readonly IShellHost _shell;
    private readonly IReadOnlyList<int> _given;

    private int _counterpartyId;
    private string _counterpartyName = string.Empty;

    public ExchangeReceiveViewModel(IReferenceRepository repo, IAppState appState, IDialogService dialog,
        IShellHost shell, IReadOnlyList<int> given, int counterpartyId, string counterpartyName)
        : base(repo, appState, dialog)
    {
        _shell = shell;
        _given = given;

        // КОНТРАГЕНТ ПРИХОДИТ ГОТОВЫМ, из первого окна: там его и называют. Своего окна для
        // выбора у обмена больше нет — оно оказалось лишним (решение пользователя).
        _counterpartyId = counterpartyId;
        _counterpartyName = counterpartyName;
    }

    public override string Title => "11. Обменять";

    /// <summary>
    /// ОКНО ОТКРЫВАЕТСЯ ТОЛЬКО ДЛЯ СВОЕГО КОНТРАГЕНТА и только с уже названным: у чужого
    /// объектов в нашей базе нет вовсе, и первое окно ведёт прямо к предложению.
    /// Строки выбора контрагента здесь нет — он выбран раньше.
    /// </summary>
    public override string HeaderText
        => Step(2, AL.Services.Lang.T("Выбрать объекты для получения"));

    /// <summary>
    /// ОТБОР ЗАПЕРТ НА ФАКТИЧЕСКИХ (решение пользователя) — и у своего контрагента, и у чужого.
    /// Получают то, что есть.
    ///
    /// ⚠️ Прежде принимались и ПЛАНОВЫЕ объекты контрагента: такой объект авто-удалялся у него,
    /// а между субъектами писалась плановая пара (см. ExchangePlannedCore). Теперь они в списке
    /// не показываются — то же правило, что в «Передать».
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

    public override string MergeActionText => "Выбрать для получения";

    public override string MergeActionTooltip =>
        "Перейти к операции обмена (двусторонний: нужны и передаваемые, и получаемые объекты)";

    /// <summary>Строки выбора контрагента здесь нет: он назван в первом окне.</summary>
    public override bool ShowCounterpartyBar => false;

    /// <summary>Экран встроенный (оверлей): показывает надпись и поля сам.</summary>
    public override bool ShowEmbeddedHeader => true;

    public override bool ShowBackButton => true;

    /// <summary>Вернуться к выбору передаваемых объектов.</summary>
    public override void GoBack() => _shell.CloseModal(false);

    public override string CounterpartyName => _counterpartyName;

    /// <summary>Список показывает объекты контрагента: он назван в первом окне.</summary>
    protected override object? SubjectFilterId() => _counterpartyId == 0 ? null : _counterpartyId;

    /// <summary>План с фактом в одном выборе – кнопка притушена, в правом меню действия нет (11.10.2026).</summary>
    protected override bool SamePlannedKindOnly => true;

    /// <summary>Открыть окно операции обмена.</summary>
    public override bool RunSelectionAction(IReadOnlyList<DataRowView> rows)
    {
        // Обмен — это, по сути, две правки «Субъект»: каждый объект порождает потомка
        // своего разряда. Поэтому плановое и фактическое в одном обмене сочетаются
        // свободно; ограничение только внутри стороны: список одного субъекта не может
        // содержать плановые и фактические объекты одновременно.
        if (!EnsureSamePlannedKind(rows))
        {
            return false;
        }

        var taken = ExchangeObjectsViewModel.CollectIds(rows);

        // Выбран плановый объект контрагента, который уже выбыл, — получаем то, что от
        // него осталось. Пустой выбор допустим (только передача).
        if (taken.Count > 0)
        {
            var targets = ResolveSurvivingTargets(taken);
            if (targets is null)
            {
                return false;
            }

            // Потомок мог уйти к третьему субъекту — получить его от контрагента нельзя.
            var owned = KeepOwnedBy(targets, _counterpartyId, "получить");
            if (owned is null)
            {
                return false;
            }

            taken = owned;
        }

        var subjectId = CurrentSubjectId() ?? 0;
        if (subjectId == 0)
        {
            ShowOffSelection("Не определён текущий субъект.");
            return false;
        }

        // Обе стороны ПУСТЫ (выбран только контрагент) → РУЧНОЙ плановый обмен: объекты
        // задаются названиями (их ещё нет в списках). Открываем окно ручного ввода обмена.
        if (_given.Count == 0 && taken.Count == 0)
        {
            // Окно строится в области чтения – одним соединением (18.10.2026).
            ManualExchangeViewModel manual;
            using (Repo.ReadMemo())
            {
                manual = new ManualExchangeViewModel(Repo, AppState, Dialog, _shell,
                    _counterpartyId, _counterpartyName);
            }

            if (_shell.ShowModal(manual) == true)
            {
                Load();
                return true;
            }

            return false;
        }

        // Иначе обмен двусторонний: заполнены должны быть ОБА списка. Односторонняя передача —
        // операция «Передать»; одностороннее получение здесь не регистрируем — его проводит
        // контрагент в своей базе (там это его передача).
        if (_given.Count == 0 || taken.Count == 0)
        {
            Dialog.ShowMessage(
                "Обмен всегда двухсторонний: выберите и передаваемые, и получаемые "
                    + "объекты. При плановом обмене можете не выбирать ничего – укажете "
                    + "предполагаемые к передаче или получению объекты в следующем окне. "
                    + "Для односторонней передачи используйте операцию Передать.");
            return false;
        }

        // Область чтения (07.10.2026): окно при открытии спрашивает одни и те же поля и названия – раз.
        ExchangeOperationViewModel editor;
        using (Repo.ReadMemo())
        {
            editor = new ExchangeOperationViewModel(Repo, Dialog, _shell, subjectId, AppState.CurrentSubjectName,
                _counterpartyId, _counterpartyName, _given, taken);
            if (!editor.Load())
            {
                return false;
            }
        }

        if (_shell.ShowModal(editor) != true)
        {
            return false;
        }

        // Операция выполнена — закрыть экран получения и вернуться к списку передачи.
        _shell.CloseModal(true);
        return true;
    }
}
