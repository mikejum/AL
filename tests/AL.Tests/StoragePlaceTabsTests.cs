using System.IO;
using AL.Data;
using Xunit;

namespace AL.Tests;

/// <summary>
/// ТЕСТ 438 – ЯРЛЫКИ МЕСТ ХРАНЕНИЯ: «+» И ПРАВОЕ МЕНЮ «ДОБАВИТЬ»/«УДАЛИТЬ» (решения пользователя, 22.10.2026).
/// а) новое место – сразу в словаре поля «Место хранения» («Свойства»); «+» – в конец, «Добавить» – справа от ярлыка, от основного – первым;
/// б) порядок ярлыков сохраняется, переименование оставляет ярлык на месте;
/// в) занятое имя – отказ; удаление: основное – отказ, задействованное в объектах – стандартная фраза «Свойств», свободное – удаляется.
/// </summary>
[Collection("Настройки программы")]
public sealed class StoragePlaceTabsTests : IDisposable
{
    private readonly TestBase _db = new();
    private static readonly IReadOnlyList<PhaseValueData> NoValues = Array.Empty<PhaseValueData>();

    public void Dispose() => _db.Dispose();

    [Fact]
    public void Добавить_порядок_удалить()
    {
        var repo = _db.Repo;
        repo.AddStoragePlace("Склад", null);
        repo.AddStoragePlace("Гараж", null);
        Assert.Equal(new[] { "Склад", "Гараж" }, repo.GetStoragePlaces());   // не по алфавиту – в порядке добавления
        Assert.Contains("Гараж", repo.GetFieldDictionaryValues(repo.StorageColumn));

        repo.AddStoragePlace("Подвал", "Склад");
        repo.AddStoragePlace("Чердак", string.Empty);   // справа от основного – первым
        Assert.Equal(new[] { "Чердак", "Склад", "Подвал", "Гараж" }, repo.GetStoragePlaces());

        repo.RenameStoragePlace("Подвал", "Погреб");
        Assert.Equal(new[] { "Чердак", "Склад", "Погреб", "Гараж" }, repo.GetStoragePlaces());

        Assert.Throws<InvalidOperationException>(() => repo.AddStoragePlace("склад", null));
        Assert.Throws<InvalidOperationException>(() => repo.DeleteStoragePlace(repo.MainStorageName));

        // Задействованное место (объект там) не удаляется.
        var t = new DateTime(2026, 5, 1, 10, 0, 0);
        var name = repo.InsertReturningId("Справочник объектов", new Dictionary<string, object?> { ["Название"] = "Лопата" });
        repo.StageDefaultPlace("Гараж");   // добавлен открытым ярлыком «Гараж»
        repo.AddObjectsWithMerge(_db.Me, null, t, new[] { new ObjectAddData(name, t, 1, null, null) }, NoValues, NoValues);
        repo.StageDefaultPlace(null);
        Assert.Equal("Гараж", repo.GetObjectPlaces(_db.LiveObjectIds().ToList()).Values.Single());
        var used = Assert.Throws<InvalidOperationException>(() => repo.DeleteStoragePlace("Гараж"));
        Assert.Equal("Удаление невозможно, так как значение используется в базе.", used.Message);

        repo.DeleteStoragePlace("Погреб");
        Assert.Equal(new[] { "Чердак", "Склад", "Гараж" }, repo.GetStoragePlaces());
        Assert.DoesNotContain("Погреб", repo.GetFieldDictionaryValues(repo.StorageColumn));
    }

    // ТЕСТ 439 (решение пользователя, 22.10.2026): ярлыки меняются местами перетаскиванием – брошенный встаёт на место цели (вправо – за
    // ней, влево – перед ней), на основной – первым после основного.
    [Fact]
    public void Перестановка_ярлыков()
    {
        var repo = _db.Repo;
        foreach (var p in new[] { "А", "Б", "В", "Г" })
        {
            repo.AddStoragePlace(p, null);
        }

        repo.MoveStoragePlace("А", "В");
        Assert.Equal(new[] { "Б", "В", "А", "Г" }, repo.GetStoragePlaces());
        repo.MoveStoragePlace("Г", "Б");
        Assert.Equal(new[] { "Г", "Б", "В", "А" }, repo.GetStoragePlaces());
        repo.MoveStoragePlace("А", string.Empty);
        Assert.Equal(new[] { "А", "Г", "Б", "В" }, repo.GetStoragePlaces());
    }

    /// <summary>ТЕСТ 459 (решения пользователя, 23.10.2026): подсказка ярлыка – «Место хранения»; двойной щелчок по любому ярлыку – окно «Изменить» правого меню.</summary>
    [Fact]
    public void Тест459_подсказка_и_двойной_щелчок()
    {
        Assert.Equal("Место", new AL.ViewModels.StoragePlaceTab(string.Empty, "Основное").Tip);
        Assert.Equal("Место", new AL.ViewModels.StoragePlaceTab("Склад", "Склад").Tip);

        var dir = System.AppContext.BaseDirectory;
        while (dir is not null && !File.Exists(Path.Combine(dir, "src", "AL", "AL.csproj")))
        {
            dir = Path.GetDirectoryName(dir);
        }

        var code = File.ReadAllText(Path.Combine(dir!, "src", "AL", "Views", "CurrentObjectsView.xaml.cs"));
        Assert.Matches(@"if \(e\.ClickCount == 2\)\s*\{[^}]*?vm\.EditPlace\(tab\)", code);
        Assert.DoesNotContain("RenameMainPlace", code);
    }
}
