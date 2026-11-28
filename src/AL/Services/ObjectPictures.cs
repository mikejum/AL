using System.IO;
using System.Text;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace AL.Services;

/// <summary>
/// КАРТИНКИ ОБЪЕКТОВ ДЛЯ РЕЖИМА «ИКОНКИ» (решения пользователя, 06.10.2026):
/// <list type="bullet">
///   <item>папка <c>pics</c> внутри сборки (у внешней базы — своя подпапка профиля), заводится при первой записи;</item>
///   <item>картинка принадлежит НАЗВАНИЮ: файл зовётся как название объекта; запрещённые в имени файла знаки
///         заменяются похожими знаками Юникода (<see cref="FileNameOf"/>);</item>
///   <item>хранится уже обрезанный квадрат PNG <see cref="Size"/>×<see cref="Size"/> (круг дорисовывает окно);</item>
///   <item>переименование названия в «Свойствах объектов» переносит файл (<see cref="DataEvents.ObjectNameRenamed"/>),
///         удаление названия файлов не трогает; очистка базы – только при галочке «Заменить пользовательские картинки для иконок картинками по умолчанию» (17.10.2026, 24.10.2026).</item>
/// </list>
/// </summary>
public static class ObjectPictures
{
    /// <summary>Сторона хранимой картинки, точек.</summary>
    public const int Size = 256;

    /// <summary>Расширения, которые Windows читает сама (WIC): их принимает выбор файла и перетаскивание.</summary>
    public static readonly string[] Extensions = { ".png", ".jpg", ".jpeg", ".bmp", ".gif", ".tif", ".tiff" };

    private static string _folder = string.Empty;
    private static readonly Dictionary<string, (DateTime Stamp, ImageSource Image)> Cache = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Номер изменения: растёт при всякой записи, удалении, переносе – по нему окна перечитывают картинки.</summary>
    public static int Version { get; private set; }

    public static event Action? Changed;

    /// <summary>Слабые подписчики: окна объектов слушают смену картинок, не удерживая себя в памяти.</summary>
    private static readonly List<WeakReference<Action>> Listeners = new();

    /// <summary>
    /// Слушать смену картинок СЛАБО: держит обработчик сам подписчик (полем), служба помнит лишь слабую ссылку –
    /// окна выбора создаются заново (вложенные окна обмена и т. п.), и сильная подписка копила бы их.
    /// </summary>
    public static void Listen(Action handler)
    {
        lock (Listeners)
        {
            Listeners.RemoveAll(w => !w.TryGetTarget(out _));
            Listeners.Add(new WeakReference<Action>(handler));
        }
    }

    /// <summary>Картинки остаются внутри программы даже при явно открытой внешней базе.</summary>
    public static string FolderForDatabase(string databasePath)
    {
        var full = Path.GetFullPath(databasePath);
        var beside = string.Equals(Path.GetDirectoryName(full), Path.TrimEndingDirectorySeparator(AppContext.BaseDirectory), StringComparison.OrdinalIgnoreCase)
            || (AppInstance.IsProgramBase && string.Equals(full, AppInstance.BasePath, StringComparison.OrdinalIgnoreCase));
        if (beside) return Path.Combine(UserSettings.SettingsDirectory, "pics");
        var hash = System.Security.Cryptography.SHA256.HashData(Encoding.UTF8.GetBytes(full.ToLowerInvariant()));
        return Path.Combine(UserSettings.SettingsDirectory, "profiles", Convert.ToHexString(hash.Take(4).ToArray()), "pics");
    }

    /// <summary>Привязать локальную папку картинок к выбранной базе.</summary>
    public static void Init(string databasePath)
    {
        _folder = FolderForDatabase(databasePath);
        Cache.Clear();
        RenamedAway.Clear();
        DataEvents.ObjectNameRenamed -= OnRenamed;
        DataEvents.ObjectNameRenamed += OnRenamed;
        Touch();
    }

    public static string Folder => _folder;

    /// <summary>Подходит ли файл по расширению.</summary>
    public static bool IsImageFile(string path)
        => Extensions.Contains(Path.GetExtension(path), StringComparer.OrdinalIgnoreCase);

