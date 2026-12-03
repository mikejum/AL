using AL.Data;
using AL.Services;
using CommunityToolkit.Mvvm.ComponentModel;

namespace AL.ViewModels;

/// <summary>
/// Встроенное окно операции «Отменить» (Номер 12). Устроено как «Исправить»: сверху
/// детализация отменяемой операции (стороны «Было»/«Стало» поменяны местами — отмена
/// действует наоборот), внизу два ярлыка. «Операция» — свойства отменяемой операции
/// (только для чтения). «Отмена» — свойства самой операции отмены (комментарий по
/// умолчанию «17 · Комментарий» и поля операции), их заполняет пользователь.
/// </summary>
public sealed partial class UndoOperationViewModel : ObservableObject
{
    public const string FComment = "Комментарий";
    private const string DateFmt = "dd-MM-yyyy HH:mm";

    private readonly IReferenceRepository _repo;
    private readonly IAppState _appState;
    private readonly IDialogService _dialog;
    private readonly IShellHost _shell;
    private readonly int _operationId;

    /// <summary>Блоки цепочки для КАСКАДНОЙ отмены (цель + потомки); null — обычная отмена.</summary>
    private readonly IReadOnlyList<int>? _cascadeBlocks;

    public UndoOperationViewModel(IReferenceRepository repo, IAppState appState, IDialogService dialog,
        IShellHost shell, int operationId, IReadOnlyList<int>? cascadeBlocks = null)
    {
        _repo = repo;
        _appState = appState;
        _dialog = dialog;
        _shell = shell;
        _operationId = operationId;
        _cascadeBlocks = cascadeBlocks;
    }

    public IShellHost Shell => _shell;

    public string HeaderText => "2. Отменить";

    /// <summary>Детализация отменяемой операции (стороны поменяны местами) — только чтение.</summary>
    [ObservableProperty]
    private OperationBreakdownViewModel? _breakdown;

    /// <summary>
    /// Активная вкладка (0/1), ОБЩАЯ для верхней (детализация) и нижней (свойства) таблиц:
    /// переключение ярлыка в одной синхронно переключает другую.
    /// </summary>
    [ObservableProperty]
    private int _activeTabIndex;

    /// <summary>
    /// РАСЧЁТНАЯ ВЫСОТА НИЖНИХ ЯРЛЫКОВ — наибольшая из тех, что они набирали по содержимому.
    /// Живёт здесь, а не в представлении: окно-оверлей пересобирается при показе любого
    /// сообщения и помощи, а высота при этом меняться не должна (см. UndoOperationView).
    /// Не привязка: значением распоряжается только представление.
    /// </summary>
    public double LowerTabsHeight { get; set; }

    /// <summary>При смене вкладки внизу — переставляем ту же сторону в детализации сверху.</summary>
    partial void OnActiveTabIndexChanged(int value)
    {
        if (Breakdown?.Sides is { } sides && value >= 0 && value < sides.Length)
        {
            Breakdown.ActiveSide = sides[value];
        }
    }

