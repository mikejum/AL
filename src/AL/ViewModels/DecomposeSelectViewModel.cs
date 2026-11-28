using System.Collections.ObjectModel;
using System.Globalization;
using AL.Data;
using AL.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace AL.ViewModels;

/// <summary>
/// «Разложить», второе окно: **выбор веществ для разложения**.
///
/// Показывается вычисленный вещественный состав объекта — те простые элементарные
/// объекты, из которых он в конечном счёте состоит. Пользователь отбирает несколько
/// в нижнее окошко выбора (как в «Соединить») и нажимает «Выбрать».
///
/// Выбранные вещества будут извлечены, невыбранные соберутся обратно в такой же объект.
/// Раскладывается объект всё равно на ВЕСЬ состав — иначе у собранного обратно объекта
/// не была бы известна вещественность; в третье окно уходит весь список с пометкой, что
/// выбрано.
/// </summary>
public sealed partial class DecomposeSelectViewModel : NavItemViewModel, IDivideWindow
{
    private readonly IReferenceRepository _repo;
    private readonly IAppState _appState;
    private readonly IDialogService _dialog;
    private readonly IShellHost _shell;
    private readonly int _sourceId;

    public DecomposeSelectViewModel(IReferenceRepository repo, IAppState appState, IDialogService dialog,
        IShellHost shell, int sourceId, string sourceName)
    {
        _repo = repo;
        _appState = appState;
        _dialog = dialog;
        _shell = shell;
        _sourceId = sourceId;

        // Набор выбранного меняется и кнопками, и перетаскиванием — доступность кнопок
        // «в выбор / убрать / очистить» пересчитывается при любом изменении.
        Chosen.CollectionChanged += (_, _) => NotifyChosenButtons();

        // РЕЖИМ — ПОСЛЕДНИЙ, С КОТОРОГО ВЫШЛИ (тест пользователя № 33, 15.09.2026).
        _isFormMode = AL.Services.UserSettings.Current.GetFormMode(ViewModeKey, fallback: false);
    }

    private const string ViewModeKey = "op:decompose:select";

    public override string Title => "Разложить";

    public override string HeaderText => "2. " + "Выбрать вещества для разложения";

    /// <summary>Весь вещественный состав — верхняя таблица.</summary>
    public ObservableCollection<MaterialPart> Parts { get; } = new();

    /// <summary>Отобранные к извлечению вещества — нижнее окошко выбора.</summary>
    public ObservableCollection<MaterialPart> Chosen { get; } = new();

    [ObservableProperty]
    private MaterialPart? _current;

    [ObservableProperty]
    private MaterialPart? _currentChosen;

    /// <summary>Выделенные строки верхней таблицы (множественный выбор) — держит вид.</summary>
    public System.Collections.Generic.List<MaterialPart> SelectedParts { get; } = new();

    /// <summary>Выделенные строки окошка выбора (множественный выбор) — держит вид.</summary>
    public System.Collections.Generic.List<MaterialPart> SelectedChosen { get; } = new();

    public bool HasParts => Parts.Count > 0;

    public bool IsEmpty => Parts.Count == 0;

