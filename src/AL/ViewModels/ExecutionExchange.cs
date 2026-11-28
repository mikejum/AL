using AL.Data;
using AL.Services;

namespace AL.ViewModels;

/// <summary>Получаемая сторона обмена после заполнения окна удаления/передачи.</summary>
internal static class ExecutionExchange
{
    internal static bool Receive(IReferenceRepository repo, IAppState state, IDialogService dialog,
        IShellHost shell, int recipientId, string recipientName,
        Action<ManualExchangeViewModel> write)
    {
        using var presentation = shell.RetainModalPresentation();
        using var busy = UiBusy.Suspend();
        var receive = new ManualExchangeViewModel(repo, state, dialog, shell, recipientId, recipientName,
            receive: true, allowCounterpartyChange: true) { DeferWrite = true, FinalCommit = true };
        try
        {
            if (shell.ShowModal(receive) != true || receive.CollectedItems is null || receive.CollectedSide is null)
                return false;
            write(receive);
            receive.DeferredTemplate.Complete();
            return true;
        }
        finally { repo.DiscardStaged(); }
    }
}
