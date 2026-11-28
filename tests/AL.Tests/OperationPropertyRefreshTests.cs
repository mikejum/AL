using AL.Data;
using AL.ViewModels;
using Xunit;

namespace AL.Tests;

/// <summary>Повторное открытие операций после изменения пользовательских полей в «Свойствах».</summary>
[Collection("Настройки программы")]
public sealed class OperationPropertyRefreshTests
{
    public static IEnumerable<object[]> Operations => new[]
    {
        "Добавить", "Добавить по образцу", "Собрать", "Сплавить", "Разрезать", "Разделить", "Разобрать", "Разложить",
        "Расплавить", "Сплавить единицы", "Изменить", "Переместить", "Обменять", "Передать", "Одолжить", "Удалить",
        "Выполнить работу", "Получить по названиям", "Обменять по названиям", "Передать по названиям", "Удалить по названиям"
    }.Select(operation => new object[] { operation });

    [Theory]
    [MemberData(nameof(Operations))]
    public void Ссылки_и_списки_субъектов_свежие_при_следующем_открытии(string operation)
        => CheckOperation(operation, "link");

    [Theory]
    [MemberData(nameof(Operations))]
    public void Текстовое_поле_и_его_значения_обновляются_при_следующем_открытии(string operation)
        => CheckOperation(operation, "text");

    [Theory]
    [MemberData(nameof(Operations))]
    public void Числовое_поле_зависимой_ветви_обновляется_в_свойствах_и_не_попадает_в_операции(string operation)
        => CheckOperation(operation, "numeric");

