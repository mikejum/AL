using System.Data;
using System.Globalization;
using AL.Data;
using AL.Services;
using AL.Views;
using CommunityToolkit.Mvvm.ComponentModel;

namespace AL.ViewModels;

/// <summary>
/// ЯРЛЫК КОЭФФИЦИЕНТОВ ОДНОГО ВИДА ПАР (решения пользователя, 13.10.2026; см. <see cref="PairFactors"/>): в «Коэффициентах» –
/// пары «Название → Итоговый объект» со значением (добавить, изменить, удалить), в «Архиве цен» – их журнал (правится, как «Архив цен»: действующие пары он не меняет).
/// Ярлык «Основные» – прежняя таблица справочника (М↔П, М↔О, М↔Д), её ведёт ReferenceTableViewModel.
/// </summary>
public sealed partial class PairFactorsViewModel : ObservableObject, IExportableView
{
    private readonly IReferenceRepository _repo;
    private readonly IDialogService _dialog;
    private readonly IShellHost _shell;

    public PairFactorsViewModel(IReferenceRepository repo, IDialogService dialog, IShellHost shell, Factor kind, bool archive)
    {
        _repo = repo;
        _dialog = dialog;
        _shell = shell;
        Kind = kind;
        IsArchive = archive;
    }

    /// <summary>Вид пары (К↔М, К↔П, К↔О, К↔Д, К↔К).</summary>
    public Factor Kind { get; }

    /// <summary>Журнал (правится, как «Архив цен») либо действующие пары.</summary>
    public bool IsArchive { get; }

    /// <summary>Подпись ярлыка – сокращение вида.</summary>
    public string Header => Kind.Column;

    [ObservableProperty]
    private DataView? _view;

    [ObservableProperty]
    private DataRowView? _selected;

    // ==================== Нижняя панель: переключатель «Таблица/Форма», навигация (решение пользователя, 13.10.2026) ====================
    // Как у таблицы справочника: на ярлыке пары нижняя панель окна относится к его таблице, возвращаться для этого на «Основные»
    // не нужно.

    [ObservableProperty]
    private bool _isFormMode;

    /// <summary>Режим «Таблица».</summary>
    public bool IsTableMode => !IsFormMode;

    partial void OnIsFormModeChanged(bool value)
    {
        OnPropertyChanged(nameof(IsTableMode));
        if (value && Selected is null && View is { Count: > 0 })
        {
            Selected = View[0];   // форма показывает запись – как у справочника, первую
        }
    }

    partial void OnSelectedChanged(DataRowView? value) => Refresh();

    partial void OnViewChanged(DataView? value) => Refresh();

    private void Refresh()
    {
        OnPropertyChanged(nameof(RecordPosition));
        OnPropertyChanged(nameof(FormRows));
        OnPropertyChanged(nameof(HasBlock));
        FirstRecordCommand.NotifyCanExecuteChanged();
        PrevRecordCommand.NotifyCanExecuteChanged();
        NextRecordCommand.NotifyCanExecuteChanged();
        LastRecordCommand.NotifyCanExecuteChanged();
    }

    private int CurrentIndex()
    {
        if (View is null || Selected is null)
        {
            return -1;
        }

        for (var i = 0; i < View.Count; i++)
        {
            if (ReferenceEquals(View[i].Row, Selected.Row))
            {
                return i;
            }
        }

        return -1;
    }

    /// <summary>Счётчик «текущая / всего».</summary>
    public string RecordPosition => View is not { Count: > 0 } v ? "0 / 0" : $"{Math.Max(0, CurrentIndex() + 1)} / {v.Count}";

    private void MoveTo(int index)
    {
        if (View is { Count: > 0 } v)
        {
            Selected = v[Math.Clamp(index, 0, v.Count - 1)];
        }
    }

    private bool CanGoBack() => View is { Count: > 0 } && CurrentIndex() != 0;

    private bool CanGoForward() => View is { Count: > 0 } v && CurrentIndex() != v.Count - 1;

    [CommunityToolkit.Mvvm.Input.RelayCommand(CanExecute = nameof(CanGoBack))]
    private void FirstRecord() => MoveTo(0);

    [CommunityToolkit.Mvvm.Input.RelayCommand(CanExecute = nameof(CanGoBack))]
    private void PrevRecord() => MoveTo(CurrentIndex() < 0 ? 0 : CurrentIndex() - 1);

    [CommunityToolkit.Mvvm.Input.RelayCommand(CanExecute = nameof(CanGoForward))]
    private void NextRecord() => MoveTo(CurrentIndex() + 1);

