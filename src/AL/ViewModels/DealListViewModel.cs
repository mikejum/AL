using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;
using System.Linq;
using AL.Data;
using AL.Services;
using AL.Services.Exchange;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace AL.ViewModels;

/// <summary>
/// СПИСОК ДОКУМЕНТОВ СДЕЛОК — два окна одной разметки (решение пользователя, «Протокол обмена
/// документами.md»):
///   • «19. Принять решение» — документы контрагентов со статусом «Рассматривается»: их
///     открывают, правят и отвечают (Одобрено / Выполнено / Отклонено); при входе входящая
///     корреспонденция принимается сама, если так настроено (см. IAppState.AutoLoadMail);
///   • «Архив документов» — вся переписка базы, наша и полученная, с поиском по тексту и по
///     теме: выделенный документ подсвечивает документы своей темы, галочка оставляет их одни.
/// Строка — запись архива; документ целиком открывает окно ввода по названиям в режиме
/// рассмотрения (ManualExchangeViewModel).
///
/// СВЯЗЬ С УЧЁТОМ (решение пользователя): документ, по которому у нас записаны операции,
/// помнит их блок (см. DealArchive.Block); из архива есть переход к этому блоку в «Операциях»,
/// а из «Операций» и списков объектов — обратно к документу (см. OpenBlock, SelectId).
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

    // «18. ОДОБРИТЬ/ОТКЛОНИТЬ» (решение пользователя, 19.09.2026): пункты «18. Корреспонденция» и
    // «19. Принять решение» слиты в один – на основе «Принять решение». «Корреспонденция»
    // открывается отсюда кнопкой (на месте прежней «Архив документов») встроенным окном.
    public override string Title => _archive ? "Архив документов" : "17. Одобрить/Отклонить";

    public override string MenuTitle => Title;

    public override string HeaderText => _archive ? "Архив документов" : "1. Документы контрагентов, ожидающие решения";

    // Глава Помощи названа как пункт меню (редакция документа 20.09.2026; прежде «Принять решение»).
    public override string HelpTopic => "Одобрить/Отклонить";

    /// <summary>Архив: вся переписка; иначе — только ждущие решения.</summary>
    public bool IsArchive => _archive;

    /// <summary>Открыть архив на этой строке (ID записи архива) — переход из учёта к документу.</summary>
    public int? SelectId { get; set; }

    public ObservableCollection<DealRow> Rows { get; } = new();

    private readonly List<DealRow> _all = new();

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(FormFields))]
    [NotifyPropertyChangedFor(nameof(PositionText))]
    [NotifyPropertyChangedFor(nameof(CanReview))]
    [NotifyPropertyChangedFor(nameof(CanView))]
    [NotifyPropertyChangedFor(nameof(HasBlock))]
    private DealRow? _selected;

    partial void OnSelectedChanged(DealRow? value)
    {
        HighlightTheme();
        NotifyNavRecord();
        if (OnlyTheme)
        {
            ApplyFilter();
        }
    }

    [ObservableProperty]
    private bool _isFormMode;

    /// <summary>Только документы темы выделенного (архив).</summary>
    [ObservableProperty]
    private bool _onlyTheme;

    partial void OnOnlyThemeChanged(bool value) => ApplyFilter();

    // ==================== Поиск (архив) ====================

    /// <summary>Строка поиска по всем текстовым полям — как в панели фильтрации списков объектов.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSearchText))]
    private string _searchText = string.Empty;

    partial void OnSearchTextChanged(string value) => ApplyFilter();

    public bool HasSearchText => !string.IsNullOrEmpty(SearchText);

    [RelayCommand]
    private void ClearSearch() => SearchText = string.Empty;

    /// <summary>Строку можно рассмотреть: полученный документ, ждущий решения.</summary>
    public bool CanReview => Selected is { Received: true, Status: DealStatus.Pending };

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
                // ТЕМА — ПЕРВОЙ (решение пользователя): по ней документы и складываются в сделку.
                Field("Тема", row.ThemeText),
                Field("№", row.NumberText),
                Field("Момент создания", row.MomentText),
                Field("Документ", row.Kind),
                Field("Действие", row.Action),
                Field("Отправитель", row.Sender),
                Field("Получатель", row.Receiver),
                Field("Ответ на", row.ReplyText),
                Field("Статус", row.Status),
                Field("Предлагаю", doc is null ? string.Empty : SideText(doc.Give)),
                Field("Хочу взамен", doc is null ? string.Empty : SideText(doc.Want))
            };
        }
    }

    private static FieldEntry Field(string name, string value)
        => new() { Name = name, Value = value, IsReadOnly = true };

    /// <summary>Список объектов стороны одной строкой: «Название 3; Название 1,5 кг – к 10-09-2026 12:00».</summary>
    public static string SideText(DealSide side)
    {
        if (side.Items.Count == 0)
        {
            return string.Empty;
        }

        var items = side.Items.Select(i =>
            i.Quantity is > 0 ? $"{i.Name} {i.Quantity}"
            : i.Mass is > 0d ? $"{i.Name} {i.Mass.Value.ToString("0.####", CultureInfo.CurrentCulture)} " + Lang.T("кг")
            : $"{i.Name} {(i.Sum ?? 0m).ToString("0.##", CultureInfo.CurrentCulture)}");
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

    /// <summary>Перечитать архив: в окне решений — только ждущие, в архиве — всё.</summary>
    public void Reload()
    {
        var keepId = SelectId ?? Selected?.Id;
        SelectId = null;
        _all.Clear();
        foreach (var record in _repo.GetDealDocuments())
        {
            if (!_archive && !(record.Received && record.Status == DealStatus.Pending))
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
        var theme = OnlyTheme ? Selected?.Theme : null;
        var search = SearchText.Trim();
        var keep = Selected;

        Rows.Clear();
        foreach (var row in _all)
        {
            if (theme is { } t && t != Guid.Empty && row.Theme != t)
            {
                continue;
            }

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

        HighlightTheme();
        OnPropertyChanged(nameof(PositionText));
        NotifyNavRecord();
    }

    /// <summary>Подсветить документы темы выделенного (архив): так видно всю сделку целиком.</summary>
    private void HighlightTheme()
    {
        var theme = Selected?.Theme ?? Guid.Empty;
        foreach (var row in _all)
        {
            row.IsSameTheme = _archive && theme != Guid.Empty && row.Theme == theme
                              && !ReferenceEquals(row, Selected);
        }
    }

    // ==================== Действия ====================

    /// <summary>
    /// РАССМОТРЕТЬ выделенный документ: окно ввода по названиям в режиме рассмотрения —
    /// Одобрить / Выполнить / Отклонить. Из архива документ только показывается.
    /// </summary>
    public void Review()
    {
        if (Selected is not { } row)
        {
            _dialog.ShowMessage("Выберите документ.");
            return;
        }

        var doc = row.Document;
        if (doc is null)
        {
            _dialog.ShowMessage("Текст документа не разбирается – рассмотреть его нельзя.");
            return;
        }

        var counterparty = row.Received ? row.Sender : row.Receiver;
        var counterpartyId = _repo.FindId("Справочник субъектов", "Имя", counterparty.Trim());
        if (counterpartyId is null)
        {
            _dialog.ShowMessage(Lang.F("Субъект «{0}» в справочнике не найден.", counterparty));
            return;
        }

        var decide = row.Received && row.Status == DealStatus.Pending;
        var manual = new ManualExchangeViewModel(_repo, _appState, _dialog, _shell,
            Convert.ToInt32(counterpartyId), counterparty, review: row.Record, reviewDoc: doc, readOnly: !decide);

        _shell.ShowModal(manual);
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
            _dialog.ShowMessage("Выберите документ.");
            return;
        }

        var text = row.Record.Text ?? string.Empty;
        _dialog.ShowMessage(text.Length > 4000 ? text[..4000] + "\n…" : text,
            Lang.F("{0} № {1}", row.Kind, row.Record.Number));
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
            _dialog.ShowMessage("Выберите документ.");
            return;
        }

        if (row.Record.Block is not > 0)
        {
            _dialog.ShowMessage("По этому документу операции у вас не записаны.");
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
            dialog.ShowMessage("Документ отсутствует.");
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
            dialog.ShowMessage("Страница «Одобрить/Отклонить» не найдена.");
            return;
        }

        main.Navigate(deals);
        System.Windows.Application.Current?.Dispatcher.BeginInvoke(
            System.Windows.Threading.DispatcherPriority.Background,
            new Action(() => deals.OpenCorrespondence(id, archiveTab: true)));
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
    public void OpenCorrespondence(int? archiveId = null, bool archiveTab = false)
    {
        if (archiveTab)
        {
            Correspondence.ShowArchive(archiveId);
        }

        _shell.ShowModal(Correspondence, blocksMenu: false);
        Reload();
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
            _dialog.ShowError($"Не удалось прочитать входящую папку.\n{ex.Message}");
            return;
        }

        if (files.Length == 0)
        {
            if (!quiet)
            {
                _dialog.ShowMessage("Во входящей папке нет непринятых документов.");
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

/// <summary>Строка списка документов.</summary>
public sealed partial class DealRow : ObservableObject
{
    public DealRow(DealRecord record)
    {
        Record = record;
        Document = DealFlow.Parse(record);
        SearchLine = string.Join(" | ", ThemeText, NumberText, MomentText, Kind, Action, Sender, Receiver,
            ReplyText, Status, Direction);
    }

    public DealRecord Record { get; }

    public DealDocument? Document { get; }

    public int Id => Record.Id;

    public Guid Theme => Record.Theme;

    public bool Received => Record.Received;

    public string NumberText => Lang.F("№ {0}", Record.Number);

    public DateTime Moment => Record.Created;

    public string MomentText => Record.Created.ToString("dd-MM-yyyy HH:mm", CultureInfo.CurrentCulture);

    public string Kind => Record.Kind;

    public string Action => Record.Action;

    public string Sender => Record.Sender;

    public string Receiver => Record.Receiver;

    public string Status => Record.Status;

    /// <summary>«Входящий» / «Исходящий».</summary>
    public string Direction => Received ? "Входящий" : "Исходящий";

    /// <summary>Номер документа, на который отвечает этот (отправитель того — всегда получатель этого).</summary>
    public string ReplyText => Record.ReplyNumber is { } n ? Lang.F("№ {0}", n) : string.Empty;

    /// <summary>Код темы — коротко, первые восемь знаков: целиком он нечитаем.</summary>
    public string ThemeText => Theme == Guid.Empty ? string.Empty : Theme.ToString("N")[..8].ToUpperInvariant();

    /// <summary>Блок операций, записанный по документу (пусто — записей нет).</summary>
    public string BlockText => Record.Block is > 0 ? Record.Block.Value.ToString(CultureInfo.CurrentCulture) : string.Empty;

    /// <summary>Все текстовые поля строки — для поиска.</summary>
    public string SearchLine { get; }

    /// <summary>Строка той же темы, что выделенная (подсветка в архиве).</summary>
    [ObservableProperty]
    private bool _isSameTheme;
}
