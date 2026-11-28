using System.Data;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using AL.Data;
using AL.Services;
using AL.ViewModels;

namespace AL.Views;

/// <summary>
/// Столбцы образчика «Число + Ед.» (см. <see cref="NumberUnitPreview"/>): на месте «К» – «Число»,
/// на месте «М» – «Ед.» (выпадающий список), прочие столбцы измерителей и служебные – не выводятся.
/// </summary>
public static class NumberUnitColumns
{
    /// <summary>true – столбец обработан (заменён либо отменён), дальше разбирать не нужно.</summary>
    public static bool Handle(DataGridAutoGeneratingColumnEventArgs e, DataTable? table,
        Style numberElementStyle, Func<string, Style> headerStyle, IValueConverter zeroBlank)
    {
        if (!NumberUnitPreview.IsPrepared(table))
        {
            return false;
        }

        if (e.PropertyName is NumberUnitPreview.NumberColumn or NumberUnitPreview.UnitColumn
            or NumberUnitPreview.ChoicesColumn)
        {
            e.Cancel = true;
            return true;
        }

        var measure = Measures.ByColumn(e.PropertyName);
        if (measure is null)
        {
            return false;
        }

        if (measure == Measures.Qty)
        {
            e.Column = new DataGridTextColumn
            {
                Header = Lang.T("Число"),
                HeaderStyle = headerStyle("Величина в выбранной единице"),
                ElementStyle = numberElementStyle,
                Binding = new Binding($"[{NumberUnitPreview.NumberColumn}]")
                {
                    Converter = zeroBlank,
                    ConverterParameter = "#,##0.####"
                },
                SortMemberPath = NumberUnitPreview.NumberColumn,
                Width = DataGridLength.Auto,
                MinWidth = 60,
                IsReadOnly = true
            };
            return true;
        }

        if (measure == Measures.Mass)
        {
            e.Column = new DataGridTemplateColumn
            {
                Header = Lang.T("Ед."),
                HeaderStyle = headerStyle("Единица измерения: по умолчанию – единица названия либо текущая; другие – для просмотра (свой формат, коэффициент, цена)"),
                CellTemplate = UnitCell(),
                SortMemberPath = NumberUnitPreview.UnitColumn,
                CanUserSort = true,
                // Ширина в пикселях – иначе столбец считается значковым и его ширина не запоминается.
                Width = new DataGridLength(GridColumns.UnitColumnWidth),
                MinWidth = GridColumns.MinAny
            };
            return true;
        }

        e.Cancel = true;
        return true;
    }

    /// <summary>
    /// Ячейка «Ед.» списков – ЛЁГКАЯ (07.10.2026, замер – тест 175): надпись и галочка того же вида, что у списка;
    /// настоящий список (<see cref="ComboCell"/>) создаётся, когда ячейку нажали (<see cref="LazyUnitCell"/>). Список
    /// в каждой строке стоил столько же, сколько вся прочая строка, а раскрывают его редко.
    /// </summary>
    private static DataTemplate UnitCell() => new() { VisualTree = new FrameworkElementFactory(typeof(LazyUnitCell)) };

    /// <summary>Настоящий список единиц ячейки (прежняя ячейка целиком).</summary>
    internal static readonly Lazy<DataTemplate> ComboCell = new(ComboCellTemplate);

