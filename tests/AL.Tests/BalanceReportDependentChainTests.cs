using System.Globalization;
using AL.Data;
using AL.Services;
using AL.ViewModels;
using Xunit;
using Xunit.Abstractions;

namespace AL.Tests;

/// <summary>
/// «ОСТАТКИ И ОБОРОТЫ» ПО СВОЙСТВУ ТРЕТЬЕГО УРОВНЯ (тесты пользователя № 61–64, 17.09.2026).
/// Свойство «Город» (А – Хабаровск, Б – Вашингтон), к нему зависимая ветка «Страна» (Хабаровск –
/// Россия, Вашингтон – США), к ней – «Континент» (Россия – Евразия, США – Америка). Отчёт по
/// «Континенту» показывает: Евразия – 80, Америка – 100.
/// № 61 – «Справочник объектов» (остатки); № 62 – «Справочник субъектов» (остатки); № 63 – «Справочники
/// фаз и операций» (обороты); № 64 – отправители и получатели: два объекта получены и два переданы
/// (обороты).
///
/// В задании у Б город «Париж», а в «Стране» – «Вашингтон»; при «Париже» Б в «Америку» не попал бы
/// вовсе, поэтому городом Б взят «Вашингтон» – так, как требует ожидаемый результат.
///
/// Структура заводится тем же порядком, что и деревом справочника (поле → зависимая таблица → её
/// поле), а свойство «Континент» выбирается настройкой отчёта с нужной вкладки – как пользователем.
/// </summary>
[Collection("Настройки программы")]
public sealed class BalanceReportDependentChainTests : IDisposable
{
    private readonly TestBase _db;
    private readonly ITestOutputHelper _out;
    private readonly SavedReport? _savedSetup = UserSettings.Current.LastReportSetup;

    private static readonly DateTime Moment0 = new(2025, 3, 10, 10, 0, 0);
    private static readonly DateTime From = new(2025, 1, 1);
    private static readonly DateTime To = new(2025, 12, 31, 23, 59, 59);

    public BalanceReportDependentChainTests(ITestOutputHelper output)
    {
        _db = new TestBase();
        _out = output;
        AppClock.UseSystemTime = true;
        UserSettings.Current.LastReportSetup = null;   // настройка прошлого сеанса отчёту не мешает
    }

    public void Dispose()
    {
        UserSettings.Current.LastReportSetup = _savedSetup;
        _db.Dispose();
    }

    private static readonly IReadOnlyList<PhaseValueData> NoValues = Array.Empty<PhaseValueData>();

    private sealed class Dialog : IDialogService
    {
        public List<string> Messages { get; } = new();
        public void ShowMessage(string message, string title = "AL") => Messages.Add(message);
        public void ShowError(string message, string title = "Ошибка") => Messages.Add(message);
        public bool Confirm(string message, string title = "Подтверждение") => true;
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

    private sealed class State : IAppState
    {
        public State(int me) => CurrentSubjectId = me;
        public event System.ComponentModel.PropertyChangedEventHandler? PropertyChanged { add { } remove { } }
        public string CurrentSubjectName { get; set; } = "Я сам";
        public int? CurrentSubjectId { get; set; }
        public int? LastCounterpartyId { get; set; }
        public string LastCounterpartyName { get; set; } = string.Empty;
        public bool IncludeFutureInReports { get; set; }
        public bool ShowServiceRecords { get; set; }
        public bool AutoPrice { get; set; }
        public bool SyncWithCounterparties { get; set; }
        public bool AutoLoadMail { get; set; }
        public string WriteOffMethod { get; set; } = "ФИФО";
        public bool CompositionForSingleUnit { get; set; }
        public bool CreatePacketFields { get; set; }
        public bool RenameConflictingObjects { get; set; }
        public bool ShowWorkTime { get; set; }
        public int TreeDepth { get; set; } = 10;
        public bool UseSystemTime { get; set; } = true;
        public bool UseCustomTime { get; set; }
        public DateTime CustomNow { get; set; }
        public string CustomNowText { get; set; } = string.Empty;
    }

    // ---------------- структура: Город → Страна → Континент ----------------

    private int CatalogRef(string name)
        => _db.Repo.FindId("Справочник объектов", "Название", name) is { } id
            ? Convert.ToInt32(id)
            : _db.Repo.InsertReturningId("Справочник объектов", new Dictionary<string, object?> { ["Название"] = name });

    private void Column(string table, string name)
        => _db.Repo.AddTextColumn(new ReferenceTableOptions { TableName = table, IdColumn = "ID", UniqueColumn = name }, name);

