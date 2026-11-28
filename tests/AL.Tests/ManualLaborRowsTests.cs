using AL.Data;
using AL.Services;
using AL.ViewModels;
using Xunit;

namespace AL.Tests;

/// <summary>
/// ТЕСТ 362. ОКНА СДЕЛОК ПО НАЗВАНИЯМ И РУЧНОЕ ВЫБЫТИЕ – «Пв» И «Ов» ВМЕСТО «ТРУДА» (ошибка пользователя, 18.10.2026: «Получить», второе
/// окно; Труд – расчётный с 16.10.2026, в окнах действий его нет): строки задаёт общий WorkRow – при открытии окна и при переключении
/// показа трудового времени (Shift+Ctrl+W); «Актуализировать» на переключении тоже ставил «Труд».
/// </summary>
public sealed class ManualLaborRowsTests : IDisposable
{
    private readonly TestBase _db = new();
    private readonly bool _showWork = UserSettings.Current.ShowWorkTime;

    public ManualLaborRowsTests() => UserSettings.Current.ShowWorkTime = true;

    public void Dispose()
    {
        UserSettings.Current.ShowWorkTime = _showWork;
        _db.Dispose();
    }

    private static void HasLaborRows(IEnumerable<FieldEntry> fields)
    {
        var names = fields.Select(f => f.Name).ToList();
        Assert.Contains(Labor.ConsumedShort, names);
        Assert.Contains(Labor.SpentShort, names);
        Assert.DoesNotContain(WorkTimeRule.Column, names);
    }

    [Fact]
    public void Тест362_Пв_и_Ов_в_окнах_по_названиям()
    {
        var peter = _db.AddSubject("Пётр");
        var state = new MainHost.StateStub { CurrentSubjectId = _db.Me };

        var receive = new ManualExchangeViewModel(_db.Repo, state, new MainHost.DialogStub(), new MainHost.ShellStub(), peter, "Пётр",
            oneWay: true, receive: true);
        HasLaborRows(receive.GiveFields);

        var exchange = new ManualExchangeViewModel(_db.Repo, state, new MainHost.DialogStub(), new MainHost.ShellStub(), peter, "Пётр");
        HasLaborRows(exchange.GiveFields);
        HasLaborRows(exchange.ReceiveFields);

        // Показ рабочего времени теперь постоянный; старый переключатель не скрывает «Пв» и «Ов».
        UserSettings.Current.ShowWorkTime = false;
        exchange.RefreshWorkTime();
        HasLaborRows(exchange.GiveFields);
        UserSettings.Current.ShowWorkTime = true;
        exchange.RefreshWorkTime();
        HasLaborRows(exchange.GiveFields);

        // Общий помощник убирает и прежнюю строку «Труд».
        var legacy = new List<FieldEntry> { new() { Name = WorkTimeRule.Column } };
        WorkRow.Toggle(legacy, true, WorkTimeRule.Unknown);
        HasLaborRows(legacy);
    }
}
