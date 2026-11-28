using AL.Data;
using AL.Services;
using AL.ViewModels;
using Xunit;

namespace AL.Tests;

/// <summary>
/// ТЕСТ 357. «ТИП (ПРЕОБРАЗОВАНИЕ)» – СЛУЖЕБНАЯ ВЕТКА «ОПЕРАЦИЙ» (решение пользователя, 18.10.2026): последней ветвью, заперта, словарь –
/// «Создание», «Изменение», «Разделение», «Соединение», «Многие ко многим», «Удаление»; значение в отчёте – по числу исходных и итоговых объектов операции
/// (AL.Data.OperationTransform, CharacteristicFiller).
/// </summary>
public sealed class OperationTransformTests : IDisposable
{
    private readonly TestBase _db = new();
    private static readonly IReadOnlyList<PhaseValueData> NoValues = Array.Empty<PhaseValueData>();
    private static readonly DateTime T0 = new(2026, 1, 1, 10, 0, 0);
    private int _step;

    public OperationTransformTests() => AppClock.UseSystemTime = true;

    public void Dispose() => _db.Dispose();

    private DateTime M() => T0.AddMinutes(++_step);

    private int Ref(string name)
        => _db.Repo.FindId("Справочник объектов", "Название", name) is { } id
            ? Convert.ToInt32(id)
            : _db.Repo.InsertReturningId("Справочник объектов", new Dictionary<string, object?> { ["Название"] = name });

    private int Add(string name, int qty)
    {
        var m = M();
        _db.Repo.AddObjectsWithMerge(_db.Me, null, m, new[] { new ObjectAddData(Ref(name), m, qty, null, null) }, NoValues, NoValues);
        return _db.Repo.GetObjectsInfo(_db.LiveObjectIds()).Where(i => i.Name.Trim() == name).Max(i => i.Id);
    }

    private string TransformOf(int root)
    {
        var key = new CharacteristicKey(OperationAction.Category, OperationTransform.Field);
        var trace = _db.Repo.Trace(new TraceRequest(root, false, new Dictionary<TraceRuleKey, TraceWay>(), 20,
            Array.Empty<AL.Data.TraceCondition>(), true, true, false, Characteristics: new[] { key }));
        Assert.NotNull(trace.Root);
        return trace.Root!.Props.GetValueOrDefault(CharacteristicKey.ColumnKey(key.Category, key.Name), string.Empty);
    }

    [Fact]
    public void Несколько_пар_изменения_остаются_независимыми()
    {
        var a = Add("Болт", 2);
        var b = Add("Гайка", 3);
        var moment = M();
        _db.Repo.ModifyObjects(new[]
        {
            new ModifyObjectInput(a, 2, null, null, "Болт М6"),
            new ModifyObjectInput(b, 3, null, null, "Гайка М6"),
        }, moment, moment, null, NoValues, NoValues, NoValues);
        foreach (var info in _db.Repo.GetObjectsInfo(_db.LiveObjectIds()))
            Assert.Equal(OperationTransform.Change, TransformOf(info.Id));
    }

    [Fact]
    public void Актуализация_создаёт_факт_без_материального_предка()
    {
        var moment = M();
        var term = moment.AddDays(30);
        _db.Repo.AddObjectsWithMerge(_db.Me, null, moment,
            new[] { new ObjectAddData(Ref("Песок"), term, null, null, null, Values: Amounts.Single(Measures.Mass, 3m)) },
            NoValues, NoValues);
        var plan = _db.LiveObjectIds().Single();
        _db.Repo.ActualizeObjectsEdited(new[] { new MergePartInput(plan, true, null, null, null) }, M(), term, null, NoValues, NoValues);
        Assert.Equal(OperationTransform.Create, TransformOf(_db.LiveObjectIds().Single()));
    }

