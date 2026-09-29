using System;
using AL.Data;
using AL.Services;

namespace AL.ViewModels;

/// <summary>
/// Создаёт деревья навигации по справочникам. Механизм ОБЩИЙ: реестр связей хранит
/// владельца строкой, и ему всё равно, справочник это, поля фаз или поля операций.
/// Различие лишь в том, откуда брать список свойств, и оно учтено в самой модели.
///
/// Отдельная сборка нужна потому, что деревьев четыре, а тип у них один: обычная
/// регистрация по типу дала бы только одно.
/// </summary>
public sealed class ReferenceNavFactory
{
    private readonly IReferenceRepository _repo;
    private readonly IDialogService _dialog;
    private readonly IShellHost _shell;

    public ReferenceNavFactory(IReferenceRepository repo, IDialogService dialog, IShellHost shell)
    {
        _repo = repo;
        _dialog = dialog;
        _shell = shell;
    }

    /// <param name="title">Название пункта меню: «Операции», «Субъекты» и так далее.</param>
    /// <param name="ownerTable">Таблица-владелец, от которой строится дерево.</param>
    /// <param name="openOwner">Чем открывается сам справочник (корневая ветвь).</param>
    public ReferenceNavViewModel Create(string title, string ownerTable, Func<NavItemViewModel> openOwner)
        => new(_repo, _dialog, _shell, title, ownerTable, openOwner);
}
