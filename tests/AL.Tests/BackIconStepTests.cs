using AL.Services;
using AL.ViewModels;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace AL.Tests;

/// <summary>
/// ТЕСТ 351. ЗНАЧОК «ВЕРНУТЬСЯ В ПРЕДЫДУЩЕЕ ОКНО» – КАК КНОПКА «НАЗАД» ОКНА (ошибка пользователя, 18.10.2026): с окон «Остатков и
/// оборотов», «Трассировки», «Форм» значок не переносил или переносил не туда – закрывал встроенное окно целиком («Трассировка» с
/// четвёртого окна – сразу в список отчётов, форма – без вопроса о сохранении), а у настройки «Остатков и оборотов» брал прежнюю
/// страницу из истории меню, минуя её окна (MainViewModel.GoBack, IBackStep).
/// </summary>
public sealed class BackIconStepTests : IDisposable
{
    private readonly TestBase _db = new();

    public void Dispose() => _db.Dispose();

    [Fact]
    public void а_Остатки_и_обороты_окно_за_окном()
    {
        MainHost.SeedObject(_db);
        using var host = new MainHost(_db);
        UiThread.Run(() =>
        {
            var main = host.Main;
            var reports = host.Services.GetRequiredService<ReportsViewModel>();
            main.Navigate(reports.SavedReports);
            main.Navigate(reports.Setup);
            reports.Setup.Page = 2;

            Assert.True(main.CanGoBack);
            main.GoBack();
            Assert.Equal(1, reports.Setup.Page);           // окно 3 → окно 2
            Assert.Same(reports.Setup, main.SelectedContent);

            main.GoBack();
            Assert.Same(reports.SavedReports, main.SelectedContent);   // окно 2 → «Отчёты пользователя»
        });
    }

    [Fact]
    public void б_Трассировка_окно_за_окном()
        => UiThread.Run(() =>
        {
            using var host = new MainHost(_db);
            var setup = new TraceSetupViewModel(_db.Repo, new MainHost.StateStub(), new MainHost.DialogStub(), host.Shell, 0, string.Empty);
            setup.Page = 2;
            host.Shell.Overlay = setup;

            host.Main.GoBack();
            Assert.Equal(1, setup.Page);
            Assert.Same(setup, host.Shell.Overlay);
            host.Main.GoBack();
            Assert.Equal(0, setup.Page);
            host.Main.GoBack();
            Assert.Null(host.Shell.Overlay);               // с первого окна – закрыть настройку
        });

    [Fact]
    public void в_Форма_с_вопросом_о_сохранении()
        => UiThread.Run(() =>
        {
            using var host = new MainHost(_db);
            var editor = new FormEditorViewModel(host.Dialog, host.Shell, new SavedForm { Name = "Справка" });
            editor.AddText();
            host.Dialog.Answer = false;
            host.Shell.Overlay = editor;

            host.Main.GoBack();
            Assert.Contains("Сохранить изменения формы?", host.Dialog.Questions);
            Assert.Null(host.Shell.Overlay);
        });
}