    // Запрещённые в имени файла знаки → похожие знаки Юникода: имя остаётся читаемым и однозначным.
    private static readonly Dictionary<char, char> Lookalike = new()
    {
        ['\\'] = '⧵', ['/'] = '∕', [':'] = '꞉', ['*'] = '∗', ['?'] = '？',
        ['"'] = '＂', ['<'] = '＜', ['>'] = '＞', ['|'] = '｜'
    };

    private static readonly HashSet<string> Reserved = new(StringComparer.OrdinalIgnoreCase)
    {
        "CON", "PRN", "AUX", "NUL", "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9",
        "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9"
    };

    /// <summary>Имя файла картинки по названию объекта (с расширением .png).</summary>
    public static string FileNameOf(string name)
    {
        var sb = new StringBuilder(name.Trim().Length);
        foreach (var c in name.Trim())
        {
            sb.Append(Lookalike.TryGetValue(c, out var s) ? s : c < ' ' ? '_' : c);
        }

        // Точка в конце имени Windows отбрасывает – заменяем похожей.
        while (sb.Length > 0 && sb[^1] == '.')
        {
            sb[^1] = '․';
        }

        var file = sb.ToString();
        if (file.Length == 0 || Reserved.Contains(file))
        {
            file += "_";
        }

        return file + ".png";
    }

    public static string PathOf(string name) => Path.Combine(_folder, FileNameOf(name));

    /// <summary>Есть ли картинка названия; своей нет – подбирается похожая (<see cref="AdoptSimilar"/>).</summary>
    public static bool Exists(string? name)
        => !string.IsNullOrWhiteSpace(name) && _folder.Length > 0 && (File.Exists(PathOf(name)) || AdoptSimilar(name));

    /// <summary>Свой файл названия – без подбора похожей.</summary>
    private static bool HasFile(string name) => _folder.Length > 0 && File.Exists(PathOf(name));

    // Имена картинок папки (без расширения) и названия, которым похожей не нашлось, – на отметку времени папки: окна спрашивают
    // о картинке при каждой отрисовке иконки, перебирать папку каждый раз незачем.
    private static DateTime _namesStamp;
    private static List<string> _names = new();
    private static readonly HashSet<string> NoMatch = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// ПОХОЖАЯ КАРТИНКА (решения пользователя, 24.10.2026): у названия своей нет – ищется по правилам <see cref="PictureMatch"/>
    /// («Лён» – для «Лен», «Помидор» – для «Помидоры», «Яблоко раннее» – для «Яблоко») и КОПИРУЕТСЯ под названием объекта. Название,
    /// у которого иконку очистили, не подбирается (<see cref="UserSettings.PicturesDeclined"/>). Окна не извещаются: зовут с отрисовки,
    /// а сама она картинку уже получает.
    /// </summary>
    private static bool AdoptSimilar(string name)
    {
        try
        {
            if (!Directory.Exists(_folder) || IsDeclined(name) || RenamedAway.Contains(PictureMatch.Normalize(name)))
            {
                return false;
            }

            var stamp = Directory.GetLastWriteTimeUtc(_folder);
            if (stamp != _namesStamp)
            {
                _namesStamp = stamp;
                _names = Directory.GetFiles(_folder, "*.png").Select(Path.GetFileNameWithoutExtension).OfType<string>().ToList();
                NoMatch.Clear();
            }

            var own = Path.GetFileNameWithoutExtension(FileNameOf(name));
            if (NoMatch.Contains(own))
            {
                return false;
            }

            var match = PictureMatch.Find(own, _names);
            if (match is null || string.Equals(match, own, StringComparison.OrdinalIgnoreCase))
            {
                NoMatch.Add(own);
                return false;
            }

            File.Copy(Path.Combine(_folder, match + ".png"), PathOf(name));
            DebugLog.Write($"картинка «{match}» скопирована для «{name.Trim()}»");
            return true;
        }
        catch (Exception ex)
        {
            DebugLog.Write($"похожая картинка для «{name}» не подобрана: {ex.Message}");
            return false;
        }
    }