    /// <summary>
    /// Зависимые ветки «Страна» и «Континент» под свойством «Город» таблицы-владельца (как их
    /// материализует дерево справочника): Хабаровск – Россия, Вашингтон – США; Россия – Евразия,
    /// США – Америка.
    /// </summary>
    private void CountryAndContinent(string ownerTable)
    {
        var city = _db.Repo.CreateExtraReference(ownerTable, "Город");
        Column(city.TableName, "Страна");
        _db.Repo.InsertReturningId(city.TableName, new Dictionary<string, object?> { ["Город"] = "Хабаровск", ["Страна"] = "Россия" });
        _db.Repo.InsertReturningId(city.TableName, new Dictionary<string, object?> { ["Город"] = "Вашингтон", ["Страна"] = "США" });

        var country = _db.Repo.CreateExtraReference(city.TableName, "Страна");
        Column(country.TableName, "Континент");
        _db.Repo.InsertReturningId(country.TableName, new Dictionary<string, object?> { ["Страна"] = "Россия", ["Континент"] = "Евразия" });
        _db.Repo.InsertReturningId(country.TableName, new Dictionary<string, object?> { ["Страна"] = "США", ["Континент"] = "Америка" });
    }

    /// <summary>Свойство «Город» у полей фазы (сторона прихода) или операции: строка списка и словарь.</summary>
    private int FieldRow(string table, bool? expense = null)
    {
        var values = new Dictionary<string, object?> { ["Название поля"] = "Город", ["Порядок"] = 100 };
        if (expense is bool e)
        {
            values["Расходы"] = e;
        }

        var id = _db.Repo.InsertReturningId(table, values);
        _db.Repo.EnsureFieldDictionary("Город");
        return id;
    }

    private void Add(int subject, string name, double mass, DateTime moment,
        IReadOnlyList<PhaseValueData>? phaseValues = null, IReadOnlyList<PhaseValueData>? operationValues = null)
        => _db.Repo.AddObjectsWithMerge(subject, null, moment,
            new[] { new ObjectAddData(CatalogRef(name), moment, 0, mass, null) },
            phaseValues ?? NoValues, operationValues ?? NoValues);

    // ---------------- отчёт ----------------

    /// <summary>
    /// «Континент» с вкладки <paramref name="tab"/> настройки отчёта – тем же выбором, что щелчок
    /// пользователя по ветви; затем отчёт с этим уровнем. Значения – по подписям строк.
    /// </summary>
    private Dictionary<string, double> Report(string tab, bool turnover)
    {
        var dialog = new Dialog();
        var result = new Dictionary<string, double>();
        UiThread.Run(() =>
        {
            var setup = new BalanceReportSetupViewModel(_db.Repo, new State(_db.Me), dialog, new Shell());
            setup.Page = 2;
            setup.ActiveTree = setup.Trees.Single(t => t.Header == tab);
            setup.Chosen.Clear();
            setup.ApplyPick("Континент", null);

            var picked = setup.Chosen.FirstOrDefault(c => c.Name == "Континент");
            Assert.True(picked is not null,
                $"«{tab}»: свойство «Континент» в иерархию не выбирается. {string.Join(" | ", dialog.Messages)}");
            _out.WriteLine($"«{tab}»: выбрано «{picked!.Category}» / «{picked.Name}»");

            var report = new BalanceReportViewModel(_db.Repo, new Shell(), dialog,
                new BalanceReportParams(new List<int>(), turnover ? From : null, To,
                    UseQty: false, UseMass: true, UseSum: false,
                    UseOpening: false, UseTurnover: turnover, UseClosing: !turnover,
                    TurnoverNet: !turnover, ShowIncome: true, ShowExpense: true,
                    new[] { new CharacteristicKey(picked.Category, picked.Name,
                        LinkedExpenseName: picked.LinkedExpenseName, LinkedExpenseCategory: picked.LinkedExpenseCategory) },
                    FilterPlanned: CurrentObjectsViewModel.PlannedActual));

            foreach (var r in report.Rows)
            {
                _out.WriteLine($"  [{r.Label}] " + string.Join(" ", r.Cells.OrderBy(c => c.Key).Select(c => $"{c.Key}={c.Value}")));
                var key = turnover ? r.Cells.Keys.FirstOrDefault(k => k.StartsWith("turn", StringComparison.Ordinal) && k.EndsWith("_mass", StringComparison.Ordinal)) : "close_mass";
                var sum = 0d;
                foreach (var k in r.Cells.Keys.Where(k => turnover
                             ? k.StartsWith("turn", StringComparison.Ordinal) && k.EndsWith("_mass", StringComparison.Ordinal)
                             : k == "close_mass"))
                {
                    var text = r.Cells[k].Replace(" ", string.Empty).Replace(" ", string.Empty).Trim();
                    if (text.Length > 0 && double.TryParse(text, NumberStyles.Any, CultureInfo.CurrentCulture, out var v))
                    {
                        sum += Math.Abs(v);
                    }
                }

                result[r.Label.Trim()] = sum;
            }
        });

        return result;
    }

