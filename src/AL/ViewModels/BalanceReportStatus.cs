using System.Globalization;
using AL.Services;

namespace AL.ViewModels;

/// <summary>
/// СТРОКА СОСТОЯНИЯ «ОСТАТКОВ И ОБОРОТОВ» (решения пользователя, 19.10.2026): период и заданные отборы первого окна.
/// а) пресет – «Период = "Текущий год"»; б) произвольный – «10-12-2020 00:00 – 11-01-2023 12:37»; в) «По умолчанию» –
/// «← 11-01-2023 12:37»; г) отборы – «Сч = "составной"», «К > 0»; отбор «Все» не пишется.
/// </summary>
public static class BalanceReportStatus
{
    private const string DateFormat = "dd-MM-yyyy HH:mm";

    private const string Gap = "   ";

    public static string Of(BalanceReportParams p)
    {
        var parts = new List<string> { Period(p) };

        void Add(string field, string? text)
        {
            if (!string.IsNullOrWhiteSpace(text))
            {
                parts.Add($"{Lang.T(field)} = \"{Lang.T(text).ToLower(CultureInfo.CurrentCulture)}\"");
            }
        }

        if (p.FilterObjectType is { } type)
        {
            Add("Фт", BalanceReportSetupViewModel.ObjectTypeList.FirstOrDefault(c => c.Value == type)?.Text);
        }

        if (p.FilterComposite is { } composite)
        {
            Add("Сч", CurrentObjectsViewModel.Choices(0).FirstOrDefault(c => c.Value == composite)?.Text);
        }

        if (p.FilterComplex is { } complex)
        {
            Add("Вщ", CurrentObjectsViewModel.Choices(1).FirstOrDefault(c => c.Value == complex)?.Text);
        }

        if (p.FilterPlanned is { } planned)
        {
            Add("Пл", BalanceReportSetupViewModel.PlannedList.FirstOrDefault(c => c.Value == planned)?.Text);
        }

        if (p.FilterReserve is { } reserve)
        {
            Add("Рз", CurrentObjectsViewModel.ReserveChoice.All(withText: true).FirstOrDefault(c => c.Value == reserve)?.Text);
        }

        if (!string.IsNullOrEmpty(p.FilterQuantity)
            && BalanceReportSetupViewModel.QuantityList.FirstOrDefault(c => c.Value == p.FilterQuantity) is { } quantity)
        {
            parts.Add(quantity.Value == "0..1" ? "0 ≤ " + Lang.T("К") + " ≤ 1" : Lang.T("К") + " " + quantity.Text);
        }

        if (p.FilterSubjectLink is { } linked)
            Add("Сс", linked ? "Связано" : "Не связано");

        return string.Join(Gap, parts.Where(s => s.Length > 0));
    }

    private static string Period(BalanceReportParams p)
    {
        var preset = p.PeriodPreset;
        if (string.Equals(preset, BalanceReportSetupViewModel.DefaultPeriod, StringComparison.Ordinal))
        {
            return "← " + Date(p.To);
        }

        if (!string.IsNullOrEmpty(preset) && !string.Equals(preset, BalanceReportSetupViewModel.Custom, StringComparison.Ordinal))
        {
            return $"{Lang.T("Период")} = \"{Lang.T(preset)}\"";
        }

        return p.From is { } from && from > DateTime.MinValue ? Date(from) + " – " + Date(p.To) : "← " + Date(p.To);
    }

    private static string Date(DateTime d) => d.ToString(DateFormat, CultureInfo.CurrentCulture);
}