    /// <summary>
    /// НАЗВАНИЯ, ПЕРЕИМЕНОВАННЫЕ В ЭТОМ СЕАНСЕ (тест 501, 27.10.2026): картинка переехала к новому названию, а плитки с прежним
    /// списком (спрятанное окно «Иконок») ещё спрашивают картинку прежнего – и подбор похожей возвращал её под прежним именем
    /// («Стул венский» → «Стул.png»). Прежнее название похожую не подбирает до конца сеанса; своя картинка (Save, Copy) или
    /// переименование обратно снимают запрет.
    /// </summary>
    private static readonly HashSet<string> RenamedAway = new(StringComparer.Ordinal);

    private static bool IsDeclined(string name)
        => UserSettings.Current.PicturesDeclined.Contains(PictureMatch.Normalize(name), StringComparer.Ordinal);

    /// <summary>Иконку очистили – похожую не подбирать; картинку поставили – снова можно.</summary>
    private static void SetDeclined(string name, bool declined)
    {
        var key = PictureMatch.Normalize(name);
        if (!declined)
        {
            RenamedAway.Remove(key);
        }

        var list = UserSettings.Current.PicturesDeclined;
        if (declined == list.Contains(key, StringComparer.Ordinal))
        {
            return;
        }

        if (declined)
        {
            list.Add(key);
        }
        else
        {
            list.RemoveAll(k => k == key);
        }

        UserSettings.Current.Save();
    }

    /// <summary>Картинка названия (null – нет). Файл не держится открытым: его можно заменить или удалить.</summary>
    public static ImageSource? Load(string? name)
    {
        if (!Exists(name))
        {
            return null;
        }

        var path = PathOf(name!);
        try
        {
            var stamp = File.GetLastWriteTimeUtc(path);
            if (Cache.TryGetValue(path, out var hit) && hit.Stamp == stamp)
            {
                return hit.Image;
            }

            var image = Decode(path, Size);
            Cache[path] = (stamp, image);
            return image;
        }
        catch
        {
            return null; // испорченный файл – как будто картинки нет
        }
    }

    /// <summary>Прочитать картинку из файла (любой из <see cref="Extensions"/>); <paramref name="decodeWidth"/> – уменьшить при чтении.</summary>
    public static BitmapSource Decode(string path, int decodeWidth = 0)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        var bmp = new BitmapImage();
        bmp.BeginInit();
        bmp.CacheOption = BitmapCacheOption.OnLoad;
        bmp.CreateOptions = BitmapCreateOptions.IgnoreColorProfile;
        if (decodeWidth > 0)
        {
            bmp.DecodePixelWidth = decodeWidth;
        }

