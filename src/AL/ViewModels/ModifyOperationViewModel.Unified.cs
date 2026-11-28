using System.Globalization;
using AL.Data;
using AL.Services;

namespace AL.ViewModels;

/// <summary>
/// «ИЗМЕНИТЬ» НОВОЙ КНОПКИ «1. ОБЪЕКТЫ» (задание пользователя, 27.10.2026): одно окно на «Изменить», «Переместить», «Расплавить»,
/// «Актуализировать», «Выполнить работу» (<see cref="Unified"/>). Кнопка обычная, операцию задаёт сделанное в окне:
///   • один фактический составной (у штучного – 1 шт., у прочих – целый объект) – «Сч» открыт; «Элементарный» – «Расплавить» (заголовок меняется, название по умолчанию –
///     «… расплавленный»; «Вщ» не меняется);
///   • один плановый – момент операции не позже текущего – «Актуализировать» (заголовок меняется); позже – смена срока;
///   • ничего не изменено, вписана «Работа выполнена» – «Выполнить работу»: акт «Начислить труд» орудием поля «Орудие:»;
///   • изменено одно место хранения – «Переместить»; прочее – «Изменить».
/// </summary>
public sealed partial class ModifyOperationViewModel
{
    /// <summary>Окно «Изменить» новой кнопки (см. выше).</summary>
    public bool Unified { get; init; }

    /// <summary>Выбран «Элементарный» у составного – расплавить.</summary>
    public bool IsMelt => Unified && AfterRows.Count == 1 && AfterRows[0].Traits?.Melting == true;

    /// <summary>Один плановый, момент операции не позже текущего – актуализировать.</summary>
    public bool IsActualize => Unified && _sourcePlanned && _sourceIds.Count == 1
        && TryParseDate(Get(FOpTime), out var op) && op <= AppClock.Now;

    // При исполнении минус-план исчезает: вкладка «Станет» остаётся пустой.
    public bool EmptyActualizedAfter => IsActualize && _negativeSource;
    private bool _negativeAmountsActualize;
    private bool _refreshingNegativeMode;
    private Dictionary<Measure, string>? _negativeModifyAmounts;

    private void RefreshNegativePlanMode()
    {
        foreach (var row in BeforeRows) row.Actualizing = IsActualize;
        OnPropertyChanged(nameof(EmptyActualizedAfter));
        OnPropertyChanged(nameof(AfterShowsTable));
        OnPropertyChanged(nameof(AfterShowsForm));
        OnPropertyChanged(nameof(AfterHasNav));
        foreach (var row in AfterRows)
            row.CounterpartyField.IsReadOnly = !_plannedCounterpartyFields.Contains(row.CounterpartyField) || _move || IsActualize;
        if (Unified && _sourcePlanned && TryParseDate(Get(FOpTime), out var moment))
        {
            for (var i = 0; i < AfterRows.Count && i < BeforeRows.Count; i++)
                AfterRows[i].PlannedStatus = IsActualize ? 0
                    : ComplectRow.PlannedCode(true, BeforeRows[i].PlannedStatus is 1 or 2, moment);
        }
        if (!_negativeSource || BeforeRows.Count != 1 || AfterRows.Count != 1 || _refreshingNegativeMode)
        {
            return;
        }

        var before = BeforeRows[0];
        var after = AfterRows[0];
        var measure = Measures.All.First(m => before.Orig.Value(m) < 0m);
        var actualize = IsActualize;
        _refreshingNegativeMode = true;
        var wasAdjusting = _adjusting;
        _adjusting = true;
        try
        {
            if (actualize != _negativeAmountsActualize)
            {
                if (actualize)
                {
                    _negativeModifyAmounts = Measures.All.ToDictionary(m => m, m => after.FieldOf(m).Value);
                    foreach (var m in Measures.All)
                    {
                        after.FieldOf(m).Value = before.FieldOf(m).Value;
                        after.SetLast(m, after.FieldOf(m).Value);
                    }
                }
                else
                {
                    // Частичное исполнение не должно уменьшать весь план при возврате к правке.
                    foreach (var m in Measures.All)
                    {
                        before.FieldOf(m).Value = MergePartRowViewModel.Format(m, before.Orig[m]);
                        after.FieldOf(m).Value = _negativeModifyAmounts?.GetValueOrDefault(m)
                            ?? before.FieldOf(m).Value;
                        after.SetLast(m, after.FieldOf(m).Value);
                    }
                }

                ActiveTab = actualize ? 0 : 1;
                _negativeAmountsActualize = actualize;
            }

            foreach (var m in Measures.All)
            {
                before.FieldOf(m).IsReadOnly = !actualize || m != measure;
                after.FieldOf(m).IsReadOnly = actualize || m != measure;
            }

            // ModifyNegativePlan труда не начисляет; актуализация передаёт его списываемому факту.
            Labour.SetVisible(ShowWorkTime && actualize);
        }
        finally
        {
            _adjusting = wasAdjusting;
            _refreshingNegativeMode = false;
        }
    }

