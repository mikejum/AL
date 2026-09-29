using System;
using AL.Services;

namespace AL.ViewModels;

/// <summary>
/// ОБЩЕЕ ПРАВИЛО (решение пользователя, 06.09.2026): ПОСЛЕ СООБЩЕНИЯ ОБ ОШИБКЕ КУРСОР ВСТАЁТ НА
/// ОШИБОЧНОЕ ЗНАЧЕНИЕ — ячейка открыта на правку, значение выделено. Одного сообщения мало:
/// человек читает его, закрывает и должен искать поле сам.
///
/// Устройство: модель знает, КАКОЕ поле неладно, но не знает, в какой таблице оно показано —
/// это знает окно. Поэтому модель лишь ПРОСИТ (<see cref="Request(FieldEntry)"/>), а ищет поле
/// и открывает ячейку одно общее окно программы (см. <c>FieldFocusBehavior</c> в Views): по
/// всем таблицам на экране, включая ярлыки, которые ещё не показаны. Подключать окна порознь
/// не нужно — достаточно, чтобы модель после сообщения назвала поле.
///
/// Поле называют одним из двух способов:
///   • самим <see cref="FieldEntry"/> — строка формы «Поле/Значение» либо ячейка таблицы, чья
///     строка (<see cref="IFieldRow"/>) отдаёт это поле по заголовку столбца;
///   • строкой таблицы и заголовком столбца (как его видит пользователь) — для таблиц, чьи
///     строки не из полей (справочники, DataRowView).
///
/// Если поле лежит в НЕ ТЕКУЩЕЙ записи формы (форма показывает один объект), модель прежде
/// переключает текущую запись сама: иначе окну искать нечего.
/// </summary>
public static class FieldFocus
{
    /// <summary>Что показать: поле либо строка со столбцом (см. FieldFocus).</summary>
    public sealed record Target(FieldEntry? Field, object? Row, string? Column);

    /// <summary>Просьба окну поставить курсор. Слушает главное окно программы.</summary>
    public static event Action<Target>? Requested;

    /// <summary>
    /// ПРОСЬБА ЕЩЁ НЕ ИСПОЛНЕНА. Окно операции после сообщения строится заново и при загрузке
    /// само ставит курсор — на первую строку верхней таблицы либо на помеченное поле. Пока
    /// висит просьба модели, окну свой курсор ставить не надо: он лишь мелькнёт и уступит
    /// (замечено пользователем: «фокус становится, но соскакивает»). Снимает признак
    /// исполнитель (FieldFocusBehavior) — исполнив просьбу либо отказавшись от неё.
    /// </summary>
    public static bool Pending { get; private set; }

    /// <summary>Исполнитель отчитался: просьбы больше нет.</summary>
    public static void Done() => Pending = false;

    /// <summary>Курсор в это поле (форма либо ячейка строки-IFieldRow).</summary>
    public static void Request(FieldEntry? field)
    {
        if (field is not null)
        {
            Pending = Requested is not null;
            Requested?.Invoke(new Target(field, null, null));
        }
    }

    /// <summary>Курсор в ячейку строки: столбец — по заголовку, как видит пользователь (null — первый правимый).</summary>
    public static void Request(object? row, string? column)
    {
        if (row is not null)
        {
            Pending = Requested is not null;
            Requested?.Invoke(new Target(null, row, column));
        }
    }

    /// <summary>
    /// Сообщение и курсор в поле — одной строкой: «return FieldFocus.Fail(dialog, "…", field)».
    /// Всегда false, чтобы стоять в «return» проверок.
    /// </summary>
    public static bool Fail(IDialogService dialog, string message, FieldEntry? field)
    {
        dialog.ShowMessage(message);
        Request(field);
        return false;
    }

    /// <summary>То же для строки таблицы со столбцом.</summary>
    public static bool Fail(IDialogService dialog, string message, object? row, string? column)
    {
        dialog.ShowMessage(message);
        Request(row, column);
        return false;
    }
}
