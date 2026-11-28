using AL.Data;
using AL.ViewModels;
using AL.Views;
using Xunit;

namespace AL.Tests;

/// <summary>
/// ТЕСТ 208 (пожелания пользователя, 10.10.2026):
/// а) «Единицы измерения»: заголовок окна «Добавить/Изменить единицу измерения» – с измерителем («…: Масса»);
/// б) правое меню: «Передать»/«Получить» и «Дать в долг»/«Взять в долг» – порознь, как в списке кнопки; пункт ставит на
///    кнопке своё действие;
/// в) пункты меню «1. Объекты», «2. Операции», «4. Документы» (с 12.10.2026; см. ActionChooserTests «а»), отчёт «25. История» (с 11.10.2026 – после «18. Переместить»).
/// </summary>
[Collection("Настройки программы")]
public sealed class UserRequests1010Tests : IDisposable
{
    private readonly TestBase _db = new();

    public void Dispose() => _db.Dispose();

    [Fact]
    public void а_Заголовок_окна_единицы_с_измерителем()
    {
        Assert.Equal("Добавить единицу измерения: Масса", MeasureUnitsPanel.WithMeasure("Добавить единицу измерения", Measures.Mass));
        Assert.Equal("Изменить единицу измерения: Время", MeasureUnitsPanel.WithMeasure("Изменить единицу измерения", Measures.Time));
    }

    [Fact]
    public void б_Передать_и_получить_порознь_пункт_ставит_своё_действие()
    {
        MainHost.SeedObject(_db);
        using var host = new MainHost(_db);
        UiThread.Run(() =>
        {
            var chooser = ((OperationsViewModel)host.Main.Nodes[0]).Objects;
            Assert.Equal(new[] { "Принять", "Соединить", "Разделить", "Изменить", "Отправить" },
                chooser.Entries.Select(e => e.Text));
            var transfer = Assert.IsType<TransferObjectsViewModel>(chooser.Entries.Single(e => e.Text == "Отправить").Target);
            Assert.Equal("Выбрать для передачи", transfer.MergeActionText);
            Assert.Equal("Выбрать для получения", transfer.SecondActionText);
        });
    }

    [Fact]
    public void в_Отчёт_История()
    {
        MainHost.SeedObject(_db);
        using var host = new MainHost(_db);
        UiThread.Run(() =>
        {
            var chooser = ((OperationsViewModel)host.Main.Nodes[0]).Objects;
            Assert.Equal("Отправить", chooser.Entries.Last().Text);
            Assert.Contains(host.Main.Reports.Children, child => child is SavedReportsViewModel);
        });
    }
}
