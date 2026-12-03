using System.Windows;
using AL.Data;
using AL.Services;
using AL.ViewModels;
using AL.Views;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;

namespace AL;

/// <summary>
/// Точка входа приложения. Настраивает generic host и DI-контейнер,
/// затем показывает главное окно.
/// </summary>
public partial class App : Application
{
    private readonly IHost _host;

    // Один экземпляр программы. Имена уникальны для приложения (GUID), чтобы не пересечься
    // с другими программами. Mutex держит «занятость», Event — сигнал «покажи своё окно».
    private const string SingleInstanceMutexName = "AL_SingleInstance_{7C1E9B34-4E2A-4C8D-9F1A-2B6D5E0A7C31}";
    private const string ActivateEventName = "AL_Activate_{7C1E9B34-4E2A-4C8D-9F1A-2B6D5E0A7C31}";
    private Mutex? _singleInstanceMutex;
    private EventWaitHandle? _activateEvent;
    private RegisteredWaitHandle? _activateWait;
    private Views.SplashWindow? _startupSplash;

    private bool _hostStarted;
    private const string ImportMessageVariable = "AL_IMPORT_COMPLETED_MESSAGE";
    private const string RestartParentVariable = "AL_RESTART_PARENT_PID";
    private string? _importMessage;

    // ⚠️ ОБРАБОТЧИК КАЛЕНДАРЯ ПЕРЕЕХАЛ вместе со своей разметкой в общий словарь оформления
    // (см. Resources/Styles.xaml и Styles.xaml.cs): разметка окна приложения ушла туда целиком.

    public App()
    {
        // ПЕРЕХВАТ СБОЕВ СТАВИМ ПЕРВЫМ ДЕЙСТВИЕМ ПРОГРАММЫ — раньше сборки контейнера.
        // Именно здесь и живут самые неуловимые падения: испорченный appsettings.json,
        // нехватка сборки, ошибка в регистрации служб. OnStartup для этого поздно: до него
        // ещё выполняется этот конструктор, а необработанное исключение в нём закрывает
        // программу молча — «не открывается, окна нет», и разбирать нечего.
        //
        // Журнал в этот момент ещё не очищен (Reset зовётся позже, после проверки
        // единственности): если сбой случится здесь, запись ляжет в хвост прошлого сеанса.
        // Это лучше, чем ничего, а при нормальном запуске хвост тут же и стирается.
        HookCrashHandlers();

        // При перезапуске прежнее окно сначала закрывается и сохраняет профиль.
        // Новый экземпляр до этого не читает настройки и не показывает окна.
        var restartParent = Environment.GetEnvironmentVariable(RestartParentVariable);
        Environment.SetEnvironmentVariable(RestartParentVariable, null);
        if (int.TryParse(restartParent, out var parentId) && parentId != Environment.ProcessId)
        {
            try
            {
                using var parent = System.Diagnostics.Process.GetProcessById(parentId);
                parent.WaitForExit();
            }
            catch (ArgumentException) { /* прежний экземпляр уже закрылся */ }
        }

        // КАКУЮ БАЗУ ОТКРЫВАЕМ — ДО СБОРКИ КОНТЕЙНЕРА, и это обязательно: контейнер тут же
        // читает настройки базы, а OnStartup случится позже. Аргументы берём у среды, а не у
        // события запуска, — его здесь ещё нет (см. AppInstance).
        AppInstance.Parse(Environment.GetCommandLineArgs()[1..]);

        // ⚠️ НАСТРОЙКИ ИЩЕМ РЯДОМ С СОБОЙ, А НЕ В РАБОЧЕМ КАТАЛОГЕ. По умолчанию host читает
        // appsettings.json из текущего каталога, а он зависит от того, ОТКУДА программу позвали:
        // Visual Studio ставит его в папку сборки, а запуск из другого места (ярлык, командный
        // файл, «Открыть с помощью») — куда придётся. Тогда файла не находится, описания
        // справочников оказываются пустыми, и программа падает на первом же обращении к ним
        // (замечено пользователем при запуске второй копии).
        _host = Host.CreateDefaultBuilder()
            .UseContentRoot(AppContext.BaseDirectory)
            .ConfigureServices((context, services) => ConfigureServices(context, services))
            .Build();
    }

    /// <summary>Сбой уже показан пользователю — второй раз не показываем (см. OnCrash).</summary>
    private bool _crashReported;

