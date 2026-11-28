using AL.Data;
using AL.ViewModels;
using Xunit;

namespace AL.Tests;

/// <summary>
/// ТЕСТ 509 (задание пользователя, 27.10.2026): «Разделить» новой кнопки «1. Объекты» – один объект:
/// 1) штучный больше 1 – «Разделить по количеству»; 2) составной – «Разобрать/Вынуть» (по умолчанию), «Разложить», «Разрезать»;
/// 3) элементарный сложный – «Разложить» (по умолчанию), «Разрезать»; 4) прочие – «Разрезать». Кнопка-список окна частей (веществ):
/// «Разобрать» ↔ «Разложить» сменяют окно, «Разрезать» притушает его, нажатие – окно разрезания.
/// </summary>
[Collection("Настройки программы")]
public sealed class DivideMenuTests : IDisposable
{
    private sealed class PickerWindow : IDisposable
    {
        public System.Windows.Window Window { get; } = new()
        {
            Width = 1100, Height = 800, ShowActivated = false, Left = -10000, Top = -10000,
            WindowStartupLocation = System.Windows.WindowStartupLocation.Manual
        };
        public void Dispose() => Window.Close();
    }
    private readonly TestBase _db = new();
    private static readonly IReadOnlyList<PhaseValueData> NoValues = Array.Empty<PhaseValueData>();

    public void Dispose() => _db.Dispose();

    private static ObjectChooserViewModel Chooser(MainHost host) => (ObjectChooserViewModel)((OperationsViewModel)host.Main.Nodes[0]).Objects;

