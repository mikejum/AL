using System.Windows;
using System.Windows.Controls;
using AL.ViewModels;

namespace AL.Views;

/// <summary>
/// Выбор шаблона ячейки «Значение» в режиме «Форма»: обычный текст либо значок
/// (по <see cref="FieldEntry.IconKind"/>). Шаблоны ищутся в ресурсах по ключам
/// «FormValueText» и «FormIcon_{IconKind}».
/// </summary>
public sealed class FormValueTemplateSelector : DataTemplateSelector
{
    public override DataTemplate? SelectTemplate(object? item, DependencyObject container)
    {
        // Поле-дата — свой шаблон: значение плюс кнопка календаря.
        var key = "FormValueText";
        if (item is FieldEntry field)
        {
            if (field.IsLabour)
            {
                // «Работа выполнена» – число и список единиц времени в конце строки (09.10.2026).
                key = "FormValueLabour";
            }
            else if (field.HasTimeUnits)
            {
                key = "FormValueTime";
            }
            else if (field.IsTrait)
            {
                // Свойство названия (Фт, Сч, Вщ): значок либо выпадающий словарь (см. ObjectTraitFields).
                key = "FormTraitValue";
            }
            else if (!string.IsNullOrEmpty(field.IconKind))
            {
                key = "FormIcon_" + field.IconKind;
            }
            else if (field.IsDate)
            {
                key = "FormValueDate";
            }
            else if (field.HasQuickInput)
            {
                // Поле со словарём (быстрый ввод): выпадающий список + подстановка. Шаблон
                // СТАБИЛЬНЫЙ независимо от IsReadOnly — иначе смена доступности на лету не
                // перевыбирает шаблон (ограничение DataTemplateSelector), и правка «не
                // открывалась». Read-only ⇄ редактируемое переключается ВНУТРИ шаблона
                // (текст ⇄ комбо по триггеру IsReadOnly).
                key = "FormQuickCombo";
            }
            else if (field.IsUnitNumber)
            {
                key = "FormValueUnitNumber";
            }
        }

        if (container is FrameworkElement fe)
        {
            if (fe.TryFindResource(key) is DataTemplate t)
            {
                return t;
            }

            if (fe.TryFindResource("FormValueText") is DataTemplate fallback)
            {
                return fallback;
            }
        }

        return base.SelectTemplate(item, container);
    }
}
