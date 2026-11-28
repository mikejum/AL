using AL.Data;
using AL.Services;
using AL.ViewModels;
using Xunit;

namespace AL.Tests;

[Collection("Настройки программы")]
public sealed class OperationRegistrationTests
{
    private const string Refusal = "Момент регистрации выбытия объекта не может быть раньше момента регистрации его поступления (принятия к учету). Восстановите момент регистрации в Параметрах учета.";

    public static IEnumerable<object[]> Windows()
    {
        foreach (var name in new[] { "Удалить", "Изменить", "Разделить", "Сплавить", "Сплавить штуки", "Разложить", "Разобрать", "Актуализировать", "Обмен: отдать", "Обмен: получить" })
        foreach (var planned in new[] { false, true })
        foreach (var minutes in new[] { -1, 0 })
            if (name != "Актуализировать" || planned)
                yield return new object[] { name, planned, minutes };
    }

    [Fact]
    public void После_восстановления_часов_факт_можно_удалить_прошлым_моментом_выполнения()
        => UiThread.Run(() =>
        {
            using var db = new TestBase();
            var system = AppClock.UseSystemTime;
            var custom = AppClock.Custom;
            try
            {
                var registration = new DateTime(2026, 1, 10, 12, 0, 0);
                var arrival = registration.AddDays(-5);
                var reference = db.Repo.InsertReturningId("Справочник объектов",
                    new Dictionary<string, object?> { ["Название"] = "Факт" });
                db.Repo.AddObjectsWithMerge(db.Me, null, registration,
                    new[] { new ObjectAddData(reference, arrival, 6, null, null) },
                    Array.Empty<PhaseValueData>(), Array.Empty<PhaseValueData>());
                var id = Assert.Single(db.LiveObjectIds());
                AppClock.UseSystemTime = false;
                AppClock.Custom = registration.AddDays(-1);
                var dialog = new MainHost.DialogStub();
                var vm = new DeleteOperationViewModel(db.Repo, new MainHost.StateStub { CurrentSubjectId = db.Me },
                    dialog, new MainHost.ShellStub(), new[] { id });
                Assert.True(vm.Load());
                var regField = vm.Fields.Single(f => f.Name == "Момент регистрации");
                regField.Value = AppClock.Custom.ToString(AppClock.Format);
                vm.Fields.Single(f => f.Name == "Момент операции").Value = arrival.AddDays(1).ToString(AppClock.Format);
                Assert.False(vm.TryCommit());
                Assert.True(regField.Invalid);
                AppClock.Custom = registration.AddMinutes(1);
                regField.Value = AppClock.Custom.ToString(AppClock.Format);
                Assert.True(vm.TryCommit(), string.Join(" | ", dialog.Messages));
                Assert.False(db.Repo.GetObjectsInfo(new[] { id })[0].Available);
            }
            finally
            {
                AppClock.Custom = custom;
                AppClock.UseSystemTime = system;
                FieldFocus.Done();
            }
        });

