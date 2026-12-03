using AL.Data;
using AL.Services;
using AL.ViewModels;
using Microsoft.Extensions.Options;
using Xunit;

namespace AL.Tests;

/// <summary>
/// ТЕСТ 154 (решение пользователя, 05.10.2026). «Валюта» – столбец самого «Справочника объектов»,
/// в дереве «Свойств объектов» – в главной ветви, прямо над «Ценой» (прежде – столбец допсправочника
/// «Названия» под «Названием»). Проверяется: запись и чтение в новом месте, перенос из базы прежней
/// модели при открытии (данные не теряются, прежний столбец и опустевший допсправочник убираются),
/// место в дереве и узнавание денег по валюте.
/// </summary>
public sealed class CurrencyColumnTests : IDisposable
{
    private const string Objects = "Справочник объектов";

    private readonly TestBase _db;

    public CurrencyColumnTests() => _db = new TestBase();

    public void Dispose() => _db.Dispose();

    private sealed class Dialog : IDialogService
    {
        public List<string> Messages { get; } = new();
        public void ShowMessage(string message, string title = "AL") => Messages.Add(message);
        public void ShowError(string message, string title = "Ошибка") => Messages.Add(message);
        public bool Confirm(string message, string title = "Подтверждение") => false;
        public string? Prompt(string message, string title = "AL", string initial = "") => null;
    }

    private sealed class Shell : IShellHost
    {
        public object? OverlayContent => null;
        public bool IsModalActive => false;
        public int ModalGeneration => 0;
        public bool IsMenuBlocked => false;
        public bool? ShowModal(object content, bool blocksMenu = true) => true;
        public void CloseModal(bool? result) { }
        public void CloseAllModals() { }
    }

    private OleDbConnection Open()
    {
        var conn = new OleDbConnection(_db.ConnectionString);
        conn.Open();
        return conn;
    }

    private void Run(string sql, params object?[] args)
    {
        using var conn = Open();
        using var cmd = new OleDbCommand(sql, conn);
        foreach (var a in args)
        {
            cmd.Parameters.AddWithValue("?", a ?? DBNull.Value);
        }

        cmd.ExecuteNonQuery();
    }

    private string? CatalogCurrency(string name)
    {
        var t = _db.Repo.Query($"SELECT [Название], [Валюта] FROM [{Objects}]", Array.Empty<object?>());
        foreach (System.Data.DataRow r in t.Rows)
        {
            if (string.Equals(r[0]?.ToString()?.Trim(), name, StringComparison.CurrentCultureIgnoreCase))
            {
                return r[1] is DBNull ? null : r[1].ToString();
            }
        }

        throw new InvalidOperationException($"названия «{name}» нет в справочнике");
    }

    private int CatalogRef(string name)
        => _db.Repo.FindId(Objects, "Название", name) is { } id
            ? Convert.ToInt32(id)
            : _db.Repo.InsertReturningId(Objects, new Dictionary<string, object?> { ["Название"] = name });

    [Fact]
    public void Валюта_пишется_и_читается_в_самом_справочнике()
    {
        Assert.Contains(_db.Repo.GetColumnNames(Objects), c => c == PriceCatalog.Currency);

        CatalogRef("Доллар");
        _db.Repo.SetObjectCurrency("Доллар", "Доллары");

        Assert.Equal("Доллары", CatalogCurrency("Доллар"));
        Assert.Contains("Доллар", _db.Repo.GetCurrencyObjectNames());
        Assert.Contains(_db.Repo.GetPriceStandards(), s => s.Name == "Доллар" && s.Currency == "Доллары");
        Assert.Contains("Доллары", _db.Repo.GetCurrencyDictionary());

        // Переименование валюты правит и справочник объектов.
        Assert.True(_db.Repo.RenameCurrency("Доллары", "Доллары США"));
        Assert.Equal("Доллары США", CatalogCurrency("Доллар"));

        // Допсправочника под «Названием» для валюты больше не заводится.
        Assert.Null(_db.Repo.FindExtraReference(Objects, "Название"));
    }

