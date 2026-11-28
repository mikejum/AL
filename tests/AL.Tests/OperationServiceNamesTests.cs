using System.Text.Json;
using AL.Data;
using AL.Services;
using Xunit;

namespace AL.Tests;

public sealed class OperationServiceNamesTests
{
    [Theory]
    [InlineData("Тип (Преобразование)", "Преобразование")]
    [InlineData("Тип (Кем выполнено)", "Кем выполнено")]
    public void Сохранённые_поля_читаются_под_новым_названием(string oldName, string newName)
    {
        var reportJson = JsonSerializer.Serialize(new { Category = "Операция", Name = oldName });
        var report = JsonSerializer.Deserialize<SavedChar>(reportJson)!;
        Assert.Equal(newName, report.Name);
        var traceJson = JsonSerializer.Serialize(new { Section = "Операции", Field = oldName, Values = new[] { "Принять" } });
        var trace = JsonSerializer.Deserialize<SavedTraceCondition>(traceJson)!;
        Assert.Equal(newName, trace.Field);
        Assert.Equal(new[] { newName == OperationTransform.Field ? OperationTransform.Create : "Принять" }, trace.Values);
        Assert.True(OperationAction.IsService(oldName));
        Assert.True(OperationAction.IsService(newName));
    }

    [Fact]
    public void Названия_деревьев_берутся_из_общих_полей()
    {
        Assert.Equal("Преобразование", OperationTransform.Field);
        Assert.Equal("Кем выполнено", OperationKind.Field);
    }
}