    [Fact]
    public void Создание_отрицательного_объекта_не_классифицируется()
    {
        var moment = M();
        _db.Repo.AddObjectsWithMerge(_db.Me, null, moment,
            new[] { new ObjectAddData(Ref("Плановое выбытие"), moment.AddDays(30), -1, null, null) }, NoValues, NoValues);
        Assert.Equal(OperationTransform.Create, TransformOf(_db.LiveObjectIds().Single()));
    }

    [Fact]
    public void Тест357_Тип_Преобразование()
    {
        Assert.Equal(new[] { "Разделить нулевой", "Разделить без нулевого", "Изменить", "Соединить без нулевого", "Соединить с нулевым" }, OperationTransform.Values);
        Assert.Equal(OperationTransform.Create, OperationTransform.NameOf(0, 2, false));
        Assert.Equal(OperationTransform.Change, OperationTransform.NameOf(1, 1, false));
        Assert.Equal(OperationTransform.Change, OperationTransform.NameOf(3, 3, true));   // построчная – попарно
        Assert.Equal(OperationTransform.Split, OperationTransform.NameOf(1, 2, false));
        Assert.Equal(OperationTransform.Merge, OperationTransform.NameOf(2, 1, false));
        Assert.Equal(OperationTransform.Delete, OperationTransform.NameOf(1, 0, false));   // выбытие – «Удаление»
        Assert.Equal(string.Empty, OperationTransform.NameOf(2, 3, false));   // многие ко многим

        var leg = Add("Ножка", 1);                                        // Создание
        var top = Add("Столешница", 1);
        var m = M();
        _db.Repo.MergeObjectParts(new[] { new MergePartInput(leg, true, null, null, null), new MergePartInput(top, true, null, null, null) },
            m, m, "Стол", new Dictionary<string, object?>(), null, NoValues, NoValues, NoValues, mix: false, newSum: null, newQty: 1, newMass: null);   // Соединение
        var bolt = Add("Болт", 5);
        m = M();
        _db.Repo.DeleteObjectParts(new[] { new MergePartInput(bolt, false, 2, null, null) }, m, m, null, NoValues, NoValues);   // Разделение + Удаление
        var nut = Add("Гайка", 3);
        m = M();
        _db.Repo.ModifyObjects(new[] { new ModifyObjectInput(nut, 3, null, null, "Гайка М6") }, m, m, null, NoValues, NoValues, NoValues);   // Изменение

        var report = new BalanceReportViewModel(_db.Repo, new MainHost.ShellStub(), new MainHost.DialogStub(),
            new BalanceReportParams(new List<int>(), T0.AddDays(-1), AppClock.Now.AddDays(1),
                UseQty: true, UseMass: false, UseSum: false,
                UseOpening: false, UseTurnover: true, UseClosing: false,
                TurnoverNet: false, ShowIncome: true, ShowExpense: true,
                new List<CharacteristicKey> { new(OperationAction.Category, OperationTransform.Field) },
                FilterPlanned: CurrentObjectsViewModel.PlannedActual));
        var labels = report.Rows.Select(r => r.Label.Trim()).ToList();
        foreach (var v in OperationTransform.Values.Where(v => v != OperationTransform.ManyToMany))
        {
            Assert.Contains(v, labels);
        }

        // Дерево: преобразование сразу под «№», пять значений, «Действия» больше нет.
        UiThread.Run(() =>
        {
            var nav = new ReferenceNavViewModel(_db.Repo, new MainHost.DialogStub(), new MainHost.ShellStub(),
                OperationAction.OwnerTable, OperationAction.OwnerTable, () => null!) { OpensAsPage = true };
            nav.Load();
            Assert.Equal(OperationNumber.Field, nav.Roots[0].Children[0].Name);
            Assert.DoesNotContain(nav.Roots[0].Children, n => n.Name == OperationAction.Field);
            var last = nav.Roots[0].Children[1];
            Assert.Equal(OperationTransform.Field, last.Name);
            nav.Selected = last;
            Assert.Equal(OperationTransform.Values, nav.NodeValues.ToArray());
            Assert.False(nav.CanEditHere);
            Assert.False(nav.CanDeleteHere);
        });
    }
}
