using System.Data;
using AL.Data;
using AL.Services;

namespace AL.ViewModels;

/// <summary>
/// ОБРАЗЧИК «ЧИСЛО + ЕД.» (просьба пользователя, 04.10.2026; только «Текущие объекты»): вместо столбцов измерителей –
/// «Число» и «Ед.» – выпадающий список для ПРОСМОТРА (база не меняется, пересчёт – только на экране). С 05.10.2026 –
/// в ЕДИНИЦАХ ИЗМЕРЕНИЯ (решение пользователя): по умолчанию – единица названия (которой его добавляли последний раз),
/// иначе основная единица формата; в списке – все единицы своего формата (у номинала – валюты названия) и единицы
/// форматов, в которые величину можно получить: записанная у объекта, коэффициент названия, цена (основная валюта).
/// </summary>
public static class NumberUnitPreview
{
    /// <summary>Служебные столбцы таблицы списка (двойное подчёркивание – не в выгрузку).</summary>
    public const string NumberColumn = "__Число";
    public const string UnitColumn = "__Ед";
    public const string ChoicesColumn = "__ЕдВарианты";

    /// <summary>Режим включён (в программе – всегда; выключают только тесты прежнего вида).</summary>
    public static bool Enabled
    {
        get => UserSettings.Current.NumberUnitMode;
        set => UserSettings.Current.NumberUnitMode = value;
    }

    /// <summary>Есть ли в таблице столбцы образчика (по ним представление строит «Число» и «Ед.»).</summary>
    public static bool IsPrepared(DataTable? dt) => dt is not null && dt.Columns.Contains(ChoicesColumn);

    /// <summary>
    /// Варианты показа одной строки: подпись → величина.
    /// ПО ТРЕБОВАНИЮ (замер, 09.10.2026): список «Ед.» нужен, лишь когда его раскрыли (или видимая строка спрашивает, есть ли
    /// выбор), а строился для каждой записи – на 50 000 объектов 1,8 с при каждом показе окна. Теперь строится при первом
    /// обращении; показанное «Число» в «Ед.» считается сразу и без него.
    /// </summary>
    public sealed class UnitChoices
    {
        /// <param name="canChoose">Выбор заведомо есть (у своего формата не одна единица) – видимой строке не нужно строить список,
        /// чтобы показать галочку.</param>
        internal UnitChoices(Action<UnitChoices>? build = null, bool canChoose = false)
        {
            _build = build;
            _canChoose = canChoose;
        }

        private readonly bool _canChoose;

        private Action<UnitChoices>? _build;
        private readonly List<string> _labels = new();
        private readonly List<string> _items = new();
        private readonly Dictionary<string, decimal> _values = new();

        private void Ensure()
        {
            if (_build is { } build)
            {
                _build = null;
                build(this);
            }
        }

        /// <summary>Выбираемые подписи (без разделителей).</summary>
        public List<string> Labels
        {
            get
            {
                Ensure();
                return _labels;
            }
        }

        /// <summary>Пункты списка: подписи и разделители между форматами (<see cref="SeparatorItem"/>).</summary>
        public List<string> Items
        {
            get
            {
                Ensure();
                return _items;
            }
        }

        public Dictionary<string, decimal> Values
        {
            get
            {
                Ensure();
                return _values;
            }
        }

        public bool CanChoose => _canChoose || Labels.Count > 1;

        /// <summary>Подписей уже добавлено – для самого построения (без повторного вызова построения).</summary>
        internal int LabelCount => _labels.Count;

        internal void Add(string label, decimal value)
        {
            if (_values.ContainsKey(label)) return;
            if (_separate && _items.Count > 0)
            {
                _items.Add(SeparatorItem);
            }

            _separate = false;
            _labels.Add(label);
            _items.Add(label);
            _values[label] = value;
        }

        /// <summary>Следующий формат – перед его первой единицей встанет разделитель (решение пользователя, 05.10.2026).</summary>
        internal void NextFormat() => _separate = true;

        private bool _separate;
    }

    /// <summary>Пункт-разделитель между форматами в списке «Ед.» (рисуется линией, не выбирается).</summary>
    public const string SeparatorItem = "\u2500\u2500\u2500";