    [CommunityToolkit.Mvvm.Input.RelayCommand(CanExecute = nameof(CanGoForward))]
    private void LastRecord() => MoveTo((View?.Count ?? 1) - 1);

    /// <summary>Строки формы: поле – значение текущей записи (только просмотр; правка – значком «Изменить запись»).</summary>
    public IReadOnlyList<KeyValuePair<string, string>> FormRows
    {
        get
        {
            if (Selected is not { } r)
            {
                return Array.Empty<KeyValuePair<string, string>>();
            }

            var rows = new List<KeyValuePair<string, string>>
            {
                new(Lang.T(PairFactors.Source), r[PairFactors.Source]?.ToString() ?? string.Empty),
                new(Lang.T(PairFactors.Result), r[PairFactors.Result]?.ToString() ?? string.Empty),
                new(Lang.T(Kind.Column), r[Kind.Column] is double v ? FactorRule.Format(v) : string.Empty)
            };
            if (IsArchive)
            {
                rows.Add(new(Lang.T(PairFactors.Moment),
                    r[PairFactors.Moment] is DateTime m ? m.ToString("dd.MM.yyyy HH:mm", CultureInfo.CurrentCulture) : string.Empty));
            }

            return rows;
        }
    }

    /// <summary>У строки журнала есть операция (блок) – «Посмотреть операцию» доступна.</summary>
    public bool HasBlock => IsArchive && Selected?[PairFactors.Block] is int;

    /// <summary>
    /// «ПОСМОТРЕТЬ ОПЕРАЦИЮ» ЖУРНАЛА ПАР – как у строк «Архива цен» (PriceArchiveViewModel.OpenOperations): «Операции» на блоке,
    /// записавшем значение.
    /// </summary>
    public void OpenOperation()
    {
        if (Selected is null)
        {
            _dialog.ShowMessage("Выберите запись.");
            return;
        }

        if (Selected[PairFactors.Block] is not int block)
        {
            _dialog.ShowMessage("Запись внесена пользователем – операции, записавшей её, нет.");
            return;
        }

        var main = System.Windows.Application.Current?.MainWindow?.DataContext as MainViewModel;
        var operations = main?.FindPage<CurrentOperationsViewModel>();
        if (main is null || operations is null)
        {
            _dialog.ShowMessage("Страница «Операции» не найдена.");
            return;
        }

        main.Navigate(operations);
        operations.FocusBlock(block);
    }

    /// <summary>Перечитать ярлык.</summary>
    public void Load()
    {
        try
        {
            var keep = Selected?.Row.Table.Columns.Contains(PairFactors.Id) == true ? Selected[PairFactors.Id] : null;
            var table = IsArchive ? _repo.GetPairFactorArchive(Kind) : _repo.GetPairFactors(Kind);
            View = table.DefaultView;
            ApplySearch();
            Selected = keep is int id ? View.Cast<DataRowView>().FirstOrDefault(r => Equals(r[PairFactors.Id], id)) : null;
        }
        catch (Exception ex)
        {
            _dialog.ShowError(Lang.F("Не удалось прочитать коэффициенты {0}.\n{1}", Kind.Column, ex.Message));
        }
    }

    private string _search = string.Empty;

    /// <summary>
    /// СТРОКА ПОИСКА ОКНА – ОБЩАЯ ДЛЯ ВСЕХ ЯРЛЫКОВ (решение пользователя, 13.10.2026: значки правки и поиск над ярлыками, относятся
    /// к текущей таблице): отбор по части названия исходного либо итогового объекта.
    /// </summary>
    public void Search(string? text)
    {
        _search = (text ?? string.Empty).Trim();
        ApplySearch();
    }

    private void ApplySearch()
    {
        if (View is null)
        {
            return;
        }

        var term = _search.Replace("'", "''").Replace("[", "[[]").Replace("*", "[*]").Replace("%", "[%]");
        View.RowFilter = term.Length == 0
            ? string.Empty
            : $"[{PairFactors.Source}] LIKE '*{term}*' OR [{PairFactors.Result}] LIKE '*{term}*'";
    }

    /// <summary>Имя файла выгрузки – вид пары («Сохранить в файл» относится к открытому ярлыку).</summary>
    public string ExportTitle => (IsArchive ? "Архив коэффициентов пар " : "Коэффициенты пар ") + Kind.Column;

    public void ExportCurrent(string accessPath, string excelPath)
        => ExportHelper.Run(View, ExportTitle, _repo, _dialog, accessPath, excelPath);

