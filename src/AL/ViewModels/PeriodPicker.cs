using System.Globalization;
using AL.Services;
using CommunityToolkit.Mvvm.ComponentModel;

namespace AL.ViewModels;

/// <summary>
/// ПЕРИОД – поле «Период» из «Остатков и оборотов» для окон операций (решение пользователя, 01.10.2026;
/// второе окно «Начислить амортизацию»): дата календарём и время «с» и «по», быстрый выбор. Значения
/// «3000 г.» нет; по умолчанию – «ПО ТЕКУЩИЙ МОМЕНТ» (решение пользователя, 03.10.2026; прежде «По умолчанию» –
/// прошлый месяц): с поступления орудия труда (<see cref="Since"/>) по сейчас, а начисляется лишь то, что ещё
/// не амортизировано (см. AmortizationPeriods).
/// </summary>
public sealed partial class PeriodPicker : ObservableObject
{
    private const string DateFormat = "dd-MM-yyyy HH:mm";

    /// <summary>«По текущий момент» – с поступления орудия по сейчас; начисляются только неамортизированные промежутки.</summary>
    public const string CurrentMoment = "По текущий момент";

    public IReadOnlyList<string> PeriodPresets { get; } = new[]
    {
        BalanceReportSetupViewModel.Custom, CurrentMoment, "Текущий год", "Текущий квартал", "Текущий месяц", "Текущая неделя"
    };

    [ObservableProperty]
    private string _dateFromText = string.Empty;

    [ObservableProperty]
    private string _dateToText = string.Empty;

    [ObservableProperty]
    private string _periodPreset = CurrentMoment;

    private bool _applying;

    public PeriodPicker()
    {
        Apply(CurrentMoment);
    }

    /// <summary>Начало периода «По текущий момент» – поступление орудия труда (задаёт окно; null – сейчас).</summary>
    public DateTime? Since
    {
        get => _since;
        set
        {
            _since = value;
            if (IsSinceStart)
            {
                Apply(CurrentMoment);
            }
        }
    }

    private DateTime? _since;

    /// <summary>Выбрано «По текущий момент»: начисляется неамортизированное с поступления по сейчас.</summary>
    public bool IsSinceStart => PeriodPreset == CurrentMoment;

    partial void OnPeriodPresetChanged(string value) => Apply(value);

    private void Apply(string preset)
    {
        if (preset is not ("Текущий год" or "Текущий квартал" or "Текущий месяц" or "Текущая неделя" or CurrentMoment))
        {
            return;   // «Произвольный» – дат не трогаем
        }

        var (from, to) = preset == CurrentMoment
            ? (Since ?? AppClock.Now, AppClock.Now)
            : BalanceReportSetupViewModel.ComputePresetPeriod(preset, AppClock.Now);
        _applying = true;
        try
        {
            DateFromText = from.ToString(DateFormat, CultureInfo.CurrentCulture);
            DateToText = to.ToString(DateFormat, CultureInfo.CurrentCulture);
        }
        finally
        {
            _applying = false;
        }
    }

    partial void OnDateFromTextChanged(string value) => Edited(nameof(DateFrom), nameof(TimeFromText));

    partial void OnDateToTextChanged(string value) => Edited(nameof(DateTo), nameof(TimeToText));

    private void Edited(string date, string time)
    {
        OnPropertyChanged(date);
        OnPropertyChanged(time);
        if (!_applying && PeriodPreset != BalanceReportSetupViewModel.Custom)
        {
            _periodPreset = BalanceReportSetupViewModel.Custom;   // правка руками – «Произвольный», без пересчёта
            OnPropertyChanged(nameof(PeriodPreset));
        }
    }

    public DateTime? DateFrom
    {
        get => Parse(DateFromText)?.Date;
        set => DateFromText = Combine(value, TimeFromText, TimeSpan.Zero);
    }

    public string TimeFromText
    {
        get => Parse(DateFromText)?.ToString("HH:mm", CultureInfo.CurrentCulture) ?? string.Empty;
        set => DateFromText = Combine(DateFrom, value, TimeSpan.Zero);
    }

    public DateTime? DateTo
    {
        get => Parse(DateToText)?.Date;
        set => DateToText = Combine(value, TimeToText, new TimeSpan(23, 59, 0));
    }

    public string TimeToText
    {
        get => Parse(DateToText)?.ToString("HH:mm", CultureInfo.CurrentCulture) ?? string.Empty;
        set => DateToText = Combine(DateTo, value, new TimeSpan(23, 59, 0));
    }

    /// <summary>Начало периода (null – не задано или ошибочно).</summary>
    public DateTime? From => Parse(DateFromText);

    /// <summary>Конец периода (null – не задан или ошибочен).</summary>
    public DateTime? To => Parse(DateToText);

    private static DateTime? Parse(string? text)
        => DateTime.TryParseExact((text ?? string.Empty).Trim(), DateFormat, CultureInfo.CurrentCulture,
            DateTimeStyles.None, out var dt)
            ? dt
            : null;

    private static string Combine(DateTime? date, string? time, TimeSpan whenNoTime)
    {
        if (date is not DateTime d)
        {
            return string.Empty;
        }

        if (!TimeSpan.TryParse((time ?? string.Empty).Trim(), CultureInfo.CurrentCulture, out var t))
        {
            t = whenNoTime;
        }

        return d.Date.Add(t).ToString(DateFormat, CultureInfo.CurrentCulture);
    }
}
