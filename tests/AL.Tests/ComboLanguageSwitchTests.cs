using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;
using AL.Services;
using AL.ViewModels;
using AL.Views;
using Xunit;

namespace AL.Tests;

[Collection("Настройки программы")]
public sealed class ComboLanguageSwitchTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Выбор_и_раскрытый_список_переводятся_в_обе_стороны(bool period)
        => UiThread.Run(() =>
        {
            using var db = new TestBase();
            var language = Lang.Code;
            var host = new Window { Width = 650, Height = 160, Left = -10000, Top = -10000,
                ShowActivated = false, ShowInTaskbar = false };
            try
            {
                Lang.Set("ru");
                ComboBox combo;
                FrameworkElement content;
                Func<object> selection;
                if (period)
                {
                    var model = new BalanceReportSetupViewModel(db.Repo,
                        new MainHost.StateStub { CurrentSubjectId = db.Me }, new MainHost.DialogStub(), new MainHost.ShellStub());
                    model.PeriodPreset = "Текущий месяц";
                    var view = new BalanceReportSetupView();
                    combo = Logical(view).OfType<ComboBox>().Single(c =>
                        BindingOperations.GetBinding(c, ItemsControl.ItemsSourceProperty)?.Path.Path == "PeriodPresets");
                    ((Panel)combo.Parent).Children.Remove(combo);
                    var parent = new Grid { DataContext = model };
                    parent.Children.Add(combo);
                    content = parent;
                    selection = () => model.PeriodPreset;
                }
                else
                {
                    var model = new CurrentObjectsViewModel(db.Repo,
                        new MainHost.StateStub { CurrentSubjectId = db.Me }, new MainHost.DialogStub(), new MainHost.ShellStub());
                    model.IconSize = CurrentObjectsViewModel.IconSizeSmall;
                    var view = new CurrentObjectsView();
                    content = (FrameworkElement)((DataTemplate)view.FindResource("PictureButtons")).LoadContent();
                    content.DataContext = model;
                    combo = Logical(content).OfType<ComboBox>().Single();
                    selection = () => model.IconSize;
                }

                host.Content = content;
                host.Show();
                Pump();
                var items = combo.Items.Cast<string>().ToArray();
                var selected = combo.SelectedItem;
                var chosen = selection();
                foreach (var code in new[] { "ru", "en", "ru", "en", "ru" })
                {
                    Lang.Set(code);
                    Pump();
                    Assert.Contains(Visual<TextBlock>(combo), t => t.Text == Lang.T((string)selected));
                    combo.IsDropDownOpen = true;
                    Pump();
                    for (var i = 0; i < items.Length; i++)
                    {
                        var item = Assert.IsType<ComboBoxItem>(combo.ItemContainerGenerator.ContainerFromIndex(i));
                        Assert.Contains(Visual<TextBlock>(item), t => t.Text == Lang.T(items[i]));
                    }
                    combo.IsDropDownOpen = false;
                    Pump();
                    Assert.Equal(items, combo.Items.Cast<string>());
                    Assert.Equal(selected, combo.SelectedItem);
                    Assert.Equal(chosen, selection());
                }
            }
            finally
            {
                host.Close();
                Lang.Set(language);
            }

            void Pump() { UiThread.DoEvents(); host.UpdateLayout(); UiThread.DoEvents(); }
        });

    private static IEnumerable<DependencyObject> Logical(DependencyObject root)
    {
        yield return root;
        foreach (var child in LogicalTreeHelper.GetChildren(root).OfType<DependencyObject>())
            foreach (var descendant in Logical(child)) yield return descendant;
    }

    private static IEnumerable<T> Visual<T>(DependencyObject root) where T : DependencyObject
    {
        if (root is T match) yield return match;
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
            foreach (var descendant in Visual<T>(VisualTreeHelper.GetChild(root, i))) yield return descendant;
    }
}
