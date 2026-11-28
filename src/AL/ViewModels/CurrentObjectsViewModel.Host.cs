namespace AL.ViewModels;

/// <summary>
/// ОКНО ДЕЙСТВИЯ ВНУТРИ ОКНА ВЫБОРА («2. Выбрать объект»; решение пользователя, 07.10.2026): дата-время отбора и «Субъект:»
/// – сверху, строка поиска – на прежнем месте в строке отборов, вместо своих кнопок действия – кнопка с выпадающим списком действий
/// (см. <see cref="ActionHostViewModel"/>, Views/ActionSplitButton). Прочие окна списков – как прежде.
/// </summary>
public partial class CurrentObjectsViewModel
{
    /// <summary>Окно живёт в окне выбора действия.</summary>
    public bool IsHosted => Host is not null;

    public bool ShowsZeroObject => Host is ObjectChooserViewModel;

    /// <summary>Поле «Субъект:» окна выбора – у действий; у пунктов-отчётов его нет (см. ActionEntry.Report).</summary>
    public bool ShowsHostSubject => Host is { } subjectHost && subjectHost.ShowsSubjectFor(this);

    /// <summary>Прежняя строка «Период / Субъект» – только вне окна выбора.</summary>
    public bool ShowOwnHeaderBar => ShowHeaderBar && !IsHosted;

    /// <summary>Дата-время отбора – в окне выбора наверху, у «Субъекта» (решение пользователя, 07.10.2026).</summary>
    public bool ShowHostedDate => ShowHostedTopRow && ShowDateFilter && ShowInlineDate;

    /// <summary>Верхняя строка окна выбора (дата-время и «Субъект:»); у окна выбора отчётов её нет (08.10.2026).</summary>
    public bool ShowHostedTopRow => Host is { } compactHost && !compactHost.CompactTopFor(this);

    /// <summary>Дата-время в строке отборов – вне окна выбора и в окне выбора отчётов (решение пользователя, 08.10.2026).</summary>
    public bool ShowOwnInlineDate => ShowInlineDate && !ShowHostedTopRow;

    /// <summary>
    /// В ОКНЕ ВЫБОРА – ДВЕ ТАБЛИЦЫ У ВСЕХ ДЕЙСТВИЙ (решение пользователя, 07.10.2026): и у тех, что берут один объект
    /// («Разрезать», «Разобрать», «Разложить»…), и у «Актуализировать» – двойной щелчок и Enter кладут объект в нижнюю
    /// таблицу, переход во второе окно – кнопкой. Вне окна выбора – как прежде.
    /// </summary>
    // У окна выбора ОТЧЁТОВ нижней таблицы нет (решение пользователя, 08.10.2026): отчёт берёт один объект, множественного
    // выбора нет – двойной щелчок и кнопка сразу открывают отчёт.
    public bool UsesChosen => IsMergeable || Host is { } chosenHost && chosenHost.UsesChosenTableFor(this);

    /// <summary>Двойной щелчок сразу открывает второе окно (одиночный выбор вне окна выбора).</summary>
    public bool PicksDirectly => PickSingle && !(Host is { } directHost && directHost.UsesChosenTableFor(this));

    /// <summary>Двойной щелчок сразу актуализирует (вне окна выбора).</summary>
    public bool ActualizesDirectly => IsActualizable && !IsHosted;

    /// <summary>Предел нижней таблицы: у действия одного объекта в окне выбора – один.</summary>
    public int ChosenLimit => MaxChosen > 0 ? MaxChosen : PickSingle && Host is { } limitHost && limitHost.UsesChosenTableFor(this) ? 1 : 0;

    /// <summary>
    /// ПРЕДЕЛ ПРИ ДОБАВЛЕНИИ в нижнюю таблицу (двойной щелчок, стрелка, перетаскивание, бросок на пункт меню). В окне выбора – НЕТ
    /// (решение пользователя, 09.10.2026): число строк для установленного действия проверяет кнопка при нажатии (ChosenLimit),
    /// иначе таблица, собранная для одного действия, не принимала бы строк при другом.
    /// </summary>
    public int AddLimit => IsHosted ? 0 : ChosenLimit;

