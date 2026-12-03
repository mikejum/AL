using System.Windows;
using System.Windows.Controls;
using AL.Data;
using AL.Services;
using AL.ViewModels;

namespace AL.Views;

/// <summary>
/// НОВЫЙ ИНТЕРФЕЙС ВЕЛИЧИН В ПРОСМОТРЩИКАХ (решение пользователя, 05.10.2026): <c>views:UnitColumns.Enabled="True"</c> у
/// таблицы – при галочке «Новый интерфейс» в «Параметрах системы» столбцы измерителей (К, М, Н, О, Д, П) прячутся, а
/// столбцы «Число» и «Ед.» (в разметке скрыты) показываются; без галочки – наоборот. Единицы перечитываются при
/// подключении – до того, как строки покажут числа (<see cref="UnitShow.Refresh"/>).
/// </summary>
public static class UnitColumns
{
    public const string NumberHeader = "Число";
    public const string UnitHeader = "Ед.";

    public static readonly DependencyProperty EnabledProperty = DependencyProperty.RegisterAttached(
        "Enabled", typeof(bool), typeof(UnitColumns), new PropertyMetadata(false, OnEnabledChanged));

    public static bool GetEnabled(DependencyObject o) => (bool)o.GetValue(EnabledProperty);

    public static void SetEnabled(DependencyObject o, bool value) => o.SetValue(EnabledProperty, value);

    private static void OnEnabledChanged(DependencyObject o, DependencyPropertyChangedEventArgs e)
    {
        if (o is not DataGrid grid || e.NewValue is not true)
        {
            return;
        }

        if (NumberUnitPreview.Enabled)
        {
            UnitShow.Refresh();
        }

        grid.Loaded += (_, _) => Apply(grid);
        grid.Columns.CollectionChanged += (_, _) => { if (grid.IsLoaded) Apply(grid); };
        if (grid.IsLoaded)
        {
            Apply(grid);
        }
    }

    private static void Apply(DataGrid grid)
    {
        var on = NumberUnitPreview.Enabled;
        var shorts = Measures.All.Select(m => m.Short).ToHashSet();
        foreach (var col in grid.Columns)
        {
            var header = Lang.Ru(col.Header as string) ?? col.Header as string ?? string.Empty;
            if (grid.Items.OfType<IFieldRow>().FirstOrDefault()?.FieldForColumn(header)?.IsHidden == true)
            {
                col.Visibility = Visibility.Collapsed;
                continue;
            }
            if (header is NumberHeader or UnitHeader or "Ед. измерения")
            {
                col.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
                if (header == NumberHeader && col is DataGridTextColumn text)
                {
                    MarkNegativeRed(text);
                }
            }
            else if (on && shorts.Contains(header))
            {
                // Столбцы измерителей – прочь (О, Д, П теряют привязку показа – окно при смене галочки создаётся заново).
                col.Visibility = Visibility.Collapsed;
            }
        }
    }

    /// <summary>
    /// ОТРИЦАТЕЛЬНОЕ «ЧИСЛО» – КРАСНЫМ, как К, М, Н в таблицах и «Число» в форме (решение пользователя, 27.10.2026):
    /// стиль ячейки столбца дополняется цветом по показанному тексту (<see cref="NegativeToRedBrushConverter"/>).
    /// </summary>
    private static void MarkNegativeRed(DataGridTextColumn col)
    {
        if (col.ElementStyle?.Resources.Contains(NegativeMark) == true)
        {
            return;
        }

        var style = new Style(typeof(TextBlock), col.ElementStyle);
        style.Resources[NegativeMark] = true;
        style.Setters.Add(new Setter(TextBlock.ForegroundProperty, new System.Windows.Data.Binding(nameof(TextBlock.Text))
        {
            RelativeSource = System.Windows.Data.RelativeSource.Self,
            Converter = new NegativeToRedBrushConverter(),
        }));
        col.ElementStyle = style;
    }

    private const string NegativeMark = "UnitColumns.NegativeRed";
}