    /// <summary>Добавить к таблице списка столбцы «Число», «Ед.» и варианты пересчёта.</summary>
    public static void Prepare(DataTable dt, IReferenceRepository repo, string catalog)
    {
        dt.Columns.Add(NumberColumn, typeof(decimal));
        dt.Columns.Add(UnitColumn, typeof(string));
        dt.Columns.Add(ChoicesColumn, typeof(object));
        ServiceColumn.Mark(dt, NumberColumn, UnitColumn, ChoicesColumn);

        // «Число» и «Ед.» – на месте столбцов измерителей (в форме строки идут по порядку столбцов).
        if (dt.Columns.Contains(Measures.Qty.Column))
        {
            var at = dt.Columns[Measures.Qty.Column]!.Ordinal;
            dt.Columns[UnitColumn]!.SetOrdinal(at);
            dt.Columns[NumberColumn]!.SetOrdinal(at);
        }

        // Цены и коэффициенты всего справочника нужны только полному списку «Ед.» – и читаются вместе с ним, по требованию
        // (замер, 09.10.2026: на 50 000 названий – полсекунды при каждом показе окна).
        (Dictionary<string, decimal?> prices, Dictionary<string, FactorValues> factors)? catalogRead = null;
        (Dictionary<string, decimal?> prices, Dictionary<string, FactorValues> factors) Catalog() => catalogRead ??= ReadCatalog(repo, catalog);
        var main = (UserSettings.Current.MainCurrency ?? string.Empty).Trim();
        var hasName = dt.Columns.Contains("Название");
        var units = Safe<IReadOnlyList<MeasureUnit>>(repo.GetMeasureUnits, Array.Empty<MeasureUnit>());
        var nameUnits = Safe<IReadOnlyDictionary<string, int>>(repo.GetNameUnits, new Dictionary<string, int>());
        var currencies = Safe<IReadOnlyDictionary<string, string>>(repo.GetObjectCurrencies, new Dictionary<string, string>());

        // Единицы формата (у номинала – валюты): основная первой, далее по убыванию соотношения. Раз на формат и валюту, а не
        // на каждую запись (замер, 09.10.2026), с подписью строчными.
        var unitsCache = new Dictionary<(Measure, string), List<(MeasureUnit Unit, string Label)>>();
        List<(MeasureUnit Unit, string Label)> UnitsOf(Measure m, string currency)
        {
            var key = (m, m.IsMoney ? currency.Trim().ToLower(System.Globalization.CultureInfo.CurrentCulture) : string.Empty);
            if (!unitsCache.TryGetValue(key, out var list))
            {
                list = units.Where(u => u.Measure == m && (!m.IsMoney || Same(u.Currency, currency)))
                    .OrderByDescending(u => u.IsBase).ThenByDescending(u => u.Ratio)
                    .Select(u => (u, Low(u.Name))).ToList();
                unitsCache[key] = list;
            }

            return list;
        }

        // Полный список «Ед.» строки – по требованию (см. UnitChoices).
        void BuildChoices(UnitChoices choices, Amounts amounts, Measure own, decimal value, string name, string ownCurrency)
        {
            var (prices, factors) = Catalog();

            // ЕДИНИЦЫ СВОЕГО ФОРМАТА (решение пользователя, 05.10.2026): величина – в каждой из них.
            foreach (var (u, label) in UnitsOf(own, ownCurrency))
            {
                choices.Add(label, InUnit(value, u));
            }

            if (choices.LabelCount == 0)
            {
                choices.Add(Label(own), value); // единиц не прочесть – как прежде, в основной
            }

            // ДЕНЬГИ НЕОСНОВНОЙ ВАЛЮТЫ С ЦЕНОЙ – И В ЕДИНИЦАХ ОСНОВНОЙ (ошибка пользователя, 06.10.2026): цена – курс. Рубли –
            // тот же номинал, что и евро, поэтому перебор других форматов ниже до них не доходил.
            if (own.IsMoney && !Same(ownCurrency, main) && main.Length > 0
                && prices.TryGetValue(name, out var rate) && rate is { } r0)
            {
                var inMain = Math.Round(r0 * value, 2, MidpointRounding.AwayFromZero);
                choices.NextFormat();
                foreach (var (u, label) in UnitsOf(own, main))
                {
                    choices.Add(label, InUnit(inMain, u));
                }
            }

            // ЕДИНИЦЫ ДРУГИХ ФОРМАТОВ – там, где величину можно получить: записанная у объекта (масса собранной вещи),
            // перевод коэффициентом названия, стоимость по цене (в единицах основной валюты).
            foreach (var m in Measures.All.Where(m => m != own))
            {
                decimal? other = amounts.Value(m) != 0m ? amounts.Value(m) : null;
                if (other is null && !m.IsMoney && factors.TryGetValue(name, out var fv) && fv.To(own, m) is { } k && k > 0)
                {
                    other = m.Round((decimal)k * value);
                }

                var isMain = own.IsMoney && Same(ownCurrency, main);
                if (other is null && m.IsMoney && !isMain && main.Length > 0 && prices.TryGetValue(name, out var p) && p is { } price)
                {
                    other = Math.Round(price * value, 2, MidpointRounding.AwayFromZero);
                }

                if (other is not { } v)
                {
                    continue;
                }

                choices.NextFormat();
                foreach (var (u, label) in UnitsOf(m, main))
                {
                    choices.Add(label, InUnit(v, u));
                }
            }
        }

        foreach (DataRow r in dt.Rows)
        {
            var amounts = Amounts.Read(r);
            var own = r["ТипОбъекта"] is int code ? Measures.ByCode(code) : amounts.FirstNonZero() ?? Measures.Qty;
            var value = amounts.Value(own);
            var name = hasName && r["Название"] is string s ? s.Trim() : string.Empty;
            var ownCurrency = own.IsMoney && currencies.TryGetValue(name, out var c) ? c : main;

            // ПОКАЗАННОЕ – СРАЗУ, тем же правилом, что прежде выбиралось из полного списка: единица названия, иначе основная
            // единица формата; единиц нет – в основной, подписью измерителя.
            var ownUnits = UnitsOf(own, ownCurrency);
            (MeasureUnit Unit, string Label)? shown = null;
            if (nameUnits.TryGetValue(name, out var nu))
            {
                foreach (var e in ownUnits)
                {
                    if (e.Unit.Id == nu)
                    {
                        shown = e;
                        break;
                    }
                }
            }

            if (shown is null)
            {
                foreach (var e in ownUnits)
                {
                    if (e.Unit.IsBase)
                    {
                        shown = e;
                        break;
                    }
                }
            }

            if (shown is null && ownUnits.Count > 0)
            {
                shown = ownUnits[0];
            }

            var (a, o, val, n, oc) = (amounts, own, value, name, ownCurrency);
            r[NumberColumn] = shown is { } su ? InUnit(value, su.Unit) : value;
            r[UnitColumn] = shown is { } sl ? sl.Label : Label(own);
            r[ChoicesColumn] = new UnitChoices(ch => BuildChoices(ch, a, o, val, n, oc), ownUnits.Count > 1);
        }

        dt.AcceptChanges();
    }

