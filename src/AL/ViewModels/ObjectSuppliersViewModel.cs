using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using AL.Data;
using AL.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace AL.ViewModels;

/// <summary>
/// «Поставщики объекта» — окно результата (решение пользователя, 10.09.2026): от кого объект
/// получен. Устроено по образцу «Вещественного состава»: два режима просмотра (таблица и
/// форма), навигация по записям, «Назад».
///
/// ДЕРЕВА ЗДЕСЬ НЕТ: ответ плоский — перечень поставщиков с тем, сколько объекта на каждого
/// приходится. Сам обход (по предкам, до смены хозяина) живёт в репозитории —
/// <see cref="IReferenceRepository.GetObjectSuppliers"/>.
/// </summary>
public sealed partial class ObjectSuppliersViewModel : NavItemViewModel
{
    private readonly IReferenceRepository _repo;
    private readonly IDialogService _dialog;
    private readonly IShellHost _shell;
    private readonly int _objectId;
    private readonly string _objectName;

    public ObjectSuppliersViewModel(IReferenceRepository repo, IDialogService dialog,
        IShellHost shell, int objectId, string objectName)
    {
        _repo = repo;
        _dialog = dialog;
        _shell = shell;
        _objectId = objectId;
        _objectName = objectName;

        // РЕЖИМ — ПОСЛЕДНИЙ, С КОТОРОГО ВЫШЛИ (тест пользователя № 33, 15.09.2026).
        _viewMode = Math.Clamp(UserSettings.Current.GetViewMode(ViewModeKey, 0), 0, 1);
    }

    private const string ViewModeKey = "suppliers:view";

    partial void OnViewModeChanged(int value)
    {
        UserSettings.Current.SetViewMode(ViewModeKey, value);
        UserSettings.Current.Save();
    }

    public override string Title => "Поставщики объекта";

    public override string HeaderText => "2. " + (string.IsNullOrWhiteSpace(_objectName)
        ? Lang.F("Поставщики объекта № {0}", _objectId)
        : Lang.F("Поставщики объекта: {0}", _objectName));

    /// <summary>Найденные поставщики (после строки поиска); один субъект — одна строка.</summary>
    public ObservableCollection<SupplierRow> Suppliers { get; } = new();

    /// <summary>Всё найденное — из него отбирает строка поиска.</summary>
    private readonly List<SupplierRow> _all = new();

    /// <summary>
    /// СТРОКА ПОИСКА (просьба 10.09.2026) — как в списках объектов и операций: отбирает
    /// показанные строки по вхождению набранного, без учёта регистра. Ищет по имени
    /// поставщика — иных текстовых столбцов в отчёте нет.
    /// </summary>
    [ObservableProperty]
    private string _searchText = string.Empty;

    partial void OnSearchTextChanged(string value) => ApplySearch();

    /// <summary>Есть ли что очищать (по этому виден крестик в строке поиска).</summary>
    public bool HasSearchText => !string.IsNullOrEmpty(SearchText);

    [RelayCommand]
    private void ClearSearch() => SearchText = string.Empty;

    private void ApplySearch()
    {
        var text = (SearchText ?? string.Empty).Trim();
        var keep = Current;

        Suppliers.Clear();
        foreach (var row in _all)
        {
            if (text.Length == 0
                || row.Name.Contains(text, StringComparison.CurrentCultureIgnoreCase))
            {
                Suppliers.Add(row);
            }
        }

        // Курсор остаётся на прежней строке, если она уцелела; иначе — на первой.
        Current = keep is not null && Suppliers.Contains(keep) ? keep : Suppliers.FirstOrDefault();

        OnPropertyChanged(nameof(HasSearchText));
        OnPropertyChanged(nameof(IsEmpty));
        OnPropertyChanged(nameof(HasRows));
        OnPropertyChanged(nameof(RowPosition));
        NotifyNav();
    }

