using AL.Data;
using AL.ViewModels;
using Xunit;
using Xunit.Abstractions;

namespace AL.Tests;

/// <summary>
/// ТЕСТ 222 (просьбы пользователя, 11.10.2026, вторые):
/// а) отбор «Фт» – пункты «Кроме …» в порядке пользователя, последний – «Кроме денежных, абстрактных и субъектных»;
/// б) «Себестоимость» людей не принимает: отбор «Кроме субъектных», правое меню человека пункта не предлагает;
/// в) отчётная иерархия, «Потребители» – без ветви «Чужие» (у прочих разделов она есть);
/// г) «Остатки и обороты» – значок цены эталона доступен, только когда эталон выбран.
/// д) (тест 224) «Значение» формы «Коэффициентов» – во всю ширину, растянутое мышью держится.
/// </summary>
[Collection("Настройки программы")]
public sealed class UserRequests1011bTests : IDisposable
{
    private readonly TestBase _db = new();
    private readonly ITestOutputHelper _out;

    public UserRequests1011bTests(ITestOutputHelper output) => _out = output;

    public void Dispose() => _db.Dispose();

    [Fact]
    public void а_Порядок_пунктов_Кроме()
    {
        Assert.Equal(new[]
        {
            "Кроме денежных", "Кроме абстрактных", "Кроме субъектных", "Кроме субъектных и денежных",
            "Кроме субъектных и абстрактных", "Кроме абстрактных и денежных", "Кроме денежных, абстрактных и субъектных"
        }, CurrentObjectsViewModel.ExceptChoices().Select(c => c.Text).ToArray());
    }

    [Fact]
    public void в_Потребители_без_чужих()
        => UiThread.Run(() =>
        {
            var setup = new BalanceReportSetupViewModel(_db.Repo, new MainHost.StateStub { CurrentSubjectId = _db.Me },
                new MainHost.DialogStub(), new MainHost.ShellStub());
            setup.Page = 2;
            var relations = setup.ShownTrees.Single(t => t.Header == "Отношения").Combined!;
            var sections = relations.TreeRoots[0].Children;
            _out.WriteLine(string.Join(" | ", sections.Select(s => s.Name + ": " + string.Join(", ", s.Children.Select(c => c.Name)))));
            var consumers = sections.Single(s => s.NavCaption == "Потребители (расход)");
            var counterparties = setup.ShownTrees.Single(t => t.Header == "Свойства").Combined!
                .TreeRoots[0].Children[0].Children.Single(c => c.NavCaption == "Контрагенты");
            // Группы теперь находятся в словаре «Типаж», а не отдельными ветвями.
            relations.Select(consumers.Children.Single(c => c.Name == SubjectSide.KindTitle));
            Assert.DoesNotContain(SubjectSide.Titles[SubjectSide.OtherTab], relations.Active.NodeValues);
            Assert.Contains(SubjectSide.Titles[SubjectSide.OwnTab], relations.Active.NodeValues);
            var properties = setup.ShownTrees.Single(t => t.Header == "Свойства").Combined!;
            properties.Select(counterparties.Children.Single(c => c.Name == SubjectSide.KindTitle));
            Assert.Contains(SubjectSide.Titles[SubjectSide.OtherTab], properties.Active.NodeValues);
        });

    [Fact]
    public void г_Цена_эталона_по_выбору()
        => UiThread.Run(() =>
        {
            var setup = new BalanceReportSetupViewModel(_db.Repo, new MainHost.StateStub { CurrentSubjectId = _db.Me },
                new MainHost.DialogStub(), new MainHost.ShellStub());
            setup.ReportStandard = string.Empty;
            Assert.False(setup.HasReportStandard);
            setup.ReportStandard = "Евро";
            Assert.True(setup.HasReportStandard);
        });

    /// <summary>
    /// д) ТЕСТ 224 (ошибка пользователя, 11.10.2026): «Значение» формы «Коэффициентов» – по умолчанию вся ширина таблицы (пиксельной
    /// шириной, которую ведёт окно), за окном – при смене размера; растянутое пользователем держится, окно больше не вмешивается.
    /// </summary>
    [Fact]
    public void д_Значение_формы_во_всю_ширину_и_по_выбору_пользователя()
        => UiThread.Run(() =>
        {
            MainHost.SeedObject(_db);
            var vm = new ObjectsRefViewModel(Microsoft.Extensions.Options.Options.Create(_db.DbOptions), _db.Repo,
                new MainHost.DialogStub(), new MainHost.ShellStub()).CreatePriceView();
            vm.Load();
            vm.IsFormMode = true;
            var view = new AL.Views.ReferenceTableView { DataContext = vm };
            var window = new System.Windows.Window { Content = view, Width = 1200, Height = 800, ShowActivated = false,
                WindowStartupLocation = System.Windows.WindowStartupLocation.Manual, Left = -10000, Top = -10000 };
            window.Show();
            try
            {
                UiThread.DoEvents();
                var grid = (System.Windows.Controls.DataGrid)view.FindName("FormGrid");
                var value = grid.Columns[^1];
                double Free() => grid.ActualWidth - grid.Columns[0].ActualWidth - value.ActualWidth;
                Assert.Equal(System.Windows.Controls.DataGridLengthUnitType.Pixel, value.Width.UnitType);
                Assert.InRange(Free(), 0, 8);

                window.Width = 1600;
                UiThread.DoEvents();
                Assert.InRange(Free(), 0, 8);

                // Пользователь потянул край «Значения» – ширина его, смена размера окна её не трогает.
                var header = UiThread.Find<System.Windows.Controls.Primitives.DataGridColumnHeader>(grid).First(h => ReferenceEquals(h.Column, value));
                var gripper = UiThread.Find<System.Windows.Controls.Primitives.Thumb>(header).First(t => t.Name == "PART_RightHeaderGripper");
                value.Width = new System.Windows.Controls.DataGridLength(300);
                gripper.RaiseEvent(new System.Windows.Controls.Primitives.DragCompletedEventArgs(0, 0, false));
                window.Width = 1300;
                UiThread.DoEvents();
                Assert.Equal(300d, value.Width.Value, 1);
            }
            finally
            {
                window.Close();
            }
        });
}