    /// <summary>
    /// ЛОВИМ ВСЁ, ЧТО ИНАЧЕ УБИЛО БЫ ПРОГРАММУ МОЛЧА. Источника три: поток разметки
    /// (<see cref="Application.DispatcherUnhandledException"/>), любой другой поток
    /// (<see cref="AppDomain.UnhandledException"/>) и незамеченная ошибка фоновой задачи
    /// (<see cref="System.Threading.Tasks.TaskScheduler.UnobservedTaskException"/>).
    /// </summary>
    private void HookCrashHandlers()
    {
        DispatcherUnhandledException += (_, args) =>
        {
            OnCrash("поток разметки", args.Exception);

            // ПОМЕЧАЕМ ОБРАБОТАННЫМ И ЗАКРЫВАЕМСЯ САМИ. Не пометив, мы получили бы то же
            // исключение вторым кругом — через AppDomain — и записали бы сбой дважды.
            // Продолжать работу после такого исключения нельзя: состояние ненадёжно, а
            // пользователю уже сказано, что работа прервана. Поэтому закрываемся сами,
            // управляемо — с записью «остановка» в журнал.
            args.Handled = true;
            Shutdown();
        };

        AppDomain.CurrentDomain.UnhandledException += (_, args) =>
            OnCrash("другой поток", args.ExceptionObject as Exception);

        System.Threading.Tasks.TaskScheduler.UnobservedTaskException += (_, args) =>
            DebugLog.Exception("фоновая задача", args.Exception);

        // «Остановка» пишется ТОЛЬКО у настоящего, первого экземпляра. Второй запуск тоже
        // проходит через Exit — и, не будь этой проверки, дописал бы «остановку» в журнал
        // РАБОТАЮЩЕГО сеанса (файл-то общий), а тот выглядел бы завершившимся на середине.
        Exit += (_, _) =>
        {
            if (_primaryInstance)
            {
                DebugLog.Write("остановка");
            }
        };
    }

    /// <summary>Мы — первый (и единственный) экземпляр: журнал сеанса наш (см. OnStartup).</summary>
    private bool _primaryInstance;

    /// <summary>Мы — ЛИШНИЙ запуск поверх работающего: в общий журнал не пишем вовсе.</summary>
    private bool _secondaryInstance;

    /// <summary>
    /// Записать сбой и сказать о нём пользователю ОДИН РАЗ: назвать журнал и попросить его
    /// прислать. Программу не спасаем — после необработанного исключения её состояние
    /// ненадёжно, и «продолжение» вреднее остановки.
    /// </summary>
    private void OnCrash(string where, Exception? ex)
    {
        // ВТОРОЙ ЭКЗЕМПЛЯР В ЖУРНАЛ НЕ ПИШЕТ. Файл общий, и его запись легла бы посреди
        // журнала РАБОТАЮЩЕГО сеанса — как будто сорвался он. Пользователю о сбое всё же
        // говорим: программа-то у него не открылась.
        if (!_secondaryInstance)
        {
            DebugLog.Exception(where, ex);
        }

        if (_crashReported)
        {
            return; // цепочка сбоев (сбой при закрытии после сбоя) — окном не докучаем
        }

        _crashReported = true;

        try
        {
            // Сбой мог случиться под колесиком ожидания (запуск, долгая операция) — сообщение
            // под ним выглядело бы зависшим.
            System.Windows.Input.Mouse.OverrideCursor = null;

            MessageBox.Show(
                SystemMessageText.SingleParagraph("Произошёл сбой, работа программы прервана. "
                    + "Журнал сеанса сохранён: " + DebugLog.Locations
                    + " Пришлите этот файл – по нему видно, что случилось."),
                "AL", MessageBoxButton.OK, MessageBoxImage.Error);
        }
        catch
        {
            // Показать окно может быть уже негде (сбой в потоке без разметки) — не беда:
            // запись в журнале сделана, а она и нужна.
        }
    }

