using AL.Data;
using AL.Services;
using AL.ViewModels;
using Xunit;

namespace AL.Tests;

/// <summary>
/// ТЕСТ 101 (решение пользователя, 30.09.2026). «ПРИНУДИТЕЛЬНЫЙ РАСЧЁТ ТРУДОВОЙ СТОИМОСТИ» в «Параметрах
/// системы», под «Показывать в таблицах поле Рабочего времени»:
/// а) флажок ставится только при включённом показе рабочего времени; снят показ – снят и он;
/// б) включён – пустая строка «Работа выполнена» в окнах действий не пропускается: сообщение
///    «Заполните поле «Работа выполнена» или снимите галочку…», строка помечена ошибочной; вписанное
///    число (и ноль) проходит; выключен – пустая строка проходит, как прежде.
/// Все окна действий читают строку через <see cref="LabourField.TryRead"/> – проверка там одна на всех.
/// </summary>
[Collection("Настройки программы")]
public sealed class ForcedCostTests : IDisposable
{
    private readonly bool _show = UserSettings.Current.ShowWorkTime;
    private readonly bool _force = UserSettings.Current.ForceCostCalculation;

    public void Dispose()
    {
        UserSettings.Current.ShowWorkTime = _show;
        UserSettings.Current.ForceCostCalculation = _force;
        UserSettings.Current.Save();
    }

    private sealed class Dialog : IDialogService
    {
        public List<string> Messages { get; } = new();
        public void ShowMessage(string message, string title = "AL") => Messages.Add(message);
        public void ShowError(string message, string title = "Ошибка") => Messages.Add(message);
        public bool Confirm(string message, string title = "Подтверждение") => true;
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

    /// <summary>
    /// в) ДЕНЬГИ – В ОБЩЕМ ПОРЯДКЕ (решение пользователя, 30.09.2026: запрет труда денежным объектам
    /// снят): «Разрезать» денег, как и песка, требует строку, а вписанный труд принимает (прежде –
    /// отказ «Денежному объекту рабочее время не назначается»).
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Разрезать_деньги_как_всё(bool money)
    {
        using var db = new TestBase();
        UserSettings.Current.ShowWorkTime = true;
        UserSettings.Current.ForceCostCalculation = true;

        var name = money ? "Рубли" : "Песок";
        var reference = db.Repo.InsertReturningId("Справочник объектов",
            new Dictionary<string, object?> { ["Название"] = name });
        var moment = DateTime.Now.AddHours(-1);
        moment = new DateTime(moment.Year, moment.Month, moment.Day, moment.Hour, moment.Minute, 0);
        db.Repo.AddObjectsWithMerge(db.Me, null, moment,
            new[] { new ObjectAddData(reference, moment, null, money ? null : 10d, money ? 100m : null) },
            Array.Empty<PhaseValueData>(), Array.Empty<PhaseValueData>());
        var source = db.Repo.FindCurrentObjectByCatalog(db.Me, reference, allowNegative: true)!.Value;

        var dialog = new Dialog();
        var w = new SplitOperationViewModel(db.Repo, new MainHost.StateStub { CurrentSubjectId = db.Me },
            dialog, new Shell(), source, false);
        Assert.True(w.Load());
        w.Parts[0].NameField.Value = name + " отрезанный";
        (money ? w.Parts[0].SumField : w.Parts[0].MassField).Value = "4";

        Assert.False(w.TryCommit());
        Assert.Empty(dialog.Messages);
        Assert.False(w.TryCommit());
        Assert.Contains(LabourField.ForcedMessage, dialog.Messages);

        dialog.Messages.Clear();
        w.Labour.Field.Value = "2";
        Assert.True(w.TryCommit(), string.Join(" | ", dialog.Messages));
    }

