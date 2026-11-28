
namespace AL.ViewModels;

/// <summary>
/// ОДИН ОБЪЕКТ (или одна запись) СТРОКОЙ ТАБЛИЦЫ — то же самое, что показывает форма, но
/// повёрнутое: в форме поля идут сверху вниз, а здесь становятся столбцами.
///
/// ЗАЧЕМ. Вид «Таблица» есть во всех окнах операций, а во вторых окнах «Добавить» и
/// «Актуализировать» его не было: там объект описан набором <see cref="FieldEntry"/>, а не
/// строкой с постоянными столбцами (как <see cref="MergePartRowViewModel"/>), и таблице не из
/// чего было строиться. Набор полей у объектов окна ОДИН И ТОТ ЖЕ (он идёт из справочника),
/// поэтому столбцы берутся по первому объекту, а строки — вот эти.
///
/// ПРАВКА ИДЁТ В ТЕ ЖЕ САМЫЕ ПОЛЯ. Строка не копирует значения, а держит те же
/// <see cref="FieldEntry"/>, что и форма: правка в таблице тут же видна в форме и наоборот,
/// а записывать окну по-прежнему нечего пересобирать.
///
/// <see cref="IFieldRow"/> — чтобы общий механизм ввода (Views.EditFlow) знал, какая ячейка
/// правится: он спрашивает поле по заголовку столбца, и здесь ответ прямой.
/// </summary>
public sealed class FieldTableRow : IFieldRow
{
    public FieldTableRow(IReadOnlyList<FieldEntry> fields) => Fields = fields;

    /// <summary>Поля объекта в том же порядке, в каком их показывает форма.</summary>
    public IReadOnlyList<FieldEntry> Fields { get; }

    /// <summary>
    /// Поле по НОМЕРУ столбца — по нему привязаны ячейки («[3]»). Именно по номеру, а не по
    /// названию: в названиях полей встречаются и стрелки («К↔М»), и скобки, а путь привязки
    /// такие знаки разбирает по-своему. ⚠️ Ссылок из кода нет – только пути привязок (не удалять).
    /// </summary>
    public FieldEntry? this[int index]
        => index >= 0 && index < Fields.Count ? Fields[index] : null;

    /// <inheritdoc />
    public FieldEntry? FieldForColumn(string? columnHeader)
        => columnHeader is null
            ? null
            // Заголовок может быть сокращением («Рв» у «Рабочего времени», см. FieldTable).
            : Fields.FirstOrDefault(f => (f.FieldGroup == ActionPriceFields.Group && columnHeader is "Цена" or "Курс")
                || string.Equals(f.Name, columnHeader, StringComparison.OrdinalIgnoreCase)
                || string.Equals(AL.Data.ObjectStorage.FieldCaption(f.Name), columnHeader, StringComparison.OrdinalIgnoreCase)
                || string.Equals(AL.Views.TraitTooltipConverter.ShortOf(f.Name), columnHeader, StringComparison.OrdinalIgnoreCase));
}
