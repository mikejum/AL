using System.Collections.ObjectModel;
using System.Globalization;
using AL.Data;
using AL.Services;
using AL.Services.Exchange;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace AL.ViewModels;

/// <summary>
/// СПИСОК ИЗВЕЩЕНИЙ – два окна одной разметки (решение пользователя, 12.10.2026; прежде – документы сделок):
///   • «6. Извещения» – полученные извещения, по которым получение ещё не оформлено: «Оформить получение» открывает
///     окно «Получить» с объектами извещения (DealFlow.Receive); при входе входящие принимаются сами, если так настроено
///     (см. IAppState.AutoLoadMail);
///   • «Архив документов» (ярлык «Корреспонденции») – все извещения базы, наши и полученные, с поиском.
///
/// СВЯЗЬ С УЧЁТОМ: извещение помнит блок (наше – блок передачи, полученное – блок оформленного получения); из архива есть
/// переход к этому блоку в «Операциях», а из «Операций» и списков объектов – обратно к извещению (OpenBlock, SelectId).
/// </summary>
public sealed partial class DealListViewModel : PageViewModel
{
    private readonly IReferenceRepository _repo;
    private readonly IAppState _appState;
    private readonly IDialogService _dialog;
    private readonly IShellHost _shell;
    private readonly bool _archive;

    public DealListViewModel(IReferenceRepository repo, IAppState appState, IDialogService dialog,
        IShellHost shell, bool archive)
    {
        _repo = repo;
        _appState = appState;
        _dialog = dialog;
        _shell = shell;
        _archive = archive;
    }

    public IShellHost Shell => _shell;

    // Title прежний – ключ настроек и памяти меню; подписи – «Извещения» (решение пользователя, 12.10.2026; прежде «Документы»,
    // «Одобрить/Отклонить»).
    public override string Title => _archive ? "Архив документов" : "20. Одобрить/Отклонить";

    public override string MenuTitle => _archive ? Title : "3. Извещения";   // 28.10.2026: отчёты – свой раздел;   // 23.10.2026: «Шаблоны» ушли из меню; 13.10.2026: под «4. Трассировкой» (прежде 4-й)

    public override string HeaderText => _archive ? "Архив извещений" : "1. Извещения";

    public override string HelpTopic => "Извещения";

    /// <summary>Архив: все извещения; иначе — полученные, по которым получение не оформлено.</summary>
    public bool IsArchive => _archive;

    /// <summary>Открыть архив на этой строке (ID записи архива) — переход из учёта к документу.</summary>
    public int? SelectId { get; set; }

    public ObservableCollection<DealRow> Rows { get; } = new();

