using AL.Data;
using AL.Services;
using AL.ViewModels;
using Xunit;

namespace AL.Tests;

/// <summary>
/// ТЕСТ 450 – «6. ШАБЛОНЫ», ЭТАП 1 (решения пользователя, 22.10.2026): таблица «Шаблоны» (ID, Операция, Название), запись шаблона полем
/// «Сохранить как шаблон» окна выполнения после успешной записи операции – ссылка на основную (первую пользовательскую) операцию блока;
/// занятое название – вопрос о перезаписи до записи, «Нет» – операция записывается без сохранения шаблона; порядок – порядок ключей; «Очистить базу»
/// удаляет шаблоны; с 23.10.2026 (тест 454) «Шаблоны» – окно «1. Объекты», меню – «6. Извещения».
/// </summary>
[Collection("Настройки программы")]
public sealed class TemplatesTests : IDisposable
{
    private readonly TestBase _db = new();

    public TemplatesTests() => AppClock.UseSystemTime = true;

    public void Dispose() => _db.Dispose();

    [Fact]
    public void Кнопки_редактирования_притушены_без_выделенного_шаблона()
    {
        var vm = new TemplatesViewModel(_db.Repo, new MainHost.DialogStub(), new MainHost.ShellStub());
        var commands = new[] { vm.DeleteCommand, vm.MoveUpCommand, vm.MoveDownCommand, vm.RepeatCommand };
        Assert.False(vm.HasSelection);
        Assert.All(commands, c => Assert.False(c.CanExecute(null)));
        vm.Selected = new TemplateRow(1, new OperationTemplate(1, 1, "Шаблон"));
        Assert.True(vm.HasSelection);
        Assert.All(commands, c => Assert.True(c.CanExecute(null)));
        vm.Selected = null;
        Assert.False(vm.HasSelection);
        Assert.All(commands, c => Assert.False(c.CanExecute(null)));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Составной_Назад_спрашивает_о_сохранении(bool save)
        => UiThread.Run(() =>
        {
            _db.Repo.SaveTemplate("Первый", 11);
            _db.Repo.SaveTemplate("Составной", 0, new[] { "Первый" });
            var dialog = new MainHost.DialogStub { Answer = save };
            var shell = new MainHost.ShellStub();
            var editor = new CompositeTemplateViewModel(_db.Repo, dialog, shell,
                _db.Repo.FindTemplate("Составной"), Array.Empty<OperationTemplate>(), _ => { });
            editor.ReportName = "Новое название";
            editor.BackCommand.Execute(null);
            Assert.Equal("Сохранить изменения?", Assert.Single(dialog.Questions));
            Assert.Equal(1, shell.Closed);
            Assert.Equal(save, _db.Repo.FindTemplate("Новое название") is not null);
            Assert.NotNull(_db.Repo.FindTemplate("Составной"));
        });

    [Fact]
    public void Составной_Назад_без_правок_не_спрашивает_а_ошибка_сохранения_не_закрывает()
        => UiThread.Run(() =>
        {
            var dialog = new MainHost.DialogStub();
            var shell = new MainHost.ShellStub();
            var editor = new CompositeTemplateViewModel(_db.Repo, dialog, shell,
                null, Array.Empty<OperationTemplate>(), _ => { });
            editor.BackCommand.Execute(null);
            Assert.Empty(dialog.Questions);
            Assert.Equal(1, shell.Closed);
            editor.ReportName = "Пустой состав";
            editor.BackCommand.Execute(null);
            Assert.Single(dialog.Questions);
            Assert.Equal(1, shell.Closed);
            Assert.Null(_db.Repo.FindTemplate("Пустой состав"));
            Assert.NotEmpty(dialog.Messages);
        });
    private void Add(string name, int qty)
    {
        var n = DateTime.Now.AddMinutes(-5);
        var m = new DateTime(n.Year, n.Month, n.Day, n.Hour, n.Minute, 0);
        var reference = _db.Repo.FindId("Справочник объектов", "Название", name) is { } found
            ? Convert.ToInt32(found)
            : _db.Repo.InsertReturningId("Справочник объектов", new Dictionary<string, object?> { ["Название"] = name });
        _db.Repo.AddObjectsWithMerge(_db.Me, null, m, new[] { new ObjectAddData(reference, m, qty, null, null) },
            Array.Empty<PhaseValueData>(), Array.Empty<PhaseValueData>());
    }

    [Fact]
    public void Составной_шаблон_порядок_переименование_и_копии()
        => UiThread.Run(() =>
        {
            _db.Repo.SaveTemplate("Первый", 11);
            _db.Repo.SaveTemplate("Второй", 22);
            var shell = new MainHost.ShellStub();
            var page = new TemplatesViewModel(_db.Repo, new MainHost.DialogStub(), shell);
            page.Reload();
            page.Selected = page.Rows[0];
            page.CombineCommand.Execute(true);
            Assert.Empty(Assert.IsType<CompositeTemplateViewModel>(shell.Contents.Last()).Rows);
            page.CombineCommand.Execute(null);
            var editor = Assert.IsType<CompositeTemplateViewModel>(shell.Contents.Last());
            editor.AddCommand.Execute(null);
            var picker = Assert.IsType<TemplatesViewModel>(shell.Contents.Last());
            Assert.True(picker.IsPickMode);
            picker.Reload();
            picker.Selected = picker.Rows[1];
            picker.PickCommand.Execute(null);
            Assert.True(editor.MoveDownCommand.CanExecute(null));
            editor.MoveDownCommand.Execute(null);
            editor.ReportName = "Оба";
            var closedBeforeSave = shell.Closed;
            editor.SaveReportCommand.Execute(null);
            Assert.Equal(closedBeforeSave + 1, shell.Closed);
            Assert.Equal(new[] { "Второй", "Первый" }, _db.Repo.FindTemplate("Оба")!.Parts);

            var first = _db.Repo.FindTemplate("Первый")!;
            Assert.True(page.ApplyCopy(first, "Копия первого"));
            Assert.Equal(11, _db.Repo.FindTemplate("Копия первого")!.OperationId);
            Assert.True(page.ApplyCopy(_db.Repo.FindTemplate("Оба")!, "Копия обоих"));
            Assert.False(page.ApplyCopy(first, "Оба"));
            Assert.True(page.ApplyRename(first, "Переименованный"));
            page.Selected = page.Rows.Single(r => r.Name == "Оба");
            page.MoveUpCommand.Execute(null);
            foreach (var name in new[] { "Оба", "Копия обоих" })
            {
                Assert.Equal(new[] { "Второй", "Переименованный" }, _db.Repo.FindTemplate(name)!.Parts);
            }

            page.ConfigureCommand.Execute(null);
            editor = Assert.IsType<CompositeTemplateViewModel>(shell.Contents.Last());
            var view = new AL.Views.TraceCompositeView { DataContext = editor };
            var window = new System.Windows.Window { Content = view, ShowActivated = false,
                WindowStartupLocation = System.Windows.WindowStartupLocation.Manual, Left = -3000, Top = -3000 };
            try
            {
                window.Show();
                UiThread.DoEvents();
                var grid = (System.Windows.Controls.DataGrid)view.FindName("Grid");
                Assert.Equal("Шаблон", Assert.Single(grid.Columns).Header);
            }
            finally
            {
                window.Close();
            }
        });

    /// <summary>Как окно: Begin до записи, запись, Complete после успешной.</summary>
    private void WriteWithTemplate(string? name, Action write)
    {
        var pending = TemplateSaving.Begin(name);
        write();
        pending.Complete();
    }

    [Fact]
    public void а_Шаблон_ссылается_на_основную_операцию_записи()
    {
        var dialog = new MainHost.DialogStub();
        TemplateSaving.Init(_db.Repo, dialog);

        Add("Стол", 1);
        WriteWithTemplate("Ещё стол", () => Add("Стол", 2));   // второе добавление – с авто-соединением (служебная 20)

        var t = Assert.Single(_db.Repo.GetTemplates());
        Assert.Equal("Ещё стол", t.Name);
        // Основная операция – пользовательская «Добавить» (1), а не служебное авто-соединение того же блока.
        using var conn = new OleDbConnection(_db.ConnectionString);
        conn.Open();
        using var cmd = new OleDbCommand("SELECT [Номер операции], [Создание], [Блок] FROM [Операции] WHERE [ID] = ?", conn);
        cmd.Parameters.AddWithValue("@id", t.OperationId);
        using var r = cmd.ExecuteReader();
        Assert.True(r.Read());
        Assert.Equal(1, Convert.ToInt32(r[0]));
        Assert.Equal(0, r[1] is DBNull ? 0 : Convert.ToInt32(r[1]));
        Assert.Equal(_db.Repo.LastBlockId(), Convert.ToInt32(r[2]));

        // Пустое название – шаблона нет.
        WriteWithTemplate("  ", () => Add("Стол", 1));
        Assert.Single(_db.Repo.GetTemplates());
        Assert.Empty(dialog.Questions);
    }

    [Fact]
    public void б_Занятое_название_вопрос_до_записи()
    {
        var dialog = new MainHost.DialogStub();
        TemplateSaving.Init(_db.Repo, dialog);
        WriteWithTemplate("Шаблон", () => Add("Стул", 1));
        var first = Assert.Single(_db.Repo.GetTemplates());

        // «Нет» – операция записывается без сохранения шаблона, шаблон прежний.
        dialog.Answer = false;
        var blocks = _db.Repo.LastBlockId();
        WriteWithTemplate("шаблон", () => Add("Стул", 1));
        Assert.True(_db.Repo.LastBlockId() > blocks);
        Assert.Equal(Lang.F(TemplateSaving.ExistsQuestion, TextNorm.Normalize("шаблон")), Assert.Single(dialog.Questions));
        Assert.Equal(first, Assert.Single(_db.Repo.GetTemplates()));

        // «Да» – перезаписан: та же строка, новая операция.
        dialog.Answer = true;
        WriteWithTemplate("Шаблон", () => Add("Стул", 3));
        var again = Assert.Single(_db.Repo.GetTemplates());
        Assert.Equal(first.Id, again.Id);
        Assert.NotEqual(first.OperationId, again.OperationId);
    }

    [Fact]
    public void в_Записи_не_было_шаблона_нет()
    {
        TemplateSaving.Init(_db.Repo, new MainHost.DialogStub());
        var pending = TemplateSaving.Begin("Неудачный");
        // Операция отказала (откат) – блока нет, Complete ничего не пишет.
        pending.Complete();
        Assert.Empty(_db.Repo.GetTemplates());
    }

    [Fact]
    public void г_Порядок_переименование_удаление_очистка()
    {
        Add("Стол", 1);
        var op = _db.Repo.MainOperationAfter(0)!.Value;
        _db.Repo.SaveTemplate("А", op);
        _db.Repo.SaveTemplate("Б", op);
        _db.Repo.SaveTemplate("В", op);

        var vm = new TemplatesViewModel(_db.Repo, new MainHost.DialogStub(), new MainHost.ShellStub());
        vm.Reload();
        Assert.Equal(new[] { "А", "Б", "В" }, vm.Rows.Select(r => r.Name));
        Assert.Equal(new[] { 1, 2, 3 }, vm.Rows.Select(r => r.Number));

        // Перетаскивание «В» на «А» – «В» первым; выделен перенесённый.
        vm.MoveOnto(vm.Rows[2], vm.Rows[0]);
        Assert.Equal(new[] { "В", "А", "Б" }, vm.Rows.Select(r => r.Name));
        Assert.Equal("В", vm.Selected?.Name);

        // «Ниже» – на одну строку.
        vm.MoveDownCommand.Execute(null);
        Assert.Equal(new[] { "А", "В", "Б" }, vm.Rows.Select(r => r.Name));
        Assert.Equal("В", vm.Selected?.Name);

        // Поиск – номера по всему списку.
        vm.SearchText = "б";
        Assert.Equal(3, Assert.Single(vm.Rows).Number);
        vm.SearchText = string.Empty;

        // Переименование: занятое – отказ.
        var rowB = vm.Rows.Single(r => r.Name == "Б");
        Assert.False(vm.ApplyRename(rowB.Template, "а"));
        Assert.True(vm.ApplyRename(rowB.Template, "Г"));
        Assert.Contains(vm.Rows, r => r.Name == "Г");

        // Удаление с вопросом.
        vm.Selected = vm.Rows.Single(r => r.Name == "А");
        vm.SelectedRows = new[] { vm.Selected };
        vm.DeleteCommand.Execute(null);
        Assert.Equal(new[] { "В", "Г" }, vm.Rows.Select(r => r.Name));

        // «Очистить базу» удаляет и шаблоны.
        _db.Repo.ClearAllData();
        Assert.Empty(_db.Repo.GetTemplates());
    }

    [Fact]
    public void д_Тест454_Шаблоны_окно_объектов_шесть_извещения()
    {
        Add("Стол", 1);
        _db.Repo.SaveTemplate("Стол", _db.Repo.MainOperationAfter(0)!.Value);
        using var host = new MainHost(_db);
        UiThread.Run(() =>
        {
            var ops = (OperationsViewModel)host.Main.Nodes[0];
            // Тест 454 (решение пользователя, 23.10.2026): «Шаблоны» – не пункт меню, а окно «1. Объекты»; «Извещения» – снова шестые.
            Assert.Equal(3, ops.Children.Count);   // 28.10.2026: отчёты – свой раздел
            Assert.Equal("3. Извещения", ops.Children[2].MenuTitle);
            Assert.DoesNotContain(ops.Children, c => c is TemplatesViewModel);
            Assert.Same(ops.Templates, ((ObjectChooserViewModel)ops.Objects).Templates);
            // «Детализация» – только при выделенном шаблоне.
            ops.Templates.Reload();
            Assert.False(ops.Templates.DetailCommand.CanExecute(null));
            ops.Templates.Selected = ops.Templates.Rows.FirstOrDefault();
            Assert.NotNull(ops.Templates.Selected);
            Assert.True(ops.Templates.DetailCommand.CanExecute(null));
        });
    }

    /// <summary>
    /// ТЕСТ 453 (ошибка пользователя, 22.10.2026: «не сохраняет шаблоны»): в рабочей базе, заведённой до 22.10.2026, таблицы «Шаблоны»
    /// нет – запись шаблона молча не шла. Теперь таблица заводится при открытии базы, шаблон сохраняется.
    /// </summary>
    [Fact]
    public void Прежняя_база_без_состава_сохраняет_простые_шаблоны()
    {
        _db.Repo.SaveTemplate("Простой", 42);
        using (var conn = new OleDbConnection(_db.ConnectionString))
        {
            conn.Open();
            using var drop = new OleDbCommand("ALTER TABLE [Шаблоны] DROP COLUMN [Состав]", conn);
            drop.ExecuteNonQuery();
            Assert.Empty(DatabaseSchema.Missing(conn));
        }

        using var repo = new AccessReferenceRepository(Microsoft.Extensions.Options.Options.Create(_db.DbOptions));
        Assert.Equal(42, Assert.Single(repo.GetTemplates()).OperationId);
        Assert.False(Assert.Single(repo.GetTemplates()).Composite);
        repo.SaveTemplate("Составной", 0, new[] { "Простой", "Простой" });
        Assert.Equal(new[] { "Простой", "Простой" }, repo.FindTemplate("Составной")!.Parts);
    }

    [Fact]
    public void е_Тест453_Прежняя_база_без_таблицы_шаблон_сохраняется()
    {
        using (var conn = new OleDbConnection(_db.ConnectionString))
        {
            conn.Open();
            using var drop = new OleDbCommand("DROP TABLE [Шаблоны]", conn);
            drop.ExecuteNonQuery();
        }

        using var repo = new AccessReferenceRepository(Microsoft.Extensions.Options.Options.Create(_db.DbOptions));
        var dialog = new MainHost.DialogStub();
        TemplateSaving.Init(repo, dialog);
        Add("Стол", 1);
        WriteWithTemplate("Стол ещё", () => Add("Стол", 2));

        Assert.Equal("Стол ещё", Assert.Single(repo.GetTemplates()).Name);
        Assert.Empty(dialog.Messages);
    }
}

/// <summary>
/// ТЕСТ 455 (решения пользователя, 23.10.2026): «Сохранить как шаблон» – справа, у кнопки выполнения; стрелки ←/→ проходят через строку
/// названия: с кнопки выполнения ← – на строку, с неё (курсор у края) – на «Назад»; и обратно.
/// </summary>
public sealed class TemplateSaveBoxArrowsTests
{
    [Fact]
    public void Тест455_Стрелки_через_строку_шаблона()
    {
        UiThread.Run(() =>
        {
            var back = new System.Windows.Controls.Button { Content = "Назад", Width = 120 };
            var ok = new System.Windows.Controls.Button { Content = "Удалить", Width = 120 };
            var box = new AL.Views.TemplateSaveBox();
            var row = new System.Windows.Controls.DockPanel { LastChildFill = false };
            System.Windows.Controls.DockPanel.SetDock(back, System.Windows.Controls.Dock.Left);
            System.Windows.Controls.DockPanel.SetDock(ok, System.Windows.Controls.Dock.Right);
            System.Windows.Controls.DockPanel.SetDock(box, System.Windows.Controls.Dock.Right);
            row.Children.Add(back);
            row.Children.Add(ok);
            row.Children.Add(box);
            var win = new System.Windows.Window { Content = row, Width = 900, Height = 120, Left = -2000, Top = -2000, ShowActivated = false };
            win.Show();
            try
            {
                win.UpdateLayout();
                var combo = Assert.IsType<System.Windows.Controls.ComboBox>(box.Children[1]);
                var text = Assert.IsType<System.Windows.Controls.TextBox>(combo.Template.FindName("PART_EditableTextBox", combo));
                double X(System.Windows.UIElement e) => e.TranslatePoint(new System.Windows.Point(0, 0), row).X;
                Assert.True(X(back) < X(text) && X(text) < X(ok));   // строка – левее кнопки выполнения, правее «Назад»

                bool Press(System.Windows.UIElement target, System.Windows.Input.Key key)
                {
                    var args = new System.Windows.Input.KeyEventArgs(System.Windows.Input.Keyboard.PrimaryDevice,
                        System.Windows.PresentationSource.FromVisual(target)!, 0, key)
                    { RoutedEvent = System.Windows.Input.Keyboard.PreviewKeyDownEvent };
                    target.RaiseEvent(args);
                    return args.Handled;
                }

                bool Focused(System.Windows.UIElement e)
                    => e.IsKeyboardFocused || ReferenceEquals(System.Windows.Input.FocusManager.GetFocusedElement(win), e);

                Assert.True(Press(ok, System.Windows.Input.Key.Left));
                Assert.True(Focused(text));
                Assert.True(Press(text, System.Windows.Input.Key.Left));   // строка пуста – курсор у края
                Assert.True(Focused(back));
                Assert.True(Press(back, System.Windows.Input.Key.Right));
                Assert.True(Focused(text));

                // Внутри текста стрелка – тексту.
                text.Text = "Стол";
                text.Select(2, 0);
                Assert.False(Press(text, System.Windows.Input.Key.Right));
                text.Select(4, 0);
                Assert.True(Press(text, System.Windows.Input.Key.Right));
                Assert.True(Focused(ok));
            }
            finally
            {
                win.Close();
            }
        });
    }
}
