using System;
using System.Collections.Generic;
using System.Data;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using AL.ViewModels;

namespace AL.Views;

public partial class AddOperationView : UserControl
{
    public AddOperationView()
    {
        InitializeComponent();

        // Переход во ВТОРОЕ окно выполняет только кнопка «Выбрать»: двойной щелчок и Enter
        // в справочнике теперь лишь кладут записи в нижнюю таблицу выбора (единый принцип
        // со списками объектов). Поэтому на PickRequested больше не подписываемся.

        Loaded += (_, _) =>
        {
            if (DataContext is not AddOperationViewModel vm)
            {
                return;
            }

            vm.ObjectsDropped -= OnObjectsDropped;
            vm.ObjectsDropped += OnObjectsDropped;

            vm.EmptyFormRequested -= OpenEmptyRequested;
            vm.EmptyFormRequested += OpenEmptyRequested;

            // Объекты могли прилететь ДО того, как окно построилось.
            if (vm.PendingObjects is { Count: > 0 } waiting)
            {
                vm.PendingObjects = null;
                OnObjectsDropped(waiting);
            }

            // Просьба о пустой форме (Ctrl+«+») тоже могла прийти раньше окна.
            OpenEmptyRequested();
        };
    }

    /// <summary>
    /// ПУСТАЯ ФОРМА ПО ПРОСЬБЕ (Ctrl+«+»). Через очередь сообщений: просьба приходит в разгар
    /// перехода по меню, и открывать окно поверх недостроенного экрана нельзя.
    /// </summary>
    private void OpenEmptyRequested()
    {
        if (DataContext is not AddOperationViewModel vm || !vm.PendingEmptyForm)
        {
            return;
        }

        // ПЕРВОЕ ОКНО НА ВРЕМЯ ПЕРЕХОДА НЕ ПОКАЗЫВАЕМ (решение пользователя, то же и в списках
        // объектов): по Ctrl+«+» человек ждёт форму добавления, а видел сначала справочник,
        // потом форму поверх него. Яркость возвращается, как только форма закроется, — нажали
        // «Назад», и справочник на месте.
        //
        // ГАСИМ ДО ОЧЕРЕДИ, А НЕ В НЕЙ. Отложенная работа выполняется уже ПОСЛЕ того, как
        // справочник прорисован, — и он успевал показаться целым кадром (замечено пользователем
        // на перетаскивании). Просьба принята здесь, значит и гасить надо здесь.
        //
        // ГАСИМ ПРАВУЮ ПАНЕЛЬ ЦЕЛИКОМ, а не себя: заголовок раздела живёт в общей шапке, выше
        // страницы, и первое окно проступало им (см. MainWindow.DimShellPage).
        MainWindow.DimShellPage(true);

        Dispatcher.BeginInvoke(new Action(() =>
        {
            try
            {
                if (DataContext is not AddOperationViewModel v || !v.PendingEmptyForm)
                {
                    return;
                }

                v.PendingEmptyForm = false;      // просьба принята

                OpenPanel(v, Array.Empty<DataRowView>());
            }
            finally
            {
                MainWindow.DimShellPage(false);
            }
        }), System.Windows.Threading.DispatcherPriority.Background);
    }

    /// <summary>
    /// ЭКРАН УХОДИТ — ОТПИСЫВАЕМСЯ ОТ МОДЕЛИ. Модель окна живёт от старта программы (её держит
    /// левое меню), а сам экран строится по шаблону ЗАНОВО на каждый приход сюда. Без отписки
    /// каждое посещение оставляло бы в её событиях ещё один мёртвый экран: бросок объектов
    /// приходил бы во все прежние разом, и каждый открывал бы свою форму.
    /// То же самое давно сделано в списках объектов и операций.
    /// </summary>
    private void OnViewUnloaded(object sender, RoutedEventArgs e)
    {
        if (DataContext is AddOperationViewModel vm)
        {
            vm.ObjectsDropped -= OnObjectsDropped;
            vm.EmptyFormRequested -= OpenEmptyRequested;
        }
    }

