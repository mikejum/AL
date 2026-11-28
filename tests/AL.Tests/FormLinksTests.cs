using System.Globalization;
using AL.Data;
using AL.Services;
using AL.ViewModels;
using Xunit;

namespace AL.Tests;

/// <summary>
/// ТЕСТ 264 (решения пользователя, 14.10.2026; «5. Формы», этап 3 – живые ссылки на «Остатки и обороты»):
/// а) отчёт пользователя показывается в половине окна листа; его «Назад» убирает половину, а не лист;
/// б) ссылка на ячейку – значение, на строку – подписи столбцов и значения, на столбец – строки уровня «подпись – значение»;
/// в) ссылки живые: лист открыт заново после изменения базы – значения новые; переименование отчёта ссылку не рвёт;
/// г) пропавшая строка – прочерк и пометка; удалённый отчёт – пометка;
/// д) Ctrl+C в отчёте и Ctrl+V на листе – ссылка; копия блока листа; выгрузка в PDF со ссылками.
/// ТЕСТ 265 (этап 4, 14.10.2026) – ж) «Трассировка»: объекты – окном выбора (без отрицательных и выбывших); итог в половине окна –
/// уровнями; ссылки на ячейку, строку «Итого» и столбец живые – помнят объекты, пересчитываются при открытии листа.
/// ТЕСТ 266 (решения пользователя, 15.10.2026) – з) блок – только значения, без шапки и подписей; несколько строк, несколько столбцов;
/// шапка ярусами, как в отчёте («Остаток→»/«←Остаток» над «К»), а не одной строкой; сохраняется и пересчитывается; и) выделение мышью в
/// отчёте половины окна: ячейка, строка (за подпись), столбец (за заголовок); перестановки столбцов в форме нет.
/// </summary>
[Collection("Настройки программы")]
public sealed class FormLinksTests : IDisposable
{
    private static readonly IReadOnlyList<PhaseValueData> NoValues = Array.Empty<PhaseValueData>();
    private static readonly DateTime M = new(2026, 1, 1, 10, 0, 0);

    private readonly TestBase _db = new();
    private readonly List<SavedReport> _reportsBefore;
    private readonly List<SavedForm> _formsBefore;
    private readonly List<SavedTraceReport> _tracesBefore;
    private readonly MainHost.DialogStub _dialog = new();
    private readonly MainHost.ShellStub _shell = new();
    private readonly SavedReportsViewModel _saved;
    private readonly SavedReport _report;
    private MainHost.StateStub _state = null!;

    public FormLinksTests()
    {
        _reportsBefore = UserSettings.Current.SavedReports;
        _formsBefore = UserSettings.Current.SavedForms;
        _tracesBefore = UserSettings.Current.SavedTraceReports;
        UserSettings.Current.SavedTraceReports = new();
        UserSettings.Current.SavedReports = new();
        UserSettings.Current.SavedForms = new();

        var state = _state = new MainHost.StateStub { CurrentSubjectId = _db.Me };
        var setup = new BalanceReportSetupViewModel(_db.Repo, state, _dialog, _shell);
        _saved = new SavedReportsViewModel(_db.Repo, _shell, _dialog, state, setup);
        _report = new SavedReport
        {
            Name = "Склад",
            PeriodPreset = BalanceReportSetupViewModel.Custom,
            DateTo = new DateTime(2099, 1, 1).ToString(CultureInfo.CurrentCulture),
            UseQuantity = true,
            UseClosing = true,
            FilterPlanned = null,
            SubjectAuto = false,
            Hierarchy = new List<SavedChar> { new() { Category = "Объект", Name = "Название" } }
        };
        UserSettings.Current.SavedReports.Add(_report);

        Add("Стол", 3);
        Add("Стул", 5);
    }

    public void Dispose()
    {
        UserSettings.Current.SavedReports = _reportsBefore;
        UserSettings.Current.SavedForms = _formsBefore;
        UserSettings.Current.SavedTraceReports = _tracesBefore;
        _db.Dispose();
    }

    private int Ref(string name)
        => _db.Repo.FindId("Справочник объектов", "Название", name) is { } f
            ? Convert.ToInt32(f)
            : _db.Repo.InsertReturningId("Справочник объектов", new Dictionary<string, object?> { ["Название"] = name });

    private void Add(string name, int qty)
        => _db.Repo.AddObjectsWithMerge(_db.Me, null, M, new[] { new ObjectAddData(Ref(name), M, qty, null, null) }, NoValues, NoValues);

    private FormEditorViewModel Editor(SavedForm form) => new(_dialog, _shell, form, null, _saved);

    private static ReportRow RowOf(BalanceReportViewModel report, string label)
        => report.Rows.Single(r => r.Label.Trim() == label);

    private static string ClosingQty(BalanceReportViewModel report)
        => FormLinks.ValueColumns(report).Single(c => c.Key.StartsWith("close_", StringComparison.Ordinal)
                                                       && c.Key.EndsWith("qty", StringComparison.Ordinal)).Key;

    private static string Num(string text) => text.Replace(" ", string.Empty).Replace(" ", string.Empty).Trim();