    /// <summary>
    /// Регистрация сервисов, view-моделей и окон в контейнере.
    /// Здесь по мере роста приложения добавляются новые зависимости.
    /// </summary>
    private static void ConfigureServices(HostBuilderContext context, IServiceCollection services)
    {
        // Конфигурация базы (appsettings.json → секция "Database")
        var dbOptions = context.Configuration
            .GetSection(DatabaseOptions.SectionName)
            .Get<DatabaseOptions>() ?? new DatabaseOptions();

        // СВЕРКА С НАСТРОЙКОЙ — ЗДЕСЬ, ПОКА НИКТО НЕ ЧИТАЛ НАСТРОЕК И НЕ СТАВИЛ ЗАЩЁЛКУ: явно
        // названная обычная база остаётся обычной, а путь «.\base.accdb» делает базу рядом с
        // программой её собственной (см. AppInstance.Settle).
        AppInstance.Settle(dbOptions.Path);

        // БАЗА, НАЗВАННАЯ ПРИ ЗАПУСКЕ, СИЛЬНЕЕ НАСТРОЙКИ. Так открывают вторую базу на той же
        // машине — ради проверки переписки, когда второго компьютера нет (см. AppInstance).
        if (AppInstance.IsAlternate)
        {
            dbOptions.Path = AppInstance.BasePath;
        }

        // ⚠️ НАСТРОЕК СПРАВОЧНИКОВ МОЖЕТ НЕ ОКАЗАТЬСЯ — если appsettings.json не найден или
        // испорчен. Прежде программа падала на этом позже и в другом месте: «ключа „Objects“ нет
        // в словаре», из недр контейнера, — и по такому сообщению до причины не докопаться
        // (замечено пользователем). Говорим прямо и сразу, называя файл.
        if (!dbOptions.Tables.ContainsKey("Objects") || !dbOptions.Tables.ContainsKey("Subjects"))
        {
            throw new InvalidOperationException(
                "Не прочитан файл настроек appsettings.json (в нём описаны справочники). "
                + $"Он должен лежать рядом с программой: {AppContext.BaseDirectory}");
        }

        services.AddSingleton(Options.Create(dbOptions));

        // Инфраструктура
        services.AddSingleton<IAppState, AppState>();
        services.AddSingleton<IShellHost, ShellHost>();
        services.AddSingleton<IDialogService, DialogService>();
        services.AddSingleton<IReferenceRepository, AccessReferenceRepository>();

        // ViewModels — справочники
        services.AddSingleton<SubjectsViewModel>();
        services.AddSingleton<ObjectsRefViewModel>();
        services.AddSingleton<SystemParametersViewModel>();
        services.AddSingleton<PhaseFieldsViewModel>();
        services.AddSingleton<OperationFieldsViewModel>();
        services.AddSingleton<DefaultsViewModel>();

        // Сборка деревьев связанных таблиц: их четыре, а тип один — обычная регистрация
        // по типу дала бы только одно.
        services.AddSingleton<ReferenceNavFactory>();

        // ViewModels — разделы навигации
        services.AddSingleton<OperationsViewModel>();
        services.AddSingleton<ReportsViewModel>();
        services.AddSingleton<SettingsViewModel>();

        // ViewModels — главное окно
        services.AddSingleton<MainViewModel>();

        // Views
        services.AddSingleton<MainWindow>();
    }

