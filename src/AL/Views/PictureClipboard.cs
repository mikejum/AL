using System.Windows;
using System.Windows.Media.Imaging;
using AL.Services;

namespace AL.Views;

/// <summary>Что лежит в буфере обмена для вставки картинки: своя (название), файл либо рисунок; всё пусто – ничего.</summary>
public sealed record PictureClipboardContent(string? From, string? File, BitmapSource? Image);

/// <summary>
/// БУФЕР ОБМЕНА ДЛЯ КАРТИНОК ОБЪЕКТОВ – общий для окон с иконками (07.10.2026). Копирование кладёт картинку (для других
/// программ) и пометку названия (дублирование у нас); вставка узнаёт свою пометку, файл из Проводника, PNG браузера и
/// рисунок Windows.
/// </summary>
public static class PictureClipboard
{
    /// <summary>Формат «картинка объекта такого-то названия» – для дублирования без конвертера.</summary>
    public const string Format = "AL.ObjectPicture";

    /// <summary>Фильтр окна выбора файла.</summary>
    public static string ImageFilter()
        => Lang.T("Картинки") + "|" + string.Join(";", ObjectPictures.Extensions.Select(x => "*" + x));

    /// <summary>Копировать картинку названия в буфер (нет картинки – ничего).</summary>
    public static void Copy(string? name)
    {
        if (!ObjectPictures.Exists(name))
        {
            return;
        }

        try
        {
            var data = new DataObject();
            data.SetData(Format, name);
            if (ObjectPictures.Load(name) is BitmapSource image)
            {
                data.SetImage(image);
            }

            Clipboard.SetDataObject(data, true);
        }
        catch
        {
            // буфер занят другой программой – копирование просто не состоялось
        }
    }

    /// <summary>Прочитать буфер для вставки.</summary>
    public static PictureClipboardContent Read()
    {
        try
        {
            var data = Clipboard.GetDataObject();
            if (data?.GetDataPresent(Format) == true)
            {
                return new(data.GetData(Format) as string, null, null);
            }

            if (data?.GetData(DataFormats.FileDrop) is string[] files && files.FirstOrDefault(ObjectPictures.IsImageFile) is { } f)
            {
                return new(null, f, null);
            }

            BitmapSource? image = null;
            if (data?.GetDataPresent("PNG") == true && data.GetData("PNG") is System.IO.Stream png)
            {
                // Браузеры кладут и PNG – он сохраняет прозрачность, в отличие от рисунка Windows.
                image = BitmapFrame.Create(png, BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
            }
            else if (Clipboard.ContainsImage())
            {
                image = Clipboard.GetImage();
            }

            image?.Freeze();
            return new(null, null, image);
        }
        catch
        {
            // буфер занят или картинка в нём испорчена – как будто её нет
            return new(null, null, null);
        }
    }
}
