using System;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Controls;
using AL.ViewModels;

namespace AL.Views;

/// <summary>Одна строка списка полей: исходное имя (null — новое поле) и правимое имя.</summary>
public sealed class FieldNameRow : INotifyPropertyChanged
{
    private string _name;

    private bool _hidden;
    private bool _showOpenEye;

    public FieldNameRow(string? original, bool hasLink = false, bool hidden = false, bool showOpenEye = false)
    {
        Original = original;
        _name = original ?? string.Empty;
        HasLink = hasLink;
        _hidden = hidden;
        _showOpenEye = showOpenEye;
    }

    /// <summary>
    /// Исходное имя поля (null — поле ещё не создано, добавлено в этом сеансе). После
    /// успешного сохранения новой строки сюда пишется её имя — чтобы повторное «Сохранить»
    /// не пыталось создать поле ещё раз.
    /// </summary>
    public string? Original { get; set; }

    /// <summary>Есть ли у поля дополнительный справочник — для красной точки.</summary>
    public bool HasLink { get; }

    /// <summary>Поле скрыто (перечёркнутый глаз; из операций убрано).</summary>
    public bool Hidden
    {
        get => _hidden;
        set
        {
            if (_hidden != value)
            {
                _hidden = value;
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Hidden)));
            }
        }
    }

    /// <summary>Рисовать открытый глаз (поле видно И включён параметр системы).</summary>
    public bool ShowOpenEye
    {
        get => _showOpenEye;
        set
        {
            if (_showOpenEye != value)
            {
                _showOpenEye = value;
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(ShowOpenEye)));
            }
        }
    }

    public string Name
    {
        get => _name;
        set
        {
            if (_name != value)
            {
                _name = value;
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Name)));
            }
        }
    }

    public event PropertyChangedEventHandler? PropertyChanged;
}

/// <summary>
/// «Поля справочника»: список полей (столбцов) правится ПРЯМО в ячейках. Добавить —
/// новая строка; Изменить — открыть ячейку; Сохранить — применить правки (добавить новые
/// поля, переименовать изменённые); Связать — открыть дополнительный справочник (спросив
/// про сохранение). Навигации и ярлыков нет.
/// </summary>
public partial class FieldsPanel : UserControl
{
    private readonly ReferenceTableViewModel _vm;
    private readonly ObservableCollection<FieldNameRow> _rows = new();

    /// <summary>Правка разрешена только когда её открыла иконка (не по клику мышью).</summary>
    private bool _editArmed;

    public FieldsPanel(ReferenceTableViewModel vm)
    {
        InitializeComponent();

        _vm = vm;

        HeaderText.Text = vm.FieldsTitle;
        HintText.Text =
            $"Служебное поле «{vm.IdColumn}» и основное поле «{vm.UniqueColumn}» " +
            "изменить нельзя – они образуют саму запись справочника.";

        FieldsGrid.ItemsSource = _rows;

        // Иконка дерева — только если у справочника есть дерево (обычно есть).
        TreeButton.Visibility = _vm.HasTree ? Visibility.Visible : Visibility.Collapsed;

        Load();
    }

    /// <summary>Открыть дерево связанных таблиц справочника (встроенным окном с «Назад»).</summary>
    private void OnTree(object sender, RoutedEventArgs e) => _vm.OpenTree();

    /// <summary>Перечитать поля из справочника в список (сбрасывает несохранённые правки).</summary>
    private void Load(string? select = null)
    {
        _rows.Clear();
        foreach (var name in _vm.RenamableColumns())
        {
            var hidden = _vm.IsFieldHidden(name);
            _rows.Add(new FieldNameRow(name, _vm.HasExtraReference(name),
                hidden: hidden, showOpenEye: !hidden));
        }

        if (select is not null)
        {
            var row = _rows.FirstOrDefault(r => string.Equals(r.Name, select, StringComparison.Ordinal));
            if (row is not null)
            {
                FieldsGrid.SelectedItem = row;
            }
        }
    }

    /// <summary>Есть ли несохранённые правки (новое непустое поле или изменённое имя).</summary>
    private bool HasPending()
    {
        try { FieldsGrid.CommitEdit(); } catch { /* игнорируем */ }

        return _rows.Any(r =>
            (r.Original is null && !string.IsNullOrWhiteSpace(r.Name)) ||
            (r.Original is not null && !string.Equals(r.Name.Trim(), r.Original, StringComparison.Ordinal)));
    }

    /// <summary>Применить все правки к справочнику. false — на какой-то правке ошибка (показана).</summary>
    private bool ApplyChanges()
    {
        try { FieldsGrid.CommitEdit(); } catch { /* игнорируем */ }

        foreach (var row in _rows.ToList())
        {
            var name = row.Name.Trim();

            if (row.Original is null)
            {
                if (name.Length == 0)
                {
                    continue; // пустую новую строку пропускаем
                }

                if (!_vm.AddField(name))
                {
                    FailAt(row);
                    return false;
                }

                row.Original = name; // сохранено — повторно не добавлять
            }
            else if (!string.Equals(name, row.Original, StringComparison.Ordinal))
            {
                if (!_vm.RenameField(row.Original, name))
                {
                    FailAt(row);
                    return false;
                }

                row.Original = name;
            }
        }

        Load(); // всё прошло — синхронизируем порядок и красные точки
        return true;
    }

    /// <summary>
    /// Ошибка на конкретном поле: НЕ перечитываем список (всё набитое сохраняется),
    /// а возвращаемся на спорное поле и открываем его для правки.
    /// </summary>
    private void FailAt(FieldNameRow row)
    {
        FieldsGrid.SelectedItem = row;
        FieldsGrid.ScrollIntoView(row);
        BeginEdit(row);
    }

