using System.Windows;
using System.Windows.Controls;
using AL.Services;
using AL.ViewModels;
using AL.Views;
using Xunit;

namespace AL.Tests;

/// <summary>
/// ТЕСТ 262 (решения пользователя, 14.10.2026; «5. Формы», этап 1 – лист и текст):
/// а) список форм: добавить (пустой лист сразу в списке и открывается), повтор названия – отказ, переименовать, удалить (с вопросом);
/// б) лист: «Добавить текст» – блок в правке, следующий ниже прежнего; сдвиг и растягивание не уводят блок за лист; оформление;
///    «Сохранить» пишет форму в настройки, лист открывается заново с теми же блоками;
/// в) «Назад» с несохранёнными правками – вопрос; «Нет» – правки отброшены, «Да» – сохранены;
/// г) разметка листа строится (ресурсы на месте), блоки встают на свои места на холсте.
/// ТЕСТ 266 (решения пользователя, 15.10.2026) – е) «Показать» – лист в просмотре (правки нет), «Настроить» – в правке; без выделенной
/// формы либо с Ctrl – новая форма без имени, название спрашивается при сохранении; «Сохранить в PDF» – у правого края панели значков.
/// </summary>
[Collection("Настройки программы")]
public sealed class FormsTests : IDisposable
{
    private readonly System.Collections.Generic.List<SavedForm> _before;

    public FormsTests()
    {
        // Настройки тестов – во временной копии (TestSettingsIsolation); список форм на время теста – свой.
        _before = UserSettings.Current.SavedForms;
        UserSettings.Current.SavedForms = new();
    }

    public void Dispose() => UserSettings.Current.SavedForms = _before;

    [Fact]
    public void а_Список_форм()
    {
        var dialog = new MainHost.DialogStub();
        var shell = new MainHost.ShellStub();
        var list = new FormsViewModel(dialog, shell);

        Assert.Equal("Бланк", list.CheckNewName("  Бланк "));
        list.StartNew("Бланк");
        Assert.Equal("Бланк", Assert.Single(list.Forms).Name);
        Assert.IsType<FormEditorViewModel>(Assert.Single(shell.Contents));   // новый лист сразу открыт

        Assert.Null(list.CheckNewName("бланк"));                             // повтор без учёта регистра
        Assert.Contains("Форма «Бланк» уже есть.", dialog.Messages);

        Assert.True(list.ApplyRename(list.Forms[0], "Справка"));
        Assert.Equal("Справка", FormStore.Find("справка")!.Name);

        dialog.Answer = false;
        list.Selected = list.Forms[0];
        list.DeleteCommand.Execute(null);
        Assert.Single(list.Forms);                                             // «Нет» – осталась
        dialog.Answer = true;
        list.DeleteCommand.Execute(null);
        Assert.Empty(list.Forms);
        Assert.Empty(UserSettings.Current.SavedForms);
    }

    [Fact]
    public void е_Тест266_Показать_и_Настроить()
    {
        var dialog = new MainHost.DialogStub();
        var shell = new MainHost.ShellStub();
        var list = new FormsViewModel(dialog, shell);
        var form = new SavedForm { Name = "Справка" };
        FormStore.Save(form);
        list.Reload();
        list.Selected = list.Forms[0];

        list.Show();
        var view = Assert.IsType<FormEditorViewModel>(shell.Contents.Last());
        Assert.True(view.IsViewMode);
        Assert.Equal("2. Форма (Справка)", view.HeaderText);
        view.EditCommand.Execute(null);                                        // «Настроить» в просмотре – правка того же листа
        Assert.True(view.IsEditMode);
        Assert.Equal("2. Настройка формы (Справка)", view.HeaderText);

        list.Configure();
        Assert.True(Assert.IsType<FormEditorViewModel>(shell.Contents.Last()).IsEditMode);

        // С Ctrl – новая форма без имени: название при сохранении (повтор – отказ и снова вопрос; «Назад» – не сохранено).
        list.Configure(unbound: true);
        var blank = Assert.IsType<FormEditorViewModel>(shell.Contents.Last());
        Assert.Equal("2. Настройка формы (без имени)", blank.HeaderText);
        // Тест 319 (16.10.2026): название – тем же окном, что «Добавить форму» (FormNameWindow); ответы – вместо окна.
        FormNameWindow.Answers = () => dialog.PromptAnswers.Count > 0 ? dialog.PromptAnswers.Dequeue() : null;
        try
        {
            blank.AddText();
            Assert.False(blank.Save());
            Assert.Single(FormStore.Forms);
            dialog.PromptAnswers.Enqueue("справка");
            dialog.PromptAnswers.Enqueue("Бланк");
            Assert.True(blank.Save());
            Assert.Contains(dialog.Messages, m => m.Contains("уже есть"));
            Assert.Single(FormStore.Find("Бланк")!.Elements);
            Assert.Equal("2. Настройка формы (Бланк)", blank.HeaderText);
        }
        finally
        {
            FormNameWindow.Answers = null;
        }

        // Без выделенной формы «Настроить» – тоже без имени.
        list.Selected = null;
        list.Configure();
        Assert.Equal("2. Настройка формы (без имени)", Assert.IsType<FormEditorViewModel>(shell.Contents.Last()).HeaderText);
    }

