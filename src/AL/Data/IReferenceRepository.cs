using System;
using System.Data;

namespace AL.Data;

/// <summary>
/// Авто-соединение запрещено: в базе уже есть объект с таким же названием, но иной
/// структуры (различаются признаки «Составной»/«Сложный»). Операция, создавшая новый
/// объект, отменяется целиком; пользователю предлагается переименовать новый объект.
/// Отдельный тип — чтобы это сообщение показывалось как есть, без служебного «[шаг: …]».
/// </summary>
public sealed class AutoMergeStructureException : InvalidOperationException
{
    public AutoMergeStructureException(string message) : base(message) { }
}

/// <summary>
/// Доступ к таблице-справочнику в базе Access. Работает через DataTable,
/// что удобно для привязки к DataGrid и поддержки произвольного набора полей.
/// </summary>
public interface IReferenceRepository
{
    /// <summary>Загрузить таблицу целиком (со схемой и ключом) в DataTable.</summary>
    DataTable Load(ReferenceTableOptions table);

    /// <summary>Сохранить изменения DataTable (добавления/правки/удаления) в базу.</summary>
    void Save(ReferenceTableOptions table, DataTable data);

    // ==================== Дополнительные справочники ====================
    //
    // Поле справочника («Город») можно расширить своей таблицей: в ней ключевой столбец —
    // само поле, а рядом столбцы пользователя («Регион», «Климат»). Владельцем может быть
    // и дополнительный справочник, поэтому расширение вглубь получается само.

    /// <summary>Все связи: какое поле какой таблицы каким справочником расширено.</summary>
    IReadOnlyList<ExtraReference> GetExtraReferences();

    /// <summary>Справочник для поля (null — не создан).</summary>
    ExtraReference? FindExtraReference(string ownerTable, string field);

    /// <summary>
    /// Создать справочник для поля. Возвращает связь; если она уже есть, возвращает её же
    /// и ничего не создаёт.
    /// </summary>
    ExtraReference CreateExtraReference(string ownerTable, string field);

    /// <summary>
    /// Удалить справочник поля СО ВСЕМИ данными, а также все справочники, построенные на
    /// его собственных полях (вглубь). Вызывается при удалении поля-владельца.
    /// </summary>
    void DropExtraReference(string ownerTable, string field);

    /// <summary>
    /// Поле переименовали — переименовать ключевой столбец в его справочнике и поправить
    /// реестр. Связь при этом не рвётся.
    /// </summary>
    void RenameExtraReferenceField(string ownerTable, string oldField, string newField);

    /// <summary>
    /// Убедиться, что значение ключевого поля связанной таблицы есть у родителя: в таблице
    /// <paramref name="ownerTable"/> в столбце <paramref name="field"/> должна быть строка с
    /// этим значением. Нет — заводит её (только ключевое поле). Если родитель сам связанный —
    /// поднимает значение и выше по цепочке. Пустое значение игнорируется.
    /// </summary>
    void EnsureOwnerFieldValue(string ownerTable, string field, string value);

    /// <summary>
    /// Значение поля родителя переименовали — заменить это значение и в дочерних связанных
    /// таблицах (у которых поле — ключ), рекурсивно вглубь. Срабатывает, только если у
    /// родителя старого значения уже не осталось (у поля с повторами замену в одной строке
    /// не распространяем). Пустые значения или совпадение старого с новым — игнорируются.
    /// </summary>
    void PropagateOwnerValueRename(string ownerTable, string field, string oldValue, string newValue);

    /// <summary>Добавить в таблицу новое текстовое поле с указанным названием.</summary>
    void AddTextColumn(ReferenceTableOptions table, string columnName);

    /// <summary>
    /// Были ли в базе объекты и плановые объекты – хоть когда-нибудь, включая выбывшие и отменённые
    /// (строки «Объектов» удаляет только очистка базы). По ним оживают пункты меню (решение
    /// пользователя, 26.09.2026).
    /// </summary>
    (bool AnyObjects, bool AnyPlanned) ObjectPresence();

    /// <summary>
    /// Записать значение свойства названия в «Справочнике объектов», ТОЛЬКО ЕСЛИ ОНО ПУСТО (приём
    /// присланного: наши значения не перезаписываются). true – записано.
    /// </summary>
    bool FillCatalogValueIfEmpty(int objectRef, string column, string value);

    /// <summary>Переименовать поле (столбец) таблицы.</summary>
    void RenameColumn(ReferenceTableOptions table, string oldName, string newName);

    /// <summary>Удалить поле (столбец) таблицы со всеми его значениями.</summary>
    void DropColumn(ReferenceTableOptions table, string columnName);

    /// <summary>
    /// Сколько ссылок на запись с данным Id есть в связанной таблице
    /// (например, сколько раз субъект используется в «Объекты»).
    /// </summary>
    int CountReferences(ReferenceTableOptions table, object id);

    /// <summary>
    /// Гарантировать наличие строки с заданным значением уникального поля
    /// (используется для стартовой записи «Я сам»). Возвращает true, если добавили.
    /// </summary>
    bool EnsureRow(ReferenceTableOptions table, string uniqueValue);

    /// <summary>
    /// Вставить строку в таблицу и вернуть присвоенный автономер (ID).
    /// </summary>
    int InsertReturningId(string tableName, IReadOnlyDictionary<string, object?> values);

    /// <summary>
    /// Найти ID строки по значению ключевого поля (или null, если не найдено).
    /// </summary>
    object? FindId(string tableName, string keyColumn, string keyValue);

    /// <summary>Обновить значения указанных полей строки по её ID.</summary>
    void UpdateRow(string tableName, object id, IReadOnlyDictionary<string, object?> values);

    /// <summary>
    /// Удалить поле фазы («Поля фазы») и все связанные с ним записи в «Значения фазы»
    /// (одной транзакцией).
    /// </summary>
    void DeletePhaseField(object fieldId);

    /// <summary>Выполнить параметризованный SELECT и вернуть результат.</summary>
    DataTable Query(string sql, IReadOnlyList<object?> args);

    /// <summary>
    /// Данные для отчёта «Остатки-обороты»: по одному ряду на текущий-на-дату объект
    /// (в наличии, Дата создания ≤ <paramref name="toDate"/>, Субъект среди выбранных).
    /// Столбцы: «__edit» (дата правки), «__qty», «__mass», «__sum» (числовые поля) и по
    /// одному строковому столбцу на каждую характеристику (по её имени). Группировку,
    /// остатки на начало/конец и обороты вычисляет отчёт в памяти.
    ///
    /// <paramref name="reportCurrency"/> — ВАЛЮТА ОТЧЁТА (по умолчанию основная): объекты в ней
    /// идут по номиналу. <paramref name="reportCurrencyPrice"/> — цена единицы валюты отчёта
    /// в основной валюте: на неё ДЕЛИТСЯ стоимость прочих объектов (1 — отчёт в основной);
    /// NULL — цена валюты НЕИЗВЕСТНА, и всё, что через неё пересчитывается, помечается
    /// столбцом «__costUnknown» (отчёт покажет «?» вместо числа).
    /// <paramref name="mainCurrency"/> — ОСНОВНАЯ валюта: её деньги идут по номиналу,
    /// делённому на цену валюты отчёта. Своя цена у основной валюты может быть записана, но
    /// пока валюта основная, роли она не играет (рубль стоит рубль); без этой ветки в отчёте
    /// по другой валюте такие деньги молча обнулились бы.
    ///
    /// <paramref name="useRegistrationMoment"/> — считать движение случившимся по ПОЗДНЕЙШЕМУ
    /// из двух моментов: операции и её регистрации. Операция могла быть проведена задним
    /// числом, и до момента записи о ней никто не знал; с этим признаком отчёт показывает
    /// не только «что случилось на момент», но и «что на этот момент было видно».
    /// </summary>
    DataTable GetBalanceData(IReadOnlyList<int> subjectIds, DateTime toDate,
        IReadOnlyList<CharacteristicKey> characteristics,
        int? planned = 0, bool? composite = null, bool? complex = null,
        int? objectType = null, string? quantity = null,
        // ОТБОР «Рз» (решение пользователя, 12.09.2026): null — не отбирать, false — свободные,
        // true — зарезервированные (см. ObjectReserve).
        bool? reserve = null,
        DateTime? excludePlannedBefore = null,
        string? reportCurrency = null, DateTime? priceMoment = null,
        bool useRegistrationMoment = false,
        decimal? reportCurrencyPrice = 1m,
        string? mainCurrency = null,
        // ЦЕНА ЕДИНИЦЫ РАБОЧЕГО ВРЕМЕНИ. Задана — к стоимости каждого движения прибавляется
        // вложенный в объект труд, умноженный на неё. null — труд в стоимость не входит.
        decimal? workTimePrice = null,
        // МОМЕНТ КОЭФФИЦИЕНТОВ ПЕРЕВОДА («К→М», «М→К» справочника объектов). Задан — у объекта,
        // где своего показателя нет, «Количество» и «Масса» считаются переводом из его
        // собственного измерителя. null — переводов нет, показатели как в базе.
        DateTime? factorMoment = null,
        // Плановые считать по моменту операции: их срок не позже этого момента (null — не отбирать).
        DateTime? plannedNotAfter = null);

    /// <summary>Получить список имён столбцов таблицы.</summary>
    IReadOnlyList<string> GetColumnNames(string tableName);

    /// <summary>Есть ли поле с таким именем в любом из справочников (субъектов/объектов/фаз/операций).</summary>
    bool CharacteristicNameExists(string name);

    /// <summary>
    /// Сохранить данные представления (с учётом фильтра и сортировки <see cref="DataView"/>)
    /// в два файла: Access (.accdb) и Excel (.xlsx). Служебный столбец «ID» не выгружается.
    /// Возвращает краткий итог (что удалось/не удалось) для показа пользователю.
    /// </summary>
    string ExportView(DataView view, string title, string accessPath, string excelPath);

    /// <summary>
    /// Гарантия того, что в справочнике субъектов ЕСТЬ ЗАПИСЬ (первого зовут «Я сам»). Ничего
    /// не удаляет и не правит. Проверяется наличие записи, а не имя: имя первого субъекта
    /// пользователь вправе сменить на своё.
    /// </summary>
    void EnsureSelfSubject();

    /// <summary>
    /// САМ ПОЛЬЗОВАТЕЛЬ — первая запись справочника субъектов (наименьший ID). Опознаётся по
    /// ID, а не по имени: имя переименовываемо. null — справочник пуст или недоступен.
    /// </summary>
    (int Id, string Name)? GetSelfSubject();

    /// <summary>
    /// Субъект по ID: (ID, имя) или null, если такой записи нет. Нужен при запуске — вернуться
    /// к субъекту прошлого сеанса, если он ещё существует.
    /// </summary>
    (int Id, string Name)? GetSubjectById(int id);

    /// <summary>
    /// Наибольший ID таблицы объектов — дешёвый признак «объектов не прибавилось».
    /// 0 — объектов нет, −1 — прочитать не удалось.
    /// </summary>
    int MaxObjectId();

    /// <summary>
    /// Названия ДЕНЕЖНЫХ объектов (номинал есть, ни количества, ни массы), у которых не задана
    /// валюта (допсправочник «Названия», столбец «Валюта»). Для напоминания о расчётной валюте.
    /// Ошибку чтения НЕ глотает — бросает: «таких нет» и «не прочиталось» тут разные вещи.
    /// </summary>
    IReadOnlyList<string> MoneyNamesWithoutCurrency();

    /// <summary>
    /// Очистить пользовательские данные по требованию (кнопкой): объекты, операции,
    /// фазы, группы, значения и справочник объектов; в справочнике субъектов остаётся
    /// только сам пользователь (первая запись, как бы она ни была названа), и ему
    /// возвращается начальное имя «Я сам» — очистка возвращает базу к чистому листу.
    /// </summary>
    void ClearAllData();

    /// <summary>
    /// Скопировать текущую (рабочую) базу в указанный файл. Возвращает полный путь
    /// сохранённого файла. Куда сохранять, выбирает пользователь в обычном окне сохранения —
    /// поэтому одним действием закрываются оба случая: и просто выгрузить базу куда угодно,
    /// и положить её поверх исходной базы проекта (base.accdb рядом с AL.sln), с которой
    /// программа начинает на чистом месте.
    /// </summary>
    string ExportDatabase(string targetPath);

    /// <summary>
    /// ИМПОРТИРОВАТЬ БАЗУ ИЗ ФАЙЛА (решение пользователя, 19.09.2026): рабочая база
    /// переименовывается и остаётся в своей папке, на её место копируется выбранный файл.
    /// Возвращает полный путь, под которым сохранена прежняя база.
    /// </summary>
    string ImportDatabase(string sourcePath);

    /// <summary>
    /// Папка проекта (та, где лежит AL.sln) — начальная папка окна сохранения: чаще всего
    /// базу выгружают именно туда, поверх исходной. null — программа запущена не из проекта.
    /// </summary>
    string? ProjectFolder { get; }

    /// <summary>
    /// ПОЛНЫЙ путь к рабочему файлу базы (.accdb) — тому самому, с которым идёт работа.
    /// Нужен снаружи для журнала сеанса: разбирая сбой, первым делом надо знать, НАД КАКОЙ
    /// базой он случился (рабочая база лежит не рядом с программой, а в пользовательской
    /// папке, и по одному имени файла её не найти).
    /// </summary>
    string ResolvedDbPath { get; }

    /// <summary>
    /// Гарантировать наличие рабочей базы: если её ещё нет (первый запуск), создать
    /// из «эталона» (файла рядом с приложением). Рабочая база лежит в стабильной
    /// пользовательской папке и не затирается пересборкой.
    /// </summary>
    void EnsureDatabaseFile();

    /// <summary>
    /// Добавить пачку объектов ОДНОЙ операцией (Тип 1, поступление) с общим комментарием:
    /// создаётся операция + фаза-следствие, каждый объект добавляется под неё и сразу
    /// авто-объединяется с идентичным активным объектом (свой Тип 2). ВСЁ — в ОДНОЙ
    /// транзакции: при любом сбое не добавляется ни один объект.
    /// </summary>
    void AddObjectsWithMerge(object subjectId, string? comment, DateTime operationDate,
        IReadOnlyList<ObjectAddData> objects, IReadOnlyList<PhaseValueData> phaseValues,
        IReadOnlyList<PhaseValueData> operationValues);

    /// <summary>
    /// ОПЕРАЦИЯ 15 «РАБОЧЕЕ ВРЕМЯ»: записать труд, вложенный в объекты. Устроена как
    /// «Изменить» и ничем от неё не отличается по существу — исходный объект выбывает,
    /// вместо него приходит такой же, но с новым рабочим временем. Отдельная операция нужна
    /// потому, что вещь при этом НЕ МЕНЯЕТСЯ: меняется только вложенный в неё труд, и
    /// объявлять её изменённой было бы неправдой.
    ///
    /// ПЛАНОВЫХ ОБЪЕКТОВ НЕ СОЗДАЁТ: записывать труд будущим временем бессмысленно — труд
    /// или вложен, или нет. Время операции позже времени регистрации отвергается.
    /// </summary>
    void SetWorkTime(IReadOnlyList<WorkTimeInput> items, System.DateTime registrationDate,
        System.DateTime operationTime, string? comment,
        IReadOnlyList<PhaseValueData> expensePhaseValues,
        IReadOnlyList<PhaseValueData> incomePhaseValues,
        IReadOnlyList<PhaseValueData> operationValues);