    private readonly List<DealRow> _all = new();

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(FormFields))]
    [NotifyPropertyChangedFor(nameof(PositionText))]
    [NotifyPropertyChangedFor(nameof(CanReceive))]
    [NotifyPropertyChangedFor(nameof(CanView))]
    [NotifyPropertyChangedFor(nameof(HasBlock))]
    private DealRow? _selected;

    partial void OnSelectedChanged(DealRow? value) => NotifyNavRecord();

    [ObservableProperty]
    private bool _isFormMode;

    // ==================== Поиск (архив) ====================

    /// <summary>Строка поиска по всем текстовым полям — как в панели фильтрации списков объектов.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSearchText))]
    private string _searchText = string.Empty;

    partial void OnSearchTextChanged(string value) => ApplyFilter();

    public bool HasSearchText => !string.IsNullOrEmpty(SearchText);

    [RelayCommand]
    private void ClearSearch() => SearchText = string.Empty;

    /// <summary>По строке можно оформить получение: полученное извещение без оформленного получения.</summary>
    public bool CanReceive => Selected is { Received: true } s && s.Record.Block is not > 0;

    public void DeleteSelected()
    {
        if (!CanReceive || Selected is not { } row) return;
        if (!_dialog.Confirm("Удалить загруженное извещение?", "Извещения")) return;
        if (!_repo.DeletePendingDealDocument(row.Id))
            _dialog.ShowMessage("Извещение уже удалено или по нему оформлено получение.");
        Reload();
    }

    /// <summary>Строку можно открыть (любой документ).</summary>
    public bool CanView => Selected is not null;

    /// <summary>У выделенного документа есть записанный по нему блок операций.</summary>
    public bool HasBlock => Selected?.Record.Block is > 0;

    // ==================== Форма ====================

    private static readonly List<FieldEntry> NoFields = new();

    public IReadOnlyList<FieldEntry> FormFields
    {
        get
        {
            if (Selected is not { } row)
            {
                return NoFields;
            }

            var doc = row.Document;
            return new List<FieldEntry>
            {
                Field("№", row.NumberText),
                Field("Момент создания", row.MomentText),
                Field("Отправитель", row.Sender),
                Field("Получатель", row.Receiver),
                Field("Блок", row.BlockText),
                Field("Объекты", doc is null ? string.Empty : ItemsText(doc))
            };
        }
    }

    private static FieldEntry Field(string name, string value)
        => new() { Name = name, Value = value, IsReadOnly = true };

    /// <summary>Объекты извещения одной строкой: «Название 3; Название 1,5 кг – 10-09-2026 12:00».</summary>
    public static string ItemsText(DealDocument side)
    {
        if (side.Items.Count == 0)
        {
            return string.Empty;
        }

        // Величина – первый показатель больше нуля в порядке измерителей (К, М, Н, О, Д, П); масса –
        // с «кг», как прежде, новые измерители – с сокращением столбца (О, Д, П): единиц у них нет.
        var items = side.Items.Select(i =>
        {
            var amounts = i.Amounts;
            var m = Measures.All.FirstOrDefault(x => amounts.Value(x) > 0m) ?? Measures.Sum;
            var value = amounts.Value(m).ToString(m.IsInteger ? "0" : m.IsMoney ? "0.##" : "0.####", CultureInfo.CurrentCulture);
            var unit = m == Measures.Mass ? " " + Lang.T("кг")
                : m.IsPiece || m.IsMoney ? string.Empty
                : " " + Lang.T(m.Short);
            return $"{i.Name} {value}{unit}";
        });
        var when = side.Moment is { } m ? " – " + m.ToString("dd-MM-yyyy HH:mm", CultureInfo.CurrentCulture) : string.Empty;
        return string.Join("; ", items) + when;
    }

    // ==================== Навигация ====================

    public string PositionText
    {
        get
        {
            if (Rows.Count == 0)
            {
                return "0 / 0";
            }

            var index = Selected is null ? -1 : Rows.IndexOf(Selected);
            return $"{Math.Max(index, 0) + 1} / {Rows.Count}";
        }
    }

    private bool CanGoBackRecord() => Rows.Count > 0 && (Selected is null ? -1 : Rows.IndexOf(Selected)) > 0;

    private bool CanGoForwardRecord() => Rows.Count > 0 && (Selected is null ? -1 : Rows.IndexOf(Selected)) < Rows.Count - 1;

    private void NotifyNavRecord()
    {
        FirstRecordCommand.NotifyCanExecuteChanged();
        PrevRecordCommand.NotifyCanExecuteChanged();
        NextRecordCommand.NotifyCanExecuteChanged();
        LastRecordCommand.NotifyCanExecuteChanged();
    }

    [RelayCommand(CanExecute = nameof(CanGoBackRecord))]
    private void FirstRecord() => Move(-2);

    [RelayCommand(CanExecute = nameof(CanGoBackRecord))]
    private void PrevRecord() => Move(-1);

    [RelayCommand(CanExecute = nameof(CanGoForwardRecord))]
    private void NextRecord() => Move(1);

    [RelayCommand(CanExecute = nameof(CanGoForwardRecord))]
    private void LastRecord() => Move(2);

    private void Move(int where)
    {
        if (Rows.Count == 0)
        {
            return;
        }

        var index = Selected is null ? 0 : Math.Max(0, Rows.IndexOf(Selected));
        index = where switch
        {
            -2 => 0,
            -1 => Math.Max(0, index - 1),
            1 => Math.Min(Rows.Count - 1, index + 1),
            _ => Rows.Count - 1
        };
        Selected = Rows[index];
    }

    // ==================== Чтение ====================

    /// <summary>Идёт автоприём корреспонденции — повторный вызов его не дублирует.</summary>
    private bool _autoLoading;

    /// <summary>
    /// ВХОДЯЩАЯ ПОЧТА ПРИНИМАЕТСЯ САМА при входе в «Принять решение», если включена
    /// автозагрузка (решение пользователя): отдельная кнопка была лишним шагом.
    ///
    /// ⚠️ ЗОВЁТСЯ НЕ ИЗ ЗАГРУЗКИ СТРАНИЦЫ, А ПОСЛЕ НЕЁ (см. DealListView.OnLoaded): приём
    /// показывает сообщения окном поверх страницы, а окно — это вложенный цикл сообщений;
    /// открытый внутри события Loaded, он не давал странице отрисоваться и вешал программу
    /// (замечено пользователем).
    /// </summary>
    public void AutoLoadMailIfEnabled()
    {
        if (_archive || !_appState.AutoLoadMail || _autoLoading)
        {
            return;
        }

        _autoLoading = true;
        try
        {
            LoadAllMail(quiet: true);
        }
        finally
        {
            _autoLoading = false;
        }

        Reload();
    }

    /// <summary>Перечитать архив: в «Извещениях» — полученные без оформленного получения, в архиве — всё.</summary>
    public void Reload()
    {
        var keepId = SelectId ?? Selected?.Id;
        SelectId = null;
        _all.Clear();
        foreach (var record in _repo.GetDealDocuments())
        {
            if (!_archive && !(record.Received && record.Block is not > 0))
            {
                continue;
            }

            _all.Add(new DealRow(record));
        }

        ApplyFilter();
        Selected = Rows.FirstOrDefault(r => r.Id == keepId) ?? Rows.FirstOrDefault();
        OnPropertyChanged(nameof(PositionText));
    }

    private void ApplyFilter()
    {
        var search = SearchText.Trim();
        var keep = Selected;

        Rows.Clear();
        foreach (var row in _all)
        {
            if (search.Length > 0 && row.SearchLine.IndexOf(search, StringComparison.CurrentCultureIgnoreCase) < 0)
            {
                continue;
            }

            Rows.Add(row);
        }

        if (keep is not null && Rows.Contains(keep) && !ReferenceEquals(Selected, keep))
        {
            Selected = keep;
        }
        else if (keep is not null && !Rows.Contains(keep))
        {
            Selected = Rows.FirstOrDefault();
        }

        OnPropertyChanged(nameof(PositionText));
        NotifyNavRecord();
    }

    // ==================== Действия ====================

    /// <summary>
    /// ОФОРМИТЬ ПОЛУЧЕНИЕ ПО ВЫДЕЛЕННОМУ ИЗВЕЩЕНИЮ (по желанию, решение пользователя): окно «Получить» с его объектами
    /// (DealFlow.Receive); записанное привязывается к извещению, и оно уходит из списка.
    /// </summary>
    public void Receive()
    {
        if (Selected is not { } row)
        {
            _dialog.ShowMessage("Выберите извещение.");
            return;
        }

        DealFlow.Receive(_repo, _appState, _dialog, _shell, row.Record);
        Reload();
    }

    /// <summary>
    /// ПРОСМОТРЕТЬ ТЕКСТ документа (архив, значок «очки») — как файл в «Корреспонденции»:
    /// принятый файл удалён, и текст остался только здесь.
    /// </summary>
    public void ViewText()
    {
        if (Selected is not { } row)
        {
            _dialog.ShowMessage("Выберите извещение.");
            return;
        }

        var text = row.Record.Text ?? string.Empty;
        _dialog.ShowDocumentText(text.Length > 4000 ? text[..4000] + "\n…" : text,
            Lang.F("Извещение № {0}", row.Record.Number));
    }

    /// <summary>
    /// К ОПЕРАЦИЯМ ДОКУМЕНТА (решение пользователя): страница «Операции» с выделенным блоком,
    /// записанным по этому документу. Переход по меню — дело оболочки (см. MainViewModel.Navigate):
    /// окно архива она закроет сама.
    /// </summary>
    public void OpenOperations()
    {
        if (Selected is not { } row)
        {
            _dialog.ShowMessage("Выберите извещение.");
            return;
        }

        if (row.Record.Block is not > 0)
        {
            _dialog.ShowMessage("По этому извещению операции у вас не записаны.");
            return;
        }

        var main = System.Windows.Application.Current?.MainWindow?.DataContext as MainViewModel;
        var operations = main?.FindPage<CurrentOperationsViewModel>();
        if (main is null || operations is null)
        {
            _dialog.ShowMessage("Страница «Операции» не найдена.");
            return;
        }

        main.Navigate(operations);
        operations.FocusBlock(row.Record.Block.Value);
    }

    /// <summary>Ответ «Посмотреть извещение», когда извещения нет.</summary>
    public const string DocumentMissing =
        "Извещение отсутствует. Извещения в Системе выписываются только при обмене извещениями с «чужими» контрагентами.";

    /// <summary>
    /// К ДОКУМЕНТУ ПО БЛОКУ ОПЕРАЦИЙ (решение пользователя): «Корреспонденция», ярлык «Архив
    /// документов», на документе, по которому записан этот блок. Общий вход для «Операций» и
    /// списков объектов.
    /// </summary>
    public static void OpenBlock(IReferenceRepository repo, IAppState appState, IDialogService dialog,
        IShellHost shell, int? block)
    {
        var record = block is > 0 ? repo.FindDealByBlock(block.Value) : null;
        if (record is null)
        {
            // Пояснение – решение пользователя, 03.10.2026; с 12.10.2026 – извещения.
            dialog.ShowMessage(DocumentMissing);
            return;
        }

        GoToArchive(dialog, record.Id);
    }

    /// <summary>
    /// Открыть «Корреспонденцию» на ярлыке архива (id — документ, который выделить). С 19.09.2026
    /// она не пункт меню, а встроенное окно «18. Одобрить/Отклонить»: переходим на этот пункт и
    /// открываем окно ОТЛОЖЕННО – переход закрывает встроенные окна, а звать сюда могут как раз
    /// из окна поверх другой страницы.
    /// </summary>
    private static void GoToArchive(IDialogService dialog, int? id)
    {
        var main = System.Windows.Application.Current?.MainWindow?.DataContext as MainViewModel;
        var deals = main?.FindPage<DealListViewModel>();
        if (main is null || deals is null)
        {
            dialog.ShowMessage("Страница «Извещения» не найдена.");
            return;
        }

        var returnToPreviousPageOnBack = !ReferenceEquals(main.SelectedContent, deals);
        main.Navigate(deals);
        System.Windows.Application.Current?.Dispatcher.BeginInvoke(
            // Выполнить после навигации, но до приоритета Render: тогда промежуточная страница
            // «Извещения» не успевает попасть на экран перед окном «Корреспонденция».
            System.Windows.Threading.DispatcherPriority.Send,
            new Action(() => deals.OpenCorrespondence(id, archiveTab: true,
                returnToPreviousPageOnBack: returnToPreviousPageOnBack)));
    }

    private CorrespondenceViewModel? _correspondence;

    /// <summary>«Корреспонденция» – встроенное окно этого пункта (создаётся при первом открытии).</summary>
    public CorrespondenceViewModel Correspondence
        => _correspondence ??= new CorrespondenceViewModel(_repo, _appState, _dialog, _shell);

    /// <summary>
    /// КНОПКА «КОРРЕСПОНДЕНЦИЯ» (на месте прежней «Архив документов», решение пользователя,
    /// 19.09.2026): входящие, исходящие и архив документов – встроенным окном, «Назад» – обратно
    /// сюда. По возвращении список перечитывается: в окне могли принять письма.
    /// </summary>
    public void OpenCorrespondence(int? archiveId = null, bool archiveTab = false,
        bool returnToPreviousPageOnBack = false)
    {
        Correspondence.ReturnToPreviousPageOnBack = returnToPreviousPageOnBack;
        Correspondence.PreviousPageReturnRequested = false;
        if (archiveTab)
        {
            Correspondence.ShowArchive(archiveId);
        }

        _shell.ShowModal(Correspondence, blocksMenu: false);
        Reload();

        var returnToPreviousPage = Correspondence.PreviousPageReturnRequested;
        Correspondence.PreviousPageReturnRequested = false;
        Correspondence.ReturnToPreviousPageOnBack = false;
        if (returnToPreviousPage)
        {
            (System.Windows.Application.Current?.MainWindow?.DataContext as MainViewModel)?.GoBack();
        }
    }

    /// <summary>
    /// Принять всё, что лежит во входящих папках, — тем же путём, что «Корреспонденция».
    /// <paramref name="quiet"/> — при автоприёме: пустая папка не повод для сообщения.
    /// </summary>
    public void LoadAllMail(bool quiet = false)
    {
        string[] files;
        try
        {
            var found = new List<string>();
            foreach (var folder in DownloadFolder.AllFolders(incoming: true))
            {
                found.AddRange(System.IO.Directory.GetFiles(folder, "*" + DealFormat.Extension));
            }

            files = found.ToArray();
        }
        catch (Exception ex)
        {
            _dialog.ShowError($"Не удалось прочитать входящую папку. {ex.Message}");
            return;
        }

        if (files.Length == 0)
        {
            if (!quiet)
            {
                _dialog.ShowMessage("Во входящей папке нет непринятых извещений.");
            }

            return;
        }

        var batch = new BatchDialog(_dialog);
        foreach (var path in files)
        {
            DealFlow.Load(_repo, _appState, batch, path, quiet: quiet);
        }

        batch.Flush();
        if (!quiet)
        {
            Reload();
        }
    }

}

