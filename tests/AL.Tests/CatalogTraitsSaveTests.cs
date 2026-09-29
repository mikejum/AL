using System;
using System.Collections.Generic;
using System.Data;
using System.Linq;
using AL.Data;
using AL.Services;
using AL.ViewModels;
using Xunit;

namespace AL.Tests;

/// <summary>
/// «СПРАВОЧНИК ОБЪЕКТОВ»: СВОЙСТВА НАЗВАНИЯ, ВЫБРАННЫЕ В ОКНЕ ЗАПИСИ, ЗАПИСЫВАЮТСЯ ПО «СОХРАНИТЬ»
/// (замечено пользователем, 11.09.2026: «не сохраняет»). Модель справочника — настоящая.
/// </summary>
public sealed class CatalogTraitsSaveTests : IDisposable
{
    private readonly TestBase _db = new();
    private readonly RecordingDialog _dialog = new();

    public void Dispose() => _db.Dispose();

    private sealed class RecordingDialog : IDialogService
    {
        public List<string> Messages { get; } = new();

        public void ShowMessage(string message, string title = "AL") => Messages.Add(message);

        public void ShowError(string message, string title = "Ошибка") => Messages.Add(message);

        public bool Confirm(string message, string title = "Подтверждение") => false;

        public string? Prompt(string message, string title = "AL", string initial = "") => null;
    }

    private ObjectsRefViewModel Catalog()
    {
        var vm = new ObjectsRefViewModel(Microsoft.Extensions.Options.Options.Create(_db.DbOptions), _db.Repo,
            _dialog, shell: null!);
        vm.Load();
        return vm;
    }

    private static DataRowView RowOf(ObjectsRefViewModel vm, string name)
        => vm.View!.Cast<DataRowView>().First(r => string.Equals(r["Название"]?.ToString(), name, StringComparison.Ordinal));

    [Fact]
    public void Окно_правки_записи_сохраняет_выбранные_свойства()
    {
        var id = _db.Repo.InsertReturningId("Справочник объектов", new Dictionary<string, object?> { ["Название"] = "Арбуз" });
        var vm = Catalog();
        var row = RowOf(vm, "Арбуз");

        var fields = vm.BuildFields(row);
        var traits = ObjectTraitFields.Of(fields);
        Assert.NotNull(traits);
        Assert.False(traits!.Structure.IsReadOnly);

        traits.Format.IconValue = 2;
        traits.Structure.IconValue = 2;

        Assert.True(vm.SaveRecord(row, fields), string.Join(" | ", _dialog.Messages));
        Assert.Empty(_dialog.Messages);
        Assert.Equal(new ObjectTraitValues(2, 2, 2), _db.Repo.GetObjectTraits(id));

        // Строка списка показывает записанное (служебные столбцы свойств).
        var shown = RowOf(vm, "Арбуз");
        Assert.Equal(1, Convert.ToInt32(shown[ObjectsRefViewModel.TraitType]));
        Assert.Equal(1, Convert.ToInt32(shown[ObjectsRefViewModel.TraitComposite]));
    }

    [Fact]
    public void Окно_добавления_записи_сохраняет_выбранные_свойства()
    {
        var vm = Catalog();

        var fields = vm.BuildFields(null);
        fields.First(f => f.Name == "Название").Value = "Дыня";
        ObjectTraitFields.Of(fields)!.Matter.IconValue = 1;

        Assert.True(vm.SaveRecords(new[] { (IReadOnlyList<FieldEntry>)fields }), string.Join(" | ", _dialog.Messages));
        Assert.Equal(new ObjectTraitValues(0, 0, 1), _db.Repo.GetObjectTraitsByName("Дыня"));
    }
}
