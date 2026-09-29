using System;
using System.Collections.Generic;
using System.Data;
using System.Data.OleDb;
using System.Linq;
using AL.Data;
using AL.Services;
using AL.ViewModels;
using Xunit;
using Xunit.Abstractions;

namespace AL.Tests;

/// <summary>
/// «ИСПРАВИТЬ ТЕКСТ» ОПЕРАЦИИ, ЧЬЁ ПОРОЖДЕНИЕ УЖЕ ПЕРЕИМЕНОВАНО И УДАЛЕНО (тест пользователя № 27, 14.09.2026).
/// Добавлено свойство. Собраны А и Б в В с заполненным новым свойством; В переименован в С («Изменить»);
/// С удалён. Затем в операции сборки значение свойства исправлено («Исправить текст»):
/// а) значение корректно изменилось.
/// Варианты (уточнение пользователя): свойство фазы по приходу и свойство операции. Свойства объектов
/// правятся в Справочнике — не здесь.
/// Окно проходится тем же путём, что у пользователя: «Исправить текст» → «Выбрать для исправления» → окно.
/// </summary>
public sealed class CorrectTextAfterChainTests : IDisposable
{
    private const string FieldName = "Упаковка";
    // С заглавной: значения свойств Система записывает с заглавной буквы.
    private const string Was = "Коробка";
    private const string Becomes = "Ящик";

    private readonly TestBase _db;
    private readonly ITestOutputHelper _out;
    private readonly DateTime _t0 = new(2026, 1, 1, 10, 0, 0);
    private int _step;

    public CorrectTextAfterChainTests(ITestOutputHelper output)
    {
        _db = new TestBase();
        _out = output;
    }

    public void Dispose() => _db.Dispose();

    private DateTime Moment() => _t0.AddMinutes(++_step);

    private static readonly IReadOnlyList<PhaseValueData> NoValues = Array.Empty<PhaseValueData>();

    // ---------------- заглушки окружения окна ----------------

    private sealed class Dialog : IDialogService
    {
        public List<string> Messages { get; } = new();
        public void ShowMessage(string message, string title = "AL") => Messages.Add(message);
        public void ShowError(string message, string title = "Ошибка") => Messages.Add(message);
        public bool Confirm(string message, string title = "Подтверждение") => true;
        public string? Prompt(string message, string title = "AL", string initial = "") => null;
    }

    /// <summary>Окно исправления отдаётся тесту — он правит значение и «нажимает» «Исправить».</summary>
    private sealed class Shell : IShellHost
    {
        public Func<object, bool?> OnModal { get; set; } = _ => false;
        public object? OverlayContent => null;
        public bool IsModalActive => false;
        public int ModalGeneration => 0;
        public bool IsMenuBlocked => false;
        public bool? ShowModal(object content, bool blocksMenu = true) => OnModal(content);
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
    private readonly Shell _shell = new();

    // ---------------- данные ----------------

    private int Scalar(string sql, params object[] args)
    {
        using var conn = new OleDbConnection($"Provider={_db.DbOptions.Provider};Data Source={_db.DbOptions.Path}");
        conn.Open();
        using var cmd = new OleDbCommand(sql, conn);
        foreach (var a in args)
        {
            cmd.Parameters.AddWithValue("?", a);
        }

        return Convert.ToInt32(cmd.ExecuteScalar());
    }

    private int CatalogRef(string name)
        => _db.Repo.FindId("Справочник объектов", "Название", name) is { } id
            ? Convert.ToInt32(id)
            : _db.Repo.InsertReturningId("Справочник объектов", new Dictionary<string, object?> { ["Название"] = name });

    private int? Find(string name) => _db.Repo.FindCurrentObjectByCatalog(_db.Me, CatalogRef(name), allowNegative: true);

    private int Obj(string name) => Find(name) ?? throw new InvalidOperationException($"объекта «{name}» нет среди текущих");

    private void Add(string name)
    {
        var moment = Moment();
        _db.Repo.AddObjectsWithMerge(_db.Me, null, moment,
            new[] { new ObjectAddData(CatalogRef(name), moment, 1, null, null) }, NoValues, NoValues);
    }

