using System.Diagnostics;
using System.Windows;
using System.Windows.Threading;
using AL.Data;

namespace AL.Services;

/// <summary>
/// ЗАМЕР ПЕРЕХОДА ПО МЕНЮ (решение пользователя, 07.10.2026: прежде чем ускорять переход между окнами выбора
/// «1. Выбрать шаблон» … «4. Выбрать документ», понять, куда уходит время). Строка журнала «время [переход …]»:
/// «всего» – от начала перехода до простоя интерфейса (окно построено, данные прочитаны, первый кадр отрисован);
/// «переход» – сама смена страницы в модели (до построения разметки); «в базе» – время соединений за то же время;
/// «окно и отрисовка» – всего за вычетом базы. «разметка новая» – правая панель строила окно заново (у прежней и
/// новой страницы разные шаблоны); «разметка прежняя» – та же разметка получила новую модель; «разметка запомнена» – окно построено прежде и поставлено
/// обратно (Views/PageCache, 08.10.2026).
/// Сообщение, показанное во время перехода (автоприём почты и т. п.), попадает во «всего» – такие строки не в счёт.
///
/// РАЗБИВКА (вторая строка «  разбивка: …»). Этапы по очереди диспетчера: «разметка» – от конца перехода до первой
/// работы приоритета Loaded (построение окна, столбцов, строк, первая разметка – они идут приоритетом Render, выше);
/// «Loaded» – до следующей работы фона (обработчики Loaded окна – в них чтение списка – и повторная разметка);
/// «до простоя» – отрисовка и прочие отложенные работы. Отдельно – участки, замеренные внутри (<see cref="Scope"/>):
/// они вложены в этапы и друг в друга, суммировать их нельзя.
/// </summary>
public static class NavTiming
{
    private static string? _label;
    private static long _start;
    private static long _syncTicks;
    private static long _layoutTicks;
    private static long _loadedTicks;
    private static double _db0;
    private static long _opened0;
    private static long _queries0;

    private sealed class Stage
    {
        public double Ms;
        public int Count;
        public bool CountOnly;
    }

    private static readonly List<KeyValuePair<string, Stage>> Stages = new();
    private static readonly List<string> Notes = new();

    /// <summary>Идёт ли замер (участки вне перехода не считаются).</summary>
    public static bool Active => _label is not null;

    /// <summary>Начало перехода.</summary>
    public static void Begin(string label)
    {
        var dispatcher = Application.Current?.Dispatcher;
        if (dispatcher is null)
        {
            return;
        }

        if (_label is not null)
        {
            End("прерван следующим переходом");
        }

        _label = label;
        _start = Stopwatch.GetTimestamp();
        _syncTicks = _layoutTicks = _loadedTicks = 0;
        _db0 = DbCounter.LiveMs;
        _opened0 = DbCounter.Opened;
        _queries0 = DbCounter.Queries;
        Stages.Clear();
        Notes.Clear();

        dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, new Action(() =>
        {
            if (ReferenceEquals(_label, label))
            {
                End(null);
            }
        }));
    }

    /// <summary>Модель сменила страницу (метод перехода закончился) – дальше разметка, загрузка, отрисовка.</summary>
    public static void SyncDone()
    {
        if (_label is not { } label || _syncTicks != 0)
        {
            return;
        }

        _syncTicks = Stopwatch.GetTimestamp() - _start;

        // Работа приоритета Loaded, поставленная сейчас, идёт после разметки (Render выше) и раньше рассылки Loaded,
        // которую разметка ставит позже; из неё – работа фона: она идёт после обработчиков Loaded и их разметки.
        var dispatcher = Application.Current?.Dispatcher;
        dispatcher?.BeginInvoke(DispatcherPriority.Loaded, new Action(() =>
        {
            if (!ReferenceEquals(_label, label))
            {
                return;
            }

            _layoutTicks = Stopwatch.GetTimestamp() - _start;
            dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(() =>
            {
                if (ReferenceEquals(_label, label))
                {
                    _loadedTicks = Stopwatch.GetTimestamp() - _start;
                }
            }));
        }));
    }

    /// <summary>Замерить участок (сумма и число раз за переход). Вне перехода – ничего.</summary>
    public static Section Scope(string stage) => new(stage);

    /// <summary>Добавить к участку время и раз.</summary>
    public static void Add(string stage, double ms, int count = 1)
    {
        if (_label is null)
        {
            return;
        }

        var found = Stages.FirstOrDefault(s => s.Key == stage).Value;
        if (found is null)
        {
            found = new Stage();
            Stages.Add(new KeyValuePair<string, Stage>(stage, found));
        }

        found.Ms += ms;
        found.Count += count;
    }

    /// <summary>Посчитать событие без времени (построенные строки таблицы и т. п.).</summary>
    public static void Count(string stage)
    {
        if (_label is null)
        {
            return;
        }

        Add(stage, 0);
        Stages.First(s => s.Key == stage).Value.CountOnly = true;
    }

    /// <summary>Сведение к строке (число строк списка и т. п.); одинаковое не повторяется.</summary>
    public static void Note(string text)
    {
        if (_label is not null && !Notes.Contains(text))
        {
            Notes.Add(text);
        }
    }

    public readonly struct Section : IDisposable
    {
        private readonly string? _stage;
        private readonly long _since;

        internal Section(string stage)
        {
            _stage = Active ? stage : null;
            _since = _stage is null ? 0 : Stopwatch.GetTimestamp();
        }

        public void Dispose()
        {
            if (_stage is not null)
            {
                Add(_stage, Ms(Stopwatch.GetTimestamp() - _since));
            }
        }
    }

    private static void End(string? note)
    {
        var label = _label;
        if (label is null)
        {
            return;
        }

        var now = Stopwatch.GetTimestamp() - _start;
        var total = Ms(now);
        var sync = Ms(_syncTicks);
        var db = DbCounter.LiveMs - _db0;
        DebugLog.Write(
            $"время [{label}]: всего {total:0} мс, переход {sync:0} мс, в базе {db:0} мс "
            + $"(соединений {DbCounter.Opened - _opened0}, запросов {DbCounter.Queries - _queries0}), "
            + $"окно и отрисовка {Math.Max(0, total - db):0} мс"
            + (note is null ? string.Empty : $" – {note}"));

        // Этапы: отметка не наступила – этап не отделён (пишется «–»).
        var layout = _layoutTicks == 0 ? (double?)null : Ms(_layoutTicks - _syncTicks);
        var loaded = _loadedTicks == 0 || _layoutTicks == 0 ? (double?)null : Ms(_loadedTicks - _layoutTicks);
        var last = _loadedTicks != 0 ? Ms(now - _loadedTicks) : _layoutTicks != 0 ? Ms(now - _layoutTicks) : (double?)null;
        var parts = new List<string>
        {
            $"разметка {Fmt(layout)}",
            $"Loaded {Fmt(loaded)}",
            $"до простоя {Fmt(last)}",
        };
        parts.AddRange(Stages.Select(s => s.Value.CountOnly ? $"{s.Key} {s.Value.Count}"
            : s.Value.Count > 1
            ? $"{s.Key} {s.Value.Ms:0} мс ×{s.Value.Count}"
            : $"{s.Key} {s.Value.Ms:0} мс"));
        parts.AddRange(Notes);
        DebugLog.Write("  разбивка: " + string.Join("; ", parts));

        _label = null;
        Stages.Clear();
        Notes.Clear();
    }

    private static string Fmt(double? ms) => ms is { } v ? $"{v:0} мс" : "–";

    private static double Ms(long ticks) => ticks * 1000.0 / Stopwatch.Frequency;
}
