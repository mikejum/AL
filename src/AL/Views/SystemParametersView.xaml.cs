using System;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using AL.ViewModels;

namespace AL.Views;

public partial class SystemParametersView : UserControl
{
    public SystemParametersView() => InitializeComponent();


    /// <summary>
    /// «Экспортировать базу в файл» — обычное окно сохранения, как у выгрузки таблиц
    /// (см. CurrentObjectsView.SaveReport). Окно живёт здесь, а не во view-модели: выбор
    /// файла — дело разметки, view-модель получает готовый путь.
    ///
    /// Начальная папка и имя подобраны под самый частый случай: положить копию поверх
    /// исходной базы проекта (base.accdb рядом с AL.sln), с которой программа начинает на
    /// чистом месте. Запущено не из проекта — предлагаем «Загрузки».
    /// </summary>
    private void OnExportDatabase(object sender, RoutedEventArgs e)
    {
        if (DataContext is not SystemParametersViewModel vm)
        {
            return;
        }

        var dlg = new Microsoft.Win32.SaveFileDialog
        {
            Title = "Экспортировать базу в файл",
            FileName = "base.accdb",
            Filter = "База Access (*.accdb)|*.accdb",
            DefaultExt = ".accdb",
            AddExtension = true,
            // Перезапись существующего файла — с вопросом (сам файл может оказаться эталоном).
            OverwritePrompt = true
        };

        var start = vm.ProjectFolder;
        if (string.IsNullOrEmpty(start) || !Directory.Exists(start))
        {
            // Папка загрузки — та, что задана пользователем в этом же окне (пусто — обычное
            // место «Загрузок»). Прежде здесь стоял свой «%USERPROFILE%\Downloads», и после
            // появления настройки два места разошлись бы.
            var downloads = AL.Services.DownloadFolder.Outgoing;
            start = Directory.Exists(downloads) ? downloads : null;
        }

        if (!string.IsNullOrEmpty(start))
        {
            dlg.InitialDirectory = start;
        }

        if (dlg.ShowDialog() == true)
        {
            vm.ExportDatabaseTo(dlg.FileName);
        }
    }

    /// <summary>«Импортировать базу из файла» — обычное окно открытия; замену делает view-модель.</summary>
    private void OnImportDatabase(object sender, RoutedEventArgs e)
    {
        if (DataContext is not SystemParametersViewModel vm)
        {
            return;
        }

        var dlg = new Microsoft.Win32.OpenFileDialog
        {
            Title = AL.Services.Lang.T("Импортировать базу из файла"),
            Filter = "База Access (*.accdb)|*.accdb",
            DefaultExt = ".accdb",
            CheckFileExists = true
        };

        var start = vm.ProjectFolder;
        if (string.IsNullOrEmpty(start) || !Directory.Exists(start))
        {
            var downloads = AL.Services.DownloadFolder.Outgoing;
            start = Directory.Exists(downloads) ? downloads : null;
        }

        if (!string.IsNullOrEmpty(start))
        {
            dlg.InitialDirectory = start;
        }

        if (dlg.ShowDialog() == true)
        {
            vm.ImportDatabaseFrom(dlg.FileName);
        }
    }
}
