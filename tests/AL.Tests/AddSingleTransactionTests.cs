using AL.Data;
using AL.ViewModels;
using Xunit;

namespace AL.Tests;

/// <summary>
/// ТЕСТ 179 (ошибка пользователя, 08.10.2026): «Добавить» с субъектным форматом отказывал («заводится только в «Свойствах
/// субъектов»»), но новое название уже стояло в справочнике – и субъекта с тем же именем завести было нельзя («имя занято»).
/// Окно заводило название отдельной записью до основной транзакции. Решение пользователя: все записи действия – одной
/// транзакцией. Заодно субъектный формат больше не предлагается в словаре «Фт» (в новом интерфейсе он туда попадал).
/// </summary>
public sealed class AddSingleTransactionTests : IDisposable
{
    private readonly TestBase _db = new();

    public void Dispose() => _db.Dispose();

    private static readonly IReadOnlyList<PhaseValueData> NoValues = Array.Empty<PhaseValueData>();

    [Fact]
    public void а_Отказ_сверки_не_оставляет_нового_названия()
    {
        var m = new DateTime(2026, 1, 1, 10, 0, 0);
        var names = new CatalogNames(
            new[] { (IReadOnlyDictionary<string, object?>)new Dictionary<string, object?> { ["Название"] = "Пётр Петров" } },
            Array.Empty<(object, IReadOnlyDictionary<string, object?>)>());
        var data = new[]
        {
            new ObjectAddData(new NewCatalogRef(0), m, 1, null, null,
                Traits: new ObjectTraitValues(ObjectTraits.SubjectFormat, ObjectTraits.Unknown, ObjectTraits.Unknown))
        };

        Assert.ThrowsAny<Exception>(() => _db.Repo.AddObjectsWithMerge(_db.Me, null, m, data, NoValues, NoValues, names, null));
        Assert.Null(_db.Repo.FindId("Справочник объектов", "Название", "Пётр Петров"));
    }

    [Fact]
    public void б_Новое_название_заводится_в_той_же_транзакции()
    {
        var m = new DateTime(2026, 1, 1, 10, 0, 0);
        var names = new CatalogNames(
            new[] { (IReadOnlyDictionary<string, object?>)new Dictionary<string, object?> { ["Название"] = "Гвоздь" } },
            Array.Empty<(object, IReadOnlyDictionary<string, object?>)>());
        var unit = _db.Repo.GetMeasureUnits().First(u => u.Measure == Measures.Qty && u.IsBase);
        _db.Repo.AddObjectsWithMerge(_db.Me, null, m, new[] { new ObjectAddData(new NewCatalogRef(0), m, 3, null, null) },
            NoValues, NoValues, names, new AddObjectsExtras(Array.Empty<(string, string)>(), new[] { ("Гвоздь", unit.Id) }));

        var id = Convert.ToInt32(_db.Repo.FindId("Справочник объектов", "Название", "Гвоздь"));
        Assert.Contains(_db.Repo.GetObjectsInfo(_db.LiveObjectIds()), i => i.Name.Trim() == "Гвоздь");
        Assert.Equal(unit.Id, _db.Repo.GetNameUnits().Single(kv => kv.Key.Trim() == "Гвоздь").Value);
        Assert.True(id > 0);
    }

