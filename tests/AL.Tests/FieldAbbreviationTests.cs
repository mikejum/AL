using System.Data;
using AL.Data;
using AL.Services;
using AL.ViewModels;
using AL.Views;
using Xunit;

namespace AL.Tests;

/// <summary>
/// ТЕСТ 99 (решения пользователя, 29.09.2026).
/// а) ИМЕНА СЛУЖЕБНЫХ ПОЛЕЙ – СОКРАЩЁННО ВО ВСЕХ ТАБЛИЦАХ И ФОРМАХ, полное – в подсказке: форма
///    списков объектов звала «Сч» «Составными частями», «Вщ» – «Вещественным составом», «Пл» –
///    «Плановым», «Рз» – «Резервом»; «Рабочее время» в формах и таблицах ввода писалось полностью.
///    Модель по-прежнему зовёт поле «Рабочее время» (по имени его ищут), сокращается показ, и
///    таблица ввода находит поле и по сокращённому заголовку.
/// б) «ИСТОРИЯ ОБЪЕКТА» – ТОЛЬКО «СЕТЬ»: окно открывается сетью, какой бы режим ни был запомнен.
/// </summary>
[Collection("Настройки программы")]
public sealed class FieldAbbreviationTests : IDisposable
{
    private readonly TestBase _db = new();

    public void Dispose() => _db.Dispose();

    private sealed class Dialog : IDialogService
    {
        public void ShowMessage(string message, string title = "AL") { }
        public void ShowError(string message, string title = "Ошибка") { }
        public bool Confirm(string message, string title = "Подтверждение") => false;
        public string? Prompt(string message, string title = "AL", string initial = "") => null;
    }

    /// <summary>Доступ к строкам формы списка объектов.</summary>
    private sealed class Probe : CurrentObjectsViewModel
    {
        public Probe(IReferenceRepository repo)
            : base(repo, new MainHost.StateStub(), new Dialog())
        {
        }

        public FieldEntry? Map(DataColumn col, DataRow row) => MapFormField(col, row);
    }

    [Fact]
    public void Сокращённые_имена_и_подсказки()
    {
        // Форма списка объектов.
        var table = new DataTable();
        foreach (var (name, type) in new[]
                 {
                     ("Составной", typeof(bool)), ("Сложный", typeof(bool)), ("Плановый", typeof(bool)),
                     ("Резерв", typeof(bool)), ("ТипОбъекта", typeof(int))
                 })
        {
            table.Columns.Add(name, type);
        }

        var row = table.Rows.Add(true, false, false, false, 1);
        var probe = new Probe(_db.Repo);
        var shown = new List<string>();
        foreach (DataColumn c in table.Columns)
        {
            shown.Add(probe.Map(c, row)!.Name);
        }

        Assert.Equal(new[] { "Сч", "Вщ", "Пл", "Рз", "Фт" }, shown);

        // Показ имени поля (столбец «Поле» форм, шапка таблиц ввода) и подсказка к нему.
        Assert.Equal("Труд", LocFieldConverter.Instance.Convert(WorkTimeRule.Column, typeof(string), null!,
            System.Globalization.CultureInfo.CurrentCulture));
        foreach (var s in new[] { "Фт", "Сч", "Вщ", "Пл", "Рз", "Труд" })
        {
            Assert.False(string.IsNullOrEmpty(TraitTooltipConverter.DescriptionOf(s)), $"у «{s}» нет подсказки");
        }

        // С 14.10.2026 (Труд = Пв − Ов) подсказка – описание: «Труд: потребленное время (Пв) минус отработанное (Ов)».
        Assert.Equal(WorkTimeRule.Tip, TraitTooltipConverter.DescriptionOf("Труд"));

        // Таблица ввода: столбец «Труд» ведёт к полю «Трудовое время».
        var work = new FieldEntry { Name = WorkTimeRule.Column };
        var fieldRow = new FieldTableRow(new[] { new FieldEntry { Name = "Название" }, work });
        Assert.Same(work, fieldRow.FieldForColumn("Труд"));
    }
}
