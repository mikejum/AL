using System.Collections.ObjectModel;
using AL.Data;
using AL.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace AL.ViewModels;

/// <summary>
/// Детализация операции ИСПРАВЛЕНИЯ (Номер 16) — только чтение. По образцу окна «Исправить»,
/// но без нижней таблицы (свойства самой операции исправления) и без правки:
/// сверху — детализация ИСПРАВЛЕННОЙ операции (её объекты и свойства фаз; исправление их не
/// меняет), ниже — свойства операции и фаз «Было»/«Стало» (что именно поправили).
///
/// Кнопки ◄ ► листают операции того же списка «Текущих операций», не возвращаясь в таблицу.
/// Для операции исправления показывается «Было/Стало», для обычной — только детализация.
/// </summary>
public sealed partial class CorrectionDetailViewModel : ObservableObject
{
    private const string FComment = "Комментарий";

    private readonly IReferenceRepository _repo;
    private readonly IAppState _appState;
    private readonly IDialogService _dialog;
    private readonly IShellHost _shell;
    private readonly List<int> _siblings;

    /// <summary>Память области чтения на всё окно (см. LoadFor).</summary>
    private readonly ReadMemoStore _memoStore = new();

    /// <summary>Операция, детализация которой сейчас открыта (из списка «Текущих операций»).</summary>
    private int _currentOpId;

    public CorrectionDetailViewModel(IReferenceRepository repo, IAppState appState, IDialogService dialog,
        IShellHost shell, int fixOperationId, IReadOnlyList<int>? siblings = null)
    {
        _repo = repo;
        _appState = appState;
        _dialog = dialog;
        _shell = shell;
        _currentOpId = fixOperationId;
        _siblings = siblings is { Count: > 0 } ? new List<int>(siblings) : new List<int> { fixOperationId };
    }

    public IShellHost Shell => _shell;

    /// <summary>Операция, детализация которой открыта сейчас (для возврата курсора в список).</summary>
    public int CurrentOperationId => _currentOpId;

    /// <summary>Заголовок: у исправления — «Детализация исправления», у обычной операции — «…операции».</summary>
    [ObservableProperty]
    private string _headerText = "2. Детализация исправления";

    /// <summary>Страница помощи — под текущий вид (исправление / обычная операция).</summary>
    [ObservableProperty]
    private string _helpTopic = "Детализация исправления";

    /// <summary>Показывать таблицу «Было/Стало» (только для операций исправления).</summary>
    [ObservableProperty]
    private bool _hasChanges;

    /// <summary>Детализация показываемой операции (объекты + свойства фаз), только чтение.</summary>
    [ObservableProperty]
    private OperationBreakdownViewModel? _breakdown;

    /// <summary>Активная вкладка нижней таблицы, независимая от верхней детализации.</summary>
    [ObservableProperty]
    private int _activeTabIndex;

    /// <summary>Нижняя таблица, ярлык «Было»: свойства операции и фаз ДО правки.</summary>
    public ObservableCollection<FieldEntry> BeforeFields { get; } = new();

    /// <summary>Нижняя таблица, ярлык «Стало»: те же свойства ПОСЛЕ правки.</summary>
    public ObservableCollection<FieldEntry> AfterFields { get; } = new();

    // ==================== Переход по операциям списка ====================

    private int IndexInList() => _siblings.IndexOf(_currentOpId);

    /// <summary>Место в списке: «3 / 12». Пусто, если операции нет в списке.</summary>
    public string Position
    {
        get
        {
            var i = IndexInList();
            return i < 0 ? string.Empty : $"{i + 1} / {_siblings.Count}";
        }
    }

    public bool CanGoPrev => IndexInList() > 0;

    public bool CanGoNext => IndexInList() is var i && i >= 0 && i < _siblings.Count - 1;

    [RelayCommand]
    private void PrevOperation() => MoveBy(-1);

    [RelayCommand]
    private void NextOperation() => MoveBy(+1);

    private void MoveBy(int step)
    {
        var i = IndexInList();
        if (i < 0)
        {
            return;
        }

        var target = i + step;
        if (target < 0 || target >= _siblings.Count)
        {
            return;
        }

        // Курсор занятости на время пересборки (по клику ◄/►): гаснет, как только отрисовано.
        UiBusy.UntilRendered();

        // ЛИСТАЕМ, ТОЛЬКО ЕСЛИ ПРОЧИТАЛОСЬ. Прежде номер записи и заголовок переходили на новую
        // операцию, а на экране оставалось содержимое прежней: «5 / 12» стояло над чужими
        // объектами. Не прочиталось (база занята, запись повреждена) — остаёмся, где были;
        // о причине сообщает сам LoadFor.
        var prev = _currentOpId;
        _currentOpId = _siblings[target];
        if (!LoadFor(_currentOpId))
        {
            _currentOpId = prev;
            return;
        }

        OnPropertyChanged(nameof(Position));
        OnPropertyChanged(nameof(CanGoPrev));
        OnPropertyChanged(nameof(CanGoNext));
    }

