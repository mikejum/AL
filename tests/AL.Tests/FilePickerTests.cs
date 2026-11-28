using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.IO;
using System.Reflection;
using AL.Services;
using AL.ViewModels;
using AL.Views;
using Microsoft.Win32;
using Xunit;

namespace AL.Tests;

[Collection("Настройки программы")]
public sealed class FilePickerTests
{
    [Fact]
    public void Импорт_начинается_в_папке_рабочей_базы_сразу_с_файлами_Access()
        => UiThread.Run(() =>
        {
            using var db = new TestBase();
            var vm = new SystemParametersViewModel(new MainHost.StateStub(), db.Repo,
                new MainHost.DialogStub(), _ => { });
            var create = typeof(SystemParametersView).GetMethod("CreateImportDatabaseDialog",
                BindingFlags.Static | BindingFlags.NonPublic)!;
            var dialog = Assert.IsType<OpenFileDialog>(create.Invoke(null, new object[] { vm }));

            // Папка проекта в тестовой сборке существует, но импорт должен предлагать
            // рабочую базу: это же правило работает у готовой версии без AL.sln.
            Assert.Equal(Path.GetDirectoryName(db.Repo.ResolvedDbPath), dialog.InitialDirectory);
            Assert.Contains(db.Repo.ResolvedDbPath, Directory.GetFiles(dialog.InitialDirectory, "*.accdb"));
            Assert.Equal("База Access (*.accdb)|*.accdb", dialog.Filter);
            Assert.True(dialog.CheckFileExists);
            Assert.Empty(dialog.FileName);
        });

    private sealed class ProbeDialog : CommonDialog
    {
        public IntPtr Owner { get; private set; }
        public Cursor? CursorAtOpen { get; private set; }
        public int Calls { get; private set; }
        public override void Reset() { }
        protected override bool RunDialog(IntPtr hwndOwner)
        {
            Owner = hwndOwner;
            CursorAtOpen = Mouse.OverrideCursor;
            Calls++;
            return false; // отмена без выбора файла и без изменения базы
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Диалог_получает_своё_окно_даже_если_активна_другая_копия_и_стоит_курсор_занятости(bool busy)
        => UiThread.Run(() =>
        {
            var source = new Button { Content = "Импортировать базу" };
            var owner = new Window { Content = source, Left = -10000, Top = -10000, Width = 400, Height = 200,
                ShowInTaskbar = false, ShowActivated = false };
            var other = new Window { Content = new Button { Content = "Другая копия" }, Left = -10000,
                Top = -10000, Width = 400, Height = 200, ShowInTaskbar = false };
            var application = Application.Current;
            var previousMain = application.MainWindow;
            IDisposable? scope = null;
            try
            {
                owner.Show();
                other.Show();
                application.MainWindow = other;
                other.Activate();
                UiThread.DoEvents();
                if (busy) scope = UiBusy.Scope();
                var dialog = new ProbeDialog();
                Assert.False(FilePicker.Show(dialog, source));
                Assert.Equal(1, dialog.Calls);
                Assert.Equal(new WindowInteropHelper(owner).Handle, dialog.Owner);
                Assert.Null(dialog.CursorAtOpen);
                if (busy) Assert.Same(Cursors.Wait, Mouse.OverrideCursor);
                Assert.True(owner.IsEnabled);
                Assert.True(other.IsEnabled);
            }
            finally
            {
                scope?.Dispose();
                application.MainWindow = previousMain;
                owner.Close();
                other.Close();
            }
        });
}
