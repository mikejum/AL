using System;
using System.Collections.Generic;
using System.Data.OleDb;
using System.Globalization;
using System.Linq;
using AL.Data;
using AL.Services;
using AL.ViewModels;
using Xunit;
using Xunit.Abstractions;

namespace AL.Tests;

/// <summary>Тест пользователя № 11 (13.09.2026): штучный объект переводится в новый весовой.</summary>
public sealed class FormatChangePieceToWeightTests : FormatChangeFactorTests
{
    public FormatChangePieceToWeightTests(ITestOutputHelper output) : base(output, pieceToWeight: true) { }
}

/// <summary>Тест пользователя № 12 (13.09.2026): весовой объект переводится в новый штучный.</summary>
public sealed class FormatChangeWeightToPieceTests : FormatChangeFactorTests
{
    public FormatChangeWeightToPieceTests(ITestOutputHelper output) : base(output, pieceToWeight: false) { }
}

/// <summary>
/// КОЭФФИЦИЕНТЫ ПЕРЕВОДА ПРИ СМЕНЕ ФОРМАТА В «ИЗМЕНИТЬ».
/// а) масса при изменении сохраняется: известны и штуки, и масса одного и того же — вес штуки
///    («К→М» штучного названия) = масса / штуки, штук на единицу массы («М→К» весового) = штуки / масса;
/// б) запись обоим названиям — в «Справочник объектов» и в «Архив цен»;
/// в) ВОПРОСА БОЛЬШЕ НЕТ (решение пользователя, 19.09.2026): коэффициенты пишутся, если включён
///    параметр системы «Высчитывать коэффициенты перевода автоматически»; выключен — операция без записи.
/// Коэффициенты уже такие же либо результат плановый — ничего не пишется.
/// Ожидаемые значения считаются из введённых чисел, а не вписаны готовыми.
/// </summary>
public abstract class FormatChangeFactorTests : IDisposable
{
    private readonly TestBase _db;
    private readonly ITestOutputHelper _out;
    private readonly bool _pieceToWeight;
    private readonly DateTime _t0 = new(2026, 1, 1, 10, 0, 0);
    private int _step;

    protected FormatChangeFactorTests(ITestOutputHelper output, bool pieceToWeight)
    {
        _db = new TestBase();
        _out = output;
        _pieceToWeight = pieceToWeight;
    }

    public void Dispose() => _db.Dispose();

    private static readonly IReadOnlyList<PhaseValueData> NoValues = Array.Empty<PhaseValueData>();

    private DateTime Moment() => _t0.AddMinutes(++_step);

    // ---------------- заглушки окружения окна ----------------

    private sealed class Dialog : IDialogService
    {
        public bool Answer { get; set; } = true;
        public List<string> Messages { get; } = new();
        public List<string> Questions { get; } = new();

        public void ShowMessage(string message, string title = "AL") => Messages.Add(message);

        public void ShowError(string message, string title = "Ошибка") => Messages.Add(message);

        public bool Confirm(string message, string title = "Подтверждение")
        {
            Questions.Add(message);
            return Answer;
        }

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

    // ---------------- данные ----------------

    /// <summary>Исходный объект: 10 штук «Моркови» либо 2,5 кг «Сахара».</summary>
    private string SourceName => _pieceToWeight ? "Морковь" : "Сахар";

    /// <summary>Новое название — другой формат требует другого названия.</summary>
    private string TargetName => _pieceToWeight ? "Морковь весовая" : "Сахар кусковой";

    private string PieceName => _pieceToWeight ? SourceName : TargetName;

    private string WeightName => _pieceToWeight ? TargetName : SourceName;

    private int CatalogRef(string name)
        => _db.Repo.FindId("Справочник объектов", "Название", name) is { } id
            ? Convert.ToInt32(id)
            : _db.Repo.InsertReturningId("Справочник объектов",
                new Dictionary<string, object?> { ["Название"] = name });