    /// <summary>Загрузить исходную (открытую) операцию. false — не удалось прочитать данные.</summary>
    public bool Load() => LoadFor(_currentOpId);

    /// <summary>Собрать содержимое для операции: исправление — детализация исправленной операции +
    /// «Было/Стало»; обычная операция — только её детализация (таблица «Было/Стало» скрыта).</summary>
    private bool LoadFor(int opId)
    {
        // Область чтения (07.10.2026): обе стороны и уровень операции спрашивают одни и те же поля и названия – раз; память
        // области держит окно – при листании ◄ ► справочное не перечитывается (окно только показывает).
        using var memo = _repo.ReadMemo(_memoStore);
        CorrectionBreakdownData? data;
        try
        {
            data = _repo.GetCorrectionBreakdown(opId);
        }
        catch (Exception ex)
        {
            _dialog.ShowError($"Не удалось прочитать детализацию. {ex.Message}");
            return false;
        }

        // ID операции, объекты которой показываем: у исправления — исправленная операция
        // (исправление объекты не трогает), у обычной — она сама.
        var breakdownOpId = data?.CorrectedOperationId ?? opId;

        // ЛИСТАНИЕ – ТА ЖЕ ДЕТАЛИЗАЦИЯ (решение пользователя, 20.10.2026: верхняя таблица «смаргивала» – детализация создавалась заново,
        // и окно объектов строилось с нуля). Есть прежняя – она перенацеливается на новую операцию, таблицы перезаполняются на месте.
        if (Breakdown is { } shown)
        {
            shown.ShowPhaseTables = data is null;
            shown.ShowOperationLevel = data is null;
            shown.Retarget(breakdownOpId);
            FinishLoad(opId, data, shown);
            return true;
        }

        var breakdown = new OperationBreakdownViewModel(_repo, _appState, _dialog, _shell, breakdownOpId)
        {
            IsEmbedded = true,

            // СВОЙСТВА ФАЗ В ЯРЛЫКАХ — только у ОБЫЧНОЙ операции: там они единственное место,
            // где про фазу вообще сказано. У ИСПРАВЛЕНИЯ их место — нижняя таблица «Было/Стало»,
            // и показывать сверху ещё и действующие значения нельзя: открыв старое исправление
            // (за которым было ещё одно), пользователь читал бы сверху сегодняшнее значение, а
            // снизу — то, каким оно было и стало тогда. Три разных числа об одном поле.
            ShowPhaseTables = data is null,

            // УРОВЕНЬ ОПЕРАЦИИ (даты, комментарий, свойства операции) — по тому же правилу,
            // что и свойства фаз: у обычной операции показываем всё, у исправления его место —
            // нижняя таблица «Было/Стало».
            ShowOperationLevel = data is null
        };
        breakdown.Load();
        Breakdown = breakdown;
        FinishLoad(opId, data, breakdown);
        return true;
    }

    /// <summary>Нижняя таблица «Было/Стало», заголовок и ярлык – после того как детализация собрана.</summary>
    private void FinishLoad(int opId, CorrectionBreakdownData? data, OperationBreakdownViewModel breakdown)
    {
        BeforeFields.Clear();
        AfterFields.Clear();
        if (data is not null)
        {
            BuildFields(BeforeFields, data.OldComment, data.OldOperationValues, data.OldPhases);
            BuildFields(AfterFields, data.NewComment, data.NewOperationValues, data.NewPhases);
            HeaderText = "2. Детализация исправления";
            HelpTopic = "Детализация исправления";
        }
        else
        {
            HeaderText = "2. " + DecodedTitle(opId);
            HelpTopic = "Детализация операции";
        }

        HasChanges = data is not null;

        ActiveTabIndex = 0;
    }