    [Fact]
    public void в_Субъектный_в_словаре_Фт_не_предлагается()
    {
        var traits = new ObjectTraitFields(ObjectTraits.AllFormats);
        var formats = (int[])typeof(ObjectTraitFields)
            .GetField("_formats", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.GetValue(traits)!;
        Assert.DoesNotContain(ObjectTraits.SubjectFormat, formats);
        Assert.Contains(ObjectTraits.AbstractFormat, formats);
    }

    /// <summary>
    /// г) ОТЛОЖЕННОЕ НАЗВАНИЕ (окна действий: ObjectCatalogFields.EnsureRecord) заводится транзакцией действия и откатывается
    /// вместе с ней; удачное действие его заводит – со свойствами.
    /// </summary>
    [Fact]
    public void г_Отложенное_название_откатывается_с_действием()
    {
        var m = new DateTime(2026, 1, 1, 10, 0, 0);
        _db.Repo.StageCatalogRecord("Иван Иванов", new Dictionary<string, object?>());
        var subjectRef = Convert.ToInt32(_db.Repo.InsertReturningId("Справочник объектов",
            new Dictionary<string, object?> { ["Название"] = "Мария", [ObjectTraits.Format] = ObjectTraits.SubjectFormat }));
        Assert.ThrowsAny<Exception>(() => _db.Repo.AddObjectsWithMerge(_db.Me, null, m,
            new[] { new ObjectAddData(subjectRef, m, 1, null, null) }, NoValues, NoValues));
        Assert.Null(_db.Repo.FindId("Справочник объектов", "Название", "Иван Иванов"));

        // Отложенное расходуется первой транзакцией: следующая удачная запись его уже не заведёт.
        var nail = Convert.ToInt32(_db.Repo.InsertReturningId("Справочник объектов", new Dictionary<string, object?> { ["Название"] = "Гвоздь" }));
        _db.Repo.AddObjectsWithMerge(_db.Me, null, m, new[] { new ObjectAddData(nail, m, 1, null, null) }, NoValues, NoValues);
        Assert.Null(_db.Repo.FindId("Справочник объектов", "Название", "Иван Иванов"));

        // Удачное действие отложенное заводит.
        _db.Repo.StageCatalogRecord("Шуруп", new Dictionary<string, object?>());
        _db.Repo.AddObjectsWithMerge(_db.Me, null, m.AddMinutes(1), new[] { new ObjectAddData(nail, m.AddMinutes(1), 1, null, null) }, NoValues, NoValues);
        Assert.NotNull(_db.Repo.FindId("Справочник объектов", "Название", "Шуруп"));

        // Сброс окном (DiscardStaged) – ничего не заводится.
        _db.Repo.StageCatalogRecord("Саморез", new Dictionary<string, object?>());
        _db.Repo.DiscardStaged();
        _db.Repo.AddObjectsWithMerge(_db.Me, null, m.AddMinutes(2), new[] { new ObjectAddData(nail, m.AddMinutes(2), 1, null, null) }, NoValues, NoValues);
        Assert.Null(_db.Repo.FindId("Справочник объектов", "Название", "Саморез"));
    }

    /// <summary>д) Рв на полученное, отложенное окном сделки, пишется в транзакции самой сделки.</summary>
    [Fact]
    public void д_Рв_на_полученное_в_транзакции_сделки()
    {
        var m = new DateTime(2026, 1, 1, 10, 0, 0);
        var petr = _db.AddSubject("Пётр");
        _db.Repo.StageReceivedWork(_db.Me, 6d);
        _db.Repo.ReceiveObjects(_db.Me, petr, new[] { new PlannedExchangeItem("Доска", 0, 3m) },
            new ExchangeSideInput(m, m, null, NoValues, NoValues, NoValues));
        var board = _db.Repo.GetObjectsInfo(_db.LiveObjectIds()).Single(i => i.Name.Trim() == "Доска");
        using var conn = new OleDbConnection(_db.ConnectionString);
        conn.Open();
        using var cmd = new OleDbCommand("SELECT [Труд] FROM [Объекты] WHERE [ID] = ?", conn);
        cmd.Parameters.AddWithValue("?", board.Id);
        Assert.Equal(6d, Convert.ToDouble(cmd.ExecuteScalar()));
    }

    /// <summary>е) Новый контрагент «Изменить» заводится транзакцией операции (окно его больше не заводит).</summary>
    [Fact]
    public void е_Новый_контрагент_Изменить_в_транзакции_операции()
    {
        var reg = new DateTime(2026, 1, 1, 10, 0, 0);
        var due = reg.AddDays(10);
        var plank = Convert.ToInt32(_db.Repo.InsertReturningId("Справочник объектов", new Dictionary<string, object?> { ["Название"] = "Брус" }));
        _db.Repo.AddObjectsWithMerge(_db.Me, null, reg, new[] { new ObjectAddData(plank, due, 2, null, null) }, NoValues, NoValues);
        var planned = _db.Repo.GetObjectsInfo(_db.LiveObjectIds()).Single(i => i.Name.Trim() == "Брус").Id;

        _db.Repo.ModifyObjects(new[] { new ModifyObjectInput(planned, 2, null, null, NewCounterpartyName: "Сидор Сидоров") },
            reg.AddMinutes(1), due, null, NoValues, NoValues, NoValues);

        var sidor = Convert.ToInt32(_db.Repo.FindId("Справочник субъектов", "Имя", "Сидор Сидоров"));
        var brus = _db.Repo.GetObjectsInfo(_db.LiveObjectIds()).Single(i => i.Name.Trim() == "Брус");
        Assert.Equal(sidor, brus.CounterpartyId);
    }

    /// <summary>ж) Автонаполнение словаря поля – в транзакции «Добавить»: отказ записи не оставляет значения, удачная – дописывает.</summary>
    [Fact]
    public void ж_Словарь_поля_в_транзакции_Добавить()
    {
        var m = new DateTime(2026, 1, 1, 10, 0, 0);
        _db.Repo.EnsureFieldDictionary("Склад");
        var subjectRef = Convert.ToInt32(_db.Repo.InsertReturningId("Справочник объектов",
            new Dictionary<string, object?> { ["Название"] = "Мария", [ObjectTraits.Format] = ObjectTraits.SubjectFormat }));
        var failing = new AddObjectsExtras(Array.Empty<(string, string)>(), Array.Empty<(string, int)>(), new[] { ("Склад", "Северный") });
        Assert.ThrowsAny<Exception>(() => _db.Repo.AddObjectsWithMerge(_db.Me, null, m,
            new[] { new ObjectAddData(subjectRef, m, 1, null, null) }, NoValues, NoValues, null, failing));
        Assert.DoesNotContain("Северный", _db.Repo.GetFieldDictionaryValues("Склад"));

        var nail = Convert.ToInt32(_db.Repo.InsertReturningId("Справочник объектов", new Dictionary<string, object?> { ["Название"] = "Гвоздь" }));
        var ok = new AddObjectsExtras(Array.Empty<(string, string)>(), Array.Empty<(string, int)>(), new[] { ("Склад", "Северный"), ("Склад", "Северный") });
        _db.Repo.AddObjectsWithMerge(_db.Me, null, m, new[] { new ObjectAddData(nail, m, 1, null, null) }, NoValues, NoValues, null, ok);
        Assert.Single(_db.Repo.GetFieldDictionaryValues("Склад"), v => v == "Северный");
    }
}
