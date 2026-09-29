using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Data;
using System.Globalization;
using System.Text;
using AL.Data;
using AL.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace AL.ViewModels;

/// <summary>
/// Базовый отчёт (только просмотр): загрузка данных, поиск, сортировка.
/// </summary>
public abstract partial class ReportViewModelBase : NavItemViewModel, IExportableView
{
    protected readonly IReferenceRepository Repo;
    protected readonly IAppState AppState;
    protected readonly IDialogService Dialog;

    protected DataTable? Data;

    /// <summary>
    /// НАЗВАНИЕ ОПЕРАЦИИ БЕЗ НОМЕРА: «7. Расплавить» → «Расплавить». Берётся из
    /// <see cref="NavItemViewModel.Title"/>, чтобы не заводить второго источника имён —
    /// разойдись они, в заголовке окна стояло бы одно, а в меню другое.
    /// </summary>
    protected string OperationName
    {
        get
        {
            // ПО ПОДПИСИ МЕНЮ, а не по Title: у семи операций они различаются («Разрезать» —
            // «Разрезать на части», «Разобрать» — «Разобрать/Вынуть»…), и в заголовке окна
            // стояло бы одно слово, а в меню другое — ровно то, чего мы избегаем.
            var t = (MenuTitle ?? Title ?? string.Empty).Trim();
            var dot = t.IndexOf('.');
            return dot >= 0 && dot + 1 < t.Length ? t[(dot + 1)..].Trim() : t;
        }
    }

    /// <summary>
    /// Заголовок ПЕРВОГО окна операции: «1. Выбрать текущий объект: Расплавить». Название
    /// операции в заголовке нужно потому, что окно выбора у всех операций одно и то же, и по
    /// одному «Выбрать текущий объект» не видно, что именно сейчас делается.
    /// </summary>
    ///
    /// ПЕРЕВОДИТСЯ ПО ЧАСТЯМ. Заголовок здесь СОБИРАЕТСЯ из номера, подписи шага и названия
    /// операции, и целиком в словаре его быть не может: сочетаний столько же, сколько
    /// операций. Поэтому переводим слагаемые — каждое из них в словаре есть.
    protected string Step(int number, string caption)
        => $"{number}. {AL.Services.Lang.T(caption)}: {AL.Services.Lang.T(OperationName)}";

    protected ReportViewModelBase(IReferenceRepository repo, IAppState appState, IDialogService dialog)
    {
        Repo = repo;
        AppState = appState;
        Dialog = dialog;
    }

    /// <summary>
    /// Общее состояние приложения для привязок разметки (настройки показа значков
    /// «по умолчанию» в столбцах). Ячейкам таблицы оно доступно через посредник
    /// <see cref="AL.Views.BindingProxy"/>.
    /// </summary>
    public IAppState AppSettings => AppState;