    /// <summary>
    /// Поля фазы («Поля фазы») для указанного направления: false — приход, true — расход.
    /// По умолчанию СКРЫТЫЕ поля не возвращаются (их не показывают в операциях);
    /// <paramref name="includeHidden"/> = true — вернуть все, включая скрытые (для проверок
    /// уникальности имён и т.п.).
    /// </summary>
    IReadOnlyList<PhaseFieldInfo> GetPhaseFields(bool isExpense, bool includeHidden = false);

    /// <summary>ID служебных полей сторон сделки: «Отправители» (приход) и «Получатели» (расход); 0 — нет.</summary>
    (int Senders, int Receivers) GetDealPartyFieldIds();

    /// <summary>Живые партии объекта (см. Lots): свои либо прослеженные через источник.</summary>
    IReadOnlyList<LotRow> GetLots(int objectId);

    /// <summary>Имена субъектов, бывших контрагентами объектов, — словарь узла «Контрагент» (см. ObjectCounterparty).</summary>
    IReadOnlyList<string> GetObjectCounterpartyNames();

    /// <summary>
    /// Завести служебные поля фаз, если база их ещё не знает: «Доходы» у прихода и «Расходы»
    /// у расхода (см. <see cref="PhaseCatalog"/>). Зовётся сама из GetPhaseFields.
    /// </summary>
    void EnsurePhaseServiceFields();

    /// <summary>
    /// Поля операции («Поля операции») в порядке следования. По умолчанию без скрытых
    /// (см. <see cref="GetPhaseFields"/>); <paramref name="includeHidden"/> = true — все.
    /// </summary>
    IReadOnlyList<PhaseFieldInfo> GetOperationFields(bool includeHidden = false);

    // ==================== Видимость полей (реестр «Скрытые поля») ====================

    /// <summary>
    /// Создать таблицу-реестр «Скрытые поля» ([Таблица] TEXT, [Поле] TEXT), если её ещё
    /// нет. Поле считается скрытым, если в реестре есть строка с его владельцем и именем.
    /// </summary>
    void EnsureHiddenFieldsTable();

    /// <summary>
    /// Имена всех скрытых полей (без учёта регистра). Имена полей уникальны во всей базе,
    /// поэтому одного набора имён достаточно, чтобы отфильтровать скрытые в операциях.
    /// </summary>
    System.Collections.Generic.ISet<string> GetHiddenFieldNames();

    /// <summary>Скрыто ли поле <paramref name="field"/> справочника <paramref name="table"/>.</summary>
    bool IsFieldHidden(string table, string field);

    /// <summary>Задать видимость поля: true — скрыть (строка в реестре), false — показать.</summary>
    void SetFieldHidden(string table, string field, bool hidden);

    /// <summary>Переименовать поле в реестре скрытых (сохранить состояние при переименовании).</summary>
    void RenameHiddenField(string table, string oldName, string newName);

    /// <summary>
    /// Есть ли в столбце <paramref name="column"/> справочника <paramref name="table"/>
    /// (объектов/субъектов) хоть одно непустое значение — тогда удаление поля запрещено.
    /// </summary>
    bool ColumnHasValues(string table, string column);

    /// <summary>Уникальные непустые значения столбца (словарь основного поля) — для панели-словаря дерева.</summary>
    System.Collections.Generic.IReadOnlyList<string> GetDistinctColumnValues(string table, string column);

    /// <summary>Имена субъектов одной половины справочника: true — свои, false — чужие
    /// (см. <see cref="SubjectSide"/>). Для словаря ветвей «Свои»/«Чужие» в дереве структуры.</summary>
    System.Collections.Generic.IReadOnlyList<string> GetSubjectNames(bool own);

    /// <summary>Свой ли субъект (см. <see cref="SubjectSide"/>). Чужому передача идёт
    /// с ожиданием ответа и накладной: его учёт ведётся в его базе.</summary>
    bool IsOwnSubject(int subjectId);

    /// <summary>
    /// СИНХРОНИЗИРУЕМ ЛИ УЧЁТ С ЭТИМ КОНТРАГЕНТОМ. Общее правило — из «Параметров системы»
    /// (по умолчанию нет); у контрагента с индивидуальными настройками — его собственное.
    /// Про СВОЕГО субъекта спрашивать бессмысленно: обе стороны в одной базе.
    /// </summary>
    bool SyncWithCounterparty(int subjectId);

    /// <summary>
    /// ОБМЕН С ЧУЖИМ БЕЗ СИНХРОНИЗАЦИИ — одной записью: наше уходит, названное приходит, обе
    /// операции в одном блоке и одной транзакции. Возвращает ID операции передачи.
    ///
    /// БУДУЩИЙ момент отдачи даёт не выбытие, а ОБЯЗАТЕЛЬСТВО отдать — отрицательный плановый
    /// объект с контрагентом и сроком (решение пользователя, 12.09.2026); вещь остаётся на месте
    /// до актуализации, а возвращается 0: своей пользовательской операции у плановой пары нет.
    /// </summary>
    int ExchangeWithoutSync(int subjectId, int counterpartyId,
        IReadOnlyList<MergePartInput> given, ExchangeSideInput giveSide,
        IReadOnlyList<PlannedExchangeItem> received, ExchangeSideInput receiveSide,
        string? mainCurrency = null);

    /// <summary>
    /// ПОЛУЧЕНИЕ ОТ ЧУЖОГО БЕЗ СИНХРОНИЗАЦИИ: объекты, заданные названиями, появляются у нас
    /// одной операцией передачи-получения (11) — только приход, расхода у неё нет
    /// (см. AccessReferenceRepository.Receive.cs). Возвращает ID операции.
    /// </summary>
    int ReceiveObjects(int subjectId, int counterpartyId,
        IReadOnlyList<PlannedExchangeItem> items, ExchangeSideInput side);

    /// <summary>
    /// ВЗЯТЬ В ДОЛГ У ЧУЖОГО БЕЗ СИНХРОНИЗАЦИИ — зеркало «Дать в долг». Две записи в одном
    /// блоке: получение вещи и отрицательное плановое обязательство её вернуть. Половина
    /// контрагента не пишется: его учёт не наш. Возвращает ID операции получения.
    /// </summary>
    int BorrowObjects(int subjectId, int counterpartyId,
        IReadOnlyList<PlannedExchangeItem> items, ExchangeSideInput receiveSide,
        IReadOnlyList<PlannedExchangeItem> toReturn, ExchangeSideInput returnSide);

    /// <summary>
    /// СВОЙ субъект с таким именем (0 — нет такого). По нему проверяется, нам ли адресован
    /// документ сделки: он называет получателя (см. DealFlow.Load).
    /// </summary>
    int FindOwnSubject(string? name);

    /// <summary>
    /// Уникальные непустые значения свойства фазы (словарь) — из «Значения фазы» по полю с этим
    /// именем и стороной (приход/расход). Свойства фаз хранятся строками в «Поля фазы», а их
    /// значения — в «Значения фазы» (по номеру поля), поэтому обычный словарь по столбцу не годится.
    /// </summary>
    System.Collections.Generic.IReadOnlyList<string> GetDistinctPhaseValues(string fieldName, bool isExpense);

    /// <summary>
    /// Уникальные непустые значения поля операции (словарь) — из «Значения операции» по полю с
    /// этим именем. Поля операции хранятся строками в «Поля операции», значения — в «Значения
    /// операции» (по номеру поля).
    /// </summary>
    System.Collections.Generic.IReadOnlyList<string> GetDistinctOperationValues(string fieldName);

    /// <summary>Словари значений всех полей операций одним запросом: имя поля → уникальные значения.</summary>
    System.Collections.Generic.IReadOnlyDictionary<string, System.Collections.Generic.IReadOnlyList<string>>
        GetOperationValueDictionaries();

    /// <summary>Словари значений всех полей фаз одной стороны одним запросом: имя поля → уникальные значения.</summary>
    System.Collections.Generic.IReadOnlyDictionary<string, System.Collections.Generic.IReadOnlyList<string>>
        GetPhaseValueDictionaries(bool isExpense);

    /// <summary>Найти словарь поля (самостоятельный редактируемый список), либо null.</summary>
    FieldDictionary? FindFieldDictionary(string field);

    /// <summary>
    /// Словарь поля как одностолбцовая таблица (для редактирования типовым окном справочника).
    /// Создаёт при первом обращении и наполняет начальными значениями <paramref name="seed"/>
    /// (тем, что словарь уже показывал — значениями из операций).
    /// </summary>
    ReferenceTableOptions GetOrCreateFieldDictionary(
        string field, System.Collections.Generic.IEnumerable<string>? seed);

    /// <summary>Значения словаря поля (пусто, если словарь ещё не заведён).</summary>
    System.Collections.Generic.IReadOnlyList<string> GetFieldDictionaryValues(string field);

    /// <summary>
    /// Подсказки быстрого ввода для поля операции/фазы (выпадающий список + подстановка):
    /// значения его словаря, если он заведён, иначе — уже введённые в операциях/фазах значения.
    /// <paramref name="phaseSide"/>: null — поле операции; true/false — поле фазы (расход/приход).
    /// Единый источник для всех окон операций.
    /// </summary>
    System.Collections.Generic.IReadOnlyList<string> GetFieldSuggestions(string field, bool? phaseSide);

    /// <summary>Завести словарь поля (пустой), если его ещё нет — вызывается при создании поля.</summary>
    void EnsureFieldDictionary(string field);

    /// <summary>
    /// ВСЕ ИЗВЕСТНЫЕ ЗНАЧЕНИЯ ХАРАКТЕРИСТИКИ — тот же словарь, что показывает дерево
    /// справочника: у полей операций и фаз — словарь поля, у объектов и субъектов — значения
    /// столбца их справочника, у «Действия» — список действий. Нужен отчёту «Остатки и
    /// обороты»: со снятой галочкой «не показывать нулевые» строки заводятся по СЛОВАРЮ, а не
    /// по тому, что нашлось в движениях. Пусто — у категории словаря нет (промежутки).
    /// </summary>
    System.Collections.Generic.IReadOnlyList<string> GetCharacteristicValues(string category, string name);

    // Правка значений прямо в панели «Словарь» (см. AccessReferenceRepository.Dictionary).

    /// <summary>Встречается ли значение в записях: <paramref name="phaseSide"/> null — операции, иначе фазы.</summary>
    bool FieldValueUsed(string field, bool? phaseSide, string value);

    /// <summary>Переименовать значение в словаре поля И в записях операций/фаз.</summary>
    void RenameFieldValue(string field, bool? phaseSide, string oldValue, string newValue);

    /// <summary>Дописать значение в словарь поля (словарь заводится, если его ещё нет).</summary>
    void AddFieldDictionaryValue(string field, string value);

    /// <summary>Убрать значение из словаря поля (записи не трогаются — их проверяют до вызова).</summary>
    void DeleteFieldDictionaryValue(string field, string value);

    /// <summary>Встречается ли значение в столбце таблицы (справочник либо допсправочник).</summary>
    bool ColumnValueUsed(string table, string column, string value);

    /// <summary>Переименовать значение в столбце таблицы (во всех её строках).</summary>
    void RenameColumnValue(string table, string column, string oldValue, string newValue);

    // ==================== Архив документов сделок (см. AccessReferenceRepository.Deals) ====================

    /// <summary>Записать документ в архив; у нашего документа номером становится ID строки. Возвращает ID.</summary>
    int SaveDealDocument(AL.Services.Exchange.DealDocument doc, bool received, string status);

    /// <summary>Сменить статус документа.</summary>
    void SetDealStatus(int id, string status);

    /// <summary>Связать документ с блоком операций, записанных по нему.</summary>
    void SetDealBlock(int id, int block);

    /// <summary>Документ, по которому записан этот блок (null — таких нет).</summary>
    DealRecord? FindDealByBlock(int block);

    /// <summary>Самый новый блок операций (null — блоков нет).</summary>
    int? NewestBlockId();

    /// <summary>Первый блок, записанный после блока с этим ID (null — новых нет).</summary>
    int? FirstBlockAfter(int id);

    /// <summary>Блок операции (null — операции нет).</summary>
    int? BlockOfOperation(int operationId);

    /// <summary>Все документы архива, новые первыми.</summary>
    System.Collections.Generic.IReadOnlyList<DealRecord> GetDealDocuments();

    /// <summary>Документы одной темы, по порядку записи.</summary>
    System.Collections.Generic.IReadOnlyList<DealRecord> GetThemeDocuments(System.Guid theme);

    /// <summary>Документ по отправителю и его номеру (наш — по ID, полученный — по номеру отправителя).</summary>
    DealRecord? FindDealDocument(string sender, int number);

    /// <summary>Документ по ID строки архива.</summary>
    DealRecord? GetDealDocument(int id);

    // ==================== Синонимы значений полей (см. AccessReferenceRepository.Synonyms) ====================

    /// <summary>Все синонимы всех полей — для кэша автозамены (SynonymBook).</summary>
    System.Collections.Generic.IReadOnlyList<SynonymRow> GetAllSynonyms();

    /// <summary>Синонимы одного значения поля (по алфавиту).</summary>
    System.Collections.Generic.IReadOnlyList<SynonymRow> GetSynonyms(string field, string value);

    /// <summary>Добавить синоним значению; отказ — InvalidOperationException с текстом для пользователя.</summary>
    int AddSynonym(string field, string value, string synonym);

    /// <summary>Изменить текст синонима; отказ — InvalidOperationException с текстом для пользователя.</summary>
    void UpdateSynonym(int id, string synonym);

    /// <summary>Удалить синоним.</summary>
    void DeleteSynonym(int id);

    /// <summary>Поле переименовано — перенести его синонимы под новое имя.</summary>
    void RenameSynonymsField(string oldField, string newField);

    /// <summary>Поле удалено — удалить его синонимы.</summary>
    void DropSynonymsOfField(string field);

    /// <summary>Основное значение переименовано — перенести его синонимы на новое.</summary>
    void RenameSynonymsValue(string field, string oldValue, string newValue);

    /// <summary>Переименовать словарь поля вслед за полем (столбец + запись реестра).</summary>
    void RenameFieldDictionary(string oldField, string newField);

    /// <summary>Удалить словарь поля вместе с полем (таблица + запись реестра).</summary>
    void DropFieldDictionary(string field);

    /// <summary>
    /// Автонаполнение: добавить значение в словарь поля, если словарь ЗАВЕДЁН и значения там ещё
    /// нет. У полей без словаря — ничего не делает (их словарь и так строится из значений операций).
    /// </summary>
    void AbsorbIntoFieldDictionary(string field, string value);

    /// <summary>
    /// СЛОВАРЬ ВАЛЮТ — все известные Системе значения поля «Валюта»: и заведённые в словаре
    /// самого поля, и уже проставленные объектам. Объединение, а не «одно вместо другого»:
    /// основную валюту вписывают руками на пустой базе (объектов ещё нет), а объектам её
    /// проставляют позже — оба источника нужны одновременно.
    /// </summary>
    System.Collections.Generic.IReadOnlyList<string> GetCurrencyDictionary();