    protected override async void OnStartup(StartupEventArgs e)
    {
        // ПРОМЕЖУТОК СПРАВА ПРИ СУЖЕНИИ СТОЛБЦА — у всех таблиц приложения (тест пользователя № 43).
        AL.Views.ColumnResizeGap.Register();
        // Число не влезает в столбец – звёздочки (решение пользователя, 02.10.2026).
        AL.Views.NumberOverflowStars.Register();
        // При листании формы выделена та же строка-поле (решение пользователя, 03.10.2026).
        AL.Views.FormRowMemory.Register();

        // ОДИН ЭКЗЕМПЛЯР — НА ОДНУ БАЗУ. Если программа уже запущена НА ЭТОЙ ЖЕ базе, просим тот
        // экземпляр показать своё окно и молча выходим: две программы над одним файлом Access —
        // верный способ его испортить. А вот копия на ДРУГОЙ базе запускается свободно: у неё и
        // защёлка другая. Ради этого всё и затевалось — проверять переписку двух баз на одной
        // машине, когда второй нет.
        var tag = AL.Services.AppInstance.Tag;
        var mutexName = SingleInstanceMutexName + tag;
        var eventName = ActivateEventName + tag;

        _singleInstanceMutex = new Mutex(initiallyOwned: true, mutexName, out var createdNew);
        if (!createdNew)
        {
            try
            {
                if (EventWaitHandle.TryOpenExisting(eventName, out var running))
                {
                    running.Set(); // разбудить запущенный экземпляр — он поднимет своё окно
                    running.Dispose();
                }
            }
            catch
            {
                // не удалось разбудить — всё равно выходим, второй экземпляр не нужен
            }

            _singleInstanceMutex.Dispose();
            _singleInstanceMutex = null;
            _secondaryInstance = true; // журнал не наш — см. OnCrash и обработчик Exit
            Shutdown();
            return;
        }

        // КОЛЕСИКО ОЖИДАНИЯ НА ВРЕМЯ ЗАПУСКА (просьба пользователя, 13.09.2026): от проверки
        // единственности до первой отрисовки главного окна, когда очередь диспетчера опустеет
        // (см. снятие у mainWindow.Show ниже). Лишний запуск выходит сразу — ему колесико ни к чему.
        var startupBusy = UiBusy.Scope();

        // ЖУРНАЛ — с чистого листа: он описывает РОВНО ЭТОТ сеанс. Накопленный за месяц
        // журнал бесполезен: в нём не найти, что было перед сбоем.
        //
        // ЗАВОДИМ ЕГО ТОЛЬКО ЗДЕСЬ — ПОСЛЕ проверки единственности, а не в начале запуска.
        // Второй запуск живёт полсекунды и сейчас же выходит; чисти он журнал первым делом,
        // он стирал бы журнал РАБОТАЮЩЕГО сеанса — ровно того, чей сбой и разбирается. А
        // случай этот не редкий: не дождавшись окна, программу запускают ещё раз.
        //
        // ПУТЬ К БАЗЕ берём у репозитория, а не у папки программы: рабочая база лежит в
        // пользовательской папке, и без полного пути непонятно, над какой базой был сбой.
        // Контейнер уже собран (в конструкторе), запуск служб для этого не нужен.
        string? databasePath = null;
        try
        {
            databasePath = _host.Services.GetRequiredService<IReferenceRepository>().ResolvedDbPath;
        }
        catch
        {
            // путь не определился — журнал всё равно нужен, просто без этой строки
        }

        _primaryInstance = true;
        DebugLog.Reset(databasePath);
        DebugLog.Write("запуск");
        AL.Data.DbCounter.ReportWhenIdle("запуск");
        // Сторож зависаний окна (просьба пользователя, 09.10.2026): «ЗАВИСАНИЕ» в журнале – что делалось, что шло в базе.
        UiFreezeWatch.Start(Dispatcher);

        // ЯЗЫК ИНТЕРФЕЙСА — до построения окон: надписи разметки читаются при их создании.
        Lang.Init();

        // Первый экземпляр: слушаем сигнал активации от последующих запусков (в фоне).
        _activateEvent = new EventWaitHandle(false, EventResetMode.AutoReset, eventName);
        _activateWait = ThreadPool.RegisterWaitForSingleObject(
            _activateEvent,
            (_, _) => Dispatcher.BeginInvoke(new Action(BringMainWindowToFront)),
            state: null, millisecondsTimeOutInterval: Timeout.Infinite, executeOnlyOnce: false);

        // Проверка обязательных внешних компонентов ДО обращения к базе. Главный из них —
        // провайдер Access OLEDB (Microsoft.ACE.OLEDB): без него база .accdb не открывается.
        // Проверяем в разрядности процесса (x64), поэтому отсутствие 64-битного провайдера
        // при установленном 32-битном тоже поймается. Предупреждаем и продолжаем — экраны и
        // так покажут ошибку, но текст здесь понятнее.
        CheckRequiredComponents();

        // ЗАСТАВКА (просьба пользователя, 11.10.2026) – после проверки компонентов (её сообщение не прячется за заставкой).
        // При обычном старте остаётся до первого входа, чтобы меню не мелькало перед карточкой «Войти».
        _importMessage = Environment.GetEnvironmentVariable(ImportMessageVariable);
        Environment.SetEnvironmentVariable(ImportMessageVariable, null);
        var splash = string.IsNullOrEmpty(_importMessage) ? new Views.SplashWindow() : null;
        _startupSplash = splash;
        if (splash is not null) ShowStartupWindow(splash);

        await _host.StartAsync();
        _hostStarted = true;

        // СХЕМА БАЗЫ ЖИВЁТ В ЭТАЛОНЕ (base.accdb рядом с AL.sln), а не в коде запуска.
        // Прежний список из двух десятков `Ensure*` — заведение таблиц, добавление столбцов,
        // переименования полей — УДАЛЁН: эталон приведён к нынешней схеме (15.08.2026), и
        // доводить её на старте больше нечего. Программа при запуске базу НЕ ПРАВИТ.
        //
        // Меняется схема — меняется эталон: очистить базу и нажать «Сохранить базу как
        // исходную» («Параметры системы»). Разовым миграциям и чисткам здесь не место: они
        // переживают свой повод и потом тихо портят данные (так предохранитель «количество
        // не может быть отрицательным» годами стирал плановые выбытия).
        //
        // Осталось ровно два действия, и оба — постоянные, а не переходные.
        try
        {
            var repo = _host.Services.GetRequiredService<IReferenceRepository>();
            var freshDatabase = false;
            if (Operators.SignInEnabled)
            {
                var resolvedPath = repo.ResolvedDbPath;
                var options = _host.Services.GetRequiredService<IOptions<DatabaseOptions>>().Value;
                freshDatabase = !System.IO.File.Exists(resolvedPath)
                    || (AppInstance.IsProgramBase && DbGuard.IsPackagedSeed(resolvedPath, options.SeedSha256));
            }

            repo.EnsureDatabaseFile();  // первый запуск: скопировать эталон в рабочую папку

            // КОНТРОЛЬ ВНЕШНИХ ИЗМЕНЕНИЙ (решение пользователя, 24.10.2026) – ДО ВСЯКОЙ ЗАПИСИ программы в базу (ниже она заводит
            // субъекта, «Я сам», валюту): сверка с отпечатком, записанным при прошлом закрытии.
            _externalChange = Operators.SignInEnabled && DbGuard.CheckAtStartup(repo, freshDatabase);

            // АВТОЗАМЕНА СИНОНИМОВ — кэш читает таблицу «Синонимы» через репозиторий, лениво,
            // при первом вписанном значении (см. SynonymBook).
            AL.Services.SynonymBook.Provider = repo.GetAllSynonyms;

            // ИНДИВИДУАЛЬНЫЕ ПАПКИ КОНТРАГЕНТОВ — служба папок спрашивает их через этот мостик
            // (сама она о базе не знает; см. DownloadFolder.IIndividualFolders).
            AL.Services.DownloadFolder.Individual = new AL.Services.IndividualFolders(repo);
            repo.EnsureSelfSubject();   // хотя бы один субъект — без него программе не с кем работать

            // «Я САМ» – ОБЪЕКТ ПО УМОЛЧАНИЮ (субъектный формат, решение пользователя, 05.10.2026): не в эталоне
            // (готовая версия требует пустой базы), а при запуске; есть – ничего не делается.
            try { repo.EnsureSelfSubjectObject(); }
            catch (Exception ex) { AL.Services.DebugLog.Write($"«Я сам» объектом не заведён: {ex.Message}"); }

            // ОСНОВНАЯ ВАЛЮТА — В СЛОВАРЕ «ВАЛЮТЫ» С ПЕРВОГО ЗАПУСКА (решение пользователя): у новой
            // базы параметр равен «Рубли», а словарь пуст, и до захода в «Параметры системы» валюты
            // не было ни в списках, ни в словаре справочника. Значение уже есть — записи нет.
            AL.Services.UserSettings.Current.EnsureMainCurrency(); // пустая – «Рубли» (06.10.2026)
            repo.AddCurrencyToDictionary(AL.Services.UserSettings.Current.MainCurrency);

            // ТЕКУЩИЙ СУБЪЕКТ НА СТАРТЕ — ТОТ ЖЕ, ЧТО В ПРОШЛОМ СЕАНСЕ: работают обычно за
            // одного субъекта, и переключаться заново при каждом запуске незачем. Помним ID, а
            // не имя: имя переименовываемо. Записи может уже не быть (субъекта удалили, базу
            // очистили) — тогда берём сам пользователя, то есть ПЕРВУЮ запись справочника, а не
            // имя «Я сам»: имя это он вправе сменить на своё. Имя текущего субъекта — ключ
            // поиска почти во всех окнах, и жёстко зашитое «Я сам» после переименования не
            // нашлось бы ни в одном из них.
            var remembered = UserSettings.Current.CurrentSubjectId is int lastId && lastId > 0
                ? repo.GetSubjectById(lastId)
                : null;

            if ((remembered ?? repo.GetSelfSubject()) is { } self)
            {
                var state = _host.Services.GetRequiredService<IAppState>();

                // ID ставим ВСЕГДА, даже если имя почему-то пусто: по ID окна находят субъекта
                // прямо, а по имени — поиском, и пустое имя не нашло бы ничего.
                state.CurrentSubjectId = self.Id;
                if (self.Name.Length > 0)
                {
                    state.CurrentSubjectName = self.Name;
                }
            }

            // Напоминание о расчётной валюте денежных объектов: запоминаем рубеж (что в базе
            // уже есть), чтобы напоминать только о ВНОВЬ созданных.
            // Абстрактные названия – для значка «Фт» и запретов окон (решение пользователя, 04.10.2026).
            AbstractNames.Init(repo);
            // Единицы для показа величин в просмотрщиках (новый интерфейс величин, 05.10.2026).
            AL.Data.UnitShow.Init(repo);
            UnitSelection.Show = field => UnitSelection.Open(field, repo,
                _host.Services.GetRequiredService<IShellHost>(), _host.Services.GetRequiredService<IDialogService>());
            SubjectSelection.Show = field => SubjectSelection.Open(field, repo,
                _host.Services.GetRequiredService<IShellHost>(), _host.Services.GetRequiredService<IDialogService>());
            // Картинки объектов хранятся внутри программы; внешние базы имеют отдельные подпапки профилей.
            ObjectPictures.Init(repo.ResolvedDbPath);

            // Отчёты готовой версии (решение пользователя, 16.10.2026): из файла рядом с программой – каждый один раз.
            DefaultReports.Apply(DefaultReports.ProgramFile);
            // Картинки иконок готовой версии (решение пользователя, 23.10.2026): в pics – один раз; очистка базы их восстанавливает.
            DefaultPictures.InstallOnce();

            MoneyObjectNotice.Init(repo,
                _host.Services.GetRequiredService<IDialogService>(),
                _host.Services.GetRequiredService<IShellHost>(),
                _host.Services.GetRequiredService<SettingsViewModel>().PriceObjects); // валюта и цена – в «Цене и коэффициентах» (06.10.2026)

            // Цена новых названий при «Принудительном расчёте трудовой стоимости» (01.10.2026): тот же приём.
            NewNamePriceNotice.Init(repo,
                _host.Services.GetRequiredService<IDialogService>(),
                _host.Services.GetRequiredService<IShellHost>());
            // С 09.10.2026 цена (у денежного – валюта) нового названия обязательна и пишется транзакцией действия: репозиторий
            // спрашивает её перед фиксацией (IReferenceRepository.PriceRequestHandler).
            repo.PriceRequestHandler = NewNamePriceNotice.Request;

            // «Сохранить как шаблон» в окнах выполнения операций (решение пользователя, 22.10.2026).
            TemplateSaving.Init(repo, _host.Services.GetRequiredService<IDialogService>());

            // Извещения «чужим» (решение пользователя, 12.10.2026): блоки, бывшие в базе при запуске, извещений не дают.
            AL.Services.Exchange.DealFlow.Init(repo, _host.Services.GetRequiredService<IDialogService>());

            // Перенос связи с субъектом на одноимённый итоговый объект (решение пользователя, 10.10.2026) – вопрос в момент
            // записи действия, перед фиксацией её транзакции (SubjectLink.TransferQuestion; «Да» – перенести).
            var linkDialog = _host.Services.GetRequiredService<IDialogService>();
            repo.SubjectLinkQuestion = question => linkDialog.Confirm(question);
        }
        catch
        {
            // База может быть недоступна — экраны покажут ошибку при обращении.
        }

        // Разделяемые шаблоны значков (в App.xaml) дотягиваются до настроек показа
        // «значков по умолчанию» через глобальный посредник — заполняем его singleton'ом AppState.
        if (Resources["AppStateProxy"] is Views.BindingProxy appStateProxy)
        {
            appStateProxy.Data = _host.Services.GetRequiredService<IAppState>();
        }

        // ЗЕЛЁНАЯ ВСПЫШКА УСПЕХА: начинаем запоминать нажатые кнопки. Один обработчик класса
        // на все кнопки программы — благодаря ему подсветку получают и кнопки на Command,
        // у которых своего обработчика Click нет (см. UiFlash).
        Views.UiFlash.Track();

        var mainWindow = _host.Services.GetRequiredService<MainWindow>();

        // Колесико снимаем, когда окно отрисовано И дозагрузилось: то, что окно ставит в очередь
        // при показе (списки, деревья), идёт раньше ApplicationIdle.
        EventHandler? rendered = null;
        rendered = (_, _) =>
        {
            mainWindow.ContentRendered -= rendered;
            Dispatcher.BeginInvoke(new Action(startupBusy.Dispose),
                System.Windows.Threading.DispatcherPriority.ApplicationIdle);
        };
        mainWindow.ContentRendered += rendered;

        // ВХОД В СИСТЕМУ (24.10.2026) – первым делом при загрузке главного окна, ДО восстановления открытой страницы: иначе
        // сперва мелькала её таблица (замечание пользователя).
        Views.MainWindow.StartupGate = Operators.SignInEnabled || !string.IsNullOrEmpty(_importMessage) || !AppClock.UseSystemTime
            ? ShowStartupGate : null;

        // Главное окно – главное и для приложения. При первом входе показываем его только вместе с карточкой входа.
        MainWindow = mainWindow;
        // Входная карточка должна быть первым окном после заставки. Главное окно уже готово,
        // но до появления карточки оно прозрачно — пользователь не увидит пустое меню.
        if (splash is not null) await splash.FinishAsync(hide: false);
        var hasStartupGate = Views.MainWindow.StartupGate is not null;
        if (hasStartupGate)
        {
            mainWindow.Opacity = 0;
        }

        ShowStartupWindow(mainWindow, activate: !hasStartupGate);
        if (!hasStartupGate)
        {
            splash?.Close();
            _startupSplash = null;
        }

        base.OnStartup(e);
    }

