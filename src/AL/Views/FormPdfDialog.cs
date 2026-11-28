using System.IO;
using AL.Services;

namespace AL.Views;

/// <summary>Окно «Сохранить» для PDF формы (этап 2, 14.10.2026): имя – название формы, папка по умолчанию — собственная папка программы.</summary>
internal static class FormPdfDialog
{
    public static string? Ask(string name)
    {
        var invalid = Path.GetInvalidFileNameChars();
        var dlg = new Microsoft.Win32.SaveFileDialog
        {
            Title = Lang.T("Сохранить форму в PDF"),
            FileName = new string((name ?? string.Empty).Select(c => invalid.Contains(c) ? '_' : c).ToArray()),
            Filter = "PDF (*.pdf)|*.pdf",
            DefaultExt = ".pdf",
            AddExtension = true
        };

        var downloads = UserSettings.SettingsDirectory;
        if (Directory.Exists(downloads))
        {
            dlg.InitialDirectory = downloads;
        }

        return dlg.ShowDialog() == true ? dlg.FileName : null;
    }
}