    [Fact]
    public void Форма_следует_за_текущим_субъектом_включая_старые_ссылки()
        => UiThread.Run(() =>
    {
        var other = _db.AddSubject("Другой субъект", own: true);
        void AddForSubject(int subject, string name, int qty)
        {
            var obj = _db.Repo.InsertReturningId("Справочник объектов", new Dictionary<string, object?> { ["Название"] = name });
            _db.Repo.AddObjectsWithMerge(subject, null, M,
                new[] { new ObjectAddData(obj, M, qty, null, null) }, NoValues, NoValues);
        }
        // Название объекта = имя субъекта, как у отчёта трудового результата.
        var firstName = "Первый субъект";
        var firstSubject = _db.AddSubject(firstName, own: true);
        AddForSubject(firstSubject, firstName, 7);
        _state.CurrentSubjectId = firstSubject;
        AddForSubject(other, "Другой субъект", 9);
        _state.CurrentSubjectName = firstName;
        _report.Hierarchy[0].FilterValues = new() { CharacteristicKey.CurrentSubjectToken };
        var shown = _saved.Build(_report, _shell)!;
        var link = FormLinks.Create(_report, shown, FormElement.CellKind, RowOf(shown, firstName), ClosingQty(shown))!;
        Assert.Equal(CharacteristicKey.CurrentSubjectToken, Assert.Single(link.Path!));
        // Ранее сохранённая форма содержит буквальное старое имя.
        var old = link.Copy();
        old.Path = new() { firstName };
        old.Paths = null;
        _state.CurrentSubjectId = other;
        _state.CurrentSubjectName = "Другой субъект";
        var resolver = new FormLinks(r => _saved.Build(r, _shell));
        Assert.Null(resolver.Resolve(link).Problem);
        Assert.Null(resolver.Resolve(old).Problem);
        Assert.Contains(resolver.Resolve(old).Grid.Body.SelectMany(r => r), v => Num(v) == "9");
    });

    [Fact]
    public void а_б_в_Ссылки_из_отчёта_в_половине_окна()
        => UiThread.Run(() =>
    {
        var form = new SavedForm { Name = "Справка" };
        FormStore.Save(form);
        var editor = Editor(form);
        Assert.True(editor.CanShowReports);
        Assert.Contains(editor.SavedReports, r => r.Name == "Склад");

        editor.ShowReport(_report);
        var shown = Assert.IsType<BalanceReportViewModel>(editor.ReportPane);
        Assert.True(editor.HasReport);
        editor.ToggleSplitCommand.Execute(null);
        Assert.False(editor.SplitSideBySide);

        var qty = ClosingQty(shown);
        var cell = editor.AddLink(FormElement.CellKind, RowOf(shown, "Стол"), qty)!;
        Assert.Equal("3", Num(cell.Text));
        Assert.False(cell.HasProblem);
        Assert.Contains("Стол", cell.Tip);

        var row = editor.AddLink(FormElement.RowKind, RowOf(shown, "Стул"), null)!;
        Assert.True(row.IsTable);
        var rowBody = Assert.Single(row.Grid.Body);
        Assert.Equal("Стул", rowBody[0]);
        Assert.Contains(rowBody.Skip(1), c => Num(c) == "5");

        // Столбцы – шапка и все показанные строки; подписи – только если выделен и их столбец (15.10.2026).
        var column = editor.AddLink(new LinkPick(FormElement.ColumnKind, shown.Rows.Cast<object>().ToList(), new[] { "char", qty }))!;
        var lines = column.Grid.Body.ToDictionary(r => r[0], r => Num(r[1]));
        Assert.Equal("3", lines["Стол"]);
        Assert.Equal("5", lines["Стул"]);

        // Подпись строки («char») – тоже ячейка (15.10.2026).
        Assert.Equal("Стол", editor.AddLink(FormElement.CellKind, RowOf(shown, "Стол"), "char")!.Text);

        Assert.True(editor.Save());
        Assert.False(string.IsNullOrEmpty(_report.Id));                     // ключ отчёта заведён при первой ссылке

        // «Назад» отчёта – убирает половину окна, лист остаётся.
        shown.CloseCommand.Execute(null);
        Assert.False(editor.HasReport);

        // ЖИВЫЕ: база изменилась, отчёт переименован – лист открыт заново, значения новые.
        Add("Стол", 2);
        _report.Name = "Склад (основной)";
        var reopened = Editor(FormStore.Find("Справка")!);
        Assert.Equal("5", Num(reopened.Elements[0].Text));
        Assert.Contains(reopened.Elements[2].Grid.Body, r => r[0] == "Стол" && Num(r[1]) == "5");
        Assert.False(reopened.IsDirty);                                       // пересчёт – не правка
    });

    [Fact]
    public void г_Пропавшая_строка_и_удалённый_отчёт()
        => UiThread.Run(() =>
    {
        var form = new SavedForm { Name = "Справка" };
        var shown = _saved.Build(_report, _shell)!;
        var link = FormLinks.Create(_report, shown, FormElement.CellKind, RowOf(shown, "Стол"), ClosingQty(shown))!;
        link.Path = new List<string> { "Шкаф" };
        link.RowLabel = "Шкаф";
        form.Elements.Add(link);
        FormStore.Save(form);

        var editor = Editor(form);
        Assert.Equal(FormLinks.Missing, editor.Elements[0].Text);
        Assert.True(editor.Elements[0].HasProblem);
        Assert.Contains("Шкаф", editor.Elements[0].Tip);

        UserSettings.Current.SavedReports.Clear();
        editor.RefreshLinks();
        Assert.Contains("не найден", editor.Elements[0].Problem);
    });

