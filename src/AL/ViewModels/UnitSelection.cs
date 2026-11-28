using AL.Data;
using AL.Services;
using AL.Views;

namespace AL.ViewModels;

/// <summary>Выбор единицы из справочника без выхода из окна операции.</summary>
public static class UnitSelection
{
    public static Action<FieldEntry>? Show { get; set; }

    public static IReadOnlyList<UnitChoice> Refresh(FieldEntry field)
    {
        UnitShow.Invalidate();
        UnitShow.Refresh();
        var selected = field.SelectedUnit;
        // Строки «Было» имеют плоский список одного формата и одной валюты.
        var current = selected ?? field.UnitItems?.FirstOrDefault(i => i.Unit is not null);
        var items = field.RebuildUnitItems is { } rebuild ? rebuild()
            : current is null ? Array.Empty<UnitChoice>()
            : UnitPicker.OfMeasure(current.Measure, UnitShow.Units, current.Currency);
        // Перестроитель может намеренно переключить формат из-за ограничений поля.
        selected = field.SelectedUnit ?? selected;
        field.UnitItems = items;
        // После перестроения ComboBox должен ссылаться на экземпляр из нового списка.
        if (selected is not null)
            field.SelectedUnit = items.FirstOrDefault(i => selected.IsNewUnit ? i.IsNewUnit
                : i.Unit is not null && i.Unit.Id == selected.Unit?.Id) ?? selected;
        return items;
    }

    public static void Open(FieldEntry field, IReferenceRepository repo, IShellHost shell, IDialogService dialog)
    {
        if (field.IsReadOnly || !field.IsUnitPicker) return;
        var previous = field.SelectedUnit;
        var panel = new MeasureUnitsPanel(repo, shell, dialog, pick: true,
            startMeasure: previous?.Unit?.Measure ?? field.UnitMeasure,
            startCurrency: previous?.Unit?.Currency ?? field.UnitCurrency,
            availableUnits: () => Refresh(field).Where(i => i.IsSelectable && i.Unit is not null)
                .Select(i => i.Unit!.Id).ToHashSet(), selectedUnitId: previous?.Unit?.Id);
        var accepted = shell.ShowModal(panel, blocksMenu: false) == true;
        var items = Refresh(field);
        if (accepted && panel.Chosen is { } chosen
            && items.FirstOrDefault(i => i.Unit?.Id == chosen.Id && i.IsSelectable) is { } choice)
            field.SelectedUnit = choice;
        else if (previous is not null)
            field.SelectedUnit = items.FirstOrDefault(i => previous.IsNewUnit ? i.IsNewUnit : i.Unit?.Id == previous.Unit?.Id)
                ?? previous;
    }
}