    private int AddSource()
    {
        var moment = Moment();
        _db.Repo.AddObjectsWithMerge(_db.Me, null, moment,
            new[] { new ObjectAddData(CatalogRef(SourceName), moment, _pieceToWeight ? 10 : null, _pieceToWeight ? null : 2.5d, null) },
            NoValues, NoValues);
        return _db.Repo.FindCurrentObjectByCatalog(_db.Me, CatalogRef(SourceName), allowNegative: true)
               ?? throw new InvalidOperationException("исходного объекта нет");
    }

    private ModifyOperationViewModel Open(int id)
    {
        var w = new ModifyOperationViewModel(_db.Repo, new State { CurrentSubjectId = _db.Me }, _dialog, new Shell(), new[] { id });
        Assert.True(w.Load());
        return w;
    }

    private static string Num(double v) => v.ToString(CultureInfo.CurrentCulture);

    /// <summary>
    /// «Было»: взять штук/массы (null — целиком). «Станет»: новое название и число другого формата.
    /// Возвращает взятые штуки и массу — по ним и считаются ожидаемые коэффициенты.
    /// </summary>
    private (int Count, double Mass) Fill(ModifyOperationViewModel w, double resultNumber, double? taken = null)
    {
        var before = w.BeforeRows[0];
        if (taken is double t)
        {
            (_pieceToWeight ? before.QtyField : before.MassField).Value = Num(t);
        }

        var after = w.AfterRows[0];
        after.NameField.Value = TargetName;
        if (_pieceToWeight)
        {
            after.QtyField.Value = string.Empty;
            after.MassField.Value = Num(resultNumber);
            return ((int)(taken ?? 10), resultNumber);
        }

        after.MassField.Value = string.Empty;
        after.QtyField.Value = Num(resultNumber);
        return ((int)resultNumber, taken ?? 2.5d);
    }

    private bool Commit(ModifyOperationViewModel w)
    {
        var ok = w.TryCommit();
        foreach (var m in _dialog.Messages) _out.WriteLine("сообщение: " + m);
        foreach (var q in _dialog.Questions) _out.WriteLine("вопрос: " + q);
        return ok;
    }


    /// <summary>Строки «Архива цен» названия: (К→М, М→К).</summary>
    private List<(double? ToMass, double? ToQty)> Archive(string name)
    {
        using var conn = new OleDbConnection($"Provider={_db.DbOptions.Provider};Data Source={_db.DbOptions.Path}");
        conn.Open();
        using var cmd = new OleDbCommand(
            $"SELECT [{PriceCatalog.ToMass}], [{PriceCatalog.ToQty}] FROM [{PriceCatalog.Archive}] WHERE [{PriceCatalog.Owner}] = ?", conn);
        cmd.Parameters.Add("?", OleDbType.VarWChar).Value = name;
        using var r = cmd.ExecuteReader();
        var rows = new List<(double?, double?)>();
        while (r.Read())
        {
            rows.Add((r[0] is null or DBNull ? null : Convert.ToDouble(r[0]), r[1] is null or DBNull ? null : Convert.ToDouble(r[1])));
        }

        return rows;
    }

    private static bool Near(double? a, double b) => a is double x && Math.Abs(x - b) <= 1e-9 * Math.Max(1d, Math.Abs(b));

    private void AssertWritten(int count, double mass)
    {
        var toMass = mass / count;
        var toQty = count / mass;
        _out.WriteLine($"ожидается: К→М «{PieceName}» = {toMass}, М→К «{WeightName}» = {toQty}");

        Assert.True(Near(_db.Repo.FactorsOfName(PieceName)?.ToMass, toMass), "К→М в справочнике");
        Assert.True(Near(_db.Repo.FactorsOfName(WeightName)?.ToQty, toQty), "М→К в справочнике");
        Assert.Contains(Archive(PieceName), a => Near(a.ToMass, toMass));
        Assert.Contains(Archive(WeightName), a => Near(a.ToQty, toQty));
    }