    /// <summary>Величина в основной единице → в единице u (только показ).</summary>
    private static decimal InUnit(decimal value, MeasureUnit u)
        => u.Ratio == 1d ? value : Math.Round(value / (decimal)u.Ratio, 10, MidpointRounding.AwayFromZero);

    private static string Low(string s) => s.ToLower(System.Globalization.CultureInfo.CurrentCulture);

    private static bool Same(string? a, string? b)
        => string.Equals((a ?? string.Empty).Trim(), (b ?? string.Empty).Trim(), StringComparison.CurrentCultureIgnoreCase);

    private static T Safe<T>(Func<T> read, T fallback)
    {
        try
        {
            return read();
        }
        catch
        {
            return fallback;
        }
    }

    /// <summary>Показать строку в выбранной единице (только экран).</summary>
    public static void Select(DataRow row, string label)
    {
        if (row[ChoicesColumn] is UnitChoices c && c.Values.TryGetValue(label, out var v))
        {
            row[UnitColumn] = label;
            row[NumberColumn] = v;
            row.AcceptChanges();
        }
    }

    private static string Label(Measure m) => Lang.T(m.Field);

    private static (Dictionary<string, decimal?> prices, Dictionary<string, FactorValues> factors)
        ReadCatalog(IReferenceRepository repo, string catalog)
    {
        var prices = new Dictionary<string, decimal?>(StringComparer.CurrentCultureIgnoreCase);
        var factors = new Dictionary<string, FactorValues>(StringComparer.CurrentCultureIgnoreCase);
        try
        {
            // Только названия с ценой или коэффициентом (замер, 09.10.2026): у прочих показывать нечего – их отсутствие в словарях
            // значит то же, что пустые цена и коэффициенты, а справочник на 50 000 названий читался полсекунды.
            var any = string.Join(" OR ", new[] { PriceCatalog.Price }.Concat(Factors.All.Select(f => f.Column)).Select(c => $"[{c}] IS NOT NULL"));
            var t = repo.Query(
                $"SELECT [Название], [{PriceCatalog.Price}], {Factors.ColumnsSql()} FROM [{catalog}] WHERE {any}",
                Array.Empty<object?>());
            foreach (DataRow r in t.Rows)
            {
                var name = r[0] is string s ? s.Trim() : string.Empty;
                if (name.Length == 0) continue;
                prices[name] = r[1] is null or DBNull ? null : Convert.ToDecimal(r[1]);
                factors[name] = FactorValues.Read(r);
            }
        }
        catch
        {
            // Нет столбцов коэффициентов или справочник недоступен – только собственный измеритель.
        }

        return (prices, factors);
    }
}
