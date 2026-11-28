using AL.Services;
using AL.ViewModels;
using AL.Views;
using Xunit;

namespace AL.Tests;

/// <summary>
/// ТЕСТ 173 (решение пользователя, 07.10.2026): ОШИБКА ПОЛЯ В ОКНЕ ДЕЙСТВИЯ – СНАЧАЛА БЕЗ СООБЩЕНИЯ.
/// а) первая попытка (нажата «ОК» окна действия – шлюз взведён): сообщение придержано, окну сказано указать на поле;
/// б) вторая и дальнейшие попытки с той же ошибкой в том же окне – сообщение показывается;
/// в) другая ошибка или другое окно – снова первая попытка;
/// г) вне попытки (шлюз не взведён) и без окна-указателя – сообщение как прежде;
/// д) указать на поле не удалось – придержанное показывается сразу.
/// </summary>
[Collection("Настройки программы")]
public sealed class FieldErrorGateTests : IDisposable
{
    private sealed class Shell : IShellHost
    {
        public List<object> Shown { get; } = new();
        public Action? OnMessage { get; set; }
        public object? Window { get; set; }
        public object? OverlayContent => Window;
        public bool IsModalActive => Window is not null;
        public int ModalGeneration => 0;
        public bool IsMenuBlocked => false;
        public bool? ShowModal(object content, bool blocksMenu = true) { Shown.Add(content); OnMessage?.Invoke(); return true; }
        public void CloseModal(bool? result) { }
        public void CloseAllModals() { }
    }

    private readonly List<string> _held = new();
    private readonly Action<string> _listener;

    public FieldErrorGateTests()
    {
        FieldErrorGate.Reset();
        _listener = m => _held.Add(m);
        FieldErrorGate.Held += _listener;
    }

    public void Dispose()
    {
        FieldErrorGate.Held -= _listener;
        FieldErrorGate.Reset();
    }

    private static int Messages(Shell shell) => shell.Shown.OfType<MessagePanel>().Count();

    [Fact]
    public void Явное_поле_повторно_мигает_только_после_закрытия_сообщения()
        => UiThread.Run(() =>
        {
            var shell = new Shell();
            var dialog = new DialogService(shell);
            var field = new object();
            var flashes = 0;
            FieldErrorGate.ReportForField(dialog, "Проверьте субъекта.", field, () => flashes++);
            Assert.Equal(1, flashes);
            Assert.Empty(shell.Shown);
            Assert.Empty(_held); // явный адрес не передаётся поиску ошибки в других полях
            shell.OnMessage = () => Assert.Equal(1, flashes); // внутри модального показа новой вспышки ещё нет
            FieldErrorGate.ReportForField(dialog, "Проверьте субъекта.", field, () => flashes++);
            Assert.Equal(1, Messages(shell));
            Assert.Equal(2, flashes);
            Assert.False(FieldErrorGate.IsArmed);
            FieldErrorGate.ReportForField(dialog, "Проверьте субъекта.", new object(), () => flashes++);
            Assert.Equal(1, Messages(shell));
            Assert.Equal(3, flashes);
        });

    [Fact]
    public void Повторная_ошибка_просит_мигание_после_сообщения()
        => UiThread.Run(() =>
        {
            var shell = new Shell { Window = new object() };
            var dialog = new DialogService(shell);
            var flashes = 0;
            void AfterMessage()
            {
                Assert.Equal(1, Messages(shell));
                flashes++;
            }
            FieldErrorGate.Reported += AfterMessage;
            try
            {
                FieldErrorGate.Arm();
                dialog.ShowMessage("Укажите число.");
                Assert.Single(_held);
                Assert.Equal(0, flashes);
                FieldErrorGate.Arm();
                dialog.ShowMessage("Укажите число.");
                Assert.Equal(1, flashes);
            }
            finally { FieldErrorGate.Reported -= AfterMessage; }
        });

    [Fact]
    public void а_б_в_Первая_попытка_без_сообщения_вторая_с_сообщением()
        => UiThread.Run(() =>
        {
            var shell = new Shell { Window = new object() };
            var dialog = new DialogService(shell);

            FieldErrorGate.Arm();
            dialog.ShowMessage("Укажите число.");
            Assert.Equal(0, Messages(shell));
            Assert.Equal(new[] { "Укажите число." }, _held);

            // Вторая попытка с той же ошибкой – сообщение; и дальше – тоже.
            FieldErrorGate.Arm();
            dialog.ShowMessage("Укажите число.");
            Assert.Equal(1, Messages(shell));
            FieldErrorGate.Arm();
            dialog.ShowMessage("Укажите число.");
            Assert.Equal(2, Messages(shell));

            // Другая ошибка – снова первая попытка.
            FieldErrorGate.Arm();
            dialog.ShowMessage("Укажите название нового объекта.");
            Assert.Equal(2, Messages(shell));

            // Другое окно – та же ошибка снова первая.
            shell.Window = new object();
            FieldErrorGate.Arm();
            dialog.ShowMessage("Укажите название нового объекта.");
            Assert.Equal(2, Messages(shell));
            Assert.Equal(3, _held.Count);
        });

    [Fact]
    public void г_Вне_попытки_и_без_окна_сообщение_как_прежде()
        => UiThread.Run(() =>
        {
            var shell = new Shell { Window = new object() };
            var dialog = new DialogService(shell);

            dialog.ShowMessage("Укажите число.");   // шлюз не взведён
            Assert.Equal(1, Messages(shell));

            // Одна ошибка на попытку: второе сообщение той же попытки – как обычно.
            FieldErrorGate.Arm();
            dialog.ShowMessage("Первое.");
            dialog.ShowMessage("Второе.");
            Assert.Equal(2, Messages(shell));

            // Окна-указателя нет (никто не слушает) – сообщение показывается.
            FieldErrorGate.Held -= _listener;
            FieldErrorGate.Arm();
            dialog.ShowMessage("Третье.");
            Assert.Equal(3, Messages(shell));
        });

    [Fact]
    public void д_Поле_не_нашлось_сообщение_сразу()
        => UiThread.Run(() =>
        {
            var shell = new Shell { Window = new object() };
            var dialog = new DialogService(shell);
            FieldErrorGate.Arm();
            dialog.ShowMessage("Укажите число.");
            Assert.Equal(0, Messages(shell));

            FieldErrorGate.Release("Укажите число.");
            Assert.Equal(1, Messages(shell));
        });
}
