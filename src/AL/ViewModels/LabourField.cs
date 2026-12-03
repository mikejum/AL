using AL.Data;
using AL.Services;

namespace AL.ViewModels;

/// <summary>
/// ПОЛЕ «РАБОТА ВЫПОЛНЕНА» — общее для операций 1–9.
///
/// Суть: рабочее время, потраченное НА САМУ ОПЕРАЦИЮ, записывается прямо в ней, а не отдельной
/// операцией «15. Рабочее время». Пользователь вписывает одно число — и это ОДНА СТРОКА В НИЖНЕЙ
/// ТАБЛИЦЕ окна, последняя, за свойствами фаз и операции. Отдельной вкладки у него нет: ради
/// одного числа она вышла бы перегруженной (решение пользователя).
///
/// КУДА УХОДИТ ЧИСЛО: в операцию, параметром `addedWork`. Дальше оно расходится теми же
/// правилами, что и перенесённый труд, — см. комментарии в самих операциях. В «1. Добавить» и
/// «9. Изменить» правило своё: ПОРОВНУ между всеми объектами операции, независимо от их
/// числовых характеристик (решение пользователя) — делить там нечего, объекты равноправны.
/// </summary>
public sealed class LabourField
{
    /// <summary>Название строки в нижней таблице.</summary>
    public const string FieldName = "Работа выполнена";

    /// <summary>
    /// Отказ при пустой строке и включённом принудительном расчёте трудовой стоимости (переводит
    /// сообщение само окно сообщений).
    /// </summary>
    public const string ForcedMessage =
        "Заполните поле «Работа выполнена», указав затраченное на работу время, или снимите галочку в чекбоксе «Принудительный расчет трудовой стоимости» (в Параметрах системы).";

