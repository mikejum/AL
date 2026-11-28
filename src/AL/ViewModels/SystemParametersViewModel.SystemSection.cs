using AL.Services;

namespace AL.ViewModels;

public sealed partial class SystemParametersViewModel
{
    // Только параметры двух вкладок окна. Папки, размеры окон, текущий субъект,
    // отчёты и формы принадлежат своим разделам либо локальному профилю.
    private sealed record SystemSection
    {
        public required bool ForceCostCalculation { get; init; }
        public required bool ReserveEnabled { get; init; }
        public required string WriteOffMethod { get; init; }
        public required bool AutoPrice { get; init; }
        public required bool AutoFactors { get; init; }
        public required string MainCurrency { get; init; }
        public required bool UseSystemTime { get; init; }
        public required DateTime? CustomNow { get; init; }
        public required bool SyncWithCounterparties { get; init; }
        public required bool AutoLoadMail { get; init; }
        public required bool CreatePacketFields { get; init; }
        public required bool RenameConflictingObjects { get; init; }
        public required bool LoadOnDemand { get; init; }

        public static SystemSection Capture(UserSettings s) => new()
        {
            ForceCostCalculation = s.ForceCostCalculation,
            ReserveEnabled = s.ReserveEnabled,
            WriteOffMethod = AL.Data.Lots.Method(s.WriteOffMethod),
            AutoPrice = s.AutoPrice,
            AutoFactors = s.AutoFactors,
            MainCurrency = s.MainCurrency,
            UseSystemTime = s.UseSystemTime,
            CustomNow = s.CustomNow,
            SyncWithCounterparties = s.SyncWithCounterparties,
            AutoLoadMail = s.AutoLoadMail,
            CreatePacketFields = s.CreatePacketFields,
            RenameConflictingObjects = s.RenameConflictingObjects,
            LoadOnDemand = s.LoadOnDemand
        };

        public void Apply(UserSettings s)
        {
            s.ForceCostCalculation = ForceCostCalculation;
            s.ReserveEnabled = ReserveEnabled;
            s.WriteOffMethod = WriteOffMethod;
            s.AutoPrice = AutoPrice;
            s.AutoFactors = AutoFactors;
            s.MainCurrency = MainCurrency;
            s.UseSystemTime = UseSystemTime;
            s.CustomNow = CustomNow;
            s.SyncWithCounterparties = SyncWithCounterparties;
            s.AutoLoadMail = AutoLoadMail;
            s.CreatePacketFields = CreatePacketFields;
            s.RenameConflictingObjects = RenameConflictingObjects;
            s.LoadOnDemand = LoadOnDemand;
        }
    }
}
