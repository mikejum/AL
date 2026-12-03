using AL.Data;
using AL.Services;
using CommunityToolkit.Mvvm.ComponentModel;

namespace AL.ViewModels;

/// <summary>
/// Текстовый режим стандартного окна «Исправить» (операция 16). Сверху — объекты
/// выбранной операции, только для просмотра. Внизу — свойства:
/// комментарий, пользовательские поля операции и поля каждой её фазы, заполненные
/// действующими значениями и доступные для правки.
///
/// Числа и объекты не трогаются: исправляются только текстовые свойства.
/// </summary>
public sealed partial class CorrectOperationViewModel : ObservableObject
{
    public const string FComment = "Комментарий";
    private const string DateFmt = "dd-MM-yyyy HH:mm";

    private readonly IReferenceRepository _repo;
    private readonly IAppState _appState;
    private readonly IDialogService _dialog;
    private readonly IShellHost _shell;
    private readonly int _operationId;

    /// <summary>Фазы в том же порядке, в каком построены поля (для сборки результата).</summary>
    private readonly List<PhaseCorrectionInfo> _phases = new();

    public CorrectOperationViewModel(IReferenceRepository repo, IAppState appState, IDialogService dialog,
        IShellHost shell, int operationId)
    {
        _repo = repo;
        _appState = appState;
        _dialog = dialog;
        _shell = shell;
        _operationId = operationId;
    }

    public IShellHost Shell => _shell;
    internal IDialogService Dialog => _dialog;

    public string HeaderText => "2. Исправить";

    /// <summary>Детализация исправляемой операции — справочно, только для чтения.</summary>
    [ObservableProperty]
    private OperationBreakdownViewModel? _breakdown;

    /// <summary>Снимок текстовых свойств до исправления.</summary>
    public List<FieldEntry> BeforeFields { get; } = new();

    /// <summary>Текстовые свойства нижней таблицы: новые
    /// значения — что запишется. Предзаполнены текущими значениями.</summary>
    public List<FieldEntry> AfterFields { get; } = new();

    /// <summary>Одна нижняя таблица стандартного редактора: исходные даты заперты, текст доступен.</summary>
    public List<FieldEntry> EditorFields { get; } = new();

    /// <summary>Сворачиваемые свойства самой записи исправления: время регистрации
    /// (только чтение), время операции (редактируется, не плановое), комментарий и поля
    /// операции исправления. Заполняет пользователь.</summary>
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

        // Стандартный редактор показывает те же объекты под «Было/Станет», но не даёт их менять.
        Breakdown = new OperationBreakdownViewModel(_repo, _appState, _dialog, _shell, _operationId, futureTense: true)
        {
            IsEmbedded = true,

            // Свойства фаз в ярлыках не показываем: те же поля редактируются ниже.
            ShowPhaseTables = false
        };
        Breakdown.Load();
        BeforeFields.Clear();
        AfterFields.Clear();
        _phases.Clear();

        // Исходный снимок и редактируемый текст. Время исходной операции заперто.
        void AddPair(string name, string? value, int? sourceFieldId, string? group)
        {
            BeforeFields.Add(new FieldEntry { Name = name, Value = value ?? string.Empty, IsReadOnly = true });
            AfterFields.Add(new FieldEntry
            {
                Name = name,
                Value = value ?? string.Empty,
                SourceFieldId = sourceFieldId,
                FieldGroup = group
            });
        }

        AddPair(FComment, data.Comment, null, null);

        foreach (var of in _repo.GetOperationFields())
        {
            data.OperationValues.TryGetValue(of.Id, out var value);
            AddPair(of.Name, value, of.Id, "operation");
        }

        foreach (var phase in data.Phases)
        {
            _phases.Add(phase);

            // Приставка стороны не нужна: названия полей приходной и расходной фаз
            // и так уникальны — совпадать им не даёт справочник.
            foreach (var pf in _repo.GetPhaseFields(phase.IsExpense))
            {
                phase.Values.TryGetValue(pf.Id, out var value);
                AddPair(AL.Data.PhaseFieldRule.Named(pf.Name, phase.IsExpense),
                    value, pf.Id, $"phase:{phase.PhaseId}");
            }
        }

        var moments = _repo.GetOperationMoments(_operationId);
        EditorFields.Clear();
        EditorFields.Add(new FieldEntry { Name = "Момент регистрации", IsReadOnly = true, IsDate = true,
            Value = (moments.Registered ?? data.RegistrationDate).ToString(DateFmt) });
        EditorFields.Add(new FieldEntry { Name = "Момент операции", IsReadOnly = true, IsDate = true,
            Value = (moments.Moment ?? data.OperationTime).ToString(DateFmt) });
        EditorFields.AddRange(AfterFields);