    /// <summary>
    /// Дописать значение в словарь поля «Валюта», если его там ещё нет (словарь при
    /// необходимости заводится). Нужно основной валюте: её вписывают вручную в «Параметрах
    /// системы», и без этого она нигде больше не появлялась бы — ни в отчёте, ни в подсказках
    /// допсправочника.
    /// </summary>
    void AddCurrencyToDictionary(string currency);

    /// <summary>
    /// ПЕРЕИМЕНОВАТЬ ВАЛЮТУ В БАЗЕ: значение «Валюта» у всех денежных объектов и строку в
    /// словаре этого поля. Валюта хранится ТЕКСТОМ (ключей у неё нет), поэтому переименование —
    /// правка текста в обоих местах. Цены не трогаются: они записаны в основной валюте и от
    /// её названия не зависят. Возвращает true, если что-то изменилось.
    /// </summary>
    bool RenameCurrency(string oldName, string newName);

    /// <summary>
    /// ЭТАЛОНЫ СТОИМОСТИ — денежные объекты справочника (те, у кого проставлена «Валюта»):
    /// название и его валюта. Через ЦЕНУ эталона пересчитывается отчёт в неосновную валюту.
    /// Эталон, а не валюта: одну валюту могут нести несколько объектов с РАЗНЫМИ ценами, и
    /// коэффициент был бы неопределён; у объекта же цена всегда одна.
    /// </summary>
    System.Collections.Generic.IReadOnlyList<PriceStandard> GetPriceStandards();

    /// <summary>
    /// Цена эталона на момент — коэффициент пересчёта (сколько единиц ОСНОВНОЙ валюты за
    /// единицу валюты эталона). Читается через «Архив цен», как любая цена на момент.
    /// NULL — цена НЕИЗВЕСТНА (эталона нет либо цена ему не задана): отчёт покажет «?».
    /// Записанный ноль возвращается числом.
    /// </summary>
    decimal? GetStandardPrice(string standard, DateTime moment);

    /// <summary>Действующие цены справочника объектов: название → цена (null — не задана).</summary>
    System.Collections.Generic.IReadOnlyDictionary<string, decimal?> GetCatalogPrices();

    /// <summary>Есть ли в базе хоть одна записанная цена (справочник или архив).</summary>
    bool HasAnyPrice();

    /// <summary>
    /// ДЕНОМИНАЦИЯ при смене основной валюты: разделить ВСЕ записанные цены на курс — и
    /// действующие в «Справочнике объектов», и всю историю в «Архиве цен», одной транзакцией.
    /// Пустые цены не трогаются (пустая — «неизвестна», а не ноль). Ошибки не глушатся.
    /// </summary>
    void RescalePrices(decimal rate);

    /// <summary>Все имена полей/столбцов во всех справочниках разом — для быстрой проверки занятости имени.</summary>
    System.Collections.Generic.ISet<string> GetAllCharacteristicNames();

    // ==================== Порядок полей (реестр «Порядок полей») ====================

    /// <summary>Создать реестр «Порядок полей» ([Таблица],[Поле],[Порядок]), если его ещё нет.</summary>
    void EnsureFieldOrderTable();

    /// <summary>Порядок полей таблицы из реестра: имя поля → порядковый номер.</summary>
    System.Collections.Generic.IReadOnlyDictionary<string, int> GetFieldOrder(string table);

    /// <summary>
    /// Записать порядок полей таблицы по списку имён (индекс = порядок). Перезаписывает
    /// записи реестра для этой таблицы; для таблиц «Поля …» дополнительно обновляет их
    /// собственный «Порядок».
    /// </summary>
    void SetFieldPositions(string table, System.Collections.Generic.IReadOnlyList<string> orderedNames);

    /// <summary>Есть ли поле фазы («Поля фазы») с таким названием (без учёта регистра).</summary>
    bool PhaseFieldNameExists(string name);

    /// <summary>Есть ли поле операции («Поля операции») с таким названием (без учёта регистра).</summary>
    bool OperationFieldNameExists(string name);

    /// <summary>
    /// Удалить поле операции («Поля операции») и все связанные записи «Значения операции».
    /// </summary>
    void DeleteOperationField(object fieldId);

    /// <summary>
    /// «Справочник объектов»: + «Валюта» (TEXT) — обязательное поле объекта (запертая ветка
    /// дерева под «Название»); заодно заводит словарь этого поля. Безопасно вызывать многократно.
    /// </summary>
    void EnsureObjectCurrencyField();

    /// <summary>
    /// Цены: столбец «Цена» (денежный) в «Справочнике объектов» и журнал «Архив цен»
    /// ([Название], [Момент регистрации], [Цена]). Заодно разовый перенос с прежней модели
    /// (связанная таблица «Цены»). Безопасно вызывать многократно. См. <see cref="PriceCatalog"/>.
    /// </summary>
    void EnsurePriceTables();

    /// <summary>
    /// Завести столбцы коэффициентов перевода («К→М», «М→К») в справочнике объектов и в архиве,
    /// если их ещё нет. Проверяется один раз за сеанс; нужно базам, начатым до появления этих
    /// столбцов (программа при запуске базу не правит — см. App.OnStartup).
    /// </summary>
    void EnsureFactorColumns();

    /// <summary>
    /// Стереть коэффициент, ставший бессмысленным после того, как первый объект определил
    /// измеритель названия: у штучного «М→К», у весового «К→М». Правка записи справочника плюс
    /// строка журнала, обычным порядком. У денежного не стирается ничего.
    /// </summary>
    void DropMeaninglessFactor(int objectRef, int? blockId = null);

    /// <summary>
    /// Записать в журнал «Архив цен» цену и оба коэффициента перевода. Строка пишется при
    /// изменении ЛЮБОГО из трёх значений и хранит все три: история у них общая.
    /// <paramref name="moment"/> = null — взять текущий момент.
    /// </summary>
    /// <paramref name="blockId"/> — блок, записавший строку автоматически; null — запись пользователя.
    void ArchivePrice(string name, decimal? price, double? toMass, double? toQty, DateTime? moment,
        int? blockId = null);

    /// <summary>
    /// Коэффициенты перевода у названия объекта (null — названия в справочнике нет). Спрашивают
    /// по номеру самого объекта: окно решения держит в руках присланный объект.
    /// </summary>
    (double? ToMass, double? ToQty)? FactorsOfObject(int objectId);

    /// <summary>
    /// Записать коэффициент, выведенный из ручного перевода измерителя: правка записи
    /// справочника плюс строка журнала. <paramref name="toMass"/>: true — «К→М», false — «М→К».
    /// Возвращает false, если писать было некуда.
    /// </summary>
    bool SetObjectFactor(int objectId, bool toMass, double value, int? blockId = null);

    /// <summary>
    /// То же, что <see cref="SetObjectFactor"/>, но запись справочника — по НАЗВАНИЮ: у названия,
    /// заведённого самой операцией, объекта до записи нет. false — названия нет.
    /// </summary>
    bool SetNameFactor(string name, bool toMass, double value, int? blockId = null);

    /// <summary>Коэффициенты перевода названия (null — названия в справочнике нет).</summary>
    (double? ToMass, double? ToQty)? FactorsOfName(string name);

    /// <summary>ID строк «Архива цен», записанных блоком (по возрастанию).</summary>
    IReadOnlyList<int> PriceArchiveRowsOfBlock(int blockId);

    /// <summary>Пользовательская операция блока (нет — первая операция блока; нет блока — null).</summary>
    int? UserOperationOfBlock(int blockId);

    /// <summary>
    /// Объект переименован — переименовать его в «Архиве цен». Вызывается из
    /// <see cref="PropagateOwnerValueRename"/>; отдельно нужен потому, что архив в реестре
    /// допсправочников не числится.
    /// </summary>
    void RenamePriceOwner(string oldName, string newName);

    /// <summary>
    /// Актуализировать будущий объект: одной операцией (атомарно) объект выбывает,
    /// а вместо него добавляется точно такой же, но текущий (Будущий = False).
    /// </summary>
    void ActualizeObject(object objectId);

    /// <summary>
    /// Актуализировать ОТРИЦАТЕЛЬНЫЙ плановый объект (плановое удаление): найти фактический
    /// объект того же названия/типа/структуры и изъять из него запланированную величину, а
    /// плановую пометку удалить. Нет фактического — исключение. Не хватило — частично,
    /// возвращает true (остаток остаётся плановым).
    ///
    /// <paramref name="requestedAmount"/> — сколько от запланированного удаления актуализировать
    /// сейчас (частичная актуализация: пользователь уменьшил списываемую часть в окне «Было»).
    /// null или величина не меньше запланированной — актуализируется всё плановое удаление.
    /// Незатребованная часть остаётся плановой (отрицательной), как и нехватка факта.
    ///
    /// <paramref name="operationTime"/> — время операции (в будущее не пускается; null — «сейчас»);
    /// <paramref name="comment"/> — комментарий операции; <paramref name="phaseValues"/> — свойства
    /// РАСХОДНОЙ фазы (единственной содержательной); <paramref name="operationValues"/> — свойства
    /// операции. Всё необязательно.
    /// </summary>
    bool ActualizeNegativePlan(object objectId, out bool counterpartyPairMissing,
        decimal? requestedAmount = null,
        DateTime? operationTime = null, string? comment = null,
        IReadOnlyList<PhaseValueData>? phaseValues = null,
        IReadOnlyList<PhaseValueData>? operationValues = null);

    /// <summary>
    /// Предварительные данные для окна «Актуализировать плановое удаление» (окно «Было/Станет»):
    /// сам отрицательный плановый объект (величина к списанию — положительная) и найденный
    /// фактический тёзка того же типа/структуры с его наличием. Фактического нет — <see
    /// cref="NegativePlanPreview.HasFactual"/> = false (окно предупредит об отказе). Возвращает
    /// null, если планового объекта нет или он не отрицательный.
    /// </summary>
    NegativePlanPreview? GetNegativePlanPreview(object objectId);

    /// <summary>
    /// Прочитать исходные данные будущего объекта для окна «Актуализировать»:
    /// сам объект (название, характеристики, числа), а также комментарий, значения
    /// полей фазы (по приходу) и полей операции из операции его создания. Возвращает
    /// null, если объект не найден.
    /// </summary>
    ActualizationSource? GetActualizationSource(object objectId);

    /// <summary>
    /// Актуализировать несколько плановых объектов ОДНОЙ операцией «Актуализировать»
    /// (Номер 8): все выбывают, вместо каждого приходит фактический (Плановый=false)
    /// с «Дата создания» = фактическое время. Плановый момент остаётся у выбывшего
    /// планового объекта — они связаны этой же операцией.
    /// Объекты, у которых <see cref="MergePartInput.WholeObject"/> = false, сначала
    /// делятся служебным «Разрезать» — актуализируется только отделённая часть,
    /// остаток продолжает ждать. Значения полей фазы и операции общие. Всё в одном
    /// блоке и одной транзакции; в конце — авто-соединение по каждому новому объекту.
    /// </summary>
    /// <paramref name="initiatorSubjectId"/> — субъект, который операцию начал. Если
    /// актуализируются объекты другого субъекта (передали будущей датой — плановый объект
    /// оказался у него), для него это операция «на стороне»: «Создание» = 2.
    /// <returns>true, если у какого-то актуализируемого +плана задан «Контрагент», но парный
    /// −план отдающего не найден (создали только факт получателя — для инфо-сообщения).</returns>
    ActualizationResult ActualizeObjectsEdited(IReadOnlyList<MergePartInput> parts, DateTime registrationDate,
        DateTime operationTime, string? comment, IReadOnlyList<PhaseValueData> phaseValues,
        IReadOnlyList<PhaseValueData> operationValues, int initiatorSubjectId = 0);

    /// <summary>
    /// Прочитать данные объектов (для окна «Соединить»): название, поля справочника,
    /// числа, вложенность/вещественность и признак наличия — по списку ID.
    /// </summary>
    IReadOnlyList<MergeObjectInfo> GetObjectsInfo(IReadOnlyList<int> ids);

    /// <summary>
    /// Названия ВСЕХ объектов, помеченных допсправочником «Валюта» (любой валютой — поле «Валюта»
    /// непусто). Такие объекты принудительно считаются денежными (значок «Тип»). Пусто — если
    /// валют нет или допсправочник «Валюта» ещё не заведён.
    /// </summary>
    IReadOnlyList<string> GetCurrencyObjectNames();

    /// <summary>
    /// По образцу из справочника (ссылка «Объект») найти единственный текущий (невыбывший)
    /// объект субъекта — операциям нужен сам объект, а из «Добавить»/справочника тащат строку
    /// справочника. Фактический предпочтительнее планового; не нашли — null.
    /// Отрицательные (плановое выбытие) образцом не считаются — кроме экранов, которые их
    /// принимают («Удалить», «Изменить», «Актуализировать»): они просят их
    /// <paramref name="allowNegative"/>.
    /// </summary>
    int? FindCurrentObjectByCatalog(int subjectId, int catalogRef, bool allowNegative = false);

    /// <summary>
    /// Последний ВЫБЫВШИЙ объект субъекта по образцу справочника (по времени выбытия). Нужен
    /// смотровым окнам: истории объекта выбывший годится наравне с текущим.
    /// </summary>
    int? FindDepartedObjectByCatalog(int subjectId, int catalogRef, bool allowNegative = false);

    /// <summary>Названия объектов из «Справочника объектов» (для выпадающего списка ручного ввода).</summary>
    IReadOnlyList<string> GetObjectCatalogNames();

    /// <summary>
    /// По какому числовому полю учитывается объект с данным названием: 0 — количество,
    /// 1 — масса, 2 — номинал. null — измеритель СВОБОДЕН (см. ниже).
    ///
    /// КРУГ ОБЪЕКТОВ — ВСЯ СИСТЕМА: в наличии (без даты выбытия), без отрицательных
    /// (плановое выбытие) и без пустых строк (все три показателя нули — измерителя нет).
    /// СУБЪЕКТ, РАЗРЯД И ДАТА НЕ В СЧЁТ: по правилу единства одноимённых объектов измеритель
    /// принадлежит НАЗВАНИЮ, а не держателю, и запись отвергнет объект, чей измеритель не
    /// совпал с живым тёзкой ГДЕ УГОДНО в базе. Форма обязана спрашивать тем же кругом, иначе
    /// она предложит поле, которое запись не примет.
    ///
    /// <paramref name="subjectId"/> оставлен в сигнатуре для вызывающих; на ответ не влияет.
    ///
    /// В круге пусто → название всё же может быть ВАЛЮТОЙ (помечено в допсправочнике
    /// «Валюта»): валюта учитывается только номиналом, и это известно до всяких экземпляров.
    /// </summary>
    int? GetObjectTypeByName(string name, int? subjectId);

