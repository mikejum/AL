using System.Collections.Generic;
using CommunityToolkit.Mvvm.ComponentModel;

namespace AL.ViewModels;

/// <summary>
/// Одна сторона окна «Актуализировать»: «По расходу» (будущий объект — данные, набитые
/// первоначально; только просмотр) или «По приходу» (новый объект — данные, которыми
/// добавление исправляется; доступны для правки). У каждой стороны своя нижняя таблица
/// (время операции, комментарий, свойства фазы и операции).
/// </summary>
public sealed partial class ActualizeSideViewModel : ObservableObject
{
    public ActualizeSideViewModel(string header, bool isEditable,
        List<FieldEntry> objectFields, List<FieldEntry> bottomFields)
    {
        Header = header;
        IsEditable = isEditable;
        _objectFields = objectFields;
        _bottomFields = bottomFields;
    }

    /// <summary>Подпись ярлыка: «По расходу» / «По приходу».</summary>
    public string Header { get; }

    /// <summary>Можно ли редактировать нижнюю таблицу этой стороны (только «По приходу»).</summary>
    public bool IsEditable { get; }

    /// <summary>Нижняя таблица только для просмотра (по расходу).</summary>
    public bool BottomReadOnly => !IsEditable;

    /// <summary>
    /// Правятся ли числа объекта. Включено у стороны «Было»: там указывается, какую
    /// часть планового объекта актуализировать (остальное остаётся плановым).
    /// </summary>
    public bool ObjectEditable { get; init; }

    /// <summary>Таблица объекта только для просмотра.</summary>
    public bool ObjectReadOnly => !ObjectEditable;

    /// <summary>
    /// СТОРОНА «БЫЛО»: правимые ячейки обводятся ЯНТАРНЫМ, а не зелёным (правило Системы —
    /// см. EditFlow.BeforeBrush: янтарная обводка означает изъятие части объекта, зелёная —
    /// обычную правку). Здесь как раз изъятие: указывается, какую часть планового объекта
    /// актуализировать. Прежде обводка была зелёной, как на прочих сторонах (замечено
    /// пользователем).
    /// </summary>
    public bool BeforeSide { get; init; }

    /// <summary>
    /// Поля объекта: название, свойства, числа, «Пл». Меняется при переходе к другому
    /// объекту — окно актуализирует несколько объектов одной операцией, и навигация
    /// подставляет сюда набор текущего.
    /// </summary>
    [ObservableProperty]
    private List<FieldEntry> _objectFields;

    /// <summary>
    /// Нижняя таблица: время операции, комментарий, свойства фазы (по приходу) и
    /// свойства операции. По расходу — только просмотр, по приходу — правится.
    /// Сторона «Было» показывает данные операции, которой объект был запланирован, —
    /// они свои у каждого объекта и меняются при навигации. Сторона «Стало» одна на
    /// всю операцию и не меняется.
    /// </summary>
    [ObservableProperty]
    private List<FieldEntry> _bottomFields;

    /// <summary>
    /// ВИД: «Форма» (поля сверху вниз) или «Таблица» (объекты строками, поля столбцами) —
    /// как во всех окнах операций. Вид один на обе стороны: ярлыки показывают ОДНУ операцию,
    /// и переключать их порознь значило бы смотреть на одно и то же двумя разными способами.
    /// Поэтому свойство и живёт в окне, а сюда только передаётся (см. ActualizeOperationViewModel).
    /// </summary>
    [ObservableProperty]
    private bool _isFormMode = true;

    /// <summary>Показывать форму (поля одного объекта построчно).</summary>
    public bool ShowsForm => IsFormMode;

    /// <summary>Показывать таблицу (все объекты строками).</summary>
    public bool ShowsTable => !IsFormMode;

    partial void OnIsFormModeChanged(bool value)
    {
        OnPropertyChanged(nameof(ShowsForm));
        OnPropertyChanged(nameof(ShowsTable));
    }

    /// <summary>
    /// Строки таблицы: по строке на объект операции. Держат ТЕ ЖЕ поля, что показывает форма,
    /// поэтому правка видна в обоих видах и пересобирать при переключении нечего.
    /// </summary>
    [ObservableProperty]
    private List<FieldTableRow> _rows = new();
}
