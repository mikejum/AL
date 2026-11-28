using System.Data;
using System.Windows;
using System.Windows.Controls;
using AL.Data;
using AL.Services;

namespace AL.Views;

/// <summary>
/// Встроенная панель выбора одного субъекта («контрагента») из справочника.
/// Включает текущего субъекта; допустимость выбора проверяет выполняемое действие.
/// Результат — <see cref="ChosenId"/>/<see cref="ChosenName"/>, окно закрывается
/// через <see cref="IShellHost"/> с результатом true.
/// </summary>
public partial class SubjectPickPanel : UserControl
{
    private const string CatalogSubjects = "Справочник субъектов";

    private readonly IShellHost _shell;
    private readonly IDialogService _dialog;

    /// <summary>ID выбранного субъекта (0 — не выбран).</summary>
    public int ChosenId { get; private set; }

    /// <summary>Имя выбранного субъекта.</summary>
    public string ChosenName { get; private set; } = string.Empty;

    private readonly IReferenceRepository _repo;

    /// <param name="onlyGroup">Только эта группа (ярлыков нет, выбор ярлыка не запоминается):
    /// «Выплатить зарплату» выбирает работника (30.09.2026). null – все три ярлыка.</param>
    /// <param name="startTab">Открыть на этом ярлыке (ярлыки видны, выбор ярлыка не запоминается): «Выплатить
    /// зарплату» открывает «Работников» (решение пользователя, 02.10.2026).</param>
    /// <param name="onChosen">РЕЖИМ СТРАНИЦЫ (решение пользователя, 04.10.2026; первое окно «Отработано субъектом»):
    /// окно – пункт меню, а не встроенное окно; заголовок, «?» и отступы даёт главное окно, «Назад» нет,
    /// «Выбрать» отдаёт субъекта этому действию.</param>
    /// <param name="withoutOthers">Без ярлыка «Чужие» (решение пользователя, 05.10.2026; «17. Потребить»): потребитель –
    /// свой субъект либо работник.</param>
    /// <param name="header">Свой заголовок окна (null – прежний).</param>
    public SubjectPickPanel(IReferenceRepository repo, IShellHost shell, IDialogService dialog,
        int? onlyGroup = null, int? startTab = null, Action<int, string>? onChosen = null,
        bool withoutOthers = false, string? header = null)
    {
        InitializeComponent();

        if (withoutOthers)
        {
            ((TabItem)SideTabs.Items[SubjectSide.OtherTab]).Visibility = Visibility.Collapsed;
        }

        _onChosen = onChosen;
        if (onChosen is not null)
        {
            Root.Margin = new Thickness(0);
            Header.Visibility = Visibility.Collapsed;
            HelpIcon.Visibility = Visibility.Collapsed;
            BackIcon.Visibility = Visibility.Collapsed;
            BackButton.Visibility = Visibility.Collapsed;
        }

        _shell = shell;
        _dialog = dialog;
        _repo = repo;
        _onlyGroup = onlyGroup;

        if (onlyGroup is int g)
        {
            SideTabs.Visibility = Visibility.Collapsed;
            SideTabs.SelectedIndex = SubjectSide.Clamp(g);
            if (g == SubjectSide.WorkerTab)
            {
                Header.Text = AL.Services.Lang.T("Выбрать работника");
            }
        }
        else if (startTab is int s)
        {
            _rememberTab = false;
            SideTabs.SelectedIndex = SubjectSide.Clamp(s);
            if (s == SubjectSide.WorkerTab)
            {
                Header.Text = AL.Services.Lang.T("Выбрать работника");
            }
        }
        else
        {
            // Ярлык, на котором закончили в прошлый раз (как в самом справочнике субъектов).
            // Ставится ДО первого чтения — иначе список пришлось бы читать дважды.
            SideTabs.SelectedIndex = SubjectSide.Clamp(UserSettings.Current.CounterpartyTab);
        }

        if (header is not null)
        {
            Header.Text = AL.Services.Lang.T(header);
        }

        LoadSubjects(notifyEmpty: true);
    }

