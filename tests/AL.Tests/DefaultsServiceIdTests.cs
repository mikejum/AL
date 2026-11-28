using AL.ViewModels;
using Xunit;

namespace AL.Tests;

/// <summary>
/// ТЕСТ 131 (решение пользователя, 02.10.2026). «Умолчания», служебные операции: столбец «ID» – номер
/// операции с индексом случая (S14.1, S14.2…), без названия случая; ID не повторяются, номер в ID – номер
/// операции строки.
/// </summary>
public sealed class DefaultsServiceIdTests : IDisposable
{
    private readonly TestBase _db = new();

    public void Dispose() => _db.Dispose();

    private sealed class Dialog : AL.Services.IDialogService
    {
        public void ShowMessage(string message, string title = "AL") { }
        public void ShowError(string message, string title = "Ошибка") { }
        public bool Confirm(string message, string title = "Подтверждение") => true;
        public string? Prompt(string message, string title = "AL", string initial = "") => null;
    }

    [Fact]
    public void ID_номер_с_индексом_без_повторов()
    {
        var vm = new DefaultsViewModel(_db.Repo, new Dialog());
        Assert.True(vm.Load());
        // ID – у строки случая (комментарий); строки свойств случая (20.10.2026) несут тот же ID.
        var ids = vm.ServiceRows.Where(r => r.PropertyName == "Комментарий").Select(r => r.Explanation).ToList();
        Assert.NotEmpty(ids);
        Assert.All(ids, id => Assert.Matches(@"^S\d+\.\d+$", id));
        Assert.Equal(ids.Count, ids.Distinct().Count());
        Assert.All(vm.ServiceRows, r => Assert.StartsWith($"S{r.OperationNumber}.", r.Explanation));
        Assert.Contains("S14.2", ids);
    }

    /// <summary>
    /// ТЕСТ 414 (решения пользователя, 21.10.2026): заводское значение свойств служебного случая («Расходы», «Доходы») – текст
    /// «Комментария» этого случая, новому полю фазы или операции оно вписывается при заведении; «Очистить базу» служебные умолчания
    /// возвращает к заводским, умолчания удалённых полей исчезают.
    /// </summary>
    [Fact]
    public void Тест414_свойства_служебных_и_очистка()
    {
        var vm = new DefaultsViewModel(_db.Repo, new Dialog());
        Assert.True(vm.Load());
        var merge = vm.ServiceRows.Where(r => r.Key.StartsWith("S20|Авто-соединение", StringComparison.Ordinal)).ToList();
        var comment = merge.Single(r => r.PropertyName == "Комментарий").Value;
        Assert.NotEmpty(comment);
        Assert.Contains(merge, r => r.PropertyName != "Комментарий");
        Assert.All(merge, r => Assert.Equal(comment, r.Value));
        Assert.Equal(comment, AL.Services.OperationDefaults.ForServiceProperty(20, "Авто-соединение", "Расходы"));

        // Настройки – копией: очистка умолчаний не должна задеть следующие тесты.
        var saved = new Dictionary<string, string>(AL.Services.UserSettings.Current.OperationDefaults);
        try
        {
            // Своё значение очистка возвращает к заводскому.
            AL.Services.UserSettings.SetDefault(AL.Services.OperationDefaults.ServicePropertyKey(20, "Авто-соединение", "Расходы"), "[Своё]");
            Assert.Equal("[Своё]", AL.Services.OperationDefaults.ForServiceProperty(20, "Авто-соединение", "Расходы"));

            // Новое поле фазы расхода: случаям с расходом вписан их комментарий, случаю без расхода («Авто-возврат») – нет.
            DefaultsViewModel.FillServiceDefaultsForNewField("Город", expense: true);
            Assert.Equal(comment, AL.Services.OperationDefaults.ForServiceProperty(20, "Авто-соединение", "Город"));
            Assert.Equal(string.Empty, AL.Services.OperationDefaults.ForServiceProperty(21, "Авто-возврат", "Город"));

            AL.Services.UserSettings.ForgetDataBoundDefaults();
            Assert.Equal(comment, AL.Services.OperationDefaults.ForServiceProperty(20, "Авто-соединение", "Расходы"));
            Assert.Equal(string.Empty, AL.Services.OperationDefaults.ForServiceProperty(20, "Авто-соединение", "Город"));
        }
        finally
        {
            AL.Services.UserSettings.Current.OperationDefaults = saved;
            AL.Services.UserSettings.Current.Save();
        }
    }
}
