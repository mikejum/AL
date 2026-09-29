using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using AL.Data;
using AL.Services;
using AL.Services.Exchange;
using CommunityToolkit.Mvvm.ComponentModel;

namespace AL.ViewModels;

/// <summary>
/// «КОРРЕСПОНДЕНЦИЯ» — что лежит в папках входящей и исходящей почты текущего субъекта
/// (решение пользователя): и посмотреть удобно, и удалить при надобности.
///
/// ПАПКИ У КАЖДОГО СВОЕГО СУБЪЕКТА СВОИ (см. DownloadFolder.Root), иначе вышла бы работа из
/// чужого профиля: письма одного попадались бы на глаза другому.
///
/// ОКНО НИЧЕГО НЕ ЗАПИСЫВАЕТ В БАЗУ САМО. «Загрузить» ведёт тем же путём, что и загрузка файла
/// из списка объектов, — со всеми её проверками: кому адресован документ, не принят ли он уже.
/// </summary>
public sealed partial class CorrespondenceViewModel : PageViewModel
{
    private readonly IReferenceRepository _repo;
    private readonly IAppState _appState;
    private readonly IDialogService _dialog;
    private readonly IShellHost _shell;

    public CorrespondenceViewModel(IReferenceRepository repo, IAppState appState, IDialogService dialog,
        IShellHost shell)
    {
        _repo = repo;
        _appState = appState;
        _dialog = dialog;
        _shell = shell;

        // АРХИВ ДОКУМЕНТОВ — ТРЕТИЙ ЯРЛЫК ЭТОГО ОКНА (решение пользователя, 08.09.2026): вся
        // переписка базы, а не только лежащие в папке файлы (принятый файл Система удаляет).
        // Нижняя панель одна на все ярлыки: навигация, просмотр, обновление действуют на
        // открытый ярлык (см. IsArchiveTab).
        Archive = new DealListViewModel(repo, appState, dialog, shell, archive: true);
        Archive.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is nameof(DealListViewModel.Selected) or nameof(DealListViewModel.PositionText)
                or nameof(DealListViewModel.HasBlock))
            {
                OnPropertyChanged(nameof(PositionText));
                OnPropertyChanged(nameof(CanOpenOperations));
                OnPropertyChanged(nameof(CanOpenDocument));
                NotifyNavRecord();
            }
        };

        // ОТКРЫТЫЙ ЯРЛЫК ПОМНИТСЯ МЕЖДУ СЕАНСАМИ (решение пользователя).
        _activeTab = Math.Clamp(UserSettings.Current.GetViewMode(TabKey, 0), 0, 2);
    }

    /// <summary>Ключ запоминания открытого ярлыка.</summary>
    private const string TabKey = "mail:tab";

    /// <summary>Архив документов — модель третьего ярлыка.</summary>
    public DealListViewModel Archive { get; }

    /// <summary>Открыт ярлык «Архив документов».</summary>
    public bool IsArchiveTab => ActiveTab == 2;

    /// <summary>Удалять можно только файлы в папках: записи архива не удаляются.</summary>
    public bool CanDelete => ActiveTab != 2;

    /// <summary>Переход к операциям — у документа архива, по которому записан блок.</summary>
    public bool CanOpenOperations => IsArchiveTab && Archive.HasBlock;

    /// <summary>Открыть окно документа — на ярлыке архива, при выделенной строке.</summary>
    public bool CanOpenDocument => IsArchiveTab && Archive.CanView;

    /// <summary>Окно документа архива: просмотр либо решение (см. DealListViewModel.Review).</summary>
    public void OpenDocument() => Archive.Review();

    /// <summary>ПОКАЗАТЬ АРХИВ на документе (переход из «Операций» и списков объектов; null — без выбора).</summary>
    public void ShowArchive(int? id)
    {
        Archive.SelectId = id;
        if (ActiveTab == 2)
        {
            Archive.Reload();
            OnPropertyChanged(nameof(PositionText));
            NotifyNavRecord();
        }
        else
        {
            ActiveTab = 2;
        }
    }

    /// <summary>К операциям документа архива (см. DealListViewModel.OpenOperations).</summary>
    public void OpenOperations() => Archive.OpenOperations();

    // ⚠️ «ОБРАБОТАТЬ» ЗДЕСЬ БОЛЬШЕ НЕТ (решение пользователя). Приём письма и решение по
    // присланному — два разных дела, и делаются они в разное время: окно рассмотрения следом
    // за корреспонденцией было алогично. Рассмотрение вернулось отдельным пунктом меню
    // («19. Принять решение», см. DealListViewModel), а «Корреспонденция» только
    // принимает письма — кнопкой «Загрузить в Систему».

    public override string Title => "Корреспонденция";

    // ⚠️ В МЕНЮ ОКНА БОЛЬШЕ НЕТ (решение пользователя, 19.09.2026): «18. Корреспонденция» и
    // «19. Принять решение» слиты в «18. Одобрить/Отклонить»; «Корреспонденция» открывается оттуда
    // кнопкой встроенным окном (DealListViewModel.OpenCorrespondence) и закрывается «Назад».

    /// <summary>«Назад» — закрыть встроенное окно, вернуться в «Одобрить/Отклонить».</summary>
    [CommunityToolkit.Mvvm.Input.RelayCommand]
    private void Back() => _shell.CloseModal(false);

    // Своя глава Помощи появилась в новой редакции документа (10.09.2026): прежде окно
    // отсылало к общей «Настройке».
    public override string HelpTopic => "Корреспонденция";

    /// <summary>Открытый ярлык: 0 — входящие, 1 — исходящие, 2 — архив документов.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanLoad))]
    [NotifyPropertyChangedFor(nameof(IsArchiveTab))]
    [NotifyPropertyChangedFor(nameof(CanDelete))]
    [NotifyPropertyChangedFor(nameof(CanOpenOperations))]
    [NotifyPropertyChangedFor(nameof(CanOpenDocument))]
    private int _activeTab;

    /// <summary>
    /// ПРИНИМАТЬ МОЖНО ТОЛЬКО ВХОДЯЩЕЕ. В исходящей папке лежит написанное нами и уже
    /// записанное в базу: принять его обратно значило бы попытаться принять свой же документ —
    /// Система откажет («документ с таким кодом в базе есть»), но предлагать бессмысленное
    /// действие не стоит и вовсе.
    /// </summary>
    /// <remarks>ПРИ АВТОЗАГРУЗКЕ ПРИТУШЕНА (решение пользователя): входящее принимается само
    /// при входе в «Принять решение» (см. IAppState.AutoLoadMail).</remarks>
    public bool CanLoad => ActiveTab == 0 && !_appState.AutoLoadMail;

    /// <summary>Строки таблицы — файлы открытого ярлыка.</summary>
    public ObservableCollection<LetterRow> Letters { get; } = new();

    /// <summary>Выбранная строка (по ней действуют кнопки).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PositionText))]
    [NotifyPropertyChangedFor(nameof(FormFields))]
    private LetterRow? _selected;

    /// <summary>
    /// РЕЖИМ ПРОСМОТРА: таблица или форма — тот же переключатель, что во всех списках Системы.
    /// В форме видно одно письмо целиком, зато не мешают соседние.
    /// </summary>
    [ObservableProperty]
    private bool _isFormMode;

    /// <summary>
    /// ПЕРЕШЛИ В ФОРМУ — ПОКАЗЫВАТЬ ЕСТЬ ЧТО. Строка могла быть не выбрана (в таблицу можно и не
    /// щёлкать), и форма оказывалась пустой при полном списке писем.
    /// </summary>
    partial void OnIsFormModeChanged(bool value)
    {
        Archive.IsFormMode = value;
        if (value && Selected is null && Letters.Count > 0)
        {
            Selected = Letters[0];
        }

        OnPropertyChanged(nameof(FormFields));
    }

    /// <summary>Выбранное письмо «формой»: строки «Поле – значение».</summary>
    public IReadOnlyList<FieldEntry> FormFields
    {
        get
        {
            if (Selected is not { } r)
            {
                return Array.Empty<FieldEntry>();
            }

            return new[]
            {
                Field("Момент", r.Moment.ToString("dd-MM-yyyy HH:mm")),
                Field("Документ", r.Kind),
                Field("Сделка", r.Deal),
                Field("Операция", r.Operation),
                Field("Отправитель", r.Sender),
                Field("Получатель", r.Receiver),
                Field("Файл", r.Name)
            };
        }
    }

    private static FieldEntry Field(string name, string value)
        => new() { Name = name, Value = value, IsReadOnly = true };

    /// <summary>
    /// НАШЕ ЛИ ЭТО ПИСЬМО. Во «Входящих» наше то, что адресовано текущему субъекту; в
    /// «Исходящих» — то, что им отправлено.
    ///
    /// НЕРАЗОБРАННЫЙ ФАЙЛ ПОКАЗЫВАЕМ ВСЕГДА: чей он, определить нечем, а спрятать лежащий в
    /// папке файл — значит соврать о её содержимом. Пусть человек его увидит и решит сам.
    /// Так же и с документом без имени стороны (собран вручную).
    /// </summary>
    private bool Belongs(LetterRow row, string mine)
    {
        if (mine.Length == 0)
        {
            return true; // субъект не выбран — прятать не от кого
        }

        var side = TextNorm.Normalize(ActiveTab == 1 ? row.Sender : row.Receiver);
        return side.Length == 0
               || string.Equals(side, mine, StringComparison.CurrentCultureIgnoreCase);
    }

    /// <summary>
    /// ВИД СДЕЛКИ, о которой переписка. Отдельным полем, а не приставкой к названию операции
    /// (решение пользователя): операция говорит, ЧТО СДЕЛАНО, а сделка — О ЧЁМ РЕЧЬ, и смешивать
    /// их в одной надписи оказалось хуже.
    /// </summary>
    private static string DealName(int deal) => deal switch
    {
        11 => "Передача",
        22 => "Получение",
        12 => "Обмен",
        26 => "Купля",
        27 => "Продажа",
        13 => "Дать в долг",
        25 => "Взять в долг",
        _ => string.Empty
    };

    /// <summary>Первая буква — заглавная (пустую строку не трогаем).</summary>
    private static string Capitalized(string s)
        => s.Length == 0 ? s : char.ToUpper(s[0], System.Globalization.CultureInfo.CurrentCulture) + s[1..];

    /// <summary>Счётчик «текущая / всего» — как в прочих окнах с навигацией.</summary>
    public string PositionText
    {
        get
        {
            if (IsArchiveTab)
            {
                return Archive.PositionText;
            }

            var n = Letters.Count;
            var i = Selected is null ? 0 : Letters.IndexOf(Selected) + 1;
            return $"{i} / {n}";
        }
    }

    // ЛИСТАНИЕ — КОМАНДАМИ, А НЕ ОБРАБОТЧИКАМИ ЩЕЛЧКА, и это не вкусовщина. Ctrl+←/Ctrl+→ ищут
    // в открытом окне кнопку, у которой ПРИВЯЗАНА КОМАНДА с именем вида «Next…Command» /
    // «Prev…Command» (см. MainWindow.FindNavButton), и нажимают её. Кнопку с одним лишь Click
    // этот механизм не видит — клавиши молчали (замечено пользователем).
    //
    // Имена обязаны быть именно такими: «Record» между «Next/Prev» и «Command» — не украшение,
    // по нему листание отличает переход по ЗАПИСЯМ от кнопки «Дальше» в настройке отчёта.

    /// <summary>
    /// ПРИТУХАНИЕ КНОПОК НАВИГАЦИИ: на первой записи недоступны «первая»/«предыдущая», на
    /// последней — «следующая»/«последняя». Правило Системы общее для всех окон (образец —
    /// ReportViewModelBase): кнопка, которой сейчас нечего делать, притухает, а не отвечает
    /// молчанием на нажатие.
    /// </summary>
    private bool CanGoBackRecord() => IsArchiveTab
        ? Archive.PrevRecordCommand.CanExecute(null)
        : Letters.Count > 0 && (Selected is null ? -1 : Letters.IndexOf(Selected)) > 0;

    private bool CanGoForwardRecord() => IsArchiveTab
        ? Archive.NextRecordCommand.CanExecute(null)
        : Letters.Count > 0 && (Selected is null ? -1 : Letters.IndexOf(Selected)) < Letters.Count - 1;

    /// <summary>Пересчитать доступность кнопок навигации (после перехода и смены набора).</summary>
    private void NotifyNavRecord()
    {
        FirstRecordCommand.NotifyCanExecuteChanged();
        PrevRecordCommand.NotifyCanExecuteChanged();
        NextRecordCommand.NotifyCanExecuteChanged();
        LastRecordCommand.NotifyCanExecuteChanged();
    }

    [CommunityToolkit.Mvvm.Input.RelayCommand(CanExecute = nameof(CanGoBackRecord))]
    private void FirstRecord() => Move(-2);

    [CommunityToolkit.Mvvm.Input.RelayCommand(CanExecute = nameof(CanGoBackRecord))]
    private void PrevRecord() => Move(-1);

    [CommunityToolkit.Mvvm.Input.RelayCommand(CanExecute = nameof(CanGoForwardRecord))]
    private void NextRecord() => Move(1);

    [CommunityToolkit.Mvvm.Input.RelayCommand(CanExecute = nameof(CanGoForwardRecord))]
    private void LastRecord() => Move(2);

    /// <summary>Переход по письмам: −2 первое, −1 предыдущее, 1 следующее, 2 последнее.</summary>
    public void Move(int where)
    {
        // На ярлыке архива листается архив.
        if (IsArchiveTab)
        {
            (where switch
            {
                -2 => Archive.FirstRecordCommand,
                -1 => Archive.PrevRecordCommand,
                1 => Archive.NextRecordCommand,
                _ => Archive.LastRecordCommand
            }).Execute(null);
            return;
        }

        if (Letters.Count == 0)
        {
            return;
        }

        var i = Selected is null ? -1 : Letters.IndexOf(Selected);
        i = where switch
        {
            -2 => 0,
            2 => Letters.Count - 1,
            -1 => i <= 0 ? 0 : i - 1,
            _ => i < 0 ? 0 : Math.Min(i + 1, Letters.Count - 1)
        };

        Selected = Letters[i];
        NotifyNavRecord();
    }

    /// <summary>
    /// ПАПКА ПО УМОЛЧАНИЮ открытого ярлыка — под самим ярлыком (решение пользователя,
    /// 07.09.2026): у «Входящих» своя, у «Исходящих» своя. Пусто в настройках — своё место в
    /// корне программы, и оно показано в поле: человек должен видеть, куда кладут.
    /// Индивидуальные папки контрагентов — в своём окне (см. OpenFolders).
    /// </summary>
    public string CommonFolder
    {
        get
        {
            var chosen = (ActiveTab == 1
                ? UserSettings.Current.OutgoingFolder
                : UserSettings.Current.IncomingFolder) ?? string.Empty;

            return chosen.Trim().Length > 0
                ? chosen.Trim()
                : ActiveTab == 1 ? DownloadFolder.Outgoing : DownloadFolder.Incoming;
        }

        set
        {
            var text = (value ?? string.Empty).Trim();

            // НЕСУЩЕСТВУЮЩУЮ ПАПКУ НЕ ПРИНИМАЕМ: человек мог ошибиться в имени, а тихо
            // заведённая папка-опечатка нашлась бы не скоро.
            if (!DownloadFolder.IsValid(text))
            {
                _dialog.ShowMessage("Папка не найдена. Проверьте путь.");
                OnPropertyChanged();
                return;
            }

            if (ActiveTab == 1)
            {
                UserSettings.Current.OutgoingFolder = text;
            }
            else
            {
                UserSettings.Current.IncomingFolder = text;
            }

            UserSettings.Current.Save();
            OnPropertyChanged();
            Reload();
        }
    }

    partial void OnActiveTabChanged(int value)
    {
        UserSettings.Current.SetViewMode(TabKey, value);
        UserSettings.Current.Save();
        OnPropertyChanged(nameof(CommonFolder));
        Reload();
    }

    /// <summary>
    /// Перечитать папку. ЗАБИРАТЬ ПРИСЛАННОЕ ИЗ ОБЛАКА ЗДЕСЬ НЕ СТАНЕМ: это делает список
    /// объектов перед загрузкой, и делать то же самое в двух местах — значит рано или поздно
    /// разойтись. Здесь показываем, что есть.
    /// </summary>
    public void Reload()
    {
        OnPropertyChanged(nameof(CanLoad));

        if (IsArchiveTab)
        {
            Archive.Reload();
            OnPropertyChanged(nameof(PositionText));
            NotifyNavRecord();
            return;
        }

        // Отметки прежнего списка к новому не относятся (см. LoadSelected).
        SelectedRows = System.Array.Empty<LetterRow>();
        Letters.Clear();

        // ⚠️ СМОТРИМ ВО ВСЕ ПАПКИ — общую И индивидуальные (решение пользователя). У
        // контрагента со своей папкой письмо в общую не попадёт, и, ограничься окно общей, оно
        // бы просто не нашлось.
        var folders = AL.Services.DownloadFolder.AllFolders(ActiveTab != 1);
        if (folders.Count == 0)
        {
            return;
        }

        // ⚠️ ТОЛЬКО ПИСЬМА ТЕКУЩЕГО СУБЪЕКТА (решение пользователя). Папку могут задать общую —
        // одну на всю базу или вовсе на две программы, — и тогда в ней лежит переписка всех
        // своих субъектов сразу. Чужие письма в своём окне — это работа из чужого профиля:
        // принять их всё равно нельзя, а глаза они мозолят и путают.
        //
        // ВХОДЯЩЕЕ — ЭТО ТО, ЧТО НАМ; ИСХОДЯЩЕЕ — ТО, ЧТО ОТ НАС. Разбирается по самому
        // документу, а не по имени файла: имя человек волен переименовать.
        var mine = TextNorm.Normalize(_appState.CurrentSubjectName);

        var files = new List<string>();
        foreach (var folder in folders)
        {
            try
            {
                files.AddRange(Directory.GetFiles(folder, "*" + DealFormat.Extension));
            }
            catch (Exception ex)
            {
                AL.Services.DebugLog.Exception($"чтение папки «{folder}»", ex);
            }
        }

        foreach (var path in files.OrderByDescending(File.GetLastWriteTime))
        {
            var row = Describe(path);
            if (!Belongs(row, mine))
            {
                continue;
            }

            Letters.Add(row);
        }

        // ПЕРВОЕ ПИСЬМО ВЫБИРАЕМ САМИ. Без выбранной строки форма пуста, а счётчик показывает
        // «0 / N»: человек переключается в форму и видит пустоту, хотя письма есть (замечено
        // пользователем). Выбор — не действие над данными, навязать его безопасно.
        Selected = Letters.Count > 0 ? Letters[0] : null;

        OnPropertyChanged(nameof(PositionText));
    }

    /// <summary>
    /// Строка таблицы по файлу. ЧИТАЕМ САМ ДОКУМЕНТ, а не разбираем имя файла: имя человек мог
    /// и переименовать, а внутри всё названо точно. Не разобрался — показываем как есть: файл
    /// лежит в папке, и скрывать его нельзя.
    /// </summary>
    private static LetterRow Describe(string path)
    {
        var info = new FileInfo(path);

        // С 07.09.2026 В ПАПКАХ — ДОКУМЕНТЫ СДЕЛОК (см. DealDocument); прежние пакеты не
        // разбираются и показываются как есть: файл лежит в папке, и скрывать его нельзя.
        var doc = DealFormat.Load(path);

        return new LetterRow
        {
            Path = path,
            Name = info.Name,
            // МОМЕНТ — ИЗ САМОГО ДОКУМЕНТА, а не время файла: файл могли переслать, скопировать,
            // переложить — и его время сказало бы о переписке неправду.
            Moment = doc is { } d && d.Created != default ? d.Created : info.LastWriteTime,
            Kind = doc?.Kind ?? "не разобрано",
            // Номер документа у отправителя — по нему на него ссылаются ответы.
            Operation = doc is { } n ? AL.Services.Lang.F("№ {0}", n.Number) : string.Empty,
            Deal = doc?.Action ?? string.Empty,
            Sender = doc?.Sender ?? string.Empty,
            Receiver = doc?.Receiver ?? string.Empty
        };
    }

    /// <summary>Удалить выбранный документ – с подтверждением (сам документ остаётся в Архиве).</summary>
    public void DeleteSelected()
    {
        if (IsArchiveTab)
        {
            _dialog.ShowMessage("Записи архива не удаляются.");
            return;
        }

        if (Selected is not { } row)
        {
            _dialog.ShowMessage("Выберите документ.");
            return;
        }

        if (!_dialog.Confirm($"Удалить документ «{row.Name}»?"))
        {
            return;
        }

        try
        {
            File.Delete(row.Path);
        }
        catch (Exception ex)
        {
            _dialog.ShowError($"Не удалось удалить документ.\n{ex.Message}");
            return;
        }

        Reload();
    }

    /// <summary>
    /// ЗАГРУЗИТЬ ВЫБРАННЫЙ ДОКУМЕНТ — тем же путём, что и из списка объектов (см. DealFlow):
    /// со всеми проверками, кому адресован и не принят ли уже. Принятый файл удаляется, поэтому
    /// список перечитываем.
    /// </summary>
    public bool LoadSelected()
    {
        // ⚠️ ПРИНИМАЕМ ВСЕ ОТМЕЧЕННЫЕ, А НЕ ОДИН (замечено пользователем): письма приходят
        // пачками, и загружать их поодиночке — лишняя работа. Порядок — тот, в котором они
        // лежат в списке: накладная должна лечь раньше извещения на неё.
        // ⚠️ ОТМЕЧЕННЫЕ СВЕРЯЕМ СО СПИСКОМ, И ТОЛЬКО ПОТОМ РЕШАЕМ (замечено пользователем: в форме
        // «Загрузить» отвечала «Выберите документ»). Список перечитывается заново — строки в нём
        // новые, а отметки могли остаться от прежних; таблица в форме скрыта и отметок не
        // обновляет. Устаревшие отметки не в счёт — действуем по текущей строке.
        var marked = Letters.Where(SelectedRows.Contains).ToList();
        var chosen = marked.Count > 0 ? marked
            : Selected is { } one ? new List<LetterRow> { one } : new List<LetterRow>();

        if (chosen.Count == 0)
        {
            _dialog.ShowMessage("Выберите документ.");
            return false;
        }

        // СРЫВ НА ОДНОМ НЕ ОТМЕНЯЕТ ОСТАЛЬНЫХ: каждый документ принимается сам по себе, своей
        // проверкой и своей записью. Отказ по одному письму — не повод бросать пачку.
        // ⚠️ ОДИНАКОВЫЕ ОТВЕТЫ — ОДНИМ ОКНОМ (замечено пользователем). Приняв пачку, Система
        // отвечала на каждый документ своим окном, и при общей причине («объект не найден»)
        // человек жал «Понятно» столько раз, сколько было файлов, — казалось, будто ошибки
        // разные. Разговорник на время пачки копит сказанное и повторы складывает (BatchDialog).
        var batch = new AL.Services.BatchDialog(_dialog);

        var taken = 0;
        foreach (var row in chosen)
        {
            if (DealFlow.Load(_repo, _appState, batch, row.Path))
            {
                taken++;
            }
        }

        batch.Flush();

        Reload();
        return taken > 0;
    }

    /// <summary>
    /// Отмеченные строки — их ведёт разметка окна (таблица живёт там). Пусто — действуем по
    /// текущей строке, как раньше.
    /// </summary>
    public IReadOnlyList<LetterRow> SelectedRows { get; set; } = System.Array.Empty<LetterRow>();

    /// <summary>
    /// ПАПКИ КОРРЕСПОНДЕНЦИИ — своим окном (решение пользователя). Прежде папка задавалась
    /// строкой прямо здесь; но у контрагентов могут быть свои папки, и одной строкой их не
    /// показать, а знать, куда что ложится, нужно.
    /// </summary>
    public void OpenFolders()
    {
        var folders = new MailFoldersViewModel(_repo, _dialog, _shell);
        _shell.ShowModal(folders);

        // Общую папку могли сменить — список писем читается из неё.
        Reload();
    }

    /// <summary>Показать содержимое документа как есть — он для того и сделан читаемым.</summary>
    public void ViewSelected()
    {
        if (IsArchiveTab)
        {
            Archive.ViewText();
            return;
        }

        if (Selected is not { } row)
        {
            _dialog.ShowMessage("Выберите документ.");
            return;
        }

        try
        {
            var text = File.ReadAllText(row.Path);
            _dialog.ShowMessage(text.Length > 4000 ? text[..4000] + "\n…" : text, row.Name);
        }
        catch (Exception ex)
        {
            _dialog.ShowError($"Не удалось прочитать документ.\n{ex.Message}");
        }
    }
}

/// <summary>Одна строка таблицы корреспонденции.</summary>
public sealed class LetterRow
{
    public string Path { get; init; } = string.Empty;

    public string Name { get; init; } = string.Empty;

    public DateTime Moment { get; init; }

    /// <summary>«накладная» или «извещение» — как назван вид в самом документе.</summary>
    public string Kind { get; init; } = string.Empty;

    public string Operation { get; init; } = string.Empty;

    /// <summary>Вид сделки, о которой переписка: передача, обмен, одалживание.</summary>
    public string Deal { get; init; } = string.Empty;

    public string Sender { get; init; } = string.Empty;

    public string Receiver { get; init; } = string.Empty;
}