    private void Add(string name, int? qty, double? mass)
    {
        var m = DateTime.Now.AddMinutes(-10);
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

    /// <summary>Соединить двумя объектами (новая кнопка) под названием <paramref name="result"/>.</summary>
    private static void Join(MainHost host, ObjectMenuViewModel menu, bool mix, string result, params string[] names)
    {
        Assert.True(menu.Select(menu.Entries.First(e => e.Kind == ObjectMenuKind.Join)));
        host.Shell.Answer = content =>
        {
            if (content is not MergeOperationViewModel w)
            {
                return false;
            }

            Assert.True(w.SwitchMode(mix));
            w.Fields.First(f => f.Name == "Название").Value = result;
            return w.TryCommit();
        };
        Assert.True(menu.Run(null, Rows(host, names), blank: false), string.Join(" | ", host.Dialog.Messages));
    }

    [Fact]
    public void Разделить_по_видам_объекта_и_кнопка_список()
    {
        Add("Стол", 1, null);
        Add("Стул", 1, null);
        Add("Мука", null, 2d);
        Add("Сахар", null, 1d);
        Add("Гвоздь", 5, null);
        Add("Брус", null, 3d);
        using var host = new MainHost(_db);
        UiThread.Run(() =>
        {
            var chooser = Chooser(host);
            host.Main.Navigate(chooser);
            var menu = chooser.ObjectMenu!;
            Join(host, menu, mix: false, "Гарнитур", "Стол", "Стул");
            Join(host, menu, mix: true, "Тесто", "Мука", "Сахар");
            Assert.True(menu.Select(menu.Entries.First(e => e.Kind == ObjectMenuKind.Divide)));

            var shown = new List<object>();
            host.Shell.Answer = content =>
            {
                shown.Add(content);
                return false;
            };

            // Не один объект – отказ.
            Assert.False(menu.Run(null, Rows(host, "Гвоздь", "Брус"), blank: false));
            Assert.Contains(ObjectMenuViewModel.DivideOneMessage, host.Dialog.Messages);

            // 1) штучный 5 шт. – «Разделить по количеству»: сразу окно разрезания по количеству.
            menu.Run(null, Rows(host, "Гвоздь"), blank: false);
            Assert.IsType<SplitOperationViewModel>(Assert.Single(shown));

            // 4) весовой простой – «Разрезать».
            shown.Clear();
            menu.Run(null, Rows(host, "Брус"), blank: false);
            Assert.IsType<SplitOperationViewModel>(Assert.Single(shown));

            // 2) составной: «Разобрать» → список «Разложить» (окно сменилось) → «Разрезать» (притушено, кнопка) → окно разрезания.
            shown.Clear();
            host.Shell.Answer = content =>
            {
                shown.Add(content);
                switch (content)
                {
                    case DisassemblePartsViewModel parts when shown.Count == 1:
                        Assert.Equal(DivideKind.Disassemble, parts.Switch!.Chosen);
                        Assert.Equal(new[] { DivideKind.Disassemble, DivideKind.Decompose, DivideKind.Cut }, parts.Switch.Choices);
                        Assert.False(parts.Switch.IsDimmed);
                        Assert.Equal("Разобрать/Вынуть", parts.Switch.ButtonText);   // кнопка – название операции
                        parts.ChooseDivide(DivideKind.Decompose);
                        return false;
                    case DecomposeSelectViewModel select when shown.Count == 2:
                        Assert.Equal(DivideKind.Decompose, select.Switch!.Own);
                        select.ChooseDivide(DivideKind.Cut);
                        Assert.True(select.Switch.IsDimmed);
                        Assert.Equal("Разрезать на части", select.Switch.ButtonText);
                        select.PickCommand.Execute(null);
                        return false;
                    default:
                        return false;
                }
            };
            menu.Run(null, Rows(host, "Гарнитур"), blank: false);
            Assert.Collection(shown,
                c => Assert.IsType<DisassemblePartsViewModel>(c),
                c => Assert.IsType<DecomposeSelectViewModel>(c),
                c => Assert.IsType<SplitOperationViewModel>(c),
                // Из выполнения разрезания – в выбор веществ; прежний вариант «Разобрать» в историю окон не входит.
                c => Assert.False(Assert.IsType<DecomposeSelectViewModel>(c).Switch!.IsDimmed));

            // Возврат через другой пункт сохраняет сам выбор и его модель.
            DisassemblePartsViewModel? savedParts = null;
            DecomposeSelectViewModel? savedSubstances = null;
            AL.Views.DivideSelectionView? selectionForm = null;
            object? heading = null, pickButton = null;
            using var pickerWindow = new PickerWindow();
            var turn = 0;
            host.Shell.Answer = content =>
            {
                switch (turn++)
                {
                    case 0:
                        savedParts = Assert.IsType<DisassemblePartsViewModel>(content);
                        selectionForm = new AL.Views.DivideSelectionView(content);
                        pickerWindow.Window.Content = selectionForm;
                        pickerWindow.Window.Show();
                        UiThread.DoEvents();
                        heading = selectionForm.FindName("Heading");
                        pickButton = selectionForm.FindName("Pick");
                        savedParts.ChooseDivide(DivideKind.Decompose);
                        break;
                    case 1:
                        savedSubstances = Assert.IsType<DecomposeSelectViewModel>(content);
                        selectionForm!.Show(content);
                        UiThread.DoEvents();
                        Assert.Same(heading, selectionForm.FindName("Heading"));
                        Assert.Same(pickButton, selectionForm.FindName("Pick"));
                        Assert.Single(UiThread.Find<AL.Views.DecomposeSelectView>(pickerWindow.Window).Where(v => v.IsVisible));
                        savedSubstances.Chosen.Add(savedSubstances.Parts[0]);
                        savedSubstances.ChooseDivide(DivideKind.Disassemble);
                        break;
                    case 2:
                        Assert.Same(savedParts, content);
                        selectionForm!.Show(content);
                        UiThread.DoEvents();
                        Assert.Single(UiThread.Find<AL.Views.ComplectView>(pickerWindow.Window).Where(v => v.IsVisible));
                        savedParts!.ChooseDivide(DivideKind.Decompose);
                        break;
                    case 3:
                        Assert.Same(savedSubstances, content);
                        Assert.Single(savedSubstances!.Chosen);
                        break;
                    default: throw new InvalidOperationException("Лишний переход");
                }
                return false;
            };
            Assert.False(menu.Run(null, Rows(host, "Гарнитур"), blank: false));
            Assert.Equal(4, turn);
            pickerWindow.Window.Close();

            // 3) элементарный сложный – «Разложить» по умолчанию, выбор из двух.
            shown.Clear();
            host.Shell.Answer = content =>
            {
                shown.Add(content);
                return false;
            };
            menu.Run(null, Rows(host, "Тесто"), blank: false);
            var decompose = Assert.IsType<DecomposeSelectViewModel>(Assert.Single(shown));
            Assert.Equal(new[] { DivideKind.Decompose, DivideKind.Cut }, decompose.Switch!.Choices);
            Assert.Equal("Разложить на вещества", decompose.Switch.ButtonText);
        });
    }
}
