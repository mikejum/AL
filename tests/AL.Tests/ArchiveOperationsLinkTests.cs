using System;
using System.Collections.Generic;
using System.Data;
using System.Data.OleDb;
using System.Linq;
using AL.Data;
using AL.Services;
using AL.ViewModels;
using Xunit;

namespace AL.Tests;

/// <summary>
/// ПЕРЕХОДЫ «АРХИВ ЦЕН» ↔ «ОПЕРАЦИИ» (решение пользователя, 13.09.2026).
/// • из «Операций» значок «Посмотреть цены операции» открывает «Архив цен» с выделенными строками,
///   которые записал блок выделенной операции; не записал ничего — сообщение;
/// • из «Архива цен» значок «Перейти к операции» ведёт на ПОЛЬЗОВАТЕЛЬСКУЮ операцию блока строки;
///   строку вписал пользователь — сообщение;
/// • страница «Операции» ищется точно по типу: «16. Исправить» — её наследник и стоит в меню раньше.
/// </summary>
[Collection("Настройки программы")]
public sealed class ArchiveOperationsLinkTests : IDisposable
{
    private const string Currency = "RUB";

    private readonly TestBase _db;
    private readonly DateTime _t0 = new(2026, 1, 1, 10, 0, 0);
    private int _step;
    private readonly bool _wasAutoPrice;
    private readonly bool _wasService;

    public ArchiveOperationsLinkTests()
    {
        _db = new TestBase();
        AppClock.UseSystemTime = true;
        _wasAutoPrice = UserSettings.Current.AutoPrice;
        _wasService = UserSettings.Current.ShowServiceRecords;
        UserSettings.Current.AutoPrice = true;
        UserSettings.Current.ShowServiceRecords = true;   // служебные операции блока видны — выбор между ними и проверяется
    }

    public void Dispose()
    {
        UserSettings.Current.AutoPrice = _wasAutoPrice;
        UserSettings.Current.ShowServiceRecords = _wasService;
        _db.Dispose();
    }

    private DateTime Moment() => _t0.AddMinutes(++_step);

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
        public object? Shown { get; private set; }
        public object? OverlayContent => Shown;
        public bool IsModalActive => false;
        public int ModalGeneration => 0;
        public bool IsMenuBlocked => false;

        public bool? ShowModal(object content, bool blocksMenu = true)
        {
            Shown = content;
            return true;
        }

