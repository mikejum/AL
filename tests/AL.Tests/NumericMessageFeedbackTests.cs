using System.Reflection;
using AL.Data;
using AL.Services;
using AL.ViewModels;
using AL.Views;
using Xunit;

namespace AL.Tests;

[Collection("Настройки программы")]
public sealed class NumericMessageFeedbackTests
{
    // Общая внутренняя точка отказа; проверяем настоящий DialogService без расширения API приложения.
    private static readonly Func<IDialogService, string, FieldEntry?, bool> Reject =
        typeof(FieldEntry).Assembly.GetType("AL.ViewModels.OperationInputFeedback", throwOnError: true)!
            .GetMethod("Fail", BindingFlags.Public | BindingFlags.Static)!
            .CreateDelegate<Func<IDialogService, string, FieldEntry?, bool>>();

    public static IEnumerable<object[]> Messages()
    {
        var messages = new[]
        {
            "Число должно быть отрицательным.", "Число должно быть положительным.",
            "Число не может равняться нулю.", "Укажите число больше нуля.",
            "Требуется целое число.", "Требуется целое число больше нуля.",
            "Требуется целое число больше нуля, но не больше исходного количества.",
            "Количество не может быть меньше 1.", "Итоговая величина не может быть больше исходной.",
            "Итоговая величина должна равняться исходной.", "Укажите неотрицательное число.",
            "Не заполнено поле.", "Недопустимый формат для числового поля.",
            "Допускается не более двух знаков после запятой.",
            "Допускается не более четырех знаков после запятой.",
            "Ошибка округления.", "Недостаток итоговой величины. Увеличьте ее.",
            "Цена не может быть отрицательной.", "Уменьшите число частей.",
            "Нельзя потребить больше, чем имеется.", "Нельзя удалить больше, чем имеется.",
            "Обнаружен недостаток запрошенного объекта. Уменьшите его величину до 2 либо укажите будущий момент операции."
        };
        foreach (var message in messages)
            foreach (var alias in new[] { false, true })
                yield return new object[] { message, alias };
    }

    private sealed class Shell : IShellHost
    {
        public List<string> Events { get; } = new();
        public object? OverlayContent => new object();
        public bool IsModalActive => true;
        public int ModalGeneration => 0;
        public bool IsMenuBlocked => false;
        public bool? ShowModal(object content, bool blocksMenu = true)
        {
            if (content is MessagePanel) Events.Add("message");
            return true;
        }
        public void CloseModal(bool? result) { }
        public void CloseAllModals() { }
    }

    [Theory]
    [MemberData(nameof(Messages))]
    public void Каждое_сообщение_использует_один_отказ_без_отката(string message, bool alias)
        => UiThread.Run(() =>
        {
            var shell = new Shell();
            var dialog = new DialogService(shell);
            var field = new FieldEntry { Name = "Масса", Value = "ошибка" };
            var shown = alias ? new FieldEntry { Name = "Число", Value = "ошибка" } : field;
            if (alias) FieldFocus.Alias(field, shown);
            void Requested(FieldFocus.Target target)
            {
                Assert.Same(shown, target.Field);
                if (target.Flash && target.Error) shell.Events.Add("flash");
            }
            void Held(string _) => shell.Events.Add("held");
            FieldFocus.Requested += Requested;
            FieldErrorGate.Held += Held;
            FieldErrorGate.Reset();
            try
            {
                FieldErrorGate.Arm();
                Assert.False(Reject(dialog, message, field));
                Assert.Equal(new[] { "flash" }, shell.Events);
                Assert.True(field.Invalid);
                Assert.Equal("ошибка", field.Value);
                Assert.Equal("ошибка", shown.Value);

                FieldErrorGate.Arm();
                Assert.False(Reject(dialog, message, field));
                Assert.Equal(new[] { "flash", "message", "flash" }, shell.Events);
                Assert.Equal("ошибка", field.Value);
                Assert.Equal("ошибка", shown.Value);
            }
            finally
            {
                FieldFocus.Requested -= Requested;
                FieldErrorGate.Held -= Held;
                FieldErrorGate.Reset();
                FieldFocus.Done();
            }
        });

    [Theory]
    [InlineData("x", "Недопустимый формат для числового поля.")]
    [InlineData("-1", "Число должно быть положительным.")]
    [InlineData("0", "Число должно быть положительным.")]
    [InlineData("1", "Недостаток итоговой величины. Увеличьте ее.")]
    [InlineData("3", "Недостаток итоговой величины. Увеличьте ее.")]
    public void Окно_распределения_сообщает_со_второй_попытки(string value, string expected)
        => UiThread.Run(() =>
        {
            var dialog = new MainHost.DialogStub();
            var field = new FieldEntry { Name = "Масса", Value = value };
            IReadOnlyList<IReadOnlyList<FieldEntry>> records = new[] { new[] { field } };
            Assert.Null(SourceAmountRequest.Read(dialog, records, Measures.Mass, 2d));
            Assert.Empty(dialog.Messages);
            Assert.Null(SourceAmountRequest.Read(dialog, records, Measures.Mass, 2d));
            Assert.Equal(expected, Assert.Single(dialog.Messages));
            Assert.Equal(value, field.Value);
            field.Value = "2";
            Assert.NotNull(SourceAmountRequest.Read(dialog, records, Measures.Mass, 2d));
            Assert.False(field.Invalid);
            dialog.Messages.Clear();
            field.Value = value;
            Assert.Null(SourceAmountRequest.Read(dialog, records, Measures.Mass, 2d));
            Assert.Empty(dialog.Messages);
        });

    [Fact]
    public void Пояснение_объекта_не_попадает_в_общее_сообщение()
        => UiThread.Run(() =>
        {
            var dialog = new MainHost.DialogStub();
            var field = new FieldEntry { Value = "1.5" };
            const string message = "Объект «Болт»: Требуется целое число.";
            Assert.False(Reject(dialog, message, field));
            Assert.Empty(dialog.Messages);
            Assert.False(Reject(dialog, message, field));
            Assert.Equal("Требуется целое число.", Assert.Single(dialog.Messages));
        });

    [Fact]
    public void Исправление_цены_начинает_новую_последовательность_ошибок()
        => UiThread.Run(() =>
        {
            var dialog = new MainHost.DialogStub();
            var rub = new MeasureUnit(1, Measures.Sum, "Рубли", "рубли", 1d, true);
            var name = new MissingPrice(77, "Доска", false, false, true, null, DateTime.Today);
            var request = new PriceRequest(new[] { name }, new[] { "Рубли" }, "Рубли", new[] { rub });
            var fields = NewNamePriceNotice.RequestFields(name, request.Currencies, request.MainCurrencyUnits);
            var price = fields.Single(f => f.Name == NewNamePriceNotice.PriceField);
            price.Value = "-1";
            Assert.Null(NewNamePriceNotice.ReadAnswers(dialog, request, new[] { fields }));
            Assert.Empty(dialog.Messages);
            Assert.Null(NewNamePriceNotice.ReadAnswers(dialog, request, new[] { fields }));
            Assert.Equal("Цена не может быть отрицательной.", Assert.Single(dialog.Messages));
            price.Value = "1";
            Assert.NotNull(NewNamePriceNotice.ReadAnswers(dialog, request, new[] { fields }));
            Assert.False(price.Invalid);
            dialog.Messages.Clear();
            price.Value = "-1";
            Assert.Null(NewNamePriceNotice.ReadAnswers(dialog, request, new[] { fields }));
            Assert.Empty(dialog.Messages);
        });
}
