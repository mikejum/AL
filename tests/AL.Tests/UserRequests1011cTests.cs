using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using AL.Data;
using AL.Services;
using Xunit;

namespace AL.Tests;

/// <summary>
/// ТЕСТ 227 (просьбы пользователя 11.10.2026, третьи): части разрезанных денег наследуют валюту и цену; картинка исходного
/// названия – итоговому без своей.
/// </summary>
[Collection("Настройки программы")]
public sealed class UserRequests1011cTests : IDisposable
{
    private readonly TestBase _db = new();
    private readonly DateTime _t0 = new(2026, 1, 1, 10, 0, 0);
    private int _step;

    public void Dispose() => _db.Dispose();

    private DateTime Moment() => _t0.AddMinutes(++_step);

    private static readonly IReadOnlyList<PhaseValueData> NoValues = Array.Empty<PhaseValueData>();

    private object? Scalar(string sql, params object[] args)
    {
        using var conn = new OleDbConnection(_db.ConnectionString);
        conn.Open();
        using var cmd = new OleDbCommand(sql, conn);
        foreach (var a in args)
        {
            cmd.Parameters.AddWithValue("?", a);
        }

        var v = cmd.ExecuteScalar();
        return v is DBNull ? null : v;
    }

    private int CatalogRef(string name)
        => _db.Repo.FindId("Справочник объектов", "Название", name) is { } id
            ? Convert.ToInt32(id)
            : _db.Repo.InsertReturningId("Справочник объектов", new Dictionary<string, object?> { ["Название"] = name });

    [Fact]
    public void а_Части_денег_наследуют_валюту_и_цену()
    {
        var m = Moment();
        _db.Repo.AddObjectsWithMerge(_db.Me, null, m, new[] { new ObjectAddData(CatalogRef("Доллары наличные"), m, null, null, 100m) },
            NoValues, NoValues);
        _db.Repo.SetObjectCurrency("Доллары наличные", "Доллары");
        _db.Repo.ArchivePrice("Доллары наличные", 90m, FactorValues.Empty, Moment());
        using (var conn = new OleDbConnection(_db.ConnectionString))
        {
            conn.Open();
            using var cmd = new OleDbCommand($"UPDATE [{PriceCatalog.OwnerTable}] SET [{PriceCatalog.Price}] = 90 WHERE [ID] = ?", conn);
            cmd.Parameters.AddWithValue("?", CatalogRef("Доллары наличные"));
            cmd.ExecuteNonQuery();
        }

        var source = _db.Repo.FindCurrentObjectByCatalog(_db.Me, CatalogRef("Доллары наличные"), allowNegative: false)!.Value;
        var s = Moment();
        _db.Repo.SplitObjectElementary(source,
            new[] { new SplitPartInput("Доллары в кошельке", null, null, 30m), new SplitPartInput("Доллары в сейфе", null, null, 70m) },
            s, s, null, NoValues, NoValues, NoValues);

        foreach (var part in new[] { "Доллары в кошельке", "Доллары в сейфе" })
        {
            Assert.Equal("Доллары", Scalar($"SELECT [{PriceCatalog.Currency}] FROM [{PriceCatalog.OwnerTable}] WHERE [ID] = ?", CatalogRef(part)));
            Assert.Equal(90m, Convert.ToDecimal(Scalar($"SELECT [{PriceCatalog.Price}] FROM [{PriceCatalog.OwnerTable}] WHERE [ID] = ?", CatalogRef(part))));
        }
    }

    /// <summary>
    /// Компактное меню действий окна «Объекты» содержит три группы и не использует прежний длинный список действий.
    /// </summary>
    [Fact]
    public void в_Меню_кнопки_выше_экрана_прокручивается()
    {
        MainHost.SeedObject(_db);
        using var host = new MainHost(_db);
        UiThread.Run(() =>
        {
            var main = host.Main;
            var chooser = ((AL.ViewModels.OperationsViewModel)main.Nodes[0]).Objects;
            var current = chooser.ExecutionActions.OfType<AL.ViewModels.CurrentObjectsViewModel>().First();
            main.Navigate(current);
            var pane = new System.Windows.Controls.ContentControl { DataContext = main };
            pane.SetBinding(System.Windows.Controls.ContentControl.ContentProperty,
                new System.Windows.Data.Binding(nameof(AL.ViewModels.MainViewModel.SelectedContent)) { Converter = AL.Views.PageContentConverter.Instance });
            var window = new System.Windows.Window { Content = pane, Width = 1200, Height = 700, ShowActivated = false,
                WindowStartupLocation = System.Windows.WindowStartupLocation.Manual, Left = 0, Top = 0 };
            window.Show();
            UiThread.DoEvents();
            try
            {
                var button = Find<AL.Views.ObjectMenuButton>(pane);
                var menu = button.OpenList()!;
                try
                {
                    UiThread.DoEvents();
                    Assert.Equal(new[] { "1. Разделить", "2. Изменить", "3. Соединить" },
                        menu.Items.Cast<System.Windows.Controls.MenuItem>().Select(i => i.Header?.ToString()));
                    Assert.True(menu.ActualHeight < System.Windows.SystemParameters.WorkArea.Height);
                }
                finally
                {
                    menu.IsOpen = false;
                }
            }
            finally
            {
                window.Close();
            }
        });
    }

    private static T Find<T>(System.Windows.DependencyObject root) where T : System.Windows.DependencyObject
    {
        for (var i = 0; i < System.Windows.Media.VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = System.Windows.Media.VisualTreeHelper.GetChild(root, i);
            if (child is T found)
            {
                return found;
            }

            if (Find<T>(child) is { } deeper)
            {
                return deeper;
            }
        }

        return null!;
    }

    [Fact]
    public void б_Картинка_исходного_названия_итоговому_без_своей()
    {
        var folder = Path.Combine(Path.GetTempPath(), "al-pics-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        try
        {
            ObjectPictures.Init(Path.Combine(folder, "base.accdb"));
            var bmp = BitmapSource.Create(2, 2, 96, 96, PixelFormats.Bgra32, null, new byte[16], 8);
            ObjectPictures.Save("Стол", bmp);
            ObjectPictures.Save("Шкаф", bmp);

            ObjectPictures.CopyIfMissing("Стол", "Стол дубовый");
            Assert.True(ObjectPictures.Exists("Стол дубовый"));

            // Своя картинка не заменяется.
            var before = File.GetLastWriteTimeUtc(ObjectPictures.PathOf("Шкаф"));
            ObjectPictures.CopyIfMissing("Стол", "Шкаф");
            Assert.Equal(before, File.GetLastWriteTimeUtc(ObjectPictures.PathOf("Шкаф")));

            // У исходного картинки нет – ничего.
            ObjectPictures.CopyIfMissing("Стул", "Табурет");
            Assert.False(ObjectPictures.Exists("Табурет"));
        }
        finally
        {
            try { Directory.Delete(folder, recursive: true); } catch { /* временная папка */ }
        }
    }
}
