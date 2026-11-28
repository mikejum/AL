using AL.Data;

namespace AL.ViewModels;

/// <summary>
/// ОКНО «ДАННЫЕ», ЯРЛЫК «ЧИСЛОВЫЕ ИЗМЕРИТЕЛИ» (решение пользователя, 13.10.2026): числовые поля – копия «Остатков и оборотов» по
/// «Номинал» включительно, у К, М, О, Д, П – списки единиц (по умолчанию – текущая единица); числа итога – в выбранных единицах.
/// </summary>
public sealed partial class TraceSetupViewModel
{
    private Dictionary<int, ReportUnitPick>? _unitPicks;

    /// <summary>Единицы сохранённого отчёта (ключ измерителя → ключ единицы), пока списки не построены.</summary>
    private IReadOnlyDictionary<string, int>? _pendingUnitIds;

    private Dictionary<int, ReportUnitPick> UnitPicks => _unitPicks ??= BuildUnitPicks();

    private IReadOnlyList<MeasureUnit>? _units;

    /// <summary>
    /// ЕДИНИЦЫ – ОДНИМ ЧТЕНИЕМ НА ОКНО (15.10.2026): прежде их читал каждый список (измерители, Ов, Пв) – четыре чтения и двенадцать
    /// запросов отдельными соединениями при открытии окна.
    /// </summary>
    private IReadOnlyList<MeasureUnit> Units
    {
        get
        {
            if (_units is null)
            {
                try { _units = _repo.GetMeasureUnits(); }
                catch { _units = Array.Empty<MeasureUnit>(); }
            }

            return _units;
        }
    }

    private Dictionary<int, ReportUnitPick> BuildUnitPicks()
    {
        var units = Units;

        var picks = new[] { Measures.Qty, Measures.Mass, Measures.Volume, Measures.Length, Measures.Area, Measures.Time }
            .ToDictionary(m => m.Code, m => new ReportUnitPick(m, units));
        foreach (var pick in picks.Values)
        {
            pick.SelectById(_pendingUnitIds is not null && _pendingUnitIds.TryGetValue(ReportMeasure.Key(pick.Measure), out var id)
                ? id
                : null);
        }

        return picks;
    }

    public ReportUnitPick QtyUnit => UnitPicks[Measures.Qty.Code];

    public ReportUnitPick MassUnit => UnitPicks[Measures.Mass.Code];

    public ReportUnitPick VolumeUnit => UnitPicks[Measures.Volume.Code];

    public ReportUnitPick LengthUnit => UnitPicks[Measures.Length.Code];

    public ReportUnitPick AreaUnit => UnitPicks[Measures.Area.Code];

    /// <summary>Единица «Трудового времени» – ярлык «Время» «Единиц измерения» (как в «Остатках и оборотах»).</summary>
    public ReportUnitPick WorkUnit => UnitPicks[Measures.Time.Code];

    // ===== Ов и Пв – свои списки единиц времени, как в «Остатках и оборотах» (решение пользователя, 14.10.2026) =====

    private ReportUnitPick? _spentUnit, _consumedUnit;

    /// <summary>Единица «Отработанного времени»; ключ в сохранённом отчёте – тот же, что у «Остатков и оборотов».</summary>
    public ReportUnitPick SpentUnit => _spentUnit ??= TimePick(BalanceReportSetupViewModel.SpentUnitKey);

    /// <summary>Единица «Потребленного времени».</summary>
    public ReportUnitPick ConsumedUnit => _consumedUnit ??= TimePick(BalanceReportSetupViewModel.ConsumedUnitKey);

    private ReportUnitPick TimePick(string key)
    {
        var pick = new ReportUnitPick(Measures.Time, Units);
        pick.SelectById(_pendingUnitIds is not null && _pendingUnitIds.TryGetValue(key, out var id) ? id : null);
        return pick;
    }