    // ==================== Режим просмотра и навигация (верхняя таблица) ====================
    // По образцу окон выбора из справочников: переключатель «таблица/форма», форма одной
    // записи «на бок» и кнопки перехода по списку веществ.

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsTableMode))]
    private bool _isFormMode;

    public bool IsTableMode => !IsFormMode;

    /// <summary>Свойства текущего вещества «на бок» (для режима формы).</summary>
    public ObservableCollection<FieldEntry> CurrentFields { get; } = new();

    /// <summary>Положение текущей записи в списке: «N / Всего».</summary>
    public string RecordPosition
    {
        get
        {
            var total = Parts.Count;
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
        // При переходе в форму без выбранной записи показываем первую — иначе форма пустая.
        if (value && Current is null && Parts.Count > 0)
        {
            Current = Parts[0];
        }

        AL.Services.UserSettings.Current.SetFormMode(ViewModeKey, value);
        AL.Services.UserSettings.Current.Save();
    }

    partial void OnCurrentChanged(MaterialPart? value)
    {
        RebuildFields(value);
        OnPropertyChanged(nameof(RecordPosition));
        NotifyNavRecord();
        NotifyChosenButtons();
    }

    partial void OnCurrentChosenChanged(MaterialPart? value) => NotifyChosenButtons();

    /// <summary>Пересчитать доступность кнопок окошка выбора (зовёт и вид — при смене выделения).</summary>
    public void NotifyChosenButtons()
    {
        AddToChosenCommand.NotifyCanExecuteChanged();
        RemoveFromChosenCommand.NotifyCanExecuteChanged();
        ClearChosenCommand.NotifyCanExecuteChanged();
    }

    private void RebuildFields(MaterialPart? part)
    {
        CurrentFields.Clear();
        if (part is null)
        {
            return;
        }

        // ЧЕТЫРЕ ЗНАЧКА ОБЪЕКТА — перед названием, тем же порядком, что и столбцы таблицы
        // (замечание пользователя: форма показывала только вещество и массу, а таблица —
        // все четыре). Значки те же самые: тип считается по числам, признаки берутся у части.
        CurrentFields.Add(new FieldEntry
        {
            Name = "Фт", IconKind = "ObjectType", IconValue = part.ObjectType, IsReadOnly = true
        });
        CurrentFields.Add(new FieldEntry
        {
            Name = "Сч", IconKind = "Composite", IconValue = part.Composite, IsReadOnly = true
        });
        CurrentFields.Add(new FieldEntry
        {
            Name = "Вщ", IconKind = "Complex", IconValue = part.Complex, IsReadOnly = true
        });

        // «Пл» — у вещественной части разряд знает только «плановый / нет»: срока и контрагента
        // у неё нет (см. MaterialPart), поэтому коды 3 и 0, без просрочки и обязательства.
        CurrentFields.Add(new FieldEntry
        {
            Name = "Пл", IconKind = "Future", IconValue = part.Planned ? 3 : 0, IsReadOnly = true
        });

        CurrentFields.Add(new FieldEntry { Name = "Вещество", Value = part.Name, IsReadOnly = true });
        CurrentFields.Add(new FieldEntry
        {
            Name = "Масса",
            Value = part.Mass is { } m ? m.ToString("#,##0.####", CultureInfo.CurrentCulture) : "?",
            IsReadOnly = true
        });

        // О, Д, П – по правилу показа окна (этап 6 «новых измерителей», 02.10.2026).
        foreach (var hm in MeasureDisplay.Hideable.Where(Shown.Has))
        {
            CurrentFields.Add(new FieldEntry
            {
                Name = hm.Field,
                Value = hm == Measures.Volume ? part.VolumeText : hm == Measures.Length ? part.LengthText : part.AreaText,
                IsReadOnly = true
            });
        }
    }

    private int CurrentIndex() => Current is null ? -1 : Parts.IndexOf(Current);

    private void MoveTo(int index)
    {
        if (Parts.Count == 0)
        {
            return;
        }

        index = Math.Clamp(index, 0, Parts.Count - 1);
        Current = Parts[index];
    }

    /// <summary>
    /// ПРИТУХАНИЕ КНОПОК НАВИГАЦИИ: на первой записи недоступны «первая»/«предыдущая», на
    /// последней — «следующая»/«последняя». Правило Системы общее для всех окон (образец —
    /// ReportViewModelBase): кнопка, которой сейчас нечего делать, притухает, а не отвечает
    /// молчанием на нажатие.
    /// </summary>
    private bool CanGoBackRecord() => Parts.Count > 0 && CurrentIndex() > 0;

    private bool CanGoForwardRecord() => Parts.Count > 0 && CurrentIndex() < Parts.Count - 1;

    /// <summary>Пересчитать доступность кнопок навигации (после перехода и смены набора).</summary>
    private void NotifyNavRecord()
    {
        FirstRecordCommand.NotifyCanExecuteChanged();
        PrevRecordCommand.NotifyCanExecuteChanged();
        NextRecordCommand.NotifyCanExecuteChanged();
        LastRecordCommand.NotifyCanExecuteChanged();
    }

    [RelayCommand(CanExecute = nameof(CanGoBackRecord))]
    private void FirstRecord() => MoveTo(0);

    [RelayCommand(CanExecute = nameof(CanGoBackRecord))]
    private void PrevRecord() => MoveTo(CurrentIndex() - 1);

    [RelayCommand(CanExecute = nameof(CanGoForwardRecord))]
    private void NextRecord() => MoveTo(CurrentIndex() + 1);

    [RelayCommand(CanExecute = nameof(CanGoForwardRecord))]
    private void LastRecord() => MoveTo(Parts.Count - 1);

    /// <summary>Показываемые измерители окна: столбцы и строки формы О, Д, П (этап 6 «новых измерителей»).</summary>
    public ShownMeasures Shown { get; } = new();

    public bool Load()
    {
        // Проверяем ЗДЕСЬ, а не в третьем окне: иначе пользователь отбирает вещества и
        // только потом узнаёт, что раскладывать нечего. Выбывший объект может попасть в
        // список, если он выбыл позже момента, на который список построен.
        try
        {
            var info = _repo.GetObjectsInfo(new[] { _sourceId });
            if (info.Count == 0 || !info[0].Available)
            {
                _dialog.ShowMessage(
                    "Объект выбыл, операция с ним невозможна.");
                return false;
            }
        }
        catch (Exception ex)
        {
            _dialog.ShowError($"Не удалось считать информацию об объекте. {ex.Message}");
            return false;
        }

        MaterialComposition composition;
        try
        {
            composition = _repo.GetMaterialComposition(_sourceId, singleUnit: false);
        }
        catch (Exception ex)
        {
            _dialog.ShowError($"Не удалось определить вещественный состав объекта. {ex.Message}");
            return false;
        }

        Parts.Clear();
        foreach (var part in composition.Parts)
        {
            Parts.Add(part);
        }

        // О, Д, П – по правилу списков (этап 6 «новых измерителей», 02.10.2026): показ включён либо
        // величина (или вопрос по формату вещества) есть хотя бы у одного вещества.
        Shown.Update(Parts.Select(p => MeasureDisplay.Hideable.Aggregate(p.Own,
            (a, m) => a[m] is null && p.MeasureCode == m.Code ? a.With(m, 1m) : a)));

        OnPropertyChanged(nameof(HasParts));
        OnPropertyChanged(nameof(IsEmpty));

        if (Parts.Count == 0)
        {
            _dialog.ShowMessage(
                "Не удалось определить вещественный состав объекта.");
            return false;
        }

        // Выделяем первую запись: список готов, курсор и счётчик «N / Всего» на месте.
        Current = Parts[0];
        OnPropertyChanged(nameof(RecordPosition));
        return true;
    }

    /// <summary>Положить вещество(а) в окошко выбора: все выделенные, а если выделения
    /// нет — то, что под курсором.</summary>
    [RelayCommand]
    private void AddToChosen()
    {
        var items = SelectedParts.Count > 0
            ? SelectedParts
            : (Current is null ? new System.Collections.Generic.List<MaterialPart>()
                               : new System.Collections.Generic.List<MaterialPart> { Current });

        foreach (var part in items)
        {
            if (!Chosen.Any(c => c.ObjectRef == part.ObjectRef))
            {
                Chosen.Add(part);
            }
        }
    }

    /// <summary>Убрать из окошка выбора: все выделенные, а если выделения нет — то,
    /// что под курсором.</summary>
    [RelayCommand]
    private void RemoveFromChosen()
    {
        var items = SelectedChosen.Count > 0
            ? SelectedChosen.ToList()
            : (CurrentChosen is null ? new System.Collections.Generic.List<MaterialPart>()
                                     : new System.Collections.Generic.List<MaterialPart> { CurrentChosen });

        foreach (var part in items)
        {
            Chosen.Remove(part);
        }
    }

    [RelayCommand]
    private void ClearChosen() => Chosen.Clear();

    /// <summary>Переключатель операций «Разделить» новой кнопки (null – окно открыто прежним путём).</summary>
    public DivideSwitch? Switch { get; init; }

    /// <summary>Кнопка-список «Разделить» видна.</summary>
    public bool HasSwitch => Switch is not null;

    public void ChooseDivide(DivideKind kind)
    {
        if (Switch?.Choose(kind) == true)
        {
            _shell.CloseModal(false);
        }
    }

    /// <summary>Перейти к вводу данных по извлекаемым веществам.</summary>
    [RelayCommand]
    private void Pick()
    {
        // «РАЗДЕЛИТЬ» НОВОЙ КНОПКИ (27.10.2026): выбрано «Разрезать» – не своё действие, а переход в окно разрезания.
        if (Switch?.LeaveOnPick() == true)
        {
            _shell.CloseModal(false);
            return;
        }

        // Окошко выбора пусто — берём выделенные в верхней таблице (частая ситуация:
        // выделил и сразу нажал «Выбрать», не перекладывая вниз).
        if (Chosen.Count == 0)
        {
            if (SelectedParts.Count > 0)
            {
                foreach (var part in SelectedParts)
                {
                    if (!Chosen.Any(c => c.ObjectRef == part.ObjectRef))
                    {
                        Chosen.Add(part);
                    }
                }
            }
            else
            {
                _dialog.ShowMessage("Поместите в таблицу выбора (нижнюю) хотя бы одно вещество или выделите "
                    + "вещества в верхней таблице и нажмите кнопку «Дальше».");
                return;
            }
        }

        var chosen = Chosen.Select(c => c.ObjectRef).ToHashSet();
        var all = Parts
            .Select(p => new DecomposePartInput(p.ObjectRef, p.Name, p.Mass, null,
                Chosen: chosen.Contains(p.ObjectRef), Quantity: p.Quantity, SourceId: p.SourceId))
            .ToList();

        // Область чтения (07.10.2026): окно при открытии спрашивает одни и те же поля и названия – раз.
        DecomposeOperationViewModel editor;
        using (_repo.ReadMemo())
        {
            editor = new DecomposeOperationViewModel(_repo, _appState, _dialog, _shell, _sourceId, all);
            if (!editor.Load())
            {
                return;
            }
        }

        if (_shell.ShowModal(editor) == true)
        {
            _shell.CloseModal(true);
        }
    }

    [RelayCommand]
    private void Back() => _shell.CloseModal(false);
}
