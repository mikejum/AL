using System;
using System.Collections.Generic;
using System.Data;
using System.Windows;
using System.Windows.Controls;
using AL.Services;

namespace AL.Views;

/// <summary>
/// РАСКЛАДКА СТОЛБЦОВ, единая для всех таблиц приложения.
///
/// Правило простое: у каждого столбца СВОЯ ширина по умолчанию (в пикселях), и её можно
/// растащить мышью за границу заголовка. Столбцы под ширину окна НЕ подгоняются — когда их
/// суммарная ширина превышает окно, появляется горизонтальная прокрутка; когда меньше —
/// справа остаётся свободное поле (как в таблицах-редакторах). Так данные видно в самой
/// таблице, а не только в режиме «Форма».
///
/// Прежнее правило «первый текстовый столбец растягивается (Star)» отменено: именно оно
/// сжимало главный столбец «Название» до нечитаемого, когда столбцов много. Фиксированная
/// ширина заодно убирает промаргивание заголовков при вертикальной прокрутке (Auto
/// пересчитывался по видимым строкам).
///
/// Значки («Сч», «Вщ», «Пл») — по содержимому: их размер постоянен и промаргивания не даёт.
///
/// ШИРИНЫ ЗАПОМИНАЮТСЯ МЕЖДУ СЕАНСАМИ только у таблиц справочников и отчётов — тех, кому
/// заведён <see cref="GridStatePersistence"/>. У таблиц окон операций (признак
/// <see cref="UniformProperty"/>) правка ширины живёт, пока открыто окно: окно одноразовое,
/// и помнить в нём нечего.
/// </summary>
public static class GridColumns
{
    /// <summary>
    /// ЕДИНАЯ наименьшая ширина ЛЮБОГО столбца — по ширине значковых столбцов «Сч»/«Вщ»/«Пл».
    /// Ужимать разрешаем все столбцы до одного и того же минимума, чтобы у соседних полей
    /// (например, «Пл» и «№») нижняя граница была общей, а не разной.
    /// </summary>
    public const double MinAny = 34;

    /// <summary>Ширина по умолчанию: главный (первый) текстовый столбец — пошире.</summary>
    internal const double DefaultFirstText = 220;

    /// <summary>Ширина по умолчанию для прочих текстовых столбцов.</summary>
    internal const double DefaultText = 150;

    /// <summary>Ширина по умолчанию для числовых столбцов.</summary>
    internal const double DefaultNumber = 80;

    /// <summary>Ширина по умолчанию для столбцов с датой.</summary>
    private const double DefaultDate = 120;

    public static void Apply(DataGrid grid, DataView view)
    {
        if (view.Table is not { } table)
        {
            return;
        }

        // Прокрутка ПО НАДОБНОСТИ и свободное изменение ширины столбцов мышью.
        ScrollViewer.SetHorizontalScrollBarVisibility(grid, ScrollBarVisibility.Auto);
        grid.CanUserResizeColumns = true;

        var firstText = true;

        foreach (var col in grid.Columns)
        {
            var path = col.SortMemberPath;

            // Шаблонный столбец без колонки-источника (на всякий случай) — по содержимому.
            if (string.IsNullOrEmpty(path) || !table.Columns.Contains(path))
            {
                col.Width = DataGridLength.Auto;
                continue;
            }

            var type = table.Columns[path]!.DataType;

            // ЗНАЧКОВЫЙ СТОЛБЕЦ — ПО СОДЕРЖИМОМУ, КАКИМ БЫ ЧИСЛОМ НИ ХРАНИЛОСЬ ЗНАЧЕНИЕ (замечено
            // пользователем, 22.09.2026): «Фт» («ТипОбъекта», 0/1/2) шёл числовой ветвью и получал
            // пиксельную ширину числового поля — шире «Сч», и эта ширина ещё и запоминалась.
            // Узнаём по шаблону ячейки, как у таблиц из разметки (ApplyToColumn).
            if (col is DataGridTemplateColumn)
            {
                col.MinWidth = MinAny;
                col.Width = DataGridLength.Auto;
                continue;
            }

            // Значки «Сч»/«Вщ»/«Пл» (bool) — по содержимому: их ширина постоянна и задаёт
            // общий минимум для всех прочих столбцов.
            if (type == typeof(bool))
            {
                col.MinWidth = MinAny;
                col.Width = DataGridLength.Auto;
                continue;
            }

            if (IsNumeric(type))
            {
                col.MinWidth = MinAny;
                col.Width = new DataGridLength(DefaultNumber);
                continue;
            }

            if (type == typeof(System.DateTime))
            {
                col.MinWidth = MinAny;
                col.Width = new DataGridLength(DefaultDate);
                continue;
            }

            // Текстовые: у первого (обычно «Название») ширина побольше, у прочих — обычная.
            col.MinWidth = MinAny;
            col.Width = new DataGridLength(firstText ? DefaultFirstText : DefaultText);
            firstText = false;
        }
    }

    private static bool IsNumeric(System.Type type)
        => type == typeof(int) || type == typeof(long) || type == typeof(short)
           || type == typeof(double) || type == typeof(decimal) || type == typeof(float);

    // ==================== Таблицы, заданные РАЗМЕТКОЙ ====================

