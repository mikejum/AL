using AL.Services;
using Xunit;

namespace AL.Tests;

public sealed class SystemMessageTextTests
{
    [Theory]
    [InlineData("Не удалось записать изменения.\r\n\r\nУ объекта «Сидоров» вы можете изменить только потребленное и отработанное время.",
        "Не удалось записать изменения. У объекта «Сидоров» вы можете изменить только потребленное и отработанное время.")]
    [InlineData("Ошибка.\n \t\nПричина.\rПояснение.", "Ошибка. Причина. Пояснение.")]
    [InlineData("Первая часть.\u2028Вторая часть.\u2029Третья часть.", "Первая часть. Вторая часть. Третья часть.")]
    [InlineData("Файл «C:\\Мои  файлы\\База.accdb» не найден.", "Файл «C:\\Мои  файлы\\База.accdb» не найден.")]
    public void Сообщение_показывается_одним_абзацем_с_сохранением_содержимого(string source, string expected)
        => Assert.Equal(expected, SystemMessageText.SingleParagraph(source));
}