    /// <summary>Данные базы изменены вне программы (DbGuard): сообщение – перед окном входа.</summary>
    private bool _externalChange;

    /// <summary>
    /// ПОСЛЕ ЗАПУСКА (регистрация, решения пользователя, 24.10.2026): сообщение о внешнем изменении базы, затем «Войти в Систему» –
    /// меню заблокировано, пока оператор не вошёл; не вошёл («Покинуть Систему», закрытие окна) – программа закрывается (false).
    /// </summary>
    private bool ShowStartupGate()
    {
        var dialog = _host.Services.GetRequiredService<IDialogService>();
        if (!string.IsNullOrEmpty(_importMessage))
        {
            var message = _importMessage;
            _importMessage = null;
            RevealStartupWindow();
            dialog.ShowMessage(message);
        }

        if (!AppClock.UseSystemTime)
        {
            RevealStartupWindow();
            dialog.ShowMessage("В Параметрах системы установлен произвольный текущий момент. Рекомендуется заменить его на системный.");
        }

        if (!Operators.SignInEnabled) return true;

        if (_externalChange)
        {
            RevealStartupWindow();
            dialog.ShowMessage(DbGuard.Message);
        }

        var shell = _host.Services.GetRequiredService<IShellHost>();
        var repo = _host.Services.GetRequiredService<IReferenceRepository>();
        var panel = new LoginPanel(repo, dialog, shell);
        panel.Loaded += (_, _) => RevealStartupWindow();
        if (shell.ShowModal(panel) != true && panel.Result is null)
        {
            Shutdown();
            return false;
        }

        return true;
    }