    [Fact]
    public void е2_Тест266_PDF_у_правого_края_просмотр_без_правки()
        => UiThread.Run(() =>
        {
            var form = new SavedForm { Name = "Справка" };
            form.Elements.Add(new FormElement { Text = "Заголовок", X = 50, Y = 50 });
            FormStore.Save(form);
            var editor = new FormEditorViewModel(new MainHost.DialogStub(), new MainHost.ShellStub(), form, viewOnly: true);
            var view = new FormEditorView { DataContext = editor };
            var win = new Window { Content = view, Width = 1400, Height = 900, ShowInTaskbar = false, WindowStyle = WindowStyle.None };
            win.Show();
            try
            {
                UiThread.DoEvents();
                var pdf = Find<Button>(view).Single(b => Equals(b.ToolTip, "Сохранить в PDF"));
                Assert.Equal(Dock.Right, DockPanel.GetDock(pdf));
                var add = (Button)view.FindName("AddTextButton");
                Assert.False(add.IsVisible);                                   // просмотр: значков правки нет
                Assert.True(pdf.IsVisible);
                var print = (Button)view.FindName("PrintButton");
                Assert.True(print.IsVisible);                                  // «Печать» – в просмотре (15.10.2026)
                var sheet = (FrameworkElement)view.FindName("Sheet");
                var page = (System.Windows.Media.DrawingVisual)FormEditorView.PageVisual(sheet, sheet.ActualWidth / 2, sheet.ActualHeight);
                Assert.Equal(sheet.ActualWidth / 2, page.ContentBounds.Width, 0);   // поле печати уже листа – лист уменьшен целиком

                editor.EditCommand.Execute(null);
                UiThread.DoEvents();
                Assert.True(add.IsVisible);
                Assert.False(print.IsVisible);
                var right = pdf.TranslatePoint(new Point(pdf.ActualWidth, 0), view).X;
                Assert.True(right > view.ActualWidth - 80, $"PDF у правого края: {right} из {view.ActualWidth}");
            }
            finally
            {
                win.Close();
            }
        });

    private static System.Collections.Generic.IEnumerable<T> Find<T>(DependencyObject root) where T : DependencyObject
    {
        for (var i = 0; i < System.Windows.Media.VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = System.Windows.Media.VisualTreeHelper.GetChild(root, i);
            if (child is T t)
            {
                yield return t;
            }

            foreach (var d in Find<T>(child))
            {
                yield return d;
            }
        }
    }

    [Fact]
    public void б_Лист_текст_и_сохранение()
    {
        var form = new SavedForm { Name = "Справка" };
        FormStore.Save(form);
        var editor = new FormEditorViewModel(new MainHost.DialogStub(), new MainHost.ShellStub(), form);

        var first = editor.AddText();
        Assert.True(first.IsEditing);
        Assert.Same(first, editor.Selected);
        first.Text = "Заголовок";
        first.FontSize = 24;
        first.Bold = true;
        editor.SetAlignCommand.Execute("Center");
        editor.SetColorCommand.Execute("#C71585");

        var second = editor.AddText();
        Assert.False(first.IsSelected || first.IsEditing);                   // выделение ушло ко второму
        Assert.True(second.Y > first.Y + first.Height - 1);
        Assert.Equal(24, second.FontSize);                                     // оформление – от предыдущего

        second.MoveTo(-50, 5000);                                              // за лист не уходит
        Assert.Equal(0, second.X);
        Assert.Equal(Math.Round(FormSheet.Height - second.Height), second.Y);
        second.MoveTo(100, 200);
        second.ResizeTo(5, 99999);
        Assert.Equal(FormElementViewModel.MinSize, second.Width);
        Assert.Equal(Math.Round(FormSheet.Height - 200), second.Height);

        Assert.True(editor.IsDirty);
        Assert.True(editor.Save());
        Assert.False(editor.IsDirty);

        var saved = FormStore.Find("Справка")!;
        Assert.Equal(2, saved.Elements.Count);
        var head = saved.Elements[0];
        Assert.Equal(("Заголовок", 24d, true, "Center", "#C71585"), (head.Text, head.FontSize, head.Bold, head.Align, head.Color));

        var reopened = new FormEditorViewModel(new MainHost.DialogStub(), new MainHost.ShellStub(), saved);
        Assert.Equal(2, reopened.Elements.Count);
        Assert.False(reopened.IsDirty);
        Assert.Equal((100d, 200d), (reopened.Elements[1].X, reopened.Elements[1].Y));

        reopened.Selected = reopened.Elements[0];
        reopened.DeleteCommand.Execute(null);
        Assert.Single(reopened.Elements);
        Assert.Same(reopened.Elements[0], reopened.Selected);
    }