    /// <summary>
    /// Вход на экран: справочник перечитывается (предыдущая операция могла дописать в него
    /// название) и сортируется по ID убыванием — новые сверху.
    /// </summary>
    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        if (DataContext is AddOperationViewModel vm)
        {
            // Справочник мог измениться, пока окна не было: словари быстрого ввода читаем
            // заново (см. ResetSuggestionCache).
            vm.ResetSuggestionCache();
            vm.ReloadTableSorted();
        }
    }

    /// <summary>
    /// Объекты перетащили на «Добавить»: открываем форму, заполнив её записями
    /// справочника с теми же названиями — оттуда придут и характеристики.
    /// </summary>
    private void OnObjectsDropped(IReadOnlyList<AddOperationViewModel.DroppedObject> dropped)
    {
        if (DataContext is not AddOperationViewModel vm)
        {
            return;
        }

        vm.PendingObjects = null;

        // ПЕРВОЕ ОКНО НЕ ПОКАЗЫВАЕМ С САМОГО БРОСКА (замечание пользователя: «для добавления не
        // убираете первое окно при перетаскивании»). Прежде яркость гасилась только в
        // OpenPanelWithTabs, а до неё две отложенные работы: справочник успевал прорисоваться
        // целым кадром. Бросок принят здесь — здесь и гасим; возвращаем на всех путях выхода.
        // Гасим правую панель целиком: у первого окна есть ещё и заголовок в общей шапке.
        MainWindow.DimShellPage(true);

        // Отложенно: окно могло только что стать текущим, и справочник ещё не прочитан.
        Dispatcher.BeginInvoke(new Action(() =>
        {
            // Считаем, отпущена ли уже панель: отпускать её дважды нельзя — счётчик
            // вложенности принял бы это за чужой возврат (см. MainWindow.DimShellPage).
            var dimmed = true;
            try
            {
                var tabs = new List<ObjectTab>();

                foreach (var item in dropped)
                {
                    var row = FindCatalogRow(vm, item.Name);
                    var tab = MakeTab(vm, row);

                    // Числа переносим ИЗ ОБЪЕКТА, а не из справочника: в справочнике их нет,
                    // там только название и характеристики.
                    Set(tab, AddOperationViewModel.FQty, item.Quantity);
                    Set(tab, AddOperationViewModel.FMass, item.Mass);
                    Set(tab, AddOperationViewModel.FSum, item.Sum);

                    tabs.Add(tab);
                }

                if (tabs.Count == 0)
                {
                    // Панель возвращаем ДО сообщения — как в списках объектов и операций:
                    // отказ должен лечь на живой экран, а не на пустоту.
                    MainWindow.DimShellPage(false);
                    dimmed = false;
                    vm.Dialog.ShowMessage("Не удалось разобрать выбранные объекты.");
                    return;
                }

                OpenPanelWithTabs(vm, tabs);
            }
            finally
            {
                if (dimmed)
                {
                    MainWindow.DimShellPage(false);
                }
            }
        }), System.Windows.Threading.DispatcherPriority.Background);

        static void Set(ObjectTab tab, string name, string value)
        {
            if (string.IsNullOrWhiteSpace(value))
            {
                return;
            }

            var field = tab.Fields.FirstOrDefault(
                f => string.Equals(f.Name, name, StringComparison.OrdinalIgnoreCase));

            if (field is { IsReadOnly: false })
            {
                field.Value = value;
            }
        }
    }

    /// <summary>Запись справочника с таким названием (null — такой нет).</summary>
    private static DataRowView? FindCatalogRow(AddOperationViewModel vm, string name)
    {
        if (vm.Table.View is not { } view || string.IsNullOrWhiteSpace(name))
        {
            return null;
        }

        foreach (DataRowView row in view)
        {
            var value = row.Row.Table.Columns.Contains(vm.Table.UniqueColumn)
                ? row[vm.Table.UniqueColumn]?.ToString()?.Trim()
                : null;

            if (string.Equals(value, name.Trim(), StringComparison.OrdinalIgnoreCase))
            {
                return row;
            }
        }

        return null;
    }

    /// <summary>«Добавить» — открыть окно ввода нескольких объектов (по вкладкам).</summary>
    private void OnAdd(object sender, RoutedEventArgs e)
    {
        if (DataContext is not AddOperationViewModel vm)
        {
            return;
        }

        // Ctrl+«Выбрать» — ПУСТАЯ форма ручного ввода НЕЗАВИСИМО от выбора (как Ctrl+«Удалить»):
        // удобно вписать совсем новый объект, не отвлекаясь на выделение в справочнике.
        // Кроме случая, когда кнопку нажали ОБЩЕЙ КЛАВИШЕЙ Ctrl+Enter: Ctrl там зажат ради
        // самой клавиши, и форма должна открыться по выбранным строкам, как при щелчке мышью.
        if (!MainWindow.FromActionKey
            && (Keyboard.Modifiers & ModifierKeys.Control) == ModifierKeys.Control)
        {
            OpenPanel(vm, Array.Empty<DataRowView>());
            return;
        }

        // Отобранные объекты — строки нижней таблицы «выбор», а если она пуста —
        // выделение в верхней (по одной вкладке на строку). Нет ни того, ни другого —
        // открываем одну пустую форму для самостоятельного ввода.
        // Справочник взят по имени: он один в этом окне, искать по дереву незачем.
        var selected = RefView.ChosenOrSelectedRows();

        OpenPanel(vm, selected);
    }

    /// <summary>
    /// Открыть форму добавления по отобранным записям справочника. Общая для обоих
    /// путей: кнопка «Выбрать» и перетаскивание объектов на пункт меню.
    /// </summary>
    private void OpenPanel(AddOperationViewModel vm, IReadOnlyList<DataRowView> selected)
    {
        // ПЕСОЧНЫЕ ЧАСЫ — СРАЗУ, до сборки вкладок. Готовя каждую вкладку, окно читает
        // справочник (названия и словари значений для быстрого ввода), и на нескольких
        // объектах это занимает секунду-другую. Прежде часы ставил только показ окна — то
        // есть уже ПОСЛЕ всей подготовки, и появлялись они через секунду после щелчка
        // (замечено пользователем). То же правило, что в CurrentObjectsView.OnMerge.
        AL.Services.UiBusy.UntilRendered();

        var tabs = new List<ObjectTab>();
        if (selected.Count == 0)
        {
            tabs.Add(MakeTab(vm, null));
        }
        else
        {
            foreach (var row in selected)
            {
                tabs.Add(MakeTab(vm, row));
            }
        }

        OpenPanelWithTabs(vm, tabs);
    }

    /// <summary>Открыть форму по готовым вкладкам (перетаскивание готовит их само).</summary>
    private void OpenPanelWithTabs(AddOperationViewModel vm, List<ObjectTab> tabs)
    {
        // Часы и здесь: вкладки перетаскивание готовит само, мимо OpenPanel, — а строки
        // уровня операции (ниже) тоже читаются из базы. Повторный вызов безвреден.
        AL.Services.UiBusy.UntilRendered();

        // Строки уровня операции строим ЗАРАНЕЕ, отдельной переменной: там же заводится
        // строка «Работа выполнена», и панели она передаётся самим объектом (по имени искать
        // нельзя — см. TabbedAddPanel).
        var operationLevel = vm.BuildOperationLevelFields();

        var panel = new TabbedAddPanel(
            vm.Shell,
            vm.Dialog,
            "2. Добавить новые объекты в базу",
            tabs,
            () => vm.BuildOperationFieldsFor(null),
            vm.RequiredField,
            operationLevel,
            (entries, opFields) => vm.CommitObjects(entries, opFields),
            catalogLookup: name => vm.LookupObjectCharacteristics(name),
            applyNumericType: (fields, name) => vm.ApplyNumericTypeForExisting(fields, name),
            labourField: vm.Labour.Field,
            labour: vm.Labour);

        // ПЕРВОЕ ОКНО ПОД ФОРМОЙ НЕ ПОКАЗЫВАЕМ. Форма и так закрывает его целиком, а на переходе
        // (особенно по Ctrl+«+» и перетаскиванием) справочник успевал мелькнуть отдельным кадром.
        // Яркость возвращается, как только форма закрылась, — «Назад» приводит справочник обратно.
        var wasOpacity = Opacity;
        Opacity = 0d;
        bool committed;
        try
        {
            committed = vm.Shell.ShowModal(panel) == true;
        }
        finally
        {
            Opacity = wasOpacity;
        }

        // ДОБАВИЛИ ДЕНЕЖНЫЙ ОБЪЕКТ БЕЗ ВАЛЮТЫ — напомнить о расчётной валюте (общее напоминание,
        // см. MoneyObjectNotice). Именно ЗДЕСЬ, после закрытия формы, а не в самой записи
        // объектов: иначе окна валюты и цены легли бы поверх ещё открытой формы добавления, и,
        // закрыв их, пользователь на миг увидел бы её снова.
        if (committed)
        {
            // Записанные объекты завели в справочнике новые названия — словари устарели.
            vm.ResetSuggestionCache();
            MoneyObjectNotice.Check();
        }

        // Форма отработала — выделение в справочнике больше не считается выбором
        // пользователя, как бы он ни вышел: по «Назад» или записав объекты.
        RefView.ResetUserSelection();

        if (committed)
        {
            // Выбор использован — очищаем. Справочник берём по имени: открытие формы
            // теперь общее для кнопки и для перетаскивания, и переменной из обработчика
            // кнопки здесь уже нет.
            RefView.ClearChosen();
        }
    }

    /// <summary>Собрать вкладку по строке справочника (row = null → пустая вкладка).</summary>
    private static ObjectTab MakeTab(AddOperationViewModel vm, DataRowView? row)
    {
        var fields = vm.BuildOperationFieldsFor(row);
        string? name = null;
        if (row is not null && row.Row.Table.Columns.Contains(vm.Table.UniqueColumn))
        {
            name = row[vm.Table.UniqueColumn]?.ToString()?.Trim();
        }

        return new ObjectTab(fields, row, string.IsNullOrEmpty(name) ? "Новый объект" : name!);
    }

    /// <summary>Найти первый дочерний элемент типа T (по имени, если задано).</summary>
    private static T? FindDescendant<T>(DependencyObject root, string? name) where T : FrameworkElement
    {
        var count = VisualTreeHelper.GetChildrenCount(root);
        for (var i = 0; i < count; i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is T fe && (name is null || fe.Name == name))
            {
                return fe;
            }

            var found = FindDescendant<T>(child, name);
            if (found is not null)
            {
                return found;
            }
        }

        return null;
    }
}
