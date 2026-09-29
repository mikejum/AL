using System;
using System.Data;
using AL.Data;
using AL.Services;

namespace AL.ViewModels;

/// <summary>
/// ВЕТВЬ «СВОИ» СПРАВОЧНИКА СУБЪЕКТОВ — таблица «Имя» + «Свои», только для просмотра.
///
/// Открывается переходом по ветви «Свои», что висит под «Именем» в дереве структуры, — так же,
/// как «Валюта» висит под «Названием» в справочнике объектов. Показывает ВСЕХ субъектов подряд,
/// своих и чужих, а галочка стои́т у своих.
///
/// ⚠️ ПРАВИТЬ ЗДЕСЬ НЕЛЬЗЯ НИЧЕГО (решение пользователя). Субъектов заводят в корневой таблице
/// справочника, и там же ярлык («Свои»/«Чужие») решает, в какую половину запись попадёт: поля
/// «Свой» в форме нет и не будет — переноса между половинами не существует (см. SubjectSide),
/// а значит, и правки признака. Окно это — взгляд на справочник, а не второй способ его вести.
/// </summary>
public sealed class SubjectSideViewModel : ReferenceTableViewModel
{
    private SubjectSideViewModel(IReferenceRepository repository, IDialogService dialog, IShellHost shell)
        : base(SubjectSide.OwnTitle, SubjectSide.ViewOptions, repository, dialog, shell)
    {
    }

    /// <summary>Окно ветви поверх дерева. <paramref name="level"/> — номер в стопке окон.</summary>
    public static SubjectSideViewModel Create(IReferenceRepository repository,
        IDialogService dialog, IShellHost shell, int level)
        => new(repository, dialog, shell)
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

    /// <summary>
    /// ПОКАЗЫВАЕМ ДВА СТОЛБЦА — «Имя» и «Свои», — и ничего больше. Пользователь мог завести
    /// субъектам свои поля (телефон, адрес); здесь они не к месту: ветвь про одно — свой или
    /// чужой, — а вся запись целиком видна в корневой таблице.
    /// </summary>
    public override bool IsHiddenColumn(string? name)
        => base.IsHiddenColumn(name)
           || !(string.Equals(name, Table.UniqueColumn, StringComparison.OrdinalIgnoreCase)
                || string.Equals(name, SubjectSide.ViewColumn, StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// «Свой» → «Свои»: заголовок столбца читается как название ветви (решение пользователя).
    /// Переименование ЗДЕСЬ, в прочитанной таблице, а не в базе: имя столбца базы менять нельзя —
    /// его знает вся программа, — а переписывать заголовок в разметке негде: столбцы строятся
    /// сами, по прочитанным данным.
    /// </summary>
    protected override void OnDataLoaded(DataTable data)
    {
        base.OnDataLoaded(data);

        if (data.Columns.Contains(SubjectSide.Column) && !data.Columns.Contains(SubjectSide.ViewColumn))
        {
            data.Columns[SubjectSide.Column]!.ColumnName = SubjectSide.ViewColumn;
        }
    }
}