    private readonly int? _onlyGroup;

    /// <summary>Режим страницы: кому отдать выбранного субъекта (null – встроенное окно, «Выбрать» его закрывает).</summary>
    private readonly Action<int, string>? _onChosen;

    /// <summary>Запоминать открытый ярлык между сеансами (не у окна, открытого на заданном ярлыке).</summary>
    private bool _rememberTab = true;

    /// <summary>Открытый ярлык: какую группу субъектов показывать (свои, чужие, работники).</summary>
    private int Group => _onlyGroup ?? SubjectSide.Clamp(SideTabs.SelectedIndex);

    /// <summary>
    /// Сменили ярлык — перечитываем список. Пустоту здесь не оговариваем: половина может быть
    /// пуста по делу (чужих ещё не заводили), и сообщение об этом на каждом щелчке мешало бы.
    /// </summary>
    private void OnSideTabChanged(object sender, SelectionChangedEventArgs e)
    {
        // Событие всплывает и от вложенных элементов — реагируем только на свой TabControl.
        // И только когда панель уже построена: при разборе разметки таблицы ещё нет.
        if (!ReferenceEquals(e.OriginalSource, SideTabs) || SubjectsGrid is null || _onlyGroup is not null)
        {
            return;
        }

        if (_rememberTab)
        {
            UserSettings.Current.CounterpartyTab = SubjectSide.Clamp(SideTabs.SelectedIndex);
            UserSettings.Current.Save();
        }

        LoadSubjects(notifyEmpty: false);
    }

    /// <summary>
    /// Перечитать список субъектов. Отдельным методом: тем же чтением список обновляется после
    /// правки справочника, открытого прямо отсюда.
    /// </summary>
    /// <param name="notifyEmpty">Сказать, если субъектов нет вовсе (только при открытии окна:
    /// после правки пустой список — уже осознанный выбор пользователя, и повторять нечего).</param>
    private void LoadSubjects(bool notifyEmpty)
    {
        try
        {
            // ОТБОР ПО ОТКРЫТОМУ ЯРЛЫКУ. Пустота у признака считается «свой»: субъекты,
            // заведённые до деления справочника на половины, все свои.
            var side = SubjectSide.Where(Group);

            var dt = _repo.Query(
                $"SELECT [ID], [Имя] FROM [{CatalogSubjects}] WHERE {side} ORDER BY [Имя]", Array.Empty<object?>());
            SubjectsGrid.ItemsSource = dt?.DefaultView;

            // ПУСТАЯ ПОЛОВИНА — НЕ ПОВОД ДЛЯ СООБЩЕНИЯ ПРИ ОТКРЫТИИ (замечание пользователя).
            // Человек только зашёл выбрать контрагента, а ему уже выговаривают; пустой список он
            // и так видит, а на соседний ярлык посмотрит сам. Сказать есть смысл ТОГДА, когда он
            // попробует выбрать из пустого, — это и делает OnChoose.
        }
        catch (Exception ex)
        {
            _dialog.ShowError($"Не удалось прочитать «Свойства субъектов». {ex.Message}");
        }
    }

    /// <summary>При открытии — выделить верхнюю строку и отдать ей фокус.</summary>
    private void OnPanelLoaded(object sender, RoutedEventArgs e)
    {
        // Окно «загружается» и при возвращении в него (закрылось окно записи над ним) – рамка мигает и тогда.
        FlashEffects.PulseBorder(ChooseFlash);

        Dispatcher.BeginInvoke(new Action(() =>
        {
            if (SubjectsGrid.Items.Count == 0)
            {
                return;
            }

            if (SubjectsGrid.SelectedIndex < 0)
                SubjectsGrid.SelectedIndex = 0;
            SubjectsGrid.ScrollIntoView(SubjectsGrid.SelectedItem);
            SubjectsGrid.Focus();

            // Фокус на саму строку — иначе Enter уйдёт в таблицу, а не в выбор.
            if (SubjectsGrid.SelectedItems.Count == 1
                && SubjectsGrid.ItemContainerGenerator.ContainerFromItem(SubjectsGrid.SelectedItem) is DataGridRow row)
            {
                row.Focus();
            }
        }), System.Windows.Threading.DispatcherPriority.Background);
    }

