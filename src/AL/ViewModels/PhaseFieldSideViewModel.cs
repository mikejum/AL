using System;
using System.Collections.Generic;
using System.Data;
using System.Text;
using AL.Data;
using AL.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace AL.ViewModels;

/// <summary>
/// Одна сторона свойств фаз («По приходу» — Расходы=false, «По расходу» —
/// Расходы=true). Функционал как в справочниках: поиск, добавление, правка,
/// удаление, навигация по записям. Данные — из таблицы «Поля фазы».
/// </summary>
public sealed partial class PhaseFieldSideViewModel : ObservableObject
{
    private const string TblFields = "Поля фазы";
    private const string ColExpense = "Расходы";
    private const string ColName = "Название поля";

    /// <summary>Отображаемое имя поля в форме добавления/правки.</summary>
    public const string FieldCaption = "Свойства фазы";

    /// <summary>
    /// Дерево связанных таблиц этой стороны. Нужно только затем, чтобы окна, открытые
    /// ОТСЮДА (допсправочник свойства), получили значок возврата в иерархию, как и окна
    /// прочих справочников. Задаётся владельцем (<see cref="PhaseFieldsViewModel"/>).
    /// </summary>
    public ReferenceNavViewModel? Tree { get; set; }

    /// <summary>
    /// ТЕМА ПОМОЩИ РОДИТЕЛЬСКОГО ОКНА — для окон правки и добавления свойства фазы: помощь в
    /// них должна открывать ту же главу, что и значок на самой странице (требование
    /// пользователя). Задаётся владельцем (<see cref="PhaseFieldsViewModel"/>) — сама сторона
    /// страницы не знает и знать не должна.
    /// </summary>
    public string HelpTopic { get; set; } = "Справочник фаз";

    /// <summary>Есть ли дерево — для показа значка возврата в иерархию.</summary>
    public bool HasTree => Tree is not null;

    /// <summary>Открыть дерево связанных таблиц встроенным окном (с «Назад»).</summary>
    public void OpenTree()
    {
        if (Tree is null)
        {
            return;
        }

        Tree.ShowFromTable();
    }

    private readonly IReferenceRepository _repo;
    private readonly IDialogService _dialog;
    private readonly IShellHost _shell;
    private DataTable? _data;

    public PhaseFieldSideViewModel(IReferenceRepository repo, IDialogService dialog, IShellHost shell,
        bool isExpense, string header)
    {
        _repo = repo;
        _dialog = dialog;
        _shell = shell;
        IsExpense = isExpense;
        Header = header;
    }

    /// <summary>true — «По расходу» (Расходы=true), false — «По приходу».</summary>
    public bool IsExpense { get; }

    /// <summary>Подпись ярлыка.</summary>
    public string Header { get; }

    /// <summary>Короткое название стороны для заголовков окон: «приход»/«расход».</summary>
    public string SideLabel => IsExpense ? "расход" : "приход";

    public IShellHost Shell => _shell;

    public IDialogService Dialog => _dialog;

    [ObservableProperty]
    private DataView? _view;

