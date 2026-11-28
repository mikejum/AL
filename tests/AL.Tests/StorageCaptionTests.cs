using System.Globalization;
using AL.Services;
using AL.ViewModels;
using AL.Views;
using Xunit;

namespace AL.Tests;

[Collection("Настройки программы")]
public sealed class StorageCaptionTests
{
    [Theory]
    [InlineData("Место хранения", "Место")]
    [InlineData("Место хранение", "Место")]
    [InlineData("Склад хранения", "Склад хранения")]
    public void Подпись_места_сохраняет_поле_для_редактирования(string storedName, string caption)
    {
        var field = new FieldEntry { Name = storedName, Value = "Гараж" };
        var shown = (string)LocFieldConverter.Instance.Convert(field, typeof(string), null, CultureInfo.InvariantCulture);
        Assert.Equal(Lang.Field(caption), shown);
        var row = new FieldTableRow(new[] { field });
        Assert.Same(field, row.FieldForColumn(Lang.Ru(shown)));
        Assert.Same(field, row.FieldForColumn(storedName));
        row.FieldForColumn(Lang.Ru(shown))!.Value = "Дом";
        Assert.Equal(storedName, field.Name);
        Assert.Equal("Дом", field.Value);
    }
}
