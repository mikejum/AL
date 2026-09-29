using System.Windows;

namespace AL.Views;

/// <summary>
/// Посредник привязки: <see cref="Freezable"/> наследует контекст данных от словаря
/// ресурсов, где объявлен, поэтому через него ячейки таблицы (у которых собственный
/// контекст — строка данных) дотягиваются до модели окна. Нужен, чтобы значок в
/// столбце зависел не только от значения строки, но и от общей настройки приложения.
/// </summary>
public sealed class BindingProxy : Freezable
{
    protected override Freezable CreateInstanceCore() => new BindingProxy();

    /// <summary>
    /// Никогда не «замораживаемся». Ресурсы-Freezable в словаре ресурсов WPF по умолчанию
    /// замораживает (оптимизация), а замороженный объект доступен только для чтения —
    /// тогда глобальному посреднику (AppStateProxy) нельзя проставить <see cref="Data"/> из
    /// кода при старте. Незамороженный посредник и нужен: только незамороженный Freezable
    /// передаёт контекст наследования для привязок вида <c>Data="{Binding}"</c>.
    /// </summary>
    protected override bool FreezeCore(bool isChecking) => false;

    public static readonly DependencyProperty DataProperty =
        DependencyProperty.Register(nameof(Data), typeof(object), typeof(BindingProxy),
            new UIPropertyMetadata(null));

    /// <summary>Проксируемый объект (обычно — модель окна).</summary>
    public object? Data
    {
        get => GetValue(DataProperty);
        set => SetValue(DataProperty, value);
    }
}
