using AL.Data;
using AL.ViewModels;
using Xunit;

namespace AL.Tests;

/// <summary>
/// ТЕСТ 508 (задание пользователя, 27.10.2026): «Соединить» новой кнопки «1. Объекты» – «Собрать в целое» либо «Сплавить/Смешать».
/// а) объектов меньше двух – отказ; б) есть штучный – по умолчанию «Собрать», иначе «Сплавить»; в) окно выполнения – кнопка-список,
/// смена операции перестраивает свойства итога («Фт», «Сч», название по умолчанию), взятое и название пользователя остаются;
/// г) запись идёт выбранной операцией.
/// </summary>
[Collection("Настройки программы")]
public sealed class JoinMenuTests : IDisposable
{
    private readonly TestBase _db = new();
    private static readonly IReadOnlyList<PhaseValueData> NoValues = Array.Empty<PhaseValueData>();

    public void Dispose() => _db.Dispose();

    private static ObjectChooserViewModel Chooser(MainHost host) => (ObjectChooserViewModel)((OperationsViewModel)host.Main.Nodes[0]).Objects;

    private void Add(string name, int? qty, double? mass)
    {
        var m = DateTime.Now.AddMinutes(-5);
        m = new DateTime(m.Year, m.Month, m.Day, m.Hour, m.Minute, 0);
        var reference = _db.Repo.InsertReturningId("Справочник объектов", new Dictionary<string, object?> { ["Название"] = name });
        _db.Repo.AddObjectsWithMerge(_db.Me, null, m, new[] { new ObjectAddData(reference, m, qty, mass, null) }, NoValues, NoValues);
    }

    private static IReadOnlyList<System.Data.DataRowView> Rows(MainHost host, params string[] names)
    {
        var list = (CurrentObjectsViewModel)Chooser(host).Active;
        list.Load();
        return list.View!.Cast<System.Data.DataRowView>()
            .Where(r => names.Contains(r["Название"]?.ToString()?.Trim())).ToList();
    }

    private static FieldEntry F(MergeOperationViewModel w, string name) => w.Fields.First(f => f.Name == name);

    [Fact]
    public void Ctrl_стрелки_переключают_сборку_и_сплавление_без_записи()
        => UiThread.Run(() =>
        {
            Add("Мука", null, 2);
            Add("Сахар", null, 3);
            using var host = new MainHost(_db);
            var editor = new MergeOperationViewModel(_db.Repo, new MainHost.StateStub(), host.Dialog,
                host.Shell, _db.LiveObjectIds().ToList(), true) { UnitInput = true, CanSwitchMode = true };
            Assert.True(editor.Load());
            var sources = editor.BeforeRows.ToArray();
            var scope = new System.Windows.Controls.UserControl { DataContext = editor };
            var window = new System.Windows.Window { Content = scope, Width = 400, Height = 300,
                Left = -20000, Top = -20000, ShowInTaskbar = false,
                WindowStartupLocation = System.Windows.WindowStartupLocation.Manual };
            window.Show();
            try
            {
                Assert.True(AL.Views.OperationChoiceKeys.TryRunIn(scope, System.Windows.Input.Key.Down, System.Windows.Input.ModifierKeys.Control));
                Assert.False(editor.IsMix);
                Assert.Equal("Собрать в целое", editor.CommitText);
                Assert.True(AL.Views.OperationChoiceKeys.TryRunIn(scope, System.Windows.Input.Key.Up, System.Windows.Input.ModifierKeys.Control));
                Assert.True(editor.IsMix);
                Assert.Equal(sources, editor.BeforeRows);
                Assert.Equal(2, _db.LiveObjectIds().Count);
            }
            finally { window.Close(); }
        });

    [Fact]
    public void Число_и_единица_сохраняются_при_смене_сборки_и_сплавления()
    {
        Add("Мука", null, 2);
        Add("Сахар", null, 3);
        using var host = new MainHost(_db);
        UiThread.Run(() =>
        {
            var editor = new MergeOperationViewModel(_db.Repo, new MainHost.StateStub(), host.Dialog, host.Shell, _db.LiveObjectIds().ToList(), true)
                { UnitInput = true, CanSwitchMode = true };
            Assert.True(editor.Load());
            var unit = F(editor, MergeOperationViewModel.FUnit).SelectedUnit;
            Assert.NotNull(unit);
            F(editor, MergeOperationViewModel.FNumber).Value = "1,5";
            Assert.True(editor.SwitchMode(false));
            Assert.Equal("1,5", F(editor, MergeOperationViewModel.FNumber).Value);
            Assert.Equal(unit!.Unit?.Id, F(editor, MergeOperationViewModel.FUnit).SelectedUnit?.Unit?.Id);
            Assert.Contains(F(editor, MergeOperationViewModel.FUnit).SelectedUnit!, F(editor, MergeOperationViewModel.FUnit).UnitItems!);
            F(editor, MergeOperationViewModel.FNumber).Value = "";
            Assert.True(editor.SwitchMode(true));
            Assert.Equal("", F(editor, MergeOperationViewModel.FNumber).Value);
            Assert.Equal(unit!.Unit?.Id, F(editor, MergeOperationViewModel.FUnit).SelectedUnit?.Unit?.Id);
            Assert.Contains(F(editor, MergeOperationViewModel.FUnit).SelectedUnit!, F(editor, MergeOperationViewModel.FUnit).UnitItems!);
        });
    }