    // ==================== Два режима просмотра ====================

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsTableMode))]
    [NotifyPropertyChangedFor(nameof(IsFormMode))]
    [NotifyPropertyChangedFor(nameof(ModeText))]
    private int _viewMode;

    public bool IsTableMode => ViewMode == 0;

    public bool IsFormMode => ViewMode == 1;

    /// <summary>Вида «Дерево» и «Сеть» здесь нет: общий переключатель спрашивает их у всех.</summary>
    public bool IsTreeMode => false;

    public bool IsNetworkMode => false;

    public string ModeText => IsFormMode ? "Режим просмотра: форма" : "Режим просмотра: таблица";

    /// <summary>Режимы по кругу; с Ctrl — в обратную сторону (как во всех окнах Системы).</summary>
    [RelayCommand]
    private void CycleMode() => ViewMode = (ViewMode + (System.Windows.Input.Keyboard.Modifiers.HasFlag(
        System.Windows.Input.ModifierKeys.Control) ? 2 - 1 : 1)) % 2;

    // ==================== Навигация по записям ====================

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(RowPosition))]
    [NotifyPropertyChangedFor(nameof(FormFields))]
    private SupplierRow? _current;

    partial void OnCurrentChanged(SupplierRow? value) => NotifyNav();

    private bool CanGoBack() => Suppliers.Count > 0 && IndexOfCurrent() > 0;

    private bool CanGoForward() => Suppliers.Count > 0 && IndexOfCurrent() < Suppliers.Count - 1;

    private void NotifyNav()
    {
        FirstRowCommand.NotifyCanExecuteChanged();
        PrevRowCommand.NotifyCanExecuteChanged();
        NextRowCommand.NotifyCanExecuteChanged();
        LastRowCommand.NotifyCanExecuteChanged();
    }

    private int IndexOfCurrent() => Current is null ? 0 : Math.Max(Suppliers.IndexOf(Current), 0);

    private void MoveTo(int index)
    {
        if (Suppliers.Count > 0)
        {
            Current = Suppliers[Math.Clamp(index, 0, Suppliers.Count - 1)];
        }
    }

    [RelayCommand(CanExecute = nameof(CanGoBack))]
    private void FirstRow() => MoveTo(0);

    [RelayCommand(CanExecute = nameof(CanGoBack))]
    private void PrevRow() => MoveTo(IndexOfCurrent() - 1);

    [RelayCommand(CanExecute = nameof(CanGoForward))]
    private void NextRow() => MoveTo(IndexOfCurrent() + 1);

    [RelayCommand(CanExecute = nameof(CanGoForward))]
    private void LastRow() => MoveTo(Suppliers.Count - 1);

    public string RowPosition => Suppliers.Count == 0
        ? "0 / 0"
        : $"{IndexOfCurrent() + 1} / {Suppliers.Count}";

    /// <summary>Строки формы «Поле / Значение» — то же, что в столбцах таблицы.</summary>
    public List<FieldEntry> FormFields
    {
        get
        {
            if (Current is not { } row)
            {
                return new List<FieldEntry>();
            }

            // ОСНОВАНИЯ («сделка», «обязательство») В ОТЧЁТЕ НЕТ (решение пользователя,
            // 10.09.2026): спрашивали, ОТ КОГО объект получен, а не каким путём.
            var fields = new List<FieldEntry>
            {
                new() { Name = "Поставщик", Value = row.Name, IsReadOnly = true }
            };

            // КОЛИЧЕСТВО — ТОЛЬКО КОГДА ЕМУ МОЖНО ВЕРИТЬ (то же правило, что в «Вещественном
            // составе»): на разделении доля по кускам не прослеживается.
            if (QuantityKnown && row.QuantityText.Length > 0)
            {
                fields.Add(new FieldEntry { Name = "Количество", Value = row.QuantityText, IsReadOnly = true });
            }

            fields.Add(new FieldEntry { Name = "Масса", Value = MassText(row), IsReadOnly = true });
            return fields;
        }
    }

    /// <summary>Масса в том же виде, что и в таблице: четыре знака, вопрос — если неизвестна.</summary>
    public static string MassText(SupplierRow row)
        => row.Mass is double m
            ? Math.Round(m, 4, MidpointRounding.AwayFromZero).ToString("0.####",
                System.Globalization.CultureInfo.CurrentCulture)
            : "?";

    /// <summary>Можно ли доверять количествам (см. обход: на разделении они теряются).</summary>
    public bool QuantityKnown { get; private set; } = true;

    public bool QuantityUnknown => !QuantityKnown;

    public bool IsEmpty => Suppliers.Count == 0;

    public bool HasRows => Suppliers.Count > 0;

    public bool Load()
    {
        try
        {
            _all.Clear();
            Suppliers.Clear();
            var result = _repo.GetObjectSuppliers(_objectId);
            foreach (var row in result.Suppliers)
            {
                _all.Add(row);
                Suppliers.Add(row);
            }

            QuantityKnown = result.QuantityKnown;
        }
        catch (Exception ex)
        {
            _dialog.ShowError(Lang.F("Не удалось определить поставщиков объекта.\n{0}", ex.Message));
            return false;
        }

        // ПУСТОЙ ОТВЕТ — ТОЖЕ ОТВЕТ: объект ни от кого не приходил (своего производства).
        // Говорим об этом прямо и окна не открываем: пустая таблица объяснила бы это хуже.
        if (Suppliers.Count == 0)
        {
            _dialog.ShowMessage("Поставщики у объекта отсутствуют.");
            return false;
        }

        Current = Suppliers.FirstOrDefault();
        OnPropertyChanged(nameof(IsEmpty));
        OnPropertyChanged(nameof(HasRows));
        OnPropertyChanged(nameof(RowPosition));
        OnPropertyChanged(nameof(QuantityKnown));
        OnPropertyChanged(nameof(QuantityUnknown));
        return true;
    }

    [RelayCommand]
    private void Back() => _shell.CloseModal(true);
}
