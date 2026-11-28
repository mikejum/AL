using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using AL.Data;
using AL.Services;
using AL.ViewModels;
using AL.Views;
using Xunit;

namespace AL.Tests;

[Collection("Настройки программы")]
public sealed class OperationDetailResizeTests
{
    [Theory]
    [InlineData(false, false, false)]
    [InlineData(false, true, false)]
    [InlineData(true, false, false)]
    [InlineData(true, true, false)]
    [InlineData(false, false, true)]
    [InlineData(false, true, true)]
    [InlineData(true, false, true)]
    [InlineData(true, true, true)]
    public void Последние_столбцы_детализации_растягиваются_и_сужаются(bool before, bool form, bool correction)
        => UiThread.Run(() =>
        {
            using var db = new TestBase();
            var settings = UserSettings.Current;
            var widths = settings.ColumnWidthsByReport.ToDictionary(p => p.Key, p => new Dictionary<string, double>(p.Value));
            var forms = new Dictionary<string, bool>(settings.FormModeByReport);
            var modes = new Dictionary<string, int>(settings.ViewModeByReport);
            MainHost.SeedObject(db);
            var operation = db.Repo.MainOperationAfter(0)!.Value;
            if (correction)
            {
                var marker = db.Repo.LastBlockId();
                var data = db.Repo.GetOperationCorrection(operation);
                db.Repo.CorrectOperation(operation, "Исправлено",
                    data.OperationValues.Select(v => new PhaseValueData(v.Key, v.Value)).ToArray(),
                    data.Phases.Select(p => new PhaseCorrection(p.PhaseId,
                        p.Values.Select(v => new PhaseValueData(v.Key, v.Value)).ToArray())).ToArray(),
                    null, Array.Empty<PhaseValueData>(), initiatorSubjectId: db.Me);
                operation = db.Repo.MainOperationAfter(marker)!.Value;
            }
            var detail = new CorrectionDetailViewModel(db.Repo,
                new MainHost.StateStub { CurrentSubjectId = db.Me },
                new MainHost.DialogStub(), new MainHost.ShellStub(), operation);
            Assert.True(detail.Load());
            detail.ActiveTabIndex = before ? 0 : 1;
            var vm = detail.Breakdown!;
            vm.ActiveSide = before ? vm.Expense : vm.Income;
            vm.ActiveSide.Objects.IsIconMode = false;
            vm.ActiveSide.Objects.IsFormMode = form;
            var view = new CorrectionDetailView { DataContext = detail };
            var window = new Window { Content = view, Width = 1100, Height = 850,
                Left = -10000, Top = -10000, ShowActivated = false, ShowInTaskbar = false };
            try
            {
                window.Show();
                Pump();
                for (var visit = 0; visit < 2; visit++)
                {
                    vm.ActiveSide!.Objects.IsFormMode = form;
                    vm.ActiveSide.Objects.IsIconMode = false;
                    Pump();
                    var grids = UiThread.Find<DataGrid>(view).Where(g => g.IsVisible).ToArray();
                    Assert.True(grids.Length >= 2);
                    foreach (var grid in grids) Resize(grid);
                    window.Content = null;
                    Pump();
                    window.Content = view;
                    Pump();
                    vm.ActiveSide = before ? vm.Income : vm.Expense;
                    Pump();
                    vm.ActiveSide = before ? vm.Expense : vm.Income;
                    Pump();
                }
            }
            finally
            {
                window.Close();
                settings.ColumnWidthsByReport = widths;
                settings.FormModeByReport = forms;
                settings.ViewModeByReport = modes;
                settings.Save(); // Только профиль TestSettingsIsolation.
            }

            void Pump() { UiThread.DoEvents(); window.UpdateLayout(); UiThread.DoEvents(); }
            void Resize(DataGrid grid)
            {
                var last = grid.Columns.Where(c => c.Visibility == Visibility.Visible).MaxBy(c => c.DisplayIndex)!;
                var scroll = (ScrollViewer)grid.Template.FindName("DG_ScrollViewer", grid);
                if (grid.HasItems) Assert.True(scroll.CanContentScroll);
                scroll.ScrollToRightEnd();
                Pump();
                scroll.ScrollToRightEnd();
                Pump();
                var header = UiThread.Find<DataGridColumnHeader>(grid).Single(h => h.Column == last);
                var grip = (Thumb)header.Template.FindName("PART_RightHeaderGripper", header);
                Assert.True(grip.IsVisible);
                var hit = window.InputHitTest(grip.TranslatePoint(new Point(grip.ActualWidth / 2, grip.ActualHeight / 2), window));
                Assert.True(ReferenceEquals(hit, grip) || (hit is System.Windows.DependencyObject child && grip.IsAncestorOf(child)),
                    $"{grid.Name}/{last.Header}: край столбца недоступен мышью ({hit}); " +
                    $"grid={grid.ActualWidth}x{grid.ActualHeight}, grip={grip.TranslatePoint(new Point(), grid)}, width={last.Width}, " +
                    $"scroll={scroll.HorizontalOffset}/{scroll.ScrollableWidth}, viewport={scroll.ViewportWidth}, extent={scroll.ExtentWidth}");
                var original = last.ActualWidth;
                Drag(100);
                Assert.True(Math.Abs(last.ActualWidth - original - 100) < 1,
                    $"{grid.Name}/{last.Header}: {original} -> {last.ActualWidth}; width={last.Width}, resize={last.CanUserResize}/{grid.CanUserResizeColumns}");
                var grown = last.ActualWidth;
                Drag(-70);
                Assert.InRange(grown - last.ActualWidth, 69, 71);
                void Drag(double delta)
                {
                    grip.RaiseEvent(new DragStartedEventArgs(0, 0));
                    grip.RaiseEvent(new DragDeltaEventArgs(delta, 0));
                    grip.RaiseEvent(new DragCompletedEventArgs(delta, 0, false));
                    Pump();
                }
            }
        });
}
