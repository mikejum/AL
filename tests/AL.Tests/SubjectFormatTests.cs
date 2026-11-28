using AL.Data;
using AL.Services;
using AL.ViewModels;
using Xunit;

namespace AL.Tests;

/// <summary>
/// ТЕСТ 151 – СУБЪЕКТНЫЙ ФОРМАТ (решения пользователя, 05.10.2026): люди – свои субъекты и работники –
/// одновременно субъекты и объекты; «Фт» = 8, К = 1, составные и сложные.
/// а) заводятся из «Свойств субъектов»: свой – владелец сам себе, работник – «Я сам», чужой – не объект;
///    операция заведения служебная; «Я сам» – объектом по умолчанию;
/// б) имя субъекта не пересекается с названием объекта; «Добавить» субъектного – отказ;
/// в, г) сборка и разборка субъектного объекта запрещены;
/// д) «Изменить» – только Рв: название и количество – отказ; «Отработать самому» – можно;
/// е) «Передать», «Удалить», «Разделить» – отказ;
/// ж) переименование субъекта переименовывает объект; удаление – только незадействованного, вместе с объектом;
/// з) отбор «Фт», слово, словарь выбора формата без субъектного.
/// </summary>
public sealed class SubjectFormatTests : IDisposable
{
    private readonly TestBase _db;
    private readonly DateTime _t0 = new(2026, 1, 1, 10, 0, 0);
    private int _step;

    private static readonly IReadOnlyList<PhaseValueData> NoValues = Array.Empty<PhaseValueData>();
    private static readonly int[] StopOperations = { 3, 4, 6, 7, 8 };

    public SubjectFormatTests()
    {
        _db = new TestBase();
        AppClock.UseSystemTime = true;
    }

    public void Dispose() => _db.Dispose();

    private DateTime Moment() => _t0.AddMinutes(++_step);

    private int CatalogRef(string name)
        => _db.Repo.FindId("Справочник объектов", "Название", name) is { } id
            ? Convert.ToInt32(id)
            : _db.Repo.InsertReturningId("Справочник объектов", new Dictionary<string, object?> { ["Название"] = name });

    private void Add(int subject, string name, int qty)
    {
        var moment = Moment();
        _db.Repo.AddObjectsWithMerge(subject, null, moment,
            new[] { new ObjectAddData(CatalogRef(name), moment, qty, null, null) }, NoValues, NoValues);
    }

    private int Obj(string name, int? subject = null)
        => _db.Repo.FindCurrentObjectByCatalog(subject ?? _db.Me, CatalogRef(name), allowNegative: true)
           ?? throw new InvalidOperationException($"объекта «{name}» нет среди текущих");

    private IReadOnlyList<MergeObjectInfo> Live(string name)
        => _db.Repo.GetObjectsInfo(_db.LiveObjectIds()).Where(i => i.Name.Trim() == name).ToList();

    private int Scalar(string sql)
    {
        using var conn = new OleDbConnection(_db.ConnectionString);
        conn.Open();
        using var cmd = new OleDbCommand(sql, conn);
        var v = cmd.ExecuteScalar();
        return v is null or DBNull ? 0 : Convert.ToInt32(v);
    }

    private static void Refused(Action act, string fragment)
    {
        var e = Assert.ThrowsAny<Exception>(act);
        Assert.Contains(fragment, e.Message);
    }

    /// <summary>Свой субъект с объектом-человеком.</summary>
    private int Person(string name, int group = SubjectSide.OwnTab)
    {
        var id = _db.AddSubject(name, group);
        _db.Repo.EnsureSubjectObject(id, Moment());
        return id;
    }

    // ---------------- а ----------------

    [Fact]
    public void а_Заведение_из_Свойств_субъектов()
    {
        _db.Repo.EnsureSelfSubjectObject();
        var self = Live("Я сам").Single();
        Assert.Equal((_db.Me, 1), (self.SubjectId, self.Amounts.Qty));
        Assert.Equal(new ObjectTraitValues(ObjectTraits.SubjectFormat, 2, 2), _db.Repo.GetObjectTraits(CatalogRef("Я сам")));
        Assert.False(_db.Repo.EnsureSubjectObject(_db.Me, Moment()));   // повторно не заводится

        var petr = Person("Пётр");
        var ivan = Person("Иван", SubjectSide.WorkerTab);
        var guest = _db.AddSubject("Гость", SubjectSide.OtherTab);
        Assert.False(_db.Repo.EnsureSubjectObject(guest, Moment()));

        Assert.Equal(petr, Live("Пётр").Single().SubjectId);
        Assert.Equal(_db.Me, Live("Иван").Single().SubjectId);   // работник – объект «Я сам»
        Assert.Empty(Live("Гость"));

        // Операция заведения – служебная.
        Assert.Equal(0, Scalar("SELECT COUNT(*) FROM [Операции] WHERE [Номер операции] = 1 AND [Создание] = 0"));
        Assert.Contains("Пётр", _db.Repo.GetSubjectNames());
    }