    /// <summary>Заголовок окна новой кнопки по выбранной операции (null – прежний).</summary>
    private string? UnifiedHeader => !Unified ? null
        : IsActualize ? "2. " + Lang.T("Актуализировать объекты")
        : IsMelt ? "2. " + Lang.T("Расплавить объект")
        : null;

    /// <summary>После построения окна: у одного фактического составного открыть «Сч» для плавки; ограничение «1 шт.» – только для штучного.</summary>
    private void AfterLoadUnified()
    {
        if (!Unified || AfterRows.Count != 1 || BeforeRows.Count != 1 || _sourcePlanned || _negativeSource || _hasSubjectSource
            || !BeforeRows[0].Composite
            || (BeforeRows[0].ObjectMeasure?.IsPiece == true && BeforeRows[0].Taken.Qty is not 1)
            || AfterRows[0].Traits is not { } traits)
        {
            return;
        }

        traits.MeltOpen = true;
        traits.MeltChanged += OnMeltChanged;
    }

    /// <summary>
    /// Сменили «Сч»: плавке нужно НОВОЕ название – прежнее заменяется на «… расплавленный»; обратно «Составной» – прежнее возвращается
    /// (если название не правили).
    /// </summary>
    private void OnMeltChanged()
    {
        var row = AfterRows[0];
        var source = _sourceNames.Count > 0 ? _sourceNames[0].Trim() : string.Empty;
        var melted = DefaultObjectName.Melted(source);
        var name = (row.NameField.Value ?? string.Empty).Trim();
        if (IsMelt && string.Equals(name, source, StringComparison.CurrentCultureIgnoreCase))
        {
            row.NameField.Value = melted;
        }
        else if (!IsMelt && string.Equals(name, melted, StringComparison.CurrentCultureIgnoreCase))
        {
            row.NameField.Value = source;
        }

        RefreshHeader();
    }

    private void RefreshHeader()
    {
        var header = HeaderText;
        if (header == _lastHeader)
        {
            return;
        }

        _lastHeader = header;
        OnPropertyChanged(nameof(HeaderText));
        OnPropertyChanged(nameof(HelpTopic));
    }

    /// <summary>«Актуализировать» новой кнопки: плановый объект – фактом (части «Было» – взятое). null – не этот случай.</summary>
    private bool? TryCommitActualize(DateTime regDate, DateTime opTime, string? comment, double addedWork,
        IReadOnlyList<PhaseValueData> expense, IReadOnlyList<PhaseValueData> income, IReadOnlyList<PhaseValueData> operation)
    {
        if (!IsActualize)
        {
            return null;
        }

        try
        {
            if (_negativeSource)
            {
                if (!ValidateBeforeInputs())
                {
                    return false;
                }

                // Taken предназначен для положительных исходных: отрицательное поле читаем по модулю.
                var requested = BeforeRows[0].CancelMagnitude;
                if (requested <= 0m)
                {
                    return Fail(NumericField.GreaterThanZeroMessage, NumberField(BeforeRows[0]));
                }
                _repo.ActualizeNegativePlan(_sourceIds[0], out var missing, requested, opTime, comment, expense, operation, addedWork);
                if (missing)
                {
                    _dialog.ShowMessage("Парный плановый объект у контрагента не найден: актуализирована только ваша сторона.");
                }

                return true;
            }

            var before = BeforeRows[0];
            var result = _repo.ActualizeObjectsEdited(new[] { MergePartInput.Of(before.ObjectId, before.IsWhole, before.Taken) },
                regDate, opTime, comment, income, operation, _appStateSubjectId, addedWork, expense);
            if (result.PairMissing)
            {
                _dialog.ShowMessage("Парный плановый объект у контрагента не найден: актуализирована только ваша сторона.");
            }

            return true;
        }
        catch (Exception ex)
        {
            _dialog.ShowError($"Не удалось актуализировать объект. {ex.Message}");
            return false;
        }
    }

