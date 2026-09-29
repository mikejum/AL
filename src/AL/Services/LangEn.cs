using System.Collections.Generic;

namespace AL.Services;

/// <summary>
/// СЛОВАРЬ ПЕРЕВОДА: русская надпись → английская.
///
/// Ключ — В ТОЧНОСТИ та строка, что стоит в разметке или в коде (без окружающих пробелов).
/// Не нашлось ключа — показывается русское: перевод добавляется постепенно, окно за окном,
/// и непереведённая надпись не должна ломать программу.
///
/// НОМЕРА ПУНКТОВ В КЛЮЧ НЕ ВХОДЯТ: «4. Операции» переводится как «Операции» с возвратом
/// номера на место (см. <see cref="Lang.T"/>), иначе каждую надпись пришлось бы держать
/// дважды.
///
/// ЧЕГО ЗДЕСЬ НЕТ: содержимого базы (названия объектов и субъектов, поля справочников,
/// значения) — оно принадлежит пользователю; помощи — её пользователь ведёт сам.
/// </summary>
public static class LangEn
{
    public static readonly Dictionary<string, string> Map = new()
    {
        // ==================== Разделы и пункты левого меню ====================
        // Подпись раздела в меню; прежняя строка оставлена — под ней идёт глава помощи.
        ["Действия с объектами"] = "Object actions",
        ["Операции с объектами"] = "Object operations",
        ["10. Передать/Получить"] = "10. Give / Receive",
        ["Выбрать для получения"] = "Select for receiving",
        ["Записать получение объекта от выбранного контрагента (Ctrl – пустое окно)"]
            = "Record receipt of an object from the selected counterparty (Ctrl – blank window)",
        ["Операции"] = "Operations",
        ["Отчёты"] = "Reports",
        ["Настройка"] = "Settings",
        // Подсказки притушенных пунктов меню (MainViewModel.RefreshAvailability, 26.09.2026).
        ["Пункт станет доступен после добавления первого объекта"] = "The item becomes available after the first object is added",
        ["Пункт станет доступен после появления первого планового объекта"] = "The item becomes available after the first planned object appears",
        ["Добавить"] = "Add",
        ["Собрать в целое"] = "Assemble",
        ["Собрать"] = "Assemble",
        ["Разрезать"] = "Cut",
        ["Разрезать на части"] = "Cut into parts",
        ["Разделить"] = "Divide",
        ["Разделить по количеству"] = "Divide by quantity",
        ["Разобрать"] = "Take apart",
        ["Разобрать/Вынуть"] = "Take apart / Extract",
        ["Сплавить"] = "Melt together",
        ["Сплавить/Смешать"] = "Melt together / Mix",
        ["Расплавить"] = "Melt down",
        ["Расплавить/Смешать"] = "Melt down / Mix",
        ["Разложить"] = "Break down",
        ["Разложить на вещества"] = "Break down into substances",
        ["Изменить"] = "Change",
        ["Актуализировать"] = "Actualise",
        ["Передать"] = "Transfer",
        ["Передать/Получить"] = "Give / Receive",
        ["Действие"] = "Action",
        ["Дейст.:"] = "Act.:",
        ["Отбор по действию: что затеял человек"] = "Filter by action: what the person set out to do",
        ["Без отбора"] = "No filter",
        ["Не определено"] = "Undefined",
        ["Добавить ещё один объект"] = "Add one more object",
        ["Убрать объект из операции"] = "Remove the object from the operation",
        ["12. Одолжить"] = "12. Lend / Borrow",
        ["Дать в долг"] = "Lend",
        ["Взять в долг"] = "Borrow",
        ["Предложить в долг"] = "Offer to lend",
        ["Попросить в долг"] = "Ask to borrow",
        ["2. Взять в долг у контрагента ({0}) – вписать объект"]
            = "2. Borrow from the counterparty ({0}) – enter the object",
        ["Записать объект, взятый в долг у выбранного контрагента (Ctrl – пустое окно)"]
            = "Record an object borrowed from the selected counterparty (Ctrl – blank window)",
        ["2. Предложить в долг контрагенту ({0}) – вписать объект"]
            = "2. Offer to lend to the counterparty ({0}) – enter the object",
        ["2. Попросить в долг у контрагента ({0}) – вписать объект"]
            = "2. Ask the counterparty ({0}) for a loan – enter the object",
        ["2. Попросить передать контрагента ({0}) – вписать объект"]
            = "2. Ask the counterparty ({0}) to hand over – enter the object",
        ["Попросить передать"] = "Ask to hand over",
        ["2. Предложить к передаче контрагенту ({0}) – вписать объект"]
            = "2. Offer the counterparty ({0}) a handover – enter the object",
        ["2. Одолжить контрагенту ({0}) – вписать объект"]
            = "2. Lend to the counterparty ({0}) – enter the object",
        ["Перейти к обмену с выбранным контрагентом (Ctrl – вписать объекты вручную)"]
            = "Go to the exchange with the selected counterparty (Ctrl – type the objects in by hand)",
        ["Впишите название одалживаемого объекта."] = "Enter the name of the object being lent.",
        ["Одалживание несуществующего объекта – плановое, поэтому укажите будущий «Момент операции» передачи."]
            = "Lending a non-existent object is planned, so specify a future \"Operation moment\" of the handover.",
        ["Возврат"] = "Return",
        ["Получение"] = "Receipt",
        ["3. Получить от контрагента ({0}) – вписать объект"]
            = "3. Receive from the counterparty ({0}) – enter the object",
        ["2. Получить от контрагента ({0}) – вписать объект"]
            = "2. Receive from the counterparty ({0}) – enter the object",
        ["Получить"] = "Receive",
        ["Получаем"] = "We receive",
        ["Обменять"] = "Exchange",
        ["Одолжить"] = "Lend",
        // НАЗВАНИЕ ОПЕРАЦИИ и подсказка, а не заголовок столбца: столбец подписан «Рв»
        // и остаётся русским (см. ParkedColumns).
        ["Рабочее время"] = "Working time",
        ["Удалить"] = "Delete",
        ["Исправить"] = "Correct",
        ["Исправить текст"] = "Correct text",
        ["Отменить"] = "Undo",
        ["Отменить операцию"] = "Undo operation",
        ["Архив документов"] = "Document archive",
        ["Направление"] = "Direction",
        ["Входящий"] = "Incoming",
        ["Исходящий"] = "Outgoing",
        ["Состояние"] = "State",
        ["Ждёт ответа"] = "Awaiting reply",
        ["Закрыт"] = "Closed",
        ["Одобрить"] = "Approve",
        ["Отклонить"] = "Reject",
        // «17. Одобрить/Отклонить» – пункт меню и его окно (номер отрезает Lang.T).
        ["Одобрить/Отклонить"] = "Approve/Reject",
        ["Документы контрагентов, ожидающие решения"] = "Counterparties' documents awaiting a decision",
        ["Документ «{0} № {1}» принят – ждёт вашего решения (пункт «17. Одобрить/Отклонить»)."]
            = "Document \"{0} No. {1}\" has been accepted and awaits your decision (item \"17. Approve/Reject\").",
        ["Документ «{0} № {1}» принят к сведению."] = "Document \"{0} No. {1}\" has been accepted for information.",
        // НАЗВАНИЯ СДЕЛОК — их показывают «Умолчания», «Детализация», история объекта и журнал
        // операций. Пункта меню у половины из них нет: это взгляд второй стороны на ту же сделку.
        ["Дать в долг"] = "Lend out",
        ["Взять в долг"] = "Borrow",
        ["Получить"] = "Receive",
        ["Получение"] = "Receipt",
        ["Взятие в долг"] = "Borrowing",
        // Коэффициенты перевода измерителей — служебные поля справочника объектов.
        ["К→М"] = "Q→M",
        ["М→К"] = "M→Q",
        // Подсказки к сокращениям в дереве справочника и отчётной иерархии (24.09.2026).
        ["Количество→Масса"] = "Quantity→Mass",
        ["Масса→Количество"] = "Mass→Quantity",
        ["Формат"] = "Format",
        ["Планирование"] = "Planning",
        ["Резервирование"] = "Reservation",
        ["Купля"] = "Purchase",
        ["Продажа"] = "Sale",
        ["Купить"] = "Buy",
        ["Продать"] = "Sell",
        ["Предложено"] = "Offered",
        ["Корреспонденция"] = "Correspondence",
        ["Текущие объекты"] = "Current objects",
        ["Плановые объекты"] = "Planned objects",
        ["Все объекты"] = "All objects",
        ["Все операции"] = "All operations",
        ["Остатки и обороты"] = "Balances and turnover",
        ["Отчёты пользователя"] = "User reports",
        ["Составные части"] = "Component parts",
        ["Вещественный состав"] = "Material composition",
        ["История объекта"] = "Object history",
        ["Справочник объектов"] = "Object catalogue",
        ["Справочник субъектов"] = "Subject catalogue",
        ["Справочник фаз"] = "Phase catalogue",
        ["Связанные таблицы: Фазы"] = "Linked tables: Phases",
        ["Фазы (приход/расход)"] = "Phases (income/expense)",
        ["Значения по умолчанию"] = "Default values",
        ["Умолчания"] = "Defaults",
        ["Параметры системы"] = "System parameters",
        // Правила приёма присланного («Параметры системы», индивидуальные настройки контрагента).
        ["При получении от контрагента объекта с другими свойствами:"] = "On receiving from a counterparty an object with different properties:",
        ["записывать за объектом наши свойства"] = "record our properties for the object",
        ["принимать объект под другим названием"] = "accept the object under a different name",
        ["Создавать новые свойства, указанные в документах контрагентов"] = "Create new properties indicated in the documents of counterparties",
        ["Редактировать свойства операции"] = "Edit operation properties",
        ["О программе"] = "About",

        // ==================== Общие кнопки и действия ====================
        ["ОК"] = "OK",
        ["Отмена"] = "Cancel",
        ["Назад"] = "Back",
        ["Дальше"] = "Next",
        ["Да"] = "Yes",
        ["Нет"] = "No",
        ["Закрыть"] = "Close",
        ["Выбрать"] = "Select",
        ["Сохранить"] = "Save",
        ["Показать"] = "Show",
        ["Перейти"] = "Go",
        ["Очистить"] = "Clear",
        ["Переименовать"] = "Rename",
        ["Искать"] = "Search",
        ["Искать…"] = "Search…",
        ["Все"] = "All",
        ["Прочее"] = "Other",
        ["Выше"] = "Up",
        ["Ниже"] = "Down",
        ["по"] = "to",
        ["с"] = "from",
        ["Сообщение системы"] = "System message",
        ["См. также:"] = "See also:",

        // ==================== Столбцы и поля ====================
        ["Вычислять в натуральном измерителе (время)"]
            = "Calculate in natural units (time)",
        ["Вычислять в стоимостном измерителе (время × цена)"]
            = "Calculate in value units (time × price)",
        // «Система» — исполнитель служебных записей. В заголовке «Детализации» стои́т целый
        // оборот («исполнитель Система»), а это слово нужно само по себе.
        ["Система"] = "System",
        ["Приход"] = "Income",
        ["Расход"] = "Expense",
        ["Справочник"] = "Catalogue",
        ["Валюта"] = "Currency",
        ["Основная валюта"] = "Main currency",
        ["Период:"] = "Period:",
        ["Предки"] = "Ancestors",
        ["Потомки"] = "Descendants",
        ["Обороты"] = "Turnover",
        ["Текущий момент"] = "Current moment",
        ["Текущий субъект"] = "Current subject",
        ["Денежному объекту рабочее время не назначается: вложить труд можно в вещь, но не в сумму. Уберите «Работа выполнена» либо добавьте объект другого измерителя."]
            = "Working time is not assigned to a monetary object: labour can be put into a thing, but not into a sum. Remove \"Work done\" or add an object of a different measure.",
        ["Денежному объекту рабочее время не назначается: вложить труд можно в вещь, но не в сумму."]
            = "Working time is not assigned to a monetary object: labour can be put into a thing, but not into a sum.",
        ["Всего {0}, а на остальные части уже приходится {1}. Уменьшите количество или уберите часть. Значение возвращено к прежнему."]
            = "There is {0} in all, while the other parts already account for {1}. Reduce the quantity or remove a part. The value has been restored to the previous one.",
        ["Невозможно выполнить операцию: число частей ({0}) больше количества объекта ({1})."]
            = "The operation cannot be performed: the number of parts ({0}) exceeds the object's quantity ({1}).",
        ["Число на выходе ({0}) не равняется числу на входе ({1}). Внесите исправления."]
            = "The number out ({0}) does not equal the number in ({1}). Make the corrections.",
        ["Отбор: фактический, плановый, обязательство, не обязательство"]
            = "Filter: actual, planned, obligation, not an obligation",
        ["Архив цен"] = "Price archive",
        ["Архив цен в основной валюте"] = "Price archive in the main currency",

        // Значки-сокращения объектов: «Сч» — составной, «Вщ» — сложный, «Пл» — плановый.

        // ==================== Ярлыки окон операций ====================
        ["Было"] = "Before",
        ["Стало"] = "After",
        ["Станет"] = "Will be",
        ["Детализация"] = "Breakdown",
        ["Детализация операции"] = "Operation breakdown",
        ["Детализация предыдущей операции"] = "Previous operation breakdown",
        ["Детализация следующей операции"] = "Next operation breakdown",
        ["Операция исправления"] = "Correcting operation",
        ["Операция отмены"] = "Undoing operation",
        ["Плановая операция"] = "Planned operation",
        ["Фактическая операция"] = "Actual operation",
        ["Служебные операции"] = "Service operations",
        ["Операции пользователя"] = "User operations",
        ["Выполнено автоматически"] = "Done automatically",
        ["Выполнено контрагентом"] = "Done by the counterparty",
        ["Выполнено пользователем"] = "Done by the user",
        ["Выполняется автоматически"] = "Performed automatically",
        ["Выполняется контрагентом"] = "Performed by the counterparty",
        ["Выполняется пользователем"] = "Performed by the user",

        // ==================== Виды объектов ====================
        ["Штучный объект"] = "Piece object",
        ["Штучный объект (учёт по количеству)"] = "Piece object (counted by quantity)",
        ["Весовой объект"] = "Weight object",
        ["Весовой объект (учёт по массе)"] = "Weight object (counted by mass)",
        ["Денежный объект"] = "Money object",
        ["Денежный объект (учёт по номиналу)"] = "Money object (counted by nominal)",
        ["Простой объект"] = "Simple object",
        ["Сложный объект"] = "Complex object",
        ["Элементарный объект"] = "Elementary object",
        ["Составной объект"] = "Composite object",
        ["Плановый объект"] = "Planned object",
        ["Плановый объект (все плановые)"] = "Planned object (all planned)",
        ["Плановый объект (не обязательство)"] = "Planned object (not an obligation)",
        ["Плановый объект (требует актуализации)"] = "Planned object (needs actualising)",
        ["Просроченный плановый объект"] = "Overdue planned object",
        ["Просроченный плановый объект (не обязательство)"] = "Overdue planned object (not an obligation)",
        ["Просроченное обязательство"] = "Overdue obligation",
        ["Обязательство"] = "Obligation",
        ["Не обязательство (фактические и плановые без контрагента)"]
            = "Not an obligation (actual and planned without a counterparty)",
        ["Не просроченное (всё, кроме просроченных)"] = "Not overdue (everything except overdue)",
        ["Фактический объект"] = "Actual object",
        ["Кроме денежных (штучные и весовые)"] = "Except money ones (piece and weight)",

        // ==================== Навигация по записям ====================
        ["Первая"] = "First",
        ["Первое"] = "First",
        ["Первый"] = "First",
        ["Предыдущая"] = "Previous",
        ["Предыдущее"] = "Previous",
        ["Предыдущий"] = "Previous",
        ["Следующая"] = "Next",
        ["Следующее"] = "Next",
        ["Следующий"] = "Next",
        ["Последняя"] = "Last",
        ["Последнее"] = "Last",
        ["Последний"] = "Last",
        ["Первая запись"] = "First record",
        ["Предыдущая запись"] = "Previous record",
        ["Следующая запись"] = "Next record",
        ["Последняя запись"] = "Last record",
        ["Текущая запись/Всего записей"] = "Current record / total records",
        ["Текущий уровень/Всего уровней"] = "Current level / total levels",
        ["Пункт верхнего списка: текущий/всего"] = "Upper list item: current / total",
        ["Предыдущий пункт верхнего списка"] = "Previous item of the upper list",
        ["Следующий пункт верхнего списка"] = "Next item of the upper list",
        ["Вернуться в предыдущее окно"] = "Back to the previous window",
        ["Переключение ярлыков (Ctrl+Tab)"] = "Switch tabs (Ctrl+Tab)",
        ["Перейти на уровень выше"] = "Go one level up",
        ["Перейти на уровень ниже"] = "Go one level down",
        ["Развернуть/свернуть все ветви"] = "Expand / collapse all branches",
        ["Развёрнутые"] = "Expanded",
        ["Свёрнутые"] = "Collapsed",
        ["Режим просмотра: таблица, форма"] = "View mode: table, form",
        ["Режим просмотра: таблица/форма"] = "View mode: table / form",

        // ==================== Записи, поля, справочники ====================
        ["Добавить запись"] = "Add record",
        ["Изменить запись"] = "Edit record",
        ["Удалить запись"] = "Delete record",
        ["Удалить текущую запись"] = "Delete the current record",
        ["Добавить поле"] = "Add field",
        ["Удалить поле"] = "Delete field",
        ["Удалить выбранное поле"] = "Delete the selected field",
        ["Изменить (переименовать) поле"] = "Edit (rename) the field",
        ["Изменить (переименовать) выбранное поле"] = "Edit (rename) the selected field",
        ["Переместить поле выше"] = "Move the field up",
        ["Переместить поле ниже"] = "Move the field down",
        ["Переместить выше"] = "Move up",
        ["Переместить ниже"] = "Move down",
        ["Добавить свойство"] = "Add property",
        ["Изменить свойство"] = "Edit property",
        ["Удалить свойство"] = "Delete property",
        ["Изменить значение"] = "Edit value",
        ["Добавить часть"] = "Add part",
        ["Удалить части"] = "Delete parts",
        ["Поля справочника: добавить, переименовать, удалить"]
            = "Catalogue fields: add, rename, delete",
        ["Сохранить структуру"] = "Save the structure",
        ["Запись архива цен"] = "Price archive record",
        ["Запись допсправочника"] = "Sub-catalogue record",
        ["Запись словаря валют"] = "Currency dictionary record",
        ["Поле (без подчинённого справочника)"] = "Field (without a sub-catalogue)",
        ["Поле с подчинённым справочником"] = "Field with a sub-catalogue",
        ["У поля имеется допсправочник"] = "The field has a sub-catalogue",
        ["Связать поле с допсправочником"] = "Link the field to a sub-catalogue",
        ["Связать свойство с допсправочником"] = "Link the property to a sub-catalogue",
        ["Создать зависимую ветку"] = "Create a dependent branch",
        ["Создать зависимую ветку – добавить дочернее поле под выбранным узлом"]
            = "Create a dependent branch – add a child field under the selected node",
        ["Иерархия связанных таблиц"] = "Hierarchy of linked tables",
        ["Открыть таблицу"] = "Open the table",
        ["Открыть настройки"] = "Open settings",
        ["Скрытое поле не показывается в Операциях"] = "A hidden field is not shown in Operations",
        ["Скрытое поле не показывается в операциях"] = "A hidden field is not shown in operations",
        ["Скрытое свойство не показывается в операциях"] = "A hidden property is not shown in operations",
        ["Скрыть/показать поле (скрытое не показывается в операциях)"]
            = "Hide / show the field (a hidden one is not shown in operations)",
        ["Скрыть/показать поле в Операциях"] = "Hide / show the field in Operations",
        ["Скрыть/показать поле (скрытое не показывается нигде, кроме справочника)"]
            = "Hide / show the field (a hidden one is shown nowhere but in the reference book)",
        ["Скрыть/показать свойство в Операциях"] = "Hide / show the property in Operations",
        ["Изменить умолчание у текущей строки"] = "Change the default of the current row",
        ["Сохранить умолчания"] = "Save the defaults",

        // ==================== Окно выбора ====================
        ["Положить в окно выбора"] = "Put into the selection box",
        ["Поместить в окно выбора"] = "Place into the selection box",
        ["Скопировать в окно выбора"] = "Copy into the selection box",
        ["Переместить из окна выбора"] = "Move out of the selection box",
        ["Убрать из окна выбора"] = "Remove from the selection box",
        ["Удалить из окна выбора"] = "Delete from the selection box",
        ["Удалить вещество из окна выбора"] = "Delete the substance from the selection box",
        ["Удалить из списка"] = "Delete from the list",
        ["Очистить окно выбора"] = "Clear the selection box",
        ["Выбрать вещество"] = "Select a substance",
        ["Выбрать для актуализации"] = "Select for actualising",
        ["Выбрать субъекта из Справочника субъектов"] = "Select a subject from the Subject catalogue",
        ["Выбрать текущего субъекта"] = "Select the current subject",
        ["Добавить объекты по образцу (Ctrl – без образца)"]
            = "Add objects from a sample (Ctrl – without a sample)",
        ["Перейти к вводу данных по изымаемым частям"] = "Go to entering the extracted parts",
        ["Перейти к составным частям объекта"] = "Go to the component parts of the object",
        ["Показать все элементарные части"] = "Show all elementary parts",
        ["Построить историю объекта"] = "Build the object history",
        ["Посмотреть цену"] = "View the price",
        ["Посмотреть операцию"] = "View the operation",
        ["Перейти к операции"] = "Go to the operation",
        ["Изменить цену"] = "Change the price",
        ["Посмотреть валюту"] = "View the currency",
        ["Изменить валюту"] = "Change the currency",
        ["Сделать текущим"] = "Make current",
        ["Показать операцию"] = "Show the operation",
        ["Детализация операции, которой создан объект"]
            = "Breakdown of the operation that created the object",
        ["Иерархия объекта"] = "Object hierarchy",
        ["Сеть объекта"] = "Object network",
        ["Режим просмотра: сеть"] = "View mode: network",
        ["Строить дерево до уровня"] = "Build the tree down to level",
        // Метод выбытия: сами значения параметра тоже переводятся – термины английские, и
        // в списке они показываются как FIFO/LIFO. В настройках хранится «ФИФО»/«ЛИФО».
        ["Метод выбытия множественных объектов"] = "Disposal method for multiple objects",
        ["ФИФО"] = "FIFO",
        ["ЛИФО"] = "LIFO",
        ["Вычислять Вещественный состав и Составные части для множественных объектов:"]
            = "Compute the material composition and the component parts of multiple objects:",
        ["для множественного объекта в целом"] = "for the multiple object as a whole",
        ["для единичного объекта, выбранного указанным выше методом"]
            = "for a single object chosen by the method above",
        ["Вы выбрали составной объект. Если его разрезать, он навсегда утеряет внутреннюю "
            + "(составную и вещественную) структуру. Продолжить?"]
            = "You have selected a composite object. Cutting it destroys its inner structure "
              + "(both components and materials) for good. Continue?",
        ["Какие партии кучи берутся при изъятии части: ФИФО – раньше поступившие, ЛИФО – позже"]
            = "Which lots of a heap are taken when a part is withdrawn: FIFO – the earliest "
              + "received, LIFO – the latest",
        ["Субъект, с которым происходит обмен. Двойной щелчок по строке – выбрать."]
            = "The subject the exchange is made with. Double-click a row to select.",

        // ==================== Поиск ====================
        ["Искать по значению"] = "Search by value",
        ["Искать по объектам активной вкладки"] = "Search the objects of the active tab",
        ["Поиск по всем текстовым полям"] = "Search all text fields",
        ["Поиск по операциям, свойствам и значениям"] = "Search operations, properties and values",
        ["Поиск по свойствам"] = "Search properties",
        ["Поиск по словарю"] = "Search the dictionary",
        ["Поиск по текстовым полям"] = "Search text fields",
        ["Вернуть по умолчанию"] = "Restore the default",
        ["Сбросить все фильтры"] = "Reset all filters",
        ["Отбор объектов"] = "Object filter",
        ["Отбор по количеству"] = "Filter by quantity",
        ["Отбор по номеру операции"] = "Filter by operation number",
        ["Отбор по типу: кем сделана операция"] = "Filter by type: who performed the operation",
        ["Отбор: плановые операции"] = "Filter: planned operations",
        ["Отбор: простой, сложный"] = "Filter: simple, complex",
        ["Отбор: фактический, плановый"] = "Filter: actual, planned",
        ["Отбор: штучный, весовой, денежный"] = "Filter: piece, weight, money",
        ["Отбор: элементарный, составной"] = "Filter: elementary, composite",

        // ==================== Отчёт «Остатки и обороты» ====================
        ["Что показывать?"] = "What to show?",
        ["Какие обороты?"] = "Which turnover?",
        ["Остатки (итоги) на начало периода"] = "Balances (totals) at the start of the period",
        ["Остатки (итоги) на конец периода"] = "Balances (totals) at the end of the period",
        ["Считать обороты нарастающим итогом"] = "Cumulative turnover",
        ["Числовые измерители"] = "Numeric measures",
        ["Числовые поля"] = "Numeric fields",
        ["Нечисловые параметры"] = "Non-numeric parameters",
        ["Отчётная иерархия (поля)"] = "Report hierarchy (fields)",
        ["Отчётная иерархия (строки)"] = "Report hierarchy (rows)",
        ["Развернуть отчётную иерархию (строки)"] = "Expand the report hierarchy (rows)",
        ["Добавить в иерархию"] = "Add to the hierarchy",
        ["Удалить из иерархии"] = "Remove from the hierarchy",
        ["Двойной щелчок – убрать свойство из иерархии"] = "Double-click to remove the property from the hierarchy",
        ["Двойной щелчок – убрать свойство из заголовка"] = "Double-click to remove the property from the header",
        ["Период (включительно, дд-мм-гггг чч:мм)"] = "Period (inclusive, dd-mm-yyyy hh:mm)",
        ["Считать плановые объекты по:"] = "Count planned objects by:",
        ["моменту регистрации"] = "the moment of registration",
        ["моменту операции"] = "the moment of the operation",
        ["Считать без просроченных (на текущий момент)"] = "Count without overdue ones (as of now)",
        ["Считать стоимость по эталону:"] = "Compute value against the benchmark:",
        ["Цена на конец отчётного периода (историческая)"] = "Price at the end of the reporting period (historical)",
        ["Цена на текущий момент (современная)"] = "Price as of now (current)",
        ["Не показывать нули"] = "Do not show zeros",
        ["Нулевое значение выводится пустотой; сама строка остаётся"]
            = "A zero value is shown as blank; the row itself remains",
        ["Не показывать строки и столбцы с нулевыми значениями (Ctrl+0, Shift+0)"]
            = "Hide rows and columns with zero values (Ctrl+0, Shift+0)",
        ["Слишком много пустых строк и(или) столбцов. Включен режим "
            + "«Не показывать строки и столбцы с нулевыми значениями»."]
            = "Too many empty rows and/or columns. The mode "
              + "\"Hide rows and columns with zero values\" has been turned on.",
        ["Не показывать строки с пустым значением хотя бы в одном текстовом столбце (Ctrl+Пробел)"]
            = "Hide rows with an empty value in at least one text column (Ctrl+Space)",
        ["Ctrl+0 или Shift+0 – та же галочка, но из окна отчёта"] = "Ctrl+0 or Shift+0 – the same checkbox, from the report window",
        ["Ctrl+Пробел – та же галочка, но из окна отчёта"] = "Ctrl+Space – the same checkbox, from the report window",
        ["Склеить/расклеить: показывать зависимые свойства столбцами рядом, а не уровнями иерархии"]
            = "Join / unjoin: show dependent properties as adjacent columns rather than hierarchy levels",
        ["Свойства, вынесенные в заголовок (перекрёстный отчёт), не больше двух. Заполняется как строки: выделите поле в дереве и жмите ▶, когда активно это окно."]
            = "Properties moved into the header (cross-report), two at most. Filled in like rows: select a field in the tree and press ▶ while this pane is active.",
        ["Сохранить отчет"] = "Save the report",
        ["Сохранить отчёт как пользовательский"] = "Save the report as a user report",
        ["Перезаписать отчет или записать новый"] = "Overwrite the report or save a new one",
        ["Сохранить в файл"] = "Save to a file",
        ["Принимать во внимание момент регистрации"] = "Take the registration moment into account",

        // ==================== Параметры системы ====================
        ["Высчитывать цену автоматически (если это возможно)"] = "Compute the price automatically (where possible)",
        ["Высчитывать коэффициенты перевода автоматически (если возможно)"] = "Compute conversion factors automatically (where possible)",
        ["Импортировать базу из файла"] = "Import database from file",
        ["Импорт базы из файла *.accdb (Access); прежняя база сохраняется под другим именем"] = "Import a database from an *.accdb (Access) file; the previous database is kept under another name",
        ["Вычислять стоимость с учётом потраченного рабочего времени"]
            = "Compute value taking the working time spent into account",
        ["Включить резервирование"] = "Enable reservation",
        ["Показывать в таблицах поле Рабочего времени (Ctrl+Shift+W)"]
            = "Show the Working time field in tables (Ctrl+Shift+W)",
        ["Показывать значки объектов и операций (неосновные типы) в столбцах:"]
            = "Show object and operation icons (secondary types) in the columns:",
        ["Показывать служебные операции в таблицах (Ctrl+Shift+S)"]
            = "Show service operations in tables (Ctrl+Shift+S)",
        ["Синхронизировать учёт с «чужими» контрагентами"] = "Synchronise accounting with foreign counterparties",
        ["Синхронизировать учёт с контрагентом"]
            = "Synchronise accounting with this counterparty",
        ["Показывать/не показывать фазы или стороны сделки (приход, расход) на одном уровне"]
            = "Show / hide phases or deal parties (income, expense) on one level",
        ["Насколько глубоко разворачивать «Историю объекта» и «Вложенность» (1–50)"]
            = "How deep to expand “Object history” and “Nesting” (1–50)",
        ["Цена рабочего времени за единицу:"] = "Price of one unit of working time:",
        ["В основной валюте. Денежное значение: не более четырёх знаков после запятой"]
            = "In the main currency. A money value: at most four decimal places",
        ["Не пользуйтесь настройками, если не понимаете их смысла!"]
            = "Do not use these settings unless you understand what they mean!",
        ["Очистить базу"] = "Clear the database",
        ["Полная очистка базы, за исключением служебных полей и значений (необратимо)"]
            = "Complete clearing of the database, except service fields and values (irreversible)",
        ["Экспорт базы в файл *.accdb (Access)"] = "Export the database to an *.accdb (Access) file",
        ["Экспортировать базу в файл"] = "Export the database to a file",
        ["Закрыть помощь"] = "Close help",
        ["Предыдущая страница помощи"] = "Previous help page",

        // ==================== Ввод: подсказки формата ====================
        ["дд-мм-гггг чч:мм"] = "dd-mm-yyyy hh:mm",
        ["Дата: ДД-ММ-ГГГГ"] = "Date: DD-MM-YYYY",
        ["Время ЧЧ:ММ"] = "Time HH:MM",
        ["Выбрать дату"] = "Pick a date",
        ["Выбрать дату (время правится вручную)"] = "Pick a date (the time is typed by hand)",
        ["Денежное значение: не более четырёх знаков после запятой"]
            = "Money value: no more than four decimal places",
        ["Выбрать из словаря или вписать своё – вписанное попадёт в словарь валют"]
            = "Pick from the dictionary or type your own – what you type goes into the currency dictionary",
        ["системный – по часам компьютера"] = "system – by the computer clock",
        ["произвольный – задаётся вручную"] = "custom – set by hand",

        // ==================== Сообщения, встроенные в разметку ====================
        ["Вещественный состав определить не удалось: поиск не дошёл ни до одного простого элементарного объекта."]
            = "The material composition could not be determined: the search reached no simple elementary object.",
        ["Количество определить невозможно: на пути встретилось разделение объекта, а при нём доли вещественных частей по кускам не прослеживаются."]
            = "The quantity cannot be determined: an object division occurred along the way, and the shares of material parts across the pieces cannot be traced through it.",
        ["Пусто – основная валюта. Иначе «Стоимость» пересчитывается по ЦЕНЕ выбранного денежного объекта: объекты его валюты берутся по номиналу, деньги основной валюты – номинал ÷ цену эталона, прочие – измеритель × цена ÷ цену эталона. Цены нет (у эталона или у самого объекта) – в ячейке стоит «?»: неизвестно, сколько это стоит. В подсчёте «?» идёт за ноль"]
            = "Empty – the main currency. Otherwise “Value” is recomputed at the PRICE of the chosen money object: objects in its currency are taken at nominal, money of the main currency – nominal ÷ benchmark price, the rest – measure × price ÷ benchmark price. Where a price is missing (of the benchmark or of the object itself) the cell shows “?”: it is unknown what it is worth. In totals “?” counts as zero",

        // ==================== Быстрый выбор периода («Остатки и обороты») ====================
        ["Произвольный"] = "Custom",
        ["По умолчанию"] = "Default",
        ["Текущий год"] = "This year",
        ["Текущий квартал"] = "This quarter",
        ["Текущий месяц"] = "This month",
        ["Текущая неделя"] = "This week",
        ["3000 г."] = "Up to 3000",

        // ==================== Язык ====================
        ["Язык интерфейса"] = "Interface language",

        // ==================== Заголовки карточек-сообщений ====================
        ["Ошибка"] = "Error",
        ["Подтверждение"] = "Confirmation",
        ["Выход"] = "Exit",

        // ==================== Сообщения: не выбрано ====================
        ["Выберите объект."] = "Select an object.",
        ["Выберите операцию."] = "Select an operation.",
        ["Выберите отчёт."] = "Select a report.",
        ["Выберите запись."] = "Select a record.",
        ["Выберите ветвь."] = "Select a branch.",
        ["Выберите поле."] = "Select a field.",
        ["Выберите свойство."] = "Select a property.",
        ["Выберите субъекта."] = "Select a subject.",
        ["Выберите контрагента."] = "Select a counterparty.",
        ["Выберите контрагента-получателя."] = "Select the receiving counterparty.",
        ["Выберите составную часть."] = "Select a component part.",
        ["Выберите объект для актуализации."] = "Select an object to actualise.",
        ["Выберите поле (лист) в дереве."] = "Select a field (leaf) in the tree.",
        ["Выберите поле, которое нужно связать."] = "Select the field to be linked.",
        ["Выберите узел (справочник или поле)."] = "Select a node (catalogue or field).",
        ["Выберите строку в окне выбора."] = "Select a row in the selection box.",
        ["Выберите свойство в иерархии."] = "Select a property in the hierarchy.",
        ["Выберите свойство в заголовке (нижнее окно)."] = "Select a property in the header (lower pane).",
        ["Выберите в иерархии свойство фазы (по приходу или расходу)."]
            = "Select a phase property in the hierarchy (income or expense).",
        ["Выберите хотя бы один объект для удаления."] = "Select at least one object to delete.",
        ["Выберите хотя бы один объект для одалживания."] = "Select at least one object to lend.",
        ["Выберите хотя бы одно числовое поле (количество, масса, номинал, рабочее время или стоимость)."]
            = "Select at least one numeric field (quantity, mass, nominal, working time or value).",
        ["Выберите, что показывать: остатки на начало, обороты или остатки на конец."]
            = "Select what to show: opening balances, turnover or closing balances.",
        ["Добавьте хотя бы один объект."] = "Add at least one object.",
        ["Добавьте хотя бы одно свойство в иерархию."] = "Add at least one property to the hierarchy.",
        ["Поместите в нижнюю таблицу или выделите хотя бы один объект."]
            = "Put at least one object into the lower table, or select one.",
        ["Операция не завершена. Выйти?"] = "The operation is not finished. Leave?",

        // КАСКАДНАЯ ОТМЕНА: три вида по русскому счёту («одну операцию» / «2 операции» /
        // «5 операций»). По-английски множественное одно, поэтому два последних совпадают —
        // это допустимо: обратный словарь берёт первое совпадение (см. Lang.BuildReverse).
        ["Операция не последняя: чтобы её отменить, придётся отменить и одну последующую операцию в цепочке. Отменить всю цепочку?"]
            = "The operation is not the last one: to undo it you will also have to undo one subsequent operation in the chain. Undo the whole chain?",
        ["Операция не последняя: чтобы её отменить, придётся отменить и {0} последующую операцию в цепочке. Отменить всю цепочку?"]
            = "The operation is not the last one: to undo it you will also have to undo {0} subsequent operations in the chain. Undo the whole chain?",
        ["Операция не последняя: чтобы её отменить, придётся отменить и {0} последующие операции в цепочке. Отменить всю цепочку?"]
            = "The operation is not the last one: to undo it you will also have to undo {0} subsequent operations in the chain. Undo the whole chain?",
        ["Операция не последняя: чтобы её отменить, придётся отменить и {0} последующих операций в цепочке. Отменить всю цепочку?"]
            = "The operation is not the last one: to undo it you will also have to undo {0} subsequent operations in the chain. Undo the whole chain?",

        // СООБЩЕНИЯ «ВЗЯТО НЕ СТОЛЬКО ОБЪЕКТОВ»: прежде в них стояло число («а выбрано: 1»),
        // и словарь такую строку найти не мог — по-английски они не показывались вовсе.
        // Теперь количество названо словами, и вариантов ровно столько, сколько встречается.
        ["Для соединения нужно не менее двух объектов, а не выбрано ни одного. Добавьте минимум два объекта в нижнюю таблицу."]
            = "Assembling needs at least two objects, and none has been selected. Put at least two objects into the lower table.",
        ["Для соединения нужно не менее двух объектов, а выбран один. Добавьте ещё минимум один объект в нижнюю таблицу."]
            = "Assembling needs at least two objects, and only one has been selected. Add at least one more object to the lower table.",
        ["Для смешивания нужно не менее двух объектов, а не выбрано ни одного. Добавьте минимум два объекта в нижнюю таблицу."]
            = "Melting together needs at least two objects, and none has been selected. Put at least two objects into the lower table.",
        ["Для смешивания нужно не менее двух объектов, а выбран один. Добавьте ещё минимум один объект в нижнюю таблицу."]
            = "Melting together needs at least two objects, and only one has been selected. Add at least one more object to the lower table.",
        ["Нужен ровно один объект, а не выбрано ни одного. Поместите в нижнюю таблицу один объект."]
            = "Exactly one object is needed, and none has been selected. Put one object into the lower table.",
        ["Нужен ровно один объект, а выбрано несколько. Оставьте в нижней таблице один объект."]
            = "Exactly one object is needed, and several have been selected. Leave one object in the lower table.",
        ["Для выполнения операции поместите в таблицу выбора ровно один объект."]
            = "To perform the operation, put exactly one object into the selection table.",
        ["Для этой операции можно выбрать только один объект."]
            = "Only one object can be selected for this operation.",
        ["Операция работает с одним отрицательным объектом."] = "The operation works with a single negative object.",
        ["Получить объекты можно только от «чужого» контрагента. Для получения от «своего» сделайте его текущим и передайте объекты."]
            = "Objects can be received only from a \"foreign\" counterparty. To receive from an \"own\" one, make it current and transfer the objects.",
        ["Взять объекты в долг можно только у «чужого» контрагента. Чтобы взять в долг у «своего», сделайте его текущим и одолжите объекты."]
            = "Objects can be borrowed only from a \"foreign\" counterparty. To borrow from an \"own\" one, make it current and lend the objects.",
        ["Выберите контрагента-отправителя."] = "Select the sending counterparty.",
        ["Выберите контрагента-заимодавца."] = "Select the lending counterparty.",
        ["Выберите контрагента-заемщика."] = "Select the borrowing counterparty.",
        ["При расчётах со «своими» контрагентами разрешено актуализировать только отрицательные объекты. Сделайте текущим «своего» контрагента и выполните действие оттуда."]
            = "In settlements with \"own\" counterparties only negative objects may be actualized. Make the \"own\" counterparty current and perform the action from there.",
        ["Переместите в окно выбора части, подлежащие изъятию."]
            = "Move the parts to be extracted into the selection box.",
        ["Не выбрано ни одной изымаемой части."] = "No part to extract has been selected.",
        ["Поместите в таблицу выбора (нижнюю) хотя бы одно вещество или выделите вещества в верхней таблице и нажмите кнопку «Дальше»."]
            = "Put at least one substance into the (lower) selection table, or select substances in the upper table and press “Next”.",
        ["Обмен всегда двухсторонний: выберите и передаваемые, и получаемые объекты. При плановом обмене можете не выбирать ничего – укажете предполагаемые к передаче или получению объекты в следующем окне. Для односторонней передачи используйте операцию Передать."]
            = "An exchange is always two-sided: select both the objects given and the objects received. For a planned exchange you may select nothing – you will name the objects intended for giving or receiving in the next window. For a one-way handover use the Transfer operation.",

        // ==================== Сообщения: объект и операция ====================
        ["Объект не найден."] = "The object was not found.",
        ["Объекты не найдены."] = "The objects were not found.",
        ["Операция не найдена."] = "The operation was not found.",
        ["Объект выбыл, операция с ним невозможна."] = "The object has departed; no operation with it is possible.",
        ["Объект выбыл: операция с ним невозможна."] = "The object has departed: no operation with it is possible.",
        ["Один из объектов выбыл: операция с ним невозможна."]
            = "One of the objects has departed: no operation with it is possible.",
        ["Один из выбранных объектов выбыл: операция с ним невозможна."]
            = "One of the selected objects has departed: no operation with it is possible.",
        ["Плановый объект выбыл. Операция невозможна."] = "The planned object has departed. The operation is impossible.",
        ["Объект сам из себя не изымается."] = "An object cannot be extracted from itself.",
        ["Допсправочник валют ещё не заведён. Создайте зависимую ветвь у поля «Название» в структуре справочника объектов."]
            = "The currency sub-catalogue has not been created yet. Add a dependent branch to the \u00abНазвание\u00bb field in the object catalogue structure.",
        ["Это вещество попало в объект из нескольких источников – одной операции у него нет. Посмотрите его в режиме дерева: там каждое вхождение показано отдельно."]
            = "This substance came into the object from several sources – it has no single operation. Look at it in tree mode: there every occurrence is shown separately.",
        ["У объекта отсутствуют части."] = "The object has no parts.",
        ["У объекта не может остаться меньше двух частей."] = "An object cannot be left with fewer than two parts.",
        ["У каждой части должно быть название."] = "Every part must have a name.",
        ["Количество каждой части должно быть не меньше 1."] = "The quantity of each part must be at least 1.",
        ["Масса должна быть положительной."] = "The mass must be positive.",
        ["Сплав – весовой объект, его масса должна быть положительной."]
            = "A melt is a weight object; its mass must be positive.",
        ["Сплавить объект одного названия возможно, только если его количество больше 1. Или выберите не менее двух объектов."]
            = "An object of a single name can be melted together only if its quantity is greater than 1. Otherwise select at least two objects.",
        // «6. Расплавить/Смешать» – слитый пункт (24.09.2026).
        ["Выбрать для расплавления"] = "Select for melting down",
        ["Новое название"] = "New name",
        ["Расплавить один составной объект (1 шт.) в сложный элементарный; сплавить не менее двух объектов либо один объект количеством больше 1 – в один"]
            = "Melt down one composite object (1 pc) into a complex elementary one; melt together at least two objects, or one object with a quantity above 1, into one",
        ["Для плавки нужен хотя бы один объект, а не выбрано ни одного. Поместите в нижнюю таблицу объект (составной в количестве 1 – расплавить, количеством больше 1 – сплавить по штукам) или несколько объектов – сплавить вместе."]
            = "Melting needs at least one object, and none has been selected. Put an object into the lower table (a composite one with quantity 1 – to melt down, one with a quantity above 1 – to melt its units together) or several objects – to melt them together.",
        ["Объект «{0}» не составной – расплавлять нечего, а сплавить один объект можно только количеством больше 1. Элементарный объект изменяют операцией «Изменить»; для плавки нескольких объектов выберите не менее двух."]
            = "The object “{0}” is not composite – there is nothing to melt down, and a single object can be melted together only with a quantity above 1. An elementary object is altered by the “Change” operation; to melt several objects, select at least two.",
        ["Объект элементарный – расплавлять нечего. У элементарных объектов отсутствует вложенность. Вы можете использовать операцию «Изменить»."]
            = "The object is elementary – there is nothing to melt down. Elementary objects have no nesting. You can use the “Change” operation.",
        ["Укажите массу остатка: всё, что вышло из расплава, учитывается массой."]
            = "State the mass of the remainder: everything that came out of the melt is counted by mass.",
        ["Укажите название нового объекта."] = "State the name of the new object.",
        ["Укажите название остатка: прежнее название осталось у нетронутой части объекта, а состав у остатка уже другой."]
            = "State the name of the remainder: the former name stayed with the untouched part of the object, and the remainder now has a different composition.",
        ["Впишите название объекта."] = "Type the object name.",
        ["Название не может быть пустым."] = "The name cannot be empty.",
        ["Название поля не может быть пустым."] = "The field name cannot be empty.",
        ["Название свойства не может быть пустым."] = "The property name cannot be empty.",
        ["Введите название отчёта."] = "Enter the report name.",
        ["Нет данных для сохранения."] = "There is nothing to save.",
        ["Свойства объекта не изменены: изменять нечего."]
            = "The object properties are unchanged: there is nothing to change.",
        ["Рабочее время не изменено: записывать нечего."]
            = "The working time is unchanged: there is nothing to record.",
        ["Изменений структуры не обнаружено."] = "No structural changes were found.",
        ["Это верхний уровень."] = "This is the top level.",
        ["До тех пор, пока показаны все части, переход по уровням недоступен."]
            = "While all parts are shown, moving between levels is not available.",
        ["Состав объекта установить не удалось."] = "The composition of the object could not be established.",
        ["Не удалось определить вещественный состав объекта."]
            = "The material composition of the object could not be determined.",
        ["Не удалось определить операцию, которой создан объект."]
            = "The operation that created the object could not be determined.",
        ["Не удалось прочитать выбранные объекты. Обновите таблицу и повторите."]
            = "The selected objects could not be read. Refresh the table and try again.",
        ["Не удалось считать информацию об объектах."] = "The object information could not be read.",
        ["Не удалось разобрать выбранные объекты."] = "The selected objects could not be parsed.",
        ["Объектов по указанному образцу из справочника нет ни среди текущих, ни среди выбывших."]
            = "There is no object matching the catalogue sample, either among the current ones or among the departed.",
        ["Среди текущих объектов нет ни одного по указанному образцу из справочника."]
            = "Among the current objects there is none matching the given catalogue sample.",
        ["У выбранной записи нет идентификатора."] = "The selected record has no identifier.",

        // ==================== Сообщения: субъект, контрагент, обязательства ====================
        ["Не определён текущий субъект."] = "The current subject is not set.",
        ["Не удалось определить текущего субъекта. Откройте «Настройка → Субъекты» и выберите субъекта."]
            = "The current subject could not be determined. Open “Settings → Subjects” and select a subject.",
        ["В справочнике нет других субъектов, кроме текущего. Чтобы обмениваться, добавьте субъекта («Настройка → Субъекты»)."]
            = "The catalogue holds no subject other than the current one. To exchange, add a subject (“Settings → Subjects”).",
        ["Контрагент и субъект не могут быть одним лицом."] = "The counterparty and the subject cannot be the same person.",
        ["Вы пытаетесь изменить обязательство. Делать это не рекомендуется. Все изменения производятся только в вашей базе – соответствие с базой контрагента будет утеряно. Продолжить?"]
            = "You are about to change an obligation. This is not recommended. All changes are made in your database only – the correspondence with the counterparty’s database will be lost. Continue?",
        ["Вы пытаетесь удалить обязательство. Делать это не рекомендуется. Все изменения производятся только в вашей базе – соответствие с базой контрагента будет утеряно. Продолжить?"]
            = "You are about to delete an obligation. This is not recommended. All changes are made in your database only – the correspondence with the counterparty’s database will be lost. Continue?",
        ["Парный плановый объект контрагента не найден – создан только ваш фактический объект. Возможно, контрагент удалил обязательство."]
            = "The counterparty’s paired planned object was not found – only your actual object has been created. The counterparty may have deleted the obligation.",
        ["Парный плановый объект у контрагента не найден (возможно, изменён или удалён). Несмотря на это, фактический объект создан: актуализация проведена."]
            = "The counterparty’s paired planned object was not found (it may have been changed or deleted). Even so, the actual object has been created: the actualising is done.",
        ["Получение должно состояться позже передачи."] = "The receipt must take place later than the handover.",

        // ==================== Сообщения: моменты времени ====================
        ["Момент регистрации не может быть позже текущего момента."]
            = "The registration moment cannot be later than the current moment.",
        ["Момент операции нового объекта не может быть позже текущего момента."]
            = "The operation moment of a new object cannot be later than the current moment.",
        ["Начало периода не может быть позже конца."] = "The start of the period cannot be later than its end.",
        ["Неверный формат «Момента регистрации»."] = "Wrong format of the “Registration moment”.",
        ["Ошибочный формат «Момента регистрации»: ожидается ДД-ММ-ГГГГ ЧЧ:ММ."]
            = "Wrong format of the “Registration moment”: DD-MM-YYYY HH:MM expected.",
        ["Ошибочный формат «Момента операции»: ожидается ДД-ММ-ГГГГ ЧЧ:ММ."]
            = "Wrong format of the “Operation moment”: DD-MM-YYYY HH:MM expected.",
        ["Ошибочное значение поля «Номинал». Ожидается неотрицательное число."]
            = "Wrong value of the “Nominal” field. A non-negative number is expected.",
        ["Ошибочный формат начала периода. Ожидается ДД-ММ-ГГГГ ЧЧ:ММ."]
            = "Wrong format of the period start. DD-MM-YYYY HH:MM expected.",
        ["Ошибочный формат конца периода. Ожидается ДД-ММ-ГГГГ ЧЧ:ММ."]
            = "Wrong format of the period end. DD-MM-YYYY HH:MM expected.",
        ["Для рабочего времени не допускаются плановые операции. Укажите момент операции не позже момента регистрации."]
            = "Planned operations are not allowed for working time. Give an operation moment no later than the registration moment.",
        ["Исправление не бывает плановым; укажите текущий или прошедший момент."]
            = "A correction is never planned; give the current moment or a past one.",
        ["Отмену нельзя сделать плановой: укажите текущий или прошедший момент."]
            = "An undo cannot be made planned: give the current moment or a past one.",
        ["Плановая актуализация запрещена."] = "Planned actualising is forbidden.",
        ["Объектов для полной актуализации недостаточно. Провести частичную?"]
            = "There are not enough objects for a full actualisation. Perform a partial one?",
        ["Это не плановый расход: актуализировать нечего."]
            = "This is not a planned expense: there is nothing to actualise.",
        ["Перевести объект в разряд фактических (реально существующих)?"]
            = "Move the object into the actual (really existing) class?",
        ["В одной операции нельзя объединять плановые (уже созданные) и фактические объекты."]
            = "Planned (already created) and actual objects cannot be combined in one operation.",
        ["Операция с ним невозможна: для отрицательного планового объекта доступны «Удалить», «Изменить» и «Актуализировать»."]
            = "No operation with it is possible: for a negative planned object only “Delete”, “Change” and “Actualise” are available.",
        ["Авто-операции выполняются Системой. Для их отмены необходимо изменить пользовательскую операцию, в которую вы перенаправляетесь."]
            = "Auto-operations are performed by the System. To undo them you must change the user operation you are being redirected to.",
        ["Объект создан операцией, которую отменять нельзя. Отмене подлежат операции, создающие объекты."]
            = "The object was created by an operation that cannot be undone. Only operations that create objects can be undone.",
        ["Объект создан операцией, которой нет в текущем отборе списка. Это не обязательно ошибка: операция может быть либо скрыта фильтром, либо оказаться служебной (авто-операцией), при выключенном показе служебных записей (Параметры системы).\nСбросьте фильтр (кнопка очистки) и включите показ служебных записей. Возможно, операция появится в списке."]
            = "The object was created by an operation that is not in the current list filter. This is not necessarily an error: the operation may be hidden by the filter, or it may be a service (auto-) operation while the display of service records is off (System parameters).\nReset the filter (the clear button) and turn on the display of service records. The operation may then appear in the list.",
        ["Для того, чтобы показать операцию, нужно очистить фильтры. Выполнить?"]
            = "To show the operation the filters must be cleared. Proceed?",

        // ==================== Сообщения: поля, свойства, структура ====================
        ["«Комментарий» – встроенное свойство, его нельзя скрыть."]
            = "“Comment” is a built-in property; it cannot be hidden.",
        ["«Комментарий» – служебное свойство операции: такое название использовать нельзя."]
            = "“Comment” is a service property of an operation: this name cannot be used.",
        ["«Комментарий» – служебное свойство, его нельзя удалить."]
            = "“Comment” is a service property; it cannot be deleted.",
        ["«Комментарий» – служебное свойство: его нельзя переименовать."]
            = "“Comment” is a service property: it cannot be renamed.",
        ["«Комментарий» – служебное свойство: такое название использовать нельзя."]
            = "“Comment” is a service property: this name cannot be used.",
        ["«Цена» – служебное поле: его нельзя переименовать."] = "“Price” is a service field: it cannot be renamed.",
        ["«Цена» – служебное поле: его нельзя перемещать."] = "“Price” is a service field: it cannot be moved.",
        ["«Цена» – служебное поле: его нельзя удалить или скрыть."]
            = "“Price” is a service field: it cannot be deleted or hidden.",
        ["«Цена» – служебное поле: его нельзя удалить."] = "“Price” is a service field: it cannot be deleted.",
        ["Поле «Валюта» служебное: его нельзя переименовать."] = "The “Currency” field is a service one: it cannot be renamed.",
        ["Поле «Валюта» служебное: его нельзя перемещать."] = "The “Currency” field is a service one: it cannot be moved.",
        ["Поле «Валюта» служебное: его нельзя удалить или скрыть."]
            = "The “Currency” field is a service one: it cannot be deleted or hidden.",
        ["Служебное поле не перемещается: оно всегда первое по порядку."]
            = "A service field is not moved: it always comes first.",
        ["Служебное поле нельзя переименовать."] = "A service field cannot be renamed.",
        ["Служебное поле нельзя удалить или скрыть."] = "A service field cannot be deleted or hidden.",
        ["Служебный допсправочник поля «Валюта»: его нельзя удалить."]
            = "The service sub-catalogue of the “Currency” field: it cannot be deleted.",
        ["Нельзя переместить поле выше «Цены»: это поле служебное."]
            = "The field cannot be moved above “Price”: that field is a service one.",
        ["Нельзя переместить поле выше служебного."] = "A field cannot be moved above a service field.",
        ["У поля «Валюта» запрещено заводить зависимую ветку."]
            = "A dependent branch cannot be created under the “Currency” field.",
        ["У поля «Комментарий» запрещено заводить зависимую ветку."]
            = "A dependent branch cannot be created under the “Comment” field.",
        ["У служебного поля «Цена» нельзя заводить зависимую ветку."]
            = "A dependent branch cannot be created under the service field “Price”.",
        ["У поля имеется подчинённый справочник: сначала необходимо удалить вложенные поля."]
            = "The field has a sub-catalogue: the nested fields must be deleted first.",
        ["При удалении поля будут потеряны все относящиеся к нему данные. Удалить?"]
            = "Deleting the field will lose all data belonging to it. Delete?",
        ["При удалении свойства будут потеряны все относящиеся к нему данные. Удалить?"]
            = "Deleting the property will lose all data belonging to it. Delete?",
        ["Меняйте порядок полей фаз на их странице."] = "Change the order of phase fields on their own page.",
        ["Поля фаз удаляйте на их странице."] = "Delete phase fields on their own page.",
        ["Правьте поля фаз на их странице."] = "Edit phase fields on their own page.",
        ["Не редактируйте структуру фаз. Заведете свойства фаз на их странице, следующим шагом."]
            = "Do not edit the phase structure. You will create the phase properties on their own page, as the next step.",
        ["Сначала сохраните изменения структуры (кнопка «Сохранить»), затем правьте поле."]
            = "First save the structural changes (the “Save” button), then edit the field.",
        ["Сначала сохраните изменения, затем меняйте видимость поля."]
            = "First save the changes, then change the visibility of the field.",
        ["Перед связыванием необходимо сохранить изменения полей. Сохранить?"]
            = "The field changes must be saved before linking. Save?",
        ["Сохранить изменения?"] = "Save the changes?",
        ["Сохранить дерево?"] = "Save the tree?",
        ["Для открытия таблицы выберите или создайте ветвь."]
            = "To open the table, select or create a branch.",
        ["Пока таблица не создана, вы не можете в неё перейти."]
            = "You cannot go to the table until it is created.",
        ["Переход невозможен: у «Комментария» нет отдельной таблицы."]
            = "The move is impossible: “Comment” has no table of its own.",
        ["Допсправочник «Валюта» не заведён. Откройте «Настройка → Объекты» и создайте зависимую ветвь «Валюта» у поля «Название»."]
            = "The “Currency” sub-catalogue does not exist. Open “Settings → Objects” and create a dependent branch “Currency” under the “Name” field.",
        ["Связать можно только свойство по приходу (фаза, отправитель) со свойством по расходу (фаза, получатель)."]
            = "Only an income property (phase, sender) can be linked with an expense property (phase, receiver).",
        ["Связать можно только соседнюю пару: одно свойство по приходу (фаза, отправитель), другое по расходу (фаза, получатель). Поставьте их рядом в иерархии и выберите одно из них."]
            = "Only an adjacent pair can be linked: one income property (phase, sender), the other an expense property (phase, receiver). Place them next to each other in the hierarchy and select one of them.",
        ["Вы изменили пользовательское свойство. Поправить в Справочнике объектов? В противном случае изменение будет проигнорировано."]
            = "You have changed a user property. Correct it in the Object catalogue? Otherwise the change will be ignored.",
        ["Вы пытаетесь сохранить уже существующий объект с иными свойствами. Это действие доступно лишь из «Справочника объектов»."]
            = "You are trying to save an already existing object with different properties. This is only possible from the “Object catalogue”.",
        ["Свойства существующих объектов доступны для редактирования лишь из Справочника. Первоначальные значения восстановлены."]
            = "The properties of existing objects can be edited only from the Catalogue. The original values have been restored.",

        // ==================== Сообщения: отчёт ====================
        ["Это свойство уже используется в отчётной иерархии."]
            = "This property is already used in the report hierarchy.",
        ["Для развёрнутых оборотов выберите приход и/или расход."]
            = "For detailed turnover select income and/or expense.",
        ["Запрещено одновременно помещать элементы периода в отчётную иерархию по строкам и полям."]
            = "Period elements may not be placed into the report hierarchy by rows and by fields at the same time.",
        ["Запрещено одновременно помещать элементы периода в отчётную иерархию по строкам и полям. Уберите промежуток из строк или из заголовка."]
            = "Period elements may not be placed into the report hierarchy by rows and by fields at the same time. Remove the period from the rows or from the header.",
        ["В этом отчёте элементы периода стоят и в строках, и в заголовке – так отчёт построить нельзя. Откройте его настройку и уберите промежуток из строк или из заголовка."]
            = "In this report period elements stand both in the rows and in the header – such a report cannot be built. Open its setup and remove the period from the rows or from the header.",
        ["Выделите в иерархии подряд идущие свойства – родительское и зависимые от него, – чтобы показать их столбцами рядом, а не ступенями иерархии."]
            = "Select consecutive properties in the hierarchy – a parent and those dependent on it – to show them as adjacent columns rather than hierarchy levels.",
        ["Между выделенными свойствами есть посторонние. Склеиваются только подряд идущие свойства: поставьте зависимые сразу за родительским."]
            = "There are foreign properties between the selected ones. Only consecutive properties are joined: place the dependent ones immediately after the parent.",
        ["Склеить можно не меньше двух расположенных подряд свойств."]
            = "At least two properties, placed one after another, can be joined.",
        ["Среди выделенных есть уже склеенные свойства. Снимите прежнюю склейку (выделите одно свойство склейки и нажмите ту же кнопку) и повторите."]
            = "Some of the selected properties are already joined. Undo the previous joining (select one property of the join and press the same button) and try again.",
        ["Эти свойства входят в разные склейки, а связанная пара – один уровень и может быть только в одной. Снимите склейку с одного из них и повторите."]
            = "These properties belong to different joins, while a linked pair is one level and can be in one join only. Unjoin one of them and try again.",
        ["Снять склейку со всех свойств этой группы?"] = "Unjoin all the properties of this group?",
        ["Отчёт сохранён только до конца работы программы: файл настроек недоступен (или не прочитался при запуске). Проверьте папку настроек."]
            = "The report is saved only until the program closes: the settings file is unavailable (or was not read at startup). Check the settings folder.",

        // ==================== Сообщения: база и валюта ====================
        ["База очищена."] = "The database has been cleared.",
        ["Удалить все данные и настройки? Останется только субъект «Я сам» (это вы, под начальным именем) и служебные поля. Действие необратимо."]
            = "Delete all data and settings? Only the subject “Myself” (that is you, under the initial name) and the service fields will remain. The action is irreversible.",
        ["Не удалось прочитать цены – смена основной валюты отменена. Проверьте, доступна ли база."]
            = "The prices could not be read – the change of the main currency has been cancelled. Check that the database is available.",

        // Подписи-обрывки: между ними в строке стоит сам значок, а закрывающая скобка —
        // отдельной надписью справа от него (см. SystemParametersView).
        ["элементарные объекты (Сч"] = "elementary objects (Cm",
        ["простые объекты (Вщ"] = "simple objects (Cx",
        ["фактические (неплановые) объекты и операции (Пл"] = "actual (unplanned) objects and operations (Pl",
        ["операции пользователя (Тип"] = "user operations (Type",

        // ==================== Надписи, задаваемые из кода ====================
        ["Понятно"] = "Got it",
        ["Помощь"] = "Help",
        ["Помощь: {0}"] = "Help: {0}",
        ["№ операции"] = "Operation no.",
        ["Зарегистрирована"] = "Registered",
        ["Рабочее время – труд, вложенный в объект"] = "Working time – the labour put into the object",
        ["Вещественный состав: простой, сложный"] = "Material composition: simple, complex",
        ["Составные части: элементарный, составной"] = "Component parts: elementary, composite",
        ["Планирование: фактический, плановый"] = "Planning: actual, planned",
        ["Резервирование: свободно, зарезервировано"] = "Reservation: free, reserved",
        ["Отбор: свободные, зарезервированные"] = "Filter: free, reserved",
        ["Свободный объект"] = "Free object",
        ["Зарезервированный объект"] = "Reserved object",
        ["Свободно"] = "Free",
        ["Зарезервировано"] = "Reserved",
        ["Посмотреть резерв"] = "View reservation",
        ["Резерв"] = "Reservation",
        ["Вы выбрали зарезервированный объект. Операция с ним может привести к отмене резервирования. Продолжить?"]
            = "You have selected a reserved object. Working with it may cancel the reservation. Continue?",
        ["Выбранный объект свободен: второй половины у него нет."]
            = "The selected object is free: it has no counterpart.",
        ["Вторая половина резерва не найдена: объект выбыл либо скрыт отбором."]
            = "The reservation counterpart was not found: the object has departed or is hidden by a filter.",
        ["Нельзя создать резерв позже предполагаемого срока исполнения планового объекта."]
            = "A reservation cannot be created later than the planned object's due date.",
        ["Этот плановый объект уже зарезервирован."] = "This planned object is already reserved.",
        ["Свойство не определено: объектов с таким названием не заводили"]
            = "The property is undefined: no object of this name has ever been created",
        ["Это вы: первый субъект справочника. Переименовать можно, удалить нельзя"]
            = "This is you: the first subject of the catalogue. It can be renamed but not deleted",

        // ==================== Подписи шагов в заголовках окон операций ====================
        ["Выбрать текущий объект"] = "Select the current object",
        ["Выбрать текущие объекты"] = "Select the current objects",
        ["Выбрать текущие объекты (передача)"] = "Select the current objects (handover)",
        ["Выбрать текущие объекты (получение – от контрагента)"]
            = "Select the current objects (receipt – from the counterparty)",
        ["Выбрать текущую операцию"] = "Select the current operation",
        ["Выбрать из справочника"] = "Select from the catalogue",

        // ==================== Подсказки заголовков столбцов (ставятся из кода) ====================
        ["Момент поступления объекта"] = "The moment the object arrived",
        ["Момент операции, которой объект выбыл (пусто – объект в наличии)"]
            = "The moment of the operation the object departed by (empty – the object is on hand)",
        ["Момент регистрации операции"] = "The moment the operation was registered",
        ["Номер операции"] = "Operation number",
        ["Тип объекта: штучный, весовой, денежный"] = "Object type: piece, weight, money",
        ["Тип (кем создан): пользователем, Системой, контрагентом"]
            = "Type (who created it): by the user, by the System, by the counterparty",
        ["Планирование: фактическая, плановая"] = "Planning: actual, planned",
        ["Планирование: фактический, обязательство, плановый не обязательство"]
            = "Planning: actual, obligation, planned but not an obligation",

        // ==================== Заголовки формы добавления ====================
        ["2. Добавить новые объекты в базу"] = "2. Add new objects to the database",
        ["2. Добавить плановые объекты в базу"] = "2. Add planned objects to the database",

        // ==================== Справочники: пункты и заголовки ====================
        ["Справочник операций"] = "Operation catalogue",
        ["Справочник фаз – приход"] = "Phase catalogue – income",
        ["Справочник фаз – расход"] = "Phase catalogue – expense",
        ["Связанные таблицы: Субъекты"] = "Linked tables: Subjects",
        ["Связанные таблицы: Объекты"] = "Linked tables: Objects",
        ["Связанные таблицы: Операции"] = "Linked tables: Operations",
        // Значение по умолчанию ReferenceNavViewModel.HeaderText: показывается, пока
        // справочник не уточнён. Прежний вид «Связанные таблицы (иерархия)» убран вместе
        // с заголовками старого образца.
        ["Связанные таблицы"] = "Linked tables",
        ["Редактировать свойства фаз"] = "Edit phase properties",
        ["Умолчания (операции пользователя)"] = "Defaults (user operations)",
        ["Умолчания (служебные операции)"] = "Defaults (service operations)",
        ["Сохранить таблицу"] = "Save the table",
        ["Добавить запись в архив цен"] = "Add a price archive record",
        ["Изменить запись архива цен"] = "Edit the price archive record",
        ["без имени"] = "unnamed",

        // ==================== Кнопки действия в первых окнах операций ====================
        ["Выбрать объект"] = "Select an object",
        ["Выбрать для добавления"] = "Select for adding",
        ["Выбрать для сборки"] = "Select for assembling",
        ["Выбрать для разрезания"] = "Select for cutting",
        ["Выбрать для разделения"] = "Select for dividing",
        ["Выбрать для разборки"] = "Select for taking apart",
        ["Выбрать для разложения"] = "Select for breaking down",
        ["Выбрать для изменения"] = "Select for changing",
        ["Выбрать для передачи"] = "Select for handing over",
        ["Выбрать для получения"] = "Select for receiving",
        ["Выбрать для одалживания"] = "Select for lending",
        ["Выбрать для удаления"] = "Select for deleting",
        ["Выбрать для исправления"] = "Select for correcting",
        ["Выбрать для отмены"] = "Select for undoing",
        ["Выбрать вещества для разложения"] = "Select the substances to break down",
        ["Выбрать составные части, изымаемые из объекта"] = "Select the component parts to extract from the object",
        ["Выбрать субъектов (выделите нужных)"] = "Select subjects (highlight the ones you need)",
        ["Выбрать текущий субъект (двойным кликом)"] = "Select the current subject (by double click)",
        ["Выбрать из справочника: Добавить"] = "Select from the catalogue: Add",
        ["Увеличить"] = "Increase",
        ["Обменяться"] = "Exchange",
        ["Возврат"] = "Return",
        ["Передача"] = "Handover",
        ["Получение"] = "Receipt",
        // «Оплата» — та же вкладка обмена, когда с одной стороны только деньги.
        ["Оплата"] = "Payment",
        ["Передаём"] = "We give",
        ["Получаем"] = "We receive",
        ["Отдаём"] = "We give away",
        ["Субъект:"] = "Subject:",
        ["Контрагент:"] = "Counterparty:",

        // ==================== Заголовки вторых окон операций ====================
        ["2. Собрать выбранные объекты в один"] = "2. Assemble the selected objects into one",
        ["2. Сплавить (смешать) выбранные объекты в один"] = "2. Melt (mix) the selected objects into one",
        ["2. Вынуть из составного объекта части"] = "2. Extract parts from the composite object",
        ["2. Удалить – вписать объект"] = "2. Delete – type in the object",
        ["2. Актуализировать плановый приход"] = "2. Actualise the planned income",
        ["2. Актуализировать плановый расход"] = "2. Actualise the planned expense",
        ["2. Детализация исправления"] = "2. Correction breakdown",
        ["3. Разобрать объект"] = "3. Take the object apart",
        ["Разрезать объект на части"] = "Cut the object into parts",
        ["Разделить объект по количеству"] = "Divide the object by quantity",
        ["Разложить объект"] = "Break the object down",
        ["Расплавить объект"] = "Melt the object down",
        ["Сплавить объект"] = "Melt the object together",
        ["Изменить объекты"] = "Change the objects",
        ["Свойства операции и фаз"] = "Operation and phase properties",
        ["Свойства операции и фазы расхода"] = "Properties of the operation and the expense phase",
        ["Свойства операций и фаз – по участникам"] = "Operation and phase properties – by participant",
        ["1. Общие параметры отчета"] = "1. General report parameters",
        ["2. Настроить отчетную иерархию"] = "2. Set up the report hierarchy",
        ["Остатки-обороты"] = "Balances and turnover",

        // ==================== Подсказки кнопок ====================
        ["Соединить выбранные объекты (не менее двух) в один"]
            = "Join the selected objects (at least two) into one",
        ["Разрезать выбранный объект на части"] = "Cut the selected object into parts",
        ["Разделить выбранный объект на части по количеству"]
            = "Divide the selected object into parts by quantity",
        ["Разложить выбранный объект на начальные"] = "Break the selected object down into its originals",
        ["Изменить числовые поля выбранных объектов"] = "Change the numeric fields of the selected objects",
        ["Записать рабочее время, вложенное в выбранные объекты"]
            = "Record the working time put into the selected objects",
        ["Исправить текстовые формулировки"] = "Correct the wording",
        ["Удалить объекты из базы"] = "Delete objects from the database",
        ["Удалить объект из базы"] = "Delete the object from the database",
        ["Создать отрицательные плановые объекты"] = "Create negative planned objects",
        ["Создать отрицательный плановый объект"] = "Create a negative planned object",
        ["Удалить: Создать отрицательные плановые объекты"] = "Delete: Create negative planned objects",
        ["Удалить: Создать отрицательный плановый объект"] = "Delete: Create a negative planned object",
        ["Создать"] = "Create",
        ["Удалить выбранные объекты из базы (Ctrl – вписать объект вручную)"]
            = "Delete the selected objects from the database (Ctrl – type the object in by hand)",
        ["Создать плановые объекты по образцу"] = "Create planned objects from a sample",
        ["Перейти к передаче выбранных объектов выбранному контрагенту (Ctrl – вписать объект вручную)"]
            = "Go to handing the selected objects over to the selected counterparty (Ctrl – type the object in by hand)",
        ["Перейти к одалживанию выбранных объектов выбранному контрагенту (Ctrl – вписать объект вручную)"]
            = "Go to lending the selected objects to the selected counterparty (Ctrl – type the object in by hand)",
        ["Перейти к выбору контрагента и получаемых объектов (обмен двусторонний)"]
            = "Go to choosing the counterparty and the objects received (an exchange is two-sided)",
        ["Перейти к операции обмена (двусторонний: нужны и передаваемые, и получаемые объекты)"]
            = "Go to the exchange operation (two-sided: both the objects given and the objects received are needed)",
        ["Показать историю выбранного объекта"] = "Show the history of the selected object",
        ["Показать вложенность выбранного объекта"] = "Show the nesting of the selected object",
        ["Показать вещественный состав выбранного объекта"] = "Show the material composition of the selected object",

        // ==================== Справочные надписи экранов ====================
        ["«Предки» – из чего объект собран, «Потомки» – во что он превратился. "]
            = "“Ancestors” – what the object is made of, “Descendants” – what it turned into. ",
        ["Связь на том же уровне – тот же объект до изменения. "]
            = "A link on the same level is the same object before the change. ",
        ["Кнопка «Сделать текущим» делает выбранный объект текущим и перестраивает деревья."]
            = "The “Make current” button makes the selected object current and rebuilds the trees.",
        ["Объекты не передаются – только получение."] = "No objects are given – receiving only.",
        ["Объекты не получаются – только передача."] = "No objects are received – giving only.",
        ["Уменьшите показатель, чтобы передать часть объекта."]
            = "Lower the figure to hand over a part of the object.",
        ["Задан отбор: Простой"] = "Filter set: Simple",
        ["Задан отбор: Элементарный"] = "Filter set: Elementary",

        // ==================== Подписи отборов ====================
        ["приход"] = "income",
        ["расход"] = "expense",
        ["простой, сложный"] = "simple, complex",
        ["элементарный, составной"] = "elementary, composite",
        ["штучный, весовой, денежный, кроме денежных"] = "piece, weight, money, except money",
        ["фактические, плановые, обязательства, не обязательства"]
            = "actual, planned, obligations, non-obligations",
        ["количество > 1"] = "quantity > 1",
        ["количество ≤ 1"] = "quantity ≤ 1",
        ["количество ≤ 1 или > 1"] = "quantity ≤ 1 or > 1",
        ["количество: < 0, ≥ 0, > 0, = 1, 0…1, ≤ 1, > 1"]
            = "quantity: < 0, ≥ 0, > 0, = 1, 0…1, ≤ 1, > 1",
        ["количество < 0"] = "quantity < 0",
        ["количество ≥ 0 (не отрицательное)"] = "quantity ≥ 0 (non-negative)",
        ["количество > 0"] = "quantity > 0",
        ["количество = 1"] = "quantity = 1",
        ["количество от 0 до 1"] = "quantity from 0 to 1",
        ["фактические, плановые, обязательства, не обязательства, просроченные, не просроченные"]
            = "actual, planned, obligations, non-obligations, overdue, not overdue",

        // ==================== Встроенные поля Системы ====================
        // ПЕРЕВОДЯТСЯ ТОЛЬКО ЭТИ. Поля, заведённые пользователем («Сорт», «Доходы»), в словаре
        // не значатся и остаются как есть: они принадлежат ему, а не программе. Имя субъекта
        // («Имя») тоже не переводим — иначе обратный перевод путал бы его с «Названием».
        ["Комментарий"] = "Comment",
        ["Цена"] = "Price",
        ["Момент регистрации"] = "Registration moment",
        ["Момент операции"] = "Operation moment",
        ["(по расходу)"] = "(by expense)",
        ["(по приходу)"] = "(by income)",

        // ==================== Ярлыки настройки отчёта и деревьев ====================
        ["Субъекты"] = "Subjects",
        ["Контрагенты"] = "Counterparties",
        ["Обязательства"] = "Obligations",
        ["Объекты"] = "Objects",
        ["Фазы (расход)"] = "Phases (expense)",
        ["Фазы (приход)"] = "Phases (income)",
        ["Периоды"] = "Periods",

        // ==================== Заголовки, собираемые из кусков ====================
        ["Добавить {0} в справочник"] = "Add {0} to the catalogue",
        ["{0}.1. Добавить {1} в справочник"] = "{0}.1. Add {1} to the catalogue",
        ["Изменить свойства {0}"] = "Change the properties of {0}",
        ["{0}.2. Изменить свойства {1}"] = "{0}.2. Change the properties of {1}",
        ["Свойства (поля): {0}"] = "Properties (fields): {0}",
        ["{0}. Свойства {1} (поля)"] = "{0}. Properties of {1} (fields)",
        ["2. Одолжить контрагенту «{0}»"] = "2. Lend to the counterparty “{0}”",
        ["2. Передать контрагенту «{0}»"] = "2. Hand over to the counterparty “{0}”",
        ["3. Обменяться с контрагентом «{0}»"] = "3. Exchange with the counterparty “{0}”",
        // ОБМЕН С ЧУЖИМ — ЭТО ПРЕДЛОЖЕНИЕ: вещи не двигаются, пока он не ответит.
        ["2. Выбрать объекты для обмена с контрагентом «{0}»"]
            = "2. Select the objects to exchange with “{0}”",
        ["Выбрать объекты контрагента «{0}» (получение)"]
            = "Select the objects of “{0}” (receiving)",
        ["Выбрать контрагента"] = "Select a counterparty",
        ["Предложить для обмена"] = "Offer for exchange",
        ["Предложить к передаче"] = "Offer to hand over",
        ["Загрузить для обработки"] = "Load for processing",
        ["Так ответили {0} документов."] = "{0} documents answered the same way.",
        ["Удалить документы ({0})? Восстановить их будет неоткуда."]
            = "Delete the documents ({0})? There will be nowhere to restore them from.",
        ["Предложить взять в долг"] = "Offer to lend",
        ["Операция передачи. Поступило одобрение контрагента «{0}». "
            + "Переданные объекты списаны."]
            = "Transfer operation. Approval from “{0}” has arrived. "
              + "The objects handed over are written off.",
        ["Операция обмена. Поступило одобрение контрагента «{0}». "
            + "Переданные объекты списаны, полученные оприходованы."]
            = "Exchange operation. Approval from “{0}” has arrived. "
              + "The objects handed over are written off, the received ones are entered.",
        ["Операция одалживания. Поступило одобрение контрагента «{0}». "
            + "Одолженные объекты списаны, обязательство их вернуть принято к учёту."]
            = "Lending operation. Approval from “{0}” has arrived. "
              + "The objects lent are written off, the obligation to return them is entered.",
        ["Операция купли. Поступило одобрение контрагента «{0}». "
            + "Деньги списаны, купленные объекты оприходованы."]
            = "Purchase operation. Approval from “{0}” has arrived. "
              + "The money is written off, the purchased objects are entered.",
        ["Операция продажи. Поступило одобрение контрагента «{0}». "
            + "Проданные объекты списаны, деньги оприходованы."]
            = "Sale operation. Approval from “{0}” has arrived. "
              + "The objects sold are written off, the money is entered.",
        ["2. Передать контрагенту ({0}) – вписать объект"]
            = "2. Hand over to the counterparty ({0}) – type the object in",
        ["3. Обменяться с контрагентом ({0}) – вписать объекты"]
            = "3. Exchange with the counterparty ({0}) – type the objects in",
        ["Вещественный состав объекта № {0}"] = "Material composition of object no. {0}",
        ["Вещественный состав: {0}"] = "Material composition: {0}",

        // Отчёт «Поставщики объекта» — от кого объект получен.
        ["Поставщики объекта"] = "Suppliers of the object",
        ["Поставщики объекта № {0}"] = "Suppliers of object no. {0}",
        ["Поставщики объекта: {0}"] = "Suppliers of the object: {0}",
        ["Поставщик"] = "Supplier",
        ["Основание"] = "Grounds",
        ["Показать поставщиков выбранного объекта"] = "Show the suppliers of the selected object",
        ["Объект «{0}» – денежный: поставщиков у денег отчёт не ищет."]
            = "The object \"{0}\" is a money one: the report does not look for suppliers of money.",
        ["Поставщиков у объекта нет: он ни от кого не получен – ни по обязательству, ни сделкой."]
            = "The object has no suppliers: it came from no one – neither by an obligation nor by a deal.",
        ["Не удалось определить поставщиков объекта.\n{0}"]
            = "The suppliers of the object could not be determined.\n{0}",
        ["Количество определить невозможно: на пути встретилось разделение объекта, "
            + "а при нём доли по кускам не прослеживаются."]
            = "The quantity cannot be determined: the path contains a division of the object, "
              + "and shares per piece are not traceable through it.",
        ["История объекта № {0}"] = "History of object no. {0}",
        ["История объекта: {0}"] = "History of object: {0}",
        ["Названия «{0}» в допсправочнике валют нет. Впишите его, если объект денежный."]
            = "The name \u00ab{0}\u00bb is not in the currency sub-catalogue. Add it if the object is monetary.",
        ["Допсправочник валют"] = "Currency sub-catalogue",
        // Ярлыки нижней таблицы в «Передать»: роль и имя участника.
        ["Субъект: {0}"] = "Subject: {0}",
        ["Контрагент: {0}"] = "Counterparty: {0}",
        // Заголовок «Детализации» с расшифровкой номера операции: название операции (как в
        // меню) и её исполнитель — сам субъект, Система или контрагент.
        ["Детализация: {0}, {1}"] = "Breakdown: {0}, {1}",
        ["исполнитель Субъект"] = "performed by the subject",
        ["исполнитель Система"] = "performed by the System",
        ["исполнитель Контрагент"] = "performed by the counterparty",
        ["Автосоединение"] = "Auto-merge",
        ["(показано не полностью)"] = "(not shown in full)",
        ["3. Остатки и обороты ({0})"] = "3. Balances and turnover ({0})",

        // ==================== Подписи отборов и их зачины ====================
        ["Отбор: {0}"] = "Filter: {0}",
        ["Задан отбор: {0}"] = "Filter set: {0}",
        ["Элементарный"] = "Elementary",
        ["Составной"] = "Composite",
        ["Простой"] = "Simple",
        ["Сложный"] = "Complex",
        ["Штучный"] = "Piece",
        ["Весовой"] = "Weight",
        ["Денежный"] = "Money",
        ["Кроме денежных"] = "Except money",
        ["Фактический"] = "Actual",
        ["Плановый"] = "Planned",
        ["Не обязательство"] = "Not an obligation",

        // ==================== Ярлыки и заголовки справочника фаз ====================
        ["По приходу"] = "By income",
        ["По расходу"] = "By expense",
        ["Свойства фаз – {0}"] = "Phase properties – {0}",
        ["Добавить свойство фазы (по приходу)"] = "Add a phase property (by income)",
        ["Добавить свойство фазы (по расходу)"] = "Add a phase property (by expense)",
        ["Изменить свойство фазы (по приходу)"] = "Change a phase property (by income)",
        ["Изменить свойство фазы (по расходу)"] = "Change a phase property (by expense)",

        // ==================== Заголовки настройки отчёта ====================
        ["1. Общие параметры отчета ({0})"] = "1. General report parameters ({0})",
        ["2. Настроить отчетную иерархию ({0})"] = "2. Set up the report hierarchy ({0})",

        // ==================== Пояснение к «Истории объекта» ====================
        ["«Предки» – из чего объект собран, «Потомки» – во что он превратился. Связь на том же уровне – тот же объект до изменения. Кнопка «Сделать текущим» делает выбранный объект текущим и перестраивает деревья."]
            = "“Ancestors” – what the object is made of, “Descendants” – what it turned into. A link on the same level is the same object before the change. The “Make current” button makes the selected object current and rebuilds the trees.",

        // ==================== Названия таблиц-справочников (только показ) ====================
        // ОСТОРОЖНО: это ИМЕНА ТАБЛИЦ БАЗЫ. Переводятся исключительно в заголовке окна и в
        // заголовках столбцов; в запросы и в дерево структуры уходит русское имя.
        ["Поля операции"] = "Operation fields",
        ["Поля фазы"] = "Phase fields",

        // ==================== Умолчания: названия операций в списке ====================
        ["Авто-соединить"] = "Auto-join",
        ["Вернуть"] = "Return",
        ["Авто-возврат"] = "Auto-return",

        // ==================== Отчёт: шапка, путь, значения ====================
        ["Остаток→"] = "Opening→",
        ["Остаток на начало периода"] = "Opening balance",
        ["Остаток на конец периода"] = "Closing balance",
        ["←Остаток"] = "←Closing",
        ["Итоги→"] = "Totals→",
        ["←Итоги"] = "←Totals",
        ["Обороты+"] = "Turnover+",
        ["Обороты-"] = "Turnover−",
        ["Всё"] = "All",
        ["(н/з)"] = "(n/a)",
        ["Показывать пустые значения как н/з (не задано)"] = "Show empty values as n/a (not set)",
        ["Снять – пустое значение выводится пустотой"] = "Clear – an empty value is shown as blank",
        ["Фаза (связка): {0} ⇄ {1}"] = "Phase (link): {0} ⇄ {1}",
        ["Стороны (связка): {0} ⇄ {1}"] = "Parties (link): {0} ⇄ {1}",
        ["Связка: {0} ⇄ {1}"] = "Link: {0} ⇄ {1}",
        ["[Текущий субъект]"] = "[Current subject]",
        ["Период"] = "Period",
        ["Стоимость"] = "Value",

        // ==================== Обмен с контрагентами (сетевая версия) ====================
        // Окно «Корреспонденция» и сообщения о выгрузке документов.
        // ПЕРЕВОДИМ ЗАГОЛОВКИ И ЯРЛЫКИ, А НЕ НАЗВАНИЯ ПОЛЕЙ И КНОПОК (решение пользователя, и
        // это общий порядок словаря): имена столбцов «Документ», «Отправитель», «Получатель»,
        // «Момент», «Файл» и надписи кнопок остаются русскими — как остаются ими
        // столбцы в списках объектов (см. «отложенные переводы» ниже).
        ["Входящие"] = "Incoming",
        ["Исходящие"] = "Outgoing",
        ["Операция передачи"] = "Transfer operation",
    };