    // ---------------- б ----------------

    [Fact]
    public void б_Имя_не_пересекается_с_объектом_Добавить_отказ()
    {
        Add(_db.Me, "Стол", 1);
        Assert.NotNull(_db.Repo.SubjectNameClash("Стол"));
        var petr = Person("Пётр");
        Assert.Null(_db.Repo.SubjectNameClash("Пётр"));   // своё название – не пересечение
        Assert.Null(_db.Repo.SubjectNameClash("Павел"));

        Refused(() => Add(petr, "Пётр", 1), "заводится только в «Свойствах субъектов»");
        Assert.Single(Live("Пётр"));
    }

    // ---------------- в, г ----------------

    [Fact]
    public void в_г_Объект_субъект_нельзя_собрать_или_разобрать()
    {
        var petr = Person("Пётр");
        Add(petr, "Хлеб", 2);
        var m = Moment();
        _db.Repo.AddObjectsWithMerge(petr, null, m,
            new[] { new ObjectAddData(CatalogRef("Мука"), m, null, 2d, null) }, NoValues, NoValues);
        var person = Obj("Пётр", petr);
        var bread = Obj("Хлеб", petr);
        var flour = Obj("Мука", petr);
        const string refusal = "Объект «Пётр» не может участвовать в этом действии.";

        m = Moment();
        var blocksBefore = Scalar("SELECT COUNT(*) FROM [Операционные блоки]");
        Refused(() => _db.Repo.MergeObjectParts(
            new[] { new MergePartInput(person, true, null, null, null), new MergePartInput(bread, true, null, null, null) },
            m, m, "Пётр", new Dictionary<string, object?>(), null, NoValues, NoValues, NoValues, newQty: 1), refusal);
        Refused(() => _db.Repo.DisassembleObject(person,
            new[] { new DisassemblePartInput(new[] { 0 }, "Хлеб", 0m) }, "Пётр", 0m,
            m, m, null, NoValues, NoValues, NoValues), refusal);
        Assert.Equal(blocksBefore, Scalar("SELECT COUNT(*) FROM [Операционные блоки]"));
        Assert.Equal(person, Obj("Пётр", petr));
        Assert.Equal(bread, Obj("Хлеб", petr));

        using var host = new MainHost(_db);
        UiThread.Run(() =>
        {
            var chooser = (ObjectChooserViewModel)((OperationsViewModel)host.Main.Nodes[0]).Objects;
            var menu = chooser.ObjectMenu!;
            var table = new System.Data.DataTable();
            table.Columns.Add("ID", typeof(int));
            table.Columns.Add("Название", typeof(string));
            table.Columns.Add("ТипОбъекта", typeof(int));
            table.Columns.Add("Составной", typeof(bool));
            table.Rows.Add(person, "Пётр", Measures.SubjectCode, true);
            table.Rows.Add(bread, "Хлеб", Measures.Qty.Code, false);
            table.Rows.Add(flour, "Мука", Measures.Mass.Code, false);
            var rows = table.DefaultView;
            var join = menu.Entries.Single(entry => entry.Kind == ObjectMenuKind.Join);
            var divide = menu.Entries.Single(entry => entry.Kind == ObjectMenuKind.Divide);
            Assert.False(menu.Run(null, new[] { rows[0], rows[1] }, blank: false, entry: join));
            Assert.False(menu.Run(null, new[] { rows[0], rows[2] }, blank: false, entry: join));
            Assert.False(menu.Run(null, new[] { rows[0] }, blank: false, entry: divide));
            Assert.False(menu.Run(null, new[] { rows[0] }, blank: false, entry: menu.EntryFor(ObjectMenuKind.Delete)));
            Assert.Equal(0, host.Shell.Shown);
            Assert.Equal(Enumerable.Repeat(refusal, 4), host.Dialog.Messages);
            var action = chooser.ExecutionActions.OfType<CurrentObjectsViewModel>().First();
            Assert.True(action.RejectSampleSubjects(new[] { rows[0] }));
            Assert.Equal(refusal + " Если хотите добавить объект, нажмите Ctrl-Ins.", host.Dialog.Messages.Last());
        });
    }