    private static DataTemplate ComboCellTemplate()
    {
        var combo = new FrameworkElementFactory(typeof(ComboBox));
        combo.SetBinding(ItemsControl.ItemsSourceProperty,
            new Binding($"[{NumberUnitPreview.ChoicesColumn}].Items"));
        combo.SetValue(ItemsControl.ItemContainerStyleProperty, SeparatorAware.Value);
        combo.SetBinding(Selector.SelectedItemProperty,
            new Binding($"[{NumberUnitPreview.UnitColumn}]") { Mode = BindingMode.OneWay });
        // Вариант один – список не раскрывается и галочки нет (серым не красится).
        combo.SetBinding(UIElement.IsHitTestVisibleProperty,
            new Binding($"[{NumberUnitPreview.ChoicesColumn}].CanChoose"));
        combo.SetValue(FrameworkElement.MarginProperty, new Thickness(0));
        combo.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Stretch);
        combo.SetValue(Control.TemplateProperty, PlainTemplate.Value);
        // ⚠️ ОБРАБОТЧИК ВЫБОРА – НЕ ЗДЕСЬ, А У ЭЛЕМЕНТА (LazyUnitCell): обработчики фабрики шаблона подключаются только у
        // шаблона, построенного для владельца, а LoadContent их не подключает – выбор единицы молча не менял «Число»
        // (ошибка пользователя, 08.10.2026; тест 175 «Ед_список…»).
        // Запечатан: строится не таблицей, а LazyUnitCell (LoadContent требует запечатанного шаблона).
        var template = new DataTemplate { VisualTree = combo };
        template.Seal();
        return template;
    }

    /// <summary>
    /// Список не отличается от ячейки (просьба пользователя): ни фона, ни рамки, текст – цветом строки,
    /// справа только галочка раскрытия; вариант один – галочки нет.
    /// </summary>
    /// <summary>Тот же вид для разметки – «Ед.» в форме списков (просьба пользователя, 05.10.2026: стиль, как в таблице).</summary>
    public static ControlTemplate PlainComboTemplate => PlainTemplate.Value;

    private static readonly Lazy<ControlTemplate> PlainTemplate = new(() => (ControlTemplate)System.Windows.Markup.XamlReader.Parse(
        """
        <ControlTemplate TargetType="ComboBox"
                         xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
                         xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml"
                         xmlns:views="clr-namespace:AL.Views;assembly=AL">
          <Grid>
            <ToggleButton Focusable="False" Cursor="Hand"
                          IsChecked="{Binding IsDropDownOpen, Mode=TwoWay, RelativeSource={RelativeSource TemplatedParent}}">
              <ToggleButton.Template>
                <ControlTemplate TargetType="ToggleButton">
                  <Border Background="Transparent" Padding="4,0,2,0">
                    <DockPanel LastChildFill="True">
                      <Path x:Name="Arrow" DockPanel.Dock="Right" VerticalAlignment="Center" Margin="6,0,2,0"
                            Data="M0,0 L4,4 L8,0" Stroke="{Binding Foreground, RelativeSource={RelativeSource AncestorType=ComboBox}}"
                            StrokeThickness="1.5" />
                      <!-- TextBlock, а не ContentPresenter: неявный стиль текста перекрывал цвет выделенной строки. -->
                      <TextBlock Text="{Binding SelectionBoxItem, RelativeSource={RelativeSource AncestorType=ComboBox}}"
                                 Foreground="{Binding Foreground, RelativeSource={RelativeSource AncestorType=ComboBox}}"
                                 VerticalAlignment="Center" HorizontalAlignment="Left" />
                    </DockPanel>
                  </Border>
                  <ControlTemplate.Triggers>
                    <DataTrigger Binding="{Binding IsHitTestVisible, RelativeSource={RelativeSource AncestorType=ComboBox}}" Value="False">
                      <Setter TargetName="Arrow" Property="Visibility" Value="Hidden" />
                    </DataTrigger>
                    <!-- Запертый список (окна действий: поле только для чтения) – без галочки. -->
                    <DataTrigger Binding="{Binding IsEnabled, RelativeSource={RelativeSource AncestorType=ComboBox}}" Value="False">
                      <Setter TargetName="Arrow" Property="Visibility" Value="Hidden" />
                    </DataTrigger>
                  </ControlTemplate.Triggers>
                </ControlTemplate>
              </ToggleButton.Template>
            </ToggleButton>
            <Popup IsOpen="{TemplateBinding IsDropDownOpen}" Placement="Bottom" AllowsTransparency="True"
                   Focusable="False" PopupAnimation="None">
              <Border Background="Black" BorderBrush="#A0A0A0" BorderThickness="1" TextElement.Foreground="White"
                      MinWidth="{Binding ActualWidth, RelativeSource={RelativeSource TemplatedParent}}">
                <ScrollViewer MaxHeight="{TemplateBinding MaxDropDownHeight}">
                  <ItemsPresenter KeyboardNavigation.DirectionalNavigation="Contained" />
                </ScrollViewer>
              </Border>
            </Popup>
          </Grid>
          <ControlTemplate.Triggers>
            <!-- Текст и галочка белые только на СИНЕМ (активном) выделении – правило Системы, как SelectableCell; на сером
                 (таблица не в фокусе) остаются чёрными (замечание пользователя, 05.10.2026: белое на сером не видно). -->
            <!-- В окнах действий (EditFlow без Highlight) выделение прозрачное – текст всегда чёрный: белый там пропадал
                 (замечание пользователя, 06.10.2026). Белый – только в списках (EditFlow нет) и в таблицах с синим выделением. -->
            <MultiDataTrigger>
              <MultiDataTrigger.Conditions>
                <Condition Binding="{Binding IsSelected, RelativeSource={RelativeSource AncestorType=DataGridCell}}" Value="True" />
                <Condition Binding="{Binding (Selector.IsSelectionActive), RelativeSource={RelativeSource AncestorType=DataGridCell}}" Value="True" />
                <Condition Binding="{Binding (views:EditFlow.Enabled), RelativeSource={RelativeSource AncestorType=DataGrid}}" Value="False" />
              </MultiDataTrigger.Conditions>
              <Setter Property="Foreground" Value="White" />
            </MultiDataTrigger>
            <MultiDataTrigger>
              <MultiDataTrigger.Conditions>
                <Condition Binding="{Binding IsSelected, RelativeSource={RelativeSource AncestorType=DataGridCell}}" Value="True" />
                <Condition Binding="{Binding (views:EditFlow.Highlight), RelativeSource={RelativeSource AncestorType=DataGrid}}" Value="True" />
              </MultiDataTrigger.Conditions>
              <Setter Property="Foreground" Value="White" />
            </MultiDataTrigger>
            <MultiDataTrigger>
              <MultiDataTrigger.Conditions>
                <Condition Binding="{Binding IsSelected, RelativeSource={RelativeSource AncestorType=DataGridCell}}" Value="True" />
                <Condition Binding="{Binding (views:SelectionLook.HoldActive), RelativeSource={RelativeSource AncestorType=DataGridCell}}" Value="True" />
              </MultiDataTrigger.Conditions>
              <Setter Property="Foreground" Value="White" />
            </MultiDataTrigger>
          </ControlTemplate.Triggers>
        </ControlTemplate>
        """));

    /// <summary>
    /// Пункты списка: разделитель между форматами (<see cref="NumberUnitPreview.SeparatorItem"/>) – линией и не выбирается
    /// (решение пользователя, 05.10.2026). Общий стиль – и для формы.
    /// </summary>
    /// <summary>Тот же стиль для разметки (форма списков).</summary>
    public static Style SeparatorStyle => SeparatorAware.Value;

    /// <summary>
    /// ПУНКТ РАСКРЫТОГО СПИСКА БЕЗ ВЫДЕЛЕНИЯ ВЫБРАННОГО (просьба пользователя, 05.10.2026): выбранное и так видно в поле, а
    /// заливка с рамками и пунктир фокуса мешали. Подсвечивается только пункт под мышью (полупрозрачный серый – годится и
    /// для тёмного списка, и для светлого); недоступный – серым текстом, как прежде.
    /// </summary>
    public static Style PlainItemStyle => PlainItem.Value;

    private static readonly Lazy<Style> PlainItem = new(() =>
    {
        var hover = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromArgb(0x55, 0x80, 0x80, 0x80));
        hover.Freeze();
        var bd = new FrameworkElementFactory(typeof(Border), "Bd");
        bd.SetValue(Border.BackgroundProperty, System.Windows.Media.Brushes.Transparent);
        bd.SetValue(Border.PaddingProperty, new Thickness(6, 2, 6, 2));
        bd.AppendChild(new FrameworkElementFactory(typeof(ContentPresenter)));
        var template = new ControlTemplate(typeof(ComboBoxItem)) { VisualTree = bd };
        var highlighted = new Trigger { Property = ComboBoxItem.IsHighlightedProperty, Value = true };
        highlighted.Setters.Add(new Setter(Border.BackgroundProperty, hover, "Bd"));
        template.Triggers.Add(highlighted);
        var disabled = new Trigger { Property = UIElement.IsEnabledProperty, Value = false };
        disabled.Setters.Add(new Setter(Control.ForegroundProperty, SystemColors.GrayTextBrush));
        template.Triggers.Add(disabled);

        var style = new Style(typeof(ComboBoxItem));
        style.Setters.Add(new Setter(Control.TemplateProperty, template));
        style.Setters.Add(new Setter(FrameworkElement.FocusVisualStyleProperty, null));
        return style;
    });

    public static readonly Lazy<Style> SeparatorAware = new(() =>
    {
        var line = new FrameworkElementFactory(typeof(Separator));
        line.SetValue(FrameworkElement.MarginProperty, new Thickness(4, 2, 4, 2));
        var style = new Style(typeof(ComboBoxItem), PlainItem.Value);
        var trigger = new DataTrigger { Binding = new Binding("."), Value = NumberUnitPreview.SeparatorItem };
        trigger.Setters.Add(new Setter(UIElement.IsEnabledProperty, false));
        trigger.Setters.Add(new Setter(Control.TemplateProperty, new ControlTemplate(typeof(ComboBoxItem)) { VisualTree = line }));
        style.Triggers.Add(trigger);
        return style;
    });

    internal static void OnUnitChanged(object sender, SelectionChangedEventArgs e)
    {
        // Выбор не всплывает к таблице: у неё свой SelectionChanged (прокрутка, выделение).
        e.Handled = true;
        if (sender is ComboBox { DataContext: DataRowView view, SelectedItem: string label }
            && !string.Equals(view.Row[NumberUnitPreview.UnitColumn] as string, label, StringComparison.Ordinal))
        {
            NumberUnitPreview.Select(view.Row, label);
        }
    }
}