    private void RevealStartupWindow()
    {
        if (MainWindow is not null)
        {
            MainWindow.Opacity = 1;
            RestoreStartupWindow(MainWindow);
        }

        _startupSplash?.Close();
        _startupSplash = null;
    }

    // Windows может передать первому окну команду запуска «свёрнуто».
    // Восстанавливаем состояние ПОСЛЕ Show, сохраняя выбранное пользователем развёрнутое окно.
    internal static void ShowStartupWindow(Window window, bool activate = true)
    {
        var state = window.WindowState == WindowState.Minimized ? WindowState.Normal : window.WindowState;
        window.Show();
        window.WindowState = state;
        if (activate) window.Activate();
    }

    private static void RestoreStartupWindow(Window window)
    {
        if (window.WindowState == WindowState.Minimized)
            window.WindowState = UserSettings.Current.WindowMaximized ? WindowState.Maximized : WindowState.Normal;
        window.Activate();
    }

    /// <summary>Поднять главное окно на передний план (по сигналу от второго запуска).</summary>
    private void BringMainWindowToFront()
    {
        if (MainWindow is null)
        {
            return;
        }

        if (MainWindow.WindowState == WindowState.Minimized)
        {
            MainWindow.WindowState = UserSettings.Current.WindowMaximized ? WindowState.Maximized : WindowState.Normal;
        }

        MainWindow.Show();
        MainWindow.Activate();
        // Кратко «поверх всех», чтобы окно точно всплыло, и сразу снять — не держим топмост.
        MainWindow.Topmost = true;
        MainWindow.Topmost = false;
        MainWindow.Focus();
    }