    /// <summary>
    /// ШАПКИ ЧИСЛОВЫХ СТОЛБЦОВ ИТОГА И ДЕТАЛИЗАЦИИ – как в «Остатках и оборотах» (решение пользователя, 14.10.2026): поле и единица
    /// под ним (выбранная в окне «Данные»; у номинала – «валюта», у стоимости – эталон либо основная валюта).
    /// </summary>
    internal List<TraceColumnHead> ColumnHeads(TraceColumns c)
    {
        static string TextOf(ReportUnitPick? pick) => pick?.Selected?.Text ?? string.Empty;

        var list = new List<TraceColumnHead>();
        foreach (var m in c.Measures)
        {
            list.Add(new TraceColumnHead(m.Short, m.Field,
                m.IsMoney ? AL.Services.Lang.T("валюта") : TextOf(UnitPicks.TryGetValue(m.Code, out var p) ? p : null)));
        }

        foreach (var (m, _) in c.User ?? Array.Empty<(Measure, decimal)>())
        {
            var pick = UserMeasureChoices.Select(u => u.Unit)
                .FirstOrDefault(u => u is not null && ReferenceEquals(u.Measure, m));
            list.Add(new TraceColumnHead(m.Field, m.Field, TextOf(pick)));
        }

        if (c.Cost)
        {
            var standard = (ReportStandard ?? string.Empty).Trim();
            list.Add(new TraceColumnHead(TraceColumns.SumColumn, "Стоимость",
                (standard.Length > 0 ? standard : AL.Services.UserSettings.Current.MainCurrency ?? string.Empty)
                .ToLower(System.Globalization.CultureInfo.CurrentCulture)));
        }

        if (c.Spent)
        {
            list.Add(new TraceColumnHead(TraceColumns.SpentColumn, c.SpentGain ? AL.Data.Labor.SpentShort + GainShort : AL.Data.Labor.SpentColumn, TextOf(SpentUnit)));
        }

        if (c.Consumed)
        {
            list.Add(new TraceColumnHead(TraceColumns.ConsumedColumn, c.ConsumedGain ? AL.Data.Labor.ConsumedShort + GainShort : AL.Data.Labor.ConsumedColumn, TextOf(ConsumedUnit)));
        }

        if (c.Labor)
        {
            list.Add(new TraceColumnHead(TraceColumns.LaborColumn, "Труд", TextOf(WorkUnit)));
        }

        if (c.Names)
        {
            list.Add(new TraceColumnHead(TraceColumns.NamesColumn, BalanceReportViewModel.NameCountField, string.Empty));
        }

        return list;
    }

    /// <summary>Делитель выбранной единицы (основных единиц в одной выбранной).</summary>
    private static decimal RatioOf(ReportUnitPick? pick)
        => pick?.Selected is { } u && u.Unit.Ratio > 0d ? (decimal)u.Unit.Ratio : 1m;

    // ===== Пользовательские измерители (решение пользователя, 14.10.2026; прежде – общая галочка без действия) =====

    private List<UserMeasureChoice>? _userMeasures;

    /// <summary>Отмеченные поля сохранённого отчёта (ключи столбца), пока список не построен.</summary>
    private HashSet<string>? _pendingUserMeasures;

    /// <summary>
    /// ПОЛЬЗОВАТЕЛЬСКИЕ ИЗМЕРИТЕЛИ – КАК В «ОСТАТКАХ И ОБОРОТАХ»: каждое числовое поле объектов – своя галочка и список единиц;
    /// поле заведено – оно в списке, общей галочки нет. Число у находки – записанное у объекта в доле узла.
    /// </summary>
    public IReadOnlyList<UserMeasureChoice> UserMeasureChoices => _userMeasures ??= LoadUserMeasures();

    public bool HasUserMeasures => UserMeasureChoices.Count > 0;

    private List<UserMeasureChoice> LoadUserMeasures()
    {
        var list = new List<UserMeasureChoice>();
        try
        {
            var units = Units;
            foreach (var k in _repo.GetObjectNumericFields())
            {
                var m = _repo.UserMeasureKeyOf(k) is { } key ? Measures.UserOf(key) : null;
                var item = new UserMeasureChoice(k.Category, k.Name)
                {
                    IsChecked = _pendingUserMeasures?.Contains(CharacteristicKey.ColumnKey(k.Category, k.Name)) == true,
                    Unit = m is null ? null : new ReportUnitPick(m, units),
                };
                if (item.Unit is { } pick)
                {
                    pick.SelectById(_pendingUnitIds is not null && _pendingUnitIds.TryGetValue(ReportMeasure.Key(m!), out var id) ? id : null);
                }

                list.Add(item);
            }
        }
        catch
        {
            // не прочиталось – список пуст
        }

        return list;
    }

    /// <summary>Отметить поля сохранённого отчёта (каких полей уже нет – пропускаются).</summary>
    private void CheckUserMeasures(IEnumerable<AL.Services.SavedUserMeasure>? saved)
    {
        _pendingUserMeasures = (saved ?? Enumerable.Empty<AL.Services.SavedUserMeasure>())
            .Select(s => CharacteristicKey.ColumnKey(s.Category, s.Name)).ToHashSet();
        if (_userMeasures is not null)
        {
            foreach (var c in _userMeasures)
            {
                c.IsChecked = _pendingUserMeasures.Contains(CharacteristicKey.ColumnKey(c.Category, c.Name));
            }
        }
    }

