using System.Windows;
using System.Windows.Controls;
using Xunit;

namespace AL.Tests;

/// <summary>
/// ТЕСТ 236 (ошибка пользователя, 12.10.2026): «Остатки и обороты» – выбранный денежный эталон сбрасывался, если уйти в другое
/// окно и вернуться. Причина: при каждом входе окно перечитывало список эталонов, а выпадающий список, связанный с эталоном в
/// обе стороны, при смене списка писал в эталон пустоту. Ожидается: после ухода и возвращения эталон прежний – и в модели, и в
/// списке на экране.
/// </summary>
[Collection("Настройки программы")]
public sealed class ReportStandardKeptTests : IDisposable
{
    private readonly TestBase _db = new();

    public void Dispose() => _db.Dispose();

    /// <summary>
    /// Путь пользователя: «3. Остатки и обороты» → «Настроить» → эталон → «Посмотреть цену» (уход в «Коэффициенты») → меню
    /// «3. Остатки и обороты» (список отчётов) → «Настроить». Прежде список при входе сам выделял первый отчёт, и «Настроить»
    /// загружала настройки другого отчёта. По решению пользователя от 21.11.2026 уход в меню теперь сбрасывает
    /// несохранённые правки; простое переподключение разметки по-прежнему сохраняет выбранный эталон.
    /// </summary>
    [Fact]
    public void Несохранённый_эталон_сбрасывается_при_выходе_в_меню()
    {
        MainHost.SeedObject(_db);
        _db.Repo.InsertReturningId("Справочник объектов", new Dictionary<string, object?> { ["Название"] = "Доллары США" });
        _db.Repo.SetObjectCurrency("Доллары США", "Доллары");
        var was = AL.Services.UserSettings.Current.SavedReports.ToList();
        using var host = new MainHost(_db);
        host.Dialog.Answer = false; // проверяем именно отказ от сохранения при уходе
        UiThread.Run(() =>
        {
            var main = host.Main;
            var saved = main.Reports.SavedReports;
            var setup = main.Reports.Setup;
            var settings = (AL.ViewModels.SettingsViewModel)main.Nodes[2];
            try
            {
                AL.Services.UserSettings.Current.SavedReports.RemoveAll(r => r.Name == "Склад");
                AL.Services.UserSettings.Current.SavedReports.Add(new AL.Services.SavedReport { Name = "Склад", UseQuantity = true });

                // а) Без выделенного отчёта: «Настроить» – без привязки, настройки прежние.
                main.Navigate(saved);
                saved.Reload();
                Assert.Null(saved.Selected);   // при входе ничего не выделено (прежде – первый отчёт)
                saved.Configure(unbound: false);
                var originalStandard = setup.ReportStandard;
                setup.ReportStandard = "Доллары США";
                main.Navigate(settings.PriceObjects);
                Assert.Equal(originalStandard, setup.ReportStandard);
                main.Navigate(saved);
                saved.Reload();
                saved.Configure(unbound: false);
                Assert.Equal(originalStandard, setup.ReportStandard);

                // б) Привязка к отчёту: при уходе и повторном открытии видна сохранённая версия.
                saved.Selected = saved.Reports.First(r => r.Name == "Склад");
                saved.Configure(unbound: false);
                Assert.Equal(string.Empty, setup.ReportStandard ?? string.Empty);   // загружены настройки «Склада»
                setup.ReportStandard = "Доллары США";
                setup.ReportName = "Несохранённое название";
                main.Navigate(settings.PriceObjects);
                Assert.Equal(string.Empty, setup.ReportStandard ?? string.Empty);
                Assert.Equal("Склад", setup.ReportName);
                main.Navigate(saved);
                saved.Reload();
                Assert.Equal("Склад", saved.Selected?.Name);   // выделение пользователя помнится
                saved.Configure(unbound: false);
                Assert.Equal(string.Empty, setup.ReportStandard ?? string.Empty);
                Assert.Equal("Склад", setup.ReportName);
            }
            finally
            {
                setup.ReportStandard = string.Empty;
                AL.Services.UserSettings.Current.SavedReports.Clear();
                AL.Services.UserSettings.Current.SavedReports.AddRange(was);
            }
        });
    }

    [Fact]
    public void Эталон_сохраняется_при_уходе_и_возвращении()
    {
        MainHost.SeedObject(_db);
        _db.Repo.InsertReturningId("Справочник объектов", new Dictionary<string, object?> { ["Название"] = "Доллары США" });
        _db.Repo.SetObjectCurrency("Доллары США", "Доллары");
        using var host = new MainHost(_db);
        UiThread.Run(() =>
        {
            var setup = host.Main.Reports.Setup;
            var view = new AL.Views.BalanceReportSetupView { DataContext = setup };
            var holder = new ContentControl { Content = view };
            var win = new Window
            {
                Width = 1400, Height = 900, Left = -3000, Top = 0, ShowInTaskbar = false,
                WindowStyle = WindowStyle.None, Content = holder
            };
            win.Show();
            try
            {
                void Pump() { for (var i = 0; i < 8; i++) { UiThread.DoEvents(); win.UpdateLayout(); } }

                Pump();
                setup.ReportStandard = "Доллары США";
                Pump();
                Assert.Equal("Доллары США", setup.ReportStandard);

                // Ушли в другое окно и вернулись: разметка снимается с экрана и ставится снова (Unloaded/Loaded → OnOpened).
                for (var k = 0; k < 2; k++)
                {
                    holder.Content = null;
                    Pump();
                    holder.Content = view;
                    Pump();
                    Assert.Equal("Доллары США", setup.ReportStandard);
                }

                var box = UiThread.Find<ComboBox>(view).Single(c => ReferenceEquals(c.ItemsSource, setup.Standards));
                Assert.Equal("Доллары США", box.SelectedValue as string);
            }
            finally
            {
                setup.ReportStandard = string.Empty;
                win.Close();
            }
        });
    }
}
