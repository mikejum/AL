using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using AL.ViewModels;

namespace AL.Views;

/// <summary>
/// Окно «Корреспонденция»: что лежит в папках входящей и исходящей почты текущего субъекта.
/// Загрузка идёт тем же путём, что и из списка объектов, — со всеми её проверками.
/// </summary>
public partial class CorrespondenceView : UserControl
{
    public CorrespondenceView()
    {
        InitializeComponent();
        DataContextChanged += (_, e) => (e.OldValue as CorrespondenceViewModel)?.CommitCommonFolder();
    }

    private CorrespondenceViewModel? Vm => DataContext as CorrespondenceViewModel;

    /// <summary>Список перечитывается при КАЖДОМ показе: файлы могли появиться и снаружи.</summary>
    private void OnLoaded(object sender, RoutedEventArgs e) => Vm?.Reload();

    private void OnUnloaded(object sender, RoutedEventArgs e) => Vm?.CommitCommonFolder();

    private void OnCommonFolderLostFocus(object sender, KeyboardFocusChangedEventArgs e)
        => Vm?.CommitCommonFolder();

    private void OnCommonFolderKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter) return;
        Vm?.CommitCommonFolder();
        e.Handled = true;
    }

    /// <summary>
    /// ШИРИНА СТОЛБЦОВ ЗАПОМИНАЕТСЯ МЕЖДУ СЕАНСАМИ — как во всех таблицах Системы.
    ///
    /// Подписываемся при показе САМОЙ ТАБЛИЦЫ, а не окна: обе таблицы живут в общей разметке
    /// ярлыков (её создают по разу на каждый ярлык), и найти их по имени из окна нельзя.
    /// Ключ берётся из «Tag» — у списка писем и у формы столбцы разные, и мерить их одной
    /// меркой не годится.
    /// </summary>
    private void OnGridLoaded(object sender, RoutedEventArgs e)
    {
        if (sender is DataGrid grid && grid.Tag is string kind && kind.Length > 0)
        {
            GridStatePersistence.Track(grid, $"Корреспонденция – {kind}");
        }
    }

    private void OnRefresh(object sender, RoutedEventArgs e)
    {
        Vm?.Reload();

        // Кнопка не открывает другого окна — моргает зелёным (общее правило Системы).
        UiFlash.Ok(RefreshButton);
    }

    private void OnView(object sender, RoutedEventArgs e) => Vm?.ViewSelected();


    private void OnDelete(object sender, RoutedEventArgs e) => Vm?.DeleteSelected();

    private void OnLoad(object sender, RoutedEventArgs e) => Vm?.LoadSelected();

    /// <summary>«Папки»: общая и индивидуальные — своим окном.</summary>
    private void OnFolders(object sender, RoutedEventArgs e) => Vm?.OpenFolders();

    /// <summary>«Архив документов»: вся переписка базы, а не только файлы в папке.</summary>
    private void OnOperations(object sender, RoutedEventArgs e) => Vm?.OpenOperations();

    private void OnOpenDocument(object sender, RoutedEventArgs e) => Vm?.OpenDocument();

    /// <summary>Двойной щелчок по документу архива — открыть его (просмотр либо решение).</summary>
    private void OnArchiveReview(object sender, MouseButtonEventArgs e) => Vm?.OpenDocument();

    /// <summary>
    /// ОТМЕЧЕННЫЕ ПИСЬМА — из таблицы в модель: таблица живёт в общей разметке ярлыков, и
    /// привязать к ней список выбранного нечем (SelectedItems у таблицы не привязывается).
    /// Берём только у ВИДИМОЙ таблицы: разметка ярлыков создаёт её по разу на каждый ярлык, и
    /// перечитывание списка отзывается в обеих.
    /// </summary>
    private void OnLettersSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (Vm is not { } vm || sender is not DataGrid grid || !grid.IsVisible)
        {
            return;
        }

        vm.SelectedRows = grid.SelectedItems.OfType<LetterRow>().ToList();
    }

    /// <summary>
    /// «…» — типовое окно выбора папки по умолчанию открытого ярлыка (.NET 8 даёт его прямо
    /// в WPF, без обращений к Windows напрямую и без сторонних библиотек).
    /// </summary>
    private void OnPickCommon(object sender, RoutedEventArgs e)
    {
        if (Vm is not { } vm)
        {
            return;
        }

        var dlg = new Microsoft.Win32.OpenFolderDialog
        {
            Title = vm.ActiveTab == 1 ? "Исходящая корреспонденция" : "Входящая корреспонденция",
            Multiselect = false,
            InitialDirectory = vm.CommonFolder
        };

        if (dlg.ShowDialog() == true)
        {
            vm.CommonFolder = dlg.FolderName;
        }
    }
}
