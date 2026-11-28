using AL.Data;

namespace AL.ViewModels;

/// <summary>
/// «СОЕДИНИТЬ» НОВОЙ КНОПКИ «1. ОБЪЕКТЫ» (задание пользователя, 27.10.2026): окно одно на «Собрать в целое» и «Сплавить/Смешать» – кнопка
/// выполнения со списком из двух позиций (<see cref="CanSwitchMode"/>). Смена позиции перестраивает «Станет» по правилам другой операции
/// (название по умолчанию, «Фт», «Сч», предложение величины, номер операции и его умолчания); взятое в «Было», название, вписанное
/// пользователем, и правленные свойства операции и фаз сохраняются.
/// </summary>
public sealed partial class MergeOperationViewModel
{
    /// <summary>Кнопка выполнения – список «Собрать в целое» / «Сплавить/Смешать».</summary>
    public bool CanSwitchMode { get; init; }

    public bool IsMix => _mix;

    /// <summary>Позиции кнопки.</summary>
    public static IReadOnlyList<(bool Mix, string Text)> ModeChoices { get; } = new[]
    {
        (false, "Собрать в целое"),
        (true, "Сплавить/Смешать"),
    };

    /// <summary>Надпись кнопки при <see cref="CanSwitchMode"/> – название позиции.</summary>
    private string ModeText => ModeChoices.First(c => c.Mix == _mix).Text;

    /// <summary>Сменить операцию. false – не сменили (отказ в вопросе о потере структуры либо окно не перечиталось).</summary>
    public bool SwitchMode(bool mix) => SwitchMode(mix, restoring: false);

    internal bool RestoreMode(bool mix) => SwitchMode(mix, restoring: true);

    private bool SwitchMode(bool mix, bool restoring)
    {
        if (mix == _mix && (!restoring || _sourceInfos.Count == BeforeRows.Count))
        {
            return true;
        }

        // Сплавление составного – потеря структуры: тот же вопрос, что в «Сплавить/Смешать» перед окном.
        if (!restoring && mix && _sourceInfos.Any(i => i.Composite)
            && !_dialog.Confirm("Если составной объект расплавить, он навсегда утеряет внутреннюю (составную) структуру. Продолжить?"))
        {
            return false;
        }

        var customName = _nameField is { } n && !string.Equals(n.Value, _defaultName, StringComparison.Ordinal) ? n.Value : null;
        var oldNumber = _mix ? 6 : 2;
        var edited = OperationFields
            .Where(f => !f.IsReadOnly && f.Name != FOpTime && !ReferenceEquals(f, Labour.Field)
                        && !string.Equals(f.Value ?? string.Empty, DefaultOf(oldNumber, f.Name), StringComparison.Ordinal))
            .ToDictionary(f => f.Name, f => f.Value);
        var moment = OperationFields.FirstOrDefault(f => f.Name == FOpTime)?.Value;
        var number = _numberEdited ? _numberField?.Value : null;
        var unit = _unitChosen || _numberEdited ? _unitField?.SelectedUnit : null;
        var amounts = Measures.All.Where(m => _edited[m.Code] && ResultField(m) is { IsReadOnly: false })
            .ToDictionary(m => m, m => ResultField(m)!.Value);
        var properties = _catalogProps.Where(f => !f.IsReadOnly)
            .ToDictionary(f => f.Name, f => f.Value);

        using var fieldsUpdate = _fields.DeferNotifications();
        using var operationUpdate = _operationFields.DeferNotifications();
        using var memo = _repo.ReadMemo();
        var previousMode = _mix;
        _mix = mix;
        if (!LoadCore(preserveSources: true))
        {
            _mix = previousMode;
            return false;
        }

        if (customName is not null && _nameField is not null)
        {
            _nameField.Value = customName;
        }

        foreach (var (measure, value) in amounts)
            if (ResultField(measure) is { IsReadOnly: false } field) field.Value = value;
        foreach (var field in _catalogProps)
            if (!field.IsReadOnly && properties.TryGetValue(field.Name, out var value)) field.Value = value;
        if (unit is not null && _unitField?.UnitItems is { } items)
        {
            // После LoadCore список новый: ComboBox должен получить пункт именно из него.
            _unitField.SelectedUnit = items.FirstOrDefault(i => i.IsSelectable
                && i.Measure == unit.Measure && i.Unit?.Id == unit.Unit?.Id
                && i.IsNewUnit == unit.IsNewUnit);
        }
        if (number is not null && _numberField is not null) _numberField.Value = number;

        foreach (var f in OperationFields)
        {
            if (f.Name == FOpTime && moment is not null)
            {
                f.Value = moment;
            }
            else if (edited.TryGetValue(f.Name, out var v))
            {
                f.Value = v;
            }
        }

        OnPropertyChanged(nameof(IsMix));
        OnPropertyChanged(nameof(HeaderText));
        OnPropertyChanged(nameof(CommitText));
        OnPropertyChanged(nameof(HelpTopic));
        return true;
    }

    /// <summary>Значение умолчания поля операции (фазы – по имени без стороны) – правленое отличается от него.</summary>
    private static string DefaultOf(int opNumber, string fieldName)
        => AL.Services.OperationDefaults.For(opNumber,
            fieldName.Replace(PhaseFieldRule.ExpenseSuffix, string.Empty).Replace(PhaseFieldRule.IncomeSuffix, string.Empty)) ?? string.Empty;
}
