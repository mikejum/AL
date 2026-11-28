using System.Data;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using AL.Data;
using AL.Services;
using AL.ViewModels;
using AL.Views;
using Microsoft.Extensions.Options;
using Xunit;

namespace AL.Tests;

[Collection("Настройки программы")]
public sealed class CatalogArticleFilterTests
{
    private sealed class Dialog : IDialogService
    {
        public void ShowMessage(string message, string title = "AL") { }
        public void ShowError(string message, string title = "Ошибка") => throw new InvalidOperationException(message);
        public bool Confirm(string message, string title = "Подтверждение") => false;
        public string? Prompt(string message, string title = "AL", string initial = "") => null;
    }

    [Fact]
    public void Сб_после_Вщ_отбирает_статьи_совмещается_с_поиском_и_сбрасывается()
    {
        using var db = new TestBase();
        void Add(string name, int article) => db.Repo.InsertReturningId(ObjectTraits.Table,
            new Dictionary<string, object?> { ["Название"] = name, [ObjectArticle.Column] = article });
        Add("Молоток", ObjectArticle.Tools);
        Add("Заготовка", ObjectArticle.LabourSubjects);
        Add("Хлеб", ObjectArticle.ConsumptionSubjects);
        Add("Запас", ObjectArticle.Stocks);

        UiThread.Run(() =>
        {
            var vm = new ObjectsRefViewModel(Options.Create(db.DbOptions), db.Repo, new Dialog(), null!);
            vm.Load();
            string[] Names() => vm.View!.Cast<DataRowView>().Select(r => (string)r["Название"]).OrderBy(n => n).ToArray();
            var all = Names();
            var view = new ReferenceTableView { DataContext = vm, ShowEditButtons = true };
            var window = new Window { Content = view, Width = 1400, Height = 700, ShowActivated = false,
                WindowStartupLocation = WindowStartupLocation.Manual, Left = -10000, Top = -10000 };
            try
            {
                window.Show();
                UiThread.DoEvents();
                var filter = Assert.Single(UiThread.Find<ComboBox>(view), c => BindingOperations.GetBinding(c, ComboBox.SelectedValueProperty)?.Path.Path == "FilterArticle");
                Assert.True(filter.IsVisible);
                Assert.Same(vm.ArticleChoices, filter.ItemsSource);
                var border = Assert.IsType<Border>(filter.Parent);
                var strip = Assert.IsType<StackPanel>(border.Parent);
                var at = strip.Children.IndexOf(border);
                Assert.Equal("Сб:", Assert.IsType<TextBlock>(strip.Children[at - 1]).Text);
                var previous = Assert.Single(UiThread.Find<ComboBox>(strip.Children[at - 2]));
                Assert.Equal("FilterComplex", BindingOperations.GetBinding(previous, ComboBox.SelectedValueProperty)!.Path.Path);

                filter.SelectedValue = ObjectArticle.Tools;
                Assert.Equal(new[] { "Молоток" }, Names());
                vm.FilterArticle = ObjectArticle.LabourOrConsumptionSubjects;
                Assert.Equal(new[] { "Заготовка", "Хлеб" }, Names());
                vm.SearchText = "Хлеб";
                Assert.Equal(new[] { "Хлеб" }, Names());
                vm.FilterArticle = ObjectArticle.Stocks;
                Assert.Empty(Names());
                vm.ResetFiltersCommand.Execute(null);
                Assert.Null(vm.FilterArticle);
                Assert.Equal(all, Names());
            }
            finally { window.Close(); }
        });
    }
}