    /// <summary>
    /// ОТЛОЖЕННЫЕ ПЕРЕВОДЫ: НАЗВАНИЯ СТОЛБЦОВ И ПОЛЕЙ. Здесь лежат переводы, которые Система
    /// СЕЙЧАС НЕ ПОКАЗЫВАЕТ, — словарь никем не читается, и надписи остаются русскими.
    ///
    /// ПОЧЕМУ ТАК (решение пользователя). Таблица, форма и дерево показывают ДАННЫЕ УЧЁТА:
    /// имена полей заводит сам пользователь, по-русски, и переводить их нельзя (см. Fields).
    /// Пока переводились хотя бы заголовки столбцов, каждая таблица выходила двуязычной:
    /// «Field | Значение», «Name» над русскими именами объектов. Выхода из этого нет —
    /// значит, вся таблица (а с нею форма и дерево) остаётся русской, а по-английски
    /// говорят меню, окна, сообщения и Помощь.
    ///
    /// СЛОВАРЬ НЕ УДАЛЁН, А ОТЛОЖЕН: пользователь оставил за собой право вернуться к переводу
    /// столбцов. Вернуть его — значит перенести эти строки обратно в <see cref="Map"/>;
    /// разметку окон трогать не придётся, она и сейчас зовёт перевод как прежде.
    ///
    /// СЮДА ЖЕ УШЛИ СОКРАЩЕНИЯ («К», «М», «Н», «Ст», «Сч», «Вщ», «Пл», «Рв») И ПОДПИСИ
    /// ОТБОРОВ НАД ТАБЛИЦЕЙ («Сч:», «Тип:»): они читаются вместе со столбцами, и перевод
    /// одних при русских других дал бы ту же разноголосицу.
    /// </summary>
    public static readonly Dictionary<string, string> ParkedColumns = new(System.StringComparer.Ordinal)
    {
        ["Вставлять по умолчанию"] = "Insert by default",
        ["Структура справочника"] = "Catalogue structure",
        ["Словарь"] = "Dictionary",
        ["Синонимы"] = "Synonyms",
        ["Синонимы выделенного значения словаря"] = "Synonyms of the selected dictionary value",
        ["Добавить синоним"] = "Add a synonym",
        ["Изменить синоним"] = "Edit the synonym",
        ["Удалить синоним"] = "Delete the synonym",
        ["Синонимы значения «{0}» (поле «{1}»)"] = "Synonyms of the value \"{0}\" (field \"{1}\")",

        // Правка значений прямо в панели «Словарь» (общие значки трёх панелей).
        ["Добавить значение в словарь"] = "Add a value to the dictionary",
        ["Изменить значение словаря"] = "Edit the dictionary value",
        ["Удалить значение из словаря"] = "Delete the value from the dictionary",
        ["Новое значение словаря (поле «{0}»)"] = "A new dictionary value (field \"{0}\")",
        ["Значение словаря «{0}» (поле «{1}»)"] = "Dictionary value \"{0}\" (field \"{1}\")",
        ["Впишите значение."] = "Enter a value.",
        ["Значение «{0}» в словаре уже есть."] = "The value \"{0}\" is already in the dictionary.",
        ["Удаление невозможно, так как значение используется в базе."]
            = "Deletion is impossible: the value is in use in the database.",
        ["Не удалось удалить значение.\n{0}"] = "The value could not be deleted.\n{0}",
        ["«{0}»: объекты с этим названием создавались только отменёнными операциями. Запись оставлена в справочнике (на неё ссылается история), а свойства названия сброшены – его можно использовать заново с любыми свойствами."]
            = "\"{0}\": objects with this name were created only by undone operations. The record is kept in the catalogue (the history refers to it), but the properties of the name have been reset – it can be used again with any properties.",
        ["Переход невозможен: у «{0}» нет отдельной таблицы."]
            = "There is nowhere to go: \"{0}\" has no table of its own.",
        ["Значение"] = "Value",
        ["Синоним"] = "Synonym",
        ["«{0}» – само значение словаря этого поля, синонимом оно быть не может."] = "\"{0}\" is a value of this field's dictionary itself; it cannot be a synonym.",
        ["К"] = "Q",
        ["К:"] = "Q:",
        ["М"] = "M",
        ["Н"] = "N",
        ["Т:"] = "T:",
        ["Название"] = "Name",
        ["Количество"] = "Quantity",
        ["Количество (К)"] = "Quantity (Q)",
        ["Масса"] = "Mass",
        ["Масса (М)"] = "Mass (M)",
        ["Номинал"] = "Nominal",
        ["Номинал (Н)"] = "Nominal (N)",
        ["Стоимость (Ст)"] = "Value (V)",
        ["Рабочее время (Рв)"] = "Working time (Wt)",
        ["Рв"] = "Wt",
        ["Работа выполнена"] = "Work done",
        ["Значение"] = "Value",
        ["Поле"] = "Field",
        ["Свойство"] = "Property",
        ["Свойства"] = "Properties",
        ["Свойства операции"] = "Operation properties",
        ["Свойства фазы"] = "Phase properties",
        ["Операция"] = "Operation",
        ["Объект"] = "Object",
        ["Субъект"] = "Subject",
        ["Контрагент"] = "Counterparty",
        ["Тип (раздел баланса)"] = "Type (balance section)",
        ["Фаза"] = "Phase",
        ["Вещество"] = "Substance",
        ["Тип"] = "Type",
        ["Тип:"] = "Type:",
        ["Вид"] = "Kind",
        ["Кем"] = "By whom",
        ["Идентификатор"] = "Identifier",
        ["Измеритель"] = "Measure",
        ["Поступил"] = "Received",
        ["Выбыл"] = "Departed",
        ["Фт"] = "Fm",
        ["Фт:"] = "Fm:",
        ["Формат: штучный, весовой, денежный"] = "Format: piece, weight, money",
        ["Сч"] = "Cm",
        ["Сч:"] = "Cm:",
        ["Вщ"] = "Cx",
        ["Вщ:"] = "Cx:",
        ["Пл"] = "Pl",
        ["Пл:"] = "Pl:",
        // РЕЗЕРВИРОВАНИЕ (решение пользователя, 12.09.2026): «Рз» — reserved.
        ["Рз"] = "Rs",
        ["Рз:"] = "Rs:",
        ["Ст"] = "V",
    };

