using System.Data;
using AL.Services;
using CommunityToolkit.Mvvm.ComponentModel;

namespace AL.ViewModels;

/// <summary>
/// РЕЖИМ «ФОРМА» ИТОГА «ТРАССИРОВКИ» (решение пользователя, 15.10.2026) – как в «Остатках и оборотах», общим механизмом
/// (<see cref="TransposedForm"/>): строками формы становятся числовые столбцы итога («Фаза» – «Остатки», «Измеритель» – поле с
/// единицей), столбцами – строки итога (подпись с точками по ступени). Текущий столбец – выбранная строка итога.
/// </summary>
public partial class TraceSetupViewModel
{
    private readonly TransposedForm _form = new();

    /// <summary>Повёрнутая таблица – окну (TransposedFormGrid строит её столбцы).</summary>
    public TransposedForm Form => _form;

    public DataView FormView => _form.View;

    /// <summary>Номер пересборки столбцов формы – по нему окно перестраивает сетку.</summary>
    public int FormColumnsVersion => _form.Version;

    /// <summary>Родство столбцов формы с текущим (подсветка, как у строк итога).</summary>
    public IReadOnlyList<int> FormRelations => _form.Relations;

    /// <summary>Режим «Форма» итога (переключатель «Таблица/Форма» нижней панели).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsTableMode), nameof(ResultMode))]
    private bool _isFormMode;

    public bool IsTableMode => !IsFormMode;

    /// <summary>Текущая строка формы (номер в повёрнутой таблице; -1 – нет).</summary>
    [ObservableProperty]
    private int _formRowIndex = -1;

    partial void OnIsFormModeChanged(bool value)
    {
        if (value)
        {
            RebuildForm();
        }
    }

    partial void OnResultViewChanged(DataView? value)
    {
        if (IsFormMode)
        {
            RebuildForm();
        }

        ReloadChart();
    }

    /// <summary>
    /// Режим просмотра итога уровнями: 0 – таблица, 1 – форма, 3 – «СЕТЬ» (решение пользователя, 19.10.2026: в переключатель режима, к
    /// «Таблице» и «Форме»; прежде – отдельная кнопка). Сеть – окно поверх итога со своим «Назад», поэтому выбор «Сети» открывает его,
    /// а переключатель остаётся на прежнем режиме: вернулись из сети – таблица или форма, как были.
    /// </summary>
    public int ResultMode
    {
        get => IsFormMode ? 1 : 0;
        set
        {
            RememberResultMode(value);
            if (value == 3)
            {
                OpenNet();
                // Переключатель отпускает выбор после применения – прежний режим показываем тактом позже.
                System.Windows.Application.Current?.Dispatcher.BeginInvoke(() => OnPropertyChanged(nameof(ResultMode)),
                    System.Windows.Threading.DispatcherPriority.Background);
                return;
            }

            IsFormMode = value == 1;
            OnPropertyChanged();
        }
    }

    /// <summary>
    /// Последний режим итога каждого отчёта: таблица, форма или сеть. Скрытый расчёт для листа форм его не меняет.
    /// </summary>
    private string ResultModeKey => ReportViewMemory.Key(ReportViewMemory.TraceMode, ReportName);

    private void RememberResultMode(int mode)
    {
        if (Embedded || Quiet)
        {
            return;
        }

        var s = UserSettings.Current;
        if (s.GetViewMode(ResultModeKey, 0) != mode)
        {
            s.SetViewMode(ResultModeKey, mode);
            s.Save();
        }
    }

    private int RememberedMode => Embedded || Quiet ? 0 : UserSettings.Current.GetViewMode(ResultModeKey, UserSettings.Current.GetViewMode(ReportViewMemory.TraceMode, 0));

    /// <summary>Форма – сразу после построения (у вывода уровнями); сеть – отдельно, когда окно итога уже на экране.</summary>
    private void ApplyRememberedMode()
    {
        var mode = RememberedMode;
        if (mode is 0 or 1 && ShowsGroups && IsFormMode != (mode == 1))
        {
            IsFormMode = mode == 1;
            OnPropertyChanged(nameof(ResultMode));
        }
    }

    /// <summary>Запомнена «Сеть» и она доступна (один объект) – открыть её поверх итога.</summary>
    internal void OpenRememberedNet()
    {
        if (RememberedMode == 3 && ShowsNet && Page == ResultPage)
        {
            OpenNet();
        }
    }


    /// <summary>«Сеть» – только по одному объекту и не в форме листа.</summary>
    public string ResultModes => ShowsNet ? "0,1,3" : "0,1";

    private bool ShowsNet => RootIds.Count == 1 && !Embedded;