    /// <summary>Снять галочки со всех пользовательских измерителей (трудовые связи их притушают, 26.10.2026).</summary>
    private void UncheckUserMeasures()
    {
        _pendingUserMeasures = new HashSet<string>();
        foreach (var c in _userMeasures ?? new List<UserMeasureChoice>())
        {
            c.IsChecked = false;
        }
    }

    /// <summary>Отмеченные поля – для сохранения отчёта.</summary>
    private List<AL.Services.SavedUserMeasure> CheckedUserMeasures()
        => UserMeasureChoices.Where(c => c.IsChecked)
            .Select(c => new AL.Services.SavedUserMeasure { Category = c.Category, Name = c.Name }).ToList();

    /// <summary>Столбцы пользовательских измерителей итога: измеритель поля и делитель выбранной единицы.</summary>
    private List<(Measure M, decimal Ratio)> UserColumns()
        => (_pendingUserMeasures is { Count: > 0 } ? UserMeasureChoices : _userMeasures ?? new List<UserMeasureChoice>()).Where(c => c.IsChecked && c.Unit is not null)
            .Select(c => (c.Unit!.Measure, c.Unit.Selected is { } u && u.Unit.Ratio > 0d ? (decimal)u.Unit.Ratio : 1m)).ToList();

    /// <summary>Выбранные единицы – для сохранения отчёта.</summary>
    private Dictionary<string, int> UnitIds()
    {
        var ids = UnitPicks.Values.Concat(UserMeasureChoices.Select(c => c.Unit).OfType<ReportUnitPick>())
            .Where(p => p.Selected is not null)
            .GroupBy(p => ReportMeasure.Key(p.Measure))
            .ToDictionary(g => g.Key, g => g.First().Selected!.Unit.Id);
        // Снимок не должен зависеть от того, успела ли разметка запросить списки Ов/Пв.
        // Иначе открытие окна выглядит как правка и вызывает вопрос о сохранении.
        foreach (var (key, pick) in new[] { (BalanceReportSetupViewModel.SpentUnitKey, SpentUnit), (BalanceReportSetupViewModel.ConsumedUnitKey, ConsumedUnit) })
        {
            if (pick?.Selected is { } u)
            {
                ids[key] = u.Unit.Id;
            }
            else if (_pendingUnitIds is not null && _pendingUnitIds.TryGetValue(key, out var pending))
            {
                ids[key] = pending;   // список ещё не строился – единица сохранённого отчёта остаётся
            }
        }

        return ids;
    }

    /// <summary>Поставить единицы сохранённого отчёта (нет – текущие).</summary>
    private void ApplyUnitIds(IReadOnlyDictionary<string, int>? ids)
    {
        _pendingUnitIds = ids;
        var picks = (_unitPicks?.Values ?? Enumerable.Empty<ReportUnitPick>())
            .Concat((_userMeasures ?? new List<UserMeasureChoice>()).Select(c => c.Unit).OfType<ReportUnitPick>());
        foreach (var pick in picks)
        {
            pick.SelectById(ids is not null && ids.TryGetValue(ReportMeasure.Key(pick.Measure), out var id) ? id : null);
        }

        _spentUnit?.SelectById(ids is not null && ids.TryGetValue(BalanceReportSetupViewModel.SpentUnitKey, out var s) ? s : null);
        _consumedUnit?.SelectById(ids is not null && ids.TryGetValue(BalanceReportSetupViewModel.ConsumedUnitKey, out var c) ? c : null);
    }

    /// <summary>Делители единиц для итога: основных единиц в одной выбранной.</summary>
    private IReadOnlyDictionary<int, decimal> UnitRatios()
        => UnitPicks.Values.Where(p => p.Selected is not null && p.Selected.Unit.Ratio > 0d)
            .ToDictionary(p => p.Measure.Code, p => (decimal)p.Selected!.Unit.Ratio);

    /// <summary>Величина в единице отчёта.</summary>
    private decimal? InUnit(Measure m, decimal? v)
        => v is decimal d && UnitRatios().TryGetValue(m.Code, out var r) && r != 0m ? d / r : v;

    private IReadOnlyList<CharacteristicKey>? _formulaFields;