/// <summary>Строка списка извещений.</summary>
public sealed class DealRow
{
    public DealRow(DealRecord record)
    {
        Record = record;
        Document = DealFlow.Parse(record);
        SearchLine = string.Join(" | ", NumberText, MomentText, Sender, Receiver, Direction, BlockText,
            Document is null ? string.Empty : DealListViewModel.ItemsText(Document));
    }

    public DealRecord Record { get; }

    public DealDocument? Document { get; }

    public int Id => Record.Id;

    public bool Received => Record.Received;

    public string NumberText => Lang.F("№ {0}", Record.Number);

    public DateTime Moment => Record.Created;

    public string MomentText => Record.Created.ToString("dd-MM-yyyy HH:mm", CultureInfo.CurrentCulture);

    public string Sender => Record.Sender;

    public string Receiver => Record.Receiver;

    /// <summary>«Входящий» / «Исходящий».</summary>
    public string Direction => Received ? "Входящий" : "Исходящий";

    /// <summary>Объекты извещения одной строкой.</summary>
    public string ItemsText => Document is null ? string.Empty : DealListViewModel.ItemsText(Document);

    /// <summary>Блок операций извещения (у полученного – оформленного получения; пусто — записей нет).</summary>
    public string BlockText => Record.Block is > 0 ? Record.Block.Value.ToString(CultureInfo.CurrentCulture) : string.Empty;

    /// <summary>Все текстовые поля строки — для поиска.</summary>
    public string SearchLine { get; }
}