    [ObservableProperty]
    private DataView? _view;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSearchText))]
    private string _searchText = string.Empty;

    public bool HasSearchText => !string.IsNullOrEmpty(SearchText);

    [RelayCommand]
    private void ClearSearch() => SearchText = string.Empty;

    /// <summary>
    /// Сбросить ВСЕ фильтры отчёта к состоянию «без отбора»: строку поиска и все
    /// дополнительные отборы (значки, номера, дата-время). Общий приём для всех окон
    /// текущих объектов и операций — конкретные отборы обнуляет <see cref="ClearFilters"/>.
    /// </summary>
    [RelayCommand]
    private void ResetFilters()
    {
        SearchText = string.Empty;
        ClearFilters();
    }

    /// <summary>
    /// Обнулить дополнительные отборы отчёта (значки, номера, дата-время) и перечитать
    /// данные. Базовый отчёт своих отборов, кроме поиска, не имеет; переопределяется
    /// в окнах текущих объектов и операций.
    /// </summary>
    protected virtual void ClearFilters()
    {
    }

    partial void OnSearchTextChanged(string value) => ApplyFilter();

    /// <summary>Загрузить/пересчитать отчёт.</summary>
    [RelayCommand]
    public void Load()
    {
        try
        {
            var fresh = BuildData();

            if (fresh is null)
            {
                Data = null;
                View = null;
                SelectedRow = null;
                OnPropertyChanged(nameof(RecordPosition));
                NotifyNavCommands();
                return;
            }

            if (Data is not null && HaveSameColumns(Data, fresh))
            {
                try
                {
                    // Обновляем строки в существующей таблице: DataView и колонки грида
                    // не пересоздаются, поэтому таблица не «мигает» пустой при перезагрузке.
                    //
                    // BeginLoadData/EndLoadData обязательны. Без них таблица привязана к
                    // гриду всё время перезаполнения: сначала он видит её пустой, потом
                    // строки добавляются по одной, и каждая вызывает пересчёт. На глаз
                    // это и есть «промаргивание недостроенной таблицы» — тем заметнее,
                    // чем больше строк. Между Begin и End уведомления и перестроение
                    // индексов отключены, поэтому грид получает одно обновление в конце.
                    Data.BeginLoadData();
                    try
                    {
                        Data.Rows.Clear();
                        foreach (DataRow r in fresh.Rows)
                        {
                            Data.ImportRow(r);
                        }

                        Data.AcceptChanges();
                    }
                    finally
                    {
                        Data.EndLoadData();
                    }
                }
                catch
                {
                    // Если обновление «на месте» сорвалось — заменяем таблицу целиком,
                    // чтобы отчёт не остался в сломанном состоянии до перекомпиляции.
                    Data = fresh;
                    View = Data.DefaultView;
                }
            }
            else
            {
                Data = fresh;
                View = Data.DefaultView;
            }

            ApplyFilter();
            // В режиме «Форма» после перезагрузки сразу выделяем первую запись —
            // иначе форма остаётся пустой (например, при возврате в отчёт, который
            // уже находится в режиме формы: смена IsFormMode не срабатывает).
            SelectedRow = IsFormMode && View is { Count: > 0 } ? View[0] : null;
            OnPropertyChanged(nameof(RecordPosition));
            NotifyNavCommands();

            // ПОСЛЕ КАЖДОЙ ЗАГРУЗКИ — крючок окна. Нужен переходам, которым надо выделить
            // определённую строку: список перечитывается и при открытии окна, и при смене
            // отбора, и всякий раз выделение снимается строкой выше (решение пользователя,
            // 12.09.2026: «Посмотреть резерв» выделения не показывал).
            AfterLoad();
        }
        catch (Exception ex)
        {
            // СООБЩЕНИЕ — ОТЛОЖЕННО, а не отсюда.
            //
            // Экраны отчётов строятся из обработчика «окно загружено», то есть ПОСРЕДИ
            // раскладки окна. Сообщение показывается встроенным окном, а оно останавливает
            // работу и ждёт ответа (вложенный цикл сообщений). Останавливать раскладку изнутри
            // неё самой нельзя: панель сообщения не успевает разместиться и нарисоваться, и
            // программа замирает намертво — на экране остаётся прежняя страница, а ответить
            // не на что. Откладываем показ до конца раскладки: к этому времени окно уже на
            // экране, и сообщение ведёт себя как обычно.
            var text = $"Не удалось построить отчёт «{Title}».\n{ex.Message}";
            var app = System.Windows.Application.Current;
            if (app is null)
            {
                Dialog.ShowError(text);
                return;
            }

            app.Dispatcher.BeginInvoke(new Action(() => Dialog.ShowError(text)),
                System.Windows.Threading.DispatcherPriority.Background);
        }
    }

    /// <summary>
    /// Окну есть что доделать после загрузки списка (по умолчанию — нечего). Списки объектов
    /// выделяют здесь строку, ради которой был переход.
    /// </summary>
    protected virtual void AfterLoad()
    {
    }

    public string ExportTitle => Title;

    /// <summary>
    /// Сохранить текущую таблицу (с учётом фильтра и сортировки) в файлы Access и Excel.
    /// </summary>
    public void ExportCurrent(string accessPath, string excelPath)
        => ExportHelper.Run(View, Title, Repo, Dialog, accessPath, excelPath);

    /// <summary>Совпадают ли колонки двух таблиц по количеству и именам (в порядке).</summary>
    private static bool HaveSameColumns(DataTable a, DataTable b)
    {
        if (a.Columns.Count != b.Columns.Count)
        {
            return false;
        }

        for (var i = 0; i < a.Columns.Count; i++)
        {
            if (!string.Equals(a.Columns[i].ColumnName, b.Columns[i].ColumnName, StringComparison.Ordinal))
            {
                return false;
            }
        }

        return true;
    }

    // ==================== Режим формы и навигация ====================

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsTableMode))]
    private bool _isFormMode;

    public bool IsTableMode => !IsFormMode;

    [ObservableProperty]
    private DataRowView? _selectedRow;

    public ObservableCollection<FieldEntry> CurrentFields { get; } = new();

    public string RecordPosition
    {
        get
        {
            var total = View?.Count ?? 0;
            if (total == 0)
            {
                return "0 / 0";
            }

            var idx = CurrentIndex();
            return $"{(idx < 0 ? 0 : idx + 1)} / {total}";
        }
    }

    partial void OnIsFormModeChanged(bool value)
    {
        if (value && SelectedRow is null && View is { Count: > 0 })
        {
            SelectedRow = View[0];
        }

        // Запоминаем режим просмотра (Таблица/Форма) между сеансами.
        UserSettings.Current.SetFormMode(Title, value);
        UserSettings.Current.Save();
    }

    private bool _activated;

    /// <summary>Первый ли это вход в отчёт в текущем сеансе (для инициализации фильтра).</summary>
    protected bool FirstActivation()
    {
        if (_activated)
        {
            return false;
        }

        _activated = true;
        return true;
    }

    /// <summary>Восстановить сохранённый режим просмотра (Таблица/Форма) для этого отчёта.</summary>
    protected void RestoreFormMode() => IsFormMode = UserSettings.Current.GetFormMode(Title, IsFormMode);

    partial void OnSelectedRowChanged(DataRowView? value)
    {
        RebuildCurrentFields(value);
        OnPropertyChanged(nameof(RecordPosition));
        OnPropertyChanged(nameof(SelectedIsMoney));
        // Значок «Посмотреть резерв» доступен только на зарезервированной строке. Свойство
        // живёт в списках объектов (см. CurrentObjectsViewModel.SelectedIsReserved), и здесь
        // о нём достаточно сказать по имени: привязка разбирается по самому окну.
        OnPropertyChanged("SelectedIsReserved");
        NotifyNavCommands();
    }

    /// <summary>
    /// ВЫБРАННАЯ СТРОКА — ДЕНЕЖНЫЙ ОБЪЕКТ. Тип объекта в базе не хранится, он выводится из
    /// числовых полей и приходит в таблицу служебным столбцом «ТипОбъекта» (0 — штучный,
    /// 1 — весовой, 2 — денежный) — тем самым, по которому рисуется значок в столбце «Тип».
    ///
    /// Нужен значку «Посмотреть валюту»: у неденежного объекта валюты нет, и значок притушен.
    /// В таблицах без этого столбца (справочники, отчёты) — всегда «нет».
    /// </summary>
    public bool SelectedIsMoney
    {
        get
        {
            if (SelectedRow is not { } row
                || !row.Row.Table.Columns.Contains("ТипОбъекта")
                || row["ТипОбъекта"] is null or System.DBNull)
            {
                return false;
            }

            try
            {
                return System.Convert.ToInt32(row["ТипОбъекта"]) == 2;
            }
            catch
            {
                return false;
            }
        }
    }

    [RelayCommand(CanExecute = nameof(CanGoBack))]
    private void FirstRecord() => MoveTo(0);

    [RelayCommand(CanExecute = nameof(CanGoBack))]
    private void PrevRecord() => MoveTo(CurrentIndex() - 1);

    [RelayCommand(CanExecute = nameof(CanGoForward))]
    private void NextRecord() => MoveTo(CurrentIndex() + 1);

    [RelayCommand(CanExecute = nameof(CanGoForward))]
    private void LastRecord() => MoveTo((View?.Count ?? 0) - 1);

    /// <summary>Есть ли запись ПЕРЕД текущей (иначе «Первая»/«Предыдущая» недоступны — притушены).
    /// При отсутствии выделения (idx = -1) кнопки активны: они выберут первую запись.</summary>
    private bool CanGoBack()
    {
        var total = View?.Count ?? 0;
        return total > 0 && CurrentIndex() != 0;
    }

    /// <summary>Есть ли запись ПОСЛЕ текущей (иначе «Следующая»/«Последняя» недоступны — притушены).</summary>
    private bool CanGoForward()
    {
        var total = View?.Count ?? 0;
        return total > 0 && CurrentIndex() != total - 1;
    }

    /// <summary>Пересчитать доступность кнопок навигации (после смены записи/данных/фильтра).</summary>
    private void NotifyNavCommands()
    {
        FirstRecordCommand.NotifyCanExecuteChanged();
        PrevRecordCommand.NotifyCanExecuteChanged();
        NextRecordCommand.NotifyCanExecuteChanged();
        LastRecordCommand.NotifyCanExecuteChanged();
    }

    private void MoveTo(int index)
    {
        if (View is null || View.Count == 0)
        {
            return;
        }

        index = Math.Clamp(index, 0, View.Count - 1);
        SelectedRow = View[index];
    }

    private int CurrentIndex()
    {
        if (View is null || SelectedRow is null)
        {
            return -1;
        }

        for (var i = 0; i < View.Count; i++)
        {
            if (View[i].Row == SelectedRow.Row)
            {
                return i;
            }
        }

        return -1;
    }

    /// <summary>
    /// КОНЕЦ ТОЙ ЖЕ МИНУТЫ. Поля отбора задают время с точностью до минуты, а моменты в базе
    /// пишутся с секундами: граница «по 14:07» без этого отсекала всё, что случилось в 14:07:01
    /// и позже. Если секунды в границе заданы явно, ничего не прибавляем. У самого края оси
    /// времени (31-12-9999) прибавлять нечего — возвращаем край.
    /// </summary>
    protected static DateTime EndOfMinute(DateTime moment)
    {
        if (moment.Second != 0 || moment.Millisecond != 0)
        {
            return moment;
        }

        // ТОЛЬКО ЦЕЛЫЕ СЕКУНДЫ. ACE (Access) долей секунды НЕ ХРАНИТ, и значение с
        // миллисекундами, отданное запросу параметром, он отвергает с «Data type mismatch in
        // criteria expression» — отчёт не строится вовсе. Во всей программе моменты
        // округляются до секунды или до минуты именно поэтому; здесь было .999 — и оба списка
        // операций перестали открываться.
        var rest = TimeSpan.FromSeconds(59);

        // Верхний край оси времени — тоже без долей секунды.
        var max = DateTime.MaxValue.AddTicks(-(DateTime.MaxValue.Ticks % TimeSpan.TicksPerSecond));
        return max - moment < rest ? max : moment + rest;
    }

    /// <summary>
    /// ВРЕМЯ ИЗ ПОЛЯ ОТБОРА — ТОЛЬКО «ЧЧ:ММ». Общий разбор промежутка понимает одинокое число
    /// как СУТКИ: набрав «13» (имея в виду час дня), пользователь сдвигал границу отбора на
    /// тринадцать суток вперёд — и в «текущих» появлялись плановые объекты на две недели
    /// вперёд, а в поле по-прежнему стояло «13». Не разобрали — возвращаем null, и зовущий
    /// сам решает, чем заменить.
    /// </summary>
    protected static TimeSpan? ParseClockTime(string? text)
    {
        var v = (text ?? string.Empty).Trim();
        if (v.Length == 0)
        {
            return null;
        }

        string[] formats = { @"hh\:mm", @"h\:mm", @"hh\:mm\:ss", @"h\:mm\:ss" };
        return TimeSpan.TryParseExact(v, formats, CultureInfo.InvariantCulture, out var t)
               && t >= TimeSpan.Zero && t < TimeSpan.FromDays(1)
            ? t
            : (TimeSpan?)null;
    }

    private void RebuildCurrentFields(DataRowView? row)
    {
        CurrentFields.Clear();
        if (Data is null || row is null)
        {
            return;
        }

        DataRow dr;
        try { dr = row.Row; } catch { return; }
        if (dr.RowState is DataRowState.Detached or DataRowState.Deleted)
        {
            return;
        }

        foreach (DataColumn col in Data.Columns)
        {
            if (string.Equals(col.ColumnName, "ID", StringComparison.OrdinalIgnoreCase)
                || (AL.Data.ServiceColumn.Is(col) && !ShowsServiceInForm(col)))
            {
                continue; // служебные столбцы (см. ServiceColumn) в форме не показываем
            }

            try
            {
                var entry = MapFormField(col, dr);
                if (entry is not null)
                {
                    CurrentFields.Add(entry);
                }
            }
            catch
            {
                // Проблемное поле пропускаем, чтобы не рушить всю форму.
            }
        }
    }

    /// <summary>
    /// СЛУЖЕБНЫЙ СТОЛБЕЦ, КОТОРЫЙ ФОРМЕ ВСЁ-ТАКИ НУЖЕН. Служебные столбцы (см. ServiceColumn)
    /// в форме не показываются: числом они ничего не говорят, а в таблице по ним рисуется
    /// значок. Исключение — те, для которых у формы ЕСТЬ свой значок: списки объектов так
    /// показывают «Тип» (штучный/весовой/денежный). Без этого крючка форма молчала бы о том,
    /// что таблица показывает столбцом.
    /// </summary>
    protected virtual bool ShowsServiceInForm(DataColumn col) => false;

    /// <summary>
    /// Построить строку режима «Форма» для одного столбца. По умолчанию — название
    /// столбца как есть и текстовое значение. Отчёты переопределяют, чтобы давать
    /// полные названия и значки. Возврат null — столбец в форме не показывать.
    /// </summary>
    protected virtual FieldEntry? MapFormField(DataColumn col, DataRow dr)
        => new FieldEntry
        {
            Name = col.ColumnName,
            Value = FormatCell(col, dr[col.ColumnName])
        };

    /// <summary>
    /// Значение ячейки для режима «Форма». Как в режиме «Таблица»: числовой ноль —
    /// пусто; логическое false — пусто, true — «✓»; NULL — пусто.
    /// </summary>
    protected static string FormatCell(DataColumn col, object? v)
    {
        if (v is null or DBNull)
        {
            return string.Empty;
        }

        var t = col.DataType;

        if (t == typeof(bool))
        {
            return v is true ? "✓" : string.Empty;
        }

        if (IsNumeric(t))
        {
            try
            {
                if (Convert.ToDouble(v, System.Globalization.CultureInfo.InvariantCulture) == 0)
                {
                    return string.Empty;
                }
            }
            catch
            {
                // не число — покажем как есть
            }

            // Масса — не более четырёх знаков после запятой (столько же и хранится),
            // иначе в форму попадает длинный «хвост» двоичной дроби.
            if (t == typeof(double) && v is double dv)
            {
                return Math.Round(dv, 4, MidpointRounding.AwayFromZero)
                    .ToString("0.####", System.Globalization.CultureInfo.CurrentCulture);
            }
        }

        return v.ToString() ?? string.Empty;
    }

    private static bool IsNumeric(Type t) =>
        t == typeof(int) || t == typeof(long) || t == typeof(short) || t == typeof(byte) ||
        t == typeof(double) || t == typeof(float) || t == typeof(decimal) ||
        t == typeof(sbyte) || t == typeof(uint) || t == typeof(ulong) || t == typeof(ushort);

    /// <summary>Построить набор данных отчёта.</summary>
    protected abstract DataTable? BuildData();

    protected void ApplyFilter()
    {
        if (View is null || Data is null)
        {
            return;
        }

        try
        {
            if (string.IsNullOrWhiteSpace(SearchText))
            {
                View.RowFilter = string.Empty;
                return;
            }

            var term = EscapeLike(SearchText.Trim());
            var parts = new List<string>();
            foreach (DataColumn col in Data.Columns)
            {
                if (col.DataType == typeof(string))
                {
                    parts.Add($"[{col.ColumnName}] LIKE '*{term}*'");
                }
            }

            View.RowFilter = parts.Count > 0 ? string.Join(" OR ", parts) : string.Empty;
        }
        catch
        {
            View.RowFilter = string.Empty;
        }
        finally
        {
            SyncSelectionAfterFilter();
        }
    }

    /// <summary>
    /// ПОСЛЕ ОТБОРА — ВЕРНУТЬ ТЕКУЩУЮ ЗАПИСЬ В ОТОБРАННОЕ. Отбор меняет только состав View,
    /// а «текущая запись» живёт отдельно (SelectedRow), и по ней строится РЕЖИМ ФОРМЫ. Если
    /// прежняя запись отбором отсеяна, форма оставалась пустой или показывала запись, которой
    /// в отборе уже нет («нашёл, но не показывает»), а счётчик читался как «0 / N».
    ///
    /// Правило: запись уцелела — оставляем её (человек искал не для того, чтобы потерять
    /// место); не уцелела — встаём на первую найденную. Тот же приём, что в «Остатках и
    /// оборотах» (BalanceReportViewModel.ApplyFilter), — там он уже работал.
    /// </summary>
    private void SyncSelectionAfterFilter()
    {
        if (View is null)
        {
            return;
        }

        // Переставляем ТОЛЬКО когда есть что переставлять: прежняя запись была и отбором
        // отсеяна, либо мы в режиме формы (там запись обязана быть — иначе пустой лист).
        // В режиме таблицы без выделения ничего не выделяем: пользователь набирает в поиске,
        // а не просит нас что-то выбрать за него.
        if (CurrentIndex() < 0 && (SelectedRow is not null || IsFormMode))
        {
            SelectedRow = View.Count > 0 ? View[0] : null;
        }

        OnPropertyChanged(nameof(RecordPosition));
        NotifyNavCommands();
    }

    protected static string EscapeLike(string value)
    {
        var sb = new StringBuilder();
        foreach (var ch in value)
        {
            switch (ch)
            {
                case '\'':
                    sb.Append("''");
                    break;
                case '[':
                case ']':
                case '%':
                case '*':
                    sb.Append('[').Append(ch).Append(']');
                    break;
                default:
                    sb.Append(ch);
                    break;
            }
        }

        return sb.ToString();
    }
}