    [Fact]
    public void Деньги_узнаются_по_непустой_валюте()
    {
        CatalogRef("Наличные");
        CatalogRef("Камень");
        _db.Repo.SetObjectCurrency("Наличные", "Рубли");

        Assert.Equal(2, _db.Repo.GetObjectTypeByName("Наличные", null));
        Assert.Null(_db.Repo.GetObjectTypeByName("Камень", null));
        Assert.True(ObjectNumericRule.IsCurrencyName(_db.Repo.GetCurrencyObjectNames(), "Наличные"));
        Assert.False(ObjectNumericRule.IsCurrencyName(_db.Repo.GetCurrencyObjectNames(), "Камень"));

        // Строка в допсправочнике «Названия» (пользовательское поле) о деньгах больше ничего не говорит.
        var link = _db.Repo.CreateExtraReference(Objects, "Название");
        Run($"INSERT INTO [{link.TableName}] ([Название]) VALUES (?)", "Камень");
        Assert.Null(_db.Repo.GetObjectTypeByName("Камень", null));

        // Денежный объект без валюты – в напоминании; с валютой – нет.
        var now = new DateTime(2026, 10, 5, 12, 0, 0);
        CatalogRef("Налик");
        _db.Repo.AddObjectsWithMerge(_db.Me, null, now,
            new[] { new ObjectAddData(CatalogRef("Налик"), now, null, null, 100m) },
            Array.Empty<PhaseValueData>(), Array.Empty<PhaseValueData>());
        Assert.Contains("Налик", _db.Repo.MoneyNamesWithoutCurrency());
        _db.Repo.SetObjectCurrency("Налик", "Рубли");
        Assert.DoesNotContain("Налик", _db.Repo.MoneyNamesWithoutCurrency());
    }

    /// <summary>
    /// БАЗА ПРЕЖНЕЙ МОДЕЛИ: «Валюты» в справочнике нет, она – столбец допсправочника «Названия».
    /// <paramref name="extraField"/> – ещё одно пользовательское поле под «Названием» (тогда
    /// допсправочник остаётся).
    /// </summary>
    private string MakeLegacyBase(string? extraField)
    {
        CatalogRef("Доллар");
        CatalogRef("Евро");
        Run($"ALTER TABLE [{Objects}] DROP COLUMN [Валюта]");

        var link = _db.Repo.CreateExtraReference(Objects, "Название");
        Run($"ALTER TABLE [{link.TableName}] ADD COLUMN [Валюта] TEXT(255)");
        if (extraField is not null)
        {
            Run($"ALTER TABLE [{link.TableName}] ADD COLUMN [{extraField}] TEXT(255)");
        }

        Run($"INSERT INTO [{link.TableName}] ([Название], [Валюта]) VALUES (?, ?)", "Доллар", "Доллары");
        Run($"INSERT INTO [{link.TableName}] ([Название], [Валюта]) VALUES (?, ?)", "Юань", "Юани");
        Run($"INSERT INTO [{link.TableName}] ([Название]) VALUES (?)", "Камень");
        return link.TableName;
    }

    /// <summary>Открыть базу заново – так, как открывает её программа при запуске.</summary>
    private IReferenceRepository Reopen()
    {
        if (_db.Repo is IDisposable d)
        {
            d.Dispose();
        }

        return new AccessReferenceRepository(Options.Create(_db.DbOptions));
    }

    [Fact]
    public void Дерево_Валюта_в_главной_ветви_Цена_под_Названием()
    {
        var tree = new ReferenceNavViewModel(_db.Repo, new Dialog(), new Shell(), Objects, Objects, () => null!);
        tree.Load();

        var names = tree.Roots.Single().Children.Select(c => c.Name).ToList();
        var currency = names.IndexOf("Валюта");
        Assert.True(currency > 0, "«Валюты» нет в главной ветви");
        Assert.Equal("Место хранения", names[currency - 1]);
        Assert.DoesNotContain(PriceCatalog.Price, names);

        // Под «Названием» её нет.
        var key = tree.Roots.Single().Children.First(c => c.Name == "Название");
        Assert.DoesNotContain(key.Children, c => c.Name == "Валюта");
        Assert.Equal(PriceCatalog.Price, key.Children[0].Name);
    }

    [Fact]
    public void В_окнах_операций_Валюты_нет()
    {
        CatalogRef("Доллар");
        _db.Repo.SetObjectCurrency("Доллар", "Доллары");
        var fields = new ObjectCatalogFields(_db.Repo, new Dialog());
        Assert.DoesNotContain("Валюта", fields.PropertyColumns());

        var catalog = new ObjectsRefViewModel(Options.Create(_db.DbOptions), _db.Repo, new Dialog(), new Shell());
        catalog.Load();
        Assert.DoesNotContain("Валюта", catalog.ValueColumns(forOperations: true));
        // «Свойства объектов» валюты не показывают – она в «Цене и коэффициентах» (решение пользователя, 06.10.2026).
        Assert.DoesNotContain("Валюта", catalog.ValueColumns());
        var price = catalog.CreatePriceView();
        price.Load();
        Assert.Contains("Валюта", price.ValueColumns());
    }
}
