using AL.Data;
using AL.Services;
using Xunit;

namespace AL.Tests;

/// <summary>
/// ОБМЕН С ЧУЖИМ БЕЗ СИНХРОНИЗАЦИИ — ПЕРЕДАЧА ПИШЕТСЯ В ПЕРЕДАЧУ, ПОЛУЧЕНИЕ В ПОЛУЧЕНИЕ (тест 86,
/// проверка по просьбе пользователя, 23.09.2026) во всех сочетаниях «сейчас/будущим моментом» у
/// отдаваемого и получаемого:
///   • отданное СЕЙЧАС — выбывает, стоит в ФАЗЕ РАСХОДА фактической операции, в приходе его нет,
///     «Получатели» расхода — контрагент;
///   • отданное БУДУЩИМ моментом — вещь на месте, рядом ОБЯЗАТЕЛЬСТВО ОТДАТЬ: отрицательный плановый
///     объект с контрагентом и сроком;
///   • полученное СЕЙЧАС — наш фактический объект в ФАЗЕ ПРИХОДА фактической операции, в расходе
///     его нет, «Отправители» прихода — контрагент;
///   • полученное БУДУЩИМ моментом — положительный плановый объект (обязательство контрагента
///     отдать нам) с контрагентом и сроком;
///   • всё — в одном блоке с действием «Обменять» (12); половина чужого не пишется: у контрагента
///     объектов в нашей базе нет.
/// </summary>
[Collection("Настройки программы")]
public sealed class ExchangeWithoutSyncPhasesTests : IDisposable
{
    private readonly TestBase _db;
    private readonly DateTime _t0 = new(2026, 1, 1, 10, 0, 0);
    private int _step;

    public ExchangeWithoutSyncPhasesTests()
    {
        _db = new TestBase();
        AppClock.UseSystemTime = true;
    }

    public void Dispose() => _db.Dispose();

    private DateTime Moment() => _t0.AddMinutes(++_step);

    private static readonly IReadOnlyList<PhaseValueData> NoValues = Array.Empty<PhaseValueData>();

    private int CatalogRef(string name)
        => _db.Repo.FindId("Справочник объектов", "Название", name) is { } id
            ? Convert.ToInt32(id)
            : _db.Repo.InsertReturningId("Справочник объектов",
                new Dictionary<string, object?> { ["Название"] = name });

    private int Add(string name, int qty)
    {
        var moment = Moment();
        _db.Repo.AddObjectsWithMerge(_db.Me, null, moment,
            new[] { new ObjectAddData(CatalogRef(name), moment, qty, null, null) }, NoValues, NoValues);
        return _db.Repo.FindCurrentObjectsByName(_db.Me, name).Single();
    }

    private MergeObjectInfo Info(int id) => _db.Repo.GetObjectsInfo(new[] { id })[0];

    private static ExchangeSideInput Side(DateTime reg, DateTime op)
        => new(reg, op, null, NoValues, NoValues, NoValues);

    /// <summary>Все живые объекты этого названия — плановые и отрицательные тоже.</summary>
    private IReadOnlyList<MergeObjectInfo> LiveAll(string name)
        => _db.Repo.GetObjectsInfo(_db.LiveObjectIds()).Where(i => i.Name == name).ToList();

    private OleDbConnection Open()
    {
        var conn = new OleDbConnection(_db.ConnectionString);
        conn.Open();
        return conn;
    }

    /// <summary>Строка «объект в фазе»: операция, её номер, плановость, расход ли фаза.</summary>
    private sealed record PhaseRow(int Op, int Num, bool Planned, int Phase, bool Expense, int Obj);

    private List<PhaseRow> PhasesOfBlock(int block)
    {
        var rows = new List<PhaseRow>();
        using var conn = Open();
        using var cmd = new OleDbCommand(
            "SELECT o.[ID], o.[Номер операции], o.[Плановая], f.[ID], f.[Расход], g.[Объект] " +
            "FROM ([Операции] o INNER JOIN [Фаза] f ON f.[Операция] = o.[ID]) " +
            "INNER JOIN [Группы] g ON g.[Фаза] = f.[ID] WHERE o.[Блок] = ?", conn);
        cmd.Parameters.AddWithValue("?", block);
        using var r = cmd.ExecuteReader();
        while (r.Read())
        {
            rows.Add(new PhaseRow(Convert.ToInt32(r[0]), Convert.ToInt32(r[1]),
                r[2] is not DBNull && Convert.ToBoolean(r[2]), Convert.ToInt32(r[3]),
                r[4] is not DBNull && Convert.ToBoolean(r[4]), Convert.ToInt32(r[5])));
        }

        return rows;
    }

    /// <summary>Сторона сделки в фазе («Отправители» у прихода, «Получатели» у расхода): ключ субъекта.</summary>
    private int? PartyOf(int phase, bool expense)
    {
        using var conn = Open();
        using var cmd = new OleDbCommand(
            "SELECT v.[Значение] FROM [Значения фазы] v INNER JOIN [Поля фазы] p ON v.[Поле] = p.[ID] " +
            "WHERE v.[Фаза] = ? AND p.[Название поля] = ?", conn);
        cmd.Parameters.AddWithValue("?", phase);
        cmd.Parameters.AddWithValue("?", DealParty.Name(expense));
        var v = cmd.ExecuteScalar();
        return v is null or DBNull ? null : int.TryParse(v.ToString(), out var id) ? id : null;
    }

    private int LastBlock()
    {
        using var conn = Open();
        using var cmd = new OleDbCommand("SELECT MAX([ID]) FROM [Операционные блоки]", conn);
        return Convert.ToInt32(cmd.ExecuteScalar());
    }

