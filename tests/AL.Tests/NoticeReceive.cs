using AL.Services;
using AL.Services.Exchange;
using AL.ViewModels;

namespace AL.Tests;

/// <summary>
/// ПОЛУЧЕНИЕ ПО ИЗВЕЩЕНИЮ В ТЕСТАХ (12.10.2026): извещение «чужого» ложится в архив, получение оформляется окном
/// «Получить» (DealFlow.Receive), окно проходит, как нажал бы «Получить» человек. Отказ правил приёма либо окна –
/// <see cref="InvalidOperationException"/> с последним сообщением.
/// </summary>
internal static class NoticeReceive
{
    private static int _number;

    private sealed class Dialog : IDialogService
    {
        private readonly List<string> _messages = new();
        public string Last => string.Join(" | ", _messages);
        public void ShowMessage(string message, string title = "AL") => _messages.Add(message);
        public void ShowError(string message, string title = "Ошибка") => _messages.Add(message);
        public bool Confirm(string message, string title = "Подтверждение") => true;
        public string? Prompt(string message, string title = "AL", string initial = "") => null;
    }

    private sealed class CommitShell : IShellHost
    {
        public object? OverlayContent => null;
        public bool IsModalActive => false;
        public int ModalGeneration => 0;
        public bool IsMenuBlocked => false;
        public bool? ShowModal(object content, bool blocksMenu = true)
        {
            if (content is not ManualExchangeViewModel m) return true;
            m.Next = ReceiveNext.Receive;
            return m.TryCommit();
        }
        public void CloseModal(bool? result) { }
        public void CloseAllModals() { }
    }

    public static void Run(TestBase db, string sender, params DealItem[] items)
    {
        var doc = new DealDocument
        {
            Number = Interlocked.Increment(ref _number), Created = DateTime.Now, Sender = sender, Receiver = "Я сам",
            Items = items.ToList()
        };
        var id = db.Repo.SaveDealDocument(doc, received: true);
        var dialog = new Dialog();
        var ok = false;
        UiThread.Run(() => ok = DealFlow.Receive(db.Repo, new MainHost.StateStub { CurrentSubjectId = db.Me }, dialog,
            new CommitShell(), db.Repo.GetDealDocument(id)!));
        if (!ok)
        {
            throw new InvalidOperationException(dialog.Last);
        }
    }
}