    /// <summary>
    /// Свойства НАЗВАНИЙ справочника объектов: измеритель (0 штучный, 1 весовой, 2 денежный),
    /// «Составной» и «Сложный» (0 нет, 1 да). Ключ — ID записи «Справочника объектов». −1 в
    /// измерителе — не определён; названия, под которыми объектов не заводили вовсе, в
    /// словаре отсутствуют.
    ///
    /// Считается ПО ВСЕМ объектам названия, и по выбывшим тоже: свойства принадлежат
    /// названию, а не остатку — «Ящик», израсходованный в сборке, не перестаёт быть штучным
    /// элементарным простым.
    ///
    /// <c>Live</c> — ЕСТЬ ЛИ СЕЙЧАС ЖИВОЙ объект под этим названием, то есть взяты свойства
    /// у живого (true) или у последнего выбывшего (false). Различие не косметическое:
    /// ЗАПИСЬ объекта сторожится только по ЖИВЫМ одноимённым
    /// (<c>GuardSameNameProperties</c>), поэтому отбор в окне «Добавить» обязан считать
    /// свойства выбывшего НЕОПРЕДЕЛЁННЫМИ — иначе название, которое запись пропустит,
    /// исчезло бы из выбора навсегда. Показывать же его надо: пользователю оно говорит правду.
    /// </summary>
    IReadOnlyDictionary<int, (int Measure, int Composite, int Complex, bool Live)> GetCatalogObjectTraits();

    /// <summary>
    /// Свойства названия из ЭТАЛОНА «Справочника объектов»: Фт, Сч, Вщ (0 — не известен).
    /// См. <see cref="ObjectTraits"/>.
    /// </summary>
    ObjectTraitValues GetObjectTraits(int objRef);

    /// <summary>
    /// Свойства названия из эталона по НАЗВАНИЮ — одним обращением к базе (окна запирают поля
    /// свойств по ходу набора названия). null — такого названия в справочнике нет.
    /// </summary>
    ObjectTraitValues? GetObjectTraitsByName(string name);

    /// <summary>
    /// Записать в эталон выбранные пользователем свойства названия — ТОЛЬКО ТЕ, ЧТО ЕЩЁ НЕ ИЗВЕСТНЫ
    /// (решение пользователя, 11.09.2026): известное значение не меняется. Составной — всегда и
    /// сложный.
    /// </summary>
    void SetObjectTraitsIfUnknown(int objRef, ObjectTraitValues traits);

    /// <summary>
    /// Сколько частей найдёт разборка объекта (тем же путём, что сама разборка). Меньше двух —
    /// разбирать нечего: составной создан добавлением (частей нет) или изменением (часть одна).
    /// </summary>
    int CountDisassemblyParts(int objectId);

    /// <summary>
    /// Сбросить свойства названия в 0, если под ним остались ОДНИ ОТМЕНЁННЫЕ объекты: так
    /// «Удалить» в справочнике освобождает название, заведённое по ошибке и отменённое.
    /// true — сброшено; false — есть неотменённые объекты либо объектов нет вовсе.
    /// </summary>
    bool ResetObjectTraitsIfOnlyUndone(int objRef);

    /// <summary>
    /// Найти текущий ФАКТИЧЕСКИЙ (неплановый, невыбывший) объект субъекта по названию из
    /// справочника — для ручного ввода в «Удалить». Нет такого объекта (или названия) → null.
    /// </summary>
    int? FindCurrentObjectByName(int subjectId, string name);

    /// <summary>
    /// ВСЕ текущие ФАКТИЧЕСКИЕ (неплановые, невыбывшие) объекты субъекта с этим названием —
    /// для окна ввода по названиям: вписанного может хватить в одном объекте, а может набраться
    /// лишь из нескольких одноимённых. Пусто — нет ни объекта, ни названия.
    /// </summary>
    IReadOnlyList<int> FindCurrentObjectsByName(int subjectId, string name);

    /// <summary>
    /// Измеритель названия: 0 — количество, 1 — масса, 2 — номинал; null — название базе
    /// неизвестно либо объектов с ним ещё не было. Измеритель принадлежит НАЗВАНИЮ (у объекта
    /// он ровно один), поэтому определяется по любому объекту с этим названием.
    /// </summary>
    int? MeasureOfObjectName(string name);

    /// <summary>
    /// Зарегистрировать ПЛАНОВОЕ ВЫБЫТИЕ ещё не существующего объекта (ручной ввод в «Удалить»
    /// без выбора): завести объект в справочнике (если его там нет) и зарегистрировать приход
    /// ОТРИЦАТЕЛЬНОГО планового объекта на будущую дату — его затем можно актуализировать.
    /// Тип — <paramref name="typeField"/> (0 количество, 1 масса, 2 номинал), величина —
    /// положительная (знак минус проставляется). Свойства пишутся на приходную фазу (другой у
    /// планового выбытия нет) и операцию «Удалить» (14, Плановая).
    /// </summary>
    void RegisterPlannedDeparture(int subjectId, string objectName, int typeField, decimal magnitude,
        DateTime planDate, string? comment,
        IReadOnlyList<PhaseValueData>? phaseValues = null,
        IReadOnlyList<PhaseValueData>? operationValues = null,
        // Свойства НОВОГО названия, выбранные пользователем (решение пользователя, 11.09.2026);
        // «не известен» — по эталону.
        ObjectTraitValues traits = default);

    /// <summary>
    /// ЧАСТИЧНО (или полностью) ОТМЕНИТЬ плановое выбытие — «удалить» часть отрицательного
    /// планового объекта. Старый минус-объект выбывает «сейчас»; если отменяется не всё, вместо
    /// него регистрируется новый минус-объект на ОСТАВШУЮСЯ величину (тот же срок/тип/название).
    /// <paramref name="cancelMagnitude"/> — сколько выбытия отменить (положительное); ≥ полной
    /// величины → отменяется всё (остатка нет). Не отрицательный/не плановый/выбывший — исключение.
    /// </summary>
    void CancelNegativePlan(int negObjectId, decimal cancelMagnitude, string? comment,
        IReadOnlyList<PhaseValueData>? phaseValues = null,
        IReadOnlyList<PhaseValueData>? operationValues = null);

    /// <summary>
    /// «Изменить» ОТРИЦАТЕЛЬНЫЙ плановый объект (плановое выбытие): название и/или срок выбытия.
    /// Старый отрицательный плановый объект выбывает «сейчас», регистрируется новый — с новым
    /// названием (заводится в справочнике, если нет) и новым сроком (<paramref name="newPlanDate"/>),
    /// тип тот же, а величина — <paramref name="newMagnitude"/> (положительная; null — прежняя).
    /// Не отрицательный/не плановый/выбывший — исключение.
    /// </summary>
    void ModifyNegativePlan(int oldObjectId, string newName, DateTime newPlanDate, string? comment,
        decimal? newMagnitude = null,
        IReadOnlyList<PhaseValueData>? phaseValues = null,
        IReadOnlyList<PhaseValueData>? operationValues = null);

    /// <summary>
    /// Соединить объекты (или их части) в один. Для каждого исходного объекта задаётся,
    /// берётся ли он целиком или часть (с указанием количественных характеристик части).
    /// Порядок операций в одной транзакции: (а) каждый объект с указанной частью сначала
    /// разделяется надвое (операция «Разрезать», Номер 3): из одного объекта получаются
    /// «взятая часть» и «остаток»; (б) взятые части (и целые объекты) соединяются в один
    /// (операция «Соединить», Номер 2); (в) при необходимости — авто-соединение.
    /// При <paramref name="mix"/> = true (операция «Сплавить») новому объекту присваивается
    /// «Сложный» = true (иначе — «Сложный», если сложен хотя бы один из источников).
    /// <paramref name="newSum"/> — сумма нового объекта, заданная пользователем; null —
    /// считается по взятым частям.
    /// <paramref name="createdNames"/> — названия, заведённые в справочнике окном операции
    /// непосредственно перед вызовом (см. ObjectCatalogFields.EnsureRecord): для ЦЕНЫ они
    /// всё равно новые, хотя в справочнике уже существуют.
    /// </summary>
    /// Возвращает ID операционного блока (для ссылки из «Архива цен» на записанное окном после операции).
    int MergeObjectParts(IReadOnlyList<MergePartInput> parts, DateTime registrationDate, DateTime operationTime,
        string newName, IReadOnlyDictionary<string, object?> newCatalogValues, string? comment,
        IReadOnlyList<PhaseValueData> expensePhaseValues, IReadOnlyList<PhaseValueData> incomePhaseValues,
        IReadOnlyList<PhaseValueData> operationValues, bool mix = false, decimal? newSum = null,
        int? newQty = null, double? newMass = null, IReadOnlyCollection<string>? createdNames = null,
        double addedWork = 0d);

    /// <summary>
    /// Удалить объекты (или их части) из базы (операция «Удалить», Номер 14). Для каждого
    /// объекта задаётся, удаляется ли он целиком или часть. Порядок в одной транзакции:
    /// (а) объект с указанной частью сначала разделяется надвое («Разрезать», Номер 3):
    /// «удаляемая часть» + «остаток»; (б) целые объекты и удаляемые части выбывают
    /// (расходная фаза, проставляется дата выбытия). Плановые объекты удаляются в общем порядке — остаток
    /// сохраняет планирование. Нового объекта и авто-соединения нет.
    /// </summary>
    int DeleteObjectParts(IReadOnlyList<MergePartInput> parts, DateTime registrationDate, DateTime operationTime,
        string? comment, IReadOnlyList<PhaseValueData> expensePhaseValues,
        IReadOnlyList<PhaseValueData> operationValues);

    /// <summary>
    /// «Обменять» (Номер операции 12): субъект передаёт контрагенту объекты
    /// <paramref name="given"/> и получает от него <paramref name="taken"/>. Любая из
    /// сторон может быть пустой — тогда это односторонняя передача или получение.
    /// Одна расходная и одна приходная фаза, в каждой — несколько объектов.
    /// Части, взятые не целиком, отделяются авто-разрезанием; в конце — авто-соединение
    /// у каждого из субъектов.
    /// </summary>
    /// <summary>
    /// «Исправить» (Номер операции 16): исправление комментария и пользовательских
    /// характеристик операции и её фаз. Старые записи помечаются устаревшими через
    /// поле «Актуальность», новые привязываются к операции исправления.
    /// </summary>
    /// <summary>
    /// Действующие значения операции и её фаз для окна «Исправить» (по цепочке
    /// «Актуальность»).
    /// </summary>
    OperationCorrectionData GetOperationCorrection(int operationId);

    /// <summary>
    /// Данные для детализации операции исправления: ID исправленной операции (для показа её
    /// объектов) и характеристики операции/фаз до и после правки. null — операция не является
    /// исправлением.
    /// </summary>
    CorrectionBreakdownData? GetCorrectionBreakdown(int fixOperationId);

    /// <summary>
    /// ОПЕРАЦИЯ-СОЗДАТЕЛЬ ОБЪЕКТА: та, в чьей ПРИХОДНОЙ фазе (Расход=False) объект состоит
    /// (через таблицу «Группы»). null — не нашлась. Нужна и списку операций (курсор встаёт на
    /// операцию брошенного объекта), и смотровым отчётам («История», «Составные части»,
    /// «Вещественный состав» — кнопка «Показать операцию»), поэтому запрос живёт здесь, а не
    /// в моделях: иначе один и тот же SQL пришлось бы держать в четырёх местах.
    /// </summary>
    int? FindCreatingOperationOf(int objectId);

    /// <summary>
    /// Момент РЕГИСТРАЦИИ операции (у её операционного блока) и момент САМОЙ операции
    /// (наименьшая «Дата создания» её приходных объектов) — две строки, которые в окне
    /// операции стоят над ярлыками. null в любом из полей — прочитать не удалось.
    /// </summary>
    (DateTime? Registered, DateTime? Moment) GetOperationMoments(int operationId);

    /// <summary>
    /// Номер операции, признак «Создание» (0 — сделал пользователь, 1 — Система) и ИНИЦИАТОР
    /// (субъект, который операцию сделал) — для расшифровки номера в заголовке «Детализации».
    /// null — не прочли.
    ///
    /// «НА СТОРОНЕ» В БАЗЕ НЕ ХРАНИТСЯ. Там записан тот, кто операцию сделал; своя это операция
    /// или чужая, зависит от того, чьими глазами смотрим, — потому инициатор и отдаётся
    /// отдельно, а исполнитель считается зовущим (тем же правилом, что в списке операций,
    /// см. ApplyInitiator). У прежних записей «Инициатор» пуст — тогда null.
    /// </summary>
    (int Number, int Creation, int? Initiator)? GetOperationKind(int operationId);

    /// <summary>
    /// ДЕЙСТВУЮЩИЕ ФАЗЫ ОПЕРАЦИЙ одного направления: у каждой фазы перечисленных операций
    /// берётся её действующая версия (по цепочке «Актуальность»). Нужно детализации: исправление
    /// заводит НОВУЮ фазу с новыми значениями, а старая остаётся при своей операции — читая её
    /// напрямую, детализация показывала бы значения до исправления, хотя в списке операций и в
    /// окне «Исправить» стоят уже новые.
    /// </summary>
    IReadOnlyList<int> GetActualPhaseIds(IReadOnlyList<int> operationIds, bool isExpense);

    /// <summary>
    /// История объекта: дерево происхождения (<paramref name="forward"/> = false) либо
    /// дерево следствий (true). Глубина ограничена, циклы не разворачиваются.
    ///
    /// <paramref name="maxDepth"/> — до какого уровня разворачивать. Значение задаётся
    /// пользователем в «Настройка → Параметры системы» (1…50) и передаётся вызывающим;
    /// умолчание 12 оставлено запасным на случай вызова без параметра.
    ///
    /// <paramref name="stopAt"/> — номера операций, на которых ветвь обрывается: объект,
    /// созданный такой операцией, дальше не разворачивается. Нужно вложенности:
    /// разделение, разложение и смешение не образуют состава, поэтому для неё цепочка
    /// на них заканчивается, как на добавлении.
    /// </summary>
    /// <summary>
    /// Уцелевшие потомки объекта — те, что произошли от него по цепочке операций и
    /// до сих пор в наличии (дата выбытия пуста). Если сам объект в наличии, список
    /// состоит из него одного: потомков у него ещё нет.
    ///
    /// Нужно плановым объектам: пользователь указывает плановый объект (возможно, уже
    /// выбывший), а операция идёт над его уцелевшими листьями — иначе актуализировать
    /// или удалять план пришлось бы по цепочке вручную. Соответствие однозначно: дерево
    /// плановых объектов ветвится в одну сторону.
    ///
    /// Порядок — как встретились при обходе (в ширину), без повторов. Пустой список
    /// означает, что от объекта не осталось ничего живого.
    /// </summary>
    IReadOnlyList<int> GetSurvivingDescendants(int objectId);

    /// <summary>
    /// Самая поздняя дата поступления («Дата создания») среди указанных объектов.
    /// Нужна общему правилу времени: операция всегда позже поступления объекта
    /// (см. <c>OperationTimeRule</c>). null — объектов нет либо даты не заданы.
    /// </summary>
    DateTime? GetLatestArrival(IReadOnlyList<int> objectIds);

    ObjectHistoryItem? GetObjectHistory(int objectId, bool forward, int maxDepth = 12,
        IReadOnlyCollection<int>? stopAt = null);

    /// <param name="initiatorSubjectId">
    /// Кто исправляет (текущий субъект). Пишется в «Инициатор» операции исправления — по нему
    /// в списке операций различаются «своя» и «на стороне»: без него контрагент видел чужое
    /// исправление как выполненное им самим.
    /// </param>
    void CorrectOperation(int operationId, string? comment,
        IReadOnlyList<PhaseValueData> operationValues,
        IReadOnlyList<PhaseCorrection> phases,
        string? correctionComment,
        IReadOnlyList<PhaseValueData> correctionOperationValues,
        DateTime? operationTime = null,
        int? initiatorSubjectId = null);

