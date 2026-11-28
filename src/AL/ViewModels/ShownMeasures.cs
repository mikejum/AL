using System.Collections.ObjectModel;
using AL.Data;
using AL.Services;
using CommunityToolkit.Mvvm.ComponentModel;

namespace AL.ViewModels;

/// <summary>
/// ПОКАЗЫВАЕМЫЕ ИЗМЕРИТЕЛИ ОКНА ОПЕРАЦИИ (этап 5 «новых измерителей», 02.10.2026; правило – см.
/// <see cref="MeasureDisplay"/>): О, Д, П видны, если показ включён либо величина есть у кого-то
/// из участников операции. Окно задаёт участников (<see cref="Update"/>) – столбцы таблиц
/// привязаны к <see cref="Volume"/>, <see cref="Length"/>, <see cref="Area"/>, а строки формы
/// подключённых строк (<see cref="Attach{T}"/>) приводятся к тому же набору.
/// </summary>
public sealed class ShownMeasures : ObservableObject
{
    /// <summary>
    /// НОВЫЙ ИНТЕРФЕЙС ВЕЛИЧИН (решение пользователя, 05.10.2026; образцы – «Собрать», «Разрезать»): строка, подключаемая к
    /// окну, получает «Число» и «Ед.» вместо полей измерителей (<see cref="IUnitRow"/>) – так переходят все окна действий,
    /// строки которых идут через <see cref="Attach{T}"/>. Окно, решившее единицы само, ставит их строке до подключения.
    /// Задаётся при создании – по галочке «Новый интерфейс» (тесты включают её сами).
    /// </summary>
    public bool UnitInput { get; } = NumberUnitPreview.Enabled;

    private readonly List<IMeasureRow> _rows = new();
    private readonly List<Amounts> _participants = new();
    private HashSet<Measure> _shown = MeasureDisplay.Shown(null).ToHashSet();

    /// <summary>
    /// ЖИВЫЕ НАБОРЫ ОКОН – слабыми ссылками: показ переключают клавишами Ctrl+D/O/P при открытом
    /// окне действия (решение пользователя, 03.10.2026), и окно должно перестроить столбцы сразу.
    /// Слабые – чтобы закрытое окно не держалось статическим событием.
    /// </summary>
    private static readonly List<System.WeakReference<ShownMeasures>> Live = new();

    static ShownMeasures() => MeasureDisplay.Changed += RecalcAll;

    /// <summary>Поток окна: строки окна привязаны к разметке, и править их можно только из него.</summary>
    private readonly int _thread = System.Environment.CurrentManagedThreadId;

    public ShownMeasures()
    {
        if (UnitInput)
        {
            UnitShow.Refresh(); // единицы свежие: окно действия открывается
        }

        lock (Live)
        {
            Live.RemoveAll(w => !w.TryGetTarget(out _));
            Live.Add(new System.WeakReference<ShownMeasures>(this));
        }
    }

    private static void RecalcAll()
    {
        List<ShownMeasures> alive;
        lock (Live)
        {
            Live.RemoveAll(w => !w.TryGetTarget(out _));
            alive = Live.Select(w => w.TryGetTarget(out var s) ? s : null).OfType<ShownMeasures>()
                .Where(s => s._thread == System.Environment.CurrentManagedThreadId)
                .ToList();
        }

        foreach (var s in alive)
        {
            try
            {
                s.Recalc();
            }
            catch (System.Exception ex)
            {
                // Закрытое, но ещё не собранное окно – его перестройка никому не нужна и не должна
                // мешать открытому.
                System.Diagnostics.Debug.WriteLine("ShownMeasures: " + ex.Message);
            }
        }
    }

    /// <summary>Показывать ли измеритель.</summary>
    public bool Has(Measure m) => _shown.Contains(m);

    /// <summary>Показываемые измерители в порядке перечня.</summary>
    public IReadOnlyList<Measure> All => Measures.All.Where(_shown.Contains).ToList();

    public bool Volume => Has(Measures.Volume);

    public bool Length => Has(Measures.Length);

    public bool Area => Has(Measures.Area);

    /// <summary>Задать участников операции заново (прежние забываются).</summary>
    public void Update(IEnumerable<Amounts> participants)
    {
        _participants.Clear();
        Add(participants);
    }

    /// <summary>Добавить участников (новые строки окна).</summary>
    public void Add(IEnumerable<Amounts> participants)
    {
        _participants.AddRange(participants);
        Recalc();
    }

