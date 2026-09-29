using System;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;

namespace AL.Services;

/// <summary>Реализация общего состояния приложения (singleton в DI).</summary>
public partial class AppState : ObservableObject, IAppState
{
    public AppState()
    {
        // Параметры системы восстанавливаем из сохранённых настроек (между сеансами).
        _includeFutureInReports = UserSettings.Current.IncludeFutureInReports;
        _showServiceRecords = UserSettings.Current.ShowServiceRecords;
        _autoPrice = UserSettings.Current.AutoPrice;
        _autoFactors = UserSettings.Current.AutoFactors;
        _useFactors = UserSettings.Current.UseFactors;
        _factorAtPeriodEnd = UserSettings.Current.FactorAtPeriodEnd;
        _createPacketFields = UserSettings.Current.CreatePacketFields;
        _syncWithCounterparties = UserSettings.Current.SyncWithCounterparties;
        _autoLoadMail = UserSettings.Current.AutoLoadMail;
        // Метод выбытия — ЧЕРЕЗ ПРИВЕДЕНИЕ: настройки прежних сеансов хранят «Фифо»/«Лифо»
        // строчными, а список окна предлагает «ФИФО»/«ЛИФО», и сохранённый выбор иначе пропал бы.
        _writeOffMethod = AL.Data.Lots.Method(UserSettings.Current.WriteOffMethod);
        _compositionForSingleUnit = UserSettings.Current.CompositionForSingleUnit;
        _renameConflictingObjects = UserSettings.Current.RenameConflictingObjects;
        _showWorkTime = UserSettings.Current.ShowWorkTime;
        _reserveEnabled = UserSettings.Current.ReserveEnabled;
        // Значки «неосновных типов» (Сч/Вщ/Пл/Тип) теперь показываются ВСЕГДА: чекбоксы их
        // управления скрыты в «Параметрах системы» (по просьбе). Значения в памяти форсируем
        // в true независимо от сохранённого; сами настройки и чекбоксы НЕ удалены — если снова
        // понадобится управление, вернуть чтение из UserSettings.Current и раскрыть секцию.
        _showElementaryIcon = true;
        _showSimpleIcon = true;
        _showNonPlannedIcon = true;
        _showUserTypeIcon = true;
        _treeDepth = UserSettings.ClampTreeDepth(UserSettings.Current.TreeDepth);

        // Часы приложения читают тот же выбор самостоятельно — здесь он нужен
        // только для переключателей на экране параметров.
        _useSystemTime = UserSettings.Current.UseSystemTime;
        _customNow = UserSettings.Current.CustomNow ?? DateTime.Now;
    }

    /// <summary>
    /// Текущий субъект. Начальное значение — имя, с которым заводят первого субъекта; на
    /// старте оно заменяется настоящим именем ПЕРВОЙ записи справочника (пользователь мог
    /// переименовать себя), см. App.OnStartup.
    /// </summary>
    [ObservableProperty]
    private string _currentSubjectName = "Я сам";

    /// <summary>
    /// ПАПКИ КОРРЕСПОНДЕНЦИИ СЛЕДУЮТ ЗА ТЕКУЩИМ СУБЪЕКТОМ: у каждого своего субъекта переписка
    /// своя (решение пользователя), иначе выйдет работа из чужого профиля. Имя передаётся
    /// службе папок здесь — в одном месте, чтобы не разойтись.
    /// </summary>
    partial void OnCurrentSubjectNameChanged(string value)
        => DownloadFolder.CurrentSubject = value;

    /// <summary>ID текущего субъекта.</summary>
    [ObservableProperty]
    private int? _currentSubjectId;

