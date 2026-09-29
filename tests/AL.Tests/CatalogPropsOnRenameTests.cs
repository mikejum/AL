using System;
using System.Collections.Generic;
using System.Data.OleDb;
using System.Linq;
using AL.Data;
using AL.Services;
using AL.ViewModels;
using Xunit;

namespace AL.Tests;

/// <summary>
/// НОВОЕ НАЗВАНИЕ В «СТАНЕТ» ОЧИЩАЕТ ПОЛЬЗОВАТЕЛЬСКИЕ СВОЙСТВА (тест 81, решение пользователя,
/// 23.09.2026). Строки-свойства справочника («Марка», «Сорт» …) у объекта в «Станет» окна «Изменить»
/// (и у объекта, порождаемого прочими окнами) заполняются значениями ИСХОДНОГО названия и заперты.
/// Набрали название, которого в справочнике нет, — свойства прежде лишь отпирались, а значения
/// исходного объекта оставались и молча уходили в справочник под новым названием. Теперь при
/// переходе «известное название → новое» значения очищаются; правка нового названия дальше
/// (новое → новое) введённых пользователем значений не трогает; возврат к известному названию
/// восстанавливает его значения и запирает их.
/// </summary>
[Collection("Настройки программы")]
public sealed class CatalogPropsOnRenameTests : IDisposable
{
    private readonly TestBase _db;

    public CatalogPropsOnRenameTests()
    {
        _db = new TestBase();
        AppClock.UseSystemTime = true;
    }

    public void Dispose() => _db.Dispose();

    private sealed class Dialog : IDialogService
    {
        public List<string> Messages { get; } = new();
        public void ShowMessage(string message, string title = "AL") => Messages.Add(message);
        public void ShowError(string message, string title = "Ошибка") => Messages.Add(message);
        public bool Confirm(string message, string title = "Подтверждение") => true;
        public string? Prompt(string message, string title = "AL", string initial = "") => null;
    }

    private void Run(string sql)
    {
        using var conn = new OleDbConnection($"Provider={_db.DbOptions.Provider};Data Source={_db.DbOptions.Path}");
        conn.Open();
        using var cmd = new OleDbCommand(sql, conn);
        cmd.ExecuteNonQuery();
    }

    private static FieldEntry Prop(IReadOnlyList<FieldEntry> fields, string name)
        => fields.First(f => string.Equals(f.Name, name, StringComparison.OrdinalIgnoreCase));

    [Fact]
    public void Новое_название_очищает_свойства_исходного_а_правка_нового_их_не_трогает()
    {
        // Пользовательский столбец справочника и известное название с его значением.
        Run("ALTER TABLE [Справочник объектов] ADD COLUMN [Марка] TEXT(255)");
        _db.Repo.InsertReturningId("Справочник объектов",
            new Dictionary<string, object?> { ["Название"] = "Стол", ["Марка"] = "Люкс" });

        var catalog = new ObjectCatalogFields(_db.Repo, new Dialog());

        // Как в «Изменить»: «Станет» открывается с названием исходного объекта.
        var fields = catalog.BuildFields("Стол");
        var mark = Prop(fields, "Марка");
        Assert.Equal("Люкс", mark.Value);
        Assert.True(mark.IsReadOnly);

        // Набрали новое название — свойства исходного объекта очищены и открыты.
        catalog.AdjustCore("Столик", fields);
        Assert.Equal(string.Empty, mark.Value);
        Assert.False(mark.IsReadOnly);

        // Введённое пользователем значение переживает дальнейшую правку нового названия.
        mark.Value = "Эконом";
        catalog.AdjustCore("Столик письменный", fields);
        Assert.Equal("Эконом", mark.Value);
        Assert.False(mark.IsReadOnly);

        // Вернулись к известному названию — его значения восстановлены и заперты.
        catalog.AdjustCore("Стол", fields);
        Assert.Equal("Люкс", mark.Value);
        Assert.True(mark.IsReadOnly);

        // И снова новое — снова чисто.
        catalog.AdjustCore("Табурет", fields);
        Assert.Equal(string.Empty, mark.Value);
    }
}