    /// <summary>Enter — выбрать выделенного субъекта (как двойной щелчок).</summary>
    private void OnGridKeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (e.Key != System.Windows.Input.Key.Enter)
        {
            return;
        }

        e.Handled = true;
        OnChoose(sender, e);
    }

    private void OnCancel(object sender, RoutedEventArgs e) => _shell.CloseModal(false);

    // ==================== Правка «Свойств субъектов» (решение пользователя, 02.10.2026) ====================
    //
    // Недостающего субъекта заводят прямо из окна выбора – на открытом ярлыке. Окна записи – те же, что
    // на странице «Свойства субъектов» (её модель и правит базу: проверки имени, группа по ярлыку, запрет
    // удаления упомянутых). Открываются поверх выбора; закрылись – список перечитан, выбор на месте.

    /// <summary>
    /// Модель страницы «Свойства субъектов» на ярлыке этого окна; прежний ярлык страницы вернёт
    /// <paramref name="restore"/>. null – страницы нет (сказано сообщением).
    /// </summary>
    private AL.ViewModels.SubjectsViewModel? Subjects(out Action restore)
    {
        restore = () => { };
        var main = Application.Current?.MainWindow?.DataContext as AL.ViewModels.MainViewModel;
        // Пункт меню «Свойства субъектов» – дерево связанных таблиц; сама таблица – у раздела «Настройка».
        var vm = main?.Nodes.OfType<AL.ViewModels.SettingsViewModel>().FirstOrDefault()?.Subjects;
        if (vm is null)
        {
            _dialog.ShowMessage("«Свойства субъектов» не найдены.");
            return null;
        }

        var was = vm.SelectedSideTab;
        var savedTab = UserSettings.Current.SubjectsTab;
        vm.SelectedSideTab = Group;
        vm.Load();
        restore = () =>
        {
            vm.SelectedSideTab = was;
            UserSettings.Current.SubjectsTab = savedTab;
        };
        return vm;
    }

    /// <summary>Строка страницы справочника для выделенного субъекта окна (null – не выделен).</summary>
    private static DataRowView? RowOf(AL.ViewModels.SubjectsViewModel vm, object? id)
        => vm.View?.Cast<DataRowView>().FirstOrDefault(r => Equals(r["ID"]?.ToString(), id?.ToString()));

    /// <summary>Перечитать список и встать на субъекта с таким именем (если он есть).</summary>
    private void Reload(string? name)
    {
        LoadSubjects(notifyEmpty: false);
        if (string.IsNullOrWhiteSpace(name))
        {
            return;
        }

        var row = SubjectsGrid.Items.OfType<DataRowView>()
            .FirstOrDefault(r => string.Equals(r["Имя"]?.ToString()?.Trim(), name.Trim(), StringComparison.OrdinalIgnoreCase));
        if (row is not null)
        {
            SubjectsGrid.SelectedItem = row;
            SubjectsGrid.ScrollIntoView(row);
        }
    }

    private void OnAddSubject(object sender, RoutedEventArgs e)
    {
        if (Subjects(out var restore) is not { } vm)
        {
            return;
        }

        IReadOnlySet<string>? added = null;
        try
        {
            var initial = vm.BuildFields(null);
            if (initial.Count == 0)
            {
                return;
            }

            var panel = new TabbedAddPanel(_shell, _dialog, vm.AddTitle,
                new List<ObjectTab> { new(initial, null, "Запись № 1") },
                () => vm.BuildFields(null), vm.UniqueColumn, operationFields: null,
                commit: (data, _) =>
                {
                    var ok = vm.SaveRecords(data.Select(d => d.Fields).ToList());
                    if (ok)
                    {
                        added = GridSelectionSync.RecordNames(data.Select(d => d.Fields), vm.UniqueColumn);
                    }

                    return ok;
                },
                hideTabs: true, fieldColumnHeader: "Свойства", okText: "Сохранить",
                helpTopic: "Редактирование таблиц справочников", confirmDiscard: true);
            _shell.ShowModal(panel);
        }
        finally
        {
            restore();
        }

        if (added is not null)
        {
            LoadSubjects(notifyEmpty: false);
            GridSelectionSync.SelectByNames(SubjectsGrid, vm.UniqueColumn, added);
        }
    }

    private void OnEditSubject(object sender, RoutedEventArgs e)
    {
        if (SubjectsGrid.SelectedItem is not DataRowView picked)
        {
            _dialog.ShowMessage("Выберите запись.");
            return;
        }

        if (Subjects(out var restore) is not { } vm)
        {
            return;
        }

        string? name = picked["Имя"]?.ToString();
        try
        {
            var row = RowOf(vm, picked["ID"]);
            if (row is null)
            {
                return;
            }

            if (vm.GetEditBlockReason(row) is { } reason)
            {
                _dialog.ShowMessage(reason);
                return;
            }

            var panel = new TabbedAddPanel(_shell, _dialog, vm.EditTitle,
                new List<ObjectTab> { new(vm.BuildFields(row), row, "Запись № 1") },
                () => vm.BuildFields(null), vm.UniqueColumn, operationFields: null,
                commit: (data, _) =>
                {
                    var rec = data.First();
                    var ok = vm.SaveRecord(rec.Source, rec.Fields);
                    if (ok)
                    {
                        name = rec.Fields.FirstOrDefault(f => f.Name == vm.UniqueColumn)?.Value ?? name;
                    }

                    return ok;
                },
                singleRecord: true, fieldColumnHeader: "Свойства", okText: "Сохранить",
                helpTopic: "Редактирование таблиц справочников", confirmDiscard: true);
            _shell.ShowModal(panel);
        }
        finally
        {
            restore();
        }

        Reload(name);
    }

    private void OnDeleteSubject(object sender, RoutedEventArgs e)
    {
        if (SubjectsGrid.SelectedItem is not DataRowView picked)
        {
            _dialog.ShowMessage("Выберите запись.");
            return;
        }

        if (Subjects(out var restore) is not { } vm)
        {
            return;
        }

        try
        {
            if (RowOf(vm, picked["ID"]) is { } row)
            {
                vm.DeleteRows(new List<DataRowView> { row });
            }
        }
        finally
        {
            restore();
        }

        Reload(null);
    }

    private void OnChoose(object sender, RoutedEventArgs e)
    {
        if (SubjectsGrid.SelectedItem is not DataRowView row)
        {
            // ВЫБИРАТЬ НЕ ИЗ ЧЕГО — говорим, куда смотреть. Именно здесь, а не при открытии
            // окна: подсказка нужна тому, кто попытался выбрать, а не всякому вошедшему.
            _dialog.ShowMessage(SubjectsGrid.Items.Count == 0
                // Кнопки «Справочник субъектов» в окне больше нет (решение пользователя, 13.09.2026).
                ? _onlyGroup == SubjectSide.WorkerTab
                    ? "Работников нет. Заведите их в «Настройка → Свойства субъектов», ярлык «Работники»."
                    : "На этом ярлыке субъектов нет. Посмотрите на соседнем или заведите нужного "
                        + "в «Настройка → Свойства субъектов»."
                : _onlyGroup == SubjectSide.WorkerTab ? "Выберите работника." : "Выберите контрагента.");
            return;
        }

        var id = row["ID"];
        if (id is null or DBNull)
        {
            _dialog.ShowMessage("У выбранной записи нет идентификатора.");
            return;
        }

        ChosenId = Convert.ToInt32(id);
        ChosenName = row["Имя"] is null or DBNull ? string.Empty : row["Имя"].ToString() ?? string.Empty;

        if (_onChosen is not null)
        {
            _onChosen(ChosenId, ChosenName);
            return;
        }

        _shell.CloseModal(true);
    }
}
