using System.Data;
using System.Reflection;
using AL.Data;
using AL.Services;
using AL.ViewModels;
using Xunit;
using Xunit.Abstractions;

namespace AL.Tests;

/// <summary>
/// ТЕСТ 146 (пожелания пользователя, 04.10.2026):
/// а) «Себестоимость» (прежде «Себестоимость объекта») – отбор «Статья»;
/// б) «Отработать самому» и «Выплатить зарплату» (оба окна) о резерве не спрашивают;
/// в) сделки – «Работа выполнена» на стороне получения: Рв поровну на полученное (и на кучу после авто-соединения);
///    у чистой передачи строки нет;
/// г) «Выплатить зарплату» без денег – работа без оплаты: окно «Отработать» с работником-изготовителем; ни денег,
///    ни объектов – отказ; у кнопки первого окна – «Ctrl+».
/// </summary>
[Collection("Настройки программы")]
public sealed class UserRequests1004Tests : IDisposable
{
    private readonly TestBase _db = new();
    private readonly ITestOutputHelper _out;
    private readonly bool _wasShowWork = UserSettings.Current.ShowWorkTime;
    private readonly bool _wasForced = UserSettings.Current.ForceCostCalculation;
    private static readonly DateTime T0 = new(2026, 5, 1, 10, 0, 0);
    private static readonly IReadOnlyList<PhaseValueData> NoValues = Array.Empty<PhaseValueData>();

    public UserRequests1004Tests(ITestOutputHelper output)
    {
        _out = output;
        AppClock.UseSystemTime = false;
        AppClock.Custom = T0.AddDays(10);
        UserSettings.Current.ShowWorkTime = true;
        UserSettings.Current.ForceCostCalculation = false;
    }