    private void OnSave(object sender, RoutedEventArgs e)
    {
        // БЫЛО ЛИ ЧТО СОХРАНЯТЬ — выясняем ДО записи: после неё правок уже не видно.
        // Иначе повторное нажатие «Сохранить» мигало бы зелёным, хотя в базу ничего не пошло,
        // и подсветка означала бы не «сделано», а «кнопка нажалась».
        var pending = HasPending();

        // ЗЕЛЁНАЯ ВСПЫШКА УСПЕХА. Окно после «Сохранить» остаётся прежним, и без неё
        // непонятно, ушли ли правки полей в базу (сообщения при удаче нет).
        if (ApplyChanges() && pending)
        {
            UiFlash.Ok(sender);
        }
    }

    /// <summary>«Назад»: при несохранённых правках спросить, сохранять ли.</summary>
    private void OnBack(object sender, RoutedEventArgs e)
    {
        if (HasPending() && _vm.Dialogs.Confirm("Сохранить изменения?", "Поля справочника"))
        {
            if (!ApplyChanges())
            {
                return; // ошибка — остаёмся, пусть поправят
            }
        }

        _vm.Shell.CloseModal(true);
    }

    /// <summary>Добавить поле — новая пустая строка, открытая для ввода.</summary>
    private void OnAdd(object sender, RoutedEventArgs e)
    {
        var row = new FieldNameRow(null);
        _rows.Add(row);
        FieldsGrid.SelectedItem = row;
        FieldsGrid.ScrollIntoView(row);
        BeginEdit(row);
    }

    /// <summary>Правку открывает только иконка: клик по ячейке её не начинает.</summary>
    private void OnBeginningEdit(object? sender, DataGridBeginningEditEventArgs e)
    {
        if (!_editArmed)
        {
            e.Cancel = true;
            return;
        }

        _editArmed = false; // разрешение одноразовое
    }

    /// <summary>Изменить — открыть ячейку выбранного поля для правки.</summary>
    private void OnEdit(object sender, RoutedEventArgs e)
    {
        if (FieldsGrid.SelectedItem is not FieldNameRow row)
        {
            _vm.Dialogs.ShowMessage("Выберите поле.");
            return;
        }

        BeginEdit(row);
    }

    private void BeginEdit(FieldNameRow row)
    {
        // Открываем правку следующим тактом: строка/ячейка создаются лениво.
        Dispatcher.BeginInvoke(new Action(() =>
        {
            _editArmed = true; // разрешаем правку — её открыла иконка
            FieldsGrid.CurrentCell = new DataGridCellInfo(row, NameColumn);
            FieldsGrid.BeginEdit();
        }), System.Windows.Threading.DispatcherPriority.Background);
    }

    /// <summary>Удалить поле. Несохранённую новую строку просто убираем.</summary>
    private void OnDelete(object sender, RoutedEventArgs e)
    {
        if (FieldsGrid.SelectedItem is not FieldNameRow row)
        {
            _vm.Dialogs.ShowMessage("Выберите поле.");
            return;
        }

        if (row.Original is null)
        {
            _rows.Remove(row); // ещё не создано в базе
            return;
        }

        if (_vm.DeleteField(row.Original))
        {
            Load();
        }
    }

    /// <summary>Скрыть/показать поле (значок «глаз»). Скрытое не показывается в операциях.</summary>
    private void OnToggleVisibility(object sender, RoutedEventArgs e)
    {
        if (FieldsGrid.SelectedItem is not FieldNameRow row)
        {
            _vm.Dialogs.ShowMessage("Выберите поле.");
            return;
        }

        // Новую (ещё не сохранённую) строку скрывать нечего — её и в базе нет.
        if (row.Original is null)
        {
            _vm.Dialogs.ShowMessage("Сначала сохраните изменения, затем меняйте видимость поля.");
            return;
        }

        // Меняем состояние в строке на месте, НЕ перечитывая список: иначе пропали бы
        // несохранённые правки имён.
        var nowHidden = _vm.ToggleFieldHidden(row.Original);
        row.Hidden = nowHidden;
        row.ShowOpenEye = !nowHidden;
    }

    /// <summary>
    /// Связать выбранное поле с дополнительным справочником и открыть его (второй уровень).
    /// Перед этим предлагает сохранить несохранённые правки — иначе поля для связи может
    /// ещё не быть в базе.
    /// </summary>
    private void OnLink(object sender, RoutedEventArgs e)
    {
        if (FieldsGrid.SelectedItem is not FieldNameRow row)
        {
            _vm.Dialogs.ShowMessage("Выберите поле, которое нужно связать.");
            return;
        }

        if (HasPending())
        {
            if (!_vm.Dialogs.Confirm("Перед связыванием необходимо сохранить изменения полей. Сохранить?",
                    "Поля справочника"))
            {
                return;
            }

            if (!ApplyChanges())
            {
                return;
            }
        }

        var name = row.Name.Trim();
        if (name.Length == 0)
        {
            _vm.Dialogs.ShowMessage("Выберите поле, которое нужно связать.");
            return;
        }

        try
        {
            var link = _vm.LinkField(name);
            _vm.OpenExtraReference(link);
            Load(name);
        }
        catch (Exception ex)
        {
            _vm.Dialogs.ShowError($"Не удалось создать дополнительный справочник.\n{ex.Message}");
        }
    }
}
