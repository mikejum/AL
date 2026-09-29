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
/// «Настройка → Операции». Редактирует таблицу «Поля операции»: набор полей,
/// которыми (помимо комментария) характеризуются операции. Оформление — как «Фазы»,
/// но одним списком (без ярлыков): поиск, добавление, правка, удаление, порядок.
/// </summary>
public sealed partial class OperationFieldsViewModel : NavItemViewModel, IExportableView
{
    private const string TblFields = "Поля операции";
    private const string ColName = "Название поля";
    private const string ColOrder = "Порядок";

    /// <summary>Встроенное поле операции «Комментарий»: всегда первым, без правки/удаления.</summary>
    public const string BuiltinComment = "Комментарий";
    private const long BuiltinId = -1;

    /// <summary>Отображаемое имя поля в форме добавления/правки.</summary>
    public const string FieldCaption = "Свойства операции";

    private readonly IReferenceRepository _repo;
    private readonly IDialogService _dialog;
    private readonly IShellHost _shell;
    private DataTable? _data;

    public OperationFieldsViewModel(IReferenceRepository repo, IDialogService dialog, IShellHost shell)
    {
        _repo = repo;
        _dialog = dialog;
        _shell = shell;
    }

    public override string Title => "Операции";

    /// <summary>
    /// ПОМОЩЬ — ГЛАВА «СПРАВОЧНИКИ», как у соседних справочников. Без этого тема бралась из
    /// названия страницы («Операции») и открывала ОБЗОРНУЮ главу о том, какие операции бывают:
    /// в документе пользователя две главы названы «Операции», и по имени сюда не попасть.
    /// </summary>
    public override string HelpTopic => "Справочник операций";

    public override string HeaderText => "Редактировать свойства операции";

    public string ExportTitle => "Поля операции";

    /// <summary>Сохранить таблицу полей операции (с учётом фильтра) в Access и Excel.</summary>
    public void ExportCurrent(string accessPath, string excelPath)
        => ExportHelper.Run(View, "Поля операции", _repo, _dialog, accessPath, excelPath);

    public IShellHost Shell => _shell;

    public IDialogService Dialog => _dialog;

    /// <summary>Дерево связанных таблиц (иерархия свойств). Открывается иконкой из окна.</summary>
    public ReferenceNavViewModel? Tree { get; set; }

    /// <summary>Есть ли дерево — для показа иконки перехода к нему.</summary>
    public bool HasTree => Tree is not null;

    /// <summary>Открыть дерево связанных таблиц встроенным окном (с «Назад»).</summary>
    public void OpenTree()
    {
        if (Tree is null)
        {
            return;
        }

        Tree.Load();

        // Дерево показывается ВСТРОЕННЫМ ОКНОМ — значит, свою шапку оно рисует само
        // (заголовок страницы главное окно поверх модального окна не рисует).
        //
        // ВОЗВРАЩАЕМ ПРЕЖНЕЕ ЗНАЧЕНИЕ, А НЕ «нет»: одно и то же дерево показывается ВЛОЖЕННО
        // (дерево → таблица по «Перейти» → снова значок иерархии). Закрывшись, внутреннее окно
        // погасило бы признак, и наружное, всё ещё открытое, осталось бы без шапки.
        var wasWindow = Tree.ShownAsWindow;
        Tree.ShownAsWindow = true;
        try
        {
            _shell.ShowModal(Tree, blocksMenu: false);
        }
        finally
        {
            Tree.ShownAsWindow = wasWindow;
        }
    }

    [ObservableProperty]
    private DataView? _view;