    /// <summary>
    /// ТО ЖЕ ПРАВИЛО — ТАБЛИЦАМ, У КОТОРЫХ СТОЛБЦЫ ОПИСАНЫ В РАЗМЕТКЕ (окна операций, ярлыки
    /// «Было» и «Станет»). <see cref="Apply"/> сюда не годится: он смотрит на ТИПЫ столбцов
    /// таблицы данных, а у этих таблиц источник — строки-объекты, а не DataTable.
    ///
    /// Ставится в разметке одним признаком: <c>views:GridColumns.Uniform="True"</c>.
    ///
    /// ЗАЧЕМ ОДИН ПРИЗНАК ВМЕСТО ПРАВКИ КАЖДОГО СТОЛБЦА. Столбцов под сотню в полутора десятках
    /// окон; проставь мы ширины руками, они разъехались бы при первой же правке — и разъезжались
    /// уже не раз («Название» то 140, то 160, то 200, наименьшая ширина у каждого своя). Правило
    /// живёт в одном месте, и таблицы разметки следуют ему наравне с построенными в коде.
    ///
    /// ЧТО МЕНЯЕТСЯ ДЛЯ ГЛАЗА: столбцы больше НЕ РАСТЯГИВАЮТСЯ под ширину окна — у каждого своя
    /// ширина, лишнее место остаётся справа, а при нехватке появляется горизонтальная прокрутка.
    /// Ровно как в «Текущих объектах» и прочих таблицах Системы.
    /// </summary>
    public static readonly DependencyProperty UniformProperty =
        DependencyProperty.RegisterAttached("Uniform", typeof(bool), typeof(GridColumns),
            new PropertyMetadata(false, OnUniformChanged));

    public static void SetUniform(DependencyObject element, bool value)
        => element.SetValue(UniformProperty, value);

    public static bool GetUniform(DependencyObject element)
        => (bool)element.GetValue(UniformProperty);

    private static void OnUniformChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not DataGrid grid || e.NewValue is not true)
        {
            return;
        }

        // РАЗ И НАВСЕГДА, А НЕ НА КАЖДЫЙ ПОКАЗ. Ярлыки «Было»/«Станет» — обычный TabControl:
        // уходя с ярлыка, таблица выгружается, возвращаясь — загружается снова. Подпишись мы
        // на Loaded насовсем, всякий возврат на ярлык затирал бы ширины, только что растащенные
        // мышью, — то есть отменял бы ровно то, ради чего правило и заводилось.
        if (grid.IsLoaded)
        {
            ApplyMarkup(grid);
        }
        else
        {
            void Once(object? sender, RoutedEventArgs args)
            {
                grid.Loaded -= Once;
                ApplyMarkup(grid);
            }

            grid.Loaded += Once;
        }

        // СТОЛБЦЫ, ДОСТРОЕННЫЕ КОДОМ, тоже подчиняются правилу. Окна операций вставляют
        // столбцы пользовательских свойств справочника после «Названия» (AddPropColumns), и
        // происходит это в своём такте — полагаться на то, чей Loaded придёт раньше, нельзя.
        // Слушаем сам список столбцов: что бы в него ни попало и когда бы то ни было,
        // ширина ему достанется та же, что соседям.
        if (grid.Columns is System.Collections.Specialized.INotifyCollectionChanged watched)
        {
            watched.CollectionChanged += (_, args) =>
            {
                if (args.NewItems is null)
                {
                    return;
                }

                foreach (var added in args.NewItems)
                {
                    if (added is DataGridColumn column)
                    {
                        ApplyToColumn(column);
                    }
                }
            };
        }
    }

    /// <summary>Числовые столбцы — по кратким и полным заголовкам, принятым в Системе.</summary>
    private static readonly HashSet<string> NumberHeaders = new(StringComparer.CurrentCultureIgnoreCase)
    {
        "К", "М", "Н", "Рв", "Пл", "№", "Кол-во", "Количество", "Масса", "Номинал", "Сумма", "Цена",
    };

    /// <summary>Столбцы с датой и временем.</summary>
    private static readonly HashSet<string> DateHeaders = new(StringComparer.CurrentCultureIgnoreCase)
    {
        "Поступил", "Выбыл", "Дата", "Срок", "Момент",
    };

    /// <summary>Главный столбец записи — ему ширина побольше, как «Названию» в таблицах.</summary>
    private static readonly HashSet<string> NameHeaders = new(StringComparer.CurrentCultureIgnoreCase)
    {
        "Название", "Объект", "Вещество", "Имя",
    };

    private static void ApplyMarkup(DataGrid grid)
    {
        ScrollViewer.SetHorizontalScrollBarVisibility(grid, ScrollBarVisibility.Auto);
        grid.CanUserResizeColumns = true;

        foreach (var col in grid.Columns)
        {
            ApplyToColumn(col);
        }
    }

    /// <summary>Ширина ОДНОГО столбца по общему правилу.</summary>
    private static void ApplyToColumn(DataGridColumn col)
    {
        col.MinWidth = MinAny;

        // ЗНАЧКОВЫЕ СТОЛБЦЫ («Тип», «Сч», «Вщ», «Пл») — по содержимому: их ширина постоянна.
        // Узнаём по шаблону ячейки, а не по заголовку: у «Пл» заголовок один и тот же и там,
        // где это значок, и там, где число.
        if (col is DataGridTemplateColumn)
        {
            col.Width = DataGridLength.Auto;
            return;
        }

        var header = Lang.Ru(col.Header as string) ?? string.Empty;
        col.Width = new DataGridLength(
            NumberHeaders.Contains(header) ? DefaultNumber
            : DateHeaders.Contains(header) ? DefaultDate
            : NameHeaders.Contains(header) ? DefaultFirstText
            : DefaultText);
    }
}