    /// <summary>Можно ли отменить операцию (все созданные объекты в наличии).</summary>
    bool CanUndoOperation(int operationId, out string? reason);

    /// <summary>
    /// Можно ли отменить операцию КАСКАДОМ — вместе с её потомками (операциями, которые
    /// использовали созданные ею объекты). Ничего не пишет в базу — только проверяет границы
    /// применимости. Каскад допустим лишь для «чистой» цепочки; <paramref name="reason"/>
    /// объясняет отказ, <paramref name="chainBlocks"/> — блоки цепочки (цель + потомки).
    /// </summary>
    bool CanCascadeUndo(int operationId, out string? reason, out IReadOnlyList<int> chainBlocks);

    /// <summary>Операция для отмены: авто-операция перенаправляется на пользовательскую
    /// операцию блока (wasAuto=true).</summary>
    int ResolveUndoOperation(int operationId, out bool wasAuto);

    /// <summary>Отменить (откатить) операцию. <paramref name="operationTime"/> — время отмены
    /// (по умолчанию сейчас). <paramref name="cascadeBlocks"/> — блоки цепочки для КАСКАДНОЙ
    /// отмены (цель + потомки); null — отмена только своего блока.</summary>
    /// <param name="initiatorSubjectId">Кто отменяет (текущий субъект) — пишется в «Инициатор»
    /// операции отмены, см. <see cref="CorrectOperation"/>.</param>
    int UndoOperation(int operationId, string? undoComment,
        IReadOnlyList<PhaseValueData> undoOperationValues,
        DateTime? operationTime = null,
        IReadOnlyList<int>? cascadeBlocks = null,
        int? initiatorSubjectId = null);

    void ExchangeObjects(int subjectId, int counterpartyId,
        IReadOnlyList<MergePartInput> given, IReadOnlyList<MergePartInput> taken,
        DateTime registrationDate, DateTime operationTime, string? comment,
        IReadOnlyList<PhaseValueData> expensePhaseValues,
        IReadOnlyList<PhaseValueData> incomePhaseValues,
        IReadOnlyList<PhaseValueData> operationValues, string? mainCurrency = null);

    /// <summary>
    /// Обмен двумя пользовательскими операциями в ОДНОМ блоке — по одной на участника;
    /// блок и связывает их. <paramref name="givingSide"/> описывает операцию передачи
    /// (выбывают объекты субъекта, появляются у контрагента), <paramref name="takingSide"/> —
    /// операцию получения (выбывают объекты контрагента, появляются у субъекта).
    ///
    /// У каждой стороны свои даты, комментарий и свойства: отдать можно одним числом,
    /// а получить другим, в том числе будущим. Дата стороны управляет переходом целиком —
    /// и выбытием у одного, и приходом у другого. Односторонний обмен (пустой список
    /// одной из сторон) даёт одну операцию.
    /// </summary>
    /// <returns>ID записанной операции — по нему собирается пакет для контрагента (0 — операций
    /// не записано).</returns>
    int ExchangeObjects(int subjectId, int counterpartyId,
        IReadOnlyList<MergePartInput> given, IReadOnlyList<MergePartInput> taken,
        ExchangeSideInput givingSide, ExchangeSideInput takingSide, int operationNumber = 12,
        string? mainCurrency = null);

    /// <summary>
    /// ПЛАНОВАЯ Передача/Обмен (будущая дата): создаёт ПАРЫ плановых объектов в одной операции
    /// (<paramref name="operationNumber"/> — 11 передача или 12 обмен, Плановая) и одной транзакции.
    /// На каждый отдаваемый объект (<paramref name="given"/>, принадлежат S) — у отдающего S
    /// ОТРИЦАТЕЛЬНЫЙ плановый объект (обязательство отдать, «Контрагент» = C), у получателя C
    /// ПОЛОЖИТЕЛЬНЫЙ (ожидание получить, «Контрагент» = S). На каждый получаемый объект
    /// (<paramref name="taken"/>, принадлежат C) — симметрично наоборот. Фактические объекты НЕ
    /// трогаются (уменьшатся при актуализации). Оба объекта пары носят одно название (для
    /// совпадения при парной актуализации). Срок = времени операции соответствующей стороны.
    /// Односторонняя передача — <paramref name="taken"/> пуст.
    /// </summary>
    void ExchangePlanned(int subjectId, int counterpartyId,
        IReadOnlyList<MergePartInput> given, IReadOnlyList<MergePartInput> taken,
        ExchangeSideInput giveSide, ExchangeSideInput takeSide, int operationNumber,
        string? mainCurrency = null);

    /// <summary>Завести служебные столбцы индивидуальных настроек контрагентов, если их ещё нет.</summary>
    void EnsureSubjectSettingColumns();

    /// <summary>Индивидуальные настройки контрагента (общие — если своих не задано).</summary>
    SubjectSettingsData GetSubjectSettings(int subjectId);

    /// <summary>Записать индивидуальные настройки контрагента.</summary>
    void SaveSubjectSettings(int subjectId, SubjectSettingsData data);

    /// <summary>Чужие с индивидуальными папками: имя и обе папки (для окна папок и обхода почты).</summary>
    IReadOnlyList<SubjectFolders> GetIndividualFolders();

    /// <summary>
    /// РУЧНОЙ плановый обмен (объектов ещё нет в базе — задаются названиями): создаёт ПАРЫ
    /// плановых объектов в одной операции (Плановая) и транзакции. На каждый отдаваемый
    /// (<paramref name="give"/>) — у S минус (Контрагент=C), у C плюс (Контрагент=S). На каждый
    /// получаемый (<paramref name="take"/>) — симметрично. Названия заводятся в справочнике при
    /// необходимости. Срок объектов пары — момент операции соответствующей стороны (будущее).
    /// </summary>
    void ExchangePlannedByNames(int subjectId, int counterpartyId,
        IReadOnlyList<PlannedExchangeItem> give, IReadOnlyList<PlannedExchangeItem> take,
        ExchangeSideInput giveSide, ExchangeSideInput takeSide, int operationNumber, int creation = 0,
        string? mainCurrency = null);

    /// <summary>
    /// «Одолжить» (Номер 13): передача с возвратом. Две операции одного номера в базах обоих
    /// участников: (1) ПЕРЕДАЧА объектов субъекта контрагенту — фактическая или плановая
    /// (<paramref name="transferPlanned"/>); (2) плановый ВОЗВРАТ контрагента субъекту —
    /// «инициируемое получение» по названиям (<paramref name="returned"/>), всегда позже
    /// передачи; величины возврата могут отличаться от переданных.
    /// </summary>
    /// <returns>ID главной операции (13) — по нему собирается накладная; 0 — операций нет.</returns>
    int LendObjects(int subjectId, int counterpartyId,
        IReadOnlyList<MergePartInput> lent, IReadOnlyList<PlannedExchangeItem> returned,
        ExchangeSideInput transferSide, ExchangeSideInput returnSide,
        bool transferPlanned, string? mainCurrency = null);

    /// <summary>
    /// «ОДОЛЖИТЬ» ПО НАЗВАНИЯМ (решение пользователя): одолжить вещь, которой в учёте ещё нет.
    /// Обе записи плановые и лежат в одном блоке (действие 13): (1) плановая передача
    /// названных объектов контрагенту — у субъекта возникает отрицательный объект со сроком;
    /// (2) плановый возврат контрагента субъекту (служебная 21), всегда позже передачи.
    /// Чужому с синхронизацией окно сначала выписывает документ-предложение (см. DealFlow),
    /// а сюда приходят при исполнении сделки по «Выполнено».
    /// </summary>
    void LendObjectsByNames(int subjectId, int counterpartyId,
        IReadOnlyList<PlannedExchangeItem> lent, ExchangeSideInput transferSide,
        IReadOnlyList<PlannedExchangeItem> returned, ExchangeSideInput returnSide);

    /// <summary>
    /// Данные разделяемого объекта: собственные поля и (для составного) исходные части
    /// операции соединения, которой он был получен. Для элементарного объекта части не
    /// возвращаются (пользователь задаёт их сам). null — объект не найден.
    /// </summary>
    /// <summary>
    /// Вещественный состав сложного объекта — список простых элементарных объектов,
    /// из которых он в конечном счёте состоит. Поиск идёт вниз и останавливается на
    /// первом простом элементарном объекте; одинаковые схлопываются в одну строку.
    /// </summary>
    MaterialComposition GetMaterialComposition(int objectId);

    /// <summary>
    /// ПОСТАВЩИКИ ОБЪЕКТА — от кого он получен: контрагент обязательства, которым объект
    /// образован, и субъекты, от которых он пришёл передачей, обменом, одалживанием, куплей.
    /// Пусто — объект ни от кого не приходил (своего производства).
    /// </summary>
    ObjectSuppliers GetObjectSuppliers(int objectId);

    /// <summary>
    /// Вещественный состав ВЗЯТЫХ ШТУК кучи — тех, что уйдут по методу выбытия (ФИФО/ЛИФО).
    /// Нужен «Разложить»: раскладывают конкретные штуки, а не долю кучи. Целая куча (или не
    /// куча вовсе) считается как обычно.
    /// </summary>
    MaterialComposition GetMaterialCompositionOfUnits(int objectId, int units);

    SplitSource? GetSplitSource(object objectId);

    /// <summary>
    /// Разрезать элементарный объект (Составной=false) на несколько новых частей
    /// (операция «Разрезать», Номер 3): исходный объект выбывает, добавляются части.
    /// Названия частей — из <paramref name="parts"/> (отсутствующие в справочнике заносятся).
    /// При необходимости — авто-соединение с прежними объектами (не между собой).
    /// <paramref name="createdNames"/> — названия, заведённые в справочнике окном операции
    /// непосредственно перед вызовом (см. ObjectCatalogFields.EnsureRecord): для ЦЕНЫ они
    /// всё равно новые, хотя в справочнике уже существуют.
    /// </summary>
    /// <param name="byCount">Деление ПО КОЛИЧЕСТВУ («Разделить»): признаки «Составной»/«Сложный»
    /// переносятся на части — делится куча, а каждая штука остаётся тем же объектом.</param>
    /// <param name="addedWork">
    /// ВЛОЖЕННЫЙ В ЭТОЙ ОПЕРАЦИИ ТРУД (строка «Работа выполнена»): рабочее время, прибавляемое к
    /// тому, что уже вложено. 0 — ничего не прибавлять. Прибавка ложится на то, что операция
    /// ПРОИЗВОДИТ, и расходится по тем же правилам, что и перенесённый труд.
    /// </param>
    void SplitObjectElementary(object sourceId, IReadOnlyList<SplitPartInput> parts,
        DateTime registrationDate, DateTime operationTime, string? comment,
        IReadOnlyList<PhaseValueData> expensePhaseValues, IReadOnlyList<PhaseValueData> incomePhaseValues,
        IReadOnlyList<PhaseValueData> operationValues, IReadOnlyCollection<string>? createdNames = null,
        bool byCount = false, double addedWork = 0d);


    /// <summary>
    /// Разобрать составной объект (операция «Разобрать», Номер 4): изъять его составные
    /// части (с любого уровня вложенности). Внутри — авто-разделение вниз по пути каждой
    /// части, обратная сборка без изъятого и регистрация изъятия; всё одним блоком.
    /// <paramref name="parts"/> — изымаемые части, каждая задана путём в дереве
    /// вложенности (индексы ветвей от корня) плюс изменёнными названием и суммой.
    /// <paramref name="topName"/>/<paramref name="topSum"/> — название и сумма
    /// собранного («исходного») объекта после изъятия; пользователь мог их изменить.
    /// </summary>
    /// <param name="addedWork">
    /// ВЛОЖЕННЫЙ В ЭТОЙ ОПЕРАЦИИ ТРУД (строка «Работа выполнена»): рабочее время, прибавляемое к
    /// тому, что уже вложено. 0 — ничего не прибавлять. Прибавка ложится на то, что операция
    /// ПРОИЗВОДИТ, и расходится по тем же правилам, что и перенесённый труд.
    /// </param>
    void DisassembleObject(int sourceId, IReadOnlyList<DisassemblePartInput> parts,
        string topName, decimal topSum,
        DateTime registrationDate, DateTime operationTime, string? comment,
        IReadOnlyList<PhaseValueData> expensePhaseValues,
        IReadOnlyList<PhaseValueData> incomePhaseValues,
        IReadOnlyList<PhaseValueData> operationValues, double addedWork = 0d);

    /// <summary>
    /// Данные раскладываемого объекта (сложного элементарного): собственные поля и начальные
    /// объекты операции плавки (Номер 5), которой он был получен. <see cref="SplitSource.CanUndoMerge"/> —
    /// найдена ли операция плавки. null — объект не найден.
    /// </summary>
    SplitSource? GetDecomposeSource(object objectId);

    /// <summary>
    /// «Разложить» (6): сложный объект раскладывается на вещества — простые элементарные
    /// объекты своего состава. Берётся объект целиком или его часть
    /// (<paramref name="taken"/>); выбранные вещества становятся отдельными объектами по
    /// одной штуке, невыбранные собираются обратно в такой же объект.
    ///
    /// <paramref name="substances"/> — состав с пометкой, что выбрано; извлекается только
    /// выбранное. <paramref name="restName"/> — название объекта после извлечения (при
    /// взятии части прежнее имя запрещено, иначе авто-соединение слило бы его с
    /// нетронутым остатком).
    /// </summary>
    /// <param name="addedWork">
    /// ВЛОЖЕННЫЙ В ЭТОЙ ОПЕРАЦИИ ТРУД (строка «Работа выполнена»): рабочее время, прибавляемое к
    /// тому, что уже вложено. 0 — ничего не прибавлять. Прибавка ложится на то, что операция
    /// ПРОИЗВОДИТ, и расходится по тем же правилам, что и перенесённый труд.
    /// </param>
    void DecomposeObject(object sourceId, IReadOnlyList<DecomposePartInput> substances,
        MergePartInput? taken, string? restName, DateTime registrationDate, DateTime operationTime,
        string? comment,
        IReadOnlyList<PhaseValueData> expensePhaseValues,
        IReadOnlyList<PhaseValueData> incomePhaseValues, IReadOnlyList<PhaseValueData> operationValues,
        double? restMass = null, double addedWork = 0d);

    /// <summary>
    /// Изменить числовые поля выбранных объектов (операция «Изменить», Номер 6): каждый
    /// исходный объект выбывает, вместо него добавляется такой же с новыми Количество/Масса/
    /// Сумма (справочная ссылка, Составной, Сложный сохраняются). Характеристики фаз (расход/
    /// приход) и операции сохраняются. При необходимости — авто-соединение (не между собой).
    /// <paramref name="createdNames"/> — названия, заведённые в справочнике окном операции
    /// непосредственно перед вызовом (см. ObjectCatalogFields.EnsureRecord): для ЦЕНЫ они
    /// всё равно новые, хотя в справочнике уже существуют.
    ///
    /// ВЛОЖЕННЫЙ В ЭТОЙ ОПЕРАЦИИ ТРУД (<paramref name="addedWork"/>, строка «Работа выполнена»):
    /// рабочее время, потраченное на само изменение. Делится ПОРОВНУ между изменяемыми
    /// объектами, независимо от их числовых характеристик (решение пользователя), и
    /// прибавляется к тому времени, которое объект получает и без него, — заданному в окне
    /// или перенесённому. Поля действуют СООБЩА: заполнены оба — исполняются оба.
    /// </summary>
    /// Возвращает ID операционного блока (для ссылки из «Архива цен» на записанное окном после операции).
    int ModifyObjects(IReadOnlyList<ModifyObjectInput> items, DateTime registrationDate, DateTime operationTime,
        string? comment, IReadOnlyList<PhaseValueData> expensePhaseValues,
        IReadOnlyList<PhaseValueData> incomePhaseValues, IReadOnlyList<PhaseValueData> operationValues,
        IReadOnlyCollection<string>? createdNames = null, double addedWork = 0d);

