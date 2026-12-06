namespace AL.Data;

/// <summary>Portable description; database IDs are used only to look up the source selection.</summary>
public sealed record ReportUnitTransfer(int Id, int Code, string Currency, string Name, double Ratio)
{
    public const string Section = "report-units";

    public static ReportUnitTransfer From(MeasureUnit unit)
        => new(unit.Id, unit.Measure.Code, unit.Currency, unit.Name, unit.Ratio);

    public bool Matches(MeasureUnit unit)
        => Code == unit.Measure.Code
            && string.Equals(Currency.Trim(), unit.Currency.Trim(), StringComparison.OrdinalIgnoreCase)
            && string.Equals(Name.Trim(), unit.Name.Trim(), StringComparison.OrdinalIgnoreCase)
            && Ratio == unit.Ratio;
}