    private static void AssertContinents(IReadOnlyDictionary<string, double> rows, string what)
    {
        Assert.True(rows.TryGetValue("Евразия", out var eurasia), $"{what}: строки «Евразия» нет");
        Assert.True(rows.TryGetValue("Америка", out var america), $"{what}: строки «Америка» нет");
        Assert.Equal(80d, eurasia);
        Assert.Equal(100d, america);
    }

    // ================= Тест 61: справочник объектов =================

    [Fact]
    public void Тест61_справочник_объектов_остатки_по_континенту()
    {
        Add(_db.Me, "А", 80, Moment0);
        Add(_db.Me, "Б", 100, Moment0.AddMinutes(1));

        Column("Справочник объектов", "Город");
        _db.Repo.UpdateRow("Справочник объектов", CatalogRef("А"), new Dictionary<string, object?> { ["Город"] = "Хабаровск" });
        _db.Repo.UpdateRow("Справочник объектов", CatalogRef("Б"), new Dictionary<string, object?> { ["Город"] = "Вашингтон" });
        CountryAndContinent("Справочник объектов");

        AssertContinents(Report("Объекты", turnover: false), "Тест 61");
    }

    // ================= Тест 62: справочник субъектов =================

    [Fact]
    public void Тест62_справочник_субъектов_остатки_по_континенту()
    {
        var ivanov = _db.AddSubject("Иванов", own: true);
        var smith = _db.AddSubject("Смит", own: true);
        Add(ivanov, "А", 80, Moment0);
        Add(smith, "Б", 100, Moment0.AddMinutes(1));

        Column("Справочник субъектов", "Город");
        _db.Repo.UpdateRow("Справочник субъектов", ivanov, new Dictionary<string, object?> { ["Город"] = "Хабаровск" });
        _db.Repo.UpdateRow("Справочник субъектов", smith, new Dictionary<string, object?> { ["Город"] = "Вашингтон" });
        CountryAndContinent("Справочник субъектов");

        AssertContinents(Report("Субъекты", turnover: false), "Тест 62");
    }

    // ================= Тест 63: справочники фаз и операций =================

    [Fact]
    public void Тест63_справочник_фаз_обороты_по_континенту()
    {
        var field = FieldRow("Поля фазы", expense: false);
        CountryAndContinent("Поля фазы");

        Add(_db.Me, "А", 80, Moment0, phaseValues: new[] { new PhaseValueData(field, "Хабаровск") });
        Add(_db.Me, "Б", 100, Moment0.AddMinutes(1), phaseValues: new[] { new PhaseValueData(field, "Вашингтон") });

        AssertContinents(Report("Фазы (приход)", turnover: true), "Тест 63, фазы");
    }

    /// <summary>
    /// ТЕСТ 247 (ошибка, найденная при разборе свойств, 13.10.2026): свойство-путь от поля РАСХОДНОЙ фазы не разрешалось
    /// никогда – поле искалось только среди полей прихода, фаза бралась приходная, создавшая объект. А и Б добавлены, затем
    /// удалены с «Городом» расходной фазы: обороты по «Континенту» с вкладки «Фазы (расход)».
    /// </summary>
    [Fact]
    public void Тест247_справочник_расходной_фазы_обороты_по_континенту()
    {
        var field = FieldRow("Поля фазы", expense: true);
        CountryAndContinent("Поля фазы");

        Add(_db.Me, "А", 80, Moment0);
        Add(_db.Me, "Б", 100, Moment0.AddMinutes(1));
        var a = _db.Repo.FindCurrentObjectByCatalog(_db.Me, CatalogRef("А"), allowNegative: true)!.Value;
        var b = _db.Repo.FindCurrentObjectByCatalog(_db.Me, CatalogRef("Б"), allowNegative: true)!.Value;
        var m = Moment0.AddMinutes(5);
        _db.Repo.DeleteObjectParts(new[] { new MergePartInput(a, true, null, null, null) }, m, m, null,
            new[] { new PhaseValueData(field, "Хабаровск") }, NoValues);
        m = m.AddMinutes(1);
        _db.Repo.DeleteObjectParts(new[] { new MergePartInput(b, true, null, null, null) }, m, m, null,
            new[] { new PhaseValueData(field, "Вашингтон") }, NoValues);

        AssertContinents(Report("Фазы (расход)", turnover: true), "Тест 247, расходная фаза");
    }

