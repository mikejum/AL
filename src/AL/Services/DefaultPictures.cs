using System.IO;

namespace AL.Services;

/// <summary>
/// КАРТИНКИ ИКОНОК ГОТОВОЙ ВЕРСИИ (решение пользователя, 23.10.2026). Папка <see cref="FolderName"/> лежит рядом с программой (её
/// кладёт сценарий «Собрать готовую версию» из release\pictures; набор собран из «Фото», «Рисунков», «Эмодзи» – при совпадении
/// названия по убыванию: фото, рисунок, эмодзи). В папку картинок базы (pics, <see cref="ObjectPictures"/>) копируются картинки,
/// которых там нет: при первом запуске (UserSettings.DefaultPicturesInstalled) и при каждой «Очистке базы» – так картинки по
/// умолчанию восстанавливаются очисткой. Своя картинка пользователя с тем же названием не заменяется. Лицензии – THIRD-PARTY-NOTICES.txt.
/// </summary>
public static class DefaultPictures
{
    public const string FolderName = "default-pics";
    private static readonly string[] CurrencyNames = { "Рубли", "Доллары", "Евро", "Иены" };

    /// <summary>Папка внутри сборки рядом с exe, включая отладочную версию.</summary>
    public static string? FindFolder()
    {
        var beside = Path.Combine(AppContext.BaseDirectory, FolderName);
        if (Directory.Exists(beside))
        {
            return beside;
        }

        return null;
    }

    /// <summary>При запуске – один раз: картинки по умолчанию в pics.</summary>
    public static void InstallOnce()
    {
        // Новые валютные картинки добавляются и в ранее установленный набор. Свои и явно удалённые не заменяем.
        foreach (var currency in CurrencyNames)
        {
            ObjectPictures.AdoptCurrency(currency, currency);
        }
        var settings = UserSettings.Current;
        var target = ObjectPictures.Folder;
        // Валюты устанавливаются отдельно и могут быть единственными файлами
        // после повторной распаковки программы в папку с прежними настройками.
        if (settings.DefaultPicturesInstalled && Directory.Exists(target)
            && Directory.EnumerateFiles(target).Any(file => ObjectPictures.IsImageFile(file)
                && !CurrencyNames.Contains(Path.GetFileNameWithoutExtension(file), StringComparer.OrdinalIgnoreCase)))
        {
            return;
        }

        var declined = settings.PicturesDeclined.ToHashSet(StringComparer.Ordinal);
        if (Restore(FindFolder(), target, declined) >= 0)
        {
            settings.DefaultPicturesInstalled = true;
            settings.Save();
        }
    }

    /// <summary>Скопировать в pics недостающие картинки из папки source; число скопированных, −1 – папки нет.</summary>
    public static int Restore(string? source) => Restore(source, ObjectPictures.Folder);

    /// <summary>При импорте прежние картинки сохраняются в своём профиле с именем резервной копии базы.</summary>
    public static void ValidateImportFiles(IReadOnlyDictionary<string, byte[]> files)
    {
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (name, bytes) in files)
        {
            if (name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0
                || !name.EndsWith(".png", StringComparison.OrdinalIgnoreCase)
                || !names.Add(name) || bytes is null)
                throw new InvalidDataException("Недопустимое имя или содержимое картинки в импортируемом файле.");
        }
    }

    public static void ReplaceAfterImport(string backupDatabase, IReadOnlyDictionary<string, byte[]>? files = null,
        List<string>? declined = null, string? targetDirectory = null)
    {
        var target = targetDirectory ?? ObjectPictures.Folder;
        var directory = Path.GetDirectoryName(target)!;
        var backupPictures = Path.Combine(directory, Path.GetFileNameWithoutExtension(backupDatabase) + "_pics");
        var staged = Path.Combine(directory, ".al-pics-" + Guid.NewGuid().ToString("N"));
        var moved = false;
        try
        {
            Directory.CreateDirectory(staged);
            if (files is null)
                Restore(FindFolder(), staged);
            else
                foreach (var (name, bytes) in files)
                    File.WriteAllBytes(Path.Combine(staged, name), bytes);

            if (Directory.Exists(target))
            {
                Directory.Move(target, backupPictures);
                moved = true;
            }
            Directory.Move(staged, target);
        }
        catch
        {
            if (moved)
                Directory.Move(backupPictures, target);
            throw;
        }
        finally
        {
            if (Directory.Exists(staged))
                Directory.Delete(staged, recursive: true);
        }

        var settings = UserSettings.Current;
        settings.PicturesDeclined = declined ?? new();
        settings.DefaultPicturesInstalled = files is not null || FindFolder() is not null;
        ObjectPictures.Refresh();
    }

    private static int Restore(string? source, string target, HashSet<string>? declined = null)
    {
        if (string.IsNullOrEmpty(source) || !Directory.Exists(source) || string.IsNullOrEmpty(target))
        {
            return -1;
        }

        var copied = 0;
        try
        {
            Directory.CreateDirectory(target);
            foreach (var file in Directory.GetFiles(source, "*.png"))
            {
                var to = Path.Combine(target, Path.GetFileName(file));
                if (File.Exists(to) || declined?.Contains(PictureMatch.Normalize(Path.GetFileNameWithoutExtension(file))) == true)
                {
                    continue;
                }

                try
                {
                    File.Copy(file, to);
                    copied++;
                }
                catch (Exception ex)
                {
                    DebugLog.Write($"картинка по умолчанию не скопирована: {file} – {ex.Message}");
                }
            }
        }
        catch (Exception ex)
        {
            DebugLog.Write($"картинки по умолчанию не восстановлены ({source}): {ex.Message}");
            return -1;
        }

        if (copied > 0)
        {
            ObjectPictures.Refresh();
            DebugLog.Write($"картинки по умолчанию: скопировано {copied}");
        }

        return copied;
    }
}