    /// <summary>
    /// Проверить наличие обязательных компонентов на компьютере и, при нехватке, показать
    /// понятное предупреждение. Сейчас проверяется провайдер Access OLEDB; список расширяемый.
    /// </summary>
    private static void CheckRequiredComponents()
    {
        var missing = new System.Collections.Generic.List<string>();

        if (!AceOleDbAvailable())
        {
            missing.Add(
                "• Microsoft Access Database Engine – провайдер «Microsoft.ACE.OLEDB» (64-битный).\n" +
                "   Установите «Microsoft Access Database Engine 2016 Redistributable» (версия x64)\n" +
                "   с сайта Microsoft. Без него база данных не откроется.");
        }

        if (missing.Count == 0)
        {
            return;
        }

        // Предупреждение показывается при запуске, под колесиком ожидания, — на время вопроса снимаем.
        using var _ = UiBusy.Suspend();
        MessageBox.Show(
            SystemMessageText.SingleParagraph("На компьютере не хватает компонентов, необходимых для работы программы: "
            + string.Join(" ", missing)
            + " Без них программа не сможет открыть базу данных. Установите недостающее "
            + "и запустите программу снова."),
            "AL – не хватает компонентов",
            MessageBoxButton.OK, MessageBoxImage.Warning);
    }