    /// <summary>
    /// «Расплавить» (Номер 7): составной объект (1 шт.) превращается в один сложный
    /// элементарный (Составной=нет, Сложный=да) той же массы и количества; сумму можно
    /// поправить (<paramref name="resultSum"/> — null оставляет исходную). Внутренняя
    /// вложенность теряется. В конце — авто-соединение с одноимёнными.
    /// <paramref name="createdNames"/> — названия, заведённые в справочнике окном операции
    /// непосредственно перед вызовом (см. ObjectCatalogFields.EnsureRecord): для ЦЕНЫ они
    /// всё равно новые, хотя в справочнике уже существуют.
    /// </summary>
    /// <param name="resultMass">Масса результата, заданная пользователем. Пусто — масса исходного.
    /// Нужна, когда у составного объекта массы нет: расплавленный объект весовой, и без массы он
    /// остался бы вовсе без числового значения.</param>
    /// <param name="addedWork">
    /// ВЛОЖЕННЫЙ В ЭТОЙ ОПЕРАЦИИ ТРУД (строка «Работа выполнена»): рабочее время, прибавляемое к
    /// тому, что уже вложено. 0 — ничего не прибавлять. Прибавка ложится на то, что операция
    /// ПРОИЗВОДИТ, и расходится по тем же правилам, что и перенесённый труд.
    /// </param>
    void RemeltObject(int sourceId, string resultName, decimal? resultSum,
        DateTime registrationDate, DateTime operationTime, string? comment,
        IReadOnlyList<PhaseValueData> expensePhaseValues,
        IReadOnlyList<PhaseValueData> incomePhaseValues,
        IReadOnlyList<PhaseValueData> operationValues, IReadOnlyCollection<string>? createdNames = null,
        double? resultMass = null, double addedWork = 0d, int? resultQty = null);

    /// <summary>
    /// «Сплавить» для одного объекта количеством больше 1 (Номер 6): единицы сплавляются
    /// в один элементарный объект. «Сложный» сохраняется, «Составной» = нет, сумма — как у
    /// исходного (её можно поправить). Название обязано отличаться.
    ///
    /// РЕЗУЛЬТАТ ВСЕГДА ВЕСОВОЙ: количество 0, числом служит масса — сплав есть вещество, и у
    /// сложного исходного, и у простого. «Сложный»/«простой» при этом НЕ МЕНЯЕТСЯ: плавление
    /// меняет измеритель, а не природу вещи.
    /// <paramref name="createdNames"/> — названия, заведённые в справочнике окном операции
    /// непосредственно перед вызовом (см. ObjectCatalogFields.EnsureRecord): для ЦЕНЫ они
    /// всё равно новые, хотя в справочнике уже существуют.
    /// </summary>
    /// <param name="resultMass">
    /// МАССА РЕЗУЛЬТАТА, заданная пользователем (null — взять массу исходного). Операция
    /// требует количества больше 1, то есть исходный объект ШТУЧНЫЙ, а у штучного массы не
    /// бывает: без этой массы результат вышел бы вообще без числового значения. Поэтому окно
    /// её спрашивает, а здесь она требуется.
    /// </param>
    /// <param name="addedWork">
    /// ВЛОЖЕННЫЙ В ЭТОЙ ОПЕРАЦИИ ТРУД (строка «Работа выполнена»): рабочее время, прибавляемое к
    /// тому, что уже вложено. 0 — ничего не прибавлять. Прибавка ложится на то, что операция
    /// ПРОИЗВОДИТ, и расходится по тем же правилам, что и перенесённый труд.
    /// </param>
    void MeltUnits(int sourceId, string resultName, decimal? resultSum,
        DateTime registrationDate, DateTime operationTime, string? comment,
        IReadOnlyList<PhaseValueData> expensePhaseValues,
        IReadOnlyList<PhaseValueData> incomePhaseValues,
        IReadOnlyList<PhaseValueData> operationValues, IReadOnlyCollection<string>? createdNames = null,
        double addedWork = 0d, double? resultMass = null, int? resultQty = null);

}

/// <summary>
/// Один объект операции «Рабочее время»: что правим и СКОЛЬКО СТАНЕТ. Передаётся именно
/// ИТОГ, а не поправка: складывает окно, оно же и показывает результат пользователю на
/// ярлыке «Станет» — а операция записывает ровно то, что человек видел перед нажатием.
/// </summary>
public sealed record WorkTimeInput(int SourceId, double WorkTime);

/// <summary>Данные одного добавляемого объекта (для пакетного добавления одной операцией).</summary>
public sealed record ObjectAddData(
    object ObjectRefId,
    System.DateTime EditDate,
    object? Quantity,
    object? Mass,
    object? Sum,
    // РАБОЧЕЕ ВРЕМЯ — труд, вложенный в объект при его создании. Не измеритель: стои́т
    // рядом с количеством/массой/номиналом, а не вместо них (см. WorkTimeRule). Значение
    // по умолчанию — «не задано», то есть нуль.
    object? WorkTime = null,
    // СВОЙСТВА НАЗВАНИЯ, ВЫБРАННЫЕ ПОЛЬЗОВАТЕЛЕМ (решение пользователя, 11.09.2026). «Не известен» —
    // по эталону, а у нового названия Сч/Вщ — элементарный/простой, Фт — по числам.
    ObjectTraitValues Traits = default);

/// <summary>Поле фазы из таблицы «Поля фазы»: ID и название.</summary>
/// <summary>
/// Связь «поле → дополнительный справочник».
/// <c>OwnerTable</c> — таблица, которой принадлежит поле (справочник или другой
/// дополнительный справочник), <c>Field</c> — название поля, <c>TableName</c> — имя
/// созданной таблицы (техническое).
/// </summary>
public sealed record ExtraReference(int Id, string OwnerTable, string Field, string TableName)
{
    /// <summary>
    /// Как справочник называется ДЛЯ ПОЛЬЗОВАТЕЛЯ. В базе имя техническое («Доп справочник
    /// 7») — оно не должно меняться вслед за переименованием поля, — а в окнах и меню
    /// показывается поле, которое расширено.
    /// </summary>
    public string Title => $"Дополнительный справочник: {Field}";
}

/// <summary>
/// ЭТАЛОН СТОИМОСТИ: денежный объект справочника и его валюта. Цена эталона — коэффициент
/// пересчёта отчёта; валюта эталона — признак «по номиналу» для ВСЕХ объектов той же валюты
/// (доллар остаётся долларом, каким объектом его ни назови).
/// </summary>
public sealed record PriceStandard(string Name, string Currency);

public sealed record PhaseFieldInfo(int Id, string Name);

/// <summary>Значение поля фазы для операции: ID поля (из «Поля фазы») и введённое значение.</summary>
public sealed record PhaseValueData(int FieldId, string Value);

/// <summary>
/// Одна фаза исправляемой операции и её новые значения характеристик.
/// <c>PhaseId</c> — ID исходной (возможно, уже устаревшей) фазы: репозиторий сам
/// найдёт действующую версию по цепочке «Актуальность».
/// </summary>
public sealed record PhaseCorrection(int PhaseId, IReadOnlyList<PhaseValueData> Values);

/// <summary>Действующие значения фазы для окна «Исправить».</summary>
public sealed record PhaseCorrectionInfo(int PhaseId, bool IsExpense, IReadOnlyDictionary<int, string> Values);

/// <summary>Действующие значения операции и её фаз для окна «Исправить».</summary>
/// <summary>
/// Узел истории объекта: сам объект и то, из чего он получен (либо во что превратился —
/// смотря в какую сторону строилось дерево).
/// </summary>
public sealed record ObjectHistoryItem(
    int ObjectId,
    string Name,
    DateTime EditDate,
    int OperationNumber,
    bool Composite,
    bool Complex,
    bool Planned,
    string Subject,
    bool IsChange,
    int? Quantity,
    double? Mass,
    decimal? Sum,
    bool IsAuto,
    int Creation,
    IReadOnlyList<ObjectHistoryItem> Children,
    // ОБЯЗАТЕЛЬСТВО — плановый объект с контрагентом. Нужен деревьям: по нему рисуется свой
    // значок и по нему же перетаскивание на пункт меню знает, возьмёт ли операция объект.
    bool Obligation = false,
    // ДАТА ВЫБЫТИЯ (пусто — объект жив). Без неё по дереву нельзя было отличить живое от
    // несуществующего, и на пункт операции летели объекты, которых давно нет.
    DateTime? Departed = null,
    // ВЕТВЬ ОБРЕЗАНА ГЛУБИНОЙ — не то же, что «предков больше нет».
    bool Truncated = false,
    // РАБОЧЕЕ ВРЕМЯ объекта — деревья и таблицы показывают его столбцом «Рв», когда показ
    // включён в «Параметрах системы».
    double? WorkTime = null,
    // РЕЗЕРВ (решение пользователя, 12.09.2026): отложен ли объект под основание. Деревья и
    // таблицы показывают его столбцом «Рз» — там же, где «Пл» (см. ObjectReserve).
    bool Reserved = false,
    // СОСТАВ УЗЛА НЕ УСТАНОВИТЬ (решение пользователя, 18.09.2026) — только в обходе вложенности.
    // Отчёт «Составные части» показывает под таким узлом одну строку вопросов.
    bool PartsUnknown = false,
    // САМА СТРОКА ВОПРОСОВ — не объект. Её добавляет окно отчёта; репозиторий таких узлов не отдаёт
    // (иначе «Разобрать» приняла бы вопрос за часть).
    bool IsUnknownRow = false);

/// <summary>Характеристики одной фазы на срезе «до» или «после» исправления.</summary>
public sealed record CorrectionPhaseSnapshot(bool IsExpense, IReadOnlyDictionary<int, string> Values);

/// <summary>Характеристики операции и её фаз до и после исправления. <see cref="CorrectedOperationId"/> —
/// исправленная операция (её объекты показываются в детализации; исправление их не меняет).</summary>
public sealed record CorrectionBreakdownData(
    int CorrectedOperationId,
    string OldComment,
    IReadOnlyDictionary<int, string> OldOperationValues,
    IReadOnlyList<CorrectionPhaseSnapshot> OldPhases,
    string NewComment,
    IReadOnlyDictionary<int, string> NewOperationValues,
    IReadOnlyList<CorrectionPhaseSnapshot> NewPhases);

public sealed record OperationCorrectionData(
    int OperationId,
    string Comment,
    IReadOnlyDictionary<int, string> OperationValues,
    IReadOnlyList<PhaseCorrectionInfo> Phases,
    DateTime RegistrationDate,
    DateTime OperationTime);

/// <summary>
/// Спецификация объекта для РУЧНОГО планового обмена (по названию, объекта в базе ещё нет):
/// название, тип (0 количество, 1 масса, 2 номинал) и положительная величина.
/// </summary>
/// <param name="Traits">
/// СВОЙСТВА НАЗВАНИЯ (Фт, Сч, Вщ), выбранные в окне получения без синхронизации для НОВОГО
/// названия — как в «Добавить» (решение пользователя, 18.09.2026). Пусто — по эталону/образцу.
/// </param>
public sealed record PlannedExchangeItem(string Name, int TypeField, decimal Magnitude,
    ObjectTraitValues Traits = default);

/// <summary>Контрагент и его индивидуальные папки корреспонденции (пусто — общая).</summary>
public sealed record SubjectFolders(int Id, string Name, string Incoming, string Outgoing);

/// <summary>
/// Одна сторона обмена: её пользовательская операция со своими датами, комментарием и
/// свойствами. Обмен пишет две такие операции в одном блоке (или одну — односторонний).
/// </summary>
public sealed record ExchangeSideInput(
    DateTime RegistrationDate,
    DateTime OperationTime,
    string? Comment,
    IReadOnlyList<PhaseValueData> ExpensePhaseValues,
    IReadOnlyList<PhaseValueData> IncomePhaseValues,
    IReadOnlyList<PhaseValueData> OperationValues);

/// <summary>
/// Один исходный объект для соединения с указанием, берётся ли он целиком или частью.
/// Если <see cref="WholeObject"/> = true — объект участвует целиком. Иначе берётся часть
/// с количественными характеристиками <see cref="TakenQty"/>/<see cref="TakenMass"/>/
/// <see cref="TakenSum"/> (null — если у объекта нет такой характеристики); остаток
/// (исходное минус взятое) остаётся у пользователя.
/// </summary>
public sealed record MergePartInput(
    int SourceId,
    bool WholeObject,
    int? TakenQty,
    double? TakenMass,
    decimal? TakenSum,
    string? NewName = null);

/// <summary>Данные объекта для окна «Соединить» (просмотр).</summary>
public sealed record MergeObjectInfo(
    int Id,
    string Name,
    IReadOnlyDictionary<string, string> CatalogFields,
    int? Quantity,
    double? Mass,
    decimal? Sum,
    bool Composite,
    bool Complex,
    bool Available,
    bool Planned = false,
    DateTime? ArrivalDate = null,
    int SubjectId = 0,
    // Контрагент объекта (0 — нет). Плановый объект С контрагентом — ОБЯЗАТЕЛЬСТВО: его
    // нельзя собирать, резать, делить, сплавлять, расплавлять, раскладывать и разбирать.
    int CounterpartyId = 0,
    // РАБОЧЕЕ ВРЕМЯ объекта — труд, в него вложенный (см. WorkTimeRule). Окна показывают
    // его на стороне «Было»; правит его «Изменить» и своя операция.
    double? WorkTime = null,
    // РЕЗЕРВ (решение пользователя, 12.09.2026): ключ ВТОРОЙ ПОЛОВИНЫ связи «резерв ↔ основание»
    // (см. ObjectReserve). 0 — «Свободно». Пользователю показывается только значок, а не ключ.
    int ReserveKey = 0)
{
    /// <summary>ОБЯЗАТЕЛЬСТВО — плановый объект с контрагентом (обещанное кому-то).</summary>
    public bool Obligation => Planned && CounterpartyId != 0;

    /// <summary>ЗАРЕЗЕРВИРОВАН — есть ссылка на вторую половину связи (резерв либо основание).</summary>
    public bool Reserved => ReserveKey != ObjectReserve.Free;
}

