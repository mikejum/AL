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
    public sealed record Target(FieldEntry? Field, object? Row, string? Column, bool Flash = false, bool Error = false);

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

    /// <summary>
    /// ПОКАЗАННОЕ ВМЕСТО СКРЫТОГО (новый интерфейс величин, 05.10.2026): поля измерителей скрыты за «Числом» – просьба о
    /// скрытом поле ставит курсор в «Число». Ссылки слабые: поле живёт, пока живо окно.
    /// </summary>
    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<FieldEntry, FieldEntry> Aliases = new();

    /// <summary>Курсор, просимый для hidden, ставить в shown.</summary>
    public static void Alias(FieldEntry hidden, FieldEntry shown) => Aliases.AddOrUpdate(hidden, shown);
    internal static FieldEntry VisibleField(FieldEntry field)
        => Aliases.TryGetValue(field, out var shown) ? shown : field;

    /// <summary>Курсор в это поле (форма либо ячейка строки-IFieldRow).</summary>
    public static void Request(FieldEntry? field)
    {
        if (field is not null && Aliases.TryGetValue(field, out var shown))
        {
            field = shown;
        }

        if (field is not null)
        {
            Pending = Requested is not null;
            Requested?.Invoke(new Target(field, null, null));
        }
    }

    /// <summary>
    /// Курсор в поле и мигнуть им зелёным – без сообщения (окно «Переместить» после перетаскивания на ярлык при «Принудительном
    /// расчёте себестоимости»: впишите «Работу выполнена»; решение пользователя, 11.10.2026).
    /// </summary>
    public static void RequestWithFlash(FieldEntry? field, bool error = false)
    {
        if (field is not null && Aliases.TryGetValue(field, out var shown))
        {
            field = shown;
        }

        if (field is not null)
        {
            Pending = Requested is not null;
            Requested?.Invoke(new Target(field, null, null, Flash: true, Error: error));
        }
    }

    /// <summary>
    /// Сообщение и курсор в поле — одной строкой: «return FieldFocus.Fail(dialog, "…", field)».
    /// Всегда false, чтобы стоять в «return» проверок.
    /// </summary>
    public static bool Fail(IDialogService dialog, string message, FieldEntry? field)
    {
        dialog.ShowMessage(message);
        RequestWithFlash(field, error: true);
        AL.Views.UiFlash.Error();
        return false;
    }
}