    /// <summary>Названия для подсказки ввода: штучные и названия подходящего вида (формат не известен – тоже).</summary>
    private IReadOnlyList<string> Names()
    {
        try
        {
            return _repo.GetObjectCatalogNames().OrderBy(n => n, StringComparer.CurrentCultureIgnoreCase).ToList();
        }
        catch
        {
            return Array.Empty<string>();
        }
    }

    /// <summary>Добавить пару (окно записи).</summary>
    public void Add() => Edit(null);

    /// <summary>Изменить выделенную пару (окно записи).</summary>
    public void EditSelected()
    {
        if (Selected is null)
        {
            _dialog.ShowMessage("Выделите запись.");
            return;
        }

        Edit(Selected);
    }

    private void Edit(DataRowView? row)
    {
        // ЖУРНАЛ ПАР ПРАВИТСЯ, КАК «АРХИВ ЦЕН» (решение пользователя, 13.10.2026): значение может быть пустым («пара удалена»).
        var names = Names();
        var fields = new List<FieldEntry>
        {
            new() { Name = PairFactors.Source, Value = row?[PairFactors.Source]?.ToString() ?? string.Empty, IsRequired = true, Suggestions = names },
            new() { Name = PairFactors.Result, Value = row?[PairFactors.Result]?.ToString() ?? string.Empty, IsRequired = true, Suggestions = names },
            new()
            {
                Name = Kind.Column, IsRequired = !IsArchive,   // не IsNumeric: принимается и дробь «1/3»
                Value = row?[Kind.Column] is double v ? FactorRule.Format(v) : string.Empty
            }
        };

        int? id = row?[PairFactors.Id] is int i ? i : null;
        var saved = false;
        var panel = new AL.Views.TabbedAddPanel(_shell, _dialog,
            Lang.F(row is null ? "Добавить коэффициент {0}" : "Изменить коэффициент {0}", Kind.Column),
            new List<ObjectTab> { new(fields, null, Lang.T("Запись")) },
            () => new List<FieldEntry>(), PairFactors.Source, operationFields: null,
            commit: (data, _) =>
            {
                var f = data[0].Fields;
                var source = f.First(x => x.Name == PairFactors.Source).Value?.Trim() ?? string.Empty;
                var result = f.First(x => x.Name == PairFactors.Result).Value?.Trim() ?? string.Empty;
                var valueField = f.First(x => x.Name == Kind.Column);
                // Число до четырёх знаков либо дробь «1/3» (решение пользователя, 13.10.2026) – общим правилом FactorRule.
                var text = (valueField.Value ?? string.Empty).Trim();
                double? value = null;
                if (text.Length > 0 || !IsArchive)
                {
                    var refusal = text.Length == 0
                        ? Lang.F("Коэффициент {0} – число больше нуля.", Kind.Column)
                        : FactorRule.Check(text);
                    if (refusal is not null)
                    {
                        valueField.Invalid = true;
                        _dialog.ShowMessage(refusal);
                        return false;
                    }

                    FactorRule.TryParse(text, out var v, out var isFraction);
                    value = isFraction ? v : Math.Round(v, 4, MidpointRounding.AwayFromZero);
                }

                var error = IsArchive
                    ? _repo.SavePairArchiveRow(id, Kind, source, result, value)
                    : _repo.SavePairFactor(id, Kind, source, result, value!.Value);
                if (error is not null)
                {
                    _dialog.ShowMessage(error);
                    return false;
                }

                saved = true;
                return true;
            },
            singleRecord: true, okText: "Сохранить", allowRecordAddRemove: false, helpTopic: "Цены и коэффициенты");
        _shell.ShowModal(panel);
        if (saved)
        {
            Load();
        }
    }

    /// <summary>Удалить выделенную пару (с вопросом).</summary>
    public void DeleteSelected()
    {
        if (Selected is not { } row || row[PairFactors.Id] is not int id)
        {
            return;
        }

        if (!_dialog.Confirm(Lang.F("Удалить коэффициент {0} пары «{1}» → «{2}»?", Kind.Column,
                row[PairFactors.Source]?.ToString() ?? string.Empty, row[PairFactors.Result]?.ToString() ?? string.Empty)))
        {
            return;
        }

        try
        {
            if (IsArchive)
            {
                _repo.DeletePairArchiveRow(id);   // строка журнала; действующая пара не меняется
            }
            else
            {
                _repo.DeletePairFactor(id);
            }
        }
        catch (Exception ex)
        {
            _dialog.ShowError(Lang.F("Не удалось удалить коэффициент.\n{0}", ex.Message));
        }

        Load();
    }
}