    /// <summary>ОКНО «СЕТЬ» – КОПИЯ «ИСТОРИИ» (11.10.2026); данные ей даёт обход «Трассировки» (и при «Сделать текущим» – от нового объекта).</summary>
    public void OpenNet()
    {
        var returnToPrevious = false;
        var window = new TraceHistoryViewModel(_repo, _appState, _dialog, _shell, RootId, RootName, NetSource, Upward)
        {
            // Поля труда сети – по настройкам отчёта (окно «Данные»; решение пользователя, 17.10.2026).
            ShowWork = LaborShownInReport, ShowSpent = SpentShownInReport, ShowConsumed = ConsumedShownInReport,
            // ИЗМЕРИТЕЛИ – КАК В ИТОГЕ (решение пользователя, 19.10.2026): только выбранные в окне «Данные», каждый своим столбцом, сокращение и
            // единица строкой ниже; «Числа» и списка единиц в отчёте нет. Числа узлов – в выбранных единицах (NetLaborOf().Scale).
            ShowNumber = false,
            ReportUnits = ColumnHeads(Columns()).GroupBy(h => h.Key).ToDictionary(g => g.Key, g => g.First().Unit),
            ReportMeasures = Shown(),
            HideZeros = HideZeros,
            ShowMissingMeasures = UseFactors,
            // Переключатель режима вместо «Назад» (19.10.2026): таблица или форма – сеть закрывается, итог в выбранном режиме.
            ResultModes = ResultModes,
            SwitchMode = mode => ResultMode = mode,
            HeaderOf = HeaderFor,
            MemoStore = _netMemo,   // узлы, прочитанные построением итога (21.10.2026)
            ResultBack = () => returnToPrevious = true,
        };
        if (window.Load())
        {
            _shell.ShowModal(window, blocksMenu: false);
            // Сеть уже закрыта. Продолжаем «Назад» в том же вызове, прежде чем WPF успеет показать таблицу/диаграмму под ней.
            if (returnToPrevious && ReferenceEquals(_shell.OverlayContent, this))
            {
                BackCommand.Execute(null);
            }
        }
    }

    /// <summary>
    /// ДАННЫЕ СЕТИ (ошибки пользователя, 27.10.2026). Ярлык направления отчёта – обход по его условиям, до итоговых объектов; встречный –
    /// справочный, вся сеть (<see cref="Trace(int, bool?, bool, int?)"/>). Обход пуст (вверх у невыбывшего объекта будущего нет,
    /// 25.10.2026) – КОРЕНЬ ВСЁ РАВНО ЕСТЬ, один: прежде ярлык оставался пустым.
    /// </summary>
    internal AL.Data.ObjectHistoryItem? NetSource(int id, bool up)
    {
        using var build = ReportBuild.Scope();
        ReportBuild.Check();
        var reference = up != Upward;
        if (Trace(id, up, reference).Root is { } r)
        {
            return ToHistory(r, !reference, NetLaborOf());
        }

        return Trace(id, !up, reference: true, depth: 1).Root is { } self
            ? ToHistory(self, false, NetLaborOf()) with { Children = new List<AL.Data.ObjectHistoryItem>(), Truncated = false, PartsUnknown = false }
            : null;
    }

    /// <summary>Собрать повёрнутую таблицу по итогу (строки итога – столбцами, числовые столбцы – строками).</summary>
    private void RebuildForm()
    {
        var keep = FormRowIndex;
        var view = ResultView;
        var rows = view?.Cast<DataRowView>().ToList() ?? new List<DataRowView>();
        var table = view?.Table;
        _form.Begin(Array.Empty<ReportFormNameColumn>(), rows.Select(r => (
            r.Row.Table.Columns.Count > 0 ? (r[0]?.ToString() ?? string.Empty).Trim() : string.Empty,
            r.Row.Table.Columns.Contains("__indent") && r["__indent"] is int d ? d : 0)).ToList());

        // Столбцы объявлены – окну до заполнения строк (сперва столбцы, потом данные).
        OnPropertyChanged(nameof(FormView));
        OnPropertyChanged(nameof(FormColumnsVersion));
        OnPropertyChanged(nameof(FormRelations));

        if (table is not null)
        {
            var heads = table.ExtendedProperties[TraceColumnHead.TableKey] as IReadOnlyList<TraceColumnHead>
                        ?? Array.Empty<TraceColumnHead>();
            for (var k = 1; k < table.Columns.Count; k++)
            {
                var name = table.Columns[k].ColumnName;
                if (name.StartsWith("__", StringComparison.Ordinal))
                {
                    continue;
                }

                var head = heads.FirstOrDefault(h => h.Key == name.Trim());
                var field = Lang.Field(head?.Field ?? name.Trim());
                var measure = head is { Unit.Length: > 0 } ? $"{field} ({head.Unit})" : field;
                _form.Add(Array.Empty<string>(), Lang.T(TraceColumnHead.Group), measure,
                    i => rows[i][name]?.ToString() ?? string.Empty);
            }
        }

        FormRowIndex = keep >= 0 && keep < _form.Table.Rows.Count ? keep : _form.Table.Rows.Count > 0 ? 0 : -1;
    }

    /// <summary>Текущий столбец формы (номер среди столбцов значений): родство и выбранная строка итога.</summary>
    public void SetFormColumn(int index)
    {
        _form.SetColumn(index);
        OnPropertyChanged(nameof(FormRelations));
        if (index >= 0 && ResultView is { } view && index < view.Count && !ReferenceEquals(ResultSelected?.Row, view[index].Row))
        {
            ResultSelected = view[index];
        }
    }

    /// <summary>Номер выбранной строки итога среди показанных (для текущего столбца формы); -1 – нет.</summary>
    public int ResultSelectedIndex
    {
        get
        {
            if (ResultView is not { } view || ResultSelected is not { } sel)
            {
                return -1;
            }

            for (var i = 0; i < view.Count; i++)
            {
                if (ReferenceEquals(view[i].Row, sel.Row))
                {
                    return i;
                }
            }

            return -1;
        }
    }
}