    /// <summary>
    /// ЧИСЛОВЫЕ ПОЛЯ ДЕРЕВА ДЛЯ СРАВНЕНИЙ ФОРМУЛ (решение пользователя, 18.10.2026): «Цена» и пользовательские числовые поля объектов.
    /// Измерители в дереве отсутствуют – их вписывают в формулу текстом (AL.Data.TraceOperand).
    /// </summary>
    public IReadOnlyList<CharacteristicKey> FormulaFields
    {
        get
        {
            if (_formulaFields is null)
            {
                var list = new List<CharacteristicKey> { new("Объект", PriceCatalog.Price) };
                try
                {
                    list.AddRange(_repo.GetObjectNumericFields());
                }
                catch
                {
                    // числовых полей нет
                }

                _formulaFields = list;
            }

            return _formulaFields;
        }
    }

    /// <summary>Величины сравнений формул – в единицах и с параметрами окна «Данные» (18.10.2026).</summary>
    private TraceOperandSettings OperandSettings() => new(UnitRatios(), RatioOf(SpentUnit), RatioOf(ConsumedUnit),
        SpentMode == 1, ConsumedMode == 1, CostNow, UseCostWear, AL.Services.UserSettings.Current.MainCurrency, StandardPriceFunc());
}

/// <summary>
/// «СТОИМОСТЬ» – ХАРАКТЕРИСТИКИ КАК В «ОСТАТКАХ И ОБОРОТАХ» (решение пользователя, 13.10.2026): момент цены (современная – на текущий
/// момент, историческая – на момент поступления узла), «за минусом износа (остаточная)», «считать по эталону» (деньги отчёта – эталон;
/// пусто – основная валюта) со значком «Посмотреть цену».
/// </summary>
public sealed partial class TraceSetupViewModel
{
    [CommunityToolkit.Mvvm.ComponentModel.ObservableProperty]
    private bool _useCostWear;

    [CommunityToolkit.Mvvm.ComponentModel.ObservableProperty]
    [CommunityToolkit.Mvvm.ComponentModel.NotifyPropertyChangedFor(nameof(HasReportStandard))]
    private string? _reportStandard = string.Empty;

    public bool HasReportStandard => !string.IsNullOrWhiteSpace(ReportStandard);

    private (IReadOnlyList<StandardChoice> Items, IReadOnlyDictionary<string, string> Currencies)? _standards;

    /// <summary>Эталоны – денежные названия; первая строка пустая – основная валюта.</summary>
    public IReadOnlyList<StandardChoice> Standards => (_standards ??= LoadStandards()).Items;

    private (IReadOnlyList<StandardChoice> Items, IReadOnlyDictionary<string, string> Currencies) LoadStandards()
    {
        var items = new List<StandardChoice> { new(string.Empty, string.Empty) };
        var map = new Dictionary<string, string>(StringComparer.CurrentCultureIgnoreCase);
        try
        {
            foreach (var st in _repo.GetPriceStandards())
            {
                items.Add(new StandardChoice(st.Name, st.Name));
                map[st.Name] = st.Currency;
            }
        }
        catch
        {
            // справочник недоступен – только основная валюта
        }

        return (items, map);
    }

    /// <summary>«Посмотреть цену» эталона (с Ctrl – правка), как в «Остатках и оборотах».</summary>
    [CommunityToolkit.Mvvm.Input.RelayCommand]
    private void OpenStandardPrice()
    {
        if (HasReportStandard)
        {
            (System.Windows.Application.Current?.MainWindow?.DataContext as MainViewModel)?.OpenObjectPrice(
                ReportStandard!.Trim(), edit: System.Windows.Input.Keyboard.Modifiers.HasFlag(System.Windows.Input.ModifierKeys.Control));
        }
    }

    /// <summary>
    /// Цена эталона на момент (делитель стоимости): эталона нет либо он в основной валюте – null (не делим); цены нет – 0 («?»).
    /// </summary>
    private Func<DateTime, decimal?>? StandardPriceFunc()
    {
        var wanted = (ReportStandard ?? string.Empty).Trim();
        if (wanted.Length == 0)
        {
            return null;
        }

        var main = (AL.Services.UserSettings.Current.MainCurrency ?? string.Empty).Trim();
        if ((_standards ??= LoadStandards()).Currencies.TryGetValue(wanted, out var currency)
            && string.Equals(currency.Trim(), main, StringComparison.CurrentCultureIgnoreCase))
        {
            return null;
        }

        var cache = new Dictionary<DateTime, decimal?>();
        return moment =>
        {
            if (!cache.TryGetValue(moment, out var price))
            {
                try
                {
                    price = _repo.GetStandardPrice(wanted, moment);
                }
                catch
                {
                    price = null;
                }

                cache[moment] = price;
            }

            return price;
        };
    }
}