    public void Dispose()
    {
        AppClock.UseSystemTime = true;
        UserSettings.Current.ShowWorkTime = _wasShowWork;
        UserSettings.Current.ForceCostCalculation = _wasForced;
        _db.Dispose();
    }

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
        public object? Shown { get; private set; }
        public bool? ShowModal(object content, bool blocksMenu = true) { Shown = content; return false; }
        public void CloseModal(bool? result) { }
        public void CloseAllModals() { }
    }

    private int CatalogRef(string name)
        => _db.Repo.FindId("Справочник объектов", "Название", name) is { } id
            ? Convert.ToInt32(id)
            : _db.Repo.InsertReturningId("Справочник объектов", new Dictionary<string, object?> { ["Название"] = name });

    private int Add(int subject, string name, int qty)
    {
        _db.Repo.AddObjectsWithMerge(subject, null, T0,
            new[] { new ObjectAddData(CatalogRef(name), T0, qty, null, null) }, NoValues, NoValues);
        return Live(name, subject).Id;
    }

    private MergeObjectInfo Live(string name, int? subject = null)
        => _db.Repo.GetObjectsInfo(_db.LiveObjectIds())
            .Where(i => i.Name.Trim() == name && !i.Planned && (subject is null || i.SubjectId == subject))
            .OrderByDescending(i => i.Id)
            .First();

    private static List<DataRowView> RowsOf(int id, string name)
    {
        var table = new DataTable();
        table.Columns.Add("ID", typeof(int));
        table.Columns.Add("Название", typeof(string));
        table.Rows.Add(id, name);
        return table.DefaultView.Cast<DataRowView>().ToList();
    }

    [Fact]
    public void б_Отработать_и_зарплата_без_вопроса_о_резерве()
    {
        static bool Skips(object vm) => (bool)vm.GetType()
            .GetProperty("SkipReserveWarning", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(vm)!;

        var state = new MainHost.StateStub { CurrentSubjectId = _db.Me };
        // Окна зарплаты удалены (10.10.2026) – их место заняли окна «Выполнить работу».
        Assert.True(Skips(new WorkTargetsViewModel(_db.Repo, state, new Dialog(), new Shell(), _db.Me,
            Array.Empty<WorkTool>(), Array.Empty<WorkPaymentDraft>())));
    }

    [Fact]
    public void в_Работа_выполнена_в_сделках_на_полученное()
    {
        var own = _db.AddSubject("Павел", own: true);
        var foreign = _db.AddSubject("Пётр");

        // Строка – только где получают: обмен да, чистая передача нет.
        var exchange = new ExchangeOperationViewModel(_db.Repo, new Dialog(), new Shell(), _db.Me, "Я сам", own, "Павел",
            new[] { Add(_db.Me, "Болт", 5) }, new[] { Add(own, "Гайка", 3) }, operationNumber: 12);
        Assert.True(exchange.Load());
        Assert.True(exchange.LabourShown);
        Assert.Contains(exchange.Labour.Field, exchange.CounterpartyFields);
        Assert.Same(exchange.Labour.Field, exchange.CounterpartyFields[^1]);   // последней строкой (07.10.2026)

        // Чистая передача (решение пользователя, 04.10.2026) – строка в таблице «Передача», Рв на передаваемое.
        var transfer = new ExchangeOperationViewModel(_db.Repo, new Dialog(), new Shell(), _db.Me, "Я сам", own, "Павел",
            new[] { Live("Болт").Id }, Array.Empty<int>(), operationNumber: 11);
        Assert.True(transfer.Load());
        Assert.True(transfer.LabourShown);
        Assert.True(transfer.GivesOnly);
        Assert.Contains(transfer.Labour.Field, transfer.Fields);
        // «Работа выполнена» – ПОСЛЕДНЕЙ, за свойствами операции и фазы (решение пользователя, 07.10.2026).
        Assert.Contains(transfer.Fields, f => f.FieldGroup is "phaseExpense" or "operation");   // есть, за чем стоять
        Assert.Same(transfer.Labour.Field, transfer.Fields[^1]);

        var receive = new ManualExchangeViewModel(_db.Repo, new MainHost.StateStub(), new Dialog(), new Shell(), foreign, "Пётр",
            receive: true);
        Assert.Contains(receive.Labour.Field, receive.GiveOpFields);

        // Запись: получено 3 шайбы – Рв 1,5 на них; ещё 2 (авто-соединение с первыми) и Рв 1 – на итоговую кучу.
        var t1 = T0.AddHours(1);
        _db.Repo.ReceiveObjects(_db.Me, foreign, new[] { new PlannedExchangeItem("Шайба", 0, 3m) },
            new ExchangeSideInput(t1, t1, null, NoValues, NoValues, NoValues));
        _db.Repo.AddWorkToReceived(_db.Me, 1.5d);
        Assert.Equal(1.5d, Live("Шайба").WorkTime);

        var t2 = T0.AddHours(2);
        _db.Repo.ReceiveObjects(_db.Me, foreign, new[] { new PlannedExchangeItem("Шайба", 0, 2m) },
            new ExchangeSideInput(t2, t2, null, NoValues, NoValues, NoValues));
        _db.Repo.AddWorkToReceived(_db.Me, 1d);
        var heap = Live("Шайба");
        _out.WriteLine($"Шайба: К={heap.Quantity} Рв={heap.WorkTime}");
        Assert.Equal(5, heap.Quantity);
        Assert.Equal(2.5d, heap.WorkTime);
    }

    /// <summary>
    /// Передача: Рв – на передаваемое в блоке передачи (служебное «Рабочее время» у целого объекта, прямо – у отделённой
    /// части); «Отменить» снимает всё разом.
    /// </summary>
    [Fact]
    public void д_Работа_выполнена_при_передаче_на_передаваемое()
    {
        var own = _db.AddSubject("Павел", own: true);
        var bolt = Add(_db.Me, "Болт", 5);
        var nut = Add(_db.Me, "Гайка", 10);
        var t1 = T0.AddHours(1);
        var side = new ExchangeSideInput(t1, t1, null, NoValues, NoValues, NoValues);

        // Целый болт и 4 гайки из 10 – Рв 3 пополам.
        _db.Repo.ExchangeObjects(_db.Me, own, new[]
            {
                new MergePartInput(bolt, true, null, null, null),
                MergePartInput.Of(nut, false, Amounts.Of(4, 0d, 0m), null)
            },
            Array.Empty<MergePartInput>(), side, side, 11, null, givenWork: 3d);

        var block = Convert.ToInt32(_db.Repo.Query("SELECT MAX([ID]) FROM [Операционные блоки]", Array.Empty<object?>()).Rows[0][0]);
        // Отданное (расход передачи 11) нашего субъекта и его Рв.
        var given = _db.Repo.Query(
            "SELECT o.[ID], s.[Название], o.[Труд] FROM ((([Объекты] AS o INNER JOIN [Справочник объектов] AS s ON o.[Объект] = s.[ID]) "
            + "INNER JOIN [Группы] AS g ON g.[Объект] = o.[ID]) INNER JOIN [Фаза] AS f ON g.[Фаза] = f.[ID]) "
            + "INNER JOIN [Операции] AS op ON f.[Операция] = op.[ID] "
            + $"WHERE op.[Блок] = {block} AND op.[Номер операции] = 11 AND f.[Расход] = True AND o.[Субъект] = {_db.Me}",
            Array.Empty<object?>());
        var works = given.Rows.Cast<DataRow>().ToDictionary(r => r[1].ToString()!.Trim(), r => Convert.ToDouble(r[2]));
        foreach (var (k, v) in works)
        {
            _out.WriteLine($"отдано: {k} Рв={v}");
        }

        Assert.Equal(1.5d, works["Болт"], 4);
        Assert.Equal(1.5d, works["Гайка"], 4);

        // Остаток гаек – без прибавки; служебное «Начислить труд» (34; с 15.10.2026, прежде «Рабочее время» 15) – одно, в том же блоке.
        Assert.Equal(0d, Live("Гайка", _db.Me).WorkTime ?? 0d, 4);   // свой остаток: получатель-свой с 18.10.2026 сам получает Пв и Ов (тест 352)
        Assert.Equal(1.5d, Live("Гайка", own).WorkTime ?? 0d, 4);   // у своего получателя – переданное
        Assert.Equal(1, Convert.ToInt32(_db.Repo.Query(
            $"SELECT COUNT(*) FROM [Операции] WHERE [Блок] = {block} AND [Номер операции] = {OperationLabor.Operation} AND [Создание] = 1",
            Array.Empty<object?>()).Rows[0][0]));
    }

    /// <summary>
    /// Плановая передача (решение пользователя, 04.10.2026): Рв – только на зарезервированный под неё положительный объект,
    /// на отрицательный – никогда; зарезервированного нет – отказ, ничего не записано. По объектам и по названиям.
    /// </summary>
    [Fact]
    public void е_Плановая_передача_Рв_на_зарезервированное()
    {
        var own = _db.AddSubject("Павел", own: true);
        var reg = T0.AddHours(1);
        var side = new ExchangeSideInput(reg, T0.AddDays(10), null, NoValues, NoValues, NoValues);
        int Blocks() => Convert.ToInt32(_db.Repo.Query("SELECT COUNT(*) FROM [Операционные блоки]", Array.Empty<object?>()).Rows[0][0]);

        List<(int Id, bool Planned, double Work, decimal? Qty)> Of(string name) => _db.Repo
            .GetObjectsInfo(_db.LiveObjectIds())
            .Where(i => i.Name.Trim() == name && i.SubjectId == _db.Me)
            .Select(i => (i.Id, i.Planned, i.WorkTime ?? 0d, (decimal?)i.Quantity))
            .ToList();

        var bolt = Add(_db.Me, "Болт", 5);

        // Резервирование выключено – зарезервированного нет: отказ, блок не записан.
        using (TestBase.Reserve(false))
        {
            var before = Blocks();
            Assert.Throws<NoReserveForWorkException>(() => _db.Repo.ExchangePlanned(_db.Me, own,
                new[] { MergePartInput.Of(bolt, false, Amounts.Of(2, 0d, 0m), null) }, Array.Empty<MergePartInput>(),
                side, side, 11, null, givenWork: 2d));
            Assert.Throws<NoReserveForWorkException>(() => _db.Repo.ExchangePlannedByNames(_db.Me, own,
                new[] { new PlannedExchangeItem("Болт", 0, 2m) }, Array.Empty<PlannedExchangeItem>(),
                side, side, 11, givenWork: 2d));
            Assert.Equal(before, Blocks());
            Assert.Equal(0d, Of("Болт").Single().Work, 4);
        }

        using (TestBase.Reserve(true))
        {
            // По объектам: 2 болта из 5 под обязательство – Рв на зарезервированные 2, остаток и обязательство без Рв.
            _db.Repo.ExchangePlanned(_db.Me, own,
                new[] { MergePartInput.Of(Of("Болт").Single().Id, false, Amounts.Of(2, 0d, 0m), null) },
                Array.Empty<MergePartInput>(), side, side, 11, null, givenWork: 2d);
            foreach (var o in Of("Болт"))
            {
                _out.WriteLine($"по объектам: Болт {(o.Planned ? "план" : "факт")} К={o.Qty} Рв={o.Work}");
            }

            Assert.Equal(2d, Of("Болт").Single(o => !o.Planned && o.Qty == 2).Work, 4);
            Assert.Equal(0d, Of("Болт").Single(o => !o.Planned && o.Qty == 3).Work, 4);
            Assert.All(Of("Болт").Where(o => o.Planned), o => Assert.Equal(0d, o.Work, 4));

            // По названиям: Гайка есть – авто-резерв под обязательство, Рв на зарезервированную.
            Add(_db.Me, "Гайка", 10);
            _db.Repo.ExchangePlannedByNames(_db.Me, own,
                new[] { new PlannedExchangeItem("Гайка", 0, 4m) }, Array.Empty<PlannedExchangeItem>(),
                side, side, 11, givenWork: 1d);
            foreach (var o in Of("Гайка"))
            {
                _out.WriteLine($"по названиям: Гайка {(o.Planned ? "план" : "факт")} К={o.Qty} Рв={o.Work}");
            }

            Assert.Equal(1d, Of("Гайка").Single(o => !o.Planned && o.Qty == 4).Work, 4);
            Assert.All(Of("Гайка").Where(o => o.Planned || o.Qty != 4), o => Assert.Equal(0d, o.Work, 4));

            // По названиям, а вещи нет – резервировать нечего: отказ.
            Assert.Throws<NoReserveForWorkException>(() => _db.Repo.ExchangePlannedByNames(_db.Me, own,
                new[] { new PlannedExchangeItem("Шуруп", 0, 4m) }, Array.Empty<PlannedExchangeItem>(),
                side, side, 11, givenWork: 1d));
            Assert.Empty(Of("Шуруп"));
        }
    }
}