    /// <param name="alwaysVisible">Строка видна всегда, независимо от галочки показа («Выполнить работу»: работа – её смысл).</param>
    public LabourField(bool alwaysVisible = false, string? toolName = null)
    {
        // ПОЛЕ ЖИВЁТ ПО ОБЩЕЙ ГАЛОЧКЕ «Показывать в таблицах поле Рабочего времени» (решение
        // пользователя): у кого труд не считают, тому и строка не нужна. Это верно и для
        // «1. Добавить»: прежде там строка стояла всегда, но пользователь заметил, что при
        // выключенном показе труд всё равно лезет в глаза, — теперь галочка одна на всё.
        Visible = alwaysVisible || UserSettings.Current.ShowWorkTime;

        // ГРУППЫ У ПОЛЯ НЕТ И НОМЕРА СПРАВОЧНОГО ПОЛЯ ТОЖЕ: сбор значений фаз и операции идёт
        // по группе и номеру (см. Collect), и без них это поле в них не попадёт — оно не
        // характеристика, а число самой операции.
        Field = new FieldEntry
        {
            Name = FieldName,
            IsLabour = true,
            Value = string.Empty,
            Highlight = true
        };
        Field.SetLabourTool(new FieldEntry.LabourToolState(toolName ?? LabourTool.DisplayName));
        if (toolName is null)
        {
            Field.SelectLabourTool = (id, name) =>
            {
                SetTool(id, name);
                return true;
            };
        }

        // Единица времени по умолчанию — основная (час); выбор другой единицы действует только в этом окне.
        UnitShow.Refresh();
        var units = UnitShow.Units.Where(u => u.Measure == Measures.Time).ToList();
        if (units.Count > 0)
        {
            Field.TimeUnits = units;
            Field.TimeUnit = units.FirstOrDefault(u => u.IsBase) ?? units[0];
        }

        // ПОКАЗ «СТАНЕТ» ПЕРЕСЧИТЫВАЕТСЯ СРАЗУ: окно обещает те числа, которые запишет
        // операция, а вписанный труд входит в них наравне с прежним. Событие поднимаем
        // своё, чтобы окна не разбирали имя изменившегося свойства у строки таблицы.
        Field.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(FieldEntry.Value))
            {
                Changed?.Invoke();
            }
            else if (e.PropertyName == nameof(FieldEntry.TimeUnit) && Field.TimeUnit is not null)
            {
                Changed?.Invoke();
            }
        };
    }

    /// <summary>
    /// ЧАСЫ ИЗ ВПИСАННОГО (решение пользователя, 09.10.2026): число – в выбранной единице времени, Рв – в часах (основная
    /// единица); округление – как у Рв. Пусто или ошибка ввода – null.
    /// </summary>
    public static double? HoursOf(FieldEntry field)
    {
        var text = (field.Value ?? string.Empty).Trim();
        if (text.Length == 0 || WorkTimeRule.Validate(text, allowNegative: false) is not null || WorkTimeRule.Parse(text) is not double v)
        {
            return null;
        }

        var ratio = field.TimeUnit?.Ratio ?? 1d;
        return ratio == 1d ? v : WorkTimeRule.Round(v * ratio) ?? 0d;
    }

    /// <summary>Вписанное время изменилось (строка отредактирована).</summary>
    public event Action? Changed;

    /// <summary>Строка нижней таблицы (одна).</summary>
    public FieldEntry Field { get; }

    internal bool ToolChanged => Field.LabourToolSelection?.Id is not null;

    public void SetTool(int id, string name)
    {
        Field.SetLabourTool(new FieldEntry.LabourToolState(name, id));
    }

    internal int? ToolId => Field.LabourToolSelection?.Id ?? LabourTool.ObjectId;

    internal IDisposable? UseTool() => ToolChanged ? LabourTool.UseForOperation(ToolId) : null;

    /// <summary>Показывать ли строку.</summary>
    public bool Visible { get; private set; }

    /// <summary>Нижняя таблица окна, в которую строка поставлена (для показа и сокрытия на ходу).</summary>
    private IList<FieldEntry>? _host;
    private int? _defaultOperation;
    private string? _openingDefault;

    /// <summary>Поставить строку ПОСЛЕДНЕЙ в нижнюю таблицу окна.</summary>
    public void AddTo(IList<FieldEntry> fields, int operationNumber, IReferenceRepository? repository = null)
    {
        if (repository is not null)
        {
            if (UserSettings.Current.ForceCostCalculation)
                repository.SetFieldHidden(OperationAction.OwnerTable, FieldName, false);
            Field.IsHidden = repository.IsFieldHidden(OperationAction.OwnerTable, FieldName);
        }
        if (_defaultOperation != operationNumber)
        {
            // При смене режима соединения сохраняем число, которое пользователь уже вписал.
            var useDefault = _defaultOperation is null || Field.Value == _openingDefault;
            _defaultOperation = operationNumber;
            _openingDefault = OperationDefaults.ForLabour(operationNumber);
            if (useDefault)
            {
                Field.Value = _openingDefault;
            }
        }

        // Таблицу запоминаем ВСЕГДА, даже когда строку не ставим: показ могут включить,
        // пока окно открыто (Shift+Ctrl+W), и тогда её надо будет куда-то поставить.
        _host = fields;

        if (Visible)
        {
            fields.Add(Field);
        }
    }

    /// <summary>
    /// ПОКАЗ РАБОЧЕГО ВРЕМЕНИ ПЕРЕКЛЮЧИЛИ, ПОКА ОКНО ОТКРЫТО. Строка появляется последней и
    /// исчезает целиком; ВПИСАННОЕ ЧИСЛО СОХРАНЯЕТСЯ в самом поле — спрятав и снова показав
    /// строку, человек находит его на месте. В запись спрятанное число не идёт: <see cref="Current"/>
    /// и <see cref="TryRead"/> смотрят на <see cref="Visible"/>.
    /// </summary>
    public void SetVisible(bool visible)
    {
        if (visible == Visible || _host is null)
        {
            return;
        }

        Visible = visible;
        if (visible)
        {
            _host.Add(Field);
        }
        else
        {
            _host.Remove(Field);
        }
    }

    /// <summary>
    /// ВПИСАННОЕ ВРЕМЯ ДЛЯ ПОКАЗА: то же число, что уйдёт в запись, но молча — ошибку ввода
    /// здесь не разбираем (её покажет TryRead при нажатии кнопки), а считаем нулём: пока
    /// человек набирает «1,», в подсчёте «Станет» этого «1,» быть не должно.
    /// </summary>
    public double Current
    {
        get
        {
            if (!Visible)
            {
                return 0d;
            }

            return HoursOf(Field) ?? 0d;
        }
    }

    /// <summary>
    /// Прочитать вписанное время. Пусто — ноль (ничего не прибавляем). Ошибку возвращаем
    /// текстом, а само поле помечаем неверным — как во всех прочих окнах.
    /// </summary>
    public bool TryRead(out double added, out string? error)
    {
        added = 0d;
        error = null;
        Field.Invalid = false;

        if (!Visible)
        {
            return true;   // строки нет — и прибавлять нечего
        }

        var text = (Field.Value ?? string.Empty).Trim();
        if (text.Length == 0)
        {
            // ПРИНУДИТЕЛЬНЫЙ РАСЧЁТ ТРУДОВОЙ СТОИМОСТИ (решение пользователя, 30.09.2026): пустая строка
            // не пропускается – труд, вложенный в операцию, должен быть вписан (хотя бы нулём).
            if (UserSettings.Current.ForceCostCalculation)
            {
                error = ForcedMessage;
                Field.Invalid = true;
                return false;
            }

            return true;
        }

        // Отрицательное время здесь запрещено: это ПРИБАВКА к вложенному труду, а «убавить»
        // в ходе операции нечего — для правки итога есть операция «15. Рабочее время».
        error = WorkTimeRule.Validate(text, allowNegative: false);
        if (error is not null)
        {
            Field.Invalid = true;
            return false;
        }

        added = HoursOf(Field) ?? 0d;
        return true;
    }
}