    [Theory]
    [MemberData(nameof(Windows))]
    public void Окна_проверяют_регистрацию_прихода_а_не_срок_выполнения(string name, bool planned, int minutes)
        => UiThread.Run(() =>
        {
            using var db = new TestBase();
            var system = AppClock.UseSystemTime;
            var custom = AppClock.Custom;
            var number = UserSettings.Current.NumberUnitMode;
            var reserve = UserSettings.Current.ReserveEnabled;
            try
            {
                UserSettings.Current.NumberUnitMode = false;
                UserSettings.Current.ReserveEnabled = false;
                var registration = new DateTime(2026, 1, 10, 12, 0, 0);
                var term = planned ? registration.AddDays(10) : registration.AddDays(-10);
                var other = db.AddSubject("Контрагент");
                var ids = new List<int>();
                foreach (var title in new[] { "Первый", "Второй" })
                {
                    var reference = db.Repo.InsertReturningId("Справочник объектов",
                        new Dictionary<string, object?> { ["Название"] = title });
                    db.Repo.AddObjectsWithMerge(name == "Обмен: получить" ? other : db.Me, null,
                        name == "Разобрать" ? registration.AddMinutes(-1) : registration,
                        new[] { new ObjectAddData(reference, term, 6, null, null) },
                        Array.Empty<PhaseValueData>(), Array.Empty<PhaseValueData>());
                    ids.Add(db.Repo.GetObjectsInfo(db.LiveObjectIds()).Single(o => o.Name == title).Id);
                }
                ObjectHistoryItem? assembly = null;
                var withdrawals = new List<(ComplectRow, IReadOnlyList<int>)>();
                if (name == "Разобрать")
                {
                    db.Repo.MergeObjectParts(ids.Select(id => new MergePartInput(id, true, null, null, null)).ToArray(),
                        registration, term, "Сборка", new Dictionary<string, object?>(), null,
                        Array.Empty<PhaseValueData>(), Array.Empty<PhaseValueData>(), Array.Empty<PhaseValueData>(), newQty: 1);
                    var id = db.Repo.GetObjectsInfo(db.LiveObjectIds()).Single(o => o.Name == "Сборка").Id;
                    assembly = db.Repo.GetComposition(id, singleUnit: false)!;
                    var part = assembly.Children.First();
                    withdrawals.Add((new ComplectRow(part), new[] { 0 }));
                }
                // Пользователь перевёл текущий момент назад в Параметрах системы.
                AppClock.Custom = registration.AddMinutes(minutes);
                AppClock.UseSystemTime = false;
                var state = new MainHost.StateStub { CurrentSubjectId = db.Me };
                var dialog = new MainHost.DialogStub();
                var shell = new MainHost.ShellStub();
                object vm = name switch
                {
                    "Удалить" => new DeleteOperationViewModel(db.Repo, state, dialog, shell, ids),
                    "Изменить" => new ModifyOperationViewModel(db.Repo, state, dialog, shell, ids),
                    "Разделить" => new SplitOperationViewModel(db.Repo, state, dialog, shell, ids[0], byCount: true),
                    "Сплавить" => new MergeOperationViewModel(db.Repo, state, dialog, shell, ids, mix: false),
                    "Сплавить штуки" => new RemeltOperationViewModel(db.Repo, state, dialog, shell, ids[0], meltUnits: true),
                    "Разложить" => new DecomposeOperationViewModel(db.Repo, state, dialog, shell, ids[0], Array.Empty<DecomposePartInput>()),
                    "Разобрать" => new DisassembleOperationViewModel(db.Repo, dialog, shell,
                        assembly!, withdrawals),
                    "Актуализировать" => new ActualizeOperationViewModel(db.Repo, state, dialog, shell, ids),
                    _ => new ExchangeOperationViewModel(db.Repo, dialog, shell, db.Me, "Я сам", other, "Контрагент",
                        name == "Обмен: отдать" ? ids : Array.Empty<int>(),
                        name == "Обмен: получить" ? ids : Array.Empty<int>())
                };
                Assert.True((bool)vm.GetType().GetMethod("Load")!.Invoke(vm, null)!);
                var property = name == "Сплавить" ? "OperationFields"
                    : name == "Обмен: получить" ? "CounterpartyFields" : "Fields";
                var fields = vm is ActualizeOperationViewModel actualize ? actualize.Sides[1].BottomFields
                    : (IEnumerable<FieldEntry>)vm.GetType().GetProperty(property)!.GetValue(vm)!;
                var field = fields.Single(f => f.Name == "Момент регистрации");
                field.Value = AppClock.Custom.ToString(AppClock.Format);
                bool Commit() => (bool)vm.GetType().GetMethod("TryCommit")!.Invoke(vm, null)!;
                var live = db.LiveObjectIds().OrderBy(i => i).ToArray();
                if (minutes == 0)
                {
                    // Проверка регистрации пропускает ту же минуту; остальные поля проверяет своё окно.
                    _ = Commit();
                    Assert.False(field.Invalid);
                    Assert.DoesNotContain(Refusal, dialog.Messages);
                    return;
                }
                Assert.False(Commit());
                Assert.True(field.Invalid);
                Assert.Empty(dialog.Messages);
                Assert.False(Commit());
                Assert.Equal(Refusal, Assert.Single(dialog.Messages));
                Assert.Equal(live, db.LiveObjectIds().OrderBy(i => i));
            }
            finally
            {
                AppClock.Custom = custom;
                AppClock.UseSystemTime = system;
                UserSettings.Current.NumberUnitMode = number;
                UserSettings.Current.ReserveEnabled = reserve;
                FieldFocus.Done();
            }
        });
}
