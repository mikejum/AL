using System.Collections.ObjectModel;
using System.Collections.Specialized;
using AL.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace AL.ViewModels;

/// <summary>
/// РЕЖИМ ПРОСМОТРА И ЛИСТАНИЕ ОКНА «БЫЛО → СТАНЕТ» с таблицами строк (`SplitPartRowViewModel`) – для окон,
/// у которых своего нет: «Выплатить зарплату», «Начислить амортизацию» (решение пользователя,
/// 03.10.2026; образец – «Изменить», «Рабочее время»). Режим «Таблица/Форма» общий для обоих ярлыков
/// и запоминается между сеансами; у каждого ярлыка – свой текущий объект. Ярлыки одной длины листаются
/// вместе (один и тот же объект); у зарплаты в «Было» сверх объектов ещё деньги – там счёт свой.
/// </summary>
public sealed partial class BeforeAfterBrowser : ObservableObject
{
    private readonly string _modeKey;

    public BeforeAfterBrowser(string modeKey, ObservableCollection<SplitPartRowViewModel> before,
        ObservableCollection<SplitPartRowViewModel> after)
    {
        _modeKey = modeKey;
        _isFormMode = before.Count == 1 && after.Count == 1
            || UserSettings.Current.GetFormMode(modeKey, fallback: false);
        Before = new RowBrowser(this, before);
        After = new RowBrowser(this, after);
        Before.Partner = After;
        After.Partner = Before;
    }

    public RowBrowser Before { get; }

    public RowBrowser After { get; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsTableMode))]
    private bool _isFormMode;

    public bool IsTableMode => !IsFormMode;

    partial void OnIsFormModeChanged(bool value)
    {
        UserSettings.Current.SetFormMode(_modeKey, value);
        UserSettings.Current.Save();
    }
}

/// <summary>Текущая строка одного ярлыка, «№ / всего» и кнопки «первый/предыдущий/следующий/последний».</summary>
public sealed partial class RowBrowser : ObservableObject
{
    private readonly ObservableCollection<SplitPartRowViewModel> _rows;
    private int _index;

    public RowBrowser(BeforeAfterBrowser owner, ObservableCollection<SplitPartRowViewModel> rows)
    {
        Owner = owner;
        _rows = rows;
        _rows.CollectionChanged += OnRowsChanged;
        Show(0);   // строки могут быть уже загружены (помощник заводится при первой привязке окна)
    }

    /// <summary>Общий режим просмотра (переключатель на панели каждого ярлыка).</summary>
    public BeforeAfterBrowser Owner { get; }

    /// <summary>Второй ярлык: при равном числе строк листается вместе с этим.</summary>
    internal RowBrowser? Partner { get; set; }

    [ObservableProperty]
    private SplitPartRowViewModel? _current;

    public string RowPosition => _rows.Count == 0 ? "0 / 0" : $"{_index + 1} / {_rows.Count}";

    private bool CanGoBack() => _rows.Count > 0 && _index > 0;

    private bool CanGoForward() => _rows.Count > 0 && _index < _rows.Count - 1;

    [RelayCommand(CanExecute = nameof(CanGoBack))] private void FirstRow() => Go(0);
    [RelayCommand(CanExecute = nameof(CanGoBack))] private void PrevRow() => Go(_index - 1);
    [RelayCommand(CanExecute = nameof(CanGoForward))] private void NextRow() => Go(_index + 1);
    [RelayCommand(CanExecute = nameof(CanGoForward))] private void LastRow() => Go(_rows.Count - 1);

    private void Go(int i)
    {
        Show(i);
        if (Partner is { } p && p._rows.Count == _rows.Count)
        {
            p.Show(i);
        }
    }

    private void OnRowsChanged(object? sender, NotifyCollectionChangedEventArgs e) => Show(_index);

    private void Show(int i)
    {
        _index = _rows.Count == 0 ? 0 : Math.Max(0, Math.Min(i, _rows.Count - 1));
        Current = _rows.Count == 0 ? null : _rows[_index];
        OnPropertyChanged(nameof(RowPosition));
        FirstRowCommand.NotifyCanExecuteChanged();
        PrevRowCommand.NotifyCanExecuteChanged();
        NextRowCommand.NotifyCanExecuteChanged();
        LastRowCommand.NotifyCanExecuteChanged();
    }
}