    /// <summary>
    /// Сценарий пользователя. Возвращает блок сборки и номер нового поля.
    /// <paramref name="phase"/> — свойство фазы по приходу, иначе — свойство операции.
    /// </summary>
    private (int MergeBlock, int FieldId) Build(bool phase)
    {
        // Добавить свойство — тем же путём, что окно полей.
        var fieldId = phase
            ? _db.Repo.InsertReturningId("Поля фазы", new Dictionary<string, object?>
                { ["Расходы"] = false, ["Название поля"] = FieldName, ["Порядок"] = 100 })
            : _db.Repo.InsertReturningId("Поля операции", new Dictionary<string, object?>
                { ["Название поля"] = FieldName, ["Порядок"] = 100 });

        Add("А");
        Add("Б");

        // Собрать А и Б в В, заполнив новое свойство.
        var value = new[] { new PhaseValueData(fieldId, Was) };
        var moment = Moment();
        _db.Repo.MergeObjectParts(
            new[] { new MergePartInput(Obj("А"), true, null, null, null), new MergePartInput(Obj("Б"), true, null, null, null) },
            moment, moment, "В", new Dictionary<string, object?>(), null,
            NoValues, phase ? value : NoValues, phase ? NoValues : value,
            mix: false, newSum: null, newQty: 1, newMass: null);
        var mergeBlock = Scalar("SELECT MAX([ID]) FROM [Операционные блоки]");

        // Переименовать В в С.
        moment = Moment();
        _db.Repo.ModifyObjects(new[] { new ModifyObjectInput(Obj("В"), 1, null, null, "С") },
            moment, moment, null, NoValues, NoValues, NoValues);

        // Удалить С.
        moment = Moment();
        _db.Repo.DeleteObjectParts(new[] { new MergePartInput(Obj("С"), WholeObject: true, null, null, null) },
            moment, moment, null, NoValues, NoValues);
        Assert.Null(Find("С"));

        return (mergeBlock, fieldId);
    }

    /// <summary>Действующее значение поля в операции сборки (по цепочке исправлений).</summary>
    private string? Current(int mergeOp, int fieldId, bool phase)
    {
        var data = _db.Repo.GetOperationCorrection(mergeOp);
        if (!phase)
        {
            return data.OperationValues.TryGetValue(fieldId, out var v) ? v : null;
        }

        return data.Phases.Where(p => !p.IsExpense)
            .Select(p => p.Values.TryGetValue(fieldId, out var pv) ? pv : null)
            .FirstOrDefault(x => x is not null);
    }

    [Theory]
    [InlineData(true)]    // свойство фазы по приходу
    [InlineData(false)]   // свойство операции
    public void Тест27_исправление_свойства_в_операции_сборки(bool phase)
    {
        var (mergeBlock, fieldId) = Build(phase);
        var mergeOp = Scalar("SELECT TOP 1 [ID] FROM [Операции] WHERE [Блок] = ? AND [Создание] = 0 ORDER BY [ID]", mergeBlock);
        Assert.Equal(Was, Current(mergeOp, fieldId, phase));

        // «Исправить текст»: курсор на операции сборки, «Выбрать для исправления».
        var page = new FixOperationsViewModel(_db.Repo, new State { CurrentSubjectId = _db.Me }, _dialog, _shell);
        page.FocusBlock(mergeBlock);
        Assert.Equal(mergeOp, Convert.ToInt32(((DataRowView)page.SelectedRow!)["ID"]));

        CorrectOperationViewModel? window = null;
        _shell.OnModal = content =>
        {
            window = Assert.IsType<CorrectOperationViewModel>(content);
            var field = window.AfterFields.Single(f => f.SourceFieldId == fieldId
                && (phase ? f.FieldGroup?.StartsWith("phase:") == true : f.FieldGroup == "operation")
                && f.Value == Was);
            field.Value = Becomes;
            return window.TryCommit();
        };

        Assert.True(page.RunAction());
        _dialog.Messages.ForEach(m => _out.WriteLine("сообщение: " + m));
        Assert.NotNull(window);
        Assert.Empty(_dialog.Messages);

        // а) Значение свойства корректно изменилось.
        Assert.Equal(Becomes, Current(mergeOp, fieldId, phase));
    }
}