    /// <summary>
    /// ТЕСТ 247в: путь от поля ПРИХОДНОЙ фазы на строке РАСХОДА – по приходной фазе расходующей операции, и когда прямых свойств
    /// фаз в отчёте нет (фазы операций прежде читались только при них). А и Б добавлены без значения и изменены (новое название)
    /// с «Городом» приходной фазы «Изменить»: у континента – приход нового объекта и расход прежнего (Евразия 80 + 80, Америка
    /// 100 + 100).
    /// </summary>
    [Fact]
    public void Тест247в_приходная_фаза_на_строке_расхода()
    {
        var field = FieldRow("Поля фазы", expense: false);
        CountryAndContinent("Поля фазы");

        Add(_db.Me, "А", 80, Moment0);
        Add(_db.Me, "Б", 100, Moment0.AddMinutes(1));
        CatalogRef("А2");
        CatalogRef("Б2");
        var a = _db.Repo.FindCurrentObjectByCatalog(_db.Me, CatalogRef("А"), allowNegative: true)!.Value;
        var b = _db.Repo.FindCurrentObjectByCatalog(_db.Me, CatalogRef("Б"), allowNegative: true)!.Value;
        var m = Moment0.AddMinutes(5);
        _db.Repo.ModifyObjects(new[] { new ModifyObjectInput(a, null, 80d, null, Name: "А2") }, m, m, null,
            NoValues, new[] { new PhaseValueData(field, "Хабаровск") }, NoValues);
        m = m.AddMinutes(1);
        _db.Repo.ModifyObjects(new[] { new ModifyObjectInput(b, null, 100d, null, Name: "Б2") }, m, m, null,
            NoValues, new[] { new PhaseValueData(field, "Вашингтон") }, NoValues);

        var rows = Report("Фазы (приход)", turnover: true);
        Assert.Equal(160d, rows["Евразия"]);
        Assert.Equal(200d, rows["Америка"]);
    }

    /// <summary>
    /// ТЕСТ 247б: путь от поля операции на строке РАСХОДА – по операции, израсходовавшей объект (прежде – по создавшей).
    /// А и Б добавлены без значения, удалены операцией с «Городом»: в оборотах расхода – Евразия 80, Америка 100.
    /// </summary>
    [Fact]
    public void Тест247б_справочник_операций_на_расходе()
    {
        var field = FieldRow("Поля операции");
        CountryAndContinent("Поля операции");

        Add(_db.Me, "А", 80, Moment0);
        Add(_db.Me, "Б", 100, Moment0.AddMinutes(1));
        var a = _db.Repo.FindCurrentObjectByCatalog(_db.Me, CatalogRef("А"), allowNegative: true)!.Value;
        var b = _db.Repo.FindCurrentObjectByCatalog(_db.Me, CatalogRef("Б"), allowNegative: true)!.Value;
        var m = Moment0.AddMinutes(5);
        _db.Repo.DeleteObjectParts(new[] { new MergePartInput(a, true, null, null, null) }, m, m, null,
            NoValues, new[] { new PhaseValueData(field, "Хабаровск") });
        m = m.AddMinutes(1);
        _db.Repo.DeleteObjectParts(new[] { new MergePartInput(b, true, null, null, null) }, m, m, null,
            NoValues, new[] { new PhaseValueData(field, "Вашингтон") });

        AssertContinents(Report("Операции", turnover: true), "Тест 247б, операции на расходе");
    }

    [Fact]
    public void Тест63_справочник_операций_обороты_по_континенту()
    {
        var field = FieldRow("Поля операции");
        CountryAndContinent("Поля операции");

        Add(_db.Me, "А", 80, Moment0, operationValues: new[] { new PhaseValueData(field, "Хабаровск") });
        Add(_db.Me, "Б", 100, Moment0.AddMinutes(1), operationValues: new[] { new PhaseValueData(field, "Вашингтон") });

        AssertContinents(Report("Операции", turnover: true), "Тест 63, операции");
    }

    // ================= Тест 64: отправители и получатели =================

