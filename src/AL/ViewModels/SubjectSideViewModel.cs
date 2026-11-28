using System.Data;
using AL.Data;
using AL.Services;

namespace AL.ViewModels;

/// <summary>
/// ВЕТВЬ ГРУППЫ СПРАВОЧНИКА СУБЪЕКТОВ — «Свои», «Чужие» или «Работники»: имена субъектов этой
/// группы, только для просмотра (решение пользователя, 30.09.2026; прежде ветвь была одна,
/// «Свои», и показывала всех субъектов с галочкой у своих).
///
/// Открывается переходом по ветви под «Именем» в дереве структуры — так же, как «Валюта» висит
/// под «Названием» в справочнике объектов.
///
/// ⚠️ ПРАВИТЬ ЗДЕСЬ НЕЛЬЗЯ НИЧЕГО (решение пользователя). Субъектов заводят в корневой таблице
/// справочника, и там же ярлык решает, в какую группу запись попадёт: окно это — взгляд на справочник, а не второй способ его вести.
/// </summary>
public sealed class SubjectSideViewModel : ReferenceTableViewModel
{
    private readonly int _group;

    private SubjectSideViewModel(IReferenceRepository repository, IDialogService dialog, IShellHost shell, int group)
        : base(SubjectSide.TitleOf(group), SubjectSide.ViewOptions, repository, dialog, shell)
    {
        _group = SubjectSide.Clamp(group);
    }

    /// <summary>Окно ветви поверх дерева. <paramref name="level"/> — номер в стопке окон.</summary>
    public static SubjectSideViewModel Create(IReferenceRepository repository,
        IDialogService dialog, IShellHost shell, int level, int group)
        => new(repository, dialog, shell, group)
        {
            ShowBackButton = true,
            WindowLevel = level,
            IsExtraReference = true,
            // Структура справочника ведётся деревом: кнопки «Поля» и «Дерево» здесь ни к чему.
            StructureViaTree = true
        };

    /// <summary>Ни добавления, ни правки, ни удаления: окно только показывает (см. описание класса).</summary>
    public override bool CanEditRecords => false;

    /// <summary>Ни одно поле не правится — ни в таблице, ни в форме.</summary>
    protected override bool IsColumnReadOnly(string column, bool inserting) => true;

    /// <summary>Только субъекты своей группы.</summary>
    protected override string SideFilter
        => View?.Table is { } data && data.Columns.Contains(SubjectSide.Column)
            ? SubjectSide.Where(_group)
            : string.Empty;

    /// <summary>
    /// ПОКАЗЫВАЕМ «ИМЯ» и ничего больше. Пользователь мог завести
    /// субъектам свои поля (телефон, адрес); здесь они не к месту: ветвь про одно — кто в
    /// группе, — а вся запись целиком видна в корневой таблице.
    /// </summary>
    public override bool IsHiddenColumn(string? name)
        => base.IsHiddenColumn(name)
           || !string.Equals(name, Table.UniqueColumn, StringComparison.OrdinalIgnoreCase);

    protected override void OnDataLoaded(DataTable data)
    {
        base.OnDataLoaded(data);
        ServiceColumn.Mark(data, SubjectSide.Column);
    }
}
