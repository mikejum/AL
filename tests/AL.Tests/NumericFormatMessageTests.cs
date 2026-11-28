using AL.Data;
using AL.ViewModels;
using Xunit;

namespace AL.Tests;

public sealed class NumericFormatMessageTests
{
    [Theory]
    [InlineData("Масса")]
    [InlineData("Количество")]
    [InlineData("Номинал")]
    public void Нечисловой_ввод_имеет_единое_сообщение(string field)
    {
        const string expected = "Недопустимый формат для числового поля.";
        Assert.Equal(expected, ObjectNumericRule.FormatMessage(field, "ошибка"));
        var values = Measures.All.Select(m => m.Field == field ? "ошибка" : "").ToArray();
        Assert.Equal(expected, ObjectNumericRule.Validate(values, "в строке 2"));
        Assert.Equal(expected, WorkTimeRule.Validate("ошибка", suffix: "в строке 2"));
    }

    [Fact]
    public void Числовые_ограничения_сохраняют_свои_сообщения()
    {
        Assert.Equal("Недопустимый формат для числового поля.",
            ObjectNumericRule.FormatMessage("Масса", "-1"));
        var values = Measures.All.Select(m => m.IsPiece ? "1.5" : "").ToArray();
        Assert.Equal("Требуется целое число больше нуля.", ObjectNumericRule.Validate(values));
        Assert.Equal("Число должно быть положительным.", WorkTimeRule.Validate("-1"));
        Assert.Equal("Допускается не более четырех знаков после запятой.", WorkTimeRule.Validate("1.12345"));
        Assert.Null(WorkTimeRule.Validate("1.25"));
    }
}