    [ObservableProperty]
    private DataRowView? _selectedRow;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSearchText))]
    private string _searchText = string.Empty;

    public bool HasSearchText => !string.IsNullOrEmpty(SearchText);

    /// <summary>
    /// ДОСТУПНОСТЬ ЗНАЧКОВ НАД СПИСКОМ (как в свойствах фаз и в дереве полей справочника):
    /// значку, которому нужна выбранная запись, без выбора делать нечего – он притушен.
    /// Служебное «Комментарий» здесь не при чём: его нельзя переименовать, но об этом
    /// говорит сообщение, а не притушенный значок, – иначе причина осталась бы неизвестной.
    /// </summary>
    public bool HasSelection => SelectedRow is not null;

    /// <summary>
    /// Есть куда двигать выбранное свойство вверх / вниз. Служебное «Комментарий» ЗДЕСЬ учтено:
    /// оно всегда первое, само не двигается и выше себя никого не пускает (см. <see cref="Move"/>),
    /// а перемещение — единственное действие, которое отказывает МОЛЧА. Значок, который ничего не
    /// сделает и ничего не скажет, обязан быть притушен.
    /// </summary>
    public bool CanMoveUp => CanMove(-1);

    /// <inheritdoc cref="CanMoveUp"/>
    public bool CanMoveDown => CanMove(1);

    private bool CanMove(int delta)
    {
        if (View is null)
        {
            return false;
        }

        var idx = CurrentIndex();
        var target = idx + delta;
        return idx >= 0 && target >= 0 && target < View.Count
            && !IsBuiltin(View[idx]) && !IsBuiltin(View[target]);
    }

    /// <summary>Состояние списка изменилось: доступность значков над ним.</summary>
    private void NotifyState()
    {
        OnPropertyChanged(nameof(HasSelection));
        OnPropertyChanged(nameof(CanMoveUp));
        OnPropertyChanged(nameof(CanMoveDown));
    }

    partial void OnSelectedRowChanged(DataRowView? value) => NotifyState();

    [RelayCommand]
    private void ClearSearch() => SearchText = string.Empty;

    partial void OnSearchTextChanged(string value) => ApplyFilter();

    public bool IsLoaded { get; private set; }

    public void EnsureLoaded()
    {
        if (!IsLoaded)
        {
            Load();
            IsLoaded = true;
        }
    }

    public void Load()
    {
        try
        {
            _data = _repo.Query(
                $"SELECT [ID], [{ColName}], [{ColOrder}] FROM [{TblFields}] ORDER BY [{ColOrder}], [ID]",
                Array.Empty<object?>());

            // Встроенное «Комментарий» — всегда первым (виртуальная строка, не в базе).
            if (_data.Columns.Contains("ID"))
            {
                _data.Columns["ID"]!.ReadOnly = false;
                _data.Columns["ID"]!.AutoIncrement = false;
            }

            var builtin = _data.NewRow();
            builtin["ID"] = BuiltinId;
            builtin[ColName] = BuiltinComment;
            if (_data.Columns.Contains(ColOrder))
            {
                builtin[ColOrder] = 0;
            }

            _data.Rows.InsertAt(builtin, 0);
            _data.AcceptChanges();

            AddVisibilityColumns(_data);
            View = _data.DefaultView;
            ApplyFilter();
            SelectedRow = null;
        }
        catch (Exception ex)
        {
            _dialog.ShowError($"Не удалось загрузить «{TblFields}».\n{ex.Message}");
        }
    }

    /// <summary>Служебные столбцы состояния видимости (для значка «глаз»; в экспорт не идут — «__»).</summary>
    private const string ColHidden = "__Скрыто";
    private const string ColOpenEye = "__ГлазВидим";

    /// <summary>Дополнить таблицу полей столбцами состояния видимости (см. «Поля фазы»).</summary>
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
            // Встроенное «Комментарий» скрыть нельзя — оно всегда видимо.
            var isHidden = name.Length > 0
                           && !string.Equals(name, BuiltinComment, StringComparison.OrdinalIgnoreCase)
                           && hidden.Contains(name);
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
            View.RowFilter = string.IsNullOrWhiteSpace(SearchText)
                ? string.Empty
                : $"[{ColName}] LIKE '*{EscapeLike(SearchText.Trim())}*'";
        }
        catch
        {
            View.RowFilter = string.Empty;
        }
        finally
        {
            // Отбор меняет и число строк, и место выбранной в них — стрелки считаются по нему.
            NotifyState();
        }
    }

    /// <summary>
    /// НАЗВАНИЕ, КОТОРОЕ НЕ ПРИНЯЛИ последней проверкой (<see cref="AddFields"/>,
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

    /// <summary>Добавить поля операции (по одному имени на ярлык формы) в конец списка.</summary>
    public bool AddFields(IReadOnlyList<string> names)
    {
        RejectedName = null;
        try
        {
            // Названия должны быть уникальными внутри полей операции и не совпадать с свойствами фаз.
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var raw in names)
            {
                var name = raw.Trim();
                if (name.Length == 0)
                {
                    continue;
                }

                if (string.Equals(name, BuiltinComment, StringComparison.OrdinalIgnoreCase)
                    || AL.Data.OperationAction.IsAction(name))
                {
                    return Reject(name, $"«{name}» – служебное свойство: такое название "
                        + "использовать нельзя.");
                }

                if (!seen.Add(name) || _repo.OperationFieldNameExists(name))
                {
                    return Reject(name,
                        $"Свойство «{name}» в базе имеется. Названия должны быть уникальными.");
                }

                if (_repo.CharacteristicNameExists(name))
                {
                    return Reject(name,
                        $"Поле «{name}» используется в одном из справочников. Поля "
                            + $"с одинаковыми названиями не допускаются.");
                }

                if (_repo.PhaseFieldNameExists(name))
                {
                    return Reject(name,
                        $"Свойство «{name}» имеется среди свойств фаз. Названия свойств "
                            + $"операции и фазы не должны совпадать.");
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
                    [ColName] = name,
                    [ColOrder] = order,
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

    private int MaxOrder()
    {
        var max = 0;
        if (_data is not null)
        {
            foreach (DataRow r in _data.Rows)
            {
                if (r[ColOrder] is not (null or DBNull))
                {
                    max = Math.Max(max, Convert.ToInt32(r[ColOrder]));
                }
            }
        }

        return max;
    }

    /// <summary>Встроенное поле «Комментарий» (нельзя править/удалять/двигать).</summary>
    private static bool IsBuiltin(DataRowView row)
        => row["ID"] is not (null or DBNull) && Convert.ToInt64(row["ID"]) == BuiltinId;

    /// <summary>
    /// Текущее имя поля, которое можно переименовать, либо null (с сообщением о причине).
    /// Саму форму правки открывает представление — встроенной панелью, как при добавлении.
    /// </summary>
    /// <summary>
    /// Связать свойство с дополнительным справочником и открыть его. Владелец связи —
    /// таблица «Поля операции»: свойства фаз и операций живут не столбцами, а записями, но для
    /// реестра это неважно — он хранит владельца строкой.
    /// </summary>
    public void LinkSelected()
    {
        // НЕ EditTarget: тот запрещает встроенные свойства, потому что их нельзя
        // ПЕРЕИМЕНОВАТЬ. К связыванию это отношения не имеет — справочник можно завести
        // и для «Комментария».
        var row = SelectedRow;
        if (row is null)
        {
            _dialog.ShowMessage("Выберите свойство.");
            return;
        }

        var field = row[ColName]?.ToString() ?? string.Empty;
        if (string.IsNullOrWhiteSpace(field))
        {
            return;
        }

        try
        {
            var link = _repo.CreateExtraReference("Поля операции", field);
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

    /// <summary>
    /// Показана встроенным окном (из дерева связанных таблиц), а не страницей меню.
    /// От этого зависят внешние отступы, заголовок и кнопка «Назад»: странице их даёт
    /// оболочка, встроенному окну — некому.
    /// </summary>
    [ObservableProperty]
    private bool _isOverlay;

    [RelayCommand]
    private void Back() => _shell.CloseModal(true);

    public string? EditTarget()
    {
        var row = SelectedRow;
        if (row is null)
        {
            _dialog.ShowMessage("Выберите свойство.");
            return null;
        }

        if (IsBuiltin(row))
        {
            _dialog.ShowMessage("«Комментарий» – служебное свойство: его нельзя переименовать.");
            return null;
        }

        return row[ColName]?.ToString() ?? string.Empty;
    }

    /// <summary>
    /// Применить новое имя поля операции. Возвращает false, если имя не подошло
    /// (сообщение уже показано) — форма правки при этом остаётся открытой.
    /// </summary>
    public bool ApplyEdit(string newName)
    {
        RejectedName = null;
        var row = SelectedRow;
        if (row is null || IsBuiltin(row))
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
            return true; // ничего не изменилось — просто закрываем форму
        }

        if (string.Equals(updated, BuiltinComment, StringComparison.OrdinalIgnoreCase)
            || AL.Data.OperationAction.IsAction(updated))
        {
            return Reject(updated, $"«{updated}» – служебное свойство: такое название использовать нельзя.");
        }

        if (_repo.PhaseFieldNameExists(updated))
        {
            return Reject(updated,
                $"Свойство «{updated}» имеется среди свойств фаз. Названия свойств "
                    + $"операции и фазы не должны совпадать.");
        }

        // Уникальность внутри полей операции (изменение только регистра этого же поля — разрешено).
        if (!string.Equals(updated, current, StringComparison.OrdinalIgnoreCase) &&
            _repo.OperationFieldNameExists(updated))
        {
            return Reject(updated,
                $"Свойство «{updated}» уже задействовано. Названия свойств операции "
                    + $"должны быть уникальными.");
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

    public void Delete()
    {
        var row = SelectedRow;
        if (row is null)
        {
            _dialog.ShowMessage("Выберите свойство.");
            return;
        }

        if (IsBuiltin(row))
        {
            _dialog.ShowMessage("«Комментарий» – служебное свойство, его нельзя удалить.");
            return;
        }

        var id = row["ID"];
        if (id is null or DBNull)
        {
            return;
        }

        // Свойства операций удаляются свободно: данные учёта это не повреждает (запрет —
        // только у справочника объектов). Устаревшее свойство можно и просто скрыть.
        if (!_dialog.Confirm(
                "При удалении свойства будут потеряны все относящиеся к нему данные. "
                    + "Удалить?",
                "Удаление"))
        {
            return;
        }

        try
        {
            var name = row[ColName]?.ToString() ?? string.Empty;
            _repo.DeleteOperationField(id);
            _repo.SetFieldHidden(TblFields, name, false); // убрать из реестра, если было скрыто
            Load();
        }
        catch (Exception ex)
        {
            _dialog.ShowError($"Не удалось удалить свойство.\n{ex.Message}");
        }
    }

    /// <summary>
    /// Переключить видимость выбранного свойства (скрыть/показать). Встроенное
    /// «Комментарий» скрыть нельзя.
    /// </summary>
    public void ToggleVisibility()
    {
        var row = SelectedRow;
        if (row is null)
        {
            _dialog.ShowMessage("Выберите свойство.");
            return;
        }

        if (IsBuiltin(row))
        {
            _dialog.ShowMessage("«Комментарий» – встроенное свойство, его нельзя скрыть.");
            return;
        }

        var name = row[ColName]?.ToString()?.Trim() ?? string.Empty;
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

    public void MoveUp() => Move(-1);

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

        // Встроенное «Комментарий» не двигаем и не даём встать выше него.
        if (IsBuiltin(a) || IsBuiltin(b))
        {
            return;
        }

        var movedId = a["ID"];

        try
        {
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

    private void SelectById(object id)
    {
        if (View is null)
        {
            return;
        }

        for (var i = 0; i < View.Count; i++)
        {
            if (View[i]["ID"] is not (null or DBNull) &&
                Convert.ToInt32(View[i]["ID"]) == Convert.ToInt32(id))
            {
                SelectedRow = View[i];
                return;
            }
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
