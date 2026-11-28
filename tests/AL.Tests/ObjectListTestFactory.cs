using AL.Data;
using AL.Services;
using AL.ViewModels;

namespace AL.Tests;

/// <summary>Проверки общих списков используют обычные «Объекты» с фильтрами, без удалённых окон отчётов.</summary>
internal static class ObjectListTestFactory
{
    public static CurrentObjectsViewModel All(IReferenceRepository repo, IAppState state,
        IDialogService dialog, IShellHost? shell = null)
    {
        var vm = new CurrentObjectsViewModel(repo, state, dialog, shell);
        vm.Activate();
        vm.ShowAllObjects();
        return vm;
    }

    public static CurrentObjectsViewModel All(ActionHostViewModel chooser)
    {
        var vm = (CurrentObjectsViewModel)chooser.Active!;
        vm.Activate();
        vm.ShowAllObjects();
        return vm;
    }

    public static CurrentObjectsViewModel Planned(IReferenceRepository repo, IAppState state,
        IDialogService dialog, IShellHost? shell = null)
    {
        var vm = All(repo, state, dialog, shell);
        vm.FilterPresence = CurrentObjectsViewModel.PresenceCurrent;
        vm.FilterPlanned = CurrentObjectsViewModel.PlannedAny;
        return vm;
    }
}
