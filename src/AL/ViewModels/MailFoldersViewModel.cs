using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using AL.Data;
using AL.Services;
using CommunityToolkit.Mvvm.ComponentModel;

namespace AL.ViewModels;

/// <summary>Строка таблицы индивидуальных папок: чья папка и какая.</summary>
public sealed record MailFolderRow(string Counterparty, string Folder);

/// <summary>
/// ПАПКИ КОРРЕСПОНДЕНЦИИ — отдельное окно (решение пользователя).
///
/// Прежде папка задавалась строкой в самой «Корреспонденции». Пока папка одна, это удобно; но у
/// контрагентов могут быть СВОИ папки, и одной строкой их не показать — а знать, куда что
/// ложится, нужно. Поэтому строки из «Корреспонденции» убраны, а вместо них значок, ведущий
/// сюда: здесь и общая папка, и все индивидуальные разом.
///
/// ЯРЛЫКИ — «Входящие» и «Исходящие»: папки у них разные, и общая тоже своя у каждой.
///
/// ⚠️ ИНДИВИДУАЛЬНЫЕ ПАПКИ ЗДЕСЬ ТОЛЬКО ПОКАЗЫВАЮТСЯ. Задают их в карточке контрагента
/// («Справочник субъектов» → «Чужие» → значок настроек): настройка принадлежит субъекту, и
/// заводить ей второе место правки значило бы развести одно и то же по двум окнам.
/// </summary>
public sealed partial class MailFoldersViewModel : ObservableObject
{
    private readonly IReferenceRepository _repo;
    private readonly IDialogService _dialog;
    private readonly IShellHost _shell;

    public MailFoldersViewModel(IReferenceRepository repo, IDialogService dialog, IShellHost shell)
    {
        _repo = repo;
        _dialog = dialog;
        _shell = shell;
        Reload();
    }

    public IShellHost Shell => _shell;

    public string HeaderText => "Индивидуальные настройки";

    /// <summary>Открытый ярлык: 0 — входящие, 1 — исходящие.</summary>
    [ObservableProperty]
    private int _activeTab;

    partial void OnActiveTabChanged(int value) => Reload();

    /// <summary>Индивидуальные папки открытого ярлыка: контрагент и его папка.</summary>
    public ObservableCollection<MailFolderRow> Rows { get; } = new();

    /// <summary>Есть ли хоть одна индивидуальная папка (нет — вместо таблицы поясняющая строка).</summary>
    public bool HasRows => Rows.Count > 0;

    public void Reload()
    {
        Rows.Clear();

        IReadOnlyList<SubjectFolders> all;
        try
        {
            all = _repo.GetIndividualFolders();
        }
        catch
        {
            all = System.Array.Empty<SubjectFolders>();
        }

        foreach (var f in all)
        {
            var path = ActiveTab == 1 ? f.Outgoing : f.Incoming;
            if (!string.IsNullOrWhiteSpace(path))
            {
                Rows.Add(new MailFolderRow(f.Name, path.Trim()));
            }
        }

        OnPropertyChanged(nameof(HasRows));
    }
}
