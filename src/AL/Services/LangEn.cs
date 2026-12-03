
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
        ["Добавить валюту"] = "Add currency",
        ["Валюта «{0}» уже есть."] = "Currency “{0}” already exists.",
        ["Числовые ветви для субъектов, фаз и операций не создаются."] = "Numeric branches cannot be created for subjects, phases or operations.",
        ["Свойства исправления"] = "Correction properties",
        ["Фактические и плановые объекты совместно в действиях не участвуют"] = "Actual and planned objects cannot participate in actions together",
        ["Недопустимый формат для числового поля."] = "Invalid format for a numeric field.",
        ["Число должно быть отрицательным."] = "The number must be negative.",
        ["Итоговая величина не может быть больше исходной."] = "The resulting amount cannot exceed the original amount.",
        ["Итоговая величина должна равняться исходной."] = "The resulting amount must equal the original amount.",
        ["Число не может равняться нулю."] = "The number cannot be zero.",
        ["Требуется целое число."] = "An integer is required.",
        ["Требуется целое число больше нуля."] = "An integer greater than zero is required.",
        ["Требуется целое число больше нуля, но не больше исходного количества."] = "An integer greater than zero and no greater than the original quantity is required.",
        ["Количество не может быть меньше 1."] = "The quantity cannot be less than 1.",
        ["Укажите неотрицательное число."] = "Enter a non-negative number.",
        ["Не заполнено поле."] = "The field is empty.",
        ["Допускается не более двух знаков после запятой."] = "No more than two decimal places are allowed.",
        ["Допускается не более четырех знаков после запятой."] = "No more than four decimal places are allowed.",
        ["Допускается не более {0} знаков после запятой."] = "No more than {0} decimal places are allowed.",
        ["Ошибка округления."] = "Rounding error.",
        ["Недостаток итоговой величины. Увеличьте ее."] = "The resulting amount is insufficient. Increase it.",
        ["Цена не может быть отрицательной."] = "The price cannot be negative.",
        ["Нельзя выплатить больше, чем имеется."] = "You cannot pay out more than is available.",
        ["Нельзя потребить больше, чем имеется."] = "You cannot consume more than is available.",
        ["Нельзя удалить больше, чем имеется."] = "You cannot delete more than is available.",
        ["Обнаружен недостаток запрошенного объекта. Уменьшите его величину до {0} либо укажите будущий момент операции."] = "The requested object is insufficient. Reduce its amount to {0} or specify a future operation time.",
        ["Число должно быть положительным."] = "The number must be positive.",
        ["Укажите число больше нуля."] = "Enter a number greater than zero.",
        // ==================== Разделы и пункты левого меню ====================
        ["Свойства"] = "Properties",
        ["моменту операции (сроку исполнения)"] = "operation time (due date)",
        ["Нельзя передать объект самому себе."] = "You cannot transfer an object to yourself.",
        ["Фаза (приход)"] = "Phase (income)",
        ["Фаза (расход)"] = "Phase (expense)",
        ["Операции (расход)"] = "Operations (expense)",
        ["Свойства операции, по которой объект выбыл (расходная фаза). У невыбывшего объекта значения пусты."] = "Properties of the operation that expended the object (expense phase). Values are empty for objects that have not departed.",
        ["Очистить текущее окно"] = "Clear the current pane",
        ["Нельзя получить объект от самого себя."] = "You cannot receive an object from yourself.",
        ["Единицы измерения"] = "Units of measurement",
        // Подпись раздела в меню; прежняя строка оставлена — под ней идёт глава помощи.
        ["Действия с объектами"] = "Object actions",
        ["на момент поступления (исторические)"] = "at arrival (historical)",
        ["Копировать форму"] = "Copy form",
        ["Нулевой объект"] = "Zero object",
        ["Нулевой объект (Окружающая среда)"] = "Zero object (Environment)",
        ["Нулевой объект не может участвовать в действии \"Изменить\". Снимите выделение."] = "The zero object cannot participate in the \"Modify\" action. Deselect it.",
        [AL.Data.SubjectSide.ObjectActionRefusal] = "The object ‘{0}’ cannot take part in this action.",
        ["Объект «{0}» не может участвовать в этом действии. Если хотите добавить объект, нажмите Ctrl-Ins."] = "The object ‘{0}’ cannot take part in this action. To add an object, press Ctrl+Ins.",
        ["Копировать отчёт"] = "Copy report",
        ["Считать коэффициенты перевода"] = "Apply conversion factors",
        ["на текущий момент (современные)"] = "at the current moment (current)",
        ["Построение отчета прервано пользователем."] = "Report generation was interrupted by the user.",
        ["Доступно при методе подсчета «Брать целиком»"]
            = "Available with the Take whole counting method",
        ["Принять"] = "Accept",
        ["Разделить нулевой"] = "Divide the zero object",
        ["Разделить без нулевого"] = "Divide without the zero object",
        ["Соединить без нулевого"] = "Merge without the zero object",
        ["Соединить с нулевым"] = "Merge with the zero object",
        ["Удалить загруженное извещение?"] = "Delete the loaded notice?",
        ["Извещение уже удалено или по нему оформлено получение."] = "The notice has already been deleted or its receipt has been recorded.",
        ["Соединить"] = "Merge",
        ["Отправить"] = "Send",
        ["Тв"] = "CD",
        ["Тв:"] = "CD:",
        ["Операции с объектами"] = "Object operations",
        ["10. Передать/Получить"] = "10. Give / Receive",
        ["Выбрать для получения"] = "Select for receiving",
        ["Записать получение объекта от выбранного контрагента (Ctrl – пустое окно)"]
            = "Record receipt of an object from the selected counterparty (Ctrl – blank window)",
        ["Операции"] = "Operations",
        ["Отчёты"] = "Reports",
        ["Настройка"] = "Settings",
        ["Действия с объектами (Ctrl+№)"] = "Object actions (Ctrl+No.)",
        ["Отчёты (Ctrl+Shift+№)"] = "Reports (Ctrl+Shift+No.)",
        ["Настройка (Ctrl+Alt+№)"] = "Settings (Ctrl+Alt+No.)",
        ["Сеть построена не полностью, так как выбран предел глубины ({0} уровней)."] = "The network is incomplete: the depth limit ({0} levels) has been reached.",
        ["Глубина трассировки иерархии"] = "Hierarchy tracing depth",
        // Подсказки притушенных пунктов меню (MainViewModel.RefreshAvailability, 26.09.2026).
        ["Пункт станет доступен после добавления первого объекта"] = "The item becomes available after the first object is added",
        ["Пункт станет доступен после появления первого планового объекта"] = "The item becomes available after the first planned object appears",
        ["Добавить"] = "Add",
        ["Добавить место"] = "Add place",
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
        ["Величина вещества известна по составу."] = "The amount of the substance is known from the composition.",
        ["Потребляется только пища. В других случаях используйте действие Передать. Вы уверены, что все выбранные объекты – пища?"] = "Only food is consumed. In other cases use the Transfer action. Are you sure all the selected objects are food?",
        ["Потребляется только пища. Вы уверены, что все выбранные объекты – пища?"] = "Only food is consumed. Are you sure all the selected objects are food?",
        ["Общая величина переименованных веществ сохраняется: последнее число – остаток."] = "The total amount of the renamed substances is kept: the last number is the remainder.",
        ["Разложить на вещества"] = "Break down into substances",
        ["Изменить"] = "Change",
        ["Место хранения"] = "Storage place",
        ["Место"] = "Place",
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
        ["3. Получить от субъекта ({0}) – вписать объект"]
            = "3. Receive from the subject ({0}) – enter the object",
        ["2. Получить от субъекта ({0}) – вписать объект"]
            = "2. Receive from the subject ({0}) – enter the object",
        ["Получить"] = "Receive",
        ["Получаем"] = "We receive",
        ["Обменять"] = "Exchange",
        ["Одолжить"] = "Lend",
        // НАЗВАНИЕ ОПЕРАЦИИ и подсказка, а не заголовок столбца: столбец подписан «Рв»
        // и остаётся русским (см. ParkedColumns).
        ["Рабочее время"] = "Working time",
        ["Трудовое время"] = "Labour time",
        ["Отработать"] = "Log work",   // пункт меню 14 (30.09.2026)
        // Пункты меню (решение пользователя, 03.10.2026).
        ["Отработать самому"] = "Log own work",
        ["Добавить (Пл.+)"] = "Add (Pl.+)",
        ["Изменить (Пл.+)"] = "Change (Pl.+)",
        ["Удалить (Пл.–)"] = "Delete (Pl.–)",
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
        // «20. Одобрить/Отклонить» – пункт меню и его окно (номер отрезает Lang.T).
        ["Одобрить/Отклонить"] = "Approve/Reject",
        ["Документы контрагентов, ожидающие решения"] = "Counterparties' documents awaiting a decision",
        ["Документ «{0} № {1}» принят – ждёт вашего решения (пункт «4. Документы»)."]
            = "Document \"{0} No. {1}\" has been accepted and awaits your decision (item \"4. Documents\").",
        ["Документ «{0} № {1}» принят к сведению."] = "Document \"{0} No. {1}\" has been accepted for information.",
        // Документ более новой версии (DealFormat.NewerVersionMessage, этап 6 «новых измерителей», 02.10.2026).
        ["Документ записан более новой версией программы (формат {0}) – обновите программу."]
            = "The document was written by a newer version of the program (format {0}) – please update the program.",
        // Единица массы в списке решений (DealListViewModel).
        ["кг"] = "kg",
        // НАЗВАНИЯ СДЕЛОК — их показывают «Умолчания», «Детализация», история объекта и журнал
        // операций. Пункта меню у половины из них нет: это взгляд второй стороны на ту же сделку.
        ["Дать в долг"] = "Lend out",
        ["Взять в долг"] = "Borrow",
        ["Получить"] = "Receive",
        ["Получение"] = "Receipt",
        ["Взятие в долг"] = "Borrowing",
        // Коэффициенты перевода измерителей — служебные поля справочника объектов (этап 4 «новых
        // измерителей»: один «К↔М» вместо «К→М»/«М→К» и пары с площадью, объёмом, длиной).
        ["К↔М"] = "Q↔M",
        ["М↔П"] = "M↔A",
        ["К↔П"] = "Q↔A",
        ["М↔О"] = "M↔Vl",
        ["К↔О"] = "Q↔Vl",
        ["М↔Д"] = "M↔L",
        ["К↔Д"] = "Q↔L",
        // Коэффициенты пар «исходный → итоговый» (13.10.2026): ярлыки «Коэффициентов» и «Архива цен».
        ["К↔К"] = "Q↔Q",
        ["Основные"] = "Main",
        ["Итоговый объект"] = "Resulting object",
        ["Зарегистрировано"] = "Registered",
        ["Блок"] = "Block",
        ["Запись"] = "Record",
        ["Выделите запись."] = "Select a record.",
        ["Не удалось прочитать коэффициенты {0}.\n{1}"] = "Could not read the {0} factors.\n{1}",
        ["Добавить коэффициент {0}"] = "Add a {0} factor",
        ["Изменить коэффициент {0}"] = "Edit the {0} factor",
        ["Коэффициент {0} – число больше нуля."] = "The {0} factor is a number greater than zero.",
        ["Удалить коэффициент {0} пары «{1}» → «{2}»?"] = "Delete the {0} factor of the pair \"{1}\" → \"{2}\"?",
        ["Не удалось удалить коэффициент.\n{0}"] = "Could not delete the factor.\n{0}",
        ["Названия «{0}» нет в «Свойствах объектов»."] = "There is no name \"{0}\" in \"Object properties\".",
        ["Исходный и итоговый объекты – одно и то же название."] = "The source and the resulting object are the same name.",
        ["Коэффициент {0} не подходит этой паре: {1} → {2}."] = "The {0} factor does not suit this pair: {1} → {2}.",
        ["формат не известен"] = "format unknown",
        ["Такая пара уже есть (возможно, в обратном порядке) – измените её строку."]
            = "Such a pair already exists (perhaps in reverse order) – edit its row.",
        ["Это не коэффициент пары."] = "This is not a factor of a pair.",
        // Подсказка к сокращению коэффициента: «{0}» – пара полными названиями («Quantity ↔ Mass»).
        ["{0}: сколько единиц другого измерителя пары приходится на единицу собственного измерителя объекта"]
            = "{0}: how many units of the pair's other measure correspond to one unit of the object's own measure",
        ["Служебное свойство: коэффициент перевода «{0}» – сколько единиц другого измерителя пары приходится на единицу собственного измерителя объекта"]
            = "Service property: conversion factor \"{0}\" – how many units of the pair's other measure correspond to one unit of the object's own measure",
        // Приём по документу: формат присланного не совпал с нашим (IncomingRules.Convert).
        ["«{0}» прислан как {1} объект, а у вас он {2}. Чтобы перевести величину, укажите у него в «Свойствах объектов» коэффициент «{3}» (сколько единиц поля «{4}» приходится на единицу поля «{5}») и оформите получение снова."]
            = "\"{0}\" was sent as a {1} object, while in your base it is a {2} one. To convert the amount, set its conversion factor \"{3}\" in \"Object properties\" (how many units of the \"{4}\" field correspond to one unit of the \"{5}\" field) and record the receipt again.",
        ["«{0}»: в извещении это {1} объект, а у вас – {2}; перевод между этими измерителями не предусмотрен. Примите объект под другим названием («Параметры системы» либо индивидуальные настройки контрагента)."]
            = "\"{0}\": in the notice it is a {1} object, while in your base it is a {2} one; no conversion between these measures is provided. Accept the object under another name (\"System parameters\" or the counterparty's individual settings).",
        ["«{0}»: в извещении это {1} объект, а у вас – {2}; количество в другой измеритель однозначно не переводится. Примите объект под другим названием («Параметры системы» либо индивидуальные настройки контрагента)."]
            = "\"{0}\": in the notice it is a {1} object, while in your base it is a {2} one; a quantity cannot be converted into another measure unambiguously. Accept the object under another name (\"System parameters\" or the counterparty's individual settings).",
        ["«{0}»: в извещении это {1} объект, а у вас – {2}; денежный объект в другой измеритель не переводится. Примите объект под другим названием («Параметры системы» либо индивидуальные настройки контрагента)."]
            = "\"{0}\": in the notice it is a {1} object, while in your base it is a {2} one; a money object is not converted into another measure. Accept the object under another name (\"System parameters\" or the counterparty's individual settings).",
        // Слова формата – подстановки сообщений о приёме (Measure.Word).
        ["штучный"] = "piece",
        ["весовой"] = "weight",
        ["денежный"] = "money",
        ["объёмный"] = "volumetric",
        ["протяжённый"] = "linear",
        ["плоский"] = "flat",
        ["абстрактный"] = "abstract",   // абстрактный формат (04.10.2026)
        ["субъектный"] = "subject",   // субъектный формат (05.10.2026)
        // Подсказки к сокращениям в дереве справочника и отчётной иерархии (24.09.2026).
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
        ["1. Отчёты пользователя"] = "1. User reports",
        ["1. Отчёты пользователя: Остатки и обороты"] = "1. User reports: Balances and turnover",
        ["1. Отчёты пользователя: Трассировка"] = "1. User reports: Tracing",
        ["Отчёт с названием «{0}» уже имеется."] = "A report named \"{0}\" already exists.",
        ["Настроить"] = "Set up",
        ["Добавить отчёт"] = "Add report",
        ["Поиск по названию отчёта"] = "Search by report name",
        ["Настроить выделенный отчёт (Ctrl – без привязки к отчёту)"] = "Set up the selected report (Ctrl – without binding to the report)",
        // «Трассировка» – отчёты пользователя и кнопка-список «1. Объекты» (13.10.2026).
        ["Трассировка"] = "Tracing",
        ["Формы"] = "Forms",
        ["Отчёт «{0}» не строится по объектам «{1}»."] = "The report \"{0}\" cannot be built for the objects \"{1}\".",
        ["У ссылки на «Трассировку» нет объектов."] = "The link to \"Tracing\" has no objects.",
        ["объекты"] = "objects",
        ["Объекты для отчёта"] = "Objects for the report",
        ["и ещё {0}"] = "and {0} more",
        ["Поиск по названию"] = "Search by name",
        ["Ячейка"] = "Cell",
        ["Строка"] = "Row",
        ["Столбец"] = "Column",
        ["Отчёт «{0}» не найден."] = "The report \"{0}\" was not found.",
        ["Отчёт «{0}» не строится – откройте его настройку."] = "The report \"{0}\" cannot be built – open its settings.",
        ["Столбца «{0}» в отчёте нет."] = "The report has no column \"{0}\".",
        ["Строки «{0}» в отчёте нет."] = "The report has no row \"{0}\".",
        ["Строк этого уровня в отчёте нет."] = "The report has no rows of this level.",
        ["Показать отчёт «Остатков и оборотов» в половине окна"] = "Show a \"Balances and turnover\" report in half of the window",
        ["Разделение окна: рядом либо одно под другим"] = "Window split: side by side or one above the other",
        ["Обновить ссылки – пересчитать значения из отчётов"] = "Refresh links – recalculate the values from the reports",
        ["Сохранённых отчётов «Остатков и оборотов» нет – сохраните отчёт в его настройке."] = "There are no saved \"Balances and turnover\" reports – save a report in its settings.",
        ["Сюда ссылку не сделать: перетаскивайте ячейку, подпись строки или заголовок столбца с числами."] = "No link can be made from here: drag a cell, a row caption or the header of a column with numbers.",
        ["Сохранить в PDF"] = "Save as PDF",
        ["Сохранить форму в PDF"] = "Save the form as PDF",
        ["Не удалось сохранить файл: {0}"] = "Could not save the file: {0}",
        ["1. Формы"] = "1. Forms",
        ["Форма"] = "Form",
        ["Текст"] = "Text",
        ["Открыть"] = "Open",
        ["Выберите форму."] = "Select a form.",
        ["Добавить форму"] = "Add form",
        ["Удалить форму"] = "Delete form",
        ["Переименовать форму"] = "Rename form",
        ["Поиск по названию формы"] = "Search by form name",
        ["Открыть лист выделенной формы"] = "Open the sheet of the selected form",
        // Просмотр и правка, выделение в отчёте (15.10.2026).
        ["Показать выделенную форму"] = "Show the selected form",
        ["Настроить выделенную форму (Ctrl – новая форма без имени)"] = "Configure the selected form (Ctrl – a new unnamed form)",
        ["Настройка формы"] = "Form settings",
        ["Название формы:"] = "Form name:",
        ["Сохранить форму"] = "Save form",
        ["Убрать"] = "Remove",
        ["Печать"] = "Print",
        ["Не удалось напечатать: {0}"] = "Could not print: {0}",
        ["Строки"] = "Rows",
        ["Столбцы"] = "Columns",
        ["Сюда ссылку не сделать: выделите в отчёте ячейки с числами, строку (подпись строки) или столбец (заголовок)."] = "No link can be made from here: select cells with numbers, a row (its caption) or a column (its header) in the report.",
        ["Вставить текст"] = "Insert text",
        ["Удалить блок"] = "Delete block",
        ["Шрифт"] = "Font",
        ["Размер шрифта"] = "Font size",
        ["Полужирный"] = "Bold",
        ["Курсив"] = "Italic",
        ["Подчёркнутый"] = "Underlined",
        ["По левому краю"] = "Align left",
        ["По центру"] = "Centre",
        ["По правому краю"] = "Align right",
        ["Чёрный"] = "Black",
        ["Серый"] = "Grey",
        ["Малиновый"] = "Crimson",
        ["Красный"] = "Red",
        ["Оранжевый"] = "Orange",
        ["Зелёный"] = "Green",
        ["Синий"] = "Blue",
        ["Фиолетовый"] = "Purple",
        ["Сохранить изменения формы?"] = "Save the form changes?",
        ["Удалить форму «{0}»?"] = "Delete the form \"{0}\"?",
        ["Форма «{0}» уже есть."] = "The form \"{0}\" already exists.",
        ["Форма сохранена только до конца работы программы: файл настроек недоступен."] = "The form is saved only until the program closes: the settings file is unavailable.",
        ["новый отчёт"] = "new report",
        ["Новый отчёт"] = "New report",
        ["Выбрать отчёт трассировки"] = "Choose a tracing report",
        ["Сохранённых отчётов трассировки нет – их заводят в пункте «2. Трассировка»"] = "There are no saved tracing reports – they are created in the \"2. Tracing\" item",
        ["Построить отчёт трассировки «{0}» по выбранному объекту"] = "Build the tracing report \"{0}\" for the selected object",
        ["Отчёт «{0}» уже есть."] = "The report \"{0}\" already exists.",
        ["Составные части"] = "Component parts",
        ["Вещественный состав"] = "Material composition",
        ["История объекта"] = "Object history",
        ["Справочник объектов"] = "Object catalogue",
        ["Справочник субъектов"] = "Subject catalogue",
        ["Справочник фаз"] = "Phase catalogue",
        // «Справочник …» в интерфейсе – «Свойства …» (решение пользователя, 29.09.2026).
        ["Свойства объектов"] = "Object properties",
        ["Свойства субъектов"] = "Subject properties",
        ["Свойства фаз"] = "Phase properties",
        ["Свойства операций"] = "Operation properties",
        ["Связанные таблицы: Фазы"] = "Linked tables: Phases",
        ["Фазы (приход/расход)"] = "Phases (income/expense)",
        ["Значения по умолчанию"] = "Default values",
        ["Умолчания"] = "Defaults",
        ["Умолчания операций"] = "Operation defaults",
        ["Параметры системы"] = "System parameters",
        ["Настройки"] = "Settings",
        // Правила приёма присланного («Параметры системы», индивидуальные настройки контрагента).
        ["При получении объекта с другими свойствами:"] = "On receiving an object with different properties:",
        ["записывать за объектом наши свойства"] = "record our properties for the object",
        ["принимать объект под другим названием"] = "accept the object under a different name",
        ["Создавать новые свойства, указанные в извещениях"] = "Create new properties indicated in notices",
        ["Редактировать свойства операции"] = "Edit operation properties",
        ["О программе"] = "About",

        // ==================== Общие кнопки и действия ====================
        ["ОК"] = "OK",
        ["Отмена"] = "Cancel",
        ["Операция уже отменена."] = "The operation has already been undone.",
        ["Исправить эту операцию невозможно."] = "This operation cannot be edited.",
        ["Отменить эту операцию невозможно. Она либо не подлежит отмене, либо созданные ей объекты взаимодействовали со сторонними объектами."] = "This operation cannot be undone. Either the operation is ineligible for undo, or the objects it created interacted with other objects.",
        ["Отменённые операции, операции отмены и исправления"] = "Undone operations, undo operations and text corrections",
        ["Назад"] = "Back",
        ["Дальше"] = "Next",
        ["Да"] = "Yes",
        ["Нет"] = "No",
        ["Закрыть"] = "Close",
        ["Выбрать"] = "Select",
        ["Сохранить"] = "Save",
        ["Показать"] = "Show",
        ["Выборка по запросу"] = "Loading on request",
        ["Режим фильтрации по требованию"] = "On-demand filtering mode",
        ["Перейти"] = "Go",
        ["Очистить"] = "Clear",
        ["Переименовать"] = "Rename",
        ["Искать"] = "Search",
        ["Искать…"] = "Search…",
        ["Текущие"] = "Current",
        ["Текущие-Выбывшие"] = "Current / departed",
        ["Отбор: текущие, выбывшие"] = "Filter: current, departed",
        ["фактические, плановые"] = "actual, planned",
        ["количество"] = "quantity",
        ["штучный, весовой, денежный, объёмный, протяжённый, плоский"] = "piece, weight, money, volumetric, linear, flat",
        ["Выбывшие"] = "Departed",
        ["Преобразование"] = "Transformation",
        ["Кем выполнено"] = "Performed by",
        ["Все"] = "All",
        ["Прочее"] = "Other",
        ["Выше"] = "Up",
        ["Ниже"] = "Down",
        ["Вверх"] = "Up",
        ["Вниз"] = "Down",
        ["по"] = "to",
        ["с"] = "from",
        ["Сообщение системы"] = "System message",
        ["См. также:"] = "See also:",
        ["Оглавление"] = "Contents",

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
        ["Основная валюта:"] = "Main currency:",
        ["Основную валюту удалить нельзя"] = "The main currency cannot be deleted",
        ["Основную валюту удалить нельзя."] = "The main currency cannot be deleted.",
        ["Удалить валюту"] = "Delete the currency",
        ["Основная валюта (для вычисления отчётов):"] = "Main currency (for calculating reports):",
        ["Валюту «{0}» удалить нельзя: с ней в базе записаны объекты ({1})."] = "The currency “{0}” cannot be deleted: objects are recorded with it in the database ({1}).",
        ["Удалить валюту «{0}» вместе с её единицами измерения?"] = "Delete the currency “{0}” together with its units of measurement?",
        ["У названий {0} (объектов с ними в базе нет) валюта будет снята."] = "The names {0} (no objects with them in the database) will lose the currency.",
        ["Валюта, в которой Система считает стоимость. Новую валюту заводят в «Единицах измерения» (ярлык «Номинал»)"] = "The currency in which the System calculates value. A new currency is created in \"Units of measurement\" (the \"Nominal\" tab)",
        ["Период:"] = "Period:",
        ["Предки"] = "Ancestors",
        ["Потомки"] = "Descendants",
        ["Обороты"] = "Turnover",
        ["Текущий момент"] = "Current moment",
        ["Текущий субъект"] = "Current subject",
        ["Денежному объекту трудовое время не назначается: вложить труд можно в вещь, но не в сумму. Уберите «Работа выполнена» либо добавьте объект другого измерителя."]
            = "Working time is not assigned to a monetary object: labour can be put into a thing, but not into a sum. Remove \"Work done\" or add an object of a different measure.",
        ["Денежному объекту трудовое время не назначается: вложить труд можно в вещь, но не в сумму."]
            = "Working time is not assigned to a monetary object: labour can be put into a thing, but not into a sum.",
        ["Всего {0}, а на остальные части уже приходится {1}. Уменьшите количество или уберите часть. Значение возвращено к прежнему."]
            = "There is {0} in all, while the other parts already account for {1}. Reduce the quantity or remove a part. The value has been restored to the previous one.",
        ["Невозможно выполнить операцию: число частей ({0}) больше количества объекта ({1})."]
            = "The operation cannot be performed: the number of parts ({0}) exceeds the object's quantity ({1}).",
        ["Число на выходе ({0}) не равняется числу на входе ({1}). Внесите исправления."]
            = "The number out ({0}) does not equal the number in ({1}). Make the corrections.",
        ["Архив цен"] = "Price archive",
        ["Архив цен и коэффициентов"] = "Price and conversion factor archive",
        ["Выбор субъекта учитывается при приёме и отправке с участием нулевого объекта"] = "The subject is used for receiving and sending with the zero object selected",
        ["Архив цен в основной валюте"] = "Price archive in the main currency",

        // Значки-сокращения объектов: «Сч» — составной, «Вщ» — сложный, «Пл» — плановый.

        // ==================== Ярлыки окон операций ====================
        ["Было"] = "Before",
        ["Стало"] = "After",
        ["Станет"] = "Will be",
        ["валюта"] = "currency",
        ["Детализация"] = "Breakdown",
        ["Детализация операции"] = "Operation breakdown",
        ["Детализация предыдущей операции"] = "Previous operation breakdown",
        ["Перетащите, чтобы изменить высоту окна"] = "Drag to change the height of the pane",
        ["Детализация следующей операции"] = "Next operation breakdown",
        ["Операция исправления"] = "Correcting operation",
        ["Операция отмены"] = "Undoing operation",
        ["Плановая операция"] = "Planned operation",
        ["Без отмены"] = "No cancellation",
        ["Отмена или исправление"] = "Cancellation or correction",
        ["Отмена:"] = "Undo:",
        ["Отм:"] = "Undo:",
        ["Дейст:"] = "Action:",
        ["Отбор по действию"] = "Filter by action",
        ["Фактическая операция"] = "Actual operation",
        ["Служебные операции"] = "Service operations",
        ["Операции пользователя"] = "User operations",
        ["Выполнено автоматически"] = "Done automatically",
        ["Выполнено «своим»"] = "Done by an \"own\" subject",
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
        ["Кроме обязательств (фактические и плановые без контрагента)"]
            = "Except obligations (actual and planned without a counterparty)",
        ["Не просроченное (всё, кроме просроченных)"] = "Not overdue (everything except overdue)",
        // Отбор «Пл» по знаку (решение пользователя, 03.10.2026).
        ["Положительный"] = "Positive",
        ["Отрицательный"] = "Negative",
        ["Положительный объект (без отрицательных величин)"] = "Positive object (no negative amounts)",
        ["Отрицательный объект (есть величина меньше нуля)"] = "Negative object (has an amount below zero)",
        ["Фактический объект"] = "Actual object",
        ["Кроме денежных (все неденежные)"] = "Except money ones (all non-monetary)",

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
        // Диаграмма отчётов (23.10.2026).
        ["Показать/скрыть диаграмму"] = "Show/hide chart",
        ["Перетащите, чтобы изменить ширину диаграммы"] = "Drag to change the width of the chart",
        ["Ветвь:"] = "Branch:",
        ["Столбец:"] = "Column:",
        ["Вид:"] = "Type:",
        ["Круговая"] = "Pie",
        ["Кольцевая"] = "Donut",
        ["Столбчатая"] = "Bar",
        ["Горизонтальная"] = "Horizontal bar",
        ["кольцевая диаграмма невозможна: все значения нулевые"] = "a donut chart is impossible: all values are zero",
        ["кольцевая диаграмма невозможна: значения разных знаков"] = "a donut chart is impossible: the values have different signs",
        ["Прочие"] = "Others",
        ["значение"] = "value",
        ["значения"] = "values",
        ["значений"] = "values",
        ["Нет данных для диаграммы."] = "No data for the chart.",
        // «5. Формы»: ширины столбцов и диаграммы на листе (23.10.2026)
        ["Перетащите, чтобы изменить ширину столбца"] = "Drag to change the width of the column",
        ["Вставить диаграмму отчёта половины окна"] = "Insert the chart of the report in the half window",
        ["Вид диаграммы"] = "Chart type",
        ["Диаграмма"] = "Chart",
        ["Ветви «{0}» в отчёте нет."] = "There is no branch \"{0}\" in the report.",
        ["Диаграмму не из чего сделать: покажите в половине окна отчёт с числовыми столбцами."]
            = "There is nothing to make a chart from: show a report with numeric columns in the half window.",
        ["нет числовых значений"] = "no numeric values",
        ["не учтено значений «?»"] = "values \"?\" not counted",
        ["не применимо («×»)"] = "not applicable (\"×\")",
        ["круговая диаграмма невозможна: все значения нулевые"] = "a pie chart is impossible: all values are zero",
        ["круговая диаграмма невозможна: значения разных знаков"] = "a pie chart is impossible: the values have different signs",
        ["Развёрнутые"] = "Expanded",
        ["Свёрнутые"] = "Collapsed",
        ["Режим просмотра: таблица, форма"] = "View mode: table, form",
        ["Режим просмотра: таблица, форма, иконки"] = "View mode: table, form, icons",
        ["Иконки"] = "Icons",
        ["Крупные"] = "Large",
        ["Мелкие"] = "Small",
        ["Список"] = "List",
        ["Вид иконок"] = "Icon view",
        ["Число"] = "Number",
        ["Ед. измерения"] = "Unit of measurement",
        ["До исправления"] = "Before correction",
        ["После исправления"] = "After correction",
        ["Единица измерения"] = "Unit of measurement",
        ["Единица измерения времени"] = "Unit of time",   // «Работа выполнена» (09.10.2026)
        ["Перетащите, чтобы изменить высоту окна выбора"] = "Drag to change the height of the selection table",   // граница таблиц (09.10.2026)
        ["Единицы времени"] = "Units of time",   // значок ярлыка «Время» (09.10.2026)
        ["Пользовательский измеритель"] = "User measure",   // значок ярлыка числового поля (09.10.2026)
        ["Картинка объекта"] = "Object picture",
        ["Масштаб"] = "Zoom",
        ["Вписать"] = "Fit",
        ["Картинка заполняет круг – по центру"] = "The picture fills the circle – centred",
        ["Колёсико мыши или ползунок – масштаб, перетаскивание мышью – что окажется в круге. В иконку попадёт то, что внутри круга."] = "Mouse wheel or slider – zoom; drag with the mouse – what ends up in the circle. The icon gets what is inside the circle.",
        ["Картинки"] = "Pictures",
        ["Работа с базой"] = "Database management",
        ["Объекты и операции"] = "Objects and operations",
        ["Раздел"] = "Section",
        ["Очистка"] = "Clear",
        ["Экспорт"] = "Export",
        ["Импорт"] = "Import",
        ["Выбрать картинку (или перетащить файл на иконку)"] = "Choose a picture (or drag a file onto the icon)",
        ["Копировать картинку (Ctrl+C)"] = "Copy the picture (Ctrl+C)",
        ["Вставить картинку (Ctrl+V)"] = "Paste the picture (Ctrl+V)",
        ["Очистить иконку (картинка удаляется из папки pics)"] = "Clear the icon (the picture is deleted from the pics folder)",
        ["Это картинка самого объекта."] = "This is the object's own picture.",
        ["Картинки «{0}» уже нет в папке pics."] = "The picture of \"{0}\" is no longer in the pics folder.",
        ["У «{0}» уже есть картинка. Заменить её?"] = "\"{0}\" already has a picture. Replace it?",
        ["Очистить иконку «{0}»? Картинка будет удалена из папки pics."] = "Clear the icon of \"{0}\"? The picture will be deleted from the pics folder.",
        ["Не удалось записать картинку."] = "Could not write the picture.",
        ["Не удалось прочитать картинку «{0}»."] = "Could not read the picture \"{0}\".",
        ["В буфере обмена нет картинки."] = "There is no picture on the clipboard.",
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
        ["Выбрать субъекта из «Свойств субъектов»"] = "Select a subject from “Subject properties”",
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
        ["Вычислять (в операциях) Вещественный состав и Составные части для множественных объектов:"]
            = "Compute (in operations) the material composition and the component parts of multiple objects:",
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
        ["Отбор: штучный, весовой, денежный, объёмный, протяжённый, плоский"] = "Filter: piece, weight, money, volumetric, linear, flat",
        ["Отбор: элементарный, составной"] = "Filter: elementary, composite",

        // ==================== Отчёт «Остатки и обороты» ====================
        ["Что показывать?"] = "What to show?",
        ["Какие обороты?"] = "Which turnover?",
        ["Остатки (итоги) на начало периода"] = "Balances (totals) at the start of the period",
        ["Остатки (итоги) на конец периода"] = "Balances (totals) at the end of the period",
        ["Считать обороты нарастающим итогом"] = "Cumulative turnover",
        ["Числовые измерители"] = "Numeric measures",
        ["Числовые поля"] = "Numeric fields",
        // Числовые поля «Свойств» и пользовательские измерители отчёта (решение пользователя, 05.10.2026).
        ["Пользовательские измерители"] = "User measures",
        ["Добавить числовое поле"] = "Add a numeric field",
        ["Добавить поле: текстовое, числовое или ссылку на субъект"] = "Add a field: text, numeric or a link to a subject",
        ["Текстовое поле"] = "Text field",
        ["Числовое поле"] = "Numeric field",
        ["Ссылка на субъекта"] = "Link to a subject",
        ["Ссылка на субъекта доступна в разделах «Объекты», «Субъекты», «Фазы» и «Операции»."] = "A subject link is available in Objects, Subjects, Phases and Operations.",
        ["** - ссылка на субъекта"] = "** - link to a subject",
        ["* – числовое поле"] = "* – numeric field",
        ["* – числовое поле; ** – поле ссылок на субъекта"] = "* – numeric field; ** – field linking to a subject",
        // «Прибыль/Убыток» в «Остатках и оборотах» (11.10.2026).
        ["Прибыль/Убыток"] = "Profit/Loss",
        ["Прибыль/Убыток (прирост Тр), время"] = "Profit/Loss (Lr increase), time",
        ["П/У"] = "P/L",
        // «Число одноименных объектов (куч)» в «Остатках и оборотах» (12.10.2026).
        ["Число объектов"] = "Number of objects",
        ["Чо"] = "No",
        ["Число одноименных объектов (куч)"] = "Number of same-name objects (heaps)",
        ["Одно название – один объект, независимо от прочего (куч, количества, плана, резерва)"] = "One name – one object, regardless of anything else (heaps, quantity, plan, reserve)",
        ["Прирост Труда за промежуток: Труд на конец минус Труд на начало (только обороты)"] = "Growth of labour over the interval: labour at the end minus labour at the start (turnover only)",
        // Заставка (11.10.2026; текст пользователя).
        ["Система естественного учета"] = "Natural accounting system",
        ["версия от {0}"] = "version of {0}",
        ["Числовое поле заводится только в зависимой ветви: выберите поле (например, «Название») и добавьте числовое поле под ним."]
            = "A numeric field can only be added in a dependent branch: select a field (e.g. «Name») and add the numeric field under it.",
        ["Введите число: целое или дробное (запятая или точка), не более 4 знаков после запятой; допускается минус."]
            = "Enter a number: whole or fractional (comma or dot), at most 4 decimal places; a minus sign is allowed.",
        ["Нечисловые параметры"] = "Non-numeric parameters",
        ["Вычисления и интерфейс"] = "Calculations and interface",
        ["Прочее"] = "Other",
        ["Отчётная иерархия (столбцы)"] = "Report hierarchy (columns)",
        ["Отчётная иерархия (строки)"] = "Report hierarchy (rows)",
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
        ["Цена на текущий момент (современная Ст1)"] = "Price as of now (current, Ст1)",
        ["Не показывать ветви с пустым значением (Shift+Пробел)"] = "Do not show branches with an empty value (Shift+Space)",
        ["Ветвь со значением [Пусто] не показывается вместе со всем, что ниже. Shift+Пробел – та же галочка, но из окна отчёта"]
            = "A branch with the value [Empty] is not shown together with everything below it. Shift+Space – the same tick, but from the report window",
        ["Не показывать нули (Shift+0)"] = "Do not show zeros (Shift+0)",
        ["Нулевое значение выводится пустотой; сама строка остаётся. Shift+0 – та же галочка, но из окна отчёта"]
            = "A zero value is shown as blank; the row itself remains. Shift+0 – the same checkbox, from the report window",
        ["Не показывать строки и столбцы с нулевыми значениями (Ctrl+0)"]
            = "Hide rows and columns with zero values (Ctrl+0)",
        ["Слишком много пустых строк и(или) столбцов. Включен режим "
            + "«Не показывать строки и столбцы с нулевыми значениями»."]
            = "Too many empty rows and/or columns. The mode "
              + "\"Hide rows and columns with zero values\" has been turned on.",
        ["Не показывать строки с пустым значением ни в одном текстовом столбце (Ctrl+Пробел)"]
            = "Hide rows with an empty value in every text column (Ctrl+Space)",
        ["Ctrl+0 – та же галочка, но из окна отчёта"] = "Ctrl+0 – the same checkbox, from the report window",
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
        ["Высчитывать цену автоматически"] = "Compute the price automatically",
        ["Высчитывать коэффициенты перевода автоматически"] = "Compute conversion factors automatically",
        ["Импортировать базу из файла"] = "Import database from file",
        ["Импортировать базу"] = "Import database",
        ["Импорт базы из файла *.accdb (Access); прежняя база сохраняется под другим именем"] = "Import a database from an *.accdb (Access) file; the previous database is kept under another name",
        ["Вычислять стоимость с учётом потраченного трудового времени"]
            = "Compute value taking the working time spent into account",
        ["Включить резервирование"] = "Enable reservation",
        ["Показывать в таблицах поле Трудового времени (Ctrl+Shift+W)"]
            = "Show the Labour time field in tables (Ctrl+Shift+W)",
        ["Принудительный расчет трудовой стоимости"] = "Forced labour cost calculation",
        // Показ объёма, длины, площади (этап 5 «новых измерителей», 02.10.2026).
        ["Показывать в таблицах поля:"] = "Show fields in tables:",
        // Переоценка в «Свойствах объектов» (30.09.2026).
        ["Процент переоценки: плюс – дороже, минус – дешевле"] = "Revaluation percentage: plus – dearer, minus – cheaper",
        ["Переоценить выделенные объекты на указанный процент"] = "Revalue the selected objects by the given percentage",
        ["Переоценить выделенные объекты?"] = "Revalue the selected objects?",
        ["Удалить запись?"] = "Delete the record?",
        ["Удалить выделенные записи?"] = "Delete the selected records?",
        ["Удаление"] = "Deletion",
        ["Переоценка"] = "Revaluation",
        ["Укажите процент переоценки числом (например, 10 или -5)."] = "Enter the revaluation percentage as a number (for example, 10 or -5).",
        ["Процент переоценки равен нулю – цены не изменятся."] = "The revaluation percentage is zero – prices will not change.",
        ["Уменьшить цену можно меньше чем на 100 %: иначе она станет нулевой или отрицательной."]
            = "A price can be reduced by less than 100 %: otherwise it would become zero or negative.",
        ["Выделите объекты, которые нужно переоценить."] = "Select the objects to revalue.",
        ["У выделенных объектов цена не задана – переоценивать нечего."] = "The selected objects have no price – there is nothing to revalue.",
        ["Заполните поле «Работа выполнена», указав затраченное на работу время, или снимите галочку в чекбоксе «Принудительный расчет трудовой стоимости» (в Параметрах системы)."]
            = "Fill in the “Work done” field with the time spent on the work, or clear the “Forced labour cost calculation” check box (in System parameters).",
        ["Показывать значки объектов и операций (неосновные типы) в столбцах:"]
            = "Show object and operation icons (secondary types) in the columns:",
        ["Обмениваться извещениями с «чужими»"] = "Exchange notices with foreign counterparties",
        ["Обмениваться извещениями с субъектом"]
            = "Exchange notices with this subject",
        ["Показывать/не показывать фазы или стороны сделки (приход, расход) на одном уровне"]
            = "Show / hide phases or deal parties (income, expense) on one level",
        ["Насколько глубоко разворачивать «Историю объекта» и «Вложенность» (1–50)"]
            = "How deep to expand “Object history” and “Nesting” (1–50)",
        ["Цена трудового времени за единицу:"] = "Price of one unit of labour time:",
        ["В основной валюте. Денежное значение: не более четырёх знаков после запятой"]
            = "In the main currency. A money value: at most four decimal places",
        ["Не пользуйтесь настройками, если не понимаете их смысла!"]
            = "Do not use these settings unless you understand what they mean!",
        ["Очистить базу"] = "Clear the database",
        ["Полная очистка базы, за исключением служебных полей и значений (необратимо)"]
            = "Complete clearing of the database, except service fields and values (irreversible)",
        ["Экспорт базы в файл *.accdb (Access)"] = "Export the database to an *.accdb (Access) file",
        ["Экспортировать базу в файл"] = "Export the database to a file",
        ["Экспортировать базу"] = "Export database",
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
        ["Выбрать из словаря валют. Новую валюту заводят в словаре выше"]
            = "Choose from the currency dictionary. A new currency is created in the dictionary above",
        ["системный – по часам компьютера"] = "system – by the computer clock",
        ["произвольный – задаётся вручную"] = "custom – set by hand",

        // ==================== Сообщения, встроенные в разметку ====================
        ["Вещественный состав определить не удалось: поиск не дошёл ни до одного простого элементарного объекта."]
            = "The material composition could not be determined: the search reached no simple elementary object.",
        ["Количество определить невозможно: на пути встретилось разделение объекта, а при нём доли вещественных частей по кускам не прослеживаются."]
            = "The quantity cannot be determined: an object division occurred along the way, and the shares of material parts across the pieces cannot be traced through it.",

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
        ["Трассировка работает с одним объектом."] = "Tracing works with a single object.",
        ["Выберите операцию."] = "Select an operation.",
        ["Выберите отчёт."] = "Select a report.",
        ["Вы действительно хотите удалить выбранные отчеты?"] = "Do you really want to delete the selected reports?",
        ["Удалить отчёт «{0}»?"] = "Delete the report \"{0}\"?",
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
        ["Выберите хотя бы одно числовое поле (количество, масса, номинал, объём, длина, площадь, трудовое время, прибыль/убыток, износ, стоимость или себестоимость)."]
            = "Select at least one numeric field (quantity, mass, nominal, volume, length, area, labour time, profit/loss, wear, value or cost price).",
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
        ["Получить объекты можно только от «чужого» контрагента или работника. Для получения от «своего» сделайте его текущим и передайте объекты."]
            = "Objects can be received only from a \"foreign\" counterparty or a worker. To receive from an \"own\" one, make it current and transfer the objects.",
        ["Взять объекты в долг можно только у «чужого» контрагента или работника."]
            = "Objects can be borrowed only from a \"foreign\" counterparty or a worker.",
        ["Обмен и одалживание между «своими» невозможны: между «своими» – только передача и получение."]
            = "Exchange and lending between \"own\" subjects are not possible: between \"own\" subjects there is only transfer and receipt.",
        // «15. Выплата зарплаты» (30.09.2026).
        ["Выплата зарплаты"] = "Salary payment",
        ["Выбрать деньги"] = "Select money",
        ["Выбрать для выплаты"] = "Select for payment",
        ["Перейти к выбору объектов, на которые относится трудовое время (без выбора денег или с Ctrl – работа без оплаты)"]
            = "Go to choosing the objects the work time is attributed to (without money, or with Ctrl – unpaid work)",
        ["Выплатить зарплату"] = "Pay salary",
        ["Выбрать объекты, над которыми трудился"] = "Select the objects worked on by",
        ["Укажите цену Рв в основной валюте"] = "Specify the work price in the main currency",
        ["Цена трудового времени – положительное число."] = "The labour time price is a positive number.",
        ["Выбрать для начисления Рв"] = "Select for work time",
        ["Перейти к выплате зарплаты работнику"] = "Go to paying the worker's salary",
        ["Выплатить"] = "Pay",
        ["Деньги"] = "Money",
        ["Объекты, на которые относится трудовое время"] = "Objects the labour time is assigned to",
        ["Выбрать работника"] = "Select a worker",
        ["Выберите работника."] = "Select a worker.",
        ["Работник: {0}"] = "Worker: {0}",
        ["Работников нет. Заведите их в «Настройка → Свойства субъектов», ярлык «Работники»."]
            = "There are no workers. Enter them in \"Settings → Subject properties\", the \"Workers\" tab.",
        ["Выберите объекты, на которые относится трудовое время."] = "Select the objects the labour time is assigned to.",
        ["Прибавка трудового времени: {0} (цена Рв пользователя {1})"] = "Labour time added: {0} (user's work price {1})",
        ["; трудозатраты работника: {0} по цене {1}"] = "; worker's labour input: {0} at the price of {1}",
        ["У работника не указана «Цена Рв» – трудовое время не начисляется."]
            = "The worker has no \"Work price\" – work time is not added.",
        ["Трудовое время не начисляется."] = "Labour time is not added.",
        ["Выплатить без начисления трудового времени?"] = "Pay without adding labour time?",
        // «17. Потребить» (05.10.2026).
        ["Потребить"] = "Consume",
        ["Потребление"] = "Consumption",
        ["Переименование отчёта"] = "Renaming the report",
        ["Актуализировать обязательства"] = "Actualize obligations",
        ["Актуализировать необязательства"] = "Actualize non-obligations",
        ["Потребленное время – труд, принятый объектом как предметом"] = "Consumed time – labour received by the object as a subject of labour",
        ["Отработанное время – труд, отданный объектом как орудием"] = "Spent time – labour given by the object as a tool",
        ["Начислить труд"] = "Accrue labour",
        ["Начисление труда"] = "Labour accrual",
        ["Потребитель:"] = "Consumer:",
        ["Выбрать потребителя"] = "Select the consumer",
        ["Выберите потребителя."] = "Select the consumer.",
        ["Выбрать для потребления"] = "Select for consumption",
        ["Перейти к потреблению выбранных объектов"] = "Go to consuming the selected objects",
        ["Потребить объект"] = "Consume the object",
        ["Потребить объекты"] = "Consume the objects",
        ["Не удалось потребить объекты."] = "Failed to consume the objects.",
        ["Потребителем может быть только свой субъект или работник."] = "The consumer can only be an own subject or a worker.",
        // «16. Начислить амортизацию» и отбор «Рз» «О»/«Н» (01.10.2026).
        ["Начислить амортизацию"] = "Accrue depreciation",
        ["Выбрать орудие труда"] = "Select a tool",
        ["Перейти к выбору периода и объектов, на которые относится амортизация"] = "Go to selecting the period and the objects the depreciation is assigned to",
        ["Выбрать объекты, на которые отнести Рв"] = "Select the objects to assign the work time to",
        ["Перейти к начислению амортизации"] = "Go to accruing depreciation",
        ["Начислить"] = "Accrue",
        ["Период (вкл.):"] = "Period (incl.):",
        ["Вы выбрали объект, зарезервированный необязательством. Операция с ним может привести к отмене резервирования и удалению необязательства. Продолжить?"]
            = "You have selected an object reserved by a non-obligation. An operation with it may cancel the reservation and delete the non-obligation. Continue?",
        ["Удаление необязательства при утере резерва"] = "Deleting a non-obligation when the reservation is lost",
        ["Удаление необязательства, когда зарезервированная под него вещь утратила резерв"] = "Deleting a non-obligation when the thing reserved for it has lost the reservation",
        ["[Авто. Резерв утрачен – необязательство удалено]"] = "[Auto. Reservation lost – non-obligation deleted]",
        ["Укажите цену в основной валюте"] = "Specify the price in the main currency",
        ["* – для денег указывается также валюта"] = "* – for money the currency is also specified",
        ["** – для субъектов указывается цена 1 часа работы."] = "** – for subjects the price of 1 hour of work is specified.",
        ["Цена – неотрицательное число."] = "The price is a non-negative number.",
        ["на конец отчётного периода (исторические)"] = "at the end of the reporting period (historical)",
        ["за {0} – {1}"] = "for {0} – {1}",
        ["Амортизация считается у объектов, зарезервированных необязательством. Включите резервирование в «Параметрах системы»."] = "Depreciation is calculated for objects reserved by a non-obligation. Turn reservation on in \"System parameters\".",
        ["Поместите в нижнюю таблицу или выделите орудие труда."] = "Put a tool into the lower table or select it.",
        ["Амортизация начисляется по одному орудию труда: выберите один объект."] = "Depreciation is accrued for one tool: select one object.",
        ["Орудие труда – фактический объект, зарезервированный необязательством."] = "A tool is an actual object reserved by a non-obligation.",
        ["Укажите период: начало раньше конца, формат ДД-ММ-ГГГГ ЧЧ:ММ."] = "Specify the period: the start before the end, format DD-MM-YYYY HH:MM.",
        ["Поместите в нижнюю таблицу или выделите объекты, на которые относится трудовое время."] = "Put the objects the labour time is assigned to into the lower table or select them.",
        ["Один и тот же объект нельзя и амортизировать, и отнести на него трудовое время."] = "The same object cannot be both depreciated and given the labour time.",
        ["Амортизацию посчитать не удалось."] = "Depreciation could not be calculated.",
        ["Амортизацию начислить невозможно: за выбранный период износ орудия труда не прирос."] = "Depreciation cannot be accrued: the tool's wear did not grow over the selected period.",
        ["Амортизацию начислить невозможно: не указана цена орудия труда."] = "Depreciation cannot be accrued: the tool's price is not specified.",
        ["Амортизацию начислить невозможно: орудие труда поступило позже указанного срока."] = "Depreciation cannot be accrued: the tool arrived later than the specified period.",
        ["Амортизацию начислить невозможно: орудие труда полностью самортизировало."] = "Depreciation cannot be accrued: the tool is fully depreciated.",
        ["Орудие труда не найдено."] = "The tool was not found.",
        ["Орудие труда не зарезервировано необязательством – амортизация не начисляется."] = "The tool is not reserved by a non-obligation – no depreciation is accrued.",
        ["Не указана цена трудового времени пользователя."] = "The user's labour time price is not specified.",
        ["Амортизация начисляется за прошедшее: «Момент операции» не позже момента регистрации."] = "Depreciation is accrued for the past: the \"Operation moment\" is not later than the registration moment.",
        ["Трудовое время не начисляется: амортизация за период меньше единицы Рв."] = "Labour time is not added: the depreciation for the period is less than one labour time unit.",
        ["Не удалось начислить амортизацию.\n{0}"] = "Failed to accrue depreciation.\n{0}",
        ["Зарезервировано обязательством"] = "Reserved by an obligation",
        ["Зарезервировано необязательством"] = "Reserved by a non-obligation",
        ["свободные, зарезервированные обязательством, необязательством, любым основанием"] = "free, reserved by an obligation, by a non-obligation, on any basis",
        ["[Начислили амортизацию]"] = "[Accrued depreciation]",
        // Группы субъектов (30.09.2026).
        ["Свои"] = "Own",
        ["Чужие"] = "Foreign",
        ["Работники"] = "Workers",
        ["Цена Рв"] = "Work price",
        ["Текущим субъектом можно сделать только своего – за чужого и работника учёт ведётся не в этой базе."]
            = "Only an own subject can be made current – foreign subjects and workers are not accounted in this database.",
        ["Чужой субъект: его учёт ведётся в его базе. Текущим субъектом его сделать нельзя"]
            = "Foreign subject: accounted in its own database. It cannot be made current",
        ["Работник: операции с ним – как с чужим, без извещений. Текущим субъектом его сделать нельзя"]
            = "Worker: operations as with a foreign subject, without notices. It cannot be made current",
        ["Цена трудового времени – число не меньше нуля."] = "The labour time price is a number not less than zero.",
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
        ["Допсправочник валют ещё не заведён. Создайте зависимую ветвь у поля «Название» в структуре «Свойств объектов»."]
            = "The currency sub-catalogue has not been created yet. Add a dependent branch to the \u00abНазвание\u00bb field in the “Object properties” structure.",
        ["Это вещество попало в объект из нескольких источников – одной операции у него нет. Посмотрите его в режиме дерева: там каждое вхождение показано отдельно."]
            = "This substance came into the object from several sources – it has no single operation. Look at it in tree mode: there every occurrence is shown separately.",
        ["У объекта отсутствуют части."] = "The object has no parts.",
        ["У объекта не может остаться меньше двух частей."] = "An object cannot be left with fewer than two parts.",
        ["У каждой части должно быть название."] = "Every part must have a name.",
        ["Количество каждой части должно быть не меньше 1."] = "The quantity of each part must be at least 1.",
        ["Масса должна быть положительной."] = "The mass must be positive.",
        // Новые измерители (этап 3): остаток «Разложить» в измерителе исходного объекта.
        ["Объём должен быть положительным."] = "The volume must be positive.",
        ["Длина должна быть положительной."] = "The length must be positive.",
        ["Площадь должна быть положительной."] = "The area must be positive.",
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
        ["Укажите объём остатка: он выходит в измерителе исходного объекта."]
            = "State the volume of the remainder: it comes out in the measure of the source object.",
        ["Укажите длину остатка: он выходит в измерителе исходного объекта."]
            = "State the length of the remainder: it comes out in the measure of the source object.",
        ["Укажите площадь остатка: он выходит в измерителе исходного объекта."]
            = "State the area of the remainder: it comes out in the measure of the source object.",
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
        ["Трудовое время не изменено: записывать нечего."]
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
        ["Для трудового времени не допускаются плановые операции. Укажите момент операции не позже момента регистрации."]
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
        ["Операция невозможна: для отрицательного планового объекта доступны «Удалить», «Изменить» и «Актуализировать»."]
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
        ["Вы изменили пользовательское свойство. Поправить в «Свойствах объектов»? В противном случае изменение будет проигнорировано."]
            = "You have changed a user property. Correct it in “Object properties”? Otherwise the change will be ignored.",
        ["Вы пытаетесь сохранить уже существующий объект с иными свойствами. Это действие доступно лишь из «Свойств объектов»."]
            = "You are trying to save an already existing object with different properties. This is only possible from “Object properties”.",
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
        ["Удалить все данные и настройки? Останется только субъект «Я сам», служебные поля и умолчания, также элементы, указанные в Параметрах. Действие необратимо."]
            = "Delete all data and settings? Only the subject “Myself”, the service fields and defaults, as well as the items specified in the Parameters, will remain. The action is irreversible.",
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
        ["Основную единицу удалить нельзя"] = "The base unit cannot be deleted",
        ["Текущая единица (по умолчанию):"] = "Current unit (default):",
        ["Основная единица (для записи в базу):"] = "Base unit (stored in the database):",
        ["Текущая единица (по умолчанию)"] = "Current unit (default)",   // подсказки рамок значков (09.10.2026)
        ["Основная единица (для записи в базу)"] = "Base unit (stored in the database)",
        // Подсказки запертых величин «Было» (05.10.2026).
        ["Объект в одном экземпляре берётся только целиком. Часть можно получить через «Разрезать»."] = "A single-piece object is taken only as a whole. A part can be obtained through \"Cut into parts\".",
        ["Составной объект в одном экземпляре берётся только целиком. Часть можно получить через «Разрезать» или «Разобрать»."] = "A single-piece composite object is taken only as a whole. A part can be obtained through \"Cut into parts\" or \"Disassemble\".",
        ["У составного объекта часть берётся только целыми штуками – масса и прочие величины уходят в той же доле."] = "A part of a composite object is taken only in whole pieces – the mass and other values go in the same proportion.",
        ["Помощь"] = "Help",
        ["Помощь: {0}"] = "Help: {0}",
        ["№ операции"] = "Operation no.",
        ["Зарегистрирована"] = "Registered",
        ["Рабочее время – труд, вложенный в объект"] = "Working time – the labour put into the object",
        ["Трудовое время – труд, вложенный в объект (плюс) либо отданный им как орудием (минус)"] = "Labour time – the labour put into the object (plus) or given by it as a tool (minus)",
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
        ["Выбрать объекты"] = "Select objects",
        ["В первом окне выбираются орудия, во втором – предметы. Вы уверены, что выбрали правильно?"] =
            "In the first window the tools are selected, in the second – the objects of labour. Are you sure you have chosen correctly?",
        ["Для орудия нужно указать предполагаемую (будущую) дату выбытия."] = "For a tool, enter its expected (future) departure date.",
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
        ["Тип объекта: штучный, весовой, денежный, объёмный, протяжённый, плоский"] = "Object type: piece, weight, money, volumetric, linear, flat",
        ["Тип (кем создан): пользователем, Системой, контрагентом"]
            = "Type (who created it): by the user, by the System, by the counterparty",
        ["Планирование: фактическая, плановая"] = "Planning: actual, planned",
        ["Планирование: фактический, обязательство, плановый не обязательство"]
            = "Planning: actual, obligation, planned but not an obligation",

        // ==================== Заголовки формы добавления ====================
        ["2. Добавить объекты"] = "2. Add objects",
        ["2. Удалить объекты"] = "2. Delete objects",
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
        ["Выбрать из справочника: Добавить (Пл.+)"] = "Select from the catalogue: Add (Pl.+)",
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
        // Окна выбора действий (07.10.2026).
        ["Действия"] = "Actions",
        ["Блоки"] = "Blocks",
        ["Выбрать шаблон"] = "Select a template",
        ["При принудительном расчете трудовой стоимости (Параметры системы) вы должны ввести все необходимые данные."] =
            "With forced labour cost calculation (System parameters) you must enter all the necessary data.",
        ["Выбрать операцию"] = "Select an operation",
        ["Выбрать документ"] = "Select a document",
        // «Отчёты» – окна выбора (07.10.2026).
        ["Выбрать субъекта"] = "Select a subject",
        ["Выбрать объект (отчёты)"] = "Select an object (reports)",
        ["Список:"] = "List:",
        ["Какие объекты показывать – текущие на момент отбора или плановые или все вместе с выбывшими"] = "Which objects to show – current at the filter moment, planned, or all including departed ones",
        ["Пункт доступен при включённом обмене извещениями с «чужими» (Параметры системы)"]
            = "The item is available when notices are exchanged with foreign counterparties (System parameters)",
        ["Выбрать действие"] = "Choose an action",
        ["Выбранному действию субъект не нужен"] = "The selected action does not need a subject",
        ["Работник"] = "Worker",
        ["Потребитель"] = "Consumer",
        ["Связанный"] = "Linked",
        ["(без связи)"] = "(no link)",
        ["Связанные"] = "Linked",
        ["Контрагент:"] = "Counterparty:",
        ["Работник:"] = "Worker:",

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
        ["Свойства операций и фаз – по участникам"] = "Operation and phase properties – by participant",
        ["2. Общие параметры отчета"] = "2. General report parameters",
        ["3. Настроить отчетную иерархию"] = "3. Set up the report hierarchy",
        ["Остатки-обороты"] = "Balances and turnover",

        // ==================== Подсказки кнопок ====================
        ["Соединить выбранные объекты (не менее двух) в один"]
            = "Join the selected objects (at least two) into one",
        ["Разрезать выбранный объект на части"] = "Cut the selected object into parts",
        ["Разделить выбранный объект на части по количеству"]
            = "Divide the selected object into parts by quantity",
        ["Разложить выбранный объект на начальные"] = "Break the selected object down into its originals",
        ["Изменить числовые поля выбранных объектов"] = "Change the numeric fields of the selected objects",
        ["Записать трудовое время, вложенное в выбранные объекты"]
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
        ["штучный, весовой, денежный, объёмный, протяжённый, плоский, кроме денежных"] = "piece, weight, money, volumetric, linear, flat, except money",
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
        ["Отношения"] = "Relations",
        ["Субъект по обязательству (остатки)"] = "The subject of an obligation (balances)",
        ["Субъект, от которого получено (обороты)"] = "The subject from whom it was received (turnover)",
        ["Субъект, которому передано (обороты)"] = "The subject to whom it was transferred (turnover)",
        ["Субъект, который потребил (обороты)"] = "The subject who consumed it (turnover)",
        ["Орудие, которым обработан объект (акт «Начислить труд»)"] = "The tool the object was worked with (\"Accrue labour\" act)",
        ["Предмет, обработанный объектом (акт «Начислить труд»)"] = "The object of labour the object worked on (\"Accrue labour\" act)",
        ["Орудия (труд)"] = "Tools (labour)",
        ["Предметы (труд)"] = "Objects of labour (labour)",
        ["Операции (выбытие)"] = "Operations (departure)",
        ["Операция, по которой объект выбыл"] = "The operation by which the object departed",
        ["Вещи"] = "Things",
        ["Типаж"] = "Category",
        ["Связано"] = "Linked",
        ["Предмет"] = "Object of labour",
        ["Субъект, связанный с объектом ссылкой"] = "The subject linked to the object by the link",
        ["Служебное"] = "Service",
        ["Служебные"] = "Service fields",
        ["Единица, в которой строится отчёт"] = "The unit the report is built in",
        ["Цены и коэффициенты"] = "Prices and factors",
        ["Коэффициенты"] = "Factors",
        ["Момент регистрации выбытия объекта не может быть раньше момента регистрации его поступления (принятия к учету). Восстановите момент регистрации в Параметрах учета."] =
            "The object's departure registration time cannot precede its arrival (recognition) registration time. Restore the registration time in Accounting Parameters.",
        ["Момент удаления планового объекта не может быть раньше момента регистрации его поступления (принятия к учету)."] =
            "The planned object's deletion time cannot precede its arrival (recognition) registration time.",
        ["Запрещается удаление плановых объектов будущей датой. Если вы хотите актуализировать плановый объект или изменить срок его исполнения, используйте действие «Изменить»."] =
            "Planned objects cannot be deleted at a future date. To actualize a planned object or change its due date, use the Change action.",
        ["«Название» выбирается на вкладке «Свойства», в ветви «Объекты»."] = "\"Name\" is chosen on the \"Properties\" tab, in the \"Objects\" branch.",
        ["Здесь только служебные поля: ветви не добавляются."] = "Only service fields here: branches are not added.",
        ["Объекты"] = "Objects",
        ["Документы"] = "Documents",
        ["История"] = "History",
        ["Фазы (расход)"] = "Phases (expense)",
        ["Фазы (приход)"] = "Phases (income)",
        ["Периоды"] = "Periods",

        // ==================== Заголовки, собираемые из кусков ====================
        ["Добавить {0} в справочник"] = "Add {0} to the catalogue",
        ["Добавить субъекта «{0}» в справочник"] = "Add a \"{0}\" subject to the catalogue",
        ["Свой"] = "Own",
        ["Чужой"] = "Foreign",
        ["{0}.1. Добавить {1} в справочник"] = "{0}.1. Add {1} to the catalogue",
        ["Изменить свойства {0}"] = "Change the properties of {0}",
        ["{0}.2. Изменить свойства {1}"] = "{0}.2. Change the properties of {1}",
        ["Свойства (поля): {0}"] = "Properties (fields): {0}",
        ["{0}. Свойства {1} (поля)"] = "{0}. Properties of {1} (fields)",
        ["2. Одолжить контрагенту «{0}»"] = "2. Lend to the counterparty “{0}”",
        ["2. Получить от контрагента «{0}»"] = "2. Receive from the counterparty “{0}”",
        ["2. Получить (в рамках обмена) от контрагента «{0}»"] = "2. Receive (as part of the exchange) from the counterparty “{0}”",
        ["3. Выбрать объекты для передачи контрагенту «{0}»"] = "3. Select objects to hand over to the counterparty “{0}”",
        ["4. Передать (в рамках обмена) контрагенту «{0}»"] = "4. Hand over (as part of the exchange) to the counterparty “{0}”",
        ["2. Передать (в рамках обмена) контрагенту «{0}»"] = "2. Hand over (as part of the exchange) to the counterparty “{0}”",
        ["3. Получить (в рамках обмена) от контрагента «{0}»"] = "3. Receive (as part of the exchange) from the counterparty “{0}”",
        ["2. Передать контрагенту «{0}»"] = "2. Hand over to the counterparty “{0}”",
        ["3. Обменяться с контрагентом «{0}»"] = "3. Exchange with the counterparty “{0}”",
        // ОБМЕН С ЧУЖИМ — ЭТО ПРЕДЛОЖЕНИЕ: вещи не двигаются, пока он не ответит.
        ["2. Выбрать объекты для обмена с контрагентом «{0}»"]
            = "2. Select the objects to exchange with “{0}”",
        ["Выбрать объекты контрагента «{0}» (получение)"]
            = "Select the objects of “{0}” (receiving)",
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
        // Отчёт «Амортизация объекта» (03.10.2026): начислено с объекта и на объект.
        ["Амортизация объекта"] = "Object depreciation",
        ["Амортизация объекта № {0}"] = "Depreciation of object no. {0}",
        ["Амортизация объекта: {0}"] = "Depreciation of the object: {0}",
        ["Начислено с объекта"] = "Accrued from the object",
        ["Начислено на объект"] = "Accrued to the object",
        ["Предметы труда"] = "Objects of labour",
        ["Орудия труда"] = "Tools",
        ["Сумма"] = "Amount",
        ["Поиск по названиям"] = "Search by names",
        ["Показать амортизацию выбранного объекта"] = "Show the depreciation of the selected object",
        ["Амортизация ни с объекта, ни на объект не начислялась."]
            = "No depreciation has been accrued either from or to the object.",
        ["Не удалось определить амортизацию объекта.\n{0}"]
            = "The depreciation of the object could not be determined.\n{0}",
        ["По текущий момент"] = "Up to the current moment",
        ["Детализация: {0} → {1}"] = "Breakdown: {0} → {1}",
        // Отчёт «Себестоимость» (04.10.2026).
        ["Себестоимость"] = "Cost",
        ["Статья:"] = "Item:",
        ["Отбор по статье"] = "Filter by item",
        ["Работа без оплаты"] = "Unpaid work",
        ["При плановой передаче трудовое время записывается на зарезервированный под неё объект, а такого нет. Очистите поле «Работа выполнена»."]
            = "In a planned transfer the work time is recorded on the object reserved for it, and there is none. Clear the \"Work done\" field.",
        ["Не выбраны ни деньги для выплаты, ни объекты. Выберите объекты, над которыми трудился работник (без денег работа считается бесплатной), либо вернитесь и выберите деньги."]
            = "Neither money to pay nor objects are selected. Select the objects the worker worked on (without money the work is unpaid), or go back and select money.",
        ["Операция записана, но трудовое время не отнесено на полученное.\n{0}"] = "The operation is recorded, but the labour time was not attributed to what was received.\n{0}",
        ["Себестоимость: {0}"] = "Cost: {0}",
        ["Себестоимость № {0}"] = "Cost no. {0}",
        ["Статья"] = "Item",
        ["Источник"] = "Source",
        ["Итого"] = "Total",
        ["Получено от поставщиков"] = "Received from suppliers",
        ["Добавлено"] = "Added",
        ["Зарплата работников"] = "Workers' salary",
        ["Отработано своими"] = "Worked by own",
        ["Отдельные записи выбранной строки"] = "Individual records of the selected row",
        ["Поиск по статьям и источникам"] = "Search by items and sources",
        ["Показать себестоимость выбранного объекта"] = "Show the cost of the selected object",
        ["Не удалось определить себестоимость объекта.\n{0}"] = "The object cost could not be determined.\n{0}",
        ["Себестоимость не определена: ни поступлений, ни добавлений, ни работы, ни амортизации."]
            = "The cost cannot be determined: no receipts, additions, work or depreciation.",
        // Отчёты «Отработано субъектом» и «Отработано на объекте» (04.10.2026; прежде – один «Выполненная работа»).
        ["Выполненная работа"] = "Work done",
        ["Отработано субъектом"] = "Worked by the subject",
        ["Отработано на объекте"] = "Worked on the object",
        ["Изготовитель"] = "Maker",
        ["Чужого субъекта выбрать нельзя. Выберите работника или своего субъекта."]
            = "A foreign subject cannot be selected. Select a worker or your own subject.",
        ["Показать работу, выполненную на выбранном объекте"] = "Show the work done on the selected object",
        ["Выполненных работ не найдено."] = "No work done has been found.",
        ["Не удалось определить выполненную работу.\n{0}"] = "The work done could not be determined.\n{0}",
        ["Начислено"] = "Accrued",
        ["Отдельные начисления выбранной строки"] = "Individual accruals of the selected row",
        ["Отдельные поступления от выбранного поставщика"] = "Individual receipts from the selected supplier",
        ["Извещение отсутствует. Извещения в Системе выписываются только при обмене извещениями с «чужими» контрагентами."]
            = "There is no notice. Notices are issued in the System only when notices are exchanged with \"foreign\" counterparties.",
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
        ["Трассировка отрицательного объекта не выполняется."] = "Tracing is not performed for a negative object.",
        ["4. Передать (в рамках обмена)"] = "4. Hand over (as part of the exchange)",
        ["2. Передать (в рамках обмена)"] = "2. Hand over (as part of the exchange)",
        ["2. Передать"] = "2. Hand over",
        ["3. Обменяться"] = "3. Exchange",
        ["2. Одолжить"] = "2. Lend",
        ["3. Взять в долг – срок возврата"] = "3. Borrow – return date",
        ["2. Одолжить – вписать объект"] = "2. Lend – enter an object",
        ["2. Взять в долг – вписать объект"] = "2. Borrow – enter an object",
        ["3. Получить (в рамках обмена)"] = "3. Receive (as part of the exchange)",
        ["2. Получить (в рамках обмена)"] = "2. Receive (as part of the exchange)",
        ["2. Получить – вписать объект"] = "2. Receive – enter an object",
        ["2. Получить"] = "2. Receive",
        ["3. Обменяться – вписать объекты"] = "3. Exchange – enter objects",
        ["Выбрать объекты для получения"] = "Select objects to receive",
        ["3. Выбрать объекты для передачи"] = "3. Select objects to hand over",
        ["исполнитель Субъект"] = "performed by the subject",
        ["исполнитель Система"] = "performed by the System",
        ["исполнитель Контрагент"] = "performed by the counterparty",
        ["Автосоединение"] = "Auto-merge",
        ["(показано не полностью)"] = "(not shown in full)",
        ["4. Остатки и обороты ({0})"] = "4. Balances and turnover ({0})",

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
        ["Кроме субъектных"] = "Except subjects",   // 05.10.2026
        ["Кроме субъектных (все, кроме людей)"] = "Except subjects (all but people)",
        ["Кроме субъектных и денежных"] = "Except subjects and money",   // 09.10.2026
        ["Кроме субъектных и абстрактных"] = "Except subjects and abstract",   // 09.10.2026
        ["Кроме денежных, абстрактных и субъектных"] = "Except money, abstract and subjects",
        ["Кроме абстрактных и денежных"] = "Except abstract and money",
        ["Кроме абстрактных"] = "Except abstract",
        ["Кроме субъектных и денежных (все, кроме людей и денег)"] = "Except subjects and money (all but people and money)",
        ["Деньги потребить нельзя: их тратят, передавая («Передать/Получить»)."] = "Money cannot be consumed: it is spent by transferring (\"Give/Receive\").",
        ["Чужой субъект потребителем быть не может: потребитель – только свой субъект или работник."] = "A foreign subject cannot be a consumer: only an own subject or a worker can.",
        ["Потребить: Создать отрицательный плановый объект"] = "Consume: Create a negative planned object",
        ["Потребить: Создать отрицательные плановые объекты"] = "Consume: Create negative planned objects",
        ["Фактический"] = "Actual",
        ["Плановый"] = "Planned",
        ["Кроме обязательств"] = "Except obligations",
        ["Необязательство"] = "Non-obligation",
        ["Актуализировать объекты"] = "Actualize objects",

        // ==================== Ярлыки и заголовки справочника фаз ====================
        ["По приходу"] = "By income",
        ["По расходу"] = "By expense",
        ["Свойства фаз – {0}"] = "Phase properties – {0}",
        ["Добавить свойство фазы (по приходу)"] = "Add a phase property (by income)",
        ["Добавить свойство фазы (по расходу)"] = "Add a phase property (by expense)",
        ["Изменить свойство фазы (по приходу)"] = "Change a phase property (by income)",
        ["Изменить свойство фазы (по расходу)"] = "Change a phase property (by expense)",

        // ==================== Заголовки настройки отчёта ====================
        ["2. Общие параметры отчета ({0})"] = "2. General report parameters ({0})",
        ["3. Настроить отчетную иерархию ({0})"] = "3. Set up the report hierarchy ({0})",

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
        ["[Пусто]"] = "[Empty]",
        ["Фаза (связка): {0} ⇄ {1}"] = "Phase (link): {0} ⇄ {1}",
        ["Стороны (связка): {0} ⇄ {1}"] = "Parties (link): {0} ⇄ {1}",
        ["Связка: {0} ⇄ {1}"] = "Link: {0} ⇄ {1}",
        ["[Текущий субъект]"] = "[Current subject]",
        ["[Выбранный объект]"] = "[Selected object]",
        ["[Выбранный субъект]"] = "[Selected subject]",
        ["По отношениям с субъектами"] = "By relationships with subjects",
        ["Отношение с субъектом"] = "Relationship with subject",
        ["Для обхода по отношениям выберите объект-субъект."] = "Select a subject object to trace by relationships.",
        ["Добавьте «Отправители», «Получатели» или «Потребители» в условия забора данных."] = "Add Senders, Recipients or Consumers to the data collection conditions.",
        ["Ничего не найдено."] = "Nothing found.",
        ["Период"] = "Period",
        ["Стоимость"] = "Value",

        // ==================== Обмен с контрагентами (сетевая версия) ====================
        // Окно «Корреспонденция» и сообщения о выгрузке документов.
        // ПЕРЕВОДИМ ЗАГОЛОВКИ И ЯРЛЫКИ, А НЕ НАЗВАНИЯ ПОЛЕЙ И КНОПОК (решение пользователя, и
        // это общий порядок словаря): имена столбцов «Документ», «Отправитель», «Получатель»,
        // «Момент», «Файл» и надписи кнопок остаются русскими — как остаются ими
        // столбцы в списках объектов (см. «отложенные переводы» ниже).
        // ИЗВЕЩЕНИЯ (решение пользователя, 12.10.2026; прежде – документооборот сделок).
        ["Извещения"] = "Notices",
        ["Архив извещений"] = "Notice archive",
        ["Оформить получение"] = "Record the receipt",
        ["Записать получение объектов по извещению (окно «Получить»)"] = "Record the receipt of objects under the notice (the \"Receive\" window)",
        ["Входящие и исходящие извещения, архив"] = "Incoming and outgoing notices, archive",
        ["Посмотреть извещение"] = "View the notice",
        ["Открыть извещение (полученное – оформить получение)"] = "Open the notice (a received one – record the receipt)",
        ["Просмотреть извещение"] = "View the notice text",
        ["Удалить файл"] = "Delete the file",
        ["Перейти к операциям, записанным по извещению"] = "Go to the operations recorded under the notice",
        ["Принять выбранные извещения. Исходящие принимать не нужно – они уже записаны"] = "Accept the selected notices. Outgoing ones need not be accepted – they are already recorded",
        ["Загружать входящие извещения автоматически"] = "Load incoming notices automatically",
        ["Удалять отчеты «Остатки и обороты» при очистке базы"] = "Delete \"Balances and turnover\" reports when clearing the database",
        ["Удалять отчеты «Трассировка» при очистке базы"] = "Delete \"Tracing\" reports when clearing the database",
        ["Удалять «Формы» при очистке базы"] = "Delete \"Forms\" when clearing the database",
        ["Восстановить"] = "Restore",
        ["Восстановить отчеты по умолчанию"] = "Restore default reports",
        ["Вернуть отчеты, поставляемые с программой, в исходный вид; прочие отчеты не меняются"] = "Return the reports supplied with the program to their original form; other reports are not changed",
        ["Вернуть отчеты по умолчанию в исходный вид? Их изменения будут потеряны, прочие отчеты не изменятся."] = "Return the default reports to their original form? Their changes will be lost, other reports will not change.",
        ["Отчеты по умолчанию"] = "Default reports",
        ["Файл отчетов по умолчанию не найден."] = "The default reports file was not found.",
        ["Отчеты по умолчанию восстановлены: {0}."] = "Default reports restored: {0}.",
        ["Показывать/не показывать служебные операции (Ctrl+Shift+S)"] = "Show/hide service operations (Ctrl+Shift+S)",
        ["Заменить пользовательские картинки для иконок картинками по умолчанию"] = "Replace user icon pictures with the default pictures",
        ["Извещение № {0} записано в папку исходящих: {1}. Передайте файл контрагенту."] = "Notice No. {0} has been written to the outgoing folder: {1}. Pass the file to the counterparty.",
        ["Извещение № {0} от {1} уже загружено."] = "Notice No. {0} from {1} has already been loaded.",
        ["Извещение № {0} от {1} принято – получение по нему можно оформить в пункте «3. Извещения»."] = "Notice No. {0} from {1} has been accepted – the receipt under it can be recorded in the \"3. Notices\" item.",
        ["Отправитель «{0}» в «Свойствах субъектов» не найден – заведите его и загрузите извещение снова."] = "The sender \"{0}\" was not found in \"Subject properties\" – enter him and load the notice again.",
        ["«{0}»: в извещении указано {1} ({2}), а у вас это {3} объект – впишите {4}."] = "\"{0}\": the notice gives {1} ({2}), but for you it is a {3} object – enter {4}.",
        ["Извещение № {0}"] = "Notice No. {0}",
        ["Входящие"] = "Incoming",
        ["Исходящие"] = "Outgoing",
        ["Операция передачи"] = "Transfer operation",
        // «6. Шаблоны» и «Сохранить как шаблон» (22.10.2026)
        ["Шаблоны"] = "Templates",
        ["Повторить записанную операцию"] = "Repeat a recorded operation",
        ["Перейти к операции шаблона"] = "Go to the template's operation",
        ["Страница «Операции» не найдена."] = "The \"Operations\" page was not found.",
        ["Шаблон"] = "Template",
        ["Сохранить как шаблон"] = "Save as template",
        ["Название шаблона: после записи операции её можно будет повторить кнопкой «Шаблоны» в «1. Объекты»"] = "Template name: after the operation is recorded it can be repeated with the \"Templates\" button in \"1. Objects\"",
        ["Удалить шаблон"] = "Delete template",
        ["Переименовать шаблон"] = "Rename template",
        ["Копировать шаблон"] = "Copy template",
        ["Простой шаблон"] = "Simple template",
        ["Составной шаблон"] = "Composite template",
        ["Объединить в составной шаблон"] = "Combine into a composite template",
        ["Добавить шаблоны"] = "Add templates",
        ["Выбрать шаблоны"] = "Select templates",
        ["Сохранить составной шаблон как"] = "Save composite template as",
        ["Сохранить шаблон"] = "Save template",
        ["Перезаписать шаблон или записать новый"] = "Overwrite an existing template or save a new one",
        ["Составной шаблон не может выбрать сам себя."] = "A composite template cannot include itself.",
        ["Введите название шаблона."] = "Enter a template name.",
        ["Добавьте в список хотя бы один шаблон."] = "Add at least one template to the list.",
        ["Шаблон «{0}» не найден."] = "The template \"{0}\" was not found.",
        ["Шаблон «{0}» уже существует. Выберите другое название."] = "The template \"{0}\" already exists. Choose a different name.",
        ["Отчет, который вы удаляете, входит в составной: {0}. Удалить составной отчет?"] = "The report you are deleting is included in the composite report: {0}. Delete the composite report?",
        ["Поиск по названию шаблона"] = "Search by template name",
        ["Повторить"] = "Repeat",
        ["Повторить выделенный шаблон"] = "Repeat the selected template",
        ["Выберите шаблон."] = "Select a template.",
        ["Удалить шаблон «{0}»?"] = "Delete the template \"{0}\"?",
        ["Удалить выбранные шаблоны?"] = "Delete the selected templates?",
        ["Шаблон с названием «{0}» уже имеется."] = "A template named \"{0}\" already exists.",
        ["Перезаписать шаблон?"] = "Overwrite the template?",
        ["Шаблон «{0}» не сохранён: {1}"] = "The template \"{0}\" was not saved: {1}",
        ["Шаблон «{0}» не будет сохранён: {1}"] = "The template \"{0}\" will not be saved: {1}",
        ["Отсутствуют необходимые исходные объекты."] = "The required source objects are missing.",
        ["Повтор операции «{0}» не предусмотрен."] = "Repeating the operation \"{0}\" is not provided for.",
        ["Повтор операции «{0}» пока не сделан: он появится на следующем этапе."] = "Repeating the operation \"{0}\" is not done yet: it will appear at the next stage.",
        ["Операция шаблона не найдена."] = "The template's operation was not found.",
        ["Потребитель шаблона не найден."] = "The template's consumer was not found.",
        ["Контрагент шаблона не найден."] = "The template's counterparty was not found.",
        ["В операции шаблона нет добавленных объектов."] = "The template's operation has no added objects.",
        // Регистрация в Системе и контроль базы (24.10.2026).
        ["Войти в Систему"] = "Log in to the System",
        ["Зарегистрироваться и войти в Систему"] = "Register and log in to the System",
        ["Войти"] = "Log in",
        ["Покинуть Систему"] = "Leave the System",
        ["Закрыть программу"] = "Close the program",
        ["Неверный пароль."] = "Wrong password.",
        ["Укажите логин."] = "Enter a login.",
        ["Зарегистрировать нового оператора?"] = "Register a new operator?",
        ["Логин – от 1 до 255 знаков."] = "A login is 1 to 255 characters.",
        ["Текст не может превышать 255 символов."] = "Text cannot exceed 255 characters.",
        ["Оператор:"] = "Operator:",
        ["Оператор – кто записал объект"] = "Operator – who recorded the object",
        ["Зафиксировано внешнее изменение базы."] = "An external change of the database has been detected.",
        ["Журнал изменений базы"] = "Database change log",
        ["Сообщение"] = "Message",
        ["Примечание"] = "Note",
        ["Внешних изменений базы не зафиксировано."] = "No external changes of the database have been detected.",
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
        ["Сс:"] = "SL:",
        ["Не связано"] = "Not linked",
        ["Связь с субъектом"] = "Subject link",
        ["Сб:"] = "BI:",
        ["Сб"] = "BI",
        ["статья баланса"] = "balance item",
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
        // Новые измерители (этап 2, 27.09.2026). «V» занято стоимостью (Value) — объём кратко «Vl».
        ["О"] = "Vl",
        ["Д"] = "L",
        ["П"] = "A",
        ["Объём"] = "Volume",
        ["Объём (О)"] = "Volume (Vl)",
        ["Длина"] = "Length",
        ["Длина (Д)"] = "Length (L)",
        ["Площадь"] = "Area",
        ["Время"] = "Time",   // ярлык «Единиц измерения» (09.10.2026)
        // Флажки показа в «Параметрах системы» с горячими клавишами (03.10.2026).
        ["Площадь (П)"] = "Area (A)",
        ["Объёмный"] = "Volumetric",
        ["Протяжённый"] = "Linear",
        ["Плоский"] = "Flat",
        ["Объёмный объект"] = "Volumetric object",
        ["Объёмный объект (учёт по объёму)"] = "Volumetric object (counted by volume)",
        ["Протяжённый объект"] = "Linear object",
        ["Протяжённый объект (учёт по длине)"] = "Linear object (counted by length)",
        ["Плоский объект"] = "Flat object",
        ["Плоский объект (учёт по площади)"] = "Flat object (counted by area)",
        ["Абстрактный"] = "Abstract",
        ["Абстрактный объект"] = "Abstract object",
        ["Абстрактный объект (учёт по количеству)"] = "Abstract object (counted by quantity)",
        ["Субъектный"] = "Subject",
        ["Объект-субъект"] = "Subject object",
        ["Объект-субъект (учёт по количеству)"] = "Subject object (counted by quantity)",
        ["Стоимость (Ст)"] = "Value (V)",
        ["Рабочее время (Рв)"] = "Working time (Wt)",
        ["Трудовое время (Труд)"] = "Labour time (Lt)",
        ["Труд"] = "Lt",
        ["Рв"] = "Wt",
        // Накопители Труда (14.10.2026).
        ["Труд, время"] = "Labour, time",
        ["Трудовой результат (Тр = Пв – Ов), время"] = "Labour result (Lr = Ct – St), time",
        ["Тр"] = "Lr",   // сокращение Труда в отчётах (21.10.2026)   // подпись «Остатков и оборотов» (14.10.2026)
        ["Пв"] = "Ct",
        ["Ов"] = "St",
        ["Потребленное время"] = "Consumed time",
        ["Отработанное время"] = "Spent time",
        ["Потребленное время (Пв)"] = "Consumed time (Ct)",
        ["Отработанное время (Ов)"] = "Spent time (St)",
        ["Труд: потребленное время (Пв) минус отработанное (Ов)"] = "Labour: consumed time (Ct) minus spent time (St)",
        ["Труд, принятый объектом как предметом труда (только накапливается)"] = "Labour taken in by the object as a subject of labour (only accumulates)",
        ["Труд, отданный объектом как орудием труда (только накапливается)"] = "Labour given by the object as a tool (only accumulates)",
        // «Выполнить работу» (08.10.2026).
        ["Выбрать орудия"] = "Select tools",
        ["Выбрать деньги для выплаты работникам"] = "Select money to pay workers",
        ["Выбрать предметы труда"] = "Select objects of labour",
        ["Выбрать предметы"] = "Select objects",
        ["Выполнить работу"] = "Perform work",
        ["Переместить"] = "Move",
        ["Выполнить"] = "Perform",
        ["Орудия"] = "Tools",
        ["Предметы"] = "Objects",
        ["Рассчитать автоматически"] = "Calculate automatically",
        ["Рв неживых орудий – амортизация за период, делённая на цену Рв"]
            = "Wt of non-living tools – the depreciation for the period divided by the Wt price",
        ["Укажите срок выбытия орудий (резервирование)"] = "Specify the departure term of the tools (reservation)",
        ["Выплата зарплаты работникам"] = "Salary payment to workers",
        ["Срок выбытия"] = "Departure term",
        ["Орудие"] = "Tool",
        ["Орудие:"] = "Tool:",
        ["Выбранные объекты не подходят для действия «Соединить». Нельзя соединять между собой и с другими объектами, кроме нулевого, объекты:\nа) абстрактные,\nб) субъектные,\nв) денежные,\nг) отрицательные,\nд) обязательства."]
            = "The selected objects are not suitable for the Join action. The following objects cannot be joined with each other or with other objects, except the zero object:\na) abstract objects,\nb) subject objects,\nc) monetary objects,\nd) negative objects,\ne) obligations.",
        ["Орудие – по умолчанию текущий субъект"] = "Tool – the current subject by default",
        ["Далее"] = "Next",
        ["Перейти к выбору предметов труда"] = "Go to selecting the objects of labour",
        ["Перейти к начислению трудового времени"] = "Go to assigning labour time",
        ["(орудие «{0}»)"] = "(tool \"{0}\")",
        ["Износ"] = "Wear",
        ["Износ (Из)"] = "Wear (Wr)",
        ["Из"] = "Wr",
        ["Амортизация"] = "Depreciation",
        ["Амортизация (Ам)"] = "Depreciation (Dp)",
        ["Амортизация (Ов, за исключением начисленного по субъектам)"] = "Depreciation (Ws, except what is accrued on subjects)",
        ["Стоимость, валюта (Ст)"] = "Value, currency (V)",
        ["Износ, % (Из)"] = "Wear, % (Wr)",
        ["Укажите период: начало раньше конца."] = "Specify the period: the start before the end.",
        ["«{0}»: амортизация уже начислена за весь период по текущий момент."] = "\"{0}\": depreciation has already been accrued for the whole period up to the current moment.",
        ["Ам"] = "Dp",
        ["Вычислять стоимость за минусом износа (остаточную)"] = "Compute value net of wear (residual)",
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
        ["Раздел баланса"] = "Balance section",
        ["Статья баланса"] = "Balance item",
        ["Операторы"] = "Operators",   // служебная ветвь (регистрация, 24.10.2026)
        ["Логин"] = "Login",
        ["Пароль"] = "Password",
        ["Товары"] = "Goods",
        ["Нематериальные активы"] = "Intangible assets",
        ["Запасы"] = "Stocks",
        ["Потребители"] = "Consumers",
        ["Нельзя использовать"] = "Not to be used",
        ["Орудия потребления"] = "Consumption tools",
        ["Предметы потребления"] = "Consumption items",
        ["Денежные средства"] = "Cash",
        ["Все предметы"] = "All items",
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
        ["Формат: штучный, весовой, денежный, объёмный, протяжённый, плоский, абстрактный, субъектный"] = "Format: piece, weight, money, volumetric, linear, flat, abstract, subject",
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
        ["Сс"] = "Cc",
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
