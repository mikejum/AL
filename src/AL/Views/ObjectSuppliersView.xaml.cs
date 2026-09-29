using System;
using System.Windows.Controls;

namespace AL.Views;

/// <summary>
/// Окно результата «Поставщики объекта»: от кого объект получен. Устройство — как у
/// «Вещественного состава», только проще: дерева нет, ответ плоский.
/// </summary>
public partial class ObjectSuppliersView : UserControl
{
    /// <summary>Ключ, под которым запоминаются ширины столбцов этого окна.</summary>
    private const string WidthsKey = "Поставщики объекта";

    private Action? _releaseTable;
    private Action? _releaseForm;

    public ObjectSuppliersView()
    {
        InitializeComponent();

        // Ширины столбцов переживают закрытие окна — общим механизмом таблиц.
        Loaded += (_, _) =>
        {
            _releaseTable ??= GridStatePersistence.Track(SuppliersGrid, WidthsKey + ": перечень");
            _releaseForm ??= GridStatePersistence.Track(FormGrid, WidthsKey + ": форма");
        };

        Unloaded += (_, _) =>
        {
            _releaseTable?.Invoke();
            _releaseTable = null;
            _releaseForm?.Invoke();
            _releaseForm = null;
        };
    }
}