    /// <summary>
    /// Текущий субъект ЗАПОМИНАЕТСЯ МЕЖДУ СЕАНСАМИ: при следующем запуске программа
    /// возвращается к нему (см. App.OnStartup). Пустое значение не записываем — это не
    /// «субъекта нет», а «ещё не определился» (так бывает на старте до чтения справочника).
    /// </summary>
    partial void OnCurrentSubjectIdChanged(int? value)
    {
        // ЗАПОМНЕННЫЙ КОНТРАГЕНТ НЕ МОЖЕТ БЫТЬ САМИМ ТЕКУЩИМ СУБЪЕКТОМ. Окна передачи, обмена
        // и одалживания подставляют контрагента, выбранного последним; сделав этого контрагента
        // текущим субъектом, человек получал бы в окне самого себя. Проверка «контрагент ≠
        // субъект» стои́т и при записи, но узнавать об ошибке в конце операции поздно.
        //
        // ЧИСТИМ ДО ПРОВЕРКИ «ЗНАЧЕНИЕ НЕ МЕНЯЛОСЬ» (ниже): субъекта можно назначить и тем же
        // самым, а контрагент от этого законным не станет.
        if (value is int chosen && chosen > 0 && LastCounterpartyId == chosen)
        {
            LastCounterpartyId = null;
            LastCounterpartyName = string.Empty;
        }

        if (value is not int id || id <= 0 || UserSettings.Current.CurrentSubjectId == id)
        {
            return;
        }

        UserSettings.Current.CurrentSubjectId = id;
        UserSettings.Current.Save();
    }

    /// <summary>Контрагент, выбранный в обмене последним. Между сеансами не хранится.</summary>
    [ObservableProperty]
    private int? _lastCounterpartyId;

    [ObservableProperty]
    private string _lastCounterpartyName = string.Empty;

    /// <summary>Учитывать плановые объекты при вычислении отчётов (по умолчанию да).</summary>
    [ObservableProperty]
    private bool _includeFutureInReports = true;

    /// <summary>Сохранять изменение параметра между сеансами.</summary>
    partial void OnIncludeFutureInReportsChanged(bool value)
    {
        UserSettings.Current.IncludeFutureInReports = value;
        UserSettings.Current.Save();
    }

    /// <summary>Показывать служебные (авто-) записи (по умолчанию нет).</summary>
    [ObservableProperty]
    private bool _showServiceRecords;

    partial void OnShowServiceRecordsChanged(bool value)
    {
        UserSettings.Current.ShowServiceRecords = value;
        UserSettings.Current.Save();
    }

    /// <summary>
    /// ВЫСЧИТЫВАТЬ ЦЕНУ АВТОМАТИЧЕСКИ (по умолчанию да). Выключено — Система не назначает
    /// цен ни одной операцией: все цены вписывает пользователь. Само правило действует не
    /// здесь, а в записи цен (WriteOperationPrices/WriteSidePrice), и читает оно ту же
    /// сохранённую настройку — репозиторий о состоянии окна не знает.
    /// </summary>
    [ObservableProperty]
    private bool _autoPrice = true;

    partial void OnAutoPriceChanged(bool value)
    {
        UserSettings.Current.AutoPrice = value;
        UserSettings.Current.Save();
    }

    /// <summary>
    /// ВЫСЧИТЫВАТЬ КОЭФФИЦИЕНТЫ ПЕРЕВОДА АВТОМАТИЧЕСКИ (решение пользователя, 19.09.2026; см.
    /// UserSettings.AutoFactors). В IAppState не вынесено: окна операций читают UserSettings.
    /// </summary>
    [ObservableProperty]
    private bool _autoFactors = true;

    partial void OnAutoFactorsChanged(bool value)
    {
        UserSettings.Current.AutoFactors = value;
        UserSettings.Current.Save();
    }

    /// <summary>
    /// СЧИТАТЬ КОЭФФИЦИЕНТЫ ПЕРЕВОДА в отчётах — перенесено из настройки «Остатков и оборотов»
    /// (решение пользователя, 19.09.2026; см. UserSettings.UseFactors).
    /// </summary>
    [ObservableProperty]
    private bool _useFactors = true;

    partial void OnUseFactorsChanged(bool value)
    {
        UserSettings.Current.UseFactors = value;
        UserSettings.Current.Save();
    }

    /// <summary>Момент коэффициентов: true — на конец отчётного периода (исторические).</summary>
    [ObservableProperty]
    private bool _factorAtPeriodEnd;

    partial void OnFactorAtPeriodEndChanged(bool value)
    {
        UserSettings.Current.FactorAtPeriodEnd = value;
        UserSettings.Current.Save();
    }

