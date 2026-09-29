using System;
using System.Windows.Controls;
using AL.ViewModels;
using System.Windows;

namespace AL.Views;

/// <summary>Окно результата «Вещественный состав»: список простых элементарных частей.</summary>
public partial class MaterialCompositionView : UserControl
{
    public MaterialCompositionView()
    {
        InitializeComponent();

        // Запас под вертикальную полосу дерева — по системной ширине. В разметке этого не
        // задать: {x:Static} отдаёт число, а столбцу нужна GridLength (см. ColScrollPad).
        ColScrollPad.Width = new System.Windows.GridLength(
            System.Windows.SystemParameters.VerticalScrollBarWidth);

        // Ширины столбцов дерева переживают закрытие окна — как в таблицах.
        Loaded += (_, _) => RestoreTreeWidths();
        Unloaded += (_, _) => SaveTreeWidths();

        // ⚠️ ШИРИНЫ СТОЛБЦОВ ТАБЛИЦЫ И ФОРМЫ ЗАПОМИНАЛИСЬ ТОЛЬКО У ДЕРЕВА (замечено
        // пользователем): у двух других видов окна их никто не отслеживал, и потянутая ручка
        // забывалась при закрытии. Ставим общий механизм таблиц (GridStatePersistence) — тот
        // же, что в списках объектов и операций; ключи раздельные, у видов свои столбцы.
        Loaded += (_, _) =>
        {
            _releaseParts ??= GridStatePersistence.Track(PartsGrid, WidthsKey + ": перечень");
            _releaseForm ??= GridStatePersistence.Track(FormGrid, WidthsKey + ": форма");
        };

        Unloaded += (_, _) =>
        {
            _releaseParts?.Invoke();
            _releaseParts = null;
            _releaseForm?.Invoke();
            _releaseForm = null;
        };
    }

    /// <summary>Отписки слежения за ширинами таблицы и формы (см. GridStatePersistence).</summary>
    private Action? _releaseParts;
    private Action? _releaseForm;

    /// <summary>Ключ, под которым запоминаются ширины столбцов этого окна.</summary>
    private const string WidthsKey = "Вещественный состав";

    /// <summary>Столбцы шапки, ширина которых правится ручкой и запоминается между сеансами.</summary>
    private (string Key, System.Windows.Controls.ColumnDefinition Column)[] SizedColumns => new[]
    {
        ("Время", ColTime),
        ("Номер", ColOp),
        ("Кем", ColType),
        ("Фт", ColObjType),
        ("Сч", ColKp),
        ("Вщ", ColVsh),
        ("Пл", ColPl),
        ("Иерархия", ColTree),
        ("Субъект", ColSubj),
    };

    /// <summary>Вернуть ширины, запомненные в прошлых сеансах.</summary>
    private void RestoreTreeWidths()
    {
        foreach (var (key, column) in SizedColumns)
        {
            var saved = AL.Services.UserSettings.Current.GetColumnWidth(WidthsKey, key);
            if (saved is > 0)
            {
                column.Width = new System.Windows.GridLength(saved.Value);
            }
        }
    }

    /// <summary>Запомнить ширины: пользователь мог потянуть ручку столбца.</summary>
    private void SaveTreeWidths()
    {
        foreach (var (key, column) in SizedColumns)
        {
            var width = column.ActualWidth > 0 ? column.ActualWidth : column.Width.Value;
            if (width > 0)
            {
                AL.Services.UserSettings.Current.SetColumnWidth(WidthsKey, key, width);
            }
        }

        AL.Services.UserSettings.Current.Save();
    }

    /// <summary>
    /// Ручку отпустили — СРАЗУ запоминаем ширины. Ждать закрытия окна нельзя: при выходе из
    /// программы Unloaded может и не прийти вовсе, и правка пропадала бы молча. Таблицы
    /// (GridStatePersistence) запоминают ширину тем же порядком — по окончании перетаскивания.
    /// </summary>
    private void OnColumnDragDone(object sender, System.Windows.Controls.Primitives.DragCompletedEventArgs e)
        => SaveTreeWidths();

    /// <summary>
    /// ШИРИНА СТОЛБЦА — ручкой у его правого края, как граница заголовка в таблице.
    ///
    /// ПОЧЕМУ НЕ РАЗДЕЛИТЕЛЬ. GridSplitter работает В ЗАЧЁТ СОСЕДА: сколько прибавил одному
    /// столбцу, столько отнял у другого, и общей ширины сетки не меняет. Числовые столбцы
    /// поэтому не давались вовсе (соседи упирались в свой наименьший размер), а иерархию
    /// удавалось раздвинуть на считанные точки. Ручка двигает ТОЛЬКО свой столбец: сетка
    /// становится шире, а дальше работает горизонтальная прокрутка — как в таблице.
    ///
    /// Столбец берётся по номеру ручки в сетке, поэтому обработчик один на все столбцы.
    /// Наименьшая ширина — своя у столбца, а где не задана, общая: 26 точек (по значку).
    /// </summary>
    private void OnColumnDrag(object sender, System.Windows.Controls.Primitives.DragDeltaEventArgs e)
    {
        if (sender is not System.Windows.Controls.Primitives.Thumb grip
            || grip.Parent is not System.Windows.Controls.Grid grid)
        {
            return;
        }

        var index = System.Windows.Controls.Grid.GetColumn(grip);
        if (index < 0 || index >= grid.ColumnDefinitions.Count)
        {
            return;
        }

        var column = grid.ColumnDefinitions[index];
        var least = column.MinWidth > 0 ? column.MinWidth : 26d;
        column.Width = new System.Windows.GridLength(
            Math.Max(least, column.ActualWidth + e.HorizontalChange));
    }

    /// <summary>
    /// ДЕРЕВО ПРОКРУТИЛИ ВБОК — ведём за ним шапку. У столбцов дерева своя ширина, под окно
    /// они не подгоняются (как в таблицах), и при нехватке места дерево едет вбок. Шапка —
    /// отдельная сетка над ним — сама бы не двинулась, и заголовки оказались бы не над своими
    /// столбцами. Свою прокрутку шапки пропускаем: иначе она гоняла бы сама себя.
    /// </summary>
    private void OnTreeScrolled(object sender, System.Windows.Controls.ScrollChangedEventArgs e)
    {
        if (HeaderScroll is null || ReferenceEquals(e.OriginalSource, HeaderScroll))
        {
            return;
        }

        // ТОЛЬКО ПРОКРУТКА САМОГО ДЕРЕВА. В той же рамке живут таблица и форма (у них своя
        // прокрутка), и без этой проверки шапка дерева ездила бы вслед за ними.
        if (e.OriginalSource is System.Windows.Controls.ScrollViewer viewer
            && viewer.TemplatedParent is System.Windows.Controls.TreeView)
        {
            HeaderScroll.ScrollToHorizontalOffset(viewer.HorizontalOffset);
        }
    }
    /// <summary>Выбор узла в дереве — модель строит по нему строку пути.</summary>
    private void OnNodeSelected(object sender, RoutedPropertyChangedEventArgs<object> e)
    {
        if (DataContext is MaterialCompositionViewModel vm && e.NewValue is ObjectHistoryNode node)
        {
            vm.CurrentNode = node;
        }
    }
}
