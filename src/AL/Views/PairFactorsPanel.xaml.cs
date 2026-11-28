using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using AL.ViewModels;

namespace AL.Views;

/// <summary>Ярлык коэффициентов одного вида пар (см. <see cref="PairFactorsViewModel"/>).</summary>
public partial class PairFactorsPanel : UserControl
{
    private PairFactorsViewModel? _watched;

    public PairFactorsPanel()
    {
        InitializeComponent();
        DataContextChanged += (_, _) => Apply();
    }

    private PairFactorsViewModel? Vm => DataContext as PairFactorsViewModel;

    /// <summary>Столбец значения – по виду пары; у архива – момент.</summary>
    private void Apply()
    {
        if (_watched is not null)
        {
            _watched.PropertyChanged -= OnVmChanged;
            _watched = null;
        }

        if (Vm is not { } vm)
        {
            return;
        }

        ValueColumn.Header = vm.Kind.Column;
        ValueColumn.Binding = new Binding($"[{vm.Kind.Column}]") { Converter = new FactorTextConverter() };   // 1/3 – дробью
        MomentColumn.Visibility = vm.IsArchive ? Visibility.Visible : Visibility.Collapsed;
        GridStatePersistence.SetKey(Grid, (vm.IsArchive ? "Архив коэффициентов пар: " : "Коэффициенты пар: ") + vm.Kind.Column);
        _watched = vm;
        vm.PropertyChanged += OnVmChanged;
    }

    /// <summary>Навигация внизу окна сменила запись – строка таблицы видна.</summary>
    private void OnVmChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(PairFactorsViewModel.Selected) && Vm?.Selected is { } row && Grid.IsVisible)
        {
            Grid.ScrollIntoView(row);
        }
    }

    private void OnRowDoubleClick(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        if (Vm is { } vm && vm.Selected is not null)
        {
            vm.EditSelected();
        }
    }
}
