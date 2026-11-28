using AL.Services;
using Xunit;

namespace AL.Tests;

/// <summary>
/// ТЕСТ 77 (найдено пользователем, 22.09.2026). Основная валюта новой и очищенной базы – «Рубли»
/// (Помощь: «указать основную валюту (по умолчанию – рубли)»; после очистки остаётся «значение
/// «рубли» в словаре допсправочника Валюта»). Прежде умолчание было пустым, и после очистки
/// валюта не ставилась вовсе.
/// </summary>
public sealed class DefaultCurrencyTests : IDisposable
{
    private readonly TestBase _db;

    public DefaultCurrencyTests() => _db = new TestBase();

    public void Dispose() => _db.Dispose();

    [Fact]
    public void Умолчание_параметров_рубли()
    {
        Assert.Equal("Рубли", new UserSettings().MainCurrency);
        Assert.Equal("Рубли", UserSettings.DefaultMainCurrency);
    }

    /// <summary>ТЕСТ 302: с 15.11.2026 «Включить резервирование» по умолчанию снят.</summary>
    [Fact]
    public void Тест302_резервирование_по_умолчанию_выключено()
        => Assert.False(new UserSettings().ReserveEnabled);

    [Fact]
    public void Рубли_пишутся_в_словарь_валют_очищенной_базы()
    {
        // База очищена в TestBase: словарей полей нет. Так же поступает очистка из «Параметров
        // системы» и запуск программы.
        Assert.DoesNotContain("Рубли", _db.Repo.GetCurrencyDictionary());

        _db.Repo.AddCurrencyToDictionary(UserSettings.DefaultMainCurrency);

        Assert.Contains("Рубли", _db.Repo.GetCurrencyDictionary());

        // Повтор (каждый запуск программы) записи не удваивает.
        _db.Repo.AddCurrencyToDictionary(UserSettings.DefaultMainCurrency);
        Assert.Single(_db.Repo.GetCurrencyDictionary(), c => c == "Рубли");
    }
}