    // ================= Параметр включён — запись обоим без вопроса =================

    [Fact]
    public void Запись_обоих_коэффициентов_без_вопроса()
    {
        var source = AddSource();
        var w = Open(source);
        var (count, mass) = Fill(w, _pieceToWeight ? 1.5d : 10d);

        Assert.True(Commit(w));
        Assert.Empty(_dialog.Questions);
        Assert.DoesNotContain(source, _db.LiveObjectIds());                   // операция выполнена
        AssertWritten(count, mass);

        // Строки архива с новыми коэффициентами ссылаются на блок операции (решение пользователя, 13.09.2026).
        using var conn = new OleDbConnection($"Provider={_db.DbOptions.Provider};Data Source={_db.DbOptions.Path}");
        conn.Open();
        using var block = new OleDbCommand("SELECT MAX([ID]) FROM [Операционные блоки]", conn);
        var lastBlock = Convert.ToInt32(block.ExecuteScalar());
        foreach (var name in new[] { PieceName, WeightName })
        {
            using var last = new OleDbCommand(
                "SELECT TOP 1 [Блок] FROM [Архив цен] WHERE [Название] = ? ORDER BY [ID] DESC", conn);
            last.Parameters.AddWithValue("?", name);
            Assert.Equal(lastBlock, Convert.ToInt32(last.ExecuteScalar()));
        }
    }

    [Fact]
    public void Считается_по_взятой_части()
    {
        var w = Open(AddSource());
        var (count, mass) = Fill(w, _pieceToWeight ? 0.6d : 4d, taken: _pieceToWeight ? 4d : 1d);

        Assert.True(Commit(w));
        Assert.Empty(_dialog.Questions);
        AssertWritten(count, mass);
    }

    // ================= Параметр выключен — операция без записи =================

    [Fact]
    public void Параметр_выключен_операция_без_записи()
    {
        var saved = UserSettings.Current.AutoFactors;
        UserSettings.Current.AutoFactors = false;
        try
        {
            var source = AddSource();
            var w = Open(source);
            Fill(w, _pieceToWeight ? 1.5d : 10d);

            Assert.True(Commit(w));
            Assert.Empty(_dialog.Questions);
            Assert.DoesNotContain(source, _db.LiveObjectIds());               // операция выполнена
            Assert.Null(_db.Repo.FactorsOfName(PieceName)?.ToMass);
            Assert.Null(_db.Repo.FactorsOfName(WeightName)?.ToQty);
        }
        finally
        {
            UserSettings.Current.AutoFactors = saved;
        }
    }

    // ================= Без вопроса =================

    [Fact]
    public void Коэффициенты_те_же_вопроса_нет()
    {
        var source = AddSource();
        var result = _pieceToWeight ? 1.5d : 10d;
        var (count, mass) = _pieceToWeight ? (10, result) : ((int)result, 2.5d);

        // Оба коэффициента уже такие, какие выйдут из операции.
        CatalogRef(TargetName);
        Assert.True(_db.Repo.SetNameFactor(PieceName, true, mass / count));
        Assert.True(_db.Repo.SetNameFactor(WeightName, false, count / mass));

        var w = Open(source);
        Fill(w, result);

        Assert.True(Commit(w));
        Assert.Empty(_dialog.Questions);
    }

    [Fact]
    public void Плановая_операция_вопроса_нет()
    {
        var w = Open(AddSource());
        w.Fields.First(f => f.Name == ModifyOperationViewModel.FOpTime).Value =
            AppClock.Now.AddDays(7).ToString(ModifyOperationViewModel.DateFormat, CultureInfo.CurrentCulture);
        Fill(w, _pieceToWeight ? 1.5d : 10d);

        Assert.True(Commit(w));
        Assert.Empty(_dialog.Questions);
        Assert.Null(_db.Repo.FactorsOfName(PieceName)?.ToMass);
        Assert.Null(_db.Repo.FactorsOfName(WeightName)?.ToQty);
    }
}