    /// <summary>Зарегистрирован ли в системе провайдер Access OLEDB (Microsoft.ACE.OLEDB.*).</summary>
    private static bool AceOleDbAvailable()
    {
        try
        {
            var providers = new System.Data.OleDb.OleDbEnumerator().GetElements();
            foreach (System.Data.DataRow row in providers.Rows)
            {
                var name = providers.Columns.Contains("SOURCES_NAME")
                    ? row["SOURCES_NAME"]?.ToString()
                    : null;
                if (!string.IsNullOrEmpty(name)
                    && name.StartsWith("Microsoft.ACE.OLEDB", System.StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }
        }
        catch
        {
            // Не удалось перечислить провайдеры (нет ядра OLEDB и т. п.) — считаем, что нет.
            return false;
        }

        return false;
    }

    /// <summary>
    /// ПЕРЕЗАПУСК ПРОГРАММЫ – после импорта базы (решение пользователя, 19.09.2026): кэши окон и
    /// репозитория помнят прежнюю базу, и честнее начать сеанс заново, чем чистить их поштучно.
    /// Защёлку одного экземпляра отпускаем ДО запуска нового, иначе он счёл бы себя лишним.
    /// </summary>
    public void Restart(bool databaseCleared = false, string? importMessage = null)
    {
        _activateWait?.Unregister(null);
        _activateWait = null;
        _activateEvent?.Dispose();
        _activateEvent = null;
        try
        {
            _singleInstanceMutex?.ReleaseMutex();
        }
        catch
        {
            // не владеем – отпускать нечего
        }

        _singleInstanceMutex?.Dispose();
        _singleInstanceMutex = null;

        // Состояние базы – до запуска нового экземпляра: он сверит его первым делом (DbGuard).
        DbGuard.Close(databaseCleared);

        var start = new System.Diagnostics.ProcessStartInfo(Environment.ProcessPath!) { UseShellExecute = false };
        start.Environment[RestartParentVariable] = Environment.ProcessId.ToString();
        foreach (var arg in Environment.GetCommandLineArgs()[1..])
        {
            start.ArgumentList.Add(arg);
        }

        if (importMessage is not null)
            start.Environment[ImportMessageVariable] = importMessage;

        System.Diagnostics.Process.Start(start);
        Shutdown();
    }

    protected override async void OnExit(ExitEventArgs e)
    {
        // Снять слушатель активации и отпустить mutex/событие один-экземпляра.
        _activateWait?.Unregister(null);
        _activateEvent?.Dispose();
        _singleInstanceMutex?.Dispose();

        // Второй экземпляр выходит ДО старта хоста — тогда останавливать нечего.
        if (_hostStarted)
        {
            // Дежурное соединение с базой закрываем сразу: после await выход может не дождаться
            // _host.Dispose, а движок Access лучше отпускать явно.
            // Отпечаток данных базы при закрытии (DbGuard, 24.10.2026) – пока соединение живо.
            DbGuard.Close();
            (_host.Services.GetService<IReferenceRepository>() as IDisposable)?.Dispose();

            await _host.StopAsync();
        }

        _host.Dispose();
        base.OnExit(e);
    }
}