        bmp.StreamSource = stream;
        bmp.EndInit();
        bmp.Freeze();
        return bmp;
    }

    /// <summary>Наибольшая сторона исходника в конвертере: крупные снимки уменьшаются при чтении.</summary>
    private const int EditMax = 2048;

    /// <summary>
    /// Исходник для конвертера: не больше <see cref="EditMax"/> по ширине и повёрнутый, как велит метка EXIF
    /// (снимки с телефона иначе лежали бы на боку).
    /// </summary>
    public static BitmapSource DecodeForEdit(string path)
    {
        int width;
        ushort orientation = 1;
        using (var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
        {
            var frame = BitmapDecoder.Create(stream, BitmapCreateOptions.DelayCreation, BitmapCacheOption.None).Frames[0];
            width = frame.PixelWidth;
            try
            {
                if (frame.Metadata is BitmapMetadata meta && meta.GetQuery("/app1/ifd/{ushort=274}") is ushort o)
                {
                    orientation = o;
                }
            }
            catch
            {
                // меток нет либо формат их не знает
            }
        }

        BitmapSource image = Decode(path, width > EditMax ? EditMax : 0);
        var angle = orientation switch { 3 => 180, 6 => 90, 8 => 270, _ => 0 };
        if (angle != 0)
        {
            image = new TransformedBitmap(image, new RotateTransform(angle));
            image.Freeze();
        }

        return image;
    }

    /// <summary>
    /// ФОН КАРТИНКИ – ПО ЕЁ КРАЮ (решение пользователя, 06.10.2026): им заливается часть круга, не покрытая картинкой.
    /// Точки периметра огрубляются до 16 уровней на канал; цвет, занявший не меньше четверти периметра, – фон (среднее
    /// его точек), иначе – среднее всего периметра. Край в основном прозрачный – null: фон прозрачный.
    /// </summary>
    public static Color? BackgroundOf(BitmapSource image)
    {
        var src = new FormatConvertedBitmap(image, PixelFormats.Bgra32, null, 0);
        int w = src.PixelWidth, h = src.PixelHeight;
        if (w == 0 || h == 0)
        {
            return null;
        }

        var edge = new List<byte[]>();
        void Take(int x, int y, int width, int height)
        {
            var px = new byte[width * height * 4];
            src.CopyPixels(new System.Windows.Int32Rect(x, y, width, height), px, width * 4, 0);
            for (var i = 0; i < px.Length; i += 4)
            {
                edge.Add(new[] { px[i], px[i + 1], px[i + 2], px[i + 3] });
            }
        }

        Take(0, 0, w, 1);
        if (h > 1)
        {
            Take(0, h - 1, w, 1);
        }

        if (h > 2)
        {
            Take(0, 1, 1, h - 2);
            if (w > 1)
            {
                Take(w - 1, 1, 1, h - 2);
            }
        }

        var opaque = edge.Where(p => p[3] >= 128).ToList();
        if (opaque.Count * 2 < edge.Count)
        {
            return null;
        }

        static Color Average(IReadOnlyCollection<byte[]> points) => Color.FromRgb(
            (byte)points.Average(p => p[2]), (byte)points.Average(p => p[1]), (byte)points.Average(p => p[0]));

        var main = opaque.GroupBy(p => (p[0] >> 4, p[1] >> 4, p[2] >> 4)).OrderByDescending(g => g.Count()).First();
        return main.Count() * 4 >= opaque.Count ? Average(main.ToList()) : Average(opaque);
    }

    /// <summary>Записать картинку названия (квадрат <see cref="Size"/>; иной размер приводится).</summary>
    public static void Save(string name, BitmapSource image)
    {
        Directory.CreateDirectory(_folder);
        var path = PathOf(name);
        var temp = path + ".tmp";
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(image));
        using (var file = File.Create(temp))
        {
            encoder.Save(file);
        }

        File.Move(temp, path, overwrite: true);
        SetDeclined(name, false);
        Touch();
    }

    /// <summary>Дублировать картинку названия <paramref name="from"/> для <paramref name="to"/> (прежняя у <paramref name="to"/> заменяется).</summary>
    public static bool Copy(string from, string to)
    {
        if (!Exists(from) || string.Equals(FileNameOf(from), FileNameOf(to), StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        File.Copy(PathOf(from), PathOf(to), overwrite: true);
        SetDeclined(to, false);
        Touch();
        return true;
    }

    /// <summary>
    /// Картинка исходного названия – итоговому, если у итогового своей нет («Изменить» с новым названием, «Разрезать»; решение
    /// пользователя, 11.10.2026). Сбой файла – не повод отменять записанную операцию: в журнал.
    /// </summary>
    public static void CopyIfMissing(string? from, string? to)
    {
        var f = (from ?? string.Empty).Trim();
        var t = (to ?? string.Empty).Trim();
        if (f.Length == 0 || t.Length == 0 || _folder.Length == 0 || HasFile(t))
        {
            return;
        }

        try
        {
            Copy(f, t);
        }
        catch (Exception ex)
        {
            DebugLog.Write($"картинка «{f}» → «{t}» не скопирована: {ex.Message}");
        }
    }

    /// <summary>Назначить денежному названию картинку выбранной валюты, сохраняя собственную картинку пользователя.</summary>
    public static void AdoptCurrency(string? name, string? currency)
    {
        if (string.IsNullOrWhiteSpace(name) || string.IsNullOrWhiteSpace(currency) || _folder.Length == 0
            || HasFile(name) || IsDeclined(name)) return;
        try
        {
            Directory.CreateDirectory(_folder);
            var normalized = PictureMatch.Normalize(currency);
            var canonical = normalized switch
            {
                "рубль" or "рубли" or "российский рубль" or "российские рубли" or "rub" or "rur" => "Рубли",
                "доллар" or "доллары" or "доллар сша" or "доллары сша" or "usd" => "Доллары",
                "евро" or "eur" => "Евро",
                "иена" or "иены" or "йена" or "йены" or "японская иена" or "jpy" => "Иены",
                _ => currency.Trim(),
            };
            // Сначала пользовательская картинка валюты, затем штатный набор — он доступен и в существующей базе.
            var source = new[] { currency.Trim(), canonical }
                .Select(c => PathOf(c)).FirstOrDefault(File.Exists);
            if (source is null && DefaultPictures.FindFolder() is { } defaults)
            {
                var candidates = Directory.GetFiles(defaults, "*.png");
                var match = PictureMatch.Find(canonical, candidates.Select(Path.GetFileNameWithoutExtension).OfType<string>());
                source = match is null ? null : Path.Combine(defaults, match + ".png");
            }
            if (source is null) return;
            File.Copy(source, PathOf(name), overwrite: false);
            SetDeclined(name, false);
            Touch();
        }
        catch (Exception ex)
        {
            DebugLog.Write($"картинка валюты «{currency}» для «{name}» не назначена: {ex.Message}");
        }
    }

    /// <summary>Очистить иконку: удалить картинку названия из папки.</summary>
    public static bool Delete(string name)
    {
        if (!HasFile(name))
        {
            return false;
        }

        File.Delete(PathOf(name));
        SetDeclined(name, true);
        Touch();
        return true;
    }

    /// <summary>
    /// Удалить все картинки иконок – файлы папки pics (решение пользователя, 17.10.2026: «Очистить базу» при галочке «Заменить
    /// пользовательские картинки для иконок картинками по умолчанию»; затем – картинки по умолчанию, DefaultPictures). Сама папка остаётся; файл, который удалить не удалось (занят), – в журнал, очистка не срывается.
    /// </summary>
    public static void DeleteAll()
    {
        if (string.IsNullOrEmpty(_folder) || !Directory.Exists(_folder))
        {
            return;
        }

        foreach (var file in Directory.GetFiles(_folder))
        {
            try
            {
                File.Delete(file);
            }
            catch (Exception ex)
            {
                DebugLog.Write($"Картинка иконки не удалена при очистке базы: {file} – {ex.Message}");
            }
        }

        // Картинки заменены картинками по умолчанию – отказы от похожих картинок тоже забываются.
        if (UserSettings.Current.PicturesDeclined.Count > 0)
        {
            UserSettings.Current.PicturesDeclined.Clear();
            UserSettings.Current.Save();
        }

        Cache.Clear();
        Touch();
    }

    /// <summary>Название переименовано – картинка переезжает следом (если у нового названия своей нет).</summary>
    private static void OnRenamed(string oldName, string newName)
    {
        try
        {
            var caseOnly = string.Equals(FileNameOf(oldName), FileNameOf(newName), StringComparison.OrdinalIgnoreCase);
            if (HasFile(oldName) && (caseOnly || !HasFile(newName))
                && !string.Equals(FileNameOf(oldName), FileNameOf(newName), StringComparison.Ordinal))
            {
                if (caseOnly)
                {
                    // Сменился только регистр букв: Windows такие имена не различает – через временное.
                    var temp = PathOf(oldName) + ".ren";
                    File.Move(PathOf(oldName), temp);
                    File.Move(temp, PathOf(newName));
                }
                else
                {
                    File.Move(PathOf(oldName), PathOf(newName));
                    RenamedAway.Add(PictureMatch.Normalize(oldName));
                }

                RenamedAway.Remove(PictureMatch.Normalize(newName));
                Touch();
            }
        }
        catch
        {
            // Переименование названия из-за картинки не срывается: она просто останется под прежним именем.
        }
    }

    /// <summary>Папку изменили снаружи (картинки по умолчанию – DefaultPictures): окна перерисовывают иконки.</summary>
    public static void Refresh()
    {
        Cache.Clear();
        Touch();
    }

    private static void Touch()
    {
        Version++;
        Changed?.Invoke();
        List<Action> alive;
        lock (Listeners)
        {
            alive = Listeners.Select(w => w.TryGetTarget(out var a) ? a : null).OfType<Action>().ToList();
        }

        foreach (var listener in alive)
        {
            listener();
        }
    }
}
