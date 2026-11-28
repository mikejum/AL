
namespace AL.ViewModels;

/// <summary>
/// ПУНКТ МЕНЮ «НАСТРОЙКА → ЕДИНИЦЫ ИЗМЕРЕНИЯ» (решение пользователя, 05.10.2026; прежде – значок над корневой
/// таблицей «Свойств объектов»). Страница – окно единиц (<see cref="AL.Views.MeasureUnitsPanel"/>) в режиме страницы.
/// ОКНО ОДНО НА ВСЁ ВРЕМЯ РАБОТЫ (09.10.2026; прежде – новое при каждом показе): разметка запоминается (PageCache), а при
/// заходе единицы лишь перечитываются (<see cref="Refresh"/>) – данные по-прежнему свежие.
/// </summary>
public sealed class MeasureUnitsViewModel : NavItemViewModel
{
    private readonly Func<object> _create;
    private readonly Action<object>? _refresh;
    private object? _panel;

    public MeasureUnitsViewModel(Func<object> create, Action<object>? refresh = null)
    {
        _create = create;
        _refresh = refresh;
    }

    public override string Title => "Единицы измерения";

    /// <summary>Содержимое страницы (разметка – шаблон в Templates.xaml).</summary>
    public object Panel => _panel ??= _create();

    /// <summary>Заход на страницу: перечитать единицы в уже построенном окне (единицы могли завести «Добавить» и пр.).</summary>
    public void Refresh()
    {
        if (_panel is not null)
        {
            _refresh?.Invoke(_panel);
        }
    }
}
