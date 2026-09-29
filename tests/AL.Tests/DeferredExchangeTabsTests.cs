using System;
using System.Collections.Generic;
using AL.Data;
using AL.Services;
using AL.ViewModels;
using Xunit;

namespace AL.Tests;

/// <summary>
/// ОБМЕН С ЧУЖИМ БЕЗ СИНХРОНИЗАЦИИ, ПЕРВОЕ ОКНО («Дальше») — ТОЛЬКО ПЕРЕДАЧА (тест 85, ошибка,
/// найденная пользователем 23.09.2026). Окно с отложенной записью (<c>DeferWrite</c>) собирает
/// лишь то, что отдаём: полученное вписывается в СЛЕДУЮЩЕМ окне. Внизу же показывались два
/// ярлыка действий — «Передача» и «Получение», — а щелчок по «Получению» переводил и верх на
/// скрытый ярлык «Станет»: наверху открывалась пустая область без подписи. Правило: у
/// отложенного окна второго действия нет — внизу таблица без ярлыков; наверху же подписанные
/// «Было» и пустое «Станет», как в «Передать» (решение пользователя, 23.09.2026).
/// </summary>
[Collection("Настройки программы")]
public sealed class DeferredExchangeTabsTests : IDisposable
{
    private readonly TestBase _db;
    private readonly MainHost.DialogStub _dialog = new();
    private readonly MainHost.ShellStub _shell = new();
    private readonly DateTime _t0 = new(2026, 1, 1, 10, 0, 0);
    private int _step;

    public DeferredExchangeTabsTests()
    {
        _db = new TestBase();
        AppClock.UseSystemTime = true;
    }

    public void Dispose() => _db.Dispose();

    private static readonly IReadOnlyList<PhaseValueData> NoValues = Array.Empty<PhaseValueData>();

    private int CatalogRef(string name)
        => _db.Repo.FindId("Справочник объектов", "Название", name) is { } id
            ? Convert.ToInt32(id)
            : _db.Repo.InsertReturningId("Справочник объектов",
                new Dictionary<string, object?> { ["Название"] = name });

    private int Add(int subject, string name, int qty)
    {
        var moment = _t0.AddMinutes(++_step);
        _db.Repo.AddObjectsWithMerge(subject, null, moment,
            new[] { new ObjectAddData(CatalogRef(name), moment, qty, null, null) }, NoValues, NoValues);
        return _db.Repo.FindCurrentObjectByCatalog(subject, CatalogRef(name), allowNegative: true)
               ?? throw new InvalidOperationException($"объекта «{name}» нет среди текущих");
    }

    [Fact]
    public void Отложенное_окно_передачи_без_второго_действия_с_пустым_Станет()
    {
        var foreign = _db.AddSubject("Пётр");
        var bolt = Add(_db.Me, "Болт", 5);

        // Как в ExchangeObjectsViewModel.ExchangeWithoutSync: обмен (12), получаемых нет, запись отложена.
        var w = new ExchangeOperationViewModel(_db.Repo, _dialog, _shell, _db.Me, "Я сам",
            foreign, "Пётр", new[] { bolt }, Array.Empty<int>(), operationNumber: 12)
        {
            DeferWrite = true
        };
        Assert.True(w.Load());

        Assert.False(w.ShowTakeTab);      // второго действия нет – его собирает следующее окно
        Assert.False(w.ShowActionTabs);   // внизу таблица без ярлыков
        Assert.True(w.ShowAfterTab);      // наверху подписанные «Было» и пустое «Станет», как в «Передать»
        Assert.True(w.ShowAfterEmpty);    // «Станет» пуст: получаемых здесь нет
        Assert.Equal("Дальше", w.CommitText);

        // Ярлык действия внизу один; верхний «Станет» открывается сам по себе, низ не меняя.
        w.ActionTab = 1;
        Assert.Equal(0, w.ActionTab);
        Assert.Equal(0, w.ActiveTab);
        w.ActiveTab = 1;
        Assert.Equal(0, w.ActionTab);
    }

    /// <summary>
    /// ТРЕТЬЕ ОКНО (полученное, ввод по названиям): на пустом ярлыке «Было» нет ни переключателя
    /// вида, ни листания — переключать и листать там нечего (решение пользователя, 23.09.2026).
    /// </summary>
    [Fact]
    public void Третье_окно_пустой_Было_без_переключателя_и_листания()
    {
        var foreign = _db.AddSubject("Пётр");
        var w = new ManualExchangeViewModel(_db.Repo, new MainHost.StateStub(), _dialog, _shell,
            foreign, "Пётр", receive: true)
        {
            DeferWrite = true
        };

        Assert.True(w.ShowEmptyBefore);
        Assert.True(w.ShowObjectToolbar);   // открыт ярлык получаемых объектов

        w.ObjectTabIndex = 0;               // пустой «Было»
        Assert.False(w.ShowObjectToolbar);

        w.ObjectTabIndex = 1;               // обратно к объектам
        Assert.True(w.ShowObjectToolbar);
    }

    [Fact]
    public void Обычный_обмен_со_своим_по_прежнему_с_двумя_действиями()
    {
        var own = _db.AddSubject("Павел", own: true);
        var w = new ExchangeOperationViewModel(_db.Repo, _dialog, _shell, _db.Me, "Я сам", own, "Павел",
            new[] { Add(_db.Me, "Болт", 5) }, new[] { Add(own, "Гайка", 3) }, operationNumber: 12);
        Assert.True(w.Load());

        Assert.True(w.ShowTakeTab);
        Assert.True(w.ShowActionTabs);
        Assert.True(w.ShowAfterTab);
    }
}