    /// <summary>
    /// СОЗДАВАТЬ СВОЙСТВА ИЗ ЧУЖИХ НАКЛАДНЫХ (по умолчанию нет). Само правило действует не
    /// здесь, а в приёме пакета (ApplyTransferPacket), и читает оно ту же сохранённую
    /// настройку — репозиторий о состоянии окна не знает.
    /// </summary>
    [ObservableProperty]
    private bool _createPacketFields;

    partial void OnCreatePacketFieldsChanged(bool value)
    {
        UserSettings.Current.CreatePacketFields = value;
        UserSettings.Current.Save();
    }

    /// <summary>
    /// СИНХРОНИЗИРОВАТЬ УЧЁТ С КОНТРАГЕНТАМИ (по умолчанию нет). Само правило действует не
    /// здесь, а в записи операций: включено — сделка с чужим идёт через извещения, выключено —
    /// пишется одна наша половина, у себя (см. UserSettings.SyncWithCounterparties).
    /// </summary>
    [ObservableProperty]
    private bool _syncWithCounterparties;

    partial void OnSyncWithCounterpartiesChanged(bool value)
    {
        UserSettings.Current.SyncWithCounterparties = value;
        UserSettings.Current.Save();
    }

    /// <summary>Загружать входящую корреспонденцию самой (см. UserSettings.AutoLoadMail).</summary>
    [ObservableProperty]
    private bool _autoLoadMail;

    partial void OnAutoLoadMailChanged(bool value)
    {
        UserSettings.Current.AutoLoadMail = value;
        UserSettings.Current.Save();
    }

    /// <summary>Метод выбытия множественных объектов: ФИФО либо ЛИФО (см. UserSettings.WriteOffMethod).</summary>
    [ObservableProperty]
    private string _writeOffMethod = AL.Data.Lots.Fifo;

    partial void OnWriteOffMethodChanged(string value)
    {
        UserSettings.Current.WriteOffMethod = value;
        UserSettings.Current.Save();
    }

    /// <summary>
    /// Состав множественного объекта: false — по куче целиком (умолчание), true — по одной
    /// штуке, выбранной методом выбытия (см. UserSettings.CompositionForSingleUnit).
    /// </summary>
    [ObservableProperty]
    private bool _compositionForSingleUnit;

    partial void OnCompositionForSingleUnitChanged(bool value)
    {
        UserSettings.Current.CompositionForSingleUnit = value;
        UserSettings.Current.Save();
    }

    /// <summary>
    /// ПРИСЛАННЫЙ ОБЪЕКТ С ДРУГИМИ СВОЙСТВАМИ: false — записать НАШИ свойства (по умолчанию),
    /// true — принять под другим названием. Само правило действует в приёме пакета.
    /// </summary>
    [ObservableProperty]
    private bool _renameConflictingObjects;

    partial void OnRenameConflictingObjectsChanged(bool value)
    {
        UserSettings.Current.RenameConflictingObjects = value;
        UserSettings.Current.Save();
    }

    /// <summary>
    /// ПОКАЗЫВАТЬ В ТАБЛИЦАХ ПОЛЕ «РАБОЧЕЕ ВРЕМЯ» (по умолчанию нет). Рабочее время есть у
    /// каждого объекта, но нужно оно не каждому хозяйству: кто труд не считает, тому лишний
    /// столбец только мешает. Настройка решает ДВА вопроса разом – показ столбца «Рв» в
    /// таблицах объектов и доступность правки этого поля в «Изменить». Операции «Добавить»
    /// и «Рабочее время» от неё не зависят: первая заводит объект целиком, вторая только
    /// рабочим временем и занимается.
    /// </summary>
    [ObservableProperty]
    private bool _showWorkTime;

    /// <summary>
    /// ВКЛЮЧИТЬ РЕЗЕРВИРОВАНИЕ (решение пользователя, 17.09.2026; по умолчанию нет). Выключено —
    /// резерв не ставится нигде, поле «Рз» скрыто (см. UserSettings.ReserveEnabled). В IAppState
    /// не вынесено: окна и репозиторий читают UserSettings, привязке хватает самого AppState.
    /// </summary>
    [ObservableProperty]
    private bool _reserveEnabled;