    private static void CheckOperation(string operation, string kind)
        => UiThread.Run(() =>
        {
            using var db = new TestBase();
            var state = new MainHost.StateStub { CurrentSubjectId = db.Me };
            var dialog = new MainHost.DialogStub();
            var shell = new MainHost.ShellStub();
            AddOperationViewModel? add = null;
            var time = DateTime.Today.AddDays(-1);
            var counterparty = db.AddSubject("Контрагент");
            var counted = operation is "Разделить" or "Сплавить единицы";
            var source = Add("Исходный", counted ? 4 : null, counted ? null : 4d);
            var second = Add("Второй", null, 2d);
            var sourceIds = new[] { source, second };
            int? combined = null;
            if (operation is "Разобрать" or "Разложить" or "Расплавить")
            {
                var mix = operation == "Разложить";
                db.Repo.MergeObjectParts(sourceIds.Select(id => new MergePartInput(id, true, null, null, null)).ToList(),
                    time.AddMinutes(1), time.AddMinutes(1), "Составной", new Dictionary<string, object?>(), null,
                    Array.Empty<PhaseValueData>(), Array.Empty<PhaseValueData>(), Array.Empty<PhaseValueData>(),
                    mix: mix, newQty: mix ? 0 : 1, newMass: mix ? 6d : null);
                combined = db.Repo.GetObjectsInfo(db.LiveObjectIds()).Single(o => o.Name == "Составной").Id;
            }

            Assert.All(Open(), fields => Assert.DoesNotContain(fields, f => f.Name == "Ответственный"));
            var options = new ReferenceTableOptions { TableName = "Справочник объектов", IdColumn = "ID", UniqueColumn = "Название" };
            ReferenceTableViewModel? numericTable = null;
            if (kind == "numeric")
            {
                var extra = db.Repo.CreateExtraReference(options.TableName, "Название");
                options = new ReferenceTableOptions { TableName = extra.TableName, IdColumn = "ID", UniqueColumn = "Название" };
                numericTable = ReferenceTableViewModel.ForExtra("Допсправочник: Название", options, db.Repo, dialog, shell, 2);
                numericTable.Load(); // таблица свойств открывалась ещё до создания числового поля
                Assert.False(numericTable.HasNumericFields);
                db.Repo.AddNumericColumn(options.TableName, "Ответственный");
            }
            else if (kind == "text") db.Repo.AddTextColumn(options, "Ответственный");
            else db.Repo.AddLinkColumn(options.TableName, "Ответственный");

            if (kind == "text") SetTextValues("Первый сорт");
            Check("Ответственный", kind == "link" ? "Контрагент" : "Первый сорт");
            if (kind == "text") SetTextValues("Новый сорт");
            else if (kind == "link") db.AddSubject("Новый субъект");
            Check("Ответственный", kind == "link" ? "Новый субъект" : "Новый сорт");

            db.Repo.RenameColumn(options, "Ответственный", "Связанный субъект");
            Check("Связанный субъект", kind == "link" ? "Новый субъект" : "Новый сорт", absent: "Ответственный");
            db.Repo.DropColumn(options, "Связанный субъект");
            Assert.All(Open(), fields => Assert.DoesNotContain(fields, f => f.Name is "Ответственный" or "Связанный субъект"));
            if (numericTable is not null)
            {
                numericTable.Load();
                Assert.False(numericTable.HasNumericFields);
            }

            void SetTextValues(string value)
            {
                foreach (System.Data.DataRow row in db.Repo.Query("SELECT [ID] FROM [Справочник объектов]", Array.Empty<object?>()).Rows)
                    db.Repo.UpdateRow("Справочник объектов", row[0], new Dictionary<string, object?> { ["Ответственный"] = value });
            }

            int Add(string name, int? quantity, double? mass)
            {
                var id = db.Repo.InsertReturningId("Справочник объектов", new Dictionary<string, object?> { ["Название"] = name });
                db.Repo.AddObjectsWithMerge(db.Me, null, time, new[] { new ObjectAddData(id, time, quantity, mass, null) },
                    Array.Empty<PhaseValueData>(), Array.Empty<PhaseValueData>());
                return db.Repo.GetObjectsInfo(db.LiveObjectIds()).Single(o => o.Name == name).Id;
            }

            void Check(string name, string subject, string? absent = null)
            {
                var groups = Open();
                Assert.NotEmpty(groups);
                if (numericTable is not null)
                {
                    numericTable.Load();
                    Assert.True(numericTable.IsNumericField(name));
                    Assert.Contains(numericTable.BuildFields(null), f => f.Name == name);
                    if (absent is not null) Assert.DoesNotContain(numericTable.BuildFields(null), f => f.Name == absent);
                }
                Assert.All(groups, fields =>
                {
                    if (kind == "numeric")
                    {
                        Assert.DoesNotContain(fields, f => f.Name == name || f.Name == absent);
                        return;
                    }
                    var field = Assert.Single(fields, f => f.Name == name);
                    Assert.Equal(kind == "link", field.IsLinkChoice);
                    if (kind == "text" && field.IsReadOnly) Assert.Equal(subject, field.Value);
                    else if (!field.IsReadOnly) Assert.Contains(subject, field.Suggestions!);
                    if (absent is not null) Assert.DoesNotContain(fields, f => f.Name == absent);
                });
            }

            List<IReadOnlyList<FieldEntry>> Groups(params IEnumerable<FieldEntry>[] groups)
                => groups.Select(g => (IReadOnlyList<FieldEntry>)g.ToList()).ToList();

            // «Добавить» использует общий движок; остальные обработчики создают новую модель выполнения.
            List<IReadOnlyList<FieldEntry>> Open()
            {
                switch (operation)
                {
                    case "Добавить":
                    case "Добавить по образцу":
                        add ??= new AddOperationViewModel(new ObjectsRefViewModel(Microsoft.Extensions.Options.Options.Create(db.DbOptions), db.Repo, dialog, shell),
                            db.Repo, state, dialog, shell);
                        List<FieldEntry>? shown = null;
                        shell.Answer = content =>
                        {
                            var panel = Assert.IsType<AL.Views.TabbedAddPanel>(content);
                            shown = ((System.Windows.Controls.DataGrid)panel.FindName("RecordGrid")).Items.Cast<FieldEntry>().ToList();
                            return false;
                        };
                        Assert.False(add.OpenAddPanel(operation == "Добавить" ? Array.Empty<string>() : new[] { "Исходный" }));
                        return Groups(Assert.IsType<List<FieldEntry>>(shown));
                    case "Собрать":
                    case "Сплавить":
                        var merge = new MergeOperationViewModel(db.Repo, state, dialog, shell, sourceIds, operation == "Сплавить");
                        Assert.True(merge.Load(), string.Join(" | ", dialog.Messages));
                        return Groups(merge.Fields, merge.BeforeRows[0].CatalogProps);
                    case "Разрезать":
                    case "Разделить":
                        var split = new SplitOperationViewModel(db.Repo, state, dialog, shell, source, operation == "Разделить");
                        Assert.True(split.Load(), string.Join(" | ", dialog.Messages));
                        return Groups(split.Parts[0].CatalogProps);
                    case "Изменить":
                    case "Переместить":
                        var modify = new ModifyOperationViewModel(db.Repo, state, dialog, shell, new[] { source }, move: operation == "Переместить");
                        Assert.True(modify.Load(), string.Join(" | ", dialog.Messages));
                        return Groups(modify.BeforeRows[0].CatalogProps, modify.AfterRows[0].CatalogProps);
                    case "Разобрать":
                        var root = db.Repo.GetComposition(combined!.Value, 10)!;
                        var disassemble = new DisassembleOperationViewModel(db.Repo, dialog, shell, root,
                            new[] { (new ComplectRow(root.Children[0]), (IReadOnlyList<int>)new[] { 0 }) });
                        Assert.True(disassemble.Load(), string.Join(" | ", dialog.Messages));
                        return Groups(disassemble.BeforeRows[0].CatalogProps, disassemble.AfterRows[0].CatalogProps);
                    case "Разложить":
                        var substances = db.Repo.GetMaterialComposition(combined!.Value).Parts.Select(p =>
                            new DecomposePartInput(p.ObjectRef, p.Name, p.Mass, null, Chosen: true, Quantity: p.Quantity, SourceId: p.SourceId)).ToList();
                        var decompose = new DecomposeOperationViewModel(db.Repo, state, dialog, shell, combined.Value, substances);
                        Assert.True(decompose.Load(), string.Join(" | ", dialog.Messages));
                        return Groups(decompose.BeforeRows[0].CatalogProps, decompose.Parts[0].CatalogProps);
                    case "Расплавить":
                    case "Сплавить единицы":
                        var remelt = new RemeltOperationViewModel(db.Repo, state, dialog, shell, combined ?? source, meltUnits: combined is null);
                        Assert.True(remelt.Load(), string.Join(" | ", dialog.Messages));
                        return Groups(remelt.BeforeRows[0].CatalogProps, remelt.AfterRows[0].CatalogProps);
                    case "Обменять":
                    case "Передать":
                    case "Одолжить":
                        ExchangeOperationViewModel exchange = operation == "Одолжить"
                            ? new LendOperationViewModel(db.Repo, dialog, shell, db.Me, "Я сам", counterparty, "Контрагент", new[] { source })
                            : new ExchangeOperationViewModel(db.Repo, dialog, shell, db.Me, "Я сам", counterparty, "Контрагент",
                                new[] { source }, Array.Empty<int>(), operationNumber: operation == "Передать" ? 11 : 12);
                        Assert.True(exchange.Load(), string.Join(" | ", dialog.Messages));
                        return Groups(exchange.BeforeRows[0].CatalogProps);
                    case "Удалить":
                        var delete = new DeleteOperationViewModel(db.Repo, state, dialog, shell, new[] { source });
                        Assert.True(delete.Load(), string.Join(" | ", dialog.Messages));
                        return Groups(delete.BeforeRows[0].CatalogProps);
                    case "Выполнить работу":
                        var work = new DoWorkOperationViewModel(db.Repo, dialog, shell, db.Me,
                            new[] { new WorkTool(second, "Второй", false, null, null, null, false) }, new[] { source }, Array.Empty<WorkPaymentDraft>());
                        Assert.True(work.Load(), string.Join(" | ", dialog.Messages));
                        return Groups(work.BeforeRows[0].CatalogProps, work.WorkAfterRows[0].CatalogProps);
                    case "Удалить по названиям":
                        return Groups(new ManualDepartureViewModel(db.Repo, state, dialog, shell).ObjectFields);
                    default:
                        var manual = new ManualExchangeViewModel(db.Repo, state, dialog, shell, counterparty, "Контрагент",
                            oneWay: operation == "Передать по названиям", receive: operation == "Получить по названиям");
                        return Groups(manual.GiveFields, manual.ReceiveFields);
                }
            }
        });
}
