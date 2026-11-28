using System.Windows.Media.Imaging;
using AL.Services;

namespace AL.ViewModels;

/// <summary>
/// ДЕЙСТВИЯ С КАРТИНКОЙ НАЗВАНИЯ – ОБЩИЕ ДЛЯ ВСЕХ ОКОН С ИКОНКАМИ (списки объектов, окно выбора «Добавить»; 07.10.2026):
/// выбрать (через окно «Картинка объекта»), дублировать с другого названия, очистить иконку. Сообщения и вопросы –
/// через службу диалогов окна, окно кадрирования – встроенное (оболочка окна).
/// </summary>
public static class ObjectPictureCommands
{
    /// <summary>Картинка для названия: окно «Картинка объекта» (масштаб и фокус), «Сохранить» – файл в pics.</summary>
    public static bool Edit(string? name, BitmapSource source, IShellHost? shell, IDialogService dialog)
    {
        if (name is not { Length: > 0 } || shell is null)
        {
            return false;
        }

        var panel = new AL.Views.PictureCropPanel(source, name, shell);
        if (shell.ShowModal(panel) != true || panel.Result is not { } icon)
        {
            return false;
        }

        return Guard(dialog, () => { ObjectPictures.Save(name, icon); return true; });
    }

    /// <summary>Картинка из файла (выбор либо перетаскивание из Проводника).</summary>
    public static bool EditFromFile(string? name, string path, IShellHost? shell, IDialogService dialog)
    {
        BitmapSource source;
        try
        {
            source = ObjectPictures.DecodeForEdit(path);
        }
        catch (Exception ex)
        {
            dialog.ShowError(Lang.F("Не удалось прочитать картинку «{0}».", System.IO.Path.GetFileName(path)) + "\n" + ex.Message);
            return false;
        }

        return Edit(name, source, shell, dialog);
    }

    /// <summary>Картинка из буфера обмена (из сети, из другой программы); null – в буфере её нет.</summary>
    public static bool EditFromClipboard(string? name, BitmapSource? source, IShellHost? shell, IDialogService dialog)
    {
        if (source is null)
        {
            dialog.ShowMessage(Lang.T("В буфере обмена нет картинки."));
            return false;
        }

        return Edit(name, source, shell, dialog);
    }

    /// <summary>Дублировать картинку названия <paramref name="from"/> для названия <paramref name="name"/>.</summary>
    public static bool Duplicate(string from, string? name, IDialogService dialog)
    {
        if (name is not { Length: > 0 })
        {
            return false;
        }

        if (string.Equals(ObjectPictures.FileNameOf(from), ObjectPictures.FileNameOf(name), StringComparison.OrdinalIgnoreCase))
        {
            dialog.ShowMessage(Lang.T("Это картинка самого объекта."));
            return false;
        }

        if (!ObjectPictures.Exists(from))
        {
            dialog.ShowMessage(Lang.F("Картинки «{0}» уже нет в папке pics.", from));
            return false;
        }

        if (ObjectPictures.Exists(name) && !dialog.Confirm(Lang.F("У «{0}» уже есть картинка. Заменить её?", name)))
        {
            return false;
        }

        return Guard(dialog, () => ObjectPictures.Copy(from, name));
    }

    /// <summary>Очистить иконку: картинка удаляется из папки pics (с вопросом).</summary>
    public static bool Clear(string? name, IDialogService dialog)
    {
        if (name is not { Length: > 0 } || !ObjectPictures.Exists(name))
        {
            return false;
        }

        if (!dialog.Confirm(Lang.F("Очистить иконку «{0}»? Картинка будет удалена из папки pics.", name)))
        {
            return false;
        }

        return Guard(dialog, () => ObjectPictures.Delete(name));
    }

    private static bool Guard(IDialogService dialog, Func<bool> write)
    {
        try
        {
            return write();
        }
        catch (Exception ex)
        {
            dialog.ShowError(Lang.T("Не удалось записать картинку.") + "\n" + ex.Message);
            return false;
        }
    }
}
