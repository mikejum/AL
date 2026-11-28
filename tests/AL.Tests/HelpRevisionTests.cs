using AL.Services;
using AL.ViewModels;
using System.Xml.Linq;
using Xunit;

namespace AL.Tests;

[Collection("Настройки программы")]
public sealed class HelpRevisionTests
{
    [Fact]
    public void Документ_Помощи_соответствует_встроенному_каталогу()
    {
        using var archive = System.IO.Compression.ZipFile.OpenRead(
            System.IO.Path.Combine(AppContext.BaseDirectory, "Help.test.docx"));
        using var stream = archive.GetEntry("word/document.xml")!.Open();
        var document = System.Xml.Linq.XDocument.Load(stream);
        System.Xml.Linq.XNamespace w = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";
        var actual = document.Descendants(w + "body").Descendants(w + "p")
            .Select(p => string.Concat(p.Descendants().Where(n => n.Name == w + "t" || n.Name == w + "tab" || n.Name == w + "br")
                .Select(n => n.Name == w + "tab" ? "\t" : n.Name == w + "br" ? "\n" : n.Value)).TrimEnd()).ToArray();
        var expected = HelpCatalog.Ru.SelectMany(article => new[] { article.Title }
            .Concat(article.Body)
            .Concat(article.SeeAlso.Count > 0 ? new[] { "См. также:" }.Concat(article.SeeAlso) : Array.Empty<string>()))
            .Select(text => text.Replace("\u0001", "").Replace("\u0002", "").TrimEnd()).ToArray();
        Assert.Equal(expected, actual);
    }

    [Fact]
    public void Главы_абзацы_ссылки_и_переключение_языка_согласованы()
        => UiThread.Run(() =>
        {
            var language = Lang.Code;
            try
            {
                Assert.Equal(54, HelpCatalog.Ru.Count);
                Assert.Equal(HelpCatalog.Ru.Count, HelpCatalogEn.Articles.Count);
                for (var i = 0; i < HelpCatalog.Ru.Count; i++)
                {
                    var ru = HelpCatalog.Ru[i];
                    var en = HelpCatalogEn.Articles[i];
                    Assert.NotEmpty(ru.Body);
                    Assert.Equal(ru.Body.Count, en.Body.Count);
                    Assert.All(en.Body, paragraph => Assert.False(string.IsNullOrWhiteSpace(paragraph)));
                    foreach (var code in new[] { "ru", "en" })
                    {
                        Lang.Set(code);
                        var expected = code == "en" ? en : ru;
                        Assert.Same(expected, HelpCatalog.Find(ru.Title));
                        Assert.Same(expected, HelpCatalog.Find(en.Title));
                        Assert.Same(expected, HelpCatalog.Same(ru));
                        Assert.Same(expected, HelpCatalog.Same(en));
                        foreach (var link in expected.SeeAlso)
                        {
                            Assert.NotNull(HelpCatalog.Find(link));
                        }
                    }
                }
            }
            finally { Lang.Set(language); }
        });

    [Theory]
    [InlineData("Контрагенты «свои» и «чужие»", "Свойства субъектов")]
    [InlineData("Субъекты «свои» и «чужие»", "Свойства субъектов")]
    [InlineData("Субъекты «свои», «чужие» и работники", "Свойства субъектов")]
    [InlineData("Own and Outside Subjects and Employees", "Свойства субъектов")]
    [InlineData("Выбор контрагента", "Свойства субъектов")]
    [InlineData("Выбор субъекта", "Свойства субъектов")]
    [InlineData("Справочники", "Свойства")]
    [InlineData("Работа с обязательствами", "Работа с плановыми объектами")]
    [InlineData("Работа с необязательствами", "Работа с плановыми объектами")]
    [InlineData("Цены и коэффициенты", "Цены и коэффициенты")]
    [InlineData("Коэффициенты", "Цены и коэффициенты")]
    [InlineData("Factors", "Цены и коэффициенты")]
    [InlineData("Добавить", "Разделить")]
    [InlineData("Принять", "Разделить")]
    [InlineData("Отправить", "Соединить")]
    [InlineData("Собрать в целое", "Соединить")]
    [InlineData("Разрезать", "Разделить")]
    [InlineData("Актуализировать", "Изменить")]
    [InlineData("Расплавить", "Изменить")]
    [InlineData("Выплатить зарплату", "Соединить")]
    [InlineData("Одолжить", "Обмен")]
    [InlineData("Тип операции (кем выполнена)", "Кем выполнена операция")]
    [InlineData("Текущие операции", "Операции Системы")]
    [InlineData("Окно выбора в Операциях", "Объекты и действия с ними")]
    [InlineData("Войти в Систему", "О программе")]
    [InlineData("Обмен извещениями с «чужими»", "Извещения")]
    [InlineData("Синхронизация учёта с контрагентами", "Извещения")]
    public void Прежние_темы_окон_открывают_новые_главы(string topic, string title)
        => UiThread.Run(() =>
        {
            var language = Lang.Code;
            try
            {
                Lang.Set("ru");
                Assert.Equal(title, HelpCatalog.Find(topic)?.Title);
            }
            finally { Lang.Set(language); }
        });
}
