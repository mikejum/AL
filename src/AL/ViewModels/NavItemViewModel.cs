using System.Collections.Generic;
using CommunityToolkit.Mvvm.ComponentModel;

namespace AL.ViewModels;

/// <summary>
/// Узел дерева навигации (левое меню). Может иметь дочерние ветви
/// (например, «Настройка» → «Субъекты», «Объекты»).
/// </summary>
public abstract partial class NavItemViewModel : ObservableObject
{
    /// <summary>Название пункта (общее): заголовок правой панели, ключи настроек и пр.</summary>
    public abstract string Title { get; }

    /// <summary>
    /// Явная подпись подпункта в левом меню — например, с номером «N. …» (нумерация задаётся
    /// при сборке раздела). Если задана, вытесняет <see cref="Title"/>. У пунктов, что
    /// переопределяют <see cref="MenuTitle"/> напрямую (операции — там номер уже в тексте),
    /// не действует.
    /// </summary>
    public string? MenuTitleOverride { get; set; }

    /// <summary>
    /// Подпись пункта именно в левом меню. По умолчанию совпадает с <see cref="Title"/> (или с
    /// <see cref="MenuTitleOverride"/>, если он задан); переопределяется там, где в меню нужен
    /// свой текст, не затрагивая заголовок окна, ключи настроек и прочие места с <see cref="Title"/>.
    /// </summary>
    public virtual string MenuTitle => MenuTitleOverride ?? Title;

    /// <summary>Заголовок в правой панели (по умолчанию совпадает с названием пункта).</summary>
    public virtual string HeaderText => Title;

    /// <summary>Тема помощи для кнопки «?» правой панели (по умолчанию — название пункта).
    /// Переопределяется там, где справка зависит от состояния (напр. страница «Остатков-оборотов»).</summary>
    public virtual string HelpTopic => Title;

    /// <summary>
    /// Цвет РАЗДЕЛА для подсветки в левом меню (цветная полоска у левого края): жёлтый — «Работа
    /// с объектами», зелёный — «Отчёты», красный — «Настройка». Задаётся при сборке раздела и
    /// назначается заголовку раздела и всем его подпунктам. Null — без подсветки.
    /// </summary>
    public System.Windows.Media.Brush? SectionBrush { get; set; }

    /// <summary>Глубина пункта в меню: 0 — заголовок раздела, 1 — подпункт. Влияет на отступ строки
    /// (<see cref="MenuRowMargin"/>): полоска раздела остаётся у самого края, а отступ подпунктов
    /// задаётся внутри строки, чтобы полоска шла сплошной линией сверху вниз.</summary>
    public int MenuDepth { get; set; }

    /// <summary>Отступ строки меню по глубине (подпункты — с бо́льшим левым отступом).</summary>
    public System.Windows.Thickness MenuRowMargin => new(MenuDepth == 0 ? 6 : 24, 1, 6, 1);

    /// <summary>Дочерние пункты (ветви). Пусто — лист дерева.</summary>
    public virtual IReadOnlyList<NavItemViewModel> Children => System.Array.Empty<NavItemViewModel>();

    /// <summary>
    /// ПЕРЕЧИТАТЬ НАДПИСИ ПОСЛЕ СМЕНЫ ЯЗЫКА. Подписи пунктов приходят из кода (свойства
    /// <see cref="MenuTitle"/>, <see cref="HeaderText"/>), а переводит их привязка; чтобы
    /// привязка пересчиталась, ей нужно уведомление — само по себе свойство не «менялось».
    /// </summary>
    public virtual void RefreshTexts()
    {
        OnPropertyChanged(nameof(MenuTitle));
        OnPropertyChanged(nameof(Title));
        OnPropertyChanged(nameof(HeaderText));
    }

    /// <summary>Пункт выбран.</summary>
    [ObservableProperty]
    private bool _isSelected;

    /// <summary>Ветвь раскрыта.</summary>
    [ObservableProperty]
    private bool _isExpanded;

    /// <summary>
    /// ПУНКТ ПРИТУШЕН – пока недоступен (решение пользователя, 26.09.2026): на пустой базе работать
    /// можно только с «Добавить», «Удалить» и «Настройкой»; прочие пункты оживают с первым объектом,
    /// «Актуализировать» и «Плановые объекты» – с первым плановым. Ставит MainViewModel.RefreshAvailability.
    /// </summary>
    [ObservableProperty]
    private bool _isDimmed;

    /// <summary>Подсказка притушенного пункта: когда он станет доступен.</summary>
    [ObservableProperty]
    private string? _dimmedTip;
}