/// <summary>
/// Изымаемая при разборке часть. <see cref="Path"/> — путь в дереве вложенности
/// (индексы ветвей от корня, 0 — первая часть уровня); <see cref="Name"/> и
/// <see cref="Sum"/> — изменённые пользователем название и сумма изъятого объекта.
/// </summary>
/// <param name="Qty">
/// СКОЛЬКО ШТУК ИЗЪЯТЬ У МНОЖЕСТВЕННОЙ ЧАСТИ (решение пользователя, 20.09.2026, тест 70):
/// null либо всё количество части — вынимается вся часть; меньше — вынимается доля, а
/// остальные штуки остаются в составном объекте (масса и номинал уходят в той же доле).
/// </param>
public sealed record DisassemblePartInput(IReadOnlyList<int> Path, string Name, decimal Sum, int? Qty = null);

/// <summary>
/// Часть вещественного состава: простой элементарный объект, из которого в конечном
/// счёте состоит сложный. <c>ObjectRef</c> — запись справочника, по ней одинаковые
/// части схлопываются в одну строку.
/// </summary>
/// <param name="Unknown">
/// СТРОКА-ВОПРОС (решение пользователя, 17.09.2026): не вещество, а признание, что состав
/// известен не полностью. Показывается вопросительными знаками во всех столбцах.
/// </param>
public sealed record MaterialPart(int ObjectRef, string Name, int Quantity, double? Mass,
    bool Composite = false, bool Complex = false, bool Planned = false, int? SourceId = null,
    bool Unknown = false)
{
    /// <summary>
    /// Тип объекта для значка столбца «Тип»: 0 — штучный (есть количество),
    /// 1 — весовой (есть масса), 2 — денежный (есть номинал). У вещественной части
    /// номинала нет, поэтому она бывает только штучной либо весовой.
    /// </summary>
    public int ObjectType => Quantity > 0 ? 0 : (Mass is > 0 ? 1 : 0);

    /// <summary>Количество для показа: у штучного — число, у весового/денежного — пусто.</summary>
    public string QuantityText => Unknown ? "?" : Quantity > 0 ? Quantity.ToString() : string.Empty;

    /// <summary>
    /// Масса для показа: у весового — число (четыре знака), у штучного (масса ноль) — пусто,
    /// а НЕИЗВЕСТНАЯ масса — вопрос. Три состояния, а не два: ноль есть законная масса
    /// штучного объекта, а вопрос означает «долю установить не удалось».
    /// </summary>
    public string MassText => Unknown ? "?" : Mass is not double m
        ? "?"
        : m == 0d ? string.Empty : m.ToString("0.####", System.Globalization.CultureInfo.CurrentCulture);
}

/// <summary>
/// Узел дерева вещественного состава. Лист (простой элементарный объект) — вещественная
/// часть; у остальных узлов есть потомки. Один и тот же объект может встретиться в
/// нескольких ветвях — это законно, в списке такие вхождения складываются.
/// </summary>
public sealed record MaterialNode(
    int ObjectId,
    string Name,
    bool Composite,
    bool Complex,
    bool Planned,
    double? Mass,
    int Quantity,
    /// <summary>Время появления объекта («Дата создания») — для столбца «Поступил».</summary>
    DateTime Created,
    /// <summary>Номер операции, которой объект появился — для столбцов «№» и «Тип».</summary>
    int OperationNumber,
    /// <summary>Создание/расход у той операции — по нему рисуется значок «Тип».</summary>
    int Creation,
    /// <summary>Владелец объекта — для столбца «Субъект» (при обмене меняется).</summary>
    string Subject,
    IReadOnlyList<MaterialNode> Children,
    /// <summary>ОБЯЗАТЕЛЬСТВО — плановый объект с контрагентом: значок у него свой.</summary>
    bool Obligation = false);


/// <summary>
/// Вещественный состав: найденные части и признак, можно ли доверять количествам.
///
/// Количество теряется при разделении: разрезав объект, мы не знаем, какая доля каждой
/// вещественной части в какую часть попала. Поэтому <c>QuantityKnown</c> = false, если
/// на пути обхода встретилось разрезание, разборка или разложение, — тогда показывается
/// только перечень объектов, без чисел.
/// </summary>
/// <param name="Complete">
/// СОСТАВ ИЗВЕСТЕН ПОЛНОСТЬЮ (решение пользователя, 17.09.2026). false — обход упёрся в
/// ветвь, из которой вещества не выводятся: сложный объект просто добавлен (веществ никто не
/// называл), связь оборвана отменой либо кончилась глубина обхода. Окно показывает такой состав
/// строкой из вопросительных знаков: «чего-то ещё мы не знаем» — не то же, что «больше ничего нет».
/// </param>
public sealed record MaterialComposition(MaterialNode? Tree, IReadOnlyList<MaterialPart> Parts,
    bool QuantityKnown, bool Complete = true);

/// <summary>
/// ПОСТАВЩИК ОБЪЕКТА: субъект, от которого объект пришёл, и то, сколько объекта на него
/// приходится. <c>ByObligation</c> — пришёл по обещанию (актуализация обязательства); иначе
/// получен прямой сделкой (передача, обмен, одалживание, купля).
/// </summary>
public sealed record SupplierRow(string Name, double? Quantity, double? Mass, bool ByObligation)
{
    /// <summary>
    /// Количество для показа: у весового объекта его нет. ДРОБНОЕ (решение пользователя,
    /// 17.09.2026): доля поставленного после разрезания целой не бывает — 4 шт. × ⅓. Долю не
    /// установить — ВОПРОС, как и у массы: ноль читался бы как «от поставщика ничего».
    /// </summary>
    public string QuantityText => Quantity is not double q ? "?"
        : Math.Abs(q) > 1e-9 ? q.ToString("0.####") : string.Empty;

    /// <summary>Основание — чем объект пришёл (столбец отчёта).</summary>
    public string Reason => ByObligation ? "Обязательство" : "Сделка";
}

/// <summary>
/// Поставщики объекта и признак, можно ли доверять количествам (то же правило, что у
/// вещественного состава: на разделении количество теряется).
/// </summary>
public sealed record ObjectSuppliers(IReadOnlyList<SupplierRow> Suppliers, bool QuantityKnown);

/// <summary>
/// Вещество при разложении: что извлекается, а что собирается обратно.
/// <c>Chosen</c> — выбрано пользователем; масса берётся из вещественного состава, сумму
/// пользователь правит сам.
/// <c>SourceId</c> — ID объекта-листа вещественного состава, из которого это вещество
/// происходит ОДНОЗНАЧНО (единственный источник). Пусто, если вещество схлопнуто из
/// нескольких одинаковых листов (происхождение неоднозначно) — тогда «Наследует» не пишется.
/// </summary>
public sealed record DecomposePartInput(int ObjectRef, string Name, double? Mass, decimal? Sum, bool Chosen, int Quantity = 0, int? SourceId = null);

