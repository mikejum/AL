using AL.Services;
using CommunityToolkit.Mvvm.ComponentModel;

namespace AL.ViewModels;

/// <summary>Операция «Разделить» новой кнопки «1. Объекты» для одного объекта.</summary>
public enum DivideKind
{
    Divide,
    Disassemble,
    Decompose,
    Cut,
}

/// <summary>
/// ВЫБОР ОПЕРАЦИИ ВНУТРИ «РАЗДЕЛИТЬ» (задание пользователя, 27.10.2026): у составного – «Разобрать/Вынуть» (по умолчанию), «Разложить на
/// вещества», «Разрезать на части»; у элементарного сложного – «Разложить» (по умолчанию) и «Разрезать». Окно выбора частей (веществ)
/// несёт кнопку-список: другая из «Разобрать»/«Разложить» – окно сменяется сразу (<see cref="SwitchTo"/>, окно закрывается); «Разрезать» –
/// окно притухает (<see cref="IsDimmed"/>), кнопка зовётся «Разрезать на части», нажатие ведёт в окно разрезания.
/// </summary>
public sealed partial class DivideSwitch : ObservableObject
{
    internal object? Editor { get; set; }
    internal object? PresentationKey { get; init; }
    public DivideSwitch(DivideKind own, IReadOnlyList<DivideKind> choices)
    {
        Own = own;
        Choices = choices;
        _chosen = own;
    }

    /// <summary>Операция окна, в котором стоит переключатель.</summary>
    public DivideKind Own { get; }

    public IReadOnlyList<DivideKind> Choices { get; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsDimmed))]
    [NotifyPropertyChangedFor(nameof(ButtonText))]
    private DivideKind _chosen;

    /// <summary>Выбрано «Разрезать» – окно частей/веществ притушено.</summary>
    public bool IsDimmed => Chosen != Own;

    /// <summary>Надпись кнопки – название выбранной операции (решение пользователя, 27.10.2026; прежде у своей – «Дальше»).</summary>
    public string ButtonText => Lang.T(TextOf(Chosen));

    /// <summary>Куда перейти после закрытия окна (null – не переходить).</summary>
    public DivideKind? SwitchTo { get; set; }

    public static string TextOf(DivideKind kind) => kind switch
    {
        DivideKind.Divide => "Разделить по количеству",
        DivideKind.Disassemble => "Разобрать/Вынуть",
        DivideKind.Decompose => "Разложить на вещества",
        _ => "Разрезать на части",
    };

    /// <summary>Выбор в списке. true – окно надо закрыть сейчас (другое окно выбора: «Разобрать» ↔ «Разложить»).</summary>
    public bool Choose(DivideKind kind)
    {
        Chosen = kind;
        if (kind != Own && kind != DivideKind.Cut)
        {
            SwitchTo = kind;
            return true;
        }

        return false;
    }

    /// <summary>Нажата кнопка. true – это переход («Разрезать»), окно надо закрыть, своё действие не выполнять.</summary>
    public bool LeaveOnPick()
    {
        if (Chosen == Own)
        {
            return false;
        }

        SwitchTo = Chosen;
        return true;
    }
}

/// <summary>Окно с переключателем «Разделить» (выбор частей «Разобрать», выбор веществ «Разложить»).</summary>
public interface IDivideWindow
{
    DivideSwitch? Switch { get; }

    /// <summary>Выбор в списке кнопки.</summary>
    void ChooseDivide(DivideKind kind);
}