    /// <summary>
    /// ЗАГОЛОВОК С РАСШИФРОВКОЙ НОМЕРА ОПЕРАЦИИ: «Детализация: Разделить по количеству,
    /// исполнитель Субъект». Слово «операции» из него убрано (замечено пользователем):
    /// название операции стои́т тут же, следом, и «операции» перед ним было пустым звуком. Номер операции сам по себе ни о чём не говорит, а
    /// исполнителей три — сам субъект, Система (служебная запись) и контрагент.
    ///
    /// Не прочитали операцию (или номер незнакомый) — оставляем прежний короткий заголовок:
    /// заголовок «Детализация операции: , исполнитель » был бы хуже отсутствия расшифровки.
    /// </summary>
    /// <summary>
    /// СДЕЛКА НАЗЫВАЕТСЯ ПО СТОРОНЕ СМОТРЯЩЕГО — и в заголовке тоже. Операция передачи-получения
    /// одна и записана одним номером; отдавшему она «Передать», получившему «Получить». Прежде
    /// заголовок брал имя прямо из записи, и получатель читал «Передать» (замечено
    /// пользователем). Кто отдавал, узнаётся по расходной фазе: чьи объекты выбыли — тот и отдал.
    /// </summary>
    private int SideNumber(int opId, int stored)
    {
        if (!AL.Services.OperationVerbs.IsTransfer(stored))
        {
            return stored;
        }

        var subjectId = _appState.CurrentSubjectId is int sid
            ? (object)sid
            : _repo.FindId("Справочник субъектов", "Имя", _appState.CurrentSubjectName);
        if (subjectId is null)
        {
            return stored;
        }

        try
        {
            var gave = _repo.Query(
                // «ОТДАЛ» — не только расходная фаза: отрицательный плановый объект в приходе
                // это будущая ПЕРЕДАЧА (обязательство вернуть). Правило то же, что в списке
                // операций (см. CurrentOperationsViewModel.ApplyDealSide).
                "SELECT COUNT(*) FROM (([Группы] g INNER JOIN [Фаза] f ON g.[Фаза] = f.[ID]) "
                + "INNER JOIN [Объекты] o ON g.[Объект] = o.[ID]) "
                + "WHERE f.[Операция] = ? AND o.[Субъект] = ? "
                + "AND (f.[Расход] = True OR (o.[Плановый] = True AND "
                + $"{Measures.AnyNegativeSql("o")}))", // знак – по всем измерителям (этап 6, 02.10.2026)
                new object?[] { opId, subjectId });

            var mine = gave is { Rows.Count: > 0 } && gave.Rows[0][0] is not (null or DBNull)
                && Convert.ToInt32(gave.Rows[0][0]) > 0;

            return mine ? stored : AL.Services.OperationVerbs.Mirror(stored);
        }
        catch
        {
            return stored; // не прочиталось — показываем как записано
        }
    }

    private string DecodedTitle(int opId)
    {
        if (_repo.GetOperationKind(opId) is not { } kind)
        {
            return Lang.T("Детализация операции");
        }

        var sideNumber = SideNumber(opId, kind.Number);
        var name = AL.Services.OperationVerbs.Full(sideNumber);
        if (name.Length == 0)
        {
            return Lang.T("Детализация операции");
        }

        var performer = Lang.T(AL.Services.OperationVerbs.Performer(PerformerCode(kind)));
        return Lang.F("Детализация: {0}, {1}", Lang.T(name), performer);
    }

    /// <summary>
    /// ИСПОЛНИТЕЛЬ ПОД ТОГО, ЧЕЙ УЧЁТ ОТКРЫТ — тем же правилом, что и значок «Тип» в списке
    /// операций (см. CurrentOperationsViewModel.ApplyInitiator): «на стороне» (2) в базе не
    /// хранится никогда, там записан тот, кто операцию сделал. Авто-операция (1) от субъекта
    /// не зависит; инициатор совпал с текущим субъектом — 0, не совпал — 2. У прежних записей
    /// инициатор пуст: оставляем то, что записано.
    ///
    /// ⚠️ СЛУЖЕБНАЯ ЗАПИСЬ — ВСЕГДА «СИСТЕМА», даже если событие затеял контрагент (решение
    /// пользователя: правило должно быть одно на всю Систему). Пробовали читать чужую служебную
    /// как «исполнитель Контрагент» — и тут же разошлись бы надпись и значок «Тип», отбор по
    /// исполнителю и правило «служебные прячутся». Одним признаком двух вещей не сказать.
    /// </summary>
    private int PerformerCode((int Number, int Creation, int? Initiator) kind)
    {
        if (kind.Creation == 1 || kind.Initiator is not int initiator)
        {
            return kind.Creation;
        }

        var subjectId = _appState.CurrentSubjectId is int sid
            ? sid
            : _repo.FindId("Справочник субъектов", "Имя", _appState.CurrentSubjectName);

        // Текущий субъект не определён — сказать «на стороне» не о чем: оставляем записанное.
        return subjectId is null or DBNull
            ? kind.Creation
            : (System.Convert.ToInt32(subjectId) == initiator ? 0 : 2);
    }

    /// <summary>Собрать список свойств (комментарий → поля операции → поля фаз) для одной стороны
    /// среза («Было» или «Стало»); все — только чтение.</summary>
    private void BuildFields(ObservableCollection<FieldEntry> target, string comment,
        IReadOnlyDictionary<int, string> operationValues, IReadOnlyList<CorrectionPhaseSnapshot> phases)
    {
        target.Add(new FieldEntry { Name = FComment, Value = comment ?? string.Empty, IsReadOnly = true,
            IsHidden = _repo.IsFieldHidden("Поля операции", "Комментарий") });

        foreach (var of in _repo.GetOperationFields())
        {
            operationValues.TryGetValue(of.Id, out var value);
            target.Add(new FieldEntry { Name = of.Name, Value = value ?? string.Empty, IsReadOnly = true });
        }

        foreach (var phase in phases)
        {
            foreach (var pf in _repo.GetPhaseFields(phase.IsExpense))
            {
                phase.Values.TryGetValue(pf.Id, out var value);
                target.Add(new FieldEntry
                {
                    Name = AL.Data.PhaseFieldRule.Named(pf.Name, phase.IsExpense),
                    Value = value ?? string.Empty,
                    IsReadOnly = true
                });
            }
        }
    }
}