        // Дополнительный блок: свойства самой операции исправления —
        // комментарий (по умолчанию) и поля операции (пустые). Заполняет пользователь.
        CorrectionFields.Clear();
        // ВРЕМЯ БЕРЁМ У ЧАСОВ СИСТЕМЫ (AppClock), а не у Windows: часы Системы пользователь
        // вправе перевести («Параметры системы»), и все прочие окна операций живут по ним.
        // Прежде «Момент операции» подставлялся системным временем, и при переведённых назад
        // часах исправление не проходило вовсе: проверка требует момент не позже текущего.
        var correctionNow = AppClock.Now;
        CorrectionFields.Add(RegistrationClock.Track(
            new FieldEntry { Name = "Момент регистрации", Value = correctionNow.ToString(DateFmt), IsReadOnly = true }));
        // Время операции исправления РЕДАКТИРУЕМО; в будущее нельзя — исправление не бывает
        // плановым (проверяется в TryCommit).
        CorrectionFields.Add(new FieldEntry { Name = "Момент операции", Value = correctionNow.ToString(DateFmt), IsDate = true, AllowsFutureMoment = () => false });
        CorrectionFields.Add(new FieldEntry
        {
            Name = FComment, IsHidden = _repo.IsFieldHidden("Поля операции", "Комментарий"),
            // «Исправить» — пользовательская операция: умолчание комментария берём из
            // пользовательских умолчаний (16 · Комментарий), запасной текст — заводской, тот же,
            // что ставит очистка.
            Value = OperationDefaults.ForComment(16)
        });
        foreach (var of in _repo.GetOperationFields())
        {
            CorrectionFields.Add(new FieldEntry
            {
                Name = of.Name,
                // Умолчание строки «Исправить» (тест пользователя № 28, 14.09.2026): прежде пусто.
                Value = OperationDefaults.For(16, of.Name),
                SourceFieldId = of.Id,
                FieldGroup = "operation", Suggestions = _repo.GetFieldSuggestions(of.Name, null)
            });
        }

        return true;
    }

    /// <summary>Записать исправления. false — не удалось (сообщение уже показано).</summary>
    public bool TryCommit()
    {
        if (!TextLengthRule.Validate(_dialog, BeforeFields, AfterFields, CorrectionFields)) return false;
        // Исправленные значения берём из «Станет» (вторая таблица).
        var comment = AfterFields
            .FirstOrDefault(f => f.FieldGroup is null && string.Equals(f.Name, FComment, StringComparison.Ordinal))
            ?.Value ?? string.Empty;

        var operationValues = AfterFields
            .Where(f => f.FieldGroup == "operation" && f.SourceFieldId is int)
            .Select(f => new PhaseValueData(f.SourceFieldId!.Value, f.Value ?? string.Empty))
            .ToList();

        var phases = new List<PhaseCorrection>();
        foreach (var phase in _phases)
        {
            var group = $"phase:{phase.PhaseId}";
            var values = AfterFields
                .Where(f => f.FieldGroup == group && f.SourceFieldId is int)
                .Select(f => new PhaseValueData(f.SourceFieldId!.Value, f.Value ?? string.Empty))
                .ToList();

            phases.Add(new PhaseCorrection(phase.PhaseId, values));
        }

        var correctionComment = CorrectionFields
            .FirstOrDefault(f => f.FieldGroup is null && string.Equals(f.Name, FComment, StringComparison.Ordinal))
            ?.Value ?? string.Empty;

        var correctionOperationValues = CorrectionFields
            .Where(f => f.FieldGroup == "operation" && f.SourceFieldId is int)
            .Select(f => new PhaseValueData(f.SourceFieldId!.Value, f.Value ?? string.Empty))
            .ToList();

        // Время операции исправления (редактируемое). В будущее нельзя — исправление не бывает плановым.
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
                "Исправление не бывает плановым; укажите текущий или прошедший момент.", timeField);
        }

        try
        {
            // Инициатор — тот, кто исправляет: по нему в списке операций различаются «своя»
            // операция и «на стороне».
            _repo.CorrectOperation(_operationId, comment, operationValues, phases,
                correctionComment, correctionOperationValues, operationTime,
                _appState.CurrentSubjectId);
            return true;
        }
        catch (Exception ex)
        {
            _dialog.ShowError($"Не удалось записать исправление. {ex.Message}");
            return false;
        }
    }
}
