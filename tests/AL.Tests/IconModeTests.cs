using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using AL.Data;
using AL.Services;
using AL.ViewModels;
using AL.Views;
using Xunit;

namespace AL.Tests;

/// <summary>
/// ТЕСТ 163 (задание пользователя, 06.10.2026, попытка № 2): режим просмотра «Иконки» в «Все объекты» – третий
/// после «Таблицы» и «Формы»; плитка круглых значков, название под значком, прочее – строкой состояния внизу:
/// Фт, Сч, Вщ, Пл, Рз значками (за последним – отступ, как между свойствами), дата без подписи, заполненные свойства, «К=5», «Рв=8», контрагент. С 06.10.2026 – во всех списках объектов: отчёты и окна выбора (верхняя таблица).
/// </summary>
[Collection("Настройки программы")]
public sealed class IconModeTests : IDisposable
{
    private readonly TestBase _db = new();
    private static readonly IReadOnlyList<PhaseValueData> NoValues = Array.Empty<PhaseValueData>();

    public void Dispose() => _db.Dispose();

    [Theory]
    [InlineData("Добавить", ObjectMenuKind.Add)]
    [InlineData("Соединить", ObjectMenuKind.Join)]
    [InlineData("Разделить", ObjectMenuKind.Divide)]
    [InlineData("Изменить", ObjectMenuKind.Modify)]
    [InlineData("Удалить", ObjectMenuKind.Delete)]
    [InlineData(nameof(MergeObjectsViewModel), null)]
    [InlineData(nameof(MixObjectsViewModel), null)]
    [InlineData(nameof(SplitObjectsViewModel), null)]
    [InlineData(nameof(DivideObjectsViewModel), null)]
    [InlineData(nameof(DisassembleObjectsViewModel), null)]
    [InlineData(nameof(DecomposeObjectsViewModel), null)]
    [InlineData(nameof(ActualizeObjectsViewModel), null)]
    [InlineData(nameof(MoveObjectsViewModel), null)]
    [InlineData(nameof(TransferObjectsViewModel), null)]
    [InlineData(nameof(ExchangeObjectsViewModel), null)]
    [InlineData(nameof(LendObjectsViewModel), null)]
    [InlineData(nameof(ConsumeObjectsViewModel), null)]
    [InlineData(nameof(SalaryObjectsViewModel), null)]
    [InlineData(nameof(WorkToolsViewModel), null)]
    [InlineData("Получить", null)]
    [InlineData("Взять в долг", null)]
    public void Тест522_После_отказа_операции_иконки_мигают_красным(string operation, ObjectMenuKind? menuKind)
    {
        Add("Стол", 1);
        Add("Стул", 1);
        UiThread.Run(() =>
        {
            var shell = new ShellHost();
            var dialog = new DialogService(shell);
            var state = new State { CurrentSubjectId = _db.Me };
            var catalog = new ObjectsRefViewModel(Microsoft.Extensions.Options.Options.Create(_db.DbOptions), _db.Repo, dialog, shell);
            var reports = new ReportsViewModel(_db.Repo, state, dialog, shell);
            var chooser = (ObjectChooserViewModel)new OperationsViewModel(catalog, _db.Repo, state, dialog, shell, reports).Objects;
            var source = new CurrentObjectsViewModel(_db.Repo, state, dialog, shell);
            source.Load();
            var table = source.View!.Table!.Clone();
            var count = menuKind is ObjectMenuKind.Divide or ObjectMenuKind.Modify || operation == nameof(ActualizeObjectsViewModel) ? 2 : 1;
            foreach (var row in source.View.Cast<System.Data.DataRowView>()
                         .Where(row => row["Название"]?.ToString() is "Стол" or "Стул").Take(count))
                table.ImportRow(row.Row);
            Assert.Equal(count, table.Rows.Count);
            var second = operation is "Получить" or "Взять в долг";
            if (menuKind is ObjectMenuKind.Add or ObjectMenuKind.Delete || second)
                table.Rows[0]["ТипОбъекта"] = Measures.SubjectCode;
            else if (menuKind == ObjectMenuKind.Modify)
                table.Rows[0]["Плановый"] = true;
            else if (menuKind is null)
            {
                foreach (System.Data.DataRow row in table.Rows)
                {
                    row["Плановый"] = true;
                    row["Количество"] = -1;
                }
            }

            var objects = menuKind.HasValue ? (CurrentObjectsViewModel)chooser.Active
                : chooser.ExecutionActions.OfType<CurrentObjectsViewModel>().Single(action => action.GetType().Name == (operation switch
                {
                    "Получить" => nameof(TransferObjectsViewModel),
                    "Взять в долг" => nameof(LendObjectsViewModel),
                    _ => operation
                }));
            // Внутренние окна вариантов разделения и актуализации тоже проверяем как окна выбора.
            if (objects.Host is null)
            {
                var operationHost = new ObjectChooserViewModel(new[] { new ActionEntry(1, operation, objects) });
                operationHost.Configure(_db.Repo, state, dialog, shell);
            }
            if (second)
                ((ExchangeObjectsViewModel)objects).AdoptSubject(_db.AddSubject("Пётр"), "Пётр");
            objects.Activate();
            objects.ViewModeCode = 4;

            var view = new CurrentObjectsView { DataContext = objects };
            var window = new Window { Content = view, Width = 1100, Height = 800, ShowActivated = false,
                Left = -10000, Top = -10000, WindowStartupLocation = WindowStartupLocation.Manual };
            window.Show();
            try
            {
                UiThread.DoEvents();
                var icons = Assert.IsType<ListBox>(view.FindName("IconList"));
                Assert.True(icons.IsVisible);
                var grid = Assert.IsType<DataGrid>(view.FindName("Grid"));
                var rows = table.DefaultView.Cast<System.Data.DataRowView>().ToArray();
                grid.ItemsSource = rows;
                icons.ItemsSource = rows;
                grid.SelectionMode = DataGridSelectionMode.Extended;
                foreach (var row in rows)
                    grid.SelectedItems.Add(row);
                UiThread.DoEvents();
                var flashes = rows.Select(row =>
                {
                    var icon = Assert.IsType<ListBoxItem>(icons.ItemContainerGenerator.ContainerFromItem(row));
                    return Assert.IsType<Border>(icon.Template.FindName("IconErrorFlash", icon));
                }).ToArray();
                var messages = new List<string>();
                var animatedDuringMessage = false;
                void CloseMessage(object? content)
                {
                    if (content is MessagePanel panel && panel.FindName("MessageText") is TextBox text)
                    {
                        messages.Add(text.Text);
                        animatedDuringMessage |= flashes.Any(flash => flash.HasAnimatedProperties);
                    }
                    window.Dispatcher.BeginInvoke(new Action(() => shell.CloseModal(true)));
                }

                ShellHost.Shown += CloseMessage;
                try
                {
                    var handler = menuKind.HasValue ? "RunObjectMenu" : second ? "OnMergeSecond" : "OnMerge";
                    var args = menuKind is { } kind
                        ? new object?[] { chooser.ObjectMenu!.EntryFor(kind), false, rows }
                        : new object?[] { view, new RoutedEventArgs() };
                    typeof(CurrentObjectsView).GetMethod(handler,
                        System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.Invoke(view, args);
                }
                finally
                {
                    ShellHost.Shown -= CloseMessage;
                }

                Assert.False(string.IsNullOrWhiteSpace(Assert.Single(messages)));
                Assert.False(animatedDuringMessage);
                UiThread.DoEvents();
                Assert.All(flashes, flash =>
                {
                    Assert.True(flash.HasAnimatedProperties);
                    Assert.Equal(System.Windows.Media.Color.FromArgb(0xB3, 0xF0, 0x45, 0x45),
                        Assert.IsType<System.Windows.Media.SolidColorBrush>(flash.Background).Color);
                });
            }
            finally
            {
                window.Close();
            }
        });
    }

    private sealed class Dialog : IDialogService
    {
        public void ShowMessage(string message, string title = "AL") { }
        public void ShowError(string message, string title = "Ошибка") { }
        public bool Confirm(string message, string title = "Подтверждение") => true;
        public string? Prompt(string message, string title = "AL", string initial = "") => null;
    }

    private sealed class Shell : IShellHost
    {
        public object? OverlayContent => null;
        public bool IsModalActive => false;
        public int ModalGeneration => 0;
        public bool IsMenuBlocked => false;
        /// <summary>Что делает встроенное окно (по умолчанию – «Назад»).</summary>
        public Func<object, bool?> OnShow { get; set; } = _ => false;
        public bool? ShowModal(object content, bool blocksMenu = true) => OnShow(content);
        public void CloseModal(bool? result) { }
        public void CloseAllModals() { }
    }

    private sealed class State : IAppState
    {
        public event PropertyChangedEventHandler? PropertyChanged { add { } remove { } }
        public string CurrentSubjectName { get; set; } = "Я сам";
        public int? CurrentSubjectId { get; set; }
        public int? LastCounterpartyId { get; set; }
        public string LastCounterpartyName { get; set; } = string.Empty;
        public bool IncludeFutureInReports { get; set; }
        public bool ShowServiceRecords { get; set; }
        public bool AutoPrice { get; set; }
        public bool SyncWithCounterparties { get; set; }
        public bool AutoLoadMail { get; set; }
        public string WriteOffMethod { get; set; } = "ФИФО";
        public bool CompositionForSingleUnit { get; set; }
        public bool CreatePacketFields { get; set; }
        public bool RenameConflictingObjects { get; set; }
        public bool ShowWorkTime { get; set; }
        public int TreeDepth { get; set; } = 10;
        public bool UseSystemTime { get; set; } = true;
        public bool UseCustomTime { get; set; }
        public DateTime CustomNow { get; set; }
        public string CustomNowText { get; set; } = string.Empty;
    }

    private void Add(string name, int? qty, double? mass = null)
    {
        var id = _db.Repo.FindId("Справочник объектов", "Название", name) is { } found
            ? Convert.ToInt32(found)
            : _db.Repo.InsertReturningId("Справочник объектов", new Dictionary<string, object?> { ["Название"] = name });
        var n = DateTime.Now.AddMinutes(-5);
        var m = new DateTime(n.Year, n.Month, n.Day, n.Hour, n.Minute, 0); // без долей секунды – их Access не принимает
        _db.Repo.AddObjectsWithMerge(_db.Me, null, m, new[] { new ObjectAddData(id, m, qty, mass, null) }, NoValues, NoValues);
    }

    private static TextBlock FindText(DependencyObject root, string text)
    {
        for (var i = 0; i < System.Windows.Media.VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = System.Windows.Media.VisualTreeHelper.GetChild(root, i);
            if (child is TextBlock tb && tb.Text == text)
            {
                return tb;
            }

            if (TryFind(child, text) is { } found)
            {
                return found;
            }
        }

        throw new Xunit.Sdk.XunitException($"Текст «{text}» не найден");
    }

    private static TextBlock? TryFind(DependencyObject root, string text)
    {
        try { return FindText(root, text); } catch (Xunit.Sdk.XunitException) { return null; }
    }

    [Fact]
    public void Выключенное_резервирование_не_скрывает_существующий_резерв()
    {
        var wasReserve = UserSettings.Current.ReserveEnabled;
        try
        {
            UserSettings.Current.ReserveEnabled = true;
            Add("Стол", 5);
            var source = Assert.Single(_db.Repo.GetObjectsInfo(_db.LiveObjectIds()), i => i.Name == "Стол" && !i.Planned);
            _db.Repo.DeleteObjectParts(new[] { new MergePartInput(source.Id, true, null, null, null) },
                AppClock.Now.AddMinutes(-1), AppClock.Now.AddDays(10), null, NoValues, NoValues);
            var held = Assert.Single(_db.Repo.GetObjectsInfo(_db.LiveObjectIds()), i => i.Name == "Стол" && !i.Planned);
            Assert.True(held.Reserved);
            UserSettings.Current.ReserveEnabled = false;

            UiThread.Run(() =>
            {
                var current = new CurrentObjectsViewModel(_db.Repo, new State { CurrentSubjectId = _db.Me }, new Dialog(), new Shell());
                current.Activate();
                current.ViewModeCode = 4;
                var row = Assert.Single(current.View!.Cast<System.Data.DataRowView>(), r => Convert.ToInt32(r["ID"]) == held.Id);
                current.SelectedRow = row;
                Assert.True(Assert.IsType<bool>(row["Резерв"]));
                Assert.True(current.SelectedIsReserved);
                Assert.Equal(held.ReserveKey, current.SelectedReserveKey);
                Assert.True(Assert.IsType<bool>(Assert.Single(current.CurrentFields, f => f.IconKind == "Reserve").IconValue));
                Assert.Contains(current.IconStatus, s => s.Icon?.IconKind == "Reserve" && Equals(s.Icon.IconValue, true));

                var node = new ObjectHistoryNode(held.Id, held.Name, AppClock.Now, 1, false, false, 0, reserved: true);
                Assert.True(Assert.IsType<bool>(Assert.Single(node.FormFields, f => f.IconKind == "Reserve").IconValue));

                var view = new CurrentObjectsView();
                var badge = new ContentControl { Content = row, ContentTemplate = (DataTemplate)view.Resources["ObjectIconBadges"] };
                var window = new Window { Content = badge, Width = 100, Height = 100, ShowActivated = false,
                    WindowStartupLocation = WindowStartupLocation.Manual, Left = -10000, Top = -10000 };
                try
                {
                    window.Show();
                    UiThread.DoEvents();
                    Assert.Contains(UiThread.Find<System.Windows.Shapes.Path>(badge), p => p.IsVisible && p.ToolTip?.ToString() == "Зарезервированный объект");
                }
                finally { window.Close(); }
            });
        }
        finally { UserSettings.Current.ReserveEnabled = wasReserve; }
    }

    [Fact]
    public void Иконки_в_списках_объектов_строка_состояния_по_порядку()
    {
        Add("Стол", 5);
        UiThread.Run(() =>
        {
            var current = new CurrentObjectsViewModel(_db.Repo, new State { CurrentSubjectId = _db.Me }, new Dialog(), new Shell());
            // С 06.10.2026 – во всех списках объектов (отчёты и окна выбора), не только во «Всех объектах».
            Assert.Equal("0,1,4", current.ViewModes);
            current.ViewModeCode = 4;
            Assert.True(current.IsIconMode);
            current.ViewModeCode = 0;

            var all = ObjectListTestFactory.All(_db.Repo, new State { CurrentSubjectId = _db.Me }, new Dialog(), new Shell());
            all.Activate();
            all.ViewModeCode = 0;
            Assert.Equal("0,1,4", all.ViewModes);

            all.ViewModeCode = 4;
            Assert.True(all.IsIconMode);
            Assert.False(all.IsFormMode);
            Assert.False(all.IsTableMode);
            Assert.NotNull(all.SelectedRow);   // строке состояния нужен объект

            // а) значки – первыми, Фт впереди; б) дата; г) «К=5».
            var status = all.IconStatus;
            Assert.Equal("Фт", status[0].Icon?.Name);
            Assert.Contains(status, s => s.Icon?.Name == ObjectTraits.Structure);
            var texts = status.Where(s => s.Text is not null).Select(s => s.Text!).ToList();
            Assert.Matches(@"^\d\d-\d\d-\d{4} \d\d:\d\d$", texts[0]);   // дата без подписи «Поступил»
            var icons = status.Where(s => s.Icon is not null).ToList();
            Assert.True(icons[^1].GapAfter);   // за последним значком – отступ, как между свойствами
            Assert.All(icons.Take(icons.Count - 1), s => Assert.False(s.GapAfter));
            Assert.Contains("К=5", texts);
            Assert.DoesNotContain(texts, t => t.StartsWith("Название"));

            // Поле иконок строится: по иконке на объект.
            var view = new CurrentObjectsView { DataContext = all };
            var host = new Window { Content = view, Width = 900, Height = 600, ShowActivated = false, WindowStyle = WindowStyle.None };
            host.Show();
            UiThread.DoEvents();
            var list = (ListBox)view.FindName("IconList");
            Assert.True(list.IsVisible);
            Assert.Equal(all.View!.Count, list.Items.Count);
            var tile = (ListBoxItem)list.ItemContainerGenerator.ContainerFromIndex(0);
            Assert.NotNull(tile);
            // Название – чётко, как в таблицах: ни прозрачности, ни бледного цвета у объекта в наличии.
            Assert.Equal(1.0, tile.Opacity);
            var name = FindText(tile, "Стол");
            Assert.Equal(System.Windows.Media.Colors.Black, ((System.Windows.Media.SolidColorBrush)name.Foreground).Color);
            Assert.Equal(14.0, name.FontSize);

            // Форма снимает иконки, и наоборот.
            all.ViewModeCode = 1;
            Assert.True(all.IsFormMode);
            Assert.False(all.IsIconMode);
            all.ViewModeCode = 0;
            host.Close();
        });
    }

    /// <summary>
    /// Переключатель единиц в строке состояния, справа (решение пользователя, 06.10.2026): в новом интерфейсе величин – поле
    /// «Ед.» формы; выбор пересчитывает «Число=…» строки. 13.10.2026: коэффициенты с количеством – у пар, перевода штук в
    /// массу больше нет – пересчёт проверяется на весовом объекте через коэффициент названия «М↔О».
    /// </summary>
    [Fact]
    public void Переключатель_единиц_в_строке_состояния()
    {
        Add("Песок", null, 5d);
        Assert.True(_db.Repo.SetNameFactor("Песок", Factors.MassVolume, 15d));
        try
        {
            UserSettings.Current.NumberUnitMode = true;
            var all = ObjectListTestFactory.All(_db.Repo, new State { CurrentSubjectId = _db.Me }, new Dialog(), new Shell());
            all.Activate();
            all.ViewModeCode = 4;
            Assert.NotNull(all.IconUnit);
            Assert.Equal("килограмм", all.IconUnit!.Value);
            Assert.Equal("Число=5", all.IconNumber);   // справа, у единиц (тест 283, 15.10.2026)
            Assert.DoesNotContain(all.IconStatus, s => s.Text?.StartsWith("Число") == true);
            Assert.DoesNotContain(all.IconStatus, s => s.Text?.Contains("килограмм") == true);   // единица – только справа

            all.IconUnit.ViewChosen!("литр");
            Assert.Equal("Число=75", all.IconNumber);
            all.ViewModeCode = 0;
        }
        finally
        {
            UserSettings.Current.NumberUnitMode = false;
        }
    }

    /// <summary>ТЕСТ 499 (решение пользователя, 27.10.2026): отрицательное «Число» строки состояния – красным, как в «Таблице».</summary>
    [Fact]
    public void Тест499_отрицательное_Число_красным()
    {
        _db.Repo.RegisterPlannedDeparture(_db.Me, "Скоба", Measures.Qty.Code, 3m, DateTime.Today.AddDays(5), null);
        try
        {
            UserSettings.Current.NumberUnitMode = true;
            var all = ObjectListTestFactory.All(_db.Repo, new State { CurrentSubjectId = _db.Me }, new Dialog(), new Shell());
            all.Activate();
            all.ViewModeCode = 4;
            Assert.StartsWith("Число=-", all.IconNumber);
            Assert.True(all.IconNumberNegative);

            Add("Стол", 2);
            all.Activate();
            all.SelectedRow = all.View!.Cast<System.Data.DataRowView>().First(r => Equals(r["Название"], "Стол"));
            Assert.Equal("Число=2", all.IconNumber);
            Assert.False(all.IconNumberNegative);
            all.ViewModeCode = 0;
        }
        finally
        {
            UserSettings.Current.NumberUnitMode = false;
        }
    }

    // ==================== Картинки объектов (решения пользователя, 06.10.2026) ====================

    /// <summary>Картинка-образец: левая половина красная, правая синяя (300×200).</summary>
    private static System.Windows.Media.Imaging.BitmapSource Sample()
    {
        var bitmap = new System.Windows.Media.Imaging.WriteableBitmap(300, 200, 96, 96, System.Windows.Media.PixelFormats.Bgra32, null);
        var pixels = new byte[300 * 200 * 4];
        for (var y = 0; y < 200; y++)
        {
            for (var x = 0; x < 300; x++)
            {
                var i = (y * 300 + x) * 4;
                pixels[i] = (byte)(x < 150 ? 0 : 255);     // B
                pixels[i + 2] = (byte)(x < 150 ? 255 : 0); // R
                pixels[i + 3] = 255;
            }
        }

        bitmap.WritePixels(new Int32Rect(0, 0, 300, 200), pixels, 300 * 4, 0);
        bitmap.Freeze();
        return bitmap;
    }

    private static byte[] Pixel(System.Windows.Media.Imaging.BitmapSource image, int x, int y)
    {
        var px = new byte[4];
        new System.Windows.Media.Imaging.FormatConvertedBitmap(image, System.Windows.Media.PixelFormats.Bgra32, null, 0)
            .CopyPixels(new Int32Rect(x, y, 1, 1), px, 4, 0);
        return px;
    }

    [Fact]
    public void Имя_файла_картинки_по_названию()
    {
        Assert.Equal("Стол.png", ObjectPictures.FileNameOf("Стол"));
        Assert.Equal("Болт M8∕10 ＂Б＂.png", ObjectPictures.FileNameOf("Болт M8/10 \"Б\""));
        Assert.Equal("Итого․.png", ObjectPictures.FileNameOf("Итого."));
        Assert.Equal("CON_.png", ObjectPictures.FileNameOf("con".ToUpperInvariant()));
        Assert.True(ObjectPictures.IsImageFile(@"C:\x\photo.JPG"));
        Assert.False(ObjectPictures.IsImageFile(@"C:\x\doc.pdf"));
    }

    [Fact]
    public void Конвертер_вписывает_картинку_в_круг()
    {
        UiThread.Run(() =>
        {
            var panel = new PictureCropPanel(Sample(), "Стол", null);
            var icon = panel.Render();   // по умолчанию картинка заполняет круг, по центру
            Assert.Equal(ObjectPictures.Size, icon.PixelWidth);
            Assert.Equal(ObjectPictures.Size, icon.PixelHeight);
            Assert.Equal(255, Pixel(icon, 10, 128)[2]);    // слева – красное
            Assert.Equal(255, Pixel(icon, 245, 128)[0]);   // справа – синее
            Assert.Equal(255, Pixel(icon, 0, 0)[3]);       // квадрат заполнен целиком

            // Фокус: картинку сдвинули вправо – у правого края круга красная половина; уменьшили – угол залит фоном.
            panel.Place(1.6, 200, -60);
            Assert.Equal(255, Pixel(panel.Render(), 245, 128)[2]);
            panel.Place(0.5, 125, 150);
            Assert.Equal(255, Pixel(panel.Render(), 0, 0)[3]);

            // ПОСЛЕ «ВПИСАТЬ» УМЕНЬШАТЬ ЕЩЁ МОЖНО (решение пользователя, 06.10.2026) – и у квадратной картинки, где
            // «вписать» совпадает с «вся картинка в круге».
            var square = new System.Windows.Media.Imaging.WriteableBitmap(100, 100, 96, 96, System.Windows.Media.PixelFormats.Bgra32, null);
            square.Freeze();
            foreach (var picture in new[] { Sample(), (System.Windows.Media.Imaging.BitmapSource)square })
            {
                var crop = new PictureCropPanel(picture, "Стол", null);
                crop.Fit();
                Assert.True(crop.Zoom.Value > crop.Zoom.Minimum * 3, $"{crop.Zoom.Value} при наименьшем {crop.Zoom.Minimum}");
            }
        });
    }

    /// <summary>Картинка 300×200: рамка цвета <paramref name="frame"/> (прозрачная при null), в середине красный квадрат.</summary>
    private static System.Windows.Media.Imaging.BitmapSource Framed(System.Windows.Media.Color? frame)
    {
        var bitmap = new System.Windows.Media.Imaging.WriteableBitmap(300, 200, 96, 96, System.Windows.Media.PixelFormats.Bgra32, null);
        var pixels = new byte[300 * 200 * 4];
        for (var y = 0; y < 200; y++)
        {
            for (var x = 0; x < 300; x++)
            {
                var i = (y * 300 + x) * 4;
                var inner = x is >= 100 and < 200 && y is >= 50 and < 150;
                var c = inner ? System.Windows.Media.Colors.Red : frame ?? System.Windows.Media.Colors.Transparent;
                // Шум на краю, как у JPEG: огрубление до 16 уровней его гасит.
                var noise = !inner && frame is not null ? (byte)(x % 3) : (byte)0;
                (pixels[i], pixels[i + 1], pixels[i + 2], pixels[i + 3]) =
                    ((byte)Math.Max(0, c.B - noise), (byte)Math.Max(0, c.G - noise), (byte)Math.Max(0, c.R - noise), c.A);
            }
        }

        bitmap.WritePixels(new Int32Rect(0, 0, 300, 200), pixels, 300 * 4, 0);
        bitmap.Freeze();
        return bitmap;
    }

    /// <summary>
    /// ФОН КРУГА – КАК У КАРТИНКИ (решение пользователя, 06.10.2026): фон определяется по краю картинки и заливает
    /// не покрытую картинкой часть круга; прозрачный край – прозрачный фон.
    /// </summary>
    [Fact]
    public void Фон_круга_по_краю_картинки()
    {
        UiThread.Run(() =>
        {
            var green = System.Windows.Media.Color.FromRgb(40, 160, 90);
            var bg = ObjectPictures.BackgroundOf(Framed(green));
            Assert.NotNull(bg);
            Assert.InRange(bg!.Value.G, 157, 160);
            Assert.InRange(bg.Value.R, 37, 40);

            var panel = new PictureCropPanel(Framed(green), "Стол", null);
            Assert.Equal(bg, panel.PictureBackground);
            panel.Place(0.3, 155, 170);                  // картинка мала – круг вокруг неё залит фоном
            var corner = Pixel(panel.Render(), 0, 0);
            Assert.Equal(255, corner[3]);
            Assert.Equal(bg.Value.G, corner[1]);
            Assert.Equal(255, Pixel(panel.Render(), 128, 128)[2]);   // в середине – сама картинка (красное)

            Assert.Null(ObjectPictures.BackgroundOf(Framed(null)));
            var clear = new PictureCropPanel(Framed(null), "Стол", null);
            clear.Place(0.3, 155, 170);
            Assert.Equal(0, Pixel(clear.Render(), 0, 0)[3]);       // прозрачный край – прозрачный фон
        });
    }

    [Fact]
    public void Картинка_выбрать_дублировать_переименовать_очистить()
    {
        Add("Стол", 1);
        Add("Стул", 2);
        ObjectPictures.Init(_db.Repo.ResolvedDbPath);
        var pics = ObjectPictures.FolderForDatabase(_db.Repo.ResolvedDbPath);
        Assert.Equal(pics, ObjectPictures.Folder);   // папка – рядом с базой

        UiThread.Run(() =>
        {
            var shell = new Shell();
            shell.OnShow = content =>
            {
                Assert.IsType<PictureCropPanel>(content).Accept();
                return true;
            };
            var all = ObjectListTestFactory.All(_db.Repo, new State { CurrentSubjectId = _db.Me }, new Dialog(), shell);
            all.Activate();
            all.ViewModeCode = 4;
            System.Data.DataRowView Row(string name)
                => all.View!.Cast<System.Data.DataRowView>().First(r => ((string)r["Название"]).Trim() == name);

            // Выбрать: файл в pics под названием, плитка видит картинку.
            all.SelectedRow = Row("Стол");
            Assert.False(all.SelectedHasPicture);
            var version = all.PictureVersion;
            Assert.True(all.EditPicture(Sample()));
            Assert.True(System.IO.File.Exists(System.IO.Path.Combine(pics, "Стол.png")));
            Assert.True(all.SelectedHasPicture);
            Assert.True(all.PictureVersion > version);
            var brush = new ObjectPictureConverter().Convert(new object[] { "Стол", all.PictureVersion }, typeof(object), "brush",
                System.Globalization.CultureInfo.InvariantCulture);
            Assert.IsType<System.Windows.Media.ImageBrush>(brush);
            Assert.Equal(Visibility.Collapsed, new ObjectPictureConverter().Convert(new object[] { "Стол", 0 }, typeof(object), "icon",
                System.Globalization.CultureInfo.InvariantCulture));
            Assert.Equal(Visibility.Visible, new ObjectPictureConverter().Convert(new object[] { "Стул", 0 }, typeof(object), "icon",
                System.Globalization.CultureInfo.InvariantCulture));

            // Дублировать для другого объекта.
            all.SelectedRow = Row("Стул");
            Assert.True(all.DuplicatePicture("Стол"));
            Assert.True(System.IO.File.Exists(System.IO.Path.Combine(pics, "Стул.png")));

            // Переименование названия в «Свойствах объектов» – картинка следом.
            var id = _db.Repo.FindId("Справочник объектов", "Название", "Стул")!;
            _db.Repo.UpdateRow("Справочник объектов", id, new Dictionary<string, object?> { ["Название"] = "Стул венский" });
            Assert.False(System.IO.File.Exists(System.IO.Path.Combine(pics, "Стул.png")));
            Assert.True(System.IO.File.Exists(System.IO.Path.Combine(pics, "Стул венский.png")));

            // ТЕСТ 501 (27.10.2026): плитка с прежним списком (спрятанное окно «Иконок») ещё спрашивает картинку прежнего
            // названия – похожая («Стул венский») под ним не заводится: прежде тест падал, когда такая плитка оставалась от
            // соседнего теста.
            Assert.False(ObjectPictures.Exists("Стул"));
            Assert.Equal(Visibility.Visible, new ObjectPictureConverter().Convert(new object[] { "Стул", all.PictureVersion }, typeof(object), "icon",
                System.Globalization.CultureInfo.InvariantCulture));
            Assert.False(System.IO.File.Exists(System.IO.Path.Combine(pics, "Стул.png")));

            // Очистить иконку – файл удалён из папки.
            all.SelectedRow = Row("Стол");
            Assert.True(all.ClearPicture());
            Assert.False(System.IO.File.Exists(System.IO.Path.Combine(pics, "Стол.png")));
            Assert.False(all.SelectedHasPicture);
            all.ViewModeCode = 0;
        });
    }

    /// <summary>Видимые элементы заданного типа под <paramref name="root"/>.</summary>
    private static List<T> Visible<T>(DependencyObject root) where T : FrameworkElement
    {
        var found = new List<T>();
        for (var i = 0; i < System.Windows.Media.VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = System.Windows.Media.VisualTreeHelper.GetChild(root, i);
            if (child is T t && t.IsVisible)
            {
                found.Add(t);
            }

            found.AddRange(Visible<T>(child));
        }

        return found;
    }

    /// <summary>
    /// ОКНА ВЫБОРА ДЕЙСТВИЙ (решение пользователя, 06.10.2026): «Иконки» – у верхней таблицы; значки картинки – справа в
    /// панели под ней (нижняя полоса их не показывает), нижняя таблица выбора – прежняя; «Скопировать в окно выбора»
    /// берёт выделенную иконку.
    /// </summary>
    [Fact]
    public void Иконки_в_окне_выбора_действия()
    {
        Add("Стол", 1);
        Add("Стул", 2);
        UiThread.Run(() =>
        {
            var merge = new MergeObjectsViewModel(_db.Repo, new State { CurrentSubjectId = _db.Me }, new Dialog(), new Shell());
            merge.Activate();
            Assert.True(merge.IsMergeable);
            Assert.Equal("0,1,4", merge.ViewModes);
            merge.ViewModeCode = 4;

            var view = new CurrentObjectsView { DataContext = merge };
            var host = new Window { Content = view, Width = 1100, Height = 700, ShowActivated = false, WindowStyle = WindowStyle.None };
            host.Show();
            UiThread.DoEvents();

            var list = (ListBox)view.FindName("IconList");
            Assert.True(list.IsVisible);
            Assert.Equal(merge.View!.Count, list.Items.Count);
            Assert.True(((DataGrid)view.FindName("ChosenGrid")).IsVisible);   // нижняя таблица – как была

            // Значки картинки – ровно одна группа, в панели под верхней таблицей, прижата вправо; кнопки выбора
            // («Скопировать в окно выбора» и др.) – возле навигации, слева (решение пользователя, 06.10.2026).
            var pictureGroups = Visible<ContentControl>(view)
                .Where(c => ReferenceEquals(c.ContentTemplate, view.FindResource("PictureButtons"))).ToList();
            Assert.Single(pictureGroups);
            Assert.Equal(Dock.Right, DockPanel.GetDock(pictureGroups[0]));

            // ВИД ИКОНОК – и в окне выбора действия, рядом со значками картинки (решение пользователя, 07.10.2026).
            Assert.Contains(UiThread.Find<ComboBox>(pictureGroups[0]), c => ReferenceEquals(c.ItemsSource, merge.IconSizeChoices) && c.IsVisible);
            var panel = Assert.IsType<DockPanel>(System.Windows.Media.VisualTreeHelper.GetParent(pictureGroups[0]));
            var addButton = (Button)view.FindName("AddToChosenBtn");
            var nav = System.Windows.Media.VisualTreeHelper.GetParent(System.Windows.Media.VisualTreeHelper.GetParent(addButton));
            Assert.Same(panel, System.Windows.Media.VisualTreeHelper.GetParent(nav));
            Assert.Equal(Dock.Left, DockPanel.GetDock((UIElement)nav));
            Assert.True(addButton.TranslatePoint(new Point(0, 0), panel).X < pictureGroups[0].TranslatePoint(new Point(0, 0), panel).X);

            // Выделенная иконка уходит в нижнюю таблицу.
            merge.SelectedRow = merge.View.Cast<System.Data.DataRowView>().First();
            UiThread.DoEvents();
            addButton.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
            UiThread.DoEvents();
            Assert.Equal(1, ((DataGrid)view.FindName("ChosenGrid")).Items.Count);

            // МНОЖЕСТВЕННОЕ ВЫДЕЛЕНИЕ – как у таблицы (решение пользователя, 06.10.2026): обе иконки уходят в выбор.
            var grid = (DataGrid)view.FindName("Grid");
            Assert.Equal(SelectionMode.Extended, list.SelectionMode);
            ((Button)view.FindName("ClearChosenBtn")).RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
            list.SelectedItems.Clear();
            foreach (var row in merge.View.Cast<System.Data.DataRowView>().Take(2))
            {
                list.SelectedItems.Add(row);
            }

            UiThread.DoEvents();
            Assert.Equal(2, grid.SelectedItems.Count);   // действия окна берут выделение таблицы
            addButton.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
            UiThread.DoEvents();
            Assert.Equal(2, ((DataGrid)view.FindName("ChosenGrid")).Items.Count);

            foreach (var index in new[] { 0, 1 })
            {
                list.SelectedItems.Clear();
                list.SelectedItems.Add(merge.View[0]);
                list.SelectedItems.Add(merge.View[1]);
                typeof(CurrentObjectsView).GetField("_pendingIcon", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!
                    .SetValue(view, merge.View[index]);
                typeof(CurrentObjectsView).GetMethod("OnIconMouseUp", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!
                    .Invoke(view, new object?[] { list, null });
                Assert.Same(merge.View[index], Assert.Single(list.SelectedItems.Cast<object>()));
                Assert.Same(merge.View[index], Assert.Single(grid.SelectedItems.Cast<object>()));
            }

            // И обратно: выделенное в таблице выделено и в иконках.
            merge.ViewModeCode = 0;
            UiThread.DoEvents();
            grid.SelectedItems.Clear();
            grid.SelectedItems.Add(merge.View[1]);
            UiThread.DoEvents();
            // Скрытая плитка к списку не привязана (тест 188, 09.10.2026): выделение переносится в неё при показе.
            Assert.Empty(list.Items);
            merge.ViewModeCode = 4;
            Assert.True(list.SelectedItems.Count == 1, $"сразу после смены: {list.SelectedItems.Count}, в таблице {grid.SelectedItems.Count}, SelectedRow {merge.SelectedRow?["Название"]}");
            UiThread.DoEvents();
            Assert.True(list.SelectedItems.Count == 1, $"после прокачки: {list.SelectedItems.Count}, в таблице {grid.SelectedItems.Count}, SelectedRow {merge.SelectedRow?["Название"]}");
            Assert.Same(merge.View[1], list.SelectedItems[0]);

            merge.ViewModeCode = 0;
            host.Close();

            // Окно одиночного выбора – и иконка выделяется одна.
            var split = new SplitObjectsViewModel(_db.Repo, new State { CurrentSubjectId = _db.Me }, new Dialog(), new Shell());
            split.Activate();
            Assert.False(split.MultiSelect);
            var splitView = new CurrentObjectsView { DataContext = split };
            var splitHost = new Window { Content = splitView, Width = 900, Height = 600, ShowActivated = false, WindowStyle = WindowStyle.None };
            splitHost.Show();
            UiThread.DoEvents();
            Assert.Equal(SelectionMode.Single, ((ListBox)splitView.FindName("IconList")).SelectionMode);
            splitHost.Close();
        });
    }

    /// <summary>
    /// «ДОБАВИТЬ» – ТОЖЕ ИКОНКИ (решение пользователя, 07.10.2026): в окне выбора не объекты, а названия, но показать их
    /// можно; в строке состояния – «Фт», «Сч», «Вщ» выделенного. Режим – самого окна (модель общая со страницей «Свойства
    /// объектов», где иконок нет); выделение – зеркало таблицы, действия окна берут его.
    /// </summary>
    [Fact]
    public void Иконки_в_окне_выбора_Добавить()
    {
        foreach (var name in new[] { "Болт", "Гайка", "Шайба" })
        {
            _db.Repo.InsertReturningId("Справочник объектов", new Dictionary<string, object?> { ["Название"] = name });
        }

        var was = UserSettings.Current.GetViewMode(ReferenceTableView.PickerViewKey, 0);
        try
        {
            UiThread.Run(() =>
            {
                var catalog = new ObjectsRefViewModel(Microsoft.Extensions.Options.Options.Create(_db.DbOptions), _db.Repo, new Dialog(), shell: null!);
                catalog.Load();
                catalog.IsFormMode = false;
                var view = new ReferenceTableView { DataContext = catalog, IsPickerMode = true };
                var window = new Window { Content = view, Width = 1100, Height = 800, ShowActivated = false,
                    WindowStartupLocation = WindowStartupLocation.Manual, Left = -10000, Top = -10000 };
                window.Show();
                UiThread.DoEvents();
                try
                {
                    var box = (ViewModeBox)view.FindName("PickerModeBox");
                    Assert.Equal(new[] { 0, 1, 4 }, box.Items.Cast<ViewModeChoice>().Select(c => c.Code));

                    view.ApplyPickerMode(4, save: false);
                    UiThread.DoEvents();
                    Assert.True(view.IsIconMode);
                    var list = (ListBox)view.FindName("IconList");
                    Assert.True(list.IsVisible);
                    Assert.False(((Grid)view.FindName("DataArea")).IsVisible);
                    Assert.Equal(catalog.View!.Count, list.Items.Count);
                    Assert.NotNull(catalog.SelectedRow);   // строке состояния нужно название

                    // Две иконки – и в таблице выделены обе: «Выбрать» и «Скопировать в окно выбора» их возьмут.
                    var grid = (DataGrid)view.FindName("Grid");
                    list.SelectedItems.Clear();
                    list.SelectedItems.Add(catalog.View[0]);
                    list.SelectedItems.Add(catalog.View[2]);
                    UiThread.DoEvents();
                    Assert.Equal(2, grid.SelectedItems.Count);

                    foreach (var index in new[] { 0, 2 })
                    {
                        list.SelectedItems.Clear();
                        list.SelectedItems.Add(catalog.View[0]);
                        list.SelectedItems.Add(catalog.View[2]);
                        typeof(ReferenceTableView).GetField("_pendingIcon", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!
                            .SetValue(view, catalog.View[index]);
                        typeof(ReferenceTableView).GetMethod("OnIconMouseUp", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!
                            .Invoke(view, new object?[] { list, null });
                        Assert.Same(catalog.View[index], Assert.Single(list.SelectedItems.Cast<object>()));
                        Assert.Same(catalog.View[index], Assert.Single(grid.SelectedItems.Cast<object>()));
                    }

                    // ЗНАЧКИ КАРТИНКИ – по образцу окон выбора (07.10.2026): справа отдельной группой, только в «Иконках»;
                    // кнопки «в окно выбора» – у навигации. Логика – общая со списками объектов (ObjectPictureCommands).
                    var pictures = (ContentControl)view.FindName("PickerPictures");
                    Assert.True(pictures.IsVisible);
                    Assert.Equal(Dock.Right, DockPanel.GetDock(pictures));
                    ObjectPictures.Init(_db.Repo.ResolvedDbPath);
                    catalog.SelectedRow = catalog.View[0];
                    var bolt = catalog.SelectedObjectName!;
                    Assert.False(catalog.SelectedHasPicture);
                    ObjectPictures.Save(bolt, Sample());
                    Assert.True(catalog.SelectedHasPicture);
                    var other = (string)catalog.View[1]["Название"];
                    Assert.True(ObjectPictureCommands.Duplicate(bolt, other, new Dialog()));
                    Assert.True(ObjectPictures.Exists(other));
                    Assert.True(ObjectPictureCommands.Clear(other, new Dialog()));
                    Assert.False(ObjectPictures.Exists(other));

                    // ВИД ИКОНОК – как в списках объектов (решение пользователя, 07.10.2026): выбор слева от значков картинки,
                    // помнится в файле настроек.
                    var sizes = (ComboBox)view.FindName("PickerIconSize");
                    Assert.True(sizes.IsVisible);
                    Assert.Equal(new[] { "Крупные", "Мелкие", "Список" }, sizes.Items.Cast<string>());
                    sizes.SelectedIndex = 0;
                    UiThread.DoEvents();
                    Assert.Same(view.FindResource("RefIconItemLarge"), list.ItemTemplate);
                    sizes.SelectedIndex = 2;
                    UiThread.DoEvents();
                    Assert.Same(view.FindResource("RefIconItemSmall"), list.ItemTemplate);
                    Assert.Equal(Orientation.Vertical, UiThread.Find<IconWrapPanel>(list).First().Orientation);
                    var file = System.IO.Directory.GetFiles(UserSettings.DirectoryOverride!, "settings*.json").Single();
                    var saved = System.Text.Json.JsonSerializer.Deserialize<UserSettings>(System.IO.File.ReadAllText(file))!;
                    Assert.Equal(2, saved.GetViewMode(ReferenceTableView.PickerIconSizeKey, -1));
                    sizes.SelectedIndex = 1;
                    UiThread.DoEvents();
                    Assert.Equal(Orientation.Horizontal, UiThread.Find<IconWrapPanel>(list).First().Orientation);
                    sizes.SelectedIndex = 0;
                    UiThread.DoEvents();

                    // Назад к таблице – модель снова в таблице, поле иконок и значки картинки спрятаны.
                    view.ApplyPickerMode(0, save: false);
                    UiThread.DoEvents();
                    Assert.False(pictures.IsVisible);
                    Assert.False(list.IsVisible);
                    Assert.True(grid.IsVisible);
                    Assert.False(catalog.IsFormMode);
                }
                finally
                {
                    window.Close();
                }
            });
        }
        finally
        {
            UserSettings.Current.SetViewMode(ReferenceTableView.PickerViewKey, was);
        }
    }

    /// <summary>ОТРИЦАТЕЛЬНЫЙ ОБЪЕКТ – НАЗВАНИЕ В ПЛИТКЕ КРАСНЫМ (решение пользователя, 07.10.2026).</summary>
    [Fact]
    public void Отрицательный_объект_название_красным()
    {
        Add("Доска", 5);
        var board = _db.Repo.FindCurrentObjectsByName(_db.Me, "Доска").Max();
        var n = DateTime.Now.AddMinutes(-2);
        var now = new DateTime(n.Year, n.Month, n.Day, n.Hour, n.Minute, 0);
        // Будущее «Удалить» – отрицательный плановый объект того же названия (обычный остаётся).
        _db.Repo.DeleteObjectParts(new[] { new MergePartInput(board, true, null, null, null) },
            now, now.AddDays(7), null, NoValues, NoValues);

        var converter = new RowNegativeConverter();
        UiThread.Run(() =>
        {
            var all = ObjectListTestFactory.All(_db.Repo, new State { CurrentSubjectId = _db.Me }, new Dialog(), new Shell());
            all.Activate();
            var rows = all.View!.Cast<System.Data.DataRowView>().Where(r => r["Название"].ToString()!.Trim() == "Доска").ToList();
            Assert.Contains(rows, r => (bool)converter.Convert(r, typeof(bool), null, System.Globalization.CultureInfo.InvariantCulture));
            Assert.Contains(rows, r => !(bool)converter.Convert(r, typeof(bool), null, System.Globalization.CultureInfo.InvariantCulture));

            all.ViewModeCode = 4;
            var view = new CurrentObjectsView { DataContext = all };
            var host = new Window { Content = view, Width = 900, Height = 600, ShowActivated = false, WindowStyle = WindowStyle.None };
            host.Show();
            UiThread.DoEvents();
            try
            {
                var list = (ListBox)view.FindName("IconList");
                var colors = UiThread.Find<TextBlock>(list).Where(t => t.Text.Trim() == "Доска")
                    .Select(t => ((System.Windows.Media.SolidColorBrush)t.Foreground).Color).ToList();
                Assert.Contains(System.Windows.Media.Color.FromRgb(0xC6, 0x28, 0x28), colors);
                Assert.Contains(System.Windows.Media.Colors.Black, colors);
            }
            finally
            {
                all.ViewModeCode = 0;
                host.Close();
            }
        });
    }

    /// <summary>
    /// ВИД ИКОНОК – КРУПНЫЕ, МЕЛКИЕ, СПИСОК (решение пользователя, 07.10.2026; во всех списках объектов с иконками, память – своя у окна): выбор рядом со
    /// значками картинки; мелкие – кружок и название справа строками, список – то же столбцами (прокрутка вбок);
    /// цвет названия – общий (отрицательный – красным); вид запоминается.
    /// </summary>
    [Fact]
    public void Вид_иконок_крупные_мелкие_список()
    {
        Add("Доска", 5);
        UiThread.Run(() =>
        {
            var current = new CurrentObjectsViewModel(_db.Repo, new State { CurrentSubjectId = _db.Me }, new Dialog(), new Shell());
            Assert.True(current.SupportsIconSizes); // во всех списках с иконками (прежде – только «Все объекты»)

            var all = ObjectListTestFactory.All(_db.Repo, new State { CurrentSubjectId = _db.Me }, new Dialog(), new Shell());
            Assert.True(all.SupportsIconSizes);
            Assert.Equal(new[] { "Крупные", "Мелкие", "Список" }, all.IconSizeChoices);
            all.Activate();
            all.ViewModeCode = 4;
            all.IconSize = CurrentObjectsViewModel.IconSizeNormal;
            var view = new CurrentObjectsView { DataContext = all };
            var host = new Window { Content = view, Width = 900, Height = 600, ShowActivated = false, WindowStyle = WindowStyle.None };
            host.Show();
            UiThread.DoEvents();
            try
            {
                var list = (ListBox)view.FindName("IconList");
                var box = UiThread.Find<ComboBox>(view).Single(c => ReferenceEquals(c.ItemsSource, all.IconSizeChoices) && c.IsVisible);
                Assert.Same(view.FindResource("IconItemNormal"), list.ItemTemplate);

                box.SelectedIndex = CurrentObjectsViewModel.IconSizeSmall;
                UiThread.DoEvents();
                Assert.Equal(CurrentObjectsViewModel.IconSizeSmall, all.IconSize);
                Assert.Same(view.FindResource("IconItemSmall"), list.ItemTemplate);
                Assert.Equal(Orientation.Horizontal, UiThread.Find<IconWrapPanel>(list).First().Orientation);
                Assert.Contains(UiThread.Find<TextBlock>(list), t => t.Text.Trim() == "Доска");

                all.IconSize = CurrentObjectsViewModel.IconSizeList;
                // ВИД – В ФАЙЛЕ НАСТРОЕК СРАЗУ (после перезапуска он прежде забывался: Save не вызывался).
                var file = System.IO.Directory.GetFiles(UserSettings.DirectoryOverride!, "settings*.json").Single();
                var saved = System.Text.Json.JsonSerializer.Deserialize<UserSettings>(System.IO.File.ReadAllText(file))!;
                Assert.Equal(CurrentObjectsViewModel.IconSizeList, saved.GetViewMode(all.SettingsKey + ": вид иконок", -1));
                UiThread.DoEvents();
                Assert.Same(view.FindResource("IconItemSmall"), list.ItemTemplate);
                Assert.Equal(Orientation.Vertical, UiThread.Find<IconWrapPanel>(list).First().Orientation);
                Assert.Equal(ScrollBarVisibility.Auto, ScrollViewer.GetHorizontalScrollBarVisibility(list));
                Assert.Equal(CurrentObjectsViewModel.IconSizeList, UserSettings.Current.GetViewMode(all.SettingsKey + ": вид иконок", 0));

                // ВЫБОР ПОМНИТСЯ (замечание пользователя, 07.10.2026): разметка переходит к другому окну и обратно – вид прежний.
                current.Activate();
                view.DataContext = current;
                UiThread.DoEvents();
                view.DataContext = all;
                UiThread.DoEvents();
                Assert.Equal(CurrentObjectsViewModel.IconSizeList, all.IconSize);
                Assert.Equal(CurrentObjectsViewModel.IconSizeList, box.SelectedIndex);
                Assert.Equal(CurrentObjectsViewModel.IconSizeList, UserSettings.Current.GetViewMode(all.SettingsKey + ": вид иконок", 0));

                // Новая модель окна (как после перезапуска) берёт запомненный вид.
                var again = ObjectListTestFactory.All(_db.Repo, new State { CurrentSubjectId = _db.Me }, new Dialog(), new Shell());
                Assert.Equal(CurrentObjectsViewModel.IconSizeList, again.IconSize);
            }
            finally
            {
                all.IconSize = CurrentObjectsViewModel.IconSizeNormal;
                all.ViewModeCode = 0;
                host.Close();
            }
        });
    }

    /// <summary>
    /// ТЕСТ 272 (в ветке – 267; решение пользователя, 15.10.2026): Пв и Ов в строке состояния иконок – сокращённо, «Пв=5», «Ов=2»;
    /// полным именем («Потребленное время: 5») среди пользовательских свойств их нет.
    /// </summary>
    [Fact]
    public void Тест272_Пв_Ов_в_строке_состояния_сокращённо()
    {
        Add("Стол", 5);
        using (var conn = new System.Data.OleDb.OleDbConnection(_db.ConnectionString))
        {
            conn.Open();
            using var cmd = new System.Data.OleDb.OleDbCommand(
                $"UPDATE [Объекты] SET [{Labor.ConsumedColumn}] = 5, [{Labor.SpentColumn}] = 2, [{WorkTimeRule.Column}] = 3", conn);
            cmd.ExecuteNonQuery();
        }

        UiThread.Run(() =>
        {
            var all = ObjectListTestFactory.All(_db.Repo, new State { CurrentSubjectId = _db.Me, ShowWorkTime = true }, new Dialog(), new Shell());
            all.Activate();
            all.ViewModeCode = 4;
            var texts = all.IconStatus.Where(s => s.Text is not null).Select(s => s.Text!).ToList();
            all.ViewModeCode = 0;
            Assert.Contains("Пв=5", texts);
            Assert.Contains("Ов=2", texts);
            Assert.DoesNotContain(texts, t => t.Contains("Потребленное") || t.Contains("Отработанное") || t.StartsWith("Пв:") || t.StartsWith("Ов:"));
            // ТЕСТ 313 (решение пользователя, 16.10.2026): Труд – расчётный, в таблицах объектов не выводится – ни в строке состояния, ни
            // в форме (служебный столбец), Пв и Ов – выводятся.
            Assert.DoesNotContain(texts, t => t.StartsWith(WorkTimeRule.Short + "="));
            Assert.True(AL.Data.ServiceColumn.Is(all.View!.Table!.Columns[WorkTimeRule.Column]));
            Assert.False(AL.Data.ServiceColumn.Is(all.View!.Table!.Columns[Labor.ConsumedColumn]));
        });
    }
}
