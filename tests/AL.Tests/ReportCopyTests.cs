using System.Text.Json;
using System.Text.Json.Nodes;
using AL.Services;
using Xunit;

namespace AL.Tests;

public sealed class ReportCopyTests
{
    [Fact]
    public void Исключение_сохраняется_в_JSON_и_копии_отчёта()
    {
        var source = new SavedReport { Name = "Исключение",
            Hierarchy = new() { new() { Category = "Объект", Name = "Название",
                FilterValues = new() { "Гайка" }, FilterNegated = true } },
            ColumnHierarchy = new() { new() { Category = "Субъект", Name = "Имя",
                FilterValues = new() { "[пусто]" }, FilterNegated = true } } };
        var loaded = JsonSerializer.Deserialize<SavedReport>(JsonSerializer.Serialize(source))!;
        var copy = loaded.CopyAs("Копия");
        Assert.True(copy.Hierarchy[0].FilterNegated);
        Assert.True(copy.ColumnHierarchy[0].FilterNegated);
        Assert.Equal("Гайка", copy.Hierarchy[0].FilterValues[0]);
        Assert.False(JsonSerializer.Deserialize<SavedChar>("{}")!.FilterNegated);
    }
    [Fact]
    public void Копия_формы_сохраняет_лист_и_ссылки_без_общих_изменяемых_коллекций()
    {
        var source = new SavedForm { Name = "Исходная", Elements = new() {
            new() { Kind = FormElement.CellKind, ReportId = "report", Path = new() { "Объект" }, ObjectIds = new() { 4 }, X = 20, Y = 30 }
        } };
        var copy = source.CopyAs("Копия");
        Assert.Equal("Копия", copy.Name);
        Assert.Equal("report", copy.Elements[0].ReportId);
        Assert.Equal(20, copy.Elements[0].X);
        copy.Elements[0].Path![0] = "Другой";
        copy.Elements[0].ObjectIds!.Clear();
        Assert.Equal("Объект", source.Elements[0].Path![0]);
        Assert.Single(source.Elements[0].ObjectIds!);
    }

    [Fact]
    public void Балансовая_копия_сохраняет_все_настройки_с_новой_идентичностью()
    {
        var source = new SavedReport
        {
            Name = "Исходный", Id = "original", UseFactors = true, HideZeroValues = true,
            SubjectIds = new() { 7, 9 },
            Hierarchy = new() { new() { Category = "Объект", Name = "Название", FilterValues = new() { "Стол" } } }
        };
        var copy = source.CopyAs("Копия");
        Assert.Equal("Копия", copy.Name);
        Assert.NotEqual(source.Id, copy.Id);
        SameSettings(source, copy);
        copy.Hierarchy[0].FilterValues[0] = "Стул";
        copy.SubjectIds.Add(10);
        Assert.Equal("Стол", source.Hierarchy[0].FilterValues[0]);
        Assert.Equal(2, source.SubjectIds.Count);
        Assert.Equal("Исходный", source.Name);
    }

    [Fact]
    public void Трассировочная_копия_не_меняет_условия_исходного_отчёта()
    {
        var source = new SavedTraceReport
        {
            Name = "Исходный", Id = "original", UseFactors = true, FactorMode = 1,
            Rows = new() { new() { Name = "Строка", Conditions = new() {
                new() { Section = "Объект", Field = "Название", Values = new() { "Стол" } }
            } } }
        };
        var copy = source.CopyAs("Копия");
        Assert.Equal("Копия", copy.Name);
        Assert.NotEqual(source.Id, copy.Id);
        SameSettings(source, copy);
        copy.Rows[0].Conditions[0].Values.Clear();
        Assert.Single(source.Rows[0].Conditions[0].Values);
    }

    private static void SameSettings<T>(T source, T copy)
    {
        var a = JsonNode.Parse(JsonSerializer.Serialize(source))!.AsObject();
        var b = JsonNode.Parse(JsonSerializer.Serialize(copy))!.AsObject();
        foreach (var key in new[] { "Name", "Id" }) { a.Remove(key); b.Remove(key); }
        Assert.Equal(a.ToJsonString(), b.ToJsonString());
    }
}