/// <summary>
/// Характеристика для отчёта: категория (Субъект/Объект/Фаза/Операция), имя поля и, если задан,
/// допкритерий фильтрации уровня иерархии — набор значений поля («[Поле] = знач1, знач2»). Пусто/null —
/// фильтра нет. Фильтр отбирает движения по значению этого поля до подсчёта остатков/оборотов.
/// </summary>
public sealed record CharacteristicKey(string Category, string Name,
    IReadOnlyList<string>? FilterValues = null, string? LinkedExpenseName = null,
    /// <summary>
    /// СВОЙСТВА, ПРИКЛЕЕННЫЕ К ЭТОМУ УРОВНЮ: показываются СТОЛБЦАМИ рядом с ним (в заголовке —
    /// дополнительными строками шапки), а не ступенями иерархии.
    ///
    /// ЗАЧЕМ. В допсправочниках родительскому значению отвечает РОВНО ОДНО сыновье: у названия
    /// объекта — одна цена. Поставленное отдельным уровнем, такое свойство даёт под каждой
    /// строкой ещё одну, с единственным потомком, — иерархия растёт, а сведений не прибавляется.
    /// Приклеенное, оно встаёт рядом: «Название | Цена», одной строкой.
    ///
    /// ПРИКЛЕЕНО — ЗНАЧИТ ТОЛЬКО ПОКАЗАНО РЯДОМ, А НЕ ВЫЧЕРКНУТО ИЗ ГРУППИРОВКИ. Отчёт
    /// по-прежнему группирует по КАЖДОМУ приклеенному свойству: строк выходит столько, сколько
    /// СОЧЕТАНИЙ значений, и родительское значение повторяется в каждой. У зависимого свойства
    /// («один к одному») сочетание одно, и строка выходит одна — ради этого склейка и заводилась;
    /// но склеить можно любые соседние свойства, и у независимого значений бывает много —
    /// показать из них одно значило бы потерять остальные.
    /// </summary>
    IReadOnlyList<CharacteristicKey>? Attached = null,
    /// <summary>
    /// КАТЕГОРИЯ РАСХОДНОЙ ПОЛОВИНЫ СВЯЗКИ («Фаза (расход)» либо «Получатель»). null — пара
    /// по приходной категории (см. ExpenseSideOf): так читаются отчёты, сохранённые до 09.09.2026.
    /// </summary>
    string? LinkedExpenseCategory = null)
{
    /// <summary>Категория расходной половины связки — заданная либо парная приходной.</summary>
    public string LinkedCategory
        => LinkedExpenseCategory ?? ExpenseSideOf(Category) ?? PhaseExpenseCategory;

    /// <summary>
    /// ПОДСТАНОВКА «ТЕКУЩИЙ СУБЪЕКТ» — значение допкритерия «Субъект: Имя = [Текущий субъект]».
    ///
    /// Отчёт хранится один на всех, а смотрит его каждый за себя: подстановка заменяется именем
    /// ТОГО, КТО ОТЧЁТ ОТКРЫЛ, в тот миг, когда отчёт строится. Прежде в критерий писали само имя,
    /// и сохранённый отчёт оставался отчётом того, кто его настроил, — а правка настроек у разных
    /// пользователей расходилась. Заводить субъекта с таким именем запрещено (см. справочник
    /// субъектов), поэтому спутать подстановку с настоящим именем нельзя.
    /// </summary>
    public const string CurrentSubjectToken = "[Текущий субъект]";

    /// <summary>Категория «Контрагент»: те же поля, что у «Субъект», но резолвятся на
    /// КОНТРАГЕНТА объекта (поле «Контрагент» объекта). Имена полей совпадают с «Субъект».</summary>
    public const string CounterpartyCategory = "Контрагент";

    /// <summary>Категории свойств фаз (по приходу и по расходу).</summary>
    public const string PhaseIncomeCategory = "Фаза (приход)";
    public const string PhaseExpenseCategory = "Фаза (расход)";

    /// <summary>
    /// СТОРОНЫ СДЕЛКИ (решение пользователя, 08.09.2026): те же поля субъекта, что у «Субъект»,
    /// но резолвятся на отправителя приходной фазы либо получателя расходной — по ключу субъекта
    /// в служебном поле фазы (см. DealParty). Вкладки отчёта «Отправители (приход)» и
    /// «Получатели (расход)».
    /// </summary>
    public const string SenderCategory = "Отправитель";
    public const string ReceiverCategory = "Получатель";

    /// <summary>Категория, чьи поля — поля субъекта, но чужого: контрагент, отправитель, получатель.</summary>
    public static bool IsPartyCategory(string? category)
        => category is CounterpartyCategory or SenderCategory or ReceiverCategory;

    /// <summary>
    /// СВОЙСТВО СВЯЗАННОГО СПРАВОЧНИКА У СТОРОНЫ СДЕЛКИ (решение пользователя, 17.09.2026):
    /// категория-путь «Отправитель: Город: Страна» — то же, что «Субъект: Город: Страна», но
    /// разбирается от отправителя (получателя, контрагента), а не от владельца объекта. Возвращает
    /// сторону («Отправитель»), у прочих категорий — null.
    /// </summary>
    public static string? PartyOfPath(string? category)
    {
        foreach (var party in new[] { CounterpartyCategory, SenderCategory, ReceiverCategory })
        {
            if (category is not null && category.StartsWith(party + ": ", System.StringComparison.Ordinal))
            {
                return party;
            }
        }

        return null;
    }

    /// <summary>Путь того же свойства от субъекта: «Отправитель: Город: Страна» → «Субъект: Город: Страна».</summary>
    public static string SubjectPathOf(string category)
        => PartyOfPath(category) is { } party ? "Субъект" + category[party.Length..] : category;

    /// <summary>
    /// СВЯЗКА СТОРОН — любое свойство ПО ПРИХОДУ («Фаза (приход)», «Отправитель») с любым
    /// свойством ПО РАСХОДУ («Фаза (расход)», «Получатель») одним уровнем отчёта (решение
    /// пользователя, 09.09.2026: отправитель — заурядное свойство по приходу, получатель — по
    /// расходу; лишь бы приход с расходом, обязательных пар нет). Связанный уровень хранится
    /// под приходной категорией: имя расходного поля — в LinkedExpenseName, его категория — в
    /// LinkedExpenseCategory. ExpenseSideOf — категория-тёзка на другой стороне, умолчание для
    /// отчётов, сохранённых без категории.
    /// </summary>
    public static string? ExpenseSideOf(string? incomeCategory) => incomeCategory switch
    {
        PhaseIncomeCategory => PhaseExpenseCategory,
        SenderCategory => ReceiverCategory,
        _ => null
    };

    public static string? IncomeSideOf(string? expenseCategory) => expenseCategory switch
    {
        PhaseExpenseCategory => PhaseIncomeCategory,
        ReceiverCategory => SenderCategory,
        _ => null
    };

    public static bool IsIncomeSide(string? category) => ExpenseSideOf(category) is not null;

    public static bool IsExpenseSide(string? category) => IncomeSideOf(category) is not null;

    /// <summary>
    /// Заголовок связанного уровня: фазы — «Фаза (связка)», отправитель с получателем —
    /// «Стороны (связка)», разнородная пара — null (показывается с категориями обеих половин).
    /// </summary>
    public static string? LinkTitle(string? incomeCategory, string? expenseCategory)
        => incomeCategory == PhaseIncomeCategory && expenseCategory == PhaseExpenseCategory ? "Фаза (связка)"
            : incomeCategory == SenderCategory && expenseCategory == ReceiverCategory ? "Стороны (связка)"
            : null;

    /// <summary>
    /// КАТЕГОРИЯ «ПЕРИОД» — свойство не объекта, а САМОГО ДВИЖЕНИЯ: в какой год (квартал,
    /// месяц, неделю, день) оно случилось. Ни в каком справочнике его нет и быть не может —
    /// оно вычисляется из даты движения, поэтому и ветви этой категории заданы намертво.
    ///
    /// Уровень «Период» имеет смысл ТОЛЬКО ПО ОБОРОТАМ: оборот — это сумма движений за
    /// промежуток, его и делят на подпромежутки. Остаток же — величина на момент, и делить
    /// его по месяцам нельзя: в строке «Январь» остатка не существует (там стоит «×», как и
    /// у свойств фаз).
    /// </summary>
    public const string PeriodCategory = "Период";

    /// <summary>
    /// Ветви «Периодов», от крупной к мелкой (каждая следующая вложена в предыдущую). Порядок
    /// значим: он же задаёт дерево на экране.
    /// </summary>
    public static readonly System.Collections.Generic.IReadOnlyList<string> PeriodNames =
        new[] { "Год", "Квартал", "Месяц", "Неделя", "День", "Час" };

    /// <summary>
    /// ПОДПИСЬ ПРОМЕЖУТКА, в который попадает момент движения. Она же — значение уровня, по
    /// которому отчёт группирует строки.
    ///
    /// ГОД ВСЕГДА ВПЕРЕДИ, И ЭТО НЕ УКРАШЕНИЕ. Строки отчёта упорядочиваются сравнением
    /// значений КАК СТРОК, поэтому подпись обязана возрастать вместе со временем: «Январь
    /// 2026» и «Февраль 2026» встали бы по алфавиту (апрель раньше января), а «2026-01» и
    /// «2026-02» — по календарю. Числа дополняются нулями по той же причине: «10» иначе
    /// оказалось бы раньше «2».
    ///
    /// НАЗВАНИЯ МЕСЯЦА В ПОДПИСИ НЕТ намеренно: рядом с номером оно было бы вторым именем
    /// того же самого («2026-08 август»), а порядок всё равно держит номер. Там, где слово
    /// незаменимо (неделя), оно и осталось: номер недели без даты понедельника ни о чём не
    /// говорит.
    ///
    /// Неделя считается по ISO 8601 (понедельник — первый день, неделя принадлежит тому году,
    /// на который приходится её четверг): у недель на стыке лет иного разумного правила нет,
    /// а .NET умеет его сам. В подписи стои́т дата понедельника — по номеру недели её не
    /// восстановишь в уме.
    ///
    /// Неизвестное имя ветви — пустая строка: отчёт покажет «(не задано)», но не сломается.
    /// </summary>
    public static string PeriodLabel(string name, System.DateTime moment) => name switch
    {
        "Год" => moment.Year.ToString("0000", System.Globalization.CultureInfo.InvariantCulture),
        "Квартал" => $"{moment.Year:0000}-{(moment.Month - 1) / 3 + 1} кв.",
        "Месяц" => $"{moment.Year:0000}-{moment.Month:00}",
        "Неделя" => $"{System.Globalization.ISOWeek.GetYear(moment):0000}-"
                    + $"{System.Globalization.ISOWeek.GetWeekOfYear(moment):00} нед. "
                    + $"(с {MondayOf(moment):dd-MM})",
        "День" => $"{moment.Year:0000}-{moment.Month:00}-{moment.Day:00}",
        // ЧАС — с датой: без неё «14 ч.» одинаково подписал бы вчерашние и сегодняшние
        // движения, а уровень «Час» ставят и без уровня «День» над ним.
        "Час" => $"{moment.Year:0000}-{moment.Month:00}-{moment.Day:00} {moment.Hour:00} ч.",
        _ => string.Empty
    };

    /// <summary>
    /// ГРАНИЦЫ ПРОМЕЖУТКА, в который попадает момент: от первого мгновения до последнего.
    /// Пара к <see cref="PeriodLabel"/> — та же нарезка времени, только числами вместо подписи;
    /// живут рядом намеренно, чтобы не разошлись.
    ///
    /// Нужны ОСТАТКАМ: оборот за март считается по движениям марта, а остаток на начало марта —
    /// по всем объектам, что existуют на эту дату, включая купленные в январе. Без границ такой
    /// остаток не с чем сверить.
    ///
    /// Конец промежутка — последнее его мгновение (23:59:59,9999999 последнего дня), а не
    /// начало следующего: иначе объект, созданный ровно в полночь первого числа, попал бы в два
    /// промежутка сразу. Неизвестное имя — вся ось времени (расчёт не сломается).
    /// </summary>
    public static (System.DateTime Start, System.DateTime End) PeriodBounds(string name, System.DateTime moment)
    {
        // КОНЕЦ СУТОК — ПРИБАВЛЕНИЕМ ТИКОВ, а не «следующий день минус тик»: на самом краю оси
        // времени (31-12-9999) следующего дня не существует, и DateTime кидал исключение. Дата у
        // планового объекта пишется руками, «никогда» нередко записывают как 31-12-9999, — и
        // отчёт с уровнем «Год» (или «День», «Час») на таких данных ронял программу.
        static System.DateTime EndOfDay(System.DateTime d) =>
            d.Date.AddTicks(System.TimeSpan.TicksPerDay - 1);

        switch (name)
        {
            case "Год":
                return (new System.DateTime(moment.Year, 1, 1),
                        EndOfDay(new System.DateTime(moment.Year, 12, 31)));
            case "Квартал":
            {
                var first = ((moment.Month - 1) / 3 * 3) + 1;
                var last = first + 2;
                return (new System.DateTime(moment.Year, first, 1),
                        EndOfDay(new System.DateTime(moment.Year, last,
                            System.DateTime.DaysInMonth(moment.Year, last))));
            }

            case "Месяц":
                return (new System.DateTime(moment.Year, moment.Month, 1),
                        EndOfDay(new System.DateTime(moment.Year, moment.Month,
                            System.DateTime.DaysInMonth(moment.Year, moment.Month))));
            case "Неделя":
            {
                var monday = MondayOf(moment);
                // Конец недели — тем же приёмом: у последней недели 9999 года «понедельник + 6»
                // мог выйти за край оси.
                return (monday, EndOfDay(monday.AddTicks(
                    System.Math.Min(System.TimeSpan.TicksPerDay * 6,
                        (System.DateTime.MaxValue - monday).Ticks))));
            }

            case "День":
                return (moment.Date, EndOfDay(moment));
            case "Час":
            {
                var start = new System.DateTime(moment.Year, moment.Month, moment.Day, moment.Hour, 0, 0);
                return (start, start.AddTicks(System.Math.Min(System.TimeSpan.TicksPerHour - 1,
                    (System.DateTime.MaxValue - start).Ticks)));
            }

            default:
                return (System.DateTime.MinValue, System.DateTime.MaxValue);
        }
    }

    /// <summary>Является ли имя ветвью «Периодов» (сравнение точное — имена заданы Системой).</summary>
    public static bool IsPeriodName(string? name)
    {
        if (name is null)
        {
            return false;
        }

        foreach (var n in PeriodNames)
        {
            if (string.Equals(n, name, System.StringComparison.Ordinal))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>Понедельник той недели, в которую попадает момент (ISO: неделя начинается с него).</summary>
    private static System.DateTime MondayOf(System.DateTime moment)
    {
        var shift = ((int)moment.DayOfWeek + 6) % 7;   // воскресенье (0) → 6, понедельник (1) → 0
        return moment.Date.AddDays(-shift);
    }

    /// <summary>Ключ столбца/группировки в отчёте: у «Контрагент» и у фаз квалифицированный
    /// (категория + имя), чтобы одноимённые поля разных категорий (напр. «Основание» на приходе и
    /// на расходе, или поле субъекта и контрагента) не сливались в один столбец; у прочих — имя поля.</summary>
    public static string ColumnKey(string category, string name) =>
        IsPartyCategory(category)
        // Свойство связанного справочника у стороны сделки — тоже: «Континент» отправителя и
        // «Континент» владельца объекта — разные столбцы.
        || PartyOfPath(category) is not null
        || string.Equals(category, PhaseIncomeCategory, System.StringComparison.Ordinal)
        || string.Equals(category, PhaseExpenseCategory, System.StringComparison.Ordinal)
        // «Период» — тоже квалифицированный: его ветви («Месяц», «День»…) заданы Системой, а
        // одноимённое поле пользовательского справочника завести никто не мешает, и два разных
        // свойства слились бы в один столбец.
        || string.Equals(category, PeriodCategory, System.StringComparison.Ordinal)
            ? category + ": " + name
            : name;

    /// <summary>
    /// СОБРАТЬ СКЛЕЙКИ. На вход — характеристики иерархии в порядке списка настройки, каждая со
    /// своим номером склейки (0 — сама по себе). На выходе — уровни отчёта: подряд идущие
    /// характеристики с одним ненулевым номером сливаются в ОДИН уровень, где первая — уровень,
    /// а остальные приклеены к нему (<see cref="Attached"/>).
    ///
    /// ОДИН ПЕРЕВОДЧИК НА ОБА ПУТИ. Отчёт открывается и из настройки, и двойным щелчком по
    /// сохранённому: считай склейки в двух местах — рано или поздно они разойдутся.
    ///
    /// Склейка из ОДНОЙ характеристики (второе свойство убрали, а номер остался) — обычный
    /// уровень: склеивать не с чем.
    /// </summary>
    public static System.Collections.Generic.List<CharacteristicKey> Collapse(
        System.Collections.Generic.IEnumerable<(CharacteristicKey Key, int GroupId)> items)
    {
        var result = new System.Collections.Generic.List<CharacteristicKey>();
        System.Collections.Generic.List<CharacteristicKey>? attached = null;
        var groupId = 0;

        foreach (var (key, id) in items)
        {
            if (id != 0 && id == groupId && result.Count > 0)
            {
                // Продолжение той же склейки — приклеиваем к последнему уровню.
                attached ??= new System.Collections.Generic.List<CharacteristicKey>();
                attached.Add(key);
                result[^1] = result[^1] with { Attached = attached };
                continue;
            }

            attached = null;
            groupId = id;
            result.Add(key);
        }

        return result;
    }
}

/// <summary>Исходная часть составного объекта (для показа/воссоздания при разделении).</summary>
public sealed record SplitComponentInfo(
    int ObjRef,
    string Name,
    int? Quantity,
    double? Mass,
    decimal? Sum,
    bool Composite,
    bool Complex,
    // SourceObjectId — ID самого объекта-части (не записи справочника), то есть «прежнее я»
    // воссоздаваемой части. Наследование по нему НЕ пишется: разрезание составного объекта
    // структуру теряет безвозвратно. Поле остаётся для отчётов и отладки — им удобно
    // сопоставить воссозданную часть с исходной.
    int SourceObjectId = 0);

/// <summary>
/// Данные разделяемого объекта. <see cref="Composite"/> — составной ли он;
/// <see cref="CanUndoMerge"/> — найдена ли операция соединения (для составного);
/// <see cref="Components"/> — исходные части (для составного, только для показа).
/// </summary>
public sealed record SplitSource(
    int ObjectId,
    int ObjRef,
    string Name,
    IReadOnlyDictionary<string, string> CatalogFields,
    int? Quantity,
    double? Mass,
    decimal? Sum,
    bool Composite,
    bool Complex,
    bool Available,
    bool Planned,
    bool CanUndoMerge,
    IReadOnlyList<SplitComponentInfo> Components,
    // РАБОЧЕЕ ВРЕМЯ объекта — окна показывают его столбцом «Рв», когда показ включён.
    double? WorkTime = null,
    // СРОК планового объекта («Дата создания» у плановой записи) и признак ОБЯЗАТЕЛЬСТВА
    // (плановый объект с контрагентом). Нужны значку «Пл»: он различает плановый в срок и
    // просроченный, обязательство и не обязательство — теми же кодами, что и списки объектов.
    DateTime? Deadline = null,
    bool Obligation = false);

/// <summary>Новая часть при разделении элементарного объекта.</summary>
public sealed record SplitPartInput(
    string Name,
    int? Quantity,
    double? Mass,
    decimal? Sum);

/// <summary>Изменяемый объект: исходный ID и новые числовые значения.</summary>
/// <summary>
/// Один изменяемый объект. <see cref="Quantity"/>/<see cref="Mass"/>/<see cref="Sum"/>
/// и <see cref="Name"/> — то, чем объект станет (ярлык «Станет»).
///
/// <see cref="WholeObject"/> = false означает, что изменяется не весь объект, а его
/// часть (ярлык «Было»): тогда объект сначала делится служебным «Разрезать», меняется
/// только отделённая часть, а остаток остаётся прежним.
/// </summary>
public sealed record ModifyObjectInput(
    int SourceId,
    int? Quantity,
    double? Mass,
    decimal? Sum,
    string? Name = null,
    bool WholeObject = true,
    int? TakenQty = null,
    double? TakenMass = null,
    decimal? TakenSum = null,
    // КОНТРАГЕНТ: null — не трогать (перенести прежнего), 0 — очистить, иначе — ID субъекта.
    // Осмысленно только у ПЛАНОВОГО объекта: у фактического поле всегда пусто.
    int? Counterparty = null,
    // РАБОЧЕЕ ВРЕМЯ порождаемого объекта. null — НЕ ТРОГАТЬ (перенести прежнее): именно так
    // приходит «Изменить» при выключенном показе рабочего времени, и молчание окна не должно
    // стирать вложенный труд.
    double? WorkTime = null,
    // СВОЙСТВА РЕЗУЛЬТАТА, ВЫБРАННЫЕ ПОЛЬЗОВАТЕЛЕМ у нового названия (решение пользователя,
    // 11.09.2026). «Не известен» — как у исходного объекта. Составной не становится элементарным,
    // сложный — простым (понижение — через «Расплавить»).
    ObjectTraitValues Traits = default,
    // СНЯТЬ РЕЗЕРВ (решение пользователя, 12.09.2026, п. 12 ТЗ): в «Изменить» пользователь выбрал
    // у поля «Рз» значение «Свободно». Тогда резерв снимается у ОБЕИХ половин — у пары
    // авто-изменением в том же блоке (см. ObjectReserve). По умолчанию резерв сохраняется:
    // «Изменить» — тот же объект с другими свойствами, и отложен он по-прежнему.
    bool FreeReserve = false);

/// <summary>
/// Исходные данные будущего объекта для окна «Актуализировать»: собственные данные
/// объекта и заполненные при создании характеристики (комментарий, поля фазы по приходу,
/// поля операции).
/// </summary>
public sealed record ActualizationSource(
    int ObjectId,
    string Name,
    System.DateTime EditDate,
    System.DateTime RegistrationDate,
    int? Quantity,
    double? Mass,
    decimal? Sum,
    bool Composite,
    bool Complex,
    IReadOnlyDictionary<string, string> CatalogFields,
    string Comment,
    IReadOnlyDictionary<int, string> PhaseValues,
    IReadOnlyDictionary<int, string> OperationValues,
    // РАБОЧЕЕ ВРЕМЯ планового объекта — окно показывает его справочно на стороне «По плану».
    double WorkTime = 0d,
    // ОБЯЗАТЕЛЬСТВО — плановый объект с контрагентом. Нужен значку «Пл»: обязательство и
    // обычный план рисуются разными значками (см. ComplectRow.PlannedCode).
    bool Obligation = false,
    // РЕЗЕРВ (решение пользователя, 12.09.2026): отложен ли объект под основание — значок «Рз»
    // стои́т там же, где «Пл» (см. ObjectReserve).
    bool Reserved = false);

/// <summary>
/// Данные для окна актуализации планового удаления. «Было» показывает два объекта:
/// отрицательный плановый (величина к списанию — <see cref="PlanQty"/>/<see cref="PlanMass"/>/
/// <see cref="PlanSum"/>, положительные) и фактический тёзку (<see cref="FactQty"/>…). Тип
/// объекта один: <see cref="TypeField"/> (0 — количество, 1 — масса, 2 — номинал) — по нему
/// заполнено ровно одно из чисел. <see cref="HasFactual"/> = false — фактического нет,
/// актуализировать нечем.
/// </summary>
public sealed record NegativePlanPreview(
    int PlanId,
    string Name,
    int TypeField,
    int? PlanQty,
    double? PlanMass,
    decimal? PlanSum,
    bool Composite,
    bool Complex,
    bool HasFactual,
    int FactId,
    int? FactQty,
    double? FactMass,
    decimal? FactSum);