    [ObservableProperty]
    private DataRowView? _selectedRow;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSearchText))]
    private string _searchText = string.Empty;

    public bool HasSearchText => !string.IsNullOrEmpty(SearchText);

    [RelayCommand]
    private void ClearSearch() => SearchText = string.Empty;

    partial void OnSearchTextChanged(string value) => ApplyFilter();

    partial void OnSelectedRowChanged(DataRowView? value) => NotifyState();

    /// <summary>
    /// ДОСТУПНОСТЬ ЗНАЧКОВ НАД СПИСКОМ. Значок, которому нужна выбранная запись, при пустом
    /// выборе притушен – как в дереве полей справочника и в окнах объектов. Прежде значки
    /// были доступны всегда, и «Изменить» без выбора отвечал сообщением: по виду окна
    /// нельзя было понять, что от тебя требуется.
    /// </summary>
    public bool HasSelection => SelectedRow is not null;

    /// <summary>Есть куда двигать выбранное свойство вверх (не первое в списке).</summary>
    public bool CanMoveUp => CurrentIndex() > 0;

    /// <summary>Есть куда двигать выбранное свойство вниз (не последнее).</summary>
    public bool CanMoveDown => CurrentIndex() is var i && i >= 0 && i < (View?.Count ?? 0) - 1;

    /// <summary>Состояние списка изменилось: позиция записи и доступность значков.</summary>
    private void NotifyState()
    {
        OnPropertyChanged(nameof(RecordPosition));
        OnPropertyChanged(nameof(HasSelection));
        OnPropertyChanged(nameof(CanMoveUp));
        OnPropertyChanged(nameof(CanMoveDown));
    }

    private const string ColOrder = "Порядок";

    /// <summary>Сохранить таблицу этой стороны (приход/расход) в Access и Excel.</summary>
    public void ExportCurrent(string accessPath, string excelPath)
        => ExportHelper.Run(View, $"Поля фазы ({Header})", _repo, _dialog, accessPath, excelPath);

    public void Load()
    {
        try
        {
            var cond = IsExpense ? "True" : "False";
            _data = _repo.Query(
                $"SELECT [ID], [{ColName}], [{ColOrder}] FROM [{TblFields}] " +
                $"WHERE [{ColExpense}] = {cond} ORDER BY [{ColOrder}], [ID]",
                Array.Empty<object?>());
            AddVisibilityColumns(_data);
            View = _data.DefaultView;
            ApplyFilter();
            SelectedRow = null;
            NotifyState();
        }
        catch (Exception ex)
        {
            _dialog.ShowError($"Не удалось загрузить «{TblFields}».\n{ex.Message}");
        }
    }

    /// <summary>Служебные столбцы состояния видимости (для значка «глаз»; в экспорт не идут — «__»).</summary>
    private const string ColHidden = "__Скрыто";
    private const string ColOpenEye = "__ГлазВидим";

    /// <summary>
    /// Дополнить таблицу полей парой служебных столбцов: «__Скрыто» (поле в реестре скрытых)
    /// и «__ГлазВидим» (рисовать ли открытый глаз — только для видимых и при включённом
    /// параметре системы). Разметка списка привязывает к ним значок.
    /// </summary>
    private void AddVisibilityColumns(DataTable data)
    {
        if (data is null)
        {
            return;
        }

        if (!data.Columns.Contains(ColHidden))
        {
            data.Columns.Add(ColHidden, typeof(bool));
        }

        if (!data.Columns.Contains(ColOpenEye))
        {
            data.Columns.Add(ColOpenEye, typeof(bool));
        }

        var hidden = _repo.GetHiddenFieldNames();

        foreach (DataRow row in data.Rows)
        {
            var name = row[ColName]?.ToString()?.Trim() ?? string.Empty;
            // Стороны сделки (см. DealParty) в операциях не показываются никогда – глаз закрыт.
            var isHidden = name.Length > 0 && (hidden.Contains(name) || AL.Data.DealParty.IsParty(name));
            row[ColHidden] = isHidden;
            row[ColOpenEye] = !isHidden;
        }

        data.AcceptChanges();
    }

    private void ApplyFilter()
    {
        if (View is null)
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
            View.RowFilter = $"[{ColName}] LIKE '*{term}*'";
        }
        catch
        {
            View.RowFilter = string.Empty;
        }
        finally
        {
            // Отбор меняет и число строк, и место выбранной в них — значки со стрелками
            // считаются по этому месту.
            NotifyState();
        }
    }

    // ==================== Навигация по записям ====================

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

    [RelayCommand]
    private void FirstRecord() => MoveTo(0);

    [RelayCommand]
    private void PrevRecord() => MoveTo(CurrentIndex() - 1);

    [RelayCommand]
    private void NextRecord() => MoveTo(CurrentIndex() + 1);

    [RelayCommand]
    private void LastRecord() => MoveTo((View?.Count ?? 0) - 1);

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

    // ==================== Добавление / правка / удаление ====================

    /// <summary>
    /// НАЗВАНИЕ, КОТОРОЕ НЕ ПРИНЯЛИ последней проверкой (<see cref="AddCharacteristics"/>,
    /// <see cref="ApplyEdit"/>); null — приняли всё. Модель получает одни строки и полей формы не
    /// знает, потому курсор на неладное имя ставит окно: по этому названию оно находит поле
    /// среди ярлыков и помечает ошибочным (общее правило «ошибка → курсор на значение»).
    /// </summary>
    public string? RejectedName { get; private set; }

    /// <summary>Сообщение об отвергнутом названии — с запоминанием, какое (см. RejectedName).</summary>
    private bool Reject(string name, string message)
    {
        RejectedName = name;
        _dialog.ShowMessage(message);
        return false;
    }

    /// <summary>Добавить свойства (по одному имени на ярлык формы) в конец списка.</summary>
    public bool AddCharacteristics(IReadOnlyList<string> names)
    {
        RejectedName = null;
        try
        {
            // Названия должны быть уникальными внутри свойств фаз и не совпадать с полями операции.
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var raw in names)
            {
                var name = raw.Trim();
                if (name.Length == 0)
                {
                    continue;
                }

                if (string.Equals(name, OperationFieldsViewModel.BuiltinComment, StringComparison.OrdinalIgnoreCase))
                {
                    return Reject(name, "«Комментарий» – служебное свойство операции: такое название "
                        + "использовать нельзя.");
                }

                if (AL.Data.DealParty.IsParty(name))
                {
                    return Reject(name, $"«{name}» – служебное поле фазы: такое название использовать нельзя.");
                }

                if (!seen.Add(name) || _repo.PhaseFieldNameExists(name))
                {
                    return Reject(name,
                        $"Свойство «{name}» задействовано. Названия свойств должны "
                            + $"быть уникальными.");
                }

                if (_repo.OperationFieldNameExists(name))
                {
                    return Reject(name,
                        $"Поле «{name}» имеется среди полей операции. Названия полей "
                            + $"фаз и операции не должны совпадать.");
                }

                if (_repo.CharacteristicNameExists(name))
                {
                    return Reject(name,
                        $"Поле «{name}» задействовано в одном из справочников. Поля "
                            + $"с одинаковыми названиями не допускаются.");
                }
            }

            var order = MaxOrder();
            foreach (var raw in names)
            {
                var name = raw.Trim();
                if (name.Length == 0)
                {
                    continue;
                }

                order++;
                _repo.InsertReturningId(TblFields, new Dictionary<string, object?>
                {
                    [ColExpense] = IsExpense,
                    [ColName] = name,
                    [ColOrder] = order, // добавленные — в конец
                });
            }

            Load();
            return true;
        }
        catch (Exception ex)
        {
            _dialog.ShowError($"Не удалось добавить свойство.\n{ex.Message}");
            return false;
        }
    }

    /// <summary>Максимальный «Порядок» среди свойств этой стороны (0, если пусто).</summary>
    private int MaxOrder()
    {
        var max = 0;
        if (_data is not null)
        {
            foreach (DataRow r in _data.Rows)
            {
                if (r[ColOrder] is not (null or DBNull))
                {
                    max = System.Math.Max(max, System.Convert.ToInt32(r[ColOrder]));
                }
            }
        }

        return max;
    }

    /// <summary>Переместить выбранную свойство вверх по списку.</summary>
    public void MoveUp() => Move(-1);

    /// <summary>Переместить выбранную свойство вниз по списку.</summary>
    public void MoveDown() => Move(1);

    private void Move(int delta)
    {
        if (View is null || SelectedRow is null)
        {
            return;
        }

        var idx = CurrentIndex();
        var target = idx + delta;
        if (idx < 0 || target < 0 || target >= View.Count)
        {
            return;
        }

        var a = View[idx];
        var b = View[target];
        var movedId = a["ID"];

        try
        {
            // Меняем местами значения «Порядок» соседних строк.
            _repo.UpdateRow(TblFields, a["ID"], new Dictionary<string, object?> { [ColOrder] = b[ColOrder] });
            _repo.UpdateRow(TblFields, b["ID"], new Dictionary<string, object?> { [ColOrder] = a[ColOrder] });
            Load();
            SelectById(movedId);
        }
        catch (Exception ex)
        {
            _dialog.ShowError($"Не удалось изменить порядок.\n{ex.Message}");
        }
    }

    private void SelectById(object id)
    {
        if (View is null)
        {
            return;
        }

        for (var i = 0; i < View.Count; i++)
        {
            if (View[i]["ID"] is not (null or DBNull) &&
                System.Convert.ToInt32(View[i]["ID"]) == System.Convert.ToInt32(id))
            {
                SelectedRow = View[i];
                return;
            }
        }
    }

    /// <summary>
    /// Текущее имя выбранной свойства либо null (с сообщением о причине).
    /// Форму правки открывает представление — встроенной панелью, как при добавлении.
    /// </summary>
    /// <summary>
    /// Связать свойство фазы с дополнительным справочником и открыть его. Владелец —
    /// «Поля фазы»: приход и расход различать не нужно, названия свойств уникальны во
    /// всей базе.
    /// </summary>
    public void LinkSelected()
    {
        var field = EditTarget();
        if (field is null)
        {
            return;
        }

        try
        {
            var link = _repo.CreateExtraReference("Поля фазы", field);
            var options = new ReferenceTableOptions
            {
                TableName = link.TableName,
                IdColumn = "ID",
                UniqueColumn = link.Field
            };

            var vm = ReferenceTableViewModel.ForExtra($"Допсправочник: {link.Field}",
                options, _repo, _dialog, _shell, 2, refNumber: link.Id);
            vm.Tree = Tree; // значок возврата в дерево — как и во всех прочих окнах справочников
            vm.Load();
            _shell.ShowModal(vm, blocksMenu: false);
        }
        catch (Exception ex)
        {
            _dialog.ShowError($"Не удалось создать дополнительный справочник.\n{ex.Message}");
        }
    }

    public string? EditTarget()
    {
        var row = SelectedRow;
        if (row is null)
        {
            _dialog.ShowMessage("Выберите свойство.");
            return null;
        }

        return row[ColName]?.ToString() ?? string.Empty;
    }

    /// <summary>
    /// Применить новое имя свойства. false — имя не подошло (сообщение
    /// показано), форма правки остаётся открытой.
    /// </summary>
    public bool ApplyEdit(string newName)
    {
        RejectedName = null;
        var row = SelectedRow;
        if (row is null)
        {
            return false;
        }

        var current = row[ColName]?.ToString() ?? string.Empty;
        var updated = (newName ?? string.Empty).Trim();

        if (updated.Length == 0)
        {
            return Reject(updated, "Название свойства не может быть пустым.");
        }

        if (string.Equals(updated, current, StringComparison.Ordinal))
        {
            return true; // ничего не изменилось
        }

        if (string.Equals(updated, OperationFieldsViewModel.BuiltinComment, StringComparison.OrdinalIgnoreCase))
        {
            return Reject(updated, "«Комментарий» – служебное свойство операции: такое название использовать "
                + "нельзя.");
        }

        // Стороны сделки — служебные поля с полным замком (см. DealParty).
        if (AL.Data.DealParty.IsParty(current) || AL.Data.DealParty.IsParty(updated))
        {
            return Reject(updated, "«Отправители» и «Получатели» – служебные поля фазы: их нельзя переименовать, "
                + "и такое название использовать нельзя.");
        }

        if (_repo.OperationFieldNameExists(updated))
        {
            return Reject(updated,
                $"Поле «{updated}» имеется среди полей операции. Названия полей фаз "
                    + $"и операции не должны совпадать.");
        }

        // Уникальность внутри свойств фаз (изменение только регистра этого же поля — разрешено).
        if (!string.Equals(updated, current, StringComparison.OrdinalIgnoreCase) &&
            _repo.PhaseFieldNameExists(updated))
        {
            return Reject(updated,
                $"Свойство «{updated}» задействовано. Названия свойств должны быть "
                    + $"уникальными.");
        }

        try
        {
            _repo.UpdateRow(TblFields, row["ID"], new Dictionary<string, object?> { [ColName] = updated });
            _repo.RenameHiddenField(TblFields, current, updated); // сохранить скрытость при переименовании
            Load();
            return true;
        }
        catch (Exception ex)
        {
            _dialog.ShowError($"Не удалось изменить свойство.\n{ex.Message}");
            return false;
        }
    }

    /// <summary>Удалить выбранную свойство.</summary>
    public void Delete()
    {
        var row = SelectedRow;
        if (row is null)
        {
            _dialog.ShowMessage("Выберите свойство.");
            return;
        }

        var id = row["ID"];
        if (id is null or DBNull)
        {
            return;
        }

        if (AL.Data.DealParty.IsParty(row[ColName]?.ToString()))
        {
            _dialog.ShowMessage($"«{row[ColName]}» – служебное поле фазы: его нельзя удалить.");
            return;
        }

        // Свойства фаз удаляются свободно: данные учёта это не повреждает (запрет —
        // только у справочника объектов). Устаревшее свойство можно и просто скрыть.
        if (!_dialog.Confirm(
                "При удалении поля будут потеряны все относящиеся к нему данные. Удалить?",
                "Удаление"))
        {
            return;
        }

        try
        {
            var name = row[ColName]?.ToString() ?? string.Empty;
            // Удаляем поле и все связанные значения в «Значения фазы» одной операцией.
            _repo.DeletePhaseField(id);
            _repo.SetFieldHidden(TblFields, name, false); // убрать из реестра, если было скрыто
            Load();
        }
        catch (Exception ex)
        {
            _dialog.ShowError($"Не удалось удалить свойство.\n{ex.Message}");
        }
    }

    /// <summary>
    /// Переключить видимость выбранного свойства (скрыть/показать). Скрытое свойство
    /// исчезает из операций, но остаётся в базе со всеми значениями.
    /// </summary>
    public void ToggleVisibility()
    {
        var row = SelectedRow;
        if (row is null)
        {
            _dialog.ShowMessage("Выберите свойство.");
            return;
        }

        var name = row[ColName]?.ToString()?.Trim() ?? string.Empty;
        if (AL.Data.DealParty.IsParty(name))
        {
            _dialog.ShowMessage($"«{name}» – служебное поле фазы: в операциях его нет, и показать его там нельзя.");
            return;
        }

        if (name.Length == 0)
        {
            return;
        }

        var movedId = row["ID"];
        try
        {
            var nowHidden = !_repo.IsFieldHidden(TblFields, name);
            _repo.SetFieldHidden(TblFields, name, nowHidden);
            Load();
            if (movedId is not (null or DBNull))
            {
                SelectById(movedId);
            }
        }
        catch (Exception ex)
        {
            _dialog.ShowError($"Не удалось изменить видимость.\n{ex.Message}");
        }
    }

    private static string EscapeLike(string value)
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