    [Fact]
    public void д_Копирование_вставка_и_PDF()
        => UiThread.Run(() =>
    {
        var form = new SavedForm { Name = "Справка" };
        FormStore.Save(form);
        var editor = Editor(form);
        editor.ShowReport(_report);
        var shown = (BalanceReportViewModel)editor.ReportPane!;

        Assert.True(editor.CopyLink(FormElement.CellKind, RowOf(shown, "Стул"), ClosingQty(shown)));
        var pasted = editor.Paste()!;
        Assert.Equal("5", Num(pasted.Text));

        var text = editor.AddText();
        text.Text = "Остаток стульев:";
        editor.CopySelected();
        var copy = editor.Paste()!;
        Assert.Equal("Остаток стульев:", copy.Text);
        Assert.Equal((text.X + 12, text.Y + 12), (copy.X, copy.Y));

        editor.AddLink(FormElement.RowKind, RowOf(shown, "Стол"), null);
        var dir = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "AL-forms-" + Guid.NewGuid().ToString("N"));
        System.IO.Directory.CreateDirectory(dir);
        try
        {
            var path = System.IO.Path.Combine(dir, "Справка.pdf");
            Assert.True(editor.ExportPdf(path));
            using var pdf = PdfSharp.Pdf.IO.PdfReader.Open(path, PdfSharp.Pdf.IO.PdfDocumentOpenMode.Import);
            Assert.Equal(1, pdf.PageCount);
        }
        finally
        {
            System.IO.Directory.Delete(dir, true);
        }
    });

    /// <summary>е) Разметка: отчёт – в половине окна, рядом либо под листом; таблица отчёта – та, из которой тащат ссылки.</summary>
    [Fact]
    public void е_Разметка_с_отчётом()
        => UiThread.Run(() =>
        {
            var form = new SavedForm { Name = "Справка" };
            FormStore.Save(form);
            var editor = Editor(form);
            var view = new AL.Views.FormEditorView { DataContext = editor };
            var win = new System.Windows.Window { Content = view, Width = 1600, Height = 1000, ShowInTaskbar = false,
                WindowStyle = System.Windows.WindowStyle.None };
            win.Show();
            try
            {
                var body = (System.Windows.Controls.Grid)view.FindName("Body");
                var area = (System.Windows.FrameworkElement)view.FindName("ReportArea");
                UiThread.DoEvents();
                Assert.Equal(System.Windows.Visibility.Collapsed, area.Visibility);

                editor.ShowReport(_report);
                editor.AddLink(FormElement.RowKind, RowOf((BalanceReportViewModel)editor.ReportPane!, "Стол"), null);
                for (var i = 0; i < 4; i++) { UiThread.DoEvents(); win.UpdateLayout(); }
                Assert.Equal(System.Windows.Visibility.Visible, area.Visibility);
                Assert.Equal(3, body.ColumnDefinitions.Count);
                Assert.True(area.ActualWidth > 300);
                Assert.NotNull(FindGrid(area));

                var png = Environment.GetEnvironmentVariable("AL_FORM_SNAPSHOT");
                if (!string.IsNullOrEmpty(png))
                {
                    var bmp = new System.Windows.Media.Imaging.RenderTargetBitmap((int)view.ActualWidth, (int)view.ActualHeight, 96, 96,
                        System.Windows.Media.PixelFormats.Pbgra32);
                    bmp.Render(view);
                    var enc = new System.Windows.Media.Imaging.PngBitmapEncoder();
                    enc.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(bmp));
                    using var fs = System.IO.File.Create(png);
                    enc.Save(fs);
                }

                editor.ToggleSplitCommand.Execute(null);
                UiThread.DoEvents();
                Assert.Equal(3, body.RowDefinitions.Count);
                Assert.Empty(body.ColumnDefinitions);

                ((BalanceReportViewModel)editor.ReportPane!).CloseCommand.Execute(null);
                UiThread.DoEvents();
                Assert.Equal(System.Windows.Visibility.Collapsed, area.Visibility);
                Assert.Empty(body.RowDefinitions);
            }
            finally
            {
                win.Close();
            }
        });

    /// <summary>Отчёт с остатками на начало и на конец – два столбца значений.</summary>
    private SavedReport TwoColumns()
    {
        var report = new SavedReport
        {
            Name = "Склад: начало и конец",
            PeriodPreset = BalanceReportSetupViewModel.Custom,
            DateFrom = new DateTime(2026, 6, 1).ToString(CultureInfo.CurrentCulture),
            DateTo = new DateTime(2099, 1, 1).ToString(CultureInfo.CurrentCulture),
            UseQuantity = true,
            UseOpening = true,
            UseClosing = true,
            FilterPlanned = null,
            SubjectAuto = false,
            Hierarchy = new List<SavedChar> { new() { Category = "Объект", Name = "Название" } }
        };
        UserSettings.Current.SavedReports.Add(report);
        return report;
    }

    [Fact]
    public void з_Тест266_Блок_строки_столбцы_шапка_ярусами()
        => UiThread.Run(() =>
        {
            var report = TwoColumns();
            var form = new SavedForm { Name = "Справка" };
            FormStore.Save(form);
            var editor = Editor(form);
            editor.ShowReport(report);
            var shown = (BalanceReportViewModel)editor.ReportPane!;
            var keys = FormLinks.ValueColumns(shown).Select(c => c.Key).ToList();
            Assert.Equal(2, keys.Count);
            var rows = new object[] { RowOf(shown, "Стол"), RowOf(shown, "Стул") };

            // Блок 2 × 2 – только числа: ни шапки, ни подписей строк.
            var block = editor.AddLink(new LinkPick(FormElement.BlockKind, rows, keys))!;
            Assert.True(block.IsTable);
            Assert.Equal(0, block.Grid.HeaderRows);
            Assert.Equal(new[] { "3", "3" }, block.Grid.Body[0].Select(Num));
            Assert.Equal(new[] { "5", "5" }, block.Grid.Body[1].Select(Num));

            // Блок из одной клетки – ячейка.
            Assert.Equal("5", Num(editor.AddLink(new LinkPick(FormElement.BlockKind, new[] { rows[1] }, new[] { keys[1] }))!.Text));

            // Две строки – без шапки: строки целиком, от подписи до последнего числа.
            var two = editor.AddLink(new LinkPick(FormElement.RowKind, rows, Array.Empty<string>()))!;
            Assert.Equal(0, two.Grid.HeaderRows);
            Assert.Equal(new[] { "Стол", "Стул" }, two.Grid.Body.Select(r => r[0]));
            Assert.Equal(new[] { "5", "5" }, two.Grid.Body[1].Skip(1).Select(Num));

            // Столбцы с подписями – шапка ярусами: мера над полем, по столбцу на меру (не «Количество (Остаток)» одной строкой).
            var cols = editor.AddLink(new LinkPick(FormElement.ColumnKind, rows, new[] { "char" }.Concat(keys).ToList()))!;
            Assert.Equal(3, cols.Grid.Cols);
            Assert.True(cols.Grid.HeaderRows >= 2);
            var header = cols.Grid.Header;
            Assert.Contains(header, line => line.Contains("Остаток→") && line.Contains("←Остаток"));
            Assert.Contains(header, line => line.Count(c => c == "К") == 2);
            Assert.Contains(cols.Grid.Cells, c => c.IsHeader && c.Col == 0 && c.RowSpan == cols.Grid.HeaderRows);   // подпись строк – на всю шапку
            Assert.Contains(cols.Grid.Body, r => r[0] == "Стул" && Num(r[1]) == "5" && Num(r[2]) == "5");

            // Столбец без подписей – только шапка и числа всех показанных строк (прежде – одна строка верхнего уровня).
            var single = editor.AddLink(new LinkPick(FormElement.ColumnKind, rows, new[] { keys[1] }))!;
            Assert.Equal(new[] { "3", "5" }, single.Grid.Body.Select(r => Num(r[0])));

            // Сохранено и пересчитано заново – то же.
            Assert.True(editor.Save());
            Add("Стул", 1);
            var reopened = Editor(FormStore.Find("Справка")!);
            Assert.Equal("6", Num(reopened.Elements[0].Grid.Body[1][1]));
            Assert.Equal(new[] { "Стол", "Стул" }, reopened.Elements[2].Grid.Body.Select(r => r[0]));
            Assert.All(reopened.Elements, e => Assert.False(e.HasProblem));

            // PDF – таблицы с объединёнными клетками шапки.
            var path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "AL-forms-" + Guid.NewGuid().ToString("N") + ".pdf");
            try
            {
                Assert.True(reopened.ExportPdf(path));
            }
            finally
            {
                System.IO.File.Delete(path);
            }
        });

    [Fact]
    public void и_Тест266_Выделение_мышью_в_отчёте()
        => UiThread.Run(() =>
        {
            var report = TwoColumns();
            var form = new SavedForm { Name = "Справка" };
            FormStore.Save(form);
            var editor = Editor(form);
            var view = new AL.Views.FormEditorView { DataContext = editor };
            var win = new System.Windows.Window { Content = view, Width = 1600, Height = 1000, ShowInTaskbar = false,
                WindowStyle = System.Windows.WindowStyle.None };
            win.Show();
            try
            {
                editor.ShowReport(report);
                var shown = Assert.IsType<BalanceReportViewModel>(editor.ReportPane);
                shown.IsFormMode = false;
                for (var i = 0; i < 4; i++) { UiThread.DoEvents(); win.UpdateLayout(); }
                var grid = FindGrid((System.Windows.FrameworkElement)view.FindName("ReportArea"))!;
                Assert.True(grid.IsVisible);
                Assert.False(grid.CanUserReorderColumns); // заголовок выделяет столбец формы, не перетаскивает его
                // У отчёта в половине окна нет «?» и «Вернуться в предыдущее окно» (15.10.2026).
                var area = (System.Windows.FrameworkElement)view.FindName("ReportArea");
                Assert.NotEmpty(Headers<AL.Views.HelpButton>(area));
                Assert.All(Headers<AL.Views.HelpButton>(area), h => Assert.False(h.IsVisible));
                Assert.All(Headers<AL.Views.BackButton>(area), b => Assert.False(b.IsVisible));
                var keys = FormLinks.ValueColumns(shown).Select(c => c.Key).ToList();
                var stul = shown.Rows.IndexOf(RowOf(shown, "Стул"));

                System.Windows.Controls.DataGridCell Cell(int row, string key)
                {
                    var r = (System.Windows.Controls.DataGridRow)grid.ItemContainerGenerator.ContainerFromIndex(row);
                    return (System.Windows.Controls.DataGridCell)grid.Columns.Single(c => c.SortMemberPath == key).GetCellContent(r)!.Parent;
                }

                void Click(System.Windows.UIElement target)
                {
                    ClickReportTarget(view, target);
                }

                Click(Cell(stul, keys[1]));
                var cell = view.SelectedPick!;
                Assert.Equal((FormElement.CellKind, keys[1]), (cell.Kind, Assert.Single(cell.Columns)));
                Assert.Same(RowOf(shown, "Стул"), Assert.Single(cell.Rows));

                // Подпись строки – ячейка; строка – полосой заголовков строк слева.
                Click(Cell(stul, "char"));
                Assert.Equal((FormElement.CellKind, "char"), (view.SelectedPick!.Kind, Assert.Single(view.SelectedPick!.Columns)));
                var rowHeader = Headers<System.Windows.Controls.Primitives.DataGridRowHeader>(
                    (System.Windows.Controls.DataGridRow)grid.ItemContainerGenerator.ContainerFromIndex(stul)).Single();
                Click(rowHeader);
                Assert.Equal(FormElement.RowKind, view.SelectedPick!.Kind);

                var header = Headers<System.Windows.Controls.Primitives.DataGridColumnHeader>(grid).Single(h => h.Column?.SortMemberPath == keys[0]);
                Click(header);
                var column = view.SelectedPick!;
                Assert.Equal((FormElement.ColumnKind, keys[0]), (column.Kind, Assert.Single(column.Columns)));
                Assert.Equal("5", Num(editor.AddLink(column)!.Grid.Body[stul][0]));
                editor.AddLink(new LinkPick(FormElement.RowKind, shown.Rows.Cast<object>().ToList(), Array.Empty<string>()), 40, 200);

                // Снимок для глаз (переменная среды AL_FORM_SNAPSHOT2 – путь к PNG).
                if (Environment.GetEnvironmentVariable("AL_FORM_SNAPSHOT2") is { Length: > 0 } png)
                {
                    for (var i = 0; i < 3; i++) { UiThread.DoEvents(); win.UpdateLayout(); }
                    var bmp = new System.Windows.Media.Imaging.RenderTargetBitmap((int)win.ActualWidth, (int)win.ActualHeight, 96, 96,
                        System.Windows.Media.PixelFormats.Pbgra32);
                    bmp.Render(win);
                    var enc = new System.Windows.Media.Imaging.PngBitmapEncoder();
                    enc.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(bmp));
                    using var fs = System.IO.File.Create(png);
                    enc.Save(fs);
                }
            }
            finally
            {
                win.Close();
            }
        });

    private static IEnumerable<T> Headers<T>(System.Windows.DependencyObject root) where T : System.Windows.DependencyObject
    {
        for (var i = 0; i < System.Windows.Media.VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = System.Windows.Media.VisualTreeHelper.GetChild(root, i);
            if (child is T h)
            {
                yield return h;
            }

            foreach (var d in Headers<T>(child))
            {
                yield return d;
            }
        }
    }

    private static void ClickReportTarget(AL.Views.FormEditorView view, System.Windows.UIElement target)
    {
        // Синтетический щелчок сохраняет координаты физической мыши.
        // Снимаем прежнее выделение, чтобы курсор над его рамкой не запускал перенос.
        if (view.SelectedPick is not null)
        {
            target.RaiseEvent(new System.Windows.Input.KeyEventArgs(System.Windows.Input.Keyboard.PrimaryDevice,
                System.Windows.PresentationSource.FromVisual(target)!, 0, System.Windows.Input.Key.Escape)
            {
                RoutedEvent = System.Windows.Input.Keyboard.PreviewKeyDownEvent
            });
            Assert.Null(view.SelectedPick);
        }

        foreach (var ev in new[] { System.Windows.Input.Mouse.PreviewMouseDownEvent, System.Windows.Input.Mouse.PreviewMouseUpEvent })
        {
            target.RaiseEvent(new System.Windows.Input.MouseButtonEventArgs(System.Windows.Input.Mouse.PrimaryDevice, 0,
                System.Windows.Input.MouseButton.Left) { RoutedEvent = ev });
        }

        UiThread.DoEvents();
    }

    /// <summary>
    /// ТЕСТ 267 (решения пользователя, 15.10.2026): к) в режиме «Форма» отчёта в половине окна выделение и перенос работают тоже – и «Фаза»,
    /// «Измеритель», и заголовочная строка; на лист – как на экране (таблица формы). л) просмотр – строка состояния: источник блока
    /// под указателем.
    /// </summary>
    [Fact]
    public void к_Тест267_Выделение_в_режиме_Форма()
        => UiThread.Run(() =>
        {
            var report = TwoColumns();
            var form = new SavedForm { Name = "Справка" };
            FormStore.Save(form);
            var editor = Editor(form);
            var view = new AL.Views.FormEditorView { DataContext = editor };
            var win = new System.Windows.Window { Content = view, Width = 1600, Height = 1000, ShowInTaskbar = false,
                WindowStyle = System.Windows.WindowStyle.None };
            win.Show();
            try
            {
                editor.ShowReport(report);
                var shown = (BalanceReportViewModel)editor.ReportPane!;
                shown.IsFormMode = true;
                for (var i = 0; i < 6; i++) { UiThread.DoEvents(); win.UpdateLayout(); }
                var area = (System.Windows.FrameworkElement)view.FindName("ReportArea");
                var grid = Headers<System.Windows.Controls.DataGrid>(area).Single(g => g.Name == "FormGrid" && g.IsVisible);
                var keys = FormLinks.ValueColumns(shown).Select(c => c.Key).ToList();
                var stul = shown.Rows.IndexOf(RowOf(shown, "Стул"));
                var stol = shown.Rows.IndexOf(RowOf(shown, "Стол"));

                System.Windows.Controls.DataGridColumn Col(int reportRow)
                    => grid.Columns.Single(c => (c as System.Windows.Controls.DataGridBoundColumn)?.Binding is System.Windows.Data.Binding b
                                               && b.Path.Path.Trim('[', ']') == "v" + reportRow);

                void Click(System.Windows.UIElement target)
                {
                    ClickReportTarget(view, target);
                }

                // Ячейка формы (строка 1 – «←Остаток», столбец «Стул») – одна ячейка, значение то же.
                var formRow = (System.Windows.Controls.DataGridRow)grid.ItemContainerGenerator.ContainerFromIndex(1);
                Click((System.Windows.Controls.DataGridCell)Col(stul).GetCellContent(formRow)!.Parent);
                var cell = view.SelectedPick!;
                Assert.True(cell.FormView);
                Assert.Equal(FormElement.CellKind, cell.Kind);
                Assert.Equal("5", Num(editor.AddLink(cell)!.Text));

                // «Фаза» и «Измеритель» – тоже ячейки (прежде не выделялись).
                var phase = grid.Columns.Single(c => (c as System.Windows.Controls.DataGridBoundColumn)?.Binding is System.Windows.Data.Binding b
                                                     && b.Path.Path.Trim('[', ']') == "phase");
                var first = (System.Windows.Controls.DataGridRow)grid.ItemContainerGenerator.ContainerFromIndex(0);
                Click((System.Windows.Controls.DataGridCell)phase.GetCellContent(first)!.Parent);
                Assert.Equal("Остаток→", editor.AddLink(view.SelectedPick!)!.Text);

                // Строка формы (полоса слева) – строка, как на экране: фаза, измеритель, числа.
                Click(Headers<System.Windows.Controls.Primitives.DataGridRowHeader>(first).Single());
                var rowLink = editor.AddLink(view.SelectedPick!)!;
                Assert.Equal(FormElement.RowKind, view.SelectedPick!.Kind);
                var line = Assert.Single(rowLink.Grid.Body);
                Assert.Equal("Остаток→", line[0]);
                Assert.Equal(new[] { "3", "5" }, line.TakeLast(2).Select(Num));

                // Заголовок столбца формы – столбец, как на экране: сверху подпись «Стол», ниже числа.
                Click(Headers<System.Windows.Controls.Primitives.DataGridColumnHeader>(grid).Single(h => h.Column == Col(stol)));
                var columnLink = editor.AddLink(view.SelectedPick!)!;
                Assert.Equal(FormElement.ColumnKind, view.SelectedPick!.Kind);
                Assert.Equal(new[] { "Стол", "3", "3" }, columnLink.Grid.Body.Select(r => Num(Assert.Single(r))));
                Assert.Contains(columnLink.Grid.Cells, c => c.Row == 0 && c.IsHeader);   // подпись – шапкой

                // Угол слева сверху – заголовочная строка целиком.
                Click(Headers<System.Windows.Controls.Button>(grid).First(b => b.Command == System.Windows.Controls.DataGrid.SelectAllCommand));
                var headLink = editor.AddLink(view.SelectedPick!)!;
                var heads = Assert.Single(headLink.Grid.Body);
                Assert.Equal(new[] { "Фаза", "Измеритель", "Стол", "Стул" }, heads.TakeLast(4));

                // Блок с заголовочной строкой и «Фазой»; сохраняется и пересчитывается таким же.
                var block = editor.AddLink(new LinkPick(FormElement.BlockKind, new object[] { new FormLineRef(0), new FormLineRef(1) },
                    new[] { "phase", FormLinks.FormRowKey(RowOf(shown, "Стол")) }) { FormView = true })!;
                Assert.Equal(new[] { "Фаза", "Стол" }, block.Grid.Body[0]);
                Assert.Equal(new[] { "Остаток→", "3" }, block.Grid.Body[1].Select(Num));
                Assert.True(editor.Save());
                var reopened = Editor(FormStore.Find("Справка")!);
                Assert.Equal(new[] { "Остаток→", "3" }, reopened.Elements.Last().Grid.Body[1].Select(Num));
                Assert.All(reopened.Elements, e => Assert.False(e.HasProblem));
            }
            finally
            {
                win.Close();
            }
        });

    [Fact]
    public void л_Тест267_Строка_состояния_просмотра()
        => UiThread.Run(() =>
        {
            var form = new SavedForm { Name = "Справка" };
            var shown = _saved.Build(_report, _shell)!;
            form.Elements.Add(FormLinks.Create(_report, shown, FormElement.CellKind, RowOf(shown, "Стол"), ClosingQty(shown))!);
            FormStore.Save(form);
            var editor = new FormEditorViewModel(_dialog, _shell, form, null, _saved, viewOnly: true);
            var view = new AL.Views.FormEditorView { DataContext = editor };
            var win = new System.Windows.Window { Content = view, Width = 1400, Height = 900, ShowInTaskbar = false,
                WindowStyle = System.Windows.WindowStyle.None };
            win.Show();
            try
            {
                for (var i = 0; i < 3; i++) { UiThread.DoEvents(); win.UpdateLayout(); }
                var status = (System.Windows.Controls.TextBlock)view.FindName("StatusText");
                Assert.True(status.IsVisible);
                var block = Headers<System.Windows.Controls.Grid>((System.Windows.DependencyObject)view.FindName("Sheet"))
                    .First(g => g.DataContext is FormElementViewModel);
                block.RaiseEvent(new System.Windows.Input.MouseEventArgs(System.Windows.Input.Mouse.PrimaryDevice, 0)
                    { RoutedEvent = System.Windows.UIElement.MouseEnterEvent });
                Assert.Contains("Склад", editor.Status);
                Assert.Contains("Стол", status.Text);
                block.RaiseEvent(new System.Windows.Input.MouseEventArgs(System.Windows.Input.Mouse.PrimaryDevice, 0)
                    { RoutedEvent = System.Windows.UIElement.MouseLeaveEvent });
                Assert.Equal(string.Empty, editor.Status);
            }
            finally
            {
                win.Close();
            }
        });

    /// <summary>«Стол» из 2 досок и 10 гвоздей – корень «Трассировки».</summary>
    private int Table()
    {
        Add("Доска", 2);
        Add("Гвоздь", 10);
        int Live(string name) => _db.Repo.GetObjectsInfo(_db.LiveObjectIds()).Single(i => i.Name.Trim() == name).Id;
        var t = M.AddHours(2);
        _db.Repo.MergeObjectParts(
            new[] { new MergePartInput(Live("Доска"), WholeObject: true, null, null, null),
                    new MergePartInput(Live("Гвоздь"), WholeObject: true, null, null, null) },
            t, t, "Стол из досок", new Dictionary<string, object?>(), null,
            NoValues, NoValues, NoValues, mix: false, newSum: null, newQty: 1, newMass: null);
        return Live("Стол из досок");
    }

    [Fact]
    public void ж_Тест265_Ссылки_на_Трассировку()
        => UiThread.Run(() =>
        {
            var table = Table();
            var setup = new TraceSetupViewModel(_db.Repo, new MainHost.StateStub(), new MainHost.DialogStub(), new MainHost.ShellStub(),
                0, string.Empty);
            setup.ApplySample("Составные части");
            setup.Levels.Add(new TraceField("Название", false) { Section = "Объекты" });
            var trace = setup.BuildSaved("Состав");
            UserSettings.Current.SavedTraceReports.Add(trace);

            // Стандартное окно выбора: «Пл = Положительный» задан и заблокирован.
            var picker = new FormObjectPickViewModel(_db.Repo, new MainHost.StateStub { CurrentSubjectId = _db.Me }, _dialog, _shell, "Состав");
            picker.Activate();
            Assert.Null(picker.FilterObjectType);
            Assert.Equal(CurrentObjectsViewModel.PlannedPositive, picker.FilterPlanned);
            Assert.False(picker.PlannedFilterEnabled);
            Assert.Null(picker.FilterQuantity);
            Assert.True(picker.ObjectTypeFilterEnabled);
            picker.SearchText = "стол из";
            Assert.True(picker.RunSelectionAction(new[] { Assert.Single(picker.View!.Cast<System.Data.DataRowView>()) }));
            Assert.Equal(table, Assert.Single(picker.Chosen).Id);

            var form = new SavedForm { Name = "Справка" };
            FormStore.Save(form);
            var editor = new FormEditorViewModel(_dialog, _shell, form, null, _saved, _db.Repo, new MainHost.StateStub { CurrentSubjectId = _db.Me });
            Assert.True(editor.CanShowTrace);
            Assert.Contains(editor.SavedTraceReports, r => r.Name == "Состав");
            editor.ShowTrace(trace, new[] { table }, "Стол из досок");
            var shown = Assert.IsType<TraceSetupViewModel>(editor.ReportPane);
            var lines = shown.ResultLines();
            var nails = lines.Single(l => l.Label == "Гвоздь");
            var total = lines.Single(l => l.IsTotal);

            var cell = editor.AddLink(FormElement.CellKind, nails, "К")!;
            Assert.Equal("10", Num(cell.Text));
            Assert.Contains("Стол из досок", cell.Tip);
            var totalRow = editor.AddLink(FormElement.RowKind, total, null)!;
            Assert.Equal("Итого", totalRow.Grid.Body[0][0]);
            Assert.Contains(totalRow.Grid.Body[0].Skip(1), c => Num(c) == "12");
            var column = editor.AddLink(new LinkPick(FormElement.ColumnKind, lines.Cast<object>().ToList(), new[] { FormLinks.LabelKey, "К" }))!;
            var byName = column.Grid.Body.ToDictionary(r => r[0], r => Num(r[1]));
            Assert.Equal(("2", "10"), (byName["Доска"], byName["Гвоздь"]));
            Assert.True(editor.Save());
            Assert.False(string.IsNullOrEmpty(trace.Id));
            Assert.Equal(new List<int> { table }, FormStore.Find("Справка")!.Elements[0].ObjectIds);

            // «Назад» итога – убирает половину окна.
            shown.BackCommand.Execute(null);
            Assert.False(editor.HasReport);

            // Живые: отчёт переименован – лист открыт заново, значения на месте.
            trace.Name = "Состав (новый)";
            var reopened = new FormEditorViewModel(_dialog, _shell, FormStore.Find("Справка")!, null, _saved, _db.Repo,
                new MainHost.StateStub { CurrentSubjectId = _db.Me });
            Assert.Equal("10", Num(reopened.Elements[0].Text));
            Assert.False(reopened.Elements[0].HasProblem);
            Assert.False(reopened.IsDirty);
        });

    private static System.Windows.Controls.DataGrid? FindGrid(System.Windows.DependencyObject root)
    {
        for (var i = 0; i < System.Windows.Media.VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = System.Windows.Media.VisualTreeHelper.GetChild(root, i);
            if (child is System.Windows.Controls.DataGrid { Name: "Grid" } grid)
            {
                return grid;
            }

            if (FindGrid(child) is { } found)
            {
                return found;
            }
        }

        return null;
    }

    /// <summary>
    /// ТЕСТ 286 (решение пользователя, 15.10.2026): ДЕРЕВО СТРОК «ОСТАТКОВ И ОБОРОТОВ» – И В «ФОРМАХ». Отчёт в половине окна открыт
    /// свёрнутым; кружок нажимается мышью сквозь выделение «как в Экселе»; строка раскрытой ветви ложится на лист и находится при
    /// пересчёте (он строит отчёт раскрытым целиком); «Развернуть/свернуть все ветви» – у отчёта в половине окна.
    /// </summary>
    [Fact]
    public void м_Тест286_Дерево_в_половине_окна()
        => UiThread.Run(() =>
        {
            // Столбец – через репозиторий: он помнит схему, и столбец, заведённый мимо него, отчёт не увидел бы.
            _db.Repo.AddTextColumn(new ReferenceTableOptions { TableName = "Справочник объектов", IdColumn = "ID", UniqueColumn = "Название" }, "Сорт");
            using (var conn = new System.Data.OleDb.OleDbConnection(_db.ConnectionString))
            {
                conn.Open();
                new System.Data.OleDb.OleDbCommand("UPDATE [Справочник объектов] SET [Сорт] = 'Мебель'", conn).ExecuteNonQuery();
            }

            var report = new SavedReport
            {
                Name = "По сортам",
                PeriodPreset = BalanceReportSetupViewModel.Custom,
                DateTo = new DateTime(2099, 1, 1).ToString(CultureInfo.CurrentCulture),
                UseQuantity = true,
                UseClosing = true,
                FilterPlanned = null,
                SubjectAuto = false,
                Hierarchy = new List<SavedChar> { new() { Category = "Объект", Name = "Сорт" }, new() { Category = "Объект", Name = "Название" } }
            };
            UserSettings.Current.SavedReports.Add(report);

            var form = new SavedForm { Name = "Справка" };
            FormStore.Save(form);
            var editor = Editor(form);
            var view = new AL.Views.FormEditorView { DataContext = editor };
            var win = new System.Windows.Window { Content = view, Width = 1600, Height = 1000, ShowInTaskbar = false,
                WindowStyle = System.Windows.WindowStyle.None };
            win.Show();
            try
            {
                editor.ShowReport(report);
                var shown = (BalanceReportViewModel)editor.ReportPane!;
                for (var i = 0; i < 6; i++) { UiThread.DoEvents(); win.UpdateLayout(); }
                // Отчёт раскрыт по умолчанию (решение пользователя, 21.10.2026).
                Assert.Equal(new[] { "Мебель", "Стол", "Стул" }, shown.Rows.Select(r => r.Label.Trim()));

                // Кружок – настоящим нажатием мыши (выделение формы его не перехватывает).
                var area = (System.Windows.FrameworkElement)view.FindName("ReportArea");
                var grid = Headers<System.Windows.Controls.DataGrid>(area).Single(g => g.Name == "Grid");
                void Click()
                {
                    win.UpdateLayout();
                    var toggle = Headers<System.Windows.Controls.Primitives.ToggleButton>(grid).Single(t => t.IsVisible);   // строки перестраиваются – кружок заново
                    foreach (var ev in new[] { System.Windows.Input.Mouse.PreviewMouseDownEvent, System.Windows.Input.Mouse.MouseDownEvent })
                    {
                        toggle.RaiseEvent(new System.Windows.Input.MouseButtonEventArgs(System.Windows.Input.Mouse.PrimaryDevice, 0,
                            System.Windows.Input.MouseButton.Left) { RoutedEvent = ev });
                    }

                    UiThread.DoEvents();
                }

                Click();
                Assert.Equal(new[] { "Мебель" }, shown.Rows.Select(r => r.Label.Trim()));
                Click();
                Assert.Equal(new[] { "Мебель", "Стол", "Стул" }, shown.Rows.Select(r => r.Label.Trim()));

                // «Развернуть/свернуть все ветви» – видна и у отчёта в половине окна.
                Assert.Contains(Headers<System.Windows.Controls.Primitives.ToggleButton>(area),
                    t => t.IsVisible && Equals(t.ToolTip, Lang.T("Развернуть/свернуть все ветви")));

                // Строка из раскрытой ветви – на лист; пересчёт находит её и в свёрнутом отчёте.
                var stul = shown.Rows.Single(r => r.Label.Trim() == "Стул");
                Assert.Equal("5", Num(editor.AddLink(FormElement.CellKind, stul, ClosingQty(shown))!.Text));
                Assert.True(editor.Save());
                var reopened = Editor(FormStore.Find("Справка")!);
                Assert.Equal("5", Num(reopened.Elements.Single().Text));
                Assert.False(reopened.Elements.Single().HasProblem);
            }
            finally
            {
                win.Close();
            }
        });
}