    [Fact]
    public void а_б_в_г_Соединить()
    {
        Add("Стол", 1, null);
        Add("Стул", 1, null);
        Add("Мука", null, 2d);
        Add("Сахар", null, 1d);
        using var host = new MainHost(_db);
        UiThread.Run(() =>
        {
            var chooser = Chooser(host);
            host.Main.Navigate(chooser);
            var menu = chooser.ObjectMenu!;
            Assert.True(menu.Select(menu.Entries.First(e => e.Kind == ObjectMenuKind.Join)));
            Assert.Equal("3. Соединить", menu.Chosen.ListText);

            // а) один объект – отказ.
            Assert.False(menu.Run(null, Rows(host, "Стол"), blank: false));
            Assert.Contains(ObjectMenuViewModel.JoinTooFewMessage, host.Dialog.Messages);

            // б, в) штучные – «Собрать»; смена на «Сплавить» и обратно.
            MergeOperationViewModel? shown = null;
            host.Shell.Answer = content =>
            {
                shown = content as MergeOperationViewModel;
                return false;
            };
            menu.Run(null, Rows(host, "Стол", "Стул"), blank: false);
            Assert.NotNull(shown);
            Assert.True(shown!.CanSwitchMode);
            Assert.False(shown.IsMix);
            Assert.Equal("Собрать в целое", shown.CommitText);
            Assert.Equal(true, F(shown, "Сч").IconValue);
            var assembled = F(shown, "Название").Value;

            shown.ActiveTab = 0;
            var sourceRows = shown.BeforeRows.ToArray();
            var fieldUpdates = 0;
            shown.Fields.CollectionChanged += (_, _) => { fieldUpdates++; Assert.NotEmpty(shown.Fields); };
            Assert.True(shown.SwitchMode(true));
            Assert.Equal(1, fieldUpdates);
            Assert.Equal(0, shown.ActiveTab);
            Assert.Equal(sourceRows, shown.BeforeRows);
            Assert.True(shown.IsMix);
            Assert.Equal("Сплавить/Смешать", shown.CommitText);
            Assert.Equal(false, F(shown, "Сч").IconValue);
            Assert.NotEqual(assembled, F(shown, "Название").Value);   // «… расплавленный»

            F(shown, "Название").Value = "Мебель";
            F(shown, "Масса").Value = "7";
            Assert.True(shown.SwitchMode(false));
            Assert.Equal(2, fieldUpdates);
            Assert.Equal(0, shown.ActiveTab);
            Assert.Equal(sourceRows, shown.BeforeRows);
            Assert.Equal("Мебель", F(shown, "Название").Value);       // вписанное пользователем остаётся
            Assert.Equal("7", F(shown, "Масса").Value);
            Assert.True(shown.SwitchMode(true));
            Assert.Equal("7", F(shown, "Масса").Value);
            F(shown, "Масса").Value = "";
            Assert.True(shown.SwitchMode(false));
            Assert.Equal("", F(shown, "Масса").Value);
            Assert.Equal(true, F(shown, "Сч").IconValue);

            // б) весовые – «Сплавить».
            shown = null;
            menu.Run(null, Rows(host, "Мука", "Сахар"), blank: false);
            Assert.NotNull(shown);
            Assert.True(shown!.IsMix);

            // г) запись выбранной операцией: мука и сахар, переключённые на «Собрать», – сборка.
            host.Shell.Answer = content =>
            {
                if (content is not MergeOperationViewModel w)
                {
                    return false;
                }

                Assert.True(w.SwitchMode(false));
                F(w, "Название").Value = "Набор для пирога";
                return w.TryCommit();
            };
            Assert.True(menu.Run(null, Rows(host, "Мука", "Сахар"), blank: false), string.Join(" | ", host.Dialog.Messages));
            var live = _db.Repo.GetObjectsInfo(_db.LiveObjectIds());
            var made = Assert.Single(live, i => i.Name.Trim() == "Набор для пирога");
            Assert.True(made.Composite);
            Assert.DoesNotContain(live, i => i.Name.Trim() == "Мука");
        });
    }
}
