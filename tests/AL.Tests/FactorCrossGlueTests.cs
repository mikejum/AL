using System.Globalization;
using AL.Data;
using AL.Services;
using AL.ViewModels;
using AL.Views;
using Xunit;

namespace AL.Tests;

/// <summary>
/// ТЕСТ 93 (решения пользователя, 25.09.2026):
/// а) «Справочник объектов», корневая таблица: невозможный коэффициент – крестик «×». С этапа 4
///    «новых измерителей» (один «К↔М» и пары с О, Д, П) невозможна пара без собственного измерителя
///    названия: у штучного – «М↔О», «М↔Д», «М↔П», у весового – «К↔О», «К↔Д», «К↔П», у объёмного –
///    все, кроме «М↔О» и «К↔О», у денежного – все; у не определённого – число (или пусто).
///    С 13.10.2026 коэффициенты с количеством – у пар, у названия – М↔П, М↔О, М↔Д: у штучного крестики все,
///    у весового – ни одного, у объёмного – «М↔П», «М↔Д»;
/// б) отчётная иерархия: свойство из склейки убирается СРАЗУ, без вопроса «Убрать вместе со склейкой?».
/// </summary>
public sealed class FactorCrossGlueTests : IDisposable
{
    private readonly TestBase _db = new();

    public void Dispose() => _db.Dispose();

    private static string Cell(double? factor, int measure, string column)
        => (string)new FactorCellConverter().Convert(
            new object[] { factor is { } f ? f : DBNull.Value, measure }, typeof(string), column, CultureInfo.CurrentCulture);

    [Fact]
    public void а_Невозможный_коэффициент_крестик()
    {
        // Код измерителя названия (Measure.Code): 0 штучный, 1 весовой, 2 денежный, 3 объёмный, −1 не определён.
        static string[] Crossed(int measure)
            => Factors.All.Where(f => Cell(null, measure, f.Column) == "×").Select(f => f.Column).ToArray();

        // 13.10.2026: коэффициенты с количеством – у пар; у названия – М↔П, М↔О, М↔Д.
        Assert.Equal(Factors.All.Select(f => f.Column).ToArray(), Crossed(Measures.Qty.Code));   // штучный – все (К – у пар)
        Assert.Empty(Crossed(Measures.Mass.Code));                                                // весовой – ни одного
        Assert.Equal(Factors.All.Select(f => f.Column).ToArray(), Crossed(Measures.Sum.Code));   // денежный – все
        Assert.Equal(new[] { "М↔П", "М↔Д" }, Crossed(Measures.Volume.Code));                     // применим «М↔О»
        Assert.Empty(Crossed(-1));                                                                // не определён – ни одного

        // «М↔О» применим и у объёмного, и у весового: число либо пусто, не крестик.
        Assert.Equal(0.5.ToString("0.####", CultureInfo.CurrentCulture), Cell(0.5, Measures.Volume.Code, Factors.MassVolume.Column));
        Assert.Equal(string.Empty, Cell(null, Measures.Mass.Code, Factors.MassVolume.Column));
    }

    private sealed class Dialog : IDialogService
    {
        public List<string> Asked { get; } = new();
        public void ShowMessage(string message, string title = "AL") { }
        public void ShowError(string message, string title = "Ошибка") { }
        public bool Confirm(string message, string title = "Подтверждение") { Asked.Add(message); return false; }
        public string? Prompt(string message, string title = "AL", string initial = "") => null;
    }

    private sealed class Shell : IShellHost
    {
        public object? OverlayContent => null;
        public bool IsModalActive => false;
        public int ModalGeneration => 0;
        public bool IsMenuBlocked => false;
        public bool? ShowModal(object content, bool blocksMenu = true) => true;
        public void CloseModal(bool? result) { }
        public void CloseAllModals() { }
    }

    private sealed class State : IAppState
    {
        public State(int me) => CurrentSubjectId = me;
        public event System.ComponentModel.PropertyChangedEventHandler? PropertyChanged { add { } remove { } }
        public string CurrentSubjectName { get; set; } = "Я сам";
        public int? CurrentSubjectId { get; set; }
        public int? LastCounterpartyId { get; set; }
        public string LastCounterpartyName { get; set; } = string.Empty;
        public bool IncludeFutureInReports { get; set; }
        public bool ShowServiceRecords { get; set; }
        public bool AutoPrice { get; set; }
        public bool SyncWithCounterparties { get; set; }
        public bool AutoLoadMail { get; set; }
        public string WriteOffMethod { get; set; } = "ФИФО";
        public bool CompositionForSingleUnit { get; set; }
        public bool CreatePacketFields { get; set; }
        public bool RenameConflictingObjects { get; set; }
        public bool ShowWorkTime { get; set; }
        public int TreeDepth { get; set; } = 10;
        public bool UseSystemTime { get; set; } = true;
        public bool UseCustomTime { get; set; }
        public DateTime CustomNow { get; set; }
        public string CustomNowText { get; set; } = string.Empty;
    }

    [Fact]
    public void в_Архив_цен_крестики_как_в_справочнике()
    {
        var m = System.DateTime.Now.AddMinutes(-5);
        m = new System.DateTime(m.Year, m.Month, m.Day, m.Hour, m.Minute, m.Second);
        // 13.10.2026: коэффициенты с количеством – у пар; в архиве у названия – М↔П, М↔О, М↔Д. Объёмное «Масло».
        var catalog = _db.Repo.InsertReturningId("Справочник объектов", new Dictionary<string, object?> { ["Название"] = "Масло" });
        _db.Repo.AddObjectsWithMerge(_db.Me, null, m,
            new[] { new ObjectAddData(catalog, m, null, null, null, Values: Amounts.Single(Measures.Volume, 5m)) },
            System.Array.Empty<PhaseValueData>(), System.Array.Empty<PhaseValueData>());
        Assert.True(_db.Repo.SetNameFactor("Масло", Factors.MassVolume, 0.9));

        var archive = PriceArchiveViewModel.Create(_db.Repo, new Dialog(), new Shell(), 1);
        archive.Load();
        var row = archive.View!.Cast<System.Data.DataRowView>().First(r => r["Название"]?.ToString() == "Масло");
        Assert.Equal(Measures.Volume.Code, System.Convert.ToInt32(row[ObjectsRefViewModel.TraitType]));
        Assert.True(ObjectsRefViewModel.FactorImpossible(row.Row, Factors.MassArea.Column));
        Assert.True(ObjectsRefViewModel.FactorImpossible(row.Row, Factors.MassLength.Column));
        Assert.False(ObjectsRefViewModel.FactorImpossible(row.Row, Factors.MassVolume.Column));
    }

    [Fact]
    public void б_Свойство_из_склейки_убирается_без_вопроса()
    {
        var dialog = new Dialog();
        UiThread.Run(() =>
        {
            var setup = new BalanceReportSetupViewModel(_db.Repo, new State(_db.Me), dialog, new Shell());
            setup.Chosen.Clear();
            var name = new CharacteristicItem("Объект", "Название") { GroupId = 1 };
            var price = new CharacteristicItem("Объект", "Цена") { GroupId = 1 };
            setup.Chosen.Add(name);
            setup.Chosen.Add(price);

            setup.Remove(price);

            Assert.Empty(dialog.Asked);
            Assert.DoesNotContain(price, setup.Chosen);
            Assert.Contains(name, setup.Chosen);
        });
    }
}