    [Fact]
    public void Тест64_отправители_и_получатели_обороты_по_континенту()
    {
        // Контрагенты – чужие субъекты: город Иванова – Хабаровск, Смита – Вашингтон.
        var ivanov = _db.AddSubject("Иванов");
        var smith = _db.AddSubject("Смит");
        Column("Справочник субъектов", "Город");
        _db.Repo.UpdateRow("Справочник субъектов", ivanov, new Dictionary<string, object?> { ["Город"] = "Хабаровск" });
        _db.Repo.UpdateRow("Справочник субъектов", smith, new Dictionary<string, object?> { ["Город"] = "Вашингтон" });
        CountryAndContinent("Справочник субъектов");

        ExchangeSideInput Side(DateTime m) => new(m, m, null, NoValues, NoValues, NoValues);

        // Два объекта получены: А (80) – от Иванова, Б (100) – от Смита.
        _db.Repo.ReceiveObjects(_db.Me, ivanov, new[] { new PlannedExchangeItem("А", 1, 80m) }, Side(Moment0));
        _db.Repo.ReceiveObjects(_db.Me, smith, new[] { new PlannedExchangeItem("Б", 1, 100m) }, Side(Moment0.AddMinutes(1)));

        // Два объекта переданы: А – Иванову, Б – Смиту.
        int Obj(string name) => _db.Repo.FindCurrentObjectByCatalog(_db.Me, CatalogRef(name), allowNegative: false)
                                ?? throw new InvalidOperationException($"«{name}» нет");
        _db.Repo.ExchangeObjects(_db.Me, ivanov, new[] { new MergePartInput(Obj("А"), true, null, null, null) },
            Array.Empty<MergePartInput>(), Side(Moment0.AddMinutes(2)), Side(Moment0.AddMinutes(2)), OperationVerbs.Transfer);
        _db.Repo.ExchangeObjects(_db.Me, smith, new[] { new MergePartInput(Obj("Б"), true, null, null, null) },
            Array.Empty<MergePartInput>(), Side(Moment0.AddMinutes(3)), Side(Moment0.AddMinutes(3)), OperationVerbs.Transfer);

        AssertContinents(Report("Отправители (приход)", turnover: true), "Тест 64, отправители");
        AssertContinents(Report("Получатели (расход)", turnover: true), "Тест 64, получатели");
    }

    // ================= Тест 153: «Потребители (расход)» (05.10.2026) =================

    /// <summary>
    /// ВКЛАДКА «ПОТРЕБИТЕЛИ (РАСХОД)» ОТЧЁТА «ОСТАТКИ И ОБОРОТЫ» (просьба пользователя, 05.10.2026): «17. Потребить»
    /// пишет потребителя в фазу расхода (поле «Потребители»), и обороты разносятся по свойствам потребителя –
    /// тем же путём, что «Получатели». Потребители – свой субъект (город Хабаровск) и работник (Вашингтон).
    /// Плановое потребление после актуализации считается так же.
    /// </summary>
    [Fact]
    public void Тест153_потребители_обороты_по_континенту()
    {
        var petrov = _db.AddSubject("Петров", SubjectSide.OwnTab);
        var smith = _db.AddSubject("Смит", SubjectSide.WorkerTab);
        Column("Справочник субъектов", "Город");
        _db.Repo.UpdateRow("Справочник субъектов", petrov, new Dictionary<string, object?> { ["Город"] = "Хабаровск" });
        _db.Repo.UpdateRow("Справочник субъектов", smith, new Dictionary<string, object?> { ["Город"] = "Вашингтон" });
        CountryAndContinent("Справочник субъектов");

        Add(_db.Me, "А", 80, Moment0);
        Add(_db.Me, "Б", 100, Moment0.AddMinutes(1));
        int Obj(string name) => _db.Repo.FindCurrentObjectByCatalog(_db.Me, CatalogRef(name), allowNegative: false)
                                ?? throw new InvalidOperationException($"«{name}» нет");

        // А потребляет Петров (текущим моментом).
        var m = Moment0.AddMinutes(2);
        _db.Repo.ConsumeObjects(petrov, new[] { new MergePartInput(Obj("А"), true, null, null, null) }, m, m, null, NoValues, NoValues);

        // Б потребляет Смит – по плану, затем план исполняется (потребитель переходит в фазу расхода).
        var reg = Moment0.AddMinutes(3);
        _db.Repo.ConsumeObjects(smith, new[] { new MergePartInput(Obj("Б"), true, null, null, null) }, reg, reg.AddDays(2), null, NoValues, NoValues);
        var negative = _db.Repo.GetObjectsInfo(_db.LiveObjectIds()).Single(i => i.Name.Trim() == "Б" && i.Planned);
        _db.Repo.ActualizeNegativePlan(negative.Id, out _, operationTime: Moment0.AddMinutes(4));

        AssertContinents(Report("Потребители (расход)", turnover: true), "Тест 153, потребители");
    }
}
