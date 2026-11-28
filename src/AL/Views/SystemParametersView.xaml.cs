using System.IO;
using System.Windows;
using System.Windows.Controls;
using AL.ViewModels;

namespace AL.Views;

public partial class SystemParametersView : UserControl
{
    public SystemParametersView() => InitializeComponent();

    /// <summary>
    /// ВЫБОР ОСНОВНОЙ ВАЛЮТЫ – ЗАКОНЧЕННОЕ ДЕЙСТВИЕ: закрыли список (или выбрали стрелками при закрытом списке) – выбранное
    /// уходит модели, а та спрашивает о пересчёте цен. Пока список раскрыт, выбор лишь ходит по пунктам – вопрос не задаётся.
    /// Отказ модель показывает сама: поле возвращается к прежней валюте (MainCurrencyItem). ОТЛОЖЕННО – выбор ещё разбирается.
    /// </summary>
    private void OnMainCurrencyChosen(object? sender, EventArgs e)
    {
        if (sender is not ComboBox box || DataContext is not SystemParametersViewModel vm)
        {
            return;
        }

        Dispatcher.BeginInvoke(new Action(() =>
        {
            if (box.SelectedItem is string chosen && !string.Equals(chosen, vm.MainCurrencyItem, StringComparison.Ordinal))
            {
                vm.MainCurrency = chosen;
            }
            else
            {
                box.SetCurrentValue(System.Windows.Controls.Primitives.Selector.SelectedItemProperty, vm.MainCurrencyItem);
            }
        }), System.Windows.Threading.DispatcherPriority.Background);
    }

    private void OnMainCurrencySelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (sender is ComboBox { IsDropDownOpen: false, IsKeyboardFocusWithin: true })
        {
            OnMainCurrencyChosen(sender, e);
        }
    }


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
            // В ИМЕНИ – ТЕКУЩАЯ ДАТА (решение пользователя, 01.10.2026): выгрузки разных дней не путаются и не
            // затирают друг друга. Импорт кладёт выбранный файл на место рабочей базы под стандартным именем.
            FileName = $"base_{System.DateTime.Now:dd.MM.yyyy}.accdb",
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

        if (FilePicker.Show(dlg, this) == true)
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

        var dlg = CreateImportDatabaseDialog(vm);
        if (FilePicker.Show(dlg, this) == true)
        {
            vm.ImportDatabaseFrom(dlg.FileName);
        }
    }

    internal static Microsoft.Win32.OpenFileDialog CreateImportDatabaseDialog(SystemParametersViewModel vm)
        => new()
        {
            Title = AL.Services.Lang.T("Импортировать базу из файла"),
            Filter = "База Access (*.accdb)|*.accdb",
            DefaultExt = ".accdb",
            CheckFileExists = true,
            // Импорт базы не связан с корреспонденцией. В готовой версии нет AL.sln,
            // и прежний запасной путь открывал пустые «Исходящие» вместо папки базы.
            InitialDirectory = vm.DatabaseFolder
        };
}
