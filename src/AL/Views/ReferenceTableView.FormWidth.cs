namespace AL.Views;

/// <summary>
/// ШИРИНА «ЗНАЧЕНИЯ» В ФОРМЕ СПРАВОЧНИКА (ошибка пользователя, 11.10.2026, «Коэффициенты»): растягивающийся последний столбец
/// не сужался мышью в настоящем окне программы. Ширину ведёт общий механизм <see cref="FillLastColumn"/> (вынесен 14.10.2026, когда
/// та же ошибка нашлась в списках «Отчётов пользователя»).
/// </summary>
public partial class ReferenceTableView
{
    private void AttachFormValueFit() => FillLastColumn.Attach(FormGrid);
}