    /// <summary>
    /// Показан ли столбец «Контрагент». В окне выбора он есть в данных у всех действий (один набор столбцов – смена действия
    /// не перестраивает таблицу). В общем окне «Объекты» показан при любом выбранном действии.
    /// </summary>
    public bool CounterpartyColumnShown => IsHosted || ShowCounterparty;

    /// <summary>Показан ли столбец «Выбыл» («Дата выбытия» есть в данных у всех пунктов окна выбора, виден – у «Все объекты»).</summary>
    public virtual bool DepartureColumnShown => ShowsPresenceFilter && FilterPresence != PresenceCurrent;

    protected override bool HiddenInForm(System.Data.DataColumn col)
        => IsHosted && ((!CounterpartyColumnShown && col.ColumnName == "Контрагент")
                     || (!DepartureColumnShown && col.ColumnName == "Дата выбытия"));

    public bool ShowOwnActualizeButton => IsActualizable && !IsHosted;

    public bool ShowOwnMergeButton => ShowMergeButton && !IsHosted;

    public bool ShowOwnSecondAction => ShowSecondAction && !IsHosted;

    // ==================== МЕСТА ХРАНЕНИЯ (задание пользователя, 11.10.2026) ====================

    /// <summary>Окно выбора объектов с ярлыками мест (у «2. Операции» их нет).</summary>
    public ObjectChooserViewModel? PlaceHost => Host as ObjectChooserViewModel;

    /// <summary>Ярлыки мест под верхней таблицей.</summary>
    public bool ShowsPlaceTabs => PlaceHost is not null;

    private bool _placeHooked;

    /// <summary>Смена ярлыка перечитывает список – только у показанного окна (ярлык общий для всех действий окна выбора).</summary>
    private void HookPlaceHost(ObjectChooserViewModel host)
    {
        if (_placeHooked)
        {
            return;
        }

        _placeHooked = true;
        host.PlaceChanged += () =>
        {
            Repo.StageDefaultPlace(host.SelectedPlace);
            if (ReferenceEquals(host.Active, this))
            {
                // Момент по умолчанию догоняет «сейчас» (ошибка пользователя, 15.10.2026; тест 266): объект, созданный позже открытия окна
                // (перемещённый на этот ярлык), иначе не попал бы в отбор прежнего «сейчас».
                ReloadFollowingNow();
            }
        };
    }

    /// <summary>
    /// ПРАВОЕ МЕНЮ ЯРЛЫКА → «ИЗМЕНИТЬ» (решение пользователя, 11.10.2026): окно правки значения словаря, как в «Свойствах»
    /// (ветка «Место хранения»); сохранили – место переименовано (у основного – имя ярлыка), список и ярлыки перечитаны, пользователь
    /// остаётся в «1. Объекты».
    /// </summary>
    public void EditPlace(StoragePlaceTab tab)
    {
        if (_jumpShell is not { } shell)
        {
            return;
        }

        var column = Repo.StorageColumn;
        var fields = new List<FieldEntry> { new() { Name = "Значение", Value = tab.Caption, IsRequired = true } };
        var panel = new AL.Views.TabbedAddPanel(
            shell,
            Dialog,
            AL.Services.Lang.F("Значение словаря «{0}» (поле «{1}»)", tab.Caption, column),
            new List<AL.Views.ObjectTab> { new(fields, null, "Значение", isAdd: false) },
            () => new List<FieldEntry> { new() { Name = "Значение", Value = string.Empty, IsRequired = true } },
            "Значение",
            operationFields: null,
            commit: (data, _) =>
            {
                var field = data.FirstOrDefault().Fields?.FirstOrDefault(f => f.Name == "Значение");
                try
                {
                    Repo.RenameStoragePlace(tab.IsMain ? string.Empty : tab.Value, field?.Value ?? string.Empty);
                    AL.Services.SynonymBook.Invalidate();
                    return true;
                }
                catch (Exception ex)
                {
                    if (field is not null)
                    {
                        field.Invalid = true;
                    }

                    Dialog.ShowMessage(ex.Message);
                    return false;
                }
            },
            singleRecord: true,
            fieldColumnHeader: "Свойства",
            okText: "Сохранить",
            hideTabs: true,
            allowRecordAddRemove: false,
            helpTopic: "Редактирование таблиц справочников",
            confirmDiscard: true,
            focusField: fields[0]);

        if (shell.ShowModal(panel) != true)
        {
            return;
        }

        // Переименованный открытый ярлык остаётся открытым под новым именем.
        if (PlaceHost is { } host && !tab.IsMain && AL.Data.ObjectStorage.Same(host.SelectedPlace, tab.Value))
        {
            host.SelectedPlace = AL.Data.ObjectStorage.Norm(fields[0].Value);
        }

        Load();
    }