    // ---------------- д, е ----------------

    [Fact]
    public void д_Изменить_только_труд_е_прочие_действия_отказ()
    {
        var petr = Person("Пётр");
        var id = Obj("Пётр", petr);
        var m = Moment();

        Refused(() => _db.Repo.ModifyObjects(new[] { new ModifyObjectInput(id, 1, null, null, "Пётр Великий") },
            m, m, null, NoValues, NoValues, NoValues), "меняется только в «Свойствах субъектов»");
        Refused(() => _db.Repo.ModifyObjects(new[] { new ModifyObjectInput(id, 2, null, null) },
            m, m, null, NoValues, NoValues, NoValues), "только потребленное и отработанное время");

        _db.Repo.ModifyObjects(new[] { new ModifyObjectInput(id, 1, null, null, WorkTime: 5d) }, m, m, null, NoValues, NoValues, NoValues);
        Assert.Single(Live("Пётр"));

        m = Moment();
        Refused(() => _db.Repo.DeleteObjectParts(new[] { new MergePartInput(Obj("Пётр", petr), true, null, null, null) },
            m, m, null, NoValues, NoValues), "не может участвовать");
        var side = new ExchangeSideInput(m, m, null, NoValues, NoValues, NoValues);
        var other = _db.AddSubject("Павел", SubjectSide.OwnTab);
        Refused(() => _db.Repo.ExchangeObjects(petr, other, new[] { new MergePartInput(Obj("Пётр", petr), true, null, null, null) },
            Array.Empty<MergePartInput>(), side, side, 11), "не может участвовать");
        Assert.Single(Live("Пётр"));
    }

    // ---------------- ж ----------------

    [Fact]
    public void ж_Переименование_и_удаление_субъекта()
    {
        var petr = Person("Пётр");
        Exec($"UPDATE [{SubjectSide.Table}] SET [Имя] = 'Пётр Иванович' WHERE [ID] = {petr}");
        _db.Repo.SyncSubjectObjectNames();
        Assert.Single(Live("Пётр Иванович"));
        Assert.Empty(Live("Пётр"));

        // Не задействован – удалению не мешает, и объект уходит вместе с субъектом.
        var subjects = new ReferenceTableOptions { TableName = SubjectSide.Table, IdColumn = "ID", UniqueColumn = "Имя", ReferencedByTable = "Объекты", ReferencedByColumn = "Субъект" };
        Assert.Equal(0, _db.Repo.CountReferences(subjects, petr));
        _db.Repo.DeleteSubjectObject(petr);
        Assert.Empty(Live("Пётр Иванович"));
        Assert.Null(_db.Repo.FindId("Справочник объектов", "Название", "Пётр Иванович"));

        // Задействован (Рв вписано) – удалить нельзя.
        var ivan = Person("Иван");
        var w = Moment();
        _db.Repo.ModifyObjects(new[] { new ModifyObjectInput(Obj("Иван", ivan), 1, null, null, WorkTime: 1d) }, w, w, null, NoValues, NoValues, NoValues);
        Assert.True(_db.Repo.CountReferences(subjects, ivan) > 0);
        Refused(() => _db.Repo.DeleteSubjectObject(ivan), "задействован");
    }

    private void Exec(string sql)
    {
        using var conn = new OleDbConnection(_db.ConnectionString);
        conn.Open();
        using var cmd = new OleDbCommand(sql, conn);
        cmd.ExecuteNonQuery();
    }

    // ---------------- з ----------------

    [Fact]
    public void з_Отбор_Фт_и_словарь()
    {
        Person("Пётр");
        Add(_db.Me, "Стол", 1);
        int Count(string where) => Scalar("SELECT COUNT(*) FROM [Объекты] AS o WHERE o.[Дата выбытия] IS NULL AND " + where);

        Assert.Equal(1, Count(Measures.TypeFilterSql("o", Measures.SubjectCode)));
        Assert.Equal(1, Count(Measures.TypeFilterSql("o", Measures.Qty.Code)));
        Assert.Equal("субъектный", ObjectTraits.FormatWord(ObjectTraits.SubjectFormat));
        Assert.DoesNotContain(ObjectTraits.SubjectFormat, ObjectTraits.ChoosableFormats);
        Assert.Equal(Measures.SubjectCode, _db.Repo.GetCatalogObjectTraits()[CatalogRef("Пётр")].Measure);
    }
}
