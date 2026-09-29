using System;
using System.Data;
using System.Windows;
using System.Windows.Controls;
using AL.Data;
using AL.Services;

namespace AL.Views;

/// <summary>
/// Встроенная панель выбора одного субъекта («контрагента») из справочника.
/// Текущий субъект в списке не показывается: обмен с самим собой невозможен.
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
    private readonly int _excludeSubjectId;

    public SubjectPickPanel(IReferenceRepository repo, IShellHost shell, IDialogService dialog, int excludeSubjectId)
    {
        InitializeComponent();

        _shell = shell;
        _dialog = dialog;
        _repo = repo;
        _excludeSubjectId = excludeSubjectId;

        // Ярлык, на котором закончили в прошлый раз (как в самом справочнике субъектов).
        // Ставится ДО первого чтения — иначе список пришлось бы читать дважды.
        SideTabs.SelectedIndex = SubjectSide.Clamp(UserSettings.Current.CounterpartyTab);

        LoadSubjects(notifyEmpty: true);
    }

    /// <summary>Открытый ярлык: своих или чужих субъектов показывать.</summary>
    private bool OwnSide => SideTabs.SelectedIndex != SubjectSide.OtherTab;

    /// <summary>
    /// Сменили ярлык — перечитываем список. Пустоту здесь не оговариваем: половина может быть
    /// пуста по делу (чужих ещё не заводили), и сообщение об этом на каждом щелчке мешало бы.
    /// </summary>
    private void OnSideTabChanged(object sender, SelectionChangedEventArgs e)
    {
        // Событие всплывает и от вложенных элементов — реагируем только на свой TabControl.
        // И только когда панель уже построена: при разборе разметки таблицы ещё нет.
        if (!ReferenceEquals(e.OriginalSource, SideTabs) || SubjectsGrid is null)
        {
            return;
        }

        UserSettings.Current.CounterpartyTab = SubjectSide.Clamp(SideTabs.SelectedIndex);
        UserSettings.Current.Save();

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
            // Исключаем текущего субъекта только если он задан (ID > 0). Иначе показываем всех:
            // сравнение «[ID] <> NULL/0-без-субъекта» иначе могло бы вернуть пустой список.
            // ОТБОР ПО ОТКРЫТОМУ ЯРЛЫКУ. Пустота у признака считается «свой»: субъекты,
            // заведённые до деления справочника на половины, все свои.
            var side = OwnSide
                ? $"([{SubjectSide.Column}] = True OR [{SubjectSide.Column}] IS NULL)"
                : $"[{SubjectSide.Column}] = False";

            var where = _excludeSubjectId > 0 ? $"[ID] <> ? AND {side}" : side;
            var args = _excludeSubjectId > 0
                ? new object?[] { _excludeSubjectId }
                : System.Array.Empty<object?>();

            var dt = _repo.Query(
                $"SELECT [ID], [Имя] FROM [{CatalogSubjects}] WHERE {where} ORDER BY [Имя]", args);
            SubjectsGrid.ItemsSource = dt?.DefaultView;

            // ПУСТАЯ ПОЛОВИНА — НЕ ПОВОД ДЛЯ СООБЩЕНИЯ ПРИ ОТКРЫТИИ (замечание пользователя).
            // Человек только зашёл выбрать контрагента, а ему уже выговаривают; пустой список он
            // и так видит, а на соседний ярлык посмотрит сам. Сказать есть смысл ТОГДА, когда он
            // попробует выбрать из пустого, — это и делает OnChoose.
        }
        catch (Exception ex)
        {
            _dialog.ShowError($"Не удалось прочитать Справочник субъектов.\n{ex.Message}");
        }
    }

    /// <summary>При открытии — выделить верхнюю строку и отдать ей фокус.</summary>
    private void OnPanelLoaded(object sender, RoutedEventArgs e)
    {
        Dispatcher.BeginInvoke(new Action(() =>
        {
            if (SubjectsGrid.Items.Count == 0)
            {
                return;
            }

            SubjectsGrid.SelectedIndex = 0;
            SubjectsGrid.ScrollIntoView(SubjectsGrid.Items[0]);
            SubjectsGrid.Focus();

            // Фокус на саму строку — иначе Enter уйдёт в таблицу, а не в выбор.
            if (SubjectsGrid.ItemContainerGenerator.ContainerFromIndex(0) is DataGridRow row)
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

    private void OnChoose(object sender, RoutedEventArgs e)
    {
        if (SubjectsGrid.SelectedItem is not DataRowView row)
        {
            // ВЫБИРАТЬ НЕ ИЗ ЧЕГО — говорим, куда смотреть. Именно здесь, а не при открытии
            // окна: подсказка нужна тому, кто попытался выбрать, а не всякому вошедшему.
            _dialog.ShowMessage(SubjectsGrid.Items.Count == 0
                // Кнопки «Справочник субъектов» в окне больше нет (решение пользователя, 13.09.2026).
                ? "На этом ярлыке субъектов нет. Посмотрите на соседнем или заведите нужного "
                    + "в «Настройка → Справочник субъектов»."
                : "Выберите контрагента.");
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

        _shell.CloseModal(true);
    }
}