    private int BlockAction(int block)
    {
        using var conn = Open();
        using var cmd = new OleDbCommand("SELECT [Действие] FROM [Операционные блоки] WHERE [ID] = ?", conn);
        cmd.Parameters.AddWithValue("?", block);
        return Convert.ToInt32(cmd.ExecuteScalar());
    }

    private int ObjectsOfSubject(int subject)
    {
        using var conn = Open();
        using var cmd = new OleDbCommand("SELECT COUNT(*) FROM [Объекты] WHERE [Субъект] = ?", conn);
        cmd.Parameters.AddWithValue("?", subject);
        return Convert.ToInt32(cmd.ExecuteScalar());
    }

    /// <summary>
    /// Каждое сочетание – при выключенном и при включённом резервировании (решение пользователя,
    /// 03.10.2026; прежде тест брал параметр из настроек пользователя). Отданное будущим моментом:
    /// выключено – вещь та же, фактического расхода нет, обязательство свободно; включено – вещь
    /// выбывает служебным «Изменить» (9), на её месте такая же зарезервированная, обязательство
    /// зарезервировано за ней.
    /// </summary>
    [Theory]
    [InlineData(false, false, false)]
    [InlineData(true, false, false)]
    [InlineData(false, true, false)]
    [InlineData(true, true, false)]
    [InlineData(false, false, true)]
    [InlineData(true, false, true)]
    [InlineData(false, true, true)]
    [InlineData(true, true, true)]
    public void Передача_в_расход_получение_в_приход(bool giveFuture, bool receiveFuture, bool reserve)
    {
        using var reserveMode = TestBase.Reserve(reserve);
        var other = _db.AddSubject("Пётр");
        var brick = Add("Кирпич", 10);
        var reg = Moment();
        var giveMoment = giveFuture ? reg.AddDays(7) : reg;
        var receiveMoment = receiveFuture ? reg.AddDays(9) : reg;

        _db.Repo.ExchangeWithoutSync(_db.Me, other,
            new[] { new MergePartInput(brick, true, null, null, null) }, Side(reg, giveMoment),
            new[] { new PlannedExchangeItem("Гвозди", 0, 5) }, Side(reg, receiveMoment));

        var block = LastBlock();
        Assert.Equal(12, BlockAction(block));                   // блок — «Обменять»
        Assert.Equal(0, ObjectsOfSubject(other));               // половина чужого не пишется
        var phases = PhasesOfBlock(block);

        // ---- ПЕРЕДАЧА ----
        if (!giveFuture)
        {
            Assert.False(Info(brick).Available);                // отдали – выбыл
            Assert.Empty(LiveAll("Кирпич"));                    // ни остатка, ни обязательства
            var give = phases.Where(p => p.Obj == brick).ToList();
            Assert.NotEmpty(give);
            Assert.All(give, p => Assert.True(p.Expense, "отданное должно стоять в фазе расхода"));
            Assert.All(give, p => Assert.False(p.Planned, "отдача сейчас – фактическая операция"));
            Assert.Equal(other, PartyOf(give[0].Phase, expense: true));   // «Получатели» – контрагент
        }
        else
        {
            var kept = LiveAll("Кирпич").Single(i => !i.Planned);
            Assert.Equal(10, kept.Quantity);                    // вещь на месте до актуализации
            var obligation = LiveAll("Кирпич").Single(i => i.Planned);
            Assert.True(obligation.Obligation);                 // обязательство отдать: минус
            Assert.Equal(-10, obligation.Quantity);
            Assert.Equal(other, obligation.CounterpartyId);
            Assert.Equal(giveMoment, obligation.ArrivalDate);   // срок
            Assert.Equal(_db.Me, obligation.SubjectId);
            if (!reserve)
            {
                Assert.Equal(brick, kept.Id);                   // вещь та же
                Assert.False(kept.Reserved);
                Assert.False(obligation.Reserved);
                Assert.DoesNotContain(phases, p => p.Obj == brick && p.Expense && !p.Planned); // фактического расхода нет
            }
            else
            {
                Assert.False(Info(brick).Available);            // вещь выбыла...
                Assert.NotEqual(brick, kept.Id);                // ...на её месте такая же зарезервированная
                Assert.Equal(obligation.Id, kept.ReserveKey);
                Assert.Equal(kept.Id, obligation.ReserveKey);
                var spent = phases.Where(p => p.Obj == brick && p.Expense).ToList();
                Assert.NotEmpty(spent);
                Assert.All(spent, p => Assert.Equal(9, p.Num)); // выбытие – только служебным «Изменить»
                Assert.Contains(phases, p => p.Obj == kept.Id && !p.Expense && p.Num == 9);
            }
        }

        // ---- ПОЛУЧЕНИЕ ----
        var nails = LiveAll("Гвозди").Single();
        Assert.Equal(_db.Me, nails.SubjectId);
        Assert.Equal(5, nails.Quantity);                        // плюс: это наше (или причитается нам)
        var take = phases.Where(p => p.Obj == nails.Id).ToList();
        Assert.NotEmpty(take);
        Assert.All(take, p => Assert.False(p.Expense, "полученное должно стоять в фазе прихода"));
        if (!receiveFuture)
        {
            Assert.False(nails.Planned);
            Assert.True(nails.Available);
            Assert.All(take, p => Assert.False(p.Planned, "получение сейчас – фактическая операция"));
            Assert.Equal(other, PartyOf(take[0].Phase, expense: false));  // «Отправители» – контрагент
        }
        else
        {
            Assert.True(nails.Planned);
            Assert.True(nails.Obligation);                      // плановая пара с контрагентом; знак «+» – причитается нам
            Assert.Equal(other, nails.CounterpartyId);          // у фактического контрагент – в фазе («Отправители»)
            Assert.Equal(receiveMoment, nails.ArrivalDate);     // срок получения
        }
    }
}
