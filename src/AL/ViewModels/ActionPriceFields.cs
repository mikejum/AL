using System.Globalization;
using AL.Data;
using AL.Services;

namespace AL.ViewModels;

/// <summary>Цена поступления в основной валюте за базовую единицу объекта.</summary>
internal static class ActionPriceFields
{
    internal const string Group = "actionPrice";
    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<FieldEntry, FieldEntry> Units = new();

    internal static void Saved(IReferenceRepository repo)
        => MoneyObjectNotice.HandledInAction(repo.ActionPrices().Keys);

    internal static void Attach(IList<FieldEntry> fields, IReferenceRepository repo, FieldEntry? selectedUnit = null)
    {
        var name = fields.First(f => f.Name == "Название");
        var unit = selectedUnit ?? fields.FirstOrDefault(f => f.Name == AddOperationViewModel.FUnit);
        var price = new FieldEntry { Name = PriceCatalog.Price, FieldGroup = Group, IsNumeric = true,
            IsHidden = !UserSettings.Current.ForceCostCalculation && repo.IsFieldHidden(PriceCatalog.OwnerTable, PriceCatalog.Price) };
        var index = unit is not null && fields.Contains(unit) ? fields.IndexOf(unit) + 1
            : fields.Select((f, i) => (f, i)).Where(x => Measures.All.Any(m => m.Field == x.f.Name))
                .Select(x => x.i + 1).DefaultIfEmpty(fields.Count).Max();
        fields.Insert(index, price);
        if (unit is not null) Units.Add(price, unit);
        var prices = repo.GetCatalogPrices();
        var moneyUnits = repo.GetMeasureUnits().Where(u => u.Measure.IsMoney).ToArray();
        price.UnitDisplayPath = "CurrencyAndName";
        price.TimeUnits = moneyUnits;
        price.TimeUnit = moneyUnits.FirstOrDefault(u => u.Currency.Equals(UserSettings.Current.MainCurrency, StringComparison.CurrentCultureIgnoreCase) && u.IsBase);
        bool refreshing = false;
        string? lastName = null;
        string? knownCurrency = null;
        void Refresh()
        {
            if (refreshing) return;
            refreshing = true;
            try
            {
                var n = TextNorm.Normalize(name.Value);
                var nameChanged = lastName != n;
                if (nameChanged)
                {
                    lastName = n;
                    price.TimeUnit = moneyUnits.FirstOrDefault(u => u.Currency.Equals(UserSettings.Current.MainCurrency, StringComparison.CurrentCultureIgnoreCase) && u.IsBase);
                    knownCurrency = n.Length == 0 ? null : repo.CurrencyOfObjectName(n);
                    price.Value = prices.TryGetValue(n, out var value) && value is decimal p
                        ? p.ToString(CultureInfo.CurrentCulture) : string.Empty;
                }
                var money = ObjectTraitFields.Of(fields)?.Measure == Measures.Sum.Code
                    || unit?.SelectedUnit?.Measure?.IsMoney == true || !string.IsNullOrEmpty(knownCurrency);
                price.Name = money ? "Курс" : PriceCatalog.Price;
                var currency = string.IsNullOrEmpty(knownCurrency) ? unit?.SelectedUnit?.Currency : knownCurrency;
                var mainMoney = money && string.Equals(currency, UserSettings.Current.MainCurrency, StringComparison.CurrentCultureIgnoreCase);
                if (price.IsReadOnly && !mainMoney && !nameChanged) price.Value = string.Empty;
                price.IsReadOnly = mainMoney;
                var available = moneyUnits.Where(u => !money || u.Currency.Equals(UserSettings.Current.MainCurrency, StringComparison.CurrentCultureIgnoreCase)).ToArray();
                if (price.TimeUnits is null || !price.TimeUnits.SequenceEqual(available)) price.TimeUnits = available;
                if (mainMoney)
                {
                    price.TimeUnit = unit?.SelectedUnit?.Unit ?? available.FirstOrDefault(u => u.IsBase);
                    price.Value = "1";
                }
                else if (price.TimeUnit is null || !available.Contains(price.TimeUnit))
                    price.TimeUnit = available.FirstOrDefault(u => u.IsBase) ?? available.FirstOrDefault();

            }
            finally { refreshing = false; }
        }
        foreach (var field in fields.Where(f => f != price).ToArray())
            field.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName is nameof(FieldEntry.Value) or nameof(FieldEntry.SelectedUnit) or nameof(FieldEntry.IconValue))
                    Refresh();
            };
        if (selectedUnit is not null) selectedUnit.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(FieldEntry.SelectedUnit)) Refresh();
        };
        Refresh();
    }

    internal static bool Stage(IEnumerable<IEnumerable<FieldEntry>> records, IReferenceRepository repo,
        IDialogService dialog, DateTime moment)
    {
        bool Fail(string message, FieldEntry field)
        {
            field.Invalid = true;
            return OperationInputFeedback.Fail(dialog, message, field);
        }
        var entries = new List<(string Name, decimal? Price, string? Currency)>();
        foreach (var record in records)
        {
            var fields = record.ToList();
            var price = fields.FirstOrDefault(f => f.FieldGroup == Group);
            if (price is null) continue;
            decimal? value = null;
            if (string.IsNullOrWhiteSpace(price.Value))
            {
                if (UserSettings.Current.ForceCostCalculation)
                    return Fail("Укажите цену объекта.", price);
            }
            else if (decimal.TryParse(price.Value.Replace(" ", "").Replace(',', '.'), NumberStyles.Number,
                         CultureInfo.InvariantCulture, out var parsed) && parsed >= 0)
                value = parsed;
            else return Fail("Цена не может быть отрицательной.", price);
            var name = TextNorm.Normalize(fields.First(f => f.Name == "Название").Value);
            var knownCurrency = repo.CurrencyOfObjectName(name);
            var unit = Units.TryGetValue(price, out var selected) ? selected : null;
            var c = string.IsNullOrWhiteSpace(knownCurrency) && unit?.SelectedUnit is { Measure.IsMoney: true } choice
                ? TextNorm.Normalize(choice.Currency) : null;
            if (value is decimal amount && price.TimeUnit is { } priceUnit)
            {
                if (price.IsReadOnly) value = 1m;
                else
                {
                    decimal rate = 1m;
                    if (!priceUnit.Currency.Equals(UserSettings.Current.MainCurrency, StringComparison.CurrentCultureIgnoreCase))
                    {
                        var currencyPrice = repo.GetStandardPrice(priceUnit.Currency, moment);
                        if (currencyPrice is null)
                        {
                            var rates = repo.GetPriceStandards()
                                .Where(s => s.Currency.Equals(priceUnit.Currency, StringComparison.CurrentCultureIgnoreCase))
                                .Select(s => repo.GetStandardPrice(s.Name, moment)).Where(p => p.HasValue).Distinct().ToArray();
                            if (rates.Length == 1) currencyPrice = rates[0];
                        }
                        if (currencyPrice is null)
                            return Fail($"Курс «{priceUnit.Currency}» не известен. Укажите цену в основной валюте", price);
                        rate = currencyPrice.Value;
                    }
                    value = amount * (decimal)priceUnit.Ratio * rate;
                }
            }
            if (entries.Any(e => e.Name.Equals(name, StringComparison.CurrentCultureIgnoreCase)
                                 && (e.Price != value || e.Currency != c)))
                return Fail("Для одинаковых названий укажите одинаковую цену и валюту.", price);
            entries.Add((name, value, c));
        }
        var current = repo.GetCatalogPrices();
        foreach (var e in entries)
            repo.StageActionPrice(e.Name, e.Price, e.Currency, moment,
                !current.TryGetValue(e.Name, out var previous) || previous != e.Price);
        return true;
    }
}