    /// <summary>«Расплавить» новой кнопки: составной – в элементарный под новым названием (прежняя запись «Расплавить»).</summary>
    private bool CommitMelt(ModifyObjectInput item, DateTime regDate, DateTime opTime, string? comment, double addedWork,
        IReadOnlyList<PhaseValueData> expense, IReadOnlyList<PhaseValueData> income, IReadOnlyList<PhaseValueData> operation,
        IReadOnlyCollection<string> createdNames)
    {
        if (string.Equals((item.Name ?? string.Empty).Trim(), _sourceNames[0].Trim(), StringComparison.CurrentCultureIgnoreCase))
        {
            AfterRows[0].NameField.Invalid = true;
            ShowRecord(0, tab: 1);
            _dialog.ShowMessage("При расплавлении объект получает новое название.");
            return false;
        }

        var values = item.Amounts;
        _repo.RemeltObject(_sourceIds[0], item.Name!.Trim(), values.Sum, regDate, opTime, comment,
            expense, income, operation, createdNames, values.Mass, addedWork, values.Qty, resultValues: values);
        return true;
    }

    /// <summary>
    /// «Выполнить работу» новой кнопки: ничего не изменено, вписана «Работа выполнена» – один акт «Начислить труд»: орудие – выбранное в
    /// поле «Орудие:» (LabourTool), иначе объект-субъект текущего субъекта; предметы – объекты окна (поровну по названиям).
    /// </summary>
    private bool CommitWork(double hours, DateTime regDate, DateTime opTime, string? comment,
        IReadOnlyList<PhaseValueData> expense, IReadOnlyList<PhaseValueData> income, IReadOnlyList<PhaseValueData> operation)
    {
        var subjectId = _appStateSubjectId;
        var toolId = LabourTool.EffectiveObjectId is int chosen && _repo.FindLiveSuccessor(chosen) is int live ? live
            : _repo.LiveSubjectObject(subjectId);
        if (toolId is null)
        {
            _dialog.ShowMessage("Не найдено орудие: выберите его в поле «Орудие:».");
            return false;
        }

        if (_sourceIds.Contains(toolId.Value))
        {
            _dialog.ShowMessage("Один и тот же объект нельзя сделать и орудием, и предметом труда.");
            return false;
        }

        var infos = _repo.GetObjectsInfo(_sourceIds);
        var shares = AmortizationRules.Distribute(hours,
            infos.Select(i => (i.Name, AmortizationRules.MeasureOf(i.Amounts))).ToList());
        var side = new ExchangeSideInput(regDate, opTime, comment, expense, income, operation);
        _repo.PerformWork(new WorkDoneInput(subjectId, new[] { new WorkToolInput(toolId.Value, hours) }, _sourceIds,
            Array.Empty<WorkPayment>(), side, opTime < regDate ? opTime : regDate), shares);
        return true;
    }

    /// <summary>Изменено только место хранения (название, числа, Пв/Ов, прочие свойства – прежние).</summary>
    private bool PlaceOnlyChanged()
    {
        var any = false;
        for (var i = 0; i < AfterRows.Count && i < BeforeRows.Count; i++)
        {
            var a = AfterRows[i];
            var b = BeforeRows[i];
            if (!string.Equals((a.NameField.Value ?? string.Empty).Trim(), (b.NameField.Value ?? string.Empty).Trim(),
                    StringComparison.OrdinalIgnoreCase)
                || Measures.All.Any(m => ParseNum(a.FieldOf(m).Value) != ParseNum(b.FieldOf(m).Value))
                || (ShowWorkTime && (ParseNum(a.ConsumedField.Value) != ParseNum(b.ConsumedField.Value)
                                     || ParseNum(a.SpentField.Value) != ParseNum(b.SpentField.Value))))
            {
                return false;
            }

            foreach (var f in a.CatalogProps)
            {
                var was = b.CatalogProps.FirstOrDefault(x => x.Name == f.Name)?.Value;
                if (string.Equals((f.Value ?? string.Empty).Trim(), (was ?? string.Empty).Trim(), StringComparison.Ordinal))
                {
                    continue;
                }

                if (!_catalog.IsPlaceField(f.Name))
                {
                    return false;
                }

                any = true;
            }
        }

        return any;
    }

    /// <summary>Текущий субъект: выбранный в сеансе, иначе по имени.</summary>
    private int _appStateSubjectId => _appState.CurrentSubjectId
        ?? (_repo.FindId("Справочник субъектов", "Имя", _appState.CurrentSubjectName) is { } f and not DBNull
            ? Convert.ToInt32(f, CultureInfo.InvariantCulture) : 0);
}
