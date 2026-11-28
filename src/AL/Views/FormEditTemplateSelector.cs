using System.Windows;
using System.Windows.Controls;
using AL.ViewModels;

namespace AL.Views;

/// <summary>
/// Выбор шаблона РЕДАКТИРОВАНИЯ ячейки «Значение».
///
/// Зачем: у поля-даты в обычном виде есть кнопка календаря, а в правке ячейка
/// подменяется редактором — и кнопка исчезала ровно тогда, когда она нужнее всего.
/// Поэтому у даты своя правка, с той же кнопкой.
///
/// Ключи в ресурсах: «FormEditText» и «FormEditDate».
/// </summary>
public sealed class FormEditTemplateSelector : DataTemplateSelector
{
    public override DataTemplate? SelectTemplate(object? item, DependencyObject container)
    {
        var key = item switch
        {
            FieldEntry { IsLabour: true } => "FormEditLabour",
            FieldEntry { HasTimeUnits: true } => "FormEditTime",
            FieldEntry { IsTrait: true } => "FormTraitValue", // свойство названия: словарь значков
            FieldEntry { IsLinkChoice: true } => "FormIcon_LinkChoice", // ссылка на субъекта: только выбор (10.10.2026)
            FieldEntry { IsDate: true } => "FormEditDate",
            FieldEntry { HasQuickInput: true } => "FormQuickCombo", // словарь: быстрый ввод
            FieldEntry { IsUnitNumber: true } => "FormEditUnitNumber",
            _ => "FormEditText",
        };

        if (container is FrameworkElement fe && fe.TryFindResource(key) is DataTemplate t)
        {
            return t;
        }

        return base.SelectTemplate(item, container);
    }
}
