using System;
using System.Collections.Generic;
using System.Globalization;
using System.Windows.Threading;
using AL.Services;

namespace AL.ViewModels;

/// <summary>
/// ЧАСЫ «МОМЕНТА РЕГИСТРАЦИИ» — поле идёт вместе с часами, пока окно открыто.
///
/// ЗАЧЕМ. Момент регистрации значит «когда запись сделана», и окна проставляли его при
/// ОТКРЫТИИ. Пока пользователь заполняет форму, отметка стареет — а Система по ней решает
/// главное: операция, датированная ПОЗЖЕ регистрации, считается ПЛАНОМ. Открыв окно в 15:00 и
/// записав в 15:20 операцию, случившуюся в 15:10, пользователь получал «план» на прошедшее
/// время: объект уходил в плановый мир и пропадал из текущих. Запрещать такую запись нельзя —
/// задним числом операции регистрируют постоянно; неверна была сама отметка.
///
/// Теперь поле показывает ТЕКУЩИЙ момент и обновляется само, а к записи приходит тем, чем и
/// должно быть, — временем нажатия «ОК». Никаких новых запретов не понадобилось: «операция
/// позже регистрации» снова означает ровно то, что написано, — событие в будущем, то есть план.
///
/// УСТРОЙСТВО. Один таймер на всю программу; поля держатся СЛАБЫМИ ссылками, поэтому закрытое
/// окно уходит само, без отписок. Значение переписывается, только когда изменился ТЕКСТ (он с
/// точностью до минуты), — лишних извещений привязкам не идёт. Поле «Момента регистрации» во
/// всех окнах только для чтения, так что затирать пользовательский ввод здесь нечего.
/// </summary>
public static class RegistrationClock
{
    private static readonly object Gate = new();
    private static readonly List<WeakReference<FieldEntry>> Tracked = new();
    private static DispatcherTimer? _timer;

    /// <summary>Вести поле по часам. Возвращает его же — удобно оборачивать создание.</summary>
    public static FieldEntry Track(FieldEntry field)
    {
        if (field is null)
        {
            return field!;
        }

        field.Value = Now();

        lock (Gate)
        {
            Tracked.Add(new WeakReference<FieldEntry>(field));

            if (_timer is null)
            {
                // Раз в секунду: текст меняется раз в минуту, но ждать до минуты нельзя —
                // окно могли открыть под самый её конец.
                _timer = new DispatcherTimer(DispatcherPriority.Background)
                {
                    Interval = TimeSpan.FromSeconds(1)
                };
                _timer.Tick += (_, _) => Tick();
                _timer.Start();
            }
        }

        return field;
    }

    private static string Now()
        => AppClock.Now.ToString(AppClock.Format, CultureInfo.CurrentCulture);

    private static void Tick()
    {
        var text = Now();

        lock (Gate)
        {
            for (var i = Tracked.Count - 1; i >= 0; i--)
            {
                if (!Tracked[i].TryGetTarget(out var field))
                {
                    Tracked.RemoveAt(i);   // окно закрыто — поле собрано сборщиком мусора
                    continue;
                }

                if (!string.Equals(field.Value, text, StringComparison.Ordinal))
                {
                    field.Value = text;
                }
            }

            if (Tracked.Count == 0)
            {
                _timer?.Stop();
                _timer = null;
            }
        }
    }
}