    /// <summary>При смене стороны в детализации сверху — переставляем ту же вкладку внизу.</summary>
    private void OnBreakdownPropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(OperationBreakdownViewModel.ActiveSide)
            && Breakdown?.Sides is { } sides)
        {
            var idx = Array.IndexOf(sides, Breakdown.ActiveSide);
            if (idx >= 0)
            {
                ActiveTabIndex = idx;
            }
        }
    }

    /// <summary>Вторая таблица, ярлык «Было» (только чтение): характеристики фаз и операции
    /// ОТМЕНЯЕМОЙ операции (комментарий, поля операции, поля фаз; без полей времени).</summary>
    public List<FieldEntry> BeforeFields { get; } = new();

    /// <summary>Вторая таблица, ярлык «Станет»: пусто — отмена ничего нового не создаёт.</summary>
    public List<FieldEntry> AfterFields { get; } = new();

    /// <summary>Третья таблица (по операции отмены, без ярлыков): время регистрации (только
    /// чтение), время операции (редактируется, не плановое), комментарий (умолчание
    /// «17 · Комментарий») и поля операции отмены. Заполняет пользователь.</summary>
    public List<FieldEntry> CorrectionFields { get; } = new();

    public bool Load()
    {
        OperationCorrectionData data;
        try
        {
            data = _repo.GetOperationCorrection(_operationId);
        }
        catch (Exception ex)
        {
            _dialog.ShowError($"Не удалось прочитать свойства операции. {ex.Message}");
            return false;
        }

        // Детализация — справочно (только чтение), стороны «Было/Стало» поменяны местами.
        Breakdown = new OperationBreakdownViewModel(_repo, _appState, _dialog, _shell, _operationId,
            swapSides: true, futureTense: true)
        {
            IsEmbedded = true,

            // Свойства фаз в ярлыках не показываем: те же поля редактируются ниже.
            ShowPhaseTables = false
        };
        Breakdown.Load();
        // Синхронизация ярлыков верх/низ; по умолчанию — «Было» (там данные отменяемой
        // операции; «Станет» пустой). Курсор при открытии — в третью таблицу (см. OnUndoLoaded).
        Breakdown.PropertyChanged += OnBreakdownPropertyChanged;
        if (Breakdown.Sides is { Length: > 0 } sides)
        {
            Breakdown.ActiveSide = sides[0];
        }
        ActiveTabIndex = 0;

        // Вторая таблица: «Было» — характеристики ОТМЕНЯЕМОЙ операции (только чтение, без
        // времени: комментарий → поля операции → поля фаз); «Станет» — пусто (отмена ничего
        // нового не создаёт).
        BeforeFields.Clear();
        AfterFields.Clear();
        BeforeFields.Add(new FieldEntry { Name = FComment, IsHidden = _repo.IsFieldHidden("Поля операции", "Комментарий"), Value = data.Comment, IsReadOnly = true });

        foreach (var of in _repo.GetOperationFields())
        {
            data.OperationValues.TryGetValue(of.Id, out var value);
            BeforeFields.Add(new FieldEntry { Name = of.Name, Value = value ?? string.Empty, IsReadOnly = true });
        }

        foreach (var phase in data.Phases)
        {
            foreach (var pf in _repo.GetPhaseFields(phase.IsExpense))
            {
                phase.Values.TryGetValue(pf.Id, out var value);
                BeforeFields.Add(new FieldEntry
                {
                    Name = AL.Data.PhaseFieldRule.Named(pf.Name, phase.IsExpense),
                    Value = value ?? string.Empty,
                    IsReadOnly = true
                });
            }
        }

        // «СТАНЕТ» ОСТАЁТСЯ ПУСТЫМ, и это правильно: отмена ничего нового не создаёт.
        //
        // Пробовали поставить туда одну строку «Рабочее время: ?» — по общему правилу «Рв
        // показывается везде». Пользователь отверг: единственная строка на пустом ярлыке
        // выглядит нелепо, а сказать ею было нечего. Пустой ярлык честнее — он и означает
        // «ничего не появится».

        // Ярлык «Операция отмены»: свойства самой операции отмены. Две даты (регистрация
        // и время операции) — операция отмены создаётся и действует сейчас; показываем их
        // (только чтение). Затем комментарий (по умолчанию) и поля операции (пустые).
        CorrectionFields.Clear();
        // ВРЕМЯ — У ЧАСОВ СИСТЕМЫ (см. то же в «Исправить»): при переведённых назад часах
        // отмена с системным временем не проходила проверку «не позже текущего момента».
        var now = AppClock.Now;
        CorrectionFields.Add(RegistrationClock.Track(
            new FieldEntry { Name = "Момент регистрации", Value = now.ToString(DateFmt), IsReadOnly = true }));
        // Время операции отмены РЕДАКТИРУЕМО (можно задать/сместить в прошлое); в будущее нельзя —
        // это сделало бы отмену плановой (проверяется в TryCommit).
        CorrectionFields.Add(new FieldEntry { Name = "Момент операции", Value = now.ToString(DateFmt), IsDate = true, AllowsFutureMoment = () => false });
        CorrectionFields.Add(new FieldEntry
        {
            Name = FComment, IsHidden = _repo.IsFieldHidden("Поля операции", "Комментарий"),
            // «Отменить» — пользовательская операция: умолчание комментария берём из
            // пользовательских умолчаний (17 · Комментарий), запасной текст — заводской, тот же,
            // что ставит очистка. Прежде строка в умолчаниях была, но её никто не читал.
            Value = OperationDefaults.ForComment(17)
        });
        foreach (var of in _repo.GetOperationFields())
        {
            CorrectionFields.Add(new FieldEntry
            {
                Name = of.Name,
                // Умолчание строки «Отменить» (тест пользователя № 28, 14.09.2026): прежде пусто.
                Value = OperationDefaults.For(17, of.Name),
                SourceFieldId = of.Id,
                FieldGroup = "operation", Suggestions = _repo.GetFieldSuggestions(of.Name, null)
            });
        }

        return true;
    }

    /// <summary>Записать отмену. false — не удалось (сообщение уже показано).</summary>
    public bool TryCommit()
    {
        if (!TextLengthRule.Validate(_dialog, CorrectionFields)) return false;
        var undoComment = CorrectionFields
            .FirstOrDefault(f => f.FieldGroup is null && string.Equals(f.Name, FComment, StringComparison.Ordinal))
            ?.Value ?? string.Empty;

        var undoOperationValues = CorrectionFields
            .Where(f => f.FieldGroup == "operation" && f.SourceFieldId is int)
            .Select(f => new PhaseValueData(f.SourceFieldId!.Value, f.Value ?? string.Empty))
            .ToList();

        // Время операции отмены (редактируемое). В будущее нельзя — отмену нельзя делать плановой.
        var timeField = CorrectionFields.FirstOrDefault(f =>
            string.Equals(f.Name, "Момент операции", StringComparison.Ordinal));
        DateTime? operationTime = timeField?.DateValue;
        // После сообщения — курсор в «Момент операции» (общее правило, см. FieldFocus).
        if (timeField is not null && operationTime is null)
        {
            return OperationInputFeedback.Fail(_dialog,
                // Текст — общий для всех операций (решение пользователя, 14.09.2026).
                "Ошибочный формат «Момента операции»: ожидается ДД-ММ-ГГГГ ЧЧ:ММ.", timeField);
        }

        if (operationTime is DateTime opTime && opTime > AppClock.Now)
        {
            return OperationInputFeedback.Fail(_dialog,
                "Отмену нельзя сделать плановой: укажите текущий или прошедший момент.", timeField);
        }

        try
        {
            // Инициатор — тот, кто отменяет (см. то же в «Исправить»).
            _repo.UndoOperation(_operationId, undoComment, undoOperationValues,
                operationTime, _cascadeBlocks, _appState.CurrentSubjectId);
            return true;
        }
        catch (Exception ex)
        {
            _dialog.ShowError($"Не удалось отменить операцию. {ex.Message}");
            return false;
        }
    }

}
