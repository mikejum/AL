using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using AL.Data;
using AL.Services;
using AL.ViewModels;
using Xunit;

namespace AL.Tests;

/// <summary>
/// «ПОЛУЧИТЬ» БЕЗ СИНХРОНИЗАЦИИ — СВОЙСТВА НАЗВАНИЯ КАК В «ДОБАВИТЬ» (решение пользователя,
/// 18.09.2026): у нового названия Фт, Сч, Вщ задаёт человек, у известного они из эталона и заперты.
/// </summary>
[Collection("Настройки программы")]
public sealed class ReceiveTraitsTests : IDisposable
{
    private readonly TestBase _db;
    private readonly DateTime _t0 = new(2026, 1, 1, 10, 0, 0);
    private int _step;

    public ReceiveTraitsTests()
    {
        _db = new TestBase();
        AppClock.UseSystemTime = true;
    }

    public void Dispose() => _db.Dispose();

    private static readonly IReadOnlyList<PhaseValueData> NoValues = Array.Empty<PhaseValueData>();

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

    private sealed class State : IAppState
    {
        public event PropertyChangedEventHandler? PropertyChanged { add { } remove { } }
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
        public bool ShowElementaryIcon { get; set; }
        public bool ShowSimpleIcon { get; set; }
        public bool ShowNonPlannedIcon { get; set; }
        public bool ShowUserTypeIcon { get; set; }
        public int TreeDepth { get; set; } = 10;
        public bool UseSystemTime { get; set; } = true;
        public bool UseCustomTime { get; set; }
        public DateTime CustomNow { get; set; }
        public string CustomNowText { get; set; } = string.Empty;
    }

    private readonly Dialog _dialog = new();
    private readonly Shell _shell = new();

    private int CatalogRef(string name)
        => _db.Repo.FindId("Справочник объектов", "Название", name) is { } id
            ? Convert.ToInt32(id)
            : _db.Repo.InsertReturningId("Справочник объектов", new Dictionary<string, object?> { ["Название"] = name });

    private ManualExchangeViewModel Receive(int counterparty)
        => new(_db.Repo, new State { CurrentSubjectId = _db.Me }, _dialog, _shell, counterparty, "Пётр",
            oneWay: true, receive: true);

    private static FieldEntry F(ManualExchangeViewModel w, string name) => w.GiveFields.First(f => f.Name == name);

    [Fact]
    public void Новое_название_составной_по_выбору()
    {
        var peter = _db.AddSubject("Пётр");
        var w = Receive(peter);

        var traits = ObjectTraitFields.Of(w.GiveFields);
        Assert.NotNull(traits);
        Assert.False(traits!.Structure.IsReadOnly);

        F(w, "Название").Value = "Механизм";
        traits.Structure.IconValue = 2;   // составной
        F(w, "Количество").Value = "1";

        Assert.True(w.TryCommit(), string.Join(" | ", _dialog.Messages));

        var got = _db.Repo.GetObjectsInfo(_db.LiveObjectIds()).Single(i => i.Name.Trim() == "Механизм");
        Assert.True(got.Composite);
        Assert.True(got.Complex);   // составной всегда сложный
        Assert.Equal(2, _db.Repo.GetObjectTraitsByName("Механизм")!.Value.Structure);
    }

    [Fact]
    public void Известное_название_свойства_заперты()
    {
        var m = _t0.AddMinutes(++_step);
        _db.Repo.AddObjectsWithMerge(_db.Me, null, m,
            new[] { new ObjectAddData(CatalogRef("Болт"), m, 5, null, null) }, NoValues, NoValues);

        var w = Receive(_db.AddSubject("Пётр"));
        F(w, "Название").Value = "Болт";

        var traits = ObjectTraitFields.Of(w.GiveFields)!;
        Assert.True(traits.Format.IsReadOnly);
        Assert.True(traits.Structure.IsReadOnly);
        Assert.True(traits.Matter.IsReadOnly);
        Assert.True(F(w, "Масса").IsReadOnly);   // формат штучный запирает массу
    }
}
