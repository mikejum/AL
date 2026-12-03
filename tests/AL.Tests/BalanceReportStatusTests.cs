using AL.Data;
using AL.ViewModels;
using Xunit;

namespace AL.Tests;

/// <summary>
/// ТЕСТ 394 (решения пользователя, 19.10.2026): строка состояния «Остатков и оборотов» – период (пресет, произвольный, «По
/// умолчанию») и заданные отборы; не заданные не пишутся.
/// </summary>
public sealed class BalanceReportStatusTests
{
    private static BalanceReportParams P(DateTime? from, DateTime to, string? preset, int? planned = null, bool? composite = null,
        string? quantity = null)
        => new(new List<int>(), from, to, true, false, false, true, true, true, true, false, false, new List<CharacteristicKey>(),
            FilterPlanned: planned, FilterComposite: composite, FilterQuantity: quantity, PeriodPreset: preset);

    [Fact]
    public void Период_и_отборы()
    {
        var to = new DateTime(2023, 1, 11, 12, 37, 0);
        Assert.Equal("Период = \"Текущий год\"", BalanceReportStatus.Of(P(new DateTime(2023, 1, 1), to, "Текущий год")));
        Assert.Equal("10-12-2020 00:00 – 11-01-2023 12:37",
            BalanceReportStatus.Of(P(new DateTime(2020, 12, 10), to, BalanceReportSetupViewModel.Custom)));
        Assert.Equal("← 11-01-2023 12:37", BalanceReportStatus.Of(P(null, to, BalanceReportSetupViewModel.DefaultPeriod)));
        Assert.Equal("← 11-01-2023 12:37   Сч = \"составной\"   К > 0",
            BalanceReportStatus.Of(P(null, to, BalanceReportSetupViewModel.DefaultPeriod, composite: true, quantity: ">0")));
        Assert.Equal("← 11-01-2023 12:37   Пл = \"фактический\"",
            BalanceReportStatus.Of(P(null, to, BalanceReportSetupViewModel.DefaultPeriod, planned: CurrentObjectsViewModel.PlannedActual)));
        Assert.Equal("← 11-01-2023 12:37   Сс = \"связано\"",
            BalanceReportStatus.Of(P(null, to, BalanceReportSetupViewModel.DefaultPeriod) with { FilterSubjectLink = true }));
        Assert.Equal("← 11-01-2023 12:37   Сс = \"связано\"",
            BalanceReportStatus.Of(P(null, to, BalanceReportSetupViewModel.DefaultPeriod) with { FilterSubjectLink = true }));
    }
}
