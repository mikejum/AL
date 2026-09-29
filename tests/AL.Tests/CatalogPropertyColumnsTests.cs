using System;
using System.Linq;
using AL.Data;
using AL.ViewModels;
using Xunit;

namespace AL.Tests;

/// <summary>
/// СВОЙСТВА НАЗВАНИЯ «Фт», «Сч», «Вщ» НЕ ПОКАЗЫВАЮТСЯ ТЕКСТОМ (замечено пользователем,
/// 11.09.2026): в окнах операций у объекта свои столбцы-значки, а среди пользовательских свойств
/// справочника служебных столбцов быть не должно — ни на «Было», ни на «Станет».
/// </summary>
public sealed class CatalogPropertyColumnsTests : IDisposable
{
    private readonly TestBase _db = new();

    public void Dispose() => _db.Dispose();

    [Fact]
    public void Свойства_для_окон_операций_без_служебных_столбцов()
    {
        var columns = new ObjectCatalogFields(_db.Repo, dialog: null!).PropertyColumns();

        foreach (var trait in ObjectTraits.Columns)
        {
            Assert.DoesNotContain(columns, c => string.Equals(c, trait, StringComparison.OrdinalIgnoreCase));
        }

        Assert.DoesNotContain(columns, c => string.Equals(c, "Название", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void Столбцы_справочника_без_служебных_столбцов()
    {
        var columns = _db.Repo.GetColumnNames("Справочник объектов");

        Assert.True(ObjectTraits.Columns.All(t => !columns.Contains(t)));
    }
}
