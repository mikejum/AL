using System;
using System.Collections.Generic;
using System.Linq;
using AL.Data;
using AL.Services;
using CommunityToolkit.Mvvm.ComponentModel;

namespace AL.ViewModels;

/// <summary>
/// Встроенное окно операции «Исправить» (Номер 10). Сверху — детализация выбранной
/// операции, она здесь только для справки и не редактируется. Внизу — свойства:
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

    public string HeaderText => "2. " + "Исправить текстовые формулировки";

    /// <summary>Детализация исправляемой операции — справочно, только для чтения.</summary>
    [ObservableProperty]
    private OperationBreakdownViewModel? _breakdown;

    /// <summary>
    /// Активная вкладка «Было(0)/Станет(1)», ОБЩАЯ для верхней (детализация) и нижней
    /// (свойства) таблиц: переключение ярлыка в одной синхронно переключает другую.
    /// </summary>
    [ObservableProperty]
    private int _activeTabIndex;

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
    /// ДО исправления — комментарий, поля операции, поля фаз (без полей времени).</summary>
    public List<FieldEntry> BeforeFields { get; } = new();

    /// <summary>Вторая таблица, ярлык «Станет» (редактируется): те же характеристики, но новые
    /// значения — что запишется. Предзаполнены текущими значениями.</summary>
    public List<FieldEntry> AfterFields { get; } = new();

    /// <summary>Третья таблица (по операции исправления, без ярлыков): время регистрации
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
            _dialog.ShowError($"Не удалось прочитать свойства операции.\n{ex.Message}");
            return false;
        }

        // Детализация — справочно (только чтение).
        //
        // ЯРЛЫК ВЕРХНЕЙ ЧАСТИ — «СТАЛО», А НЕ «СТАНЕТ» (замечание пользователя): наверху показана
        // операция, которую исправляют, — она УЖЕ СОВЕРШЕНА, и её объекты уже стали такими.
        // Будущее время осталось у НИЖНЕЙ таблицы: там правятся значения, которые станут
        // новыми после исправления. Ярлыки синхронизированы, но называются по-разному
        // сознательно: верх говорит о свершившемся, низ — о том, что будет записано.
        Breakdown = new OperationBreakdownViewModel(_repo, _appState, _dialog, _shell, _operationId)
        {
            IsEmbedded = true,

            // Свойства фаз в ярлыках не показываем: те же поля редактируются ниже.
            ShowPhaseTables = false
        };
        Breakdown.Load();
        // Синхронизация ярлыков верх/низ; по умолчанию — ПРАВАЯ сторона: внизу она называется
        // «Станет» (её заполняет пользователь; на неё же встаёт курсор при открытии — см.
        // OnCorrectLoaded), вверху — «Стало», ведь верх показывает уже совершённую операцию.
        Breakdown.PropertyChanged += OnBreakdownPropertyChanged;
        if (Breakdown.Sides is { Length: > 1 } sides)
        {
            Breakdown.ActiveSide = sides[1];
        }
        ActiveTabIndex = 1;

        BeforeFields.Clear();
        AfterFields.Clear();
        _phases.Clear();

        // Вторая таблица: пара «Было» (текущее значение, только чтение) и «Станет» (новое
        // значение, редактируется). БЕЗ полей времени: «Исправить» правит формулировки, а не
        // время. Порядок: комментарий → поля операции → поля фаз.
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

        // Ярлык «Исправление»: свойства самой операции исправления —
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
        CorrectionFields.Add(new FieldEntry { Name = "Момент операции", Value = correctionNow.ToString(DateFmt), IsDate = true });
        CorrectionFields.Add(new FieldEntry
        {
            Name = FComment,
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
            return FieldFocus.Fail(_dialog,
                // Текст — общий для всех операций (решение пользователя, 14.09.2026).
                "Ошибочный формат «Момента операции»: ожидается ДД-ММ-ГГГГ ЧЧ:ММ.", timeField);
        }

        if (operationTime is DateTime opTime && opTime > AppClock.Now)
        {
            return FieldFocus.Fail(_dialog,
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
            _dialog.ShowError($"Не удалось записать исправление.\n{ex.Message}");
            return false;
        }
    }
}