    /// <summary>
    /// НОВЫЙ ЯРЛЫК МЕСТА (решение пользователя, 22.10.2026; как лист в Экселе): «+» в конце полосы ярлыков – новый последним (пункт
    /// «Добавить» правого меню снят 23.10.2026; <paramref name="after"/> – для тестов). Окно значения словаря, как в «Свойствах»; место сразу пишется в словарь поля «Место хранения» и
    /// открывается.
    /// </summary>
    public void AddPlace(StoragePlaceTab? after)
    {
        if (_jumpShell is not { } shell)
        {
            return;
        }

        var column = Repo.StorageColumn;
        var fields = new List<FieldEntry> { new() { Name = "Значение", Value = string.Empty, IsRequired = true } };
        string? added = null;
        var panel = new AL.Views.TabbedAddPanel(
            shell,
            Dialog,
            AL.Services.Lang.F("Новое значение словаря (поле «{0}»)", AL.Data.ObjectStorage.FieldCaption(column)),
            new List<AL.Views.ObjectTab> { new(fields, null, "Значение", isAdd: true) },
            () => new List<FieldEntry> { new() { Name = "Значение", Value = string.Empty, IsRequired = true } },
            "Значение",
            operationFields: null,
            commit: (data, _) =>
            {
                var field = data.FirstOrDefault().Fields?.FirstOrDefault(f => f.Name == "Значение");
                try
                {
                    var name = AL.Data.ObjectStorage.Norm(field?.Value);
                    Repo.AddStoragePlace(name, after is null ? null : after.IsMain ? string.Empty : after.Value);
                    added = name;
                    return true;
                }
                catch (Exception ex)
                {
                    if (field is not null)
                    {
                        field.Invalid = true;
                    }

                    Dialog.ShowMessage(ex.Message);
                    return false;
                }
            },
            singleRecord: true,
            fieldColumnHeader: "Свойства",
            valueColumnHeader: "Место",
            okText: "Сохранить",
            hideTabs: true,
            allowRecordAddRemove: false,
            helpTopic: "Редактирование таблиц справочников",
            confirmDiscard: true,
            focusField: fields[0]);

        if (shell.ShowModal(panel) != true || added is null)
        {
            return;
        }

        if (PlaceHost is { } host)
        {
            host.SelectedPlace = added;
        }

        Load();
    }


    /// <summary>Ярлык <paramref name="dragged"/> брошен на <paramref name="target"/> – встаёт на его место (решение пользователя, 22.10.2026).</summary>
    public void MovePlaceTab(string dragged, StoragePlaceTab target)
    {
        if (AL.Data.ObjectStorage.Same(dragged, target.Value))
        {
            return;
        }

        try
        {
            Repo.MoveStoragePlace(dragged, target.IsMain ? string.Empty : target.Value);
        }
        catch (Exception ex)
        {
            Dialog.ShowMessage(ex.Message);
            return;
        }

        Load();
    }

