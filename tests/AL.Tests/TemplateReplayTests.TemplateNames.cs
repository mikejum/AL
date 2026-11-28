using System.Windows;
using System.Windows.Controls;
using AL.Data;
using AL.ViewModels;
using AL.Views;
using Xunit;

namespace AL.Tests;

public sealed partial class TemplateReplayTests
{
    [Theory]
    [InlineData("", false, false)]
    [InlineData("", true, false)]
    [InlineData("Новый", false, false)]
    [InlineData("Новый", true, false)]
    [InlineData("Исходный", false, false)]
    [InlineData("Исходный", false, true)]
    [InlineData("Исходный", true, false)]
    [InlineData("Исходный", true, true)]
    [InlineData("Другой", true, false)]
    [InlineData("Другой", true, true)]
    public void Сохранение_при_повторе_определяется_введённым_именем(string name, bool change, bool overwrite)
        => UiThread.Run(() =>
        {
            var board = Add("Доска", 12);
            Template("Исходный", () => _db.Repo.DeleteObjectParts(
                new[] { new MergePartInput(board, false, 3, null, null) },
                Moment(3), Moment(3), null, NoValues, NoValues));
            var original = _db.Repo.FindTemplate("Исходный")!;
            _db.Repo.SaveTemplate("Другой", original.OperationId);
            var other = _db.Repo.FindTemplate("Другой")!;
            using var host = new MainHost(_db);
            TemplateSaving.Init(_db.Repo, host.Dialog);
            host.Dialog.Answer = overwrite;
            Assert.True(Repeat(host, "Исходный", content =>
            {
                var vm = Assert.IsAssignableFrom<DeleteOperationViewModel>(content);
                var view = new DeleteOperationView { DataContext = vm };
                var window = new Window { Content = view, Width = 1100, Height = 800,
                    Left = -10000, Top = -10000, ShowActivated = false, ShowInTaskbar = false };
                try
                {
                    window.Show();
                    UiThread.DoEvents();
                    var box = Assert.Single(UiThread.Find<TemplateSaveBox>(view));
                    Assert.Empty(box.TemplateName);
                    var combo = Assert.Single(UiThread.Find<ComboBox>(box));
                    if (name is "Исходный" or "Другой") combo.SelectedItem = name;
                    else combo.Text = name;
                    UiThread.DoEvents();
                    Assert.Equal(name, box.TemplateName);
                    if (change) Assert.Single(vm.BeforeRows).QtyField.Value = "4";
                    var closed = host.Shell.Closed;
                    ((Button)view.FindName("OkButton")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    return host.Shell.Closed == closed + 1;
                }
                finally { window.Close(); }
            }));
            var existing = name is "Исходный" or "Другой";
            Assert.Equal(existing ? new[] { "Перезаписать шаблон?" } : Array.Empty<string>(), host.Dialog.Questions);
            Assert.Empty(host.Dialog.Messages);
            Assert.Equal(change ? 5 : 6, Total("Доска"));
            Assert.Equal(name == "Новый" ? 3 : 2, _db.Repo.GetTemplates().Count);
            foreach (var prior in new[] { original, other })
            {
                var saved = _db.Repo.FindTemplate(prior.Name)!;
                Assert.Equal(prior.Id, saved.Id);
                if (name == prior.Name && overwrite) Assert.NotEqual(prior.OperationId, saved.OperationId);
                else Assert.Equal(prior, saved);
            }
            if (name == "Новый") Assert.NotEqual(original.OperationId, _db.Repo.FindTemplate(name)!.OperationId);
        });
}