    /// <summary>
    /// ВСТРОЕННЫЕ ПОЛЯ СИСТЕМЫ — те, чьи имена придумала программа, а не пользователь.
    ///
    /// Только они и переводятся там, где надпись — ИМЯ ПОЛЯ: заголовок столбца таблицы,
    /// строка «Поле» в форме. Общий словарь для этого не годится: в нём лежат обычные русские
    /// слова («Тип», «Масса», «Валюта», «Словарь»), и поле, заведённое пользователем под таким
    /// названием, молча переименовалось бы у него на глазах. Здесь же список закрытый.
    ///
    /// Совпадение имени пользовательского поля с одним из этих — случай редкий и безобидный:
    /// оно и по смыслу то же самое.
    /// </summary>
    public static readonly HashSet<string> Fields = new(System.StringComparer.Ordinal)
    {
        // ПУСТО — И ЭТО РЕШЕНИЕ ПОЛЬЗОВАТЕЛЯ. Имена полей не переводятся ВОВСЕ: ни свои, ни
        // встроенные. Прежде здесь стоял закрытый список встроенных имён («Название»,
        // «Комментарий», «Цена»…), и они переводились, а рядом, в той же шапке, стояли
        // нетронутые имена полей пользователя — «дико смотрится» (его слова).
        //
        // Имя поля — это ДАННЫЕ УЧЁТА, а не надпись Системы: пользователь заводит поля сам,
        // видит их в структуре справочника по-русски и по этим же именам ищет их в отчёте.
        // Переводить половину такого списка — значит показывать одну и ту же таблицу на двух
        // языках сразу.
        //
        // СПИСОК ОСТАВЛЕН ПУСТЫМ, А НЕ УДАЛЁН: через него по-прежнему проходит Lang.Field, и
        // вернуть перевод отдельным именам (если однажды понадобится) — значит просто вписать
        // их сюда. Пометка стороны у фазовых полей («(по приходу)») переводится и без списка:
        // это наше слово, а не имя (см. Lang.Field).
    };
}
