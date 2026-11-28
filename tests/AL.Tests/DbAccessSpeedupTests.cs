using System.Reflection;
using AL.Data;
using AL.Services;
using Xunit;

namespace AL.Tests;

/// <summary>
/// ТЕСТ 169 (решение пользователя, 07.10.2026): СОКРАЩЕНИЕ ОБРАЩЕНИЙ К БАЗЕ – поведение прежнее, соединений меньше.
/// а) состав столбцов помнится и обновляется после всякого изменения схемы (добавление, переименование, удаление поля);
/// б) поиск записи справочника по названию – отбором в базе, но с прежним сравнением (без регистра, с обрезкой, Ё ≠ Е);
/// в) оба денежных напоминания – одним запросом, с прежним правилом (без валюты; неосновная валюта без цены);
/// г) служебные таблицы (реестр словарей) проверяются раз: повторное обращение к словарю – одно соединение.
/// </summary>
public sealed class DbAccessSpeedupTests : IDisposable
{
    private const string Objects = "Справочник объектов";
    private readonly TestBase _db = new();

    public void Dispose() => _db.Dispose();

    private static ReferenceTableOptions Table(string name)
        => new() { TableName = name, IdColumn = "ID", UniqueColumn = "Название" };

    private int CatalogRef(string name)
        => _db.Repo.FindId(Objects, "Название", name) is { } id
            ? Convert.ToInt32(id)
            : _db.Repo.InsertReturningId(Objects, new Dictionary<string, object?> { ["Название"] = name });

    [Fact]
    public void а_Состав_столбцов_помнится_и_обновляется_при_изменении_схемы()
    {
        var before = _db.Repo.GetColumnNames(Objects);
        Assert.DoesNotContain("Сорт", before);

        // Повторный вызов – из памяти, без соединения.
        var opened = DbCounter.OpenedOnThisThread;
        _db.Repo.GetColumnNames(Objects);
        Assert.Equal(opened, DbCounter.OpenedOnThisThread);

        _db.Repo.AddTextColumn(Table(Objects), "Сорт");
        Assert.Contains("Сорт", _db.Repo.GetColumnNames(Objects));

        _db.Repo.RenameColumn(Table(Objects), "Сорт", "Разряд");
        var renamed = _db.Repo.GetColumnNames(Objects);
        Assert.Contains("Разряд", renamed);
        Assert.DoesNotContain("Сорт", renamed);

        _db.Repo.DropColumn(Table(Objects), "Разряд");
        Assert.DoesNotContain("Разряд", _db.Repo.GetColumnNames(Objects));
    }

    [Fact]
    public void б_Поиск_названия_отбором_в_базе_с_прежним_сравнением()
    {
        var tomato = CatalogRef("Помидор");
        var tree = CatalogRef("Ёлка");

        var repo = (AccessReferenceRepository)_db.Repo;
        var find = typeof(AccessReferenceRepository).GetMethod("FindCatalogRefByName",
            BindingFlags.Instance | BindingFlags.NonPublic)!;
        // Закрытые методы репозитория принимают его обёртку соединения (ScopedConnection.cs, 10.10.2026).
        using var conn = new AL.Data.OleDbConnection(repo.ConnectionString);
        conn.Open();
        int? Find(string name) => (int?)find.Invoke(repo, new object?[] { conn, null, name });

        Assert.Equal(tomato, Find("помидор"));
        Assert.Equal(tomato, Find("  ПОМИДОР "));
        Assert.Equal(tree, Find("ёлка"));
        Assert.Null(Find("Елка"));
        Assert.Null(Find("Огурец"));
        Assert.Null(Find("  "));
    }

    [Fact]
    public void в_Денежные_напоминания_одним_запросом()
    {
        var main = UserSettings.Current.MainCurrency;
        var now = new DateTime(2026, 10, 7, 12, 0, 0);
        void AddMoney(string name) => _db.Repo.AddObjectsWithMerge(_db.Me, null, now,
            new[] { new ObjectAddData(CatalogRef(name), now, null, null, 100m) },
            Array.Empty<PhaseValueData>(), Array.Empty<PhaseValueData>());

        AddMoney("Налик");          // без валюты
        AddMoney("Евро наличные");  // неосновная валюта без цены
        AddMoney("Доллар");         // неосновная валюта с ценой
        AddMoney("Рубль наличный"); // основная валюта – цена не нужна
        _db.Repo.SetObjectCurrency("Евро наличные", "Евро");
        _db.Repo.SetObjectCurrency("Доллар", "Доллары");
        _db.Repo.UpdateRow(Objects, CatalogRef("Доллар"), new Dictionary<string, object?> { [PriceCatalog.Price] = 90m });
        _db.Repo.SetObjectCurrency("Рубль наличный", main);

        var (withoutCurrency, withoutPrice) = _db.Repo.MoneyNotices(main);
        Assert.Equal(new[] { "Налик" }, withoutCurrency);
        Assert.Equal(new[] { "Евро наличные" }, withoutPrice);

        // Прежние методы – те же наборы.
        Assert.Equal(withoutCurrency, _db.Repo.MoneyNamesWithoutCurrency());
        Assert.Equal(withoutPrice, _db.Repo.MoneyNamesWithoutPrice(main));
    }

    [Fact]
    public void г_Реестр_словарей_проверяется_раз()
    {
        _db.Repo.FindFieldDictionary("Сорт");
        var opened = DbCounter.OpenedOnThisThread;
        _db.Repo.FindFieldDictionary("Сорт");
        Assert.Equal(1, DbCounter.OpenedOnThisThread - opened);
    }
}