    partial void OnReserveEnabledChanged(bool value)
    {
        UserSettings.Current.ReserveEnabled = value;
        UserSettings.Current.Save();
    }

    partial void OnShowWorkTimeChanged(bool value)
    {
        UserSettings.Current.ShowWorkTime = value;
        UserSettings.Current.Save();

        // Окна, открытые до переключения, сами о настройке не узнают — см.
        // UserSettings.WorkTimeShownChanged.
        UserSettings.NotifyWorkTimeShown();
    }

    /// <summary>Показывать значок элементарных объектов (Составной = нет). По умолчанию да.</summary>
    [ObservableProperty]
    private bool _showElementaryIcon;

    partial void OnShowElementaryIconChanged(bool value)
    {
        UserSettings.Current.ShowElementaryIcon = value;
        UserSettings.Current.Save();
    }

    /// <summary>Показывать значок простых объектов (Сложный = нет). По умолчанию да.</summary>
    [ObservableProperty]
    private bool _showSimpleIcon;

    partial void OnShowSimpleIconChanged(bool value)
    {
        UserSettings.Current.ShowSimpleIcon = value;
        UserSettings.Current.Save();
    }

    /// <summary>Показывать значок неплановых объектов и операций (Плановый = нет). По умолчанию да.</summary>
    [ObservableProperty]
    private bool _showNonPlannedIcon;

    partial void OnShowNonPlannedIconChanged(bool value)
    {
        UserSettings.Current.ShowNonPlannedIcon = value;
        UserSettings.Current.Save();
    }

    /// <summary>Показывать значок операций пользователя (Создание = 0). По умолчанию да.</summary>
    [ObservableProperty]
    private bool _showUserTypeIcon;

    partial void OnShowUserTypeIconChanged(bool value)
    {
        UserSettings.Current.ShowUserTypeIcon = value;
        UserSettings.Current.Save();
    }

    /// <summary>До какого уровня строить деревья (по умолчанию 12, пределы 1…50).</summary>
    [ObservableProperty]
    private int _treeDepth = UserSettings.DefaultTreeDepth;

    partial void OnTreeDepthChanged(int value)
    {
        var clamped = UserSettings.ClampTreeDepth(value);
        if (clamped != value)
        {
            // Вне пределов — вернуть в допустимые и уведомить ещё раз.
            TreeDepth = clamped;
            return;
        }

        UserSettings.Current.TreeDepth = clamped;
        UserSettings.Current.Save();
    }

    // ===== Текущая дата-время =====

    /// <summary>Брать «сейчас» с часов компьютера (по умолчанию да).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(UseCustomTime))]
    private bool _useSystemTime = true;

    /// <summary>
    /// Обратная сторона переключателя: нужна и второй кнопке выбора, и полю ввода —
    /// оно доступно только тогда, когда выбрана произвольная дата-время.
    /// </summary>
    public bool UseCustomTime
    {
        get => !UseSystemTime;
        set => UseSystemTime = !value;
    }

    /// <summary>Произвольная дата-время, принимаемая за «сейчас».</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CustomNowText))]
    private DateTime _customNow = DateTime.Now;

    /// <summary>
    /// Та же дата-время строкой, в принятом по всему приложению виде. Непонятный
    /// ввод не принимается: поле возвращает прежнее значение, а не сбрасывает его.
    /// </summary>
    public string CustomNowText
    {
        get => CustomNow.ToString(AppClock.Format, CultureInfo.CurrentCulture);
        set
        {
            if (DateTime.TryParseExact(value?.Trim() ?? string.Empty, AppClock.Format,
                    CultureInfo.CurrentCulture, DateTimeStyles.None, out var parsed))
            {
                CustomNow = parsed;
            }

            // Показать то, что действительно принято.
            OnPropertyChanged();
        }
    }

    partial void OnUseSystemTimeChanged(bool value)
    {
        AppClock.UseSystemTime = value;
        UserSettings.Current.UseSystemTime = value;
        UserSettings.Current.Save();
    }

    partial void OnCustomNowChanged(DateTime value)
    {
        AppClock.Custom = value;
        UserSettings.Current.CustomNow = value;
        UserSettings.Current.Save();
    }
}