    /// <summary>
    /// ПРАВОЕ МЕНЮ ЯРЛЫКА → «УДАЛИТЬ» (решение пользователя, 22.10.2026): как удаление значения словаря в «Свойствах» – место, стоящее хоть
    /// у одного объекта, не удаляется (стандартная фраза); основное – служебное. Открытый ярлык удалён – открывается основной.
    /// </summary>
    public void DeletePlace(StoragePlaceTab tab)
    {
        try
        {
            Repo.DeleteStoragePlace(tab.IsMain ? string.Empty : tab.Value);
        }
        catch (Exception ex)
        {
            Dialog.ShowMessage(ex.Message);
            return;
        }

        if (PlaceHost is { } host && AL.Data.ObjectStorage.Same(host.SelectedPlace, tab.Value))
        {
            host.SelectedPlace = string.Empty;
        }

        Load();
    }

    /// <summary>
    /// ПЕРЕТАСКИВАНИЕ ОБЪЕКТОВ НА ЯРЛЫК – «ПЕРЕМЕСТИТЬ» БЕЗ ОКНА (решение пользователя, 11.10.2026): объекты целиком получают место
    /// ярлыка, действие пользовательское (умолчания «Переместить»), авто-соединение – с тёзкой нового места. Объекты того же
    /// места пропускаются. Отказ – сообщением.
    /// </summary>
    public void MoveToPlace(IReadOnlyList<int> objectIds, string place)
    {
        var target = AL.Data.ObjectStorage.Norm(place);
        var current = Repo.GetObjectPlaces(objectIds);
        var ids = objectIds.Where(id => current.TryGetValue(id, out var p) && !AL.Data.ObjectStorage.Same(p, target)).Distinct().ToList();
        if (ids.Count == 0)
        {
            return;
        }

        // «ПРИНУДИТЕЛЬНЫЙ РАСЧЁТ ТРУДОВОЙ СТОИМОСТИ» ВКЛЮЧЁН – БЕЗ ОКНА НЕЛЬЗЯ (решение пользователя, 11.10.2026): перемещение без «Работы
        // выполнена» себестоимость бы потеряло. Открывается окно «Переместить» (место – ярлыка), курсор на «Работе выполнена», ячейка
        // мигает зелёным. Выключен – как прежде, сразу.
        if (AL.Services.UserSettings.Current.ForceCostCalculation && _jumpShell is { } shell)
        {
            ModifyOperationViewModel editor;
            using (Repo.ReadMemo())
            {
                editor = new ModifyOperationViewModel(Repo, AppState, Dialog, shell, ids, move: true);
                if (!editor.Load())
                {
                    return;
                }
            }

            editor.PresetPlace(target.Length == 0 ? Repo.MainStorageName : target);
            FieldFocus.RequestWithFlash(editor.Labour.Field);   // исполнит главное окно, когда окно «Переместить» построится
            if (shell.ShowModal(editor) == true)
            {
                RefreshAfterOperation();
            }

            return;
        }

        try
        {
            var (comment, expense, income, operation) = MoveDefaults.Values(Repo);
            Repo.MoveWholeObjects(ids, target, AL.Services.AppClock.Now, comment, expense, income, operation);
        }
        catch (Exception ex)
        {
            Dialog.ShowError(AL.Services.Lang.F("Переместить не удалось.\n{0}", ex.Message));
            return;
        }

        // КАК ПОСЛЕ ВСЯКОГО ДЕЙСТВИЯ (ошибка пользователя, 15.10.2026; тест 266): прежде – простое перечитывание с прежним моментом
        // отбора, и перемещённый объект (создан «сейчас», позже открытия окна) на новом ярлыке не находился либо показывался выбывшим.
        RefreshAfterOperation();
    }

    /// <summary>Перечитать список: заданный пользователем момент отбора – как есть, момент по умолчанию – догоняет «сейчас».</summary>
    private void ReloadFollowingNow()
    {
        if (_filterUserChanged && RememberFilter)
        {
            Load();
        }
        else
        {
            ResetToNow();
        }
    }
}