    [Fact]
    public void в_Назад_с_несохранёнными_правками()
    {
        var form = new SavedForm { Name = "Справка" };
        FormStore.Save(form);
        var dialog = new MainHost.DialogStub { Answer = false };
        var editor = new FormEditorViewModel(dialog, new MainHost.ShellStub(), form);
        editor.AddText();
        editor.BackCommand.Execute(null);
        Assert.Equal("Сохранить изменения формы?", Assert.Single(dialog.Questions));
        Assert.Empty(FormStore.Find("Справка")!.Elements);                   // «Нет» – отброшено

        dialog.Answer = true;
        var again = new FormEditorViewModel(dialog, new MainHost.ShellStub(), FormStore.Find("Справка")!);
        again.AddText();
        again.BackCommand.Execute(null);
        Assert.Single(FormStore.Find("Справка")!.Elements);                  // «Да» – сохранено

        // Без правок – вопроса нет.
        var clean = new FormEditorViewModel(dialog, new MainHost.ShellStub(), FormStore.Find("Справка")!);
        clean.BackCommand.Execute(null);
        Assert.Equal(2, dialog.Questions.Count);
    }

    /// <summary>
    /// ТЕСТ 263 (этап 2, 14.10.2026): «Сохранить в PDF» – снимок листа, одна страница A4; кириллица, все шрифты списка, начертания,
    /// выравнивания и цвета выгружаются без отказа; из списка форм – сохранённая форма; несуществующая папка – сообщение.
    /// </summary>
    [Fact]
    public void д_Тест263_Выгрузка_в_PDF()
    {
        var form = new SavedForm { Name = "Справка" };
        FormStore.Save(form);
        var dialog = new MainHost.DialogStub();
        var editor = new FormEditorViewModel(dialog, new MainHost.ShellStub(), form);
        var aligns = new[] { "Left", "Center", "Right" };
        for (var i = 0; i < FormSheet.Fonts.Count; i++)
        {
            var block = editor.AddText();
            block.Text = "Справка № " + i + "\nвторая строка – длинная, чтобы перенестись внутри блока: съешь же ещё этих мягких французских булок";
            block.FontFamily = FormSheet.Fonts[i];
            block.Bold = i % 2 == 0;
            block.Italic = i % 3 == 0;
            block.Underline = i % 4 == 0;
            block.Align = aligns[i % 3];
            block.Color = FormSheet.Colors[i % FormSheet.Colors.Count].Code;
        }

        var dir = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "AL-forms-" + Guid.NewGuid().ToString("N"));
        System.IO.Directory.CreateDirectory(dir);
        try
        {
            var path = System.IO.Path.Combine(dir, "Справка.pdf");
            Assert.True(editor.ExportPdf(path));                                  // несохранённые правки – тоже
            Assert.Empty(dialog.Messages);
            Assert.StartsWith("%PDF", System.Text.Encoding.ASCII.GetString(System.IO.File.ReadAllBytes(path), 0, 4));
            using (var pdf = PdfSharp.Pdf.IO.PdfReader.Open(path, PdfSharp.Pdf.IO.PdfDocumentOpenMode.Import))
            {
                Assert.Equal(1, pdf.PageCount);
                Assert.Equal(595.3, pdf.Pages[0].Width.Point, 0);               // A4: 210 × 297 мм
                Assert.Equal(841.9, pdf.Pages[0].Height.Point, 0);
            }

            var list = new FormsViewModel(dialog, new MainHost.ShellStub());
            var fromList = System.IO.Path.Combine(dir, "из списка.pdf");
            Assert.True(list.ExportPdf(FormStore.Find("Справка")!, fromList));   // сохранённая форма (пустая) – страница есть
            Assert.True(System.IO.File.Exists(fromList));

            Assert.False(editor.ExportPdf(System.IO.Path.Combine(dir, "нет такой папки", "x.pdf")));
            Assert.Single(dialog.Messages);
        }
        finally
        {
            System.IO.Directory.Delete(dir, true);
        }
    }

    [Fact]
    public void г_Разметка_листа()
        => UiThread.Run(() =>
        {
            var form = new SavedForm { Name = "Справка" };
            form.Elements.Add(new FormElement { X = 50, Y = 70, Width = 200, Height = 30, Text = "Привет" });
            var editor = new FormEditorViewModel(new MainHost.DialogStub(), new MainHost.ShellStub(), form);
            var view = new FormEditorView { DataContext = editor };
            var win = new Window { Content = view, Width = 1200, Height = 900, ShowInTaskbar = false, WindowStyle = WindowStyle.None };
            win.Show();
            try
            {
                UiThread.DoEvents();
                win.UpdateLayout();
                var sheet = (ItemsControl)view.FindName("Sheet");
                Assert.Equal(FormSheet.Width, sheet.ActualWidth, 1);
                var container = (ContentPresenter)sheet.ItemContainerGenerator.ContainerFromIndex(0);
                Assert.Equal(50d, Canvas.GetLeft(container));
                Assert.Equal(70d, Canvas.GetTop(container));

                editor.AddText();
                UiThread.DoEvents();
                win.UpdateLayout();
                Assert.Equal(2, sheet.Items.Count);
            }
            finally
            {
                win.Close();
            }
        });
}