    /// <summary>г) «Изменить» денег, как и песка, строку требует.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Изменить_деньги_как_всё(bool money)
    {
        using var db = new TestBase();
        UserSettings.Current.ShowWorkTime = true;
        UserSettings.Current.ForceCostCalculation = true;

        var source = AddSource(db, money);
        var dialog = new Dialog();
        var w = new ModifyOperationViewModel(db.Repo, new MainHost.StateStub { CurrentSubjectId = db.Me },
            dialog, new Shell(), new[] { source });
        Assert.True(w.Load());
        w.AfterRows[0].NameField.Value = (money ? "Рубли" : "Песок") + " новые";

        Assert.False(w.TryCommit());
        Assert.Empty(dialog.Messages);
        Assert.False(w.TryCommit());
        Assert.Contains(LabourField.ForcedMessage, dialog.Messages);
    }

    /// <summary>д) «Добавить»: денежная запись получает долю «Работы выполнена» наравне с прочими.</summary>
    [Fact]
    public void Добавить_деньгам_доля_труда()
    {
        IReadOnlyList<FieldEntry> Record(string field, string value) => new[]
        {
            new FieldEntry { Name = AddOperationViewModel.FQty, Value = field == AddOperationViewModel.FQty ? value : string.Empty },
            new FieldEntry { Name = AddOperationViewModel.FMass, Value = field == AddOperationViewModel.FMass ? value : string.Empty },
            new FieldEntry { Name = AddOperationViewModel.FSum, Value = field == AddOperationViewModel.FSum ? value : string.Empty },
        };

        var shares = AddOperationViewModel.WorkShares(4d,
            new[] { Record(AddOperationViewModel.FSum, "100"), Record(AddOperationViewModel.FMass, "10") });
        Assert.Equal(new[] { 2d, 2d }, shares);
    }

    private static int AddSource(TestBase db, bool money)
    {
        var reference = db.Repo.InsertReturningId("Справочник объектов",
            new Dictionary<string, object?> { ["Название"] = money ? "Рубли" : "Песок" });
        var moment = DateTime.Now.AddHours(-1);
        moment = new DateTime(moment.Year, moment.Month, moment.Day, moment.Hour, moment.Minute, 0);
        db.Repo.AddObjectsWithMerge(db.Me, null, moment,
            new[] { new ObjectAddData(reference, moment, null, money ? null : 10d, money ? 100m : null) },
            Array.Empty<PhaseValueData>(), Array.Empty<PhaseValueData>());
        return db.Repo.FindCurrentObjectByCatalog(db.Me, reference, allowNegative: true)!.Value;
    }

    [Fact]
    public void Принудительный_расчёт_не_зависит_от_показа_рабочего_времени()
    {
        var state = new AppState { ShowWorkTime = false };

        state.ForceCostCalculation = true;
        Assert.True(state.ShowWorkTime); // Поле «Рв» теперь показывается всегда.
        Assert.True(state.ForceCostCalculation);
        Assert.True(UserSettings.Current.ForceCostCalculation);

        state.ShowWorkTime = true;
        state.ForceCostCalculation = true;
        Assert.True(state.ForceCostCalculation);
        Assert.True(UserSettings.Current.ForceCostCalculation);

        // Прежнее переключение показа рабочего времени больше ничего не выключает.
        state.ShowWorkTime = false;
        Assert.True(state.ShowWorkTime);
        Assert.True(state.ForceCostCalculation);
        Assert.True(UserSettings.Current.ForceCostCalculation);
    }

    [Fact]
    public void Пустая_работа_не_пропускается()
    {
        UserSettings.Current.ShowWorkTime = true;
        UserSettings.Current.ForceCostCalculation = true;

        var labour = new LabourField();
        Assert.False(labour.TryRead(out _, out var error));
        Assert.Equal(LabourField.ForcedMessage, error);
        Assert.True(labour.Field.Invalid);

        labour.Field.Value = "0";
        Assert.True(labour.TryRead(out var zero, out _));
        Assert.Equal(0d, zero);
        Assert.False(labour.Field.Invalid);

        labour.Field.Value = "2";
        Assert.True(labour.TryRead(out var added, out _));
        Assert.Equal(2d, added);

        // Выключено – пустая строка, как прежде, означает «ничего не прибавлять».
        UserSettings.Current.ForceCostCalculation = false;
        var free = new LabourField();
        Assert.True(free.TryRead(out var none, out var noError));
        Assert.Equal(0d, none);
        Assert.Null(noError);
    }
}