        public void CloseModal(bool? result) { }
        public void CloseAllModals() { }
    }

    private sealed class State : IAppState
    {
        public event System.ComponentModel.PropertyChangedEventHandler? PropertyChanged { add { } remove { } }
        public string CurrentSubjectName { get; set; } = "Я сам";
        public int? CurrentSubjectId { get; set; }
        public int? LastCounterpartyId { get; set; }
        public string LastCounterpartyName { get; set; } = string.Empty;
        public bool IncludeFutureInReports { get; set; }
        public bool ShowServiceRecords { get; set; } = true;
        public bool AutoPrice { get; set; } = true;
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

    private object? Scalar(string sql, params object[] args)
    {
        using var conn = new OleDbConnection($"Provider={_db.DbOptions.Provider};Data Source={_db.DbOptions.Path}");
        conn.Open();
        using var cmd = new OleDbCommand(sql, conn);
        foreach (var a in args)
        {
            cmd.Parameters.AddWithValue("?", a);
        }

        var v = cmd.ExecuteScalar();
        return v is DBNull ? null : v;
    }

    private int CatalogRef(string name)
        => _db.Repo.FindId("Справочник объектов", "Название", name) is { } id
            ? Convert.ToInt32(id)
            : _db.Repo.InsertReturningId("Справочник объектов", new Dictionary<string, object?> { ["Название"] = name });

    private int Add(int subject, string name, int? qty = null, decimal? sum = null)
    {
        var moment = Moment();
        _db.Repo.AddObjectsWithMerge(subject, null, moment,
            new[] { new ObjectAddData(CatalogRef(name), moment, qty, null, sum) }, NoValues, NoValues);
        return _db.Repo.FindCurrentObjectByCatalog(subject, CatalogRef(name), allowNegative: true)
               ?? throw new InvalidOperationException($"объекта «{name}» нет");
    }

    private void MarkMoney(string name)
    {
        CatalogRef(name);
        var table = string.Empty;
        for (var attempt = 0; attempt < 3 && table.Length == 0; attempt++)
        {
            _db.Repo.EnsureObjectCurrencyField();
            table = Scalar("SELECT [Таблица] FROM [Доп справочники] WHERE [Владелец] = 'Справочник объектов' AND [Поле] = 'Название'") as string ?? string.Empty;
        }

        Assert.False(table.Length == 0, "не удалось завести второй уровень «Названия» с «Валютой»");
        Scalar($"INSERT INTO [{table}] ([Название], [Валюта]) VALUES (?, ?)", name, Currency);
    }

    /// <summary>Купить у своего 5 болтов за 100 рублей: блок с несколькими операциями и строкой цены.</summary>
    private int BuyFromOwn()
    {
        MarkMoney("Рубль");
        var own = _db.AddSubject("Павел", own: true);
        var rubles = Add(_db.Me, "Рубль", sum: 100m);
        var bolts = Add(own, "Болт", qty: 5);
        Add(_db.Me, "Болт", qty: 2);   // у себя болты уже есть — получение авто-соединится (служебная операция)
        var reg = Moment();
        var side = new ExchangeSideInput(reg, reg, null, NoValues, NoValues, NoValues);
        _db.Repo.ExchangeObjects(_db.Me, own, new[] { new MergePartInput(rubles, true, null, null, null) },
            new[] { new MergePartInput(bolts, true, null, null, null) }, side, side, 12, Currency);
        return Convert.ToInt32(Scalar("SELECT MAX([ID]) FROM [Операционные блоки]"));
    }

    private CurrentOperationsViewModel Operations()
        => new(_db.Repo, new State { CurrentSubjectId = _db.Me }, _dialog, _shell);

    private static int IdOf(DataRowView? row) => row is null ? 0 : Convert.ToInt32(row["ID"]);

    [Fact]
    public void Из_операций_архив_открывается_с_выделенными_строками_блока()
    {
        var block = BuyFromOwn();
        var rows = _db.Repo.PriceArchiveRowsOfBlock(block);
        Assert.NotEmpty(rows);

        var page = Operations();
        page.Load();

        // Выделена служебная операция блока — цены те же: они записаны блоком, а не операцией.
        page.SelectedRow = page.View!.Cast<DataRowView>()
            .First(r => Convert.ToInt32(r["Блок"]) == block && IdOf(r) != _db.Repo.UserOperationOfBlock(block));
        page.OpenPrices();

        var archive = Assert.IsType<PriceArchiveViewModel>(_shell.Shown);
        Assert.Equal(rows, archive.PendingSelectIds);
        Assert.Contains(IdOf(archive.SelectedRow), rows);
        Assert.Empty(_dialog.Messages);
    }

    [Fact]
    public void Из_операций_без_цен_сообщение()
    {
        Add(_db.Me, "Гвоздь", qty: 3);
        var page = Operations();
        page.Load();
        page.SelectedRow = page.View!.Cast<DataRowView>().First();

        page.OpenPrices();

        Assert.Null(_shell.Shown);
        Assert.Contains("Эта операция в «Архив цен» ничего не записывала.", _dialog.Messages);
    }

    [Fact]
    public void Переход_к_блоку_встаёт_на_пользовательскую_операцию()
    {
        var block = BuyFromOwn();
        var user = _db.Repo.UserOperationOfBlock(block);
        Assert.NotNull(user);
        Assert.Equal(0, Convert.ToInt32(Scalar("SELECT IIF([Создание] IS NULL, 0, [Создание]) FROM [Операции] WHERE [ID] = ?", user!.Value)));
        Assert.True(Convert.ToInt32(Scalar("SELECT COUNT(*) FROM [Операции] WHERE [Блок] = ?", block)) > 1, "в блоке должно быть несколько операций");

        var page = Operations();
        page.FocusBlock(block);

        Assert.Equal(user.Value, IdOf(page.SelectedRow));
    }

    /// <summary>
    /// ПЕРВЫЙ ПЕРЕХОД ЗА СЕАНС (ошибка, найденная пользователем): страница «Операции» ещё не
    /// открывалась, её фильтр стоит на моменте запуска — операция, записанная позже, находиться обязана.
    /// </summary>
    [Fact]
    public void Первый_переход_находит_операцию_записанную_после_запуска()
    {
        var page = Operations();   // «запуск программы»: страница создана, но не открыта

        MarkMoney("Рубль");
        var own = _db.AddSubject("Павел", own: true);
        var rubles = Add(_db.Me, "Рубль", sum: 100m);
        var bolts = Add(own, "Болт", qty: 5);
        var reg = DateTime.Now.AddMinutes(3);   // записана уже после создания страницы
        reg = reg.AddTicks(-(reg.Ticks % TimeSpan.TicksPerMinute));
        var side = new ExchangeSideInput(reg, reg, null, NoValues, NoValues, NoValues);
        _db.Repo.ExchangeObjects(_db.Me, own, new[] { new MergePartInput(rubles, true, null, null, null) },
            new[] { new MergePartInput(bolts, true, null, null, null) }, side, side, 12, Currency);
        var block = Convert.ToInt32(Scalar("SELECT MAX([ID]) FROM [Операционные блоки]"));

        page.FocusBlock(block);

        Assert.Empty(_dialog.Messages);
        Assert.Equal(_db.Repo.UserOperationOfBlock(block), IdOf(page.SelectedRow));
    }

    [Fact]
    public void Из_архива_строка_пользователя_к_операции_не_ведёт()
    {
        _db.Repo.ArchivePrice("Гайка", 3m, null, null, null);
        var archive = PriceArchiveViewModel.Create(_db.Repo, _dialog, _shell, 1);
        archive.Load();
        archive.SelectedRow = archive.View!.Cast<DataRowView>().Single();

        Assert.Null(archive.SelectedBlock);
        archive.OpenOperations();

        Assert.Contains("Запись внесена пользователем – операции, записавшей её, нет.", _dialog.Messages);
    }

    [Fact]
    public void Из_архива_автоматическая_строка_знает_свой_блок()
    {
        var block = BuyFromOwn();
        var archive = PriceArchiveViewModel.Create(_db.Repo, _dialog, _shell, 1);
        archive.Load();
        archive.SelectedRow = archive.View!.Cast<DataRowView>().First(r => _db.Repo.PriceArchiveRowsOfBlock(block).Contains(IdOf(r)));

        Assert.Equal(block, archive.SelectedBlock);
        Assert.True(archive.ShowOperationsLink);
    }

    [Fact]
    public void Страница_операций_ищется_точно_по_типу_а_не_наследник()
    {
        var state = new State { CurrentSubjectId = _db.Me };
        var fix = new FixOperationsViewModel(_db.Repo, state, _dialog, _shell);
        var operations = new CurrentOperationsViewModel(_db.Repo, state, _dialog, _shell);

        // Наследник стоит раньше — как «16. Исправить» в разделе «I. Действия».
        var found = MainViewModel.FindPageIn<CurrentOperationsViewModel>(new NavItemViewModel[] { fix, operations });

        Assert.Same(operations, found);
    }
}