    /// <summary>Добавить одного участника.</summary>
    public void Add(Amounts participant) => Add(new[] { participant });

    /// <summary>Подключить строку окна: её форма показывает те же измерители, что и окно.</summary>
    public T Attach<T>(T row) where T : IMeasureRow
    {
        if (UnitInput && row is IUnitRow unitRow && (unitRow.HasUnit || unitRow.AttachDefaultUnit()))
        {
            return row; // форма строки – «Число» и «Ед.», поля измерителей ей не нужны
        }

        if (!_rows.Contains(row))
        {
            _rows.Add(row);
        }

        row.ApplyShownMeasures(Has);
        return row;
    }

    /// <summary>Подключать все строки коллекции – и нынешние, и будущие.</summary>
    public ShownMeasures Track<T>(ObservableCollection<T> rows) where T : IMeasureRow
    {
        foreach (var row in rows)
        {
            Attach(row);
        }

        rows.CollectionChanged += (_, e) =>
        {
            if (e.OldItems is not null)
            {
                foreach (var row in e.OldItems.OfType<IMeasureRow>())
                {
                    _rows.Remove(row);
                }
            }

            if (e.NewItems is not null)
            {
                foreach (var row in e.NewItems.OfType<IMeasureRow>())
                {
                    Attach(row);
                }
            }
        };

        return this;
    }

    private void Recalc()
    {
        var shown = MeasureDisplay.Shown(_participants).ToHashSet();
        if (shown.SetEquals(_shown))
        {
            return;
        }

        _shown = shown;
        foreach (var row in _rows)
        {
            row.ApplyShownMeasures(Has);
        }

        OnPropertyChanged(nameof(Volume));
        OnPropertyChanged(nameof(Length));
        OnPropertyChanged(nameof(Area));
        OnPropertyChanged(nameof(All));
    }

    /// <summary>
    /// ПРИВЕСТИ СПИСОК ПОЛЕЙ К ПОКАЗЫВАЕМЫМ ИЗМЕРИТЕЛЯМ: поля скрытых О, Д, П убираются,
    /// показываемые встают на место – сразу за последним из предшествующих числовых полей (К, М, Н
    /// видны всегда, так что опора есть). Сами поля живут и значений не теряют.
    /// </summary>
    public static void Sync(IList<FieldEntry> fields, System.Func<Measure, FieldEntry?> fieldOf,
        System.Func<Measure, bool> shown)
    {
        foreach (var m in MeasureDisplay.Hideable)
        {
            if (fieldOf(m) is not { } f)
            {
                continue;
            }

            var at = fields.IndexOf(f);
            if (shown(m) == (at >= 0))
            {
                continue;
            }

            if (at >= 0)
            {
                fields.RemoveAt(at);
                continue;
            }

            // Место – за последним показанным измерителем, стоящим в перечне раньше.
            var anchor = Measures.All.TakeWhile(x => x != m).Select(fieldOf)
                .Where(x => x is not null).Select(x => fields.IndexOf(x!)).Where(i => i >= 0)
                .DefaultIfEmpty(-1).Max();
            if (anchor >= 0)
            {
                fields.Insert(anchor + 1, f);
            }
        }
    }

    /// <summary>Индекс последнего числового поля в списке (−1 – ни одного): опора для «Рв».</summary>
    public static int LastMeasureIndex(IList<FieldEntry> fields, System.Func<Measure, FieldEntry?> fieldOf)
        => Measures.All.Select(fieldOf).Where(x => x is not null).Select(x => fields.IndexOf(x!))
            .DefaultIfEmpty(-1).Max();
}

/// <summary>Строка окна операции, форма которой показывает измерители окна (см. <see cref="ShownMeasures"/>).</summary>
public interface IMeasureRow
{
    /// <summary>Привести строки формы к показываемым измерителям.</summary>
    void ApplyShownMeasures(System.Func<Measure, bool> shown);
}

/// <summary>
/// Строка, умеющая показывать величину «Числом» и «Ед.» (новый интерфейс величин, 05.10.2026).
/// </summary>
public interface IUnitRow
{
    /// <summary>Строка уже переведена на «Число» и «Ед.».</summary>
    bool HasUnit { get; }

    /// <summary>
    /// Перевести строку по умолчанию: собственный измеритель строки, список – единицы его формата (у денег – валюты
    /// названия), единица – названия, иначе текущая. false – единиц нет (строка остаётся в прежнем виде).
    /// </summary>
    bool AttachDefaultUnit();
}
